using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۷ — رفاه، خدمات و امکانات (ماژول منابع انسانی)
// ورودی: پرسنل و اشتغال فاز ۲ · خروجی: سهمیهٔ رفاهی، درخواست و تأیید، پرداخت
// (که به تعدیلات فاز ۴ می‌رود) + ایاب‌وذهاب و امکانات.
// همهٔ جدول‌ها پیشوند Hrm_WEL_ دارند.
// =====================================================================

/// <summary>سبد رفاهی سالانه — اعتبار سرانه، بودجهٔ کل و بازهٔ اعتبار</summary>
public class HrmWelPackage
{
    public int Id { get; set; }
    public short Year { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(20)] public string Kind { get; set; } = "";        // نقدی / غیرنقدی / ترکیبی
    public decimal PerCapita { get; set; }
    public decimal Budget { get; set; }
    [MaxLength(10)] public string StartDate { get; set; } = "";
    [MaxLength(10)] public string EndDate { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";       // فعال / بسته / پیش‌نویس
    public bool IsActive { get; set; } = true;
}

/// <summary>قلم رفاهی — غذا، درمان، ورزش، سفر، لوازم، فرهنگی با سقف و قیمت واحد</summary>
public class HrmWelItem
{
    public int Id { get; set; }
    public int PackageId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Category { get; set; } = "";
    [MaxLength(20)] public string Kind { get; set; } = "";         // اعتبار / کالا / خدمت
    [MaxLength(20)] public string Unit { get; set; } = "";
    public decimal UnitPrice { get; set; }
    public decimal Ceiling { get; set; }
    public int PerPersonLimit { get; set; }
    [MaxLength(80)] public string? Vendor { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>قاعدهٔ استحقاق — نوع استخدام، حداقل سابقه و گروه شغلی، با سهم تعیین‌شده</summary>
public class HrmWelRule
{
    public int Id { get; set; }
    public int PackageId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(30)] public string? EmploymentType { get; set; }   // رسمی / پیمانی / قراردادی / ساعتی
    public int MinTenureMonths { get; set; }
    [MaxLength(20)] public string? GradeBand { get; set; }        // A / B / C
    public decimal Amount { get; set; }
    public int Priority { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>سهمیهٔ رفاهی هر نفر در سال — اعتبار کل و مصرف‌شده</summary>
public class HrmWelEntitlement
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public int PackageId { get; set; }
    public short Year { get; set; }
    public decimal TotalCredit { get; set; }
    public decimal UsedCredit { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";       // فعال / مسدود / پایان‌یافته
    public DateTime ComputedAt { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>درخواست رفاهی — کالا/خدمت/اعتبار با مقدار و مبلغ، در گردش تأیید</summary>
public class HrmWelRequest
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public int ItemId { get; set; }
    public int? EntitlementId { get; set; }
    [MaxLength(10)] public string RequestDate { get; set; } = "";
    public int Qty { get; set; }
    public decimal Amount { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";       // در انتظار / تأییدشده / ردشده / پرداخت‌شده
    [MaxLength(200)] public string? Description { get; set; }
    [MaxLength(80)] public string? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
}

/// <summary>گردش تأیید درخواست — مرحله، نقش تأییدکننده و اقدام</summary>
public class HrmWelApproval
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int Step { get; set; }
    [MaxLength(60)] public string RoleName { get; set; } = "";
    [MaxLength(80)] public string? ApproverName { get; set; }
    [MaxLength(20)] public string Action { get; set; } = "";       // تأیید / رد / ارجاع
    [MaxLength(10)] public string? ActionDate { get; set; }
    [MaxLength(200)] public string? Comment { get; set; }
}

/// <summary>پرداخت/تسویهٔ درخواست — نقدی، فاکتور یا اعتبار</summary>
public class HrmWelPayment
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public short PayYear { get; set; }
    public byte PayMonth { get; set; }
    public decimal Amount { get; set; }
    [MaxLength(20)] public string Kind { get; set; } = "";         // نقدی / فاکتور / اعتبار
    [MaxLength(30)] public string? RefNo { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";       // پرداخت‌شده / در انتظار
    public DateTime? PaidAt { get; set; }
}

/// <summary>مسیر سرویس ایاب‌وذهاب — راننده، خودرو، ظرفیت، ایستگاه‌ها و هزینهٔ ماهانه</summary>
public class HrmWelRoute
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(80)] public string? Driver { get; set; }
    [MaxLength(60)] public string? Vehicle { get; set; }
    public int Capacity { get; set; }
    [MaxLength(200)] public string? Stops { get; set; }
    public decimal MonthlyFee { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>ایاب‌وذهاب هر نفر — مسیر، هزینهٔ ماهانه و درصد سهم شرکت</summary>
public class HrmWelTransport
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public int? RouteId { get; set; }
    [MaxLength(20)] public string Kind { get; set; } = "";         // سرویس / خودرو شخصی / بدون
    public decimal MonthlyFee { get; set; }
    public decimal CompanySharePercent { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";       // فعال / غیرفعال
    [MaxLength(10)] public string StartDate { get; set; } = "";
}

/// <summary>امکانات رفاهی — غذاخوری، سالن ورزش، درمانگاه، فضای فرهنگی</summary>
public class HrmWelFacility
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";         // ورزشی / غذاخوری / درمانی / فرهنگی
    public int Capacity { get; set; }
    public decimal MonthlyCost { get; set; }
    [MaxLength(80)] public string? Vendor { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";       // فعال / در حال تعمیر
    public int UsagePercent { get; set; }
}

// =====================================================================
// جداول توسعهٔ سازمانی فاز ۷: وام و تسهیلات، بیمه تکمیلی و خسارت، بن مناسبتی و رزرواسیون
// =====================================================================

public class HrmWelLoan
{
    public int Id { get; set; }
    [MaxLength(24)] public string Code { get; set; } = "";
    public int PersonId { get; set; }
    [MaxLength(36)] public string LoanType { get; set; } = "وام ضروری";
    public decimal PrincipalAmount { get; set; }
    public decimal AnnualFeePercent { get; set; }
    public int InstallmentsCount { get; set; } = 12;
    public decimal TotalFeeAmount { get; set; }
    public decimal TotalRepayable { get; set; }
    public decimal MonthlyInstallment { get; set; }
    public decimal PaidAmount { get; set; }
    public short StartYear { get; set; }
    public byte StartMonth { get; set; }
    [MaxLength(10)] public string RequestDate { get; set; } = "";
    [MaxLength(80)] public string? GuarantorName { get; set; }
    public int WorkflowStep { get; set; } = 1;
    [MaxLength(32)] public string Status { get; set; } = "در انتظار رفاه";
    [MaxLength(80)] public string? WelfareApprover { get; set; }
    [MaxLength(80)] public string? FinanceApprover { get; set; }
    [MaxLength(200)] public string? RejectReason { get; set; }
    [MaxLength(240)] public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class HrmWelLoanInstallment
{
    public int Id { get; set; }
    public int LoanId { get; set; }
    public int InstallmentNo { get; set; }
    public short DueYear { get; set; }
    public byte DueMonth { get; set; }
    public decimal PrincipalPart { get; set; }
    public decimal FeePart { get; set; }
    public decimal Amount { get; set; }
    public decimal RemainingBalance { get; set; }
    [MaxLength(24)] public string Status { get; set; } = "سررسید نشده";
    [MaxLength(40)] public string? PayrollRef { get; set; }
    public DateTime? PaidAt { get; set; }
}

public class HrmWelInsurance
{
    public int Id { get; set; }
    public short Year { get; set; }
    public int PersonId { get; set; }
    [MaxLength(60)] public string InsurerName { get; set; } = "بیمهٔ ایران";
    [MaxLength(30)] public string PlanName { get; set; } = "طرح ویژه";
    [MaxLength(40)] public string PolicyNo { get; set; } = "";
    public int DependentsCount { get; set; }
    [MaxLength(300)] public string? DependentsText { get; set; }
    public decimal MonthlyPerPerson { get; set; }
    public decimal TotalMonthlyPremium { get; set; }
    public decimal CompanySharePercent { get; set; } = 60m;
    public decimal CompanyMonthlyShare { get; set; }
    public decimal EmployeeMonthlyShare { get; set; }
    public decimal HospitalCeiling { get; set; } = 800_000_000m;
    public decimal DentalCeiling { get; set; } = 60_000_000m;
    public decimal OpticalCeiling { get; set; } = 25_000_000m;
    [MaxLength(20)] public string Status { get; set; } = "فعال";
    [MaxLength(10)] public string StartDate { get; set; } = "";
    [MaxLength(10)] public string EndDate { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class HrmWelInsuranceClaim
{
    public int Id { get; set; }
    [MaxLength(24)] public string Code { get; set; } = "";
    public int InsuranceId { get; set; }
    public int PersonId { get; set; }
    [MaxLength(80)] public string PatientName { get; set; } = "";
    [MaxLength(24)] public string Relation { get; set; } = "خود کارمند";
    [MaxLength(36)] public string ClaimCategory { get; set; } = "دندانپزشکی";
    [MaxLength(10)] public string ExpenseDate { get; set; } = "";
    public decimal ClaimedAmount { get; set; }
    public decimal DeductiblePercent { get; set; } = 10m;
    public decimal ApprovedAmount { get; set; }
    [MaxLength(28)] public string Status { get; set; } = "ثبت‌شده";
    [MaxLength(240)] public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class HrmWelVoucher
{
    public int Id { get; set; }
    public short Year { get; set; }
    [MaxLength(24)] public string CampaignCode { get; set; } = "";
    [MaxLength(80)] public string OccasionTitle { get; set; } = "";
    public int PersonId { get; set; }
    public decimal Amount { get; set; }
    [MaxLength(24)] public string DeliveryKind { get; set; } = "کارت رفاهی";
    [MaxLength(40)] public string? VoucherCode { get; set; }
    [MaxLength(24)] public string Status { get; set; } = "تخصیص‌یافته";
    [MaxLength(10)] public string IssueDate { get; set; } = "";
    [MaxLength(160)] public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class HrmWelFacilityBooking
{
    public int Id { get; set; }
    public int FacilityId { get; set; }
    public int PersonId { get; set; }
    [MaxLength(10)] public string FromDate { get; set; } = "";
    [MaxLength(10)] public string ToDate { get; set; } = "";
    [MaxLength(30)] public string TimeSlot { get; set; } = "تمام روز";
    public int GuestsCount { get; set; } = 1;
    [MaxLength(20)] public string Status { get; set; } = "در انتظار";
    [MaxLength(200)] public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
