using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۱۵ — داشبورد تحلیلی منابع انسانی (Hrm_ANL_*)
// داشبورد، ویجت، تعریف شاخص، عکس وضعیت، مقدار شاخص، هدف، قاعدهٔ هشدار،
// هشدار رخ‌داده، پیش‌بینی نیرو و بینش تحلیلی.
// =====================================================================

/// <summary>داشبورد تحلیلی.</summary>
public class HrmAnlDashboard
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(100)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Audience { get; set; } = "";       // مدیریت ارشد / مدیران / منابع انسانی / همه
    [MaxLength(20)] public string Period { get; set; } = "";         // روزانه / هفتگی / ماهانه / فصلی
    [MaxLength(80)] public string? OwnerName { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";         // فعال / غیرفعال
    public bool IsDefault { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>ویجت داشبورد.</summary>
public class HrmAnlWidget
{
    public int Id { get; set; }
    public int DashboardId { get; set; }
    public int? MetricId { get; set; }
    [MaxLength(100)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";           // کارت شاخص / نمودار میله‌ای / خطی / قیف / ماتریس
    [MaxLength(10)] public string Size { get; set; } = "";           // S / M / L
    public int OrderNo { get; set; }
    [MaxLength(20)] public string? Color { get; set; }
    public decimal? WarnBelow { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>تعریف شاخص تحلیلی.</summary>
public class HrmAnlMetric
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(100)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Category { get; set; } = "";       // نیرو / جذب / عملکرد / توسعه / رفاه / ایمنی
    [MaxLength(30)] public string Source { get; set; } = "";         // فاز مرجع داده
    [MaxLength(20)] public string Unit { get; set; } = "";           // نفر / ریال / درصد / روز / امتیاز
    [MaxLength(20)] public string Direction { get; set; } = "";      // بالاتر بهتر / پایین‌تر بهتر
    [MaxLength(200)] public string? Formula { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>عکس وضعیت دوره‌ای شاخص‌ها.</summary>
public class HrmAnlSnapshot
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(7)] public string Period { get; set; } = "";          // ۱۴۰۵/۰۹
    [MaxLength(10)] public string SnapshotDate { get; set; } = "";
    [MaxLength(30)] public string Scope { get; set; } = "";          // سازمان / واحد / گروه
    [MaxLength(20)] public string Status { get; set; } = "";         // پیش‌نویس / نهایی
    [MaxLength(80)] public string? PreparedBy { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>مقدار یک شاخص در یک عکس وضعیت.</summary>
public class HrmAnlSnapshotValue
{
    public int Id { get; set; }
    public int SnapshotId { get; set; }
    public int MetricId { get; set; }
    public decimal Value { get; set; }
    public decimal TargetValue { get; set; }
    public int Percent { get; set; }                                  // محاسبه‌شده
    [MaxLength(20)] public string Status { get; set; } = "";          // بهتر / بدتر / بی‌تغییر
    [MaxLength(20)] public string Trend { get; set; } = "";           // صعودی / نزولی / ثابت
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>هدف کمی هر شاخص در هر دوره.</summary>
public class HrmAnlTarget
{
    public int Id { get; set; }
    public int MetricId { get; set; }
    [MaxLength(7)] public string Period { get; set; } = "";
    public decimal TargetValue { get; set; }
    public int TolerancePercent { get; set; }                         // ۰ تا ۵۰
    [MaxLength(80)] public string? OwnerName { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";           // فعال / بایگانی
}

/// <summary>قاعدهٔ هشدار روی یک شاخص.</summary>
public class HrmAnlAlertRule
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(100)] public string Title { get; set; } = "";
    public int MetricId { get; set; }
    [MaxLength(20)] public string Operator { get; set; } = "";         // بزرگ‌تر از / کوچک‌تر از / خارج از بازه / داخل بازه
    public decimal Threshold { get; set; }
    public decimal? Threshold2 { get; set; }
    [MaxLength(20)] public string Severity { get; set; } = "";         // بالا / متوسط / کم
    [MaxLength(200)] public string? Message { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>هشدار رخ‌داده.</summary>
public class HrmAnlAlert
{
    public int Id { get; set; }
    public int? RuleId { get; set; }
    public int MetricId { get; set; }
    [MaxLength(7)] public string Period { get; set; } = "";
    public decimal Value { get; set; }
    public decimal Threshold { get; set; }
    [MaxLength(20)] public string Severity { get; set; } = "";
    [MaxLength(200)] public string Message { get; set; } = "";
    [MaxLength(10)] public string DetectedDate { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";           // باز / بررسی‌شده / بسته
    [MaxLength(80)] public string? OwnerName { get; set; }
}

/// <summary>پیش‌بینی نیاز نیروی انسانی.</summary>
public class HrmAnlForecast
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(100)] public string UnitName { get; set; } = "";
    [MaxLength(7)] public string Period { get; set; } = "";
    [MaxLength(20)] public string Horizon { get; set; } = "";         // ۶ ماه / ۱ سال / ۳ سال
    [MaxLength(20)] public string Scenario { get; set; } = "";         // پایه / رشد / انقباض
    public int CurrentHeadCount { get; set; }
    public int ExpectedExits { get; set; }
    public int ExpectedHires { get; set; }
    public int Gap { get; set; }                                      // محاسبه‌شده: نیاز + خروج − استخدام
    [MaxLength(20)] public string Status { get; set; } = "";           // کمبود / مازاد / متوازن
    [MaxLength(80)] public string? OwnerName { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>بینش تحلیلی مکتوب.</summary>
public class HrmAnlInsight
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(100)] public string Title { get; set; } = "";
    [MaxLength(7)] public string Period { get; set; } = "";
    [MaxLength(30)] public string Category { get; set; } = "";
    [MaxLength(400)] public string Body { get; set; } = "";
    [MaxLength(200)] public string? Action { get; set; }
    [MaxLength(80)] public string? OwnerName { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";           // پیش‌نویس / منتشرشده / آرشیو
}
