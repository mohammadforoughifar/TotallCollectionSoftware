using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۱۳ — کارگزینی و جذب استعداد (ماژول منابع انسانی)
// ورودی: ساختار سازمانی و پست‌های فاز ۱ · خروجی: استخدام و پروندهٔ پرسنلی فاز ۲
// زنجیره: درخواست نیرو → آگهی → کاندید → درخواست شغلی → مصاحبه/آزمون
//         → پیشنهاد شغلی → استخدام (تبدیل به پرسنل).
// همهٔ جدول‌ها پیشوند Hrm_REC_ دارند.
// =====================================================================

/// <summary>درخواست نیرو — نیاز واحد سازمانی با تعداد، نوع استخدام و اولویت؛ در گردش تأیید</summary>
public class HrmRecRequisition
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Title { get; set; } = "";
    public int? OrgUnitId { get; set; }
    [MaxLength(80)] public string? PositionTitle { get; set; }
    public int HeadCount { get; set; }
    [MaxLength(30)] public string EmploymentType { get; set; } = "";   // رسمی / پیمانی / قراردادی / ساعتی
    [MaxLength(20)] public string Priority { get; set; } = "";         // فوری / عادی / کم‌اهمیت
    [MaxLength(10)] public string RequestDate { get; set; } = "";
    [MaxLength(10)] public string NeededBy { get; set; } = "";
    public decimal MonthlyBudget { get; set; }                          // سقف حقوق ماهانهٔ مصوب (ریال)
    [MaxLength(80)] public string RequesterName { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";            // پیش‌نویس / در انتظار تأیید / تأییدشده / ردشده / بسته
    [MaxLength(80)] public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    [MaxLength(200)] public string? Reason { get; set; }
}

/// <summary>گردش تأیید درخواست نیرو — مرحله، نقش و اقدام تأییدکننده</summary>
public class HrmRecApproval
{
    public int Id { get; set; }
    public int RequisitionId { get; set; }
    public int Step { get; set; }
    [MaxLength(60)] public string RoleName { get; set; } = "";
    [MaxLength(80)] public string? ApproverName { get; set; }
    [MaxLength(20)] public string Action { get; set; } = "";            // تأیید / رد
    [MaxLength(10)] public string? ActionDate { get; set; }
    [MaxLength(200)] public string? Comment { get; set; }
}

/// <summary>کانال جذب — سایت، شبکهٔ اجتماعی، معرفی، دانشگاه، آژانس با هزینهٔ هر کانال</summary>
public class HrmRecChannel
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(60)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";             // سایت آگهی / شبکهٔ اجتماعی / معرفی همکار / دانشگاه / آژانس
    public decimal Cost { get; set; }                                    // هزینهٔ ثابت انتشار/کارمزد (ریال)
    [MaxLength(200)] public string? Note { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>آگهی شغلی — هر درخواست نیرو می‌تواند چند آگهی در کانال‌های مختلف داشته باشد</summary>
public class HrmRecVacancy
{
    public int Id { get; set; }
    public int RequisitionId { get; set; }
    public int? ChannelId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(10)] public string PublishDate { get; set; } = "";
    [MaxLength(10)] public string CloseDate { get; set; } = "";
    public int HeadCount { get; set; }
    [MaxLength(30)] public string MinEducation { get; set; } = "";      // دیپلم / کاردانی / کارشناسی / کارشناسی ارشد / دکتری
    public int MinExperienceYears { get; set; }
    public decimal SalaryFrom { get; set; }
    public decimal SalaryTo { get; set; }
    [MaxLength(80)] public string? HiringManager { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";           // پیش‌نویس / منتشرشده / بسته / لغوشده
    [MaxLength(300)] public string? Description { get; set; }
}

/// <summary>کاندید — هویت، تماس، تحصیلات، سابقه و حقوق درخواستی؛ منبع ورود از کانال</summary>
public class HrmRecCandidate
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(60)] public string FirstName { get; set; } = "";
    [MaxLength(60)] public string LastName { get; set; } = "";
    [MaxLength(10)] public string? NationalCode { get; set; }
    [MaxLength(20)] public string? Mobile { get; set; }
    [MaxLength(120)] public string? Email { get; set; }
    [MaxLength(30)] public string Education { get; set; } = "";        // دیپلم … دکتری
    [MaxLength(80)] public string? University { get; set; }
    [MaxLength(80)] public string? Major { get; set; }
    public int YearsExperience { get; set; }
    [MaxLength(80)] public string? CurrentEmployer { get; set; }
    public decimal ExpectedSalary { get; set; }
    public int? ChannelId { get; set; }
    [MaxLength(200)] public string? ResumePath { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";           // فعال / استخدام‌شده / رد‌شده / انصراف
    public DateTime CreatedAt { get; set; }
}

/// <summary>درخواست شغلی کاندید برای یک آگهی — مرحلهٔ قیف، امتیاز و مسئول پیگیری</summary>
public class HrmRecApplication
{
    public int Id { get; set; }
    public int CandidateId { get; set; }
    public int VacancyId { get; set; }
    [MaxLength(10)] public string AppliedDate { get; set; } = "";
    [MaxLength(20)] public string Stage { get; set; } = "";            // دریافت / غربالگری / مصاحبه / آزمون / پیشنهاد / استخدام / رد
    public int Score { get; set; }                                       // ۰ تا ۱۰۰ — امتیاز کل ارزیابی
    [MaxLength(80)] public string? OwnerName { get; set; }
    [MaxLength(200)] public string? RejectionReason { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>مصاحبه — دور، نوع، زمان، مصاحبه‌گر و نتیجه با امتیاز</summary>
public class HrmRecInterview
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public int Round { get; set; }
    [MaxLength(30)] public string Kind { get; set; } = "";             // فنی / رفتاری / مدیریتی / پنل
    [MaxLength(10)] public string ScheduledDate { get; set; } = "";
    [MaxLength(5)] public string? ScheduledTime { get; set; }
    [MaxLength(80)] public string InterviewerName { get; set; } = "";
    [MaxLength(20)] public string Mode { get; set; } = "";             // حضوری / آنلاین / تلفنی
    public decimal Score { get; set; }
    public decimal MaxScore { get; set; }
    [MaxLength(20)] public string Result { get; set; } = "";           // در انتظار / قبول / رد / مشروط
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>آزمون و ارزیابی — آزمون فنی، شخصیت، زبان با نمره، نمرهٔ قبولی و نتیجه</summary>
public class HrmRecAssessment
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";             // آزمون فنی / شخصیت / زبان / سنجش تخصصی
    [MaxLength(10)] public string TestDate { get; set; } = "";
    public decimal Score { get; set; }
    public decimal MaxScore { get; set; }
    public decimal PassScore { get; set; }
    [MaxLength(20)] public string Result { get; set; } = "";           // قبول / رد
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>پیشنهاد شغلی — شماره، حقوق پیشنهادی، مزایا، تاریخ شروع و پذیرش/رد</summary>
public class HrmRecOffer
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    [MaxLength(20)] public string OfferNo { get; set; } = "";
    [MaxLength(10)] public string OfferDate { get; set; } = "";
    [MaxLength(80)] public string PositionTitle { get; set; } = "";
    public decimal GrossSalary { get; set; }
    public decimal Benefits { get; set; }
    [MaxLength(10)] public string StartDate { get; set; } = "";
    [MaxLength(10)] public string ExpiryDate { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";           // پیش‌نویس / ارسال‌شده / پذیرش / رد / منقضی
    [MaxLength(10)] public string? DecidedDate { get; set; }
    [MaxLength(80)] public string? RecruiterName { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>استخدام — تبدیل کاندید پذیرفته‌شده به پروندهٔ پرسنلی (فاز ۲) با کد پرسنلی و شروع همکاری</summary>
public class HrmRecHire
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public int? OfferId { get; set; }
    public int? PersonId { get; set; }
    [MaxLength(10)] public string HireDate { get; set; } = "";
    [MaxLength(20)] public string PersonnelCode { get; set; } = "";
    [MaxLength(30)] public string ContractType { get; set; } = "";     // رسمی / پیمانی / قراردادی / ساعتی
    [MaxLength(20)] public string OnboardingStatus { get; set; } = ""; // شروع نشده / در جریان / تکمیل‌شده
    [MaxLength(80)] public string? BuddyName { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}
