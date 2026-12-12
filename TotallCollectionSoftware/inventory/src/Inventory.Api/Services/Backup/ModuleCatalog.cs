namespace Inventory.Api.Services.Backup;

/// <summary>
/// کاتالوگ ماژول‌ها — مرجع واحد برای UI، API و تاریخچه.
/// منطبق بر MODULES.md (نقشهٔ ماژول‌های سورس).
///
/// چرا کاتالوگ ثابت و نه استخراج خودکار از دیتابیس؟
///   • SQL Server اجازهٔ BACKUP DATABASE را فقط در سطح «کل دیتابیس» می‌دهد،
///     پس هر فایل خروجی همیشه کامل و استاندارد است و restore آن تضمینی؛
///   • ماژول مرز «زمان‌بندی و مسیر خروجی» است، نه مرز محتوای فایل؛
///   • لیست ثابت، قابل پیش‌بینی و بدون وابستگی به schema است.
/// </summary>
public static class ModuleCatalog
{
    public sealed record ModuleInfo(string Key, string Name, string Description);

    /// <summary>کلید «کل دیتابیس» — همیشه اولین گزینهٔ UI.</summary>
    public const string AllKey = "ALL";

    public static readonly IReadOnlyList<ModuleInfo> Modules = new List<ModuleInfo>
    {
        new(AllKey,           "کل دیتابیس",      "بک‌آپ کامل از تمام جداول — توصیه‌شده برای بازگردانی اضطراری"),
        new("Core",           "هسته",            "کاربران، نقش‌ها، دسترسی‌ها، تنظیمات پایه"),
        new("Catalog",        "کاتالوگ",          "کالاها، دسته‌ها، واحدها، طرف‌حساب‌ها، انبارها و موجودی"),
        new("Sales",          "فروش",             "سفارش‌ها، تراکنش‌ها، چک‌ها و اقساط"),
        new("Finance",        "مالی",             "هزینه‌ها و دسته‌های هزینه"),
        new("Repairs",        "تعمیرات",          "سفارش‌های تعمیر، اقلام و تکنسین‌ها"),
        new("Hr",             "منابع انسانی",      "حضور و غیاب، مرخصی، شیفت‌بندی و تعطیلات"),
        new("BonHr",          "منابع انسانی بن‌سازه", "حقوق و دستمزد، پرسنل و محاسبات رادیس"),
        new("ItAssets",       "دارایی‌های IT",     "دستور کار، درخواست‌ها، شناسنامهٔ سیستم و شبکه"),
        new("Cctv",           "دوربین‌ها",         "دوربین‌ها و ضبط‌کننده‌های شبکه"),
        new("Office",         "اتوماسیون اداری",   "نامه‌های داخلی/صادره/وارده، بایگانی، صورتجلسات، ماشین‌های اداری"),
        new("Reports",        "گزارشات",          "تعریف گزارش‌ها، اشتراک‌ها و قالب‌ها"),
        new("System",         "سیستم و سازمان",    "شرکت‌ها، دپارتمان‌ها، فایل‌ها و آرشیو"),
        new("DevTeam",        "تیم توسعه",         "وظایف، اسپرینت‌ها و تغییرات ماژول")
    };

    public static ModuleInfo? Find(string? key) =>
        string.IsNullOrWhiteSpace(key)
            ? null
            : Modules.FirstOrDefault(m => m.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    public static string NameOf(string? key) => Find(key)?.Name ?? "کل دیتابیس";
}
