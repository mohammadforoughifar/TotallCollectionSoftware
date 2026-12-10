using System.Data;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Db = Inventory.Api.Data;

namespace Inventory.Api.Services;

public partial class InventoryService
{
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
            // A mixed warehouse ledger has independent costing layers. Its price cannot
            // safely be inferred from the shop-only transaction history.
            if (await _db.InvStocks.AnyAsync(s => s.WarehouseId == warehouse.Id && s.ProductId == product.Id) ||
                await _db.InvLedger.AnyAsync(l => l.WarehouseId == warehouse.Id && l.ProductId == product.Id))
                throw new InvalidOperationException("بهای کالای دارای گردش انبارداری هنوز برای ضایعات پشتیبانی نمی‌شود.");
            var movement = new Db.Transaction { Type = TransactionType.Scrap, Date = command.Date.Date,
                Number = "SCR-TEMP-" + Guid.NewGuid().ToString("N")[..20], WarehouseId = warehouse.Id,
                Description = string.IsNullOrWhiteSpace(command.Description) ? null : command.Description.Trim(),
                Lines = new() { new Db.TransactionLine { ProductId = product.Id, Quantity = command.Quantity, Price = 0 } } };
            _db.Transactions.Add(movement);
            await _db.SaveChangesAsync();
            movement.Number = $"SCR-{movement.Id:000000}";
            // بهای خروج از تاریخچهٔ لایه‌ها تا جایگاه همین سند در ترتیب (تاریخ، شماره) — همان الگوی بهای فروش
            var ordered = await _db.Transactions.AsNoTracking().Include(t => t.Lines)
                .Where(t => t.WarehouseId == warehouse.Id &&
                    t.Lines.Any(l => l.ProductId == product.Id))
                .OrderBy(t => t.Date).ThenBy(t => t.Id).ToListAsync();
            var lineId = movement.Lines.Single().Id;
            var movementIndex = ordered.FindIndex(t => t.Id == movement.Id);
            if (movementIndex < 0)
                throw new InvalidOperationException("بهای تاریخی کالا قابل تعیین نیست؛ ثبت ضایعات متوقف شد.");
            var history = ordered.Take(movementIndex + 1).ToList();
            if (!ReliableSaleCostLines(history, movement.Id, product.Id).Contains(lineId))
                throw new InvalidOperationException("بهای تاریخی کالا قابل تعیین نیست؛ ثبت ضایعات متوقف شد.");
            var method = (await GetSettingsAsync()).CostingMethod;
            var costs = ComputeSaleCosts(history, product.Id, method, product.PurchasePrice);
            if (!costs.TryGetValue(lineId, out var cost) || cost < 0 || cost > 9999999999999999.99m)
                throw new InvalidOperationException("بهای کالای ضایعات قابل تعیین نیست.");
            movement.Lines.Single().UnitCostSnapshot = decimal.Round(cost, 2);
            await RecalcStockAsync(warehouse.Id, product.Id);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return new ScrapDocument { Id = movement.Id, Number = movement.Number, Date = movement.Date, WarehouseName = warehouse.Name,
                ProductName = product.Name, Unit = product.Unit, Quantity = command.Quantity, Description = movement.Description };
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
        var rows = await (from t in docs join l in _db.TransactionLines.AsNoTracking() on t.Id equals l.TransactionId
            join p in _db.Products.AsNoTracking() on l.ProductId equals p.Id
            join w in _db.Warehouses.AsNoTracking() on t.WarehouseId equals w.Id
            orderby t.Date descending, t.Id descending
            select new ScrapDocument { Id = t.Id, Number = t.Number, Date = t.Date, WarehouseName = w.Name,
                ProductName = p.Name, Unit = p.Unit, Quantity = l.Quantity, Description = t.Description })
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new() { Items = rows, TotalCount = total, Page = page, PageSize = pageSize };
    }
}
