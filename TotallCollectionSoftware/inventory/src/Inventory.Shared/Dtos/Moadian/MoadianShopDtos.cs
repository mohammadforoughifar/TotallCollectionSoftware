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

    /// <summary>
    /// نوع صورتحساب فروش خرد (خریدار بدون شناسه): ۱ = نوع اول (الزام شناسه)، ۲ = نوع دوم بدون افشای خریدار (نقدی).
    /// </summary>
    public int RetailInvoicePattern { get; set; } = 1;

    public int? AggregatePattern { get; set; }

    /// <summary>شناسهٔ عمومی خدمات برای خدمات بدون شناسهٔ کالا/خدمت.</summary>
    public string? GenericServiceCode { get; set; }

    /// <summary>ساعت بستن بستهٔ تجمیعی روزانه (۰ تا ۲۳).</summary>
    public int BatchCloseHour { get; set; } = 23;

    // ---------- فاز ۳: ارسال واقعی ----------

    /// <summary>سوئیچ ارسال واقعی؛ پیش‌فرض خاموش تا هیچ چیزی بی‌اجازه به مؤدیان نرود.</summary>
    public bool SenderEnabled { get; set; }

    /// <summary>حداکثر تلاش ارسال پیش از «ناموفق قطعی».</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>فاصلهٔ چرخهٔ ارسال‌کنندهٔ پس‌زمینه (ثانیه؛ ۳۰ تا ۱۸۰۰).</summary>
    public int SendIntervalSeconds { get; set; } = 120;

    /// <summary>ساخت خودکار قلم اطلاعات پایهٔ مؤدیان برای کالاهای نگاشت‌نشده.</summary>
    public bool AutoCreateTaxGoods { get; set; } = true;

    /// <summary>استعلام دوره‌ای وضعیت از کارپوشه (فقط خواندن).</summary>
    public bool InquiryEnabled { get; set; } = true;

    /// <summary>فاصلهٔ استعلام (دقیقه).</summary>
    public int InquiryIntervalMinutes { get; set; } = 60;

    /// <summary>Auto = ارسال خودکار بعد از ثبت فاکتور | Manual = فقط با دکمهٔ کاربر.</summary>
    public string SendMode { get; set; } = "Auto";

    /// <summary>ثبت کالا بدون شناسهٔ کالا/خدمت و کد واحد سنجش مؤدیان ممنوع باشد.</summary>
    public bool EnforceProductMoadianFields { get; set; } = true;

    /// <summary>الزام مشخصات مؤدیانی طرف حساب (نوع شخص، شناسهٔ ملی، شمارهٔ اقتصادی) هنگام ثبت مشتری.</summary>
    public bool EnforcePartyMoadianFields { get; set; } = true;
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

    /// <summary>آیا ارسال‌کنندهٔ پس‌زمینه برای این شرکت روشن است؟</summary>
    public bool SenderActive { get; set; }

    /// <summary>تعداد اسناد ارسال‌شده در ۲۴ ساعت گذشته.</summary>
    public int SentLast24h { get; set; }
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

// ============================================================
// فاز ۲ — پیش‌نمایش صورتحساب، اعتبارسنجی و نگاشت
// ============================================================

/// <summary>یک ایراد/هشدار اعتبارسنجی پیش از ارسال به مؤدیان.</summary>
public class MoadianValidationIssue
{
    /// <summary>کد ماشینی ایراد (برای گروه‌بندی و تست خودکار).</summary>
    public string Code { get; set; } = "";
    /// <summary>Error = مانع ارسال | Warning = ارسال ممکن است ولی باید دیده شود.</summary>
    public string Severity { get; set; } = "Error";
    public string Message { get; set; } = "";
    public int? LineNumber { get; set; }
    public int? ProductId { get; set; }
    public bool IsError => Severity == "Error";
}

/// <summary>یک ردیف صورتحساب پیشنهادی — با همان صورتحساب‌بندی مؤدیان.</summary>
public class MoadianDraftLine
{
    public int LineId { get; set; }
    public int ProductId { get; set; }
    /// <summary>قلم اطلاعات پایهٔ مؤدیان؛ اگر خالی باشد ارسال‌کننده در صورت اجازهٔ تنظیمات آن را می‌سازد.</summary>
    public int? GoodsOrServiceId { get; set; }
    public string? Irc { get; set; }
    public string Name { get; set; } = "";
    public string? UnitCode { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal BeforeDiscount { get; set; }
    public decimal Discount { get; set; }
    public decimal AfterDiscount { get; set; }
    public decimal VatRate { get; set; }
    public decimal VatAmount { get; set; }
    public decimal Total { get; set; }
    public bool UsedGenericServiceCode { get; set; }
}

/// <summary>صورتحساب پیشنهادی که از سند فروشگاهی ساخته می‌شود (فاز ۲).</summary>
public class MoadianDraftInvoice
{
    public int TransactionId { get; set; }
    public string? ShopNumber { get; set; }
    public DateTime Date { get; set; }
    public string Subject { get; set; } = "فروش";
    public int? CpInfoId { get; set; }
    public string? CpInfoName { get; set; }
    public string? SellerEconomicCode { get; set; }
    public string? FiscalYearTitle { get; set; }
    public int? NumberInvoice { get; set; }
    public int? CustomerId { get; set; }
    public string? BuyerName { get; set; }
    public string? BuyerEconomicCode { get; set; }
    public string? BuyerNationalId { get; set; }
    public string? BuyerPersonType { get; set; }
    public string? BuyerPostalCode { get; set; }
    /// <summary>کد inty — ۱ = الگوی اول (با افشای خریدار).</summary>
    public int InvoiceType { get; set; } = 1;
    public string PaymentType { get; set; } = "نقدی";
    /// <summary>کد setm مؤدیان: ۱ نقدی، ۲ نسیه، ۳ نقدی و غیرنقدی.</summary>
    public int SettlementType { get; set; } = 1;
    public string? Description { get; set; }
    public string SubmissionMode { get; set; } = "PerInvoice";

    public List<MoadianDraftLine> Lines { get; set; } = new();
    public decimal TotalBeforeDiscount { get; set; }
    public decimal TotalDiscount { get; set; }
    public decimal TotalAfterDiscount { get; set; }
    public decimal TotalVat { get; set; }
    public decimal TotalPayable { get; set; }

    /// <summary>مبلغ سند در دفتر فروشگاهی — برای مقایسهٔ حسابرسی.</summary>
    public decimal ShopAmount { get; set; }

    public bool IsReady { get; set; }
    public bool UsedGenericServiceCode { get; set; }
    /// <summary>بیش از ۱۲ روز از تاریخ سند گذشته → نیازمند قاعدهٔ ماده ۹.</summary>
    public bool NeedsArticle9 { get; set; }
    public List<MoadianValidationIssue> Issues { get; set; } = new();
}

/// <summary>یک ردیف فهرست صف (بدون payload، برای صفحهٔ صف).</summary>
public class MoadianQueueRowDto
{
    public long Id { get; set; }
    public int SourceId { get; set; }
    public string SourceType { get; set; } = "";
    public string Operation { get; set; } = "";
    public string SubmissionMode { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? RefreshedAt { get; set; }
    public string? ShopNumber { get; set; }
    public DateTime? DocumentDate { get; set; }
    public string? BuyerName { get; set; }
    public decimal? InvoiceAmount { get; set; }
    public int IssueCount { get; set; }
    public string? LastError { get; set; }

    // ---------- فاز ۵ ----------
    public DateTime? SentAt { get; set; }
    public DateTime? InquiredAt { get; set; }
    /// <summary>وضعیت خام سامانهٔ مؤدیان (SUCCESS/PENDING/IN_PROGRESS/REJECT/FAILED/SYSTEM_CONFIRM).</summary>
    public string? ProviderStatus { get; set; }
    public string? ProviderStatusCode { get; set; }
    public string? ReferenceId { get; set; }
    /// <summary>منتظر فشردن دکمهٔ «ارسال» توسط کاربر (حالت ارسال دستی).</summary>
    public bool ManualSend { get; set; }
}

/// <summary>یک کالای فروشگاهی با وضعیت نگاشتش به مؤدیان.</summary>
public class MoadianGoodsMapRowDto
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public string? ProductUnit { get; set; }
    public bool IsService { get; set; }
    public int? GoodsOrServiceId { get; set; }
    public string? IrcCode { get; set; }
    public string? UnitCode { get; set; }
    public string? TaxName { get; set; }
    /// <summary>map | product | goods | generic | none</summary>
    public string IrcSource { get; set; } = "none";
    public string UnitSource { get; set; } = "none";
    public bool IsReady => IrcSource is not "none" && UnitSource is not "none";
}

/// <summary>یک طرف حساب فروشگاهی با وضعیت نگاشتش به مشتری مؤدیان.</summary>
public class MoadianPartyMapRowDto
{
    public int PartyId { get; set; }
    public string PartyName { get; set; } = "";
    public string? Phone { get; set; }
    public int? CustomerId { get; set; }
    public string? EconomicCode { get; set; }
    public string? NationalId { get; set; }
    public string? PersonType { get; set; }
    public string? PostalCode { get; set; }
    /// <summary>map | party | customer | none</summary>
    public string NationalIdSource { get; set; } = "none";
    public bool IsReady { get; set; }
}

/// <summary>ورودی ذخیرهٔ نگاشت کالا.</summary>
public class MoadianGoodsMapInput
{
    public int ProductId { get; set; }
    public int? GoodsOrServiceId { get; set; }
    public string? IrcCode { get; set; }
    public string? UnitCode { get; set; }
    public string? TaxName { get; set; }
}

/// <summary>ورودی ذخیرهٔ نگاشت طرف حساب.</summary>
public class MoadianPartyMapInput
{
    public int PartyId { get; set; }
    public int? CustomerId { get; set; }
    public string? EconomicCode { get; set; }
    public string? NationalId { get; set; }
    public string? PersonType { get; set; }
    public string? PostalCode { get; set; }
    public string? TaxAddress { get; set; }
}

/// <summary>گزینه‌های اطلاعات پایهٔ مؤدیان برای کشویی‌های نگاشت.</summary>
public class MoadianShopLookupsDto
{
    public List<MoadianLookupItem> Goods { get; set; } = new();
    public List<MoadianLookupItem> Customers { get; set; } = new();
    public List<MoadianLookupItem> Units { get; set; } = new();
}

public class MoadianLookupItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Code { get; set; }
    public string? Extra { get; set; }
}

/// <summary>نتیجهٔ «پیوند خودکار» نگاشت‌ها.</summary>
public class MoadianAutoLinkResultDto
{
    public int GoodsLinked { get; set; }
    public int PartiesLinked { get; set; }
    public int GoodsUnmatched { get; set; }
    public int PartiesUnmatched { get; set; }
    public string Message { get; set; } = "";
}

// ============================================================
// فاز ۴ — صورتحساب تجمیعی روزانه
// ============================================================

/// <summary>یک بستهٔ تجمیعی در فهرست.</summary>
public class MoadianBatchRowDto
{
    public int Id { get; set; }
    public DateTime BatchDate { get; set; }
    /// <summary>Open | Closed | Sending | Sent | Failed | Cancelled</summary>
    public string Status { get; set; } = "Open";
    public int? PatternCode { get; set; }
    public int RowCount { get; set; }
    public int LineCount { get; set; }
    public decimal TotalAmount { get; set; }
    public string? TaxId { get; set; }
    public string? ReferenceId { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime? ClosedAt { get; set; }
    public DateTime? SentAt { get; set; }
}

/// <summary>جزئیات بستهٔ تجمیعی: ردیف‌های گروه‌بندی‌شده + اسناد عضو + ایرادها.</summary>
public class MoadianBatchDetailDto
{
    public MoadianBatchRowDto Batch { get; set; } = new();
    public List<MoadianDraftLine> Lines { get; set; } = new();
    public List<int> MemberSourceIds { get; set; } = new();
    public List<MoadianValidationIssue> Issues { get; set; } = new();
    public decimal MembersShopTotal { get; set; }
}

// ============================================================
// وضعیت اتصال پل فروشگاهی ← مؤدیان (فاز ۶)
// ============================================================

/// <summary>
/// «چه چیزی از ماژول مؤدیان می‌آید و چه چیزی از فروشگاهی» — یک نگاه، همهٔ پیش‌نیازها.
/// <para>
/// اتصال، حافظهٔ مالیاتی، کلید و سال مالی فقط در ماژول مؤدیان پر می‌شوند و این‌جا فقط
/// خوانده می‌شوند. کالا، واحد سنجش و مشتریان از خود فروشگاهی خوانده می‌شوند و در
/// «نقشهٔ نگاشت» به اطلاعات پایهٔ مؤدیان وصل می‌شوند.
/// </para>
/// </summary>
public class MoadianShopLinkStatusDto
{
    // ---------- از ماژول مؤدیان (فقط خواندنی) ----------
    public bool HasCpInfo { get; set; }
    public string? CpInfoName { get; set; }
    public string? EconomicNumber { get; set; }
    public string? NationalId { get; set; }

    public bool HasConnection { get; set; }
    /// <summary>شناسهٔ حافظهٔ مالیاتی با پوشاندن ارقام میانی (برای نمایش امن).</summary>
    public string? TaxMemoryIdMasked { get; set; }
    public string? WebServiceAddress { get; set; }
    public bool HasPrivateKeyFile { get; set; }
    public string? PrivateKeyPath { get; set; }

    public bool HasFiscalYear { get; set; }
    public string? FiscalYearTitle { get; set; }
    public DateTime? FiscalYearStart { get; set; }
    public DateTime? FiscalYearEnd { get; set; }

    /// <summary>تعداد اقلام اطلاعات پایهٔ مؤدیان برای همین خدمات‌دهنده.</summary>
    public int TaxGoodsCount { get; set; }
    public int TaxUnitsCount { get; set; }
    public int TaxCustomersCount { get; set; }

    // ---------- از فروشگاهی ----------
    public int ShopGoodsCount { get; set; }
    public int ShopPartiesCount { get; set; }
    public int ShopGoodsMapped { get; set; }
    public int ShopPartiesMapped { get; set; }

    /// <summary>آیا همهٔ پیش‌نیازهای سمت مؤدیان برقرار است؟</summary>
    public bool IsReady => HasCpInfo && HasConnection && HasPrivateKeyFile && HasFiscalYear;
}

// ============================================================
// فاز ۵ — تطبیق مالیاتی و سلامت صف
// ============================================================

/// <summary>یک سند فروش در گزارش تطبیق.</summary>
public class MoadianReconciliationRowDto
{
    public int TransactionId { get; set; }
    public string? Number { get; set; }
    public DateTime Date { get; set; }
    public string? BuyerName { get; set; }
    public decimal Amount { get; set; }
    /// <summary>وضعیت صف؛ null یعنی این سند هیچ رکورد صفی ندارد.</summary>
    public string? QueueStatus { get; set; }
    public string? ProviderStatus { get; set; }
    public string? ProviderStatusCode { get; set; }
    public string? ReferenceId { get; set; }
    public string? Reason { get; set; }
    public bool IsSent => QueueStatus == "Sent";
}

/// <summary>گزارش تطبیق: چه فروشی به مؤدیان رفته و چه چیزی نرفته.</summary>
public class MoadianReconciliationReportDto
{
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public int TotalCount { get; set; }
    public decimal TotalAmount { get; set; }
    public int SentCount { get; set; }
    public decimal SentAmount { get; set; }
    public int UnsentCount { get; set; }
    public decimal UnsentAmount { get; set; }
    public Dictionary<string, int> CountByStatus { get; set; } = new();
    public Dictionary<string, decimal> AmountByStatus { get; set; } = new();
    public List<MoadianReconciliationRowDto> Rows { get; set; } = new();
}

/// <summary>سلامت صف و ارسال — برای پایش روزانهٔ مدیر.</summary>
public class MoadianShopHealthDto
{
    public bool SenderEnabled { get; set; }
    public bool InquiryEnabled { get; set; }
    public string? CpInfoName { get; set; }
    public bool HasConnection { get; set; }

    public int Pending { get; set; }
    public int AwaitingAggregate { get; set; }
    public int NeedsFix { get; set; }
    public int Failed { get; set; }
    public int Sent { get; set; }
    public int SentLast24h { get; set; }
    public int StuckSending { get; set; }
    /// <summary>اسنادی که منتظر فشردن دکمهٔ ارسال‌اند (حالت «با دکمه»).</summary>
    public int ManualPending { get; set; }

    public DateTime? OldestPendingAt { get; set; }
    public DateTime? LastSentAt { get; set; }
    public DateTime? LastInquiredAt { get; set; }

    public int RejectedByBuyer { get; set; }
    public int RejectedWithError { get; set; }
    public int Confirmed { get; set; }

    public int OpenBatches { get; set; }
    public DateTime? OldestOpenBatchDate { get; set; }
}

/// <summary>
/// یک «کد مؤدیان» برای انتخاب سریع در فرم کالا: کد واحد سنجش (mu) یا شناسهٔ کالا/خدمت (IRC).
/// </summary>
public class MoadianCodeLookupItem
{
    public int Id { get; set; }
    /// <summary>کد مؤدیان: برای واحد سنجش مثلاً 1627، برای کالا/خدمت شناسهٔ ۱۳ رقمی.</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>اطلاعات کمکی (مثلاً واحد سنجش قلم کالا).</summary>
    public string? Extra { get; set; }
}
