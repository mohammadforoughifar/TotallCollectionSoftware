using Inventory.Api.Services;
using Inventory.Api.Services.Core;
using Inventory.Api.Services.Warehousing;
using Inventory.Shared.Dtos;
using Inventory.Shared.Dtos.Moadian;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers;

/// <summary>مدیریت کالاها.</summary>
[Route("api/products")]
[Inventory.Api.Infrastructure.ModulePermission("Products")]
public class ProductsController : ApiControllerBase
{
    private readonly IInventoryService _service;
    private readonly FileStore _store;

    public ProductsController(IInventoryService service, FileStore store)
    {
        _service = service;
        _store = store;
    }

    /// <summary>فهرست کالاها با جستجو، فیلتر گروه و انبار و صفحه‌بندی.</summary>
    [HttpGet]
    public async Task<ActionResult<PagedResult<Product>>> GetAll(
        [FromQuery] string? search, [FromQuery] bool? below, [FromQuery] int? warehouseId, [FromQuery] int? categoryId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] int? skip = null, [FromQuery] int? take = null)
        => Ok(await _service.GetProductsAsync(search, below == true, Paging.ToPage(skip, take, page), Paging.ToPageSize(take, pageSize), warehouseId, categoryId));

    /// <summary>فهرست خلاصه کالاها برای لیست‌های انتخاب.</summary>
    [HttpGet("lookups")]
    public async Task<ActionResult<List<LookupItem>>> GetLookups([FromQuery] int skip = 0, [FromQuery] int? take = null)
    {
        return Ok(await Paging.ResultAsync(pagination => _service.GetProductLookupsAsync(pagination), skip, take));
    }

    /// <summary>
    /// جست‌وجوی سریع کدهای مؤدیان برای فرم کالا (اتصال زندهٔ فرم به اطلاعات پایهٔ مؤدیان):
    /// <c>kind=units</c> کد واحد سنجش (mu) و <c>kind=goods</c> شناسهٔ کالا/خدمت (IRC).
    /// </summary>
    [HttpGet("moadian-codes")]
    public async Task<ActionResult<List<MoadianCodeLookupItem>>> SearchMoadianCodes(
        [FromQuery] string kind = "goods", [FromQuery] string? q = null, [FromQuery] int take = 40)
        => Ok(await _service.SearchMoadianCodesAsync(kind, q, take));

    /// <summary>دریافت یک کالا.</summary>
    [HttpGet("{id:int}")]
    public async Task<ActionResult<Product>> GetById(int id)
    {
        var product = await _service.GetProductAsync(id);
        return product is null ? NotFound(new { message = "کالا یافت نشد." }) : Ok(product);
    }

    /// <summary>ایجاد یا ویرایش کالا.</summary>
    [HttpPost]
    public async Task<ActionResult<Product>> Save([FromBody] Product product, [FromServices] IEffectivePermissions permissions,
        [FromServices] ProductImageService images, [FromServices] Data.AppDbContext db)
    {
        // گروه کالا اجباری است: کالای بدون گروه در گزارش‌های گروهی، قیمت‌گذاری و
        // سبد خرید بی‌صاحب می‌ماند. این قانون روی سرور هم اعمال می‌شود تا ورود
        // اکسل یا کلاینت قدیمی نتواند آن را دور بزند. (خدمات گروه نمی‌خواهند.)
        if (!product.IsService && string.IsNullOrWhiteSpace(product.Category))
            return BadRequest(new { message = "انتخاب گروه کالا الزامی است؛ کالا باید به یکی از گروه‌های کالا اختصاص یابد." });

        // فاز ۶: اگر شرکت به مؤدیان وصل است، کالا باید شناسهٔ کالا/خدمت و کد واحد سنجش داشته باشد؛
        // وگرنه صورتحسابش با ایراد در صف می‌ماند. این قانون روی سرور است تا ورود اکسل/کلاینت قدیمی دور نزند.
        var moadianError = await Inventory.Api.Services.Moadian.MoadianProductRules
            .ValidateAsync(db, product.Id, db.ActiveCompanyId,
                product.TaxCode, product.TaxUnitCode, product.Unit, product.IsService);
        if (moadianError is not null)
            return BadRequest(new { message = moadianError });

        var current = product.Id > 0 ? await _service.GetProductAsync(product.Id) : null;
        if ((current is null ? product.SalePrice != 0 : current.SalePrice != product.SalePrice) &&
            !await CanManagePricingAsync(permissions))
            return StatusCode(403, new { message = "تغییر قیمت فروش به مجوز مدیریت قیمت‌گذاری نیاز دارد." });

        var saved = await _service.SaveProductAsync(product);
        await images.DeleteIfOwnedAsync(saved.Id, current?.ImageUrl, saved.ImageUrl);
        return Ok(saved);
    }

    private async Task<bool> CanManagePricingAsync(IEffectivePermissions permissions) =>
        await permissions.IsLegacyAdminAsync(User) || (await permissions.GetAsync(User)).Contains("Shop.Pricing.Manage");

    /// <summary>
    /// بارگذاری تصویر کالا در «تعریف کالای جدید» سامانهٔ فروشگاهی.
    /// فقط فایل واقعی تصویر پذیرفته می‌شود (بررسی امضای بایتی، نه فقط پسوند).
    /// پاسخ: <see cref="ProductImageUploadResult"/> که مقدار <c>url</c> آن باید در فیلد
    /// <c>imageUrl</c> کالا ذخیره شود.
    /// </summary>
    [HttpPost("image")]
    [DisableRequestSizeLimit]
    public async Task<IActionResult> UploadImage([FromForm] IFormFile? file, [FromQuery] int productId = 0,
        [FromServices] ProductImageService images = null!)
    {
        var (error, result) = await images.SaveAsync(file, productId);
        if (error is not null) return BadRequest(new { message = error });

        return Ok(new ProductImageUploadResult
        {
            Url = result!.Url,
            FileName = result.FileName,
            Size = result.Size,
            ContentType = result.ContentType,
            Format = result.Format,
            IsDefault = false
        });
    }

    /// <summary>حذف تصویر کالا (بازگشت به تصویر پیش‌فرض) — فایل از دیسک هم پاک می‌شود.</summary>
    [HttpDelete("{id:int}/image")]
    public async Task<IActionResult> DeleteImage(int id,
        [FromServices] Data.AppDbContext db = null!,
        [FromServices] ProductImageService images = null!)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == id);
        if (product is null) return NotFound(new { message = "کالا یافت نشد." });

        var old = product.ImageUrl;
        product.ImageUrl = null;
        await db.SaveChangesAsync();
        await images.DeleteIfOwnedAsync(id, old);

        return Ok(new
        {
            ok = true,
            imageUrl = (string?)null,
            imageUrlResolved = Inventory.Shared.Warehousing.ProductImageDefaults.Url,
            message = "تصویر کالا حذف شد؛ تصویر پیش‌فرض نمایش داده می‌شود."
        });
    }

    /// <summary>حذف کالا.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, [FromServices] Data.AppDbContext db, [FromServices] ProductImageService images)
    {
        var image = await db.Products.Where(p => p.Id == id).Select(p => p.ImageUrl).FirstOrDefaultAsync();
        await _service.DeleteProductAsync(id);
        await images.DeleteIfOwnedAsync(id, image);
        return Ok(new { ok = true });
    }

    /// <summary>ورود گروهی «کالا» یا «خدمات» از فایل اکسل (xlsx).</summary>
    [HttpPost("import")]
    [DisableRequestSizeLimit]
    public async Task<ActionResult<ExcelImportResult>> Import(IFormFile? file, [FromServices] IEffectivePermissions permissions,
        [FromQuery] int? warehouseId = null, [FromQuery] ProductImportKind kind = ProductImportKind.Goods,
        [FromQuery] int? startRow = null)
    {
        if (!await CanManagePricingAsync(permissions)) return StatusCode(403, new { message = "ورود قیمت از اکسل به مجوز مدیریت قیمت‌گذاری نیاز دارد." });
        if (startRow.HasValue && startRow.Value < 2)
            return BadRequest(new { message = "شماره سطر شروع معتبر نیست." });
        if (file is null || file.Length == 0)
            return BadRequest(new { message = "فایل اکسل انتخاب نشده است." });
        if (!file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "فقط فایل با فرمت xlsx پشتیبانی می‌شود." });

        // خدمات موجودی انبار ندارند؛ انبار فقط برای ورود کالا الزامی است.
        if (kind == ProductImportKind.Goods && warehouseId is null or <= 0)
            return BadRequest(new { message = "انتخاب انبار برای ورود اکسل الزامی است." });

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        ms.Position = 0;

        // In batch mode the same file is sent repeatedly; archive it only once.
        if (startRow is null or 2)
        {
            await _store.SaveAsync("catalog", 0, ms, file.FileName, "imports");
            ms.Position = 0;
        }

        return Ok(startRow.HasValue
            ? await _service.ImportProductsBatchAsync(ms, warehouseId, kind, startRow.Value, 100)
            : await _service.ImportProductsAsync(ms, warehouseId, kind));
    }

    /// <summary>پس از پایان همهٔ دسته‌ها یک سند خرید موجودی اولیه برای کل فایل می‌سازد.</summary>
    [HttpPost("import/stock")]
    public async Task<ActionResult<ExcelImportStockResult>> ImportOpeningStock(
        [FromBody] ExcelImportStockRequest request, [FromServices] IEffectivePermissions permissions)
    {
        if (!await CanManagePricingAsync(permissions))
            return StatusCode(403, new { message = "ثبت موجودی اولیه از اکسل به مجوز مدیریت قیمت‌گذاری نیاز دارد." });
        return Ok(await _service.CreateOpeningStockImportAsync(request));
    }

    /// <summary>
    /// دانلود فایل اکسل نمونه برای ورود گروهی کالا «یا» خدمات.
    /// AllowAnonymous: این فایل دادهٔ محرمانه ندارد و لینک مستقیم مرورگر هدر JWT ندارد.
    /// </summary>
    [HttpGet("import/template")]
    [AllowAnonymous]
    public IActionResult DownloadTemplate([FromQuery] ProductImportKind kind = ProductImportKind.Goods)
    {
        var bytes = _service.BuildProductTemplate(kind);
        var name = kind == ProductImportKind.Services ? "Services-Template.xlsx" : "Products-Template.xlsx";
        return File(bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            fileDownloadName: name);
    }
}
