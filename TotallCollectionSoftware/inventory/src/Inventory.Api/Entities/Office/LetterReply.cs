namespace Inventory.Api.Data;

/// <summary>
/// Immutable letter conversation record. Erja.Answer remains a compatibility
/// snapshot of the latest workflow answer; it is never the history store.
/// User IDs are login identities. Names are snapshots so deleted/renamed users
/// do not rewrite the historical author. No update/delete API is provided.
/// </summary>
public sealed class LetterReply
{
    public long Id { get; set; }
    public int SourceId { get; set; }
    public int ErjaId { get; set; }
    public long? ParentReplyId { get; set; }
    public int AuthorUserId { get; set; }
    public int AddresseeUserId { get; set; }
    public string AuthorName { get; set; } = "";
    public string AddresseeName { get; set; } = "";
    public string Text { get; set; } = "";
    public bool ShowForAll { get; set; }
    public int TypeTaeed { get; set; }
    // A legacy answer may have no saved timestamp. Never invent its creation time.
    public DateTime? CreatedAt { get; set; }
    public bool IsLegacy { get; set; }
    public string RequestKey { get; set; } = "";
}
