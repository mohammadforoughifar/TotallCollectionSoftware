using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور فاز ۸ — روابط کار و انضباط.
/// <list type="bullet">
/// <item>مهلت رسیدگی (SLA) بر پایهٔ نوع پرونده؛ پروندهٔ بازِ گذشته از مهلت «عقب‌افتاده» است.</item>
/// <item>اخطار با مدت اعتبار ماهانه منقضی می‌شود (تاریخ‌های شمسی با <see cref="PersianCalendar"/>).</item>
/// <item>جریمهٔ کسر حقوق = درصدی از حقوق پایه بر اساس شدت تخلف، سقف ۳ روز حقوق.</item>
/// <item>سنوات پایان خدمت = سال‌های خدمت × حقوق آخر (سقف ۳۰ سال).</item>
/// </list>
/// </summary>
public static class HrLaborEngine
{
    private static readonly System.Globalization.PersianCalendar Pc = new();

    /// <summary>تاریخ شمسی «yyyy/MM/dd» را به میلادی تبدیل می‌کند؛ نامعتبر → null.</summary>
    public static DateTime? Parse(string? jalali)
    {
        if (string.IsNullOrWhiteSpace(jalali)) return null;
        var parts = jalali.Trim().Split('/');
        if (parts.Length < 3) return null;
        if (!int.TryParse(parts[0], out var y) || !int.TryParse(parts[1], out var m) || !int.TryParse(parts[2], out var d))
            return null;
        if (y < 1200 || y > 1600 || m < 1 || m > 12 || d < 1 || d > 31) return null;
        try { return Pc.ToDateTime(y, m, d, 0, 0, 0, 0); }
        catch { return null; }
    }

    /// <summary>فاصلهٔ روز بین دو تاریخ شمسی (b − a).</summary>
    public static int DaysBetween(string? from, string? to)
    {
        var a = Parse(from);
        var b = Parse(to);
        if (a == null || b == null) return 0;
        return (int)(b.Value.Date - a.Value.Date).TotalDays;
    }

    /// <summary>ماه‌های گذشته از تاریخ صدور تا مرجع (پیش‌فرض امروز).</summary>
    public static int MonthsSince(string? issueDate, string? reference = null)
    {
        var a = Parse(issueDate);
        var b = reference == null ? HrmPersianCalendar.NowIran().Date : Parse(reference);
        if (a == null || b == null) return 0;
        var months = (b.Value.Year - a.Value.Year) * 12 + (b.Value.Month - a.Value.Month);
        if (b.Value.Day < a.Value.Day) months--;
        return Math.Max(0, months);
    }

    /// <summary>مهلت استاندارد رسیدگی هر نوع پرونده (روز).</summary>
    public static int SlaOf(string kind) => kind switch
    {
        "دادخواست" => 45,
        "شکایت" => 21,
        "اختلاف" => 30,
        "بازرسی" => 15,
        _ => 30,
    };

    /// <summary>سن پرونده به روز؛ برای پروندهٔ مختومه از تاریخ بستن استفاده می‌شود.</summary>
    public static int CaseAgeDays(string openDate, string? closeDate, string? reference = null) =>
        DaysBetween(openDate, string.IsNullOrWhiteSpace(closeDate) ? (reference ?? HrmPersianCalendar.Today()) : closeDate);

    /// <summary>آیا پرونده از مهلت رسیدگی گذشته است؟</summary>
    public static bool IsOverdue(string openDate, string? closeDate, int slaDays, string? reference = null)
    {
        if (!string.IsNullOrWhiteSpace(closeDate)) return false;
        return CaseAgeDays(openDate, null, reference) > slaDays;
    }

    /// <summary>وضعیت محاسباتی پرونده برای نمایش.</summary>
    public static string DisplayStatusOf(string status, bool overdue)
    {
        if (status == "مختومه") return "مختومه";
        return overdue ? "عقب‌افتاده" : status;
    }

    /// <summary>وزن شدت تخلف.</summary>
    public static int SeverityWeightOf(string severity) => severity switch
    {
        "شدید" => 3,
        "متوسط" => 2,
        _ => 1,
    };

    /// <summary>درصد کسر حقوق بر پایهٔ نوع رأی و شدت (۰ تا ۱۰۰).</summary>
    public static decimal DeductionPercentOf(string kind, string severity) => kind switch
    {
        "کسر حقوق" => SeverityWeightOf(severity) * 1.5m,   // ۱.۵٪ تا ۴.۵٪ حقوق پایه
        "تعلیق" => 10m,
        _ => 0m,
    };

    /// <summary>مبلغ جریمه با سقف ۳ روز حقوق (حقوق ماهانه ÷ ۳۰ × ۳).</summary>
    public static decimal PenaltyAmountOf(decimal baseSalary, string kind, string severity)
    {
        if (baseSalary <= 0) return 0m;
        var dailySalary = baseSalary / 30m;
        var cap = dailySalary * 3m;
        var raw = baseSalary * DeductionPercentOf(kind, severity) / 100m;
        return Math.Round(Math.Min(raw, cap), 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>مهلت اطلاع پایان خدمت بر پایهٔ نوع خاتمه (روز).</summary>
    public static int NoticeDaysOf(string kind) => kind switch
    {
        "استعفا" => 30,
        "اخراج" => 0,
        "بازنشستگی" => 90,
        _ => 30,
    };

    /// <summary>سنوات = سال‌های خدمت × حقوق آخر (سقف ۳۰ سال).</summary>
    public static decimal SeveranceOf(decimal lastSalary, int years)
    {
        var y = Math.Clamp(years, 0, 30);
        return Math.Round(lastSalary * y, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>آیا اخطار با توجه به مدت اعتبار هنوز فعال است؟</summary>
    public static bool IsWarningActive(string issueDate, int effectiveMonths, string? reference = null)
    {
        if (effectiveMonths <= 0) return true;
        return MonthsSince(issueDate, reference) < effectiveMonths;
    }

    /// <summary>وضعیت اخطار: لغوشده دست‌نخورده؛ وگرنه فعال/منقضی از روی تاریخ.</summary>
    public static string WarningStatusOf(string status, string issueDate, int effectiveMonths, string? reference = null)
    {
        if (status == "لغو") return "لغو";
        return IsWarningActive(issueDate, effectiveMonths, reference) ? "فعال" : "منقضی";
    }

    /// <summary>درصد پاسخ‌گویی به شکایت‌ها (پاسخ‌داده یا بسته).</summary>
    public static int ResponseRateOf(int answered, int total)
    {
        if (total <= 0) return 100;
        return (int)Math.Round(Math.Clamp((decimal)answered * 100m / total, 0m, 100m), MidpointRounding.AwayFromZero);
    }

    /// <summary>ریسک انضباطی هر نفر: ۰ تا ۱۰۰ بر پایهٔ تخلف‌ها و اخطارهای فعال.</summary>
    public static int RiskScoreOf(IEnumerable<HrmIrcViolation> violations, IEnumerable<HrmIrcWarning> activeWarnings)
    {
        var score = violations.Sum(v => SeverityWeightOf(v.Severity) * 8) + activeWarnings.Count() * 12;
        return Math.Clamp(score, 0, 100);
    }
}
