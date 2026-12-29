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

    internal static async Task<Dictionary<int, decimal>> ReturnStockAtInstantAsync(Db.AppDbContext db,
        int warehouseId, DateTime date, IEnumerable<int> products)
    {
        var ids = products.Distinct().ToArray();
        if (ids.Length == 0) return new();
        return (await ReadStockAtInstantAsync(db, date, warehouseId, ids)).ToDictionary(s => s.Key.ProductId, s => s.Value);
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
                if (prior.ReturnOfOrderId != id || prior.Date != cmd.Date || prior.Amount != cmd.ConfirmedTotalCredit ||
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
            // فاز ۴ مؤدیان: برگشت فروش با ins=4 و ارجاع به taxid فاکتور اصلی در صف می‌نشیند.
            await Inventory.Api.Services.Moadian.MoadianShopOutbox.EnqueueForSaleAsync(_db, doc);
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
        // Keep the user's wall-clock time so a same-day return follows its invoice in Kardex.
        if (date < source.Date || date.Date == DateTime.MaxValue.Date ||
            await ShopOrderCreditPosting.HasLaterEventsAsync(_db, id, date, exactReturnTime: true))
            throw new InvalidOperationException("تاریخ و ساعت برگشت نمی‌تواند پیش از فاکتور یا آخرین گردش آن باشد.");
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
            var history = returned[original.Id];
            var previousQty = history.Sum(l => l.Quantity);
            if (!ShopQuantityRules.CanReturnPartial(UnitRule(product, unitRules), req.Quantity, original.Quantity - previousQty))
                throw new InvalidOperationException($"مقدار برگشت جزئی «{product.Name}» با واحد «{product.Unit}» سازگار نیست؛ نوع مقدار واحد را بررسی کنید.");
            var goods = LineNetGoods(original);
            // Apportion a whole-rial purchase in whole rials. If a historical line or an
            // earlier return carried fractions, keep its original precision to reverse it exactly.
            bool wholeRials = purchase && ShopInvoiceAmounts.IsWholePrice(goods) && ShopInvoiceAmounts.IsWholePrice(original.VatAmount)
                && history.All(l => ShopInvoiceAmounts.IsWholePrice(LineNetGoods(l)) && ShopInvoiceAmounts.IsWholePrice(l.VatAmount));
            SaleChequeReturnPlanner.Line amounts;
            try { amounts = SaleChequeReturnPlanner.PlanLine(original.Quantity, previousQty, req.Quantity, goods, original.VatAmount, wholeRials); }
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
            var before = await ReadStockAtInstantAsync(_db, date, doc.WarehouseId, stockIds);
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

    private static string NormalizeProductDigits(string value) => string.Concat(value.Select(c =>
        c >= '۰' && c <= '۹' ? (char)('0' + c - '۰') : c >= '٠' && c <= '٩' ? (char)('0' + c - '٠') : c));

    private IQueryable<Db.Transaction> ReturnSourceTransactionsQuery(bool isSale)
    {
        var sourceType = isSale ? TransactionType.Sale : TransactionType.Purchase;
        // همان قاعدهٔ GetOrdersAsync: اسناد افتتاحیه سند خرید/فروش واقعی نیستند.
        return _db.Transactions.AsNoTracking()
            .Where(t => t.Type == sourceType)
            .Where(t => !((t.Description != null &&
                    (t.Description.StartsWith("[OPENING:") ||
                     t.Description == "مانده اقساط بدهی باز اول دوره" ||
                     t.Description == "موجودی اولیه اول دوره انبار")) ||
                t.Lines.Any(l => _db.Products.Any(p => p.Id == l.ProductId &&
                    (p.Code == "OPN-SVC" || p.Code == "OPN-GDS")))));
    }

    private async Task<Dictionary<int, decimal>> LoadReturnedQuantitiesAsync(
        IEnumerable<(int OrderId, int LineId)> sourceLines)
    {
        var lineOrderMap = sourceLines.ToDictionary(x => x.LineId, x => x.OrderId);
        var orderIds = lineOrderMap.Values.Distinct().ToList();
        var returnedMap = new Dictionary<int, decimal>();
        // Fetch quantities, not SQL decimal SUM: SQLite and SQL Server have different decimal aggregate support.
        foreach (var batch in orderIds.Chunk(500))
        {
            var returns = await (from r in _db.Transactions.AsNoTracking()
                join l in _db.TransactionLines.AsNoTracking() on r.Id equals l.TransactionId
                where r.ReturnOfOrderId != null && batch.Contains(r.ReturnOfOrderId.Value) && l.ReturnOfLineId != null
                select new { OrderId = r.ReturnOfOrderId!.Value, l.ReturnOfLineId, l.Quantity }).ToListAsync();
            foreach (var r in returns)
                if (lineOrderMap.TryGetValue(r.ReturnOfLineId!.Value, out var sourceId) && sourceId == r.OrderId)
                    returnedMap[r.ReturnOfLineId.Value] = returnedMap.GetValueOrDefault(r.ReturnOfLineId.Value) + r.Quantity;
        }
        return returnedMap;
    }

    public async Task<PagedResult<PurchaseReturnProductDto>> SearchPurchaseReturnProductsAsync(
        string? search, int page, int pageSize, bool isSale = false, int? partyId = null)
    {
        pageSize = Math.Clamp(pageSize, 1, 100);
        page = Math.Clamp(page, 1, int.MaxValue / pageSize);
        var term = (search ?? "").Trim().ToLowerInvariant();
        var digits = NormalizeProductDigits(term);

        if (partyId is > 0)
        {
            var partyLines = await (from t in ReturnSourceTransactionsQuery(isSale)
                                    where t.PartyId == partyId.Value
                                    join l in _db.TransactionLines.AsNoTracking() on t.Id equals l.TransactionId
                                    where !l.NonStockReturn
                                    select new { OrderId = t.Id, LineId = l.Id, l.ProductId, l.Quantity })
                                    .ToListAsync();
            if (partyLines.Count == 0) return new() { Page = page, PageSize = pageSize };

            var returnedMap = await LoadReturnedQuantitiesAsync(partyLines.Select(x => (x.OrderId, x.LineId)));
            var returnableProductIds = partyLines
                .Where(x => x.Quantity > returnedMap.GetValueOrDefault(x.LineId))
                .Select(x => x.ProductId)
                .Distinct()
                .ToList();
            if (returnableProductIds.Count == 0) return new() { Page = page, PageSize = pageSize };

            var candidates = new List<PurchaseReturnProductDto>();
            foreach (var batch in returnableProductIds.Chunk(500))
            {
                var chunk = await _db.Products.AsNoTracking()
                    .Where(p => batch.Contains(p.Id))
                    .Select(p => new PurchaseReturnProductDto
                    {
                        Id = p.Id,
                        Name = p.Name,
                        Code = p.Code,
                        Barcode = p.Barcode ?? "",
                        Unit = p.Unit
                    })
                    .ToListAsync();
                candidates.AddRange(chunk);
            }

            if (term.Length > 0)
            {
                candidates = candidates.Where(p =>
                    (p.Name ?? "").Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (p.Code ?? "").Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (digits.Length > 0 && (p.Code ?? "").Contains(digits, StringComparison.OrdinalIgnoreCase)) ||
                    (p.Barcode ?? "").Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (digits.Length > 0 && (p.Barcode ?? "").Contains(digits, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
            }

            var totalCount = candidates.Count;
            var pageItems = candidates
                .OrderBy(p => p.Name)
                .ThenBy(p => p.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();
            return new() { Items = pageItems, TotalCount = totalCount, Page = page, PageSize = pageSize };
        }

        if (term.Length == 0) return new() { Page = page, PageSize = pageSize };
        var products = _db.Products.AsNoTracking().Where(p => p.Name.ToLower().Contains(term) ||
            p.Code.ToLower().Contains(term) || p.Code.ToLower().Contains(digits) ||
            (p.Barcode != null && (p.Barcode.ToLower().Contains(term) || p.Barcode.ToLower().Contains(digits))));
        var count = await products.CountAsync();
        var items = await products.OrderBy(p => p.Name).ThenBy(p => p.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(p => new PurchaseReturnProductDto { Id = p.Id, Name = p.Name, Code = p.Code, Barcode = p.Barcode ?? "", Unit = p.Unit }).ToListAsync();
        return new() { Items = items, TotalCount = count, Page = page, PageSize = pageSize };
    }

    /// <summary>
    /// فهرست ردیف‌های خرید حاوی کالا/عبارت جستجو، تازه‌ترین فاکتور در بالا، همراه با ماندهٔ
    /// «قابل برگشت» هر ردیف (مقدار فاکتور منهای مجموع برگشت‌های ثبت‌شده برای همان ردیف).
    /// اسناد افتتاحیه کنار گذاشته می‌شوند؛ فهرستی صرفاً نامزد است و ثبت برگشت از مسیر عادی انجام می‌شود.
    /// </summary>
    public async Task<PagedResult<PurchaseReturnLineCandidateDto>> SearchPurchaseReturnLinesAsync(PurchaseReturnLineQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        DateRangeFilter.EnsureValid(query.From, query.To);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);
        var page = Math.Clamp(query.Page, 1, int.MaxValue / pageSize);

        var purchaseQuery = ReturnSourceTransactionsQuery(query.IsSale);
        if (query.From.HasValue) purchaseQuery = purchaseQuery.Where(t => t.Date >= query.From.Value.Date);
        if (query.To.HasValue) purchaseQuery = purchaseQuery.Where(t => t.Date < query.To.Value.Date.AddDays(1));
        if (query.PartyId is > 0) purchaseQuery = purchaseQuery.Where(t => t.PartyId == query.PartyId.Value);
        if (query.WarehouseId is > 0) purchaseQuery = purchaseQuery.Where(t => t.WarehouseId == query.WarehouseId.Value);
        if (query.PaymentMethod.HasValue) purchaseQuery = purchaseQuery.Where(t => t.PaymentMethod == query.PaymentMethod.Value);
        var invoiceNumber = (query.InvoiceNumber ?? "").Trim();
        if (invoiceNumber.Length > 0)
            purchaseQuery = purchaseQuery.Where(t => t.Number.ToLower().Contains(invoiceNumber.ToLower()));

        var search = (query.Search ?? "").Trim();
        var digitKey = NormalizeProductDigits(search);
        search = search.ToLowerInvariant();
        digitKey = digitKey.ToLowerInvariant();
        var lines = from t in purchaseQuery
                    join l in _db.TransactionLines.AsNoTracking() on t.Id equals l.TransactionId
                    where !l.NonStockReturn
                    select new { Txn = t, Line = l };
        if (query.ProductId is > 0)
        {
            lines = lines.Where(x => x.Line.ProductId == query.ProductId.Value);
        }
        else if (search.Length > 0)
        {
            lines = lines.Where(x => _db.Products.Any(p => p.Id == x.Line.ProductId &&
                (p.Name.ToLower().Contains(search) ||
                 (p.Code != null && (p.Code.ToLower().Contains(search) || (digitKey.Length > 0 && p.Code.ToLower().Contains(digitKey)))) ||
                 (p.Barcode != null && (p.Barcode.ToLower().Contains(search) || (digitKey.Length > 0 && p.Barcode.ToLower().Contains(digitKey)))))));
        }
        // A product search is required, avoiding an unbounded scan of the complete history.
        if (query.ProductId is not > 0 && search.Length == 0)
            return new PagedResult<PurchaseReturnLineCandidateDto> { Page = page, PageSize = pageSize };

        var matching = await lines.OrderByDescending(x => x.Txn.Date).ThenByDescending(x => x.Txn.Id)
            .ThenBy(x => x.Line.Id).ToListAsync();
        var returnedMap = await LoadReturnedQuantitiesAsync(matching.Select(x => (x.Txn.Id, x.Line.Id)));
        var eligible = query.IncludeFullyReturned ? matching : matching.Where(x => x.Line.Quantity > returnedMap.GetValueOrDefault(x.Line.Id)).ToList();
        var total = eligible.Count;
        var pageItems = eligible.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        var productIds = pageItems.Select(i => i.Line.ProductId).Distinct().ToList();
        var products = productIds.Count == 0
            ? new Dictionary<int, Db.Product>()
            : await _db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var partyIds = pageItems.Where(i => i.Txn.PartyId.HasValue).Select(i => i.Txn.PartyId!.Value).Distinct().ToList();
        var parties = partyIds.Count == 0
            ? new Dictionary<int, string?>()
            : await _db.Parties.AsNoTracking().Where(p => partyIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => (string?)p.Name);
        var warehouseIds = pageItems.Select(i => i.Txn.WarehouseId).Distinct().ToList();
        var warehouses = warehouseIds.Count == 0
            ? new Dictionary<int, string?>()
            : await _db.Warehouses.AsNoTracking().Where(w => warehouseIds.Contains(w.Id))
                .ToDictionaryAsync(w => w.Id, w => (string?)w.Name);

        var items = pageItems.Select(i =>
        {
            var returned = returnedMap.GetValueOrDefault(i.Line.Id);
            products.TryGetValue(i.Line.ProductId, out var product);
            return new PurchaseReturnLineCandidateDto
            {
                OrderId = i.Txn.Id,
                OrderNumber = i.Txn.Number,
                OrderDate = i.Txn.Date,
                PartyId = i.Txn.PartyId,
                PartyName = i.Txn.PartyId.HasValue ? parties.GetValueOrDefault(i.Txn.PartyId.Value) ?? "" : "",
                WarehouseId = i.Txn.WarehouseId,
                WarehouseName = warehouses.GetValueOrDefault(i.Txn.WarehouseId) ?? "",
                PaymentMethod = i.Txn.PaymentMethod,
                LineId = i.Line.Id,
                ProductId = i.Line.ProductId,
                ProductName = product?.Name ?? "",
                ProductCode = product?.Code ?? "",
                ProductBarcode = product?.Barcode ?? "",
                Unit = product?.Unit ?? "",
                IsService = product?.IsService ?? false,
                Quantity = i.Line.Quantity,
                ReturnedQuantity = returned,
                RemainingQuantity = Math.Max(0m, i.Line.Quantity - returned),
                Price = i.Line.Price
            };
        }).ToList();

        return new PagedResult<PurchaseReturnLineCandidateDto> { Items = items, TotalCount = total, Page = page, PageSize = pageSize };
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
