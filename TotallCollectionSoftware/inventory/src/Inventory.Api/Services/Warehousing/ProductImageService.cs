using Inventory.Api.Data;
using Inventory.Shared.Warehousing;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Warehousing;

/// <summary>نتیجهٔ ذخیرهٔ تصویر کالا.</summary>
public record ProductImageSaveResult(string Url, string FileName, long Size, string ContentType, string Format);

/// <summary>
/// اعتبارسنجی و ذخیرهٔ تصویر کالا.
///
/// چرا یک سرویس جدا و نه FileStore خام؟ چون در فرم کالا فایل را کاربر انتخاب می‌کند و
/// Content-Type سربرگ درخواست قابل جعل است؛ اگر فقط به آن اتکا کنیم یک فایل متنی یا اجرایی
/// با پسوند .png ذخیره می‌شود و بعد در بروزرسانی متغیر «Content-Type» سرور آن را سرو می‌کند.
/// این‌جا محتوای واقعی فایل (امضای بایتی/ماجیک‌نمبر) هم بررسی می‌شود و فقط تصویر واقعی ذخیره می‌گردد.
/// </summary>
public class ProductImageService
{
    public const string Module = "products";

    private readonly FileStore _store;
    private readonly AppDbContext _db;
    private readonly ILogger<ProductImageService> _log;

    public ProductImageService(FileStore store, AppDbContext db, ILogger<ProductImageService> log)
    {
        _store = store;
        _db = db;
        _log = log;
    }

    /// <summary>(خطای فارسی، نتیجه) — یکی از دو مقدار null است.</summary>
    public async Task<(string? Error, ProductImageSaveResult? Result)> SaveAsync(
        IFormFile? file, int productId, CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            return ("فایلی برای تصویر کالا ارسال نشده است.", null);

        if (file.Length > ProductImageDefaults.MaxBytes)
            return ($"حجم تصویر کالا بیش از حد مجاز است (حداکثر {ProductImageDefaults.MaxBytes / (1024 * 1024)} مگابایت).", null);

        var name = string.IsNullOrWhiteSpace(file.FileName) ? "product" : file.FileName;
        var ext = Path.GetExtension(name).ToLowerInvariant();
        if (!ProductImageDefaults.AllowedExtensions.Contains(ext))
            return ("فرمت این فایل مجاز نیست؛ تصویر کالا باید JPG، PNG، WEBP، GIF یا BMP باشد.", null);

        // ۱) خواندن کامل در حافظه (سقف ۵ مگابایت، بی‌خطر)
        byte[] bytes;
        await using (var src = file.OpenReadStream())
        using (var ms = new MemoryStream())
        {
            await src.CopyToAsync(ms, ct);
            bytes = ms.ToArray();
        }

        // ۲) بررسی محتوای واقعی
        var format = SniffImageFormat(bytes);
        if (format is null)
            return ("محتوای فایل تصویر معتبر نیست؛ پسوند فایل با محتوای واقعی آن نمی‌خواند.", null);

        // ۳) ذخیره با پوشهٔ ماژول کالا (uploads/products/{id}/…)
        using var upload = new MemoryStream(bytes, writable: false);
        var rel = await _store.SaveAsync(Module, productId, upload, Path.GetFileName(name));
        var url = $"/uploads/{rel.TrimStart('/')}";

        return (null, new ProductImageSaveResult(url, Path.GetFileName(name), bytes.LongLength,
                                                MimeOf(format), format.ToUpperInvariant()));
    }

    /// <summary>پس از ثبت موفق تغییر کالا، فقط فایل قبلیِ بلااستفاده را پاک می‌کند.</summary>
    public async Task DeleteIfOwnedAsync(int productId, string? oldUrl, string? savedUrl = null)
    {
        if (string.IsNullOrWhiteSpace(oldUrl) || string.Equals(oldUrl, savedUrl, StringComparison.OrdinalIgnoreCase)) return;

        // فقط مسیر محلی آپلود؛ آدرس بیرونی حتی اگر شامل /uploads/products/ باشد معتبر نیست.
        var path = oldUrl.Trim();
        if (path.StartsWith('/')) path = path[1..];
        const string prefix = "uploads/" + Module + "/";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return;

        // عکس انتخاب‌شده پیش از ایجاد کالا در پوشهٔ 0 می‌ماند.
        if (path[prefix.Length..].Split('/') is not [var folder, var fileName] ||
            (folder != "0" && folder != productId.ToString()) || fileName.Contains('\\') || fileName.Contains(':') ||
            !ProductImageDefaults.AllowedExtensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase))
            return;

        try
        {
            // حتی اگر کالای دیگری در شرکتی دیگر همین فایل را نمایش می‌دهد، فایل باید بماند.
            if (await _db.Products.IgnoreQueryFilters().AnyAsync(p => p.ImageUrl == path || p.ImageUrl == "/" + path))
                return;

            // برخلاف جست‌وجوی فایل‌های قدیمی در FileStore، حذف فقط در ریشهٔ واقعی آپلود مجاز است.
            File.Delete(Path.Combine(_store.RootPath, Module, folder, fileName));
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "حذف فایل تصویر قبلی کالای {ProductId} پس از ذخیره انجام نشد.", productId);
        }
    }

    private static string MimeOf(string fmt) => fmt switch
    {
        "png" => "image/png",
        "jpg" => "image/jpeg",
        "gif" => "image/gif",
        "webp" => "image/webp",
        "bmp" => "image/bmp",
        _ => "application/octet-stream"
    };

    /// <summary>تشخیص تصویر واقعی از امضای بایتی — بدون هیچ کتابخانهٔ بیرونی.</summary>
    public static string? SniffImageFormat(byte[] b)
    {
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 &&
            b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A) return "png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "jpg";
        if (b.Length >= 6 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x38 &&
            (b[4] == 0x37 || b[4] == 0x39) && b[5] == 0x61) return "gif";
        if (b.Length >= 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 &&
            b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return "webp";
        if (b.Length >= 2 && b[0] == 0x42 && b[1] == 0x4D) return "bmp";
        return null;
    }
}
