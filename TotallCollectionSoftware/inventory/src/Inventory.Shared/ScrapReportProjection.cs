using Inventory.Shared.Dtos;

namespace Inventory.Shared;

/// <summary>گردش یک ردیف ضایعات یا برگشت آن، با بهای تاریخی ثبت‌شده.</summary>
public sealed record ScrapReportMovement(int WarehouseId, string WarehouseName, int ProductId, string ProductName,
    string Unit, string? Reason, bool IsReturn, decimal Quantity, decimal? UnitCost);

public static class ScrapReportProjection
{
    public static ScrapReportDto Build(IEnumerable<ScrapReportMovement> movements, DateTime? from, DateTime? to)
    {
        var source = movements.ToList();
        // Missing costs must remain unknown, never silently replaced by today's price or zero.
        static decimal? Value(IEnumerable<ScrapReportMovement> entries)
        {
            var list = entries.ToList();
            if (list.Any(x => x.UnitCost is null or < 0)) return null;
            return list.Sum(x => checked(x.Quantity * x.UnitCost!.Value));
        }
        var rows = source.GroupBy(x => new { x.WarehouseId, x.WarehouseName, x.ProductId, x.ProductName, x.Unit, x.Reason })
            .Select(g => new ScrapReportRow
            {
                WarehouseId = g.Key.WarehouseId, WarehouseName = g.Key.WarehouseName,
                ProductId = g.Key.ProductId, ProductName = g.Key.ProductName, Unit = g.Key.Unit, Reason = g.Key.Reason,
                ScrapQuantity = g.Where(x => !x.IsReturn).Sum(x => x.Quantity),
                ReturnQuantity = g.Where(x => x.IsReturn).Sum(x => x.Quantity),
                ScrapValue = Value(g.Where(x => !x.IsReturn)), ReturnValue = Value(g.Where(x => x.IsReturn)),
                MissingCostLines = g.Count(x => x.UnitCost is null or < 0)
            }).OrderBy(x => x.WarehouseName).ThenBy(x => x.ProductName).ThenBy(x => x.Reason).ToList();
        var scrapValue = Value(source.Where(x => !x.IsReturn));
        var returnValue = Value(source.Where(x => x.IsReturn));
        return new ScrapReportDto { From = from?.Date, To = to?.Date, Rows = rows,
            ScrapValue = scrapValue, ReturnValue = returnValue,
            NetValue = scrapValue.HasValue && returnValue.HasValue ? scrapValue.Value - returnValue.Value : null,
            MissingCostLines = source.Count(x => x.UnitCost is null or < 0) };
    }
}
