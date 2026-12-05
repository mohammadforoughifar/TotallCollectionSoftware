using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Data;

/// <summary>
/// دورهٔ بسته‌شدهٔ پورسانت — مثل قفل سال مالی.
/// <para>
/// بعد از بستن یک بازه، هیچ سند پرداخت، ابطال یا بازسازی‌ای با تاریخ داخل آن بازه
/// پذیرفته نمی‌شود؛ بنابراین گزارش پایان دوره و ماندهٔ معرف دیگر عقب‌گرد نمی‌کند.
/// </para>
/// </summary>
public class ShopCommissionPeriodLock : ICompanyOwned
{
    public int Id { get; set; }

    public int? CompanyId { get; set; }

    public DateTime FromDate { get; set; }

    public DateTime ToDate { get; set; }

    /// <summary>بسته است (ابطال قفل با ثبت رکورد تازه انجام می‌شود، نه حذف سابقه).</summary>
    public bool IsClosed { get; set; } = true;

    [MaxLength(300)] public string? Note { get; set; }

    public DateTime ClosedAt { get; set; } = DateTime.Now;

    [MaxLength(120)] public string? ClosedBy { get; set; }

    /// <summary>تعداد سطر دفتر و جمع پورسانت در لحظهٔ بستن (تصویر دوره).</summary>
    public int EntryCount { get; set; }
    public decimal AccruedSnapshot { get; set; }
    public decimal PaidSnapshot { get; set; }

    public DateTime? ReopenedAt { get; set; }
    [MaxLength(120)] public string? ReopenedBy { get; set; }
    [MaxLength(300)] public string? ReopenReason { get; set; }
}
