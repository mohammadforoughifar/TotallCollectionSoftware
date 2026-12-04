using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۲ — پرسنل و پرونده (ماژول منابع انسانی)
// همهٔ جدول‌ها پیشوند Hrm_ دارند و به فاز ۱ (واحد/پست/رتبه) با Id ارجاع می‌دهند.
// =====================================================================

/// <summary>هویت پرسنل — یک ردیف برای هر شخص، مستقل از دوره‌های استخدامی</summary>
public class HrmEmpPerson
{
    public int Id { get; set; }
    [MaxLength(20)] public string PersonnelCode { get; set; } = "";
    [MaxLength(60)] public string FirstName { get; set; } = "";
    [MaxLength(60)] public string LastName { get; set; } = "";
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string FullName => $"{FirstName} {LastName}".Trim();
    [MaxLength(60)] public string? FatherName { get; set; }
    [MaxLength(10)] public string NationalId { get; set; } = "";
    [MaxLength(20)] public string? BirthCertNo { get; set; }
    [MaxLength(10)] public string? BirthDate { get; set; }
    [MaxLength(60)] public string? BirthPlace { get; set; }
    public byte Gender { get; set; }
    public byte MaritalStatus { get; set; }
    [MaxLength(30)] public string? MilitaryStatus { get; set; }
    [MaxLength(40)] public string? EducationLevel { get; set; }
    [MaxLength(120)] public string? Email { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }

    // فیلدهای تکمیلی کارگزینی سازمانی ایران (کد شغل بیمه‌ای، معافیت مالیاتی، عکس پرسنلی و مشخصات تکمیلی)
    public string? PhotoDataUrl { get; set; }
    [MaxLength(12)] public string? InsuranceJobCode { get; set; }
    [MaxLength(100)] public string? InsuranceJobTitle { get; set; }
    [MaxLength(20)] public string? WorkshopCode { get; set; }
    [MaxLength(60)] public string? TaxExemptionType { get; set; }
    [MaxLength(10)] public string? BloodGroup { get; set; }
    [MaxLength(20)] public string? UniformSize { get; set; }
    [MaxLength(30)] public string? DrivingLicenseNo { get; set; }
    [MaxLength(30)] public string? PassportNo { get; set; }
}

/// <summary>دورهٔ اشتغال — پیوند پرسنل با واحد/پست/رتبهٔ فاز ۱</summary>
public class HrmEmpEmployment
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public int CompanyId { get; set; }
    public int? BranchId { get; set; }
    public int? OrgUnitId { get; set; }
    public int? PositionId { get; set; }
    public int? GradeId { get; set; }
    [MaxLength(30)] public string? EmploymentType { get; set; }
    [MaxLength(30)] public string? ContractType { get; set; }
    [MaxLength(10)] public string? HireDate { get; set; }
    [MaxLength(10)] public string? ProbationEnd { get; set; }
    [MaxLength(10)] public string? EndDate { get; set; }
    public int? DirectManagerId { get; set; }
    [MaxLength(60)] public string? WorkLocation { get; set; }
    [MaxLength(40)] public string? ShiftType { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";
    public decimal? BaseSalary { get; set; }
    public int? TenureMonths { get; set; }
}

/// <summary>راه‌های ارتباطی و آدرس + تماس اضطراری</summary>
public class HrmEmpContact
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(20)] public string? Mobile { get; set; }
    [MaxLength(20)] public string? Phone { get; set; }
    [MaxLength(120)] public string? Email { get; set; }
    public string? Address { get; set; }
    [MaxLength(12)] public string? PostalCode { get; set; }
    [MaxLength(60)] public string? City { get; set; }
    [MaxLength(80)] public string? EmergencyName { get; set; }
    [MaxLength(20)] public string? EmergencyPhone { get; set; }
    [MaxLength(40)] public string? EmergencyRelation { get; set; }
}

/// <summary>تحصیلات — چند ردیف برای هر پرسنل</summary>
public class HrmEmpEducation
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(40)] public string DegreeLevel { get; set; } = "";
    [MaxLength(120)] public string Field { get; set; } = "";
    [MaxLength(160)] public string? Institution { get; set; }
    public int? StartYear { get; set; }
    public int? EndYear { get; set; }
    public decimal? Gpa { get; set; }
    public bool IsMain { get; set; }
    [MaxLength(40)] public string? CertificateNo { get; set; }
}

/// <summary>سابقهٔ کار پیش از استخدام</summary>
public class HrmEmpExperience
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(160)] public string CompanyName { get; set; } = "";
    [MaxLength(120)] public string JobTitle { get; set; } = "";
    [MaxLength(10)] public string? FromDate { get; set; }
    [MaxLength(10)] public string? ToDate { get; set; }
    public int? Months { get; set; }
    [MaxLength(120)] public string? LeaveReason { get; set; }
    public decimal? LastSalary { get; set; }
    public bool IsVerified { get; set; }
}

/// <summary>حساب بانکی — مبنای واریز حقوق در فاز ۴</summary>
public class HrmEmpBank
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(80)] public string BankName { get; set; } = "";
    [MaxLength(30)] public string? AccountNo { get; set; }
    [MaxLength(26)] public string? Sheba { get; set; }
    [MaxLength(80)] public string? BranchName { get; set; }
    [MaxLength(30)] public string? AccountType { get; set; }
    public bool IsPrimary { get; set; }
}

/// <summary>بیمه — شمارهٔ بیمه و سابقهٔ منتقل‌شده</summary>
public class HrmEmpInsurance
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(40)] public string? InsuranceType { get; set; }
    [MaxLength(25)] public string? InsuranceNo { get; set; }
    [MaxLength(10)] public string? StartDate { get; set; }
    public int? RecordMonths { get; set; }
    public bool IsExempt { get; set; }
    [MaxLength(120)] public string? ExemptReason { get; set; }
    public decimal? CoverageRate { get; set; }
}

/// <summary>مدارک پروندهٔ پرسنلی با وضعیت بررسی</summary>
public class HrmEmpDocument
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(60)] public string DocType { get; set; } = "";
    [MaxLength(160)] public string Title { get; set; } = "";
    [MaxLength(40)] public string? DocNo { get; set; }
    [MaxLength(10)] public string? IssueDate { get; set; }
    [MaxLength(10)] public string? ExpireDate { get; set; }
    [MaxLength(300)] public string? FilePath { get; set; }
    public string? FileDataUrl { get; set; }
    [MaxLength(60)] public string? MimeType { get; set; }
    public int? FileSizeKb { get; set; }
    public bool IsVerified { get; set; }
    [MaxLength(80)] public string? VerifiedBy { get; set; }
}

/// <summary>اعضای خانواده و افراد تحت تکفل</summary>
public class HrmEmpFamily
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(120)] public string FullName { get; set; } = "";
    [MaxLength(40)] public string Relation { get; set; } = "";
    [MaxLength(10)] public string? BirthDate { get; set; }
    [MaxLength(10)] public string? NationalId { get; set; }
    public bool IsDependent { get; set; }
    public bool IsInsuranceCovered { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>تاریخچهٔ رخدادهای پرونده (استخدام، جابه‌جایی، تغییر پست، پایان همکاری)</summary>
public class HrmEmpStatusLog
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(10)] public string ActionDate { get; set; } = "";
    [MaxLength(40)] public string ActionKind { get; set; } = "";
    [MaxLength(20)] public string? FromStatus { get; set; }
    [MaxLength(20)] public string? ToStatus { get; set; }
    public int? FromUnitId { get; set; }
    public int? ToUnitId { get; set; }
    public int? FromPositionId { get; set; }
    public int? ToPositionId { get; set; }
    [MaxLength(300)] public string? Note { get; set; }
    [MaxLength(80)] public string? ActorName { get; set; }
}
