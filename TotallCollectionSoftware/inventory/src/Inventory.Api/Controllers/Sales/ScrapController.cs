using Inventory.Api.Data;
using Inventory.Api.Infrastructure;
using Inventory.Api.Services;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers;

[Route("api/shop/scrap")]
public class ScrapController : ApiControllerBase
{
    private readonly IInventoryService _service;
    private readonly AppDbContext _db;
    public ScrapController(IInventoryService service, AppDbContext db) { _service = service; _db = db; }

    [HttpGet]
    [RequirePermission("Shop", "Scrap.View")]
    public async Task<ActionResult<PagedResult<ScrapDocument>>> Get([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
        => Ok(await _service.GetScrapAsync(page, pageSize));

    [HttpGet("report")]
    [RequirePermission("Shop", "Scrap.View")]
    public async Task<ActionResult<ScrapReportDto>> Report([FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] int? warehouseId)
        => Ok(await _service.GetScrapReportAsync(from, to, warehouseId));

    [HttpGet("report/warehouses")]
    [RequirePermission("Shop", "Scrap.View")]
    public async Task<ActionResult<List<LookupItem>>> ReportWarehouses()
        => Ok(await _db.Warehouses.AsNoTracking().OrderBy(w => w.Name)
            .Select(w => new LookupItem { Id = w.Id, Name = w.IsActive ? w.Name : w.Name + " (غیرفعال)" }).ToListAsync());

    // Expose only the method, not the other potentially sensitive application settings.
    [HttpGet("costing-method")]
    [RequirePermission("Shop", "Scrap.View")]
    public async Task<IActionResult> CostingMethod()
    {
        var settings = await _service.GetSettingsAsync();
        return Ok(new ShopCostingMethodDto { Method = settings.CostingMethod });
    }

    [HttpPost("{id:int}/returns")]
    [RequirePermission("Shop", "Scrap.Manage")]
    public async Task<ActionResult<ScrapReturnResult>> Return(int id, [FromBody] ScrapReturnInput input)
    {
        try { return Ok(await _service.ReturnScrapAsync(id, input)); }
        catch (ScrapReturnRejectedException ex) { return BadRequest(new { message = ex.Message, requestRejected = true }); }
    }

    [HttpGet("reasons")]
    [RequirePermission("Shop", "Scrap.View")]
    public async Task<ActionResult<List<LookupItem>>> Reasons() => Ok(await _db.ScrapReasons.AsNoTracking()
        .OrderBy(r => r.Name).ThenBy(r => r.Id)
        .Select(r => new LookupItem { Id = r.Id, Name = r.Name }).ToListAsync());

    [HttpPost("reasons")]
    [RequirePermission("Shop", "Scrap.Manage")]
    public async Task<ActionResult<LookupItem>> AddReason([FromBody] ScrapReasonInput input)
    {
        var name = input.Name?.Trim() ?? "";
        if (name.Length is < 1 or > 120) return BadRequest("عنوان علت باید بین ۱ تا ۱۲۰ نویسه باشد.");
        if (await _db.ScrapReasons.AnyAsync(r => r.Name == name))
            return Conflict("این علت قبلاً تعریف شده است.");
        var reason = new ScrapReason { Name = name };
        _db.ScrapReasons.Add(reason);
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Conflict("ثبت علت ممکن نبود؛ ممکن است قبلاً تعریف شده باشد."); }
        return Ok(new LookupItem { Id = reason.Id, Name = reason.Name });
    }

    [HttpGet("warehouses")]
    [RequirePermission("Shop", "Scrap.View")]
    public async Task<ActionResult<List<LookupItem>>> Warehouses() => Ok(await _db.Warehouses.AsNoTracking().Where(w => w.IsActive)
        .OrderBy(w => w.Name).Select(w => new LookupItem { Id = w.Id, Name = w.Name }).ToListAsync());

    [HttpGet("products")]
    [RequirePermission("Shop", "Scrap.View")]
    public async Task<ActionResult<List<LookupItem>>> Products([FromQuery] string? search, [FromQuery] int warehouseId)
    {
        if (warehouseId <= 0) return Ok(new List<LookupItem>());
        // جست‌وجو با نام، کد یا بارکد؛ بدون عبارت جست‌وجو، فهرست کالاهای همان انبار
        // (به‌ترتیب نام) برای کمبو باکس انتخاب کالا برمی‌گردد.
        var term = (search ?? "").Trim().ToLowerInvariant();
        var query = _db.Products.AsNoTracking().Where(p => p.IsActive && !p.IsService &&
            (p.WarehouseId == null || p.WarehouseId == warehouseId));
        if (term.Length > 0)
            query = query.Where(p => p.Name.ToLower().Contains(term) || p.Code.ToLower().Contains(term) || (p.Barcode != null && p.Barcode.ToLower().Contains(term)));
        var products = await query.OrderBy(p => p.Name).Take(200)
            .Select(p => new LookupItem { Id = p.Id, Name = p.Name, InfoText = p.Code + " · " + p.Unit, SearchText = p.Barcode == null ? p.Code : p.Code + " " + p.Barcode }).ToListAsync();
        return Ok(products);
    }

    // ثبت مستقیم: کنترل موجودی، بهای تاریخی و ذخیره سند در یک تراکنش انجام می‌شود.
    [HttpPost]
    [RequirePermission("Shop", "Scrap.Manage")]
    public async Task<ActionResult<ScrapPostResult>> Create([FromBody] ScrapPostInput input)
    {
        try { return Ok(await _service.PostScrapAsync(input)); }
        catch (InvalidOperationException ex)
        {
            // Service validation failures roll back before returning; tell clients this operation
            // is definitively rejected so they can discard its pending idempotency key.
            return BadRequest(new { message = ex.Message, requestRejected = true });
        }
    }
}
