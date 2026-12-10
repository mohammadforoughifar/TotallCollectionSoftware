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

    [HttpPost]
    [RequirePermission("Shop", "Scrap.Manage")]
    public async Task<ActionResult<ScrapDocument>> Create([FromBody] ScrapCommand command) => Ok(await _service.CreateScrapAsync(command));
}
