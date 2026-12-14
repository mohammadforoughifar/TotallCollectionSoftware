namespace Inventory.Api.Services.Moadian;

/// <summary>
/// انواع شخص خریدار در سامانه مودیان — مرجع واحد (Single Source of Truth).
///
/// چرا این کلاس؟
///   پیش‌تر تصمیم «حقیقی یا حقوقی» در ۶ نقطهٔ جداگانهٔ ConnectService.cs
///   با عبارت <c>customer.Type == "حقیقی" ? 1 : 2</c> تکرار شده بود. با
///   افزودن «مشارکت مدنی» باید هر ۶ نقطه اصلاح می‌شد و هر فراموشی،
///   نوع شخصیت را بی‌صدا اشتباه می‌فرستاد. از این پس همهٔ نقاط فقط
///   <see cref="TobOf"/> را صدا می‌زنند.
///
/// مرجع: مشخصات فنی سامانه مودیان (سرادم) — فیلد <c>tob</c>:
///   1 = شخص حقیقی
///   2 = شخص حقوقی
///   3 = مشارکت مدنی
///   4 = اتباع غیر ایرانی
///
/// نکتهٔ مهم دربارهٔ شناسه‌ها (فیلد <c>bid</c>):
///   • حقیقی          → کد ملی ۱۰ رقمی (+ کد پستی الزامی در نوع اول)
///   • حقوقی          → شناسه ملی ۱۱ رقمی
///   • مشارکت مدنی    → «شناسه مشارکت مدنی» ۱۱ رقمی
///   • اتباع غیرایرانی → کد فراگیر اتباع غیرایرانی
///   برای حقوقی و مشارکت مدنی، درج «شماره اقتصادی خریدار» (<c>tinb</c>) الزامی است.
/// </summary>
public static class MoadianPersonType
{
    /// <summary>شخص حقیقی — tob = 1</summary>
    public const string Real = "حقیقی";

    /// <summary>شخص حقوقی — tob = 2</summary>
    public const string Legal = "حقوقی";

    /// <summary>مشارکت مدنی — tob = 3</summary>
    public const string CivilPartnership = "مشارکت مدنی";

    /// <summary>اتباع غیرایرانی — tob = 4</summary>
    public const string Foreigner = "اتباع غیرایرانی";

    /// <summary>همهٔ مقادیر مجاز — برای اعتبارسنجی و نمایش در UI.</summary>
    public static readonly IReadOnlyList<string> All = new[]
    {
        Real, Legal, CivilPartnership, Foreigner
    };

    /// <summary>
    /// کد <c>tob</c> برای ارسال به مودیان.
    /// مقدار نامعتبر/خالی → ۱ (حقیقی)، چون رفتار پیشین سیستم همین بود و
    /// رکوردهای قدیمی <c>Type</c> خالی یا ناشناخته دارند.
    /// </summary>
    public static int TobOf(string? type) => Normalize(type) switch
    {
        Legal => 2,
        CivilPartnership => 3,
        Foreigner => 4,
        _ => 1
    };

    /// <summary>
    /// آیا این نوع، «شخص حقوقی‌سان» است؟ (شناسه ۱۱ رقمی + شمارهٔ اقتصادی الزامی)
    /// در قانون، مشارکت مدنی از نظر الزامات شناسه با حقوقی هم‌ردیف است.
    /// </summary>
    public static bool NeedsEconomicNumber(string? type) =>
        Normalize(type) is Legal or CivilPartnership;

    /// <summary>آیا کد پستی برای این نوع الزامی است؟ (فقط حقیقی و اتباع غیرایرانی)</summary>
    public static bool NeedsPostalCode(string? type) =>
        Normalize(type) is Real or Foreigner;

    /// <summary>
    /// برچسب فارسی فیلد شناسه — برای فرم‌ها و پیام‌های خطا.
    /// </summary>
    public static string IdLabel(string? type) => Normalize(type) switch
    {
        Legal => "شناسه ملی",
        CivilPartnership => "شناسه مشارکت مدنی",
        Foreigner => "کد فراگیر اتباع غیرایرانی",
        _ => "کد ملی"
    };

    /// <summary>طول مورد انتظار شناسه — برای hint در فرم.</summary>
    public static int IdLength(string? type) => Normalize(type) switch
    {
        Legal or CivilPartnership => 11,
        _ => 10
    };

    /// <summary>
    /// نرمال‌سازی مقادیر ورودی — «ی» و «ک» عربی، نیم‌فاصله و فاصله‌های اضافی
    /// را یکسان می‌کند تا ورودی کاربر/اکسل همیشه درست تشخیص داده شود.
    /// </summary>
    public static string Normalize(string? type)
    {
        if (string.IsNullOrWhiteSpace(type)) return Real;
        var t = type.Trim()
            .Replace('ي', 'ی')
            .Replace('ك', 'ک')
            .Replace('\u200c', ' ')   // نیم‌فاصله → فاصله
            .Replace("  ", " ");
        return t switch
        {
            "حقیقی" or "شخص حقیقی" => Real,
            "حقوقی" or "شخص حقوقی" => Legal,
            "مشارکت مدنی" or "مشارکت" or "مشارکت‌مدنی" => CivilPartnership,
            "اتباع غیرایرانی" or "اتباع غیر ایرانی" or "غیرایرانی" => Foreigner,
            _ => Real
        };
    }

    /// <summary>آیا مقدار، یکی از انواع شناخته‌شده است؟ (برای ثبت/ورود اکسل)</summary>
    public static bool IsValid(string? type)
    {
        if (string.IsNullOrWhiteSpace(type)) return false;
        var t = type.Trim().Replace('ي', 'ی').Replace('ك', 'ک').Replace('\u200c', ' ').Replace("  ", " ");
        // توجه: پس از نرمال‌سازی، «مشارکت‌مدنی» هم به «مشارکت مدنی» تبدیل شده است.
        return t is "حقیقی" or "شخص حقیقی"
                or "حقوقی" or "شخص حقوقی"
                or "مشارکت مدنی" or "مشارکت"
                or "اتباع غیرایرانی" or "اتباع غیر ایرانی" or "غیرایرانی";
    }
}
