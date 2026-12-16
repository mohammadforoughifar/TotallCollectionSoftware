using Inventory.Shared;
using Microsoft.EntityFrameworkCore;
using Db = Inventory.Api.Data;

namespace Inventory.Api.Services;

/// <summary>
/// ترتیب گردش انبار برای اسناد برگشتی که در نسخهٔ قبلی ساعتشان به 00:00 بریده شده است.
/// تاریخ مالی سند تغییر نمی‌کند؛ این کلید فقط بازپخش کاردکس و خواندن موجودی را اصلاح می‌کند.
/// </summary>
internal readonly record struct ShopStockChronology(DateTime SortDate, DateTime DisplayDate)
{
    public static ShopStockChronology Resolve(DateTime documentDate, DateTime createdAt, DateTime? sourceDate)
    {
        // A return cannot physically precede its source invoice. Old date-only validation
        // allowed exactly this on the same day because the return was stored at midnight.
        if (sourceDate is not DateTime sourceAt || documentDate >= sourceAt || documentDate.Date != sourceAt.Date)
            return new(documentDate, documentDate);

        // CreatedAt is the persisted registration time, not a newly fabricated clock.
        // Use it for display only when it agrees with the document day and source time.
        if (createdAt.Date == documentDate.Date && createdAt >= sourceAt)
            return new(createdAt, createdAt);

        // A server in another timezone cannot supply the user's wall clock. Keep the
        // original display value, but sort at the source instant; the larger return ID
        // then places the child immediately after its invoice and before later-timed rows.
        return new(sourceAt, documentDate);
    }

    /// <summary>
    /// مرتب‌سازی اسناد خوانده‌شده برای بازسازی Stocks با همان ترتیب کاردکس. کوئری‌های
    /// پیوند فقط وقتی اجرا می‌شوند که واقعاً سند برگشت قدیمیِ بدون ساعت در فهرست باشد.
    /// </summary>
    public static async Task<List<Db.Transaction>> OrderForReplayAsync(
        Db.AppDbContext db, IReadOnlyCollection<Db.Transaction> transactions)
    {
        var legacyCandidates = transactions.Where(t =>
            t.Date == t.Date.Date && t.Type is TransactionType.SaleReturn or TransactionType.PurchaseReturn or TransactionType.ScrapReturn).ToList();
        var sourceDates = new Dictionary<int, DateTime>();
        if (legacyCandidates.Count > 0)
        {
            var sourceIds = legacyCandidates.Where(t => t.ReturnOfOrderId.HasValue)
                .Select(t => t.ReturnOfOrderId!.Value).Distinct().ToList();
            if (sourceIds.Count > 0)
            {
                var sources = await db.Transactions.AsNoTracking().Where(t => sourceIds.Contains(t.Id))
                    .Select(t => new { t.Id, t.Date }).ToListAsync();
                var byId = sources.ToDictionary(t => t.Id, t => t.Date);
                foreach (var candidate in legacyCandidates)
                    if (candidate.ReturnOfOrderId is int sourceId && byId.TryGetValue(sourceId, out var sourceAt))
                        sourceDates[candidate.Id] = sourceAt;
            }

            var dedicatedIds = legacyCandidates.Where(t => t.Type == TransactionType.SaleReturn && !t.ReturnOfOrderId.HasValue)
                .Select(t => t.Id).ToList();
            if (dedicatedIds.Count > 0)
            {
                var charged = await db.SaleChequeReturns.AsNoTracking()
                    .Where(r => dedicatedIds.Contains(r.ReturnTransactionId))
                    .Select(r => new { r.ReturnTransactionId, r.SaleTransaction.Date }).ToListAsync();
                foreach (var r in charged) sourceDates[r.ReturnTransactionId] = r.Date;
                var cancelled = await db.SaleChequeCancellations.AsNoTracking()
                    .Where(c => c.ReturnTransactionId.HasValue && dedicatedIds.Contains(c.ReturnTransactionId.Value))
                    .Select(c => new { ReturnTransactionId = c.ReturnTransactionId!.Value, c.SaleTransaction.Date }).ToListAsync();
                foreach (var c in cancelled) sourceDates[c.ReturnTransactionId] = c.Date;
            }
        }

        return transactions.Select(t => new
            {
                Transaction = t,
                SortDate = sourceDates.TryGetValue(t.Id, out var sourceAt)
                    ? Resolve(t.Date, t.CreatedAt, sourceAt).SortDate : t.Date
            })
            .OrderBy(x => x.SortDate).ThenBy(x => x.Transaction.Id)
            .Select(x => x.Transaction).ToList();
    }
}
