using Inventory.Shared;
using Inventory.Shared.Dtos;
using Db = Inventory.Api.Data;

namespace Inventory.Api.Services;

// Integrated sales can keep their legacy pricing. Purchases always use whole
// rials, including opening-stock imports that do not post a shop cash movement.
internal enum InvoiceLinePolicy { Legacy, ShopSale, Purchase }

/// <summary>One invoice-line calculation shared by payment validation and persisted snapshots.</summary>
internal static class ShopInvoiceLineMath
{
    internal sealed record Amounts(decimal Gross, decimal DiscountPercent, decimal DiscountAmount,
        bool DiscountIsAmount, decimal VatValue, decimal VatAmount)
    {
        public decimal Total => Math.Max(0m, Gross - DiscountAmount) + VatAmount;
    }

    internal static bool SameBasis(OrderLineInput input, Db.TransactionLine? original) =>
        original is not null && original.ProductId == input.ProductId &&
        original.Quantity == input.Quantity && original.Price == input.Price;

    internal static Amounts Calculate(OrderLineInput input, InvoiceLinePolicy policy, Db.TransactionLine? original = null)
    {
        try
        {
            var amounts = CalculateCore(input, policy, original);
            if (policy != InvoiceLinePolicy.Legacy && (amounts.Gross > OrderLineAmounts.MaxVatValue ||
                amounts.VatAmount > OrderLineAmounts.MaxVatValue || amounts.Total > OrderLineAmounts.MaxVatValue))
                throw new InvalidOperationException("مبلغ سطر یا ارزش افزوده خارج از محدوده قابل ثبت است.");
            return amounts;
        }
        catch (OverflowException)
        {
            throw new InvalidOperationException("مبلغ یا مقدار سطر خارج از محدوده قابل ثبت است.");
        }
    }

    private static Amounts CalculateCore(OrderLineInput input, InvoiceLinePolicy policy, Db.TransactionLine? original)
    {
        var purchase = policy == InvoiceLinePolicy.Purchase;
        if (purchase)
        {
            if (!ShopInvoiceAmounts.IsWholePrice(input.Price))
                throw new InvalidOperationException("قیمت واحد خرید باید به ریال صحیح باشد.");
            if (input.DiscountIsAmount && !ShopInvoiceAmounts.IsWholePrice(input.DiscountAmount))
                throw new InvalidOperationException("مبلغ تخفیف خرید باید به ریال صحیح باشد.");
            if (!input.DiscountIsAmount && (input.DiscountPercent is < 0m or > 100m ||
                decimal.Round(input.DiscountPercent, 2) != input.DiscountPercent))
                throw new InvalidOperationException("درصد تخفیف خرید باید بین صفر و ۱۰۰ و حداکثر با دو رقم اعشار باشد.");
        }
        // Reading a document never changes it. On a purchase write calculate from
        // the entered terms, not a possibly fractional historical snapshot.
        var sameBasis = !purchase && SameBasis(input, original);
        var gross = sameBasis ? original!.GrossAmount ?? OrderLineAmounts.Gross(original.Quantity, original.Price)
            : policy != InvoiceLinePolicy.Legacy ? ShopInvoiceAmounts.Gross(input.Quantity, input.Price)
            : OrderLineAmounts.Gross(input.Quantity, input.Price);
        var sameDiscount = sameBasis && original!.DiscountIsAmount == input.DiscountIsAmount &&
            (input.DiscountIsAmount ? original.DiscountAmount == input.DiscountAmount
                                   : original.DiscountPercent == input.DiscountPercent);
        decimal discount, percent;
        if (sameDiscount)
        {
            discount = original!.DiscountAmount;
            percent = original.DiscountPercent;
        }
        else if (input.DiscountIsAmount)
        {
            discount = ShopInvoiceAmounts.Discount(gross, 0m, input.DiscountAmount, true);
            percent = gross > 0 ? decimal.Round(discount * 100m / gross, 2) : 0m;
        }
        else
        {
            percent = input.DiscountPercent > 0 ? Math.Clamp(input.DiscountPercent, 0, 100) : 0m;
            discount = ShopInvoiceAmounts.Discount(gross, percent, 0m, false);
        }
        var vatValue = input.VatValue ?? 0m;
        var vat = purchase ? ShopInvoiceAmounts.PurchaseVat(gross - discount, vatValue)
            : sameDiscount && original!.VatValue == vatValue ? original.VatAmount
            : OrderLineAmounts.Vat(Math.Max(0m, gross - discount), vatValue);
        return new Amounts(gross, percent, discount, input.DiscountIsAmount, vatValue, vat);
    }

    internal static decimal Total(IEnumerable<OrderLineInput> lines, InvoiceLinePolicy policy,
        IReadOnlyDictionary<int, Db.TransactionLine>? originals = null)
    {
        try
        {
            decimal total = 0m;
            foreach (var line in lines)
            {
                var old = originals is not null && originals.TryGetValue(line.Id, out var saved) ? saved : null;
                total += Calculate(line, policy, old).Total;
                if (policy != InvoiceLinePolicy.Legacy && total > OrderLineAmounts.MaxVatValue)
                    throw new InvalidOperationException("جمع فاکتور خارج از محدوده قابل ثبت است.");
            }
            return total;
        }
        catch (OverflowException)
        {
            throw new InvalidOperationException("جمع فاکتور خارج از محدوده قابل ثبت است.");
        }
    }
}
