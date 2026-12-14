using Inventory.Api.Modules.Hrm.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// Read-only operational view of the shared HRM calendar (Hrm_BAS_CalendarDay).
/// Branch assignments, grants and retired branch calendars never influence this service.
/// Calendar maintenance remains in HrBaseController/HrCalendarEngine; calculations must
/// not silently create defaults, copy a branch/year or modify historical data.
/// </summary>
public static class HrWorkCalendarService
{
    public sealed record Day(string Date, int WeekDay, bool IsWorkday, bool IsHoliday,
        bool IsException, string? Note);
    public sealed record RangeResult(string From, string To, int WorkDays, List<Day> Days);

    public sealed class WorkCalendarNotConfiguredException : Exception
    {
        public IReadOnlyList<string> Problems { get; }
        public WorkCalendarNotConfiguredException(IReadOnlyList<string> problems)
            : base("تقویم عمومی منابع انسانی برای این بازه آماده نیست: " + string.Join("؛ ", problems))
            => Problems = problems;
    }

    public static DateTime? ParseStrict(string? value)
    {
        var s = HrmPersianCalendar.NormalizeDigits(value?.Trim());
        if (s.Length != 10 || s[4] != '/' || s[7] != '/' ||
            s.Where((_, i) => i != 4 && i != 7).Any(c => c < '0' || c > '9')) return null;
        var date = HrmPersianCalendar.Parse(s);
        return date != null && HrmPersianCalendar.Format(date.Value) == s ? date : null;
    }

    /// <summary>Validate once at each public entry point, including ranges with no active people.</summary>
    public static (string From, string To) NormalizeRange(string? from, string? to)
    {
        var start = ParseStrict(from); var end = ParseStrict(to);
        if (start == null || end == null || start > end || (end.Value - start.Value).TotalDays > 730)
            throw new ArgumentException("بازهٔ تاریخ معتبر و حداکثر ۷۳۱ روز الزامی است.");
        return (HrmPersianCalendar.Format(start.Value), HrmPersianCalendar.Format(end.Value));
    }

    /// <summary>Use exactly the persisted common calendar, including its manual day overrides.</summary>
    public static async Task<RangeResult> CalculateAsync(HrmDbContext db, string from, string to,
        CancellationToken ct = default)
    {
        var (first, last) = NormalizeRange(from, to);
        var start = ParseStrict(first)!.Value;
        var end = ParseStrict(last)!.Value;
        var firstYear = short.Parse(first[..4]);
        var lastYear = short.Parse(last[..4]);
        var stored = await db.HrmBaseCalendarDays.AsNoTracking()
            .Where(d => d.Year >= firstYear && d.Year <= lastYear).ToListAsync(ct);
        var byDate = stored.GroupBy(d => $"{d.Year:0000}/{d.MonthNo:00}/{d.DayNo:00}")
            .ToDictionary(g => g.Key, g => g.ToList());
        var days = new List<Day>();
        var problems = new List<string>();
        for (var date = start.Date; date <= end.Date; date = date.AddDays(1))
        {
            var key = HrmPersianCalendar.Format(date);
            if (!byDate.TryGetValue(key, out var matches) || matches.Count != 1)
            {
                if (problems.Count < 10)
                    problems.Add($"روز {key} در تقویم عمومی موجود نیست یا تکراری است؛ تقویم را در «پایه و سازمان ← تقویم و تعطیلات» بررسی کنید.");
                continue;
            }
            var row = matches[0];
            // Derive weekday from the actual date, not potentially stale stored metadata.
            days.Add(new Day(key, ((int)date.DayOfWeek + 1) % 7,
                row.IsWorkday && !row.IsHoliday, row.IsHoliday, row.IsManual, row.Note));
        }
        if (problems.Count != 0) throw new WorkCalendarNotConfiguredException(problems);
        return new RangeResult(first, last, days.Count(d => d.IsWorkday), days);
    }

    /// <summary>Signature retains the affected people for callers; no branch/assignment is required.</summary>
    public static async Task<List<string>?> GetAttendanceRangeProblemsAsync(HrmDbContext db,
        IEnumerable<int> personIds, string? fromDate, string? toDate, CancellationToken ct = default)
    {
        try
        {
            // A validation request must still reject an invalid date even when there are no people.
            var (first, last) = NormalizeRange(fromDate, toDate);
            if (!personIds.Any()) return null;
            await CalculateAsync(db, first, last, ct);
            return null;
        }
        catch (WorkCalendarNotConfiguredException ex) { return ex.Problems.ToList(); }
        catch (ArgumentException ex) { return new List<string> { ex.Message }; }
    }

    public static async Task ValidateAttendanceRangeAsync(HrmDbContext db, IEnumerable<int> personIds,
        string? fromDate, string? toDate, CancellationToken ct = default)
    {
        var problems = await GetAttendanceRangeProblemsAsync(db, personIds, fromDate, toDate, ct);
        if (problems != null) throw new WorkCalendarNotConfiguredException(problems);
    }

    /// <summary>Leave days use the same common calendar for every person, including unassigned people.</summary>
    public static Task<RangeResult> CountWorkDaysForPersonAsync(HrmDbContext db, int personId,
        string from, string to, CancellationToken ct = default)
        => CalculateAsync(db, from, to, ct);
}
