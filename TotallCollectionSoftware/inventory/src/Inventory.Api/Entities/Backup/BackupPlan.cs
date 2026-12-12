using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Data;

/// <summary>
/// برنامهٔ بک‌آپ زمان‌بندی‌شده برای یک ماژول.
/// نکته: «ماژول» در این سیستم مرز منطقی/سازمانی دارد (مثل MODULES.md) و
/// فایل تولیدی همیشه یک BACKUP کامل و استاندارد SQL Server است تا
/// restore تضمینی باشد؛ ماژول تعیین می‌کند کدام برنامه کِی و کجا اجرا شود.
/// </summary>
public class BackupPlan
{
    public int Id { get; set; }

    [MaxLength(150)] public string Name { get; set; } = "";

    /// <summary>کلید ماژول — ModuleCatalog.Modules[].Key یا "ALL" برای کل دیتابیس</summary>
    [MaxLength(50)] public string ModuleKey { get; set; } = "ALL";

    [MaxLength(150)] public string ModuleName { get; set; } = "";

    public bool IsEnabled { get; set; } = true;

    /// <summary>Daily | Weekly | Monthly</summary>
    [MaxLength(20)] public string Frequency { get; set; } = "Daily";

    /// <summary>HH:mm — ساعت اجرا به وقت سرور</summary>
    [MaxLength(5)] public string RunTime { get; set; } = "02:00";

    /// <summary>روز هفته برای Weekly: 0=شنبه … 6=جمعه (مطابق DayOfWeek محاسبه خواهد شد)</summary>
    public int WeekDay { get; set; }

    /// <summary>روز ماه برای Monthly: 1..28</summary>
    public int MonthDay { get; set; } = 1;

    /// <summary>مسیر خروجی روی سرور SQL (مسیری که BACKUP DATABASE می‌نویسد)</summary>
    [MaxLength(500)] public string OutputPath { get; set; } = "";

    /// <summary>Server | Zip — Server یعنی WITH COMPRESSION، Zip یعنی فایل .bak فشرده‌شده با zip</summary>
    [MaxLength(20)] public string CompressionMode { get; set; } = "Server";

    public int KeepCount { get; set; } = 14;

    public bool VerifyAfter { get; set; } = true;

    public DateTime? LastRunAt { get; set; }
    public DateTime? LastRunDate { get; set; }
    public DateTime? NextRunAt { get; set; }
    [MaxLength(20)] public string? LastStatus { get; set; }
    [MaxLength(2000)] public string? LastError { get; set; }
    public long LastFileMb { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}

/// <summary>تاریخچهٔ هر اجرای بک‌آپ — زمان‌بندی‌شده یا دستی.</summary>
public class BackupRunLog
{
    public long Id { get; set; }
    public int? PlanId { get; set; }
    [MaxLength(150)] public string PlanName { get; set; } = "";
    [MaxLength(50)] public string ModuleKey { get; set; } = "ALL";
    [MaxLength(150)] public string ModuleName { get; set; } = "";

    /// <summary>Scheduled | Manual</summary>
    [MaxLength(20)] public string Trigger { get; set; } = "Scheduled";
    public int? TriggeredByUserId { get; set; }
    [MaxLength(150)] public string? TriggeredByName { get; set; }

    /// <summary>Queued | Running | Success | Failed</summary>
    [MaxLength(20)] public string Status { get; set; } = "Queued";

    [MaxLength(128)] public string? DatabaseName { get; set; }
    [MaxLength(260)] public string? FileName { get; set; }
    [MaxLength(1000)] public string? FilePath { get; set; }
    public long SizeBytes { get; set; }
    [MaxLength(20)] public string? Compression { get; set; }
    public long DurationMs { get; set; }
    [MaxLength(128)] public string? LogicalName { get; set; }
    [MaxLength(100)] public string? SqlVersion { get; set; }
    [MaxLength(100)] public string? SqlEdition { get; set; }
    public bool? VerifyPassed { get; set; }
    [MaxLength(2000)] public string? ErrorText { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}
