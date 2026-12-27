using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Data;

/// <summary>
/// نرخ دلار — هر رکورد یک «نرخ ثبت‌شده» است و تاریخچه با هم حفظ می‌شود.
/// نرخی که فاکتور با آن صادر می‌شود همیشه از همین رکوردها قفل می‌شود تا فاکتور قدیمی
/// با نرخ امروز عوض نشود.
/// </summary>
public class DollarRate
{
    public int Id { get; set; }

    /// <summary>نرخ هر یک دلار به ریال.</summary>
    public decimal Rate { get; set; }

    /// <summary>منبع نرخ: <c>auto</c> (از API) یا <c>manual</c> (ثبت دستی مدیر).</summary>
    [MaxLength(20)] public string Source { get; set; } = "auto";

    /// <summary>توضیح منبع یا یادداشت ثبت دستی (آدرس API، نام منبع، علت تغییر).</summary>
    [MaxLength(300)] public string? SourceDetail { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public int? CreatedByUserId { get; set; }

    [MaxLength(150)] public string? CreatedByName { get; set; }
}
