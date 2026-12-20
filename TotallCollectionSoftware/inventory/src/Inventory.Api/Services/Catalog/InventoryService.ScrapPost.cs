using System.Data;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Db = Inventory.Api.Data;

namespace Inventory.Api.Services;

public partial class InventoryService
{
    /// <summary>اعتبارسنجی و ثبت یک سند چندردیفی؛ ایجاد سند و کسر موجودی یک تراکنش واحد است.</summary>
    public async Task<ScrapPostResult> PostScrapAsync(ScrapPostInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.OperationId == Guid.Empty || input.WarehouseId <= 0 || input.Date == default ||
            input.Date.Date >= DateTime.MaxValue.Date || input.Description?.Length > 300 ||
            input.Lines is null || input.Lines.Count is < 1 or > 100 || input.Lines.Any(l => l is null ||
                l.ProductId <= 0 || l.ReasonId <= 0 || l.Quantity <= 0 ||
                l.Quantity > ShopInvoiceAmounts.MaximumQuantity || l.Quantity != decimal.Round(l.Quantity, 2)))
            throw new InvalidOperationException("اطلاعات سند ضایعات معتبر نیست.");

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var normalizedDescription = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
            var reasonIds = input.Lines.Select(l => l.ReasonId).Distinct().ToList();
            var reasons = await _db.ScrapReasons.AsNoTracking()
                .Where(r => reasonIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name);
            if (reasons.Count != reasonIds.Count)
                throw new InvalidOperationException("علت ضایعات یافت نشد.");

            var prior = await _db.Transactions.AsNoTracking().Include(t => t.Lines)
                .SingleOrDefaultAsync(t => t.ReturnOperationId == input.OperationId);
            if (prior is not null)
            {
                var expectedLines = input.Lines.Select(l => (l.ProductId, l.Quantity, Reason: reasons[l.ReasonId]))
                    .OrderBy(x => x.ProductId).ThenBy(x => x.Quantity).ThenBy(x => x.Reason, StringComparer.Ordinal).ToList();
                var actualLines = prior.Lines.Select(l => (l.ProductId, l.Quantity, Reason: l.Description ?? ""))
                    .OrderBy(x => x.ProductId).ThenBy(x => x.Quantity).ThenBy(x => x.Reason, StringComparer.Ordinal).ToList();
                if (prior.Type != TransactionType.Scrap || prior.WarehouseId != input.WarehouseId ||
                    prior.Date.Date != input.Date.Date || prior.Description != normalizedDescription ||
                    !actualLines.SequenceEqual(expectedLines))
                    throw new InvalidOperationException("شناسه ثبت قبلاً برای اطلاعات دیگری استفاده شده است.");
                await tx.CommitAsync();
                return new() { TransactionId = prior.Id, Number = prior.Number };
            }

            var warehouse = await _db.Warehouses.AsNoTracking()
                .FirstOrDefaultAsync(w => w.Id == input.WarehouseId && w.IsActive)
                ?? throw new InvalidOperationException("انبار فعال یافت نشد.");
            var productIds = input.Lines.Select(l => l.ProductId).Distinct().ToList();
            var products = await _db.Products.AsNoTracking()
                .Where(p => productIds.Contains(p.Id) && p.IsActive && !p.IsService)
                .ToDictionaryAsync(p => p.Id);
            if (products.Count != productIds.Count || products.Values.Any(p => p.WarehouseId is > 0 && p.WarehouseId != warehouse.Id))
                throw new InvalidOperationException("کالای انباری فعال متعلق به انبار انتخاب‌شده یافت نشد.");

            await ValidateShopLineRulesAsync(new OrderCommand { WarehouseId = warehouse.Id,
                Lines = input.Lines.Select(l => new OrderLineInput { ProductId = l.ProductId, Quantity = l.Quantity, Price = 0 }).ToList() }, products);

            // Check aggregate quantities per product against available stock on the document date.
            var available = await GetSellableQuantitiesAsync(input.Date, warehouse.Id, productIds);
            foreach (var group in input.Lines.GroupBy(l => l.ProductId))
                if (group.Sum(l => l.Quantity) > available.GetValueOrDefault((warehouse.Id, group.Key)))
                    throw new InvalidOperationException($"موجودی قابل برداشت «{products[group.Key].Name}» کافی نیست.");

            var now = DateTime.Now;
            if (await _db.Transactions.AnyAsync(t => t.WarehouseId == warehouse.Id && t.Date > now &&
                    t.Lines.Any(l => productIds.Contains(l.ProductId))) ||
                await _db.InvLedger.AnyAsync(l => l.WarehouseId == warehouse.Id && productIds.Contains(l.ProductId) && l.Date > now))
                throw new InvalidOperationException("برای کالا گردش آینده ثبت شده است؛ تاریخ سند را بررسی کنید.");

            var movement = new Db.Transaction
            {
                Type = TransactionType.Scrap,
                Date = input.Date.Date,
                Number = "SCR-TEMP-" + Guid.NewGuid().ToString("N")[..20],
                ReturnOperationId = input.OperationId,
                WarehouseId = warehouse.Id,
                Description = normalizedDescription,
                Lines = input.Lines.Select(l => new Db.TransactionLine
                {
                    ProductId = l.ProductId,
                    Quantity = l.Quantity,
                    Price = 0,
                    Description = reasons[l.ReasonId]
                }).ToList()
            };
            _db.Transactions.Add(movement);
            await _db.SaveChangesAsync();
            movement.Number = $"SCR-{movement.Id:000000}";

            var method = (await GetSettingsAsync()).CostingMethod;
            foreach (var group in movement.Lines.GroupBy(l => l.ProductId))
            {
                var mixedLedger = await _db.InvStocks.AnyAsync(s => s.WarehouseId == warehouse.Id && s.ProductId == group.Key) ||
                                  await _db.InvLedger.AnyAsync(l => l.WarehouseId == warehouse.Id && l.ProductId == group.Key);
                if (mixedLedger)
                {
                    foreach (var line in group)
                    {
                        var cost = await ComputeUnifiedShopCostAsync(movement, group.Key, line.Id, method, products[group.Key].PurchasePrice);
                        if (cost < 0 || cost > 9999999999999999.99m)
                            throw new InvalidOperationException("بهای تاریخی کالا قابل تعیین نیست؛ ثبت متوقف شد.");
                        line.UnitCostSnapshot = decimal.Round(cost, 2);
                    }
                }
                else
                {
                    var history = await _db.Transactions.AsNoTracking().Include(t => t.Lines)
                        .Where(t => t.WarehouseId == warehouse.Id && t.Lines.Any(l => l.ProductId == group.Key))
                        .OrderBy(t => t.Date).ThenBy(t => t.Id).ToListAsync();
                    var reliable = ReliableSaleCostLines(history, movement.Id, group.Key);
                    var costs = ComputeSaleCosts(history, group.Key, method, products[group.Key].PurchasePrice);
                    foreach (var line in group)
                    {
                        if (!reliable.Contains(line.Id) || !costs.TryGetValue(line.Id, out var cost) ||
                            cost < 0 || cost > 9999999999999999.99m)
                            throw new InvalidOperationException("بهای تاریخی کالا قابل تعیین نیست؛ ثبت متوقف شد.");
                        line.UnitCostSnapshot = decimal.Round(cost, 2);
                    }
                }
                await RecalcStockAsync(warehouse.Id, group.Key);
            }

            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return new() { TransactionId = movement.Id, Number = movement.Number };
        }
        catch
        {
            try { await tx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }
}
