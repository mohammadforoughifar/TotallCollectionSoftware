namespace Inventory.Shared.Dtos;

/// <summary>گیرندهٔ دستور کار در کارتِ ماتریس آیزنهاور.</summary>
public sealed class WorkOrderMatrixAssigneeDto
{
    public int UserId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>آیا پاسخ داده است.</summary>
    public bool Replied { get; set; }
}

/// <summary>یک دستور کارِ باز در ماتریس آیزنهاور.</summary>
public sealed class WorkOrderMatrixItemDto
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public string Title { get; set; } = "";
    public int OwnerUserId { get; set; }
    public string OwnerName { get; set; } = "";
    public DateTime DueAt { get; set; }
    /// <summary>۰=کم | ۱=عادی | ۲=بالا | ۳=فوری</summary>
    public int Priority { get; set; }
    public string Status { get; set; } = "Open";
    /// <summary>خانهٔ انتخاب‌شدهٔ دستی برای کاربر جاری (۱..۴)؛ null یعنی چیدمان خودکار.</summary>
    public int? MatrixQuadrant { get; set; }
    public List<string> Tags { get; set; } = new();
    public int ChecklistTotal { get; set; }
    public int ChecklistDone { get; set; }
    public int CommentCount { get; set; }
    public string? ProjectName { get; set; }
    public List<WorkOrderMatrixAssigneeDto> Assignees { get; set; } = new();
}

/// <summary>پاسخِ اندپوینت ماتریس — فهرست دستورهای بازِ دامنهٔ انتخاب‌شده.</summary>
public sealed class WorkOrderMatrixResponse
{
    /// <summary>شناسهٔ کاربر جاری (برای تشخیص «دستور من» از «محول به من» در کارت).</summary>
    public int UserId { get; set; }
    /// <summary>تعداد کل دستورهای واجد شرایط (ممکن است بیشتر از فهرست برگشتی باشد).</summary>
    public int TotalCount { get; set; }
    /// <summary>فهرست به‌خاطر سقف، کوتاه شده است.</summary>
    public bool Truncated { get; set; }
    public List<WorkOrderMatrixItemDto> Items { get; set; } = new();
}

/// <summary>تغییر خانهٔ یک دستور کار در ماتریسِ شخصی کاربر.</summary>
public sealed class WorkOrderMatrixSetDto
{
    /// <summary>۱..۴ = خانهٔ دستی؛ null = بازگشت به چیدمان خودکار.</summary>
    public int? Quadrant { get; set; }
}
