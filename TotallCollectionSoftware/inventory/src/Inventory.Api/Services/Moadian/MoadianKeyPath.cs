namespace Inventory.Api.Services.Moadian;

/// <summary>
/// مسیر فیزیکی کلید خصوصی هر خدمات‌دهنده — مرجع واحد برای فرم دستی و ارسال‌کنندهٔ پس‌زمینه.
/// <para>
/// ترتیب جست‌وجو: <c>wwwroot/uploads/{پوشهٔ شرکت}/{نام کلید}</c> (مسیر جدید) و سپس
/// <c>wwwroot/File/Moadian/{نام کلید}</c> (رکوردهای سابق). این قاعده قبلاً داخل
/// <c>ConnectService</c> بود؛ چون ارسال‌کنندهٔ صف هم باید عیناً همان کلید را پیدا کند،
/// به یک کلاس مشترک منتقل شد.
/// </para>
/// </summary>
public static class MoadianKeyPath
{
    /// <summary>نام پوشهٔ امن هر شرکت (حروف نامعتبر و فاصله‌ها به «-» تبدیل می‌شوند).</summary>
    public static string Folder(string? cpInfoPersianName, int cpInfoId)
    {
        var raw = !string.IsNullOrWhiteSpace(cpInfoPersianName) ? cpInfoPersianName! : $"cp{cpInfoId}";
        var invalid = Path.GetInvalidFileNameChars();
        var chars = raw.Trim().Select(c => (invalid.Contains(c) || c is ' ' or '/' or '\\' or ':') ? '-' : c).ToArray();
        var s = new string(chars);
        while (s.Contains("--")) s = s.Replace("--", "-");
        return s.Trim('-');
    }

    /// <summary>مسیر کامل فایل کلید (ممکن است وجود نداشته باشد؛ با <c>File.Exists</c> بررسی کنید).</summary>
    public static string Resolve(string? cpInfoPersianName, int cpInfoId, string privateKeyName)
    {
        var latest = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", Folder(cpInfoPersianName, cpInfoId), privateKeyName);
        if (System.IO.File.Exists(latest)) return latest;
        return Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "File", "Moadian", privateKeyName);
    }
}
