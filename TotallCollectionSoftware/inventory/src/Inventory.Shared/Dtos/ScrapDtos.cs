namespace Inventory.Shared.Dtos;

/// <summary>روش عمومی بهایابی، بدون سایر تنظیمات حساس.</summary>
public class ShopCostingMethodDto
{
    public string? Method { get; set; }
    public bool Locked { get; set; }
}

public class ScrapCommand
{
    public int WarehouseId { get; set; }
    public int ProductId { get; set; }
    public int? ReasonId { get; set; }
    public decimal Quantity { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public string? Description { get; set; }
}

public class ScrapDocument
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public DateTime Date { get; set; }
    public string WarehouseName { get; set; } = "";
    public string ProductName { get; set; } = "";
    public string Unit { get; set; } = "";
    public decimal Quantity { get; set; }
    public string? Reason { get; set; }
    public string? Description { get; set; }
    public bool IsReturn { get; set; }
    public List<ScrapLineDocument> Lines { get; set; } = new();
    public List<ScrapDocument> Returns { get; set; } = new();
}

public class ScrapLineDocument
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public string Unit { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal ReturnedQuantity { get; set; }
    public decimal RemainingQuantity => Quantity - ReturnedQuantity;
    public string? Reason { get; set; }
}

public class ScrapReturnInput
{
    public Guid OperationId { get; set; }
    public DateTime Date { get; set; }
    public List<ScrapReturnLineInput> Lines { get; set; } = new();
}

public class ScrapReturnLineInput
{
    public int OriginalLineId { get; set; }
    public decimal Quantity { get; set; }
}

public class ScrapReturnResult
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public DateTime Date { get; set; }
}

public class ScrapReasonInput
{
    public string Name { get; set; } = "";
}
