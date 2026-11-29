using Db = Inventory.Api.Data;
using Inventory.Api.Services;
using Inventory.Api.Services.Core;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Inventory.Api.Services.Warehousing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers.Warehousing;

/// <summary>تعریف کالا — فرم چندمرحله‌ای (اطلاعات پایه، مالیات، انبار، ویژگی‌ها).</summary>
[Route("api/inv/products")]
public class InvProductsController : RbacControllerBase
{
    private readonly IWarehousingService _svc;

    public InvProductsController(Db.AppDbContext db, IWarehousingService svc) : base(db) => _svc = svc;

    /// <summary>فهرست کالاها با فیلتر گروه، انبار و نقطه سفارش.</summary>
    [HttpGet]
    public async Task<ActionResult<PagedResult<InvProduct>>> GetAll(
        [FromQuery] string? search = null,
        [FromQuery] int? categoryId = null,
        [FromQuery] int? warehouseId = null,
        [FromQuery] bool below = false,
        [FromQuery] bool activeOnly = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 15, [FromQuery] int? skip = null, [FromQuery] int? take = null)
        => Ok(await _svc.GetProductsAsync(search, categoryId, warehouseId, below, activeOnly, Paging.ToPage(skip, take, page), Paging.ToPageSize(take, pageSize)));

    /// <summary>یک کالا با همه‌ی جزئیات و مقادیر ویژگی‌ها.</summary>
    [HttpGet("{id:int}")]
    public async Task<ActionResult<InvProduct>> Get(int id)
    {
        var p = await _svc.GetProductAsync(id);
        return p is null ? NotFound(new { message = "کالا یافت نشد." }) : Ok(p);
    }

    /// <summary>قالب کالای جدید (کد پیشنهادی + ویژگی‌های گروه انتخابی).</summary>
    [HttpGet("new")]
    public async Task<ActionResult<InvProduct>> New([FromQuery] int? categoryId = null)
        => Ok(await _svc.NewProductAsync(categoryId));

    /// <summary>فهرست سبک کالاها برای انتخاب در فرم‌ها.</summary>
    [HttpGet("lookups")]
    public async Task<ActionResult<List<LookupItem>>> Lookups(
        [FromQuery] string? search = null, [FromQuery] int? warehouseId = null, [FromQuery] int skip = 0, [FromQuery] int? take = null)
        => Ok(await Paging.ResultAsync(async pagination => await _svc.GetProductLookupsAsync(search, warehouseId, pagination: pagination), skip, take));

    /// <summary>ایجاد یا ویرایش کالا.</summary>
    [HttpPost]
    public async Task<ActionResult<InvProduct>> Save([FromBody] InvProduct dto, [FromServices] IEffectivePermissions permissions,
                                                      [FromServices] ProductImageService images = null!)
    {
        if (await ForbiddenUnlessAsync("Products", dto.Id == 0 ? "Create" : "Update") is ObjectResult forbidden) return forbidden;
        var current = dto.Id > 0 ? await _svc.GetProductAsync(dto.Id) : null;
        if ((current is null ? dto.SalePrice != 0 : current.SalePrice != dto.SalePrice) &&
            !await permissions.IsLegacyAdminAsync(User) && !(await permissions.GetAsync(User)).Contains("Shop.Pricing.Manage"))
            return StatusCode(403, new { message = "تغییر قیمت فروش به مجوز مدیریت قیمت‌گذاری نیاز دارد." });

        var saved = await _svc.SaveProductAsync(dto);

        // اگر تصویر عوض یا حذف شد، فایل قبلی در uploads/products رها نماند.
        var before = current?.ImageUrl;
        if (!string.IsNullOrWhiteSpace(before) &&
            !string.Equals(before, saved.ImageUrl, StringComparison.OrdinalIgnoreCase))
            images.DeleteIfOwned(before);

        return Ok(saved);
    }

    /// <summary>
    /// بارگذاری تصویر کالا در فرم تعریف کالا.
    /// فایل فقط وقتی ذخیره می‌شود که واقعاً تصویر باشد (بررسی امضای بایتی، نه فقط پسوند).
    /// پاسخ: آدرس نسبی تصویر که در فیلد imageUrl کالا ذخیره می‌شود.
    /// </summary>
    [HttpPost("image")]
    [DisableRequestSizeLimit]
    public async Task<IActionResult> UploadImage([FromForm] IFormFile? file, [FromQuery] int productId = 0,
                                                 [FromServices] ProductImageService images = null!)
    {
        if (await ForbiddenUnlessAsync("Products", "Update") is ObjectResult forbidden) return forbidden;

        var (error, result) = await images.SaveAsync(file, productId);
        if (error is not null)
            return BadRequest(new { message = error });

        return Ok(new
        {
            url = result!.Url,
            fileName = result.FileName,
            size = result.Size,
            contentType = result.ContentType,
            format = result.Format,
            isDefault = false
        });
    }

    /// <summary>حذف تصویر کالا (بازگشت به تصویر پیش‌فرض) — فایل از دیسک هم پاک می‌شود.</summary>
    [HttpDelete("{id:int}/image")]
    public async Task<IActionResult> DeleteImage(int id, [FromServices] ProductImageService images = null!)
    {
        if (await ForbiddenUnlessAsync("Products", "Update") is ObjectResult forbidden) return forbidden;

        var product = await Db.Products.FirstOrDefaultAsync(p => p.Id == id);
        if (product is null) return NotFound(new { message = "کالا یافت نشد." });

        var old = product.ImageUrl;
        product.ImageUrl = null;
        await Db.SaveChangesAsync();
        images.DeleteIfOwned(old);

        return Ok(new { ok = true, imageUrl = (string?)null, imageUrlResolved = Inventory.Shared.Warehousing.ProductImageDefaults.Url, message = "تصویر کالا حذف شد؛ تصویر پیش‌فرض نمایش داده می‌شود." });
    }

    /// <summary>حذف کالا.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, [FromServices] ProductImageService images = null!)
    {
        if (await ForbiddenUnlessAsync("Products", "Delete") is ObjectResult forbidden) return forbidden;
        var image = await Db.Products.Where(p => p.Id == id).Select(p => p.ImageUrl).FirstOrDefaultAsync();
        await _svc.DeleteProductAsync(id);
        // تصویر کالای حذف‌شده روی دیسک رها نشود
        images.DeleteIfOwned(image);
        return Ok(new { ok = true });
    }
}
