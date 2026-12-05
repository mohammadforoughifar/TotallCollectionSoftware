using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۱۴ — توسعه و جانشین‌پروری (Hrm_SUC_*)
// مسیر شغلی، استخر استعداد، پست کلیدی، جانشین، ارزیابی شایستگی، برنامهٔ توسعه.
// =====================================================================

/// <summary>مسیر شغلی (خانوادهٔ شغلی با سطوح پیاپی).</summary>
public class HrmSucTrack
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(100)] public string Title { get; set; } = "";
    [MaxLength(40)] public string Family { get; set; } = "";        // فنی / مالی / فروش / اداری / عمومی
    [MaxLength(200)] public string? Description { get; set; }
    [MaxLength(80)] public string? OwnerName { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";        // فعال / غیرفعال
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>سطح داخل مسیر شغلی (نردبان ارتقا).</summary>
public class HrmSucTrackLevel
{
    public int Id { get; set; }
    public int TrackId { get; set; }
    public int LevelNo { get; set; }
    [MaxLength(100)] public string Title { get; set; } = "";
    public int MinYears { get; set; }
    [MaxLength(30)] public string RequiredEducation { get; set; } = "";
    [MaxLength(200)] public string? RequiredSkills { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>استخر استعداد.</summary>
public class HrmSucPool
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Scope { get; set; } = "";         // سازمانی / واحد / گروه
    [MaxLength(80)] public string? OwnerName { get; set; }
    [MaxLength(4)] public string TargetYear { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";        // فعال / بسته
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>عضو استخر استعداد (۹ جعبه).</summary>
public class HrmSucMember
{
    public int Id { get; set; }
    public int PoolId { get; set; }
    public int? PersonId { get; set; }
    [MaxLength(120)] public string FullName { get; set; } = "";
    [MaxLength(80)] public string? PositionTitle { get; set; }
    public int? OrgUnitId { get; set; }
    public int Performance { get; set; }                            // ۱ تا ۵
    public int Potential { get; set; }                              // ۱ تا ۵
    [MaxLength(30)] public string Box { get; set; } = "";            // نام خانهٔ ۹ جعبه (محاسبه‌شده)
    [MaxLength(2)] public string Tier { get; set; } = "";            // A / B / C
    [MaxLength(10)] public string JoinedDate { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";         // فعال / خارج‌شده
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>پست کلیدی سازمان.</summary>
public class HrmSucKeyPosition
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(100)] public string Title { get; set; } = "";
    public int? OrgUnitId { get; set; }
    [MaxLength(120)] public string? IncumbentName { get; set; }
    [MaxLength(20)] public string Criticality { get; set; } = "";    // بحرانی / مهم / عادی
    [MaxLength(20)] public string VacancyRisk { get; set; } = "";    // بالا / متوسط / کم
    public int ImpactScore { get; set; }                             // ۱ تا ۱۰۰
    [MaxLength(20)] public string Status { get; set; } = "";         // فعال / غیرفعال
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>جانشین یک پست کلیدی.</summary>
public class HrmSucSuccessor
{
    public int Id { get; set; }
    public int KeyPositionId { get; set; }
    public int? MemberId { get; set; }
    [MaxLength(120)] public string FullName { get; set; } = "";
    [MaxLength(30)] public string Readiness { get; set; } = "";      // باند آمادگی
    public int ReadinessPercent { get; set; }                        // محاسبه‌شده از باند
    public int Rank { get; set; }                                    // رتبهٔ خودکار در همان پست
    [MaxLength(20)] public string Status { get; set; } = "";         // فعال / خارج‌شده
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>ارزیابی شایستگی اعضای استخر.</summary>
public class HrmSucAssessment
{
    public int Id { get; set; }
    public int MemberId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(10)] public string AssessDate { get; set; } = "";
    [MaxLength(60)] public string Competency { get; set; } = "";
    public decimal Score { get; set; }
    public decimal MaxScore { get; set; }
    public decimal PassScore { get; set; }
    public int Percent { get; set; }                                 // محاسبه‌شده
    [MaxLength(20)] public string Result { get; set; } = "";         // قبول / رد / نیاز به توسعه
    [MaxLength(80)] public string? EvaluatorName { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>برنامهٔ توسعهٔ فردی (IDP).</summary>
public class HrmSucDevPlan
{
    public int Id { get; set; }
    public int MemberId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(10)] public string StartDate { get; set; } = "";
    [MaxLength(10)] public string EndDate { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";         // پیش‌نویس / در جریان / تکمیل‌شده / متوقف
    public int ProgressPercent { get; set; }                          // میانگین اقدام‌ها
    [MaxLength(80)] public string? OwnerName { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>اقدام توسعه‌ای داخل برنامه.</summary>
public class HrmSucPlanItem
{
    public int Id { get; set; }
    public int PlanId { get; set; }
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";           // آموزش / چرخش شغلی / منتورینگ / پروژهٔ ویژه / مربیگری / خودآموزی
    [MaxLength(10)] public string DueDate { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";         // شروع نشده / در جریان / انجام‌شده / لغوشده
    public int ProgressPercent { get; set; }
    public decimal Cost { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>جلسهٔ کالیبراسیون/بازبینی استعداد.</summary>
public class HrmSucReview
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(10)] public string ReviewDate { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";           // کالیبراسیون استخر / بازبینی جانشینی / بازبینی سالانه
    [MaxLength(80)] public string ChairName { get; set; } = "";
    public int? PoolId { get; set; }
    public int Participants { get; set; }
    public int Decisions { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";         // برنامه‌ریزی‌شده / برگزارشده / لغوشده
    [MaxLength(200)] public string? Note { get; set; }
}
