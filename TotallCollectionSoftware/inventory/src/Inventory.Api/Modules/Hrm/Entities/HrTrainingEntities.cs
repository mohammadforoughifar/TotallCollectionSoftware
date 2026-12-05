using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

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

// =====================================================================
// جداول توسعهٔ ISO 10015 (مرحله ۱): استاندارد مشاغل، درخواست واحدها، نیازسنجی TNA، بودجه و ریزبرآورد هزینه
// =====================================================================

/// <summary>استاندارد آموزشی مشاغل / دوره‌های مورد نیاز هر پست یا واحد سازمانی (مبنای ماتریس آموزشی)</summary>
public class HrmLmsJobRequirement
{
    public int Id { get; set; }
    /// <summary>پست سازمانی هدف (null = کل واحد یا کل سازمان)</summary>
    public int? PositionId { get; set; }
    /// <summary>واحد سازمانی هدف (null = همهٔ واحدها)</summary>
    public int? OrgUnitId { get; set; }
    public int CourseId { get; set; }
    /// <summary>الزامی بدو استخدام / الزامی قانونی-ایمنی / تخصصی شغلی / توسعه‌ای</summary>
    [MaxLength(36)] public string RequirementKind { get; set; } = "تخصصی شغلی";
    /// <summary>اولویت: ۳=بحرانی، ۲=مهم، ۱=عادی</summary>
    public int Priority { get; set; } = 2;
    /// <summary>دورهٔ بازآموزی به ماه (مثلاً ۲۴ ماه؛ ۰ = بدون نیاز به بازآموزی)</summary>
    public int RefresherMonths { get; set; }
    public bool IsMandatory { get; set; } = true;
    public bool IsActive { get; set; } = true;
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>درخواست دوره و آموزش توسط مدیران واحدها با گردش تأیید ۳ مرحله‌ای (مدیر واحد ← آموزش ← مالی/مدیرعامل)</summary>
public class HrmLmsUnitRequest
{
    public int Id { get; set; }
    [MaxLength(24)] public string Code { get; set; } = "";
    public short Year { get; set; }
    public int OrgUnitId { get; set; }
    [MaxLength(80)] public string RequestedByName { get; set; } = "";
    public int? RequestedByUserId { get; set; }
    public int? CourseId { get; set; }
    [MaxLength(140)] public string ProposedTitle { get; set; } = "";
    /// <summary>فهرست شناسهٔ پرسنل هدف (جداشده با کاما)</summary>
    [MaxLength(500)] public string TargetPersonIds { get; set; } = "";
    public int TargetCount { get; set; }
    /// <summary>فوری / بالا / عادی</summary>
    [MaxLength(16)] public string Priority { get; set; } = "بالا";
    [MaxLength(20)] public string PreferredQuarter { get; set; } = "پاییز";
    public decimal EstimatedCost { get; set; }
    [MaxLength(300)] public string? Justification { get; set; }
    /// <summary>۱=مدیر واحد، ۲=واحد آموزش، ۳=مالی/مدیرعامل، ۴=تأیید نهایی، -۱=ردشده</summary>
    public int WorkflowStep { get; set; } = 1;
    [MaxLength(40)] public string Status { get; set; } = "در انتظار مدیر واحد";
    [MaxLength(80)] public string? UnitManagerApprover { get; set; }
    [MaxLength(80)] public string? TrainingApprover { get; set; }
    [MaxLength(80)] public string? FinanceApprover { get; set; }
    [MaxLength(200)] public string? RejectReason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>نیازسنجی آموزشی تجمیع‌شده (TNA) از ماتریس، ارزیابی عملکرد، درخواست واحدها و استراتژیک</summary>
public class HrmLmsNeed
{
    public int Id { get; set; }
    public short Year { get; set; }
    /// <summary>ماتریس شغلی / ارزیابی عملکرد / درخواست واحد / استراتژیک</summary>
    [MaxLength(30)] public string Source { get; set; } = "ماتریس شغلی";
    public int? OrgUnitId { get; set; }
    public int? CourseId { get; set; }
    [MaxLength(140)] public string Title { get; set; } = "";
    [MaxLength(20)] public string? CompetencyCode { get; set; }
    public int TargetCount { get; set; }
    public int PriorityScore { get; set; } = 60;
    public decimal EstimatedHours { get; set; }
    public decimal EstimatedCost { get; set; }
    /// <summary>شناسایی‌شده / اولویت‌بندی‌شده / برنامه‌ریزی‌شده / اجراشده / معلق</summary>
    [MaxLength(24)] public string Status { get; set; } = "شناسایی‌شده";
    public int? UnitRequestId { get; set; }
    [MaxLength(220)] public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>بودجهٔ آموزشی مصوب سالانه به تفکیک واحد سازمانی</summary>
public class HrmLmsBudget
{
    public int Id { get; set; }
    public short Year { get; set; }
    public int OrgUnitId { get; set; }
    public decimal ApprovedAmount { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>ماشین‌حساب ریزبرآورد هزینهٔ دوره (مستقیم + غیرمستقیم + مقایسه با هزینهٔ واقعی)</summary>
public class HrmLmsCostEstimate
{
    public int Id { get; set; }
    public short Year { get; set; }
    public int? CourseId { get; set; }
    [MaxLength(140)] public string Title { get; set; } = "";
    public int? OrgUnitId { get; set; }
    public int Headcount { get; set; } = 10;
    public decimal Hours { get; set; } = 16;
    public decimal InstructorFee { get; set; }
    public decimal VenueFee { get; set; }
    public decimal CateringFee { get; set; }
    public decimal MaterialsFee { get; set; }
    public decimal ExamCertFee { get; set; }
    public decimal TravelMiscFee { get; set; }
    public decimal IndirectCost { get; set; }
    public decimal TotalDirect { get; set; }
    public decimal TotalEstimated { get; set; }
    public decimal ActualCost { get; set; }
    /// <summary>برآورد اولیه / مصوب مالی / اجرا و تسویه</summary>
    [MaxLength(24)] public string Status { get; set; } = "برآورد اولیه";
    [MaxLength(220)] public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// =====================================================================
// جداول توسعهٔ ISO 10015 (مرحله ۲): ارزیابی ۴ سطحی کرک‌پاتریک و گواهینامهٔ رسمی
// =====================================================================

/// <summary>ارزیابی اثربخشی ۴ سطحی کرک‌پاتریک (L1 واکنش، L2 پیش/پس‌آزمون، L3 رفتار سرپرست، L4 نتایج/ROI)</summary>
public class HrmLmsEvaluation
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public int? PersonId { get; set; }
    public int? EnrollmentId { get; set; }
    /// <summary>۱=واکنش (Reaction)، ۲=یادگیری (Learning)، ۳=رفتار شغلی (Behavior)، ۴=نتایج سازمانی (Results)</summary>
    public int Level { get; set; } = 1;
    [MaxLength(10)] public string EvalDate { get; set; } = "";
    [MaxLength(80)] public string EvaluatorName { get; set; } = "";
    /// <summary>معیارهای ۱ تا ۵ برای L1 (محتوا، مدرس، کاربرد، امکانات) یا L3 (به‌کارگیری، کاهش خطا، سرعت، انتقال دانش)</summary>
    public int Metric1 { get; set; }
    public int Metric2 { get; set; }
    public int Metric3 { get; set; }
    public int Metric4 { get; set; }
    /// <summary>امتیاز نهایی نرمال‌شده (۰ تا ۱۰۰)</summary>
    public decimal OverallScore { get; set; }
    /// <summary>L2: نمرهٔ پیش‌آزمون (۰ تا ۱۰۰)</summary>
    public decimal? PreTestScore { get; set; }
    /// <summary>L2: نمرهٔ پس‌آزمون (۰ تا ۱۰۰)</summary>
    public decimal? PostTestScore { get; set; }
    /// <summary>L2: رشد یادگیری = Post - Pre</summary>
    public decimal? LearningGain { get; set; }
    /// <summary>L3: تاریخ سررسید ارزیابی رفتار توسط سرپرست (۳۰ تا ۹۰ روز بعد از دوره)</summary>
    [MaxLength(10)] public string? FollowUpDueDate { get; set; }
    /// <summary>L4: عنوان KPI هدف سازمانی</summary>
    [MaxLength(120)] public string? KpiTitle { get; set; }
    public decimal? KpiBefore { get; set; }
    public decimal? KpiAfter { get; set; }
    /// <summary>L4: برآورد ریالی منافع حاصل از آموزش (برای محاسبهٔ ROI)</summary>
    public decimal? EstimatedBenefit { get; set; }
    /// <summary>L4: هزینهٔ مبنا جهت محاسبهٔ ROI</summary>
    public decimal? BaseCost { get; set; }
    /// <summary>L4: نرخ بازگشت سرمایه Phillips L5 ROI (%)</summary>
    public decimal? RoiPercent { get; set; }
    [MaxLength(400)] public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>گواهینامهٔ رسمی پایان دوره آموزشی با شمارهٔ یکتا و کد استعلام اصالت</summary>
public class HrmLmsCertificate
{
    public int Id { get; set; }
    [MaxLength(40)] public string CertificateNo { get; set; } = "";
    [MaxLength(20)] public string VerifyCode { get; set; } = "";
    public int EnrollmentId { get; set; }
    public int CourseId { get; set; }
    public int PersonId { get; set; }
    [MaxLength(10)] public string IssueDate { get; set; } = "";
    [MaxLength(10)] public string? ExpiryDate { get; set; }
    public decimal FinalScore { get; set; }
    public decimal AttendancePercent { get; set; }
    public decimal CourseHours { get; set; }
    [MaxLength(80)] public string? InstructorName { get; set; }
    [MaxLength(80)] public string SignerTitle { get; set; } = "مدیر آموزش و توسعه سرمایه انسانی";
    [MaxLength(80)] public string SignerName { get; set; } = "مدیریت منابع انسانی";
    /// <summary>صادرشده / ابطال‌شده</summary>
    [MaxLength(20)] public string Status { get; set; } = "صادرشده";
    [MaxLength(200)] public string? RevokeReason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
