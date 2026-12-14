using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Inventory.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// فاز ۳ منابع انسانی — حضور، شیفت و کارکرد (جدول‌های Hrm_ATT_*).
/// همهٔ اعداد از موتور <see cref="HrmAttendanceEngine"/> می‌آیند: تردد خام → کارکرد روزانه → جمع ماهانه.
/// </summary>
[ApiController]
[Route("api/hrm/[controller]")]
public class HrAttendanceController : HrmControllerBase
{
    private static short DefaultYear => HrmPersianCalendar.CurrentYear();
    private static byte DefaultMonth => HrmPersianCalendar.CurrentMonth();
    public HrAttendanceController(HrmDbContext db, AppDbContext rbacDb) : base(db, rbacDb) { }

    /// <summary>نوشتن در حضور و غیاب: مجوز ماژول «منابع انسانی اصلی» یا ماژول قدیمی حضور (FaAtt)</summary>
    private Task<IActionResult?> DenyWriteAsync(string action) => DenyHrmWriteAsync("Attendance", action);

    private static string? Cl(string? v, int max)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var t = v.Trim();
        return t.Length <= max ? t : t[..max];
    }

    /// <summary>شمارهٔ روز را از انتهای تاریخ «yyyy/MM/dd» می‌خواند؛ برای تاریخ نامعتبر ۰ برمی‌گرداند.</summary>
    private static int DayOf(string? workDate)
    {
        if (string.IsNullOrWhiteSpace(workDate)) return 0;
        var tail = workDate[(workDate.LastIndexOf('/') + 1)..];
        return int.TryParse(tail, out var d) && d is >= 1 and <= 31 ? d : 0;
    }

    private static string Req(string? v, string label)
        => string.IsNullOrWhiteSpace(v) ? throw new ArgumentException($"{label} الزامی است.") : v.Trim();

    /// <summary>ساعت باید قالب HH:MM و بین 00:00 و 23:59 باشد</summary>
    private static bool ValidTime(string? t)
        => !string.IsNullOrWhiteSpace(t) && TimeOnly.TryParseExact(t.Trim(), "HH:mm", out _);

    private static bool DateLe(string a, string b) => string.CompareOrdinal(a, b) <= 0;

    private static string? BadRequestMsg(string msg) => msg;

    /// <summary>ستون‌های روزهای ماه شمسی بدون وابستگی به تقویم سراسری.</summary>
    private static List<object> MonthDayColumns(short year, byte monthNo)
    {
        var columns = new List<object>();
        var first = HrmPersianCalendar.Parse($"{year:0000}/{monthNo:00}/01");
        if (first == null) return columns;
        for (var d = first.Value.Date; ; d = d.AddDays(1))
        {
            var f = HrmPersianCalendar.Format(d);
            if (!f.StartsWith($"{year:0000}/{monthNo:00}/", StringComparison.Ordinal)) break;
            var wd = (byte)(((int)d.DayOfWeek + 1) % 7);
            columns.Add(new { day = int.Parse(f[8..10]), weekDay = wd, isHoliday = false, label = f[8..10] });
        }
        return columns;
    }

    // ------------------------------------------------------------------ خلاصه
    [HttpGet("summary")]
    public async Task<IActionResult> Summary([FromQuery] string? date, CancellationToken ct)
    {
        var monthPrefix = $"{DefaultYear}/{DefaultMonth:00}/";
        var all = await _db.HrmAttDailies.AsNoTracking()
            .Where(x => x.WorkDate.StartsWith(monthPrefix)).ToListAsync(ct);
        if (all.Count == 0) return Ok(new { hasData = false });

        var lastDate = all.Max(x => x.WorkDate)!;
        var day = string.IsNullOrWhiteSpace(date) ? lastDate : date!;
        var today = all.Where(x => x.WorkDate == day).ToList();

        var monthly = await _db.HrmAttMonthlies.AsNoTracking()
            .Where(m => m.Year == DefaultYear && m.MonthNo == DefaultMonth).ToListAsync(ct);

        var byStatus = today.GroupBy(x => x.Status)
            .Select(g => new { status = g.Key, count = g.Count() }).ToList();

        return Ok(new
        {
            hasData = true,
            date = day,
            persons = today.Count,
            present = today.Count(x => x.Status is "حاضر" or "تأخیر" or "تعجیل خروج"),
            late = today.Count(x => x.Status == "تأخیر"),
            absent = today.Count(x => x.Status == "غایب"),
            onLeave = today.Count(x => x.Status == "مرخصی"),
            onMission = today.Count(x => x.Status == "مأموریت"),
            workedHours = Math.Round(today.Sum(x => x.WorkedMinutes) / 60.0, 1),
            lateMinutes = today.Sum(x => x.LateMinutes),
            overtimeHours = Math.Round(today.Sum(x => x.OvertimeMinutes) / 60.0, 1),
            byStatus,
            month = new
            {
                workDays = monthly.FirstOrDefault()?.WorkDays ?? 0,
                payableHours = Math.Round(monthly.Sum(m => m.PayableMinutes) / 60.0, 1),
                overtimeHours = Math.Round(monthly.Sum(m => m.OvertimeMinutes) / 60.0, 1),
                absentDays = monthly.Sum(m => m.AbsentDays),
                leaveDays = monthly.Sum(m => m.LeaveDays),
                computedRows = monthly.Count
            },
            sparkline = Enumerable.Range(1, 30).Select(d =>
            {
                var key = $"{DefaultYear}/{DefaultMonth:00}/{d:00}";
                var rows = all.Where(x => x.WorkDate == key).ToList();
                return new { day = d, present = rows.Count(x => x.Status is "حاضر" or "تأخیر" or "تعجیل خروج") };
            }).ToList()
        });
    }

    // ------------------------------------------------------------------ تابلوی امروز
    [HttpGet("board")]
    public async Task<IActionResult> Board([FromQuery] string? date, [FromQuery] int? unitId,
        [FromQuery] string? status, CancellationToken ct)
    {
        // آخرین اشتغال هر پرسنل با GroupBy/Max (بدون CROSS APPLY تا روی SQLite هم اجرا شود)
        var latestEmployment = _db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(e => e.PersonId)
            .Select(g => new { PersonId = g.Key, MaxId = g.Max(x => x.Id) });

        var rows = await (
            from d in _db.HrmAttDailies.AsNoTracking()
            join p in _db.HrmEmpPersons.AsNoTracking() on d.PersonId equals p.Id
            join l in latestEmployment on p.Id equals l.PersonId into gl
            from l in gl.DefaultIfEmpty()
            join e0 in _db.HrmEmpEmployments.AsNoTracking() on l.MaxId equals e0.Id into ge
            from e in ge.DefaultIfEmpty()
            join u in _db.HrmBaseOrgUnits.AsNoTracking() on e.OrgUnitId equals u.Id into gu
            from u in gu.DefaultIfEmpty()
            select new
            {
                d.PersonId, d.WorkDate, d.Status, d.FirstIn, d.LastOut, d.WorkedMinutes,
                d.LateMinutes, d.OvertimeMinutes, p.PersonnelCode, p.FirstName, p.LastName,
                unitName = u == null ? null : u.Name, unitId = e == null ? (int?)null : e.OrgUnitId
            }).ToListAsync(ct);

        var lastDate = rows.Count == 0 ? "" : rows.Max(x => x.WorkDate)!;
        var day = string.IsNullOrWhiteSpace(date) ? lastDate : date!;
        var q = rows.Where(x => x.WorkDate == day);
        if (unitId is > 0) q = q.Where(x => x.unitId == unitId);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);

        return Ok(new
        {
            date = day,
            count = q.Count(),
            rows = q.OrderBy(x => x.PersonnelCode).Select(x => new
            {
                x.PersonId, x.PersonnelCode, x.FirstName, x.LastName, x.unitName, x.Status,
                x.FirstIn, x.LastOut, x.WorkedMinutes, x.LateMinutes, x.OvertimeMinutes
            })
        });
    }

    // ------------------------------------------------------------------ ماتریس ماه (نقشهٔ حرارتی)
    [HttpGet("matrix")]
    public async Task<IActionResult> Matrix([FromQuery] short year, [FromQuery] byte month,
        [FromQuery] int? unitId, CancellationToken ct)
    {
        // آخرین اشتغال هر پرسنل با GroupBy/Max (بدون CROSS APPLY تا روی SQLite هم اجرا شود)
        var latestEmployment = _db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(e => e.PersonId)
            .Select(g => new { PersonId = g.Key, MaxId = g.Max(x => x.Id) });

        if (year == 0) year = DefaultYear;
        if (month == 0) month = DefaultMonth;
        var prefix = $"{year}/{month:00}/";

        var dailies = await (
            from d in _db.HrmAttDailies.AsNoTracking()
            join p in _db.HrmEmpPersons.AsNoTracking() on d.PersonId equals p.Id
            join l in latestEmployment on p.Id equals l.PersonId into gl
            from l in gl.DefaultIfEmpty()
            join e0 in _db.HrmEmpEmployments.AsNoTracking() on l.MaxId equals e0.Id into ge
            from e in ge.DefaultIfEmpty()
            join u in _db.HrmBaseOrgUnits.AsNoTracking() on e.OrgUnitId equals u.Id into gu
            from u in gu.DefaultIfEmpty()
            where d.WorkDate.StartsWith(prefix)
            select new
            {
                d.PersonId, d.WorkDate, d.Status, d.WorkedMinutes, d.LateMinutes, d.OvertimeMinutes,
                p.PersonnelCode, p.FirstName, p.LastName,
                unitName = u == null ? null : u.Name, unitId = e == null ? (int?)null : e.OrgUnitId
            }).ToListAsync(ct);

        if (unitId is > 0) dailies = dailies.Where(x => x.unitId == unitId).ToList();

        // تاریخ بدفرمت (مثلاً روز بدون صفر ابتدایی) نباید کل نقشهٔ حرارتی را از کار بیندازد؛ چنین ردیف‌هایی نادیده گرفته می‌شوند.
        dailies = dailies.Where(x => DayOf(x.WorkDate) > 0).ToList();

        var persons = dailies.GroupBy(x => new { x.PersonId, x.PersonnelCode, x.FirstName, x.LastName, x.unitName })
            .Select(g => new
            {
                personId = g.Key.PersonId,
                code = g.Key.PersonnelCode,
                name = $"{g.Key.FirstName} {g.Key.LastName}",
                unit = g.Key.unitName,
                present = g.Count(x => x.Status is "حاضر" or "تأخیر" or "تعجیل خروج"),
                absent = g.Count(x => x.Status == "غایب"),
                lateMinutes = g.Sum(x => x.LateMinutes),
                overtimeMinutes = g.Sum(x => x.OvertimeMinutes),
                cells = g.OrderBy(x => x.WorkDate).Select(x => new
                {
                    day = DayOf(x.WorkDate),
                    x.Status,
                    x.WorkedMinutes,
                    x.LateMinutes
                })
            }).OrderBy(x => x.code).ToList();

        return Ok(new
        {
            year, month,
            // ستون‌های روز از تقویم خود دات‌نت ساخته می‌شوند؛ تعطیلیِ ستون مشترک برای همهٔ شعب معنا ندارد،
            // پس isHoliday ستونی همیشه false است و تعطیلی واقعی هر شخص در سلول‌های تقویم شعبهٔ او نمایش داده می‌شود.
            days = MonthDayColumns(year, month),
            persons,
            totals = new
            {
                present = persons.Sum(p => p.present),
                absent = persons.Sum(p => p.absent),
                lateMinutes = persons.Sum(p => p.lateMinutes),
                overtimeMinutes = persons.Sum(p => p.overtimeMinutes)
            }
        });
    }

    // ------------------------------------------------------------------ کارکرد ماهانه
    [HttpGet("monthly")]
    public async Task<IActionResult> Monthly([FromQuery] short year, [FromQuery] byte month,
        [FromQuery] int? unitId, CancellationToken ct)
    {
        // آخرین اشتغال هر پرسنل با GroupBy/Max (بدون CROSS APPLY تا روی SQLite هم اجرا شود)
        var latestEmployment = _db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(e => e.PersonId)
            .Select(g => new { PersonId = g.Key, MaxId = g.Max(x => x.Id) });

        if (year == 0) year = DefaultYear;
        if (month == 0) month = DefaultMonth;

        var rows = await (
            from m in _db.HrmAttMonthlies.AsNoTracking()
            where m.Year == year && m.MonthNo == month
            join p in _db.HrmEmpPersons.AsNoTracking() on m.PersonId equals p.Id
            join l in latestEmployment on p.Id equals l.PersonId into gl
            from l in gl.DefaultIfEmpty()
            join e0 in _db.HrmEmpEmployments.AsNoTracking() on l.MaxId equals e0.Id into ge
            from e in ge.DefaultIfEmpty()
            join u in _db.HrmBaseOrgUnits.AsNoTracking() on e.OrgUnitId equals u.Id into gu
            from u in gu.DefaultIfEmpty()
            select new
            {
                m.PersonId, m.WorkDays, m.PresentDays, m.AbsentDays, m.LeaveDays, m.MissionDays,
                m.LateMinutes, m.EarlyLeaveMinutes, m.OvertimeMinutes, m.PayableMinutes, m.Status,
                p.PersonnelCode, p.FirstName, p.LastName,
                unitName = u == null ? null : u.Name, unitId = e == null ? (int?)null : e.OrgUnitId,
                baseSalary = e == null ? (decimal?)null : e.BaseSalary
            }).ToListAsync(ct);

        if (unitId is > 0) rows = rows.Where(x => x.unitId == unitId).ToList();

        return Ok(new
        {
            year, month,
            count = rows.Count,
            rows = rows.OrderBy(x => x.PersonnelCode).Select(x => new
            {
                x.PersonId, x.PersonnelCode, x.FirstName, x.LastName, x.unitName,
                x.WorkDays, x.PresentDays, x.AbsentDays, x.LeaveDays, x.MissionDays,
                x.LateMinutes, x.EarlyLeaveMinutes, x.OvertimeMinutes,
                payableHours = Math.Round(x.PayableMinutes / 60.0, 1),
                overtimeHours = Math.Round(x.OvertimeMinutes / 60.0, 1),
                x.Status, x.baseSalary
            })
        });
    }

    /// <summary>
    /// فهرست قالب‌های خروجی کارکرد — تا UI بدون hard-code همین فهرست را نشان دهد.
    /// </summary>
    [HttpGet("monthly/export-formats")]
    public IActionResult MonthlyExportFormats()
        => Ok(HrAttendanceExportService.Formats.Select(f => new
        {
            f.Code, f.Title, f.Description
        }));

    /// <summary>
    /// خروجی کارکرد ماهانه در یکی از پنج قالب: full | payroll | bonus | summary | bank.
    /// <paramref name="asCsv"/> = true ⇒ CSV فارسی، در غیر این صورت Excel واقعی (.xlsx راست‌به‌چپ).
    /// </summary>
    [HttpGet("monthly/export")]
    public async Task<IActionResult> MonthlyExport([FromQuery] short year, [FromQuery] byte month,
        [FromQuery] int? unitId, [FromQuery] string format = "full", [FromQuery] bool asCsv = false,
        CancellationToken ct = default)
    {
        if (year == 0) year = DefaultYear;
        if (month == 0) month = DefaultMonth;

        var code = HrAttendanceExportService.Formats.Any(f => f.Code == format) ? format : "full";

        // همان کوئری صفحهٔ کارکرد تا خروجی دقیقاً با چیزی که کاربر می‌بیند یکی باشد
        var latestEmployment = _db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(e => e.PersonId)
            .Select(g => new { PersonId = g.Key, MaxId = g.Max(x => x.Id) });

        var rows = await (
            from m in _db.HrmAttMonthlies.AsNoTracking()
            where m.Year == year && m.MonthNo == month
            join p in _db.HrmEmpPersons.AsNoTracking() on m.PersonId equals p.Id
            join l in latestEmployment on p.Id equals l.PersonId into gl
            from l in gl.DefaultIfEmpty()
            join e0 in _db.HrmEmpEmployments.AsNoTracking() on l.MaxId equals e0.Id into ge
            from e in ge.DefaultIfEmpty()
            join u in _db.HrmBaseOrgUnits.AsNoTracking() on e.OrgUnitId equals u.Id into gu
            from u in gu.DefaultIfEmpty()
            select new
            {
                m.PersonId, m.WorkDays, m.PresentDays, m.AbsentDays, m.LeaveDays, m.MissionDays,
                m.LateMinutes, m.EarlyLeaveMinutes, m.OvertimeMinutes, m.PayableMinutes, m.Status,
                p.PersonnelCode, p.FirstName, p.LastName,
                unitName = u == null ? null : u.Name, unitId = e == null ? (int?)null : e.OrgUnitId,
                baseSalary = e == null ? (decimal?)null : e.BaseSalary
            }).ToListAsync(ct);

        if (unitId is > 0) rows = rows.Where(x => x.unitId == unitId).ToList();

        var model = rows.Select(x => new HrAttendanceExportService.Row(
            x.PersonId, x.PersonnelCode, x.FirstName, x.LastName, x.unitName,
            x.WorkDays, x.PresentDays, x.AbsentDays, x.LeaveDays, x.MissionDays,
            x.LateMinutes, x.EarlyLeaveMinutes, x.OvertimeMinutes,
            Math.Round(x.PayableMinutes / 60.0, 1), x.Status, x.baseSalary)).ToList();

        var bytes = HrAttendanceExportService.Build(code, model, year, month, asCsv);
        var fileName = HrAttendanceExportService.FileName(code, year, month, asCsv);
        var mime = asCsv
            ? "text/csv; charset=utf-8"
            : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        return File(bytes, mime, fileName);
    }

    // ------------------------------------------------------------------ پروندهٔ حضور یک نفر
    [HttpGet("person/{id:int}")]
    public async Task<IActionResult> PersonMonth(int id, [FromQuery] short year, [FromQuery] byte month,
        CancellationToken ct)
    {
        if (year == 0) year = DefaultYear;
        if (month == 0) month = DefaultMonth;
        var prefix = $"{year}/{month:00}/";

        var person = await _db.HrmEmpPersons.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new { x.Id, x.PersonnelCode, x.FirstName, x.LastName }).FirstOrDefaultAsync(ct);
        if (person == null) return NotFound();

        var dailies = await _db.HrmAttDailies.AsNoTracking()
            .Where(x => x.PersonId == id && x.WorkDate.StartsWith(prefix))
            .OrderBy(x => x.WorkDate).ToListAsync(ct);
        var punches = await _db.HrmAttPunches.AsNoTracking()
            .Where(x => x.PersonId == id && x.WorkDate.StartsWith(prefix))
            .OrderBy(x => x.WorkDate).ThenBy(x => x.PunchTime).ToListAsync(ct);
        var monthly = await _db.HrmAttMonthlies.AsNoTracking()
            .FirstOrDefaultAsync(x => x.PersonId == id && x.Year == year && x.MonthNo == month, ct);
        var assignment = await _db.HrmAttAssignments.AsNoTracking()
            .Where(x => x.PersonId == id).OrderByDescending(x => x.FromDate).FirstOrDefaultAsync(ct);
        var shift = assignment == null ? null
            : await _db.HrmAttShifts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == assignment.ShiftId, ct);
        var balance = await _db.HrmAttLeaveBalances.AsNoTracking()
            .Where(x => x.PersonId == id && x.Year == year).ToListAsync(ct);

        return Ok(new
        {
            person,
            shift,
            monthly,
            balances = balance,
            dailies = dailies.Select(d => new
            {
                d.WorkDate, d.Status, d.FirstIn, d.LastOut, d.WorkedMinutes,
                d.LateMinutes, d.EarlyLeaveMinutes, d.OvertimeMinutes, d.LeaveTypeCode, d.IsHoliday
            }),
            punches = punches.Select(p => new { p.Id, p.WorkDate, p.PunchTime, p.Kind, p.Source, p.IsManual, p.Note })
        });
    }

    // ------------------------------------------------------------------ مراجع کمکی
    [HttpGet("shifts")]
    public async Task<IActionResult> Shifts(CancellationToken ct) => Ok(new
    {
        shifts = await _db.HrmAttShifts.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct),
        liveCounts = await _db.HrmAttAssignments.AsNoTracking()
            .GroupBy(a => a.ShiftId).Select(g => new { shiftId = g.Key, count = g.Count() }).ToListAsync(ct),
        leaveTypes = await _db.HrmAttLeaveTypes.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct),
        days = await _db.HrmAttShiftDays.AsNoTracking().OrderBy(x => x.ShiftId).ThenBy(x => x.WeekDay).ToListAsync(ct),
        assignments = await _db.HrmAttAssignments.AsNoTracking().OrderBy(x => x.PersonId).ToListAsync(ct)
    });

    [HttpGet("leave-requests")]
    public async Task<IActionResult> LeaveRequests([FromQuery] string? status, CancellationToken ct)
    {
        var q = from l in _db.HrmAttLeaveRequests.AsNoTracking()
                join p in _db.HrmEmpPersons.AsNoTracking() on l.PersonId equals p.Id
                select new
                {
                    l.Id, l.PersonId, l.LeaveTypeCode, l.FromDate, l.ToDate, l.Days,
                    l.IsHourly, l.FromTime, l.ToTime, l.DurationMinutes,
                    l.Reason, l.Status, l.ApproverName, p.PersonnelCode, p.FirstName, p.LastName
                };
        var rows = await q.ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(status)) rows = rows.Where(x => x.Status == status).ToList();
        return Ok(rows.OrderByDescending(x => x.FromDate).ThenByDescending(x => x.Id));
    }

    [HttpGet("exceptions")]
    public async Task<IActionResult> Exceptions([FromQuery] string? status, CancellationToken ct)
    {
        var q = from e in _db.HrmAttExceptions.AsNoTracking()
                join p in _db.HrmEmpPersons.AsNoTracking() on e.PersonId equals p.Id
                select new
                {
                    e.Id, e.PersonId, e.WorkDate, e.Kind, e.RequestedIn, e.RequestedOut, e.Reason,
                    e.Status, e.ApproverName, e.ActionDate, p.PersonnelCode, p.FirstName, p.LastName
                };
        var rows = await q.ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(status)) rows = rows.Where(x => x.Status == status).ToList();
        return Ok(rows.OrderBy(x => x.WorkDate));
    }

    // ------------------------------------------------------------------ نوشتاری
    public sealed record RebuildInput(short Year, byte Month);

    /// <summary>محاسبهٔ کامل ماه: تردد → کارکرد روزانه → جمع ماهانه.</summary>
    [HttpPost("rebuild")]
    public async Task<IActionResult> Rebuild([FromBody] RebuildInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var year = input.Year == 0 ? DefaultYear : input.Year;
        var month = input.Month == 0 ? DefaultMonth : input.Month;
        if (year is < 1200 or > 1600 || month is < 1 or > 12)
            return BadRequest(new { message = "سال و ماه شمسی معتبر الزامی است." });
        var monthEnd = HrmPersianCalendar.MonthEndDate(year, month);
        if (monthEnd == null) return BadRequest(new { message = "سال و ماه شمسی معتبر الزامی است." });
        try
        {
            var calendar = await HrmAttendanceEngine.MonthShapeAsync(_db, year, month, ct);
            var daily = await HrmAttendanceEngine.RebuildDailyAsync(_db,
                $"{year}/{month:00}/01", monthEnd, ct);
            var monthly = await HrmAttendanceEngine.RebuildMonthlyAsync(_db, year, month, ct);
            return Ok(new { year, month, dailyRows = daily, monthlyRows = monthly, rebuiltTo = monthEnd, calendar });
        }
        catch (HrWorkCalendarService.WorkCalendarNotConfiguredException ex)
        {
            return CalendarConflict(ex);
        }
    }

    public sealed record PunchInput(int PersonId, string WorkDate, string PunchTime, string Kind, string? Note);

    /// <summary>ثبت تردد دستی — بعد از ثبت، کارکرد همان روز بازمحاسبه می‌شود.</summary>
    [HttpPost("punches")]
    public async Task<IActionResult> AddPunch([FromBody] PunchInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.PersonId <= 0 || string.IsNullOrWhiteSpace(input.WorkDate) || string.IsNullOrWhiteSpace(input.PunchTime))
            return BadRequest(new { message = "پرسنل، تاریخ و ساعت الزامی است." });
        if (input.WorkDate.Trim().Length != 10)
            return BadRequest(new { message = "تاریخ باید به قالب ۱۴۰۵/۰۹/۰۱ باشد." });
        if (!ValidTime(input.PunchTime))
            return BadRequest(new { message = "ساعت تردد باید قالب HH:MM باشد (مثال 08:15)." });
        if (!await PersonExistsAsync(input.PersonId, ct))
            return NotFound(new { message = "پرسنل پیدا نشد." });

        var kind = input.Kind == "خروج" ? "خروج" : "ورود";
        var punchTime = input.PunchTime!.Trim();
        if (await CalendarNotReadyAsync(new[] { input.PersonId }, input.WorkDate, input.WorkDate, ct) is { } cal) return cal;
        if (await _db.HrmAttPunches.AnyAsync(x => x.PersonId == input.PersonId && x.WorkDate == input.WorkDate
                && x.PunchTime == punchTime && x.Kind == kind, ct))
            return Conflict(new { message = "این تردد (همان تاریخ/ساعت/نوع) قبلاً ثبت شده است." });

        _db.HrmAttPunches.Add(new HrmAttPunch
        {
            PersonId = input.PersonId, WorkDate = input.WorkDate, PunchTime = punchTime,
            Kind = kind, Source = "دستی", IsManual = true, Note = Cl(input.Note, 200)
        });
        await db_SaveAsync(ct);
        try { await HrmAttendanceEngine.RebuildDayAndMonthAsync(_db, input.WorkDate, ct); }
        catch (HrWorkCalendarService.WorkCalendarNotConfiguredException ex) { return CalendarConflict(ex); }
        return StatusCode(StatusCodes.Status201Created, new { input.PersonId, input.WorkDate, input.PunchTime, kind });
    }

    /// <summary>تأیید اصلاح تردد — تردد درخواستی ثبت و روز بازمحاسبه می‌شود.</summary>
    [HttpPost("exceptions/{id:int}/approve")]
    public async Task<IActionResult> ApproveException(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var ex = await _db.HrmAttExceptions.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (ex == null) return NotFound();
        if (ex.Status == "تأیید") return Conflict(new { message = "این درخواست قبلاً تأیید شده است." });
        if (await CalendarNotReadyAsync(new[] { ex.PersonId }, ex.WorkDate, ex.WorkDate, ct) is { } cal) return cal;

        if (!string.IsNullOrWhiteSpace(ex.RequestedIn))
            _db.HrmAttPunches.Add(new HrmAttPunch
            {
                PersonId = ex.PersonId, WorkDate = ex.WorkDate, PunchTime = ex.RequestedIn!,
                Kind = "ورود", Source = "اصلاح تردد", IsManual = true, Note = ex.Kind
            });
        if (!string.IsNullOrWhiteSpace(ex.RequestedOut))
            _db.HrmAttPunches.Add(new HrmAttPunch
            {
                PersonId = ex.PersonId, WorkDate = ex.WorkDate, PunchTime = ex.RequestedOut!,
                Kind = "خروج", Source = "اصلاح تردد", IsManual = true, Note = ex.Kind
            });

        ex.Status = "تأیید";
        ex.ApproverName = User?.Identity?.Name ?? "مدیر منابع انسانی";
        ex.ActionDate = ex.WorkDate;
        await db_SaveAsync(ct);
        try { await HrmAttendanceEngine.RebuildDayAndMonthAsync(_db, ex.WorkDate, ct); }
        catch (HrWorkCalendarService.WorkCalendarNotConfiguredException ex2) { return CalendarConflict(ex2); }
        return Ok(new { ex.Id, ex.Status, ex.WorkDate });
    }


    // ==================================================================
    // ورود دادهٔ فاز ۳: شیفت، روزهای هفته، تخصیص شیفت، انواع مرخصی،
    // درخواست مرخصی/مأموریت، اصلاح تردد، ویرایش و حذف تردد
    // ==================================================================

    /// <summary>فهرست کوتاه پرسنل فعال برای انتخابگرهای فرم</summary>
    [HttpGet("persons")]
    public async Task<IActionResult> Persons(CancellationToken ct)
        => Ok(await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive)
            .OrderBy(p => p.PersonnelCode)
            .Select(p => new { p.Id, p.PersonnelCode, p.FirstName, p.LastName }).ToListAsync(ct));

    private Task<bool> PersonExistsAsync(int personId, CancellationToken ct)
        => _db.HrmEmpPersons.AnyAsync(x => x.Id == personId, ct);

    // ------------------------------------------------------------------ شیفت
    public sealed record ShiftInput(string? Code, string? Title, string? Kind, string? StartTime, string? EndTime,
        int BreakMinutes, int GraceInMinutes, int GraceOutMinutes, decimal OvertimeFactor, decimal NightFactor,
        string? ColorHex, bool IsActive);

    private static string? ShiftError(ShiftInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Code) || string.IsNullOrWhiteSpace(i.Title))
            return "کد و عنوان شیفت الزامی است.";
        if (!ValidTime(i.StartTime) || !ValidTime(i.EndTime))
            return "ساعت شروع و پایان باید قالب HH:MM باشند.";
        if (i.BreakMinutes is < 0 or > 180) return "استراحت باید بین ۰ تا ۱۸۰ دقیقه باشد.";
        if (i.GraceInMinutes is < 0 or > 120 || i.GraceOutMinutes is < 0 or > 120)
            return "مهلت تأخیر/تعجیل باید بین ۰ تا ۱۲۰ دقیقه باشد.";
        // ۰ یعنی «ارسال نشده» و بعداً ۱ می‌شود؛ ولی ضریب بین ۰ و ۱ بی‌معناست.
        if (i.OvertimeFactor < 0 || i.NightFactor < 0
            || (i.OvertimeFactor > 0 && i.OvertimeFactor < 1)
            || (i.NightFactor > 0 && i.NightFactor < 1))
            return "ضریب اضافه‌کاری و شب نمی‌تواند کمتر از ۱ باشد.";
        return null;
    }

    [HttpPost("shifts")]
    public async Task<IActionResult> AddShift([FromBody] ShiftInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (ShiftError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim().ToUpperInvariant();
        if (await _db.HrmAttShifts.AnyAsync(x => x.Code == code, ct))
            return Conflict(new { message = "شیفتی با این کد قبلاً ثبت شده است." });

        var shift = new HrmAttShift
        {
            Code = Cl(code, 20)!, Title = Cl(input.Title, 60)!, Kind = Cl(input.Kind, 30) ?? "ثابت",
            StartTime = input.StartTime!.Trim(), EndTime = input.EndTime!.Trim(),
            BreakMinutes = input.BreakMinutes, GraceInMinutes = input.GraceInMinutes,
            GraceOutMinutes = input.GraceOutMinutes,
            // ضریب ۰ یعنی «ارسال نشده» → پیش‌فرض ۱ (ضریب کمتر از ۱ بی‌معناست)
            OvertimeFactor = input.OvertimeFactor <= 0 ? 1m : input.OvertimeFactor,
            NightFactor = input.NightFactor <= 0 ? 1m : input.NightFactor,
            ColorHex = Cl(input.ColorHex, 8), IsActive = input.IsActive
        };
        _db.HrmAttShifts.Add(shift);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { shift.Id, shift.Code });
    }

    [HttpPut("shifts/{id:int}")]
    public async Task<IActionResult> UpdateShift(int id, [FromBody] ShiftInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (ShiftError(input) is { } err) return BadRequest(new { message = err });
        var shift = await _db.HrmAttShifts.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (shift == null) return NotFound();
        var code = input.Code!.Trim().ToUpperInvariant();
        if (await _db.HrmAttShifts.AnyAsync(x => x.Id != id && x.Code == code, ct))
            return Conflict(new { message = "کد شیفت تکراری است." });

        shift.Code = Cl(code, 20)!;
        shift.Title = Cl(input.Title, 60)!;
        shift.Kind = Cl(input.Kind, 30) ?? shift.Kind;
        shift.StartTime = input.StartTime!.Trim();
        shift.EndTime = input.EndTime!.Trim();
        shift.BreakMinutes = input.BreakMinutes;
        shift.GraceInMinutes = input.GraceInMinutes;
        shift.GraceOutMinutes = input.GraceOutMinutes;
        shift.OvertimeFactor = input.OvertimeFactor <= 0 ? 1m : input.OvertimeFactor;
        shift.NightFactor = input.NightFactor <= 0 ? 1m : input.NightFactor;
        shift.ColorHex = Cl(input.ColorHex, 8);
        shift.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { shift.Id });
    }

    [HttpDelete("shifts/{id:int}")]
    public async Task<IActionResult> DeleteShift(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var shift = await _db.HrmAttShifts.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (shift == null) return NotFound();
        if (await _db.HrmAttAssignments.AnyAsync(x => x.ShiftId == id, ct))
            return Conflict(new { message = "این شیفت به پرسنل تخصیص یافته است؛ ابتدا تخصیص‌ها را حذف کنید." });

        var days = await _db.HrmAttShiftDays.Where(x => x.ShiftId == id).ToListAsync(ct);
        if (days.Count > 0) _db.HrmAttShiftDays.RemoveRange(days);
        _db.HrmAttShifts.Remove(shift);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    public sealed record ShiftDayInput(byte WeekDay, bool IsWorkday, string? StartTime, string? EndTime, int BreakMinutes);

    /// <summary>جایگزینی کامل روزهای هفتهٔ شیفت (۷ ردیف؛ ۰=شنبه … ۶=جمعه)</summary>
    [HttpPut("shifts/{id:int}/days")]
    public async Task<IActionResult> SaveShiftDays(int id, [FromBody] List<ShiftDayInput> input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var shift = await _db.HrmAttShifts.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (shift == null) return NotFound();
        if (input == null || input.Count == 0) return BadRequest(new { message = "حداقل یک روز لازم است." });
        foreach (var d in input)
        {
            if (d.WeekDay > 6) return BadRequest(new { message = "شمارهٔ روز هفته باید بین ۰ تا ۶ باشد." });
            if (d.IsWorkday && d.StartTime != null && !ValidTime(d.StartTime))
                return BadRequest(new { message = "ساعت شروع روز باید قالب HH:MM باشد." });
            if (d.IsWorkday && d.EndTime != null && !ValidTime(d.EndTime))
                return BadRequest(new { message = "ساعت پایان روز باید قالب HH:MM باشد." });
            if (d.BreakMinutes is < 0 or > 180) return BadRequest(new { message = "استراحت روز باید بین ۰ تا ۱۸۰ دقیقه باشد." });
        }

        var existing = await _db.HrmAttShiftDays.Where(x => x.ShiftId == id).ToListAsync(ct);
        foreach (var row in input.OrderBy(x => x.WeekDay))
        {
            var target = existing.FirstOrDefault(x => x.WeekDay == row.WeekDay);
            if (target == null)
            {
                target = new HrmAttShiftDay { ShiftId = id, WeekDay = row.WeekDay };
                _db.HrmAttShiftDays.Add(target);
            }
            target.IsWorkday = row.IsWorkday;
            target.StartTime = Cl(row.StartTime, 5);
            target.EndTime = Cl(row.EndTime, 5);
            target.BreakMinutes = row.BreakMinutes;
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { shiftId = id, rows = input.Count });
    }

    // ------------------------------------------------------------------ تخصیص شیفت
    public sealed record AssignmentInput(int PersonId, int ShiftId, string? FromDate, string? ToDate,
        bool IsPrimary, string? Note);

    [HttpGet("assignments")]
    public async Task<IActionResult> Assignments([FromQuery] int? personId, CancellationToken ct)
    {
        var persons = _db.HrmEmpPersons.AsNoTracking();
        var q = from a in _db.HrmAttAssignments.AsNoTracking()
                join p in persons on a.PersonId equals p.Id
                join s in _db.HrmAttShifts.AsNoTracking() on a.ShiftId equals s.Id
                select new
                {
                    a.Id, a.PersonId, a.ShiftId, a.FromDate, a.ToDate, a.IsPrimary, a.Note,
                    p.PersonnelCode, p.FirstName, p.LastName, shiftCode = s.Code, shiftTitle = s.Title
                };
        var rows = await q.ToListAsync(ct);
        if (personId is > 0) rows = rows.Where(x => x.PersonId == personId).ToList();
        return Ok(rows.OrderByDescending(x => x.FromDate));
    }

    private static string? AssignmentError(AssignmentInput i)
    {
        if (i.PersonId <= 0) return "انتخاب پرسنل الزامی است.";
        if (i.ShiftId <= 0) return "انتخاب شیفت الزامی است.";
        if (string.IsNullOrWhiteSpace(i.FromDate) || i.FromDate.Trim().Length != 10)
            return "تاریخ شروع باید به قالب ۱۴۰۵/۰۹/۰۱ باشد.";
        if (!string.IsNullOrWhiteSpace(i.ToDate))
        {
            if (i.ToDate.Trim().Length != 10) return "تاریخ پایان باید به قالب ۱۴۰۵/۰۹/۰۱ باشد.";
            if (!DateLe(i.FromDate.Trim(), i.ToDate.Trim())) return "تاریخ پایان نمی‌تواند قبل از شروع باشد.";
        }
        return null;
    }

    [HttpPost("assignments")]
    public async Task<IActionResult> AddAssignment([FromBody] AssignmentInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (AssignmentError(input) is { } err) return BadRequest(new { message = err });
        if (!await PersonExistsAsync(input.PersonId, ct)) return NotFound(new { message = "پرسنل پیدا نشد." });
        if (!await _db.HrmAttShifts.AnyAsync(x => x.Id == input.ShiftId, ct))
            return NotFound(new { message = "شیفت پیدا نشد." });

        var from = input.FromDate!.Trim();
        var to = Cl(input.ToDate, 10);
        // مقایسهٔ بازه‌ها در حافظه انجام می‌شود (string.Compare قابل ترجمه به SQLite نیست)
        var mine = await _db.HrmAttAssignments.AsNoTracking()
            .Where(a => a.PersonId == input.PersonId).ToListAsync(ct);
        var clash = mine.Any(a => (to == null || string.CompareOrdinal(a.FromDate, to) <= 0)
                                  && (a.ToDate == null || string.CompareOrdinal(a.ToDate, from) >= 0));
        if (clash) return Conflict(new { message = "برای این پرسنل در این بازه تخصیص شیفت وجود دارد." });

        _db.HrmAttAssignments.Add(new HrmAttAssignment
        {
            PersonId = input.PersonId, ShiftId = input.ShiftId, FromDate = from, ToDate = to,
            IsPrimary = input.IsPrimary, Note = Cl(input.Note, 200)
        });
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { input.PersonId, input.ShiftId, fromDate = from });
    }

    [HttpPut("assignments/{id:int}")]
    public async Task<IActionResult> UpdateAssignment(int id, [FromBody] AssignmentInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (AssignmentError(input) is { } err) return BadRequest(new { message = err });
        var a = await _db.HrmAttAssignments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a == null) return NotFound();
        a.ShiftId = input.ShiftId;
        a.FromDate = input.FromDate!.Trim();
        a.ToDate = Cl(input.ToDate, 10);
        a.IsPrimary = input.IsPrimary;
        a.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { a.Id });
    }

    [HttpDelete("assignments/{id:int}")]
    public async Task<IActionResult> DeleteAssignment(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var a = await _db.HrmAttAssignments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a == null) return NotFound();
        _db.HrmAttAssignments.Remove(a);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ انواع مرخصی
    public sealed record LeaveTypeInput(string? Code, string? Title, bool IsPaid, decimal AnnualQuotaDays,
        int MaxPerRequestDays, bool NeedsDoc, bool AffectsPayroll, string? ColorHex);

    private static string? LeaveTypeError(LeaveTypeInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Code) || string.IsNullOrWhiteSpace(i.Title))
            return "کد و عنوان نوع مرخصی الزامی است.";
        if (i.AnnualQuotaDays is < 0 or > 366) return "سقف سالانه باید بین ۰ تا ۳۶۶ روز باشد.";
        if (i.MaxPerRequestDays is < 0 or > 366) return "حداکثر هر درخواست باید بین ۰ تا ۳۶۶ روز باشد.";
        return null;
    }

    [HttpPost("leave-types")]
    public async Task<IActionResult> AddLeaveType([FromBody] LeaveTypeInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (LeaveTypeError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim().ToUpperInvariant();
        if (await _db.HrmAttLeaveTypes.AnyAsync(x => x.Code == code, ct))
            return Conflict(new { message = "این کد مرخصی قبلاً ثبت شده است." });

        var t = new HrmAttLeaveType
        {
            Code = Cl(code, 20)!, Title = Cl(input.Title, 60)!, IsPaid = input.IsPaid,
            AnnualQuotaDays = input.AnnualQuotaDays, MaxPerRequestDays = input.MaxPerRequestDays,
            NeedsDoc = input.NeedsDoc, AffectsPayroll = input.AffectsPayroll, ColorHex = Cl(input.ColorHex, 8)
        };
        _db.HrmAttLeaveTypes.Add(t);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { t.Id, t.Code });
    }

    [HttpPut("leave-types/{id:int}")]
    public async Task<IActionResult> UpdateLeaveType(int id, [FromBody] LeaveTypeInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (LeaveTypeError(input) is { } err) return BadRequest(new { message = err });
        var t = await _db.HrmAttLeaveTypes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t == null) return NotFound();
        var code = input.Code!.Trim().ToUpperInvariant();
        if (await _db.HrmAttLeaveTypes.AnyAsync(x => x.Id != id && x.Code == code, ct))
            return Conflict(new { message = "کد مرخصی تکراری است." });

        t.Code = Cl(code, 20)!;
        t.Title = Cl(input.Title, 60)!;
        t.IsPaid = input.IsPaid;
        t.AnnualQuotaDays = input.AnnualQuotaDays;
        t.MaxPerRequestDays = input.MaxPerRequestDays;
        t.NeedsDoc = input.NeedsDoc;
        t.AffectsPayroll = input.AffectsPayroll;
        t.ColorHex = Cl(input.ColorHex, 8);
        await _db.SaveChangesAsync(ct);
        return Ok(new { t.Id });
    }

    [HttpDelete("leave-types/{id:int}")]
    public async Task<IActionResult> DeleteLeaveType(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var t = await _db.HrmAttLeaveTypes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t == null) return NotFound();
        if (await _db.HrmAttLeaveRequests.AnyAsync(x => x.LeaveTypeCode == t.Code, ct))
            return Conflict(new { message = "برای این نوع مرخصی درخواست ثبت شده است." });
        var balances = await _db.HrmAttLeaveBalances.Where(x => x.LeaveTypeCode == t.Code).ToListAsync(ct);
        if (balances.Count > 0) _db.HrmAttLeaveBalances.RemoveRange(balances);
        _db.HrmAttLeaveTypes.Remove(t);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ درخواست مرخصی (روزانه و ساعتی)
    public sealed record LeaveRequestInput(int PersonId, string? LeaveTypeCode, string? FromDate, string? ToDate,
        decimal? Days, string? Reason, bool IsHourly = false, string? FromTime = null, string? ToTime = null);

    /// <summary>شمارش روزهای کاری بین دو تاریخ از روی تقویم عمومی منابع انسانی؛ بدون وابستگی به شعبهٔ شخص.</summary>
    private async Task<HrWorkCalendarService.RangeResult?> CountWorkDaysAsync(int personId, string from, string to, CancellationToken ct)
    {
        try
        {
            return await HrWorkCalendarService.CountWorkDaysForPersonAsync(_db, personId, from, to, ct);
        }
        catch (HrWorkCalendarService.WorkCalendarNotConfiguredException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    [HttpPost("leave-requests")]
    public async Task<IActionResult> AddLeaveRequest([FromBody] LeaveRequestInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.PersonId <= 0) return BadRequest(new { message = "انتخاب پرسنل الزامی است." });
        if (string.IsNullOrWhiteSpace(input.LeaveTypeCode)) return BadRequest(new { message = "نوع مرخصی الزامی است." });
        if (string.IsNullOrWhiteSpace(input.FromDate) || input.FromDate.Trim().Length != 10 ||
            string.IsNullOrWhiteSpace(input.ToDate) || input.ToDate.Trim().Length != 10)
            return BadRequest(new { message = "تاریخ‌ها باید به قالب ۱۴۰۵/۰۹/۰۱ باشند." });
        var from = input.FromDate.Trim();
        var to = input.ToDate.Trim();
        if (!DateLe(from, to)) return BadRequest(new { message = "تاریخ پایان نمی‌تواند قبل از شروع باشد." });
        if (!await PersonExistsAsync(input.PersonId, ct)) return NotFound(new { message = "پرسنل پیدا نشد." });

        var type = await _db.HrmAttLeaveTypes.FirstOrDefaultAsync(x => x.Code == input.LeaveTypeCode.Trim(), ct);
        if (type == null) return BadRequest(new { message = "نوع مرخصی معتبر نیست." });

        decimal days;
        var durationMinutes = 0;
        string? fromTime = null;
        string? toTime = null;

        if (input.IsHourly)
        {
            to = from;
            if (!ValidTime(input.FromTime) || !ValidTime(input.ToTime))
                return BadRequest(new { message = "برای مرخصی ساعتی، ساعت شروع و پایان (HH:MM) الزامی است." });
            fromTime = input.FromTime!.Trim();
            toTime = input.ToTime!.Trim();
            var m1 = HrmAttendanceEngine.ToMinutes(fromTime);
            var m2 = HrmAttendanceEngine.ToMinutes(toTime);
            if (m2 <= m1) return BadRequest(new { message = "ساعت پایان مرخصی ساعتی باید بعد از ساعت شروع باشد." });
            durationMinutes = m2 - m1;
            if (durationMinutes > 480) return BadRequest(new { message = "مرخصی ساعتی حداکثر ۸ ساعت در روز است؛ برای بیشتر از آن مرخصی روزانه ثبت کنید." });
            days = Math.Round(durationMinutes / 480m, 4);
        }
        else
        {
            var calendar = await CountWorkDaysAsync(input.PersonId, from, to, ct);
            if (calendar == null)
            {
                if (await CalendarNotReadyAsync(new[] { input.PersonId }, from, to, ct) is { } cal) return cal;
                return BadRequest(new { message = "تاریخ بازهٔ مرخصی معتبر نیست." });
            }
            var workDays = calendar.WorkDays;
            days = input.Days is > 0 ? input.Days!.Value : workDays;
            if (days <= 0) return BadRequest(new { message = "بازهٔ انتخابی روز کاری ندارد؛ بازه را اصلاح کنید." });
            if (type.MaxPerRequestDays > 0 && days > type.MaxPerRequestDays)
                return BadRequest(new { message = $"حداکثر روز مجاز برای این نوع مرخصی {type.MaxPerRequestDays} روز است." });
        }

        var existingReqs = await _db.HrmAttLeaveRequests.AsNoTracking()
            .Where(l => l.PersonId == input.PersonId && l.Status != "رد").ToListAsync(ct);
        var overlap = input.IsHourly
            ? existingReqs.Any(l => !l.IsHourly && string.CompareOrdinal(l.FromDate, from) <= 0 && string.CompareOrdinal(l.ToDate, from) >= 0)
            : existingReqs.Any(l => string.CompareOrdinal(l.FromDate, to) <= 0 && string.CompareOrdinal(l.ToDate, from) >= 0);
        if (overlap) return Conflict(new { message = "برای این پرسنل در این بازه درخواستی ثبت شده است." });

        var req = new HrmAttLeaveRequest
        {
            PersonId = input.PersonId, LeaveTypeCode = type.Code, FromDate = from, ToDate = to,
            Days = days, IsHourly = input.IsHourly, FromTime = fromTime, ToTime = toTime,
            DurationMinutes = durationMinutes, Reason = Cl(input.Reason, 200),
            Status = "در انتظار", CreatedAt = DateTime.UtcNow
        };
        _db.HrmAttLeaveRequests.Add(req);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { req.Id, req.Days, req.DurationMinutes, req.IsHourly, req.Status });
    }

    [HttpPost("leave-requests/{id:int}/approve")]
    public async Task<IActionResult> ApproveLeaveRequest(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var req = await _db.HrmAttLeaveRequests.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (req == null) return NotFound();
        if (req.Status == "تأیید") return Conflict(new { message = "این درخواست قبلاً تأیید شده است." });
        if (await CalendarNotReadyAsync(new[] { req.PersonId }, req.FromDate, req.ToDate, ct) is { } cal) return cal;

        req.Status = "تأیید";
        req.ApproverName = Cl(User?.Identity?.Name, 80) ?? "مدیر منابع انسانی";

        var year = short.Parse(req.FromDate.Substring(0, 4));
        var type = await _db.HrmAttLeaveTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Code == req.LeaveTypeCode, ct);
        var balance = await _db.HrmAttLeaveBalances
            .FirstOrDefaultAsync(x => x.PersonId == req.PersonId && x.Year == year && x.LeaveTypeCode == req.LeaveTypeCode, ct);
        if (balance == null)
        {
            balance = new HrmAttLeaveBalance
            {
                PersonId = req.PersonId, Year = year, LeaveTypeCode = req.LeaveTypeCode,
                EntitledDays = type?.AnnualQuotaDays ?? 0
            };
            _db.HrmAttLeaveBalances.Add(balance);
        }
        balance.UsedDays += req.Days;
        balance.RemainingDays = balance.EntitledDays + balance.CarriedDays - balance.UsedDays;

        await _db.SaveChangesAsync(ct);
        try { await HrmAttendanceEngine.RebuildRangeAndMonthsAsync(_db, req.FromDate, req.ToDate, ct); }
        catch (HrWorkCalendarService.WorkCalendarNotConfiguredException ex) { return CalendarConflict(ex); }
        return Ok(new { req.Id, req.Status, balance = balance.RemainingDays });
    }

    [HttpPost("leave-requests/{id:int}/reject")]
    public async Task<IActionResult> RejectLeaveRequest(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var req = await _db.HrmAttLeaveRequests.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (req == null) return NotFound();
        if (req.Status == "رد") return Conflict(new { message = "این درخواست قبلاً رد شده است." });
        if (await CalendarNotReadyAsync(new[] { req.PersonId }, req.FromDate, req.ToDate, ct) is { } cal) return cal;
        var wasApproved = req.Status == "تأیید";
        req.Status = "رد";
        req.ApproverName = Cl(User?.Identity?.Name, 80) ?? "مدیر منابع انسانی";
        await _db.SaveChangesAsync(ct);
        if (wasApproved)
        {
            try { await HrmAttendanceEngine.RebuildRangeAndMonthsAsync(_db, req.FromDate, req.ToDate, ct); }
            catch (HrWorkCalendarService.WorkCalendarNotConfiguredException ex) { return CalendarConflict(ex); }
        }
        return Ok(new { req.Id, req.Status });
    }

    [HttpDelete("leave-requests/{id:int}")]
    public async Task<IActionResult> DeleteLeaveRequest(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var req = await _db.HrmAttLeaveRequests.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (req == null) return NotFound();
        var wasApproved = req.Status == "تأیید";
        if (await CalendarNotReadyAsync(new[] { req.PersonId }, req.FromDate, req.ToDate, ct) is { } cal) return cal;
        _db.HrmAttLeaveRequests.Remove(req);
        await _db.SaveChangesAsync(ct);
        if (wasApproved)
        {
            try { await HrmAttendanceEngine.RebuildRangeAndMonthsAsync(_db, req.FromDate, req.ToDate, ct); }
            catch (HrWorkCalendarService.WorkCalendarNotConfiguredException ex) { return CalendarConflict(ex); }
        }
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ اصلاح تردد (درخواست)
    public sealed record ExceptionInput(int PersonId, string? WorkDate, string? Kind, string? RequestedIn,
        string? RequestedOut, string? Reason);

    [HttpPost("exceptions")]
    public async Task<IActionResult> AddException([FromBody] ExceptionInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.PersonId <= 0) return BadRequest(new { message = "انتخاب پرسنل الزامی است." });
        if (string.IsNullOrWhiteSpace(input.WorkDate) || input.WorkDate.Trim().Length != 10)
            return BadRequest(new { message = "تاریخ باید به قالب ۱۴۰۵/۰۹/۰۱ باشد." });
        if (string.IsNullOrWhiteSpace(input.RequestedIn) && string.IsNullOrWhiteSpace(input.RequestedOut))
            return BadRequest(new { message = "حداقل یکی از ساعت ورود یا خروج درخواستی لازم است." });
        if (!string.IsNullOrWhiteSpace(input.RequestedIn) && !ValidTime(input.RequestedIn))
            return BadRequest(new { message = "ساعت ورود درخواستی باید قالب HH:MM باشد." });
        if (!string.IsNullOrWhiteSpace(input.RequestedOut) && !ValidTime(input.RequestedOut))
            return BadRequest(new { message = "ساعت خروج درخواستی باید قالب HH:MM باشد." });
        if (string.IsNullOrWhiteSpace(input.Reason))
            return BadRequest(new { message = "دلیل درخواست اصلاح تردد الزامی است." });
        if (!await PersonExistsAsync(input.PersonId, ct)) return NotFound(new { message = "پرسنل پیدا نشد." });

        var ex = new HrmAttException
        {
            PersonId = input.PersonId, WorkDate = input.WorkDate.Trim(),
            Kind = Cl(input.Kind, 30) ?? "اصلاح تردد",
            RequestedIn = Cl(input.RequestedIn, 5), RequestedOut = Cl(input.RequestedOut, 5),
            Reason = Cl(input.Reason, 200), Status = "در انتظار"
        };
        _db.HrmAttExceptions.Add(ex);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { ex.Id, ex.Status });
    }

    [HttpPost("exceptions/{id:int}/reject")]
    public async Task<IActionResult> RejectException(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var ex = await _db.HrmAttExceptions.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (ex == null) return NotFound();
        if (ex.Status == "تأیید") return Conflict(new { message = "درخواست تأییدشده قابل رد نیست." });
        ex.Status = "رد";
        ex.ApproverName = Cl(User?.Identity?.Name, 80);
        ex.ActionDate = ex.WorkDate;
        await _db.SaveChangesAsync(ct);
        return Ok(new { ex.Id, ex.Status });
    }

    [HttpDelete("exceptions/{id:int}")]
    public async Task<IActionResult> DeleteException(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var ex = await _db.HrmAttExceptions.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (ex == null) return NotFound();
        _db.HrmAttExceptions.Remove(ex);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ ویرایش/حذف تردد
    public sealed record PunchEditInput(string? PunchTime, string? Kind, string? Note);

    [HttpPut("punches/{id:int}")]
    public async Task<IActionResult> UpdatePunch(int id, [FromBody] PunchEditInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var p = await _db.HrmAttPunches.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p == null) return NotFound();
        if (!ValidTime(input.PunchTime)) return BadRequest(new { message = "ساعت تردد باید قالب HH:MM باشد." });
        if (await CalendarNotReadyAsync(new[] { p.PersonId }, p.WorkDate, p.WorkDate, ct) is { } cal) return cal;
        var kind = input.Kind == "خروج" ? "خروج" : "ورود";
        var time = input.PunchTime!.Trim();
        if (await _db.HrmAttPunches.AnyAsync(x => x.Id != id && x.PersonId == p.PersonId
                && x.WorkDate == p.WorkDate && x.PunchTime == time && x.Kind == kind, ct))
            return Conflict(new { message = "ترددی با همین ساعت و نوع وجود دارد." });

        var day = p.WorkDate;
        p.PunchTime = time;
        p.Kind = kind;
        p.Note = Cl(input.Note, 200);
        p.IsManual = true;
        await _db.SaveChangesAsync(ct);
        try { await HrmAttendanceEngine.RebuildDayAndMonthAsync(_db, day, ct); }
        catch (HrWorkCalendarService.WorkCalendarNotConfiguredException ex) { return CalendarConflict(ex); }
        return Ok(new { p.Id, p.PunchTime, p.Kind });
    }

    [HttpDelete("punches/{id:int}")]
    public async Task<IActionResult> DeletePunch(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var p = await _db.HrmAttPunches.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p == null) return NotFound();
        var day = p.WorkDate;
        if (await CalendarNotReadyAsync(new[] { p.PersonId }, day, day, ct) is { } cal) return cal;
        _db.HrmAttPunches.Remove(p);
        await _db.SaveChangesAsync(ct);
        try { await HrmAttendanceEngine.RebuildDayAndMonthAsync(_db, day, ct); }
        catch (HrWorkCalendarService.WorkCalendarNotConfiguredException ex) { return CalendarConflict(ex); }
        return Ok(new { deleted = id });
    }

    private Task db_SaveAsync(CancellationToken ct) => _db.SaveChangesAsync(ct);

    // ==================================================================
    // مرحلهٔ ۳ — همگام‌سازی دستگاه حضوروغیاب بیومتریک و ورود گروهی تردد
    // ==================================================================

    public sealed record DeviceSyncInput(string? RawText, string? DeviceName, string? FormatHint, bool AutoRebuild = true);

    [HttpPost("devices/preview")]
    public async Task<IActionResult> PreviewDeviceSync([FromBody] DeviceSyncInput input, CancellationToken ct)
        => Ok(await HrBiometricSyncService.PreviewAsync(_db, input.RawText, input.DeviceName, input.FormatHint, ct));

    [HttpPost("devices/commit")]
    public async Task<IActionResult> CommitDeviceSync([FromBody] DeviceSyncInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("ورود گروهی تردد دستگاه حضوروغیاب") is { } deny) return deny;
        var result = await HrBiometricSyncService.CommitAsync(_db, input.RawText, input.DeviceName, input.FormatHint, input.AutoRebuild, ct);
        return result.Problems is { Length: > 0 }
            ? Conflict(new { message = result.Message, problems = result.Problems })
            : Ok(result);
    }

    [HttpGet("devices/sample-csv")]
    public async Task<IActionResult> DownloadDeviceSampleCsv([FromQuery] short? year, [FromQuery] byte? month, CancellationToken ct)
    {
        var y = year ?? DefaultYear;
        var m = month ?? DefaultMonth;
        var codes = await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive)
            .OrderBy(p => p.PersonnelCode).Select(p => p.PersonnelCode).Take(3).ToListAsync(ct);
        var csv = HrBiometricSyncService.BuildSampleCsv(codes, y, m);
        var bytes = System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"Attendance_Sample_{y}_{m:00}.csv");
    }

    // ------------------------------------------------------------------ محدوده‌های جغرافیایی (Geofence) و بررسی تردد موبایل/وب‌کم
    private string ResolveUploadsRoot()
    {
        var fs = HttpContext.RequestServices.GetService<FileStore>();
        if (fs != null && !string.IsNullOrWhiteSpace(fs.RootPath)) return fs.RootPath;
        var env = HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>();
        return Path.Combine(env.ContentRootPath, "wwwroot", "uploads");
    }

    public sealed record GeofenceInput(
        string? Code,
        string? Title,
        string? Address,
        double Latitude,
        double Longitude,
        int RadiusMeters = 150,
        bool RequireSelfie = true,
        string? OutsidePolicy = "AllowWithFlag",
        string? AllowedIpPrefixes = null,
        int? OrgUnitId = null,
        bool IsActive = true);

    [HttpGet("geofences")]
    public async Task<IActionResult> ListGeofences(CancellationToken ct)
    {
        var units = await _db.HrmBaseOrgUnits.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var list = await _db.HrmAttGeofences.AsNoTracking()
            .OrderByDescending(g => g.IsActive).ThenBy(g => g.Title)
            .ToListAsync(ct);

        var items = list.Select(g => new
        {
            g.Id, g.Code, g.Title, g.Address, g.Latitude, g.Longitude,
            g.RadiusMeters, g.RequireSelfie, g.OutsidePolicy, g.AllowedIpPrefixes,
            g.OrgUnitId,
            OrgUnitName = g.OrgUnitId.HasValue && units.TryGetValue(g.OrgUnitId.Value, out var un) ? un : "همهٔ پرسنل",
            g.IsActive, g.CreatedAt
        });
        var unitList = units.OrderBy(kv => kv.Value).Select(kv => new { id = kv.Key, name = kv.Value });
        return Ok(new { items, orgUnits = unitList });
    }

    [HttpPost("geofences")]
    public async Task<IActionResult> CreateGeofence([FromBody] GeofenceInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(input.Title)) return BadRequest(new { message = "عنوان محدوده الزامی است." });
        if (Math.Abs(input.Latitude) > 90 || Math.Abs(input.Longitude) > 180)
            return BadRequest(new { message = "مختصات جغرافیایی معتبر نیست." });

        var count = await _db.HrmAttGeofences.CountAsync(ct);
        var geo = new HrmAttGeofence
        {
            Code = Cl(input.Code, 20) ?? $"GEO-{count + 1:00}",
            Title = Cl(input.Title, 80)!,
            Address = Cl(input.Address, 200),
            Latitude = Math.Round(input.Latitude, 6),
            Longitude = Math.Round(input.Longitude, 6),
            RadiusMeters = Math.Clamp(input.RadiusMeters <= 0 ? 150 : input.RadiusMeters, 5, 10000),
            RequireSelfie = input.RequireSelfie,
            OutsidePolicy = input.OutsidePolicy is "Block" ? "Block" : "AllowWithFlag",
            AllowedIpPrefixes = Cl(input.AllowedIpPrefixes, 200),
            OrgUnitId = input.OrgUnitId is > 0 ? input.OrgUnitId : null,
            IsActive = input.IsActive,
            CreatedAt = DateTime.UtcNow
        };
        _db.HrmAttGeofences.Add(geo);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, geo);
    }

    [HttpPut("geofences/{id:int}")]
    public async Task<IActionResult> UpdateGeofence(int id, [FromBody] GeofenceInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var geo = await _db.HrmAttGeofences.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (geo == null) return NotFound(new { message = "محدودهٔ جغرافیایی یافت نشد." });
        if (string.IsNullOrWhiteSpace(input.Title)) return BadRequest(new { message = "عنوان محدوده الزامی است." });
        if (Math.Abs(input.Latitude) > 90 || Math.Abs(input.Longitude) > 180)
            return BadRequest(new { message = "مختصات جغرافیایی معتبر نیست." });

        if (!string.IsNullOrWhiteSpace(input.Code)) geo.Code = Cl(input.Code, 20)!;
        geo.Title = Cl(input.Title, 80)!;
        geo.Address = Cl(input.Address, 200);
        geo.Latitude = Math.Round(input.Latitude, 6);
        geo.Longitude = Math.Round(input.Longitude, 6);
        geo.RadiusMeters = Math.Clamp(input.RadiusMeters <= 0 ? 150 : input.RadiusMeters, 5, 10000);
        geo.RequireSelfie = input.RequireSelfie;
        geo.OutsidePolicy = input.OutsidePolicy is "Block" ? "Block" : "AllowWithFlag";
        geo.AllowedIpPrefixes = Cl(input.AllowedIpPrefixes, 200);
        geo.OrgUnitId = input.OrgUnitId is > 0 ? input.OrgUnitId : null;
        geo.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(geo);
    }

    [HttpDelete("geofences/{id:int}")]
    public async Task<IActionResult> DeleteGeofence(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var geo = await _db.HrmAttGeofences.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (geo == null) return NotFound();
        _db.HrmAttGeofences.Remove(geo);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    /// <summary>کارتابل نظارت و تأیید ترددهای ثبت‌شده توسط کارمندان (مکانی + سلفی + خارج از محدوده).</summary>
    [HttpGet("punches/review")]
    public async Task<IActionResult> ReviewGeoPunches([FromQuery] bool onlyPending = false, CancellationToken ct = default)
    {
        var zones = await _db.HrmAttGeofences.AsNoTracking().ToDictionaryAsync(z => z.Id, ct);
        var q = from pu in _db.HrmAttPunches.AsNoTracking()
                join p in _db.HrmEmpPersons.AsNoTracking() on pu.PersonId equals p.Id
                where pu.Source == "موبایل/وب" || pu.Latitude != null || pu.SelfiePath != null || pu.IsOutsideGeofence
                orderby pu.Id descending
                select new { pu, p.PersonnelCode, p.FirstName, p.LastName };

        var raw = await q.Take(200).ToListAsync(ct);
        if (onlyPending)
            raw = raw.Where(x => x.pu.ApprovalStatus == "در انتظار تأیید" || x.pu.IsOutsideGeofence).ToList();

        var items = raw.Select(x =>
        {
            zones.TryGetValue(x.pu.GeofenceId ?? 0, out var z);
            return new
            {
                x.pu.Id, x.pu.PersonId, x.PersonnelCode, x.FirstName, x.LastName,
                x.pu.WorkDate, x.pu.PunchTime, x.pu.Kind, x.pu.Source,
                x.pu.Latitude, x.pu.Longitude, x.pu.AccuracyMeters,
                x.pu.GeofenceId, x.pu.GeofenceTitle, x.pu.DistanceMeters,
                x.pu.IsOutsideGeofence,
                ApprovalStatus = x.pu.ApprovalStatus ?? "تأیید",
                x.pu.ApproverName, x.pu.RiskFlag, x.pu.ClientIp, x.pu.DeviceInfo, x.pu.Note,
                HasSelfie = !string.IsNullOrWhiteSpace(x.pu.SelfiePath),
                ZoneLatitude = z?.Latitude,
                ZoneLongitude = z?.Longitude,
                ZoneRadiusMeters = z?.RadiusMeters
            };
        }).ToList();

        var pendingCount = items.Count(i => i.ApprovalStatus == "در انتظار تأیید");
        var outsideCount = items.Count(i => i.IsOutsideGeofence);
        return Ok(new { items, pendingCount, outsideCount, total = items.Count });
    }

    [HttpPost("punches/{id:int}/approve")]
    public async Task<IActionResult> ApproveGeoPunch(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var pu = await _db.HrmAttPunches.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (pu == null) return NotFound();
        if (await CalendarNotReadyAsync(new[] { pu.PersonId }, pu.WorkDate, pu.WorkDate, ct) is { } cal) return cal;
        pu.ApprovalStatus = "تأیید";
        pu.ApproverName = Cl(User?.Identity?.Name, 80) ?? "مدیر حضور و غیاب";
        pu.ApprovedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        try { await HrmAttendanceEngine.RebuildDayAndMonthAsync(_db, pu.WorkDate, ct); }
        catch (HrWorkCalendarService.WorkCalendarNotConfiguredException ex) { return CalendarConflict(ex); }
        return Ok(new { pu.Id, pu.ApprovalStatus, pu.ApproverName });
    }

    [HttpPost("punches/{id:int}/reject")]
    public async Task<IActionResult> RejectGeoPunch(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var pu = await _db.HrmAttPunches.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (pu == null) return NotFound();
        if (await CalendarNotReadyAsync(new[] { pu.PersonId }, pu.WorkDate, pu.WorkDate, ct) is { } cal) return cal;
        pu.ApprovalStatus = "رد";
        pu.ApproverName = Cl(User?.Identity?.Name, 80) ?? "مدیر حضور و غیاب";
        pu.ApprovedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        try { await HrmAttendanceEngine.RebuildDayAndMonthAsync(_db, pu.WorkDate, ct); }
        catch (HrWorkCalendarService.WorkCalendarNotConfiguredException ex) { return CalendarConflict(ex); }
        return Ok(new { pu.Id, pu.ApprovalStatus, pu.ApproverName });
    }

    [HttpGet("punches/{id:int}/selfie")]
    public async Task<IActionResult> GetPunchSelfie(int id, CancellationToken ct)
    {
        var pu = await _db.HrmAttPunches.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (pu == null || string.IsNullOrWhiteSpace(pu.SelfiePath))
            return NotFound(new { message = "تصویر سلفی برای این تردد ثبت نشده است." });
        var dataUrl = await HrGeofenceService.ReadSelfieDataUrlAsync(ResolveUploadsRoot(), pu.SelfiePath, ct);
        if (dataUrl == null) return NotFound(new { message = "فایل تصویر سلفی در سرور یافت نشد." });
        return Ok(new { dataUrl });
    }
}
