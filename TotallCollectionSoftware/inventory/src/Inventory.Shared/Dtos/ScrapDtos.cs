namespace Inventory.Shared.Dtos;

public class ScrapCommand
{
    public int WarehouseId { get; set; }
    public int ProductId { get; set; }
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
    public string? Description { get; set; }
}
