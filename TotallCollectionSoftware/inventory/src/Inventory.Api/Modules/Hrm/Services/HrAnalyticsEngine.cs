namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// فاز ۱۵ — موتور تحلیل منابع انسانی: درصد تحقق هدف، وضعیت و روند شاخص،
/// ارزیابی قواعد هشدار، شکاف پیش‌بینی نیرو و تاریخ شمسی.
/// </summary>
public static class HrAnalyticsEngine
{
    public static readonly string[] Audiences = { "مدیریت ارشد", "مدیران", "منابع انسانی", "همه" };
    public static readonly string[] DashboardPeriods = { "روزانه", "هفتگی", "ماهانه", "فصلی" };
    public static readonly string[] DashboardStatuses = { "فعال", "غیرفعال" };
    public static readonly string[] WidgetKinds = { "کارت شاخص", "نمودار میله‌ای", "نمودار خطی", "قیف", "ماتریس" };
    public static readonly string[] WidgetSizes = { "S", "M", "L" };
    public static readonly string[] Categories = { "نیرو", "جذب", "عملکرد", "توسعه", "رفاه", "ایمنی" };
    public static readonly string[] Units = { "نفر", "ریال", "درصد", "روز", "امتیاز" };
    public static readonly string[] Directions = { "بالاتر بهتر", "پایین‌تر بهتر" };
    public static readonly string[] SnapshotStatuses = { "پیش‌نویس", "نهایی" };
    public static readonly string[] SnapshotScopes = { "سازمان", "واحد", "گروه" };
    public static readonly string[] ValueStatuses = { "بهتر", "بدتر", "بی‌تغییر" };
    public static readonly string[] Trends = { "صعودی", "نزولی", "ثابت" };
    public static readonly string[] TargetStatuses = { "فعال", "بایگانی" };
    public static readonly string[] RuleOperators = { "بزرگ‌تر از", "کوچک‌تر از", "خارج از بازه", "داخل بازه" };
    public static readonly string[] Severities = { "بالا", "متوسط", "کم" };
    public static readonly string[] AlertStatuses = { "باز", "بررسی‌شده", "بسته" };
    public static readonly string[] Horizons = { "۶ ماه", "۱ سال", "۳ سال" };
    public static readonly string[] Scenarios = { "پایه", "رشد", "انقباض" };
    public static readonly string[] ForecastStatuses = { "کمبود", "مازاد", "متوازن" };
    public static readonly string[] InsightStatuses = { "پیش‌نویس", "منتشرشده", "آرشیو" };

    /// <summary>درصد تحقق هدف (۰ تا ۲۰۰)؛ برای اهداف صفر، صفر برمی‌گردد.</summary>
    public static int AchievementPercent(decimal value, decimal target)
        => target <= 0 ? 0 : (int)Math.Round(Math.Clamp(value / target, 0m, 2m) * 100m, MidpointRounding.AwayFromZero);

    /// <summary>وضعیت شاخص نسبت به هدف با در نظر گرفتن جهت مطلوب.</summary>
    public static string ValueStatus(decimal value, decimal target, string direction)
    {
        if (target <= 0) return "بی‌تغییر";
        var diff = value - target;
        if (Math.Abs(diff) <= Math.Abs(target) * 0.01m) return "بی‌تغییر";
        var better = direction == "پایین‌تر بهتر" ? diff < 0 : diff > 0;
        return better ? "بهتر" : "بدتر";
    }

    /// <summary>روند نسبت به دورهٔ قبل.</summary>
    public static string Trend(decimal value, decimal? previous)
    {
        if (previous == null) return "ثابت";
        if (value > previous) return "صعودی";
        if (value < previous) return "نزولی";
        return "ثابت";
    }

    /// <summary>آیا قاعدهٔ هشدار با مقدار فعلی شاخص فعال می‌شود؟</summary>
    public static bool RuleTriggered(string op, decimal value, decimal threshold, decimal? threshold2)
        => op switch
        {
            "بزرگ‌تر از" => value > threshold,
            "کوچک‌تر از" => value < threshold,
            "خارج از بازه" => threshold2 is null || value < Math.Min(threshold, threshold2.Value) || value > Math.Max(threshold, threshold2.Value),
            "داخل بازه" => threshold2 is not null && value >= Math.Min(threshold, threshold2.Value) && value <= Math.Max(threshold, threshold2.Value),
            _ => false
        };

    /// <summary>شکاف نیرو = نیاز پیش‌بینی‌شده + خروج − استخدام.</summary>
    public static int ForecastGap(int current, int expectedExits, int expectedHires)
        => Math.Max(0, current) + Math.Max(0, expectedExits) - Math.Max(0, expectedHires);

    public static string ForecastStatus(int gap, int current)
    {
        if (gap == 0) return "متوازن";
        return gap > 0 ? "کمبود" : "مازاد";
    }

    // ------------------------------------------------------------------ دوره و تاریخ
    /// <summary>دورهٔ معتبر به شکل ۱۴۰۵/۰۹ یا ۱۴۰۵/۰۹/۰۱ برای تاریخ.</summary>
    public static bool IsPeriod(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var parts = value.Trim().Split('/');
        if (parts.Length != 2) return false;
        if (parts[0].Length != 4 || parts[1].Length != 2) return false;
        if (!int.TryParse(parts[0], out var y) || !int.TryParse(parts[1], out var m)) return false;
        return y is >= 1300 and <= 1500 && m is >= 1 and <= 12;
    }

    public static readonly int[] JalaliMonthDays = { 31, 31, 31, 31, 31, 31, 30, 30, 30, 30, 30, 29 };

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

    public static int ToKey(string? value)
        => IsJalali(value) && int.TryParse(value!.Replace("/", ""), out var k) ? k : 0;

    public static string Today() => HrmPersianCalendar.Today();
}
