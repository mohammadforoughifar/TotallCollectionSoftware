using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services;

public partial class InventoryService
{
    public async Task<ScrapReportDto> GetScrapReportAsync(DateTime? from, DateTime? to, int? warehouseId)
    {
        DateRangeFilter.EnsureValid(from, to);
        if (warehouseId.HasValue && warehouseId.Value <= 0)
            throw new InvalidOperationException("انبار انتخاب‌شده معتبر نیست.");
        if (warehouseId.HasValue && !await _db.Warehouses.AsNoTracking().AnyAsync(w => w.Id == warehouseId.Value))
            throw new InvalidOperationException("انبار در شرکت جاری یافت نشد.");
        var query = _db.Transactions.AsNoTracking().Where(t => t.Type == TransactionType.Scrap || t.Type == TransactionType.ScrapReturn);
        if (from.HasValue) { var start = from.Value.Date; query = query.Where(t => t.Date >= start); }
        if (to.HasValue && to.Value.Date < DateTime.MaxValue.Date)
        {
            var end = to.Value.Date.AddDays(1);
            query = query.Where(t => t.Date < end);
        }
        if (warehouseId.HasValue) query = query.Where(t => t.WarehouseId == warehouseId.Value);
        // An in-period return counts even when its source scrap was outside this range.
        // Bound memory use explicitly rather than quietly truncating a financial report.
        const int maxLines = 100_000;
        var entries = await query.SelectMany(t => t.Lines, (t, l) => new
        {
            t.Type, t.WarehouseId, l.ProductId, l.Quantity, l.UnitCostSnapshot, l.Description
        }).Take(maxLines + 1).ToListAsync();
        if (entries.Count > maxLines)
            throw new InvalidOperationException("گزارش بیش از حد بزرگ است؛ بازه تاریخ یا انبار را محدود کنید.");
        var productIds = entries.Select(x => x.ProductId).Distinct().ToList();
        var warehouseIds = entries.Select(x => x.WarehouseId).Distinct().ToList();
        var products = await _db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.Unit }).ToDictionaryAsync(p => p.Id);
        var warehouses = await _db.Warehouses.AsNoTracking().Where(w => warehouseIds.Contains(w.Id))
            .Select(w => new { w.Id, w.Name }).ToDictionaryAsync(w => w.Id, w => w.Name);
        var movements = entries.Select(e => new ScrapReportMovement(e.WarehouseId,
            warehouses.GetValueOrDefault(e.WarehouseId, "نامشخص"), e.ProductId,
            products.TryGetValue(e.ProductId, out var p) ? p.Name : "کالای نامشخص",
            products.TryGetValue(e.ProductId, out var item) ? item.Unit : "",
            string.IsNullOrWhiteSpace(e.Description) ? null : e.Description.Trim(),
            e.Type == TransactionType.ScrapReturn, e.Quantity, e.UnitCostSnapshot));
        try { return ScrapReportProjection.Build(movements, from, to); }
        catch (OverflowException) { throw new InvalidOperationException("ارزش گزارش خارج از محدوده محاسبه است؛ بازه را محدود کنید."); }
    }
}
