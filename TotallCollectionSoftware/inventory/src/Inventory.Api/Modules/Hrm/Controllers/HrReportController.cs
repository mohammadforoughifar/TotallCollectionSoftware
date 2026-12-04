using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// فاز ۹ منابع انسانی — گزارش‌ها و داشبورد مدیریتی (جدول‌های Hrm_RPT_*).
/// شاخص‌های کلیدی از دادهٔ واقعیِ فازهای ۱ تا ۸ محاسبه می‌شوند (<see cref="HrReportEngine"/>)
/// و به‌صورت عکس لحظه‌ای دوره‌ای ذخیره می‌شوند؛ تعریف گزارش، زمان‌بندی ارسال،
/// اجرا و خروجی، هشدار آستانه و کارت امتیاز واحدها نیز در همین بخش است.
/// </summary>
[ApiController]
[Route("api/hrm/[controller]")]
public class HrReportController : HrmControllerBase
{
    public HrReportController(HrmDbContext db, AppDbContext rbacDb) : base(db, rbacDb) { }

    private Task<IActionResult?> DenyWriteAsync(string action) => DenyHrmWriteAsync("Reports", action);

    // ------------------------------------------------------------------ خلاصه
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var kpis = await _db.HrmRptKpis.AsNoTracking().ToListAsync(ct);
        if (kpis.Count == 0) return Ok(new { hasData = false });

        var period = HrReportEngine.CurrentPeriod;
        var current = await _db.HrmRptSnapshots.AsNoTracking()
            .Where(s => s.Period == period).ToListAsync(ct);
        var previous = await _db.HrmRptSnapshots.AsNoTracking()
            .Where(s => s.Period == HrReportEngine.ShiftPeriod(period, 1)).ToListAsync(ct);

        var rows = kpis.Select(k =>
        {
            var cur = current.Find(s => s.KpiCode == k.Code);
            var prev = previous.Find(s => s.KpiCode == k.Code);
            var value = cur?.Value ?? 0;
            var delta = prev == null ? 0 : HrReportEngine.Delta(value, prev.Value);
            return new
            {
                code = k.Code,
                title = k.Title,
                unit = k.Unit,
                category = k.Category,
                direction = k.Direction,
                target = k.Target,
                value,
                displayValue = HrReportEngine.FormatValue(value, k.Unit, k.Decimals),
                targetDisplay = HrReportEngine.FormatValue(k.Target, k.Unit, k.Decimals),
                status = HrReportEngine.StatusOf(value, k.Target, k.Direction),
                statusClass = HrReportEngine.StatusClass(HrReportEngine.StatusOf(value, k.Target, k.Direction)),
                goalPercent = HrReportEngine.GoalPercent(value, k.Target, k.Direction),
                delta,
                trend = HrReportEngine.TrendWord(delta),
                previousValue = prev?.Value ?? 0
            };
        }).ToList();

        var alerts = await _db.HrmRptAlerts.AsNoTracking().Where(a => a.IsActive).ToListAsync(ct);
        var reports = await _db.HrmRptDefinitions.AsNoTracking().CountAsync(ct);
        var runs = await _db.HrmRptRuns.AsNoTracking().ToListAsync(ct);

        return Ok(new
        {
            hasData = true,
            period,
            periodLabel = HrReportEngine.MonthLabel(period),
            kpis = rows,
            categories = rows.GroupBy(r => r.category)
                .Select(g => new
                {
                    category = g.Key,
                    count = g.Count(),
                    onTarget = g.Count(x => x.status == "در هدف")
                }).ToList(),
            alerts = new
            {
                active = alerts.Count,
                critical = alerts.Count(a => a.Severity == "بحرانی"),
                items = alerts.OrderByDescending(a => a.Severity == "بحرانی").Take(5)
                    .Select(a => new { a.KpiCode, a.Severity, a.Message, a.Threshold, a.Operator }).ToList()
            },
            reports = new
            {
                total = reports,
                system = await _db.HrmRptDefinitions.AsNoTracking().CountAsync(r => r.IsSystem, ct),
                custom = await _db.HrmRptDefinitions.AsNoTracking().CountAsync(r => !r.IsSystem, ct)
            },
            runs = new
            {
                total = runs.Count,
                success = runs.Count(r => r.Status == "موفق"),
                failed = runs.Count(r => r.Status != "موفق"),
                avgMs = runs.Count == 0 ? 0 : (int)Math.Round(runs.Average(r => r.DurationMs))
            },
            dashboards = await _db.HrmRptDashboards.AsNoTracking()
                .Select(d => new { d.Code, d.Title, d.Audience, d.IsDefault }).ToListAsync(ct)
        });
    }

    // ------------------------------------------------------------- داشبوردها
    [HttpGet("dashboards")]
    public async Task<IActionResult> Dashboards(CancellationToken ct)
    {
        var dashboards = await _db.HrmRptDashboards.AsNoTracking().OrderByDescending(d => d.IsDefault).ToListAsync(ct);
        var widgets = await _db.HrmRptWidgets.AsNoTracking().ToListAsync(ct);
        return Ok(dashboards.Select(d => new
        {
            d.Id, d.Code, d.Title, d.Audience, d.Layout, d.IsDefault, d.Description,
            widgetCount = widgets.Count(w => w.DashboardId == d.Id)
        }));
    }

    [HttpGet("dashboard/{id:int}")]
    public async Task<IActionResult> Dashboard(int id, CancellationToken ct)
    {
        var dash = await _db.HrmRptDashboards.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct);
        if (dash == null) return NotFound(new { message = "داشبورد یافت نشد" });

        var widgets = await _db.HrmRptWidgets.AsNoTracking()
            .Where(w => w.DashboardId == id).OrderBy(w => w.Position).ToListAsync(ct);
        var kpis = await _db.HrmRptKpis.AsNoTracking().ToListAsync(ct);
        var period = HrReportEngine.CurrentPeriod;
        var snaps = await _db.HrmRptSnapshots.AsNoTracking().Where(s => s.Period == period).ToListAsync(ct);
        var allSnaps = await _db.HrmRptSnapshots.AsNoTracking().OrderBy(s => s.Period).ToListAsync(ct);

        var items = widgets.Select(w =>
        {
            var kpi = kpis.Find(k => k.Code == w.KpiCode);
            var snap = snaps.Find(s => s.KpiCode == w.KpiCode);
            var history = allSnaps.Where(s => s.KpiCode == w.KpiCode)
                .Select(s => new { period = s.Period, label = HrReportEngine.MonthLabel(s.Period), value = s.Value })
                .ToList();
            var value = snap?.Value ?? 0;
            return new
            {
                w.Code,
                w.Title,
                w.Kind,
                w.Position,
                w.Span,
                w.Note,
                kpiCode = w.KpiCode,
                unit = kpi?.Unit ?? "",
                displayValue = kpi == null ? "" : HrReportEngine.FormatValue(value, kpi.Unit, kpi.Decimals),
                target = kpi?.Target ?? 0,
                status = kpi == null ? "" : HrReportEngine.StatusOf(value, kpi.Target, kpi.Direction),
                goalPercent = kpi == null ? 0 : HrReportEngine.GoalPercent(value, kpi.Target, kpi.Direction),
                history
            };
        }).ToList();

        return Ok(new
        {
            dash.Id, dash.Code, dash.Title, dash.Audience, dash.Layout, dash.Description,
            period,
            periodLabel = HrReportEngine.MonthLabel(period),
            widgets = items
        });
    }

    // --------------------------------------------------------------- شاخص‌ها
    [HttpGet("kpis")]
    public async Task<IActionResult> Kpis([FromQuery] string? category, CancellationToken ct)
    {
        var period = HrReportEngine.CurrentPeriod;
        var kpis = await _db.HrmRptKpis.AsNoTracking().ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(category)) kpis = kpis.Where(k => k.Category == category).ToList();

        var current = await _db.HrmRptSnapshots.AsNoTracking().Where(s => s.Period == period).ToListAsync(ct);
        var previous = await _db.HrmRptSnapshots.AsNoTracking()
            .Where(s => s.Period == HrReportEngine.ShiftPeriod(period, 1)).ToListAsync(ct);

        return Ok(kpis.Select(k =>
        {
            var cur = current.Find(s => s.KpiCode == k.Code)?.Value ?? 0;
            var prev = previous.Find(s => s.KpiCode == k.Code)?.Value ?? 0;
            var status = HrReportEngine.StatusOf(cur, k.Target, k.Direction);
            return new
            {
                k.Code, k.Title, k.Unit, k.Direction, k.Category, k.Formula, k.Decimals,
                k.Target,
                value = cur,
                previous = prev,
                displayValue = HrReportEngine.FormatValue(cur, k.Unit, k.Decimals),
                targetDisplay = HrReportEngine.FormatValue(k.Target, k.Unit, k.Decimals),
                delta = HrReportEngine.Delta(cur, prev),
                trend = HrReportEngine.TrendWord(HrReportEngine.Delta(cur, prev)),
                status,
                statusClass = HrReportEngine.StatusClass(status),
                goalPercent = HrReportEngine.GoalPercent(cur, k.Target, k.Direction)
            };
        }));
    }

    [HttpGet("kpi/{code}")]
    public async Task<IActionResult> Kpi(string code, CancellationToken ct)
    {
        var kpi = await _db.HrmRptKpis.AsNoTracking().FirstOrDefaultAsync(k => k.Code == code, ct);
        if (kpi == null) return NotFound(new { message = "شاخص یافت نشد" });

        var history = await _db.HrmRptSnapshots.AsNoTracking()
            .Where(s => s.KpiCode == code).OrderBy(s => s.Period).ToListAsync(ct);
        var alerts = await _db.HrmRptAlerts.AsNoTracking().Where(a => a.KpiCode == code).ToListAsync(ct);

        return Ok(new
        {
            kpi.Code, kpi.Title, kpi.Unit, kpi.Direction, kpi.Formula, kpi.Target, kpi.Category,
            history = history.Select(s => new
            {
                s.Period,
                label = HrReportEngine.MonthLabel(s.Period),
                s.Value,
                s.TargetValue,
                display = HrReportEngine.FormatValue(s.Value, kpi.Unit, kpi.Decimals),
                goalPercent = HrReportEngine.GoalPercent(s.Value, s.TargetValue, kpi.Direction)
            }).ToList(),
            alerts = alerts.Select(a => new { a.KpiCode, a.Operator, a.Threshold, a.Severity, a.IsActive, a.Message }).ToList(),
            bestPeriod = history.Count == 0 ? null : history.OrderByDescending(s => s.Value).First().Period,
            worstPeriod = history.Count == 0 ? null : history.OrderBy(s => s.Value).First().Period
        });
    }

    // --------------------------------------------------------------- گزارش‌ها
    [HttpGet("reports")]
    public async Task<IActionResult> Reports([FromQuery] string? category, [FromQuery] string? q, CancellationToken ct)
    {
        var query = _db.HrmRptDefinitions.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(category)) query = query.Where(r => r.Category == category);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(r => r.Title.Contains(q) || r.Code.Contains(q));

        var rows = await query.OrderBy(r => r.Code).ToListAsync(ct);
        var runs = await _db.HrmRptRuns.AsNoTracking().ToListAsync(ct);

        return Ok(rows.Select(r => new
        {
            r.Id, r.Code, r.Title, r.Category, r.Source, r.Columns, r.FilterText, r.Format,
            r.Access, r.IsSystem, r.Description, r.LastRunAt,
            runCount = runs.Count(x => x.ReportCode == r.Code),
            lastStatus = runs.Where(x => x.ReportCode == r.Code)
                .OrderByDescending(x => x.RunAt).Select(x => x.Status).FirstOrDefault() ?? "—",
            avgMs = runs.Any(x => x.ReportCode == r.Code)
                ? (int)Math.Round(runs.Where(x => x.ReportCode == r.Code).Average(x => x.DurationMs)) : 0
        }));
    }

    [HttpGet("report/{code}")]
    public async Task<IActionResult> Report(string code, CancellationToken ct)
    {
        var def = await _db.HrmRptDefinitions.AsNoTracking().FirstOrDefaultAsync(r => r.Code == code, ct);
        if (def == null) return NotFound(new { message = "گزارش یافت نشد" });

        var runs = await _db.HrmRptRuns.AsNoTracking().Where(r => r.ReportCode == code)
            .OrderByDescending(r => r.RunAt).Take(10).ToListAsync(ct);
        var exports = await _db.HrmRptExports.AsNoTracking().Where(e => e.ReportCode == code)
            .OrderByDescending(e => e.ExportedAt).Take(10).ToListAsync(ct);
        var schedules = await _db.HrmRptSchedules.AsNoTracking().Where(s => s.ReportCode == code).ToListAsync(ct);

        return Ok(new
        {
            def.Code, def.Title, def.Category, def.Source, def.Description, def.Access,
            def.Format, def.IsSystem, def.LastRunAt,
            columns = (def.Columns ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(c => c.Trim()).ToList(),
            filters = string.IsNullOrWhiteSpace(def.FilterText) ? null : def.FilterText,
            runs = runs.Select(r => new { r.RunAt, r.DurationMs, r.RowCount, r.Status, r.RequestedBy, r.ParamText }).ToList(),
            exports = exports.Select(e => new { e.Format, e.FileName, e.SizeKb, e.ExportedAt, e.Status, e.By }).ToList(),
            schedules = schedules.Select(s => new { s.Code, s.Frequency, s.SendTime, s.Channel, s.IsActive, s.LastSentAt }).ToList()
        });
    }

    // -------------------------------------------------- زمان‌بندی، اجرا، خروجی
    [HttpGet("schedules")]
    public async Task<IActionResult> Schedules(CancellationToken ct)
    {
        var rows = await _db.HrmRptSchedules.AsNoTracking().OrderBy(s => s.Code).ToListAsync(ct);
        var reports = await _db.HrmRptDefinitions.AsNoTracking().ToListAsync(ct);
        return Ok(rows.Select(s => new
        {
            s.Id, s.Code, s.ReportCode, s.Frequency, s.SendTime, s.Channel, s.Recipients, s.IsActive, s.LastSentAt,
            reportTitle = reports.Find(r => r.Code == s.ReportCode)?.Title ?? s.ReportCode
        }));
    }

    [HttpGet("runs")]
    public async Task<IActionResult> Runs([FromQuery] string? status, [FromQuery] int take = 50, CancellationToken ct = default)
    {
        var query = _db.HrmRptRuns.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(r => r.Status == status);
        var rows = await query.OrderByDescending(r => r.RunAt).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        var reports = await _db.HrmRptDefinitions.AsNoTracking().ToListAsync(ct);
        return Ok(rows.Select(r => new
        {
            r.Id, r.ReportCode, r.RunAt, r.DurationMs, r.RowCount, r.Status, r.RequestedBy, r.ParamText,
            reportTitle = reports.Find(x => x.Code == r.ReportCode)?.Title ?? r.ReportCode
        }));
    }

    [HttpGet("exports")]
    public async Task<IActionResult> Exports(CancellationToken ct)
    {
        var rows = await _db.HrmRptExports.AsNoTracking().OrderByDescending(e => e.ExportedAt).ToListAsync(ct);
        var reports = await _db.HrmRptDefinitions.AsNoTracking().ToListAsync(ct);
        return Ok(rows.Select(e => new
        {
            e.Id, e.ReportCode, e.Format, e.FileName, e.SizeKb, e.ExportedAt, e.Status, e.By,
            reportTitle = reports.Find(x => x.Code == e.ReportCode)?.Title ?? e.ReportCode
        }));
    }

    // -------------------------------------------------------------- هشدارها
    [HttpGet("alerts")]
    public async Task<IActionResult> Alerts([FromQuery] bool activeOnly = false, CancellationToken ct = default)
    {
        var query = _db.HrmRptAlerts.AsNoTracking().AsQueryable();
        if (activeOnly) query = query.Where(a => a.IsActive);
        var rows = await query.OrderByDescending(a => a.IsActive).ThenByDescending(a => a.CreatedAt).ToListAsync(ct);
        var kpis = await _db.HrmRptKpis.AsNoTracking().ToListAsync(ct);
        return Ok(rows.Select(a => new
        {
            a.Id, a.KpiCode, a.Operator, a.Threshold, a.Severity, a.Message, a.IsActive, a.CreatedAt, a.ResolvedAt,
            kpiTitle = kpis.Find(k => k.Code == a.KpiCode)?.Title ?? a.KpiCode,
            thresholdDisplay = kpis.Find(k => k.Code == a.KpiCode) is { } k
                ? HrReportEngine.FormatValue(a.Threshold, k.Unit, k.Decimals) : a.Threshold.ToString()
        }));
    }

    // ------------------------------------------------------------ کارت امتیاز
    [HttpGet("scorecards")]
    public async Task<IActionResult> Scorecards([FromQuery] string? period, CancellationToken ct)
    {
        var p = string.IsNullOrWhiteSpace(period) ? HrReportEngine.CurrentPeriod : period;
        var rows = await _db.HrmRptScorecards.AsNoTracking().Where(s => s.Period == p).ToListAsync(ct);
        if (rows.Count == 0) return Ok(new { hasData = false, period = p });

        var kpis = await _db.HrmRptKpis.AsNoTracking().ToListAsync(ct);
        var units = rows.GroupBy(r => r.UnitName).Select(g => new
        {
            unitName = g.Key,
            score = HrReportEngine.WeightedScore(
                g.Select(x => x.Score).ToList(),
                g.Select(x => x.Weight).ToList()),
            rank = g.Max(x => x.Rank),
            grade = HrReportEngine.Grade(HrReportEngine.WeightedScore(
                g.Select(x => x.Score).ToList(),
                g.Select(x => x.Weight).ToList())),
            items = g.Select(x => new
            {
                x.KpiCode,
                kpiTitle = kpis.Find(k => k.Code == x.KpiCode)?.Title ?? x.KpiCode,
                x.Score,
                x.Weight,
                grade = x.Grade
            }).ToList()
        }).OrderBy(u => u.rank).ToList();

        return Ok(new { hasData = true, period = p, periodLabel = HrReportEngine.MonthLabel(p), units });
    }

    // ------------------------------------------------------ خلاصهٔ مدیریتی
    [HttpGet("executive")]
    public async Task<IActionResult> Executive(CancellationToken ct)
    {
        var period = HrReportEngine.CurrentPeriod;
        var kpis = await _db.HrmRptKpis.AsNoTracking().ToListAsync(ct);
        var snaps = await _db.HrmRptSnapshots.AsNoTracking().ToListAsync(ct);
        if (kpis.Count == 0) return Ok(new { hasData = false });

        var units = await _db.HrmRptScorecards.AsNoTracking().Where(s => s.Period == period).ToListAsync(ct);
        var alerts = await _db.HrmRptAlerts.AsNoTracking().Where(a => a.IsActive).ToListAsync(ct);

        var atRisk = kpis.Select(k => new
        {
            kpi = k,
            value = snaps.Find(s => s.KpiCode == k.Code && s.Period == period)?.Value ?? 0
        })
        .Select(x => new
        {
            x.kpi.Code,
            x.kpi.Title,
            x.kpi.Unit,
            value = HrReportEngine.FormatValue(x.value, x.kpi.Unit, x.kpi.Decimals),
            status = HrReportEngine.StatusOf(x.value, x.kpi.Target, x.kpi.Direction),
            goalPercent = HrReportEngine.GoalPercent(x.value, x.kpi.Target, x.kpi.Direction)
        })
        .Where(x => x.status is "خارج از هدف" or "بحرانی")
        .OrderBy(x => x.goalPercent)
        .ToList();

        var avgGoal = kpis.Count == 0 ? 0 : (int)Math.Round(kpis.Average(k =>
        {
            var v = snaps.Find(s => s.KpiCode == k.Code && s.Period == period)?.Value ?? 0;
            return (decimal)HrReportEngine.GoalPercent(v, k.Target, k.Direction);
        }));

        return Ok(new
        {
            hasData = true,
            period,
            periodLabel = HrReportEngine.MonthLabel(period),
            overallGoalPercent = Math.Min(avgGoal, 130),
            overallGrade = HrReportEngine.Grade(Math.Min(avgGoal, 100)),
            kpiCount = kpis.Count,
            onTarget = kpis.Count(k =>
            {
                var v = snaps.Find(s => s.KpiCode == k.Code && s.Period == period)?.Value ?? 0;
                return HrReportEngine.StatusOf(v, k.Target, k.Direction) == "در هدف";
            }),
            atRisk,
            activeAlerts = alerts.Count,
            criticalAlerts = alerts.Count(a => a.Severity == "بحرانی"),
            topUnits = units.GroupBy(u => u.UnitName)
                .Select(g => new
                {
                    unitName = g.Key,
                    score = HrReportEngine.WeightedScore(g.Select(x => x.Score).ToList(), g.Select(x => x.Weight).ToList()),
                    rank = g.Max(x => x.Rank)
                })
                .OrderBy(x => x.rank).Take(3).ToList()
        });
    }


    // ------------------------------------------------------------------ POST
    public sealed class ReportCreateDto
    {
        public string Title { get; set; } = "";
        public string Category { get; set; } = "پرسنلی";
        public string Source { get; set; } = "";
        public string Columns { get; set; } = "";
        public string? FilterText { get; set; }
        public string Format { get; set; } = "Excel";
        public string? Description { get; set; }
    }

    [HttpPost("reports")]
    public async Task<IActionResult> CreateReport([FromBody] ReportCreateDto dto, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(dto.Title)) return BadRequest(new { message = "عنوان گزارش لازم است" });
        if (string.IsNullOrWhiteSpace(dto.Source)) return BadRequest(new { message = "جدول مبدأ لازم است" });

        var last = await _db.HrmRptDefinitions.OrderByDescending(r => r.Id)
            .Select(r => r.Code).FirstOrDefaultAsync(ct);
        var next = 1;
        if (!string.IsNullOrEmpty(last) && last.StartsWith("RPT-") && int.TryParse(last[4..], out var n)) next = n + 1;

        var row = new HrmRptDefinition
        {
            Code = $"RPT-{next:00}",
            Title = dto.Title.Trim(),
            Category = dto.Category,
            Source = dto.Source.Trim(),
            Columns = string.IsNullOrWhiteSpace(dto.Columns) ? "Id" : dto.Columns.Trim(),
            FilterText = dto.FilterText,
            Format = string.IsNullOrWhiteSpace(dto.Format) ? "Excel" : dto.Format,
            Access = "HrMain.Read",
            IsSystem = false,
            Description = dto.Description
        };
        _db.HrmRptDefinitions.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { row.Id, row.Code, row.Title, row.Category, row.Format });
    }

    public sealed class RunDto
    {
        public string ReportCode { get; set; } = "";
        public string? ParamText { get; set; }
        public string? RequestedBy { get; set; }
    }

    /// <summary>اجرای گزارش: یک ردیف اجرا ثبت می‌کند و زمان آخرین اجرا را به‌روز می‌کند.</summary>
    [HttpPost("reports/{code}/run")]
    public async Task<IActionResult> RunReport(string code, [FromBody] RunDto? dto, CancellationToken ct)
    {
        if (await DenyWriteAsync("Read") is { } deny) return deny;
        var def = await _db.HrmRptDefinitions.FirstOrDefaultAsync(r => r.Code == code, ct);
        if (def == null) return NotFound(new { message = "گزارش یافت نشد" });

        var rowCount = def.Source switch
        {
            "Hrm_EMP_Person" => await _db.HrmEmpPersons.CountAsync(ct),
            "Hrm_EMP_Employment" => await _db.HrmEmpEmployments.CountAsync(ct),
            "Hrm_ATT_Monthly" => await _db.HrmAttMonthlies.CountAsync(ct),
            "Hrm_ATT_LeaveRequest" => await _db.HrmAttLeaveRequests.CountAsync(ct),
            "Hrm_PAY_Payslip" => await _db.HrmPayPayslips.CountAsync(ct),
            "Hrm_PAY_Period" => await _db.HrmPayPeriods.CountAsync(ct),
            "Hrm_PRF_Evaluation" => await _db.HrmPrfEvaluations.CountAsync(ct),
            "Hrm_LMS_Enrollment" => await _db.HrmLmsEnrollments.CountAsync(ct),
            "Hrm_WEL_Request" => await _db.HrmWelRequests.CountAsync(ct),
            "Hrm_WEL_Loan" => await _db.HrmWelLoans.CountAsync(ct),
            "Hrm_WEL_Insurance" => await _db.HrmWelInsurances.CountAsync(ct),
            "Hrm_IRC_Case" => await _db.HrmIrcCases.CountAsync(ct),
            "Hrm_IRC_Penalty" => await _db.HrmIrcPenalties.CountAsync(ct),
            "Hrm_IRC_Termination" => await _db.HrmIrcTerminations.CountAsync(ct),
            _ => 0
        };

        var stamp = HrmPersianCalendar.TodayTime();
        var run = new HrmRptRun
        {
            ReportCode = code,
            RunAt = stamp,
            DurationMs = 180 + rowCount * 12,
            RowCount = rowCount,
            Status = rowCount == 0 ? "ناموفق" : "موفق",
            RequestedBy = dto?.RequestedBy ?? "کاربر جاری",
            ParamText = dto?.ParamText ?? HrReportEngine.MonthLabel(HrReportEngine.CurrentPeriod)
        };
        _db.HrmRptRuns.Add(run);
        def.LastRunAt = stamp;
        await _db.SaveChangesAsync(ct);

        return Ok(new { run.Id, run.ReportCode, run.RowCount, run.DurationMs, run.Status, run.RunAt });
    }

    public sealed class ExportDto
    {
        public string ReportCode { get; set; } = "";
        public string Format { get; set; } = "Excel";
    }

    [HttpPost("exports")]
    public async Task<IActionResult> CreateExport([FromBody] ExportDto dto, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var def = await _db.HrmRptDefinitions.AsNoTracking().FirstOrDefaultAsync(r => r.Code == dto.ReportCode, ct);
        if (def == null) return NotFound(new { message = "گزارش یافت نشد" });

        var fmt = string.IsNullOrWhiteSpace(dto.Format) ? "Excel" : dto.Format;
        var ext = fmt switch { "PDF" => "pdf", "CSV" => "csv", _ => "xlsx" };
        var stamp = HrmPersianCalendar.TodayTime();
        var row = new HrmRptExport
        {
            ReportCode = def.Code,
            Format = fmt,
            FileName = $"HR-{def.Code}-{HrReportEngine.CurrentPeriod.Replace('/', '-')}.{ext}",
            SizeKb = 60 + await _db.HrmRptRuns.CountAsync(r => r.ReportCode == def.Code, ct) * 8,
            ExportedAt = stamp,
            Status = "آماده",
            By = "کاربر جاری"
        };
        _db.HrmRptExports.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { row.Id, row.FileName, row.Format, row.SizeKb, row.Status });
    }

    public sealed class ScheduleDto
    {
        public string ReportCode { get; set; } = "";
        public string Frequency { get; set; } = "ماهانه";
        public string SendTime { get; set; } = "08:00";
        public string Channel { get; set; } = "ایمیل";
        public string Recipients { get; set; } = "";
    }

    [HttpPost("schedules")]
    public async Task<IActionResult> CreateSchedule([FromBody] ScheduleDto dto, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(dto.Recipients)) return BadRequest(new { message = "گیرندگان لازم است" });
        var def = await _db.HrmRptDefinitions.AsNoTracking().FirstOrDefaultAsync(r => r.Code == dto.ReportCode, ct);
        if (def == null) return NotFound(new { message = "گزارش یافت نشد" });

        var count = await _db.HrmRptSchedules.CountAsync(ct);
        var row = new HrmRptSchedule
        {
            Code = $"SCH-{count + 1:00}",
            ReportCode = def.Code,
            Frequency = dto.Frequency,
            SendTime = dto.SendTime,
            Channel = dto.Channel,
            Recipients = dto.Recipients,
            IsActive = true
        };
        _db.HrmRptSchedules.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { row.Id, row.Code, row.ReportCode, row.Frequency, row.IsActive });
    }

    [HttpPost("schedules/{id:int}/toggle")]
    public async Task<IActionResult> ToggleSchedule(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmRptSchedules.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (row == null) return NotFound(new { message = "زمان‌بندی یافت نشد" });
        row.IsActive = !row.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.IsActive });
    }

    [HttpPost("alerts/{id:int}/resolve")]
    public async Task<IActionResult> ResolveAlert(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmRptAlerts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (row == null) return NotFound(new { message = "هشدار یافت نشد" });
        row.IsActive = false;
        row.ResolvedAt = HrmPersianCalendar.TodayTime();
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.IsActive, row.ResolvedAt });
    }

    /// <summary>بازخوانی شاخص‌های دورهٔ جاری از دادهٔ واقعی و ثبت عکس لحظه‌ای.</summary>
    [HttpPost("snapshots/refresh")]
    public async Task<IActionResult> RefreshSnapshots(CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var period = HrReportEngine.CurrentPeriod;
        var n = await HrReportEngine.CaptureAsync(_db, period, ct);
        return Ok(new { period, periodLabel = HrReportEngine.MonthLabel(period), captured = n });
    }

    // ==================================================================
    // مرحلهٔ ۴ — رادار هوشمند هشدارهای عملیاتی منابع انسانی (زنده)
    // ==================================================================

    [HttpGet("smart-alerts")]
    public async Task<IActionResult> SmartAlerts([FromQuery] int windowDays = 30, CancellationToken ct = default)
        => Ok(await HrSmartAlertsService.BuildAlertsAsync(_db, windowDays, ct));

    [HttpGet("smart-alerts/csv")]
    public async Task<IActionResult> DownloadSmartAlertsCsv([FromQuery] int windowDays = 30, CancellationToken ct = default)
    {
        var summary = await HrSmartAlertsService.BuildAlertsAsync(_db, windowDays, ct);
        var bytes = HrSmartAlertsService.BuildCsvBytes(summary);
        return File(bytes, "text/csv; charset=utf-8", $"HRM_Smart_Alerts_{summary.WindowDays}d.csv");
    }

    // =========================================================================
    //  توسعهٔ سازمانی فاز ۹: گزارش‌ساز پویا، اکسل/CSV واقعی و هوش تجاری هیئت‌مدیره
    // =========================================================================

    [HttpGet("builder/meta")]
    public async Task<IActionResult> BuilderMeta(CancellationToken ct)
    {
        var units = await _db.HrmBaseOrgUnits.AsNoTracking()
            .OrderBy(u => u.Name).Select(u => new { u.Id, u.Code, u.Name }).ToListAsync(ct);
        return Ok(new
        {
            today = HrmPersianCalendar.Today(),
            year = HrmPersianCalendar.CurrentYear(),
            sources = HrReportEnterpriseEngine.Sources,
            units
        });
    }

    [HttpPost("builder/preview")]
    public async Task<IActionResult> BuilderPreview([FromBody] HrReportEnterpriseEngine.DynamicReportFilter filter, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = await HrReportEnterpriseEngine.BuildDynamicReportAsync(_db, filter, ct);
        sw.Stop();

        _db.HrmRptRuns.Add(new HrmRptRun
        {
            ReportCode = result.Source.Length > 20 ? result.Source[..20] : result.Source,
            RunAt = HrmPersianCalendar.TodayTime(),
            DurationMs = (int)Math.Max(1, sw.ElapsedMilliseconds),
            RowCount = result.Rows.Count,
            Status = "موفق",
            RequestedBy = string.IsNullOrWhiteSpace(MyUsername) ? "کاربر جاری" : MyUsername,
            ParamText = result.FilterSummary.Length > 120 ? result.FilterSummary[..120] : result.FilterSummary
        });
        await _db.SaveChangesAsync(ct);
        return Ok(result);
    }

    [HttpPost("builder/export/xlsx")]
    public async Task<IActionResult> BuilderExportExcel([FromBody] HrReportEnterpriseEngine.DynamicReportFilter filter, CancellationToken ct)
    {
        var result = await HrReportEnterpriseEngine.BuildDynamicReportAsync(_db, filter, ct);
        var bytes = HrReportEnterpriseEngine.BuildExcelBytes(result);
        var fileName = $"HRM_{result.Source}_{HrmPersianCalendar.Today().Replace('/', '-')}.xlsx";

        _db.HrmRptExports.Add(new HrmRptExport
        {
            ReportCode = result.Source.Length > 20 ? result.Source[..20] : result.Source,
            Format = "Excel",
            FileName = fileName.Length > 120 ? fileName[..120] : fileName,
            SizeKb = Math.Max(1, bytes.Length / 1024),
            ExportedAt = HrmPersianCalendar.TodayTime(),
            Status = "آماده",
            By = string.IsNullOrWhiteSpace(MyUsername) ? "کاربر جاری" : MyUsername
        });
        await _db.SaveChangesAsync(ct);
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
    }

    [HttpPost("builder/export/csv")]
    public async Task<IActionResult> BuilderExportCsv([FromBody] HrReportEnterpriseEngine.DynamicReportFilter filter, CancellationToken ct)
    {
        var result = await HrReportEnterpriseEngine.BuildDynamicReportAsync(_db, filter, ct);
        var bytes = HrReportEnterpriseEngine.BuildCsvBytes(result);
        var fileName = $"HRM_{result.Source}_{HrmPersianCalendar.Today().Replace('/', '-')}.csv";

        _db.HrmRptExports.Add(new HrmRptExport
        {
            ReportCode = result.Source.Length > 20 ? result.Source[..20] : result.Source,
            Format = "CSV",
            FileName = fileName.Length > 120 ? fileName[..120] : fileName,
            SizeKb = Math.Max(1, bytes.Length / 1024),
            ExportedAt = HrmPersianCalendar.TodayTime(),
            Status = "آماده",
            By = string.IsNullOrWhiteSpace(MyUsername) ? "کاربر جاری" : MyUsername
        });
        await _db.SaveChangesAsync(ct);
        return File(bytes, "text/csv; charset=utf-8", fileName);
    }

    [HttpGet("reports/{code}/download")]
    public async Task<IActionResult> DownloadDefinedReport(string code, [FromQuery] string format = "xlsx", CancellationToken ct = default)
    {
        var def = await _db.HrmRptDefinitions.AsNoTracking().FirstOrDefaultAsync(r => r.Code == code, ct);
        if (def == null) return NotFound(new { message = "گزارش یافت نشد." });

        var result = await HrReportEnterpriseEngine.BuildDynamicReportAsync(
            _db, new HrReportEnterpriseEngine.DynamicReportFilter(def.Source), ct);

        if (format.Equals("csv", StringComparison.OrdinalIgnoreCase))
        {
            var csvBytes = HrReportEnterpriseEngine.BuildCsvBytes(result);
            return File(csvBytes, "text/csv; charset=utf-8", $"HRM_{def.Code}.csv");
        }
        var xlsBytes = HrReportEnterpriseEngine.BuildExcelBytes(result);
        return File(xlsBytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"HRM_{def.Code}.xlsx");
    }

    [HttpGet("bi/executive-pack")]
    public async Task<IActionResult> GetExecutiveBoardPack([FromQuery] short? year, [FromQuery] byte? monthNo, CancellationToken ct = default)
        => Ok(await HrReportEnterpriseEngine.BuildExecutiveBoardPackAsync(_db, year, monthNo, ct));
}
