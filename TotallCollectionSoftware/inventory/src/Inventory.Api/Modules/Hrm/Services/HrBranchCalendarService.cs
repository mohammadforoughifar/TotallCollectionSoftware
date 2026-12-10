using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>Isolated branch calendar calculation. No global calendar, holidays, or prior-year fallback.</summary>
public static class HrBranchCalendarService
{
    public sealed record Day(string Date, int WeekDay, bool IsWorkday, bool IsException, string? Note);
    public sealed record RangeResult(int BranchId, string From, string To, int WorkDays, List<Day> Days);

    public static DateTime? ParseStrict(string? value)
    {
        var s = HrmPersianCalendar.NormalizeDigits(value?.Trim());
        if (s.Length != 10 || s[4] != '/' || s[7] != '/' ||
            s.Where((_, i) => i != 4 && i != 7).Any(c => c < '0' || c > '9')) return null;
        var dt = HrmPersianCalendar.Parse(s);
        // The shared parser clamps invalid days. This strict comparison prevents that behaviour here.
        return dt != null && HrmPersianCalendar.Format(dt.Value) == s ? dt : null;
    }

    public static async Task<RangeResult> CalculateAsync(HrmDbContext db, int branchId, string from, string to, CancellationToken ct = default)
    {
        var a = ParseStrict(from); var b = ParseStrict(to);
        if (a == null || b == null || a > b || (b.Value - a.Value).TotalDays > 730)
            throw new ArgumentException("بازهٔ تاریخ معتبر و حداکثر ۷۳۱ روز الزامی است.");
        var branchExists = await (from branch in db.HrmBaseBranches.AsNoTracking()
                                  join company in db.HrmBaseCompanies.AsNoTracking() on branch.CompanyId equals company.Id
                                  where branch.Id == branchId && branch.IsActive && company.IsActive select branch.Id).AnyAsync(ct);
        if (!branchExists) throw new ArgumentException("شعبه یا شرکت فعال نیست.");
        var fromYear = short.Parse(HrmPersianCalendar.Format(a.Value)[..4]);
        var toYear = short.Parse(HrmPersianCalendar.Format(b.Value)[..4]);
        var rules = await db.HrmBranchCalendarRules.AsNoTracking()
            .Where(x => x.BranchId == branchId && x.Year >= fromYear && x.Year <= toYear)
            .ToDictionaryAsync(x => x.Year, ct);
        for (var y = (int)fromYear; y <= toYear; y++)
            if (!rules.ContainsKey((short)y)) throw new InvalidOperationException($"تقویم شعبه برای سال {y} صریحاً تعریف نشده است.");
        var start = HrmPersianCalendar.Format(a.Value); var end = HrmPersianCalendar.Format(b.Value);
        var exceptions = (await db.HrmBranchCalendarExceptions.AsNoTracking().Where(x => x.BranchId == branchId)
            .ToListAsync(ct)).Where(x => string.CompareOrdinal(x.Date, start) >= 0 && string.CompareOrdinal(x.Date, end) <= 0)
            .ToDictionary(x => x.Date);
        var days = new List<Day>();
        for (var d = a.Value.Date; d <= b.Value.Date; d = d.AddDays(1))
        {
            var date = HrmPersianCalendar.Format(d);
            var weekday = ((int)d.DayOfWeek + 1) % 7;
            var rule = rules[short.Parse(date[..4])];
            var hasOverride = exceptions.TryGetValue(date, out var e);
            var work = hasOverride ? e!.IsWorkday : (rule.WorkingDaysMask & (1 << weekday)) != 0;
            days.Add(new Day(date, weekday, work, hasOverride, hasOverride ? e!.Note : null));
        }
        return new RangeResult(branchId, start, end, days.Count(d => d.IsWorkday), days);
    }

    // ------------------------------------------------------------------
    // اعتبارسنجی سخت‌گیرانه برای مصرف‌کنندگان محاسباتی (حضور/مرخصی)
    // هیچ ماهیت کلی/سراسری یا سال قبلی جایگزین این بررسی نمی‌شود.
    // ------------------------------------------------------------------

    /// <summary>خطای کامل‌نبودن تقویم مستقل شعب؛ شامل فهرست مشکلات به زبان کاربر.</summary>
    public sealed class BranchCalendarNotConfiguredException : Exception
    {
        public IReadOnlyList<string> Problems { get; }
        public BranchCalendarNotConfiguredException(IReadOnlyList<string> problems)
            : base("محاسبهٔ حضور و مرخصی متوقف شد؛ تقویم مستقل شعب کامل نیست: " + string.Join("؛ ", problems))
            => Problems = problems;
    }

    /// <summary>آخرین اشتغال هر شخص (ملاک سایر بخش‌های سامانه).</summary>
    public static async Task<Dictionary<int, HrmEmpEmployment>> CurrentEmploymentsAsync(
        HrmDbContext db, IReadOnlyCollection<int> personIds, CancellationToken ct = default)
    {
        var ids = personIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<int, HrmEmpEmployment>();
        var list = await db.HrmEmpEmployments.AsNoTracking()
            .Where(e => ids.Contains(e.PersonId))
            .OrderBy(e => e.Id)
            .ToListAsync(ct);
        var map = new Dictionary<int, HrmEmpEmployment>();
        foreach (var e in list) map[e.PersonId] = e; // آخرین ردیف طبق ترتیب Id
        return map;
    }

    /// <summary>
    /// بررسی کامل‌بودن تقویم مستقل شعب برای بازهٔ [fromDate, toDate].
    /// خروجی null یعنی همه‌چیز تنظیم شده است؛ در غیر این صورت فهرست مشکلات.
    /// هیچ تنظیمی از شعبه/سال دیگر یا تقویم سراسری استفاده نمی‌شود.
    /// </summary>
    public static async Task<List<string>?> GetAttendanceRangeProblemsAsync(
        HrmDbContext db, IEnumerable<int> personIds, string? fromDate, string? toDate, CancellationToken ct = default)
    {
        var from = ParseStrict(fromDate);
        var to = ParseStrict(toDate);
        if (from == null || to == null || from > to)
            return new List<string> { "بازهٔ تاریخ معتبر و دارای ترتیب درست الزامی است." };
        var ids = personIds.Distinct().ToList();
        if (ids.Count == 0) return null;

        var fromStr = HrmPersianCalendar.Format(from.Value);
        var toStr = HrmPersianCalendar.Format(to.Value);
        var fromYear = short.Parse(fromStr[..4]);
        var toYear = short.Parse(toStr[..4]);

        var employments = await CurrentEmploymentsAsync(db, ids, ct);
        var problems = new List<string>();
        var branchToPersons = new Dictionary<int, List<int>>();
        foreach (var id in ids)
        {
            if (!employments.TryGetValue(id, out var employment) || employment.BranchId is not int branchId || branchId <= 0)
                problems.Add($"پرسنل {id}: شعبهٔ آخرین اشتغال او تعیین نشده است.");
            else
            {
                if (!branchToPersons.TryGetValue(branchId, out var people))
                    branchToPersons[branchId] = people = new List<int>();
                people.Add(id);
            }
        }
        if (branchToPersons.Count > 0)
        {
            var branchIds = branchToPersons.Keys.ToList();
            var activeBranches = await (from b in db.HrmBaseBranches.AsNoTracking()
                                        join c in db.HrmBaseCompanies.AsNoTracking() on b.CompanyId equals c.Id
                                        where branchIds.Contains(b.Id) && b.IsActive && c.IsActive
                                        select b.Id).ToListAsync(ct);
            var activeSet = activeBranches.ToHashSet();
            foreach (var (branchId, people) in branchToPersons)
            {
                if (!activeSet.Contains(branchId))
                {
                    problems.Add($"شعبهٔ {branchId}: شعبه یا شرکت فعال نیست (پرسنل {string.Join("، ", people)}).");
                    continue;
                }
                var configured = await db.HrmBranchCalendarRules.AsNoTracking()
                    .Where(x => x.BranchId == branchId && x.Year >= fromYear && x.Year <= toYear)
                    .Select(x => x.Year).ToListAsync(ct);
                var configuredSet = configured.ToHashSet();
                for (var y = (int)fromYear; y <= toYear; y++)
                    if (!configuredSet.Contains((short)y))
                        problems.Add($"شعبهٔ {branchId}: تقویم سال {y} صریحاً تعریف نشده است (پرسنل {string.Join("، ", people)}).");
            }
        }
        return problems.Count == 0 ? null : problems;
    }

    /// <summary>اعتبارسنجی محاسباتی؛ در نبود تنظیم استثنا می‌دهد (fail-closed).</summary>
    public static async Task ValidateAttendanceRangeAsync(
        HrmDbContext db, IEnumerable<int> personIds, string? fromDate, string? toDate, CancellationToken ct = default)
    {
        var problems = await GetAttendanceRangeProblemsAsync(db, personIds, fromDate, toDate, ct);
        if (problems != null) throw new BranchCalendarNotConfiguredException(problems);
    }

    /// <summary>تعداد روزهای کاری یک شخص در بازه بر اساس تقویم مستقل شعبهٔ او؛ بدون fallback.</summary>
    public static async Task<RangeResult> CountWorkDaysForPersonAsync(
        HrmDbContext db, int personId, string from, string to, CancellationToken ct = default)
    {
        await ValidateAttendanceRangeAsync(db, new[] { personId }, from, to, ct);
        var employment = (await CurrentEmploymentsAsync(db, new[] { personId }, ct))[personId];
        return await CalculateAsync(db, employment.BranchId!.Value, from, to, ct);
    }
}
