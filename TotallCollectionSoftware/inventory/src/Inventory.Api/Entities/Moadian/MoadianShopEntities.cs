using System.ComponentModel.DataAnnotations;
using Inventory.Shared;

namespace Inventory.Api.Data;

/// <summary>
/// تنظیمات اتصال «فروشگاهی ← مؤدیان» به‌ازای هر شرکت.
/// یک ردیف برای هر شرکت؛ نبودِ ردیف یعنی «ارسال خودکار خاموش».
/// </summary>
public class MoadianSettings : ICompanyOwned
{
    public int Id { get; set; }
    public int? CompanyId { get; set; }

    /// <summary>سوئیچ اصلی شرکت: تا روشن نشود هیچ فاکتور فروشی وارد صف نمی‌شود. پیش‌فرض روشن (تصمیم کارفرما).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>فقط فاکتورهای از این تاریخ به بعد ارسال می‌شوند (تصمیم کارفرما: از امروز به بعد).</summary>
    public DateTime? CutoverDate { get; set; }

    /// <summary>PerInvoice | Aggregate — پیش‌فرض حالت ارسال؛ کاربر در هر فاکتور می‌تواند عوض کند.</summary>
    [MaxLength(16)] public string DefaultMode { get; set; } = "PerInvoice";

    /// <summary>الگوی صورتحساب (تصمیم کارفرما: الگوی اول = ۱).</summary>
    public int InvoicePattern { get; set; } = 1;

    /// <summary>الگوی صورتحساب تجمیعی — فقط اگر کارپوشه الگوی دیگری الزام کند.</summary>
    public int? AggregatePattern { get; set; }

    /// <summary>شناسهٔ عمومی خدمات برای خدمات بدون شناسهٔ کالا.</summary>
    [MaxLength(20)] public string? GenericServiceCode { get; set; }

    /// <summary>ساعت بستن بستهٔ تجمیعی روزانه (۰ تا ۲۳).</summary>
    public int BatchCloseHour { get; set; } = 23;

    // ---------- فاز ۳: ارسال واقعی ----------

    /// <summary>
    /// سوئیچ ارسال واقعی به مؤدیان. پیش‌فرض <b>خاموش</b> است و تا مدیر آن را روشن نکند
    /// هیچ سندی (حتی با دکمهٔ ارسال دستی) به سامانه فرستاده نمی‌شود.
    /// </summary>
    public bool SenderEnabled { get; set; }

    /// <summary>حداکثر تلاش ارسال یک سند پیش از «ناموفق قطعی» شدن.</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>فاصلهٔ بررسی صف توسط ارسال‌کنندهٔ پس‌زمینه (ثانیه).</summary>
    public int SendIntervalSeconds { get; set; } = 120;

    /// <summary>اگر قلم اطلاعات پایهٔ مؤدیان برای کالا نبود، خودکار ساخته شود.</summary>
    public bool AutoCreateTaxGoods { get; set; } = true;

    // ---------- فاز ۵: استعلام وضعیت ----------

    /// <summary>استعلام دوره‌ای وضعیت اسناد ارسال‌شده از کارپوشه (فقط خواندن).</summary>
    public bool InquiryEnabled { get; set; } = true;

    /// <summary>فاصلهٔ استعلام (دقیقه).</summary>
    public int InquiryIntervalMinutes { get; set; } = 60;

    // ---------- فاز ۶: کنترل ارسال و الزام اطلاعات کالا ----------

    /// <summary>
    /// حالت ارسال: <c>Auto</c> = بعد از ثبت فاکتور خودکار به مؤدیان می‌رود؛
    /// <c>Manual</c> = هیچ سندی خودبه‌خود نمی‌رود و کاربر با دکمهٔ «ارسال» آن را می‌فرستد.
    /// </summary>
    [MaxLength(16)] public string SendMode { get; set; } = "Auto";

    /// <summary>
    /// اگر شرکت به مؤدیان وصل است، ثبت کالا بدون «شناسهٔ کالا/خدمت» و «کد واحد سنجش» پذیرفته نشود.
    /// پیش‌فرض روشن؛ برای واردکردن انبوه کالاهای قدیمی می‌توان موقتاً خاموشش کرد.
    /// </summary>
    public bool EnforceProductMoadianFields { get; set; } = true;

    /// <summary>
    /// الزام «مشخصات مؤدیانی طرف حساب» (نوع شخص، شناسهٔ ملی، شمارهٔ اقتصادی) هنگام ثبت مشتری.
    /// پیش‌فرض روشن است؛ فقط وقتی شرکت به مؤدیان وصل باشد اعمال می‌شود.
    /// </summary>
    public bool EnforcePartyMoadianFields { get; set; } = true;

    /// <summary>
    /// نوع صورتحساب برای «فروش خرد» (خریدار بدون شناسهٔ اقتصادی/ملی):
    /// ۱ = نوع اول (شناسهٔ خریدار الزامی است؛ نبودش خطا می‌شود — رفتار پیش‌فرض)
    /// ۲ = نوع دوم بدون افشای اطلاعات خریدار (فقط با تسویهٔ نقدی مجاز است)
    /// </summary>
    public int RetailInvoicePattern { get; set; } = 1;

    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}

/// <summary>
/// صف ارسال فاکتورهای فروشگاهی به مؤدیان (الگوی Outbox).
/// ثبت در همین تراکنشِ ثبت فاکتور انجام می‌شود و ارسال در پس‌زمینه انجام می‌گیرد،
/// تا قطعی اینترنت/سامانه هرگز ثبت فروش را نشکند.
/// </summary>
public class MoadianOutbox : ICompanyOwned
{
    public long Id { get; set; }
    public int? CompanyId { get; set; }

    /// <summary>خدمات‌دهندهٔ مؤدیانِ همان شرکت (CpInfo).</summary>
    public int? CpInfoId { get; set; }

    /// <summary>ShopSale | ShopSaleReturn</summary>
    [MaxLength(24)] public string SourceType { get; set; } = "";

    /// <summary>شناسهٔ سند در فروشگاهی (Transactions.Id).</summary>
    public int SourceId { get; set; }

    /// <summary>Issue | Corrective | Cancel</summary>
    [MaxLength(16)] public string Operation { get; set; } = "Issue";

    /// <summary>PerInvoice | Aggregate — انتخاب کاربر برای همین سند.</summary>
    [MaxLength(16)] public string SubmissionMode { get; set; } = "PerInvoice";

    /// <summary>
    /// Pending | AwaitingAggregate | Sending | Sent | NeedsFix | Failed | Cancelled |
    /// Disabled | SkippedBeforeCutover
    /// </summary>
    [MaxLength(24)] public string Status { get; set; } = "Pending";

    public int Attempts { get; set; }
    public DateTime? NextAttemptAt { get; set; }

    [MaxLength(1000)] public string? LastError { get; set; }

    /// <summary>شناسهٔ برگشتی سامانهٔ مؤدیان.</summary>
    [MaxLength(64)] public string? ReferenceId { get; set; }

    /// <summary>شناسهٔ یکتای صورتحساب (taxid) که به سامانه رفت.</summary>
    [MaxLength(32)] public string? TaxId { get; set; }

    /// <summary>
    /// رکورد صورتحساب مؤدیان (Invoices.Id) که برای همین سند فروشگاهی ساخته/استفاده شد.
    /// پیوند صف با ماژول مؤدیان تا استعلام وضعیت و فهرست دستی هم‌گام بمانند.
    /// </summary>
    public int? MoadianInvoiceId { get; set; }

    /// <summary>سند با «شناسهٔ عمومی خدمات» ارسال شده — برای ردیابی در گزارش مالیاتی.</summary>
    public bool UsedGenericServiceCode { get; set; }

    /// <summary>تعداد ایرادهای اعتبارسنجیِ آخرین ساخت payload (فاز ۲).</summary>
    public int IssueCount { get; set; }

    /// <summary>مبلغ کل صورتحساب پیشنهادی (ریال) — برای نمایش در فهرست صف بدون ساخت دوبارهٔ payload.</summary>
    public decimal? InvoiceAmount { get; set; }

    [MaxLength(200)] public string? BuyerName { get; set; }

    /// <summary>payload آمادهٔ ارسال (JSON) که آخرین اعتبارسنجی ساخت — فاز ۳ همین را می‌فرستد.</summary>
    public string? PayloadJson { get; set; }

    /// <summary>زمان آخرین ساخت/اعتبارسنجی payload.</summary>
    public DateTime? RefreshedAt { get; set; }

    /// <summary>زمان آخرین تلاش ارسال به مؤدیان.</summary>
    public DateTime? LastAttemptAt { get; set; }

    /// <summary>بستهٔ تجمیعی که این سند عضو آن است (فاز ۴).</summary>
    public int? AggregateBatchId { get; set; }

    /// <summary>شناسهٔ مالیاتی صورتحساب مرجع (برای برگشت از فروش/اصلاحی).</summary>
    [MaxLength(32)] public string? ReferenceTaxId { get; set; }

    // ---------- فاز ۵: وضعیت برگشتی سامانه ----------

    /// <summary>وضعیت خام برگشتی سامانه: SUCCESS | PENDING | IN_PROGRESS | SYSTEM_CONFIRM | REJECT | FAILED</summary>
    [MaxLength(32)] public string? ProviderStatus { get; set; }

    /// <summary>کد وضعیت محلی معادل (۲ در انتظار بررسی، ۴ در انتظار واکنش، ۵ خطا، ۷ تأیید، ۸ رد).</summary>
    [MaxLength(8)] public string? ProviderStatusCode { get; set; }

    public DateTime? InquiredAt { get; set; }
    public int InquiryAttempts { get; set; }

    /// <summary>
    /// این سند منتظر تصمیم کاربر است و ارسال‌کنندهٔ پس‌زمینه آن را برنمی‌دارد
    /// (حالت ارسال «با دکمه»). با فشردن «ارسال» خودکار پایین می‌آید.
    /// </summary>
    public bool ManualSend { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? SentAt { get; set; }
}
