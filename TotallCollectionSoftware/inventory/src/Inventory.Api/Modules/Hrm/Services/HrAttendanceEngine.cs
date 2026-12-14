using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور محاسبهٔ حضور — قلب فاز ۳.
/// ورودی: تردد خام (Hrm_ATT_Punch) + شیفت و روزهای هفته (Hrm_ATT_Shift/ShiftDay)
///        + تقویم و تعطیلات فاز ۱ (Hrm_BAS_CalendarDay) + مرخصی تأییدشده (Hrm_ATT_LeaveRequest)
/// خروجی: کارکرد روزانه (Hrm_ATT_Daily) و جمع ماهانه (Hrm_ATT_Monthly) که ورودی فاز ۴ است.
/// همهٔ عملیات ایدمپوتنت است: بازمحاسبه ردیف موجود را به‌روز می‌کند، تکرار نمی‌سازد.
/// </summary>
public static class HrmAttendanceEngine
{
    public static int ToMinutes(string? t)
    {
        if (string.IsNullOrWhiteSpace(t)) return -1;
        var p = t.Split(':');
        if (p.Length < 2) return -1;
        return int.TryParse(p[0], out var h) && int.TryParse(p[1], out var m) ? h * 60 + m : -1;
    }

    public static string FromMinutes(int m)
    {
        if (m < 0) m = 0;
        m %= 24 * 60;
        return $"{m / 60:00}:{m % 60:00}";
    }

    /// <summary>بازمحاسبهٔ کارکرد روزانه در بازهٔ [fromDate, toDate] (قالب 1405/09/01).</summary>
    public static async Task<int> RebuildDailyAsync(HrmDbContext db, string fromDate, string toDate,
        CancellationToken ct = default)
    {
        (fromDate, toDate) = HrWorkCalendarService.NormalizeRange(fromDate, toDate);
        var persons = await db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive)
            .Select(p => new { p.Id }).ToListAsync(ct);
        if (persons.Count == 0) return 0;

        // Read the shared calendar before any writes; no employment or branch is required.
        var calendar = await HrWorkCalendarService.CalculateAsync(db, fromDate, toDate, ct);
        var shifts = await db.HrmAttShifts.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        var shiftDays = await db.HrmAttShiftDays.AsNoTracking().ToListAsync(ct);
        var assignments = await db.HrmAttAssignments.AsNoTracking().ToListAsync(ct);

        var punches = (await db.HrmAttPunches.AsNoTracking()
                .Where(p => string.Compare(p.WorkDate, fromDate) >= 0 && string.Compare(p.WorkDate, toDate) <= 0)
                .ToListAsync(ct))
            .Where(p => string.CompareOrdinal(p.WorkDate, fromDate) >= 0 &&
                        string.CompareOrdinal(p.WorkDate, toDate) <= 0)
            .ToList();
        var punchByPersonDate = punches
            .GroupBy(p => (p.PersonId, p.WorkDate))
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.PunchTime).ToList());

        var leaves = await db.HrmAttLeaveRequests.AsNoTracking()
            .Where(l => l.Status == "تأیید")
            .ToListAsync(ct);

        var dates = calendar.Days;

        var existingRows = (await db.HrmAttDailies
                .Where(x => string.Compare(x.WorkDate, fromDate) >= 0 && string.Compare(x.WorkDate, toDate) <= 0)
                .ToListAsync(ct))
            .Where(x => string.CompareOrdinal(x.WorkDate, fromDate) >= 0 &&
                        string.CompareOrdinal(x.WorkDate, toDate) <= 0)
            .ToList();
        var existing = existingRows.ToDictionary(x => (x.PersonId, x.WorkDate));

        var touched = 0;
        foreach (var person in persons)
        {
            var myAssignments = assignments.Where(a => a.PersonId == person.Id)
                .OrderByDescending(a => a.FromDate).ToList();

            foreach (var day in dates)
            {
                var assignment = myAssignments.FirstOrDefault(a =>
                    string.CompareOrdinal(a.FromDate, day.Date) <= 0 &&
                    (string.IsNullOrEmpty(a.ToDate) || string.CompareOrdinal(a.ToDate, day.Date) >= 0));
                shifts.TryGetValue(assignment?.ShiftId ?? 0, out var shift);

                var weekDayNo = day.WeekDay;   // ۰=شنبه … ۶=جمعه
                var shiftDay = shift == null ? null
                    : shiftDays.FirstOrDefault(sd => sd.ShiftId == shift.Id && sd.WeekDay == weekDayNo);
                // Common holidays remain authoritative; an assigned shift refines working days.
                // A person without a shift follows the shared calendar, not a branch default.
                var shiftWorkday = shift == null ? (bool?)null : (shiftDay?.IsWorkday ?? (weekDayNo <= 4));
                var isWorkday = day.IsWorkday && (shiftWorkday ?? true);
                var startTxt = shiftDay?.StartTime ?? shift?.StartTime ?? "";
                var endTxt = shiftDay?.EndTime ?? shift?.EndTime ?? "";
                var breakMinutes = shiftDay?.BreakMinutes ?? shift?.BreakMinutes ?? 0;

                var dayLeaves = leaves.Where(l => l.PersonId == person.Id &&
                    string.CompareOrdinal(l.FromDate, day.Date) <= 0 && string.CompareOrdinal(l.ToDate, day.Date) >= 0).ToList();
                var fullLeave = dayLeaves.FirstOrDefault(l => !l.IsHourly);
                var hourlyLeaves = dayLeaves.Where(l => l.IsHourly && l.DurationMinutes > 0).ToList();
                var hourlyLeaveMinutes = hourlyLeaves.Sum(l => l.DurationMinutes);

                var rawRows = punchByPersonDate.TryGetValue((person.Id, day.Date), out var pl) ? pl : new();
                // ترددهای ردشده توسط مدیر در محاسبهٔ کارکرد لحاظ نمی‌شوند
                var rows = rawRows.Where(r => !string.Equals(r.ApprovalStatus, "رد", StringComparison.Ordinal)).ToList();
                var hasPendingGeo = rows.Any(r => string.Equals(r.ApprovalStatus, "در انتظار تأیید", StringComparison.Ordinal));
                var firstIn = rows.Where(r => r.Kind == "ورود").Select(r => r.PunchTime).OrderBy(x => x).FirstOrDefault();
                var lastOut = rows.Where(r => r.Kind == "خروج").Select(r => r.PunchTime).OrderByDescending(x => x).FirstOrDefault();

                var worked = 0;
                int late = 0, early = 0, overtime = 0;
                if (firstIn != null && lastOut != null)
                {
                    var inM = ToMinutes(firstIn);
                    var outM = ToMinutes(lastOut);
                    var startM = ToMinutes(startTxt);
                    var endM = ToMinutes(endTxt);
                    // شیفت شب: خروج پس از نیمه‌شب است، پس یک روز کامل به زمان خروج اضافه می‌شود.
                    if (endM >= 0 && startM >= 0 && endM <= startM) endM += 24 * 60;
                    if (outM < inM) outM += 24 * 60;
                    worked = Math.Max(0, outM - inM - breakMinutes);
                    if (isWorkday && startM >= 0)
                        late = Math.Max(0, inM - (startM + (shift?.GraceInMinutes ?? 0)));
                    if (isWorkday && endM >= 0)
                    {
                        early = Math.Max(0, (endM - (shift?.GraceOutMinutes ?? 0)) - outM);
                        overtime = Math.Max(0, outM - endM);
                    }
                    // مرخصی ساعتی تأییدشده، تأخیر و تعجیل همان روز را پوشش می‌دهد
                    if (hourlyLeaveMinutes > 0)
                    {
                        var cover = hourlyLeaveMinutes;
                        var coverLate = Math.Min(late, cover);
                        late -= coverLate;
                        cover -= coverLate;
                        var coverEarly = Math.Min(early, cover);
                        early -= coverEarly;
                    }
                }

                string status;
                if (fullLeave != null && isWorkday) status = fullLeave.LeaveTypeCode is "MISSION" ? "مأموریت" : "مرخصی";
                else if (!isWorkday) status = day.IsHoliday ? "تعطیل" : "غیرکاری";
                else if (firstIn == null && lastOut == null) status = hourlyLeaveMinutes > 0 ? "مرخصی" : "غایب";
                else if (late > 0) status = "تأخیر";
                else if (early > 0) status = "تعجیل خروج";
                else status = "حاضر";

                if (!existing.TryGetValue((person.Id, day.Date), out var row))
                {
                    row = new HrmAttDaily { PersonId = person.Id, WorkDate = day.Date };
                    db.HrmAttDailies.Add(row);
                    existing[(person.Id, day.Date)] = row;
                }

                var notes = new List<string>();
                if (fullLeave != null && !string.IsNullOrWhiteSpace(fullLeave.Reason)) notes.Add(fullLeave.Reason);
                foreach (var hl in hourlyLeaves)
                    notes.Add($"مرخصی ساعتی {hl.FromTime}-{hl.ToTime} ({hl.DurationMinutes} دقیقه)");
                if (hasPendingGeo)
                    notes.Add("تردد خارج از محدوده (در انتظار تأیید مدیر)");
                var combinedNote = notes.Count > 0 ? string.Join(" · ", notes) : null;
                if (combinedNote?.Length > 200) combinedNote = combinedNote[..200];

                row.ShiftId = shift?.Id;
                row.Status = status;
                row.FirstIn = firstIn;
                row.LastOut = lastOut;
                row.WorkedMinutes = worked;
                row.LateMinutes = late;
                row.EarlyLeaveMinutes = early;
                row.OvertimeMinutes = overtime;
                row.BreakMinutes = breakMinutes;
                row.LeaveTypeCode = fullLeave?.LeaveTypeCode ?? hourlyLeaves.FirstOrDefault()?.LeaveTypeCode;
                row.IsHoliday = !isWorkday;
                row.Note = combinedNote;
                touched++;
            }
        }

        await db.SaveChangesAsync(ct);
        return touched;
    }

    /// <summary>بازمحاسبهٔ روز و سپس ماه همان تاریخ — تا ردیف‌های Hrm_ATT_Monthly که حقوق از آن‌ها می‌خواند از تردد/اصلاح ناگهانی بی‌خبر نمانند.</summary>
    public static async Task RebuildDayAndMonthAsync(HrmDbContext db, string date,
        CancellationToken ct = default)
    {
        date = HrWorkCalendarService.NormalizeRange(date, date).From;
        await RebuildDailyAsync(db, date, date, ct);
        await RebuildMonthlyAsync(db, short.Parse(date.Substring(0, 4)), byte.Parse(date.Substring(5, 2)), ct);
    }

    /// <summary>بازمحاسبهٔ بازه و سپس ماه‌های مشمول بازه — برای اصلاحات مرخصیِ چندماهه.</summary>
    public static async Task RebuildRangeAndMonthsAsync(HrmDbContext db, string fromDate, string toDate,
        CancellationToken ct = default)
    {
        (fromDate, toDate) = HrWorkCalendarService.NormalizeRange(fromDate, toDate);
        await RebuildDailyAsync(db, fromDate, toDate, ct);
        // Iterate Persian months, not Gregorian month starts (which can skip boundary months).
        var y = short.Parse(fromDate[..4]);
        var m = byte.Parse(fromDate.Substring(5, 2));
        var lastYear = short.Parse(toDate[..4]);
        var lastMonth = byte.Parse(toDate.Substring(5, 2));
        while (y < lastYear || (y == lastYear && m <= lastMonth))
        {
            await RebuildMonthlyAsync(db, y, m, ct);
            if (m == 12) { y++; m = 1; } else m++;
        }
    }

    /// <summary>جمع ماهانه از کارکرد روزانه — همان اعدادی که فاز ۴ برای حقوق می‌خواند.</summary>
    public static async Task<int> RebuildMonthlyAsync(HrmDbContext db, short year, byte monthNo,
        CancellationToken ct = default)
    {
        var prefix = $"{year}/{monthNo:00}/";
        var dailies = await db.HrmAttDailies.AsNoTracking()
            .Where(x => x.WorkDate.StartsWith(prefix))
            .ToListAsync(ct);
        if (dailies.Count == 0) return 0;

        var existing = await db.HrmAttMonthlies
            .Where(x => x.Year == year && x.MonthNo == monthNo)
            .ToDictionaryAsync(x => x.PersonId, ct);

        var count = 0;
        foreach (var group in dailies.GroupBy(x => x.PersonId))
        {
            var rows = group.ToList();
            if (!existing.TryGetValue(group.Key, out var m))
            {
                m = new HrmAttMonthly { PersonId = group.Key, Year = year, MonthNo = monthNo };
                db.HrmAttMonthlies.Add(m);
                existing[group.Key] = m;
            }

            var workDays = rows.Count(r => !r.IsHoliday);
            m.WorkDays = workDays;
            m.PresentDays = rows.Count(r => r.Status is "حاضر" or "تأخیر" or "تعجیل خروج");
            m.AbsentDays = rows.Count(r => r.Status == "غایب");
            m.LeaveDays = rows.Count(r => r.Status == "مرخصی");
            m.MissionDays = rows.Count(r => r.Status == "مأموریت");
            m.LateMinutes = rows.Sum(r => r.LateMinutes);
            m.EarlyLeaveMinutes = rows.Sum(r => r.EarlyLeaveMinutes);
            m.OvertimeMinutes = rows.Sum(r => r.OvertimeMinutes);
            m.PayableMinutes = rows.Sum(r => r.WorkedMinutes);
            m.CalcAt = DateTime.UtcNow;
            m.Status = "محاسبه‌شده";
            count++;
        }

        await db.SaveChangesAsync(ct);
        return count;
    }

    /// <summary>Shared month shape; it never reads retired branch calendars.</summary>
    public sealed record SharedMonthShape(short Year, byte MonthNo, int WorkDays, int Holidays);

    public static async Task<SharedMonthShape> MonthShapeAsync(HrmDbContext db, short year,
        byte monthNo, CancellationToken ct = default)
    {
        var first = $"{year:0000}/{monthNo:00}/01";
        var end = HrmPersianCalendar.MonthEndDate(year, monthNo);
        var calendar = await HrWorkCalendarService.CalculateAsync(db, first, end ?? "", ct);
        return new SharedMonthShape(year, monthNo, calendar.WorkDays,
            calendar.Days.Count(d => !d.IsWorkday));
    }
}
