namespace Inventory.Shared.Dtos;

/// <summary>خلاصه گردش ضایعات در بازه؛ برگشت در تاریخ خود به حساب می‌آید.</summary>
public class ScrapReportDto
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public decimal? ScrapValue { get; set; }
    public decimal? ReturnValue { get; set; }
    public decimal? NetValue { get; set; }
    public int MissingCostLines { get; set; }
    public List<ScrapReportRow> Rows { get; set; } = new();
}

public class ScrapReportRow
{
    public int WarehouseId { get; set; }
    public string WarehouseName { get; set; } = "";
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public string Unit { get; set; } = "";
    public string? Reason { get; set; }
    public decimal ScrapQuantity { get; set; }
    public decimal ReturnQuantity { get; set; }
    public decimal NetQuantity => ScrapQuantity - ReturnQuantity;
    public decimal? ScrapValue { get; set; }
    public decimal? ReturnValue { get; set; }
    public decimal? NetValue => ScrapValue.HasValue && ReturnValue.HasValue ? ScrapValue.Value - ReturnValue.Value : null;
    public int MissingCostLines { get; set; }
}
