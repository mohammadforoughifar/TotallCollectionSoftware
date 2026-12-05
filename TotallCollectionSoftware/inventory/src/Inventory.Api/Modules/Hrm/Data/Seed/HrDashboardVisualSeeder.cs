using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// فاز ۱۶ — بذر دادهٔ نمونهٔ استودیوی داشبورد بصری (Hrm_DBV_*).
/// idempotent: اگر تمی وجود داشته باشد، هیچ کاری انجام نمی‌شود.
/// سری‌های «شاخص» به شاخص‌های فاز ۱۵ وصل می‌شوند تا بوم، دادهٔ واقعی داشته باشد.
/// </summary>
public static class HrDashboardVisualSeeder
{
    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (await db.HrmDbvThemes.AnyAsync(ct)) return;

        // ------------------------------------------------------------ تم‌ها
        var themes = new List<HrmDbvTheme>
        {
            new() { Code = "DBV-LIGHT", Title = "تم روشن سازمانی", Mode = "روشن", PrimaryColor = "#0f766e",
                    AccentColor = "#f59e0b", FontFamily = "Vazirmatn", IsDefault = true,
                    Note = "تم پیش‌فرض همهٔ تخته‌ها" },
            new() { Code = "DBV-DARK", Title = "تم تیره مدیریتی", Mode = "تیره", PrimaryColor = "#111827",
                    AccentColor = "#22d3ee", FontFamily = "Vazirmatn", Note = "مناسب نمایشگر جلسه" },
            new() { Code = "DBV-CORP", Title = "تم هویتی فروغ آریا", Mode = "روشن", PrimaryColor = "#7c3aed",
                    AccentColor = "#10b981", FontFamily = "Vazirmatn", Note = "هم‌رنگ نشان سازمان" },
        };
        db.HrmDbvThemes.AddRange(themes);
        await db.SaveChangesAsync(ct);
        var t = themes.ToDictionary(x => x.Code);

        // ------------------------------------------------------------ تخته‌ها
        var boards = new List<HrmDbvBoard>
        {
            new() { Code = "DBV-EXEC", Title = "ویجنتبورد مدیریت ارشد", Audience = "مدیریت ارشد",
                    ThemeId = t["DBV-CORP"].Id, Period = "1405/09", Columns = 12, Status = "فعال",
                    OwnerName = "مدیر منابع انسانی", Note = "پوشش جانشینی، نرخ خروج، پرسنل", CreatedAt = DateTime.Now },
            new() { Code = "DBV-HR", Title = "ویجنتبورد عملیات منابع انسانی", Audience = "منابع انسانی",
                    ThemeId = t["DBV-LIGHT"].Id, Period = "1405/09", Columns = 12, Status = "فعال",
                    OwnerName = "کارشناس تحلیل", Note = "توسعه، آموزش و ارزیابی عملکرد", CreatedAt = DateTime.Now },
            new() { Code = "DBV-TALENT", Title = "ویجنتبورد استعداد", Audience = "مدیران",
                    ThemeId = t["DBV-DARK"].Id, Period = "1405/08", Columns = 12, Status = "غیرفعال",
                    OwnerName = "مدیر توسعه استعداد", Note = "در حال طراحی", CreatedAt = DateTime.Now },
        };
        db.HrmDbvBoards.AddRange(boards);
        await db.SaveChangesAsync(ct);
        var b = boards.ToDictionary(x => x.Code);

        // ------------------------------------------------------------ کارت‌ها (چیدمان بدون هم‌پوشانی)
        var cards = new List<HrmDbvCard>
        {
            new() { BoardId = b["DBV-EXEC"].Id, Title = "روند پوشش جانشینی", Kind = "نمودار",
                    X = 0, Y = 0, W = 6, H = 3, OrderNo = 1, Note = "خطی، سه دورهٔ اخیر" },
            new() { BoardId = b["DBV-EXEC"].Id, Title = "نرخ خروج سالانه", Kind = "نمودار",
                    X = 6, Y = 0, W = 6, H = 3, OrderNo = 2, Note = "میله‌ای با آستانهٔ هدف" },
            new() { BoardId = b["DBV-EXEC"].Id, Title = "پرسنل فعال", Kind = "کارت شاخص",
                    X = 0, Y = 3, W = 12, H = 2, OrderNo = 3, Note = "کارت عددی با خط جرقه‌ای" },

            new() { BoardId = b["DBV-HR"].Id, Title = "پیشرفت برنامهٔ توسعه", Kind = "نمودار",
                    X = 0, Y = 0, W = 4, H = 3, OrderNo = 1 },
            new() { BoardId = b["DBV-HR"].Id, Title = "ثبت‌نام‌های آموزشی", Kind = "نمودار",
                    X = 4, Y = 0, W = 4, H = 3, OrderNo = 2 },
            new() { BoardId = b["DBV-HR"].Id, Title = "جدول شاخص‌های عملیات", Kind = "جدول",
                    X = 8, Y = 0, W = 4, H = 3, OrderNo = 3, Note = "رندر جدولی از سری‌ها" },

            new() { BoardId = b["DBV-TALENT"].Id, Title = "جانشین آمادهٔ انتصاب", Kind = "نمودار",
                    X = 0, Y = 0, W = 8, H = 3, OrderNo = 1 },
            new() { BoardId = b["DBV-TALENT"].Id, Title = "یادداشت راهبردی استعداد", Kind = "متن",
                    X = 8, Y = 0, W = 4, H = 3, OrderNo = 2 },
        };
        db.HrmDbvCards.AddRange(cards);
        await db.SaveChangesAsync(ct);
        var c1 = cards[0]; var c2 = cards[1]; var c3 = cards[2];
        var c4 = cards[3]; var c5 = cards[4]; var c7 = cards[6];

        var metrics = await db.HrmAnlMetrics.AsNoTracking().ToListAsync(ct);
        int Mid(string code) => metrics.FirstOrDefault(m => m.Code == code)?.Id ?? 0;

        // ------------------------------------------------------------ نمودارها
        var charts = new List<HrmDbvChart>
        {
            new() { CardId = c1.Id, Kind = "خطی", Title = "پوشش جانشینی در برابر هدف", ShowLegend = true,
                    ShowValues = false, MaxPoints = 6 },
            new() { CardId = c2.Id, Kind = "میله‌ای", Title = "نرخ خروج در برابر آستانه", ShowLegend = true,
                    ShowValues = true, MaxPoints = 6 },
            new() { CardId = c4.Id, Kind = "خطی", Title = "پیشرفت برنامه‌های توسعه", ShowLegend = true,
                    ShowValues = false, MaxPoints = 6 },
            new() { CardId = c5.Id, Kind = "میله‌ای", Title = "ثبت‌نام آموزشی دوره‌ها", ShowLegend = false,
                    ShowValues = true, MaxPoints = 6 },
            new() { CardId = c7.Id, Kind = "گیج", Title = "آمادگی جانشین‌ها", ShowLegend = false,
                    ShowValues = true, MaxPoints = 6 },
        };
        db.HrmDbvCharts.AddRange(charts);
        await db.SaveChangesAsync(ct);
        var ch1 = charts[0]; var ch2 = charts[1]; var ch3 = charts[2]; var ch4 = charts[3]; var ch5 = charts[4];

        // ------------------------------------------------------------ سری‌ها (۷ متصل به شاخص + ۳ دستی)
        var series = new List<HrmDbvSeries>
        {
            new() { ChartId = ch1.Id, Label = "پوشش جانشینی", SourceKind = "شاخص", MetricId = Mid("SUC-COVERAGE"),
                    Color = "#0f766e", LineWidth = 3, Aggregate = "آخرین", OrderNo = 1 },
            new() { ChartId = ch1.Id, Label = "هدف پوشش", SourceKind = "دستی", Color = "#f59e0b",
                    LineWidth = 2, Aggregate = "آخرین", OrderNo = 2, Note = "خط هدف ثابت" },
            new() { ChartId = ch2.Id, Label = "نرخ خروج", SourceKind = "شاخص", MetricId = Mid("TURNOVER"),
                    Color = "#b91c1c", LineWidth = 3, Aggregate = "آخرین", OrderNo = 1 },
            new() { ChartId = ch2.Id, Label = "آستانهٔ مجاز", SourceKind = "دستی", Color = "#64748b",
                    LineWidth = 1, Aggregate = "آخرین", OrderNo = 2 },
            new() { ChartId = ch3.Id, Label = "پیشرفت توسعه", SourceKind = "شاخص", MetricId = Mid("DEV-PROGRESS"),
                    Color = "#1d4ed8", LineWidth = 3, Aggregate = "میانگین", OrderNo = 1 },
            new() { ChartId = ch4.Id, Label = "ثبت‌نام آموزشی", SourceKind = "شاخص", MetricId = Mid("TRN-ENROLL"),
                    Color = "#7c3aed", LineWidth = 2, Aggregate = "جمع", OrderNo = 1 },
            new() { ChartId = ch5.Id, Label = "جانشین آماده", SourceKind = "شاخص", MetricId = Mid("SUC-READY"),
                    Color = "#059669", LineWidth = 3, Aggregate = "آخرین", OrderNo = 1 },
            new() { ChartId = ch5.Id, Label = "هدف جانشین آماده", SourceKind = "دستی", Color = "#f97316",
                    LineWidth = 2, Aggregate = "آخرین", OrderNo = 2 },
        };
        db.HrmDbvSeries.AddRange(series);
        await db.SaveChangesAsync(ct);

        // دو سری متصل به شاخص دیگر تا شمارش «۷ متصل» کامل شود
        var extra = new List<HrmDbvSeries>
        {
            new() { ChartId = ch1.Id, Label = "اعضای رتبهٔ A", SourceKind = "شاخص", MetricId = Mid("TAL-TIERA"),
                    Color = "#0ea5e9", LineWidth = 2, Aggregate = "آخرین", OrderNo = 3 },
            new() { ChartId = ch3.Id, Label = "ارزیابی عملکرد", SourceKind = "شاخص", MetricId = Mid("PRF-EVAL"),
                    Color = "#a16207", LineWidth = 2, Aggregate = "آخرین", OrderNo = 2 },
        };
        db.HrmDbvSeries.AddRange(extra);
        await db.SaveChangesAsync(ct);
        var manual = series.Where(s => s.SourceKind == "دستی").ToList();

        // ------------------------------------------------------------ نقطه‌های دادهٔ دستی
        var periods = new[] { "1405/06", "1405/07", "1405/08", "1405/09" };
        var targets = new Dictionary<string, decimal[]>
        {
            ["هدف پوشش"] = new decimal[] { 85, 87, 88, 90 },
            ["آستانهٔ مجاز"] = new decimal[] { 10, 10, 9, 8 },
            ["هدف جانشین آماده"] = new decimal[] { 3, 3, 4, 4 },
        };
        var points = new List<HrmDbvPoint>();
        foreach (var s in manual)
        {
            var vals = targets[s.Label];
            for (var i = 0; i < periods.Length; i++)
                points.Add(new HrmDbvPoint { SeriesId = s.Id, Period = periods[i], Value = vals[i] });
        }
        db.HrmDbvPoints.AddRange(points);
        await db.SaveChangesAsync(ct);

        // ------------------------------------------------------------ فیلترها
        db.HrmDbvFilters.AddRange(
            new HrmDbvFilter { BoardId = b["DBV-EXEC"].Id, Field = "دوره", Operator = "برابر", Value = "1405/09", IsActive = true },
            new HrmDbvFilter { BoardId = b["DBV-EXEC"].Id, Field = "دسته", Operator = "شامل", Value = "توسعه", IsActive = true },
            new HrmDbvFilter { BoardId = b["DBV-HR"].Id, Field = "واحد", Operator = "برابر", Value = "منابع انسانی", IsActive = true },
            new HrmDbvFilter { BoardId = b["DBV-TALENT"].Id, Field = "شاخص", Operator = "برابر", Value = "SUC-COVERAGE", IsActive = false },
            new HrmDbvFilter { BoardId = b["DBV-HR"].Id, Field = "دوره", Operator = "بازه", Value = "1405/06-1405/09", IsActive = true });

        // ------------------------------------------------------------ یادداشت‌ها
        db.HrmDbvAnnotations.AddRange(
            new HrmDbvAnnotation { CardId = c1.Id, Body = "پوشش جانشینی از ۷۵٪ به ۸۰٪ رسید ولی هنوز ۱۰ واحد از هدف عقب است.",
                                   AuthorName = "مدیر توسعه استعداد", Severity = "هشدار", CreatedAt = DateTime.Now.AddDays(-3) },
            new HrmDbvAnnotation { CardId = c1.Id, Body = "پست سرپرست فروش بی‌جانشین است؛ در جلسهٔ کالیبراسیون مطرح شد.",
                                   AuthorName = "کارشناس تحلیل", Severity = "بحرانی", CreatedAt = DateTime.Now.AddDays(-2) },
            new HrmDbvAnnotation { CardId = c4.Id, Body = "پیشرفت برنامه‌های IDP کند است؛ بازبینی میان‌دوره لازم است.",
                                   AuthorName = "مدیر آموزش", Severity = "هشدار", CreatedAt = DateTime.Now.AddDays(-5) },
            new HrmDbvAnnotation { CardId = c7.Id, Body = "سه جانشین آمادهٔ انتصاب داریم؛ هدف چهار نفر است.",
                                   AuthorName = "مدیر منابع انسانی", Severity = "اطلاع", CreatedAt = DateTime.Now.AddDays(-1) });

        // ------------------------------------------------------------ نسخه‌های انتشار
        db.HrmDbvPublishes.AddRange(
            new HrmDbvPublish { BoardId = b["DBV-EXEC"].Id, Version = 1, Audience = "مدیریت ارشد",
                                Status = "منتشرشده", PublishedDate = "1405/09/01",
                                PublishedBy = "مدیر منابع انسانی", Note = "نسخهٔ جلسهٔ هیئت‌مدیره" },
            new HrmDbvPublish { BoardId = b["DBV-EXEC"].Id, Version = 2, Audience = "مدیریت ارشد",
                                Status = "پیش‌نویس", PublishedDate = "1405/09/05",
                                PublishedBy = "کارشناس تحلیل", Note = "افزودن کارت پرسنل فعال" },
            new HrmDbvPublish { BoardId = b["DBV-HR"].Id, Version = 1, Audience = "منابع انسانی",
                                Status = "آرشیو", PublishedDate = "1405/08/01",
                                PublishedBy = "کارشناس تحلیل", Note = "نسخهٔ ماه گذشته" });

        // ------------------------------------------------------------ لاگ رندر
        db.HrmDbvRenderLogs.AddRange(
            new HrmDbvRenderLog { BoardId = b["DBV-EXEC"].Id, RenderedAt = "1405/09/05 09:10",
                                  Cards = 3, Series = 5, Points = 20, DurationMs = 42, RenderedBy = "کاربر جاری",
                                  Note = "رندر خودکار در بازکردن تخته" },
            new HrmDbvRenderLog { BoardId = b["DBV-HR"].Id, RenderedAt = "1405/09/05 09:12",
                                  Cards = 3, Series = 4, Points = 12, DurationMs = 31, RenderedBy = "کاربر جاری",
                                  Note = "رندر دستی" });

        await db.SaveChangesAsync(ct);
    }
}
