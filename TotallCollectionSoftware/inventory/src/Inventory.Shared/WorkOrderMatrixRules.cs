namespace Inventory.Shared;

/// <summary>
/// ماتریس آیزنهاور (مهم/فوری) — منطق مشترک سرور و کلاینت.
/// <para>
/// هر دستور کار در یکی از چهار خانه قرار می‌گیرد:
/// ۱) مهم و فوری (انجام بده) | ۲) مهم و غیرفوری (برنامه‌ریزی کن) |
/// ۳) غیرمهم و فوری (واگذار/محدود کن) | ۴) غیرمهم و غیرفوری (حذف/بعداً).
/// </para>
/// <para>
/// جایگاه هر دستور یا <b>دستی</b> است (کاربر کارت را کشیده و در خانه‌ای رها کرده) یا
/// <b>خودکار</b> که از روی «اولویت» و «مهلت» حدس زده می‌شود:
/// اولویت بالا/فوری ⇒ مهم، و مهلتِ گذشته یا نزدیک (پیش‌فرض ۴۸ ساعت) ⇒ فوری.
/// </para>
/// </summary>
public static class WorkOrderMatrixRules
{
    /// <summary>مهم و فوری — همین حالا انجام بده.</summary>
    public const int DoNow = 1;
    /// <summary>مهم و غیرفوری — برایش وقت بگذار (مؤثرترین خانه).</summary>
    public const int Schedule = 2;
    /// <summary>غیرمهم و فوری — واگذار کن یا محدودش کن.</summary>
    public const int Delegate = 3;
    /// <summary>غیرمهم و غیرفوری — حذف کن یا بگذار برای بعد.</summary>
    public const int Later = 4;

    /// <summary>پیش‌فرضِ «نزدیک بودن مهلت» در چیدمان خودکار (ساعت).</summary>
    public const int DefaultUrgentHours = 48;

    // هم‌تراز با WorkOrderPriority سمت سرور: ۲ = بالا، ۳ = فوری.
    private const int HighPriority = 2;
    private const int UrgentPriority = 3;

    public static bool IsValid(int quadrant) => quadrant is >= DoNow and <= Later;

    /// <summary>خانهٔ ۱..۴ از روی دو محور.</summary>
    public static int From(bool important, bool urgent) => (important, urgent) switch
    {
        (true, true) => DoNow,
        (true, false) => Schedule,
        (false, true) => Delegate,
        _ => Later
    };

    /// <summary>دو محورِ یک خانه.</summary>
    public static (bool Important, bool Urgent) Axes(int quadrant) => quadrant switch
    {
        DoNow => (true, true),
        Schedule => (true, false),
        Delegate => (false, true),
        _ => (false, false)
    };

    /// <summary>حدس «مهم بودن» از روی اولویت (بالا یا فوری).</summary>
    public static bool AutoImportant(int priority) => priority >= HighPriority;

    /// <summary>حدس «فوری بودن»: مهلت گذشته یا کمتر از <paramref name="urgentHours"/> ساعت مانده، یا اولویت فوری.</summary>
    public static bool AutoUrgent(int priority, DateTime dueAt, DateTime now, int urgentHours = DefaultUrgentHours)
        => priority >= UrgentPriority || dueAt <= now.AddHours(Math.Max(1, urgentHours));

    /// <summary>
    /// خانهٔ نهایی: اگر کاربر دستی انتخاب کرده باشد همان، وگرنه چیدمان خودکار.
    /// </summary>
    public static int Resolve(int? manual, int priority, DateTime dueAt, DateTime now, int urgentHours = DefaultUrgentHours)
    {
        if (manual is int q && IsValid(q)) return q;
        return From(AutoImportant(priority), AutoUrgent(priority, dueAt, now, urgentHours));
    }

    public static string ToFa(int quadrant) => quadrant switch
    {
        DoNow => "مهم و فوری",
        Schedule => "مهم و غیرفوری",
        Delegate => "غیرمهم و فوری",
        _ => "غیرمهم و غیرفوری"
    };
}
