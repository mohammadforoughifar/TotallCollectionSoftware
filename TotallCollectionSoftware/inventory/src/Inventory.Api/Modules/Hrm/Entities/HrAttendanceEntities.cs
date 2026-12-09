using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۳ — حضور، شیفت و کارکرد (ماژول منابع انسانی)
// ورودی: تردد + شیفت + تقویم فاز ۱ + پرسنل فاز ۲ · خروجی: کارکرد ماهانه برای فاز ۴
// =====================================================================

/// <summary>الگوی شیفت — ساعت کاری، استراحت، مهلت تأخیر و ضرایب</summary>
public class HrmAttShift
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(60)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";
    [MaxLength(5)] public string StartTime { get; set; } = "";
    [MaxLength(5)] public string EndTime { get; set; } = "";
    public int BreakMinutes { get; set; }
    public int GraceInMinutes { get; set; }
    public int GraceOutMinutes { get; set; }
    public decimal OvertimeFactor { get; set; }
    public decimal NightFactor { get; set; }
    [MaxLength(8)] public string? ColorHex { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>روزهای هفتهٔ هر شیفت (۰=شنبه … ۶=جمعه)</summary>
public class HrmAttShiftDay
{
    public int Id { get; set; }
    public int ShiftId { get; set; }
    public byte WeekDay { get; set; }
    public bool IsWorkday { get; set; }
    [MaxLength(5)] public string? StartTime { get; set; }
    [MaxLength(5)] public string? EndTime { get; set; }
    public int BreakMinutes { get; set; }
}

/// <summary>تخصیص شیفت به پرسنل در یک بازهٔ تاریخ</summary>
public class HrmAttAssignment
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public int ShiftId { get; set; }
    [MaxLength(10)] public string FromDate { get; set; } = "";
    [MaxLength(10)] public string? ToDate { get; set; }
    public bool IsPrimary { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>تردد خام — ورود/خروج با منبع ثبت، موقعیت جغرافیایی و تصویر سلفی</summary>
public class HrmAttPunch
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(10)] public string WorkDate { get; set; } = "";
    [MaxLength(5)] public string PunchTime { get; set; } = "";
    [MaxLength(10)] public string Kind { get; set; } = "";
    [MaxLength(20)] public string Source { get; set; } = "";
    [MaxLength(60)] public string? DeviceName { get; set; }
    public bool IsManual { get; set; }
    [MaxLength(200)] public string? Note { get; set; }

    // ── حضور و غیاب مکانی (Geofencing) + سلفی + تأیید مدیر ──
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public double? AccuracyMeters { get; set; }
    public int? GeofenceId { get; set; }
    [MaxLength(80)] public string? GeofenceTitle { get; set; }
    public double? DistanceMeters { get; set; }
    public bool IsOutsideGeofence { get; set; }
    [MaxLength(24)] public string? ApprovalStatus { get; set; }
    [MaxLength(80)] public string? ApproverName { get; set; }
    public DateTime? ApprovedAt { get; set; }
    [MaxLength(260)] public string? SelfiePath { get; set; }
    [MaxLength(45)] public string? ClientIp { get; set; }
    [MaxLength(120)] public string? DeviceInfo { get; set; }
    [MaxLength(160)] public string? RiskFlag { get; set; }
    public int? CreatedByUserId { get; set; }
}

/// <summary>محدودهٔ جغرافیایی مجاز (Geofence) روی نقشه برای ثبت تردد موبایل و وب‌کم</summary>
public class HrmAttGeofence
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(200)] public string? Address { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    /// <summary>شعاع مجاز به متر. حداقل مجاز ۵ متر است (نه ۲۵) تا محدوده‌های کوچک دقیق بمانند.</summary>
    public int RadiusMeters { get; set; } = 150;
    public bool RequireSelfie { get; set; } = true;
    /// <summary>AllowWithFlag = اجازه ثبت با برچسب خارج از محدوده / نیازمند تأیید مدیر · Block = مسدود</summary>
    [MaxLength(20)] public string OutsidePolicy { get; set; } = "AllowWithFlag";
    /// <summary>اختیاری: پیشوندهای IP دفتر (جداشده با کاما) برای مواقع ضعف GPS داخل ساختمان</summary>
    [MaxLength(200)] public string? AllowedIpPrefixes { get; set; }
    /// <summary>اختیاری: تخصیص به یک واحد سازمانی (null = همهٔ پرسنل)</summary>
    public int? OrgUnitId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>کارکرد روزانهٔ محاسبه‌شده — خروجی موتور از تردد + شیفت + تقویم + مرخصی</summary>
public class HrmAttDaily
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(10)] public string WorkDate { get; set; } = "";
    public int? ShiftId { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";
    [MaxLength(5)] public string? FirstIn { get; set; }
    [MaxLength(5)] public string? LastOut { get; set; }
    public int WorkedMinutes { get; set; }
    public int LateMinutes { get; set; }
    public int EarlyLeaveMinutes { get; set; }
    public int OvertimeMinutes { get; set; }
    public int BreakMinutes { get; set; }
    [MaxLength(20)] public string? LeaveTypeCode { get; set; }
    public bool IsHoliday { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>جمع ماهانهٔ کارکرد — ورودی فاز ۴ (حقوق و دستمزد)</summary>
public class HrmAttMonthly
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public short Year { get; set; }
    public byte MonthNo { get; set; }
    public int WorkDays { get; set; }
    public int PresentDays { get; set; }
    public int AbsentDays { get; set; }
    public int LeaveDays { get; set; }
    public int MissionDays { get; set; }
    public int LateMinutes { get; set; }
    public int EarlyLeaveMinutes { get; set; }
    public int OvertimeMinutes { get; set; }
    public int PayableMinutes { get; set; }
    public DateTime CalcAt { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";
}

/// <summary>انواع مرخصی — سقف سالانه و اثر حقوقی</summary>
public class HrmAttLeaveType
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(60)] public string Title { get; set; } = "";
    public bool IsPaid { get; set; }
    public decimal AnnualQuotaDays { get; set; }
    public int MaxPerRequestDays { get; set; }
    public bool NeedsDoc { get; set; }
    public bool AffectsPayroll { get; set; }
    [MaxLength(8)] public string? ColorHex { get; set; }
}

/// <summary>ماندهٔ مرخصی هر پرسنل در سال</summary>
public class HrmAttLeaveBalance
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public short Year { get; set; }
    [MaxLength(20)] public string LeaveTypeCode { get; set; } = "";
    public decimal EntitledDays { get; set; }
    public decimal UsedDays { get; set; }
    public decimal RemainingDays { get; set; }
    public decimal CarriedDays { get; set; }
}

/// <summary>درخواست مرخصی/مأموریت (روزانه و ساعتی) با گردش تأیید</summary>
public class HrmAttLeaveRequest
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(20)] public string LeaveTypeCode { get; set; } = "";
    [MaxLength(10)] public string FromDate { get; set; } = "";
    [MaxLength(10)] public string ToDate { get; set; } = "";
    public decimal Days { get; set; }
    /// <summary>مرخصی ساعتی (true) یا روزانه (false)</summary>
    public bool IsHourly { get; set; }
    [MaxLength(5)] public string? FromTime { get; set; }
    [MaxLength(5)] public string? ToTime { get; set; }
    public int DurationMinutes { get; set; }
    [MaxLength(200)] public string? Reason { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";
    [MaxLength(80)] public string? ApproverName { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>درخواست اصلاح تردد (فراموشی، اصلاح ساعت، مأموریت) با تأیید</summary>
public class HrmAttException
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(10)] public string WorkDate { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";
    [MaxLength(5)] public string? RequestedIn { get; set; }
    [MaxLength(5)] public string? RequestedOut { get; set; }
    [MaxLength(200)] public string? Reason { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";
    [MaxLength(80)] public string? ApproverName { get; set; }
    [MaxLength(10)] public string? ActionDate { get; set; }
}
