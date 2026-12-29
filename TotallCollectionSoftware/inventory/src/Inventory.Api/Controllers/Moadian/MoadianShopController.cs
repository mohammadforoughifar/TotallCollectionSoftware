using Inventory.Api.Data;
using Inventory.Api.Services.Moadian;
using Inventory.Shared.Dtos.Moadian;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers.Moadian;

/// <summary>
/// پل فروشگاهی ← سامانه مؤدیان (فاز ۱: تنظیمات شرکت + وضعیت صف).
/// <para>هیچ endpointی در این کنترلر چیزی به مؤدیان نمی‌فرستد؛ فقط مدل و صف.</para>
/// </summary>
[ApiController]
[Route("api/moadian/shop")]
[MoadianPermission]
public class MoadianShopController(AppDbContext db) : ControllerBase
{
    // ---------- تنظیمات شرکت فعال ----------
    [HttpGet("settings")]
    public async Task<ActionResult<MoadianShopResult<MoadianShopSettingsDto>>> GetSettings()
    {
        var row = await MoadianShopSettingsStore.GetAsync(db, db.ActiveCompanyId);
        if (db.Entry(row).State == EntityState.Added) await db.SaveChangesAsync();
        return Ok(MoadianShopResult<MoadianShopSettingsDto>.Ok(ToDto(row)));
    }

    [HttpPut("settings")]
    public async Task<ActionResult<MoadianShopResult<MoadianShopSettingsDto>>> SaveSettings([FromBody] MoadianShopSettingsDto dto)
    {
        if (dto is null) return BadRequest(MoadianShopResult<MoadianShopSettingsDto>.Fail("بدنهٔ درخواست خالی است."));

        var mode = (dto.DefaultMode ?? "").Trim();
        if (mode is not ("PerInvoice" or "Aggregate"))
            return BadRequest(MoadianShopResult<MoadianShopSettingsDto>.Fail("حالت ارسال باید PerInvoice یا Aggregate باشد."));

        if (dto.InvoicePattern < 1)
            return BadRequest(MoadianShopResult<MoadianShopSettingsDto>.Fail("الگوی صورتحساب باید عددی بزرگ‌تر از صفر باشد."));

        if (dto.BatchCloseHour is < 0 or > 23)
            return BadRequest(MoadianShopResult<MoadianShopSettingsDto>.Fail("ساعت بستن بستهٔ تجمیعی باید بین ۰ و ۲۳ باشد."));

        var code = string.IsNullOrWhiteSpace(dto.GenericServiceCode) ? null : dto.GenericServiceCode.Trim();
        if (code is { Length: > 20 }) return BadRequest(MoadianShopResult<MoadianShopSettingsDto>.Fail("شناسهٔ عمومی خدمات حداکثر ۲۰ کاراکتر است."));

        var row = await MoadianShopSettingsStore.GetAsync(db, db.ActiveCompanyId);
        row.Enabled = dto.Enabled;
        row.CutoverDate = dto.CutoverDate?.Date;
        row.DefaultMode = mode;
        row.InvoicePattern = dto.InvoicePattern;
        row.AggregatePattern = dto.AggregatePattern;
        row.GenericServiceCode = code;
        row.BatchCloseHour = dto.BatchCloseHour;
        row.UpdatedAt = DateTime.Now;
        await db.SaveChangesAsync();

        return Ok(MoadianShopResult<MoadianShopSettingsDto>.Ok(ToDto(row), "تنظیمات ذخیره شد."));
    }

    // ---------- خلاصهٔ صف ----------
    [HttpGet("queue")]
    public async Task<ActionResult<MoadianShopResult<MoadianShopQueueSummaryDto>>> GetQueue()
    {
        var q = db.MoadianOutbox.AsNoTracking();
        var summary = new MoadianShopQueueSummaryDto
        {
            Total             = await q.CountAsync(),
            Pending           = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusPending),
            AwaitingAggregate = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusAwaitingAggregate),
            Sending           = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusSending),
            Sent              = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusSent),
            NeedsFix          = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusNeedsFix),
            Failed            = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusFailed),
            Cancelled         = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusCancelled),
            Disabled          = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusDisabled),
            SkippedBeforeCutover = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusSkippedBeforeCutover),
            // فاز ۱ ارسال‌کننده ندارد؛ فاز ۳ این را true می‌کند.
            SenderActive = false
        };
        return Ok(MoadianShopResult<MoadianShopQueueSummaryDto>.Ok(summary));
    }

    private static MoadianShopSettingsDto ToDto(MoadianSettings s) => new()
    {
        Id = s.Id,
        CompanyId = s.CompanyId,
        Enabled = s.Enabled,
        CutoverDate = s.CutoverDate,
        DefaultMode = s.DefaultMode,
        InvoicePattern = s.InvoicePattern,
        AggregatePattern = s.AggregatePattern,
        GenericServiceCode = s.GenericServiceCode,
        BatchCloseHour = s.BatchCloseHour
    };
}
