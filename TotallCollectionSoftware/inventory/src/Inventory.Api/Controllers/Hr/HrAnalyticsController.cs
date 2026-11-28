using Inventory.Api.Data;
using Inventory.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers;

/// <summary>
/// فاز ۱۵ — داشبورد تحلیلی منابع انسانی (Hrm_ANL_*).
/// زنجیره: تعریف شاخص → داشبورد و ویجت → هدف → عکس وضعیت → قاعدهٔ هشدار → هشدار →
/// پیش‌بینی نیرو → بینش تحلیلی. علاوه بر CRUD، endpoint «live» شاخص‌ها را از
/// دادهٔ واقعی فازهای ۱ تا ۱۴ محاسبه می‌کند.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class HrAnalyticsController : RbacControllerBase
{
    private readonly AppDbContext _db;
    public HrAnalyticsController(AppDbContext db) : base(db) => _db = db;

    private async Task<IActionResult?> DenyWriteAsync(string action)
    {
        if (await ForbiddenUnlessAnyAsync("HrMain", action, "Manage") is null) return null;
        return await ForbiddenUnlessAnyAsync("HrCore", action, "Manage");
    }

    private static readonly string[] Audiences = HrAnalyticsEngine.Audiences;
    private static readonly string[] DashboardPeriods = HrAnalyticsEngine.DashboardPeriods;
    private static readonly string[] DashboardStatuses = HrAnalyticsEngine.DashboardStatuses;
    private static readonly string[] WidgetKinds = HrAnalyticsEngine.WidgetKinds;
    private static readonly string[] WidgetSizes = HrAnalyticsEngine.WidgetSizes;
    private static readonly string[] Categories = HrAnalyticsEngine.Categories;
    private static readonly string[] Units = HrAnalyticsEngine.Units;
    private static readonly string[] Directions = HrAnalyticsEngine.Directions;
    private static readonly string[] SnapshotStatuses = HrAnalyticsEngine.SnapshotStatuses;
    private static readonly string[] SnapshotScopes = HrAnalyticsEngine.SnapshotScopes;
    private static readonly string[] TargetStatuses = HrAnalyticsEngine.TargetStatuses;
    private static readonly string[] RuleOperators = HrAnalyticsEngine.RuleOperators;
    private static readonly string[] Severities = HrAnalyticsEngine.Severities;
    private static readonly string[] AlertStatuses = HrAnalyticsEngine.AlertStatuses;
    private static readonly string[] Horizons = HrAnalyticsEngine.Horizons;
    private static readonly string[] Scenarios = HrAnalyticsEngine.Scenarios;
    private static readonly string[] InsightStatuses = HrAnalyticsEngine.InsightStatuses;

    private static string? Cl(string? v, int max)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var t = v.Trim();
        return t.Length <= max ? t : t[..max];
    }

    private static bool Valid(string? value, string[] allowed)
        => !string.IsNullOrWhiteSpace(value) && allowed.Contains(value.Trim());

    // ================================================================== خلاصه و شاخص زنده
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var dashboards = await _db.HrmAnlDashboards.AsNoTracking().ToListAsync(ct);
        var widgets = await _db.HrmAnlWidgets.AsNoTracking().CountAsync(ct);
        var metrics = await _db.HrmAnlMetrics.AsNoTracking().ToListAsync(ct);
        var snapshots = await _db.HrmAnlSnapshots.AsNoTracking().ToListAsync(ct);
        var values = await _db.HrmAnlSnapshotValues.AsNoTracking().ToListAsync(ct);
        var targets = await _db.HrmAnlTargets.AsNoTracking().ToListAsync(ct);
        var rules = await _db.HrmAnlAlertRules.AsNoTracking().ToListAsync(ct);
        var alerts = await _db.HrmAnlAlerts.AsNoTracking().ToListAsync(ct);
        var forecasts = await _db.HrmAnlForecasts.AsNoTracking().ToListAsync(ct);
        var insights = await _db.HrmAnlInsights.AsNoTracking().ToListAsync(ct);

        var latest = snapshots.OrderByDescending(s => s.Period).ThenByDescending(s => s.Id).FirstOrDefault();
        var latestValues = latest == null ? new List<HrmAnlSnapshotValue>() : values.Where(v => v.SnapshotId == latest.Id).ToList();

        return Ok(new
        {
            hasData = metrics.Count > 0,
            dashboards = new
            {
                total = dashboards.Count,
                active = dashboards.Count(d => d.Status == "فعال"),
                widgets,
                defaultDashboard = dashboards.FirstOrDefault(d => d.IsDefault)?.Title
            },
            metrics = new
            {
                total = metrics.Count,
                active = metrics.Count(m => m.IsActive),
                byCategory = Categories.Select(c => new
                {
                    category = c,
                    count = metrics.Count(m => m.Category == c)
                }).ToList(),
                withTarget = targets.Select(t => t.MetricId).Distinct().Count()
            },
            snapshots = new
            {
                total = snapshots.Count,
                finalized = snapshots.Count(s => s.Status == "نهایی"),
                draft = snapshots.Count(s => s.Status == "پیش‌نویس"),
                values = values.Count,
                latestPeriod = latest?.Period,
                latestStatus = latest?.Status
            },
            lastPeriod = new
            {
                period = latest?.Period,
                onTarget = latestValues.Count(v => v.Status == "بهتر"),
                offTarget = latestValues.Count(v => v.Status == "بدتر"),
                flat = latestValues.Count(v => v.Status == "بی‌تغییر"),
                coverage = latestValues.Count == 0
                    ? 0
                    : (int)Math.Round(latestValues.Average(v => (double)v.Percent))
            },
            targets = new
            {
                total = targets.Count,
                active = targets.Count(t => t.Status == "فعال"),
                periods = targets.Select(t => t.Period).Distinct().Count()
            },
            alerts = new
            {
                rules = rules.Count,
                activeRules = rules.Count(r => r.IsActive),
                total = alerts.Count,
                open = alerts.Count(a => a.Status == "باز"),
                reviewing = alerts.Count(a => a.Status == "بررسی‌شده"),
                closed = alerts.Count(a => a.Status == "بسته"),
                high = alerts.Count(a => a.Severity == "بالا" && a.Status != "بسته")
            },
            forecasts = new
            {
                total = forecasts.Count,
                shortage = forecasts.Where(f => f.Gap > 0).Sum(f => f.Gap),
                surplus = forecasts.Where(f => f.Gap < 0).Sum(f => -f.Gap),
                units = forecasts.Select(f => f.UnitName).Distinct().Count()
            },
            insights = new
            {
                total = insights.Count,
                published = insights.Count(i => i.Status == "منتشرشده"),
                draft = insights.Count(i => i.Status == "پیش‌نویس")
            }
        });
    }

    /// <summary>شاخص‌های زنده: محاسبهٔ واقعی از دادهٔ فازهای ۱ تا ۱۴ به همراه هدف دورهٔ جاری.</summary>
    [HttpGet("live")]
    public async Task<IActionResult> Live([FromQuery] string? period, CancellationToken ct)
    {
        var p = string.IsNullOrWhiteSpace(period) ? "1405/09" : period.Trim();
        if (!HrAnalyticsEngine.IsPeriod(p))
            return BadRequest(new { message = "دوره باید به شکل ۱۴۰۵/۰۹ باشد." });

        var persons = await _db.HrmEmpPersons.AsNoTracking().CountAsync(x => x.IsActive, ct);
        var orgUnits = await _db.HrmBaseOrgUnits.AsNoTracking().CountAsync(ct);
        var hires = await _db.HrmRecHires.AsNoTracking().CountAsync(ct);
        var applications = await _db.HrmRecApplications.AsNoTracking().CountAsync(ct);
        var positions = await _db.HrmSucKeyPositions.AsNoTracking().Where(x => x.Status == "فعال").Select(x => x.Id).ToListAsync(ct);
        var successors = await _db.HrmSucSuccessors.AsNoTracking().Where(x => x.Status == "فعال").ToListAsync(ct);
        var covered = positions.Count(id => successors.Any(s => s.KeyPositionId == id));
        var readyNow = successors.Count(s => s.Readiness == "آمادهٔ انتصاب");
        var plans = await _db.HrmSucDevPlans.AsNoTracking().ToListAsync(ct);
        var devProgress = plans.Count == 0 ? 0 : (int)Math.Round(plans.Average(x => (double)x.ProgressPercent));
        var tierA = await _db.HrmSucMembers.AsNoTracking().CountAsync(x => x.Tier == "A" && x.Status == "فعال", ct);
        var enrollments = await _db.HrmLmsEnrollments.AsNoTracking().CountAsync(ct);
        var welRequests = await _db.HrmWelRequests.AsNoTracking().CountAsync(ct);
        var openAlerts = await _db.HrmAnlAlerts.AsNoTracking().CountAsync(x => x.Status == "باز", ct);
        var published = await _db.HrmAnlInsights.AsNoTracking().CountAsync(x => x.Status == "منتشرشده", ct);
        var evaluations = await _db.HrmPrfEvaluations.AsNoTracking().CountAsync(ct);

        var targets = await _db.HrmAnlTargets.AsNoTracking().Where(t => t.Period == p).ToListAsync(ct);
        var metrics = await _db.HrmAnlMetrics.AsNoTracking().Where(m => m.IsActive).ToListAsync(ct);

        var raw = new (string Code, string Title, string Category, string Unit, string Direction, decimal Value, string Source)[]
        {
            ("EMP-HEADCOUNT", "پرسنل فعال", "نیرو", "نفر", "بالاتر بهتر", persons, "فاز ۲ — پرسنل"),
            ("EMP-ORG", "واحدهای سازمانی", "نیرو", "نفر", "بالاتر بهتر", orgUnits, "فاز ۱ — پایه و سازمان"),
            ("REC-HIRES", "استخدام‌های ثبت‌شده", "جذب", "نفر", "بالاتر بهتر", hires, "فاز ۱۳ — کارگزینی"),
            ("REC-PIPELINE", "درخواست‌های شغلی", "جذب", "نفر", "بالاتر بهتر", applications, "فاز ۱۳ — کارگزینی"),
            ("SUC-COVERAGE", "پوشش جانشینی", "توسعه", "درصد", "بالاتر بهتر",
                positions.Count == 0 ? 0 : (int)Math.Round(covered * 100.0 / positions.Count), "فاز ۱۴ — جانشین‌پروری"),
            ("SUC-READY", "جانشین آمادهٔ انتصاب", "توسعه", "نفر", "بالاتر بهتر", readyNow, "فاز ۱۴ — جانشین‌پروری"),
            ("DEV-PROGRESS", "میانگین پیشرفت برنامهٔ توسعه", "توسعه", "درصد", "بالاتر بهتر", devProgress, "فاز ۱۴ — جانشین‌پروری"),
            ("TAL-TIERA", "اعضای رتبهٔ A", "توسعه", "نفر", "بالاتر بهتر", tierA, "فاز ۱۴ — جانشین‌پروری"),
            ("TRN-ENROLL", "ثبت‌نام‌های آموزشی", "عملکرد", "نفر", "بالاتر بهتر", enrollments, "فاز ۶ — آموزش"),
            ("PRF-EVAL", "ارزیابی‌های عملکرد", "عملکرد", "نفر", "بالاتر بهتر", evaluations, "فاز ۵ — عملکرد"),
            ("WEL-REQ", "درخواست‌های رفاهی", "رفاه", "نفر", "پایین‌تر بهتر", welRequests, "فاز ۷ — رفاه"),
            ("ANL-ALERT", "هشدارهای باز", "ایمنی", "نفر", "پایین‌تر بهتر", openAlerts, "فاز ۱۵ — تحلیل"),
            ("ANL-INSIGHT", "بینش‌های منتشرشده", "نیرو", "نفر", "بالاتر بهتر", published, "فاز ۱۵ — تحلیل")
        };

        var items = raw.Select(r =>
        {
            var target = targets.FirstOrDefault(t => metrics.Any(m => m.Id == t.MetricId && m.Code == r.Code))?.TargetValue ?? 0m;
            var direction = metrics.FirstOrDefault(m => m.Code == r.Code)?.Direction ?? r.Direction;
            return new
            {
                code = r.Code, title = r.Title, category = r.Category, unit = r.Unit,
                direction, source = r.Source, value = r.Value, target,
                percent = HrAnalyticsEngine.AchievementPercent(r.Value, target),
                status = HrAnalyticsEngine.ValueStatus(r.Value, target, direction)
            };
        }).ToList();

        return Ok(new
        {
            period = p,
            generatedAt = DateTime.Now.ToString("yyyy/MM/dd HH:mm"),
            items,
            counts = new
            {
                total = items.Count,
                onTarget = items.Count(i => i.status == "بهتر"),
                offTarget = items.Count(i => i.status == "بدتر"),
                unknown = items.Count(i => i.status == "بی‌تغییر")
            }
        });
    }

    // ================================================================== داشبوردها
    [HttpGet("dashboards")]
    public async Task<IActionResult> GetDashboards([FromQuery] string? status, CancellationToken ct)
    {
        var q = _db.HrmAnlDashboards.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(d => d.Status == status);
        var rows = await q.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Code).ToListAsync(ct);
        var widgets = await _db.HrmAnlWidgets.AsNoTracking()
            .GroupBy(w => w.DashboardId).Select(g => new { DashboardId = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var list = rows.Select(d => new
        {
            d.Id, d.Code, d.Title, d.Audience, d.Period, d.OwnerName, d.Status, d.IsDefault, d.Note,
            widgetCount = widgets.FirstOrDefault(w => w.DashboardId == d.Id)?.Count ?? 0,
            createdAt = d.CreatedAt.ToString("yyyy/MM/dd")
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record DashboardInput(string? Code, string? Title, string? Audience, string? Period,
                                        string? OwnerName, string? Status, bool? IsDefault, string? Note);

    [HttpPost("dashboards")]
    public async Task<IActionResult> CreateDashboard([FromBody] DashboardInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 100);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان داشبورد الزامی است." });
        if (!Valid(input.Audience, Audiences))
            return BadRequest(new { message = "مخاطب داشبورد باید «مدیریت ارشد»، «مدیران»، «منابع انسانی» یا «همه» باشد." });
        if (!Valid(input.Period, DashboardPeriods))
            return BadRequest(new { message = "دورهٔ به‌روزرسانی باید «روزانه»، «هفتگی»، «ماهانه» یا «فصلی» باشد." });
        var status = Cl(input.Status, 20) ?? "فعال";
        if (!Valid(status, DashboardStatuses))
            return BadRequest(new { message = "وضعیت داشبورد باید «فعال» یا «غیرفعال» باشد." });
        if (await _db.HrmAnlDashboards.AnyAsync(d => d.Code == code, ct))
            return Conflict(new { message = "داشبوردی با این کد ثبت شده است." });
        var row = new HrmAnlDashboard
        {
            Code = code, Title = title, Audience = input.Audience!.Trim(), Period = input.Period!.Trim(),
            OwnerName = Cl(input.OwnerName, 80), Status = status,
            IsDefault = input.IsDefault ?? false, Note = Cl(input.Note, 200), CreatedAt = DateTime.Now
        };
        if (row.IsDefault)
            foreach (var other in await _db.HrmAnlDashboards.Where(d => d.IsDefault).ToListAsync(ct))
                other.IsDefault = false;
        _db.HrmAnlDashboards.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "داشبورد ثبت شد." });
    }

    [HttpPut("dashboards/{id:int}")]
    public async Task<IActionResult> UpdateDashboard(int id, [FromBody] DashboardInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAnlDashboards.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (row == null) return NotFound(new { message = "داشبورد یافت نشد." });
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 100);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان داشبورد الزامی است." });
        if (!Valid(input.Audience, Audiences))
            return BadRequest(new { message = "مخاطب داشبورد باید «مدیریت ارشد»، «مدیران»، «منابع انسانی» یا «همه» باشد." });
        if (!Valid(input.Period, DashboardPeriods))
            return BadRequest(new { message = "دورهٔ به‌روزرسانی باید «روزانه»، «هفتگی»، «ماهانه» یا «فصلی» باشد." });
        if (await _db.HrmAnlDashboards.AnyAsync(d => d.Code == code && d.Id != id, ct))
            return Conflict(new { message = "داشبورد دیگری با این کد وجود دارد." });
        row.Code = code; row.Title = title; row.Audience = input.Audience!.Trim();
        row.Period = input.Period!.Trim(); row.OwnerName = Cl(input.OwnerName, 80); row.Note = Cl(input.Note, 200);
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, DashboardStatuses))
                return BadRequest(new { message = "وضعیت داشبورد باید «فعال» یا «غیرفعال» باشد." });
            row.Status = input.Status.Trim();
        }
        if (input.IsDefault == true)
        {
            foreach (var other in await _db.HrmAnlDashboards.Where(d => d.IsDefault && d.Id != id).ToListAsync(ct))
                other.IsDefault = false;
            row.IsDefault = true;
        }
        else if (input.IsDefault == false) row.IsDefault = false;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "داشبورد ذخیره شد.", id });
    }

    [HttpDelete("dashboards/{id:int}")]
    public async Task<IActionResult> DeleteDashboard(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmAnlDashboards.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (row == null) return NotFound(new { message = "داشبورد یافت نشد." });
        if (row.IsDefault) return Conflict(new { message = "داشبورد پیش‌فرض حذف نمی‌شود؛ ابتدا داشبورد دیگری را پیش‌فرض کنید." });
        var widgets = await _db.HrmAnlWidgets.CountAsync(w => w.DashboardId == id, ct);
        if (widgets > 0)
            return Conflict(new { message = $"این داشبورد {widgets} ویجت دارد؛ ابتدا ویجت‌ها را حذف کنید." });
        _db.HrmAnlDashboards.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "داشبورد حذف شد." });
    }

    // ================================================================== ویجت‌ها
    [HttpGet("widgets")]
    public async Task<IActionResult> GetWidgets([FromQuery] int? dashboardId, CancellationToken ct)
    {
        var q = _db.HrmAnlWidgets.AsNoTracking();
        if (dashboardId is > 0) q = q.Where(w => w.DashboardId == dashboardId);
        var rows = await q.OrderBy(w => w.DashboardId).ThenBy(w => w.OrderNo).ToListAsync(ct);
        var dashboards = await _db.HrmAnlDashboards.AsNoTracking().Select(d => new { d.Id, d.Code, d.Title }).ToListAsync(ct);
        var metrics = await _db.HrmAnlMetrics.AsNoTracking()
            .Select(m => new { m.Id, m.Code, m.Title, m.Unit }).ToListAsync(ct);
        var list = rows.Select(w =>
        {
            var metric = metrics.FirstOrDefault(m => m.Id == w.MetricId);
            return new
            {
                w.Id, w.DashboardId, dashboardCode = dashboards.FirstOrDefault(d => d.Id == w.DashboardId)?.Code,
                dashboardTitle = dashboards.FirstOrDefault(d => d.Id == w.DashboardId)?.Title,
                w.MetricId, metricCode = metric?.Code, metricTitle = metric?.Title, metricUnit = metric?.Unit,
                w.Title, w.Kind, w.Size, w.OrderNo, w.Color, w.WarnBelow, w.Note
            };
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record WidgetInput(int? DashboardId, int? MetricId, string? Title, string? Kind,
                                     string? Size, int? OrderNo, string? Color, decimal? WarnBelow, string? Note);

    [HttpPost("widgets")]
    public async Task<IActionResult> CreateWidget([FromBody] WidgetInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.DashboardId is not > 0) return BadRequest(new { message = "انتخاب داشبورد الزامی است." });
        if (!await _db.HrmAnlDashboards.AnyAsync(d => d.Id == input.DashboardId, ct))
            return NotFound(new { message = "داشبورد یافت نشد." });
        if (input.MetricId is > 0 && !await _db.HrmAnlMetrics.AnyAsync(m => m.Id == input.MetricId, ct))
            return NotFound(new { message = "شاخص انتخاب‌شده یافت نشد." });
        var title = Cl(input.Title, 100);
        if (title == null) return BadRequest(new { message = "عنوان ویجت الزامی است." });
        if (!Valid(input.Kind, WidgetKinds))
            return BadRequest(new { message = "نوع ویجت باید «کارت شاخص»، «نمودار میله‌ای»، «نمودار خطی»، «قیف» یا «ماتریس» باشد." });
        if (!Valid(input.Size, WidgetSizes))
            return BadRequest(new { message = "اندازهٔ ویجت باید S، M یا L باشد." });
        if (input.OrderNo is not (>= 1 and <= 50))
            return BadRequest(new { message = "ترتیب نمایش باید بین ۱ تا ۵۰ باشد." });
        if (input.WarnBelow is < 0)
            return BadRequest(new { message = "آستانهٔ هشدار ویجت نمی‌تواند منفی باشد." });
        if (await _db.HrmAnlWidgets.AnyAsync(w => w.DashboardId == input.DashboardId && w.OrderNo == input.OrderNo, ct))
            return Conflict(new { message = "ترتیب نمایش تکراری است؛ شمارهٔ دیگری انتخاب کنید." });
        var row = new HrmAnlWidget
        {
            DashboardId = input.DashboardId!.Value, MetricId = input.MetricId,
            Title = title, Kind = input.Kind!.Trim(), Size = input.Size!.Trim(),
            OrderNo = input.OrderNo!.Value, Color = Cl(input.Color, 20),
            WarnBelow = input.WarnBelow, Note = Cl(input.Note, 200)
        };
        _db.HrmAnlWidgets.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "ویجت داشبورد ثبت شد." });
    }

    [HttpPut("widgets/{id:int}")]
    public async Task<IActionResult> UpdateWidget(int id, [FromBody] WidgetInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAnlWidgets.FirstOrDefaultAsync(w => w.Id == id, ct);
        if (row == null) return NotFound(new { message = "ویجت یافت نشد." });
        var title = Cl(input.Title, 100);
        if (title == null) return BadRequest(new { message = "عنوان ویجت الزامی است." });
        if (!Valid(input.Kind, WidgetKinds))
            return BadRequest(new { message = "نوع ویجت باید «کارت شاخص»، «نمودار میله‌ای»، «نمودار خطی»، «قیف» یا «ماتریس» باشد." });
        if (!Valid(input.Size, WidgetSizes))
            return BadRequest(new { message = "اندازهٔ ویجت باید S، M یا L باشد." });
        var order = input.OrderNo ?? row.OrderNo;
        if (order is < 1 or > 50)
            return BadRequest(new { message = "ترتیب نمایش باید بین ۱ تا ۵۰ باشد." });
        if (input.WarnBelow is < 0)
            return BadRequest(new { message = "آستانهٔ هشدار ویجت نمی‌تواند منفی باشد." });
        if (await _db.HrmAnlWidgets.AnyAsync(w => w.DashboardId == row.DashboardId && w.OrderNo == order && w.Id != id, ct))
            return Conflict(new { message = "ترتیب نمایش تکراری است؛ شمارهٔ دیگری انتخاب کنید." });
        row.Title = title; row.Kind = input.Kind!.Trim(); row.Size = input.Size!.Trim();
        row.OrderNo = order; row.Color = Cl(input.Color, 20); row.WarnBelow = input.WarnBelow;
        row.Note = Cl(input.Note, 200);
        if (input.MetricId is > 0)
        {
            if (!await _db.HrmAnlMetrics.AnyAsync(m => m.Id == input.MetricId, ct))
                return NotFound(new { message = "شاخص انتخاب‌شده یافت نشد." });
            row.MetricId = input.MetricId;
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "ویجت ذخیره شد.", id });
    }

    [HttpDelete("widgets/{id:int}")]
    public async Task<IActionResult> DeleteWidget(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmAnlWidgets.FirstOrDefaultAsync(w => w.Id == id, ct);
        if (row == null) return NotFound(new { message = "ویجت یافت نشد." });
        _db.HrmAnlWidgets.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "ویجت حذف شد." });
    }

    // ================================================================== شاخص‌ها
    [HttpGet("metrics")]
    public async Task<IActionResult> GetMetrics([FromQuery] string? category, [FromQuery] bool? activeOnly,
                                                CancellationToken ct)
    {
        var q = _db.HrmAnlMetrics.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(category)) q = q.Where(m => m.Category == category);
        if (activeOnly == true) q = q.Where(m => m.IsActive);
        var rows = await q.OrderBy(m => m.Category).ThenBy(m => m.Code).ToListAsync(ct);
        var targets = await _db.HrmAnlTargets.AsNoTracking()
            .GroupBy(t => t.MetricId).Select(g => new { MetricId = g.Key, Count = g.Count() }).ToListAsync(ct);
        var list = rows.Select(m => new
        {
            m.Id, m.Code, m.Title, m.Category, m.Source, m.Unit, m.Direction, m.Formula, m.IsActive,
            targetCount = targets.FirstOrDefault(t => t.MetricId == m.Id)?.Count ?? 0
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record MetricInput(string? Code, string? Title, string? Category, string? Source,
                                     string? Unit, string? Direction, string? Formula, bool? IsActive);

    [HttpPost("metrics")]
    public async Task<IActionResult> CreateMetric([FromBody] MetricInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 100);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان شاخص الزامی است." });
        if (!Valid(input.Category, Categories))
            return BadRequest(new { message = "دستهٔ شاخص باید «نیرو»، «جذب»، «عملکرد»، «توسعه»، «رفاه» یا «ایمنی» باشد." });
        if (!Valid(input.Unit, Units))
            return BadRequest(new { message = "واحد شاخص باید «نفر»، «ریال»، «درصد»، «روز» یا «امتیاز» باشد." });
        if (!Valid(input.Direction, Directions))
            return BadRequest(new { message = "جهت مطلوب شاخص باید «بالاتر بهتر» یا «پایین‌تر بهتر» باشد." });
        if (await _db.HrmAnlMetrics.AnyAsync(m => m.Code == code, ct))
            return Conflict(new { message = "شاخصی با این کد ثبت شده است." });
        var row = new HrmAnlMetric
        {
            Code = code, Title = title, Category = input.Category!.Trim(),
            Source = Cl(input.Source, 30) ?? "—", Unit = input.Unit!.Trim(),
            Direction = input.Direction!.Trim(), Formula = Cl(input.Formula, 200),
            IsActive = input.IsActive ?? true
        };
        _db.HrmAnlMetrics.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "شاخص تحلیلی ثبت شد." });
    }

    [HttpPut("metrics/{id:int}")]
    public async Task<IActionResult> UpdateMetric(int id, [FromBody] MetricInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAnlMetrics.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (row == null) return NotFound(new { message = "شاخص یافت نشد." });
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 100);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان شاخص الزامی است." });
        if (!Valid(input.Category, Categories))
            return BadRequest(new { message = "دستهٔ شاخص باید «نیرو»، «جذب»، «عملکرد»، «توسعه»، «رفاه» یا «ایمنی» باشد." });
        if (!Valid(input.Unit, Units))
            return BadRequest(new { message = "واحد شاخص باید «نفر»، «ریال»، «درصد»، «روز» یا «امتیاز» باشد." });
        if (!Valid(input.Direction, Directions))
            return BadRequest(new { message = "جهت مطلوب شاخص باید «بالاتر بهتر» یا «پایین‌تر بهتر» باشد." });
        if (await _db.HrmAnlMetrics.AnyAsync(m => m.Code == code && m.Id != id, ct))
            return Conflict(new { message = "شاخص دیگری با این کد وجود دارد." });
        row.Code = code; row.Title = title; row.Category = input.Category!.Trim();
        row.Source = Cl(input.Source, 30) ?? row.Source; row.Unit = input.Unit!.Trim();
        row.Direction = input.Direction!.Trim(); row.Formula = Cl(input.Formula, 200);
        if (input.IsActive.HasValue) row.IsActive = input.IsActive.Value;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "شاخص ذخیره شد.", id });
    }

    [HttpDelete("metrics/{id:int}")]
    public async Task<IActionResult> DeleteMetric(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmAnlMetrics.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (row == null) return NotFound(new { message = "شاخص یافت نشد." });
        var values = await _db.HrmAnlSnapshotValues.CountAsync(v => v.MetricId == id, ct);
        if (values > 0)
            return Conflict(new { message = $"این شاخص در {values} عکس وضعیت ثبت شده است؛ حذف مجاز نیست." });
        var targets = await _db.HrmAnlTargets.CountAsync(t => t.MetricId == id, ct);
        if (targets > 0)
            return Conflict(new { message = $"برای این شاخص {targets} هدف ثبت شده است؛ ابتدا هدف‌ها را حذف کنید." });
        var rules = await _db.HrmAnlAlertRules.CountAsync(r => r.MetricId == id, ct);
        if (rules > 0)
            return Conflict(new { message = $"برای این شاخص {rules} قاعدهٔ هشدار وجود دارد." });
        var alerts = await _db.HrmAnlAlerts.CountAsync(a => a.MetricId == id, ct);
        if (alerts > 0)
            return Conflict(new { message = $"برای این شاخص {alerts} هشدار ثبت شده است." });
        var widgets = await _db.HrmAnlWidgets.CountAsync(w => w.MetricId == id, ct);
        if (widgets > 0)
            return Conflict(new { message = $"این شاخص در {widgets} ویجت داشبورد استفاده شده است." });
        _db.HrmAnlMetrics.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "شاخص حذف شد." });
    }

    // ================================================================== عکس وضعیت
    [HttpGet("snapshots")]
    public async Task<IActionResult> GetSnapshots([FromQuery] string? status, CancellationToken ct)
    {
        var q = _db.HrmAnlSnapshots.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(s => s.Status == status);
        var rows = await q.OrderByDescending(s => s.Period).ThenBy(s => s.Scope).ToListAsync(ct);
        var values = await _db.HrmAnlSnapshotValues.AsNoTracking().ToListAsync(ct);
        var list = rows.Select(s =>
        {
            var mine = values.Where(v => v.SnapshotId == s.Id).ToList();
            return new
            {
                s.Id, s.Code, s.Period, s.SnapshotDate, s.Scope, s.Status, s.PreparedBy, s.Note,
                valueCount = mine.Count,
                onTarget = mine.Count(v => v.Status == "بهتر"),
                offTarget = mine.Count(v => v.Status == "بدتر"),
                avgPercent = mine.Count == 0 ? 0 : (int)Math.Round(mine.Average(v => (double)v.Percent))
            };
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record SnapshotInput(string? Code, string? Period, string? SnapshotDate, string? Scope,
                                       string? Status, string? PreparedBy, string? Note);

    [HttpPost("snapshots")]
    public async Task<IActionResult> CreateSnapshot([FromBody] SnapshotInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var code = Cl(input.Code, 20);
        if (code == null) return BadRequest(new { message = "کد عکس وضعیت الزامی است." });
        if (!HrAnalyticsEngine.IsPeriod(input.Period))
            return BadRequest(new { message = "دوره باید به شکل ۱۴۰۵/۰۹ باشد." });
        if (!HrAnalyticsEngine.IsJalali(input.SnapshotDate))
            return BadRequest(new { message = "تاریخ عکس وضعیت باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        if (!Valid(input.Scope, SnapshotScopes))
            return BadRequest(new { message = "دامنه باید «سازمان»، «واحد» یا «گروه» باشد." });
        var status = Cl(input.Status, 20) ?? "پیش‌نویس";
        if (!Valid(status, SnapshotStatuses))
            return BadRequest(new { message = "وضعیت عکس وضعیت باید «پیش‌نویس» یا «نهایی» باشد." });
        if (await _db.HrmAnlSnapshots.AnyAsync(s => s.Code == code, ct))
            return Conflict(new { message = "عکس وضعیتی با این کد ثبت شده است." });
        var period = input.Period!.Trim(); var scope = input.Scope!.Trim();
        if (await _db.HrmAnlSnapshots.AnyAsync(s => s.Period == period && s.Scope == scope, ct))
            return Conflict(new { message = "برای این دوره و دامنه قبلاً عکس وضعیت ثبت شده است." });
        var row = new HrmAnlSnapshot
        {
            Code = code, Period = period, SnapshotDate = input.SnapshotDate!.Trim(), Scope = scope,
            Status = status, PreparedBy = Cl(input.PreparedBy, 80), Note = Cl(input.Note, 200)
        };
        _db.HrmAnlSnapshots.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "عکس وضعیت ثبت شد." });
    }

    [HttpPut("snapshots/{id:int}")]
    public async Task<IActionResult> UpdateSnapshot(int id, [FromBody] SnapshotInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAnlSnapshots.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (row == null) return NotFound(new { message = "عکس وضعیت یافت نشد." });
        if (row.Status == "نهایی")
            return Conflict(new { message = "عکس وضعیت نهایی‌شده قابل ویرایش نیست." });
        if (!HrAnalyticsEngine.IsJalali(input.SnapshotDate))
            return BadRequest(new { message = "تاریخ عکس وضعیت باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        row.SnapshotDate = input.SnapshotDate!.Trim();
        row.PreparedBy = Cl(input.PreparedBy, 80); row.Note = Cl(input.Note, 200);
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, SnapshotStatuses))
                return BadRequest(new { message = "وضعیت عکس وضعیت باید «پیش‌نویس» یا «نهایی» باشد." });
            if (input.Status.Trim() == "نهایی")
            {
                var count = await _db.HrmAnlSnapshotValues.CountAsync(v => v.SnapshotId == id, ct);
                if (count == 0)
                    return Conflict(new { message = "عکس وضعیت بدون مقدار شاخص نهایی نمی‌شود." });
            }
            row.Status = input.Status.Trim();
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "عکس وضعیت ذخیره شد.", id, row.Status });
    }

    [HttpDelete("snapshots/{id:int}")]
    public async Task<IActionResult> DeleteSnapshot(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmAnlSnapshots.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (row == null) return NotFound(new { message = "عکس وضعیت یافت نشد." });
        if (row.Status == "نهایی")
            return Conflict(new { message = "عکس وضعیت نهایی‌شده حذف نمی‌شود." });
        var values = await _db.HrmAnlSnapshotValues.Where(v => v.SnapshotId == id).ToListAsync(ct);
        if (values.Count > 0)
            return Conflict(new { message = $"این عکس وضعیت {values.Count} مقدار شاخص دارد؛ ابتدا مقادیر را حذف کنید." });
        _db.HrmAnlSnapshots.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "عکس وضعیت حذف شد." });
    }

    // ================================================================== مقدار شاخص در عکس
    [HttpGet("values")]
    public async Task<IActionResult> GetValues([FromQuery] int? snapshotId, [FromQuery] int? metricId,
                                               CancellationToken ct)
    {
        var q = _db.HrmAnlSnapshotValues.AsNoTracking();
        if (snapshotId is > 0) q = q.Where(v => v.SnapshotId == snapshotId);
        if (metricId is > 0) q = q.Where(v => v.MetricId == metricId);
        var rows = await q.OrderBy(v => v.SnapshotId).ThenBy(v => v.MetricId).ToListAsync(ct);
        var snapshots = await _db.HrmAnlSnapshots.AsNoTracking()
            .Select(s => new { s.Id, s.Code, s.Period, s.Status }).ToListAsync(ct);
        var metrics = await _db.HrmAnlMetrics.AsNoTracking()
            .Select(m => new { m.Id, m.Code, m.Title, m.Unit, m.Direction }).ToListAsync(ct);
        var list = rows.Select(v =>
        {
            var snap = snapshots.FirstOrDefault(s => s.Id == v.SnapshotId);
            var metric = metrics.FirstOrDefault(m => m.Id == v.MetricId);
            return new
            {
                v.Id, v.SnapshotId, snapshotCode = snap?.Code, period = snap?.Period, snapshotStatus = snap?.Status,
                v.MetricId, metricCode = metric?.Code, metricTitle = metric?.Title, metricUnit = metric?.Unit,
                direction = metric?.Direction, v.Value, v.TargetValue, v.Percent, v.Status, v.Trend, v.Note
            };
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record ValueInput(int? SnapshotId, int? MetricId, decimal? Value, decimal? TargetValue,
                                    string? Note);

    [HttpPost("values")]
    public async Task<IActionResult> CreateValue([FromBody] ValueInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.SnapshotId is not > 0) return BadRequest(new { message = "انتخاب عکس وضعیت الزامی است." });
        var snap = await _db.HrmAnlSnapshots.FirstOrDefaultAsync(s => s.Id == input.SnapshotId, ct);
        if (snap == null) return NotFound(new { message = "عکس وضعیت یافت نشد." });
        if (snap.Status == "نهایی")
            return Conflict(new { message = "عکس وضعیت نهایی‌شده قابل تغییر نیست." });
        if (input.MetricId is not > 0) return BadRequest(new { message = "انتخاب شاخص الزامی است." });
        var metric = await _db.HrmAnlMetrics.FirstOrDefaultAsync(m => m.Id == input.MetricId, ct);
        if (metric == null) return NotFound(new { message = "شاخص یافت نشد." });
        if (input.Value is < 0) return BadRequest(new { message = "مقدار شاخص نمی‌تواند منفی باشد." });
        if (input.TargetValue is < 0) return BadRequest(new { message = "مقدار هدف نمی‌تواند منفی باشد." });
        if (await _db.HrmAnlSnapshotValues.AnyAsync(v => v.SnapshotId == input.SnapshotId && v.MetricId == input.MetricId, ct))
            return Conflict(new { message = "برای این شاخص در همین عکس وضعیت مقدار ثبت شده است." });

        var target = input.TargetValue
                     ?? (await _db.HrmAnlTargets.AsNoTracking()
                         .Where(t => t.MetricId == input.MetricId && t.Period == snap.Period)
                         .Select(t => (decimal?)t.TargetValue).FirstOrDefaultAsync(ct))
                     ?? 0m;
        var value = input.Value ?? 0m;

        // روند نسبت به مقدار همین شاخص در عکس وضعیت دورهٔ قبل
        var previous = await (from v in _db.HrmAnlSnapshotValues.AsNoTracking()
                              join s in _db.HrmAnlSnapshots.AsNoTracking() on v.SnapshotId equals s.Id
                              where v.MetricId == input.MetricId && s.Period.CompareTo(snap.Period) < 0
                              orderby s.Period descending
                              select (decimal?)v.Value).FirstOrDefaultAsync(ct);

        var row = new HrmAnlSnapshotValue
        {
            SnapshotId = input.SnapshotId!.Value, MetricId = input.MetricId!.Value,
            Value = value, TargetValue = target,
            Percent = HrAnalyticsEngine.AchievementPercent(value, target),
            Status = HrAnalyticsEngine.ValueStatus(value, target, metric.Direction),
            Trend = HrAnalyticsEngine.Trend(value, previous),
            Note = Cl(input.Note, 200)
        };
        _db.HrmAnlSnapshotValues.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "مقدار شاخص ثبت شد.", row.Percent, row.Status, row.Trend });
    }

    [HttpPut("values/{id:int}")]
    public async Task<IActionResult> UpdateValue(int id, [FromBody] ValueInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAnlSnapshotValues.FirstOrDefaultAsync(v => v.Id == id, ct);
        if (row == null) return NotFound(new { message = "مقدار شاخص یافت نشد." });
        var snap = await _db.HrmAnlSnapshots.AsNoTracking().FirstOrDefaultAsync(s => s.Id == row.SnapshotId, ct);
        if (snap?.Status == "نهایی")
            return Conflict(new { message = "عکس وضعیت نهایی‌شده قابل تغییر نیست." });
        var metric = await _db.HrmAnlMetrics.AsNoTracking().FirstOrDefaultAsync(m => m.Id == row.MetricId, ct);
        if (metric == null) return NotFound(new { message = "شاخص یافت نشد." });
        if (input.Value is < 0) return BadRequest(new { message = "مقدار شاخص نمی‌تواند منفی باشد." });
        if (input.TargetValue is < 0) return BadRequest(new { message = "مقدار هدف نمی‌تواند منفی باشد." });
        var value = input.Value ?? row.Value;
        var target = input.TargetValue ?? row.TargetValue;
        row.Value = value; row.TargetValue = target;
        row.Percent = HrAnalyticsEngine.AchievementPercent(value, target);
        row.Status = HrAnalyticsEngine.ValueStatus(value, target, metric.Direction);
        row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "مقدار شاخص ذخیره شد.", id, row.Percent, row.Status });
    }

    [HttpDelete("values/{id:int}")]
    public async Task<IActionResult> DeleteValue(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmAnlSnapshotValues.FirstOrDefaultAsync(v => v.Id == id, ct);
        if (row == null) return NotFound(new { message = "مقدار شاخص یافت نشد." });
        var snap = await _db.HrmAnlSnapshots.AsNoTracking().FirstOrDefaultAsync(s => s.Id == row.SnapshotId, ct);
        if (snap?.Status == "نهایی")
            return Conflict(new { message = "عکس وضعیت نهایی‌شده قابل تغییر نیست." });
        _db.HrmAnlSnapshotValues.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "مقدار شاخص حذف شد." });
    }

    // ================================================================== هدف‌ها
    [HttpGet("targets")]
    public async Task<IActionResult> GetTargets([FromQuery] string? period, CancellationToken ct)
    {
        var q = _db.HrmAnlTargets.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(period)) q = q.Where(t => t.Period == period);
        var rows = await q.OrderByDescending(t => t.Period).ThenBy(t => t.MetricId).ToListAsync(ct);
        var metrics = await _db.HrmAnlMetrics.AsNoTracking()
            .Select(m => new { m.Id, m.Code, m.Title, m.Unit, m.Direction }).ToListAsync(ct);
        var list = rows.Select(t =>
        {
            var metric = metrics.FirstOrDefault(m => m.Id == t.MetricId);
            return new
            {
                t.Id, t.MetricId, metricCode = metric?.Code, metricTitle = metric?.Title,
                metricUnit = metric?.Unit, direction = metric?.Direction,
                t.Period, t.TargetValue, t.TolerancePercent, t.OwnerName, t.Status
            };
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record TargetInput(int? MetricId, string? Period, decimal? TargetValue, int? TolerancePercent,
                                     string? OwnerName, string? Status);

    [HttpPost("targets")]
    public async Task<IActionResult> CreateTarget([FromBody] TargetInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.MetricId is not > 0) return BadRequest(new { message = "انتخاب شاخص الزامی است." });
        if (!await _db.HrmAnlMetrics.AnyAsync(m => m.Id == input.MetricId, ct))
            return NotFound(new { message = "شاخص یافت نشد." });
        if (!HrAnalyticsEngine.IsPeriod(input.Period))
            return BadRequest(new { message = "دورهٔ هدف باید به شکل ۱۴۰۵/۰۹ باشد." });
        if (input.TargetValue is not > 0)
            return BadRequest(new { message = "مقدار هدف باید بزرگ‌تر از صفر باشد." });
        if (input.TolerancePercent is < 0 or > 50)
            return BadRequest(new { message = "درصد رواداری باید بین ۰ تا ۵۰ باشد." });
        var status = Cl(input.Status, 20) ?? "فعال";
        if (!Valid(status, TargetStatuses))
            return BadRequest(new { message = "وضعیت هدف باید «فعال» یا «بایگانی» باشد." });
        var period = input.Period!.Trim();
        if (await _db.HrmAnlTargets.AnyAsync(t => t.MetricId == input.MetricId && t.Period == period, ct))
            return Conflict(new { message = "برای این شاخص در همین دوره هدف ثبت شده است." });
        var row = new HrmAnlTarget
        {
            MetricId = input.MetricId!.Value, Period = period, TargetValue = input.TargetValue!.Value,
            TolerancePercent = input.TolerancePercent ?? 5, OwnerName = Cl(input.OwnerName, 80), Status = status
        };
        _db.HrmAnlTargets.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "هدف شاخص ثبت شد." });
    }

    [HttpPut("targets/{id:int}")]
    public async Task<IActionResult> UpdateTarget(int id, [FromBody] TargetInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAnlTargets.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (row == null) return NotFound(new { message = "هدف یافت نشد." });
        if (input.TargetValue is not > 0)
            return BadRequest(new { message = "مقدار هدف باید بزرگ‌تر از صفر باشد." });
        if (input.TolerancePercent is < 0 or > 50)
            return BadRequest(new { message = "درصد رواداری باید بین ۰ تا ۵۰ باشد." });
        row.TargetValue = input.TargetValue!.Value;
        row.TolerancePercent = input.TolerancePercent ?? row.TolerancePercent;
        row.OwnerName = Cl(input.OwnerName, 80);
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, TargetStatuses))
                return BadRequest(new { message = "وضعیت هدف باید «فعال» یا «بایگانی» باشد." });
            row.Status = input.Status.Trim();
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "هدف ذخیره شد.", id });
    }

    [HttpDelete("targets/{id:int}")]
    public async Task<IActionResult> DeleteTarget(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmAnlTargets.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (row == null) return NotFound(new { message = "هدف یافت نشد." });
        _db.HrmAnlTargets.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "هدف حذف شد." });
    }

    // ================================================================== قواعد هشدار
    [HttpGet("rules")]
    public async Task<IActionResult> GetRules([FromQuery] bool? activeOnly, CancellationToken ct)
    {
        var q = _db.HrmAnlAlertRules.AsNoTracking();
        if (activeOnly == true) q = q.Where(r => r.IsActive);
        var rows = await q.OrderBy(r => r.Code).ToListAsync(ct);
        var metrics = await _db.HrmAnlMetrics.AsNoTracking()
            .Select(m => new { m.Id, m.Code, m.Title, m.Unit }).ToListAsync(ct);
        var alerts = await _db.HrmAnlAlerts.AsNoTracking()
            .Where(a => a.RuleId != null)
            .GroupBy(a => a.RuleId).Select(g => new { RuleId = g.Key, Count = g.Count() }).ToListAsync(ct);
        var list = rows.Select(r =>
        {
            var metric = metrics.FirstOrDefault(m => m.Id == r.MetricId);
            return new
            {
                r.Id, r.Code, r.Title, r.MetricId, metricCode = metric?.Code, metricTitle = metric?.Title,
                metricUnit = metric?.Unit, r.Operator, r.Threshold, r.Threshold2, r.Severity,
                r.Message, r.IsActive,
                alertCount = alerts.FirstOrDefault(a => a.RuleId == r.Id)?.Count ?? 0
            };
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record RuleInput(string? Code, string? Title, int? MetricId, string? Operator,
                                   decimal? Threshold, decimal? Threshold2, string? Severity,
                                   string? Message, bool? IsActive);

    [HttpPost("rules")]
    public async Task<IActionResult> CreateRule([FromBody] RuleInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 100);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان قاعدهٔ هشدار الزامی است." });
        if (input.MetricId is not > 0) return BadRequest(new { message = "انتخاب شاخص الزامی است." });
        if (!await _db.HrmAnlMetrics.AnyAsync(m => m.Id == input.MetricId, ct))
            return NotFound(new { message = "شاخص یافت نشد." });
        if (!Valid(input.Operator, RuleOperators))
            return BadRequest(new { message = "عملگر باید «بزرگ‌تر از»، «کوچک‌تر از»، «خارج از بازه» یا «داخل بازه» باشد." });
        if (input.Threshold is null) return BadRequest(new { message = "مقدار آستانه الزامی است." });
        if (!Valid(input.Severity, Severities))
            return BadRequest(new { message = "شدت هشدار باید «بالا»، «متوسط» یا «کم» باشد." });
        var op = input.Operator!.Trim();
        if (op is "خارج از بازه" or "داخل بازه")
        {
            if (input.Threshold2 is null)
                return BadRequest(new { message = "برای عملگر بازه‌ای، کران دوم آستانه الزامی است." });
            if (input.Threshold2.Value <= input.Threshold.Value)
                return BadRequest(new { message = "کران دوم آستانه باید بزرگ‌تر از کران اول باشد." });
        }
        if (await _db.HrmAnlAlertRules.AnyAsync(r => r.Code == code, ct))
            return Conflict(new { message = "قاعده‌ای با این کد ثبت شده است." });
        var row = new HrmAnlAlertRule
        {
            Code = code, Title = title, MetricId = input.MetricId!.Value, Operator = op,
            Threshold = input.Threshold.Value,
            Threshold2 = op is "خارج از بازه" or "داخل بازه" ? input.Threshold2 : null,
            Severity = input.Severity!.Trim(), Message = Cl(input.Message, 200),
            IsActive = input.IsActive ?? true
        };
        _db.HrmAnlAlertRules.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "قاعدهٔ هشدار ثبت شد." });
    }

    [HttpPut("rules/{id:int}")]
    public async Task<IActionResult> UpdateRule(int id, [FromBody] RuleInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAnlAlertRules.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row == null) return NotFound(new { message = "قاعدهٔ هشدار یافت نشد." });
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 100);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان قاعدهٔ هشدار الزامی است." });
        if (!Valid(input.Operator, RuleOperators))
            return BadRequest(new { message = "عملگر باید «بزرگ‌تر از»، «کوچک‌تر از»، «خارج از بازه» یا «داخل بازه» باشد." });
        if (!Valid(input.Severity, Severities))
            return BadRequest(new { message = "شدت هشدار باید «بالا»، «متوسط» یا «کم» باشد." });
        if (await _db.HrmAnlAlertRules.AnyAsync(r => r.Code == code && r.Id != id, ct))
            return Conflict(new { message = "قاعدهٔ دیگری با این کد وجود دارد." });
        var op = input.Operator!.Trim();
        var threshold = input.Threshold ?? row.Threshold;
        if (op is "خارج از بازه" or "داخل بازه")
        {
            if (input.Threshold2 is null)
                return BadRequest(new { message = "برای عملگر بازه‌ای، کران دوم آستانه الزامی است." });
            if (input.Threshold2.Value <= threshold)
                return BadRequest(new { message = "کران دوم آستانه باید بزرگ‌تر از کران اول باشد." });
            row.Threshold2 = input.Threshold2;
        }
        else row.Threshold2 = null;
        row.Code = code; row.Title = title; row.Operator = op; row.Threshold = threshold;
        row.Severity = input.Severity!.Trim(); row.Message = Cl(input.Message, 200);
        if (input.IsActive.HasValue) row.IsActive = input.IsActive.Value;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "قاعدهٔ هشدار ذخیره شد.", id });
    }

    [HttpDelete("rules/{id:int}")]
    public async Task<IActionResult> DeleteRule(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmAnlAlertRules.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row == null) return NotFound(new { message = "قاعدهٔ هشدار یافت نشد." });
        var alerts = await _db.HrmAnlAlerts.CountAsync(a => a.RuleId == id, ct);
        if (alerts > 0)
            return Conflict(new { message = $"این قاعده {alerts} هشدار تولید کرده است؛ حذف مجاز نیست." });
        _db.HrmAnlAlertRules.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "قاعدهٔ هشدار حذف شد." });
    }

    // ================================================================== هشدارها
    [HttpGet("alerts")]
    public async Task<IActionResult> GetAlerts([FromQuery] string? status, [FromQuery] string? severity,
                                               [FromQuery] string? period, CancellationToken ct)
    {
        var q = _db.HrmAnlAlerts.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(a => a.Status == status);
        if (!string.IsNullOrWhiteSpace(severity)) q = q.Where(a => a.Severity == severity);
        if (!string.IsNullOrWhiteSpace(period)) q = q.Where(a => a.Period == period);
        var rows = await q.OrderByDescending(a => a.Period).ThenByDescending(a => a.Id).ToListAsync(ct);
        var metrics = await _db.HrmAnlMetrics.AsNoTracking()
            .Select(m => new { m.Id, m.Code, m.Title, m.Unit }).ToListAsync(ct);
        var rules = await _db.HrmAnlAlertRules.AsNoTracking()
            .Select(r => new { r.Id, r.Code, r.Title }).ToListAsync(ct);
        var list = rows.Select(a =>
        {
            var metric = metrics.FirstOrDefault(m => m.Id == a.MetricId);
            return new
            {
                a.Id, a.RuleId, ruleCode = rules.FirstOrDefault(r => r.Id == a.RuleId)?.Code,
                a.MetricId, metricCode = metric?.Code, metricTitle = metric?.Title, metricUnit = metric?.Unit,
                a.Period, a.Value, a.Threshold, a.Severity, a.Message, a.DetectedDate, a.Status, a.OwnerName
            };
        }).ToList();
        return Ok(new
        {
            count = list.Count,
            open = list.Count(a => a.Status == "باز"),
            high = list.Count(a => a.Severity == "بالا" && a.Status != "بسته"),
            rows = list
        });
    }

    public sealed record AlertInput(int? RuleId, int? MetricId, string? Period, decimal? Value,
                                    string? Severity, string? Message,
                                    string? DetectedDate, string? Status, string? OwnerName);

    private async Task<string> MetricTitleAsync(int metricId, CancellationToken ct)
        => await _db.HrmAnlMetrics.AsNoTracking().Where(m => m.Id == metricId)
            .Select(m => m.Title).FirstOrDefaultAsync(ct) ?? "شاخص";

    /// <summary>ارزیابی همهٔ قواعد فعال روی مقادیر آخرین عکس وضعیت هر شاخص.</summary>
    [HttpPost("alerts/evaluate")]
    public async Task<IActionResult> EvaluateAlerts([FromBody] EvalInput? input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var period = string.IsNullOrWhiteSpace(input?.Period) ? null : input!.Period!.Trim();
        if (period != null && !HrAnalyticsEngine.IsPeriod(period))
            return BadRequest(new { message = "دوره باید به شکل ۱۴۰۵/۰۹ باشد." });

        var rules = await _db.HrmAnlAlertRules.AsNoTracking().Where(r => r.IsActive).ToListAsync(ct);
        if (rules.Count == 0) return Ok(new { created = 0, skipped = 0, message = "قاعدهٔ فعالی برای ارزیابی وجود ندارد." });

        var values = await (from v in _db.HrmAnlSnapshotValues.AsNoTracking()
                            join s in _db.HrmAnlSnapshots.AsNoTracking() on v.SnapshotId equals s.Id
                            where period == null || s.Period == period
                            select new { v.MetricId, s.Period, v.Value, v.Id, SnapId = s.Id })
                           .ToListAsync(ct);
        if (values.Count == 0)
            return Ok(new { created = 0, skipped = 0, message = "برای این دوره مقدار شاخصی ثبت نشده است." });

        var created = 0; var skipped = 0; var details = new List<object>();
        foreach (var rule in rules)
        {
            var latest = values.Where(v => v.MetricId == rule.MetricId)
                               .OrderByDescending(v => v.Period).ThenByDescending(v => v.Id)
                               .FirstOrDefault();
            if (latest == null) continue;
            if (!HrAnalyticsEngine.RuleTriggered(rule.Operator, latest.Value, rule.Threshold, rule.Threshold2))
                continue;
            if (await _db.HrmAnlAlerts.AnyAsync(a => a.RuleId == rule.Id && a.Period == latest.Period, ct))
            {
                skipped++;
                continue;
            }
            var title = await MetricTitleAsync(rule.MetricId, ct);
            var row = new HrmAnlAlert
            {
                RuleId = rule.Id, MetricId = rule.MetricId, Period = latest.Period, Value = latest.Value,
                Threshold = rule.Threshold, Severity = rule.Severity,
                Message = Cl(rule.Message, 200) ?? $"شاخص «{title}» با مقدار {latest.Value} از آستانهٔ {rule.Threshold} گذشت.",
                DetectedDate = HrAnalyticsEngine.Today(), Status = "باز", OwnerName = null
            };
            _db.HrmAnlAlerts.Add(row);
            created++;
            details.Add(new { rule = rule.Code, period = latest.Period, value = latest.Value, severity = rule.Severity });
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new
        {
            created, skipped, details,
            message = created == 0
                ? (skipped > 0 ? "همهٔ هشدارهای این دوره قبلاً ثبت شده‌اند." : "هیچ قاعده‌ای فعال نشد.")
                : $"{created} هشدار جدید بر پایهٔ قواعد فعال ثبت شد."
        });
    }

    public sealed record EvalInput(string? Period);

    [HttpPost("alerts")]
    public async Task<IActionResult> CreateAlert([FromBody] AlertInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.MetricId is not > 0) return BadRequest(new { message = "انتخاب شاخص الزامی است." });
        if (!await _db.HrmAnlMetrics.AnyAsync(m => m.Id == input.MetricId, ct))
            return NotFound(new { message = "شاخص یافت نشد." });
        if (!HrAnalyticsEngine.IsPeriod(input.Period))
            return BadRequest(new { message = "دوره باید به شکل ۱۴۰۵/۰۹ باشد." });
        if (!HrAnalyticsEngine.IsJalali(input.DetectedDate))
            return BadRequest(new { message = "تاریخ تشخیص باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        if (!Valid(input.Severity, Severities))
            return BadRequest(new { message = "شدت هشدار باید «بالا»، «متوسط» یا «کم» باشد." });
        if (input.Value is < 0) return BadRequest(new { message = "مقدار شاخص در هشدار نمی‌تواند منفی باشد." });
        var status = Cl(input.Status, 20) ?? "باز";
        if (!Valid(status, AlertStatuses))
            return BadRequest(new { message = "وضعیت هشدار باید «باز»، «بررسی‌شده» یا «بسته» باشد." });
        var title = await MetricTitleAsync(input.MetricId!.Value, ct);
        var row = new HrmAnlAlert
        {
            RuleId = input.RuleId, MetricId = input.MetricId!.Value, Period = input.Period!.Trim(),
            Value = input.Value ?? 0, Threshold = 0, Severity = input.Severity!.Trim(),
            Message = Cl(input.Message, 200) ?? $"هشدار دستی برای شاخص «{title}»",
            DetectedDate = input.DetectedDate!.Trim(), Status = status, OwnerName = Cl(input.OwnerName, 80)
        };
        _db.HrmAnlAlerts.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "هشدار ثبت شد." });
    }

    [HttpPut("alerts/{id:int}")]
    public async Task<IActionResult> UpdateAlert(int id, [FromBody] AlertInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAnlAlerts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (row == null) return NotFound(new { message = "هشدار یافت نشد." });
        if (row.Status == "بسته")
            return Conflict(new { message = "هشدار بسته‌شده قابل ویرایش نیست." });
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, AlertStatuses))
                return BadRequest(new { message = "وضعیت هشدار باید «باز»، «بررسی‌شده» یا «بسته» باشد." });
            row.Status = input.Status.Trim();
        }
        if (!string.IsNullOrWhiteSpace(input.Severity))
        {
            if (!Valid(input.Severity, Severities))
                return BadRequest(new { message = "شدت هشدار باید «بالا»، «متوسط» یا «کم» باشد." });
            row.Severity = input.Severity.Trim();
        }
        if (!string.IsNullOrWhiteSpace(input.Message)) row.Message = Cl(input.Message, 200)!;
        row.OwnerName = Cl(input.OwnerName, 80) ?? row.OwnerName;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "هشدار ذخیره شد.", id, row.Status });
    }

    [HttpDelete("alerts/{id:int}")]
    public async Task<IActionResult> DeleteAlert(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmAnlAlerts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (row == null) return NotFound(new { message = "هشدار یافت نشد." });
        if (row.Status != "باز")
            return Conflict(new { message = "فقط هشدارهای «باز» حذف می‌شوند؛ هشدار بررسی‌شده باید بسته شود." });
        _db.HrmAnlAlerts.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "هشدار حذف شد." });
    }

    // ================================================================== پیش‌بینی نیرو
    [HttpGet("forecasts")]
    public async Task<IActionResult> GetForecasts([FromQuery] string? scenario, CancellationToken ct)
    {
        var q = _db.HrmAnlForecasts.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(scenario)) q = q.Where(f => f.Scenario == scenario);
        var rows = await q.OrderBy(f => f.Period).ThenBy(f => f.UnitName).ToListAsync(ct);
        return Ok(new
        {
            count = rows.Count,
            shortage = rows.Where(f => f.Gap > 0).Sum(f => f.Gap),
            surplus = rows.Where(f => f.Gap < 0).Sum(f => -f.Gap),
            rows
        });
    }

    public sealed record ForecastInput(string? Code, string? UnitName, string? Period, string? Horizon,
                                       string? Scenario, int? CurrentHeadCount, int? ExpectedExits,
                                       int? ExpectedHires, string? OwnerName, string? Note);

    private static (string? error, int gap, string status) ValidateForecast(ForecastInput input)
    {
        if (input.CurrentHeadCount is < 0 or > 100000) return ("تعداد فعلی نیرو باید بین ۰ تا ۱۰۰٬۰۰۰ باشد.", 0, "");
        if (input.ExpectedExits is < 0 or > 100000) return ("خروج پیش‌بینی‌شده باید بین ۰ تا ۱۰۰٬۰۰۰ باشد.", 0, "");
        if (input.ExpectedHires is < 0 or > 100000) return ("استخدام پیش‌بینی‌شده باید بین ۰ تا ۱۰۰٬۰۰۰ باشد.", 0, "");
        var gap = HrAnalyticsEngine.ForecastGap(input.CurrentHeadCount ?? 0, input.ExpectedExits ?? 0,
                                                input.ExpectedHires ?? 0);
        return (null, gap, HrAnalyticsEngine.ForecastStatus(gap, input.CurrentHeadCount ?? 0));
    }

    [HttpPost("forecasts")]
    public async Task<IActionResult> CreateForecast([FromBody] ForecastInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var code = Cl(input.Code, 20);
        if (code == null) return BadRequest(new { message = "کد پیش‌بینی الزامی است." });
        var unit = Cl(input.UnitName, 100);
        if (unit == null) return BadRequest(new { message = "نام واحد سازمانی الزامی است." });
        if (!HrAnalyticsEngine.IsPeriod(input.Period))
            return BadRequest(new { message = "دوره باید به شکل ۱۴۰۵/۰۹ باشد." });
        if (!Valid(input.Horizon, Horizons))
            return BadRequest(new { message = "افق پیش‌بینی باید «۶ ماه»، «۱ سال» یا «۳ سال» باشد." });
        if (!Valid(input.Scenario, Scenarios))
            return BadRequest(new { message = "سناریو باید «پایه»، «رشد» یا «انقباض» باشد." });
        var (error, gap, status) = ValidateForecast(input);
        if (error != null) return BadRequest(new { message = error });
        if (await _db.HrmAnlForecasts.AnyAsync(f => f.Code == code, ct))
            return Conflict(new { message = "پیش‌بینی‌ای با این کد ثبت شده است." });
        var row = new HrmAnlForecast
        {
            Code = code, UnitName = unit, Period = input.Period!.Trim(), Horizon = input.Horizon!.Trim(),
            Scenario = input.Scenario!.Trim(), CurrentHeadCount = input.CurrentHeadCount ?? 0,
            ExpectedExits = input.ExpectedExits ?? 0, ExpectedHires = input.ExpectedHires ?? 0,
            Gap = gap, Status = status, OwnerName = Cl(input.OwnerName, 80), Note = Cl(input.Note, 200)
        };
        _db.HrmAnlForecasts.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "پیش‌بینی نیرو ثبت شد.", row.Gap, row.Status });
    }

    [HttpPut("forecasts/{id:int}")]
    public async Task<IActionResult> UpdateForecast(int id, [FromBody] ForecastInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAnlForecasts.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (row == null) return NotFound(new { message = "پیش‌بینی یافت نشد." });
        var code = Cl(input.Code, 20);
        if (code == null) return BadRequest(new { message = "کد پیش‌بینی الزامی است." });
        if (!Valid(input.Horizon, Horizons))
            return BadRequest(new { message = "افق پیش‌بینی باید «۶ ماه»، «۱ سال» یا «۳ سال» باشد." });
        if (!Valid(input.Scenario, Scenarios))
            return BadRequest(new { message = "سناریو باید «پایه»، «رشد» یا «انقباض» باشد." });
        var (error, gap, status) = ValidateForecast(input);
        if (error != null) return BadRequest(new { message = error });
        if (await _db.HrmAnlForecasts.AnyAsync(f => f.Code == code && f.Id != id, ct))
            return Conflict(new { message = "پیش‌بینی دیگری با این کد وجود دارد." });
        row.Code = code; row.UnitName = Cl(input.UnitName, 100) ?? row.UnitName;
        row.Horizon = input.Horizon!.Trim(); row.Scenario = input.Scenario!.Trim();
        row.CurrentHeadCount = input.CurrentHeadCount ?? row.CurrentHeadCount;
        row.ExpectedExits = input.ExpectedExits ?? row.ExpectedExits;
        row.ExpectedHires = input.ExpectedHires ?? row.ExpectedHires;
        row.Gap = gap; row.Status = status;
        row.OwnerName = Cl(input.OwnerName, 80); row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "پیش‌بینی ذخیره شد.", id, row.Gap, row.Status });
    }

    [HttpDelete("forecasts/{id:int}")]
    public async Task<IActionResult> DeleteForecast(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmAnlForecasts.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (row == null) return NotFound(new { message = "پیش‌بینی یافت نشد." });
        _db.HrmAnlForecasts.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "پیش‌بینی حذف شد." });
    }

    // ================================================================== بینش تحلیلی
    [HttpGet("insights")]
    public async Task<IActionResult> GetInsights([FromQuery] string? status, [FromQuery] string? category,
                                                 CancellationToken ct)
    {
        var q = _db.HrmAnlInsights.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(i => i.Status == status);
        if (!string.IsNullOrWhiteSpace(category)) q = q.Where(i => i.Category == category);
        var rows = await q.OrderByDescending(i => i.Period).ThenBy(i => i.Code).ToListAsync(ct);
        return Ok(new
        {
            count = rows.Count,
            published = rows.Count(i => i.Status == "منتشرشده"),
            rows
        });
    }

    public sealed record InsightInput(string? Code, string? Title, string? Period, string? Category,
                                      string? Body, string? Action, string? OwnerName, string? Status);

    [HttpPost("insights")]
    public async Task<IActionResult> CreateInsight([FromBody] InsightInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 100);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان بینش الزامی است." });
        if (!HrAnalyticsEngine.IsPeriod(input.Period))
            return BadRequest(new { message = "دوره باید به شکل ۱۴۰۵/۰۹ باشد." });
        if (!Valid(input.Category, Categories))
            return BadRequest(new { message = "دسته باید «نیرو»، «جذب»، «عملکرد»، «توسعه»، «رفاه» یا «ایمنی» باشد." });
        var body = Cl(input.Body, 400);
        if (body == null) return BadRequest(new { message = "متن تحلیل الزامی است." });
        var status = Cl(input.Status, 20) ?? "پیش‌نویس";
        if (!Valid(status, InsightStatuses))
            return BadRequest(new { message = "وضعیت بینش باید «پیش‌نویس»، «منتشرشده» یا «آرشیو» باشد." });
        if (await _db.HrmAnlInsights.AnyAsync(i => i.Code == code, ct))
            return Conflict(new { message = "بینشی با این کد ثبت شده است." });
        var row = new HrmAnlInsight
        {
            Code = code, Title = title, Period = input.Period!.Trim(), Category = input.Category!.Trim(),
            Body = body, Action = Cl(input.Action, 200), OwnerName = Cl(input.OwnerName, 80), Status = status
        };
        _db.HrmAnlInsights.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "بینش تحلیلی ثبت شد." });
    }

    [HttpPut("insights/{id:int}")]
    public async Task<IActionResult> UpdateInsight(int id, [FromBody] InsightInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAnlInsights.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (row == null) return NotFound(new { message = "بینش یافت نشد." });
        // بینش منتشرشده فقط با انتقال به «آرشیو» قابل تغییر است؛ بقیهٔ ویرایش‌ها قفل‌اند.
        if (row.Status == "منتشرشده" && (input.Status?.Trim() ?? "") != "آرشیو")
            return Conflict(new { message = "بینش منتشرشده قابل ویرایش نیست؛ برای اصلاح آن را به آرشیو ببرید." });
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 100);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان بینش الزامی است." });
        var body = Cl(input.Body, 400);
        if (body == null) return BadRequest(new { message = "متن تحلیل الزامی است." });
        if (await _db.HrmAnlInsights.AnyAsync(i => i.Code == code && i.Id != id, ct))
            return Conflict(new { message = "بینش دیگری با این کد وجود دارد." });
        row.Code = code; row.Title = title; row.Body = body;
        if (HrAnalyticsEngine.IsPeriod(input.Period)) row.Period = input.Period!.Trim();
        if (!string.IsNullOrWhiteSpace(input.Category))
        {
            if (!Valid(input.Category, Categories))
                return BadRequest(new { message = "دسته باید «نیرو»، «جذب»، «عملکرد»، «توسعه»، «رفاه» یا «ایمنی» باشد." });
            row.Category = input.Category.Trim();
        }
        row.Action = Cl(input.Action, 200); row.OwnerName = Cl(input.OwnerName, 80);
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, InsightStatuses))
                return BadRequest(new { message = "وضعیت بینش باید «پیش‌نویس»، «منتشرشده» یا «آرشیو» باشد." });
            row.Status = input.Status.Trim();
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "بینش ذخیره شد.", id, row.Status });
    }

    [HttpDelete("insights/{id:int}")]
    public async Task<IActionResult> DeleteInsight(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmAnlInsights.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (row == null) return NotFound(new { message = "بینش یافت نشد." });
        if (row.Status == "منتشرشده")
            return Conflict(new { message = "بینش منتشرشده حذف نمی‌شود؛ ابتدا آن را آرشیو کنید." });
        _db.HrmAnlInsights.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "بینش حذف شد." });
    }

    // ================================================================== فهرست‌های کمکی
    [HttpGet("lookups")]
    public async Task<IActionResult> Lookups(CancellationToken ct)
    {
        var dashboards = await _db.HrmAnlDashboards.AsNoTracking().OrderBy(d => d.Code)
            .Select(d => new { d.Id, d.Code, d.Title }).ToListAsync(ct);
        var metrics = await _db.HrmAnlMetrics.AsNoTracking().Where(m => m.IsActive).OrderBy(m => m.Code)
            .Select(m => new { m.Id, m.Code, m.Title, m.Unit, m.Category, m.Direction }).ToListAsync(ct);
        var snapshots = await _db.HrmAnlSnapshots.AsNoTracking().OrderByDescending(s => s.Period)
            .Select(s => new { s.Id, s.Code, s.Period, s.Status }).ToListAsync(ct);
        var rules = await _db.HrmAnlAlertRules.AsNoTracking().OrderBy(r => r.Code)
            .Select(r => new { r.Id, r.Code, r.Title }).ToListAsync(ct);
        var periods = await _db.HrmAnlSnapshots.AsNoTracking().Select(s => s.Period).Distinct()
            .OrderByDescending(p => p).ToListAsync(ct);

        return Ok(new
        {
            dashboards, metrics, snapshots, rules, periods,
            audiences = Audiences, dashboardPeriods = DashboardPeriods, dashboardStatuses = DashboardStatuses,
            widgetKinds = WidgetKinds, widgetSizes = WidgetSizes, categories = Categories, units = Units,
            directions = Directions, snapshotStatuses = SnapshotStatuses, snapshotScopes = SnapshotScopes,
            targetStatuses = TargetStatuses, ruleOperators = RuleOperators, severities = Severities,
            alertStatuses = AlertStatuses, horizons = Horizons, scenarios = Scenarios,
            insightStatuses = InsightStatuses, forecastStatuses = HrAnalyticsEngine.ForecastStatuses
        });
    }

    [HttpGet("roadmap")]
    public async Task<IActionResult> Roadmap(CancellationToken ct)
        => Ok(await HrRoadmapService.BuildAsync(_db, ct));
}
