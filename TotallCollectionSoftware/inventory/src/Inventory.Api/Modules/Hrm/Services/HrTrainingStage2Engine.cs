using System.Security.Cryptography;
using System.Text;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور محاسبات مرحلهٔ ۲ آموزش سازمانی (ISO 10015):
/// ۱) تقویم ۱۲ ماهه و تشخیص تداخل مدرس/اتاق/پرسنل
/// ۲) آستانهٔ حضور و واجدشرایط بودن گواهینامه
/// ۳) ارزیابی اثربخشی ۴ سطحی کرک‌پاتریک (L1–L4) + Phillips ROI
/// ۴) تولید شمارهٔ یکتا، کد استعلام اصالت و تاریخ انقضای بازآموزی گواهینامه
/// </summary>
public static class HrTrainingStage2Engine
{
    public const decimal DefaultMinAttendancePercent = 75m;

    public static readonly string[] JalaliMonths =
    {
        "فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور",
        "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند"
    };

    public sealed record ScheduleConflict(
        string Kind,       // مدرس / مکان / فراگیر
        string Severity,   // بحرانی / هشدار
        string Date,
        string TimeRange,
        int SessionAId,
        int SessionBId,
        string CourseATitle,
        string CourseBTitle,
        string ResourceName,
        string Description);

    /// <summary>تبدیل ساعت متنی HH:mm به دقیقه از ابتدای روز.</summary>
    public static int ParseMinutes(string? hhmm)
    {
        if (string.IsNullOrWhiteSpace(hhmm)) return -1;
        var parts = hhmm.Trim().Split(':');
        if (parts.Length < 2) return -1;
        if (!int.TryParse(parts[0], out var h) || !int.TryParse(parts[1], out var m)) return -1;
        if (h < 0 || h > 23 || m < 0 || m > 59) return -1;
        return h * 60 + m;
    }

    /// <summary>بررسی هم‌پوشانی دو بازهٔ زمانی در یک روز.</summary>
    public static bool TimesOverlap(string? startA, string? endA, string? startB, string? endB)
    {
        var sA = ParseMinutes(startA);
        var eA = ParseMinutes(endA);
        var sB = ParseMinutes(startB);
        var eB = ParseMinutes(endB);
        if (sA < 0 || eA <= sA || sB < 0 || eB <= sB) return false;
        return sA < eB && sB < eA;
    }

    /// <summary>استخراج سال و ماه از تاریخ شمسی YYYY/MM/DD.</summary>
    public static (int Year, int Month) ExtractJalaliYearMonth(string? jalaliDate)
    {
        if (string.IsNullOrWhiteSpace(jalaliDate)) return (0, 0);
        var p = jalaliDate.Trim().Replace('-', '/').Split('/');
        if (p.Length < 2) return (0, 0);
        if (!int.TryParse(p[0], out var y) || !int.TryParse(p[1], out var m)) return (0, 0);
        if (m < 1 || m > 12) return (y, 0);
        return (y, m);
    }

    /// <summary>اضافه کردن تعداد ماه به تاریخ شمسی YYYY/MM/DD (برای تاریخ انقضای بازآموزی).</summary>
    public static string? AddJalaliMonths(string? jalaliDate, int months)
    {
        if (string.IsNullOrWhiteSpace(jalaliDate) || months <= 0) return null;
        var p = jalaliDate.Trim().Replace('-', '/').Split('/');
        if (p.Length < 3) return null;
        if (!int.TryParse(p[0], out var y) || !int.TryParse(p[1], out var m) || !int.TryParse(p[2], out var d))
            return null;
        var total = (y * 12 + (m - 1)) + months;
        var ny = total / 12;
        var nm = (total % 12) + 1;
        var maxDay = nm <= 6 ? 31 : (nm <= 11 ? 30 : 29);
        var nd = Math.Min(d, maxDay);
        return $"{ny:0000}/{nm:00}/{nd:00}";
    }

    /// <summary>
    /// تشخیص کامل تداخل‌های تقویم آموزشی روی جلسات غیرلغوشده:
    /// ۱) تداخل مدرس  ۲) تداخل اتاق/مکان  ۳) تداخل پرسنل ثبت‌نام‌شده.
    /// </summary>
    public static List<ScheduleConflict> DetectScheduleConflicts(
        IReadOnlyList<HrmLmsSession> sessions,
        IReadOnlyDictionary<int, HrmLmsCourse> courseMap,
        IReadOnlyDictionary<int, string> instructorNames,
        IReadOnlyDictionary<int, HashSet<int>> activePersonIdsByCourse,
        IReadOnlyDictionary<int, string> personNames)
    {
        var active = sessions.Where(s => s.Status != "لغو" && !string.IsNullOrWhiteSpace(s.SessionDate)).ToList();
        var conflicts = new List<ScheduleConflict>();

        for (var i = 0; i < active.Count; i++)
        {
            var a = active[i];
            if (!courseMap.TryGetValue(a.CourseId, out var cA)) continue;

            for (var j = i + 1; j < active.Count; j++)
            {
                var b = active[j];
                if (a.SessionDate != b.SessionDate) continue;
                if (!TimesOverlap(a.StartTime, a.EndTime, b.StartTime, b.EndTime)) continue;
                if (!courseMap.TryGetValue(b.CourseId, out var cB)) continue;

                var range = $"{a.StartTime}–{a.EndTime} ∩ {b.StartTime}–{b.EndTime}";

                // ۱) تداخل مدرس
                if (cA.InstructorId.HasValue && cB.InstructorId.HasValue && cA.InstructorId == cB.InstructorId && a.CourseId != b.CourseId)
                {
                    var insName = instructorNames.TryGetValue(cA.InstructorId.Value, out var nm) ? nm : $"مدرس #{cA.InstructorId}";
                    conflicts.Add(new ScheduleConflict(
                        "مدرس", "بحرانی", a.SessionDate, range, a.Id, b.Id, cA.Title, cB.Title, insName,
                        $"تداخل زمانی مدرس «{insName}» بین دوره‌های «{cA.Title}» و «{cB.Title}»"));
                }

                // ۲) تداخل اتاق/مکان
                var rA = (a.Room ?? "").Trim();
                var rB = (b.Room ?? "").Trim();
                if (!string.IsNullOrEmpty(rA) && !string.IsNullOrEmpty(rB)
                    && !rA.Contains("آنلاین", StringComparison.OrdinalIgnoreCase)
                    && !rA.Contains("مجازی", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(rA, rB, StringComparison.OrdinalIgnoreCase))
                {
                    conflicts.Add(new ScheduleConflict(
                        "مکان", "بحرانی", a.SessionDate, range, a.Id, b.Id, cA.Title, cB.Title, rA,
                        $"رزرو هم‌زمان اتاق «{rA}» برای جلسات «{cA.Title}» و «{cB.Title}»"));
                }

                // ۳) تداخل پرسنل ثبت‌نام‌شده
                if (a.CourseId != b.CourseId
                    && activePersonIdsByCourse.TryGetValue(a.CourseId, out var setA)
                    && activePersonIdsByCourse.TryGetValue(b.CourseId, out var setB))
                {
                    var shared = setA.Intersect(setB).ToList();
                    if (shared.Count > 0)
                    {
                        var sampleNames = string.Join("، ", shared.Take(3).Select(pid => personNames.TryGetValue(pid, out var pn) ? pn : $"#{pid}"));
                        if (shared.Count > 3) sampleNames += $" و {shared.Count - 3} نفر دیگر";
                        conflicts.Add(new ScheduleConflict(
                            "فراگیر", "هشدار", a.SessionDate, range, a.Id, b.Id, cA.Title, cB.Title, sampleNames,
                            $"تداخل کلاسی {shared.Count} فراگیر ({sampleNames}) بین «{cA.Title}» و «{cB.Title}»"));
                    }
                }
            }
        }

        return conflicts;
    }

    /// <summary>محاسبهٔ خودکار امتیازها و شاخص‌های هر ۴ سطح ارزیابی کرک‌پاتریک (L1–L4).</summary>
    public static void ComputeEvaluationScores(HrmLmsEvaluation ev)
    {
        ev.Level = Math.Clamp(ev.Level, 1, 4);

        if (ev.Level is 1 or 3)
        {
            ev.Metric1 = Math.Clamp(ev.Metric1, 1, 5);
            ev.Metric2 = Math.Clamp(ev.Metric2, 1, 5);
            ev.Metric3 = Math.Clamp(ev.Metric3, 1, 5);
            ev.Metric4 = Math.Clamp(ev.Metric4, 1, 5);
            var avg5 = (ev.Metric1 + ev.Metric2 + ev.Metric3 + ev.Metric4) / 4m;
            ev.OverallScore = Math.Round(avg5 * 20m, 1); // تبدیل مقیاس ۵ به ۱۰۰
        }
        else if (ev.Level == 2)
        {
            var pre = Math.Clamp(ev.PreTestScore ?? 0m, 0m, 100m);
            var post = Math.Clamp(ev.PostTestScore ?? 0m, 0m, 100m);
            ev.PreTestScore = Math.Round(pre, 1);
            ev.PostTestScore = Math.Round(post, 1);
            ev.LearningGain = Math.Round(post - pre, 1);
            ev.OverallScore = Math.Round(post, 1);
        }
        else if (ev.Level == 4)
        {
            var benefit = Math.Max(0m, ev.EstimatedBenefit ?? 0m);
            var cost = Math.Max(0m, ev.BaseCost ?? 0m);
            ev.EstimatedBenefit = benefit;
            ev.BaseCost = cost;
            if (cost > 0m)
            {
                ev.RoiPercent = Math.Round((benefit - cost) / cost * 100m, 1);
                // امتیاز نرمال‌شده از ۰ تا ۱۰۰ برای نمودار مقایسه‌ای (ROI >= 100% => 100)
                ev.OverallScore = Math.Round(Math.Clamp(50m + (ev.RoiPercent.Value / 2m), 0m, 100m), 1);
            }
            else if (ev.KpiBefore.HasValue && ev.KpiAfter.HasValue && ev.KpiBefore.Value != 0m)
            {
                var pct = Math.Abs((ev.KpiAfter.Value - ev.KpiBefore.Value) / ev.KpiBefore.Value * 100m);
                ev.RoiPercent = Math.Round(pct, 1);
                ev.OverallScore = Math.Round(Math.Clamp(pct, 0m, 100m), 1);
            }
            else
            {
                ev.RoiPercent = 0m;
                ev.OverallScore = Math.Clamp(ev.OverallScore, 0m, 100m);
            }
        }
    }

    /// <summary>محاسبهٔ بهرهٔ یادگیری نرمال‌شدهٔ Hake برای سطح ۲ کرک‌پاتریک.</summary>
    public static decimal ComputeNormalizedGain(decimal pre, decimal post)
    {
        var denom = 100m - Math.Clamp(pre, 0m, 100m);
        if (denom <= 0m) return 0m;
        return Math.Round(Math.Clamp((post - pre) / denom * 100m, -100m, 100m), 1);
    }

    /// <summary>بررسی واجدشرایط بودن فراگیر برای صدور گواهینامهٔ رسمی.</summary>
    public static bool IsEligibleForCertificate(
        decimal attendancePercent,
        int progress,
        bool? examPassed,
        decimal minAttendance = DefaultMinAttendancePercent)
    {
        if (attendancePercent < minAttendance) return false;
        if (examPassed.HasValue && !examPassed.Value) return false;
        return progress >= 60;
    }

    /// <summary>تولید شمارهٔ گواهینامهٔ رسمی استاندارد (مثلاً CERT-1405-CRS01-0012).</summary>
    public static string GenerateCertificateNo(int year, string courseCode, int sequence)
    {
        var cleanCode = new string((courseCode ?? "LMS").ToUpperInvariant().Where(char.IsLetterOrDigit).Take(8).ToArray());
        if (string.IsNullOrEmpty(cleanCode)) cleanCode = "LMS";
        return $"CERT-{year}-{cleanCode}-{sequence:0000}";
    }

    /// <summary>تولید کد استعلام اصالت ۸ کاراکتری یکتا و خوانا.</summary>
    public static string GenerateVerifyCode(int courseId, int personId, int sequence)
    {
        var raw = $"HRM-CERT-{courseId}-{personId}-{sequence}-{DateTime.UtcNow.Ticks}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var sb = new StringBuilder(8);
        for (var i = 0; i < 8; i++)
            sb.Append(alphabet[hash[i] % alphabet.Length]);
        return sb.ToString();
    }
}
