using Inventory.Api.Modules.Hrm.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// تحلیل آمادگی بازنشستگی و وضعیت نظام وظیفهٔ پرسنل.
/// <para>
/// دو شکافی که پیش از این وجود داشت:
/// </para>
/// <list type="bullet">
/// <item><b>بازنشستگی:</b> هیچ محاسبه‌ای برای «چند ماه تا بازنشستگی» و «آیا شرایط
/// قانون تأمین اجتماعی را دارد» نبود. حالا بر پایهٔ سن + سابقهٔ بیمه محاسبه می‌شود.</item>
/// <item><b>نظام وظیفه:</b> فقط یک فیلد متنی بدون اعتبارسنجی و بدون هشدار برای مشمولان.
/// حالا مشمولانِ بدون وضعیت مشخص، در فهرست پیگیری قرار می‌گیرند.</item>
/// </list>
/// <para>
/// <b>مبنای قانونی:</b> قانون تأمین اجتماعی — بازنشستگی با ۳۰ سال سابقهٔ پرداخت حق بیمه
/// یا ۶۵ سال سن (مرد) / ۶۰ سال سن (زن) با حداقل ۱۰ سال سابقه. این اعداد در
/// <see cref="Rules"/> قابل تنظیم‌اند و روی سامانه اعمال می‌شوند.
/// </para>
/// </summary>
public static class HrRetirementService
{
    /// <summary>پارامترهای قانونی — قابل تغییر بدون دست‌زدن به منطق.</summary>
    public static class Rules
    {
        /// <summary>حداکثر سابقهٔ بیمه‌ای که برای بازنشستگی لازم است (سال).</summary>
        public const int FullPensionYears = 30;

        /// <summary>سن بازنشستگی مردان.</summary>
        public const int MaleRetirementAge = 65;

        /// <summary>سن بازنشستگی زنان.</summary>
        public const int FemaleRetirementAge = 60;

        /// <summary>حداقل سابقهٔ بیمه برای بازنشستگی با شرط سن.</summary>
        public const int MinServiceYearsWithAge = 10;

        /// <summary>حداقل سن قانونی کار.</summary>
        public const int MinWorkingAge = 15;

        /// <summary>آستانهٔ هشدار «نزدیک بازنشستگی» (ماه).</summary>
        public const int NearRetirementMonths = 60;   // ۵ سال
    }

    /// <summary>وضعیت بازنشستگی یک نفر.</summary>
    public sealed record RetirementStatus(
        int PersonId,
        string PersonnelCode,
        string FullName,
        string? UnitName,
        string? HireDate,
        string? BirthDate,
        int? AgeYears,
        int TenureMonths,
        int InsuranceMonths,
        string EffectiveService,
        bool MeetsFullPension,
        bool MeetsAgePension,
        bool IsEligible,
        int? MonthsToRetirement,
        string Status,              // بازنشسته | واجد شرایط | نزدیک بازنشستگی | عادی | دادهٔ ناقص
        string Severity,            // Critical | Warning | Info | None
        string Detail);

    /// <summary>خلاصهٔ آمادگی بازنشستگی سازمان.</summary>
    public sealed record RetirementSummary(
        string AsOfDate,
        int TotalPersons,
        int Eligible,
        int Near,
        int Incomplete,
        double AverageAge,
        double AverageTenureYears,
        int MaleRetirementAge,
        int FemaleRetirementAge,
        int FullPensionYears,
        List<RetirementStatus> Items);

    /// <summary>وضعیت نظام وظیفهٔ یک نفر.</summary>
    public sealed record MilitaryStatus(
        int PersonId,
        string PersonnelCode,
        string FullName,
        string? UnitName,
        string? RawStatus,
        string Normalized,          // پایان خدمت | معافیت دائم | معافیت تحصیلی | معافیت پزشکی | مشمول | نامشخص
        bool IsExempt,
        bool IsUnknown,
        bool RequiresFollowUp,
        string Severity,
        string Detail);

    /// <summary>خلاصهٔ وضعیت نظام وظیفه.</summary>
    public sealed record MilitarySummary(
        int TotalMale,
        int Completed,
        int Exempt,
        int Deferred,
        int Unknown,
        int FollowUpNeeded,
        List<MilitaryStatus> Items);

    // ================================================================ بازنشستگی

    /// <summary>
    /// محاسبهٔ آمادگی بازنشستگی همهٔ پرسنل فعال.
    /// سابقهٔ مؤثر = بیشترِ «سابقهٔ بیمهٔ ثبت‌شده» و «مدت از تاریخ استخدام».
    /// </summary>
    public static async Task<RetirementSummary> BuildRetirementAsync(
        HrmDbContext db, int? orgUnitId = null, CancellationToken ct = default)
    {
        var today = HrmPersianCalendar.Today();

        var persons = await db.HrmEmpPersons.AsNoTracking().ToListAsync(ct);
        var latestEmp = await db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(e => e.PersonId)
            .Select(g => g.OrderByDescending(x => x.Id).First())
            .ToListAsync(ct);
        var empByPerson = latestEmp.ToDictionary(x => x.PersonId);

        var insuranceMonths = await db.HrmEmpInsurances.AsNoTracking()
            .GroupBy(i => i.PersonId)
            .Select(g => new { PersonId = g.Key, Months = g.Sum(x => x.RecordMonths ?? 0) })
            .ToDictionaryAsync(x => x.PersonId, x => x.Months, ct);

        var units = await HrPersonnelStatusService.UnitNamesAsync(db, ct);

        var items = new List<RetirementStatus>();

        foreach (var p in persons)
        {
            empByPerson.TryGetValue(p.Id, out var emp);

            // فقط پرسنل فعال (پس از رفع باگ IsActive، این پرچم معتبر است)
            if (!p.IsActive) continue;
            if (orgUnitId is > 0 && emp?.OrgUnitId != orgUnitId) continue;

            var age = AgeYears(p.BirthDate, today);
            var tenureMonths = HrPersonnelImportService.TenureFromHire(emp?.HireDate, today);
            insuranceMonths.TryGetValue(p.Id, out var insMonths);

            var effectiveMonths = Math.Max(tenureMonths, insMonths);
            var effectiveYears = effectiveMonths / 12.0;

            var isFemale = p.Gender == 2;
            var retirementAge = isFemale ? Rules.FemaleRetirementAge : Rules.MaleRetirementAge;

            var meetsFullPension = effectiveYears >= Rules.FullPensionYears;
            var meetsAgePension = age is not null && age >= retirementAge
                                  && effectiveYears >= Rules.MinServiceYearsWithAge;
            var eligible = meetsFullPension || meetsAgePension;

            // ماه‌های باقی‌مانده تا بازنشستگی — کوچک‌ترینِ دو مسیر
            int? monthsTo = null;
            if (eligible) monthsTo = 0;
            else
            {
                var byService = (Rules.FullPensionYears * 12) - effectiveMonths;
                var byAge = age is null ? (int?)null
                    : ((retirementAge - age.Value) * 12) - 0;   // تقریبی از سن
                var candidates = new List<int>();
                if (byService > 0) candidates.Add(byService);
                if (byAge is > 0) candidates.Add(byAge.Value);
                if (candidates.Count > 0) monthsTo = candidates.Min();
            }

            string status, severity, detail;
            if (eligible)
            {
                status = "واجد شرایط";
                severity = "Critical";
                detail = meetsFullPension
                    ? $"با {effectiveYears:0.#} سال سابقهٔ مؤثر، شرایط بازنشستگی کامل را دارد."
                    : $"با سن {age} سال و {effectiveYears:0.#} سال سابقه، شرایط بازنشستگی با شرط سن را دارد.";
            }
            else if (age is null || string.IsNullOrWhiteSpace(emp?.HireDate))
            {
                status = "دادهٔ ناقص";
                severity = "Info";
                detail = age is null
                    ? "تاریخ تولد ثبت نشده؛ محاسبهٔ سن و بازنشستگی ممکن نیست."
                    : "تاریخ استخدام ثبت نشده؛ محاسبهٔ سابقه ممکن نیست.";
            }
            else if (monthsTo is not null && monthsTo <= Rules.NearRetirementMonths)
            {
                status = "نزدیک بازنشستگی";
                severity = "Warning";
                detail = $"{monthsTo} ماه (حدود {(monthsTo.Value / 12.0):0.#} سال) تا رسیدن به شرایط بازنشستگی.";
            }
            else
            {
                status = "عادی";
                severity = "None";
                detail = $"سن {age} سال · سابقهٔ مؤثر {effectiveYears:0.#} سال · " +
                         $"{monthsTo?.ToString() ?? "—"} ماه تا بازنشستگی.";
            }

            items.Add(new RetirementStatus(
                p.Id, p.PersonnelCode, p.FullName,
                emp?.OrgUnitId is > 0 && units.TryGetValue(emp.OrgUnitId!.Value, out var un) ? un : null,
                emp?.HireDate, p.BirthDate, age,
                tenureMonths, insMonths, $"{effectiveYears:0.#} سال",
                meetsFullPension, meetsAgePension, eligible, monthsTo,
                status, severity, detail));
        }

        var aged = items.Where(x => x.AgeYears is not null).ToList();

        return new RetirementSummary(
            AsOfDate: today,
            TotalPersons: items.Count,
            Eligible: items.Count(x => x.IsEligible),
            Near: items.Count(x => x.Status == "نزدیک بازنشستگی"),
            Incomplete: items.Count(x => x.Status == "دادهٔ ناقص"),
            AverageAge: aged.Count == 0 ? 0 : Math.Round(aged.Average(x => x.AgeYears!.Value), 1),
            AverageTenureYears: items.Count == 0 ? 0 : Math.Round(items.Average(x => x.TenureMonths / 12.0), 1),
            MaleRetirementAge: Rules.MaleRetirementAge,
            FemaleRetirementAge: Rules.FemaleRetirementAge,
            FullPensionYears: Rules.FullPensionYears,
            Items: items
                .OrderBy(x => x.Status == "واجد شرایط" ? 0 : x.Status == "نزدیک بازنشستگی" ? 1 : 2)
                .ThenBy(x => x.MonthsToRetirement ?? int.MaxValue)
                .ThenBy(x => x.FullName)
                .ToList());
    }

    /// <summary>سن به سال از تاریخ تولد شمسی.</summary>
    public static int? AgeYears(string? birthDateJalali, string todayJalali)
    {
        var b = HrmPersianCalendar.DaySerial(birthDateJalali);
        var t = HrmPersianCalendar.DaySerial(todayJalali);
        if (b <= 0 || t <= 0 || t <= b) return null;
        var years = (t - b) / 365.2425;
        var age = (int)Math.Floor(years);
        return age is >= 0 and <= 120 ? age : null;
    }

    // ================================================================ نظام وظیفه

    /// <summary>نرمال‌سازی وضعیت خدمت به یکی از پنج مقدار استاندارد.</summary>
    public static string NormalizeMilitary(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "نامشخص";
        var n = raw.Trim();

        // پایان خدمت
        if (n.Contains("پایان") || n.Contains("معاف از") && n.Contains("خدمت") && n.Contains("انجام")
            || n.Equals("DONE", StringComparison.OrdinalIgnoreCase)
            || n.Contains("کارت پایان")) return "پایان خدمت";

        // انواع معافیت
        if (n.Contains("دائم") || n.Contains("دايم") || n.Contains("PERM")) return "معافیت دائم";
        if (n.Contains("پزشکی") || n.Contains("MED")) return "معافیت پزشکی";
        if (n.Contains("تحصیلی") || n.Contains("EDU")) return "معافیت تحصیلی";
        if (n.Contains("معاف")) return "معافیت دائم";     // معافیت نامشخص ⇒ دائم

        if (n.Contains("مشمول") || n.Contains("غیر")) return "مشمول";
        return "نامشخص";
    }

    /// <summary>
    /// وضعیت نظام وظیفهٔ پرسنل مرد (زنان از این تحلیل خارج‌اند).
    /// مشمول بودن بدون مدرک، نیازمند پیگیری است.
    /// </summary>
    public static async Task<MilitarySummary> BuildMilitaryAsync(
        HrmDbContext db, int? orgUnitId = null, CancellationToken ct = default)
    {
        var persons = await db.HrmEmpPersons.AsNoTracking()
            .Where(p => p.IsActive && p.Gender == 1)   // مرد
            .ToListAsync(ct);

        var latestEmp = await db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(e => e.PersonId)
            .Select(g => g.OrderByDescending(x => x.Id).First())
            .ToListAsync(ct);
        var empByPerson = latestEmp.ToDictionary(x => x.PersonId);

        var units = await HrPersonnelStatusService.UnitNamesAsync(db, ct);
        var items = new List<MilitaryStatus>();

        foreach (var p in persons)
        {
            empByPerson.TryGetValue(p.Id, out var emp);
            if (orgUnitId is > 0 && emp?.OrgUnitId != orgUnitId) continue;

            var norm = NormalizeMilitary(p.MilitaryStatus);
            var isUnknown = norm == "نامشخص";
            var isMashmol = norm == "مشمول";
            var isExempt = norm.StartsWith("معافیت");

            string severity, detail;
            if (isUnknown)
            {
                severity = "Warning";
                detail = "وضعیت نظام وظیفه ثبت نشده است — پرونده ناقص است.";
            }
            else if (isMashmol)
            {
                severity = "Critical";
                detail = "وضعیت «مشمول» است؛ مدرک پایان خدمت یا معافیت باید در پرونده تکمیل شود.";
            }
            else if (norm == "معافیت تحصیلی")
            {
                severity = "Info";
                detail = "معافیت تحصیلی — تاریخ اعتبار باید سالانه بازبینی شود.";
            }
            else
            {
                severity = "None";
                detail = norm == "پایان خدمت" ? "پایان خدمت ثبت شده است." : $"{norm} ثبت شده است.";
            }

            items.Add(new MilitaryStatus(
                p.Id, p.PersonnelCode, p.FullName,
                emp?.OrgUnitId is > 0 && units.TryGetValue(emp.OrgUnitId!.Value, out var un) ? un : null,
                p.MilitaryStatus, norm, isExempt, isUnknown,
                RequiresFollowUp: isUnknown || isMashmol,
                severity, detail));
        }

        return new MilitarySummary(
            TotalMale: items.Count,
            Completed: items.Count(x => x.Normalized == "پایان خدمت"),
            Exempt: items.Count(x => x.IsExempt),
            Deferred: items.Count(x => x.Normalized == "معافیت تحصیلی"),
            Unknown: items.Count(x => x.IsUnknown),
            FollowUpNeeded: items.Count(x => x.RequiresFollowUp),
            Items: items
                .OrderBy(x => x.Severity == "Critical" ? 0 : x.Severity == "Warning" ? 1 : 2)
                .ThenBy(x => x.FullName)
                .ToList());
    }
}
