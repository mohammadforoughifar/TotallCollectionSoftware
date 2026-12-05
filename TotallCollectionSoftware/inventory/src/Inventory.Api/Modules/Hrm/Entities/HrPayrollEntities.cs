using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۴ — حقوق و دستمزد (ماژول منابع انسانی)
// ورودی: کارکرد ماهانهٔ فاز ۳ + حقوق پایه/رتبهٔ فاز ۲ و ۱ · خروجی: فیش حقوقی و پرداخت
// =====================================================================

/// <summary>دورهٔ حقوق ماهانه با جمع‌های نهایی و وضعیت گردش کار</summary>
public class HrmPayPeriod
{
    public int Id { get; set; }
    public short Year { get; set; }
    public byte MonthNo { get; set; }
    [MaxLength(60)] public string Title { get; set; } = "";
    [MaxLength(10)] public string StartDate { get; set; } = "";
    [MaxLength(10)] public string EndDate { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";
    public int PersonCount { get; set; }
    public decimal GrossTotal { get; set; }
    public decimal DeductionTotal { get; set; }
    public decimal NetTotal { get; set; }
    public DateTime? CalcAt { get; set; }
    [MaxLength(80)] public string? ApprovedBy { get; set; }
}

/// <summary>پارامترهای سالانهٔ حقوق: حداقل حقوق، نرخ بیمه، سقف بیمه، معافیت مالیاتی، ساعات استاندارد</summary>
public class HrmPaySetting
{
    public int Id { get; set; }
    public short Year { get; set; }
    public decimal MinWage { get; set; }
    public decimal InsuranceEmployeeRate { get; set; }
    public decimal InsuranceEmployerRate { get; set; }
    public decimal InsuranceCeiling { get; set; }
    public decimal TaxExemption { get; set; }
    public int StandardHoursPerMonth { get; set; }
    public decimal OvertimeFactor { get; set; }
    public decimal HousingAllowance { get; set; }
    public decimal FoodAllowance { get; set; }
    public decimal MarriageAllowance { get; set; }
    public decimal ChildAllowance { get; set; }
    /// <summary>نرخ سالانهٔ سنوات به ازای هر روز خدمت (ریال) — مبنای ردیف «پایهٔ سنوات» در موتور حقوق.</summary>
    public decimal SeniorityAnnualRate { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>پله‌های مالیات بر درآمد ماهانه (از/تا/نرخ)</summary>
public class HrmPayTaxBracket
{
    public int Id { get; set; }
    public short Year { get; set; }
    public byte OrderNo { get; set; }
    public decimal FromAmount { get; set; }
    public decimal? ToAmount { get; set; }
    public decimal Rate { get; set; }
}

/// <summary>فرهنگ اجzای حقوق: مزایا/کسور، ثابت/متغیر/محاسباتی، مبنا و ترتیب</summary>
public class HrmPayComponent
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(60)] public string Title { get; set; } = "";
    [MaxLength(10)] public string Kind { get; set; } = "";
    [MaxLength(20)] public string Nature { get; set; } = "";
    [MaxLength(30)] public string Basis { get; set; } = "";
    public decimal? Amount { get; set; }
    public decimal? Percent { get; set; }
    public int SortNo { get; set; }
    public bool IsInsurable { get; set; }
    public bool IsTaxable { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>تخصیص جزء حقوق به پرسنل با مبلغ/درصد و بازهٔ اعتبار</summary>
public class HrmPayEmployeeComponent
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(20)] public string ComponentCode { get; set; } = "";
    public decimal? Amount { get; set; }
    public decimal? Percent { get; set; }
    [MaxLength(10)] public string FromDate { get; set; } = "";
    [MaxLength(10)] public string? ToDate { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>فیش حقوقی — یک ردیف برای هر پرسنل در هر دوره</summary>
public class HrmPayPayslip
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public int PeriodId { get; set; }
    public short Year { get; set; }
    public byte MonthNo { get; set; }
    public int WorkDays { get; set; }
    public int PresentDays { get; set; }
    public int LeaveDays { get; set; }
    public int AbsentDays { get; set; }
    public decimal OvertimeHours { get; set; }
    public decimal BaseSalary { get; set; }
    public decimal GrossAmount { get; set; }
    public decimal InsuranceEmployee { get; set; }
    public decimal InsuranceEmployer { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal OtherDeduction { get; set; }
    public decimal LoanDeduction { get; set; }
    public decimal NetAmount { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";
    public DateTime CalcAt { get; set; }
}

/// <summary>ردیف‌های فیش (مزایا و کسورات) با مبنای محاسبه برای شفافیت</summary>
public class HrmPayPayslipLine
{
    public int Id { get; set; }
    public int PayslipId { get; set; }
    [MaxLength(10)] public string Kind { get; set; } = "";
    [MaxLength(20)] public string ComponentCode { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(120)] public string? Basis { get; set; }
    public decimal Amount { get; set; }
    public int SortNo { get; set; }
}

/// <summary>وام و مساعده پرسنل با اقساط و مانده</summary>
public class HrmPayLoan
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(80)] public string Title { get; set; } = "";
    public decimal Principal { get; set; }
    public int InstallmentCount { get; set; }
    public decimal InstallmentAmount { get; set; }
    public int PaidCount { get; set; }
    public decimal Remaining { get; set; }
    [MaxLength(10)] public string StartDate { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";
    [MaxLength(80)] public string? ApprovedBy { get; set; }
}

/// <summary>اقساط وام به تفکیک دوره</summary>
public class HrmPayLoanInstallment
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    public int PersonId { get; set; }
    public short Year { get; set; }
    public byte MonthNo { get; set; }
    public decimal Amount { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";
    [MaxLength(10)] public string? PaidAt { get; set; }
}

/// <summary>مزایا/کسورات دستی دوره (پاداش، جریمه، مأموریت) با وضعیت تأیید</summary>
public class HrmPayAdjustment
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public short Year { get; set; }
    public byte MonthNo { get; set; }
    [MaxLength(20)] public string ComponentCode { get; set; } = "";
    [MaxLength(10)] public string Kind { get; set; } = "";
    public decimal Amount { get; set; }
    [MaxLength(200)] public string? Reason { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
