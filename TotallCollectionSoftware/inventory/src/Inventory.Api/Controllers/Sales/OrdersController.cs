using Microsoft.EntityFrameworkCore;
using Inventory.Api.Services;
using Inventory.Api.Services.Core;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Mvc;
using Inventory.Api.Helpers;

namespace Inventory.Api.Controllers;

/// <summary>اسناد خرید و فروش.</summary>
[Route("api/orders")]
[Inventory.Api.Infrastructure.ModulePermission("Orders")]
public class OrdersController : ApiControllerBase
{
    private readonly IInventoryService _service;
    private readonly IEffectivePermissions _permissions;
    private string? CurrentActor => User.Identity?.Name ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

    public OrdersController(IInventoryService service, IEffectivePermissions permissions)
    {
        _service = service;
        _permissions = permissions;
    }

    // Profit and its underlying cost must not be exposed by the order API merely
    // because the caller can read or manage sales. Always use current DB permissions.
    private async Task<bool> CanSeeProfitAsync() => User.Identity?.IsAuthenticated == true &&
        (await _permissions.IsLegacyAdminAsync(User) || (await _permissions.GetAsync(User)).Contains("Orders.ViewProfit"));

    private async Task<bool> CanManagePricingAsync() => User.Identity?.IsAuthenticated == true &&
        (await _permissions.IsLegacyAdminAsync(User) || (await _permissions.GetAsync(User)).Contains("Shop.Pricing.Manage"));

    // ویرایش فاکتوری که گردش نقدی دارد (تغییر طرف‌حساب/تاریخ/نوع افتتاح) به مجوز
    // صریح «Orders.EditCashHistory» یا نقش مدیر نیاز دارد؛ سایر کاربران همچنان مسدود می‌مانند.
    private async Task<bool> CanOverrideCashHistoryAsync() => User.Identity?.IsAuthenticated == true &&
        (await _permissions.IsLegacyAdminAsync(User) || (await _permissions.GetAsync(User)).Contains("Orders.EditCashHistory"));

    [HttpGet("pricing-access")]
    public async Task<ActionResult<bool>> PricingAccess() => Ok(await CanManagePricingAsync());

    /// <summary>روش عمومی بهایابی برای نمایش خواندنی در فرم فروش؛ بدون افشای تنظیمات دیگر.</summary>
    [HttpGet("costing-method")]
    public async Task<ActionResult<ShopCostingMethodDto>> CostingMethod()
    {
        var settings = await _service.GetSettingsAsync();
        return Ok(new ShopCostingMethodDto { Method = settings.CostingMethod });
    }

    [HttpGet("dated-sale-price")]
    public async Task<ActionResult<DatedSalePriceDto>> DatedSalePrice([FromQuery] int productId, [FromQuery] DateTime date,
        [FromServices] ShopPricingService pricing) => Ok(await pricing.GetPriceAsync(productId, date));

    private async Task<string?> PricingPermissionErrorAsync(OrderCommand cmd, Order? existing = null)
    {
        // مجوز «مدیریت قیمت‌گذاری» فقط جایی لازم است که واقعاً قیمت فروش تعیین/جابه‌جا شود:
        //   ۱) در خود سند «قیمت فروش جدید» ثبت شود،
        //   ۲) سند تازه با تاریخ گذشته ثبت شود،
        //   ۳) تاریخ سندِ موجود جابه‌جا شود (اثر عقب‌گرد در کاردکس و بهای تمام‌شده)،
        //   ۴) یا سندِ فروشِ تاریخ‌گذشته ویرایش شود (مبلغ/اقلام فروش گذشته تغییر می‌کند).
        // ⚠️ ریشهٔ «ویرایش سند خرید کار نمی‌کند»: قبلاً همین‌جا هر ویرایشِ سند خریدِ تاریخ‌گذشته
        // (یعنی تقریباً هر خرید واقعی) مجوز قیمت‌گذاری می‌خواست و کاربرِ فروشگاه ۴۰۳ می‌گرفت.
        // اصلاح مقدار/فی یا تاریخ سررسید یک سند خرید، تعیین قیمت فروش نیست و نباید قفل شود.
        var dateMoved = cmd.Date != default && existing is not null && cmd.Date.Date != existing.Date.Date;
        var saleDocEdited = existing is not null &&
            (existing.Type is TransactionType.Sale or TransactionType.SaleReturn) &&
            existing.Date.Date < DateTime.Today;
        var needsPricing = cmd.Lines.Any(l => l.NewSalePrice.HasValue) ||
            (existing is null && cmd.Date != default && cmd.Date.Date < DateTime.Today) ||
            dateMoved || saleDocEdited;
        return needsPricing && !await CanManagePricingAsync()
            ? "این تغییر به مجوز «مدیریت قیمت‌گذاری» نیاز دارد: تعیین قیمت فروش، ثبت سند با تاریخ گذشته، جابه‌جایی تاریخ سند یا ویرایش سند فروشِ گذشته."
            : null;
    }


    private static Order RemoveSaleProfit(Order order)
    {
        if (order.Type is not (TransactionType.Sale or TransactionType.SaleReturn)) return order;
        order.TotalProfit = null;
        order.NetProfit = null;
        order.CommissionAmount = null;
        order.CommissionOverrideAmount = null;
        order.CommissionIsManual = false;
        order.CommissionClamped = false;
        order.ReferrerGoodsCommissionPercent = null;
        order.ReferrerServiceCommissionPercent = null;
        order.CommissionRatesAreHistorical = false;
        order.UsesLegacyCommissionPolicy = false;
        order.HasEstimatedSaleCost = false;
        foreach (var line in order.Lines)
        {
            line.UnitCost = null;
            line.Profit = null;
            line.Commission = null;
        }
        return order;
    }

    private async Task<bool> MayReturnSaleProfitAsync(TransactionType type) =>
        type is not (TransactionType.Sale or TransactionType.SaleReturn) || await CanSeeProfitAsync();

    private async Task<Order> ProtectSaleProfitAsync(Order order) =>
        await MayReturnSaleProfitAsync(order.Type) ? order : RemoveSaleProfit(order);

    /// <summary>فهرست اسناد با فیلتر نوع/تاریخ/طرف حساب/انبار.</summary>
    [HttpGet]
    public async Task<ActionResult<PagedResult<Order>>> GetAll(
        [FromQuery] TransactionType type, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int? partyId, [FromQuery] int? warehouseId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] int? skip = null, [FromQuery] int? take = null,
        [FromQuery] bool? hasChequeIncome = null, [FromQuery] bool openingOnly = false)
    {
        if (from.HasValue && to.HasValue && from.Value.Date > to.Value.Date)
            return BadRequest(new { message = "تاریخ شروع نمی‌تواند بعد از تاریخ پایان باشد." });

        var canViewProfit = await CanSeeProfitAsync();
        if (hasChequeIncome.HasValue && !canViewProfit)
            return StatusCode(403, new { message = "فیلتر درآمد چک به مجوز مستقل مشاهده سود نیاز دارد." });
        var result = await _service.GetOrdersAsync(type, from, to, partyId, warehouseId,
            Paging.ToPage(skip, take, page), Paging.ToPageSize(take, pageSize), hasChequeIncome, openingOnly);
        if (result.Items.Any(o => o.Type is TransactionType.Sale or TransactionType.SaleReturn) && !canViewProfit)
            foreach (var order in result.Items) RemoveSaleProfit(order);
        return Ok(result);
    }

    /// <summary>
    /// جستجوی کالا برای انتخاب در فرایند برگشت از خرید/فروش، بدون اطلاعات هزینه.
    /// با ارسال partyId، فقط کالاهای دارای ماندهٔ قابل برگشت از همان طرف‌حساب برگردانده می‌شوند.
    /// </summary>
    [HttpGet("purchase-return-products")]
    public async Task<ActionResult<PagedResult<PurchaseReturnProductDto>>> PurchaseReturnProducts(
        [FromQuery] string? search, [FromQuery] bool isSale = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] int? partyId = null)
        => Ok(await _service.SearchPurchaseReturnProductsAsync(search, page, pageSize, isSale, partyId));

    /// <summary>فهرست ردیف‌های خرید نامزد برگشت؛ ثبت فقط از مسیر عادی برگشت انجام می‌شود.</summary>
    [HttpGet("purchase-return-lines")]
    public async Task<ActionResult<PagedResult<PurchaseReturnLineCandidateDto>>> PurchaseReturnLines(
        [FromQuery] PurchaseReturnLineQuery query)
    {
        if (query.From.HasValue && query.To.HasValue && query.From.Value.Date > query.To.Value.Date)
            return BadRequest(new { message = "تاریخ شروع نمی‌تواند بعد از تاریخ پایان باشد." });

        return Ok(await _service.SearchPurchaseReturnLinesAsync(query));
    }

    /// <summary>مجوز مؤثر فعلی برای نمایش سود، مستقل از claim قدیمی داخل توکن.</summary>
    [HttpGet("profit-access")]
    public async Task<ActionResult<bool>> ProfitAccess() => Ok(await CanSeeProfitAsync());

    /// <summary>
    /// موجودی تعدادی انبار برای انتخاب کالا در فاکتور، بدون افشای بهای تمام‌شده.
    /// <para>
    /// مبنای موجودی همیشه «تاریخ سند» است (asOf): خرید فردا نمی‌تواند موجودی فاکتور
    /// دیروز را افزایش دهد. asOf به‌صورت رشته خوانده و مستقل از فرهنگ سیستم تجزیه
    /// می‌شود تا روی سروری با تنظیمات فارسی، تاریخ میلادی به سال شمسی تفسیر نشود و
    /// فیلتر تاریخ بی‌اثر نگردد. نبودِ asOf یعنی «امروز»، نه تجمیع بی‌تاریخ.
    /// </para>
    /// </summary>
    [HttpGet("warehouse-stock")]
    public async Task<ActionResult<PagedResult<InvoiceStockItem>>> WarehouseStock(
        [FromQuery] int warehouseId, [FromQuery] int page = 1, [FromQuery] int pageSize = 10000,
        [FromQuery] string? asOf = null, [FromQuery] int? editingSaleId = null)
    {
        if (warehouseId <= 0) return BadRequest(new { message = "انبار معتبر انتخاب کنید." });
        var parsedAsOf = DateQuery.Parse(asOf);
        if ((!string.IsNullOrWhiteSpace(asOf) && parsedAsOf is null) || parsedAsOf == DateTime.MaxValue.Date)
            return BadRequest(new { message = "تاریخ مبنای موجودی معتبر نیست." });
        var asOfDate = parsedAsOf ?? DateTime.Today;

        return Ok(await _service.GetInvoiceStockPageAsync(asOfDate, warehouseId,
            Math.Max(1, page), Math.Clamp(pageSize, 1, 10000), editingSaleId));
    }

    /// <summary>داده‌های محدود مورد نیاز ثبت فاکتور؛ مشاهده سود فروش همچنان مجوز مستقل دارد.</summary>
    [HttpGet("invoice-products")]
    public async Task<ActionResult<PagedResult<Product>>> InvoiceProducts([FromQuery] TransactionType type, [FromQuery] int page = 1, [FromQuery] int pageSize = 10000)
    {
        if (type is not (TransactionType.Sale or TransactionType.Purchase)) return BadRequest();
        var result = await _service.GetProductsAsync(null, false, Math.Max(1, page), Math.Clamp(pageSize, 1, 10000));
        var showCost = type == TransactionType.Purchase || await CanSeeProfitAsync();
        return Ok(new PagedResult<Product>
        {
            Items = result.Items.Select(p => new Product
            {
                Id = p.Id, Code = p.Code, Name = p.Name, Unit = p.Unit, IsActive = p.IsActive,
                AllowsFractionalQuantity = p.AllowsFractionalQuantity, IsService = p.IsService, WarehouseId = p.WarehouseId, SalePrice = p.SalePrice,
                InvoiceVatValue = p.InvoiceVatValue, PurchasePrice = showCost ? p.PurchasePrice : 0,
                AvgCost = showCost ? p.AvgCost : 0,
                // قیمت دلاری کالا باید به فرم فاکتور برسد، وگرنه ستون «قیمت دلاری»
                // در Products پر است ولی تبدیل خودکار در فاکتور هرگز فعال نمی‌شود.
                PriceUsd = p.PriceUsd
            }).ToList(),
            TotalCount = result.TotalCount, Page = result.Page, PageSize = result.PageSize
        });
    }

    [HttpGet("invoice-warehouses")]
    public async Task<ActionResult<List<LookupItem>>> InvoiceWarehouses([FromQuery] TransactionType type, [FromQuery] bool activeOnly = false)
    {
        if (type is not (TransactionType.Sale or TransactionType.Purchase)) return BadRequest();
        var warehouses = await _service.GetWarehousesAsync();
        return Ok(warehouses.Where(w => !activeOnly || w.IsActive).Select(w => new LookupItem { Id = w.Id, Name = w.Name }).ToList());
    }

    [HttpGet("invoice-parties")]
    public async Task<ActionResult<List<Party>>> InvoiceParties([FromQuery] TransactionType type)
    {
        if (type is not (TransactionType.Sale or TransactionType.Purchase)) return BadRequest();
        return Ok(await _service.GetInvoicePartiesAsync(type == TransactionType.Sale ? PartyType.Customer : PartyType.Supplier));
    }

    /// <summary>پیشنهاد قیمت بر اساس آخرین معامله کالا.</summary>
    [HttpGet("suggest-price")]
    public async Task<ActionResult<decimal>> SuggestPrice([FromQuery] int productId, [FromQuery] TransactionType type)
        => Ok(await _service.SuggestPriceAsync(productId, type));

    /// <summary>Basis used by the minimum-profit guard, protected like purchase cost.</summary>
    [HttpGet("minimum-profit-basis")]
    public async Task<ActionResult<ShopMinimumProfitBasisDto>> MinimumProfitBasis([FromQuery] int productId,
        [FromQuery] DateTime date, [FromQuery] int? saleId, [FromServices] ShopPricingService pricing)
    {
        if (!await CanSeeProfitAsync()) return StatusCode(403, new { message = "مشاهده مبنای خرید به مجوز مستقل مشاهده سود نیاز دارد." });
        return Ok(await pricing.GetMinimumProfitBasisAsync(productId, date, saleId));
    }

    /// <summary>
    /// تاریخچهٔ حرکات کالا تا تاریخ سند + روش قیمت‌گذاری مؤثر، برای پیش‌نمایش بهای تمام‌شده.
    /// اطلاعات هزینه‌ای است، پس همان مجوز «مشاهده سود» را می‌خواهد.
    /// </summary>
    [HttpGet("sale-cost-history")]
    public async Task<ActionResult<SaleCostHistoryDto>> SaleCostHistory([FromQuery] int productId,
        [FromQuery] int warehouseId, [FromQuery] string? date = null)
    {
        if (!await CanSeeProfitAsync())
            return StatusCode(403, new { message = "پیش‌نمایش بهای تمام‌شده به مجوز «مشاهده سود» نیاز دارد." });
        var parsed = DateQuery.Parse(date);
        if (productId <= 0 || warehouseId <= 0 || parsed is null || parsed == DateTime.MaxValue.Date)
            return BadRequest(new { message = "کالا، انبار یا تاریخ سند معتبر نیست." });
        return Ok(await _service.GetSaleCostHistoryAsync(productId, warehouseId, parsed.Value));
    }

    /// <summary>آخرین فاکتور خریدی که شامل این کالاست.</summary>
    [HttpGet("last-purchase")]
    public async Task<ActionResult<Order>> LastPurchase([FromQuery] int productId)
    {
        if (!await CanSeeProfitAsync()) return StatusCode(403, new { message = "مشاهده قیمت خرید به مجوز مستقل مشاهده سود نیاز دارد." });
        var order = await _service.GetLastPurchaseAsync(productId);
        return order is null
            ? NotFound(new { message = "برای این کالا سند خریدی ثبت نشده است." })
            : Ok(order);
    }

    /// <summary>
    /// تاریخچهٔ کامل قیمت خرید یک کالا از نخستین خرید تا امروز؛ چون بهای خرید را افشا
    /// می‌کند همانند «آخرین خرید» به مجوز مستقل مشاهده سود نیاز دارد.
    /// </summary>
    [HttpGet("purchase-price-history")]
    public async Task<ActionResult<ProductPurchasePriceHistoryDto>> PurchasePriceHistory(
        [FromQuery] int productId, [FromQuery] int take = 200)
    {
        if (!await CanSeeProfitAsync())
            return StatusCode(403, new { message = "مشاهده تاریخچهٔ قیمت خرید به مجوز مستقل مشاهده سود نیاز دارد." });
        if (productId <= 0) return BadRequest(new { message = "کالای انتخاب‌شده معتبر نیست." });
        return Ok(await _service.GetPurchasePriceHistoryAsync(productId, take));
    }

    /// <summary>دریافت یک سند.</summary>
    [HttpGet("{id:int}")]
    public async Task<ActionResult<Order>> GetById(int id)
    {
        var order = await _service.GetOrderAsync(id);
        return order is null ? NotFound(new { message = "سند یافت نشد." }) : Ok(await ProtectSaleProfitAsync(order));
    }

    /// <summary>ثبت سند خرید/فروش جدید.</summary>
    [HttpPost]
    public async Task<ActionResult<Order>> Create([FromBody] OrderCommand cmd)
    {
        var permissionError = await PricingPermissionErrorAsync(cmd);
        if (permissionError is not null) return StatusCode(403, new { message = permissionError });
        var error = TrackingError(cmd, cmd.Type, null);
        if (error is not null) return BadRequest(new { message = error });
        // Check before the mutation: a permission-query failure after commit must
        // never look like a failed save and encourage a duplicate invoice retry.
        var revealProfit = await MayReturnSaleProfitAsync(cmd.Type);
        // Sale costs are calculated by the server. The internal repair workflow
        // may provide its own costs directly to the service, but an HTTP client
        // must never be able to forge a sale-profit or commission snapshot.
        if (cmd.Type == TransactionType.Sale)
            foreach (var line in cmd.Lines) line.UnitCostSnapshot = null;
        var saved = await _service.CreateOrderAsync(cmd, CurrentActor);
        return Ok(revealProfit ? saved : RemoveSaleProfit(saved));
    }

    private static readonly System.Text.Json.JsonSerializerOptions ProformaJson = new(System.Text.Json.JsonSerializerDefaults.Web);

    private static SalesProformaCommand ReadProforma(Inventory.Api.Data.SalesProforma row) =>
        System.Text.Json.JsonSerializer.Deserialize<SalesProformaCommand>(row.DocumentJson, ProformaJson)
        ?? throw new InvalidOperationException("اطلاعات پیش‌فاکتور معتبر نیست.");

    private static SalesProformaDto ProformaDto(Inventory.Api.Data.SalesProforma row) => new()
    {
        Id = Guid.ParseExact(row.Id, "N"), CompanyId = row.CompanyId, Number = row.Number,
        Document = ReadProforma(row), SaleOrderId = row.SaleOrderId
    };

    [HttpGet("proformas/settings")]
    public async Task<ActionResult<int>> ProformaSettings([FromServices] Inventory.Api.Data.AppDbContext db)
        => Ok((await db.AppSettings.AsNoTracking().Select(s => (int?)s.ProformaValidityDays).FirstOrDefaultAsync()) ?? 7);

    [HttpGet("proformas")]
    public async Task<ActionResult<List<SalesProformaDto>>> ListProformas([FromServices] Inventory.Api.Data.AppDbContext db)
    {
        if (db.ActiveCompanyId is not > 0) return Forbid();
        var rows = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            db.SalesProformas.Where(q => q.CompanyId == db.ActiveCompanyId).OrderByDescending(q => q.CreatedAt));
        var results = rows.Select(ProformaDto).Where(x => !x.Document.IsDeleted).ToList();
        // A voided or removed invoice no longer locks its quotation. Keep the historical
        // id in storage until a subsequent conversion replaces it.
        var saleIds = results.Where(x => x.SaleOrderId is > 0).Select(x => x.SaleOrderId!.Value).ToArray();
        var existingSales = await db.Transactions.AsNoTracking().Where(t => saleIds.Contains(t.Id) && t.CompanyId == db.ActiveCompanyId).Select(t => t.Id).ToListAsync();
        var cancelledSales = await db.SaleChequeCancellations.AsNoTracking().Where(c => saleIds.Contains(c.SaleTransactionId)).Select(c => c.SaleTransactionId).ToListAsync();
        foreach (var result in results)
            if (result.SaleOrderId is > 0 && (!existingSales.Contains(result.SaleOrderId.Value) || cancelledSales.Contains(result.SaleOrderId.Value))) result.SaleOrderId = null;
        var partyIds = results.Select(x => x.Document.PartyId).Distinct().ToArray();
        var warehouseIds = results.Select(x => x.Document.WarehouseId).Distinct().ToArray();
        var parties = await db.Parties.AsNoTracking().Where(p => partyIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var warehouses = await db.Warehouses.Where(w => warehouseIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Name);
        var referrerIds = results.Where(x => x.Document.ReferrerId.HasValue).Select(x => x.Document.ReferrerId!.Value).Distinct().ToArray();
        var referrers = await db.Referrers.AsNoTracking().Where(r => referrerIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name);
        foreach (var result in results)
        {
            if (result.Document.ReferrerId is > 0)
                result.ReferrerName = referrers.GetValueOrDefault(result.Document.ReferrerId.Value);
            if (parties.TryGetValue(result.Document.PartyId, out var party))
            {
                result.PartyName = party.Name;
                result.PartyPhone = string.IsNullOrWhiteSpace(party.Mobile) ? party.Phone : party.Mobile;
                result.PartyAddress = party.Address; result.PartyTaxId = party.TaxId;
            }
            else result.PartyName = "نامشخص";
            result.WarehouseName = warehouses.GetValueOrDefault(result.Document.WarehouseId, "نامشخص");
        }
        return Ok(results);
    }

    [HttpPost("proformas")]
    public async Task<ActionResult<SalesProformaDto>> CreateProforma([FromBody] SalesProformaCommand cmd,
        [FromServices] Inventory.Api.Data.AppDbContext db)
    {
        if (db.ActiveCompanyId is not > 0) return Forbid();
        // Ignore client-supplied lifecycle/audit values on creation.
        cmd.IsCancelled = false; cmd.IsDeleted = false; cmd.Revision = 0;
        cmd.LastEditedAtUtc = null; cmd.LastEditedBy = null;
        _ = SalesProformaConversion.CreateSale(cmd, new OrderCommand()); // validate without any inventory or ledger action
        if (cmd.Description?.Length > 500) return BadRequest(new { message = "توضیحات بیش از حد طولانی است." });
        var warehouse = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
            db.Warehouses.Where(w => w.Id == cmd.WarehouseId && w.IsActive));
        var party = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
            db.Parties.Where(p => p.Id == cmd.PartyId && p.IsActive && p.Type == PartyType.Customer));
        if (warehouse is null || party is null) return BadRequest(new { message = "مشتری یا انبار فعال یافت نشد." });
        if (cmd.ReferrerId is > 0 && !await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(db.Referrers.Where(r => r.Id == cmd.ReferrerId)))
            return BadRequest(new { message = "معرف یافت نشد." });
        var ids = cmd.Lines.Select(l => l.ProductId).Distinct().ToArray();
        var products = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToDictionaryAsync(
            db.Products.Where(p => ids.Contains(p.Id) && p.IsActive), p => p.Id);
        if (products.Count != ids.Length || products.Values.Any(p => !p.IsService && p.WarehouseId is > 0 && p.WarehouseId != cmd.WarehouseId))
            return BadRequest(new { message = "کالا برای انبار یا شرکت فعال معتبر نیست." });
        foreach (var line in cmd.Lines)
        {
            var product = products[line.ProductId];
            line.ProductName = product.Name; line.Unit = product.Unit; line.IsService = product.IsService;
        }
        var id = Guid.NewGuid();
        var row = new Inventory.Api.Data.SalesProforma
        {
            Id = id.ToString("N"), CompanyId = db.ActiveCompanyId.Value,
            Number = "PF-" + id.ToString("N").ToUpperInvariant(), CreatedAt = DateTime.UtcNow,
            DocumentJson = System.Text.Json.JsonSerializer.Serialize(cmd, ProformaJson)
        };
        db.SalesProformas.Add(row);
        await db.SaveChangesAsync();
        var result = ProformaDto(row);
        result.PartyName = party.Name; result.PartyPhone = string.IsNullOrWhiteSpace(party.Mobile) ? party.Phone : party.Mobile;
        result.PartyAddress = party.Address; result.PartyTaxId = party.TaxId; result.WarehouseName = warehouse.Name;
        return Ok(result);
    }

    private static async Task<bool> ProformaHasActiveSale(Inventory.Api.Data.AppDbContext db, Inventory.Api.Data.SalesProforma row)
    {
        if (row.SaleOrderId is not > 0) return false;
        var id = row.SaleOrderId.Value;
        return await db.Transactions.AnyAsync(t => t.Id == id && t.CompanyId == db.ActiveCompanyId)
            && !await db.SaleChequeCancellations.AnyAsync(c => c.SaleTransactionId == id);
    }

    [HttpPut("proformas/{id:guid}")]
    public async Task<ActionResult<SalesProformaDto>> UpdateProforma(Guid id, [FromBody] SalesProformaCommand cmd,
        [FromServices] Inventory.Api.Data.AppDbContext db)
    {
        if (db.ActiveCompanyId is not > 0) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var key = id.ToString("N");
        var row = await db.SalesProformas.FirstOrDefaultAsync(q => q.Id == key && q.CompanyId == db.ActiveCompanyId);
        if (row is null) return NotFound();
        var old = ReadProforma(row);
        if (old.IsDeleted) return NotFound();
        if (old.IsCancelled || await ProformaHasActiveSale(db, row)) return Conflict(new { message = "این پیش‌فاکتور قفل است." });
        if (old.Revision != cmd.Revision) return Conflict(new { message = "پیش‌فاکتور تغییر کرده است؛ فهرست را تازه کنید." });
        if (old.ValidUntil is { } expiry && expiry.Date < DateTime.Today && cmd.ValidUntil is { } next && next.Date < DateTime.Today)
            return BadRequest(new { message = "برای ویرایش پیش‌فاکتور منقضی، تاریخ اعتبار را تمدید یا خالی کنید." });
        try { _ = SalesProformaConversion.CreateSale(cmd, new OrderCommand()); }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        if (cmd.Description?.Length > 500) return BadRequest(new { message = "توضیحات بیش از حد طولانی است." });
        if (!await db.Warehouses.AnyAsync(w => w.Id == cmd.WarehouseId && w.IsActive) ||
            !await db.Parties.AnyAsync(p => p.Id == cmd.PartyId && p.IsActive && p.Type == PartyType.Customer))
            return BadRequest(new { message = "مشتری یا انبار فعال یافت نشد." });
        if (cmd.ReferrerId is > 0 && !await db.Referrers.AnyAsync(r => r.Id == cmd.ReferrerId))
            return BadRequest(new { message = "معرف یافت نشد." });
        var ids = cmd.Lines.Select(l => l.ProductId).Distinct().ToArray();
        var products = await db.Products.Where(p => ids.Contains(p.Id) && p.IsActive).ToDictionaryAsync(p => p.Id);
        if (products.Count != ids.Length || products.Values.Any(p => !p.IsService && p.WarehouseId is > 0 && p.WarehouseId != cmd.WarehouseId))
            return BadRequest(new { message = "کالا برای انبار یا شرکت فعال معتبر نیست." });
        foreach (var line in cmd.Lines)
        {
            var product = products[line.ProductId];
            line.ProductName = product.Name; line.Unit = product.Unit; line.IsService = product.IsService;
        }
        cmd.IsCancelled = false; cmd.IsDeleted = false; cmd.Revision = checked(old.Revision + 1);
        cmd.LastEditedAtUtc = DateTime.UtcNow; cmd.LastEditedBy = CurrentActor;
        row.SaleOrderId = null;
        row.DocumentJson = System.Text.Json.JsonSerializer.Serialize(cmd, ProformaJson);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return Ok(ProformaDto(row));
    }

    [HttpPost("proformas/{id:guid}/cancel")]
    public async Task<IActionResult> CancelProforma(Guid id, [FromQuery] int revision, [FromServices] Inventory.Api.Data.AppDbContext db)
    {
        if (db.ActiveCompanyId is not > 0) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var key = id.ToString("N");
        var row = await db.SalesProformas.FirstOrDefaultAsync(q => q.Id == key && q.CompanyId == db.ActiveCompanyId);
        if (row is null) return NotFound();
        var doc = ReadProforma(row);
        if (doc.IsDeleted) return NotFound();
        if (doc.Revision != revision) return Conflict(new { message = "پیش‌فاکتور تغییر کرده است؛ فهرست را تازه کنید." });
        if (doc.IsCancelled || await ProformaHasActiveSale(db, row)) return Conflict(new { message = "این پیش‌فاکتور قفل است." });
        doc.IsCancelled = true; doc.Revision = checked(doc.Revision + 1);
        row.SaleOrderId = null;
        row.DocumentJson = System.Text.Json.JsonSerializer.Serialize(doc, ProformaJson);
        await db.SaveChangesAsync(); await transaction.CommitAsync();
        return Ok(new { ok = true });
    }

    [HttpDelete("proformas/{id:guid}")]
    public async Task<IActionResult> DeleteProforma(Guid id, [FromQuery] int revision, [FromServices] Inventory.Api.Data.AppDbContext db)
    {
        if (db.ActiveCompanyId is not > 0) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var key = id.ToString("N");
        var row = await db.SalesProformas.FirstOrDefaultAsync(q => q.Id == key && q.CompanyId == db.ActiveCompanyId);
        if (row is null) return NotFound();
        var doc = ReadProforma(row);
        if (doc.IsDeleted) return NotFound();
        if (doc.Revision != revision) return Conflict(new { message = "پیش‌فاکتور تغییر کرده است؛ فهرست را تازه کنید." });
        if (await ProformaHasActiveSale(db, row)) return Conflict(new { message = "پیش‌فاکتور تبدیل‌شده قابل حذف نیست." });
        // Tombstone preserves the issued number permanently.
        doc.IsDeleted = true; doc.Revision = checked(doc.Revision + 1);
        row.DocumentJson = System.Text.Json.JsonSerializer.Serialize(doc, ProformaJson);
        await db.SaveChangesAsync(); await transaction.CommitAsync();
        return Ok(new { ok = true });
    }

    [HttpPost("proformas/{id:guid}/convert")]
    public async Task<ActionResult<Order>> ConvertProforma(Guid id, [FromBody] OrderCommand payment, [FromQuery] int revision,
        [FromServices] Inventory.Api.Data.AppDbContext db)
    {
        if (db.ActiveCompanyId is not > 0) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var key = id.ToString("N");
        var row = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
            db.SalesProformas.Where(q => q.Id == key && q.CompanyId == db.ActiveCompanyId));
        if (row is null) return NotFound();
        var document = ReadProforma(row);
        if (document.IsDeleted) return NotFound();
        if (document.IsCancelled) return Conflict(new { message = "پیش‌فاکتور لغوشده قابل تبدیل نیست." });
        if (row.SaleOrderId is > 0 && await ProformaHasActiveSale(db, row)) return Conflict(new { message = "این پیش‌فاکتور قبلاً به فروش تبدیل شده است." });
        if (revision != document.Revision) return Conflict(new { message = "پیش‌فاکتور تغییر کرده است؛ دوباره آن را بررسی کنید." });
        var cmd = SalesProformaConversion.CreateSale(document, payment);
        var permissionError = await PricingPermissionErrorAsync(cmd);
        if (permissionError is not null) return StatusCode(403, new { message = permissionError });
        var trackingError = TrackingError(cmd, TransactionType.Sale, null);
        if (trackingError is not null) return BadRequest(new { message = trackingError });
        var revealProfit = await MayReturnSaleProfitAsync(TransactionType.Sale);
        var order = await _service.CreateOrderAsync(cmd, CurrentActor);
        row.SaleOrderId = order.Id;
        document.Revision = checked(document.Revision + 1);
        row.DocumentJson = System.Text.Json.JsonSerializer.Serialize(document, ProformaJson);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return Ok(revealProfit ? order : RemoveSaleProfit(order));
    }

    /// <summary>ویرایش سند خرید/فروش.</summary>
    [HttpPut("{id:int}")]
    public async Task<ActionResult<Order>> Update(int id, [FromBody] OrderCommand cmd)
    {
        var existing = await _service.GetOrderAsync(id);
        if (existing is null) return NotFound(new { message = "سند یافت نشد." });
        var permissionError = await PricingPermissionErrorAsync(cmd, existing);
        if (permissionError is not null) return StatusCode(403, new { message = permissionError });
        var error = TrackingError(cmd, existing.Type, existing);
        if (error is not null) return BadRequest(new { message = error });
        var revealProfit = await MayReturnSaleProfitAsync(existing.Type);
        if (existing.Type == TransactionType.Sale)
            foreach (var line in cmd.Lines) line.UnitCostSnapshot = null;
        var allowCashHistoryOverride = await CanOverrideCashHistoryAsync();
        var saved = await _service.UpdateOrderAsync(id, cmd, CurrentActor, allowCashHistoryOverride);
        return Ok(revealProfit ? saved : RemoveSaleProfit(saved));
    }

    /// <summary>ثبت تحویل فاکتور فروش به مشتری همراه امضای الکترونیکی (الزامی).</summary>
    [HttpPost("{id:int}/deliver")]
    public async Task<ActionResult<Order>> Deliver(int id, [FromBody] OrderDeliveryCommand cmd)
    {
        if (cmd is null) return BadRequest(new { message = "اطلاعات تحویل ارسال نشده است." });
        var order = await _service.DeliverOrderAsync(id, cmd, CurrentActor);
        return Ok(await ProtectSaleProfitAsync(order));
    }

    /// <summary>تطبیق صریح گردش نقدی یک فاکتور قدیمی با سند دستی یا تأیید نبود آن.</summary>
    [HttpPost("{id:int}/cash-reconciliation")]
    public async Task<IActionResult> ReconcileCash(int id, [FromBody] ShopCashReconciliationCommand cmd)
    {
        await _service.ReconcileLegacyOrderCashAsync(id, cmd, CurrentActor);
        return Ok(new { ok = true });
    }

    /// <summary>مانده آزاد نسیه و تاریخچه دریافت/پرداخت آن.</summary>
    [HttpGet("{id:int}/credit-receipts")]
    public async Task<ActionResult<ShopOrderCreditState>> GetCreditState(int id)
        => Ok(await _service.GetOrderCreditStateAsync(id));

    /// <summary>دریافت نسیه فروش یا پرداخت نسیه خرید با حساب و تاریخ واقعی.</summary>
    [HttpPost("{id:int}/credit-receipts")]
    public async Task<IActionResult> ReceiveCredit(int id, [FromBody] ShopOrderCreditReceiptCommand cmd)
    {
        await _service.ReceiveOrderCreditAsync(id, cmd, CurrentActor);
        return Ok(new { ok = true });
    }

    /// <summary>لغو تاریخ‌دار گردش نسیه بدون حذف سابقه.</summary>
    [HttpPost("{id:int}/credit-receipts/{receiptId:int}/reversal")]
    public async Task<IActionResult> ReverseCreditReceipt(int id, int receiptId, [FromBody] ShopOrderCreditReversalCommand cmd)
    {
        await _service.ReverseOrderCreditAsync(id, receiptId, cmd, CurrentActor);
        return Ok(new { ok = true });
    }

    /// <summary>فاکتورهای بازِ نسیهٔ فروش/خرید یک طرف حساب برای تسویهٔ طرف‌حساب‌محور.</summary>
    [HttpGet("open-credit")]
    public async Task<ActionResult<List<ShopOrderCreditOpenItem>>> OpenCredit(
        [FromQuery] int partyId, [FromQuery] TransactionType type = TransactionType.Sale)
        => Ok(await _service.GetOpenOrderCreditAsync(partyId, type));

    /// <summary>تقسیم یک دریافت/پرداخت بین چند فاکتور بازِ یک طرف حساب؛ از مسیر تسویهٔ نسیهٔ بدون سند.</summary>
    [HttpPost("settle-credit")]
    public async Task<IActionResult> SettleCredit([FromBody] ShopOrderCreditBatchCommand cmd)
    {
        await _service.ReceiveOrderCreditBatchAsync(cmd, CurrentActor);
        return Ok(new { ok = true });
    }

    private static string? TrackingError(OrderCommand cmd, TransactionType type, Order? existing)
    {
        // Old clients may omit the new property; retain an existing transfer reference.
        var reference = cmd.CashTrackingNumber ?? (existing?.CashType == CashType.CardTransfer ? existing.CashTrackingNumber : null);
        if (type == TransactionType.Sale && cmd.CashType == CashType.CardTransfer &&
            (cmd.PaymentMethod == PaymentMethod.Cash || cmd.CashAmount > 0) &&
            string.IsNullOrWhiteSpace(reference))
            return "شماره پیگیری پرداخت کارت به کارت را وارد کنید.";
        return reference?.Trim().Length > 100 ? "شماره پیگیری حداکثر ۱۰۰ نویسه است." : null;
    }

    /// <summary>پیش‌نمایش تعدیل سررسید بدون تغییر داده.</summary>
    [HttpGet("cheques/{chequeId:int}/reschedule-preview")]
    [Inventory.Api.Infrastructure.RequirePermission("Orders", "Update")]
    public async Task<ActionResult<SaleChequeReschedulePreview>> PreviewReschedule(int chequeId,
        [FromQuery] DateTime expectedDueDate, [FromQuery] DateTime newDueDate)
        => Ok(await _service.PreviewSaleChequeRescheduleAsync(chequeId, expectedDueDate, newDueDate));

    /// <summary>ثبت تغییر سررسید و تعدیل با تأیید پیش‌نمایش.</summary>
    [HttpPut("cheques/{chequeId:int}/reschedule")]
    public async Task<ActionResult<SaleChequeReschedulePreview>> Reschedule(int chequeId, [FromBody] SaleChequeRescheduleCommand cmd)
        => Ok(await _service.RescheduleSaleChequeAsync(chequeId, cmd, CurrentActor));

    /// <summary>وصول چک فروش به حساب بانکی انتخاب‌شده.</summary>
    [HttpPut("cheques/{chequeId:int}/receipt")]
    public async Task<IActionResult> ReceiveCheque(int chequeId, [FromBody] SaleChequeReceiptCommand cmd)
    {
        await _service.ReceiveSaleChequeAsync(chequeId, cmd, CurrentActor);
        return Ok(new { ok = true });
    }

    /// <summary>لغو وصول چک.</summary>
    [HttpPut("cheques/{chequeId:int}/receipt-reversal")]
    public async Task<IActionResult> ReverseChequeReceipt(int chequeId, [FromBody] SaleChequeReceiptReversalCommand cmd)
    {
        await _service.ReverseSaleChequeReceiptAsync(chequeId, cmd, CurrentActor);
        return Ok(new { ok = true });
    }

    /// <summary>تاریخچه وضعیت چک مشمول تاخیر تادیه.</summary>
    [HttpGet("cheques/{chequeId:int}/status-history")]
    public async Task<ActionResult<List<SaleChequeStatusHistoryItem>>> ChequeStatusHistory(int chequeId)
        => Ok(await _service.GetSaleChequeStatusHistoryAsync(chequeId));

    /// <summary>تغییر وضعیت چک بدون ایجاد سود جدید.</summary>
    [HttpPut("cheques/{chequeId:int}/status")]
    public async Task<IActionResult> ChangeChequeStatus(int chequeId, [FromBody] SaleChequeStatusCommand cmd)
    {
        await _service.ChangeSaleChequeStatusAsync(chequeId, cmd, CurrentActor);
        return Ok(new { ok = true });
    }

    [HttpPost("{id:int}/return-preview")]
    [Inventory.Api.Infrastructure.RequirePermission("Orders", "Update")]
    public async Task<ActionResult<SaleChequeReturnPreviewDto>> PreviewReturn(int id, [FromBody] SaleChequeReturnPreviewRequest request)
        => Ok(await _service.PreviewOrderReturnAsync(id, request));

    [HttpPost("{id:int}/returns")]
    [Inventory.Api.Infrastructure.RequirePermission("Orders", "Update")]
    public async Task<ActionResult<SaleChequeReturnSummaryDto>> PostReturn(int id, [FromBody] SaleChequeReturnCommand cmd)
        => Ok(await _service.PostOrderReturnAsync(id, cmd, CurrentActor));

    /// <summary>پیش‌نمایش برگشت کالای فاکتور دارای تاخیر تادیه چک بدون تغییر داده.</summary>
    [HttpPost("{id:int}/cheque-return-preview")]
    [Inventory.Api.Infrastructure.RequirePermission("Orders", "Update")]
    public async Task<ActionResult<SaleChequeReturnPreviewDto>> PreviewChequeReturn(int id, [FromBody] SaleChequeReturnPreviewRequest req)
        => Ok(await _service.PreviewSaleChequeReturnAsync(id, req));

    /// <summary>ثبت اتمیک برگشت کالای فاکتور دارای تاخیر تادیه چک همراه با تصمیم مشتری درباره چک.</summary>
    [HttpPost("{id:int}/cheque-return")]
    [Inventory.Api.Infrastructure.RequirePermission("Orders", "Update")]
    public async Task<ActionResult<SaleChequeReturnSummaryDto>> ReturnChequeOrder(int id, [FromBody] SaleChequeReturnCommand cmd)
        => Ok(await _service.ReturnSaleChequeOrderAsync(id, cmd, CurrentActor));

    /// <summary>تعویض صریح چک وصول‌نشده با حفظ چک قبلی در تاریخچه.</summary>
    [HttpPut("cheques/{chequeId:int}/replace")]
    [Inventory.Api.Infrastructure.RequirePermission("Orders", "Update")]
    public async Task<IActionResult> ReplaceCheque(int chequeId, [FromBody] SaleChequeReplaceCommand cmd)
    {
        await _service.ReplaceSaleChequeAsync(chequeId, cmd, CurrentActor);
        return Ok(new { ok = true });
    }

    /// <summary>پرداخت وجه بستانکاری مشتری از حساب صندوق/بانک شرکت.</summary>
    [HttpPost("{id:int}/credit-refund")]
    [Inventory.Api.Infrastructure.RequirePermission("Orders", "Update")]
    public async Task<IActionResult> RefundCredit(int id, [FromBody] SaleChequeCreditRefundCommand cmd)
    {
        await _service.RefundSaleChequeCreditAsync(id, cmd, CurrentActor);
        return Ok(new { ok = true });
    }

    /// <summary>مصرف بستانکاری مشتری برای تسویه فاکتور فروش دیگر همان مشتری.</summary>
    [HttpPost("{id:int}/credit-allocation")]
    [Inventory.Api.Infrastructure.RequirePermission("Orders", "Update")]
    public async Task<IActionResult> AllocateCredit(int id, [FromBody] SaleChequeCreditAllocationCommand cmd)
    {
        await _service.ApplySaleChequeCreditAsync(id, cmd, CurrentActor);
        return Ok(new { ok = true });
    }

    /// <summary>دریافت قسط فاکتور دارای تاخیر تادیه چک به حساب منتخب شرکت.</summary>
    [HttpPut("installments/{installmentId:int}/receipt")]
    [Inventory.Api.Infrastructure.RequirePermission("Orders", "Update")]
    public async Task<IActionResult> ReceiveInstallment(int installmentId, [FromBody] SaleChequeInstallmentReceiptCommand cmd)
    {
        await _service.ReceiveSaleChequeInstallmentAsync(installmentId, cmd, CurrentActor);
        return Ok(new { ok = true });
    }

    /// <summary>لغو دریافت قسط فاکتور دارای تاخیر تادیه چک با حفظ تاریخچه.</summary>
    [HttpPut("installments/{installmentId:int}/receipt-reversal")]
    [Inventory.Api.Infrastructure.RequirePermission("Orders", "Update")]
    public async Task<IActionResult> ReverseInstallmentReceipt(int installmentId, [FromBody] SaleChequeInstallmentReversalCommand cmd)
    {
        await _service.ReverseSaleChequeInstallmentReceiptAsync(installmentId, cmd, CurrentActor);
        return Ok(new { ok = true });
    }

    /// <summary>ابطال اتمیک فاکتور دارای تاخیر تادیه چک با حفظ تاریخچه.</summary>
    [HttpPost("{id:int}/cheque-cancel")]
    [Inventory.Api.Infrastructure.RequirePermission("Orders", "Delete")]
    public async Task<IActionResult> CancelChequeOrder(int id, [FromBody] SaleChequeCancelCommand cmd)
    {
        await _service.CancelSaleChequeOrderAsync(id, cmd, CurrentActor);
        return Ok(new { ok = true });
    }

    /// <summary>ویرایش اتمیک فاکتور سوددار اولیه پیش از گردش‌های بعدی.</summary>
    [HttpPut("{id:int}/cheque-edit")]
    [Inventory.Api.Infrastructure.RequirePermission("Orders", "Update")]
    public async Task<ActionResult<Order>> EditChequeOrder(int id, [FromBody] OrderCommand cmd)
    {
        var existing = await _service.GetOrderAsync(id);
        if (existing is null) return NotFound(new { message = "سند یافت نشد." });
        var permissionError = await PricingPermissionErrorAsync(cmd, existing);
        if (permissionError is not null) return StatusCode(403, new { message = permissionError });
        var error = TrackingError(cmd, TransactionType.Sale, existing);
        if (error is not null) return BadRequest(new { message = error });
        var revealProfit = await CanSeeProfitAsync();
        var saved = await _service.EditSaleChequeOrderAsync(id, cmd, CurrentActor);
        return Ok(revealProfit ? saved : RemoveSaleProfit(saved));
    }

    /// <summary>
    /// وضعیت ویرایش یک سند ماندهٔ اول دوره (چهار بخش ماژول افتتاحیه).
    /// همین پاسخ تعیین می‌کند دکمهٔ «ویرایش» در سابقه فعال باشد یا با علت غیرفعال شود.
    /// </summary>
    [HttpGet("{id:int}/opening-edit-state")]
    public async Task<ActionResult<OpeningBalanceEditState>> OpeningEditState(int id)
    {
        try
        {
            return Ok(await _service.GetOpeningBalanceEditStateAsync(id));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// ویرایش سند ماندهٔ اول دوره در همان سند. سند دارای گردش نقدی، دریافت نسیه،
    /// وصول چک، خرج چک یا پرداخت قسط با 400 و متن علت رد می‌شود.
    /// </summary>
    [HttpPut("{id:int}/opening-balance")]
    [Inventory.Api.Infrastructure.RequirePermission("Orders", "Update")]
    public async Task<ActionResult<Order>> UpdateOpeningBalance(int id, [FromBody] OpeningBalanceEditCommand cmd)
    {
        var existing = await _service.GetOrderAsync(id);
        if (existing is null) return NotFound(new { message = "سند یافت نشد." });
        // ویرایش سند تاریخ‌گذشته مبنای قیمت را تغییر می‌دهد؛ همان قاعدهٔ بقیهٔ ویرایش‌ها.
        var permissionError = await PricingPermissionErrorAsync(new OrderCommand { Date = cmd.Date }, existing);
        if (permissionError is not null) return StatusCode(403, new { message = permissionError });
        try
        {
            var saved = await _service.UpdateOpeningBalanceAsync(id, cmd, CurrentActor);
            return saved.Type == TransactionType.Sale && !await CanSeeProfitAsync()
                ? Ok(RemoveSaleProfit(saved)) : Ok(saved);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// حذف کامل یک ردیف ماندهٔ اول دوره (طرف حساب، اقساط یا موجودی کالا).
    /// فقط سند دست‌نخورده حذف می‌شود: نه ابطال‌شده و نه دارای گردش نقدی، دریافت نسیه،
    /// وصول/خرج چک یا قسط پرداخت‌شده. در غیر این صورت 400 با متن علت برمی‌گردد.
    /// </summary>
    [HttpDelete("{id:int}/opening-balance")]
    [Inventory.Api.Infrastructure.RequirePermission("Orders", "Delete")]
    public async Task<IActionResult> DeleteOpeningBalance(int id)
    {
        var existing = await _service.GetOrderAsync(id);
        if (existing is null) return NotFound(new { message = "سند یافت نشد." });
        // حذف سند تاریخ‌گذشته همان قاعدهٔ حذف فاکتور را دارد.
        if (existing.Date.Date < DateTime.Today && !await CanManagePricingAsync())
            return StatusCode(403, new { message = "حذف سند تاریخ‌گذشته به مجوز مدیریت قیمت‌گذاری نیاز دارد." });
        try
        {
            await _service.DeleteOpeningBalanceAsync(id, CurrentActor);
            return Ok(new { ok = true });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>حساب‌های فعال خزانه/بانک متعلق به شرکت فعال برای عملیات فروش و وصول.</summary>
    [HttpGet("active-treasury-accounts")]
    public async Task<ActionResult<List<TrsAccount>>> ActiveTreasuryAccounts([FromQuery] TreasuryAccountKind? kind = null)
        => Ok(await _service.GetActiveCompanyTreasuryAccountsAsync(kind));

    /// <summary>حذف اسناد مالی (فاکتورهای خرید و فروش) در ماژول فروشگاهی کایر مجاز نیست.</summary>
    [HttpDelete("{id:int}")]
    public Task<IActionResult> Delete(int id)
        => Task.FromResult<IActionResult>(BadRequest(new { message = "حذف اسناد مالی (فاکتورهای خرید و فروش) در ماژول فروشگاهی مجاز نیست." }));
}
