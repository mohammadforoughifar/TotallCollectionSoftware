using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۱۷ — سابقهٔ بیمهٔ ماه‌به‌ماه (Hrm_INS_*)
// سامانه‌های بزرگ کارگزینی برای هر پرسنل و هر ماه یک ردیف بیمه دارند:
// دستمزد مبنای بیمه، سهم کارمند، سهم کارفرما، سهم دولت و وضعیت ارسال لیست.
// بدون این جدول، «لیست بیمهٔ ماهانه» و «تطبیق سابقهٔ بیمه با کارگزینی» ممکن نیست.
// =====================================================================

/// <summary>یک ماه بیمه برای یک پرسنل — منبع حقیقت سابقهٔ بیمه.</summary>
public class HrmInsRecord
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public int CompanyId { get; set; }
    public short Year { get; set; }
    public byte MonthNo { get; set; }

    [MaxLength(30)] public string InsuranceType { get; set; } = "تأمین اجتماعی";
    [MaxLength(25)] public string? InsuranceNo { get; set; }
    [MaxLength(20)] public string? WorkshopCode { get; set; }

    /// <summary>روزهای بیمه‌شده در این ماه (۲۸ تا ۳۱).</summary>
    public int Days { get; set; } = 30;
    /// <summary>دستمزد مبنای بیمه — نه لزوماً کل حقوق.</summary>
    public decimal WageBase { get; set; }
    public decimal EmployeeShare { get; set; }
    public decimal EmployerShare { get; set; }
    public decimal GovShare { get; set; }
    /// <summary>نرخ سهم کارمند (درصد) — برای بازمحاسبه.</summary>
    public decimal EmployeeRate { get; set; } = 7m;
    public decimal EmployerRate { get; set; } = 23m;

    /// <summary>حقوق پرداختی همان ماه (اگر فیش حقوقی موجود باشد) — برای تطبیق.</summary>
    public decimal? PayrollGross { get; set; }
    /// <summary>شمارهٔ لیست بیمهٔ تأمین اجتماعی.</summary>
    [MaxLength(30)] public string? ListNo { get; set; }
    [MaxLength(20)] public string? Status { get; set; } = "ثبت‌شده";
    [MaxLength(20)] public string? Source { get; set; } = "دستی";
    [MaxLength(300)] public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}

/// <summary>تنظیمات نرخ و سقف بیمه برای هر سال (مثلاً ۱۴۰۵) — مبنای بازمحاسبه.</summary>
public class HrmInsSetting
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public short Year { get; set; }
    public decimal EmployeeRate { get; set; } = 7m;
    public decimal EmployerRate { get; set; } = 23m;
    public decimal GovRate { get; set; } = 3m;
    /// <summary>حداقل دستمزد مبنای بیمه (روزانه/ماهانه) و سقف بیمه.</summary>
    public decimal MinWageBase { get; set; }
    public decimal CeilingWageBase { get; set; }
    public int DaysPerMonth { get; set; } = 30;
    [MaxLength(200)] public string? Note { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// خطای هیچ‌چیز — فقط برای ثبت پیام‌های «چسبندگی» در لایهٔ سرویس نگه داشته شده.
/// </summary>
public sealed record InsNorm(string YearMonth, short Year, byte MonthNo);
