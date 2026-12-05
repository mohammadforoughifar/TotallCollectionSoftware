using Inventory.Api.Data;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Office;

/// <summary>
/// One small read for the already-authorized, paged sent letters. Never fetch a
/// detail/body per row, or include later referrals/CC recipients in the avatar set.
/// </summary>
public static class InternalSentRecipientReader
{
    public static async Task PopulateAsync(IQueryable<Erja> erjas, IReadOnlyList<InnerLetterListItemDto> items)
    {
        if (items.Count == 0) return;
        var letterIds = items.Select(item => item.LetterId).Distinct().ToArray();
        var recipients = await erjas.AsNoTracking()
            .Where(e => letterIds.Contains(e.SourceId) && !e.IsDelete
                && e.ParentErjaId == null && e.Type == "گیرنده" && e.ReciverUserId > 0)
            .OrderBy(e => e.ErjaId)
            .Select(e => new
            {
                LetterId = e.SourceId,
                UserId = e.ReciverUserId,
                FullName = e.UserReciver == null ? "کاربر نامشخص"
                    : string.IsNullOrEmpty(e.UserReciver.FirstName + e.UserReciver.LastName)
                        ? e.UserReciver.Username
                        : (e.UserReciver.FirstName + " " + e.UserReciver.LastName).Trim()
            })
            .ToListAsync();

        var byLetter = recipients.ToLookup(recipient => recipient.LetterId);
        foreach (var item in items)
        {
            item.PrimaryRecipients = byLetter[item.LetterId]
                .GroupBy(recipient => recipient.UserId)
                .Select(group => group.First())
                .Select(recipient => new LetterRecipientAvatarDto
                {
                    UserId = recipient.UserId,
                    FullName = recipient.FullName
                })
                .ToList();
        }
    }
}
