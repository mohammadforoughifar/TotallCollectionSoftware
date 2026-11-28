using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Data;

// =====================================================================
// فاز ۶ — آموزش و توسعه (ماژول منابع انسانی)
// ورودی: شکاف شایستگی فاز ۵ (Hrm_PRF_PersonCompetency) · خروجی: مهارت و برنامهٔ
// توسعهٔ فردی که همان شکاف‌ها را می‌پوشاند. همهٔ جدول‌ها پیشوند Hrm_LMS_ دارند.
// =====================================================================

/// <summary>دستهٔ آموزشی — گروه‌بندی دوره‌ها (عمومی، تخصصی، مدیریتی، ایمنی…)</summary>
public class HrmLmsCategory
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";
    public int SortNo { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>مدرس — داخلی یا بیرونی، با تخصص و امتیاز رضایت (۰ تا ۱۰۰)</summary>
public class HrmLmsInstructor
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string FullName { get; set; } = "";
    [MaxLength(20)] public string Kind { get; set; } = "";        // داخلی / خارجی
    [MaxLength(120)] public string? Expertise { get; set; }
    [MaxLength(30)] public string? Phone { get; set; }
    public int Rating { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>دورهٔ آموزشی — کد، دسته، مدرس، مدت، هزینه، ظرفیت و شایستگی هدف</summary>
public class HrmLmsCourse
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Title { get; set; } = "";
    public int CategoryId { get; set; }
    public int? InstructorId { get; set; }
    [MaxLength(20)] public string Kind { get; set; } = "";        // حضوری / آنلاین / ترکیبی
    [MaxLength(20)] public string Level { get; set; } = "";       // مقدماتی / متوسط / پیشرفته
    public decimal Hours { get; set; }
    public decimal Cost { get; set; }
    public int Capacity { get; set; }
    [MaxLength(20)] public string? PrereqCode { get; set; }
    [MaxLength(20)] public string? CompetencyCode { get; set; }    // شایستگی هدف (فاز ۵)
    public bool IsActive { get; set; } = true;
}

/// <summary>جلسهٔ دوره — تاریخ شمسی، ساعت شروع/پایان، اتاق و ظرفیت</summary>
public class HrmLmsSession
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public int No { get; set; }
    [MaxLength(10)] public string SessionDate { get; set; } = "";
    [MaxLength(5)] public string StartTime { get; set; } = "";
    [MaxLength(5)] public string EndTime { get; set; } = "";
    [MaxLength(60)] public string? Room { get; set; }
    public int Capacity { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";       // برگزارشده / در انتظار / لغو
}

/// <summary>ثبت‌نام — پیوند پرسنل (فاز ۲) و دوره، با پیشرفت و درصد حضور</summary>
public class HrmLmsEnrollment
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public int PersonId { get; set; }
    [MaxLength(10)] public string EnrolledDate { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";       // در حال گذراندن / تکمیل‌شده / انصراف
    public int Progress { get; set; }
    public decimal AttendancePercent { get; set; }
    public decimal Cost { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>حضور در جلسه — حاضر/غایب/تاخیر/مرخصی + دقیقهٔ تاخیر</summary>
public class HrmLmsAttendance
{
    public int Id { get; set; }
    public int EnrollmentId { get; set; }
    public int SessionId { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";
    public int MinutesLate { get; set; }
}

/// <summary>آزمون پایان دوره — نوع، تاریخ، نمرهٔ قبولی و بارم</summary>
public class HrmLmsExam
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(20)] public string Kind { get; set; } = "";         // کتبی / عملی / پروژه
    [MaxLength(10)] public string ExamDate { get; set; } = "";
    public decimal PassScore { get; set; }
    public decimal MaxScore { get; set; }
    public decimal Weight { get; set; }
}

/// <summary>نتیجهٔ آزمون — نمرهٔ فرد، قبول/رد و نوبت</summary>
public class HrmLmsExamResult
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    public int PersonId { get; set; }
    public decimal Score { get; set; }
    public bool IsPassed { get; set; }
    public int Attempt { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>مهارت/گواهی فرد — سطح ۱ تا ۵، منبع کسب و تاریخ انقضا</summary>
public class HrmLmsSkill
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(20)] public string SkillCode { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    public int Level { get; set; }
    [MaxLength(20)] public string Source { get; set; } = "";       // آموزش / آزمون / سابقه
    [MaxLength(10)] public string? CertifiedDate { get; set; }
    [MaxLength(10)] public string? ExpiryDate { get; set; }
}

/// <summary>برنامهٔ توسعهٔ فردی (IDP) — شکاف هدف، دورهٔ پیشنهادی، تاریخ هدف و پیشرفت</summary>
public class HrmLmsPlan
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(20)] public string? CompetencyCode { get; set; }
    public int? CourseId { get; set; }
    public int NeedGap { get; set; }
    [MaxLength(160)] public string Title { get; set; } = "";
    [MaxLength(10)] public string TargetDate { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";       // در جریان / تکمیل‌شده / متوقف
    [MaxLength(80)] public string? Owner { get; set; }
    public int Progress { get; set; }
}
