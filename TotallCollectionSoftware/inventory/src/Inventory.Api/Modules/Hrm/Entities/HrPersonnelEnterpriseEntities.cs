using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// کارگزینی سازمانی (Enterprise Personnel & Decrees — بسته کامل)
// ۵ جدول تخصصی با پیشوند Hrm_EMP_*: احکام کارگزینی، قراردادها، تضامین/سفته،
// طب کار و معاینات دوره‌ای، گواهی‌ها و مکاتبات رسمی کارگزینی.
// تمام تاریخ‌ها شمسی (yyyy/MM/dd) و تمام مبالغ به ریال هستند.
// =====================================================================

/// <summary>حکم کارگزینی (استخدام، افزایش سالانه، ارتقاء، انتقال، تغییر پست، اصلاحی، قطع همکاری)</summary>
public class HrmEmpDecree
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(40)] public string DecreeNo { get; set; } = "";
    [MaxLength(40)] public string DecreeType { get; set; } = "افزایش سالانه";
    [MaxLength(10)] public string IssueDate { get; set; } = "";
    [MaxLength(10)] public string EffectiveDate { get; set; } = "";
    public int? OrgUnitId { get; set; }
    public int? PositionId { get; set; }
    public int? GradeId { get; set; }
    [MaxLength(30)] public string Status { get; set; } = "اجرایی";

    // ریز عوامل حکمی ماهانه (ریال)
    public decimal BaseSalary { get; set; }
    public decimal HousingAllowance { get; set; }
    public decimal FoodAllowance { get; set; }
    public decimal ChildAllowance { get; set; }
    public decimal MaritalAllowance { get; set; }
    public decimal SeniorityPay { get; set; }
    public decimal JobAllowance { get; set; }
    public decimal ManagementAllowance { get; set; }
    public decimal OtherAllowance { get; set; }
    public decimal TotalGross { get; set; }

    [MaxLength(500)] public string? Description { get; set; }
    [MaxLength(80)] public string? IssuedBy { get; set; }
    [MaxLength(80)] public string? ApprovedBy { get; set; }
    [MaxLength(10)] public string? ApprovedDate { get; set; }
    [MaxLength(40)] public string? BatchCode { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>قرارداد کار رسمی پرسنل با ردگیری تاریخ انقضا، تمدید و امضاء</summary>
public class HrmEmpContract
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(40)] public string ContractNo { get; set; } = "";
    [MaxLength(40)] public string ContractType { get; set; } = "موقت";
    [MaxLength(10)] public string StartDate { get; set; } = "";
    [MaxLength(10)] public string? EndDate { get; set; }
    [MaxLength(10)] public string? ProbationEndDate { get; set; }
    public decimal MonthlyGross { get; set; }
    public int WorkHoursPerWeek { get; set; } = 44;
    [MaxLength(120)] public string? WorkLocation { get; set; }
    [MaxLength(30)] public string Status { get; set; } = "فعال";
    public int? ParentContractId { get; set; }
    [MaxLength(600)] public string? TermsNote { get; set; }
    /// <summary>شرایط و تضامین قراردادی (سفته/چک/ضامن) — مستقل از طب کار و از شروط عمومی.</summary>
    [MaxLength(600)] public string? GuaranteeTerms { get; set; }
    /// <summary>الزامات طب کار در این قرارداد (معاینه پیش از استخدام/ادواری، محدودیت‌ها).</summary>
    [MaxLength(600)] public string? OccupationalHealthTerms { get; set; }
    public bool SignedByEmployee { get; set; }
    [MaxLength(10)] public string? SignedDate { get; set; }
    [MaxLength(80)] public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>تضامین، سفته، چک ضمانت و وثایق پرسنلی</summary>
public class HrmEmpGuarantee
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(40)] public string Kind { get; set; } = "سفته";
    [MaxLength(60)] public string SerialNo { get; set; } = "";
    public decimal AmountRial { get; set; }
    [MaxLength(10)] public string ReceiveDate { get; set; } = "";
    [MaxLength(10)] public string? DueDate { get; set; }
    [MaxLength(100)] public string? GuarantorName { get; set; }
    [MaxLength(25)] public string? GuarantorPhone { get; set; }
    [MaxLength(80)] public string? VaultLocation { get; set; }
    [MaxLength(30)] public string Status { get; set; } = "در خزانه";
    [MaxLength(10)] public string? ReturnDate { get; set; }
    [MaxLength(300)] public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>طب کار و معاینات بدو استخدام و ادواری سالانه</summary>
public class HrmEmpMedicalExam
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(40)] public string ExamType { get; set; } = "ادواری سالانه";
    [MaxLength(10)] public string ExamDate { get; set; } = "";
    [MaxLength(10)] public string? NextDueDate { get; set; }
    [MaxLength(140)] public string? CenterName { get; set; }
    [MaxLength(100)] public string? DoctorName { get; set; }
    [MaxLength(30)] public string Result { get; set; } = "بلامانع";
    [MaxLength(250)] public string? Restrictions { get; set; }
    [MaxLength(50)] public string? HealthCardNo { get; set; }
    /// <summary>آزمایش‌ها و ارزیابی‌های انجام‌شده (شنوایی‌سنجی، بینایی‌سنجی، اسپیرومتری، ...).</summary>
    [MaxLength(400)] public string? TestsPerformed { get; set; }
    /// <summary>ارجاع به مرکز/تخصص (مثلاً چشم‌پزشک، شنوایی‌شناس، مرکز تخصصی طب کار).</summary>
    [MaxLength(250)] public string? ReferralTo { get; set; }
    [MaxLength(300)] public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>گواهی‌ها و مکاتبات رسمی کارگزینی (اشتغال به کار، کسر از حقوق، معرفی‌نامه)</summary>
public class HrmEmpCertificate
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(40)] public string LetterNo { get; set; } = "";
    [MaxLength(50)] public string CertType { get; set; } = "گواهی اشتغال به کار";
    [MaxLength(180)] public string RecipientName { get; set; } = "";
    [MaxLength(10)] public string IssueDate { get; set; } = "";
    [MaxLength(10)] public string? ValidUntil { get; set; }
    public bool IncludeSalary { get; set; }
    public decimal? LoanAmountRial { get; set; }
    public int? InstallmentsCount { get; set; }
    public decimal? MonthlyDeductionRial { get; set; }
    public decimal MonthlyGrossSnapshot { get; set; }
    [MaxLength(500)] public string? BodyNote { get; set; }
    [MaxLength(80)] public string? IssuedBy { get; set; }
    [MaxLength(25)] public string Status { get; set; } = "صادرشده";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
