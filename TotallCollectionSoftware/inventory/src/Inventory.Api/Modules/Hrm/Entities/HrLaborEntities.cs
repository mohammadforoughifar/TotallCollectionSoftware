using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

// =====================================================================
// فاز ۸ — روابط کار و انضباط (ماژول منابع انسانی)
// ورودی: پرسنل فاز ۲ و حقوق فاز ۴ · خروجی: پروندهٔ اختلاف، اخطار و تخلف،
// کمیتهٔ انضباطی و رأی، جریمهٔ کسر از حقوق (تعدیلات فاز ۴) و تسویهٔ پایان خدمت.
// همهٔ جدول‌ها پیشوند Hrm_IRC_ دارند.
// =====================================================================

/// <summary>پروندهٔ روابط کار — دادخواست، شکایت، اختلاف یا بازرسی با مهلت رسیدگی</summary>
public class HrmIrcCase
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    public int? PersonId { get; set; }
    [MaxLength(30)] public string Kind { get; set; } = "";        // دادخواست / شکایت / اختلاف / بازرسی
    [MaxLength(160)] public string Subject { get; set; } = "";
    [MaxLength(10)] public string OpenDate { get; set; } = "";
    [MaxLength(10)] public string? CloseDate { get; set; }
    public int SlaDays { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";       // باز / در بررسی / ارجاع به مراجع / مختومه
    [MaxLength(80)] public string? Owner { get; set; }
    [MaxLength(200)] public string? Note { get; set; }
}

/// <summary>اقدام پرونده — گردش رسیدگی (جلسه، مذاکره، ارجاع، رأی)</summary>
public class HrmIrcCaseAction
{
    public int Id { get; set; }
    public int CaseId { get; set; }
    public int Step { get; set; }
    [MaxLength(10)] public string ActionDate { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";         // جلسه / مذاکره / ارجاع / رأی / مکاتبه
    [MaxLength(80)] public string? Actor { get; set; }
    [MaxLength(300)] public string? Summary { get; set; }
}

/// <summary>اخطار و تذکر — شفاهی/کتبی با مدت اعتبار و امکان لغو</summary>
public class HrmIrcWarning
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(20)] public string Kind { get; set; } = "";         // شفاهی / کتبی / تذکر
    [MaxLength(60)] public string Title { get; set; } = "";
    [MaxLength(300)] public string? Reason { get; set; }
    [MaxLength(10)] public string IssueDate { get; set; } = "";
    public int EffectiveMonths { get; set; }
    [MaxLength(80)] public string? Issuer { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";       // فعال / منقضی / لغو
    public int? RelatedCaseId { get; set; }
}

/// <summary>تخلف ثبت‌شده — دسته، تاریخ وقوع و شدت (کم/متوسط/شدید)</summary>
public class HrmIrcViolation
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(30)] public string Category { get; set; } = "";     // تأخیر / غیبت / بیانضباطی / ایمنی / مالی
    [MaxLength(10)] public string OccurredDate { get; set; } = "";
    [MaxLength(300)] public string? Description { get; set; }
    [MaxLength(20)] public string Severity { get; set; } = "";     // کم / متوسط / شدید
    [MaxLength(30)] public string? Source { get; set; }            // سرپرست / حضور و غیاب / گزارش همکاران / بازرسی
    [MaxLength(20)] public string Status { get; set; } = "";       // ثبت‌شده / در رسیدگی / مختومه
    public int? WarningId { get; set; }
}

/// <summary>کمیتهٔ انضباطی — اعضا، رئیس و وضعیت</summary>
public class HrmIrcCommittee
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";         // بدوی / تجدیدنظر
    [MaxLength(300)] public string? Members { get; set; }
    [MaxLength(80)] public string? Chair { get; set; }
    [MaxLength(10)] public string EstablishedDate { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";       // فعال / غیرفعال
}

/// <summary>جلسهٔ رسیدگی — تاریخ، محل، صورت‌جلسه و تصمیم</summary>
public class HrmIrcHearing
{
    public int Id { get; set; }
    public int CommitteeId { get; set; }
    public int? CaseId { get; set; }
    public int PersonId { get; set; }
    [MaxLength(10)] public string HearingDate { get; set; } = "";
    [MaxLength(5)] public string StartTime { get; set; } = "";
    [MaxLength(60)] public string? Room { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";       // برگزارشده / در انتظار / لغو
    [MaxLength(200)] public string? Decision { get; set; }
    [MaxLength(300)] public string? Minutes { get; set; }
}

/// <summary>رأی کمیته — نوع (تبرئه/تذکر/اخطار/کسر حقوق/تعلیق/اخراج) و وضعیت اجرا</summary>
public class HrmIrcDecision
{
    public int Id { get; set; }
    public int? CaseId { get; set; }
    public int? HearingId { get; set; }
    public int PersonId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";         // تبرئه / تذکر / اخطار / کسر حقوق / تعلیق / اخراج
    [MaxLength(300)] public string? Reason { get; set; }
    public decimal Amount { get; set; }
    [MaxLength(10)] public string EffectiveDate { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "";       // در انتظار اجرا / اجراشده / لغو
    [MaxLength(80)] public string? ApprovedBy { get; set; }
}

/// <summary>جریمهٔ اجرایی — کسر از حقوق یا تعلیق که به تعدیلات فاز ۴ نوشته می‌شود</summary>
public class HrmIrcPenalty
{
    public int Id { get; set; }
    public int? DecisionId { get; set; }
    public int PersonId { get; set; }
    public short Year { get; set; }
    public byte MonthNo { get; set; }
    public decimal Amount { get; set; }
    [MaxLength(20)] public string Kind { get; set; } = "";         // کسر حقوق / تعلیق
    [MaxLength(200)] public string? Reason { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";       // اعمال‌شده / لغوشده
}

/// <summary>شکایت/درخواست کارمند — با سطح محرمانگی و مسئول رسیدگی</summary>
public class HrmIrcGrievance
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";         // شکایت از همکار / از سرپرست / شرایط کار / حقوق و مزایا
    [MaxLength(160)] public string Subject { get; set; } = "";
    [MaxLength(10)] public string SubmitDate { get; set; } = "";
    [MaxLength(20)] public string Confidentiality { get; set; } = "";  // محرمانه / عادی
    [MaxLength(80)] public string? Handler { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";       // ثبت‌شده / در بررسی / پاسخ‌داده / بسته
    public int ResponseDays { get; set; }
}

/// <summary>پایان خدمت و تسویه — نوع خاتمه، مهلت اطلاع، سنوات و مرخصی</summary>
public class HrmIrcTermination
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(30)] public string Kind { get; set; } = "";         // استعفا / اخراج / پایان قرارداد / بازنشستگی
    [MaxLength(10)] public string RequestDate { get; set; } = "";
    [MaxLength(10)] public string EffectiveDate { get; set; } = "";
    public int NoticeDays { get; set; }
    public decimal LastSalary { get; set; }
    public decimal SeverancePay { get; set; }
    public decimal LeavePay { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "";       // در جریان / تأییدشده / اجراشده
    [MaxLength(200)] public string? Reason { get; set; }
}

/// <summary>چک‌لیست تسویه‌حساب و مفاصاحساب ۵ واحدی پایان خدمت — جدول Hrm_IRC_Clearance</summary>
public class HrmIrcClearance
{
    public int Id { get; set; }
    public int TerminationId { get; set; }
    public int SortOrder { get; set; }
    [MaxLength(60)] public string UnitName { get; set; } = "";     // IT / اموال / مالی / رفاه / منابع انسانی
    [MaxLength(160)] public string CheckItem { get; set; } = "";   // شرح تحویل (لپ‌تاپ، کارت، تنخواه، مانده وام...)
    [MaxLength(20)] public string Status { get; set; } = "در انتظار"; // در انتظار / تأییدشده / دارای بدهی
    [MaxLength(80)] public string? SignerName { get; set; }
    [MaxLength(10)] public string? SignedDate { get; set; }        // تاریخ شمسی YYYY/MM/DD
    public decimal DebtAmount { get; set; }                        // بدهی کشف‌شده در واحد (ریال)
    [MaxLength(200)] public string? Note { get; set; }
}
