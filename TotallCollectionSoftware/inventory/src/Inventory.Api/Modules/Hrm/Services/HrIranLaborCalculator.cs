using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور تکمیلی قانون کار جمهوری اسلامی ایران برای ماژول «منابع انسانی پیشرفته (HRM)»:
/// • حق تأهل (مصوبهٔ شورای عالی کار)
/// • فوق‌العاده شب‌کاری (ماده ۵۸ — ۳۵٪ برای ساعات ۲۲:۰۰ تا ۰۶:۰۰)
/// • فوق‌العاده نوبت‌کاری (ماده ۵۶ — ۱۰٪ دونوبته، ۱۵٪ سه‌نوبته، ۲۲.۵٪ صبح و شب/عصر و شب)
/// • فوق‌العاده جمعه‌کاری و تعطیل‌کاری (ماده ۶۲ — ۴۰٪ اضافه)
/// • عیدی و پاداش پایان سال (۲×پایه تا سقف ۳×حداقل مزد، معافیت مالیاتی ۱ ماهه، ۱۰٪ مازاد، معاف از بیمه)
/// • ذخیره و تسویه سنوات پایان خدمت (ماده ۲۴ — ۱ ماه به ازای هر سال خدمت، معاف از بیمه و مالیات)
/// • بازخرید مرخصی استفاده نشده (ماده ۶۴ و ۶۶) و محاسبهٔ کامل تسویه‌حساب پایان همکاری
/// </summary>
public static class HrIranLaborCalculator
{
    public sealed record MonthlyLaborExtras(
        decimal MarriageAllowance,
        decimal NightHours,
        decimal NightPay,
        decimal ShiftRate,
        string ShiftLabel,
        decimal ShiftPay,
        decimal HolidayHours,
        decimal HolidayPay);

    public sealed record EidiSanavatRow(
        int PersonId,
        string PersonnelCode,
        string FullName,
        string UnitName,
        string HireDate,
        int ServiceDaysTotal,
        int WorkedDaysInYear,
        int DaysInYear,
        decimal BaseSalary,
        decimal LegalCap,
        decimal EidiGross,
        decimal EidiTaxExemption,
        decimal EidiTax,
        decimal EidiNet,
        decimal AnnualSanavat,
        decimal CumulativeSanavat);

    public sealed record EidiSanavatReport(
        short Year,
        int DaysInYear,
        decimal MinWage,
        decimal LegalEidiCap,
        decimal TaxExemption,
        int PersonCount,
        decimal TotalEidiGross,
        decimal TotalEidiTax,
        decimal TotalEidiNet,
        decimal TotalAnnualSanavat,
        decimal TotalCumulativeSanavat,
        List<EidiSanavatRow> Rows);

    public sealed record SettlementLine(string Kind, string Code, string Title, string Basis, decimal Amount);

    public sealed record SettlementResult(
        int PersonId,
        string PersonnelCode,
        string FullName,
        string UnitName,
        string PositionTitle,
        string HireDate,
        string ExitDate,
        int ServiceDaysTotal,
        int WorkedDaysInYear,
        decimal BaseSalary,
        decimal LastMonthSalary,
        decimal EidiGross,
        decimal EidiTax,
        decimal EidiNet,
        decimal SanavatTotal,
        decimal LeaveBuyoutDays,
        decimal LeaveBuyoutAmount,
        decimal TotalEarnings,
        decimal RemainingLoans,
        decimal TotalDeductions,
        decimal NetPayable,
        List<SettlementLine> Lines);

    public static (decimal Rate, string Label) ResolveShiftBonusRate(string? shiftKind, string? shiftType)
    {
        var s = $"{shiftKind} {shiftType}".Trim();
        if (string.IsNullOrWhiteSpace(s)) return (0m, "");
        if (s.Contains("۲۲") || s.Contains("22.5") || s.Contains("صبح و شب") || s.Contains("عصر و شب"))
            return (0.225m, "نوبت‌کاری ۲۲.۵٪ (ماده ۵۶)");
        if (s.Contains("سه‌نوبته") || s.Contains("سه نوبته") || s.Contains("3 نوبته") || s.Contains("چرخشی") || s.Contains("۱۵٪"))
            return (0.15m, "نوبت‌کاری ۱۵٪ (سه‌نوبته)");
        if (s.Contains("دونوبته") || s.Contains("دو نوبته") || s.Contains("2 نوبته") || s.Contains("۱۰٪"))
            return (0.10m, "نوبت‌کاری ۱۰٪ (دونوبته)");
        return (0m, "");
    }

    public static int CalculateNightMinutes(string? firstIn, string? lastOut)
    {
        var start = ParseMinutes(firstIn);
        var end = ParseMinutes(lastOut);
        if (start < 0 || end < 0) return 0;
        if (end <= start) end += 24 * 60;

        var total = Overlap(start, end, 0, 6 * 60)
                  + Overlap(start, end, 22 * 60, 30 * 60)
                  + Overlap(start, end, 46 * 60, 48 * 60);
        return Math.Max(0, total);
    }

    public static MonthlyLaborExtras ComputeMonthlyExtras(
        HrmPaySetting setting,
        HrmEmpPerson? person,
        HrmEmpEmployment? employment,
        decimal baseSalary,
        decimal hourlyRate,
        List<HrmAttDaily> personDailies,
        Dictionary<int, HrmAttShift> shiftsById,
        List<HrmPayEmployeeComponent> empComponents)
    {
        var marriage = (person != null && person.MaritalStatus >= 1 && setting.MarriageAllowance > 0)
            ? setting.MarriageAllowance
            : 0m;

        int nightMinutes = 0;
        decimal nightFactor = 0.35m;
        int holidayMinutes = 0;
        string? detectedShiftKind = null;

        foreach (var d in personDailies)
        {
            if (d.ShiftId.HasValue && shiftsById.TryGetValue(d.ShiftId.Value, out var sh))
            {
                if (string.IsNullOrEmpty(detectedShiftKind)) detectedShiftKind = sh.Kind;
                if (sh.NightFactor > 0)
                    nightFactor = sh.NightFactor > 1m ? sh.NightFactor - 1m : sh.NightFactor;
            }
            if (d.WorkedMinutes > 0)
            {
                nightMinutes += CalculateNightMinutes(d.FirstIn, d.LastOut);
                if (d.IsHoliday) holidayMinutes += d.WorkedMinutes;
            }
        }

        var manualNight = empComponents.Where(c => c.ComponentCode.Equals("NIGHT", StringComparison.OrdinalIgnoreCase))
            .Sum(c => c.Amount ?? baseSalary * (c.Percent ?? 0m) / 100m);
        var nightHours = Math.Round(nightMinutes / 60m, 2);
        var nightPay = Math.Round(nightHours * hourlyRate * nightFactor, 0) + Math.Round(manualNight, 0);

        var (shiftRate, shiftLabel) = ResolveShiftBonusRate(detectedShiftKind, employment?.ShiftType);
        var manualShift = empComponents.Where(c => c.ComponentCode.Equals("SHIFT", StringComparison.OrdinalIgnoreCase))
            .Sum(c => c.Amount ?? baseSalary * (c.Percent ?? 0m) / 100m);
        var shiftPay = (shiftRate > 0 ? Math.Round(baseSalary * shiftRate, 0) : 0m) + Math.Round(manualShift, 0);
        if (shiftPay > 0 && string.IsNullOrEmpty(shiftLabel)) shiftLabel = "فوق‌العاده نوبت‌کاری (تخصیص فردی)";

        var manualHoliday = empComponents.Where(c => c.ComponentCode.Equals("HOLIDAY", StringComparison.OrdinalIgnoreCase))
            .Sum(c => c.Amount ?? baseSalary * (c.Percent ?? 0m) / 100m);
        var holidayHours = Math.Round(holidayMinutes / 60m, 2);
        var holidayPay = Math.Round(holidayHours * hourlyRate * 0.40m, 0) + Math.Round(manualHoliday, 0);

        return new MonthlyLaborExtras(marriage, nightHours, nightPay, shiftRate, shiftLabel, shiftPay, holidayHours, holidayPay);
    }

    public static async Task<EidiSanavatReport> BuildEidiSanavatReportAsync(
        HrmDbContext db, short year, CancellationToken ct = default)
    {
        // fail-closed: پارامترهای همین سال لازم است؛ جایگزینی سال دیگر یا مقدار فرضی ممنوع است.
        var setting = await db.HrmPaySettings.AsNoTracking().FirstOrDefaultAsync(x => x.Year == year, ct)
            ?? throw new HrPayrollEngine.PayrollNotConfiguredException(
                $"تنظیمات حقوق سال {year} ثبت نشده است؛ عیدی و سنوات سالانه قابل محاسبه نیست.");

        var minWage = setting.MinWage;
        var taxExemption = setting.TaxExemption;
        var daysInYear = HrmPersianCalendar.DaysInYear(year);
        var legalCap = Math.Round(minWage * 3m, 0);
        var yearStart = $"{year:0000}/01/01";
        var yearEnd = HrmPersianCalendar.MonthEndDate(year, 12);

        var persons = await db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive)
            .OrderBy(p => p.PersonnelCode).ToListAsync(ct);
        var employments = await db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(e => e.PersonId)
            .Select(g => g.OrderByDescending(e => e.Id).First())
            .ToDictionaryAsync(e => e.PersonId, ct);
        var units = await db.HrmBaseOrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var rows = new List<EidiSanavatRow>(persons.Count);
        foreach (var p in persons)
        {
            var emp = employments.TryGetValue(p.Id, out var e) ? e : null;
            var baseSalary = emp?.BaseSalary ?? minWage;
            var unitName = emp?.OrgUnitId != null && units.TryGetValue(emp.OrgUnitId.Value, out var u) ? u : "—";
            var hireDate = string.IsNullOrWhiteSpace(emp?.HireDate) ? yearStart : emp!.HireDate!;

            var effectiveStart = string.CompareOrdinal(hireDate, yearStart) > 0 ? hireDate : yearStart;
            var effectiveEnd = (!string.IsNullOrWhiteSpace(emp?.EndDate) && string.CompareOrdinal(emp!.EndDate!, yearEnd) < 0)
                ? emp.EndDate! : yearEnd;

            var workedDaysInYear = Math.Clamp(HrmPersianCalendar.DaysBetween(effectiveStart, effectiveEnd) + 1, 0, daysInYear);
            var serviceDaysTotal = Math.Max(workedDaysInYear, HrmPersianCalendar.DaysBetween(hireDate, effectiveEnd) + 1);

            var fullYearEidi = Math.Min(baseSalary * 2m, legalCap);
            var eidiGross = Math.Round(fullYearEidi * workedDaysInYear / daysInYear, 0);
            var taxableEidi = Math.Max(0m, eidiGross - taxExemption);
            var eidiTax = Math.Round(taxableEidi * 0.10m, 0);
            var eidiNet = eidiGross - eidiTax;

            var annualSanavat = Math.Round(baseSalary * workedDaysInYear / daysInYear, 0);
            var cumulativeSanavat = Math.Round(baseSalary * serviceDaysTotal / (decimal)daysInYear, 0);

            rows.Add(new EidiSanavatRow(
                p.Id, p.PersonnelCode, $"{p.FirstName} {p.LastName}".Trim(), unitName,
                hireDate, serviceDaysTotal, workedDaysInYear, daysInYear,
                baseSalary, legalCap, eidiGross, taxExemption, eidiTax, eidiNet,
                annualSanavat, cumulativeSanavat));
        }

        return new EidiSanavatReport(
            year, daysInYear, minWage, legalCap, taxExemption, rows.Count,
            rows.Sum(r => r.EidiGross),
            rows.Sum(r => r.EidiTax),
            rows.Sum(r => r.EidiNet),
            rows.Sum(r => r.AnnualSanavat),
            rows.Sum(r => r.CumulativeSanavat),
            rows);
    }

    public static async Task<SettlementResult?> CalculateSettlementAsync(
        HrmDbContext db, int personId, string? exitDate, int? lastMonthDays, decimal? leaveBuyoutDays,
        CancellationToken ct = default)
    {
        var person = await db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(p => p.Id == personId, ct);
        if (person == null) return null;

        var effExit = string.IsNullOrWhiteSpace(exitDate) ? HrmPersianCalendar.Today() : HrmPersianCalendar.NormalizeDigits(exitDate.Trim());
        var exitParts = effExit.Split('/');
        var exitYear = exitParts.Length >= 1 && short.TryParse(exitParts[0], out var ey) ? ey : HrmPersianCalendar.CurrentYear();
        var exitMonth = exitParts.Length >= 2 && byte.TryParse(exitParts[1], out var em) ? em : HrmPersianCalendar.CurrentMonth();
        var exitDay = exitParts.Length >= 3 && int.TryParse(exitParts[2], out var ed) ? ed : HrmPersianCalendar.DaysInMonth(exitYear, exitMonth);

        var setting = await db.HrmPaySettings.AsNoTracking().FirstOrDefaultAsync(x => x.Year == exitYear, ct)
            ?? throw new HrPayrollEngine.PayrollNotConfiguredException(
                $"تنظیمات حقوق سال {exitYear} ثبت نشده است؛ تسویه قابل محاسبه نیست.");
        var minWage = setting.MinWage;
        var taxExemption = setting.TaxExemption;

        var emp = await db.HrmEmpEmployments.AsNoTracking()
            .Where(e => e.PersonId == personId).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);
        var baseSalary = emp?.BaseSalary ?? minWage;
        var unitName = emp?.OrgUnitId != null
            ? (await db.HrmBaseOrgUnits.AsNoTracking().Where(u => u.Id == emp.OrgUnitId).Select(u => u.Name).FirstOrDefaultAsync(ct) ?? "—")
            : "—";
        var posTitle = emp?.PositionId != null
            ? (await db.HrmBasePositions.AsNoTracking().Where(p => p.Id == emp.PositionId).Select(p => p.Title).FirstOrDefaultAsync(ct) ?? "—")
            : "—";

        var yearStart = $"{exitYear:0000}/01/01";
        var hireDate = string.IsNullOrWhiteSpace(emp?.HireDate) ? yearStart : emp!.HireDate!;
        var daysInYear = HrmPersianCalendar.DaysInYear(exitYear);

        var effYearStart = string.CompareOrdinal(hireDate, yearStart) > 0 ? hireDate : yearStart;
        var workedDaysInYear = Math.Clamp(HrmPersianCalendar.DaysBetween(effYearStart, effExit) + 1, 0, daysInYear);
        var serviceDaysTotal = Math.Max(workedDaysInYear, HrmPersianCalendar.DaysBetween(hireDate, effExit) + 1);

        var monthDays = HrmPersianCalendar.DaysInMonth(exitYear, exitMonth);
        var effLastMonthDays = Math.Clamp(lastMonthDays ?? exitDay, 0, monthDays);
        var lastMonthSalary = Math.Round(baseSalary * effLastMonthDays / monthDays, 0);

        var legalCap = Math.Round(minWage * 3m, 0);
        var eidiGross = Math.Round(Math.Min(baseSalary * 2m, legalCap) * workedDaysInYear / daysInYear, 0);
        var eidiTax = Math.Round(Math.Max(0m, eidiGross - taxExemption) * 0.10m, 0);
        var eidiNet = eidiGross - eidiTax;

        var sanavatTotal = Math.Round(baseSalary * serviceDaysTotal / (decimal)daysInYear, 0);

        decimal effLeaveDays;
        if (leaveBuyoutDays.HasValue)
        {
            effLeaveDays = Math.Max(0m, leaveBuyoutDays.Value);
        }
        else
        {
            var bal = await db.HrmAttLeaveBalances.AsNoTracking()
                .Where(b => b.PersonId == personId && b.Year == exitYear)
                .OrderByDescending(b => b.RemainingDays).FirstOrDefaultAsync(ct);
            effLeaveDays = Math.Max(0m, bal?.RemainingDays ?? 0m);
        }
        var leaveBuyoutAmount = Math.Round(effLeaveDays * (baseSalary / 30m), 0);

        var remainingLoans = await db.HrmPayLoans.AsNoTracking()
            .Where(l => l.PersonId == personId && l.Status == "جاری" && l.Remaining > 0)
            .SumAsync(l => l.Remaining, ct);

        var totalEarnings = lastMonthSalary + eidiGross + sanavatTotal + leaveBuyoutAmount;
        var totalDeductions = eidiTax + remainingLoans;
        var netPayable = totalEarnings - totalDeductions;

        var lines = new List<SettlementLine>
        {
            new("مزایا", "LAST_MONTH", "حقوق روزهای کارکرد ماه آخر", $"{effLastMonthDays} روز از {monthDays} روز × پایهٔ {baseSalary:N0}", lastMonthSalary),
            new("مزایا", "EIDI", "عیدی و پاداش متناسب سال", $"{workedDaysInYear} روز از {daysInYear} روز (سقف قانونی {legalCap:N0})", eidiGross),
            new("مزایا", "SANAVAT", "سنوات پایان خدمت (ماده ۲۴)", $"{serviceDaysTotal:N0} روز سابقه از {hireDate} تا {effExit} (معاف از بیمه و مالیات)", sanavatTotal),
            new("مزایا", "LEAVE_BUY", "بازخرید مرخصی استفاده نشده", $"{effLeaveDays:0.##} روز × مزد روزانه {baseSalary / 30m:N0}", leaveBuyoutAmount),
        };
        if (eidiTax > 0)
            lines.Add(new("کسور", "EIDI_TAX", "مالیات عیدی (۱۰٪ مازاد معافیت)", $"مازاد بر معافیت {taxExemption:N0}", eidiTax));
        if (remainingLoans > 0)
            lines.Add(new("کسور", "LOAN_BAL", "تسویه ماندهٔ وام‌های جاری", "جمع ماندهٔ کل اقساط پرداخت‌نشده", remainingLoans));

        return new SettlementResult(
            person.Id, person.PersonnelCode, $"{person.FirstName} {person.LastName}".Trim(),
            unitName, posTitle, hireDate, effExit, serviceDaysTotal, workedDaysInYear,
            baseSalary, lastMonthSalary, eidiGross, eidiTax, eidiNet, sanavatTotal,
            effLeaveDays, leaveBuyoutAmount, totalEarnings, remainingLoans, totalDeductions,
            netPayable, lines);
    }

    private static int ParseMinutes(string? t)
    {
        if (string.IsNullOrWhiteSpace(t)) return -1;
        var p = t.Trim().Split(':');
        if (p.Length < 2) return -1;
        return int.TryParse(p[0], out var h) && int.TryParse(p[1], out var m) ? h * 60 + m : -1;
    }

    private static int Overlap(int a1, int a2, int b1, int b2)
        => Math.Max(0, Math.Min(a2, b2) - Math.Max(a1, b1));
}
