using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور حقوق و دستمزد — قلب فاز ۴.
/// ورودی: کارکرد ماهانهٔ فاز ۳ (Hrm_ATT_Monthly) + حقوق پایه و رتبهٔ فاز ۱/۲ + پارامترها و پله‌های مالیات
///        + اجزای ثابت/متغیر هر پرسنل + تمامی وام‌های جاری + تعدیلات تأییدشده.
/// خروجی: فیش حقوقی (Hrm_PAY_Payslip) با ردیف‌های شفاف (Hrm_PAY_PayslipLine) و جمع‌های دوره.
/// ویژگی‌ها:
///   • محافظت از دوره‌های قفل/تأیید/پرداخت‌شده (مگر با force صریح)
///   • کسر هم‌زمان تمام وام‌های جاری هر پرسنل به‌صورت ایدمپوتنت
///   • تاریخ پایان ماه واقعی بر پایهٔ <see cref="HrmPersianCalendar"/>
///   • اجرای یکپارچه در تراکنش دیتابیس بدون SaveChangesAsync درون حلقه (کارایی بالا)
/// </summary>
public static class HrPayrollEngine
{
    /// <summary>سال خواسته‌شده در جدول تنظیمات حقوق تنظیم نشده است (fail-closed، بدون جایگزینی سال دیگر).</summary>
    public sealed class PayrollNotConfiguredException : Exception
    {
        public PayrollNotConfiguredException(string message) : base(message) { }
    }

    public sealed record CalcResult(int Year, byte MonthNo, int Payslips, int Lines,
        decimal Gross, decimal Deduction, decimal Net);

    private static readonly HashSet<string> LockedStatuses = new(StringComparer.Ordinal)
    {
        "تأیید", "تأییدشده", "پرداخت‌شده", "بسته"
    };

    public static bool IsPeriodLocked(string? status)
        => !string.IsNullOrWhiteSpace(status) && LockedStatuses.Contains(status.Trim());

    public static async Task<CalcResult> CalculateAsync(HrmDbContext db, short year, byte monthNo,
        CancellationToken ct = default, bool force = false)
    {
        // fail-closed: فقط پارامترهای همین سال استفاده می‌شود؛ هیچ پارامتری از سال دیگر جایگزین نمی‌شود.
        var setting = await db.HrmPaySettings.AsNoTracking().FirstOrDefaultAsync(x => x.Year == year, ct)
            ?? throw new PayrollNotConfiguredException(
                $"تنظیمات حقوق سال {year} صریحاً ثبت نشده است. پارامترهای همین سال (حداقل دستمزد، حق مسکن/غذا، نرخ سنوات، نرخ‌ها و پله‌های مالیات) را ثبت کنید؛ هیچ مقداری از سال دیگر یا مقدار فرضی جایگزین نمی‌شود.");

        var period = await db.HrmPayPeriods.FirstOrDefaultAsync(x => x.Year == year && x.MonthNo == monthNo, ct);
        if (period != null && IsPeriodLocked(period.Status) && !force)
            throw new InvalidOperationException(
                $"دورهٔ حقوق {MonthName(monthNo)} {year} در وضعیت «{period.Status}» قفل است و بدون مجوز صریح قابل بازمحاسبه نیست.");

        var brackets = await db.HrmPayTaxBrackets.AsNoTracking()
            .Where(x => x.Year == setting.Year).OrderBy(x => x.OrderNo).ToListAsync(ct);
        var empComponents = await db.HrmPayEmployeeComponents.AsNoTracking().ToListAsync(ct);
        var monthly = await db.HrmAttMonthlies.AsNoTracking()
            .Where(x => x.Year == year && x.MonthNo == monthNo).ToListAsync(ct);
        if (monthly.Count == 0) return new CalcResult(year, monthNo, 0, 0, 0, 0, 0);
        // fail-closed: حتی با وجود ردیف‌های ماهانه، بدون تقویم صریح شعبه برای همین ماه محاسبه انجام نمی‌شود.
        // (ردیف‌های قدیمی سازگار با تقویم سراسری نمی‌توانند ناخالصیِ فعلی را بدون تأیید مدیر تقویم کنند.)
        {
            var payIds = monthly.Select(m => m.PersonId).Distinct().ToList();
            var monthStart = $"{year:0000}/{monthNo:00}/01";
            var monthEnd = HrmPersianCalendar.MonthEndDate(year, monthNo) ?? $"{year:0000}/{monthNo:00}/30";
            await HrBranchCalendarService.ValidateAttendanceRangeAsync(db, payIds, monthStart, monthEnd, ct);
        }

        var employments = await db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(x => x.PersonId)
            .Select(g => g.OrderByDescending(x => x.Id).First())
            .ToDictionaryAsync(x => x.PersonId, ct);
        var dependents = await db.HrmEmpFamilies.AsNoTracking()
            .Where(x => x.IsDependent).GroupBy(x => x.PersonId)
            .Select(g => new { PersonId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.PersonId, x => x.Count, ct);
        var adjustments = await db.HrmPayAdjustments.AsNoTracking()
            .Where(x => x.Year == year && x.MonthNo == monthNo && x.Status == "تأیید").ToListAsync(ct);

        // بارگذاری یک‌بارهٔ تمام وام‌های جاری (Tracked برای به‌روزرسانی دسته‌ای) و اقساط موجود همین دوره
        var activeLoans = await db.HrmPayLoans
            .Where(x => x.Status == "جاری" && x.Remaining > 0)
            .OrderBy(x => x.Id)
            .ToListAsync(ct);
        var existingInstallments = await db.HrmPayLoanInstallments
            .Where(x => x.Year == year && x.MonthNo == monthNo)
            .ToDictionaryAsync(x => x.LoanId, ct);

        var personsById = await db.HrmEmpPersons.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var exemptInsuranceSet = (await db.HrmEmpInsurances.AsNoTracking()
            .Where(i => i.IsExempt).Select(i => i.PersonId).ToListAsync(ct)).ToHashSet();
        var shiftsById = await db.HrmAttShifts.AsNoTracking().ToDictionaryAsync(s => s.Id, ct);
        var monthPrefix = $"{year:0000}/{monthNo:00}/";
        var monthDailies = await db.HrmAttDailies.AsNoTracking()
            .Where(d => d.WorkDate.StartsWith(monthPrefix)).ToListAsync(ct);
        var dailiesByPerson = monthDailies.GroupBy(d => d.PersonId).ToDictionary(g => g.Key, g => g.ToList());

        var empCompByPerson = empComponents.GroupBy(c => c.PersonId).ToDictionary(g => g.Key, g => g.ToList());
        var adjByPerson = adjustments.GroupBy(a => a.PersonId).ToDictionary(g => g.Key, g => g.ToList());
        var loansByPerson = activeLoans.GroupBy(l => l.PersonId).ToDictionary(g => g.Key, g => g.ToList());

        var monthEndDate = HrmPersianCalendar.MonthEndDate(year, monthNo);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        if (period == null)
        {
            period = new HrmPayPeriod
            {
                Year = year, MonthNo = monthNo, Title = $"حقوق {MonthName(monthNo)} {year}",
                StartDate = $"{year:0000}/{monthNo:00}/01", EndDate = monthEndDate,
                Status = "محاسبه‌شده"
            };
            db.HrmPayPeriods.Add(period);
            await db.SaveChangesAsync(ct); // یک بار برای گرفتن Period.Id
        }
        else
        {
            period.EndDate = monthEndDate;
        }

        var existingSlips = await db.HrmPayPayslips
            .Where(x => x.Year == year && x.MonthNo == monthNo)
            .ToListAsync(ct);
        var existingSlipIds = existingSlips.Select(p => p.Id).ToList();
        if (existingSlipIds.Count > 0)
        {
            var existingLines = await db.HrmPayPayslipLines
                .Where(l => existingSlipIds.Contains(l.PayslipId)).ToListAsync(ct);
            if (existingLines.Count > 0) db.HrmPayPayslipLines.RemoveRange(existingLines);
        }

        var slipByPerson = existingSlips.ToDictionary(s => s.PersonId);
        var hourlyFactor = setting.StandardHoursPerMonth <= 0 ? 220m : setting.StandardHoursPerMonth;
        decimal grossAll = 0, dedAll = 0, netAll = 0;
        var calcStamp = DateTime.UtcNow;

        // مرحلهٔ ۱: محاسبه و ساخت/به‌روزرسانی تمام فیش‌ها در حافظه (بدون SaveChanges درون حلقه)
        var pendingLines = new List<(HrmPayPayslip Slip, List<HrmPayPayslipLine> Lines)>(monthly.Count);

        foreach (var att in monthly)
        {
            var employment = employments.TryGetValue(att.PersonId, out var e) ? e : null;
            var baseSalary = employment?.BaseSalary ?? setting.MinWage;
            var hourly = baseSalary / hourlyFactor;
            var otHours = att.OvertimeMinutes / 60m;
            var otPay = Math.Round(otHours * hourly * setting.OvertimeFactor, 0);

            var myComponents = empCompByPerson.TryGetValue(att.PersonId, out var comps) ? comps : new List<HrmPayEmployeeComponent>();
            // اقلام دستی قدیمی با کد SENIOR حذف نمی‌شوند و جدا از پایهٔ سنوات خودکار لحاظ می‌گردند
            // (ردیف مستقل «پایهٔ ارشدیت (دستی)»)؛ نرخ خودکار همان مبلغ را دوباره نمی‌شمارد.
            var manualSenior = myComponents.Where(c => c.ComponentCode == "SENIOR")
                .Sum(c => c.Amount ?? baseSalary * (c.Percent ?? 0) / 100m);
            // پایهٔ سنوات خودکار: نرخ سالانهٔ تنظیمات × (روزهای خدمت در همان ماه ÷ ۳۶۵)
            var seniorityDays = HrSeniorityCalculator.ServiceDaysInMonth(employment?.HireDate, year, monthNo, att.WorkDays);
            var seniorityBase = HrSeniorityCalculator.MonthlyBase(setting.SeniorityAnnualRate, seniorityDays);
            var senior = manualSenior + seniorityBase;
            var childCount = dependents.TryGetValue(att.PersonId, out var dc) ? dc : 0;
            var childPay = childCount * setting.ChildAllowance;

            var person = personsById.TryGetValue(att.PersonId, out var pr) ? pr : null;
            var pDailies = dailiesByPerson.TryGetValue(att.PersonId, out var pd) ? pd : new List<HrmAttDaily>();
            var laborExtras = HrIranLaborCalculator.ComputeMonthlyExtras(
                setting, person, employment, baseSalary, hourly, pDailies, shiftsById, myComponents);

            var gross = baseSalary + otPay + setting.HousingAllowance + setting.FoodAllowance
                        + laborExtras.MarriageAllowance + senior + childPay
                        + laborExtras.NightPay + laborExtras.ShiftPay + laborExtras.HolidayPay;
            var isInsuranceExempt = exemptInsuranceSet.Contains(att.PersonId);
            var insurable = isInsuranceExempt
                ? 0m
                : baseSalary + otPay + senior + setting.HousingAllowance + setting.FoodAllowance
                  + laborExtras.MarriageAllowance + laborExtras.NightPay + laborExtras.ShiftPay + laborExtras.HolidayPay;
            if (setting.InsuranceCeiling > 0 && insurable > setting.InsuranceCeiling) insurable = setting.InsuranceCeiling;

            var insuranceEmployee = isInsuranceExempt ? 0m : Math.Round(insurable * setting.InsuranceEmployeeRate, 0);
            var insuranceEmployer = isInsuranceExempt ? 0m : Math.Round(insurable * setting.InsuranceEmployerRate, 0);

            var absenceDeduction = att.WorkDays <= 0 ? 0m
                : Math.Round(att.AbsentDays * (baseSalary / att.WorkDays), 0);

            var taxable = Math.Max(0, gross - insuranceEmployee - setting.TaxExemption);
            var tax = Math.Round(ProgressiveTax(taxable, brackets), 0);

            var myAdjustments = adjByPerson.TryGetValue(att.PersonId, out var adjs) ? adjs : new List<HrmPayAdjustment>();
            var bonus = myAdjustments.Where(a => a.Kind == "مزایا").Sum(a => a.Amount);
            var penalty = myAdjustments.Where(a => a.Kind == "کسور").Sum(a => a.Amount);

            // کسر هم‌زمان تمام وام‌های جاری پرسنل (دیگر به یک وام محدود نیست)
            var myLoans = loansByPerson.TryGetValue(att.PersonId, out var ls) ? ls : new List<HrmPayLoan>();
            var loanLines = new List<(string Title, decimal Amount)>();
            decimal loanDeductionTotal = 0m;

            foreach (var loan in myLoans)
            {
                var instAlreadyExists = existingInstallments.TryGetValue(loan.Id, out var existingInst);
                var amount = instAlreadyExists
                    ? existingInst!.Amount
                    : Math.Min(loan.InstallmentAmount, loan.Remaining);
                if (amount <= 0) continue;

                loanDeductionTotal += amount;
                loanLines.Add((loan.Title, amount));

                if (!instAlreadyExists)
                {
                    var newInst = new HrmPayLoanInstallment
                    {
                        LoanId = loan.Id, PersonId = loan.PersonId, Year = year, MonthNo = monthNo,
                        Amount = amount, Status = "کسر شد", PaidAt = monthEndDate
                    };
                    db.HrmPayLoanInstallments.Add(newInst);
                    existingInstallments[loan.Id] = newInst;

                    loan.PaidCount++;
                    loan.Remaining = Math.Max(0, loan.Remaining - amount);
                    if (loan.Remaining == 0) loan.Status = "تسویه‌شده";
                }
                else
                {
                    existingInst!.Status = "کسر شد";
                    existingInst.PaidAt = monthEndDate;
                }
            }

            var otherDeduction = absenceDeduction + penalty;
            var deduction = insuranceEmployee + tax + otherDeduction + loanDeductionTotal;
            var net = gross + bonus - deduction;

            if (!slipByPerson.TryGetValue(att.PersonId, out var slip))
            {
                slip = new HrmPayPayslip { PersonId = att.PersonId, Year = year, MonthNo = monthNo };
                db.HrmPayPayslips.Add(slip);
                slipByPerson[att.PersonId] = slip;
            }

            slip.PeriodId = period.Id;
            slip.WorkDays = att.WorkDays;
            slip.PresentDays = att.PresentDays;
            slip.LeaveDays = att.LeaveDays;
            slip.AbsentDays = att.AbsentDays;
            slip.OvertimeHours = Math.Round(otHours, 2);
            slip.BaseSalary = baseSalary;
            slip.GrossAmount = gross + bonus;
            slip.InsuranceEmployee = insuranceEmployee;
            slip.InsuranceEmployer = insuranceEmployer;
            slip.TaxAmount = tax;
            slip.OtherDeduction = otherDeduction;
            slip.LoanDeduction = loanDeductionTotal;
            slip.NetAmount = net;
            slip.Status = "محاسبه‌شده";
            slip.CalcAt = calcStamp;

            var lines = new List<HrmPayPayslipLine>
            {
                Line(0, "مزایا", "BASIC", "حقوق پایه", $"پایهٔ ماهانه ({att.WorkDays} روز کاری)", baseSalary, 10),
                Line(0, "مزایا", "HOUSING", "حق مسکن", "ثابت سال " + year, setting.HousingAllowance, 20),
                Line(0, "مزایا", "FOOD", "کمک‌هزینهٔ غذا", "ثابت سال " + year, setting.FoodAllowance, 30),
            };
            if (seniorityBase > 0)
                lines.Add(Line(0, "مزایا", "SENIOR-BASE", "پایهٔ سنوات",
                    $"نرخ سالانه {setting.SeniorityAnnualRate:N0} × {seniorityDays} روز خدمت در ماه", seniorityBase, 40));
            if (manualSenior > 0)
                lines.Add(Line(0, "مزایا", "SENIOR", "پایهٔ ارشدیت (دستی)", "تخصیص فردی ثبت‌شده", manualSenior, 41));
            if (childPay > 0)
                lines.Add(Line(0, "مزایا", "CHILD", "حق اولاد", $"{childCount} نفر تحت تکفل", childPay, 50));
            if (laborExtras.MarriageAllowance > 0)
                lines.Add(Line(0, "مزایا", "MARRIAGE", "حق تأهل", "مصوبهٔ شورای عالی کار", laborExtras.MarriageAllowance, 45));
            if (otPay > 0)
                lines.Add(Line(0, "مزایا", "OT", "اضافه‌کاری", $"{otHours:0.##} ساعت × {hourly:N0} × {setting.OvertimeFactor}", otPay, 60));
            if (laborExtras.NightPay > 0)
                lines.Add(Line(0, "مزایا", "NIGHT", "فوق‌العاده شب‌کاری (ماده ۵۸)", $"{laborExtras.NightHours:0.##} ساعت (۳۵٪)", laborExtras.NightPay, 62));
            if (laborExtras.ShiftPay > 0)
                lines.Add(Line(0, "مزایا", "SHIFT", "فوق‌العاده نوبت‌کاری (ماده ۵۶)", laborExtras.ShiftLabel, laborExtras.ShiftPay, 64));
            if (laborExtras.HolidayPay > 0)
                lines.Add(Line(0, "مزایا", "HOLIDAY", "فوق‌العاده جمعه‌کاری و تعطیل‌کاری", $"{laborExtras.HolidayHours:0.##} ساعت (۴۰٪)", laborExtras.HolidayPay, 66));
            if (bonus > 0)
                lines.Add(Line(0, "مزایا", "BONUS", "پاداش/کارانه", "تعدیل تأییدشدهٔ دوره", bonus, 70));

            lines.Add(Line(0, "کسور", "INSURANCE", "بیمهٔ تأمین اجتماعی",
                $"{setting.InsuranceEmployeeRate * 100:0.#}% × {insurable:N0}", insuranceEmployee, 110));
            lines.Add(Line(0, "کسور", "TAXO", "مالیات بر درآمد",
                $"پله‌ای روی {taxable:N0} پس از معافیت", tax, 120));
            if (absenceDeduction > 0)
                lines.Add(Line(0, "کسور", "ABSENCE", "کسر غیبت",
                    $"{att.AbsentDays} روز × {baseSalary / Math.Max(1, att.WorkDays):N0}", absenceDeduction, 130));
            if (penalty > 0)
                lines.Add(Line(0, "کسور", "PENALTY", "جریمه/کسور دستی", "تعدیل تأییدشدهٔ دوره", penalty, 140));

            var loanSort = 150;
            foreach (var (loanTitle, loanAmt) in loanLines)
                lines.Add(Line(0, "کسور", "LOAN", "قسط وام", loanTitle, loanAmt, loanSort++));

            pendingLines.Add((slip, lines));

            grossAll += slip.GrossAmount;
            dedAll += deduction;
            netAll += net;
        }

        period.PersonCount = monthly.Count;
        period.GrossTotal = grossAll;
        period.DeductionTotal = dedAll;
        period.NetTotal = netAll;
        period.Status = "محاسبه‌شده";
        period.CalcAt = calcStamp;

        // مرحلهٔ ۲: ذخیرهٔ یک‌جای تمام فیش‌ها (برای گرفتن Payslip.Id)، اقساط وام و دوره
        await db.SaveChangesAsync(ct);

        // مرحلهٔ ۳: الصاق PayslipId و درج یک‌جای تمام ردیف‌های فیش
        var allLines = new List<HrmPayPayslipLine>();
        foreach (var (slip, lines) in pendingLines)
        {
            foreach (var l in lines)
            {
                l.PayslipId = slip.Id;
                allLines.Add(l);
            }
        }
        if (allLines.Count > 0)
        {
            db.HrmPayPayslipLines.AddRange(allLines);
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return new CalcResult(year, monthNo, monthly.Count, allLines.Count, grossAll, dedAll, netAll);
    }

    /// <summary>مالیات پله‌ای ماهانه روی مبلغ مشمول (پس از کسر بیمه و معافیت).</summary>
    public static decimal ProgressiveTax(decimal taxable, List<HrmPayTaxBracket> brackets)
    {
        if (taxable <= 0 || brackets.Count == 0) return 0;
        var tax = 0m;
        foreach (var b in brackets.OrderBy(x => x.OrderNo))
        {
            if (taxable <= b.FromAmount) break;
            var upper = b.ToAmount ?? decimal.MaxValue;
            var slice = Math.Min(taxable, upper) - b.FromAmount;
            if (slice > 0) tax += slice * b.Rate;
        }
        return tax;
    }

    private static HrmPayPayslipLine Line(int slipId, string kind, string code, string title, string basis,
        decimal amount, int sortNo) => new()
    {
        PayslipId = slipId, Kind = kind, ComponentCode = code, Title = title,
        Basis = basis, Amount = amount, SortNo = sortNo
    };

    // ── سنوات ────────────────────────────────────────────────────────────────
    // منطق محاسبهٔ پایهٔ سنوات در HrSeniorityCalculator متمرکز است (روزهای خدمت درون‌ماهی،
    // پشتیبانِ سابقهٔ ماهانهٔ ذخیره‌شده و جلوگیری از دوباره‌شماری ماه‌های قبل).

    public static string MonthName(byte monthNo) => monthNo switch
    {
        1 => "فروردین", 2 => "اردیبهشت", 3 => "خرداد", 4 => "تیر", 5 => "مرداد", 6 => "شهریور",
        7 => "مهر", 8 => "آبان", 9 => "آذر", 10 => "دی", 11 => "بهمن", 12 => "اسفند", _ => "—"
    };
}
