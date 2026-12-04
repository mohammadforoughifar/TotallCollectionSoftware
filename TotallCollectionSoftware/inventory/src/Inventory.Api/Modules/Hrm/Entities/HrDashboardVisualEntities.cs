using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۱۶ — استودیوی داشبورد بصری (Hrm_DBV_*)
// تم → تخته → کارت (چیدمان گرید ۱۲ ستونی) → نمودار → سری → نقطه،
// به‌همراه فیلتر، یادداشت روی کارت، انتشار نسخه و لاگ رندر.
// دادهٔ نمودارها از جدول‌های فاز ۱۵ (Hrm_ANL_*) خوانده می‌شود.
// =====================================================================

/// <summary>تم بصری تخته (روشن/تیره + رنگ اصلی و اکسنت).</summary>
public class HrmDbvTheme
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(20)] public string Mode { get; set; } = "";            // روشن / تیره
    [MaxLength(9)] public string PrimaryColor { get; set; } = "";      // #0f766e
    [MaxLength(9)] public string AccentColor { get; set; } = "";       // #f59e0b
    [MaxLength(40)] public string? FontFamily { get; set; }
    public bool IsDefault { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>تختهٔ بصری (ویجنتبورد) با مخاطب و دورهٔ پیش‌فرض.</summary>
public class HrmDbvBoard
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(100)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Audience { get; set; } = "";          // مدیریت ارشد / مدیران / منابع انسانی / همه
    public int? ThemeId { get; set; }
    [MaxLength(7)] public string Period { get; set; } = "";             // ۱۴۰۵/۰۹
    public int Columns { get; set; } = 12;                              // شبکهٔ ۱۲ ستونی
    [MaxLength(20)] public string Status { get; set; } = "";            // فعال / غیرفعال
    [MaxLength(80)] public string? OwnerName { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>کارت روی تخته؛ مکان و اندازه در شبکهٔ ۱۲ ستونی.</summary>
public class HrmDbvCard
{
    public int Id { get; set; }
    public int BoardId { get; set; }
    [MaxLength(100)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";              // کارت شاخص / نمودار / جدول / متن / بینش
    public int X { get; set; }                                          // ستون شروع ۰..۱۱
    public int Y { get; set; }                                          // ردیف شروع
    public int W { get; set; }                                          // عرض ۱..۱۲
    public int H { get; set; }                                          // ارتفاع ۱..۸
    public int OrderNo { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>نمودار یک کارت (هر کارت حداکثر یک نمودار).</summary>
public class HrmDbvChart
{
    public int Id { get; set; }
    public int CardId { get; set; }
    [MaxLength(30)] public string Kind { get; set; } = "";              // خطی / میله‌ای / دایره‌ای / قیف / گیج / آبشاری
    [MaxLength(100)] public string Title { get; set; } = "";
    public bool ShowLegend { get; set; }
    public bool ShowValues { get; set; }
    public int MaxPoints { get; set; } = 12;
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>سری دادهٔ نمودار؛ یا به شاخص فاز ۱۵ وصل است یا نقطه‌های دستی دارد.</summary>
public class HrmDbvSeries
{
    public int Id { get; set; }
    public int ChartId { get; set; }
    [MaxLength(60)] public string Label { get; set; } = "";
    [MaxLength(20)] public string SourceKind { get; set; } = "";        // شاخص / دستی
    public int? MetricId { get; set; }
    [MaxLength(9)] public string Color { get; set; } = "#0f766e";
    public int LineWidth { get; set; } = 2;
    [MaxLength(20)] public string Aggregate { get; set; } = "";          // آخرین / میانگین / جمع
    public int OrderNo { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>نقطهٔ دادهٔ دستی یک سری در یک دوره.</summary>
public class HrmDbvPoint
{
    public int Id { get; set; }
    public int SeriesId { get; set; }
    [MaxLength(7)] public string Period { get; set; } = "";
    public decimal Value { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>فیلتر تخته (دوره/واحد/دسته/شاخص).</summary>
public class HrmDbvFilter
{
    public int Id { get; set; }
    public int BoardId { get; set; }
    [MaxLength(20)] public string Field { get; set; } = "";             // دوره / واحد / دسته / شاخص
    [MaxLength(20)] public string Operator { get; set; } = "";          // برابر / شامل / بازه
    [MaxLength(60)] public string Value { get; set; } = "";
    public bool IsActive { get; set; } = true;
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>یادداشت تحلیلی روی یک کارت.</summary>
public class HrmDbvAnnotation
{
    public int Id { get; set; }
    public int CardId { get; set; }
    [MaxLength(300)] public string Body { get; set; } = "";
    [MaxLength(80)] public string? AuthorName { get; set; }
    [MaxLength(20)] public string Severity { get; set; } = "";          // اطلاع / هشدار / بحرانی
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>نسخهٔ منتشرشدهٔ تخته برای یک مخاطب.</summary>
public class HrmDbvPublish
{
    public int Id { get; set; }
    public int BoardId { get; set; }
    public int Version { get; set; }
    [MaxLength(30)] public string Audience { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";            // پیش‌نویس / منتشرشده / آرشیو
    [MaxLength(10)] public string? PublishedDate { get; set; }          // ۱۴۰۵/۰۹/۰۱
    [MaxLength(80)] public string? PublishedBy { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>لاگ هر بار رندر تخته (برای سنجش کارایی و ردگیری).</summary>
public class HrmDbvRenderLog
{
    public int Id { get; set; }
    public int BoardId { get; set; }
    [MaxLength(20)] public string RenderedAt { get; set; } = "";        // yyyy/MM/dd HH:mm
    public int Cards { get; set; }
    public int Series { get; set; }
    public int Points { get; set; }
    public int DurationMs { get; set; }
    [MaxLength(80)] public string? RenderedBy { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}
