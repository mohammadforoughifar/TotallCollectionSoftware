using System.Globalization;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور فاز ۱۳ — همهٔ محاسبات کارگزینی و جذب از این‌جا می‌آید:
/// <list type="bullet">
/// <item>مراحل قیف جذب و اعتبارسنجی جابه‌جایی بین مراحل.</item>
/// <item>امتیاز کل کاندید از میانگین وزنی مصاحبه‌ها و آزمون‌ها.</item>
/// <item>مدت پر شدن جایگاه (Time to fill) و هزینهٔ هر استخدام.</item>
/// <item>نرخ پذیرش پیشنهاد و پوشش تعداد مصوب درخواست نیرو.</item>
/// </list>
/// </summary>
public static class HrRecruitmentEngine
{
    /// <summary>مراحل قیف به ترتیب؛ «رد» مرحله نیست و از گردش خارج می‌شود.</summary>
    public static readonly string[] Stages = ["دریافت", "غربالگری", "مصاحبه", "آزمون", "پیشنهاد", "استخدام"];

    public const string Rejected = "رد";

    /// <summary>شمارهٔ مرحله (۱ تا ۶)؛ برای «رد» صفر.</summary>
    public static int StageOrder(string? stage)
    {
        var i = Array.IndexOf(Stages, stage ?? "");
        return i < 0 ? 0 : i + 1;
    }

    public static bool IsValidStage(string? stage) =>
        !string.IsNullOrWhiteSpace(stage) && (Stages.Contains(stage) || stage == Rejected);

    /// <summary>مرحلهٔ بعدی؛ در «استخدام» همان می‌ماند.</summary>
    public static string NextStage(string? stage)
    {
        var order = StageOrder(stage);
        return order <= 0 || order >= Stages.Length ? (stage ?? Stages[0]) : Stages[order];
    }

    /// <summary>آیا این مرحله پایانی (استخدام یا رد) است؟</summary>
    public static bool IsClosed(string? stage) => stage == Rejected || stage == Stages[^1];

    /// <summary>درصد پیشرفت در قیف (رد = ۰).</summary>
    public static int StagePercent(string? stage)
    {
        var order = StageOrder(stage);
        return order == 0 ? 0 : (int)Math.Round(order * 100m / Stages.Length, MidpointRounding.AwayFromZero);
    }

    /// <summary>درصد قبولی در آزمون؛ نمرهٔ صفر یا حداکثر صفر ⇒ ۰.</summary>
    public static int ScorePercent(decimal score, decimal maxScore)
    {
        if (maxScore <= 0) return 0;
        var pct = score * 100m / maxScore;
        return (int)Math.Round(Math.Clamp(pct, 0m, 100m), MidpointRounding.AwayFromZero);
    }

    public static bool IsPassed(decimal score, decimal passScore) => score >= passScore;

    /// <summary>میانگین وزنی مصاحبه‌ها و آزمون‌ها: وزن مصاحبه ۶۰٪ و آزمون ۴۰٪.</summary>
    public static int BlendedScore(IEnumerable<decimal> interviewPercents, IEnumerable<decimal> assessmentPercents)
    {
        var ints = interviewPercents.ToList();
        var asss = assessmentPercents.ToList();
        var iv = ints.Count == 0 ? (decimal?)null : ints.Average();
        var av = asss.Count == 0 ? (decimal?)null : asss.Average();
        decimal result = (iv, av) switch
        {
            (null, null) => 0m,
            (not null, null) => iv!.Value,
            (null, not null) => av!.Value,
            _ => iv!.Value * 0.6m + av!.Value * 0.4m,
        };
        return (int)Math.Round(Math.Clamp(result, 0m, 100m), MidpointRounding.AwayFromZero);
    }

    /// <summary>تبدیل تاریخ جلالی «۱۴۰۵/۰۹/۰۱» به تاریخ میلادی؛ نامعتبر ⇒ null.</summary>
    public static DateTime? ParseJalali(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parts = value.Trim().Split('/');
        if (parts.Length != 3) return null;
        // تاریخ باید همیشه با صفرِ پیشرو نوشته شود (۱۴۰۵/۰۹/۰۱) تا مقایسهٔ رشته‌ای و مرتب‌سازی درست بماند.
        if (parts[0].Length != 4 || parts[1].Length != 2 || parts[2].Length != 2) return null;
        if (!int.TryParse(parts[0], out var y) || !int.TryParse(parts[1], out var m) || !int.TryParse(parts[2], out var d))
            return null;
        if (y is < 1300 or > 1500 || m is < 1 or > 12 || d is < 1 or > 31) return null;
        try
        {
            return new PersianCalendar().ToDateTime(y, m, d, 0, 0, 0, 0);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    public static bool IsJalali(string? value) => ParseJalali(value) is not null;

    /// <summary>اختلاف روز بین دو تاریخ جلالی (b − a)؛ نامعتبر ⇒ null.</summary>
    public static int? DaysBetween(string? from, string? to)
    {
        var a = ParseJalali(from);
        var b = ParseJalali(to);
        if (a == null || b == null) return null;
        return (int)Math.Round((b.Value - a.Value).TotalDays, MidpointRounding.AwayFromZero);
    }

    /// <summary>مدت پر شدن جایگاه: روزهای میان تاریخ درخواست نیرو و تاریخ استخدام.</summary>
    public static int? TimeToFillDays(string? requestDate, string? hireDate) => DaysBetween(requestDate, hireDate);

    /// <summary>هزینهٔ هر استخدام = مجموع هزینهٔ کانال‌ها ÷ تعداد استخدام؛ بدون استخدام ⇒ ۰.</summary>
    public static decimal CostPerHire(decimal totalChannelCost, int hires) =>
        hires <= 0 ? 0m : Math.Round(totalChannelCost / hires, 0, MidpointRounding.AwayFromZero);

    /// <summary>نرخ پذیرش پیشنهاد (درصد).</summary>
    public static int AcceptanceRate(int accepted, int sent)
    {
        if (sent <= 0) return 0;
        var pct = accepted * 100m / sent;
        return (int)Math.Round(Math.Clamp(pct, 0m, 100m), MidpointRounding.AwayFromZero);
    }

    /// <summary>پوشش تعداد مصوب: درصد استخدام‌شده نسبت به مجموع نفرات درخواست‌شده.</summary>
    public static int HeadCountCoverage(int hired, int requested)
    {
        if (requested <= 0) return 0;
        var pct = hired * 100m / requested;
        return (int)Math.Round(Math.Clamp(pct, 0m, 100m), MidpointRounding.AwayFromZero);
    }

    /// <summary>آیا پیشنهاد در تاریخ مرجع منقضی شده است؟ (تاریخ انقضا &lt; مرجع)</summary>
    public static bool IsExpired(string? expiryDate, string? referenceDate)
    {
        var days = DaysBetween(expiryDate, referenceDate);
        return days is > 0;
    }

    /// <summary>وضعیت درخواست نیرو پس از یک اقدام تأیید.</summary>
    public static string RequisitionStatusAfter(string action, int step, int totalSteps) =>
        action == "رد" ? "ردشده" : (step >= totalSteps ? "تأییدشده" : "در انتظار تأیید");

    /// <summary>زنجیرهٔ تأیید درخواست نیرو بر پایهٔ تعداد نفر و اولویت.</summary>
    public static string[] ApprovalStepsOf(int headCount, string? priority) =>
        headCount >= 5 || priority == "فوری"
            ? ["سرپرست واحد", "مدیر منابع انسانی", "معاونت اداری‌مالی"]
            : headCount >= 2
                ? ["سرپرست واحد", "مدیر منابع انسانی"]
                : ["سرپرست واحد"];

    /// <summary>درصد تبدیل هر مرحله (چه تعداد از این مرحله گذشته‌اند).</summary>
    public static int FunnelPercent(int reached, int total)
    {
        if (total <= 0) return 0;
        var pct = reached * 100m / total;
        return (int)Math.Round(Math.Clamp(pct, 0m, 100m), MidpointRounding.AwayFromZero);
    }
}
