using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۱۰ — خودخدمتی کارکنان (Self-Service) — ماژول منابع انسانی
// ورودی: پرسنل فاز ۲، مرخصی و کارکرد فاز ۳، فیش حقوقی فاز ۴، آموزش فاز ۶،
// رفاه فاز ۷ · خروجی: حساب و نشست کارمند، درخواست و گردش تأیید،
// اعلان، مدرک پیوست، بازدید فیش، تغییر اطلاعات هویتی و راهنمای کاربر.
// همهٔ جدول‌ها پیشوند Hrm_SSP_ دارند.
// =====================================================================

/// <summary>حساب خودخدمتی کارمند — ورود با کد پرسنلی و احراز دومرحله‌ای</summary>
public class HrmSspAccount
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";          // SSP-1001
    public int PersonId { get; set; }
    [MaxLength(20)] public string PersonnelCode { get; set; } = "";
    [MaxLength(60)] public string LoginName { get; set; } = "";
    [MaxLength(20)] public string AuthMethod { get; set; } = "OTP"; // OTP / رمز ثابت
    [MaxLength(20)] public string MobileMasked { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "فعال";    // فعال / قفل‌شده / غیرفعال
    public int FailedCount { get; set; }
    [MaxLength(19)] public string? LastLoginAt { get; set; }
    [MaxLength(19)] public string CreatedAt { get; set; } = "";
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>نشست ورود — توکن کوتاه‌عمر، دستگاه و نتیجهٔ احراز</summary>
public class HrmSspSession
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    [MaxLength(20)] public string Token { get; set; } = "";
    [MaxLength(19)] public string StartedAt { get; set; } = "";
    [MaxLength(19)] public string? EndedAt { get; set; }
    public int Minutes { get; set; }
    [MaxLength(30)] public string Device { get; set; } = "";        // موبایل / رایانهٔ اداری / تبلت
    [MaxLength(45)] public string Ip { get; set; } = "";
    [MaxLength(20)] public string Result { get; set; } = "موفق";    // موفق / ناموفق
    [MaxLength(120)] public string? Reason { get; set; }
}

/// <summary>نوع درخواست خودخدمتی — مرخصی، فیش، گواهی، تغییر اطلاعات، وام…</summary>
public class HrmSspRequestType
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Category { get; set; } = "";       // حضور / حقوق / هویتی / آموزش / رفاه
    public int SlaDays { get; set; }
    public bool NeedsAttachment { get; set; }
    [MaxLength(60)] public string ApprovalChain { get; set; } = "";  // سرپرست، مدیر منابع انسانی
    public bool IsActive { get; set; } = true;
    [MaxLength(200)] public string? Description { get; set; }
}

/// <summary>درخواست کارمند — از ثبت تا تأیید نهایی با مهلت پاسخ</summary>
public class HrmSspRequest
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    public int PersonId { get; set; }
    [MaxLength(20)] public string TypeCode { get; set; } = "";
    [MaxLength(160)] public string Subject { get; set; } = "";
    [MaxLength(400)] public string? Detail { get; set; }
    [MaxLength(10)] public string SubmitDate { get; set; } = "";
    [MaxLength(10)] public string? DueDate { get; set; }
    [MaxLength(10)] public string? CloseDate { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "در انتظار";   // در انتظار / در حال تأیید / تأییدشده / ردشده / لغو
    public int CurrentStep { get; set; }
    public int TotalSteps { get; set; }
    [MaxLength(80)] public string? DecidedBy { get; set; }
    [MaxLength(200)] public string? DecisionNote { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>مرحلهٔ گردش تأیید درخواست</summary>
public class HrmSspRequestStep
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int StepNo { get; set; }
    [MaxLength(60)] public string Role { get; set; } = "";          // سرپرست مستقیم / مدیر منابع انسانی / کارشناس
    [MaxLength(80)] public string? Approver { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "در انتظار"; // در انتظار / تأییدشده / ردشده
    [MaxLength(19)] public string? ActedAt { get; set; }
    [MaxLength(200)] public string? Comment { get; set; }
}

/// <summary>اعلان داخلی برای کارمند (نتیجهٔ درخواست، یادآوری مهلت، فیش جدید)</summary>
public class HrmSspNotification
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(30)] public string Kind { get; set; } = "";          // درخواست / حقوق / آموزش / رفاه / سیستم
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(300)] public string? Body { get; set; }
    public bool IsRead { get; set; }
    [MaxLength(19)] public string CreatedAt { get; set; } = "";
    [MaxLength(120)] public string? Link { get; set; }
}

/// <summary>مدرک پیوست درخواست (گواهی پزشکی، فیش بانکی، …)</summary>
public class HrmSspDocument
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public int? RequestId { get; set; }
    [MaxLength(20)] public string Kind { get; set; } = "";          // گواهی پزشکی / سند بانکی / مدرک تحصیلی
    [MaxLength(120)] public string FileName { get; set; } = "";
    [MaxLength(10)] public string Extension { get; set; } = "";      // pdf / jpg / png
    public int SizeKb { get; set; }
    [MaxLength(19)] public string UploadedAt { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "ثبت‌شده";  // ثبت‌شده / تأییدشده / مردود
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>بازدید فیش حقوقی از خودخدمتی — پل به جدول فیش فاز ۴</summary>
public class HrmSspPayslipView
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public int PayslipId { get; set; }
    public short Year { get; set; }
    public byte MonthNo { get; set; }
    [MaxLength(19)] public string ViewedAt { get; set; } = "";
    public bool Downloaded { get; set; }
    [MaxLength(45)] public string Ip { get; set; } = "";
    [MaxLength(30)] public string Device { get; set; } = "";
}

/// <summary>درخواست تغییر اطلاعات پرسنلی — پس از تأیید در پروندهٔ فاز ۲ اعمال می‌شود</summary>
public class HrmSspProfileChange
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    public int PersonId { get; set; }
    [MaxLength(30)] public string Field { get; set; } = "";          // Mobile / Email / Address / BankAccount
    [MaxLength(20)] public string FieldTitle { get; set; } = "";
    [MaxLength(120)] public string OldValue { get; set; } = "";
    [MaxLength(120)] public string NewValue { get; set; } = "";
    [MaxLength(10)] public string SubmitDate { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "در انتظار"; // در انتظار / تأییدشده / ردشده
    [MaxLength(80)] public string? Reviewer { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
    [MaxLength(19)] public string? AppliedAt { get; set; }
}

/// <summary>راهنمای خودخدمتی — سؤال متداول و بازخورد کارکنان</summary>
public class HrmSspHelpTopic
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(30)] public string Category { get; set; } = "";       // ورود / درخواست / حقوق / مرخصی / امنیت
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(600)] public string Body { get; set; } = "";
    public int Views { get; set; }
    public int Helpful { get; set; }
    public int NotHelpful { get; set; }
    public int SortOrder { get; set; }
}
