namespace Inventory.Shared.Dtos;

/// <summary>یک ماژول در کاتالوگ — فقط برای نمایش در UI.</summary>
public sealed class BackupModuleDto
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsAll { get; set; }
}

/// <summary>برنامهٔ بک‌آپ زمان‌بندی‌شده — یک ردیف به‌ازای هر ماژول.</summary>
public sealed class BackupPlanDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string ModuleKey { get; set; } = "ALL";
    public string ModuleName { get; set; } = "";
    public bool IsEnabled { get; set; } = true;

    /// <summary>Daily | Weekly | Monthly</summary>
    public string Frequency { get; set; } = "Daily";
    /// <summary>HH:mm</summary>
    public string RunTime { get; set; } = "02:00";
    /// <summary>0=شنبه … 6=جمعه</summary>
    public int WeekDay { get; set; }
    public int MonthDay { get; set; } = 1;

    public string OutputPath { get; set; } = "";
    /// <summary>Server | Zip</summary>
    public string CompressionMode { get; set; } = "Server";
    public int KeepCount { get; set; } = 14;
    public bool VerifyAfter { get; set; } = true;

    public DateTime? LastRunAt { get; set; }
    public DateTime? NextRunAt { get; set; }
    public string? LastStatus { get; set; }
    public string? LastError { get; set; }
    public long LastFileMb { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>یک ردیف تاریخچهٔ بک‌آپ — زمان‌بندی‌شده یا دستی.</summary>
public sealed class BackupRunLogDto
{
    public long Id { get; set; }
    public int? PlanId { get; set; }
    public string PlanName { get; set; } = "";
    public string ModuleKey { get; set; } = "";
    public string ModuleName { get; set; } = "";

    /// <summary>Scheduled | Manual</summary>
    public string Trigger { get; set; } = "";
    public string? TriggeredByName { get; set; }

    /// <summary>Queued | Running | Success | Failed</summary>
    public string Status { get; set; } = "";

    public string? DatabaseName { get; set; }
    public string? FileName { get; set; }
    public string? FilePath { get; set; }
    public long SizeBytes { get; set; }
    public string? Compression { get; set; }
    public long DurationMs { get; set; }
    public string? LogicalName { get; set; }
    public string? SqlVersion { get; set; }
    public string? SqlEdition { get; set; }
    public bool? VerifyPassed { get; set; }
    public string? ErrorText { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>صفحهٔ تاریخچه با شمارش کل و شمارنده‌های خلاصه.</summary>
public sealed class BackupHistoryPageDto
{
    public List<BackupRunLogDto> Items { get; set; } = new();
    public int Total { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int SuccessCount { get; set; }
    public int FailedCount { get; set; }
    public long TotalBytes { get; set; }
}

/// <summary>درخواست اجرای دستی بک‌آپ.</summary>
public sealed class BackupRunNowDto
{
    /// <summary>شناسهٔ برنامه — یا خالی برای اجرای مستقیم با پارامترهای زیر.</summary>
    public int? PlanId { get; set; }

    public string? ModuleKey { get; set; }
    public string? OutputPath { get; set; }
    public string? CompressionMode { get; set; }
    public bool? VerifyAfter { get; set; }
}

/// <summary>پاسخ کوتاه عملیات بک‌آپ.</summary>
public sealed class BackupOpResultDto
{
    public bool Ok { get; set; }
    public string? Message { get; set; }
    public long? LogId { get; set; }
}

/// <summary>یک پوشه در مرورگر مسیر سرور SQL.</summary>
public sealed class BackupFolderDto
{
    public string Name { get; set; } = "";
    public string FullPath { get; set; } = "";
    /// <summary>پوشهٔ والد — برای دکمهٔ «بالا»</summary>
    public string? ParentPath { get; set; }
}

/// <summary>پاسخ مرور پوشه‌ها روی سرور SQL.</summary>
public sealed class BackupFolderListDto
{
    /// <summary>مسیری که نمایش داده شده</summary>
    public string Path { get; set; } = "";
    public string? ParentPath { get; set; }
    public List<BackupFolderDto> Folders { get; set; } = new();
    /// <summary>درایوهای موجود — فقط وقتی Path خالی باشد</summary>
    public List<string> Drives { get; set; } = new();
    public string? Error { get; set; }
}

/// <summary>اطلاعات محیط SQL برای نمایش در صفحهٔ تنظیمات.</summary>
public sealed class BackupEnvironmentDto
{
    public string Provider { get; set; } = "";
    public string? DatabaseName { get; set; }
    public string? Version { get; set; }
    public string? Edition { get; set; }
    public bool NativeCompressionSupported { get; set; }
    /// <summary>مسیر پیش‌فرض پیشنهادی برای خروجی</summary>
    public string SuggestedPath { get; set; } = "";
    /// <summary>آیا سرویس برنامه به مسیر پیش‌فرض دسترسی نوشتن دارد؟</summary>
    public bool PathWritable { get; set; }
}
