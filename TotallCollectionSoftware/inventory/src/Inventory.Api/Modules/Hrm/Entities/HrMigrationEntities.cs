using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۱۱ — مهاجرت داده و یکپارچه‌سازی با هسته — ماژول منابع انسانی
// ورودی: سامانهٔ پیشین منابع انسانی، فایل‌های اکسل و هستهٔ فروش
// خروجی: دستهٔ مهاجرت با نگاشت فیلد، رکورد و خطای ردیف، قاعدهٔ پاک‌سازی،
// اجرا و نقطهٔ توقف، پیوند کلید قدیم↔جدید و لاگ همگام‌سازی.
// همهٔ جدول‌ها پیشوند Hrm_MIG_ دارند.
// =====================================================================

/// <summary>منبع داده — سامانهٔ پیشین، فایل اکسل، هستهٔ فروش یا API دستگاه</summary>
public class HrmMigSource
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(100)] public string Title { get; set; } = "";
    [MaxLength(20)] public string Kind { get; set; } = "";        // SQL Server / اکسل / API / فایل CSV
    [MaxLength(120)] public string Endpoint { get; set; } = "";
    [MaxLength(30)] public string Version { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "فعال";  // فعال / قطع / بایگانی
    [MaxLength(19)] public string LastCheckedAt { get; set; } = "";
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>دستهٔ مهاجرت — یک موجودیت هدف در یک منبع</summary>
public class HrmMigBatch
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(20)] public string SourceCode { get; set; } = "";
    [MaxLength(40)] public string TargetEntity { get; set; } = "";   // Hrm_EMP_Person / Hrm_PAY_Payslip …
    [MaxLength(120)] public string Title { get; set; } = "";
    public int TotalRows { get; set; }
    public int MigratedRows { get; set; }
    public int FailedRows { get; set; }
    public int SkippedRows { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "در انتظار"; // در انتظار / در حال اجرا / تکمیل‌شده / ناموفق / آزمایشی
    [MaxLength(19)] public string? StartedAt { get; set; }
    [MaxLength(19)] public string? FinishedAt { get; set; }
    [MaxLength(80)] public string? RunBy { get; set; }
    public bool DryRun { get; set; }
}

/// <summary>نگاشت فیلد مبدأ به ستون مقصد با قاعدهٔ تبدیل</summary>
public class HrmMigMapping
{
    public int Id { get; set; }
    [MaxLength(20)] public string BatchCode { get; set; } = "";
    [MaxLength(60)] public string SourceField { get; set; } = "";
    [MaxLength(60)] public string TargetField { get; set; } = "";
    [MaxLength(30)] public string Transform { get; set; } = "همان‌طور";  // همان‌طور / تاریخ / عدد / کد ملی / موبایل / ثابت
    [MaxLength(80)] public string? DefaultValue { get; set; }
    public bool IsRequired { get; set; }
    public bool IsActive { get; set; } = true;
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>رکورد مهاجرت‌شده — کلید قدیم، کلید جدید و نتیجه</summary>
public class HrmMigRecord
{
    public int Id { get; set; }
    [MaxLength(20)] public string BatchCode { get; set; } = "";
    [MaxLength(60)] public string OldKey { get; set; } = "";
    [MaxLength(60)] public string? NewKey { get; set; }
    [MaxLength(60)] public string? Title { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "موفق";     // موفق / تکراری / خطا / ردشده
    [MaxLength(200)] public string? Message { get; set; }
    [MaxLength(19)] public string MigratedAt { get; set; } = "";
}

/// <summary>خطای ردیف — فیلد، مقدار مشکل‌دار و وضعیت رفع</summary>
public class HrmMigError
{
    public int Id { get; set; }
    [MaxLength(20)] public string BatchCode { get; set; } = "";
    [MaxLength(20)] public string? RecordId { get; set; }
    [MaxLength(30)] public string Kind { get; set; } = "";           // کد ملی نامعتبر / تاریخ نامعتبر / تکراری / الزامی
    [MaxLength(40)] public string Field { get; set; } = "";
    [MaxLength(80)] public string? Value { get; set; }
    [MaxLength(200)] public string Message { get; set; } = "";
    [MaxLength(20)] public string Severity { get; set; } = "متوسط";  // کم / متوسط / بحرانی
    [MaxLength(20)] public string Status { get; set; } = "باز";      // باز / اصلاح‌شده / نادیده‌گرفته
    [MaxLength(19)] public string CreatedAt { get; set; } = "";
}

/// <summary>قاعدهٔ پاک‌سازی و اعتبارسنجی پیش از درج</summary>
public class HrmMigRule
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";           // نرمال‌سازی / اعتبارسنجی / تکراریابی
    [MaxLength(200)] public string Expression { get; set; } = "";
    public int Order { get; set; }
    public bool IsActive { get; set; } = true;
    public int HitCount { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>اجرای دسته — آزمایشی یا واقعی، با مدت و آمار</summary>
public class HrmMigRun
{
    public int Id { get; set; }
    [MaxLength(20)] public string BatchCode { get; set; } = "";
    [MaxLength(19)] public string StartedAt { get; set; } = "";
    [MaxLength(19)] public string? FinishedAt { get; set; }
    public int DurationSeconds { get; set; }
    public int Migrated { get; set; }
    public int Failed { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "موفق";     // موفق / ناموفق / متوقف
    public bool DryRun { get; set; }
    [MaxLength(80)] public string RunBy { get; set; } = "";
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>نقطهٔ توقف برای اجرای قابل ادامه</summary>
public class HrmMigCheckpoint
{
    public int Id { get; set; }
    [MaxLength(20)] public string BatchCode { get; set; } = "";
    [MaxLength(60)] public string LastRowKey { get; set; } = "";
    public int Processed { get; set; }
    [MaxLength(19)] public string SavedAt { get; set; } = "";
    public bool IsResumable { get; set; }
}

/// <summary>پیوند کلید سامانهٔ پیشین به شناسهٔ جدید — مرجع یکپارچه‌سازی</summary>
public class HrmMigLink
{
    public int Id { get; set; }
    [MaxLength(20)] public string SourceCode { get; set; } = "";
    [MaxLength(40)] public string Entity { get; set; } = "";
    [MaxLength(60)] public string OldKey { get; set; } = "";
    public int NewId { get; set; }
    [MaxLength(60)] public string? NewCode { get; set; }
    [MaxLength(19)] public string LinkedAt { get; set; } = "";
    public bool Verified { get; set; }
}

/// <summary>لاگ همگام‌سازی با هستهٔ فروش (دوطرفه)</summary>
public class HrmMigSyncLog
{
    public int Id { get; set; }
    [MaxLength(20)] public string Direction { get; set; } = "به هسته"; // به هسته / از هسته
    [MaxLength(40)] public string Entity { get; set; } = "";
    [MaxLength(19)] public string RunAt { get; set; } = "";
    public int Rows { get; set; }
    public int Conflicts { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "موفق";       // موفق / با تعارض / ناموفق
    [MaxLength(200)] public string? Note { get; set; }
}
