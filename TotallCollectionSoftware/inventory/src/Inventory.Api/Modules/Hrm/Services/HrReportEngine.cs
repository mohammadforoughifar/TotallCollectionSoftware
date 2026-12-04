using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور گزارش‌گیری و داشبورد (فاز ۹).
/// کارها: محاسبهٔ شاخص‌ها از دادهٔ واقعیِ فازهای ۱ تا ۸، عکس لحظه‌ای دوره‌ای،
/// مقایسه با هدف و دورهٔ قبل، درجه‌بندی امتیاز، و قالب‌بندی فارسی.
/// </summary>
public static class HrReportEngine
{
    public static readonly string[] MonthNames =
    {
        "فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور",
        "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند"
    };

    public static string CurrentPeriod => HrmPersianCalendar.CurrentPeriod();

    private static readonly char[] FaDigits = { '۰', '۱', '۲', '۳', '۴', '۵', '۶', '۷', '۸', '۹' };

    /// <summary>تبدیل ارقام لاتین به فارسی.</summary>
    public static string Fa(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] >= '0' && chars[i] <= '9') chars[i] = FaDigits[chars[i] - '0'];
        }
        return new string(chars);
    }

    /// <summary>«۱۴۰۵/۰۹» → «شهریور ۱۴۰۵»</summary>
    public static string MonthLabel(string period)
    {
        var parts = (period ?? "").Split('/');
        if (parts.Length != 2) return period ?? "";
        if (!int.TryParse(parts[0], out var y) || !int.TryParse(parts[1], out var m)) return period;
        if (m < 1 || m > 12) return period;
        return $"{MonthNames[m - 1]} {Fa(y.ToString())}";
    }

    public static string NextPeriod(string period)
    {
        var p = period.Split('/');
        if (p.Length != 2) return period;
        var y = int.Parse(p[0]);
        var m = int.Parse(p[1]);
        return m == 12 ? $"{y + 1}/01" : $"{y}/{m + 1:00}";
    }

    /// <summary>n دورهٔ قبل‌تر (گذشته)؛ n منفی یعنی دورهٔ بعد.</summary>
    public static string ShiftPeriod(string period, int months)
    {
        var p = period.Split('/');
        if (p.Length != 2) return period;
        var idx = int.Parse(p[0]) * 12 + (int.Parse(p[1]) - 1) - months;
        return $"{idx / 12}/{idx % 12 + 1:00}";
    }

    /// <summary>قالب‌بندی مقدار بر پایهٔ واحد شاخص (ریال، درصد، نفر، روز، ساعت).</summary>
    public static string FormatValue(decimal value, string unit, int decimals = 0)
    {
        var num = unit switch
        {
            "درصد" => value.ToString("N1"),
            "ریال" => value.ToString("N0"),
            "ساعت" => value.ToString("N1"),
            _ => decimals > 0 ? value.ToString("N" + decimals) : value.ToString("N0")
        };
        return Fa(num).Replace(",", "،");
    }

    /// <summary>وضعیت شاخص نسبت به هدف (با توجه به جهت مطلوب).</summary>
    public static string StatusOf(decimal value, decimal target, string direction)
    {
        if (target == 0) return "بی‌هدف";
        var ratio = direction == "پایین‌تر" ? (target == 0 ? 1 : target / Math.Max(value, 0.01m)) : value / target;
        return ratio switch
        {
            >= 1.0m => "در هدف",
            >= 0.9m => "نزدیک هدف",
            >= 0.75m => "خارج از هدف",
            _ => "بحرانی"
        };
    }

    public static string StatusClass(string status) => status switch
    {
        "در هدف" => "ok",
        "نزدیک هدف" => "warn",
        "خارج از هدف" => "warn",
        "بحرانی" => "bad",
        _ => "kind"
    };

    /// <summary>درصد تغییر نسبت به دورهٔ قبل.</summary>
    public static decimal Delta(decimal current, decimal previous)
    {
        if (previous == 0) return current == 0 ? 0 : 100m;
        return Math.Round((current - previous) * 100m / Math.Abs(previous), 1);
    }

    public static string TrendWord(decimal delta) => delta > 0.5m ? "صعودی" : delta < -0.5m ? "نزولی" : "ثابت";

    /// <summary>درجهٔ امتیاز: A ≥ ۹۰، B ≥ ۷۵، C ≥ ۶۰، بقیه D.</summary>
    public static string Grade(decimal score) => score switch
    {
        >= 90m => "A",
        >= 75m => "B",
        >= 60m => "C",
        _ => "D"
    };

    public static string GradeClass(string grade) => grade switch
    {
        "A" => "ok",
        "B" => "good",
        "C" => "warn",
        _ => "bad"
    };

    /// <summary>میانگین وزنی امتیازها.</summary>
    public static decimal WeightedScore(IReadOnlyList<decimal> scores, IReadOnlyList<decimal> weights)
    {
        decimal sum = 0, wsum = 0;
        var n = Math.Min(scores.Count, weights.Count);
        for (var i = 0; i < n; i++)
        {
            sum += scores[i] * weights[i];
            wsum += weights[i];
        }
        return wsum == 0 ? 0 : Math.Round(sum / wsum, 1);
    }

    /// <summary>گروه سابقه (ماه) — برای نمودار توزیع.</summary>
    public static string TenureBand(int months) => months switch
    {
        < 12 => "کمتر از ۱ سال",
        < 36 => "۱ تا ۳ سال",
        < 60 => "۳ تا ۵ سال",
        < 120 => "۵ تا ۱۰ سال",
        _ => "بیش از ۱۰ سال"
    };

    /// <summary>گروه سنی — برای نمودار توزیع.</summary>
    public static string AgeBand(int age) => age switch
    {
        < 25 => "زیر ۲۵",
        < 35 => "۲۵ تا ۳۴",
        < 45 => "۳۵ تا ۴۴",
        < 55 => "۴۵ تا ۵۴",
        _ => "۵۵ و بالاتر"
    };

    /// <summary>
    /// محاسبهٔ شاخص‌های مدیریتی از دادهٔ واقعیِ همهٔ فازها.
    /// کلیدها همان <c>HrmRptKpi.Code</c> هستند.
    /// </summary>
    public static async Task<Dictionary<string, decimal>> ComputeAsync(HrmDbContext db, string period,
        CancellationToken ct = default)
    {
        var year = short.Parse(period.Split('/')[0]);
        var month = byte.Parse(period.Split('/')[1]);

        var persons = await db.HrmEmpPersons.CountAsync(ct);
        var activePersons = await db.HrmEmpPersons.CountAsync(x => x.IsActive, ct);
        var employments = await db.HrmEmpEmployments.ToListAsync(ct);
        var avgTenure = employments.Count == 0 ? 0m
            : Math.Round((decimal)employments.Average(x => x.TenureMonths ?? 0), 1);

        var payslips = await db.HrmPayPayslips.Where(x => x.Year == year && x.MonthNo == month).ToListAsync(ct);
        var payrollNet = payslips.Sum(x => x.NetAmount);
        var payrollGross = payslips.Sum(x => x.GrossAmount);
        var payrollTax = payslips.Sum(x => x.TaxAmount);
        var avgNet = payslips.Count == 0 ? 0m : Math.Round(payrollNet / payslips.Count);

        var att = await db.HrmAttMonthlies.Where(x => x.Year == year && x.MonthNo == month).ToListAsync(ct);
        var workDays = att.Sum(x => x.WorkDays);
        var presentDays = att.Sum(x => x.PresentDays);
        var attRate = workDays == 0 ? 0m : Math.Round(presentDays * 100m / workDays, 1);
        var lateMinutes = att.Sum(x => x.LateMinutes);
        var overtimeHours = Math.Round(att.Sum(x => x.OvertimeMinutes) / 60m, 1);

        var evals = await db.HrmPrfEvaluations.Where(x => x.Status == "تأییدشده" || x.Status == "ثبت‌شده").ToListAsync(ct);
        var avgScore = evals.Count == 0 ? 0m : Math.Round(evals.Average(x => x.TotalScore), 1);

        var enrollments = await db.HrmLmsEnrollments.ToListAsync(ct);
        var courses = await db.HrmLmsCourses.ToListAsync(ct);
        var courseHours = courses.Where(c => c.IsActive).Sum(c => c.Hours);
        var capacity = courses.Sum(c => c.Capacity);
        var doneEnroll = enrollments.Count(x => x.Status == "تکمیل‌شده" || x.Status == "اتمام");
        var trainRate = enrollments.Count == 0 ? 0m : Math.Round(doneEnroll * 100m / enrollments.Count, 1);
        var trainHoursPerPerson = activePersons == 0 ? 0m
            : Math.Round(enrollments.Sum(e => e.Progress / 100m * CourseHours(courses, e.CourseId)) / activePersons, 1);

        var welRequests = await db.HrmWelRequests.ToListAsync(ct);
        var welPayments = await db.HrmWelPayments.ToListAsync(ct);
        var welApproved = welRequests.Count(x => x.Status is "تأییدشده" or "پرداخت‌شده" or "پرداخت شد");
        var welRate = welRequests.Count == 0 ? 0m : Math.Round(welApproved * 100m / welRequests.Count, 1);
        var welCost = welPayments.Where(p => p.PayYear == year && p.PayMonth == month).Sum(p => p.Amount);

        var cases = await db.HrmIrcCases.ToListAsync(ct);
        var openCases = cases.Count(x => x.Status != "مختومه");
        var closedOnTime = cases.Count(x => x.CloseDate != null);
        var slaRate = cases.Count == 0 ? 0m : Math.Round(closedOnTime * 100m / cases.Count, 1);
        var warnings = await db.HrmIrcWarnings.CountAsync(x => x.Status == "فعال", ct);
        // جمع در حافظه انجام می‌شود: SQLite عملگر Sum روی decimal را پشتیبانی نمی‌کند
        // (روی SQL Server هم همین نتیجه را می‌دهد و حجم ردیف‌های یک ماه ناچیز است).
        var penaltyRows = await db.HrmIrcPenalties
            .Where(x => x.Year == year && x.MonthNo == month)
            .Select(x => x.Amount).ToListAsync(ct);
        var penalties = penaltyRows.Sum();

        return new Dictionary<string, decimal>
        {
            ["KPI-HEAD"] = persons,
            ["KPI-ACTV"] = persons == 0 ? 0 : Math.Round(activePersons * 100m / persons, 1),
            ["KPI-TEN"] = avgTenure,
            ["KPI-PAY"] = payrollNet,
            ["KPI-AVGP"] = avgNet,
            ["KPI-TAX"] = payrollGross == 0 ? 0 : Math.Round(payrollTax * 100m / payrollGross, 1),
            ["KPI-ATT"] = attRate,
            ["KPI-LATE"] = lateMinutes,
            ["KPI-OT"] = overtimeHours,
            ["KPI-PRF"] = avgScore,
            ["KPI-TRN"] = trainRate,
            ["KPI-TRH"] = trainHoursPerPerson,
            ["KPI-WEL"] = welRate,
            ["KPI-WELC"] = welCost,
            ["KPI-CASE"] = openCases,
            ["KPI-SLA"] = slaRate,
            ["KPI-WARN"] = warnings,
            ["KPI-PEN"] = penalties
        };
    }

    private static decimal CourseHours(List<HrmLmsCourse> courses, int courseId)
    {
        for (var i = 0; i < courses.Count; i++)
        {
            if (courses[i].Id == courseId) return courses[i].Hours;
        }
        return 0m;
    }

    /// <summary>
    /// ثبت/به‌روزرسانی عکس لحظه‌ای یک دوره — ایدمپوتنت بر پایهٔ (شاخص، دوره).
    /// خروجی: تعداد شاخص‌های ثبت‌شده.
    /// </summary>
    public static async Task<int> CaptureAsync(HrmDbContext db, string period, CancellationToken ct = default)
    {
        var values = await ComputeAsync(db, period, ct);
        var kpis = await db.HrmRptKpis.ToListAsync(ct);
        var existing = await db.HrmRptSnapshots.Where(s => s.Period == period).ToListAsync(ct);
        var stamp = HrmPersianCalendar.TodayTime();
        var n = 0;

        foreach (var kpi in kpis)
        {
            if (!values.TryGetValue(kpi.Code, out var value)) continue;
            var row = existing.Find(s => s.KpiCode == kpi.Code);
            if (row == null)
            {
                db.HrmRptSnapshots.Add(new HrmRptSnapshot
                {
                    KpiCode = kpi.Code,
                    Period = period,
                    Value = value,
                    TargetValue = kpi.Target,
                    CapturedAt = stamp
                });
            }
            else
            {
                row.Value = value;
                row.TargetValue = kpi.Target;
                row.CapturedAt = stamp;
            }
            n++;
        }

        await db.SaveChangesAsync(ct);
        return n;
    }

    /// <summary>درصد تحقق هدف برای نمایش نوار پیشرفت (۰..۱۰۰).</summary>
    public static int GoalPercent(decimal value, decimal target, string direction)
    {
        if (target == 0) return 0;
        var ratio = direction == "پایین‌تر"
            ? (value == 0 ? 100m : target * 100m / value)
            : value * 100m / target;
        var pct = (int)Math.Round(Math.Clamp(ratio, 0m, 130m));
        return pct;
    }
}
