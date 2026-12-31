namespace Inventory.Shared;

/// <summary>
/// قوانین انتقال وضعیت چک دریافتی فروشگاه (یک منبع حقیقت برای API و UI).
///
/// چک دریافتی باید ابتدا «ارائه‌شده به بانک» شود و فقط از همان‌جا می‌تواند برگشت بخورد.
/// «خرج» (Endorsed) و «ابطال» (Cancelled) از مسیرهای مخصوص خود ثبت می‌شوند و از این جدول
/// به‌صورت عمومی قابل تغییر نیستند؛ «وصول» (Cleared) فقط از طریق ثبت وصول انجام می‌شود.
/// </summary>
public static class ShopChequeTransitions
{
    /// <summary>وضعیت‌های مقصدی که از یک وضعیت مبدأ مجازند (شامل مسیرهای مخصوص وصول).</summary>
    public static ChequeStatus[] AllowedFrom(ChequeStatus from) => from switch
    {
        // نزد ما: ارائه به بانک، وصول مستقیم، استرداد
        ChequeStatus.InHand => new[] { ChequeStatus.InCollection, ChequeStatus.Cleared, ChequeStatus.Refunded },
        // در جریان وصول: وصول، برگشت، عودت
        ChequeStatus.InCollection => new[] { ChequeStatus.Cleared, ChequeStatus.Bounced, ChequeStatus.Returned },
        // برگشت خورده: ارائه مجدد به بانک، وصول، استرداد
        ChequeStatus.Bounced => new[] { ChequeStatus.InCollection, ChequeStatus.Cleared, ChequeStatus.Refunded },
        // عودت شده: ارائه مجدد به بانک، استرداد
        ChequeStatus.Returned => new[] { ChequeStatus.InCollection, ChequeStatus.Refunded },
        // وضعیت‌های نهایی
        _ => Array.Empty<ChequeStatus>()
    };

    /// <summary>آیا تغییر وضعیت از مبدأ به مقصد مجاز است؟</summary>
    public static bool CanMove(ChequeStatus from, ChequeStatus to) => Array.IndexOf(AllowedFrom(from), to) >= 0;

    /// <summary>وضعیت‌های قابل تغییر از طریق API عمومی تغییر وضعیت (بدون وصول، خرج و ابطال).</summary>
    public static bool IsGenericTarget(ChequeStatus to) =>
        to is ChequeStatus.InCollection or ChequeStatus.Bounced or ChequeStatus.Returned or ChequeStatus.Refunded;

    /// <summary>چک هنوز نزد دارنده/بانک و باز است (برای فهرست‌ها و مانده‌ها).</summary>
    public static bool IsOpen(ChequeStatus s) =>
        s is ChequeStatus.InHand or ChequeStatus.InCollection or ChequeStatus.Bounced or ChequeStatus.Returned;

    /// <summary>برچسب فارسی وضعیت چک فروشگاه.</summary>
    public static string Label(ChequeStatus s) => s switch
    {
        ChequeStatus.InHand => "نزد ما",
        ChequeStatus.Endorsed => "واگذار شده به شخص دیگر",
        ChequeStatus.InCollection => "ارائه‌شده به بانک",
        ChequeStatus.Cleared => "وصول‌شده",
        ChequeStatus.Bounced => "برگشت‌خورده",
        ChequeStatus.Returned => "عودت‌شده",
        ChequeStatus.Refunded => "مستردشده",
        ChequeStatus.Cancelled => "باطل‌شده",
        _ => s.ToString()
    };
}
