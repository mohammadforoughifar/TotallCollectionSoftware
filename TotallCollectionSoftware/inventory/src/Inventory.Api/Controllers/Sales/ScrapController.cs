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
        var term = (search ?? "").Trim().ToLowerInvariant();
        if (term.Length == 0 || warehouseId <= 0) return Ok(new List<LookupItem>());
        var products = await _db.Products.AsNoTracking().Where(p => p.IsActive && !p.IsService &&
            (p.WarehouseId == null || p.WarehouseId == warehouseId) &&
            (p.Name.ToLower().Contains(term) || p.Code.ToLower().Contains(term) || (p.Barcode != null && p.Barcode.ToLower().Contains(term))))
            .OrderBy(p => p.Name).Take(40).Select(p => new LookupItem { Id = p.Id, Name = p.Name, InfoText = p.Code + " · " + p.Unit }).ToListAsync();
        return Ok(products);
    }

    [HttpPost]
    [RequirePermission("Shop", "Scrap.Manage")]
    public async Task<ActionResult<ScrapDocument>> Create([FromBody] ScrapCommand command) => Ok(await _service.CreateScrapAsync(command));
}
