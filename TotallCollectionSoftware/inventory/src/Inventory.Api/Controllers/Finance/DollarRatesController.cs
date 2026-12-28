using Inventory.Api.Controllers;
using Inventory.Api.Data;
using Inventory.Api.Services.Finance;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers.Finance;

/// <summary>
/// نرخ دلار — نمایش نرخ روز، ثبت دستی، دریافت از API و تنظیمات.
/// <para>
/// مجوزها از ماژول <c>Dollar</c> می‌آیند (در «تنظیمات ← نقش‌ها و دسترسی‌ها» قابل تخصیص‌اند):
/// <c>Dollar.Read</c> برای مشاهده و <c>Dollar.Update</c> برای ثبت/به‌روزرسانی/تنظیمات.
/// خواندنِ «نرخ جاری» برای همهٔ کاربران وارد‌شده آزاد است، چون فرم فاکتور بدون آن
/// نمی‌تواند قیمت دلاری را به ریال تبدیل کند.
/// </para>
/// </summary>
[Route("api/dollar")]
public class DollarRatesController : RbacControllerBase
{
    private const string Module = "Dollar";
    private readonly IDollarRateService _rates;
    private readonly ILogger<DollarRatesController> _logger;

    public DollarRatesController(AppDbContext db, IDollarRateService rates, ILogger<DollarRatesController> logger) : base(db)
    {
        _rates = rates;
        _logger = logger;
    }

    private async Task<string?> MyDisplayNameAsync()
    {
        var name = await Db.Users.AsNoTracking()
            .Where(u => u.Id == MyUserId)
            .Select(u => new { u.FirstName, u.LastName })
            .FirstOrDefaultAsync();
        var full = name == null ? null : $"{name.FirstName} {name.LastName}".Trim();
        return string.IsNullOrWhiteSpace(full) ? MyUsername : full;
    }

    /// <summary>نرخ جاری برای همهٔ کاربران وارد‌شده (مبنای تبدیل در فاکتور).</summary>
    [HttpGet("current")]
    public async Task<IActionResult> Current(CancellationToken ct)
        => Ok(await _rates.GetCurrentAsync(ct));

    /// <summary>
    /// نرخ مؤثر در تاریخ سند — برای پیشنهاد نرخ در فاکتور جدید.
    /// مثل <c>current</c> برای همهٔ کاربران وارد‌شده باز است، چون فرم فاکتور بدون آن
    /// نمی‌تواند قیمت دلاری را با نرخ همان تاریخ تبدیل کند.
    /// </summary>
    [HttpGet("rate-at")]
    public async Task<IActionResult> RateAt([FromQuery] DateTime? date, CancellationToken ct)
        => Ok(await _rates.GetRateAtAsync((date ?? DateTime.Today).Date, ct));

    /// <summary>
    /// نوسان نرخ دلار بین دو تاریخ — برای «قیمت پیشنهادی دلار» و نمودار جزئیات در فاکتور.
    /// مثل <c>current</c> برای همهٔ کاربران وارد‌شده باز است.
    /// </summary>
    [HttpGet("range")]
    public async Task<IActionResult> Range([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct)
        => Ok(await _rates.GetRangeAsync(from ?? DateTime.Today.AddMonths(-1), to ?? DateTime.Today, ct));

    /// <summary>
    /// تاریخ مبنای نوسان دلار برای یک کالا: تاریخ آخرین فاکتور خریدِ همان کالا (که قیمت
    /// فعلی از آن می‌آید)؛ اگر خریدی نبود اولین گردش انبار؛ و در نهایت تاریخ ایجاد کالا.
    /// برخلاف <c>CreatedAt</c> که روز ساخت ردیف کالاست، این تاریخ از خود اسناد می‌آید.
    /// باز است (بدون مجوز ماژول دلار) چون فرم فاکتور فروش به آن نیاز دارد.
    /// </summary>
    [HttpGet("base-date")]
    public async Task<IActionResult> BaseDate([FromQuery] int productId, CancellationToken ct = default)
    {
        if (productId <= 0) return BadRequest(new { message = "شناسهٔ کالا نامعتبر است." });
        var product = await Db.Products.AsNoTracking()
            .Where(p => p.Id == productId)
            .Select(p => new { p.CreatedAt })
            .FirstOrDefaultAsync(ct);
        if (product is null) return NotFound(new { message = "کالا یافت نشد." });

        var lastPurchase = await Db.Transactions.AsNoTracking()
            .Where(t => t.Type == TransactionType.Purchase && t.Lines.Any(l => l.ProductId == productId))
            .OrderByDescending(t => t.Date).ThenByDescending(t => t.Id)
            .Select(t => (DateTime?)t.Date)
            .FirstOrDefaultAsync(ct);

        var firstMovement = await Db.Transactions.AsNoTracking()
            .Where(t => t.Lines.Any(l => l.ProductId == productId && !l.NonStockReturn))
            .OrderBy(t => t.Date).ThenBy(t => t.Id)
            .Select(t => (DateTime?)t.Date)
            .FirstOrDefaultAsync(ct);

        var source = lastPurchase != null ? "last-purchase"
                   : firstMovement != null ? "first-movement" : "created";
        var baseDate = lastPurchase ?? firstMovement ?? product.CreatedAt;

        return Ok(new ProductPriceBaseDto
        {
            ProductId = productId,
            BaseDate = baseDate,
            Source = source,
            LastPurchaseDate = lastPurchase,
            FirstMovementDate = firstMovement,
            CreatedAt = product.CreatedAt
        });
    }

    /// <summary>تاریخچهٔ نرخ‌ها.</summary>
    [HttpGet("history")]
    public async Task<IActionResult> History([FromQuery] int take = 30, CancellationToken ct = default)
    {
        if (await ForbiddenUnlessAsync(Module, "Read") is { } forbid) return forbid;
        return Ok(await _rates.GetHistoryAsync(take, ct));
    }

    /// <summary>ثبت نرخ دستی (نرخ بازار آزاد).</summary>
    [HttpPost("manual")]
    public async Task<IActionResult> SetManual([FromBody] SetDollarRateDto dto, CancellationToken ct)
    {
        if (await ForbiddenUnlessAsync(Module, "Update") is { } forbid) return forbid;
        try
        {
            var saved = await _rates.SetManualAsync(dto, MyUserId, await MyDisplayNameAsync(), ct);
            return Ok(saved);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ثبت دستی نرخ دلار ناموفق بود.");
            return BadRequest(new { message = ex.GetBaseException().Message });
        }
    }

    /// <summary>دریافت نرخ از API و ثبت آن در تاریخچه.</summary>
    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        if (await ForbiddenUnlessAsync(Module, "Update") is { } forbid) return forbid;
        try
        {
            var saved = await _rates.RefreshFromApiAsync(MyUserId, await MyDisplayNameAsync(), ct);
            return Ok(saved);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "دریافت نرخ دلار از API ناموفق بود.");
            return BadRequest(new { message = ex.GetBaseException().Message });
        }
    }

    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        if (await ForbiddenUnlessAsync(Module, "Read") is { } forbid) return forbid;
        return Ok(await _rates.GetSettingsAsync(ct));
    }

    [HttpPut("settings")]
    public async Task<IActionResult> SaveSettings([FromBody] DollarSettingsDto dto, CancellationToken ct)
    {
        if (await ForbiddenUnlessAsync(Module, "Update") is { } forbid) return forbid;
        return Ok(await _rates.SaveSettingsAsync(dto, ct));
    }
}
