namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// فاز ۱۴ — موتور توسعه و جانشین‌پروری: باندهای آمادگی، ماتریس ۹ جعبه،
/// رتبهٔ خودکار جانشین‌ها، درصد پیشرفت برنامهٔ توسعه و تاریخ شمسی.
/// همهٔ قواعد در یک‌جا نگه داشته شده‌اند تا کنترلر و سیدر یکسان رفتار کنند.
/// </summary>
public static class HrSuccessionEngine
{
    /// <summary>باندهای آمادگی جانشین به همراه درصد آمادگی.</summary>
    public static readonly (string Name, int Percent)[] ReadinessBands =
    {
        ("آمادهٔ انتصاب", 100), ("۶ تا ۱۲ ماه", 75), ("۱ تا ۲ سال", 50), ("بیش از ۲ سال", 25)
    };

    public static readonly string[] Readiness = ReadinessBands.Select(b => b.Name).ToArray();
    public static readonly string[] TrackFamilies = { "فنی", "مالی", "فروش", "اداری", "عمومی" };
    public static readonly string[] TrackStatuses = { "فعال", "غیرفعال" };
    public static readonly string[] Educations = { "دیپلم", "کاردانی", "کارشناسی", "کارشناسی ارشد", "دکتری" };
    public static readonly string[] PoolScopes = { "سازمانی", "واحد", "گروه" };
    public static readonly string[] PoolStatuses = { "فعال", "بسته" };
    public static readonly string[] MemberStatuses = { "فعال", "خارج‌شده" };
    public static readonly string[] Criticalities = { "بحرانی", "مهم", "عادی" };
    public static readonly string[] RiskLevels = { "بالا", "متوسط", "کم" };
    public static readonly string[] PositionStatuses = { "فعال", "غیرفعال" };
    public static readonly string[] SuccessorStatuses = { "فعال", "خارج‌شده" };
    public static readonly string[] PlanStatuses = { "پیش‌نویس", "در جریان", "تکمیل‌شده", "متوقف" };
    public static readonly string[] ItemKinds = { "آموزش", "چرخش شغلی", "منتورینگ", "پروژهٔ ویژه", "مربیگری", "خودآموزی" };
    public static readonly string[] ItemStatuses = { "شروع نشده", "در جریان", "انجام‌شده", "لغوشده" };
    public static readonly string[] ReviewKinds = { "کالیبراسیون استخر", "بازبینی جانشینی", "بازبینی سالانه" };
    public static readonly string[] ReviewStatuses = { "برنامه‌ریزی‌شده", "برگزارشده", "لغوشده" };

    /// <summary>درصد آمادگی متناظر با باند؛ صفر برای باند نامعتبر.</summary>
    public static int ReadinessPercent(string? band)
    {
        if (string.IsNullOrWhiteSpace(band)) return 0;
        var t = band.Trim();
        foreach (var (name, percent) in ReadinessBands)
            if (name == t) return percent;
        return 0;
    }

    /// <summary>نام خانهٔ ماتریس ۹ جعبه از ترکیب عملکرد و پتانسیل (۱ تا ۵).</summary>
    public static string NineBox(int performance, int potential)
    {
        static int Band(int v) => v <= 2 ? 1 : v == 3 ? 2 : 3;
        var p = Band(Math.Clamp(performance, 1, 5));
        var t = Band(Math.Clamp(potential, 1, 5));
        return (p, t) switch
        {
            (3, 3) => "ستارهٔ سازمان",
            (3, 2) => "ستارهٔ نوظهور",
            (2, 3) => "آینده‌دار",
            (3, 1) => "خبرهٔ فنی",
            (2, 2) => "کارشناس",
            (1, 3) => "کارشناس کلیدی",
            (2, 1) => "کارشناس متخصص",
            (1, 2) => "مبتدی",
            _ => "نیازمند بهبود"
        };
    }

    /// <summary>رتبهٔ استعداد: A ستاره/نوظهور، B خبره و آینده‌دار، C بقیه.</summary>
    public static string Tier(int performance, int potential)
    {
        var box = NineBox(performance, potential);
        return box switch
        {
            "ستارهٔ سازمان" or "ستارهٔ نوظهور" => "A",
            "خبرهٔ فنی" or "آینده‌دار" or "کارشناس کلیدی" or "کارشناس" => "B",
            _ => "C"
        };
    }

    /// <summary>درصد نمرهٔ ارزیابی (۰ تا ۱۰۰).</summary>
    public static int ScorePercent(decimal score, decimal max)
        => max <= 0 ? 0 : (int)Math.Round(Math.Clamp(score / max, 0m, 1m) * 100m, MidpointRounding.AwayFromZero);

    /// <summary>نتیجهٔ ارزیابی بر پایهٔ حد قبولی.</summary>
    public static string AssessmentResult(decimal score, decimal passScore, decimal max)
    {
        var percent = ScorePercent(score, max);
        var passPercent = ScorePercent(passScore, max);
        if (score >= passScore) return "قبول";
        return percent >= Math.Max(10, passPercent / 2) ? "نیاز به توسعه" : "رد";
    }

    /// <summary>درصد پیشرفت برنامهٔ توسعه از میانگین اقدام‌های غیرلغوشده.</summary>
    public static int PlanProgress(IEnumerable<(string Status, int Percent)> items)
    {
        var live = items.Where(i => i.Status != "لغوشده").ToList();
        if (live.Count == 0) return 0;
        return (int)Math.Round(live.Average(i => i.Status == "انجام‌شده" ? 100 : Math.Clamp(i.Percent, 0, 100)),
            MidpointRounding.AwayFromZero);
    }

    /// <summary>وضعیت خودکار برنامهٔ توسعه بر اساس اقدام‌ها.</summary>
    public static string? AutoPlanStatus(string current, int progress, int totalItems, int doneItems)
    {
        if (totalItems == 0) return null;
        if (doneItems == totalItems) return "تکمیل‌شده";
        if (current is "تکمیل‌شده" or "متوقف") return null;
        return progress > 0 || doneItems > 0 ? "در جریان" : null;
    }

    /// <summary>سطح ریسک پست از ترکیب بحرانی‌بودن و ریسک خالی‌ماندن.</summary>
    public static string RiskBadge(string criticality, string vacancyRisk)
        => (criticality, vacancyRisk) switch
        {
            ("بحرانی", "بالا") => "پرخطر",
            ("بحرانی", _) or (_, "بالا") => "مراقبت",
            _ => "عادی"
        };

    // ------------------------------------------------------------------ تاریخ شمسی
    public static readonly int[] JalaliMonthDays = { 31, 31, 31, 31, 31, 31, 30, 30, 30, 30, 30, 29 };

    /// <summary>تاریخ معتبر شمسی با صفر پیشرو (۱۴۰۵/۰۹/۰۱).</summary>
    public static bool IsJalali(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var parts = value.Trim().Split('/');
        if (parts.Length != 3) return false;
        if (parts[0].Length != 4 || parts[1].Length != 2 || parts[2].Length != 2) return false;
        if (!int.TryParse(parts[0], out var y) || !int.TryParse(parts[1], out var m) || !int.TryParse(parts[2], out var d))
            return false;
        if (y is < 1300 or > 1500) return false;
        if (m is < 1 or > 12) return false;
        return d >= 1 && d <= JalaliMonthDays[m - 1];
    }

    /// <summary>تبدیل تاریخ شمسی معتبر به کلید قابل مقایسه (۱۴۰۵۰۹۰۱).</summary>
    public static int ToKey(string? value)
        => IsJalali(value) && int.TryParse(value!.Replace("/", ""), out var k) ? k : 0;

    public static string Today() => HrmPersianCalendar.Today();
}
