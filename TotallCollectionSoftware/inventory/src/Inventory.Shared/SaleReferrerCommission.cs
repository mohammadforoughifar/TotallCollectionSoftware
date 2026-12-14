namespace Inventory.Shared;

/// <summary>
/// پورسانت معرف/ویزیتور: مبلغ محاسبه‌شده جزء مبلغ مشتری نیست و از سود/سهم فروشنده کسر می‌شود.
/// مبنای محاسبه اختیاری است (سود ناخالص یا مبلغ خالص فروش) تا برای کسب‌وکارهای مختلف قابل تنظیم باشد.
/// </summary>
public static class SaleReferrerCommission
{
    public const string BasisProfit = "Profit";
    public const string BasisNetSales = "NetSales";

    public static string NormalizeBasis(string? value, string fallback = BasisProfit)
        => value?.Trim() switch
        {
            BasisProfit => BasisProfit,
            BasisNetSales => BasisNetSales,
            _ => fallback
        };

    /// <summary>کالا: درصد معرف از سود مثبت هر سطر، بدون ارزش افزوده.</summary>
    public static decimal Goods(decimal lineProfit, decimal percent) =>
        decimal.Round(Math.Max(0m, lineProfit) * percent / 100m, 2);

    /// <summary>خدمت: درصد معرف از مبلغ باقی‌مانده پس از تخفیف، بدون ارزش افزوده.</summary>
    public static decimal Service(decimal lineAfterDiscount, decimal percent) =>
        decimal.Round(Math.Max(0m, lineAfterDiscount) * percent / 100m, 2);

    /// <summary>
    /// محاسبهٔ پورسانت یک سطر بر اساس نوع سطر و مبنای تنظیم‌شده.
    /// - Profit: درصد از سود ناخالص مثبت (قیمت فروش − بهای تمام‌شده).
    /// - NetSales: درصد از مبلغ خالص فروش (بعد از تخفیف سطر).
    /// </summary>
    public static decimal ComputeLine(bool isService, decimal lineProfit, decimal lineAfterDiscount,
        decimal goodsPercent, decimal servicePercent, string goodsBasis, string serviceBasis)
    {
        var percent = isService ? servicePercent : goodsPercent;
        if (percent <= 0) return 0m;
        var basis = NormalizeBasis(isService ? serviceBasis : goodsBasis, isService ? BasisNetSales : BasisProfit);
        var amount = basis == BasisNetSales ? lineAfterDiscount : lineProfit;
        return decimal.Round(Math.Max(0m, amount) * percent / 100m, 2);
    }
}
