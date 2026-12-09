using Inventory.Api.Services;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Db = Inventory.Api.Data;

internal static class PurchaseRialChecks
{
    public static void Run()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }
        static void Reject(Action action, string message)
        {
            try { action(); }
            catch (InvalidOperationException) { return; }
            throw new Exception(message);
        }
        const InvoiceLinePolicy policy = InvoiceLinePolicy.Purchase;
        var sample = new OrderLineInput { Quantity = 1.5m, Price = 1001m, VatValue = 10m };
        Check(ShopInvoiceLineMath.Calculate(sample, policy) is { Gross: 1502m, DiscountAmount: 0m, VatAmount: 150m, Total: 1652m },
            "1.5 kg at 1,001 rials plus 10 percent is 1,652 rials, never 1,652.20");
        var line = new OrderLineInput { ProductId = 1, Quantity = 1m, Price = 5m, VatValue = 10m };
        var half = ShopInvoiceLineMath.Calculate(line, policy);
        Check(half is { Gross: 5m, VatAmount: 1m, Total: 6m }, "Half a rial of purchase VAT rounds up");
        Check(ShopInvoiceLineMath.Total(new[] { line, line }, policy) == 12m, "Sum the displayed lines, not an unrounded invoice-wide tax");
        Check(ShopInvoiceAmounts.PurchaseVat(1m, 49.99m) == 0m, "No double-rounding of 0.4999 rial");
        Check(ShopInvoiceAmounts.PurchaseVat(701m, 100m) == 701m && ShopInvoiceAmounts.PurchaseVat(701m, 101m) == 101m,
            "100 is still a percentage; amounts above it are fixed rials");
        var weighted = new OrderLineInput { ProductId = 1, Quantity = 1.25m, Price = 81m, DiscountPercent = 7.5m, VatValue = 9.5m };
        var amounts = ShopInvoiceLineMath.Calculate(weighted, policy);
        Check(amounts is { Gross: 101m, DiscountAmount: 8m, DiscountPercent: 7.5m, VatValue: 9.5m, VatAmount: 9m, Total: 102m } && weighted.Quantity == 1.25m,
            "Round money, not weight or percentage rates, and tax the discounted base");
        var thirds = Enumerable.Range(0, 3).Select(i => SaleChequeReturnPlanner.PlanLine(3m, i, 1m, 100m, 11m, wholeRials: true)).ToArray();
        Check(thirds.Select(t => t.GoodsBeforeVat).SequenceEqual(new[] { 33m, 34m, 33m }) &&
              thirds.Select(t => t.Vat).SequenceEqual(new[] { 4m, 3m, 4m }), "Partial purchase returns exhaust original goods and VAT in whole rials");
        Check(SaleChequeReturnPlanner.PlanLine(3m, 0, 1m, 100m, 11m) is { GoodsBeforeVat: 33.33m, Vat: 3.67m },
            "Sale and historical returns still apportion to their original precision");
        var old = new Db.TransactionLine { ProductId = 1, Quantity = 1.25m, Price = 81m, GrossAmount = 101.25m,
            DiscountPercent = 7.5m, DiscountAmount = 7.59m, VatValue = 9.5m, VatAmount = 8.90m };
        Check(ShopInvoiceLineMath.Calculate(weighted, policy, old) == amounts && old.VatAmount == 8.90m,
            "Editing or copying recalculates the purchase without modifying the source snapshot");
        weighted.VatValue = 100.01m;
        Reject(() => ShopInvoiceLineMath.Calculate(weighted, policy), "Fractional fixed VAT must be rejected, not treated as a percentage");
        weighted.VatValue = 0m; weighted.DiscountIsAmount = true; weighted.DiscountAmount = 5.1m;
        Reject(() => ShopInvoiceLineMath.Calculate(weighted, policy), "Fractional manual rial discount should be rejected even below 100");
        weighted.DiscountAmount = 20m; weighted.VatValue = 200m;
        Check(ShopInvoiceLineMath.Calculate(weighted, policy) is { DiscountAmount: 20m, VatAmount: 200m, Total: 281m }, "Whole fixed discount and VAT remain exact");
        weighted.Price = 80.2m;
        Reject(() => ShopInvoiceLineMath.Calculate(weighted, policy), "Fractional unit price cannot be written");
        var terms = new PurchaseChequeInterestInput { CalculatorBaseAmount = 1000m, CalculatorRatePercent = 2.35m, CalculatorMonths = 2 };
        Check(PurchaseChequeInterestMath.Validate(terms, 1000m) == 47m, "Interest rate remains fractional, payment obligation is whole");
        terms.CalculatorBaseAmount = 999.9m;
        Reject(() => PurchaseChequeInterestMath.Validate(terms, 1000m), "Calculator cannot introduce a fractional purchase base");
        Console.WriteLine("PASS: whole-rial purchase calculation, edit snapshots, rate/amount boundaries and cheque interest");
    }
}
