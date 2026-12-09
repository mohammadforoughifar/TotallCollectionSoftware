using System.Data;
using Inventory.Api.Services.Invoicing;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Db = Inventory.Api.Data;

namespace Inventory.Api.Services;

public partial class InventoryService
{
    internal static async Task<Dictionary<int, decimal>> ReturnStockAtDateAsync(Db.AppDbContext db,
        int warehouseId, DateTime date, IEnumerable<int> products)
    {
        var ids = products.Distinct().ToArray();
        if (ids.Length == 0) return new();
        return (await ReadStockAtDateAsync(db, date, warehouseId, ids)).ToDictionary(s => s.Key.ProductId, s => s.Value);
    }

    private sealed record ReturnPlan(Db.Transaction Document, SaleChequeReturnPreviewDto Preview, int[] StockProducts);

    public async Task<SaleChequeReturnPreviewDto> PreviewOrderReturnAsync(int id, SaleChequeReturnPreviewRequest request)
        => (await PlanOrdinaryReturnAsync(id, request.Date, request.Lines)).Preview;

    public async Task<SaleChequeReturnSummaryDto> PostOrderReturnAsync(int id, SaleChequeReturnCommand cmd, string? actor)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        if (actor?.Length > 120 || cmd.Lines is not { Count: > 0 } || cmd.Lines.Any(l => l is null))
            throw new InvalidOperationException("مشخصات عملیات برگشت معتبر نیست.");
        if (cmd.OperationId == Guid.Empty || cmd.ConfirmedTotalCredit is null || cmd.Decision != SaleChequeReturnDecision.None)
            throw new InvalidOperationException("برگشت ابتدا باید پیش‌نمایش و تأیید شود.");
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var prior = await _db.Transactions.AsNoTracking().Include(t => t.Lines)
                .SingleOrDefaultAsync(t => t.ReturnOperationId == cmd.OperationId);
            if (prior is not null)
            {
                if (prior.ReturnOfOrderId != id || prior.Date != cmd.Date.Date || prior.Amount != cmd.ConfirmedTotalCredit ||
                    !prior.Lines.Select(l => (l.ReturnOfLineId!.Value, l.Quantity)).OrderBy(x => x.Item1)
                        .SequenceEqual(cmd.Lines.Select(l => (l.OriginalLineId, l.Quantity)).OrderBy(x => x.Item1)))
                    throw new InvalidOperationException("این شناسه قبلاً برای برگشت دیگری استفاده شده است.");
                await tx.CommitAsync();
                return OrdinarySummary(prior);
            }
            // Re-read quantities, valuation and stock under the same lock as the insert.
            var plan = await PlanOrdinaryReturnAsync(id, cmd.Date, cmd.Lines);
            var doc = plan.Document;
            if (doc.Amount != cmd.ConfirmedTotalCredit)
                throw new InvalidOperationException("مبلغ برگشت تغییر کرده است؛ دوباره پیش‌نمایش بگیرید.");
            var prefix = doc.Type == TransactionType.SaleReturn ? "SR" : "PRR";
            var seq = await _db.Transactions.CountAsync(t => t.Type == doc.Type);
            do { doc.Number = $"{prefix}-{++seq:0000}"; } while (await _db.Transactions.AnyAsync(t => t.Number == doc.Number));
            doc.ReturnOperationId = cmd.OperationId;
            doc.ReturnBalanceAfter = plan.Preview.BalanceAfter;
            doc.ReturnedBy = actor;
            _db.Transactions.Add(doc);
            await _db.SaveChangesAsync();
            foreach (var pid in plan.StockProducts) await RecalcStockAsync(doc.WarehouseId, pid);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return OrdinarySummary(doc);
        }
        catch
        {
            await tx.RollbackAsync();
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<ReturnPlan> PlanOrdinaryReturnAsync(int id, DateTime date, List<SaleChequeReturnLineDto> lines)
    {
        var source = await _db.Transactions.AsNoTracking().Include(t => t.Lines).SingleOrDefaultAsync(t => t.Id == id);
        if (source is null || _db.ActiveCompanyId == 0 || source.Type is not (TransactionType.Purchase or TransactionType.Sale) || source.PartyId is not > 0)
            throw new InvalidOperationException("فاکتور مبدأ در شرکت جاری یافت نشد.");
        if (source.Lines.Any(l => l.CompanyId != source.CompanyId) ||
            !await _db.Parties.AnyAsync(p => p.Id == source.PartyId && p.CompanyId == source.CompanyId) ||
            !await _db.Warehouses.AnyAsync(w => w.Id == source.WarehouseId && w.CompanyId == source.CompanyId))
            throw new InvalidOperationException("طرف حساب، انبار یا اقلام فاکتور متعلق به شرکت مبدأ نیستند.");
        if (await _db.SaleChequeCharges.AnyAsync(c => c.TransactionId == id) || await _db.SaleChequeCancellations.AnyAsync(c => c.SaleTransactionId == id))
            throw new InvalidOperationException("این فاکتور به گردش اختصاصی برگشت و ابطال چک نیاز دارد.");
        await RejectLinkedWarrantyInvoiceMutationAsync(id);
        date = date.Date;
        if (date < source.Date.Date || date >= DateTime.MaxValue.Date || await ShopOrderCreditPosting.HasLaterEventsAsync(_db, id, date))
            throw new InvalidOperationException("تاریخ برگشت نمی‌تواند پیش از فاکتور یا آخرین گردش آن باشد.");
        if (lines is not { Count: > 0 } || lines.Any(l => l is null) || lines.Count != lines.Select(l => l.OriginalLineId).Distinct().Count())
            throw new InvalidOperationException("ردیف‌های برگشتی باید مشخص و بدون تکرار باشند.");
        var ids = source.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await _db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        if (OpeningBalanceEdit.IsOpeningDocument(source.Description, source.PaymentMethod, products.Values.Any(p =>
            p.Code == OpeningBalanceEdit.ServiceProductCode || p.Code == OpeningBalanceEdit.GoodsProductCode)))
            throw new InvalidOperationException("سند افتتاحیه قابل برگشت نیست.");
        // A return apportions posted line amounts, not today's prices/tax settings.
        if (source.Lines.Sum(l => LineNetGoods(l) + l.VatAmount) != source.Amount)
            throw new InvalidOperationException("جمع ردیف‌های فاکتور با مبلغ ثبت‌شده آن برابر نیست؛ ابتدا سند مبدأ را بررسی کنید.");
        var prior = await _db.Transactions.AsNoTracking().Where(t => t.ReturnOfOrderId == id).Include(t => t.Lines).ToListAsync();
        if (prior.Any(t => t.CompanyId != source.CompanyId || t.PartyId != source.PartyId || t.WarehouseId != source.WarehouseId))
            throw new InvalidOperationException("مشخصات سند برگشت قبلی با فاکتور مبدأ هم‌خوان نیست.");
        var unitRules = await ResolveUnitRulesAsync(products.Values);
        var returned = prior.SelectMany(t => t.Lines).ToLookup(l => l.ReturnOfLineId);
        bool purchase = source.Type == TransactionType.Purchase;
        var doc = new Db.Transaction { CompanyId = source.CompanyId, ReturnOfOrderId = id, Date = date,
            Type = purchase ? TransactionType.PurchaseReturn : TransactionType.SaleReturn,
            WarehouseId = source.WarehouseId, PartyId = source.PartyId, PaymentMethod = PaymentMethod.Credit,
            Description = $"برگشت از {(purchase ? "خرید" : "فروش")} — فاکتور {source.Number}" };
        var preview = new SaleChequeReturnPreviewDto();
        var reconstructed = new Dictionary<int, decimal>();
        if (!purchase)
        {
            foreach (var group in prior.SelectMany(r => r.Lines).Where(l => !l.NonStockReturn && l.ReturnOfLineId.HasValue).GroupBy(l => l.ReturnOfLineId!.Value))
            {
                var costs = group.Select(l => l.UnitCostSnapshot).Distinct().ToList();
                if (costs.Count != 1 || costs[0] is not decimal frozen || frozen < 0)
                    throw new InvalidOperationException("بهای کالای برگشتی قبلی معتبر نیست؛ سابقه را بررسی کنید.");
                reconstructed[group.Key] = frozen;
            }
            var requested = lines.Select(l => l.OriginalLineId).ToHashSet();
            var unpriced = source.Lines.Where(l => requested.Contains(l.Id) && !reconstructed.ContainsKey(l.Id) && l.UnitCostSnapshot == null &&
                products.TryGetValue(l.ProductId, out var p) && !p.IsService).Select(l => l.ProductId).Distinct().ToList();
            if (unpriced.Count > 0)
            {
                // Old ordinary invoices often predate snapshots. Use the same verified FIFO/LIFO/average
                // history as the sale, never today's purchase price or an unverified mixed warehouse ledger.
                var method = (await GetSettingsAsync()).CostingMethod;
                var history = await _db.Transactions.AsNoTracking().Include(t => t.Lines)
                    .Where(t => t.WarehouseId == source.WarehouseId && (t.Date < source.Date || (t.Date == source.Date && t.Id <= source.Id)) &&
                        t.Lines.Any(l => unpriced.Contains(l.ProductId))).OrderBy(t => t.Date).ThenBy(t => t.Id).ToListAsync();
                foreach (var pid in unpriced)
                {
                    if (await _db.InvStocks.AnyAsync(x => x.WarehouseId == source.WarehouseId && x.ProductId == pid) ||
                        await _db.InvLedger.AnyAsync(x => x.WarehouseId == source.WarehouseId && x.ProductId == pid)) continue;
                    var reliable = ReliableSaleCostLines(history, id, pid);
                    foreach (var (lineId, cost) in ComputeSaleCosts(history, pid, method, products[pid].PurchasePrice))
                        if (reliable.Contains(lineId)) reconstructed.TryAdd(lineId, decimal.Round(cost, 2));
                }
            }
        }
        foreach (var req in lines.OrderBy(l => l.OriginalLineId))
        {
            var original = source.Lines.SingleOrDefault(l => l.Id == req.OriginalLineId);
            if (original is null || !products.TryGetValue(original.ProductId, out var product) || product.CompanyId != source.CompanyId)
                throw new InvalidOperationException("ردیف برگشت متعلق به این فاکتور نیست یا کالای آن یافت نشد.");
            var previousQty = returned[original.Id].Sum(l => l.Quantity);
            if (!ShopQuantityRules.CanReturnPartial(UnitRule(product, unitRules), req.Quantity, original.Quantity - previousQty))
                throw new InvalidOperationException($"مقدار برگشت جزئی «{product.Name}» با واحد «{product.Unit}» سازگار نیست؛ نوع مقدار واحد را بررسی کنید.");
            var goods = LineNetGoods(original);
            SaleChequeReturnPlanner.Line amounts;
            try { amounts = SaleChequeReturnPlanner.PlanLine(original.Quantity, previousQty, req.Quantity, goods, original.VatAmount); }
            catch (ArgumentOutOfRangeException ex) { throw new InvalidOperationException(ex.Message, ex); }
            // Do not put a guessed cost back in the warehouse for an unpriced historical sale.
            decimal? unitCost = original.UnitCostSnapshot;
            if (unitCost is null && reconstructed.TryGetValue(original.Id, out var cost)) unitCost = cost;
            if (!purchase && !product.IsService && (unitCost is null or < 0))
                throw new InvalidOperationException($"بهای ثبت‌شده برای «{product.Name}» موجود نیست؛ برگشت خودکار مجاز نیست.");
            doc.Lines.Add(new Db.TransactionLine { CompanyId = source.CompanyId, ProductId = product.Id,
                ReturnOfLineId = original.Id, NonStockReturn = product.IsService, Quantity = req.Quantity, Price = original.Price,
                GrossAmount = amounts.GoodsBeforeVat, VatAmount = amounts.Vat, UnitCostSnapshot = unitCost });
            preview.Items.Add(new OrderReturnItemDto { OriginalLineId = original.Id, ProductName = product.Name, Unit = product.Unit,
                Quantity = req.Quantity, GoodsBeforeVat = amounts.GoodsBeforeVat, Vat = amounts.Vat });
        }
        var stockIds = doc.Lines.Where(l => !products[l.ProductId].IsService).Select(l => l.ProductId).Distinct().ToArray();
        if (stockIds.Length > 0)
        {
            var before = await GetStockQuantitiesAsOfAsync(date, doc.WarehouseId, stockIds);
            if (purchase && !(await GetSettingsAsync()).AllowNegativeStock)
            {
                var available = await GetSellableQuantitiesAsync(date, doc.WarehouseId, stockIds);
                foreach (var group in doc.Lines.Where(l => !products[l.ProductId].IsService).GroupBy(l => l.ProductId))
                    if (group.Sum(l => l.Quantity) > available.GetValueOrDefault((doc.WarehouseId, group.Key)))
                        throw new InvalidOperationException($"موجودی قابل خروج «{products[group.Key].Name}» برای این برگشت کافی نیست.");
            }
            foreach (var (line, item) in doc.Lines.Zip(preview.Items))
            {
                if (products[line.ProductId].IsService) continue;
                var key = (doc.WarehouseId, line.ProductId);
                item.StockBefore = line.StockBeforeReturn = before.GetValueOrDefault(key);
                before[key] = item.StockBefore.Value + (purchase ? -line.Quantity : line.Quantity);
                item.StockAfter = before[key];
            }
        }
        preview.GoodsBeforeVat = preview.Items.Sum(l => l.GoodsBeforeVat);
        preview.Vat = preview.Items.Sum(l => l.Vat);
        doc.Amount = preview.TotalCredit = preview.GoodsBeforeVat + preview.Vat;
        var interest = purchase ? await _db.PurchaseChequeInterests.Where(c => c.TransactionId == id).Select(c => c.Amount).FirstOrDefaultAsync() : 0m;
        preview.BalanceBefore = source.Amount + interest - prior.Sum(t => t.Amount) - source.SettledAmount;
        preview.BalanceAfter = preview.BalanceBefore - preview.TotalCredit;
        return new(doc, preview, stockIds);
    }

    private static decimal LineNetGoods(Db.TransactionLine line) =>
        Math.Max(0m, (line.GrossAmount ?? OrderLineAmounts.Gross(line.Quantity, line.Price)) - line.DiscountAmount);

    private static OrderReturnItemDto HistoryItem(Db.TransactionLine line, int originalId, IReadOnlyDictionary<int, Db.Product> products, bool purchase)
    {
        products.TryGetValue(line.ProductId, out var product);
        return new() { OriginalLineId = originalId, ProductName = product?.Name ?? "—", Unit = product?.Unit ?? "",
            Quantity = line.Quantity, GoodsBeforeVat = LineNetGoods(line),
            Vat = line.VatAmount, StockBefore = line.StockBeforeReturn,
            StockAfter = line.StockBeforeReturn + (purchase ? -line.Quantity : line.Quantity) };
    }

    private static SaleChequeReturnSummaryDto OrdinarySummary(Db.Transaction doc) => new() { Id = doc.Id, ReturnNumber = doc.Number,
        Date = doc.Date, BalanceAfter = doc.ReturnBalanceAfter, GoodsAmount = doc.Amount - doc.Lines.Sum(l => l.VatAmount), VatAmount = doc.Lines.Sum(l => l.VatAmount) };
}
