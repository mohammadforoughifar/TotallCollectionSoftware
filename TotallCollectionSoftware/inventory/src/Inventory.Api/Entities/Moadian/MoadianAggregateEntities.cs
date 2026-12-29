using System.ComponentModel.DataAnnotations;
using Inventory.Shared;

namespace Inventory.Api.Data;

/// <summary>
/// «صورتحساب تجمیعی روزانه» — یک بسته برای هر (شرکت، خدمات‌دهنده، روز، الگو).
/// <para>
/// اعضای بسته همان رکوردهای صف با حالت ارسال <c>Aggregate</c> هستند
/// (<see cref="MoadianOutbox.AggregateBatchId"/>). بستن بسته یعنی ساخت ردیف‌های
/// تجمیعی از روی ردیف‌های اعضا؛ ارسال بسته یک صورتحساب واحد با فیلد
/// <c>inp = AggregatePattern</c> برای سامانه می‌فرستد.
/// </para>
/// </summary>
public class MoadianAggregateBatch : ICompanyOwned
{
    public int Id { get; set; }
    public int? CompanyId { get; set; }
    public int? CpInfoId { get; set; }

    /// <summary>روز تجمیع (میلادی؛ نمایش شمسی).</summary>
    public DateTime BatchDate { get; set; }

    /// <summary>کد الگوی صورتحساب تجمیعی (فیلد inp) که لحظهٔ بستن از تنظیمات گرفته می‌شود.</summary>
    public int? PatternCode { get; set; }

    /// <summary>Open | Closed | Sending | Sent | Failed | Cancelled</summary>
    [MaxLength(16)] public string Status { get; set; } = MoadianBatchStatus.Open;

    /// <summary>تعداد اسناد فروشگاهی عضو بسته.</summary>
    public int RowCount { get; set; }

    /// <summary>تعداد ردیف‌های تجمیعی (پس از گروه‌بندی).</summary>
    public int LineCount { get; set; }

    /// <summary>جمع مبلغ قابل پرداخت بسته (ریال).</summary>
    public decimal TotalAmount { get; set; }

    /// <summary>ردیف‌های تجمیعی ساخته‌شده (JSON) — برای بازسازی و ارسال بدون محاسبهٔ دوباره.</summary>
    public string? LinesJson { get; set; }

    /// <summary>رکورد صورتحساب مؤدیان که برای این بسته ساخته شد.</summary>
    public int? MoadianInvoiceId { get; set; }

    [MaxLength(32)] public string? TaxId { get; set; }
    [MaxLength(64)] public string? ReferenceId { get; set; }

    public int Attempts { get; set; }
    [MaxLength(1000)] public string? LastError { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? ClosedAt { get; set; }
    public DateTime? SentAt { get; set; }
}

/// <summary>وضعیت‌های بستهٔ تجمیعی (رشته‌ای تا افزودن وضعیت تازه مهاجرت نخواهد).</summary>
public static class MoadianBatchStatus
{
    public const string Open = "Open";
    public const string Closed = "Closed";
    public const string Sending = "Sending";
    public const string Sent = "Sent";
    public const string Failed = "Failed";
    public const string Cancelled = "Cancelled";
}
