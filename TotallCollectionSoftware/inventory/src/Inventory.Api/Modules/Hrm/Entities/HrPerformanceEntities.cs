using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۵ — ارزیابی عملکرد و شایستگی (ماژول منابع انسانی)
// ورودی: اهداف و شایستگی‌ها + ارزیابی چندمنبعی · خروجی: امتیاز نهایی، رتبه و کارانهٔ فاز ۴
// =====================================================================

/// <summary>دورهٔ ارزیابی — بازه، وزن اهداف/شایستگی، مقیاس و وضعیت</summary>
public class HrmPrfCycle
{
    public int Id { get; set; }
    public short Year { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(60)] public string Title { get; set; } = "";
    [MaxLength(20)] public string Kind { get; set; } = "";
    [MaxLength(10)] public string StartDate { get; set; } = "";
    [MaxLength(10)] public string EndDate { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";
    public decimal GoalWeight { get; set; }
    public decimal CompetencyWeight { get; set; }
    public int ScaleMax { get; set; }
    public DateTime? FinalizedAt { get; set; }
    [MaxLength(80)] public string? FinalizedBy { get; set; }
}

/// <summary>قالب ارزیابی (مدیری/کارشناسی) — نگه‌دارندهٔ معیارها</summary>
public class HrmPrfTemplate
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(60)] public string Title { get; set; } = "";
    [MaxLength(20)] public string Kind { get; set; } = "";
    [MaxLength(300)] public string? Description { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>معیار ارزیابی — دسته (هدف/شایستگی/رفتار)، وزن و حداکثر امتیاز</summary>
public class HrmPrfCriterion
{
    public int Id { get; set; }
    public int TemplateId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Category { get; set; } = "";
    public decimal Weight { get; set; }
    [MaxLength(20)] public string MeasureKind { get; set; } = "";
    public int MaxScore { get; set; }
    public int SortNo { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>هدف فردی دوره — هدف عددی، نتیجه و درصد تحقق</summary>
public class HrmPrfGoal
{
    public int Id { get; set; }
    public int CycleId { get; set; }
    public int PersonId { get; set; }
    [MaxLength(160)] public string Title { get; set; } = "";
    public decimal Weight { get; set; }
    public decimal TargetValue { get; set; }
    public decimal ActualValue { get; set; }
    [MaxLength(20)] public string? Unit { get; set; }
    [MaxLength(200)] public string? MeasureNote { get; set; }
    public decimal AchievementPercent { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";
    [MaxLength(10)] public string? DueDate { get; set; }
}

/// <summary>ارزیابی — چندمنبعی (خود/مدیر/همتا/زیردست) و ردیف نهاییِ تجمیعی</summary>
public class HrmPrfEvaluation
{
    public int Id { get; set; }
    public int CycleId { get; set; }
    public int PersonId { get; set; }
    public int? EvaluatorPersonId { get; set; }
    [MaxLength(20)] public string EvaluatorKind { get; set; } = "";
    [MaxLength(80)] public string? EvaluatorName { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";
    public decimal TotalScore { get; set; }
    [MaxLength(5)] public string? Grade { get; set; }
    public DateTime? SubmittedAt { get; set; }
    [MaxLength(300)] public string? Note { get; set; }
}

/// <summary>نمرهٔ هر معیار در یک ارزیابی با وزن همان معیار</summary>
public class HrmPrfScore
{
    public int Id { get; set; }
    public int EvaluationId { get; set; }
    public int CriterionId { get; set; }
    public decimal Score { get; set; }
    public decimal Weight { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>فرهنگ شایستگی — دسته، سطح مورد انتظار و هسته‌ای بودن</summary>
public class HrmPrfCompetency
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Category { get; set; } = "";
    [MaxLength(300)] public string? Description { get; set; }
    public int RequiredLevel { get; set; }
    public bool IsCore { get; set; }
}

/// <summary>سطح فعلی و هدف هر شایستگی برای هر پرسنل (مبنای شکاف آموزشی)</summary>
public class HrmPrfPersonCompetency
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(20)] public string CompetencyCode { get; set; } = "";
    public int CurrentLevel { get; set; }
    public int TargetLevel { get; set; }
    [MaxLength(10)] public string AssessedAt { get; set; } = "";
    [MaxLength(40)] public string? Source { get; set; }
}

/// <summary>جلسهٔ بازخورد و جمع‌بندی ارزیابی</summary>
public class HrmPrfReview
{
    public int Id { get; set; }
    public int EvaluationId { get; set; }
    [MaxLength(30)] public string Kind { get; set; } = "";
    [MaxLength(10)] public string MeetingDate { get; set; } = "";
    [MaxLength(400)] public string? Summary { get; set; }
    [MaxLength(80)] public string? EvaluatorName { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";
}

/// <summary>برنامهٔ توسعه/اقدام — از شکاف شایستگی یا نتیجهٔ ارزیابی</summary>
public class HrmPrfPlan
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public int? CycleId { get; set; }
    [MaxLength(30)] public string Source { get; set; } = "";
    [MaxLength(160)] public string Title { get; set; } = "";
    [MaxLength(10)] public string StartDate { get; set; } = "";
    [MaxLength(10)] public string EndDate { get; set; } = "";
    public int Progress { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";
    [MaxLength(80)] public string? Owner { get; set; }
}
