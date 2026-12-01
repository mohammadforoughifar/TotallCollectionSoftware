using Inventory.Api.Data;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Office.Outgoing;

/// <summary>
/// One lightweight read for the already-authorized, paged sent letters. Keep
/// initial primary internal recipients and assigned signers in separate fields;
/// the UI merges identities without confusing the two roles. Never add external
/// destinations, action/CC recipients or later circulation to the primary set.
/// </summary>
public static class OutgoingSentRecipientReader
{
    public static async Task PopulateAsync(IQueryable<Erja> erjas, IQueryable<OutgoingLetterSigner> signers,
        IReadOnlyList<OutgoingLetterListItemDto> items)
    {
        if (items.Count == 0) return;
        var letterIds = items.Select(item => item.LetterId).Distinct().ToArray();
        var primary = erjas.AsNoTracking()
            .Where(e => letterIds.Contains(e.SourceId) && !e.IsDelete
                && e.ParentErjaId == null && e.Type == "گیرنده" && e.ReciverUserId > 0)
            .Select(e => new
            {
                LetterId = e.SourceId, UserId = e.ReciverUserId, IsSigner = false, SortOrder = 0, RowId = e.ErjaId,
                FirstName = e.UserReciver == null ? null : e.UserReciver.FirstName,
                LastName = e.UserReciver == null ? null : e.UserReciver.LastName,
                Username = e.UserReciver == null ? null : e.UserReciver.Username
            });
        var assignedSigners = signers.AsNoTracking()
            .Where(s => letterIds.Contains(s.SourceId) && !s.IsDelete && s.UserId > 0)
            .Select(s => new
            {
                LetterId = s.SourceId, UserId = s.UserId, IsSigner = true, SortOrder = s.Order, RowId = s.Id,
                FirstName = s.User == null ? null : s.User.FirstName,
                LastName = s.User == null ? null : s.User.LastName,
                Username = s.User == null ? null : s.User.Username
            });

        // UNION ALL preserves role membership; deduplication is by real login ID
        // within each role, not by name. Only scalar identity fields cross the wire.
        var people = await primary.Concat(assignedSigners)
            .OrderBy(person => person.IsSigner).ThenBy(person => person.SortOrder).ThenBy(person => person.RowId)
            .ToListAsync();
        var byLetter = people.ToLookup(person => person.LetterId);
        foreach (var item in items)
        {
            item.PrimaryRecipients = byLetter[item.LetterId].Where(person => !person.IsSigner)
                .DistinctBy(person => person.UserId)
                .Select(person => new LetterRecipientAvatarDto
                {
                    UserId = person.UserId, FullName = DisplayName(person.FirstName, person.LastName, person.Username)
                }).ToList();
            item.SignerAvatars = byLetter[item.LetterId].Where(person => person.IsSigner)
                .DistinctBy(person => person.UserId)
                .Select(person => new LetterRecipientAvatarDto
                {
                    UserId = person.UserId, FullName = DisplayName(person.FirstName, person.LastName, person.Username)
                }).ToList();
        }
    }

    /// <summary>Signer inbox: one page-bounded read, without unrelated primary-recipient data.</summary>
    public static async Task PopulateSignersAsync(IQueryable<OutgoingLetterSigner> signers,
        IReadOnlyList<OutgoingLetterListItemDto> items)
    {
        if (items.Count == 0) return;
        var letterIds = items.Select(item => item.LetterId).Distinct().ToArray();
        var people = await signers.AsNoTracking()
            .Where(s => letterIds.Contains(s.SourceId) && !s.IsDelete && s.UserId > 0)
            .OrderBy(s => s.Order).ThenBy(s => s.Id)
            .Select(s => new
            {
                LetterId = s.SourceId, s.UserId,
                FirstName = s.User == null ? null : s.User.FirstName,
                LastName = s.User == null ? null : s.User.LastName,
                Username = s.User == null ? null : s.User.Username
            }).ToListAsync();
        var byLetter = people.ToLookup(person => person.LetterId);
        foreach (var item in items)
            item.SignerAvatars = byLetter[item.LetterId].DistinctBy(person => person.UserId)
                .Select(person => new LetterRecipientAvatarDto
                {
                    UserId = person.UserId, FullName = DisplayName(person.FirstName, person.LastName, person.Username)
                }).ToList();
    }

    private static string DisplayName(string? firstName, string? lastName, string? username)
    {
        var name = ((firstName ?? "") + " " + (lastName ?? "")).Trim();
        return !string.IsNullOrWhiteSpace(name) ? name
            : !string.IsNullOrWhiteSpace(username) ? username : "کاربر نامشخص";
    }
}
