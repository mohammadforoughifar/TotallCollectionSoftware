using System.Data;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Db = Inventory.Api.Data;

namespace Inventory.Api.Services;

public partial class InventoryService
{
    private sealed record UnifiedShopCostRow(DateTime Date, long DocumentId, int LineId, int Source,
        SaleCostMove Move, bool IsTarget, string Number);

    /// <summary>محاسبهٔ بهای گردش فروشگاهی از تاریخچهٔ مشترک فروشگاه و کاردکس انبارداری.</summary>
    private async Task<decimal> ComputeUnifiedShopCostAsync(Db.Transaction target, int productId, int targetLineId, string method, decimal defaultCost)
    {
        var transactions = await _db.Transactions.AsNoTracking().Include(t => t.Lines)
            .Where(t => t.WarehouseId == target.WarehouseId && t.Date <= target.Date && t.Lines.Any(l => l.ProductId == productId))
            .ToListAsync();
        var rows = new List<UnifiedShopCostRow>();
        foreach (var txn in transactions)
            foreach (var line in txn.Lines.Where(l => l.ProductId == productId).OrderBy(l => l.Id))
                rows.Add(new(txn.Date, txn.Id, line.Id, 1,
                    new SaleCostMove(line.Id, txn.Type, line.Quantity, line.Price, line.UnitCostSnapshot, line.NonStockReturn),
                    txn.Id == target.Id && line.Id == targetLineId, txn.Number));

        var ledger = await _db.InvLedger.AsNoTracking().Where(l => l.WarehouseId == target.WarehouseId &&
            l.ProductId == productId && l.Date <= target.Date).OrderBy(l => l.Date).ThenBy(l => l.DocId).ThenBy(l => l.Seq).ToListAsync();
        foreach (var entry in ledger)
        {
            if (entry.QtyIn > 0)
                rows.Add(new(entry.Date, entry.DocId, entry.DocLineId, 0,
                    new SaleCostMove(entry.DocLineId, TransactionType.Purchase, entry.QtyIn, entry.UnitCost), false, entry.Number));
            if (entry.QtyOut > 0)
                rows.Add(new(entry.Date, entry.DocId, entry.DocLineId, 0,
                    new SaleCostMove(entry.DocLineId, TransactionType.Scrap, entry.QtyOut, 0), false, entry.Number));
        }

        var ordered = rows.OrderBy(r => r.Date).ThenBy(r => r.DocumentId).ThenBy(r => r.LineId).ThenBy(r => r.Source).ToList();
        var targetIndex = ordered.FindIndex(r => r.IsTarget);
        if (targetIndex < 0)
            throw new InvalidOperationException("بهای تاریخی کالا قابل تعیین نیست؛ ثبت گردش متوقف شد.");
        ordered = ordered.Take(targetIndex + 1).ToList();
        var moves = new List<SaleCostMove>(ordered.Count);
        var targetMoveIds = new List<int>();
        for (var i = 0; i < ordered.Count; i++)
        {
            var id = i + 1;
            var row = ordered[i];
            moves.Add(row.Move with { LineId = id });
            if (row.IsTarget) targetMoveIds.Add(id);
        }
        if (targetMoveIds.Count != 1)
            throw new InvalidOperationException("بهای تاریخی کالا قابل تعیین نیست؛ ثبت گردش متوقف شد.");
        var reliable = true;
        var available = 0m;
        var hasMovement = false;
        foreach (var row in ordered)
        {
            var move = row.Move;
            if (move.Quantity <= 0) reliable = false;
            switch (move.Type)
            {
                case TransactionType.Purchase:
                    if (move.Price < 0) reliable = false;
                    available += move.Quantity;
                    break;
                case TransactionType.SaleReturn:
                case TransactionType.ScrapReturn:
                    if (!move.UnitCostSnapshot.HasValue || move.UnitCostSnapshot.Value < 0) reliable = false;
                    available += move.Quantity;
                    break;
                case TransactionType.Sale:
                case TransactionType.PurchaseReturn:
                case TransactionType.WarrantyOut:
                case TransactionType.Scrap:
                    if (move.Quantity > available) reliable = false;
                    available -= move.Quantity;
                    break;
                case TransactionType.Initial:
                    if (hasMovement || move.Price <= 0) reliable = false;
                    available = move.Quantity;
                    break;
                default:
                    reliable = false;
                    available = move.Quantity;
                    break;
            }
            hasMovement = true;
        }
        if (!reliable)
            throw new InvalidOperationException("بهای تاریخی کاردکس برای کالا قابل احراز نیست؛ ثبت گردش متوقف شد.");
        var estimate = SaleCostLayers.Compute(moves, targetMoveIds, method, defaultCost)[targetMoveIds[0]];
        if (estimate.IsEstimated)
            throw new InvalidOperationException("بهای تاریخی کاردکس برای کالا قابل احراز نیست؛ ثبت گردش متوقف شد.");
        return estimate.UnitCost;
    }

    private async Task<List<SaleCostHistoryMove>> GetUnifiedSaleCostMovesAsync(int productId, int warehouseId, DateTime endExclusive)
    {
        var rows = new List<UnifiedShopCostRow>();
        var transactions = await _db.Transactions.AsNoTracking().Include(t => t.Lines)
            .Where(t => t.WarehouseId == warehouseId && t.Date < endExclusive && t.Lines.Any(l => l.ProductId == productId))
            .ToListAsync();
        foreach (var txn in transactions)
            foreach (var line in txn.Lines.Where(l => l.ProductId == productId).OrderBy(l => l.Id))
                rows.Add(new(txn.Date, txn.Id, line.Id, 1,
                    new SaleCostMove(line.Id, txn.Type, line.Quantity, line.Price, line.UnitCostSnapshot, line.NonStockReturn), false, txn.Number));
        var ledger = await _db.InvLedger.AsNoTracking().Where(l => l.WarehouseId == warehouseId &&
            l.ProductId == productId && l.Date < endExclusive).OrderBy(l => l.Date).ThenBy(l => l.DocId).ThenBy(l => l.Seq).ToListAsync();
        foreach (var entry in ledger)
        {
            if (entry.QtyIn > 0)
                rows.Add(new(entry.Date, entry.DocId, entry.DocLineId, 0,
                    new SaleCostMove(entry.DocLineId, TransactionType.Purchase, entry.QtyIn, entry.UnitCost), false, entry.Number));
            if (entry.QtyOut > 0)
                rows.Add(new(entry.Date, entry.DocId, entry.DocLineId, 0,
                    new SaleCostMove(entry.DocLineId, TransactionType.Sale, entry.QtyOut, 0), false, entry.Number));
        }
        var ordered = rows.OrderBy(r => r.Date).ThenBy(r => r.DocumentId).ThenBy(r => r.LineId).ThenBy(r => r.Source).ToList();
        return ordered.Select((row, index) => new SaleCostHistoryMove
        {
            LineId = index + 1, Type = row.Move.Type, Date = row.Date, Number = row.Number,
            Quantity = row.Move.Quantity, Price = row.Move.Price, UnitCostSnapshot = row.Move.UnitCostSnapshot,
            NonStockReturn = row.Move.NonStockReturn
        }).ToList();
    }

    public async Task<ScrapDocument> CreateScrapAsync(ScrapCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        // هر تاریخی معتبر است؛ موجودی قابل برداشت در تاریخ سند (با رزرو گردش‌های بعدی)
        // بررسی می‌شود و بهای خروج از تاریخچهٔ لایه‌ها تا جایگاه همین سند محاسبه می‌شود.
        if (command.Date == default || command.Date.Date >= DateTime.MaxValue.Date)
            throw new InvalidOperationException("تاریخ سند ضایعات معتبر نیست.");
        if (command.WarehouseId <= 0 || command.ProductId <= 0 || command.Quantity <= 0 ||
            command.Quantity > ShopInvoiceAmounts.MaximumQuantity || command.Quantity != decimal.Round(command.Quantity, 2) || command.Description?.Length > 300)
            throw new InvalidOperationException("مشخصات سند ضایعات معتبر نیست.");
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == command.WarehouseId && w.IsActive)
                ?? throw new InvalidOperationException("انبار فعال یافت نشد.");
            var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == command.ProductId && p.IsActive && !p.IsService)
                ?? throw new InvalidOperationException("کالای انباری فعال یافت نشد.");
            if (product.WarehouseId is > 0 && product.WarehouseId != warehouse.Id)
                throw new InvalidOperationException("کالا متعلق به انبار انتخاب‌شده نیست.");
            string? reason = null;
            if (command.ReasonId.HasValue)
            {
                reason = await _db.ScrapReasons.AsNoTracking().Where(r => r.Id == command.ReasonId.Value)
                    .Select(r => r.Name).FirstOrDefaultAsync()
                    ?? throw new InvalidOperationException("علت ضایعات یافت نشد.");
            }
            var line = new OrderLineInput { ProductId = product.Id, Quantity = command.Quantity, Price = 0 };
            var validation = new OrderCommand { WarehouseId = warehouse.Id, Lines = new() { line } };
            await ValidateShopLineRulesAsync(validation, new Dictionary<int, Db.Product> { [product.Id] = product });
            // Backdated output must remain available at every later point, even when negative stock is enabled.
            var available = await GetSellableQuantitiesAsync(command.Date, warehouse.Id, new[] { product.Id });
            if (command.Quantity > available.GetValueOrDefault((warehouse.Id, product.Id)))
                throw new InvalidOperationException("موجودی قابل برداشت کالا در تاریخ سند کافی نیست.");
            var now = DateTime.Now;
            if (await _db.Transactions.AnyAsync(t => t.WarehouseId == warehouse.Id && t.Date > now && t.Lines.Any(l => l.ProductId == product.Id)) ||
                await _db.InvLedger.AnyAsync(l => l.WarehouseId == warehouse.Id && l.ProductId == product.Id && l.Date > now))
                throw new InvalidOperationException("برای کالا گردش آینده ثبت شده است؛ ثبت ضایعات نیازمند بررسی بهای موجودی است.");
            var movement = new Db.Transaction { Type = TransactionType.Scrap, Date = command.Date.Date,
                Number = "SCR-TEMP-" + Guid.NewGuid().ToString("N")[..20], WarehouseId = warehouse.Id,
                Description = string.IsNullOrWhiteSpace(command.Description) ? null : command.Description.Trim(),
                Lines = new() { new Db.TransactionLine { ProductId = product.Id, Quantity = command.Quantity, Price = 0, Description = reason } } };
            _db.Transactions.Add(movement);
            await _db.SaveChangesAsync();
            movement.Number = $"SCR-{movement.Id:000000}";
            // بهای خروج از تاریخچهٔ لایه‌ها تا جایگاه همین سند در ترتیب (تاریخ، شماره) — همان الگوی بهای فروش
            var lineId = movement.Lines.Single().Id;
            var method = (await GetSettingsAsync()).CostingMethod;
            var mixedLedger = await _db.InvStocks.AnyAsync(s => s.WarehouseId == warehouse.Id && s.ProductId == product.Id) ||
                              await _db.InvLedger.AnyAsync(l => l.WarehouseId == warehouse.Id && l.ProductId == product.Id);
            decimal cost;
            if (mixedLedger)
            {
                cost = await ComputeUnifiedShopCostAsync(movement, product.Id, lineId, method, product.PurchasePrice);
            }
            else
            {
                var ordered = await _db.Transactions.AsNoTracking().Include(t => t.Lines)
                    .Where(t => t.WarehouseId == warehouse.Id && t.Lines.Any(l => l.ProductId == product.Id))
                    .OrderBy(t => t.Date).ThenBy(t => t.Id).ToListAsync();
                var movementIndex = ordered.FindIndex(t => t.Id == movement.Id);
                if (movementIndex < 0)
                    throw new InvalidOperationException("بهای تاریخی کالا قابل تعیین نیست؛ ثبت گردش متوقف شد.");
                var history = ordered.Take(movementIndex + 1).ToList();
                if (!ReliableSaleCostLines(history, movement.Id, product.Id).Contains(lineId))
                    throw new InvalidOperationException("بهای تاریخی کالا قابل تعیین نیست؛ ثبت گردش متوقف شد.");
                var costs = ComputeSaleCosts(history, product.Id, method, product.PurchasePrice);
                if (!costs.TryGetValue(lineId, out cost))
                    throw new InvalidOperationException("بهای کالای ضایعات قابل تعیین نیست.");
            }
            if (cost < 0 || cost > 9999999999999999.99m)
                throw new InvalidOperationException("بهای کالای ضایعات قابل تعیین نیست.");
            movement.Lines.Single().UnitCostSnapshot = decimal.Round(cost, 2);
            await RecalcStockAsync(warehouse.Id, product.Id);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return new ScrapDocument { Id = movement.Id, Number = movement.Number, Date = movement.Date, WarehouseName = warehouse.Name,
                ProductName = product.Name, Unit = product.Unit, Quantity = command.Quantity, Reason = reason, Description = movement.Description,
                Lines = new() { new ScrapLineDocument { Id = movement.Lines.Single().Id, ProductId = product.Id,
                    ProductName = product.Name, Unit = product.Unit, Quantity = command.Quantity, Reason = reason } } };
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await tx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<PagedResult<ScrapDocument>> GetScrapAsync(int page, int pageSize)
    {
        pageSize = Math.Clamp(pageSize, 1, 100); page = Math.Clamp(page, 1, int.MaxValue / pageSize);
        var docs = _db.Transactions.AsNoTracking().Where(t => t.Type == TransactionType.Scrap);
        var total = await docs.CountAsync();
        var pageDocs = await docs.Include(t => t.Lines).OrderByDescending(t => t.Date).ThenByDescending(t => t.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var productIds = pageDocs.SelectMany(t => t.Lines).Select(l => l.ProductId).Distinct().ToList();
        var warehouseIds = pageDocs.Select(t => t.WarehouseId).Distinct().ToList();
        var documentIds = pageDocs.Select(t => t.Id).ToList();
        var returnDocs = await _db.Transactions.AsNoTracking().Include(t => t.Lines)
            .Where(t => t.Type == TransactionType.ScrapReturn && t.ReturnOfOrderId.HasValue && documentIds.Contains(t.ReturnOfOrderId.Value))
            .OrderBy(t => t.Date).ThenBy(t => t.Id).ToListAsync();
        var returned = returnDocs.SelectMany(t => t.Lines).Where(l => l.ReturnOfLineId.HasValue)
            .GroupBy(l => l.ReturnOfLineId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        var products = await _db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var warehouses = await _db.Warehouses.AsNoTracking().Where(w => warehouseIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id);
        var rows = pageDocs.Select(t =>
        {
            var lines = t.Lines.OrderBy(l => l.Id).Select(l => new ScrapLineDocument
            {
                Id = l.Id, ProductId = l.ProductId,
                ProductName = products.TryGetValue(l.ProductId, out var p) ? p.Name : "—",
                Unit = products.TryGetValue(l.ProductId, out var item) ? item.Unit : "",
                Quantity = l.Quantity, ReturnedQuantity = returned.GetValueOrDefault(l.Id), Reason = l.Description
            }).ToList();
            var first = lines.FirstOrDefault();
            var warehouseName = warehouses.TryGetValue(t.WarehouseId, out var w) ? w.Name : "—";
            var history = returnDocs.Where(r => r.ReturnOfOrderId == t.Id).Select(r =>
            {
                var returnLines = r.Lines.OrderBy(l => l.Id).Select(l => new ScrapLineDocument
                {
                    Id = l.Id, ProductId = l.ProductId, ProductName = products.TryGetValue(l.ProductId, out var p) ? p.Name : "—",
                    Unit = products.TryGetValue(l.ProductId, out var item) ? item.Unit : "", Quantity = l.Quantity, Reason = l.Description
                }).ToList();
                var firstReturn = returnLines.FirstOrDefault();
                return new ScrapDocument { Id = r.Id, Number = r.Number, Date = r.Date, WarehouseName = warehouseName,
                    ProductName = firstReturn?.ProductName ?? "—", Unit = firstReturn?.Unit ?? "", Quantity = firstReturn?.Quantity ?? 0,
                    Reason = firstReturn?.Reason, Description = r.Description, IsReturn = true, Lines = returnLines };
            }).ToList();
            return new ScrapDocument { Id = t.Id, Number = t.Number, Date = t.Date,
                WarehouseName = warehouseName, Description = t.Description,
                ProductName = first?.ProductName ?? "—", Unit = first?.Unit ?? "", Quantity = first?.Quantity ?? 0,
                Reason = first?.Reason, Lines = lines, Returns = history };
        }).ToList();
        return new() { Items = rows, TotalCount = total, Page = page, PageSize = pageSize };
    }
}
