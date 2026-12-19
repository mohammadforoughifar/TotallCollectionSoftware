using System.Data;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Db = Inventory.Api.Data;

namespace Inventory.Api.Services;

public partial class InventoryService
{
    private static ScrapDraftDto MapScrapDraft(Db.ScrapDraft draft) => new()
    {
        Id = draft.Id, WarehouseId = draft.WarehouseId, Date = draft.Date,
        Description = draft.Description, CreatedAt = draft.CreatedAt, Version = draft.Version, PostedTransactionId = draft.PostedTransactionId,
        Lines = draft.Lines.OrderBy(l => l.Id).Select(l => new ScrapDraftLineInput
        {
            ProductId = l.ProductId, Quantity = l.Quantity, ReasonId = l.ReasonId
        }).ToList()
    };

    private async Task EnrichScrapDraftsAsync(IEnumerable<ScrapDraftDto> drafts)
    {
        var lines = drafts.SelectMany(d => d.Lines).ToList();
        var productIds = lines.Select(l => l.ProductId).Distinct().ToList();
        var reasonIds = lines.Select(l => l.ReasonId).Distinct().ToList();
        var products = await _db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
        var reasons = await _db.ScrapReasons.AsNoTracking().Where(r => reasonIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name);
        foreach (var line in lines)
        {
            line.ProductName = products.GetValueOrDefault(line.ProductId);
            line.ReasonName = reasons.GetValueOrDefault(line.ReasonId);
        }
    }

    public async Task<ScrapDraftDto?> GetScrapDraftAsync(int id)
    {
        var draft = await _db.ScrapDrafts.AsNoTracking().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id);
        if (draft is null) return null;
        var result = MapScrapDraft(draft);
        await EnrichScrapDraftsAsync(new[] { result });
        return result;
    }

    public async Task<PagedResult<ScrapDraftDto>> GetScrapDraftsAsync(int page, int pageSize)
    {
        pageSize = Math.Clamp(pageSize, 1, 100);
        page = Math.Clamp(page, 1, int.MaxValue / pageSize);
        var query = _db.ScrapDrafts.AsNoTracking().Where(d => d.PostedTransactionId == null);
        var count = await query.CountAsync();
        var drafts = await query.Include(d => d.Lines).OrderByDescending(d => d.Date).ThenByDescending(d => d.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var items = drafts.Select(MapScrapDraft).ToList();
        await EnrichScrapDraftsAsync(items);
        return new() { Items = items, TotalCount = count, Page = page, PageSize = pageSize };
    }

    public async Task<ScrapDraftDto> SaveScrapDraftAsync(int? id, ScrapDraftInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Date == default || input.Date.Date >= DateTime.MaxValue.Date || input.WarehouseId <= 0 ||
            input.Description?.Length > 300 || input.Lines is null || input.Lines.Count is < 1 or > 100 ||
            input.Lines.Any(l => l is null || l.ProductId <= 0 || l.ReasonId <= 0 || l.Quantity <= 0 ||
                l.Quantity > ShopInvoiceAmounts.MaximumQuantity || l.Quantity != decimal.Round(l.Quantity, 2)))
            throw new InvalidOperationException("اطلاعات پیش‌نویس ضایعات معتبر نیست.");

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var warehouse = await _db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == input.WarehouseId && w.IsActive)
                ?? throw new InvalidOperationException("انبار فعال یافت نشد.");
            var productIds = input.Lines.Select(l => l.ProductId).Distinct().ToList();
            var products = await _db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id) && p.IsActive && !p.IsService)
                .ToDictionaryAsync(p => p.Id);
            if (products.Count != productIds.Count || products.Values.Any(p => p.WarehouseId is > 0 && p.WarehouseId != warehouse.Id))
                throw new InvalidOperationException("کالای انباری فعال متعلق به انبار انتخاب‌شده یافت نشد.");
            var reasonIds = input.Lines.Select(l => l.ReasonId).Distinct().ToList();
            if (await _db.ScrapReasons.CountAsync(r => reasonIds.Contains(r.Id)) != reasonIds.Count)
                throw new InvalidOperationException("علت ضایعات یافت نشد.");
            var validation = new OrderCommand { WarehouseId = warehouse.Id,
                Lines = input.Lines.Select(l => new OrderLineInput { ProductId = l.ProductId, Quantity = l.Quantity, Price = 0 }).ToList() };
            await ValidateShopLineRulesAsync(validation, products);

            Db.ScrapDraft draft;
            if (id.HasValue)
            {
                draft = await _db.ScrapDrafts.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id.Value)
                    ?? throw new InvalidOperationException("پیش‌نویس یافت نشد.");
                if (draft.PostedTransactionId.HasValue)
                    throw new InvalidOperationException("سند تأییدشده قابل ویرایش نیست.");
                if (string.IsNullOrEmpty(input.Version) || input.Version != draft.Version)
                    throw new InvalidOperationException("پیش‌نویس تغییر کرده است؛ اطلاعات را دوباره دریافت کنید.");
                _db.ScrapDraftLines.RemoveRange(draft.Lines);
                draft.Lines.Clear();
            }
            else
            {
                draft = new Db.ScrapDraft();
                _db.ScrapDrafts.Add(draft);
            }
            draft.Date = input.Date.Date;
            draft.WarehouseId = warehouse.Id;
            draft.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
            draft.Version = Guid.NewGuid().ToString("N");
            draft.Lines = input.Lines.Select(l => new Db.ScrapDraftLine
            {
                ProductId = l.ProductId, Quantity = l.Quantity, ReasonId = l.ReasonId
            }).ToList();
            // This writes only draft tables. Availability and cost are checked on confirmation,
            // not while the user is editing an unposted document.
            await _db.SaveChangesAsync();
            var result = MapScrapDraft(draft);
            await EnrichScrapDraftsAsync(new[] { result });
            await tx.CommitAsync();
            return result;
        }
        catch
        {
            try { await tx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<ConfirmScrapDraftResult> ConfirmScrapDraftAsync(int id, ConfirmScrapDraftInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.OperationId == Guid.Empty || string.IsNullOrWhiteSpace(input.Version))
            throw new InvalidOperationException("شناسه عملیات و نسخه پیش‌نویس الزامی است.");
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var draft = await _db.ScrapDrafts.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id)
                ?? throw new InvalidOperationException("پیش‌نویس یافت نشد.");
            if (draft.PostedTransactionId.HasValue)
            {
                if (draft.ConfirmationId != input.OperationId)
                    throw new InvalidOperationException("این پیش‌نویس قبلاً تأیید شده است.");
                var existing = await _db.Transactions.AsNoTracking().FirstAsync(t => t.Id == draft.PostedTransactionId.Value);
                await tx.CommitAsync();
                return new() { TransactionId = existing.Id, Number = existing.Number };
            }
            if (draft.Version != input.Version)
                throw new InvalidOperationException("پیش‌نویس تغییر کرده است؛ اطلاعات را دوباره دریافت کنید.");
            if (draft.Lines.Count is < 1 or > 100 || draft.Lines.Any(l => l.Quantity <= 0 ||
                l.Quantity > ShopInvoiceAmounts.MaximumQuantity || l.Quantity != decimal.Round(l.Quantity, 2)))
                throw new InvalidOperationException("اقلام پیش‌نویس معتبر نیست.");
            var warehouse = await _db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == draft.WarehouseId && w.IsActive)
                ?? throw new InvalidOperationException("انبار فعال یافت نشد.");
            var productIds = draft.Lines.Select(l => l.ProductId).Distinct().ToList();
            var products = await _db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id) && p.IsActive && !p.IsService)
                .ToDictionaryAsync(p => p.Id);
            if (products.Count != productIds.Count || products.Values.Any(p => p.WarehouseId is > 0 && p.WarehouseId != warehouse.Id))
                throw new InvalidOperationException("کالای انباری فعال متعلق به انبار انتخاب‌شده یافت نشد.");
            var reasonIds = draft.Lines.Select(l => l.ReasonId).Distinct().ToList();
            var reasons = await _db.ScrapReasons.AsNoTracking().Where(r => reasonIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name);
            if (reasons.Count != reasonIds.Count) throw new InvalidOperationException("علت ضایعات یافت نشد.");
            await ValidateShopLineRulesAsync(new OrderCommand { WarehouseId = warehouse.Id,
                Lines = draft.Lines.Select(l => new OrderLineInput { ProductId = l.ProductId, Quantity = l.Quantity, Price = 0 }).ToList() }, products);
            var available = await GetSellableQuantitiesAsync(draft.Date, warehouse.Id, productIds);
            foreach (var group in draft.Lines.GroupBy(l => l.ProductId))
                if (group.Sum(l => l.Quantity) > available.GetValueOrDefault((warehouse.Id, group.Key)))
                    throw new InvalidOperationException("موجودی قابل برداشت کالا در تاریخ سند کافی نیست.");
            var now = DateTime.Now;
            if (await _db.Transactions.AnyAsync(t => t.WarehouseId == warehouse.Id && t.Date > now && t.Lines.Any(l => productIds.Contains(l.ProductId))) ||
                await _db.InvLedger.AnyAsync(l => l.WarehouseId == warehouse.Id && productIds.Contains(l.ProductId) && l.Date > now))
                throw new InvalidOperationException("برای کالا گردش آینده ثبت شده است؛ تأیید ضایعات نیازمند بررسی بهای موجودی است.");

            var movement = new Db.Transaction { Type = TransactionType.Scrap, Date = draft.Date, WarehouseId = warehouse.Id,
                Number = "SCR-TEMP-" + Guid.NewGuid().ToString("N")[..20], Description = draft.Description,
                Lines = draft.Lines.OrderBy(l => l.Id).Select(l => new Db.TransactionLine
                { ProductId = l.ProductId, Quantity = l.Quantity, Price = 0, Description = reasons[l.ReasonId] }).ToList() };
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
                            throw new InvalidOperationException("بهای تاریخی کالا قابل تعیین نیست؛ تأیید ضایعات متوقف شد.");
                        line.UnitCostSnapshot = decimal.Round(cost, 2);
                    }
                }
                else
                {
                    var history = await _db.Transactions.AsNoTracking().Include(t => t.Lines)
                        .Where(t => t.WarehouseId == warehouse.Id && t.Lines.Any(l => l.ProductId == group.Key))
                        .OrderBy(t => t.Date).ThenBy(t => t.Id).ToListAsync();
                    var index = history.FindIndex(t => t.Id == movement.Id);
                    if (index < 0) throw new InvalidOperationException("بهای تاریخی کالا قابل تعیین نیست.");
                    history = history.Take(index + 1).ToList();
                    var reliable = ReliableSaleCostLines(history, movement.Id, group.Key);
                    var costs = ComputeSaleCosts(history, group.Key, method, products[group.Key].PurchasePrice);
                    foreach (var line in group)
                    {
                        if (!reliable.Contains(line.Id) || !costs.TryGetValue(line.Id, out var cost) || cost < 0 || cost > 9999999999999999.99m)
                            throw new InvalidOperationException("بهای تاریخی کالا قابل تعیین نیست؛ تأیید ضایعات متوقف شد.");
                        line.UnitCostSnapshot = decimal.Round(cost, 2);
                    }
                }
                await RecalcStockAsync(warehouse.Id, group.Key);
            }
            draft.PostedTransactionId = movement.Id;
            draft.ConfirmationId = input.OperationId;
            draft.Version = Guid.NewGuid().ToString("N");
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

    public async Task DeleteScrapDraftAsync(int id, string version)
    {
        var draft = await _db.ScrapDrafts.FirstOrDefaultAsync(d => d.Id == id)
            ?? throw new InvalidOperationException("پیش‌نویس یافت نشد.");
        if (draft.PostedTransactionId.HasValue)
            throw new InvalidOperationException("سند تأییدشده قابل حذف نیست.");
        if (string.IsNullOrEmpty(version) || version != draft.Version)
            throw new InvalidOperationException("پیش‌نویس تغییر کرده است؛ اطلاعات را دوباره دریافت کنید.");
        _db.ScrapDrafts.Remove(draft);
        await _db.SaveChangesAsync();
    }
}
