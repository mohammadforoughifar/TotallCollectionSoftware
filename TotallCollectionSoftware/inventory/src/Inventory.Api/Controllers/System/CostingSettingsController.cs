using Inventory.Api.Infrastructure;
using Inventory.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace Inventory.Api.Controllers;

/// <summary>تنظیم مستقل روش بهایابی، بدون افشای تنظیمات پیام‌رسان و سایر اطلاعات حساس.</summary>
[ApiController]
[Authorize]
[Route("api/settings/inventory-costing")]
public class CostingSettingsController : ControllerBase
{
    private readonly IInventoryService _service;
    public CostingSettingsController(IInventoryService service) => _service = service;

    [HttpGet]
    [RequirePermission("Shop", "Costing.Manage")]
    public async Task<ActionResult<ShopCostingMethodDto>> Get()
    {
        var settings = await _service.GetSettingsAsync();
        return Ok(new ShopCostingMethodDto { Method = settings.CostingMethod, Locked = settings.CostingMethodLocked });
    }

    [HttpPut]
    [RequirePermission("Shop", "Costing.Manage")]
    public async Task<ActionResult<ShopCostingMethodDto>> Save([FromBody] ShopCostingMethodDto input)
        => Ok(await _service.SaveCostingMethodAsync(input.Method));
}
