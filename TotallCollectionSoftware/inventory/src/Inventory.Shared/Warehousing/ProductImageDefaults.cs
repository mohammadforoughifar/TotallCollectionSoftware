namespace Inventory.Shared.Warehousing;

/// <summary>
/// تصویر پیش‌فرض کالا (وقتی کالا عکس ندارد) — در سرور و کلاینت مشترک است.
/// چرا هم آدرس و هم DataUri؟ آدرس برای src معمولی سبک‌تر است، اما اگر فایل استاتیک
/// سرو نشود (استقرار فقط-API، فایل پاک‌شده، شبکهٔ بسته) مرورگر با onerror به DataUri
/// برمی‌گردد و جای خالی/آیکن شکسته هرگز دیده نمی‌شود.
/// </summary>
public static class ProductImageDefaults
{
    /// <summary>آدرس نسبی تصویر پیش‌فرض (زیر wwwroot).</summary>
    public const string Url = "/img/product-placeholder.svg";

    /// <summary>همان تصویر به‌صورت inline — پشتیبان همیشگی در دسترس مرورگر.</summary>
    public const string DataUri = "data:image/svg+xml;charset=utf-8,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 64 64'%3E%3Crect width='64' height='64' rx='10' fill='%23eef2f7'/%3E%3Cpath d='M32 16l15 8v16l-15 8-15-8V24z' fill='none' stroke='%2394a3b8' stroke-width='3' stroke-linejoin='round'/%3E%3Cpath d='M32 16l15 8-15 8-15-8z' fill='none' stroke='%2394a3b8' stroke-width='3' stroke-linejoin='round'/%3E%3Cpath d='M32 32v16' stroke='%2394a3b8' stroke-width='3'/%3E%3C/svg%3E";

    /// <summary>آیا این آدرس، تصویر پیش‌فرض است؟</summary>
    public static bool IsDefault(string? url)
        => string.IsNullOrWhiteSpace(url)
           || url.Trim().Equals(Url, StringComparison.OrdinalIgnoreCase)
           || url.StartsWith("data:image/svg+xml;base64,", StringComparison.OrdinalIgnoreCase);

    /// <summary>آدرس قابل‌نمایش: عکس کالا یا تصویر پیش‌فرض.</summary>
    public static string Resolve(string? url)
        => string.IsNullOrWhiteSpace(url) ? Url : url.Trim();

    /// <summary>حجم مجاز تصویر کالا (بایت).</summary>
    public const long MaxBytes = 5L * 1024 * 1024;

    /// <summary>پسوندهای مجاز تصویر کالا.</summary>
    public static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp" };
}
