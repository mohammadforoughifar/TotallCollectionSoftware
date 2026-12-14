namespace Inventory.Shared;

/// <summary>Fractional quantities require explicit permission, regardless of unit name.</summary>
public static class ShopQuantityRules
{
    public static bool? DefaultAllowsFraction(string? name) => false;

    public static bool CanReturnPartial(bool? allowsFraction, decimal quantity, decimal remaining) =>
        quantity == remaining || allowsFraction == true || (allowsFraction == false && IsWhole(quantity));

    public static bool IsWhole(decimal quantity) => quantity == decimal.Truncate(quantity);

    /// <summary>Physical goods on a sale must fit both the document day's balance and later committed movements.</summary>
    public static string? SaleStockError(string product, DateTime day, decimal requested, decimal atDate, decimal sellable)
    {
        if (requested <= atDate && requested <= sellable) return null;
        static string Qty(decimal q) => Fa.Digits(q.ToString("0.############################", System.Globalization.CultureInfo.InvariantCulture));
        var message = $"موجودی «{product}» در انبار انتخاب‌شده برای فاکتور {PersianDate.ToShortFa(day)} کافی نیست. " +
            $"تعداد درخواستی: {Qty(requested)}؛ موجودی در تاریخ فاکتور: {Qty(atDate)}.";
        return sellable < atDate
            ? message + $" با احتساب گردش‌های بعد از این تاریخ و ماندهٔ نهایی انبار، حداکثر {Qty(Math.Max(0m, sellable))} قابل فروش است."
            : message;
    }
}
