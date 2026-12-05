using Inventory.Shared.Dtos;

namespace Inventory.Client.Services;

/// <summary>
/// Presentation-only policy for outgoing sent/signing rows. Never use this policy
/// for received rows, detail readers or circulation; their identities are complete.
/// </summary>
public static class OutgoingListAvatarPolicy
{
    public sealed record Group(LetterRecipientAvatarDto[] People, IReadOnlyDictionary<int, string> Roles,
        bool HasPrimary, bool HasSigners, bool HasAuthor, bool SuppressedSelf)
    {
        public static readonly Group Empty = new(Array.Empty<LetterRecipientAvatarDto>(), new Dictionary<int, string>(), false, false, false, false);
        public string Title => HasAuthor ? HasSigners ? "فرستنده و امضاکنندگان" : "فرستنده"
            : HasPrimary ? HasSigners ? "گیرندگان اصلی و امضاکنندگان" : "گیرندگان اصلی" : "امضاکنندگان";
        public string CaptionPrefix => HasAuthor ? HasSigners ? People.Length == 1 ? "فرستنده و امضاکننده" : "فرستنده و امضاکنندگان" : "فرستنده"
            : HasPrimary ? HasSigners ? People.Length == 1 ? "گیرنده و امضاکننده" : "گیرندگان و امضاکنندگان"
                : People.Length == 1 ? "گیرندهٔ داخلی" : "گیرندگان داخلی"
            : People.Length == 1 ? "امضاکننده" : "امضاکنندگان";
    }

    public static Group Create(OutgoingLetterListItemDto letter, bool sent, int currentLoginUserId)
    {
        static LetterRecipientAvatarDto[] Valid(IEnumerable<LetterRecipientAvatarDto>? people) =>
            (people ?? Array.Empty<LetterRecipientAvatarDto>()).Where(person => person is not null && person.UserId > 0)
                .GroupBy(person => person.UserId)
                .Select(group => group.FirstOrDefault(person => !string.IsNullOrWhiteSpace(person.FullName)) ?? group.First()).ToArray();

        var signers = Valid(letter.SignerAvatars);
        var isSelfSigner = currentLoginUserId > 0 && signers.Any(person => person.UserId == currentLoginUserId);
        // Count distinct assigned users, not raw signature rows or completed signatures.
        // Missing metadata never licenses guessing a signer from a name/count/sender.
        var hideSelf = isSelfSigner && signers.Length == 1;
        var prioritySelf = isSelfSigner && signers.Length > 1;
        var primary = sent ? Valid(letter.PrimaryRecipients) : Array.Empty<LetterRecipientAvatarDto>();
        var author = !sent && letter.SenderUserId > 0
            ? new[] { new LetterRecipientAvatarDto { UserId = letter.SenderUserId, FullName = letter.Sender } }
            : Array.Empty<LetterRecipientAvatarDto>();
        if (hideSelf)
        {
            primary = primary.Where(person => person.UserId != currentLoginUserId).ToArray();
            author = author.Where(person => person.UserId != currentLoginUserId).ToArray();
            signers = Array.Empty<LetterRecipientAvatarDto>();
        }
        var basePeople = primary.Concat(author).ToArray();
        var primaryIds = primary.Select(person => person.UserId).ToHashSet();
        var signerIds = signers.Select(person => person.UserId).ToHashSet();
        var authorIds = author.Select(person => person.UserId).ToHashSet();
        var identities = basePeople.Concat(signers).GroupBy(person => person.UserId)
            .ToDictionary(group => group.Key, group => group.FirstOrDefault(person => !string.IsNullOrWhiteSpace(person.FullName)) ?? group.First());
        var people = new List<LetterRecipientAvatarDto>();
        var seen = new HashSet<int>();
        void Add(LetterRecipientAvatarDto person)
        {
            if (seen.Add(person.UserId)) people.Add(identities[person.UserId]);
        }
        // Reserve visible slots for self, a primary recipient/author and another
        // signer. Self must not disappear behind the three-photo overflow counter.
        if (prioritySelf)
        {
            Add(signers.First(person => person.UserId == currentLoginUserId));
            if (basePeople.Length > 0) Add(basePeople[0]);
            Add(signers.First(person => person.UserId != currentLoginUserId));
        }
        for (var index = 0; index < Math.Max(basePeople.Length, signers.Length); index++)
        {
            if (index < basePeople.Length) Add(basePeople[index]);
            if (index < signers.Length) Add(signers[index]);
        }
        var roles = people.ToDictionary(person => person.UserId, person => string.Join(" و ",
            new[] { authorIds.Contains(person.UserId) ? "فرستنده" : null,
                primaryIds.Contains(person.UserId) ? "گیرندهٔ اصلی" : null,
                signerIds.Contains(person.UserId) ? "امضاکننده" : null }.Where(role => role is not null)));
        return new(people.ToArray(), roles, primary.Length > 0, signers.Length > 0, author.Length > 0, hideSelf);
    }
}
