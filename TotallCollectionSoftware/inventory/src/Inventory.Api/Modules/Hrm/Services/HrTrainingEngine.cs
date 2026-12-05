using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور فاز ۶ — همهٔ محاسبات آموزش و توسعه از این‌جا می‌آید تا کنترلر و صفحه
/// فقط نمایش بدهند:
/// <list type="bullet">
/// <item>پیشرفت هر ثبت‌نام = ۴۰٪ درصد حضور + ۶۰٪ نمرهٔ آزمون.</item>
/// <item>قبولی = نمره ≥ نمرهٔ قبولی همان آزمون.</item>
/// <item>سطح مهارت (۱ تا ۵) از پیشرفت نهایی استخراج می‌شود.</item>
/// <item>پوشش شکاف = شکاف‌های پوشانده‌شده (فاز ۵) نسبت به کل شکاف‌ها.</item>
/// </list>
/// </summary>
public static class HrTrainingEngine
{
    /// <summary>سهم درصد حضور در پیشرفت نهایی (درصد).</summary>
    public const int AttendanceWeight = 40;

    /// <summary>سهم نمرهٔ آزمون در پیشرفت نهایی (درصد).</summary>
    public const int ExamWeight = 60;

    /// <summary>درصد حضور از تعداد جلسهٔ برگزارشده و حضور ثبت‌شده.</summary>
    public static decimal AttendancePercentOf(int presentCount, int heldCount)
    {
        if (heldCount <= 0) return 0m;
        var pct = (decimal)presentCount * 100m / heldCount;
        return Math.Round(Math.Clamp(pct, 0m, 100m), 1);
    }

    /// <summary>پیشرفت نهایی ثبت‌نام (۰ تا ۱۰۰): ۴۰٪ حضور + ۶۰٪ نمرهٔ آزمون.</summary>
    public static int ProgressOf(decimal attendancePercent, decimal score, decimal maxScore)
    {
        var examPart = maxScore <= 0 ? 0m : Math.Clamp(score / maxScore * 100m, 0m, 100m);
        var raw = attendancePercent * AttendanceWeight / 100m + examPart * ExamWeight / 100m;
        return (int)Math.Round(Math.Clamp(raw, 0m, 100m), MidpointRounding.AwayFromZero);
    }

    /// <summary>قبولی در آزمون بر پایهٔ نمرهٔ قبولی همان آزمون.</summary>
    public static bool IsPassed(decimal score, decimal passScore) => score >= passScore;

    /// <summary>نمرهٔ درصدی آزمون (۰ تا ۱۰۰).</summary>
    public static decimal ScorePercentOf(decimal score, decimal maxScore)
    {
        if (maxScore <= 0) return 0m;
        return Math.Round(Math.Clamp(score / maxScore * 100m, 0m, 100m), 1);
    }

    /// <summary>سطح مهارت (۱ تا ۵) از پیشرفت ۰ تا ۱۰۰.</summary>
    public static int SkillLevelOf(int progress) => progress switch
    {
        >= 90 => 5,
        >= 75 => 4,
        >= 60 => 3,
        >= 40 => 2,
        _ => 1,
    };

    /// <summary>شکاف شایستگی = سطح هدف منهای سطح فعلی (منفی نمی‌شود).</summary>
    public static int GapOf(int currentLevel, int targetLevel) => Math.Max(0, targetLevel - currentLevel);

    /// <summary>درصد پوشش شکاف‌ها — ورودی: شکاف‌های پوشانده‌شده و کل شکاف‌ها.</summary>
    public static int CoveragePercent(int coveredGaps, int totalGaps)
    {
        if (totalGaps <= 0) return 100;
        return (int)Math.Round(Math.Clamp((decimal)coveredGaps * 100m / totalGaps, 0m, 100m), MidpointRounding.AwayFromZero);
    }

    /// <summary>وضعیت ثبت‌نام از پیشرفت: زیر ۱۰۰٪ در جریان، ۱۰۰٪ تکمیل‌شده.</summary>
    public static string StatusOfProgress(int progress) => progress >= 100 ? "تکمیل‌شده" : "در حال گذراندن";

    /// <summary>ارزشیابی کیفی نمرهٔ آزمون (درصد).</summary>
    public static string GradeOfExam(decimal scorePercent) => scorePercent switch
    {
        >= 90m => "عالی",
        >= 80m => "خوب",
        >= 70m => "قابل قبول",
        >= 50m => "مرزی",
        _ => "ضعیف",
    };

    /// <summary>هزینهٔ آموزش یک مجموعهٔ ثبت‌نام.</summary>
    public static decimal TotalCost(IEnumerable<HrmLmsEnrollment> enrollments) =>
        enrollments.Where(e => e.Status != "انصراف").Sum(e => e.Cost);

    /// <summary>سرانهٔ ساعت آموزش هر نفر (میانگین ساعت دوره‌های ثبت‌نام‌شده).</summary>
    public static decimal HoursPerPerson(IEnumerable<HrmLmsEnrollment> enrollments, IReadOnlyDictionary<int, decimal> hoursByCourse)
    {
        var active = enrollments.Where(e => e.Status != "انصراف").ToList();
        if (active.Count == 0) return 0m;
        var total = active.Sum(e => hoursByCourse.TryGetValue(e.CourseId, out var h) ? h : 0m);
        var persons = active.Select(e => e.PersonId).Distinct().Count();
        if (persons == 0) return 0m;
        return Math.Round(total / persons, 1);
    }
}
