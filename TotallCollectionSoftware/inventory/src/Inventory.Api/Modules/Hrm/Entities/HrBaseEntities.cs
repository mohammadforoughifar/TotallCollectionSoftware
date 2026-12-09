using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۱ — پایه و سازمان (ماژول منابع انسانی TotallHr)
// همهٔ جدول‌ها پیشوند Hrm_ دارند: جدول‌های این ماژول از جدول‌های هسته جدا
// نگه داشته می‌شوند تا هیچ کوئری/مهاجرت هسته به آن‌ها وابسته نشود.
// =====================================================================

/// <summary>شرکت — ریشهٔ سلسله‌مراتب سازمانی</summary>
public class HrmBaseCompany
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(160)] public string? LegalName { get; set; }
    [MaxLength(20)] public string? NationalId { get; set; }   // شناسهٔ ملی شرکت ۱۱ رقمی است
    [MaxLength(20)] public string? RegistrationNo { get; set; }
    [MaxLength(20)] public string? EconomicCode { get; set; }
    [MaxLength(30)] public string? Phone { get; set; }
    [MaxLength(300)] public string? Address { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>شعبه / محل استقرار</summary>
public class HrmBaseBranch
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(60)] public string? City { get; set; }
    [MaxLength(300)] public string? Address { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>واحد سازمانی — درختی با ParentId</summary>
public class HrmBaseOrgUnit
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int? ParentId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Name { get; set; } = "";
    public byte LevelNo { get; set; } = 1;
    [MaxLength(80)] public string? ManagerName { get; set; }
    [MaxLength(30)] public string? CostCenter { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>پایهٔ شغلی (گروه/باند)</summary>
public class HrmBaseGrade
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(2)] public string Band { get; set; } = "C";
    public decimal Factor { get; set; } = 1m;
    public byte LevelFrom { get; set; } = 1;
    public byte LevelTo { get; set; } = 5;
}

/// <summary>پست سازمانی</summary>
public class HrmBasePosition
{
    public int Id { get; set; }
    public int? OrgUnitId { get; set; }
    public int? GradeId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Title { get; set; } = "";
    public byte LevelNo { get; set; } = 1;
    public long? MinSalary { get; set; }
    public long? MaxSalary { get; set; }
    public bool IsManagerial { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>فرهنگ جغرافیایی (استان/شهر)</summary>
public class HrmBaseLocale
{
    public int Id { get; set; }
    [MaxLength(20)] public string Kind { get; set; } = "City";
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Name { get; set; } = "";
    public int? ParentId { get; set; }
}

/// <summary>تنظیم تقویم کاری شرکت برای یک سال</summary>
public class HrmBaseCalendarSetting
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public short Year { get; set; }
    public byte WeekStart { get; set; }
    [MaxLength(20)] public string WorkDays { get; set; } = "0,1,2,3,4";
    [MaxLength(5)] public string DayStart { get; set; } = "08:00";
    [MaxLength(5)] public string DayEnd { get; set; } = "17:00";
    public bool FridayIsHoliday { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

/// <summary>روز تقویم — ۳۶۵/۳۶۶ ردیف برای هر سال</summary>
public class HrmBaseCalendarDay
{
    public int Id { get; set; }
    public short Year { get; set; }
    public byte MonthNo { get; set; }
    public byte DayNo { get; set; }
    /// <summary>۰=شنبه … ۶=جمعه</summary>
    public byte WeekDay { get; set; }
    /// <summary>تعطیل است؟ (رسمی، جمعی، سازمانی یا آخر هفته)</summary>
    public bool IsHoliday { get; set; }
    /// <summary>روز کاری است؟ (روز مجاز هفته منهای تعطیلات، یا روز کاری استثنایی)</summary>
    public bool IsWorkday { get; set; }
    /// <summary>دلیل/عنوان روز (از تعطیلی مرتبط یا ثبت دستی)</summary>
    [MaxLength(120)] public string? Note { get; set; }
    /// <summary>نوع روز: null = عادی، OFFICIAL / RELIGIOUS / COMPANY / COLLECTIVE / EXTRAWORK</summary>
    [MaxLength(20)] public string? DayKind { get; set; }
    /// <summary>ثبت دستی روی همین روز — بازمحاسبهٔ خودکار نباید آن را بازنویسی کند.</summary>
    public bool IsManual { get; set; }
}

/// <summary>تعطیلات رسمی</summary>
public class HrmBaseHoliday
{
    public int Id { get; set; }
    public short Year { get; set; }
    public byte MonthNo { get; set; }
    public byte DayNo { get; set; }
    [MaxLength(120)] public string Title { get; set; } = "";
    /// <summary>ملی | مذهبی | شرکتی</summary>
    [MaxLength(20)] public string Kind { get; set; } = "ملی";
    public bool IsRecurring { get; set; }
}

/// <summary>فرهنگ داده‌های پایه (نوع قرارداد، وضعیت تأهل، ...)</summary>
public class HrmBaseLookup
{
    public int Id { get; set; }
    [MaxLength(40)] public string Category { get; set; } = "";
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Title { get; set; } = "";
    public short SortNo { get; set; }
    public bool IsActive { get; set; } = true;
}
