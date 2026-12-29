namespace Inventory.Api.Services.Moadian;

/// <summary>
/// قواعد اعتبارسنجی مشترک صورتحساب مؤدیان — مرجع واحد برای «فرم دستی مؤدیان»
/// (<see cref="ConnectService"/>) و «پل فروشگاهی به مؤدیان» (فاز ۲).
/// <para>
/// پیش‌تر این چهار قاعده به‌صورت <c>private static</c> داخل ConnectService بودند؛
/// چون سازندهٔ payload فروشگاهی هم باید دقیقاً همین قواعد را رعایت کند، این‌جا
/// عمومی شدند تا هرگز دو نسخهٔ ناهمگون از یک قاعده وجود نداشته باشد
/// (درسِ <see cref="MoadianPersonType"/>: تکرار قاعده = ارسال بی‌صدای مقدار غلط).
/// </para>
/// </summary>
public static class MoadianInvoiceRules
{
    /// <summary>
    /// نوع صورتحساب (نوع ۱/۲/۳) — به فیلد <c>inty</c> می‌رود:
    /// ۱ = با افشای اطلاعات خریدار | ۲ و ۳ = بدون افشا. مقدار نامعتبر → ۱.
    /// </summary>
    public static int SafeInvoiceType(int typePattern) => typePattern is 2 or 3 ? typePattern : 1;

    /// <summary>نوع ۲/۳ اطلاعات خریدار را افشا نمی‌کنند و تسویه‌شان همیشه نقدی است.</summary>
    public static bool IsNoBuyerDisclosureType(int type) => type is 2 or 3;

    /// <summary>نوع ۲/۳ فقط با تسویهٔ نقدی قابل ارسال است.</summary>
    public static string? ValidateSettlementForType(int typePattern, int paymentType)
    {
        if (IsNoBuyerDisclosureType(SafeInvoiceType(typePattern)) && paymentType != 1)
            return "صورتحساب نوع دوم/سوم (بدون افشای اطلاعات خریدار) فقط با نوع پرداخت «نقدی» قابل ارسال است؛ نوع پرداخت را «نقدی» کنید.";
        return null;
    }

    /// <summary>
    /// شناسهٔ خریدار: حقوقی/مشارکت مدنی → شناسهٔ ۱۱ رقمی + شمارهٔ اقتصادی؛
    /// حقیقی/اتباع غیرایرانی → شناسهٔ ۱۰ رقمی. نوع ۲/۳ بررسی نمی‌شود.
    /// </summary>
    public static string? ValidateBuyerIdentity(
        string? customerType, string? nationalId, string? economicNumber, int invoiceType)
    {
        if (IsNoBuyerDisclosureType(invoiceType)) return null;

        var type = MoadianPersonType.Normalize(customerType);
        var id = (nationalId ?? "").Trim();
        var econ = (economicNumber ?? "").Trim();

        if (id.Length == 0)
            return $"شناسهٔ خریدار ({MoadianPersonType.IdLabel(type)}) برای صورتحساب نوع اول الزامی است.";

        var expected = MoadianPersonType.IdLength(type);
        if (!id.All(char.IsDigit) || id.Length != expected)
            return $"برای «{type}» مقدار {MoadianPersonType.IdLabel(type)} باید دقیقاً {expected} رقم عددی باشد (مقدار فعلی: «{id}»).";

        if (MoadianPersonType.NeedsEconomicNumber(type) && econ.Length == 0)
            return $"برای خریدار «{type}» درج «شماره اقتصادی» الزامی است.";

        return null;
    }

    /// <summary>تبدیل رشتهٔ «نوع اول/دوم/سوم» یا کد عددی به کد؛ نامشخص → ۱.</summary>
    public static int TypePatternToCode(string? typePattern)
    {
        var t = (typePattern ?? string.Empty).Trim().Replace('\u200c', ' ').Replace("  ", " ");
        if (t == "2" || t.Contains("دوم")) return 2;
        if (t == "3" || t.Contains("سوم")) return 3;
        return 1;
    }
}
