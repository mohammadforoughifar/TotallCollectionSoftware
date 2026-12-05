using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۱۲ — تحلیل استعداد و هوش مصنوعی — ماژول منابع انسانی
// ورودی: پروندهٔ پرسنلی، کارکرد، حقوق، ارزیابی عملکرد، شایستگی، آموزش،
// اخطارهای انضباطی و دادهٔ تاریخیِ مهاجرت‌شده در فاز ۱۱.
// خروجی: مدلِ نسخه‌دار، وزن ویژگی‌ها، پیش‌بینی ترک خدمت با عوامل مؤثر،
// جانشین‌پروری، مسیر شغلی، شکاف مهارتی، توصیهٔ اقدام، اجرای مدل و سناریو.
// همهٔ جدول‌ها پیشوند Hrm_AIT_ دارند.
// =====================================================================

/// <summary>مدل هوش مصنوعی — نسخه، الگوریتم، دقت و وضعیت چرخهٔ عمر</summary>
public class HrmAitModel
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";          // ترک خدمت / جانشین‌پروری / مسیر شغلی / شکاف مهارتی
    [MaxLength(20)] public string Version { get; set; } = "";       // 1.2.0
    [MaxLength(60)] public string Algorithm { get; set; } = "";     // رگرسیون لجستیک وزنی / امتیازدهی ترکیبی / KNN
    [MaxLength(20)] public string Status { get; set; } = "فعال";    // فعال / آزمایشی / بازنشسته
    [MaxLength(19)] public string? TrainedAt { get; set; }
    public int SampleSize { get; set; }
    public decimal Accuracy { get; set; }                            // درصد صحت روی دادهٔ آزمون
    public decimal Mae { get; set; }                                 // میانگین خطای مطلق
    public int HorizonMonths { get; set; }                            // افق پیش‌بینی (ماه)
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>ویژگی مدل — وزن، اهمیت و جهت اثر</summary>
public class HrmAitFeature
{
    public int Id { get; set; }
    [MaxLength(40)] public string Code { get; set; } = "";
    [MaxLength(100)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Category { get; set; } = "";       // جبران خدمت / رفتار / عملکرد / توسعه / زمینه
    [MaxLength(40)] public string Source { get; set; } = "";         // Hrm_PAY_Payslip / Hrm_ATT_Monthly …
    public decimal Weight { get; set; }                               // وزن در امتیاز نهایی (جمع ≈ ۱۰۰)
    public decimal Importance { get; set; }                           // اهمیت در مدل آموزش‌دیده
    [MaxLength(20)] public string Direction { get; set; } = "کاهش‌دهنده خطر"; // کاهش‌دهنده خطر / افزایش‌دهنده خطر
    public bool IsActive { get; set; } = true;
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>پیش‌بینی ترک خدمت یک پرسنل در یک افق زمانی</summary>
public class HrmAitPrediction
{
    public int Id { get; set; }
    [MaxLength(20)] public string ModelCode { get; set; } = "";
    public int PersonId { get; set; }
    public int RiskScore { get; set; }                                // ۰..۱۰۰
    [MaxLength(20)] public string RiskBand { get; set; } = "کم";      // کم / متوسط / زیاد / بحرانی
    public int Confidence { get; set; }                               // ۰..۱۰۰
    public int HorizonMonths { get; set; }
    [MaxLength(60)] public string TopFactorCode { get; set; } = "";
    [MaxLength(20)] public string Trend { get; set; } = "ثابت";       // صعودی / ثابت / نزولی
    public int PreviousScore { get; set; }
    [MaxLength(19)] public string PredictedAt { get; set; } = "";
    [MaxLength(30)] public string ActionKind { get; set; } = "پایش";  // پایش / مذاکرهٔ ماندگاری / برنامهٔ توسعه / جانشین‌پروری
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>عامل مؤثر بر یک پیش‌بینی — مقدار، سهم و توضیح</summary>
public class HrmAitScoreFactor
{
    public int Id { get; set; }
    public int PredictionId { get; set; }
    [MaxLength(40)] public string FactorCode { get; set; } = "";
    [MaxLength(100)] public string Title { get; set; } = "";
    [MaxLength(60)] public string ObservedValue { get; set; } = "";
    public decimal Contribution { get; set; }                          // سهم در امتیاز خطر (مثبت = افزایش خطر، منفی = کاهش)
    [MaxLength(20)] public string Effect { get; set; } = "افزایش‌دهنده";
    [MaxLength(200)] public string? Explanation { get; set; }
}

/// <summary>جانشین‌پروری — کاندید برای یک پست کلیدی با آمادگی و شکاف</summary>
public class HrmAitSuccession
{
    public int Id { get; set; }
    public int PositionId { get; set; }
    [MaxLength(80)] public string PositionTitle { get; set; } = "";
    public int? CurrentHolderPersonId { get; set; }
    public int CandidatePersonId { get; set; }
    public int Rank { get; set; }                                      // رتبهٔ کاندید در همان پست
    public int ReadinessScore { get; set; }                             // ۰..۱۰۰
    [MaxLength(20)] public string ReadinessBand { get; set; } = "۱۲ ماه"; // آمادهٔ اکنون / ۶ ماه / ۱۲ ماه / بیش از یک سال
    [MaxLength(30)] public string Criticality { get; set; } = "متوسط";  // بحرانی / بالا / متوسط
    [MaxLength(200)] public string? GapSummary { get; set; }
    [MaxLength(30)] public string Status { get; set; } = "پیشنهادی";    // پیشنهادی / تأییدشده / در حال توسعه / ردشده
}

/// <summary>مسیر شغلی پیشنهادی — گام به گام از پست فعلی به پست هدف</summary>
public class HrmAitCareerPath
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(80)] public string FromPosition { get; set; } = "";
    [MaxLength(80)] public string TargetPosition { get; set; } = "";
    public int Step { get; set; }                                       // ۱، ۲، …
    public int FitScore { get; set; }                                   // ۰..۱۰۰
    public int MonthsToReady { get; set; }
    [MaxLength(200)] public string? RequiredSkills { get; set; }
    [MaxLength(200)] public string? Rationale { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "پیشنهادی";    // پیشنهادی / پذیرفته / ردشده
}

/// <summary>شکاف مهارتی — سطح فعلی در برابر سطح نیاز پست هدف</summary>
public class HrmAitSkillGap
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(40)] public string SkillCode { get; set; } = "";
    [MaxLength(100)] public string Title { get; set; } = "";
    public int CurrentLevel { get; set; }
    public int RequiredLevel { get; set; }
    public int Gap { get; set; }
    [MaxLength(20)] public string Priority { get; set; } = "متوسط";     // بالا / متوسط / کم
    [MaxLength(40)] public string Source { get; set; } = "";            // ارزیابی شایستگی / خودارزیابی / آموزش
    [MaxLength(200)] public string? Suggestion { get; set; }
}

/// <summary>توصیهٔ اقدام برای یک پرسنل</summary>
public class HrmAitRecommendation
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(30)] public string Kind { get; set; } = "";              // توسعه / ماندگاری / ارتقا / جانشینی / آموزش
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(300)] public string Detail { get; set; } = "";
    [MaxLength(20)] public string Priority { get; set; } = "متوسط";      // بحرانی / بالا / متوسط / کم
    public int ImpactScore { get; set; }                                 // ۱..۵
    public int EffortScore { get; set; }                                 // ۱..۵
    [MaxLength(30)] public string Status { get; set; } = "پیشنهادی";     // پیشنهادی / پذیرفته / در حال اجرا / ردشده
    [MaxLength(19)] public string CreatedAt { get; set; } = "";
    [MaxLength(19)] public string? DueDate { get; set; }
    [MaxLength(80)] public string? Owner { get; set; }
}

/// <summary>اجرای مدل — زمان، مدت، تعداد رکورد امتیازدهی‌شده و نتیجه</summary>
public class HrmAitRun
{
    public int Id { get; set; }
    [MaxLength(20)] public string ModelCode { get; set; } = "";
    [MaxLength(19)] public string RunAt { get; set; } = "";
    public int DurationSeconds { get; set; }
    public int RecordsScored { get; set; }
    public int DriftPercent { get; set; }                                // انحراف توزیع نسبت به اجرای مبنا
    [MaxLength(20)] public string Status { get; set; } = "موفق";         // موفق / ناموفق / متوقف
    [MaxLength(20)] public string Trigger { get; set; } = "دستی";        // دستی / زمان‌بند / بازآموزی
    [MaxLength(80)] public string? RunBy { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>سناریوی شبیه‌سازی — اثر تغییر یک متغیر بر میانگین خطر ترک خدمت</summary>
public class HrmAitScenario
{
    public int Id { get; set; }
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";               // جبران خدمت / بار کاری / توسعه / ترکیبی
    public decimal SalaryRaisePercent { get; set; }
    public decimal OvertimeCutPercent { get; set; }
    public int TrainingHours { get; set; }
    public int BaseAvgRisk { get; set; }
    public int SimulatedAvgRisk { get; set; }
    public int AffectedCount { get; set; }
    public decimal CostEstimate { get; set; }
    public int RetentionGain { get; set; }                                // تغییر درصد ماندگاری
    [MaxLength(20)] public string Status { get; set; } = "محاسبه‌شده";    // محاسبه‌شده / منتخب / بایگانی
    [MaxLength(19)] public string CreatedAt { get; set; } = "";
    [MaxLength(80)] public string? CreatedBy { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}
