namespace Inventory.Shared.Dtos;

/// <summary>یک رکورد نرخ دلار (تاریخچه).</summary>
public class DollarRateDto
{
    public int Id { get; set; }
    /// <summary>نرخ هر دلار به ریال.</summary>
    public decimal Rate { get; set; }
    /// <summary>auto = از API | manual = ثبت دستی</summary>
    public string Source { get; set; } = "auto";
    public string? SourceDetail { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedByName { get; set; }
}

/// <summary>ثبت نرخ دستی (مثلاً نرخ بازار آزاد).</summary>
public class SetDollarRateDto
{
    public decimal Rate { get; set; }
    public string? Note { get; set; }
}

/// <summary>تنظیمات دریافت نرخ از API.</summary>
public class DollarSettingsDto
{
    /// <summary>آدرس API؛ خالی یعنی دریافت خودکار غیرفعال.</summary>
    public string? ApiUrl { get; set; }
    /// <summary>اگر نرخ موجود از این تعداد ساعت قدیمی‌تر باشد، صفحه خودکار به‌روزرسانی می‌کند (۰ = هرگز).</summary>
    public int AutoRefreshHours { get; set; } = 12;
    /// <summary>آیا سرور به API دسترسی دارد (آخرین تلاش موفق).</summary>
    public bool LastFetchOk { get; set; }
}

/// <summary>
/// نرخ دلار مؤثر در یک تاریخ مشخص — مبنای پیشنهاد نرخ در فاکتور با تاریخ سند.
/// <para>
/// اگر برای آن تاریخ نرخی ثبت نشده باشد (تاریخ قدیمی‌تر از اولین رکورد)، قدیمی‌ترین نرخ
/// برگردانده می‌شود و <see cref="OlderThanFirstRecord"/> = true تا UI بگوید نرخ از تاریخ
/// دیگری آمده و کاربر بتواند دستی اصلاح کند.
/// </para>
/// </summary>
public class DollarRateAtDateDto
{
    public decimal? Rate { get; set; }
    public DateTime? EffectiveAt { get; set; }
    public bool OlderThanFirstRecord { get; set; }
    public string? Source { get; set; }
}
