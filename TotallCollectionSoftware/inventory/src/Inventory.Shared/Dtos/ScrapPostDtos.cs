namespace Inventory.Shared.Dtos;

/// <summary>ثبت مستقیم سند ضایعات؛ پس از اعتبارسنجی، موجودی همان درخواست کسر می‌شود.</summary>
public class ScrapPostInput
{
    public Guid OperationId { get; set; }
    public int WarehouseId { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public string? Description { get; set; }
    public List<ScrapPostLineInput> Lines { get; set; } = new();
}

public class ScrapPostLineInput
{
    public int ProductId { get; set; }
    public decimal Quantity { get; set; }
    public int ReasonId { get; set; }
    // Client display snapshots are used only to safely verify retries. The server
    // always resolves and persists the canonical reason title itself.
    public string? ProductName { get; set; }
    public string? ReasonName { get; set; }
}

public class ScrapPostResult
{
    public int TransactionId { get; set; }
    public string Number { get; set; } = "";
}
