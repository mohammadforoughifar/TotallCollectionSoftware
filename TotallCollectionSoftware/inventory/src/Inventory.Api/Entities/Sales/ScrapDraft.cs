using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Data;

/// <summary>پیش‌نویس ضایعات؛ تا زمان تأیید هیچ گردش انباری ندارد.</summary>
public class ScrapDraft : ICompanyOwned
{
    public int Id { get; set; }
    public int? CompanyId { get; set; }
    public int WarehouseId { get; set; }
    public DateTime Date { get; set; }
    [MaxLength(300)] public string? Description { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    [MaxLength(32)] public string Version { get; set; } = Guid.NewGuid().ToString("N");
    public int? PostedTransactionId { get; set; }
    public Guid? ConfirmationId { get; set; }
    public List<ScrapDraftLine> Lines { get; set; } = new();
}

public class ScrapDraftLine : ICompanyOwned
{
    public int Id { get; set; }
    public int? CompanyId { get; set; }
    public int ScrapDraftId { get; set; }
    public int ProductId { get; set; }
    public decimal Quantity { get; set; }
    public int ReasonId { get; set; }
    public ScrapDraft? ScrapDraft { get; set; }
}
