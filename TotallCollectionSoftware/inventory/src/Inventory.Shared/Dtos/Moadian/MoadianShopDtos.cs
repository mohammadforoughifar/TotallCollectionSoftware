namespace Inventory.Shared.Dtos.Moadian;

// ============================================================
// پل فروشگاهی ← سامانه مؤدیان (فاز ۱: مدل و صف)
// ============================================================

/// <summary>تنظیمات ارسال خودکار به مؤدیان برای شرکت فعال.</summary>
public class MoadianShopSettingsDto
{
    public int Id { get; set; }
    public int? CompanyId { get; set; }

    /// <summary>سوئیچ اصلی شرکت؛ خاموش = هیچ فاکتور تازه‌ای در صف نمی‌نشیند.</summary>
    public bool Enabled { get; set; }

    /// <summary>تاریخ برش شمسی؛ فقط اسنادِ از این تاریخ به بعد ارسال می‌شوند.</summary>
    public DateTime? CutoverDate { get; set; }

    /// <summary>PerInvoice | Aggregate</summary>
    public string DefaultMode { get; set; } = "PerInvoice";

    /// <summary>الگوی صورتحساب (پیش‌فرض ۱ = الگوی اول).</summary>
    public int InvoicePattern { get; set; } = 1;

    public int? AggregatePattern { get; set; }

    /// <summary>شناسهٔ عمومی خدمات برای خدمات بدون شناسهٔ کالا/خدمت.</summary>
    public string? GenericServiceCode { get; set; }

    /// <summary>ساعت بستن بستهٔ تجمیعی روزانه (۰ تا ۲۳).</summary>
    public int BatchCloseHour { get; set; } = 23;
}

/// <summary>شمارش صف به تفکیک وضعیت — برای کارت خلاصهٔ صفحهٔ اتصال.</summary>
public class MoadianShopQueueSummaryDto
{
    public int Total { get; set; }
    public int Pending { get; set; }
    public int AwaitingAggregate { get; set; }
    public int Sending { get; set; }
    public int Sent { get; set; }
    public int NeedsFix { get; set; }
    public int Failed { get; set; }
    public int Cancelled { get; set; }
    public int Disabled { get; set; }
    public int SkippedBeforeCutover { get; set; }

    /// <summary>آیا صف ارسال در فاز ۳ فعال شده است؟ در فاز ۱ همیشه false.</summary>
    public bool SenderActive { get; set; }
}

/// <summary>پاسخ استاندارد endpoints پل فروشگاهی ← مؤدیان.</summary>
public class MoadianShopResult<T>
{
    public bool Success { get; set; }
    public string? Message { get; set; }
    public T? Data { get; set; }

    public static MoadianShopResult<T> Ok(T data, string? message = null) => new() { Success = true, Data = data, Message = message };
    public static MoadianShopResult<T> Fail(string message) => new() { Success = false, Message = message };
}
