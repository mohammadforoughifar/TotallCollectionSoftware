using System.Diagnostics;
using Inventory.Api.Data;
using Inventory.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers;

/// <summary>
/// فاز ۱۶ — استودیوی داشبورد بصری (Hrm_DBV_*).
/// زنجیره: تم → تخته → کارت (چیدمان گرید ۱۲ ستونی) → نمودار → سری → نقطه؛
/// به‌همراه فیلتر، یادداشت روی کارت، انتشار نسخه و لاگ رندر.
/// endpointهای canvas و render دادهٔ سری‌های متصل به شاخص را از جدول‌های فاز ۱۵
/// (Hrm_ANL_SnapshotValue) به‌صورت واقعی می‌خوانند.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class HrDashboardVisualController : RbacControllerBase
{
    private readonly AppDbContext _db;
    public HrDashboardVisualController(AppDbContext db) : base(db) => _db = db;

    private async Task<IActionResult?> DenyWriteAsync(string action)
    {
        if (await ForbiddenUnlessAnyAsync("HrMain", action, "Manage") is null) return null;
        return await ForbiddenUnlessAnyAsync("HrCore", action, "Manage");
    }

    private static readonly string[] ThemeModes = HrDashboardVisualEngine.ThemeModes;
    private static readonly string[] Audiences = HrDashboardVisualEngine.Audiences;
    private static readonly string[] BoardStatuses = HrDashboardVisualEngine.BoardStatuses;
    private static readonly string[] CardKinds = HrDashboardVisualEngine.CardKinds;
    private static readonly string[] ChartKinds = HrDashboardVisualEngine.ChartKinds;
    private static readonly string[] SourceKinds = HrDashboardVisualEngine.SourceKinds;
    private static readonly string[] Aggregates = HrDashboardVisualEngine.Aggregates;
    private static readonly string[] FilterFields = HrDashboardVisualEngine.FilterFields;
    private static readonly string[] FilterOperators = HrDashboardVisualEngine.FilterOperators;
    private static readonly string[] Severities = HrDashboardVisualEngine.AnnotationSeverities;
    private static readonly string[] PublishStatuses = HrDashboardVisualEngine.PublishStatuses;

    private static string? Cl(string? v, int max)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var t = v.Trim();
        return t.Length <= max ? t : t[..max];
    }

    private static bool Valid(string? value, string[] allowed)
        => !string.IsNullOrWhiteSpace(value) && allowed.Contains(value.Trim());

    // ================================================================== خلاصه
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var themes = await _db.HrmDbvThemes.AsNoTracking().ToListAsync(ct);
        var boards = await _db.HrmDbvBoards.AsNoTracking().ToListAsync(ct);
        var cards = await _db.HrmDbvCards.AsNoTracking().ToListAsync(ct);
        var charts = await _db.HrmDbvCharts.AsNoTracking().ToListAsync(ct);
        var series = await _db.HrmDbvSeries.AsNoTracking().ToListAsync(ct);
        var points = await _db.HrmDbvPoints.AsNoTracking().CountAsync(ct);
        var filters = await _db.HrmDbvFilters.AsNoTracking().ToListAsync(ct);
        var notes = await _db.HrmDbvAnnotations.AsNoTracking().ToListAsync(ct);
        var publishes = await _db.HrmDbvPublishes.AsNoTracking().ToListAsync(ct);
        var renders = await _db.HrmDbvRenderLogs.AsNoTracking().ToListAsync(ct);
        var anlValues = await _db.HrmAnlSnapshotValues.AsNoTracking().CountAsync(ct);

        var lastRender = renders.OrderByDescending(r => r.Id).FirstOrDefault();
        var occupancy = boards.Count == 0 ? 0 : (int)Math.Round(
            cards.Sum(c => c.W * c.H) * 100.0 / boards.Count / (HrDashboardVisualEngine.GridColumns * 6));

        return Ok(new
        {
            hasData = boards.Count > 0,
            themes = new
            {
                total = themes.Count,
                defaultTheme = themes.FirstOrDefault(t => t.IsDefault)?.Title,
                dark = themes.Count(t => t.Mode == "تیره")
            },
            boards = new
            {
                total = boards.Count,
                active = boards.Count(b => b.Status == "فعال"),
                cards = cards.Count,
                charts = charts.Count,
                occupancy
            },
            cards = new
            {
                total = cards.Count,
                byKind = CardKinds.Select(k => new { kind = k, count = cards.Count(c => c.Kind == k) }).ToList(),
                charts = cards.Count(c => charts.Any(ch => ch.CardId == c.Id))
            },
            series = new
            {
                total = series.Count,
                metricBased = series.Count(s => s.SourceKind == "شاخص"),
                manual = series.Count(s => s.SourceKind == "دستی"),
                points,
                charts = new { total = charts.Count, gauge = charts.Count(c => c.Kind == "گیج"), line = charts.Count(c => c.Kind == "خطی") }
            },
            filters = new { total = filters.Count, active = filters.Count(f => f.IsActive) },
            annotations = new
            {
                total = notes.Count,
                warn = notes.Count(n => n.Severity == "هشدار"),
                critical = notes.Count(n => n.Severity == "بحرانی")
            },
            publishes = new
            {
                total = publishes.Count,
                published = publishes.Count(p => p.Status == "منتشرشده"),
                draft = publishes.Count(p => p.Status == "پیش‌نویس"),
                archived = publishes.Count(p => p.Status == "آرشیو")
            },
            renders = new
            {
                total = renders.Count,
                lastAt = lastRender?.RenderedAt,
                lastCards = lastRender?.Cards ?? 0,
                lastPoints = lastRender?.Points ?? 0,
                lastDurationMs = lastRender?.DurationMs ?? 0,
                avgDurationMs = renders.Count == 0 ? 0 : (int)Math.Round(renders.Average(r => (double)r.DurationMs))
            },
            source = new { phase15Values = anlValues }
        });
    }

    // ================================================================== تم‌ها
    [HttpGet("themes")]
    public async Task<IActionResult> GetThemes(CancellationToken ct)
    {
        var rows = await _db.HrmDbvThemes.AsNoTracking()
            .OrderByDescending(t => t.IsDefault).ThenBy(t => t.Code).ToListAsync(ct);
        var boards = await _db.HrmDbvBoards.AsNoTracking().Select(b => b.ThemeId).ToListAsync(ct);
        var list = rows.Select(t => new
        {
            t.Id, t.Code, t.Title, t.Mode, t.PrimaryColor, t.AccentColor, t.FontFamily, t.IsDefault, t.Note,
            textColor = HrDashboardVisualEngine.ReadableText(t.PrimaryColor),
            luminance = HrDashboardVisualEngine.Luminance(t.PrimaryColor),
            boardCount = boards.Count(b => b == t.Id)
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record ThemeInput(string? Code, string? Title, string? Mode, string? PrimaryColor,
                                    string? AccentColor, string? FontFamily, bool? IsDefault, string? Note);

    [HttpPost("themes")]
    public async Task<IActionResult> CreateTheme([FromBody] ThemeInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 80);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان تم الزامی است." });
        if (!Valid(input.Mode, ThemeModes))
            return BadRequest(new { message = "حالت تم باید «روشن» یا «تیره» باشد." });
        if (!HrDashboardVisualEngine.IsHex(input.PrimaryColor) || !HrDashboardVisualEngine.IsHex(input.AccentColor))
            return BadRequest(new { message = "رنگ‌ها باید در قالب #RRGGBB باشند." });
        if (await _db.HrmDbvThemes.AnyAsync(t => t.Code == code, ct))
            return Conflict(new { message = "تمی با این کد ثبت شده است." });
        var row = new HrmDbvTheme
        {
            Code = code, Title = title, Mode = input.Mode!.Trim(),
            PrimaryColor = input.PrimaryColor!.Trim().ToLowerInvariant(),
            AccentColor = input.AccentColor!.Trim().ToLowerInvariant(),
            FontFamily = Cl(input.FontFamily, 40), IsDefault = input.IsDefault ?? false, Note = Cl(input.Note, 200)
        };
        if (row.IsDefault)
            foreach (var other in await _db.HrmDbvThemes.Where(t => t.IsDefault).ToListAsync(ct))
                other.IsDefault = false;
        _db.HrmDbvThemes.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "تم بصری ثبت شد." });
    }

    [HttpPut("themes/{id:int}")]
    public async Task<IActionResult> UpdateTheme(int id, [FromBody] ThemeInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmDbvThemes.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (row == null) return NotFound(new { message = "تم یافت نشد." });
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 80);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان تم الزامی است." });
        if (await _db.HrmDbvThemes.AnyAsync(t => t.Code == code && t.Id != id, ct))
            return Conflict(new { message = "تم دیگری با این کد وجود دارد." });
        row.Code = code; row.Title = title;
        if (!string.IsNullOrWhiteSpace(input.Mode))
        {
            if (!Valid(input.Mode, ThemeModes))
                return BadRequest(new { message = "حالت تم باید «روشن» یا «تیره» باشد." });
            row.Mode = input.Mode.Trim();
        }
        if (!string.IsNullOrWhiteSpace(input.PrimaryColor))
        {
            if (!HrDashboardVisualEngine.IsHex(input.PrimaryColor))
                return BadRequest(new { message = "رنگ اصلی باید در قالب #RRGGBB باشد." });
            row.PrimaryColor = input.PrimaryColor.Trim().ToLowerInvariant();
        }
        if (!string.IsNullOrWhiteSpace(input.AccentColor))
        {
            if (!HrDashboardVisualEngine.IsHex(input.AccentColor))
                return BadRequest(new { message = "رنگ مکمل باید در قالب #RRGGBB باشد." });
            row.AccentColor = input.AccentColor.Trim().ToLowerInvariant();
        }
        row.FontFamily = Cl(input.FontFamily, 40); row.Note = Cl(input.Note, 200);
        if (input.IsDefault == true)
        {
            foreach (var other in await _db.HrmDbvThemes.Where(t => t.IsDefault && t.Id != id).ToListAsync(ct))
                other.IsDefault = false;
            row.IsDefault = true;
        }
        else if (input.IsDefault == false) row.IsDefault = false;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "تم بصری ذخیره شد.", id });
    }

    [HttpDelete("themes/{id:int}")]
    public async Task<IActionResult> DeleteTheme(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmDbvThemes.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (row == null) return NotFound(new { message = "تم یافت نشد." });
        if (row.IsDefault) return Conflict(new { message = "تم پیش‌فرض حذف نمی‌شود؛ ابتدا تم دیگری را پیش‌فرض کنید." });
        var boards = await _db.HrmDbvBoards.CountAsync(b => b.ThemeId == id, ct);
        if (boards > 0)
            return Conflict(new { message = $"این تم در {boards} تخته استفاده شده است؛ ابتدا تم آن‌ها را تغییر دهید." });
        _db.HrmDbvThemes.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "تم حذف شد." });
    }

    // ================================================================== تخته‌ها
    [HttpGet("boards")]
    public async Task<IActionResult> GetBoards([FromQuery] string? status, CancellationToken ct)
    {
        var q = _db.HrmDbvBoards.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(b => b.Status == status);
        var rows = await q.OrderBy(b => b.Code).ToListAsync(ct);
        var cards = await _db.HrmDbvCards.AsNoTracking().ToListAsync(ct);
        var themes = await _db.HrmDbvThemes.AsNoTracking().Select(t => new { t.Id, t.Code, t.Title }).ToListAsync(ct);
        var pubs = await _db.HrmDbvPublishes.AsNoTracking().ToListAsync(ct);
        var list = rows.Select(b =>
        {
            var own = cards.Where(c => c.BoardId == b.Id).ToList();
            var theme = themes.FirstOrDefault(t => t.Id == b.ThemeId);
            return new
            {
                b.Id, b.Code, b.Title, b.Audience, b.ThemeId, themeCode = theme?.Code, themeTitle = theme?.Title,
                b.Period, b.Columns, b.Status, b.OwnerName, b.Note,
                createdAt = b.CreatedAt.ToString("yyyy/MM/dd"),
                cardCount = own.Count,
                chartCount = own.Count(c => c.Kind == "نمودار"),
                rows = own.Count == 0 ? 0 : own.Max(c => c.Y + c.H),
                publishedVersion = pubs.Where(p => p.BoardId == b.Id && p.Status == "منتشرشده")
                                       .OrderByDescending(p => p.Version).FirstOrDefault()?.Version ?? 0
            };
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record BoardInput(string? Code, string? Title, string? Audience, int? ThemeId, string? Period,
                                    int? Columns, string? Status, string? OwnerName, string? Note);

    [HttpPost("boards")]
    public async Task<IActionResult> CreateBoard([FromBody] BoardInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 100);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان تخته الزامی است." });
        if (!Valid(input.Audience, Audiences))
            return BadRequest(new { message = "مخاطب تخته باید «مدیریت ارشد»، «مدیران»، «منابع انسانی» یا «همه» باشد." });
        if (!HrDashboardVisualEngine.IsPeriod(input.Period))
            return BadRequest(new { message = "دوره باید به شکل ۱۴۰۵/۰۹ باشد." });
        if (input.Columns is not null && input.Columns != HrDashboardVisualEngine.GridColumns)
            return BadRequest(new { message = "شبکهٔ تخته همیشه ۱۲ ستونی است." });
        var status = Cl(input.Status, 20) ?? "فعال";
        if (!Valid(status, BoardStatuses))
            return BadRequest(new { message = "وضعیت تخته باید «فعال» یا «غیرفعال» باشد." });
        if (input.ThemeId is > 0 && !await _db.HrmDbvThemes.AnyAsync(t => t.Id == input.ThemeId, ct))
            return NotFound(new { message = "تم انتخاب‌شده یافت نشد." });
        if (await _db.HrmDbvBoards.AnyAsync(b => b.Code == code, ct))
            return Conflict(new { message = "تخته‌ای با این کد ثبت شده است." });
        var row = new HrmDbvBoard
        {
            Code = code, Title = title, Audience = input.Audience!.Trim(), ThemeId = input.ThemeId,
            Period = input.Period!.Trim(), Columns = HrDashboardVisualEngine.GridColumns, Status = status,
            OwnerName = Cl(input.OwnerName, 80), Note = Cl(input.Note, 200), CreatedAt = DateTime.Now
        };
        _db.HrmDbvBoards.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "تختهٔ بصری ثبت شد." });
    }

    [HttpPut("boards/{id:int}")]
    public async Task<IActionResult> UpdateBoard(int id, [FromBody] BoardInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmDbvBoards.FirstOrDefaultAsync(b => b.Id == id, ct);
        if (row == null) return NotFound(new { message = "تخته یافت نشد." });
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 100);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان تخته الزامی است." });
        if (await _db.HrmDbvBoards.AnyAsync(b => b.Code == code && b.Id != id, ct))
            return Conflict(new { message = "تختهٔ دیگری با این کد وجود دارد." });
        if (input.ThemeId is > 0 && !await _db.HrmDbvThemes.AnyAsync(t => t.Id == input.ThemeId, ct))
            return NotFound(new { message = "تم انتخاب‌شده یافت نشد." });
        row.Code = code; row.Title = title;
        if (!string.IsNullOrWhiteSpace(input.Audience))
        {
            if (!Valid(input.Audience, Audiences))
                return BadRequest(new { message = "مخاطب تخته باید «مدیریت ارشد»، «مدیران»، «منابع انسانی» یا «همه» باشد." });
            row.Audience = input.Audience.Trim();
        }
        if (HrDashboardVisualEngine.IsPeriod(input.Period)) row.Period = input.Period!.Trim();
        if (input.ThemeId is not null) row.ThemeId = input.ThemeId > 0 ? input.ThemeId : null;
        row.OwnerName = Cl(input.OwnerName, 80); row.Note = Cl(input.Note, 200);
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, BoardStatuses))
                return BadRequest(new { message = "وضعیت تخته باید «فعال» یا «غیرفعال» باشد." });
            row.Status = input.Status.Trim();
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "تخته ذخیره شد.", id });
    }

    [HttpDelete("boards/{id:int}")]
    public async Task<IActionResult> DeleteBoard(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmDbvBoards.FirstOrDefaultAsync(b => b.Id == id, ct);
        if (row == null) return NotFound(new { message = "تخته یافت نشد." });
        var cards = await _db.HrmDbvCards.CountAsync(c => c.BoardId == id, ct);
        if (cards > 0)
            return Conflict(new { message = $"این تخته {cards} کارت دارد؛ ابتدا کارت‌ها را حذف کنید." });
        _db.HrmDbvBoards.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "تخته حذف شد." });
    }

    // ================================================================== کارت‌ها
    [HttpGet("cards")]
    public async Task<IActionResult> GetCards([FromQuery] int? boardId, CancellationToken ct)
    {
        var q = _db.HrmDbvCards.AsNoTracking();
        if (boardId is > 0) q = q.Where(c => c.BoardId == boardId);
        var rows = await q.OrderBy(c => c.BoardId).ThenBy(c => c.OrderNo).ToListAsync(ct);
        var boards = await _db.HrmDbvBoards.AsNoTracking().Select(b => new { b.Id, b.Code, b.Title }).ToListAsync(ct);
        var charts = await _db.HrmDbvCharts.AsNoTracking().ToListAsync(ct);
        var notes = await _db.HrmDbvAnnotations.AsNoTracking().ToListAsync(ct);
        var list = rows.Select(c => new
        {
            c.Id, c.BoardId,
            boardCode = boards.FirstOrDefault(b => b.Id == c.BoardId)?.Code,
            boardTitle = boards.FirstOrDefault(b => b.Id == c.BoardId)?.Title,
            c.Title, c.Kind, c.X, c.Y, c.W, c.H, c.OrderNo, c.Note,
            chartId = charts.FirstOrDefault(ch => ch.CardId == c.Id)?.Id,
            chartKind = charts.FirstOrDefault(ch => ch.CardId == c.Id)?.Kind,
            annotationCount = notes.Count(n => n.CardId == c.Id),
            gridStyle = $"grid-column: {c.X + 1} / span {c.W}; grid-row: {c.Y + 1} / span {c.H};",
            area = c.W * c.H
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record CardInput(int? BoardId, string? Title, string? Kind, int? X, int? Y, int? W, int? H,
                                   int? OrderNo, string? Note);

    private async Task<IActionResult?> ValidateCardAsync(CardInput input, int ignoreId, CancellationToken ct)
    {
        if (input.BoardId is not > 0) return BadRequest(new { message = "انتخاب تخته الزامی است." });
        if (!await _db.HrmDbvBoards.AnyAsync(b => b.Id == input.BoardId, ct))
            return NotFound(new { message = "تخته یافت نشد." });
        var title = Cl(input.Title, 100);
        if (title == null) return BadRequest(new { message = "عنوان کارت الزامی است." });
        if (!Valid(input.Kind, CardKinds))
            return BadRequest(new { message = "نوع کارت باید «کارت شاخص»، «نمودار»، «جدول»، «متن» یا «بینش» باشد." });
        var x = input.X ?? 0; var y = input.Y ?? 0; var w = input.W ?? 0; var h = input.H ?? 0;
        if (!HrDashboardVisualEngine.FitsGrid(x, y, w, h))
            return BadRequest(new { message = "مکان کارت با شبکهٔ ۱۲ ستونی سازگار نیست (ستون ۰ تا ۱۱، عرض ۱ تا ۱۲، ارتفاع ۱ تا ۸)." });
        var others = await _db.HrmDbvCards.AsNoTracking()
            .Where(c => c.BoardId == input.BoardId && c.Id != ignoreId).ToListAsync(ct);
        var hit = others.FirstOrDefault(c => HrDashboardVisualEngine.Overlaps(x, y, w, h, c.X, c.Y, c.W, c.H));
        if (hit != null)
            return Conflict(new { message = $"این مکان با کارت «{hit.Title}» هم‌پوشانی دارد؛ جای دیگری انتخاب کنید." });
        if (input.OrderNo is not (>= 1 and <= 99))
            return BadRequest(new { message = "ترتیب نمایش باید بین ۱ تا ۹۹ باشد." });
        var dupOrder = await _db.HrmDbvCards.AnyAsync(c => c.BoardId == input.BoardId && c.OrderNo == input.OrderNo && c.Id != ignoreId, ct);
        if (dupOrder) return Conflict(new { message = "ترتیب نمایش تکراری است؛ شمارهٔ دیگری انتخاب کنید." });
        return null;
    }

    [HttpPost("cards")]
    public async Task<IActionResult> CreateCard([FromBody] CardInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var bad = await ValidateCardAsync(input, 0, ct);
        if (bad != null) return bad;
        var row = new HrmDbvCard
        {
            BoardId = input.BoardId!.Value, Title = Cl(input.Title, 100)!, Kind = input.Kind!.Trim(),
            X = input.X ?? 0, Y = input.Y ?? 0, W = input.W ?? 0, H = input.H ?? 0,
            OrderNo = input.OrderNo!.Value, Note = Cl(input.Note, 200)
        };
        _db.HrmDbvCards.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "کارت تخته ثبت شد." });
    }

    [HttpPut("cards/{id:int}")]
    public async Task<IActionResult> UpdateCard(int id, [FromBody] CardInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmDbvCards.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (row == null) return NotFound(new { message = "کارت یافت نشد." });
        var bad = await ValidateCardAsync(input, id, ct);
        if (bad != null) return bad;
        row.BoardId = input.BoardId!.Value; row.Title = Cl(input.Title, 100)!; row.Kind = input.Kind!.Trim();
        row.X = input.X ?? 0; row.Y = input.Y ?? 0; row.W = input.W ?? 0; row.H = input.H ?? 0;
        row.OrderNo = input.OrderNo!.Value; row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "کارت ذخیره شد.", id });
    }

    [HttpDelete("cards/{id:int}")]
    public async Task<IActionResult> DeleteCard(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmDbvCards.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (row == null) return NotFound(new { message = "کارت یافت نشد." });
        var charts = await _db.HrmDbvCharts.CountAsync(c => c.CardId == id, ct);
        if (charts > 0)
            return Conflict(new { message = "این کارت نمودار دارد؛ ابتدا نمودار را حذف کنید." });
        var notes = await _db.HrmDbvAnnotations.CountAsync(n => n.CardId == id, ct);
        if (notes > 0)
            return Conflict(new { message = $"این کارت {notes} یادداشت دارد؛ ابتدا یادداشت‌ها را حذف کنید." });
        _db.HrmDbvCards.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "کارت حذف شد." });
    }

    // ================================================================== نمودارها
    [HttpGet("charts")]
    public async Task<IActionResult> GetCharts([FromQuery] int? cardId, CancellationToken ct)
    {
        var q = _db.HrmDbvCharts.AsNoTracking();
        if (cardId is > 0) q = q.Where(c => c.CardId == cardId);
        var rows = await q.OrderBy(c => c.CardId).ToListAsync(ct);
        var cards = await _db.HrmDbvCards.AsNoTracking().Select(c => new { c.Id, c.Title, c.BoardId }).ToListAsync(ct);
        var series = await _db.HrmDbvSeries.AsNoTracking().ToListAsync(ct);
        var list = rows.Select(c =>
        {
            var card = cards.FirstOrDefault(x => x.Id == c.CardId);
            var own = series.Where(s => s.ChartId == c.Id).ToList();
            return new
            {
                c.Id, c.CardId, cardTitle = card?.Title, boardId = card?.BoardId,
                c.Kind, c.Title, c.ShowLegend, c.ShowValues, c.MaxPoints, c.Note,
                seriesCount = own.Count,
                metricSeries = own.Count(s => s.SourceKind == "شاخص"),
                manualSeries = own.Count(s => s.SourceKind == "دستی")
            };
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record ChartInput(int? CardId, string? Kind, string? Title, bool? ShowLegend,
                                    bool? ShowValues, int? MaxPoints, string? Note);

    [HttpPost("charts")]
    public async Task<IActionResult> CreateChart([FromBody] ChartInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.CardId is not > 0) return BadRequest(new { message = "انتخاب کارت الزامی است." });
        if (!await _db.HrmDbvCards.AnyAsync(c => c.Id == input.CardId, ct))
            return NotFound(new { message = "کارت یافت نشد." });
        var title = Cl(input.Title, 100);
        if (title == null) return BadRequest(new { message = "عنوان نمودار الزامی است." });
        if (!Valid(input.Kind, ChartKinds))
            return BadRequest(new { message = "نوع نمودار باید «خطی»، «میله‌ای»، «دایره‌ای»، «قیف»، «گیج» یا «آبشاری» باشد." });
        if (input.MaxPoints is < 3 or > 24)
            return BadRequest(new { message = "حداکثر تعداد نقطه باید بین ۳ تا ۲۴ باشد." });
        if (await _db.HrmDbvCharts.AnyAsync(c => c.CardId == input.CardId, ct))
            return Conflict(new { message = "این کارت قبلاً نمودار دارد؛ همان را ویرایش کنید." });
        var row = new HrmDbvChart
        {
            CardId = input.CardId!.Value, Kind = input.Kind!.Trim(), Title = title,
            ShowLegend = input.ShowLegend ?? true, ShowValues = input.ShowValues ?? false,
            MaxPoints = input.MaxPoints ?? 12, Note = Cl(input.Note, 200)
        };
        _db.HrmDbvCharts.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "نمودار ثبت شد." });
    }

    [HttpPut("charts/{id:int}")]
    public async Task<IActionResult> UpdateChart(int id, [FromBody] ChartInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmDbvCharts.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (row == null) return NotFound(new { message = "نمودار یافت نشد." });
        var title = Cl(input.Title, 100);
        if (title == null) return BadRequest(new { message = "عنوان نمودار الزامی است." });
        if (!string.IsNullOrWhiteSpace(input.Kind))
        {
            if (!Valid(input.Kind, ChartKinds))
                return BadRequest(new { message = "نوع نمودار باید «خطی»، «میله‌ای»، «دایره‌ای»، «قیف»، «گیج» یا «آبشاری» باشد." });
            row.Kind = input.Kind.Trim();
        }
        if (input.MaxPoints is < 3 or > 24)
            return BadRequest(new { message = "حداکثر تعداد نقطه باید بین ۳ تا ۲۴ باشد." });
        row.Title = title; row.MaxPoints = input.MaxPoints ?? row.MaxPoints;
        if (input.ShowLegend.HasValue) row.ShowLegend = input.ShowLegend.Value;
        if (input.ShowValues.HasValue) row.ShowValues = input.ShowValues.Value;
        row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "نمودار ذخیره شد.", id });
    }

    [HttpDelete("charts/{id:int}")]
    public async Task<IActionResult> DeleteChart(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmDbvCharts.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (row == null) return NotFound(new { message = "نمودار یافت نشد." });
        var series = await _db.HrmDbvSeries.CountAsync(s => s.ChartId == id, ct);
        if (series > 0)
            return Conflict(new { message = $"این نمودار {series} سری داده دارد؛ ابتدا سری‌ها را حذف کنید." });
        _db.HrmDbvCharts.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "نمودار حذف شد." });
    }

    // ================================================================== سری‌ها
    [HttpGet("series")]
    public async Task<IActionResult> GetSeries([FromQuery] int? chartId, CancellationToken ct)
    {
        var q = _db.HrmDbvSeries.AsNoTracking();
        if (chartId is > 0) q = q.Where(s => s.ChartId == chartId);
        var rows = await q.OrderBy(s => s.ChartId).ThenBy(s => s.OrderNo).ToListAsync(ct);
        var charts = await _db.HrmDbvCharts.AsNoTracking().Select(c => new { c.Id, c.Title, c.CardId, c.MaxPoints }).ToListAsync(ct);
        var metrics = await _db.HrmAnlMetrics.AsNoTracking()
            .Select(m => new { m.Id, m.Code, m.Title, m.Unit, m.Direction }).ToListAsync(ct);
        var points = await _db.HrmDbvPoints.AsNoTracking().ToListAsync(ct);
        var list = rows.Select(s =>
        {
            var chart = charts.FirstOrDefault(c => c.Id == s.ChartId);
            var metric = metrics.FirstOrDefault(m => m.Id == s.MetricId);
            var own = points.Where(p => p.SeriesId == s.Id).OrderBy(p => p.Period).ToList();
            return new
            {
                s.Id, s.ChartId, chartTitle = chart?.Title, cardId = chart?.CardId,
                s.Label, s.SourceKind, s.MetricId, metricCode = metric?.Code, metricTitle = metric?.Title,
                metricUnit = metric?.Unit, s.Color, s.LineWidth, s.Aggregate, s.OrderNo, s.Note,
                pointCount = own.Count,
                manualLast = own.Count == 0 ? (decimal?)null : own[^1].Value,
                textColor = HrDashboardVisualEngine.ReadableText(s.Color)
            };
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record SeriesInput(int? ChartId, string? Label, string? SourceKind, int? MetricId,
                                     string? Color, int? LineWidth, string? Aggregate, int? OrderNo, string? Note);

    [HttpPost("series")]
    public async Task<IActionResult> CreateSeries([FromBody] SeriesInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.ChartId is not > 0) return BadRequest(new { message = "انتخاب نمودار الزامی است." });
        if (!await _db.HrmDbvCharts.AnyAsync(c => c.Id == input.ChartId, ct))
            return NotFound(new { message = "نمودار یافت نشد." });
        var label = Cl(input.Label, 60);
        if (label == null) return BadRequest(new { message = "برچسب سری الزامی است." });
        if (!Valid(input.SourceKind, SourceKinds))
            return BadRequest(new { message = "منبع سری باید «شاخص» یا «دستی» باشد." });
        if (!Valid(input.Aggregate, Aggregates))
            return BadRequest(new { message = "سیاست تجمیع باید «آخرین»، «میانگین» یا «جمع» باشد." });
        if (!HrDashboardVisualEngine.IsHex(input.Color))
            return BadRequest(new { message = "رنگ سری باید در قالب #RRGGBB باشد." });
        if (input.LineWidth is < 1 or > 6)
            return BadRequest(new { message = "ضخامت خط باید بین ۱ تا ۶ باشد." });
        if (input.SourceKind!.Trim() == "شاخص")
        {
            if (input.MetricId is not > 0) return BadRequest(new { message = "برای سری متصل به شاخص، انتخاب شاخص الزامی است." });
            if (!await _db.HrmAnlMetrics.AnyAsync(m => m.Id == input.MetricId, ct))
                return NotFound(new { message = "شاخص انتخاب‌شده یافت نشد." });
        }
        if (await _db.HrmDbvSeries.AnyAsync(s => s.ChartId == input.ChartId && s.Label == label, ct))
            return Conflict(new { message = "سری دیگری با این برچسب در همین نمودار وجود دارد." });
        var row = new HrmDbvSeries
        {
            ChartId = input.ChartId!.Value, Label = label, SourceKind = input.SourceKind!.Trim(),
            MetricId = input.SourceKind.Trim() == "شاخص" ? input.MetricId : null,
            Color = input.Color!.Trim().ToLowerInvariant(), LineWidth = input.LineWidth ?? 2,
            Aggregate = input.Aggregate!.Trim(), OrderNo = input.OrderNo ?? 1, Note = Cl(input.Note, 200)
        };
        _db.HrmDbvSeries.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "سری داده ثبت شد." });
    }

    [HttpPut("series/{id:int}")]
    public async Task<IActionResult> UpdateSeries(int id, [FromBody] SeriesInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmDbvSeries.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (row == null) return NotFound(new { message = "سری یافت نشد." });
        var label = Cl(input.Label, 60);
        if (label == null) return BadRequest(new { message = "برچسب سری الزامی است." });
        if (await _db.HrmDbvSeries.AnyAsync(s => s.ChartId == row.ChartId && s.Label == label && s.Id != id, ct))
            return Conflict(new { message = "سری دیگری با این برچسب در همین نمودار وجود دارد." });
        if (!string.IsNullOrWhiteSpace(input.SourceKind))
        {
            if (!Valid(input.SourceKind, SourceKinds))
                return BadRequest(new { message = "منبع سری باید «شاخص» یا «دستی» باشد." });
            row.SourceKind = input.SourceKind.Trim();
        }
        if (row.SourceKind == "شاخص")
        {
            var metricId = input.MetricId ?? row.MetricId;
            if (metricId is not > 0) return BadRequest(new { message = "برای سری متصل به شاخص، انتخاب شاخص الزامی است." });
            if (!await _db.HrmAnlMetrics.AnyAsync(m => m.Id == metricId, ct))
                return NotFound(new { message = "شاخص انتخاب‌شده یافت نشد." });
            row.MetricId = metricId;
        }
        else row.MetricId = null;
        if (!string.IsNullOrWhiteSpace(input.Color))
        {
            if (!HrDashboardVisualEngine.IsHex(input.Color))
                return BadRequest(new { message = "رنگ سری باید در قالب #RRGGBB باشد." });
            row.Color = input.Color.Trim().ToLowerInvariant();
        }
        if (!string.IsNullOrWhiteSpace(input.Aggregate))
        {
            if (!Valid(input.Aggregate, Aggregates))
                return BadRequest(new { message = "سیاست تجمیع باید «آخرین»، «میانگین» یا «جمع» باشد." });
            row.Aggregate = input.Aggregate.Trim();
        }
        if (input.LineWidth is < 1 or > 6)
            return BadRequest(new { message = "ضخامت خط باید بین ۱ تا ۶ باشد." });
        row.LineWidth = input.LineWidth ?? row.LineWidth;
        row.Label = label; row.OrderNo = input.OrderNo ?? row.OrderNo; row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "سری داده ذخیره شد.", id });
    }

    [HttpDelete("series/{id:int}")]
    public async Task<IActionResult> DeleteSeries(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmDbvSeries.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (row == null) return NotFound(new { message = "سری یافت نشد." });
        var points = await _db.HrmDbvPoints.CountAsync(p => p.SeriesId == id, ct);
        if (points > 0)
            return Conflict(new { message = $"این سری {points} نقطهٔ داده دارد؛ ابتدا نقطه‌ها را حذف کنید." });
        _db.HrmDbvSeries.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "سری داده حذف شد." });
    }

    // ================================================================== نقطه‌های داده
    [HttpGet("points")]
    public async Task<IActionResult> GetPoints([FromQuery] int? seriesId, CancellationToken ct)
    {
        var q = _db.HrmDbvPoints.AsNoTracking();
        if (seriesId is > 0) q = q.Where(p => p.SeriesId == seriesId);
        var rows = await q.OrderBy(p => p.SeriesId).ThenBy(p => p.Period).ToListAsync(ct);
        var series = await _db.HrmDbvSeries.AsNoTracking()
            .Select(s => new { s.Id, s.Label, s.ChartId, s.SourceKind }).ToListAsync(ct);
        var list = rows.Select(p =>
        {
            var s = series.FirstOrDefault(x => x.Id == p.SeriesId);
            return new
            {
                p.Id, p.SeriesId, seriesLabel = s?.Label, chartId = s?.ChartId,
                p.Period, p.Value, p.Note
            };
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record PointInput(int? SeriesId, string? Period, decimal? Value, string? Note);

    [HttpPost("points")]
    public async Task<IActionResult> CreatePoint([FromBody] PointInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.SeriesId is not > 0) return BadRequest(new { message = "انتخاب سری الزامی است." });
        var series = await _db.HrmDbvSeries.FirstOrDefaultAsync(s => s.Id == input.SeriesId, ct);
        if (series == null) return NotFound(new { message = "سری یافت نشد." });
        if (series.SourceKind != "دستی")
            return BadRequest(new { message = "برای سری متصل به شاخص، نقطهٔ دستی ثبت نمی‌شود؛ مقدار از عکس وضعیت فاز ۱۵ خوانده می‌شود." });
        if (!HrDashboardVisualEngine.IsPeriod(input.Period))
            return BadRequest(new { message = "دوره باید به شکل ۱۴۰۵/۰۹ باشد." });
        if (input.Value is null or < 0) return BadRequest(new { message = "مقدار نقطه باید عددی نامنفی باشد." });
        if (await _db.HrmDbvPoints.AnyAsync(p => p.SeriesId == input.SeriesId && p.Period == input.Period!.Trim(), ct))
            return Conflict(new { message = "برای این سری در همین دوره نقطه ثبت شده است." });
        var row = new HrmDbvPoint
        {
            SeriesId = input.SeriesId!.Value, Period = input.Period!.Trim(),
            Value = input.Value!.Value, Note = Cl(input.Note, 200)
        };
        _db.HrmDbvPoints.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "نقطهٔ داده ثبت شد." });
    }

    [HttpPut("points/{id:int}")]
    public async Task<IActionResult> UpdatePoint(int id, [FromBody] PointInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmDbvPoints.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (row == null) return NotFound(new { message = "نقطهٔ داده یافت نشد." });
        if (!HrDashboardVisualEngine.IsPeriod(input.Period))
            return BadRequest(new { message = "دوره باید به شکل ۱۴۰۵/۰۹ باشد." });
        if (input.Value is null or < 0) return BadRequest(new { message = "مقدار نقطه باید عددی نامنفی باشد." });
        if (await _db.HrmDbvPoints.AnyAsync(p => p.SeriesId == row.SeriesId && p.Period == input.Period!.Trim() && p.Id != id, ct))
            return Conflict(new { message = "برای این سری در همین دوره نقطه ثبت شده است." });
        row.Period = input.Period!.Trim(); row.Value = input.Value!.Value; row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "نقطهٔ داده ذخیره شد.", id });
    }

    [HttpDelete("points/{id:int}")]
    public async Task<IActionResult> DeletePoint(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmDbvPoints.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (row == null) return NotFound(new { message = "نقطهٔ داده یافت نشد." });
        _db.HrmDbvPoints.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "نقطهٔ داده حذف شد." });
    }

    // ================================================================== فیلترها
    [HttpGet("filters")]
    public async Task<IActionResult> GetFilters([FromQuery] int? boardId, CancellationToken ct)
    {
        var q = _db.HrmDbvFilters.AsNoTracking();
        if (boardId is > 0) q = q.Where(f => f.BoardId == boardId);
        var rows = await q.OrderBy(f => f.BoardId).ToListAsync(ct);
        var boards = await _db.HrmDbvBoards.AsNoTracking().Select(b => new { b.Id, b.Code, b.Title }).ToListAsync(ct);
        var list = rows.Select(f => new
        {
            f.Id, f.BoardId,
            boardCode = boards.FirstOrDefault(b => b.Id == f.BoardId)?.Code,
            boardTitle = boards.FirstOrDefault(b => b.Id == f.BoardId)?.Title,
            f.Field, f.Operator, f.Value, f.IsActive, f.Note
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record FilterInput(int? BoardId, string? Field, string? Operator, string? Value,
                                     bool? IsActive, string? Note);

    [HttpPost("filters")]
    public async Task<IActionResult> CreateFilter([FromBody] FilterInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.BoardId is not > 0) return BadRequest(new { message = "انتخاب تخته الزامی است." });
        if (!await _db.HrmDbvBoards.AnyAsync(b => b.Id == input.BoardId, ct))
            return NotFound(new { message = "تخته یافت نشد." });
        if (!Valid(input.Field, FilterFields))
            return BadRequest(new { message = "فیلد فیلتر باید «دوره»، «واحد»، «دسته» یا «شاخص» باشد." });
        if (!Valid(input.Operator, FilterOperators))
            return BadRequest(new { message = "عملگر فیلتر باید «برابر»، «شامل» یا «بازه» باشد." });
        var value = Cl(input.Value, 60);
        if (value == null) return BadRequest(new { message = "مقدار فیلتر الزامی است." });
        var row = new HrmDbvFilter
        {
            BoardId = input.BoardId!.Value, Field = input.Field!.Trim(), Operator = input.Operator!.Trim(),
            Value = value, IsActive = input.IsActive ?? true, Note = Cl(input.Note, 200)
        };
        _db.HrmDbvFilters.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "فیلتر تخته ثبت شد." });
    }

    [HttpPut("filters/{id:int}")]
    public async Task<IActionResult> UpdateFilter(int id, [FromBody] FilterInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmDbvFilters.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (row == null) return NotFound(new { message = "فیلتر یافت نشد." });
        if (!string.IsNullOrWhiteSpace(input.Field))
        {
            if (!Valid(input.Field, FilterFields))
                return BadRequest(new { message = "فیلد فیلتر باید «دوره»، «واحد»، «دسته» یا «شاخص» باشد." });
            row.Field = input.Field.Trim();
        }
        if (!string.IsNullOrWhiteSpace(input.Operator))
        {
            if (!Valid(input.Operator, FilterOperators))
                return BadRequest(new { message = "عملگر فیلتر باید «برابر»، «شامل» یا «بازه» باشد." });
            row.Operator = input.Operator.Trim();
        }
        var value = Cl(input.Value, 60);
        if (value == null) return BadRequest(new { message = "مقدار فیلتر الزامی است." });
        row.Value = value;
        if (input.IsActive.HasValue) row.IsActive = input.IsActive.Value;
        row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "فیلتر ذخیره شد.", id });
    }

    [HttpDelete("filters/{id:int}")]
    public async Task<IActionResult> DeleteFilter(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmDbvFilters.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (row == null) return NotFound(new { message = "فیلتر یافت نشد." });
        _db.HrmDbvFilters.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "فیلتر حذف شد." });
    }

    // ================================================================== یادداشت‌ها
    [HttpGet("annotations")]
    public async Task<IActionResult> GetAnnotations([FromQuery] int? cardId, [FromQuery] string? severity,
                                                    CancellationToken ct)
    {
        var q = _db.HrmDbvAnnotations.AsNoTracking();
        if (cardId is > 0) q = q.Where(a => a.CardId == cardId);
        if (!string.IsNullOrWhiteSpace(severity)) q = q.Where(a => a.Severity == severity);
        var rows = await q.OrderByDescending(a => a.Id).ToListAsync(ct);
        var cards = await _db.HrmDbvCards.AsNoTracking().Select(c => new { c.Id, c.Title, c.BoardId }).ToListAsync(ct);
        var list = rows.Select(a =>
        {
            var card = cards.FirstOrDefault(c => c.Id == a.CardId);
            return new
            {
                a.Id, a.CardId, cardTitle = card?.Title, boardId = card?.BoardId,
                a.Body, a.AuthorName, a.Severity,
                createdAt = a.CreatedAt.ToString("yyyy/MM/dd")
            };
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record AnnotationInput(int? CardId, string? Body, string? AuthorName, string? Severity);

    [HttpPost("annotations")]
    public async Task<IActionResult> CreateAnnotation([FromBody] AnnotationInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.CardId is not > 0) return BadRequest(new { message = "انتخاب کارت الزامی است." });
        if (!await _db.HrmDbvCards.AnyAsync(c => c.Id == input.CardId, ct))
            return NotFound(new { message = "کارت یافت نشد." });
        var body = Cl(input.Body, 300);
        if (body == null) return BadRequest(new { message = "متن یادداشت الزامی است." });
        if (!Valid(input.Severity, Severities))
            return BadRequest(new { message = "شدت یادداشت باید «اطلاع»، «هشدار» یا «بحرانی» باشد." });
        var row = new HrmDbvAnnotation
        {
            CardId = input.CardId!.Value, Body = body, AuthorName = Cl(input.AuthorName, 80),
            Severity = input.Severity!.Trim(), CreatedAt = DateTime.Now
        };
        _db.HrmDbvAnnotations.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "یادداشت ثبت شد." });
    }

    [HttpPut("annotations/{id:int}")]
    public async Task<IActionResult> UpdateAnnotation(int id, [FromBody] AnnotationInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmDbvAnnotations.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (row == null) return NotFound(new { message = "یادداشت یافت نشد." });
        var body = Cl(input.Body, 300);
        if (body == null) return BadRequest(new { message = "متن یادداشت الزامی است." });
        if (!string.IsNullOrWhiteSpace(input.Severity))
        {
            if (!Valid(input.Severity, Severities))
                return BadRequest(new { message = "شدت یادداشت باید «اطلاع»، «هشدار» یا «بحرانی» باشد." });
            row.Severity = input.Severity.Trim();
        }
        row.Body = body; row.AuthorName = Cl(input.AuthorName, 80) ?? row.AuthorName;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "یادداشت ذخیره شد.", id });
    }

    [HttpDelete("annotations/{id:int}")]
    public async Task<IActionResult> DeleteAnnotation(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmDbvAnnotations.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (row == null) return NotFound(new { message = "یادداشت یافت نشد." });
        _db.HrmDbvAnnotations.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "یادداشت حذف شد." });
    }

    // ================================================================== انتشار نسخه
    [HttpGet("publishes")]
    public async Task<IActionResult> GetPublishes([FromQuery] string? status, [FromQuery] int? boardId,
                                                  CancellationToken ct)
    {
        var q = _db.HrmDbvPublishes.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(p => p.Status == status);
        if (boardId is > 0) q = q.Where(p => p.BoardId == boardId);
        var rows = await q.OrderByDescending(p => p.Id).ToListAsync(ct);
        var boards = await _db.HrmDbvBoards.AsNoTracking().Select(b => new { b.Id, b.Code, b.Title }).ToListAsync(ct);
        var list = rows.Select(p => new
        {
            p.Id, p.BoardId,
            boardCode = boards.FirstOrDefault(b => b.Id == p.BoardId)?.Code,
            boardTitle = boards.FirstOrDefault(b => b.Id == p.BoardId)?.Title,
            p.Version, p.Audience, p.Status, p.PublishedDate, p.PublishedBy, p.Note,
            label = $"نسخهٔ {p.Version}"
        }).ToList();
        return Ok(new
        {
            count = list.Count,
            published = list.Count(p => p.Status == "منتشرشده"),
            draft = list.Count(p => p.Status == "پیش‌نویس"),
            rows = list
        });
    }

    public sealed record PublishInput(int? BoardId, string? Audience, string? Status, string? PublishedDate,
                                      string? PublishedBy, string? Note, int? Version);

    [HttpPost("publishes")]
    public async Task<IActionResult> CreatePublish([FromBody] PublishInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.BoardId is not > 0) return BadRequest(new { message = "انتخاب تخته الزامی است." });
        if (!await _db.HrmDbvBoards.AnyAsync(b => b.Id == input.BoardId, ct))
            return NotFound(new { message = "تخته یافت نشد." });
        var cards = await _db.HrmDbvCards.CountAsync(c => c.BoardId == input.BoardId, ct);
        if (cards == 0)
            return Conflict(new { message = "تختهٔ بدون کارت منتشر نمی‌شود؛ ابتدا دست‌کم یک کارت اضافه کنید." });
        if (!Valid(input.Audience, Audiences))
            return BadRequest(new { message = "مخاطب انتشار باید «مدیریت ارشد»، «مدیران»، «منابع انسانی» یا «همه» باشد." });
        var status = Cl(input.Status, 20) ?? "پیش‌نویس";
        if (!Valid(status, PublishStatuses))
            return BadRequest(new { message = "وضعیت انتشار باید «پیش‌نویس»، «منتشرشده» یا «آرشیو» باشد." });
        var date = Cl(input.PublishedDate, 10) ?? HrDashboardVisualEngine.Today();
        if (status == "منتشرشده")
        {
            foreach (var old in await _db.HrmDbvPublishes
                         .Where(p => p.BoardId == input.BoardId && p.Status == "منتشرشده").ToListAsync(ct))
                old.Status = "آرشیو";
        }
        var last = await _db.HrmDbvPublishes.Where(p => p.BoardId == input.BoardId)
            .OrderByDescending(p => p.Version).Select(p => (int?)p.Version).FirstOrDefaultAsync(ct) ?? 0;
        var row = new HrmDbvPublish
        {
            BoardId = input.BoardId!.Value, Version = HrDashboardVisualEngine.NextVersion(last),
            Audience = input.Audience!.Trim(), Status = status, PublishedDate = date,
            PublishedBy = Cl(input.PublishedBy, 80) ?? "مدیر منابع انسانی", Note = Cl(input.Note, 200)
        };
        _db.HrmDbvPublishes.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, version = row.Version, message = $"نسخهٔ {row.Version} ثبت شد." });
    }

    [HttpPut("publishes/{id:int}")]
    public async Task<IActionResult> UpdatePublish(int id, [FromBody] PublishInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmDbvPublishes.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (row == null) return NotFound(new { message = "نسخهٔ انتشار یافت نشد." });
        if (row.Status == "منتشرشده" && (input.Status?.Trim() ?? "") != "آرشیو")
            return Conflict(new { message = "نسخهٔ منتشرشده قابل ویرایش نیست؛ برای اصلاح آن را آرشیو کنید." });
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, PublishStatuses))
                return BadRequest(new { message = "وضعیت انتشار باید «پیش‌نویس»، «منتشرشده» یا «آرشیو» باشد." });
            if (input.Status.Trim() == "منتشرشده")
            {
                var cards = await _db.HrmDbvCards.CountAsync(c => c.BoardId == row.BoardId, ct);
                if (cards == 0)
                    return Conflict(new { message = "تختهٔ بدون کارت منتشر نمی‌شود؛ ابتدا دست‌کم یک کارت اضافه کنید." });
                foreach (var old in await _db.HrmDbvPublishes
                             .Where(p => p.BoardId == row.BoardId && p.Status == "منتشرشده" && p.Id != id).ToListAsync(ct))
                    old.Status = "آرشیو";
            }
            row.Status = input.Status.Trim();
        }
        if (!string.IsNullOrWhiteSpace(input.Audience))
        {
            if (!Valid(input.Audience, Audiences))
                return BadRequest(new { message = "مخاطب انتشار باید «مدیریت ارشد»، «مدیران»، «منابع انسانی» یا «همه» باشد." });
            row.Audience = input.Audience.Trim();
        }
        row.PublishedDate = Cl(input.PublishedDate, 10) ?? row.PublishedDate;
        row.PublishedBy = Cl(input.PublishedBy, 80) ?? row.PublishedBy;
        row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "نسخهٔ انتشار ذخیره شد.", id, row.Status });
    }

    [HttpDelete("publishes/{id:int}")]
    public async Task<IActionResult> DeletePublish(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmDbvPublishes.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (row == null) return NotFound(new { message = "نسخهٔ انتشار یافت نشد." });
        if (row.Status == "منتشرشده")
            return Conflict(new { message = "نسخهٔ منتشرشده حذف نمی‌شود؛ ابتدا آن را آرشیو کنید." });
        _db.HrmDbvPublishes.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "نسخهٔ انتشار حذف شد." });
    }

    // ================================================================== رندر و بوم
    // ---------- قراردادهای بوم (typed تا سمت کلاینت بدون حدس خوانده شود)
    public sealed record CanvasPointVm(string Period, decimal Value);
    public sealed record CanvasSeriesVm(int Id, int ChartId, string Label, string SourceKind, int? MetricId,
        string? MetricCode, string? MetricTitle, string? MetricUnit, string Color, string TextColor,
        int LineWidth, string Aggregate, int PointCount, List<CanvasPointVm> Points,
        decimal Last, decimal Min, decimal Max, decimal Avg, decimal Total, int Delta, List<int> Sparkline);
    public sealed record CanvasAnnotationVm(int Id, string Body, string? AuthorName, string Severity, string CreatedAt);
    public sealed record CanvasChartVm(int Id, string Kind, string Title, bool ShowLegend, bool ShowValues,
        int MaxPoints, List<CanvasSeriesVm> Series);
    public sealed record CanvasCardVm(int Id, string Title, string Kind, int X, int Y, int W, int H, int OrderNo,
        string? Note, string GridStyle, CanvasChartVm? Chart, List<CanvasAnnotationVm> Annotations, int NoteCount);
    public sealed record CanvasThemeVm(int Id, string Code, string Title, string Mode, string PrimaryColor,
        string AccentColor, string? FontFamily, string OnPrimary, string OnAccent);
    public sealed record CanvasBoardVm(int Id, string Code, string Title, string Audience, string Period,
        int Columns, string Status, string? OwnerName, string? Note);
    public sealed record CanvasFilterVm(int Id, string Field, string Operator, string Value, bool IsActive);
    public sealed record CanvasTotalsVm(int Cards, int Charts, int Series, int Points, int MetricSeries,
        int ManualSeries, int Notes, int Rows, int Occupancy);
    public sealed record CanvasVm(CanvasBoardVm Board, CanvasThemeVm? Theme, List<CanvasCardVm> Cards,
        List<CanvasFilterVm> Filters, CanvasTotalsVm Totals, string RenderedAt);

    /// <summary>ساخت بوم تخته: کارت‌ها، نمودارها و سری‌ها با دادهٔ واقعی فاز ۱۵.</summary>
    private async Task<CanvasVm> BuildCanvasAsync(HrmDbvBoard board, CancellationToken ct)
    {
        var cards = await _db.HrmDbvCards.AsNoTracking()
            .Where(c => c.BoardId == board.Id).OrderBy(c => c.OrderNo).ToListAsync(ct);
        var cardIds = cards.Select(c => c.Id).ToList();
        var charts = await _db.HrmDbvCharts.AsNoTracking().Where(c => cardIds.Contains(c.CardId)).ToListAsync(ct);
        var chartIds = charts.Select(c => c.Id).ToList();
        var series = await _db.HrmDbvSeries.AsNoTracking()
            .Where(s => chartIds.Contains(s.ChartId)).OrderBy(s => s.OrderNo).ToListAsync(ct);
        var seriesIds = series.Select(s => s.Id).ToList();
        var points = await _db.HrmDbvPoints.AsNoTracking()
            .Where(p => seriesIds.Contains(p.SeriesId)).OrderBy(p => p.Period).ToListAsync(ct);
        var notes = await _db.HrmDbvAnnotations.AsNoTracking().Where(a => cardIds.Contains(a.CardId)).ToListAsync(ct);
        var filters = await _db.HrmDbvFilters.AsNoTracking().Where(f => f.BoardId == board.Id).ToListAsync(ct);
        var theme = board.ThemeId == null ? null
            : await _db.HrmDbvThemes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == board.ThemeId, ct);

        var metricIds = series.Where(s => s.MetricId.HasValue).Select(s => s.MetricId!.Value).Distinct().ToList();
        var metrics = await _db.HrmAnlMetrics.AsNoTracking()
            .Where(m => metricIds.Contains(m.Id)).ToListAsync(ct);
        var phase15 = metricIds.Count == 0
            ? new List<(int MetricId, string Period, decimal Value)>()
            : (await (from v in _db.HrmAnlSnapshotValues.AsNoTracking()
                      join sn in _db.HrmAnlSnapshots.AsNoTracking() on v.SnapshotId equals sn.Id
                      where metricIds.Contains(v.MetricId)
                      select new { v.MetricId, sn.Period, v.Value }).ToListAsync(ct))
              .Select(x => (x.MetricId, x.Period, x.Value)).ToList();

        var seriesVm = new List<CanvasSeriesVm>();
        foreach (var s in series)
        {
            var chart = charts.First(x => x.Id == s.ChartId);
            var metric = metrics.FirstOrDefault(m => m.Id == s.MetricId);
            List<CanvasPointVm> pts = s.SourceKind == "شاخص"
                ? phase15.Where(v => v.MetricId == s.MetricId)
                          .GroupBy(v => v.Period)
                          .Select(g => new CanvasPointVm(g.Key, g.Last().Value))
                          .OrderBy(x => x.Period).ToList()
                : points.Where(p => p.SeriesId == s.Id)
                        .Select(p => new CanvasPointVm(p.Period, p.Value)).ToList();
            if (pts.Count > chart.MaxPoints) pts = pts.Skip(pts.Count - chart.MaxPoints).ToList();
            var nums = pts.Select(x => x.Value).ToList();
            seriesVm.Add(new CanvasSeriesVm(
                s.Id, s.ChartId, s.Label, s.SourceKind, s.MetricId,
                metric?.Code, metric?.Title, metric?.Unit,
                s.Color, HrDashboardVisualEngine.ReadableText(s.Color), s.LineWidth, s.Aggregate, pts.Count, pts,
                nums.Count == 0 ? 0m : nums[^1],
                nums.Count == 0 ? 0m : nums.Min(),
                nums.Count == 0 ? 0m : nums.Max(),
                nums.Count == 0 ? 0m : Math.Round(nums.Average(), 2),
                HrDashboardVisualEngine.Aggregate(s.Aggregate, nums),
                HrDashboardVisualEngine.Delta(nums),
                HrDashboardVisualEngine.Sparkline(nums)));
        }

        var cardVm = cards.Select(c =>
        {
            var chart = charts.FirstOrDefault(ch => ch.CardId == c.Id);
            var own = chart == null
                ? new List<CanvasSeriesVm>()
                : seriesVm.Where(x => x.ChartId == chart.Id).ToList();
            var ownNotes = notes.Where(n => n.CardId == c.Id)
                .Select(n => new CanvasAnnotationVm(n.Id, n.Body, n.AuthorName, n.Severity,
                                                    n.CreatedAt.ToString("yyyy/MM/dd"))).ToList();
            return new CanvasCardVm(
                c.Id, c.Title, c.Kind, c.X, c.Y, c.W, c.H, c.OrderNo, c.Note,
                $"grid-column: {c.X + 1} / span {c.W}; grid-row: {c.Y + 1} / span {c.H};",
                chart == null ? null
                    : new CanvasChartVm(chart.Id, chart.Kind, chart.Title, chart.ShowLegend, chart.ShowValues,
                                        chart.MaxPoints, own),
                ownNotes, ownNotes.Count);
        }).ToList();

        var maxRow = cards.Count == 0 ? 1 : cards.Max(c => c.Y + c.H);
        var area = cards.Sum(c => c.W * c.H);

        return new CanvasVm(
            new CanvasBoardVm(board.Id, board.Code, board.Title, board.Audience, board.Period, board.Columns,
                              board.Status, board.OwnerName, board.Note),
            theme == null ? null
                : new CanvasThemeVm(theme.Id, theme.Code, theme.Title, theme.Mode, theme.PrimaryColor,
                                    theme.AccentColor, theme.FontFamily,
                                    HrDashboardVisualEngine.ReadableText(theme.PrimaryColor),
                                    HrDashboardVisualEngine.ReadableText(theme.AccentColor)),
            cardVm,
            filters.Select(f => new CanvasFilterVm(f.Id, f.Field, f.Operator, f.Value, f.IsActive)).ToList(),
            new CanvasTotalsVm(cards.Count, charts.Count, series.Count, seriesVm.Sum(x => x.PointCount),
                               series.Count(s => s.SourceKind == "شاخص"), series.Count(s => s.SourceKind == "دستی"),
                               notes.Count, maxRow, HrDashboardVisualEngine.Occupancy(area, maxRow)),
            HrDashboardVisualEngine.Now());
    }

    [HttpGet("boards/{id:int}/canvas")]
    public async Task<IActionResult> Canvas(int id, CancellationToken ct)
    {
        var board = await _db.HrmDbvBoards.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, ct);
        if (board == null) return NotFound(new { message = "تخته یافت نشد." });
        return Ok(await BuildCanvasAsync(board, ct));
    }

    [HttpPost("boards/{id:int}/render")]
    public async Task<IActionResult> Render(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var board = await _db.HrmDbvBoards.FirstOrDefaultAsync(b => b.Id == id, ct);
        if (board == null) return NotFound(new { message = "تخته یافت نشد." });
        var sw = Stopwatch.StartNew();
        var canvas = await BuildCanvasAsync(board, ct);
        sw.Stop();
        var log = new HrmDbvRenderLog
        {
            BoardId = board.Id, RenderedAt = HrDashboardVisualEngine.Now(),
            Cards = canvas.Totals.Cards, Series = canvas.Totals.Series, Points = canvas.Totals.Points,
            DurationMs = (int)sw.ElapsedMilliseconds, RenderedBy = "کاربر جاری",
            Note = $"رندر دستی تخته {board.Code}"
        };
        _db.HrmDbvRenderLogs.Add(log);
        await _db.SaveChangesAsync(ct);
        return Ok(new { renderLogId = log.Id, log.DurationMs, log.Cards, log.Series, log.Points, canvas });
    }

    [HttpGet("renders")]
    public async Task<IActionResult> GetRenders([FromQuery] int? boardId, CancellationToken ct)
    {
        var q = _db.HrmDbvRenderLogs.AsNoTracking();
        if (boardId is > 0) q = q.Where(r => r.BoardId == boardId);
        var rows = await q.OrderByDescending(r => r.Id).Take(100).ToListAsync(ct);
        var boards = await _db.HrmDbvBoards.AsNoTracking().Select(b => new { b.Id, b.Code, b.Title }).ToListAsync(ct);
        var list = rows.Select(r => new
        {
            r.Id, r.BoardId,
            boardCode = boards.FirstOrDefault(b => b.Id == r.BoardId)?.Code,
            boardTitle = boards.FirstOrDefault(b => b.Id == r.BoardId)?.Title,
            r.RenderedAt, r.Cards, r.Series, r.Points, r.DurationMs, r.RenderedBy, r.Note
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    [HttpDelete("renders/{id:int}")]
    public async Task<IActionResult> DeleteRender(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmDbvRenderLogs.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row == null) return NotFound(new { message = "لاگ رندر یافت نشد." });
        _db.HrmDbvRenderLogs.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "لاگ رندر حذف شد." });
    }

    // ================================================================== کمکی و نقشهٔ راه
    [HttpGet("lookups")]
    public async Task<IActionResult> Lookups(CancellationToken ct)
    {
        var themes = await _db.HrmDbvThemes.AsNoTracking().OrderBy(t => t.Code)
            .Select(t => new { t.Id, t.Code, t.Title, t.Mode, t.PrimaryColor, t.IsDefault }).ToListAsync(ct);
        var boards = await _db.HrmDbvBoards.AsNoTracking().OrderBy(b => b.Code)
            .Select(b => new { b.Id, b.Code, b.Title, b.Status }).ToListAsync(ct);
        var cards = await _db.HrmDbvCards.AsNoTracking().OrderBy(c => c.BoardId).ThenBy(c => c.OrderNo)
            .Select(c => new { c.Id, c.Title, c.BoardId, c.Kind }).ToListAsync(ct);
        var charts = await _db.HrmDbvCharts.AsNoTracking().OrderBy(c => c.Id)
            .Select(c => new { c.Id, c.Title, c.CardId, c.Kind }).ToListAsync(ct);
        var series = await _db.HrmDbvSeries.AsNoTracking().OrderBy(s => s.Id)
            .Select(s => new { s.Id, s.Label, s.ChartId, s.SourceKind }).ToListAsync(ct);
        var metrics = await _db.HrmAnlMetrics.AsNoTracking().Where(m => m.IsActive).OrderBy(m => m.Code)
            .Select(m => new { m.Id, m.Code, m.Title, m.Unit, m.Category, m.Direction }).ToListAsync(ct);
        var periods = await _db.HrmAnlSnapshots.AsNoTracking().Select(s => s.Period).Distinct()
            .OrderByDescending(p => p).ToListAsync(ct);

        return Ok(new
        {
            themes, boards, cards, charts, series, metrics, periods,
            audiences = Audiences, themeModes = ThemeModes, boardStatuses = BoardStatuses,
            cardKinds = CardKinds, chartKinds = ChartKinds, sourceKinds = SourceKinds,
            aggregates = Aggregates, filterFields = FilterFields, filterOperators = FilterOperators,
            annotationSeverities = Severities, publishStatuses = PublishStatuses,
            gauges = HrDashboardVisualEngine.Gauges,
            gridColumns = HrDashboardVisualEngine.GridColumns
        });
    }

    [HttpGet("roadmap")]
    public async Task<IActionResult> Roadmap(CancellationToken ct)
        => Ok(await HrRoadmapService.BuildAsync(_db, ct));
}
