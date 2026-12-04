namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور فاز ۱۶ — استودیوی داشبورد بصری (Hrm_DBV_*).
/// همهٔ محاسبات خالص (بدون دیتابیس): چیدمان شبکه، هم‌پوشانی کارت‌ها،
/// اعتبار رنگ، روشنایی/رنگ خوانا، خط جرقه‌ای، تجمیع سری و سطح گیج.
/// </summary>
public static class HrDashboardVisualEngine
{
    // ---------------------------------------------------------------- فهرست‌های مجاز
    public static readonly string[] ThemeModes = { "روشن", "تیره" };
    public static readonly string[] Audiences = { "مدیریت ارشد", "مدیران", "منابع انسانی", "همه" };
    public static readonly string[] BoardStatuses = { "فعال", "غیرفعال" };
    public static readonly string[] CardKinds = { "کارت شاخص", "نمودار", "جدول", "متن", "بینش" };
    public static readonly string[] ChartKinds = { "خطی", "میله‌ای", "دایره‌ای", "قیف", "گیج", "آبشاری" };
    public static readonly string[] SourceKinds = { "شاخص", "دستی" };
    public static readonly string[] Aggregates = { "آخرین", "میانگین", "جمع" };
    public static readonly string[] FilterFields = { "دوره", "واحد", "دسته", "شاخص" };
    public static readonly string[] FilterOperators = { "برابر", "شامل", "بازه" };
    public static readonly string[] AnnotationSeverities = { "اطلاع", "هشدار", "بحرانی" };
    public static readonly string[] PublishStatuses = { "پیش‌نویس", "منتشرشده", "آرشیو" };
    public static readonly string[] Gauges = { "کم", "متوسط", "خوب", "عالی" };

    public const int GridColumns = 12;
    public const int MaxRow = 199;
    public const int MaxCardHeight = 8;

    public static string Today() => HrmPersianCalendar.Today();
    public static string Now() => DateTime.Now.ToString("yyyy/MM/dd HH:mm");

    // ---------------------------------------------------------------- اعتبارسنجی
    public static bool IsPeriod(string? v)
        => !string.IsNullOrWhiteSpace(v) && System.Text.RegularExpressions.Regex.IsMatch(v.Trim(), @"^\d{4}/(0[1-9]|1[0-2])$");

    public static bool IsHex(string? v)
        => !string.IsNullOrWhiteSpace(v) && System.Text.RegularExpressions.Regex.IsMatch(v.Trim(), @"^#[0-9a-fA-F]{6}$");

    // ---------------------------------------------------------------- چیدمان شبکه
    /// <summary>آیا دو مستطیل روی شبکهٔ ۱۲ ستونی هم‌پوشانی دارند؟</summary>
    public static bool Overlaps(int ax, int ay, int aw, int ah, int bx, int by, int bw, int bh)
        => ax < bx + bw && bx < ax + aw && ay < by + bh && by < ay + ah;

    /// <summary>آیا کارت داخل شبکه جا می‌شود؟</summary>
    public static bool FitsGrid(int x, int y, int w, int h)
        => x >= 0 && y >= 0 && w >= 1 && h >= 1 && x + w <= GridColumns && y + h <= MaxRow + 1 && h <= MaxCardHeight;

    /// <summary>درصد پوشش شبکه توسط کارت‌ها (برای نمایش اشغال تخته).</summary>
    public static int Occupancy(int cardsArea, int rows)
        => rows <= 0 ? 0 : (int)Math.Round(cardsArea * 100.0 / (GridColumns * rows));

    // ---------------------------------------------------------------- رنگ
    /// <summary>روشنایی نسبی رنگ (۰ تا ۱) برای انتخاب رنگ متن خوانا.</summary>
    public static double Luminance(string hex)
    {
        if (!IsHex(hex)) return 0;
        var h = hex.Trim().TrimStart('#');
        double C(string s) => Convert.ToInt32(s, 16) / 255.0;
        var r = C(h.Substring(0, 2)); var g = C(h.Substring(2, 2)); var b = C(h.Substring(4, 2));
        return Math.Round(0.299 * r + 0.587 * g + 0.114 * b, 4);
    }

    /// <summary>رنگ متن خوانا روی پس‌زمینهٔ داده‌شده.</summary>
    public static string ReadableText(string hex) => Luminance(hex) > 0.6 ? "#111827" : "#ffffff";

    // ---------------------------------------------------------------- داده
    /// <summary>تجمیع مقدارهای یک سری بر پایهٔ سیاست سری.</summary>
    public static decimal Aggregate(string? kind, IEnumerable<decimal> values)
    {
        var list = values?.ToList() ?? new List<decimal>();
        if (list.Count == 0) return 0m;
        return (kind ?? "").Trim() switch
        {
            "جمع" => list.Sum(),
            "میانگین" => Math.Round(list.Average(), 2),
            _ => list[^1]
        };
    }

    /// <summary>خط جرقه‌ای: تبدیل مقدارها به درصد ۰..۱۰۰ برای نوار کوچک.</summary>
    public static List<int> Sparkline(IEnumerable<decimal> values)
    {
        var list = values?.ToList() ?? new List<decimal>();
        if (list.Count == 0) return new List<int>();
        var min = list.Min(); var max = list.Max();
        if (max == min) return list.Select(_ => 50).ToList();
        return list.Select(v => (int)Math.Round((double)(v - min) * 100.0 / (double)(max - min))).ToList();
    }

    /// <summary>سطح گیج بر پایهٔ درصد تحقق.</summary>
    public static string GaugeLevel(decimal percent) => percent switch
    {
        >= 100 => "عالی",
        >= 80 => "خوب",
        >= 50 => "متوسط",
        _ => "کم"
    };

    /// <summary>تغییر درصدی مقدار آخر نسبت به مقدار قبلی.</summary>
    public static int Delta(IReadOnlyList<decimal> values)
    {
        if (values == null || values.Count < 2) return 0;
        var prev = values[^2]; var last = values[^1];
        if (prev == 0) return last == 0 ? 0 : 100;
        return (int)Math.Round((double)(last - prev) * 100.0 / (double)prev);
    }

    /// <summary>نسخهٔ بعدی برای انتشار یک تخته.</summary>
    public static int NextVersion(int lastVersion) => lastVersion + 1;
}
