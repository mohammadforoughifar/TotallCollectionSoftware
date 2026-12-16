using System.Data;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Db = Inventory.Api.Data;

namespace Inventory.Api.Services;

public sealed class ScrapReturnRejectedException : InvalidOperationException
{
    public ScrapReturnRejectedException(string message) : base(message) { }
}

public partial class InventoryService
{
    /// <summary>برگشت مستقل ضایعات با مقدار باقی‌مانده و بهای تاریخی سطر مبدأ.</summary>
    public async Task<ScrapReturnResult> ReturnScrapAsync(int id, ScrapReturnInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.OperationId == Guid.Empty || input.Date == default || input.Date.Date > DateTime.Today ||
            input.Lines is null || input.Lines.Count is < 1 or > 100 || input.Lines.Any(l => l is null ||
                l.OriginalLineId <= 0 || l.Quantity <= 0 || l.Quantity > ShopInvoiceAmounts.MaximumQuantity || l.Quantity != decimal.Round(l.Quantity, 2)) ||
            input.Lines.Select(l => l.OriginalLineId).Distinct().Count() != input.Lines.Count)
            throw new ScrapReturnRejectedException("اطلاعات برگشت ضایعات معتبر نیست.");

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var prior = await _db.Transactions.AsNoTracking().Include(t => t.Lines)
                .SingleOrDefaultAsync(t => t.ReturnOperationId == input.OperationId);
            if (prior is not null)
            {
                if (prior.Type != TransactionType.ScrapReturn || prior.ReturnOfOrderId != id || prior.Date.Date != input.Date.Date ||
                    prior.Lines.Any(l => !l.ReturnOfLineId.HasValue) ||
                    !prior.Lines.Select(l => (l.ReturnOfLineId!.Value, l.Quantity)).OrderBy(x => x.Item1)
                        .SequenceEqual(input.Lines.Select(l => (l.OriginalLineId, l.Quantity)).OrderBy(x => x.Item1)))
                    throw new ScrapReturnRejectedException("این شناسه قبلاً برای عملیات دیگری استفاده شده است.");
                await tx.CommitAsync();
                return new() { Id = prior.Id, Number = prior.Number, Date = prior.Date };
            }
            var source = await _db.Transactions.AsNoTracking().Include(t => t.Lines)
                .FirstOrDefaultAsync(t => t.Id == id && t.Type == TransactionType.Scrap)
                ?? throw new ScrapReturnRejectedException("سند ضایعات مبدأ یافت نشد.");
            if (_db.ActiveCompanyId == 0 || source.Lines.Any(l => l.CompanyId != source.CompanyId) ||
                !await _db.Warehouses.AnyAsync(w => w.Id == source.WarehouseId && w.CompanyId == source.CompanyId))
                throw new ScrapReturnRejectedException("سند ضایعات متعلق به شرکت جاری نیست.");
            var returnDate = input.Date.Date == DateTime.Today ? DateTime.Now : input.Date.Date;
            if (returnDate < source.Date) throw new ScrapReturnRejectedException("تاریخ برگشت نمی‌تواند پیش از سند ضایعات باشد.");
            var sourceLines = source.Lines.ToDictionary(l => l.Id);
            if (input.Lines.Any(l => !sourceLines.ContainsKey(l.OriginalLineId)))
                throw new ScrapReturnRejectedException("ردیف برگشتی متعلق به سند مبدأ نیست.");
            var productIds = input.Lines.Select(l => sourceLines[l.OriginalLineId].ProductId).Distinct().ToList();
            var products = await _db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            if (products.Count != productIds.Count || products.Values.Any(p => p.CompanyId != source.CompanyId || p.IsService))
                throw new ScrapReturnRejectedException("کالای مبدأ در شرکت جاری یافت نشد.");
            if (await _db.InvStocks.AnyAsync(s => s.WarehouseId == source.WarehouseId && productIds.Contains(s.ProductId)) ||
                await _db.InvLedger.AnyAsync(l => l.WarehouseId == source.WarehouseId && productIds.Contains(l.ProductId)))
                throw new ScrapReturnRejectedException("برگشت کالای دارای گردش انبارداری مستقل هنوز پشتیبانی نمی‌شود.");
            var oldReturns = await _db.Transactions.AsNoTracking().Where(t => t.Type == TransactionType.ScrapReturn && t.ReturnOfOrderId == id)
                .Include(t => t.Lines).ToListAsync();
            if (oldReturns.Any(t => t.CompanyId != source.CompanyId || t.WarehouseId != source.WarehouseId || t.Date > returnDate ||
                t.Lines.Any(l => l.CompanyId != source.CompanyId || !l.ReturnOfLineId.HasValue || !sourceLines.ContainsKey(l.ReturnOfLineId.Value))))
                throw new ScrapReturnRejectedException("سابقه یا تاریخ برگشت معتبر نیست.");
            // Replaying older receipts ahead of later priced movements can silently alter
            // their cost layers. Refuse that case until a full historical revaluation exists.
            if (await _db.Transactions.AnyAsync(t => t.WarehouseId == source.WarehouseId && t.Date > returnDate &&
                    t.Lines.Any(l => productIds.Contains(l.ProductId))) ||
                await _db.InvLedger.AnyAsync(l => l.WarehouseId == source.WarehouseId && productIds.Contains(l.ProductId) && l.Date > returnDate))
                throw new ScrapReturnRejectedException("برای کالا گردش بعد از تاریخ برگشت وجود دارد؛ تاریخ جدیدتری انتخاب کنید.");
            var returned = oldReturns.SelectMany(t => t.Lines).GroupBy(l => l.ReturnOfLineId!.Value)
                .ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
            foreach (var line in input.Lines)
            {
                var original = sourceLines[line.OriginalLineId];
                if (original.UnitCostSnapshot is not decimal cost || cost < 0 || line.Quantity > original.Quantity - returned.GetValueOrDefault(original.Id))
                    throw new ScrapReturnRejectedException("مقدار برگشت از مانده مجاز بیشتر است یا بهای تاریخی سطر وجود ندارد.");
                try { _ = checked(line.Quantity * cost); }
                catch (OverflowException) { throw new ScrapReturnRejectedException("ارزش برگشت خارج از محدوده قابل محاسبه است."); }
            }
            try
            {
                await ValidateShopLineRulesAsync(new OrderCommand { WarehouseId = source.WarehouseId,
                    Lines = input.Lines.Select(l => new OrderLineInput { ProductId = sourceLines[l.OriginalLineId].ProductId, Quantity = l.Quantity, Price = 0 }).ToList() }, products);
            }
            catch (InvalidOperationException ex) { throw new ScrapReturnRejectedException(ex.Message); }
            var movement = new Db.Transaction { CompanyId = source.CompanyId, Type = TransactionType.ScrapReturn,
                ReturnOfOrderId = source.Id, ReturnOperationId = input.OperationId, WarehouseId = source.WarehouseId,
                Date = returnDate, Number = "SCRR-TEMP-" + Guid.NewGuid().ToString("N")[..18],
                Description = $"برگشت ضایعات — سند {source.Number}",
                Lines = input.Lines.Select(l => new Db.TransactionLine { ProductId = sourceLines[l.OriginalLineId].ProductId,
                    ReturnOfLineId = l.OriginalLineId, Quantity = l.Quantity, Price = 0,
                    UnitCostSnapshot = sourceLines[l.OriginalLineId].UnitCostSnapshot,
                    Description = sourceLines[l.OriginalLineId].Description }).ToList() };
            _db.Transactions.Add(movement);
            await _db.SaveChangesAsync();
            movement.Number = $"SCRR-{movement.Id:000000}";
            foreach (var productId in productIds) await RecalcStockAsync(source.WarehouseId, productId);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return new() { Id = movement.Id, Number = movement.Number, Date = movement.Date };
        }
        catch
        {
            try { await tx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }
}
