namespace Inventory.Shared;

/// <summary>پورسانت معرف فقط از سود فروشگاه کسر می‌شود و جزء مبلغ مشتری نیست. مبلغ پورسانت همیشه ریال صحیح است.</summary>
public static class SaleReferrerCommission
{
    /// <summary>
    /// گرد کردن مبلغ پورسانت به ریال صحیح. مبالغ سامانه اعشار ندارند؛ نیم‌ریال هم به بالا
    /// گرد می‌شود تا با قالب‌بندی مالی (<see cref="Fa.Money"/>) یکسان باشد.
    /// </summary>
    public static decimal Round(decimal amount) => decimal.Round(amount, 0, MidpointRounding.AwayFromZero);

    /// <summary>کالا: درصد معرف از سود مثبت هر سطر، بدون ارزش افزوده — به ریال صحیح.</summary>
    public static decimal Goods(decimal lineProfit, decimal percent) =>
        decimal.Round(Math.Max(0m, lineProfit) * percent / 100m, 0, MidpointRounding.AwayFromZero);

    /// <summary>خدمت: درصد معرف از مبلغ باقی‌مانده پس از تخفیف، بدون ارزش افزوده — به ریال صحیح.</summary>
    public static decimal Service(decimal lineAfterDiscount, decimal percent) =>
        decimal.Round(Math.Max(0m, lineAfterDiscount) * percent / 100m, 0, MidpointRounding.AwayFromZero);
}
