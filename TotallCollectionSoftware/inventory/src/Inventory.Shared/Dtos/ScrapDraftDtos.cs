namespace Inventory.Shared.Dtos;

/// <summary>اطلاعات قابل ویرایش پیش‌نویس؛ ثبت آن موجودی را تغییر نمی‌دهد.</summary>
public class ScrapDraftInput
{
    public int WarehouseId { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public string? Description { get; set; }
    public string? Version { get; set; }
    public List<ScrapDraftLineInput> Lines { get; set; } = new();
}

public class ScrapDraftLineInput
{
    public int ProductId { get; set; }
    public decimal Quantity { get; set; }
    public int ReasonId { get; set; }
    public string? ProductName { get; set; }
    public string? ReasonName { get; set; }
}

public class ScrapDraftDto : ScrapDraftInput
{
    public int Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? PostedTransactionId { get; set; }
}

public class ConfirmScrapDraftInput
{
    public string Version { get; set; } = "";
    public Guid OperationId { get; set; }
}

public class ConfirmScrapDraftResult
{
    public int TransactionId { get; set; }
    public string Number { get; set; } = "";
}
