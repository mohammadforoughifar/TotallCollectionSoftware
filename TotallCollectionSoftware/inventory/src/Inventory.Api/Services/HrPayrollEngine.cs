using Inventory.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services;

/// <summary>
/// موتور حقوق و دستمزد — قلب فاز ۴.
/// ورودی: کارکرد ماهانهٔ فاز ۳ (Hrm_ATT_Monthly) + حقوق پایه و رتبهٔ فاز ۱/۲ + پارامترها و پله‌های مالیات
///        + اجزای ثابت/متغیر هر پرسنل + اقساط وام + تعدیلات تأییدشده.
/// خروجی: فیش حقوقی (Hrm_PAY_Payslip) با ردیف‌های شفاف (Hrm_PAY_PayslipLine) و جمع‌های دوره.
/// بازمحاسبه ایدمپوتنت است: فیش و ردیف‌های قبلی همان دوره بازنویسی می‌شوند.
/// </summary>
public static class HrPayrollEngine
{
    public sealed record CalcResult(int Year, byte MonthNo, int Payslips, int Lines,
        decimal Gross, decimal Deduction, decimal Net);

    public static async Task<CalcResult> CalculateAsync(AppDbContext db, short year, byte monthNo,
        CancellationToken ct = default)
    {
        var setting = await db.HrmPaySettings.AsNoTracking().FirstOrDefaultAsync(x => x.Year == year, ct)
                      ?? await db.HrmPaySettings.AsNoTracking().OrderByDescending(x => x.Year).FirstOrDefaultAsync(ct);
        if (setting == null) return new CalcResult(year, monthNo, 0, 0, 0, 0, 0);

        var brackets = await db.HrmPayTaxBrackets.AsNoTracking()
            .Where(x => x.Year == setting.Year).OrderBy(x => x.OrderNo).ToListAsync(ct);
        var components = await db.HrmPayComponents.AsNoTracking().Where(x => x.IsActive).ToListAsync(ct);
        var empComponents = await db.HrmPayEmployeeComponents.AsNoTracking().ToListAsync(ct);
        var monthly = await db.HrmAttMonthlies.AsNoTracking()
            .Where(x => x.Year == year && x.MonthNo == monthNo).ToListAsync(ct);
        if (monthly.Count == 0) return new CalcResult(year, monthNo, 0, 0, 0, 0, 0);

        var employments = await db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(x => x.PersonId)
            .Select(g => g.OrderByDescending(x => x.Id).First())
            .ToDictionaryAsync(x => x.PersonId, ct);
        var dependents = await db.HrmEmpFamilies.AsNoTracking()
            .Where(x => x.IsDependent).GroupBy(x => x.PersonId)
            .Select(g => new { PersonId = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.PersonId, x => x.Count, ct);
        var adjustments = await db.HrmPayAdjustments.AsNoTracking()
            .Where(x => x.Year == year && x.MonthNo == monthNo && x.Status == "تأیید").ToListAsync(ct);
        var loans = await db.HrmPayLoans.AsNoTracking()
            .Where(x => x.Status == "جاری" && x.Remaining > 0).ToListAsync(ct);

        var period = await db.HrmPayPeriods.FirstOrDefaultAsync(x => x.Year == year && x.MonthNo == monthNo, ct);
        if (period == null)
        {
            period = new HrmPayPeriod
            {
                Year = year, MonthNo = monthNo, Title = $"حقوق {MonthName(monthNo)} {year}",
                StartDate = $"{year}/{monthNo:00}/01", EndDate = $"{year}/{monthNo:00}/30",
                Status = "محاسبه‌شده"
            };
            db.HrmPayPeriods.Add(period);
            await db.SaveChangesAsync(ct);
        }

        var existing = await db.HrmPayPayslips.Where(x => x.Year == year && x.MonthNo == monthNo).ToListAsync(ct);
        var existingLines = await db.HrmPayPayslipLines
            .Where(l => existing.Select(p => p.Id).Contains(l.PayslipId)).ToListAsync(ct);
        if (existingLines.Count > 0) db.HrmPayPayslipLines.RemoveRange(existingLines);

        var hourlyFactor = setting.StandardHoursPerMonth <= 0 ? 220m : setting.StandardHoursPerMonth;
        decimal grossAll = 0, dedAll = 0, netAll = 0;
        var lineCount = 0;

        foreach (var att in monthly)
        {
            var employment = employments.TryGetValue(att.PersonId, out var e) ? e : null;
            var baseSalary = employment?.BaseSalary ?? setting.MinWage;
            var hourly = baseSalary / hourlyFactor;
            var otHours = att.OvertimeMinutes / 60m;
            var otPay = Math.Round(otHours * hourly * setting.OvertimeFactor, 0);

            var myComponents = empComponents.Where(c => c.PersonId == att.PersonId).ToList();
            var senior = myComponents.Where(c => c.ComponentCode == "SENIOR")
                .Sum(c => c.Amount ?? baseSalary * (c.Percent ?? 0) / 100m);
            var childCount = dependents.TryGetValue(att.PersonId, out var dc) ? dc : 0;
            var childPay = childCount * setting.ChildAllowance;

            var gross = baseSalary + otPay + setting.HousingAllowance + setting.FoodAllowance + senior + childPay;
            var insurable = baseSalary + otPay + senior;
            if (setting.InsuranceCeiling > 0 && insurable > setting.InsuranceCeiling) insurable = setting.InsuranceCeiling;

            var insuranceEmployee = Math.Round(insurable * setting.InsuranceEmployeeRate, 0);
            var insuranceEmployer = Math.Round(insurable * setting.InsuranceEmployerRate, 0);

            var absenceDeduction = att.WorkDays <= 0 ? 0m
                : Math.Round(att.AbsentDays * (baseSalary / att.WorkDays), 0);

            var taxable = Math.Max(0, gross - insuranceEmployee - setting.TaxExemption);
            var tax = Math.Round(ProgressiveTax(taxable, brackets), 0);

            var myAdjustments = adjustments.Where(a => a.PersonId == att.PersonId).ToList();
            var bonus = myAdjustments.Where(a => a.Kind == "مزایا").Sum(a => a.Amount);
            var penalty = myAdjustments.Where(a => a.Kind == "کسور").Sum(a => a.Amount);

            var myLoan = loans.FirstOrDefault(l => l.PersonId == att.PersonId);
            var loanDeduction = myLoan == null ? 0m : Math.Min(myLoan.InstallmentAmount, myLoan.Remaining);

            var otherDeduction = absenceDeduction + penalty;
            var deduction = insuranceEmployee + tax + otherDeduction + loanDeduction;
            var net = gross + bonus - deduction;

            var slip = existing.FirstOrDefault(s => s.PersonId == att.PersonId);
            if (slip == null)
            {
                slip = new HrmPayPayslip { PersonId = att.PersonId, Year = year, MonthNo = monthNo };
                db.HrmPayPayslips.Add(slip);
                await db.SaveChangesAsync(ct);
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
            slip.LoanDeduction = loanDeduction;
            slip.NetAmount = net;
            slip.Status = "محاسبه‌شده";
            slip.CalcAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);

            // ردیف‌های فیش — شفافیت کامل مبنای هر عدد
            var lines = new List<HrmPayPayslipLine>
            {
                Line(slip.Id, "مزایا", "BASIC", "حقوق پایه", $"پایهٔ ماهانه ({att.WorkDays} روز کاری)", baseSalary, 10),
                Line(slip.Id, "مزایا", "HOUSING", "حق مسکن", "ثابت سال " + year, setting.HousingAllowance, 20),
                Line(slip.Id, "مزایا", "FOOD", "کمک‌هزینهٔ غذا", "ثابت سال " + year, setting.FoodAllowance, 30),
            };
            if (senior > 0)
                lines.Add(Line(slip.Id, "مزایا", "SENIOR", "پایهٔ ارشدیت", "تخصیص فردی", senior, 40));
            if (childPay > 0)
                lines.Add(Line(slip.Id, "مزایا", "CHILD", "حق اولاد", $"{childCount} نفر تحت تکفل", childPay, 50));
            if (otPay > 0)
                lines.Add(Line(slip.Id, "مزایا", "OT", "اضافه‌کاری", $"{otHours:0.##} ساعت × {hourly:N0} × {setting.OvertimeFactor}", otPay, 60));
            if (bonus > 0)
                lines.Add(Line(slip.Id, "مزایا", "BONUS", "پاداش/کارانه", "تعدیل تأییدشدهٔ دوره", bonus, 70));

            lines.Add(Line(slip.Id, "کسور", "INSURANCE", "بیمهٔ تأمین اجتماعی",
                $"{setting.InsuranceEmployeeRate * 100:0.#}% × {insurable:N0}", insuranceEmployee, 110));
            lines.Add(Line(slip.Id, "کسور", "TAXO", "مالیات بر درآمد",
                $"پله‌ای روی {taxable:N0} پس از معافیت", tax, 120));
            if (absenceDeduction > 0)
                lines.Add(Line(slip.Id, "کسور", "ABSENCE", "کسر غیبت",
                    $"{att.AbsentDays} روز × {baseSalary / Math.Max(1, att.WorkDays):N0}", absenceDeduction, 130));
            if (penalty > 0)
                lines.Add(Line(slip.Id, "کسور", "PENALTY", "جریمه/کسور دستی", "تعدیل تأییدشدهٔ دوره", penalty, 140));
            if (loanDeduction > 0)
                lines.Add(Line(slip.Id, "کسور", "LOAN", "قسط وام", myLoan!.Title, loanDeduction, 150));

            db.HrmPayPayslipLines.AddRange(lines);
            lineCount += lines.Count;

            if (myLoan != null && loanDeduction > 0)
            {
                var inst = await db.HrmPayLoanInstallments.FirstOrDefaultAsync(
                    x => x.LoanId == myLoan.Id && x.Year == year && x.MonthNo == monthNo, ct);
                var newInstallment = inst == null;
                if (inst == null)
                {
                    inst = new HrmPayLoanInstallment
                    {
                        LoanId = myLoan.Id, PersonId = myLoan.PersonId, Year = year, MonthNo = monthNo,
                        Amount = loanDeduction
                    };
                    db.HrmPayLoanInstallments.Add(inst);
                }
                inst.Amount = loanDeduction;
                inst.Status = "کسر شد";
                inst.PaidAt = $"{year}/{monthNo:00}/30";

                // فقط وقتی قسط این دوره تازه ساخته می‌شود، ماندهٔ وام کم می‌شود؛
                // بازمحاسبهٔ دوبارهٔ همان دوره مانده را دوباره کم نمی‌کند.
                if (newInstallment)
                {
                    var loanTracked = await db.HrmPayLoans.FirstAsync(x => x.Id == myLoan.Id, ct);
                    loanTracked.PaidCount++;
                    loanTracked.Remaining = Math.Max(0, loanTracked.Remaining - loanDeduction);
                    if (loanTracked.Remaining == 0) loanTracked.Status = "تسویه‌شده";
                }
            }

            grossAll += slip.GrossAmount;
            dedAll += deduction;
            netAll += net;
        }

        period.PersonCount = monthly.Count;
        period.GrossTotal = grossAll;
        period.DeductionTotal = dedAll;
        period.NetTotal = netAll;
        period.Status = "محاسبه‌شده";
        period.CalcAt = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);
        return new CalcResult(year, monthNo, monthly.Count, lineCount, grossAll, dedAll, netAll);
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

    public static string MonthName(byte monthNo) => monthNo switch
    {
        1 => "فروردین", 2 => "اردیبهشت", 3 => "خرداد", 4 => "تیر", 5 => "مرداد", 6 => "شهریور",
        7 => "مهر", 8 => "آبان", 9 => "آذر", 10 => "دی", 11 => "بهمن", 12 => "اسفند", _ => "—"
    };
}
