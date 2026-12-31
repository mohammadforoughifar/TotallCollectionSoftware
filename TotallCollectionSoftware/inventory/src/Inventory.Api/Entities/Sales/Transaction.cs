using System.ComponentModel.DataAnnotations;
using Inventory.Shared;
namespace Inventory.Api.Data;

/// <summary>سند انبار (خرید / فروش / اصلاح موجودی)</summary>
public class Transaction : ICompanyOwned
{
    public int Id { get; set; }

    /// <summary>شرکت مالک رکورد — دادهٔ هر شرکت مستقل نگه‌داری می‌شود (فیلتر خودکار).</summary>
    public int? CompanyId { get; set; }
    [MaxLength(30)]
    public string Number { get; set; } = "";

    public TransactionType Type { get; set; }
    public DateTime Date { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }

    public int WarehouseId { get; set; }
    public int? PartyId { get; set; }

    /// <summary>معرف (بازاریاب) سند فروش</summary>
    public int? ReferrerId { get; set; }

    /// <summary>نرخ توافق‌شده هنگام ثبت؛ null در اسناد قدیمی یعنی سابقه نرخ موجود نیست.</summary>
    public decimal? ReferrerGoodsPercentSnapshot { get; set; }
    public decimal? ReferrerServicePercentSnapshot { get; set; }

    /// <summary>پورسانت این سند دستی وارد شده است (به‌جای محاسبهٔ درصدی معرف).</summary>
    public bool CommissionIsManual { get; set; }

    /// <summary>مبلغ دستیِ ثبت‌شده (پیش از محدودسازی به سود فاکتور).</summary>
    public decimal? CommissionOverrideAmount { get; set; }

    public decimal Amount { get; set; }

    // ---------- پرداخت (فقط فروش) ----------

    /// <summary>روش پرداخت: نقدی / نسیه / چک / اقساطی</summary>
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;

    /// <summary>نوع دریافت نقدی (نقد/کارت‌خوان/کارت به کارت) — برای نقدی یا بخش نقدی پرداخت ترکیبی</summary>
    public CashType? CashType { get; set; }

    [MaxLength(100)]
    public string? CashTrackingNumber { get; set; }

    /// <summary>پیش‌دریافت نقدی در پرداخت ترکیبی (نسیه/چک/اقساط + مقداری نقد)</summary>
    public decimal CashAmount { get; set; }

    /// <summary>گردش نقدی این فاکتور از ابتدا در دفتر مستقل فروشگاه ثبت می‌شود؛ فاکتورهای قدیمی خودکار بازسازی نمی‌شوند.</summary>
    public bool ShopCashLedgerEnabled { get; set; }

    /// <summary>حساب بانکی / صندوق انتخابی برای تسویه</summary>
    public int? TrsAccountId { get; set; }
    public TrsAccount? TrsAccount { get; set; }

    /// <summary>تاریخ سررسید — برای نسیه</summary>
    public DateTime? DueDate { get; set; }

    /// <summary>مبلغ تسویه‌شده تاکنون (نسیه/اقساط)</summary>
    public decimal SettledAmount { get; set; }

    // Ordinary shop returns keep the invoice immutable. Charged sales retain their dedicated ledger.
    public int? ReturnOfOrderId { get; set; }
    public Guid? ReturnOperationId { get; set; }
    /// <summary>ماندهٔ فاکتور پس از همین برگشت؛ تسویه‌های بعدی این سابقه را تغییر نمی‌دهند.</summary>
    public decimal? ReturnBalanceAfter { get; set; }
    [MaxLength(120)] public string? ReturnedBy { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    /// <summary>
    /// وضعیت ارسال این سند به سامانهٔ مؤدیان (آینهٔ MoadianOutbox.Status برای نمایش سریع در فهرست).
    /// null یعنی این سند وارد چرخهٔ مؤدیان نشده است.
    /// </summary>
    [MaxLength(24)] public string? MoadianStatus { get; set; }

    /// <summary>شناسهٔ صورتحساب مؤدیان که از این سند ساخته شد.</summary>
    public int? MoadianInvoiceId { get; set; }

    // ---------- تحویل فاکتور به مشتری ----------
    // فاکتورهای قدیمی (قبل از این قابلیت) تحویل‌شده محسوب می‌شوند، چون در عمل تحویل
    // داده شده‌اند؛ تنها اسنادی که بعداً تحویل گرفته شوند زمان و امضای تحویل دارند.

    /// <summary>آیا کالای این فاکتور به مشتری تحویل داده شده است؟</summary>
    public bool Delivered { get; set; } = true;

    /// <summary>تاریخ و ساعت تحویل (تنها برای اسنادی که بعد از این قابلیت تحویل گرفته‌اند).</summary>
    public DateTime? DeliveredAt { get; set; }

    /// <summary>نام تحویل‌گیرنده (در صورت ثبت دستی).</summary>
    [MaxLength(200)] public string? DeliveryReceiverName { get; set; }

    /// <summary>توضیح تحویل؛ مثلاً «تحویل در محل کارگاه».</summary>
    [MaxLength(500)] public string? DeliveryNote { get; set; }

    /// <summary>امضای الکترونیکی مشتری هنگام تحویل (data-url تصویر PNG/JPEG).</summary>
    public string? DeliverySignatureDataUrl { get; set; }

    /// <summary>نام صاحب امضای تحویل.</summary>
    [MaxLength(200)] public string? DeliverySignatureSignerName { get; set; }

    /// <summary>snapshot اطلاعات تحویل در لحظهٔ امضا (برای اثبات، بدون وابستگی به تغییرات بعدی).</summary>
    public string? DeliverySignatureDeviceSummary { get; set; }

    /// <summary>زمان ثبت امضای تحویل.</summary>
    public DateTime? DeliverySignatureSignedAt { get; set; }

    public List<TransactionLine> Lines { get; set; } = new();
    public List<Cheque> Cheques { get; set; } = new();
    public List<InstallmentLine> Installments { get; set; } = new();
}