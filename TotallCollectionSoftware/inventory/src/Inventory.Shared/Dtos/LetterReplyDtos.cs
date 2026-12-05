namespace Inventory.Shared.Dtos;

public sealed class LetterReplyDto
{
    public long Id { get; set; }
    public int ErjaId { get; set; }
    public int AuthorUserId { get; set; }
    public string AuthorName { get; set; } = "";
    public int AddresseeUserId { get; set; }
    public string AddresseeName { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime? CreatedAt { get; set; }
    public bool ShowForAll { get; set; }
    public int TypeTaeed { get; set; }
    public bool IsLegacy { get; set; }
    // Only a parent that this viewer can read is represented here.
    public long? ParentReplyId { get; set; }
    public string? ParentAuthorName { get; set; }
    public string? ParentExcerpt { get; set; }
}

public sealed class LetterReplyPageDto
{
    public List<LetterReplyDto> Items { get; set; } = new();
    // These describe visible rows only. No hidden counts/IDs/metadata are returned.
    public bool HasOlder { get; set; }
    public long? BeforeId { get; set; }
    public bool CanReply { get; set; }
    // Latest active referral addressed to this viewer, only when module writes are allowed.
    public int? AnswerErjaId { get; set; }
}

public sealed class AddLetterReplyDto
{
    public long ParentReplyId { get; set; }
    public string Text { get; set; } = "";
    public bool ShowForAll { get; set; }
    public Guid RequestId { get; set; }
}
