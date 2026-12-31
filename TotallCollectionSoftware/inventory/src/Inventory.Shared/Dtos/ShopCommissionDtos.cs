using System.Text.Json.Serialization;

namespace Inventory.Shared.Dtos;

// =====================================================================
// مدیریت پورسانت معرف‌های فروشگاه — قرارداد داده بین سرور و کلاینت
//
// قاعدهٔ اصلی: پورسانت «در لحظهٔ ثبت فروش» با نرخ همان روز قطعی و قفل
// می‌شود و دیگر از بهای تمام‌شدهٔ جاری (FIFO) بازمحاسبه نمی‌شود؛ بنابراین
// ماندهٔ معرف در طول زمان تکان نمی‌خورد. پرداخت‌ها به‌صورت «تجمیعی»
// (نه به تفکیک فاکتور) از همین مانده کسر می‌شوند.
// =====================================================================

/// <summary>نوع سطر دفتر پورسانت.</summary>
public enum CommissionEntryKind
{
    /// <summary>پورسانت یک فاکتور فروش — در لحظهٔ ثبت، قطعی می‌شود.</summary>
    Accrual = 0,

    /// <summary>پرداخت به معرف از صندوق/بانک.</summary>
    Payment = 1,

    /// <summary>سطر معکوس (ابطال پرداخت یا ابطال پورسانت با کاهش/حذف فاکتور).</summary>
    Reversal = 2,

    /// <summary>اصلاح دستی مانده (فقط مدیر مالی).</summary>
    Adjustment = 3
}

/// <summary>وضعیت سند پرداخت پورسانت.</summary>
public enum CommissionDocStatus
{
    /// <summary>ثبت‌شده — در مانده اثر دارد.</summary>
    Posted = 0,

    /// <summary>ابطال‌شده — سطر معکوس خورده و مانده را برمی‌گرداند؛ در گزارش‌ها می‌ماند.</summary>
    Reversed = 1
}

/// <summary>یک سطر دفتر پورسانت (پورسانت فاکتور، پرداخت، معکوس).</summary>
public class CommissionEntryDto
{
    public int Id { get; set; }
    public int ReferrerId { get; set; }
    public string ReferrerName { get; set; } = "";

    public CommissionEntryKind Kind { get; set; }
    /// <summary>عنوان فارسی نوع سطر (پر شده توسط سرور).</summary>
    public string KindTitle { get; set; } = "";

    /// <summary>مبلغ علامت‌دار: پورسانت مثبت، پرداخت منفی، معکوس پرداخت مثبت، معکوس پورسانت منفی.</summary>
    public decimal Amount { get; set; }

    public DateTime Date { get; set; }

    /// <summary>فاکتور فروش مبنای این پورسانت.</summary>
    public int? TransactionId { get; set; }
    public string? TransactionNumber { get; set; }
    public string? PartyName { get; set; }

    /// <summary>سند پرداخت مرتبط (برای سطر پرداخت و معکوس آن).</summary>
    public int? PaymentId { get; set; }
    public string? PaymentNumber { get; set; }

    /// <summary>مبنای محاسبهٔ پورسانت: سود کالا برای کالا، مبلغ پس از تخفیف برای خدمات.</summary>
    public decimal BaseAmount { get; set; }
    public decimal GoodsPercent { get; set; }
    public decimal ServicePercent { get; set; }

    public decimal GoodsCommission { get; set; }
    public decimal ServiceCommission { get; set; }

    /// <summary>پورسانت این سطر مربوط به خدمات است (برای ستون «خدمت» در گزارش).</summary>
    public bool IsService { get; set; }

    public string? Description { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>سند حسابداری تعهد این سطر (فاز ۳).</summary>
    public int? AccVoucherId { get; set; }
    public string? AccVoucherNumber { get; set; }
    /// <summary>سند معکوس تعهد (وقتی سطر معکوس می‌شود).</summary>
    public int? ReversalAccVoucherId { get; set; }
    public string? ReversalAccVoucherNumber { get; set; }

    /// <summary>این سطر خودش معکوس شده است.</summary>
    public DateTime? ReversalDate { get; set; }
    public string? ReversalReason { get; set; }

    [JsonIgnore] public bool IsReversed => ReversalDate.HasValue;
    [JsonIgnore] public decimal AbsAmount => Math.Abs(Amount);
}

/// <summary>یک ردیف گزارش: جمع‌بندی یک معرف در بازهٔ انتخابی.</summary>
public class CommissionSummaryRow
{
    public int ReferrerId { get; set; }
    public string ReferrerName { get; set; } = "";
    public string? Phone { get; set; }
    public string? CardNumber { get; set; }
    public string? Iban { get; set; }
    public bool IsActive { get; set; } = true;

    public decimal GoodsPercent { get; set; }
    public decimal ServicePercent { get; set; }

    /// <summary>تعداد فاکتورهای دارای پورسانت در بازه.</summary>
    public int InvoiceCount { get; set; }
    /// <summary>جمع مبلغ فاکتورهای پورسانت‌دار در بازه.</summary>
    public decimal SalesAmount { get; set; }

    public decimal GoodsCommission { get; set; }
    public decimal ServiceCommission { get; set; }
    /// <summary>جمع پورسانت قطعی‌شده در بازه (کالا + خدمت) — بدون کسر معکوس‌ها.</summary>
    public decimal Accrued { get; set; }
    /// <summary>جمع پرداخت‌های ثبت‌شده در بازه (منهای معکوس‌ها).</summary>
    public decimal Paid { get; set; }
    /// <summary>مانده در بازه = پورسانت − پرداخت.</summary>
    public decimal Balance { get; set; }

    /// <summary>ماندهٔ تجمعی از ابتدا تا پایان بازه (مبنای کنترل هنگام پرداخت).</summary>
    public decimal LifetimeBalance { get; set; }

    public int PaymentCount { get; set; }
    public DateTime? LastAccrualDate { get; set; }
    public DateTime? LastPaymentDate { get; set; }
}

/// <summary>کارت‌های بالای صفحه و مبنای کنترل پرداخت.</summary>
public class CommissionOverviewDto
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }

    public decimal Accrued { get; set; }
    public decimal Paid { get; set; }
    /// <summary>ماندهٔ کل در بازه = پورسانت − پرداخت.</summary>
    public decimal Balance { get; set; }
    /// <summary>ماندهٔ تجمعی از ابتدا (مبنای مجاز پرداخت).</summary>
    public decimal LifetimeBalance { get; set; }

    public int InvoiceCount { get; set; }
    public int PaymentCount { get; set; }
    public int ReversedPaymentCount { get; set; }
    public int ReferrerCount { get; set; }
    public int ReferrerWithDebtCount { get; set; }

    /// <summary>هر دو حساب سند خودکار تنظیم شده است.</summary>
    public bool AccountingVoucherReady { get; set; }
    /// <summary>نام حساب هزینه و بدهی پورسانت برای نمایش در توضیح صفحه.</summary>
    public string? ExpenseAccountTitle { get; set; }
    public string? PayableAccountTitle { get; set; }

    /// <summary>فاکتورهای فروشِ دارای معرف که هنوز پورسانتشان قفل نشده (نیازمند بازسازی).</summary>
    public int MissingAccrualCount { get; set; }
    /// <summary>سطرهای پورسانت قفل‌شده‌ای که مبلغشان با محاسبهٔ جاری فاکتور یکی نیست.</summary>
    public int StaleAccrualCount { get; set; }
}

/// <summary>سند پرداخت پورسانت (سند خزانه + سند حسابداری خودکار).</summary>
public class CommissionPaymentDto
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public int ReferrerId { get; set; }
    public string ReferrerName { get; set; } = "";

    public decimal Amount { get; set; }
    public DateTime Date { get; set; }

    public int? TrsAccountId { get; set; }
    public string? TrsAccountName { get; set; }
    public string? TrackingNumber { get; set; }
    public string? Description { get; set; }

    public CommissionDocStatus Status { get; set; }
    public string StatusTitle { get; set; } = "";

    /// <summary>سند پرداخت خزانه (گردش صندوق/بانک).</summary>
    public int? TrsVoucherId { get; set; }
    public int? TrsVoucherNumber { get; set; }
    /// <summary>سند حسابداری خودکار.</summary>
    public int? AccVoucherId { get; set; }
    public string? AccVoucherNumber { get; set; }
    /// <summary>دلیل نبودِ سند حسابداری (حساب‌ها تنظیم نشده‌اند).</summary>
    public string? AccVoucherNote { get; set; }

    public DateTime? ReversalDate { get; set; }
    public string? ReversalReason { get; set; }
    public string? ReversedBy { get; set; }
    public int? ReversalTrsVoucherId { get; set; }
    /// <summary>سند حسابداری معکوس پرداخت.</summary>
    public int? ReversalAccVoucherId { get; set; }

    /// <summary>گروه پرداخت (ثبت گروهی چند معرف).</summary>
    public Guid? BatchKey { get; set; }
    /// <summary>وضعیت اعلان به معرف: null = ارسال نشده، 1 = ارسال شد، 2 = ناموفق/تنظیم‌نشده.</summary>
    public int? NotifyState { get; set; }
    public DateTime? NotifiedAt { get; set; }
    public string? NotifiedTo { get; set; }

    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }

    [JsonIgnore] public bool CanReverse => Status == CommissionDocStatus.Posted;
}

/// <summary>درخواست ثبت پرداخت پورسانت.</summary>
public class CommissionPaymentCommand
{
    public int ReferrerId { get; set; }
    public decimal Amount { get; set; }
    public DateTime Date { get; set; }

    /// <summary>صندوق/بانک پرداخت‌کننده.</summary>
    public int TrsAccountId { get; set; }

    /// <summary>شماره پیگیری/فیش (اختیاری).</summary>
    public string? TrackingNumber { get; set; }
    public string? Description { get; set; }

    /// <summary>کلید یکتای عملیات برای جلوگیری از ثبت دوباره با دوبار کلیک.</summary>
    public Guid? OperationId { get; set; }
}

/// <summary>پرداخت پورسانت یک ویزیتور از صندوق/بانک فروشگاه (بدون سند حسابداری ERP).</summary>
public class VisitorPaymentCommand
{
    public int UserId { get; set; }
    public decimal Amount { get; set; }
    public DateTime Date { get; set; }
    public int TrsAccountId { get; set; }
    public string? TrackingNumber { get; set; }
    public string? Description { get; set; }
    public Guid? OperationId { get; set; }
}

/// <summary>ردیف فهرست ویزیتورها: نرخ‌ها و مانده پورسانت.</summary>
public class VisitorCommissionRow
{
    public int UserId { get; set; }
    public string UserName { get; set; } = "";
    public decimal GoodsPercent { get; set; }
    public decimal ServicePercent { get; set; }
    public decimal Balance { get; set; }
}

/// <summary>ردیف کارت حساب ویزیتور.</summary>
public class VisitorStatementRow
{
    public DateTime Date { get; set; }
    public string Kind { get; set; } = "";
    public string Description { get; set; } = "";
    public string? Number { get; set; }
    public decimal Amount { get; set; }
    public decimal Balance { get; set; }
}

/// <summary>کارت حساب پورسانت یک ویزیتور در بازه.</summary>
public class VisitorStatementDto
{
    public int UserId { get; set; }
    public string UserName { get; set; } = "";
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public decimal Opening { get; set; }
    public decimal Closing { get; set; }
    public List<VisitorStatementRow> Rows { get; set; } = new();
}

/// <summary>درخواست ابطال پرداخت.</summary>
public class CommissionReverseCommand
{
    public string Reason { get; set; } = "";
}

/// <summary>فیلترهای فهرست و گزارش.</summary>
public class CommissionFilter
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public int? ReferrerId { get; set; }
    /// <summary>posted | reversed | all</summary>
    public string? Status { get; set; }
    public string? Search { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

/// <summary>خروجی صفحهٔ دفتر پورسانت.</summary>
public class CommissionLedgerPage
{
    public List<CommissionEntryDto> Items { get; set; } = new();
    public int Total { get; set; }
    public CommissionOverviewDto Summary { get; set; } = new();
    public List<CommissionSummaryRow> Rows { get; set; } = new();
}

/// <summary>خروجی صفحهٔ اسناد پرداخت.</summary>
public class CommissionPaymentPage
{
    public List<CommissionPaymentDto> Items { get; set; } = new();
    public int Total { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal ReversedAmount { get; set; }
}

/// <summary>نتیجهٔ ثبت پرداخت.</summary>
public class CommissionPaymentResultDto
{
    public CommissionPaymentDto Payment { get; set; } = new();
    /// <summary>ماندهٔ تجمعی معرف پس از این پرداخت.</summary>
    public decimal Balance { get; set; }
    public bool VoucherSkipped { get; set; }
    public string? VoucherNote { get; set; }
}

/// <summary>حساب خزانه قابل انتخاب برای پرداخت پورسانت.</summary>
public class CommissionAccountOption
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public string KindTitle { get; set; } = "";
    public decimal Balance { get; set; }
    public bool HasAccountingAccount { get; set; }
}

/// <summary>نتیجهٔ بازسازی پورسانت دوره.</summary>
public class CommissionResyncResult
{
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public int SaleCount { get; set; }
    public int Created { get; set; }
    public int Updated { get; set; }
    public int Removed { get; set; }
    public int Unchanged { get; set; }
    public List<string> Notes { get; set; } = new();
}

/// <summary>حساب قابل انتخاب در کدینگ حسابداری برای سند خودکار پورسانت.</summary>
public class CommissionAccountPick
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>تنظیم دو حساب سند حسابداری خودکار پورسانت.</summary>
public class CommissionAccountingAccountsDto
{
    public List<CommissionAccountPick> Accounts { get; set; } = new();
    public int? ExpenseAccountId { get; set; }
    public int? PayableAccountId { get; set; }
}

/// <summary>یک سطر کارت حساب معرف.</summary>
public class CommissionStatementLine
{
    public DateTime Date { get; set; }
    public string KindTitle { get; set; } = "";
    public CommissionEntryKind Kind { get; set; }
    public string? Reference { get; set; }
    public string? Description { get; set; }
    /// <summary>بدهکار به معرف (پورسانت).</summary>
    public decimal Debit { get; set; }
    /// <summary>بستانکار / پرداخت به معرف.</summary>
    public decimal Credit { get; set; }
    public decimal Running { get; set; }
    public string? AccVoucherNumber { get; set; }
    public string? PaymentNumber { get; set; }
}

/// <summary>کارت حساب (صورت‌حساب) یک معرف در یک بازه — قابل چاپ و اکسل.</summary>
public class CommissionStatementDto
{
    public int ReferrerId { get; set; }
    public string ReferrerName { get; set; } = "";
    public string? Phone { get; set; }
    public string? CardNumber { get; set; }
    public string? Iban { get; set; }
    public decimal GoodsPercent { get; set; }
    public decimal ServicePercent { get; set; }

    public DateTime From { get; set; }
    public DateTime To { get; set; }

    /// <summary>ماندهٔ ابتدای بازه (از ابتدا تا روز قبل از «از تاریخ»).</summary>
    public decimal OpeningBalance { get; set; }
    public decimal DebitTotal { get; set; }
    public decimal CreditTotal { get; set; }
    /// <summary>ماندهٔ پایان بازه.</summary>
    public decimal ClosingBalance { get; set; }
    /// <summary>ماندهٔ تجمعی تا امروز (شامل اسناد بعد از بازه هم نیست؛ تا پایان بازه است).</summary>
    public decimal LifetimeBalance { get; set; }

    public List<CommissionStatementLine> Lines { get; set; } = new();
}

/// <summary>یک ردیف پرداخت گروهی.</summary>
public class CommissionBatchItem
{
    public int ReferrerId { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>درخواست پرداخت گروهی: چند معرف در یک مرحله، همه از یک صندوق/بانک.</summary>
public class CommissionBatchPaymentCommand
{
    public DateTime Date { get; set; }
    public int TrsAccountId { get; set; }
    public string? TrackingNumber { get; set; }
    public string? Description { get; set; }
    public Guid? OperationId { get; set; }
    public List<CommissionBatchItem> Items { get; set; } = new();
}

/// <summary>نتیجهٔ پرداخت گروهی (اتمی: یا همه ثبت می‌شوند یا هیچ‌کدام).</summary>
public class CommissionBatchResult
{
    public Guid BatchKey { get; set; }
    public int Count { get; set; }
    public decimal Total { get; set; }
    public List<CommissionPaymentDto> Payments { get; set; } = new();
    public List<string> Skipped { get; set; } = new();
}

/// <summary>دورهٔ بسته‌شدهٔ پورسانت.</summary>
public class CommissionPeriodDto
{
    public int Id { get; set; }
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public bool IsClosed { get; set; }
    public string? Note { get; set; }
    public DateTime ClosedAt { get; set; }
    public string? ClosedBy { get; set; }
    public int EntryCount { get; set; }
    public decimal AccruedSnapshot { get; set; }
    public decimal PaidSnapshot { get; set; }
    public DateTime? ReopenedAt { get; set; }
    public string? ReopenedBy { get; set; }
    public string? ReopenReason { get; set; }
    public string StatusTitle => ReopenedAt.HasValue ? "بازشده" : IsClosed ? "بسته" : "باز";
}

/// <summary>درخواست بستن/بازکردن دورهٔ پورسانت.</summary>
public class CommissionPeriodCommand
{
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public string? Note { get; set; }
    public string? Reason { get; set; }
}

/// <summary>درخواست بازسازی دفتر پورسانت.</summary>
public class CommissionResyncCommand
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    /// <summary>برای فاکتورهای بازسازی‌شده، سند تعهد حسابداری هم صادر شود.</summary>
    public bool WithVoucher { get; set; }
}

/// <summary>نتیجهٔ اعلان پرداخت به معرف.</summary>
public class CommissionNotifyResult
{
    public bool Sent { get; set; }
    public string State { get; set; } = "";
    public string Message { get; set; } = "";
    public string? Recipient { get; set; }
    /// <summary>متن پیام که می‌توان دستی هم فرستاد.</summary>
    public string Text { get; set; } = "";
}

// ==========================================================
//  فاز ۴ — داشبورد مدیریتی، فایل واریز بانکی، اعلان دسته‌ای
// ==========================================================

/// <summary>یک نقطهٔ ماهانهٔ داشبورد (تعهد، پرداخت و ماندهٔ همان ماه).</summary>
public class CommissionMonthPoint
{
    /// <summary>برچسب فارسی ماه، مثلاً «1405/08».</summary>
    public string Label { get; set; } = "";
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public decimal Accrued { get; set; }
    public decimal Paid { get; set; }
    public decimal Net => Accrued - Paid;
    /// <summary>ماندهٔ تجمعی تا پایان همین ماه.</summary>
    public decimal RunningBalance { get; set; }
    public int Invoices { get; set; }
    public int Payments { get; set; }
}

/// <summary>یک سطل سنی بدهی پورسانت.</summary>
public class CommissionAgingBucket
{
    public string Title { get; set; } = "";
    public decimal Amount { get; set; }
    public int Referrers { get; set; }
    public string Hint { get; set; } = "";
}

/// <summary>هشدار/کار لازم داشبورد.</summary>
public class CommissionAlert
{
    /// <summary>info | warn | danger</summary>
    public string Level { get; set; } = "info";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public int Count { get; set; }
    /// <summary>تب یا صفحه‌ای که با کلیک باز می‌شود (ledger | payments | periods | report).</summary>
    public string Target { get; set; } = "";
}

/// <summary>داشبورد مدیریتی پورسانت (فاز ۴).</summary>
public class CommissionDashboardDto
{
    public DateTime From { get; set; }
    public DateTime To { get; set; }

    public decimal Accrued { get; set; }
    public decimal Paid { get; set; }
    public decimal Balance { get; set; }
    /// <summary>درصد پرداخت‌شده از تعهد کل (۰ تا ۱۰۰).</summary>
    public decimal PaidRate { get; set; }

    public int ReferrersWithBalance { get; set; }
    public int ActiveReferrers { get; set; }
    public int InvoiceCount { get; set; }
    public int PaymentCount { get; set; }
    public decimal AveragePerReferrer { get; set; }
    public decimal LargestBalance { get; set; }
    public string? LargestBalanceReferrer { get; set; }

    /// <summary>تعداد سطرهای معکوس دوره (نشانهٔ اصلاح/برگشت).</summary>
    public int ReversalCount { get; set; }

    public int OpenPeriodCount { get; set; }
    public DateTime? OldestOpenPeriodFrom { get; set; }

    public List<CommissionMonthPoint> Months { get; set; } = new();
    public List<CommissionAgingBucket> Aging { get; set; } = new();
    public List<CommissionSummaryRow> TopReferrers { get; set; } = new();
    public List<CommissionAlert> Alerts { get; set; } = new();
    public List<CommissionNotifyLogDto> LastNotifications { get; set; } = new();
}

/// <summary>یک ردیف سابقهٔ اعلان پرداخت.</summary>
public class CommissionNotifyLogDto
{
    public int Id { get; set; }
    public int PaymentId { get; set; }
    public int ReferrerId { get; set; }
    public string? ReferrerName { get; set; }
    public string? Phone { get; set; }
    public string? Template { get; set; }
    public string State { get; set; } = "";
    public bool Sent { get; set; }
    public bool IsBatch { get; set; }
    public string? Message { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
}

/// <summary>درخواست ساخت فایل واریز بانکی.</summary>
public class CommissionBankFileCommand
{
    public DateTime Date { get; set; }
    /// <summary>xlsx | csv</summary>
    public string Format { get; set; } = "xlsx";
    /// <summary>اگر BatchKey داده شود، ردیف‌ها از اسناد همان گروه پرداخت خوانده می‌شود.</summary>
    public Guid? BatchKey { get; set; }
    public string? Description { get; set; }
    public List<CommissionBatchItem> Items { get; set; } = new();
}

/// <summary>یک ردیف فایل واریز.</summary>
public class CommissionBankFileRow
{
    public int RowNo { get; set; }
    public int ReferrerId { get; set; }
    public string ReferrerName { get; set; } = "";
    public string? Iban { get; set; }
    public string? CardNumber { get; set; }
    public string? BankName { get; set; }
    public decimal Amount { get; set; }
    /// <summary>شناسهٔ واریز (برای پیگیری بانک).</summary>
    public string Reference { get; set; } = "";
    public string? Note { get; set; }
}

/// <summary>پیش‌نمایش فایل واریز قبل از دانلود (برای نمایش در مودال).</summary>
public class CommissionBankFilePreview
{
    public List<CommissionBankFileRow> Rows { get; set; } = new();
    public decimal Total { get; set; }
    public int Count { get; set; }
    /// <summary>ردیف‌هایی که شبا/کارت ندارند یا نامعتبرند.</summary>
    public List<string> Problems { get; set; } = new();
    public bool Ready => Problems.Count == 0 && Count > 0;
}

/// <summary>درخواست اعلان دسته‌ای برای چند سند پرداخت.</summary>
public class CommissionNotifyBatchCommand
{
    public List<int> PaymentIds { get; set; } = new();
}

/// <summary>نتیجهٔ اعلان دسته‌ای.</summary>
public class CommissionNotifyBatchResult
{
    public int Attempted { get; set; }
    public int Sent { get; set; }
    public int Failed { get; set; }
    public string Message { get; set; } = "";
    public List<CommissionNotifyResult> Results { get; set; } = new();
}
