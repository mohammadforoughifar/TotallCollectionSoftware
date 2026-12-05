using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۹ — گزارش‌ها و داشبورد مدیریتی (ماژول منابع انسانی)
// ورودی: دادهٔ همهٔ فازهای ۱ تا ۸ · خروجی: تعریف گزارش، داشبورد و ویجت،
// شاخص کلیدی (KPI) و عکس لحظه‌ای، زمان‌بندی ارسال، اجرای گزارش،
// خروجی PDF/Excel، هشدار آستانه و کارت امتیاز واحدها.
// همهٔ جدول‌ها پیشوند Hrm_RPT_ دارند.
// =====================================================================

/// <summary>تعریف گزارش — از کدام جدول، چه ستون‌هایی، با چه فیلتر و چه فرمتی</summary>
public class HrmRptDefinition
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Category { get; set; } = "";      // پرسنلی / حقوق / حضور / عملکرد / آموزش / رفاه / روابط کار
    [MaxLength(60)] public string Source { get; set; } = "";        // جدول مبدأ
    [MaxLength(300)] public string Columns { get; set; } = "";      // ستون‌ها با کاما
    [MaxLength(200)] public string? FilterText { get; set; }
    [MaxLength(10)] public string Format { get; set; } = "Excel";   // Excel / PDF / CSV
    [MaxLength(40)] public string Access { get; set; } = "";        // نقش‌های مجاز
    public bool IsSystem { get; set; }
    [MaxLength(300)] public string? Description { get; set; }
    [MaxLength(19)] public string? LastRunAt { get; set; }
}

/// <summary>داشبورد — مجموعه‌ای از ویجت‌ها برای یک مخاطب</summary>
public class HrmRptDashboard
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(60)] public string Audience { get; set; } = "";      // مدیرعامل / مدیر منابع انسانی / سرپرست واحد
    [MaxLength(20)] public string Layout { get; set; } = "3x2";     // چیدمان شبکه
    public bool IsDefault { get; set; }
    [MaxLength(200)] public string? Description { get; set; }
}

/// <summary>ویجت داشبورد — کارت، میله، دونات، خطی یا جدول متصل به یک شاخص</summary>
public class HrmRptWidget
{
    public int Id { get; set; }
    public int DashboardId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(20)] public string Kind { get; set; } = "کارت";      // کارت / میله / دونات / خطی / جدول
    [MaxLength(20)] public string? KpiCode { get; set; }
    public int Position { get; set; }
    public int Span { get; set; } = 1;
    [MaxLength(120)] public string? Note { get; set; }
}

/// <summary>شاخص کلیدی عملکرد — واحد، جهت مطلوب، فرمول و هدف</summary>
public class HrmRptKpi
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(100)] public string Title { get; set; } = "";
    [MaxLength(20)] public string Unit { get; set; } = "";          // نفر / ریال / درصد / روز / ساعت
    [MaxLength(10)] public string Direction { get; set; } = "بالاتر"; // بالاتر / پایین‌تر
    [MaxLength(200)] public string Formula { get; set; } = "";
    public decimal Target { get; set; }
    [MaxLength(30)] public string Category { get; set; } = "";
    public int Decimals { get; set; }
}

/// <summary>عکس لحظه‌ای شاخص در یک دوره (۱۴۰۵/۰۴ … ۱۴۰۵/۰۹)</summary>
public class HrmRptSnapshot
{
    public int Id { get; set; }
    [MaxLength(20)] public string KpiCode { get; set; } = "";
    [MaxLength(7)] public string Period { get; set; } = "";
    public decimal Value { get; set; }
    public decimal TargetValue { get; set; }
    [MaxLength(19)] public string CapturedAt { get; set; } = "";
}

/// <summary>زمان‌بندی ارسال گزارش — تناوب، ساعت، کانال و گیرندگان</summary>
public class HrmRptSchedule
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(20)] public string ReportCode { get; set; } = "";
    [MaxLength(20)] public string Frequency { get; set; } = "ماهانه";  // روزانه / هفتگی / ماهانه
    [MaxLength(5)] public string SendTime { get; set; } = "08:00";
    [MaxLength(20)] public string Channel { get; set; } = "ایمیل";      // ایمیل / پیامک / داخل سامانه
    [MaxLength(300)] public string Recipients { get; set; } = "";
    public bool IsActive { get; set; }
    [MaxLength(19)] public string? LastSentAt { get; set; }
}

/// <summary>اجرای گزارش — تاریخ، مدت، تعداد ردیف و وضعیت</summary>
public class HrmRptRun
{
    public int Id { get; set; }
    [MaxLength(20)] public string ReportCode { get; set; } = "";
    [MaxLength(19)] public string RunAt { get; set; } = "";
    public int DurationMs { get; set; }
    public int RowCount { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "موفق";     // موفق / ناموفق
    [MaxLength(80)] public string? RequestedBy { get; set; }
    [MaxLength(120)] public string? ParamText { get; set; }
}

/// <summary>خروجی گرفته‌شده — فرمت، نام فایل، حجم و وضعیت</summary>
public class HrmRptExport
{
    public int Id { get; set; }
    [MaxLength(20)] public string ReportCode { get; set; } = "";
    [MaxLength(10)] public string Format { get; set; } = "Excel";
    [MaxLength(120)] public string FileName { get; set; } = "";
    public int SizeKb { get; set; }
    [MaxLength(19)] public string ExportedAt { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "آماده";
    [MaxLength(80)] public string? By { get; set; }
}

/// <summary>هشدار آستانه — وقتی شاخص از حد عبور کند</summary>
public class HrmRptAlert
{
    public int Id { get; set; }
    [MaxLength(20)] public string KpiCode { get; set; } = "";
    [MaxLength(4)] public string Operator { get; set; } = ">";       // > / <
    public decimal Threshold { get; set; }
    [MaxLength(20)] public string Severity { get; set; } = "متوسط";  // کم / متوسط / بحرانی
    [MaxLength(200)] public string Message { get; set; } = "";
    public bool IsActive { get; set; }
    [MaxLength(19)] public string CreatedAt { get; set; } = "";
    [MaxLength(19)] public string? ResolvedAt { get; set; }
}

/// <summary>کارت امتیاز واحد سازمانی — امتیاز وزنی شاخص‌ها و رتبه</summary>
public class HrmRptScorecard
{
    public int Id { get; set; }
    [MaxLength(7)] public string Period { get; set; } = "";
    [MaxLength(80)] public string UnitName { get; set; } = "";
    [MaxLength(20)] public string KpiCode { get; set; } = "";
    public decimal Score { get; set; }
    public decimal Weight { get; set; }
    public int Rank { get; set; }
    [MaxLength(4)] public string Grade { get; set; } = "";           // A / B / C / D
}
