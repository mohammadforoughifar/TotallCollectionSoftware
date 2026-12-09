using Inventory.Api.Modules.Hrm.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// جست‌وجوی پیشرفتهٔ پروندهٔ پرسنل — فیلتر ترکیبی چندشرطی با مرتب‌سازی و شمارش.
/// <para>
/// پیش از این فقط سه فیلتر وجود داشت (متن، واحد، وضعیت). حالا ۱۸ شرط قابل ترکیب:
/// </para>
/// <list type="bullet">
/// <item><b>هویتی:</b> جست‌وجوی متنی، جنسیت، وضعیت تأهل، مدرک، بازهٔ سنی، بازهٔ تولد</item>
/// <item><b>سازمانی:</b> واحد، پست، رتبه، نوع استخدام، نوع قرارداد، وضعیت، بازهٔ استخدام</item>
/// <item><b>مالی:</b> بازهٔ حقوق پایه</item>
/// <item><b>سابقه:</b> بازهٔ سابقهٔ خدمت (ماه)</item>
/// <item><b>پرونده:</b> ناقص بودن پرونده، نداشتن عکس، نداشتن شبا، نداشتن بیمه، نداشتن کد ملی معتبر</item>
/// <item><b>نظام وظیفه:</b> مشمول / نامشخص / پایان خدمت</item>
/// <item><b>مدارک:</b> داشتن مدرک منقضی یا نزدیک انقضا</item>
/// </list>
/// </summary>
public static class HrPersonnelSearchService
{
    /// <summary>شرط‌های جست‌وجو — همه اختیاری و قابل ترکیب.</summary>
    public sealed record Criteria(
        string? Search = null,
        int? UnitId = null,
        int? PositionId = null,
        int? GradeId = null,
        string? Status = null,
        string? EmploymentType = null,
        string? ContractType = null,
        byte? Gender = null,
        byte? MaritalStatus = null,
        string? EducationLevel = null,
        int? AgeFrom = null,
        int? AgeTo = null,
        decimal? SalaryFrom = null,
        decimal? SalaryTo = null,
        int? TenureFromMonths = null,
        int? TenureToMonths = null,
        string? HireDateFrom = null,
        string? HireDateTo = null,
        bool? ActiveOnly = null,
        // فیلترهای کیفیت پرونده
        bool? MissingPhoto = null,
        bool? MissingSheba = null,
        bool? MissingInsurance = null,
        bool? IncompleteDossier = null,
        // نظام وظیفه
        string? MilitaryStatus = null,
        // مدارک
        bool? HasExpiringDocuments = null,
        int? DocumentExpiryDays = null,
        // مرتب‌سازی
        string? SortBy = "code",
        bool SortDesc = false,
        int Page = 1,
        int PageSize = 25);

    /// <summary>یک ردیف نتیجه.</summary>
    public sealed record Row(
        int Id, string PersonnelCode, string FirstName, string LastName, string NationalId,
        byte Gender, byte MaritalStatus, string? EducationLevel, bool IsActive,
        string? UnitName, string? PositionTitle, string? GradeTitle,
        string? EmploymentType, string? ContractType, string? HireDate, string? Status,
        int TenureMonths, decimal? BaseSalary, int? AgeYears,
        bool HasPhoto, bool HasSheba, bool HasInsurance,
        int CompletenessPercent, string? MilitaryStatus,
        int ExpiringDocs, int ExpiredDocs);

    /// <summary>نتیجهٔ کامل با فراداده.</summary>
    public sealed record Result(
        int Total, int Page, int PageSize, int Pages,
        List<Row> Rows,
        Dictionary<string, int> Facets,      // توزیع نتایج بر اساس واحد/وضعیت/نوع استخدام
        List<string> AppliedFilters);

    /// <summary>اجرای جست‌وجو.</summary>
    public static async Task<Result> SearchAsync(
        HrmDbContext db, Criteria c, CancellationToken ct = default)
    {
        var page = c.Page < 1 ? 1 : c.Page;
        var pageSize = c.PageSize is < 1 or > 500 ? 25 : c.PageSize;
        var today = HrmPersianCalendar.Today();
        var todaySerial = HrmPersianCalendar.DaySerial(today);

        // ---------- آخرین اشتغال هر نفر
        var latestEmp = db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(e => e.PersonId)
            .Select(g => g.OrderByDescending(x => x.Id).First());

        // ---------- اطلاعات کمکی برای فیلترهای کیفیت پرونده
        var withSheba = db.HrmEmpBanks.AsNoTracking()
            .Where(b => b.Sheba != null && b.Sheba != "")
            .Select(b => b.PersonId).Distinct();
        var withInsurance = db.HrmEmpInsurances.AsNoTracking()
            .Where(i => i.InsuranceNo != null && i.InsuranceNo != "")
            .Select(i => i.PersonId).Distinct();
        var docStats = db.HrmEmpDocuments.AsNoTracking()
            .Where(d => d.ExpireDate != null && d.ExpireDate != "")
            .GroupBy(d => d.PersonId)
            .Select(g => new { PersonId = g.Key, Dates = g.Select(x => x.ExpireDate).ToList() })
            .ToList();

        // ---------- کوئری پایه
        var q =
            from p in db.HrmEmpPersons.AsNoTracking()
            join e in latestEmp on p.Id equals e.PersonId into ge
            from e in ge.DefaultIfEmpty()
            join u in db.HrmBaseOrgUnits.AsNoTracking() on e.OrgUnitId equals u.Id into gu
            from u in gu.DefaultIfEmpty()
            join pos in db.HrmBasePositions.AsNoTracking() on e.PositionId equals pos.Id into gp
            from pos in gp.DefaultIfEmpty()
            join gr in db.HrmBaseGrades.AsNoTracking() on e.GradeId equals gr.Id into gg
            from gr in gg.DefaultIfEmpty()
            select new
            {
                p, e,
                unitName = u == null ? null : u.Name,
                posTitle = pos == null ? null : pos.Title,
                gradeTitle = gr == null ? null : gr.Title
            };

        // ---------- اعمال شرط‌ها
        if (!string.IsNullOrWhiteSpace(c.Search))
        {
            var s = c.Search.Trim();
            q = q.Where(x => x.p.PersonnelCode.Contains(s) || x.p.FirstName.Contains(s)
                          || x.p.LastName.Contains(s) || x.p.NationalId.Contains(s)
                          || (x.p.FirstName + " " + x.p.LastName).Contains(s)
                          || (x.p.Email != null && x.p.Email.Contains(s)));
        }
        if (c.UnitId is > 0) q = q.Where(x => x.e != null && x.e.OrgUnitId == c.UnitId);
        if (c.PositionId is > 0) q = q.Where(x => x.e != null && x.e.PositionId == c.PositionId);
        if (c.GradeId is > 0) q = q.Where(x => x.e != null && x.e.GradeId == c.GradeId);
        if (!string.IsNullOrWhiteSpace(c.Status)) q = q.Where(x => x.e != null && x.e.Status == c.Status);
        if (!string.IsNullOrWhiteSpace(c.EmploymentType))
            q = q.Where(x => x.e != null && x.e.EmploymentType == c.EmploymentType);
        if (!string.IsNullOrWhiteSpace(c.ContractType))
            q = q.Where(x => x.e != null && x.e.ContractType == c.ContractType);
        if (c.Gender is > 0) q = q.Where(x => x.p.Gender == c.Gender);
        if (c.MaritalStatus is > 0) q = q.Where(x => x.p.MaritalStatus == c.MaritalStatus);
        if (!string.IsNullOrWhiteSpace(c.EducationLevel))
            q = q.Where(x => x.p.EducationLevel == c.EducationLevel);
        if (c.SalaryFrom is not null) q = q.Where(x => x.e != null && x.e.BaseSalary >= c.SalaryFrom);
        if (c.SalaryTo is not null) q = q.Where(x => x.e != null && x.e.BaseSalary <= c.SalaryTo);
        if (c.TenureFromMonths is not null) q = q.Where(x => x.e != null && x.e.TenureMonths >= c.TenureFromMonths);
        if (c.TenureToMonths is not null) q = q.Where(x => x.e != null && x.e.TenureMonths <= c.TenureToMonths);
        if (!string.IsNullOrWhiteSpace(c.HireDateFrom))
            q = q.Where(x => x.e != null && string.Compare(x.e.HireDate, c.HireDateFrom) >= 0);
        if (!string.IsNullOrWhiteSpace(c.HireDateTo))
            q = q.Where(x => x.e != null && string.Compare(x.e.HireDate, c.HireDateTo) <= 0);
        if (c.ActiveOnly == true) q = q.Where(x => x.p.IsActive);
        if (c.ActiveOnly == false) q = q.Where(x => !x.p.IsActive);

        // ---------- فیلترهای کیفیت پرونده (در حافظه چون نیاز به محاسبه دارند)
        var list = await q.ToListAsync(ct);

        // شمارندهٔ مدارک
        var docMap = docStats.ToDictionary(
            x => x.PersonId,
            x => x.Dates.Where(d => !string.IsNullOrWhiteSpace(d))
                        .Select(d => HrmPersianCalendar.DaySerial(d))
                        .Where(s => s > 0).ToList());

        var shebaSet = (await withSheba.ToListAsync(ct)).ToHashSet();
        var insSet = (await withInsurance.ToListAsync(ct)).ToHashSet();

        var filtered = new List<(dynamic Row, object Raw)>();
        var rows = new List<Row>();

        foreach (var x in list)
        {
            var p = x.p;
            var e = x.e;

            var age = HrRetirementService.AgeYears(p.BirthDate, today);
            var hasPhoto = !string.IsNullOrWhiteSpace(p.PhotoDataUrl);
            var hasSheba = shebaSet.Contains(p.Id);
            var hasIns = insSet.Contains(p.Id);

            var docs = docMap.TryGetValue(p.Id, out var dts) ? dts : [];
            var expiryWindow = c.DocumentExpiryDays is > 0 ? c.DocumentExpiryDays.Value : 90;
            var expired = docs.Count(s => s < todaySerial);
            var expiring = docs.Count(s => s >= todaySerial && s - todaySerial <= expiryWindow);

            // ---------- شرط‌های کیفیت
            if (c.AgeFrom is not null && (age is null || age < c.AgeFrom)) continue;
            if (c.AgeTo is not null && (age is null || age > c.AgeTo)) continue;
            if (c.MissingPhoto == true && hasPhoto) continue;
            if (c.MissingSheba == true && hasSheba) continue;
            if (c.MissingInsurance == true && hasIns) continue;

            // درصد تکمیل پرونده — همان ۱۰ شاخص تکمیل‌سنجی
            var checks = new[]
            {
                !string.IsNullOrWhiteSpace(p.NationalId) && p.NationalId.Length == 10,
                hasPhoto,
                !string.IsNullOrWhiteSpace(p.BirthDate),
                !string.IsNullOrWhiteSpace(p.EducationLevel),
                hasSheba,
                hasIns,
                !string.IsNullOrWhiteSpace(p.MilitaryStatus) || p.Gender == 2,
                e != null && !string.IsNullOrWhiteSpace(e.HireDate),
                e != null && !string.IsNullOrWhiteSpace(e.EmploymentType),
                docs.Count > 0,
            };
            var percent = (int)Math.Round(checks.Count(x => x) * 100.0 / checks.Length);

            if (c.IncompleteDossier == true && percent >= 100) continue;

            if (!string.IsNullOrWhiteSpace(c.MilitaryStatus))
            {
                var norm = HrRetirementService.NormalizeMilitary(p.MilitaryStatus);
                if (!string.Equals(norm, c.MilitaryStatus, StringComparison.Ordinal))
                    continue;
            }

            if (c.HasExpiringDocuments == true && expiring == 0 && expired == 0) continue;

            rows.Add(new Row(
                p.Id, p.PersonnelCode, p.FirstName, p.LastName, p.NationalId,
                p.Gender, p.MaritalStatus, p.EducationLevel, p.IsActive,
                x.unitName, x.posTitle, x.gradeTitle,
                e?.EmploymentType, e?.ContractType, e?.HireDate, e?.Status,
                e?.TenureMonths ?? 0, e?.BaseSalary, age,
                hasPhoto, hasSheba, hasIns,
                percent, HrRetirementService.NormalizeMilitary(p.MilitaryStatus),
                expiring, expired));
        }

        // ---------- Facets پیش از صفحه‌بندی (توزیع کل نتایج)
        var facets = new Dictionary<string, int>();
        foreach (var g in rows.GroupBy(x => string.IsNullOrWhiteSpace(x.UnitName) ? "بدون واحد" : x.UnitName!)
                              .OrderByDescending(g => g.Count()).Take(8))
            facets[$"واحد: {g.Key}"] = g.Count();
        foreach (var g in rows.GroupBy(x => string.IsNullOrWhiteSpace(x.Status) ? "نامشخص" : x.Status!)
                              .OrderByDescending(g => g.Count()))
            facets[$"وضعیت: {g.Key}"] = g.Count();
        foreach (var g in rows.GroupBy(x => string.IsNullOrWhiteSpace(x.EmploymentType) ? "نامشخص" : x.EmploymentType!)
                              .OrderByDescending(g => g.Count()).Take(5))
            facets[$"استخدام: {g.Key}"] = g.Count();

        // ---------- مرتب‌سازی
        rows = (c.SortBy?.ToLowerInvariant()) switch
        {
            "name" => c.SortDesc
                ? rows.OrderByDescending(x => x.LastName).ThenByDescending(x => x.FirstName).ToList()
                : rows.OrderBy(x => x.LastName).ThenBy(x => x.FirstName).ToList(),
            "salary" => c.SortDesc
                ? rows.OrderByDescending(x => x.BaseSalary ?? 0).ToList()
                : rows.OrderBy(x => x.BaseSalary ?? 0).ToList(),
            "hire" => c.SortDesc
                ? rows.OrderByDescending(x => x.HireDate ?? "").ToList()
                : rows.OrderBy(x => x.HireDate ?? "").ToList(),
            "tenure" => c.SortDesc
                ? rows.OrderByDescending(x => x.TenureMonths).ToList()
                : rows.OrderBy(x => x.TenureMonths).ToList(),
            "age" => c.SortDesc
                ? rows.OrderByDescending(x => x.AgeYears ?? 0).ToList()
                : rows.OrderBy(x => x.AgeYears ?? 0).ToList(),
            "completeness" => c.SortDesc
                ? rows.OrderByDescending(x => x.CompletenessPercent).ToList()
                : rows.OrderBy(x => x.CompletenessPercent).ToList(),
            _ => c.SortDesc
                ? rows.OrderByDescending(x => x.PersonnelCode).ToList()
                : rows.OrderBy(x => x.PersonnelCode).ToList(),
        };

        var total = rows.Count;
        var paged = rows.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return new Result(
            total, page, pageSize,
            (int)Math.Ceiling(total / (double)pageSize),
            paged, facets,
            DescribeFilters(c));
    }

    /// <summary>توصیف انسانی فیلترهای فعال — برای نمایش در UI و خروجی.</summary>
    public static List<string> DescribeFilters(Criteria c)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(c.Search)) list.Add($"جست‌وجو: «{c.Search}»");
        if (c.UnitId is > 0) list.Add("واحد سازمانی");
        if (c.PositionId is > 0) list.Add("پست سازمانی");
        if (c.GradeId is > 0) list.Add("رتبه");
        if (!string.IsNullOrWhiteSpace(c.Status)) list.Add($"وضعیت: {c.Status}");
        if (!string.IsNullOrWhiteSpace(c.EmploymentType)) list.Add($"استخدام: {c.EmploymentType}");
        if (!string.IsNullOrWhiteSpace(c.ContractType)) list.Add($"قرارداد: {c.ContractType}");
        if (c.Gender is > 0) list.Add(c.Gender == 1 ? "جنسیت: مرد" : "جنسیت: زن");
        if (c.MaritalStatus is > 0) list.Add(c.MaritalStatus == 1 ? "متأهل" : "مجرد");
        if (!string.IsNullOrWhiteSpace(c.EducationLevel)) list.Add($"مدرک: {c.EducationLevel}");
        if (c.AgeFrom is not null || c.AgeTo is not null)
            list.Add($"سن: {c.AgeFrom?.ToString() ?? "—"} تا {c.AgeTo?.ToString() ?? "—"}");
        if (c.SalaryFrom is not null || c.SalaryTo is not null)
            list.Add($"حقوق: {c.SalaryFrom:N0} تا {c.SalaryTo:N0}");
        if (c.TenureFromMonths is not null || c.TenureToMonths is not null)
            list.Add($"سابقه: {c.TenureFromMonths?.ToString() ?? "—"} تا {c.TenureToMonths?.ToString() ?? "—"} ماه");
        if (!string.IsNullOrWhiteSpace(c.HireDateFrom) || !string.IsNullOrWhiteSpace(c.HireDateTo))
            list.Add("بازهٔ استخدام");
        if (c.ActiveOnly == true) list.Add("فقط فعال");
        if (c.MissingPhoto == true) list.Add("بدون عکس");
        if (c.MissingSheba == true) list.Add("بدون شبا");
        if (c.MissingInsurance == true) list.Add("بدون بیمه");
        if (c.IncompleteDossier == true) list.Add("پروندهٔ ناقص");
        if (!string.IsNullOrWhiteSpace(c.MilitaryStatus)) list.Add($"نظام وظیفه: {c.MilitaryStatus}");
        if (c.HasExpiringDocuments == true) list.Add("مدارک منقضی/نزدیک انقضا");
        return list;
    }

    /// <summary>ستون‌های خروجی اکسل نتیجهٔ جست‌وجو.</summary>
    public static readonly (string Key, string Header, bool Money, bool Number)[] ExportColumns =
    [
        ("personnelCode", "کد پرسنلی", false, false),
        ("fullName", "نام و نام خانوادگی", false, false),
        ("nationalId", "کد ملی", false, false),
        ("unitName", "واحد سازمانی", false, false),
        ("positionTitle", "پست", false, false),
        ("employmentType", "نوع استخدام", false, false),
        ("status", "وضعیت", false, false),
        ("hireDate", "تاریخ استخدام", false, false),
        ("tenure", "سابقه (ماه)", false, true),
        ("age", "سن", false, true),
        ("baseSalary", "حقوق پایه (ریال)", true, false),
        ("education", "مدرک", false, false),
        ("military", "نظام وظیفه", false, false),
        ("completeness", "تکمیل پرونده (٪)", false, true),
        ("expiringDocs", "مدارک نزدیک انقضا", false, true),
    ];
}
