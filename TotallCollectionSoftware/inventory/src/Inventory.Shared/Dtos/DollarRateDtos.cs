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
