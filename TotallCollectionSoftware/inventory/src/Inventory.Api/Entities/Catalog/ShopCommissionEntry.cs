using System.ComponentModel.DataAnnotations;
using Inventory.Shared;
using Inventory.Shared.Dtos;

namespace Inventory.Api.Data;

/// <summary>
/// سطر دفتر پورسانت معرف‌های فروشگاه.
/// <para>
/// چرا جدول مستقل؟ پورسانت پیش از این هر بار از «سود سطرها بر مبنای FIFO» بازمحاسبه می‌شد؛
/// یعنی با هر خرید تازه، بهای تمام‌شدهٔ فروش‌های قدیمی عوض می‌شد و ماندهٔ معرف در دفترهای
/// قبلی جابه‌جا می‌شد. این دفتر پورسانت را در لحظهٔ ثبت فروش با نرخ و سود همان روز
/// <b>قفل</b> می‌کند و پرداخت‌ها را تجمیعی از همین مانده کسر می‌کند.
/// </para>
/// <para>
/// قاعدهٔ علامت: <see cref="Amount"/> همیشه علامت‌دار ذخیره می‌شود —
/// پورسانت مثبت، پرداخت منفی، معکوسِ پرداخت مثبت و معکوسِ پورسانت منفی.
/// بنابراین ماندهٔ هر معرف برابر «جمع Amount» است و هیچ محاسبهٔ اضافه‌ای لازم نیست.
/// </para>
/// </summary>
public class ShopCommissionEntry : ICompanyOwned
{
    public int Id { get; set; }

    /// <summary>شرکت مالک رکورد — فیلتر خودکار شرکت فعال.</summary>
    public int? CompanyId { get; set; }

    public int ReferrerId { get; set; }

    /// <summary>
    /// کاربر ویزیتور طرف حساب این سطر. مقدار دار = پورسانت ویزیتور (ReferrerId صفر است).
    /// null = پورسانت معرف. ویزیتور و معرف در یک دفتر ثبت می‌شوند ولی گزارش‌های معرف فقط سطرهای null را می‌خوانند.
    /// </summary>
    public int? VisitorUserId { get; set; }

    public CommissionEntryKind Kind { get; set; } = CommissionEntryKind.Accrual;

    /// <summary>مبلغ علامت‌دار سطر (مثبت = افزایش مانده، منفی = کاهش مانده).</summary>
    public decimal Amount { get; set; }

    /// <summary>تاریخ اثر سطر: تاریخ فاکتور برای پورسانت، تاریخ سند برای پرداخت.</summary>
    public DateTime Date { get; set; }

    // ---------- مبنای پورسانت ----------

    /// <summary>فاکتور فروشی که این پورسانت از آن آمده است.</summary>
    public int? TransactionId { get; set; }

    [MaxLength(30)] public string? TransactionNumber { get; set; }

    /// <summary>سند پرداختی که این سطر (یا معکوسش) به آن مربوط است.</summary>
    public int? PaymentId { get; set; }

    [MaxLength(30)] public string? PaymentNumber { get; set; }

    /// <summary>مبنای محاسبه: سود مثبت سطرهای کالا یا مبلغ پس از تخفیف سطرهای خدمات.</summary>
    public decimal BaseAmount { get; set; }

    public decimal GoodsPercent { get; set; }
    public decimal ServicePercent { get; set; }

    public decimal GoodsCommission { get; set; }
    public decimal ServiceCommission { get; set; }

    /// <summary>کل پورسانت فاکتور از سطرهای خدماتی آمده است.</summary>
    public bool IsService { get; set; }

    [MaxLength(400)] public string? Description { get; set; }

    /// <summary>کلید یکتای عملیات (ایمنی ثبت تکراری).</summary>
    public Guid OperationId { get; set; }

    // ---------- سند حسابداری تعهد ----------

    /// <summary>سند حسابداری تعهد این پورسانت (هزینه / بدهی پورسانت) — اگر حساب‌ها تنظیم شده باشند.</summary>
    public int? AccVoucherId { get; set; }

    /// <summary>سند معکوس تعهد هنگام ابطال پورسانت.</summary>
    public int? ReversalAccVoucherId { get; set; }

    // ---------- ابطال/معکوس ----------

    /// <summary>سطر اصلی که این سطر معکوس آن است.</summary>
    public int? ReversalOfId { get; set; }

    public DateTime? ReversalDate { get; set; }
    public DateTime? ReversedAt { get; set; }

    [MaxLength(120)] public string? ReversedBy { get; set; }

    [MaxLength(300)] public string? ReversalReason { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    [MaxLength(120)] public string? CreatedBy { get; set; }
}
