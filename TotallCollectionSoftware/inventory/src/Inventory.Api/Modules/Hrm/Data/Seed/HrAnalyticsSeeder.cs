using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// فاز ۱۵ — بذر دادهٔ نمونهٔ داشبورد تحلیلی (Hrm_ANL_*).
/// idempotent: اگر شاخصی وجود داشته باشد، هیچ کاری انجام نمی‌شود.
/// </summary>
public static class HrAnalyticsSeeder
{
    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (await db.HrmAnlMetrics.AnyAsync(ct)) return;

        // ------------------------------------------------------------ تعریف شاخص‌ها
        var metrics = new List<HrmAnlMetric>
        {
            New("EMP-HEADCOUNT", "پرسنل فعال", "نیرو", "فاز ۲ — پرسنل", "نفر", "بالاتر بهتر", "تعداد پرونده‌های فعال"),
            New("EMP-ORG", "واحدهای سازمانی", "نیرو", "فاز ۱ — پایه", "نفر", "بالاتر بهتر", "شمار واحدهای فعال"),
            New("REC-HIRES", "استخدام‌های ثبت‌شده", "جذب", "فاز ۱۳ — کارگزینی", "نفر", "بالاتر بهتر", "شمار استخدام‌ها"),
            New("REC-PIPELINE", "درخواست‌های شغلی", "جذب", "فاز ۱۳ — کارگزینی", "نفر", "بالاتر بهتر", "حجم قیف جذب"),
            New("SUC-COVERAGE", "پوشش جانشینی", "توسعه", "فاز ۱۴ — جانشین‌پروری", "درصد", "بالاتر بهتر", "پست‌های دارای جانشین ÷ پست‌های فعال"),
            New("SUC-READY", "جانشین آمادهٔ انتصاب", "توسعه", "فاز ۱۴ — جانشین‌پروری", "نفر", "بالاتر بهتر", "جانشین با باند «آمادهٔ انتصاب»"),
            New("DEV-PROGRESS", "میانگین پیشرفت برنامهٔ توسعه", "توسعه", "فاز ۱۴ — جانشین‌پروری", "درصد", "بالاتر بهتر", "میانگین درصد برنامه‌های IDP"),
            New("TAL-TIERA", "اعضای رتبهٔ A", "توسعه", "فاز ۱۴ — جانشین‌پروری", "نفر", "بالاتر بهتر", "اعضای استخر با رتبهٔ A"),
            New("TRN-ENROLL", "ثبت‌نام‌های آموزشی", "عملکرد", "فاز ۶ — آموزش", "نفر", "بالاتر بهتر", "شمار ثبت‌نام دوره‌ها"),
            New("PRF-EVAL", "ارزیابی‌های عملکرد", "عملکرد", "فاز ۵ — عملکرد", "نفر", "بالاتر بهتر", "شمار ارزیابی‌های ثبت‌شده"),
            New("WEL-REQ", "درخواست‌های رفاهی", "رفاه", "فاز ۷ — رفاه", "نفر", "پایین‌تر بهتر", "حجم درخواست‌های رفاهی"),
            New("ANL-ALERT", "هشدارهای باز", "ایمنی", "فاز ۱۵ — تحلیل", "نفر", "پایین‌تر بهتر", "هشدارهای با وضعیت باز"),
            New("ANL-INSIGHT", "بینش‌های منتشرشده", "نیرو", "فاز ۱۵ — تحلیل", "نفر", "بالاتر بهتر", "تحلیل‌های منتشرشده"),
            New("TURNOVER", "نرخ خروج سالانه", "نیرو", "فاز ۲ — پرسنل", "درصد", "پایین‌تر بهتر", "خروجی‌ها ÷ میانگین نیرو"),
        };
        db.HrmAnlMetrics.AddRange(metrics);
        await db.SaveChangesAsync(ct);
        var m = metrics.ToDictionary(x => x.Code);

        // ------------------------------------------------------------ داشبوردها
        var dashboards = new List<HrmAnlDashboard>
        {
            new() { Code = "ANL-EXEC", Title = "داشبورد مدیریت ارشد", Audience = "مدیریت ارشد", Period = "ماهانه",
                    OwnerName = "مدیر منابع انسانی", Status = "فعال", IsDefault = true,
                    Note = "شش شاخص کلیدی نیرو، جذب و جانشینی", CreatedAt = DateTime.Now },
            new() { Code = "ANL-HR", Title = "داشبورد عملیات منابع انسانی", Audience = "منابع انسانی", Period = "هفتگی",
                    OwnerName = "کارشناس تحلیل", Status = "فعال",
                    Note = "پایش هفتگی آموزش، عملکرد و رفاه", CreatedAt = DateTime.Now },
            new() { Code = "ANL-TALENT", Title = "داشبورد استعداد و جانشینی", Audience = "مدیران", Period = "فصلی",
                    OwnerName = "مدیر توسعه استعداد", Status = "غیرفعال",
                    Note = "برای جلسات کالیبراسیون فصلی", CreatedAt = DateTime.Now },
        };
        db.HrmAnlDashboards.AddRange(dashboards);
        await db.SaveChangesAsync(ct);
        var d = dashboards.ToDictionary(x => x.Code);

        var widgets = new List<HrmAnlWidget>
        {
            W(d["ANL-EXEC"], m["EMP-HEADCOUNT"], "پرسنل فعال", "کارت شاخص", "S", 1, "#4338ca", null),
            W(d["ANL-EXEC"], m["SUC-COVERAGE"], "پوشش جانشینی", "کارت شاخص", "S", 2, "#0d9488", 80),
            W(d["ANL-EXEC"], m["REC-HIRES"], "استخدام‌ها", "نمودار میله‌ای", "M", 3, "#b45309", null),
            W(d["ANL-EXEC"], m["TURNOVER"], "نرخ خروج", "نمودار خطی", "M", 4, "#b91c1c", 8),
            W(d["ANL-HR"], m["TRN-ENROLL"], "ثبت‌نام آموزشی", "نمودار میله‌ای", "M", 1, "#0ea5e9", null),
            W(d["ANL-HR"], m["PRF-EVAL"], "ارزیابی عملکرد", "کارت شاخص", "S", 2, "#8b5cf6", null),
            W(d["ANL-HR"], m["WEL-REQ"], "درخواست رفاهی", "نمودار خطی", "M", 3, "#059669", null),
            W(d["ANL-TALENT"], m["DEV-PROGRESS"], "پیشرفت برنامهٔ توسعه", "کارت شاخص", "S", 1, "#4338ca", 60),
            W(d["ANL-TALENT"], m["SUC-READY"], "جانشین آمادهٔ انتصاب", "ماتریس", "L", 2, "#7c3aed", null),
        };
        db.HrmAnlWidgets.AddRange(widgets);
        await db.SaveChangesAsync(ct);

        // ------------------------------------------------------------ هدف‌ها (دورهٔ ۱۴۰۵/۰۹)
        var targets = new List<HrmAnlTarget>
        {
            T(m["EMP-HEADCOUNT"], "1405/09", 30, 5, "مدیر منابع انسانی"),
            T(m["SUC-COVERAGE"], "1405/09", 90, 10, "مدیر توسعه استعداد"),
            T(m["SUC-READY"], "1405/09", 4, 0, "مدیر توسعه استعداد"),
            T(m["DEV-PROGRESS"], "1405/09", 60, 10, "مدیر آموزش"),
            T(m["REC-HIRES"], "1405/09", 3, 0, "مدیر جذب"),
            T(m["TRN-ENROLL"], "1405/09", 25, 10, "مدیر آموزش"),
            T(m["TURNOVER"], "1405/09", 8, 15, "مدیر منابع انسانی"),
            T(m["ANL-ALERT"], "1405/09", 2, 0, "کارشناس تحلیل"),
        };
        db.HrmAnlTargets.AddRange(targets);
        await db.SaveChangesAsync(ct);
        var targetOf = targets.ToDictionary(x => x.MetricId);

        // ------------------------------------------------------------ عکس وضعیت‌ها
        var snapshots = new List<HrmAnlSnapshot>
        {
            new() { Code = "SNP-1405-06", Period = "1405/06", SnapshotDate = "1405/06/31", Scope = "سازمان",
                    Status = "نهایی", PreparedBy = "کارشناس تحلیل", Note = "بستهٔ پایان شهریور" },
            new() { Code = "SNP-1405-07", Period = "1405/07", SnapshotDate = "1405/07/31", Scope = "سازمان",
                    Status = "نهایی", PreparedBy = "کارشناس تحلیل", Note = "بستهٔ پایان مهر" },
            new() { Code = "SNP-1405-08", Period = "1405/08", SnapshotDate = "1405/08/30", Scope = "سازمان",
                    Status = "نهایی", PreparedBy = "کارشناس تحلیل", Note = "بستهٔ پایان آبان" },
            new() { Code = "SNP-1405-09", Period = "1405/09", SnapshotDate = "1405/09/01", Scope = "سازمان",
                    Status = "پیش‌نویس", PreparedBy = "کارشناس تحلیل", Note = "دورهٔ جاری — در حال تکمیل" },
        };
        db.HrmAnlSnapshots.AddRange(snapshots);
        await db.SaveChangesAsync(ct);

        // مقدار هر شاخص در هر دوره (روند و وضعیت با موتور محاسبه می‌شود)
        var series = new (string Code, decimal[] Values)[]
        {
            ("EMP-HEADCOUNT", new decimal[] { 24, 26, 27, 27 }),
            ("EMP-ORG", new decimal[] { 8, 9, 9, 9 }),
            ("REC-HIRES", new decimal[] { 1, 2, 2, 2 }),
            ("REC-PIPELINE", new decimal[] { 9, 11, 12, 12 }),
            ("SUC-COVERAGE", new decimal[] { 60, 70, 80, 80 }),
            ("SUC-READY", new decimal[] { 2, 2, 3, 3 }),
            ("DEV-PROGRESS", new decimal[] { 28, 34, 42, 45 }),
            ("TAL-TIERA", new decimal[] { 6, 7, 8, 8 }),
            ("TRN-ENROLL", new decimal[] { 12, 16, 20, 22 }),
            ("PRF-EVAL", new decimal[] { 4, 6, 8, 9 }),
            ("WEL-REQ", new decimal[] { 7, 6, 5, 4 }),
            ("TURNOVER", new decimal[] { 11, 10, 9, 9 }),
        };
        var values = new List<HrmAnlSnapshotValue>();
        foreach (var (code, arr) in series)
        {
            var metric = m[code];
            for (var i = 0; i < snapshots.Count && i < arr.Length; i++)
            {
                var snap = snapshots[i];
                var target = targetOf.TryGetValue(metric.Id, out var t) ? t.TargetValue : 0m;
                decimal? previous = i > 0 ? arr[i - 1] : null;
                values.Add(new HrmAnlSnapshotValue
                {
                    SnapshotId = snap.Id, MetricId = metric.Id, Value = arr[i], TargetValue = target,
                    Percent = HrAnalyticsEngine.AchievementPercent(arr[i], target),
                    Status = HrAnalyticsEngine.ValueStatus(arr[i], target, metric.Direction),
                    Trend = HrAnalyticsEngine.Trend(arr[i], previous),
                    Note = null
                });
            }
        }
        db.HrmAnlSnapshotValues.AddRange(values);
        await db.SaveChangesAsync(ct);

        // ------------------------------------------------------------ قواعد هشدار
        var rules = new List<HrmAnlAlertRule>
        {
            new() { Code = "AR-001", Title = "افت پوشش جانشینی", MetricId = m["SUC-COVERAGE"].Id,
                    Operator = "کوچک‌تر از", Threshold = 70, Severity = "بالا", IsActive = true,
                    Message = "پوشش جانشینی پست‌های کلیدی از ۷۰٪ کمتر شده است." },
            new() { Code = "AR-002", Title = "افزایش نرخ خروج", MetricId = m["TURNOVER"].Id,
                    Operator = "بزرگ‌تر از", Threshold = 10, Severity = "متوسط", IsActive = true,
                    Message = "نرخ خروج سالانه از ۱۰٪ گذشته است." },
            new() { Code = "AR-003", Title = "انباشت هشدار باز", MetricId = m["ANL-ALERT"].Id,
                    Operator = "بزرگ‌تر از", Threshold = 2, Severity = "کم", IsActive = true,
                    Message = "تعداد هشدارهای باز بیش از حد انتظار است." },
            new() { Code = "AR-004", Title = "پیشرفت نامناسب توسعه", MetricId = m["DEV-PROGRESS"].Id,
                    Operator = "خارج از بازه", Threshold = 40, Threshold2 = 90, Severity = "متوسط",
                    IsActive = true, Message = "پیشرفت برنامه‌های توسعه خارج از بازهٔ ۴۰ تا ۹۰ درصد است." },
        };
        db.HrmAnlAlertRules.AddRange(rules);
        await db.SaveChangesAsync(ct);
        var r = rules.ToDictionary(x => x.Code);

        // ------------------------------------------------------------ هشدارهای نمونه
        db.HrmAnlAlerts.AddRange(new List<HrmAnlAlert>
        {
            new() { RuleId = r["AR-002"].Id, MetricId = m["TURNOVER"].Id, Period = "1405/07", Value = 10,
                    Threshold = 10, Severity = "متوسط",
                    Message = "نرخ خروج سالانه به ۱۰٪ رسید و آستانهٔ هشدار فعال شد.",
                    DetectedDate = "1405/08/01", Status = "بررسی‌شده", OwnerName = "مدیر منابع انسانی" },
            new() { RuleId = r["AR-001"].Id, MetricId = m["SUC-COVERAGE"].Id, Period = "1405/07", Value = 70,
                    Threshold = 70, Severity = "بالا",
                    Message = "پوشش جانشینی مدیر فنی تکمیل نشده است.",
                    DetectedDate = "1405/08/01", Status = "بسته", OwnerName = "مدیر توسعه استعداد" },
            new() { RuleId = r["AR-004"].Id, MetricId = m["DEV-PROGRESS"].Id, Period = "1405/08", Value = 42,
                    Threshold = 40, Severity = "متوسط",
                    Message = "پیشرفت برنامه‌های توسعه هنوز به بازهٔ هدف (۶۰٪) نرسیده است.",
                    DetectedDate = "1405/09/01", Status = "باز", OwnerName = "مدیر آموزش" },
        });
        await db.SaveChangesAsync(ct);

        // ------------------------------------------------------------ پیش‌بینی نیرو
        var forecasts = new List<HrmAnlForecast>();
        void AddForecast(string code, string unit, string horizon, string scenario, int now, int exits, int hires)
        {
            var gap = HrAnalyticsEngine.ForecastGap(now, exits, hires);
            forecasts.Add(new HrmAnlForecast
            {
                Code = code, UnitName = unit, Period = "1405/09", Horizon = horizon, Scenario = scenario,
                CurrentHeadCount = now, ExpectedExits = exits, ExpectedHires = hires,
                Gap = gap, Status = HrAnalyticsEngine.ForecastStatus(gap, now),
                OwnerName = "مدیر منابع انسانی", Note = scenario == "رشد" ? "سناریوی رشد فروش" : null
            });
        }
        AddForecast("FC-1405-001", "مدیریت مالی", "۱ سال", "پایه", 9, 1, 2);
        AddForecast("FC-1405-002", "مدیریت فنی", "۱ سال", "رشد", 14, 2, 3);
        AddForecast("FC-1405-003", "فروش و بازاریابی", "۶ ماه", "پایه", 7, 1, 1);
        AddForecast("FC-1405-004", "منابع انسانی", "۳ سال", "انقباض", 5, 1, 2);
        AddForecast("FC-1405-005", "پشتیبانی اداری", "۳ سال", "رشد", 6, 2, 1);
        db.HrmAnlForecasts.AddRange(forecasts);
        await db.SaveChangesAsync(ct);

        // ------------------------------------------------------------ بینش‌های تحلیلی
        db.HrmAnlInsights.AddRange(new List<HrmAnlInsight>
        {
            new() { Code = "INS-1405-001", Title = "پوشش جانشینی به ۸۰٪ رسید", Period = "1405/09", Category = "توسعه",
                    Body = "سه پست از چهار پست کلیدی فعال، دست‌کم یک جانشین فعال دارند؛ پست سرپرست فروش همچنان بی‌جانشین است و ریسک خالی‌ماندن آن «بالا» ارزیابی می‌شود.",
                    Action = "ثبت دو جانشین برای سرپرست فروش در جلسهٔ کالیبراسیون بعدی",
                    OwnerName = "مدیر توسعه استعداد", Status = "منتشرشده" },
            new() { Code = "INS-1405-002", Title = "نرخ خروج تعدیل شد", Period = "1405/09", Category = "نیرو",
                    Body = "نرخ خروج سالانه از ۱۱٪ به ۹٪ کاهش یافته است؛ بیشترین کاهش در واحد مالی و کمترین در واحد فنی بوده است.",
                    Action = "تثبیت برنامهٔ نگهداشت نیرو در واحد فنی",
                    OwnerName = "مدیر منابع انسانی", Status = "منتشرشده" },
            new() { Code = "INS-1405-003", Title = "پیشرفت برنامه‌های توسعه عقب است", Period = "1405/09", Category = "توسعه",
                    Body = "میانگین پیشرفت برنامه‌های توسعه ۴۵٪ در برابر هدف ۶۰٪ است؛ دو برنامه در مرحلهٔ پیش‌نویس مانده‌اند.",
                    Action = "تعیین مهلت اجرایی برای اقدام‌های باقی‌مانده",
                    OwnerName = "مدیر آموزش", Status = "پیش‌نویس" },
            new() { Code = "INS-1405-004", Title = "بار درخواست‌های رفاهی کاهش یافت", Period = "1405/08", Category = "رفاه",
                    Body = "شمار درخواست‌های رفاهی از ۷ به ۴ کاهش یافته که نشان‌دهندهٔ پاسخ‌گویی بهتر سامانه است.",
                    Action = "پایش ماهانهٔ زمان پاسخ درخواست‌ها",
                    OwnerName = "کارشناس رفاه", Status = "آرشیو" },
        });
        await db.SaveChangesAsync(ct);
    }

    private static HrmAnlMetric New(string code, string title, string cat, string source, string unit,
                                    string direction, string formula) => new()
    {
        Code = code, Title = title, Category = cat, Source = source, Unit = unit,
        Direction = direction, Formula = formula, IsActive = true
    };

    private static HrmAnlWidget W(HrmAnlDashboard dash, HrmAnlMetric metric, string title, string kind,
                                  string size, int order, string color, decimal? warnBelow) => new()
    {
        DashboardId = dash.Id, MetricId = metric.Id, Title = title, Kind = kind, Size = size,
        OrderNo = order, Color = color, WarnBelow = warnBelow
    };

    private static HrmAnlTarget T(HrmAnlMetric metric, string period, decimal target, int tolerance,
                                  string owner) => new()
    {
        MetricId = metric.Id, Period = period, TargetValue = target, TolerancePercent = tolerance,
        OwnerName = owner, Status = "فعال"
    };
}
