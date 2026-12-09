using Inventory.Api.Data;
using Inventory.Api.Services.Invoicing;
using Inventory.Api.Services.Repairs;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using static Inventory.Api.Services.Reports.OrderReportProjection;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Reports;

/// <summary>تجمیع و آماده‌سازی گزارش‌های عملیاتی بر مبنای اسناد خرید/فروش و تعمیرات.</summary>
public class OperationsReportsService : IOperationsReportsService
{
    private readonly AppDbContext _db;

    public OperationsReportsService(AppDbContext db) => _db = db;

    public async Task<OperationsOrderReportDto> GetOrderReportAsync(TransactionType type, DateTime? from, DateTime? to,
        int? partyId, int? warehouseId, bool? hasChequeIncome = null, bool includeChequeIncome = true)
    {
        DateRangeFilter.EnsureValid(from, to);
        EnsureOrderType(type);
        (from, to) = NormalizeRange(from, to);

        // Filter the source independently of its date: an invoice outside the range may be returned today.
        var sources = OrderQuery(type, null, null, partyId, warehouseId);
        if (hasChequeIncome.HasValue)
            sources = sources.Where(t => _db.SaleChequeCharges.Any(c => c.TransactionId == t.Id && (c.InitialAmount > 0 || c.Amount > 0)) == hasChequeIncome.Value);
        var documents = await ApplyDateRange(sources, from, to)
            .Select(t => new { t.Id, t.Number, t.Date, t.Amount, t.PartyId, t.WarehouseId, t.PaymentMethod,
                Quantities = t.Lines.Select(l => l.Quantity).ToList() }).ToListAsync();
        var ids = documents.Select(t => t.Id).ToList();
        var charges = await _db.SaleChequeCharges.AsNoTracking().Where(c => ids.Contains(c.TransactionId))
            .Select(c => new { c.TransactionId, c.Amount, c.InitialAmount }).ToDictionaryAsync(c => c.TransactionId);
        var returnRows = await LoadPeriodReturnsAsync(type, sources, from, to);
        var partyIds = documents.Select(t => t.PartyId ?? 0).Concat(returnRows.Select(r => r.PartyId)).Distinct().ToList();
        var whIds = documents.Select(t => t.WarehouseId).Concat(returnRows.Select(r => r.WarehouseId)).Distinct().ToList();
        var names = await _db.Parties.AsNoTracking().Where(p => partyIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
        var warehouses = await _db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Name);
        var purchaseInterest = type == TransactionType.Purchase
            ? (await _db.PurchaseChequeInterests.AsNoTracking().Where(x => ids.Contains(x.TransactionId)).Select(x => x.Amount).ToListAsync()).Sum() : 0m;
        var entries = new List<OrderReportEntry>(documents.Count + returnRows.Count);

        // Charge.Amount is mutable (returns and due-date adjustments). Use the invoice's issued charge;
        // a returned charge belongs on the return's date, not retroactively on the original invoice.
        foreach (var t in documents)
        {
            charges.TryGetValue(t.Id, out var charge);
            if (charge is not null && (charge.Amount < 0 || charge.InitialAmount < 0 || charge.Amount > t.Amount))
                throw new InvalidOperationException("درآمد چک با مبلغ فاکتور مطابقت ندارد.");
            var goods = t.Amount - (charge?.Amount ?? 0m);
            var issued = goods + (charge?.InitialAmount ?? 0m);
            entries.Add(new(new OrderReportEvent { Id = t.Id, SourceId = t.Id, Number = t.Number, SourceNumber = t.Number,
                PartyId = t.PartyId ?? 0, PartyName = names.GetValueOrDefault(t.PartyId ?? 0, "—"), Warehouse = warehouses.GetValueOrDefault(t.WarehouseId, "—"),
                Date = t.Date, Amount = issued, Quantity = t.Quantities.Sum(), LineCount = t.Quantities.Count,
                Status = PaymentMix.Fa(t.PaymentMethod) }, goods));
        }
        foreach (var r in returnRows)
        {
            var amount = r.Goods + r.Income;
            entries.Add(new(new OrderReportEvent { Id = r.Id, Number = r.Number, SourceId = r.SourceId, SourceNumber = r.SourceNumber,
                PartyId = r.PartyId, PartyName = names.GetValueOrDefault(r.PartyId, "—"), Warehouse = warehouses.GetValueOrDefault(r.WarehouseId, "—"),
                Date = r.Date, Amount = -amount, Quantity = r.Qty, LineCount = r.Lines, Status = r.Cancelled ? "ابطال فاکتور" : "برگشت کالا" }, -r.Goods));
        }
        return OrderReportProjection.Build(type, from, to, entries, includeChequeIncome, purchaseInterest);
    }

    public async Task<ChequeIncomeReportDto> GetChequeIncomeReportAsync(DateTime? from, DateTime? to, int? partyId)
    {
        DateRangeFilter.EnsureValid(from, to);
        (from, to) = NormalizeRange(from, to);
        var query = _db.SaleChequeChargeEvents.AsNoTracking()
            .Include(e => e.AccVoucher) // optional historical link, never required for new shop events
            .Include(e => e.SaleChequeCharge).ThenInclude(c => c.Transaction)
            .Where(e => e.SaleChequeCharge.Transaction.Type == TransactionType.Sale);
        if (from.HasValue) query = query.Where(e => e.Date >= from.Value);
        if (to.HasValue)
        {
            var end = EndExclusive(to.Value);
            query = query.Where(e => e.Date < end);
        }
        if (partyId is > 0) query = query.Where(e => e.SaleChequeCharge.Transaction.PartyId == partyId);
        var events = await query.OrderBy(e => e.Date).ThenBy(e => e.Id).ToListAsync();
        foreach (var charge in events.Select(e => e.SaleChequeCharge).DistinctBy(c => c.Id))
            // Income reports need not infer an old status-only cheque/installment payment.
            await SaleChequeSettlementLedger.EnsureSettledAmountConsistentAsync(_db, charge.Transaction, allowUnpostedLegacy: true);
        var ids = events.Select(e => e.SaleChequeCharge.Transaction.PartyId).Where(id => id.HasValue)
            .Select(id => id!.Value).Distinct().ToList();
        var names = await _db.Parties.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
        var result = new ChequeIncomeReportDto { From = from, To = to };
        foreach (var item in events)
        {
            var sale = item.SaleChequeCharge.Transaction;
            result.Rows.Add(new ChequeIncomeReportRow
            {
                Date = item.Date, SaleId = sale.Id, SaleNumber = sale.Number,
                PartyId = sale.PartyId, PartyName = sale.PartyId.HasValue && names.TryGetValue(sale.PartyId.Value, out var name) ? name : "—",
                EventId = item.Id, VoucherNumber = item.AccVoucher?.Number ?? 0,
                Kind = item.Kind, Income = item.IncomeDelta
            });
            result.TotalIncome += item.IncomeDelta;
        }
        return result;
    }

    public async Task<OperationsDashboardDto> GetDashboardAsync(DateTime? from, DateTime? to,
        bool includeOrders, bool includeRepairs, bool includeReferrers, bool includeChequeIncome = true)
    {
        DateRangeFilter.EnsureValid(from, to);
        (from, to) = NormalizeRange(from, to);
        var result = new OperationsDashboardDto { From = from, To = to };

        var transactions = new List<TransactionReportRow>();
        if (includeOrders)
        {
            var query = _db.Transactions.AsNoTracking()
                .Where(t => t.Type == TransactionType.Purchase || t.Type == TransactionType.Sale || t.Type == TransactionType.SaleReturn || t.Type == TransactionType.PurchaseReturn);
            // اسناد افتتاحیه ([OPENING:...]، شرح‌های قدیمی یا کالای ساختگی OPN) خرید/فروش
            // واقعی نیستند؛ از جمع‌های داشبورد عملیاتی کنار گذاشته می‌شوند. قاعده:
            // OpeningBalanceEdit.StrictSectionOf (همان قاعدهٔ OrderQuery و فهرست اسناد).
            query = query.Where(t => !((t.Description != null &&
                    (t.Description.StartsWith("[OPENING:") ||
                     t.Description == "مانده اقساط بدهی باز اول دوره" ||
                     t.Description == "موجودی اولیه اول دوره انبار")) ||
                t.Lines.Any(l => _db.Products.Any(p => p.Id == l.ProductId &&
                    (p.Code == "OPN-SVC" || p.Code == "OPN-GDS")))));
            query = ApplyDateRange(query, from, to);
            var rows = await query.Select(t => new { t.Id, t.Type, t.Date, t.Amount, t.ReferrerId }).ToListAsync();
            var chargeQuery = _db.SaleChequeCharges.AsNoTracking()
                .Where(c => c.Transaction.Type == TransactionType.Sale);
            if (from.HasValue) chargeQuery = chargeQuery.Where(c => c.Transaction.Date >= from.Value.Date);
            if (to.HasValue)
            {
                var end = EndExclusive(to.Value);
                chargeQuery = chargeQuery.Where(c => c.Transaction.Date < end);
            }
            var chequeIncomes = await chargeQuery.ToDictionaryAsync(c => c.TransactionId, c => c.Amount);
            transactions = rows.Select(t => new TransactionReportRow
            {
                Type = t.Type,
                Date = t.Date,
                Amount = t.Type == TransactionType.Sale && includeChequeIncome
                    ? SaleChequeChargeMath.GoodsTotal(t.Amount, chequeIncomes.GetValueOrDefault(t.Id))
                    : t.Amount,
                ReferrerId = t.ReferrerId
            }).ToList();

            var purchases = transactions.Where(t => t.Type == TransactionType.Purchase).ToList();
            var sales = transactions.Where(t => t.Type == TransactionType.Sale).ToList();
            var saleReturns = transactions.Where(t => t.Type == TransactionType.SaleReturn).ToList();
            result.PurchaseCount = purchases.Count;
            result.PurchaseTotal = purchases.Sum(t => t.Amount) - transactions.Where(t => t.Type == TransactionType.PurchaseReturn).Sum(t => t.Amount);
            result.SaleCount = sales.Count;
            result.SaleTotal = sales.Sum(t => t.Amount) - saleReturns.Sum(t => t.Amount);

            if (includeReferrers)
                result.TopReferrers = await BuildReferrerRankingAsync(sales);
            result.BestReferrer = result.TopReferrers.FirstOrDefault();
        }

        var repairAdmissions = new List<RepairOrder>();
        var deliveredRepairs = new List<RepairOrder>();
        var warrantyServiceIds = new HashSet<int>();
        if (includeRepairs)
        {
            var admissionQuery = _db.RepairOrders.AsNoTracking().Include(r => r.Items).AsQueryable();
            if (from.HasValue)
            {
                var start = from.Value.Date;
                admissionQuery = admissionQuery.Where(r => r.ReceivedAt >= start);
            }
            if (to.HasValue)
            {
                var endExclusive = EndExclusive(to.Value);
                admissionQuery = admissionQuery.Where(r => r.ReceivedAt < endExclusive);
            }
            repairAdmissions = await admissionQuery.ToListAsync();

            var deliveryQuery = _db.RepairOrders.AsNoTracking().Include(r => r.Items)
                .Where(r => r.Status == RepairStatus.Delivered && r.DeliveredAt.HasValue);
            if (from.HasValue)
            {
                var start = from.Value.Date;
                deliveryQuery = deliveryQuery.Where(r => r.DeliveredAt.HasValue && r.DeliveredAt.Value >= start);
            }
            if (to.HasValue)
            {
                var endExclusive = EndExclusive(to.Value);
                deliveryQuery = deliveryQuery.Where(r => r.DeliveredAt.HasValue && r.DeliveredAt.Value < endExclusive);
            }
            deliveredRepairs = await deliveryQuery.ToListAsync();

            result.RepairCount = repairAdmissions.Count;
            result.ActiveRepairCount = repairAdmissions.Count(r => r.Status != RepairStatus.Delivered && r.Status != RepairStatus.Cancelled);
            result.CancelledRepairCount = repairAdmissions.Count(r => r.Status == RepairStatus.Cancelled);
            result.DeliveredRepairCount = deliveredRepairs.Count;

            var warrantyProductIds = deliveredRepairs.Where(r => r.WarrantyProcessed).SelectMany(r => r.Items)
                .Where(i => i.ProductId is > 0).Select(i => i.ProductId!.Value).Distinct().ToList();
            warrantyServiceIds = (await _db.Products.AsNoTracking().Where(p => warrantyProductIds.Contains(p.Id) && p.IsService)
                .Select(p => p.Id).ToListAsync()).ToHashSet();
            var repairTotals = deliveredRepairs.Select(r => RepairReportTotals.Calculate(r, warrantyServiceIds)).ToList();
            result.RepairRevenue = repairTotals.Sum(t => t.Revenue);
            result.RepairPartsCost = repairTotals.Sum(t => t.PartsCost);
            result.RepairLaborCost = repairTotals.Sum(t => t.LaborCost);
            result.RepairCost = result.RepairPartsCost + result.RepairLaborCost;
            result.RepairProfit = result.RepairRevenue - result.RepairCost;

            var turnaroundDays = deliveredRepairs
                .Where(r => r.DeliveredAt.HasValue && r.DeliveredAt.Value >= r.ReceivedAt)
                .Select(r => (decimal)(r.DeliveredAt!.Value - r.ReceivedAt).TotalHours / 24m)
                .ToList();
            result.AverageRepairTurnaroundDays = turnaroundDays.Count == 0
                ? null
                : decimal.Round(turnaroundDays.Average(), 1, MidpointRounding.AwayFromZero);

            // کارهای باز فعلی مستقل از فیلتر تاریخ گزارش می‌شوند تا پذیرش‌های قدیمیِ معوق پنهان نشوند.
            var openQuery = _db.RepairOrders.AsNoTracking()
                .Where(r => r.Status != RepairStatus.Delivered && r.Status != RepairStatus.Cancelled);
            var openStatusCounts = await openQuery.GroupBy(r => r.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToListAsync();
            result.OpenRepairCount = openStatusCounts.Sum(x => x.Count);
            result.OpenReceivedCount = openStatusCounts.Where(x => x.Status == RepairStatus.Received).Select(x => x.Count).FirstOrDefault();
            result.OpenInProgressCount = openStatusCounts.Where(x => x.Status == RepairStatus.InProgress).Select(x => x.Count).FirstOrDefault();
            result.OpenReadyCount = openStatusCounts.Where(x => x.Status == RepairStatus.Ready).Select(x => x.Count).FirstOrDefault();

            var today = DateTime.Today;
            var threeDaysAgo = today.AddDays(-3);
            var sevenDaysAgo = today.AddDays(-7);
            var tomorrow = today.AddDays(1);
            result.OpenAge0To3DaysCount = await openQuery.CountAsync(r => r.ReceivedAt >= threeDaysAgo && r.ReceivedAt < tomorrow);
            result.OpenAge4To7DaysCount = await openQuery.CountAsync(r => r.ReceivedAt >= sevenDaysAgo && r.ReceivedAt < threeDaysAgo);
            result.OpenAgeOver7DaysCount = await openQuery.CountAsync(r => r.ReceivedAt < sevenDaysAgo);
        }

        var dates = transactions.Select(t => t.Date)
            .Concat(deliveredRepairs.Where(r => r.DeliveredAt.HasValue).Select(r => r.DeliveredAt!.Value))
            .ToList();
        var groupByDay = GroupByDay(from, to, dates);
        var trend = new SortedDictionary<DateTime, OperationsDashboardTrendPoint>();

        OperationsDashboardTrendPoint PointFor(DateTime date)
        {
            var periodStart = BucketStart(date, groupByDay);
            if (!trend.TryGetValue(periodStart, out var point))
            {
                point = new OperationsDashboardTrendPoint
                {
                    PeriodStart = periodStart,
                    Label = PeriodLabel(periodStart, groupByDay)
                };
                trend.Add(periodStart, point);
            }
            return point;
        }

        foreach (var transaction in transactions)
        {
            var point = PointFor(transaction.Date);
            if (transaction.Type == TransactionType.Purchase) point.Purchase += transaction.Amount;
            else if (transaction.Type == TransactionType.PurchaseReturn) point.Purchase -= transaction.Amount;
            else if (transaction.Type == TransactionType.Sale) point.Sale += transaction.Amount;
            else if (transaction.Type == TransactionType.SaleReturn) point.Sale -= transaction.Amount;
        }

        // درآمد و هزینهٔ تعمیر در روند بر مبنای تاریخ تحویل ثبت می‌شود؛ برآورد تعمیرات باز درآمد قطعی نیست.
        foreach (var repair in deliveredRepairs.Where(r => r.DeliveredAt.HasValue))
        {
            var (revenue, partsCost, laborCost) = RepairReportTotals.Calculate(repair, warrantyServiceIds);
            var cost = partsCost + laborCost;
            var point = PointFor(repair.DeliveredAt!.Value);
            point.RepairRevenue += revenue;
            point.RepairPartsCost += partsCost;
            point.RepairLaborCost += laborCost;
            point.RepairCost += cost;
            point.RepairProfit += revenue - cost;
        }

        result.Trend = trend.Values.ToList();
        return result;
    }

    private async Task<List<OperationsReferrerRankDto>> BuildReferrerRankingAsync(List<TransactionReportRow> sales)
    {
        var ranking = sales
            .Where(t => t.ReferrerId is > 0)
            .GroupBy(t => t.ReferrerId!.Value)
            .Select(g => new { ReferrerId = g.Key, SaleCount = g.Count(), SalesAmount = g.Sum(t => t.Amount) })
            .OrderByDescending(g => g.SalesAmount)
            .ThenByDescending(g => g.SaleCount)
            .ThenBy(g => g.ReferrerId)
            .Take(5)
            .ToList();

        var ids = ranking.Select(r => r.ReferrerId).ToList();
        if (ids.Count == 0) return new List<OperationsReferrerRankDto>();

        var names = await _db.Referrers.AsNoTracking().Where(r => ids.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.Name);

        return ranking.Select(r => new OperationsReferrerRankDto
        {
            ReferrerId = r.ReferrerId,
            ReferrerName = names.TryGetValue(r.ReferrerId, out var name) ? name : "معرف حذف‌شده",
            SaleCount = r.SaleCount,
            SalesAmount = r.SalesAmount
        }).ToList();
    }

    private IQueryable<Transaction> OrderQuery(TransactionType type, DateTime? from, DateTime? to,
        int? partyId, int? warehouseId)
    {
        var query = _db.Transactions.AsNoTracking().Where(t => t.Type == type);
        // اسناد افتتاحیه ([OPENING:...]، شرح‌های قدیمی یا کالای ساختگی OPN-SVC/OPN-GDS)
        // ماندهٔ اول دوره‌اند نه فاکتور واقعی خرید/فروش؛ از گزارش‌ها کنار گذاشته می‌شوند
        // تا جمع‌ها، روند و برترین طرف‌حساب متورم نشوند. قاعده: OpeningBalanceEdit.StrictSectionOf.
        query = query.Where(t => !((t.Description != null &&
                (t.Description.StartsWith("[OPENING:") ||
                 t.Description == "مانده اقساط بدهی باز اول دوره" ||
                 t.Description == "موجودی اولیه اول دوره انبار")) ||
            t.Lines.Any(l => _db.Products.Any(p => p.Id == l.ProductId &&
                (p.Code == "OPN-SVC" || p.Code == "OPN-GDS")))));
        query = ApplyDateRange(query, from, to);
        if (partyId is > 0) query = query.Where(t => t.PartyId == partyId.Value);
        if (warehouseId is > 0) query = query.Where(t => t.WarehouseId == warehouseId.Value);
        return query;
    }

    private static IQueryable<Transaction> ApplyDateRange(IQueryable<Transaction> query, DateTime? from, DateTime? to)
    {
        if (from.HasValue)
        {
            var start = from.Value.Date;
            query = query.Where(t => t.Date >= start);
        }
        if (to.HasValue)
        {
            var endExclusive = EndExclusive(to.Value);
            query = query.Where(t => t.Date < endExclusive);
        }
        return query;
    }

    private static DateTime EndExclusive(DateTime value)
        => value.Date == DateTime.MaxValue.Date ? DateTime.MaxValue : value.Date.AddDays(1);

    private static void EnsureOrderType(TransactionType type)
    {
        if (type != TransactionType.Purchase && type != TransactionType.Sale)
            throw new InvalidOperationException("نوع گزارش باید خرید یا فروش باشد.");
    }

    private static (DateTime? From, DateTime? To) NormalizeRange(DateTime? from, DateTime? to)
    {
        if (from.HasValue) from = from.Value.Date;
        if (to.HasValue) to = to.Value.Date;
        if (from.HasValue && to.HasValue && from.Value > to.Value) (from, to) = (to, from);
        return (from, to);
    }

    private sealed record PeriodReturnRow(int Id, string Number, int SourceId, string SourceNumber, int PartyId,
        int WarehouseId, DateTime Date, int Lines, decimal Qty, decimal Goods, decimal Income, bool Cancelled);

    private async Task<List<PeriodReturnRow>> LoadPeriodReturnsAsync(TransactionType type, IQueryable<Transaction> sources, DateTime? from, DateTime? to)
    {
        var kind = type == TransactionType.Sale ? TransactionType.SaleReturn : TransactionType.PurchaseReturn;
        var returns = ApplyDateRange(_db.Transactions.AsNoTracking().Where(t => t.Type == kind), from, to);
        // There is exactly one source of truth for each kind of posting. Do not union the
        // historical charge ledger with its stock document as if they were two returns.
        var links = from r in returns
                    select new { Doc = r, SourceId = r.ReturnOfOrderId
                        ?? _db.SaleChequeReturns.Where(c => c.ReturnTransactionId == r.Id).Select(c => (int?)c.SaleTransactionId).FirstOrDefault()
                        ?? _db.SaleChequeCancellations.Where(c => c.ReturnTransactionId == r.Id).Select(c => (int?)c.SaleTransactionId).FirstOrDefault() };
        var rows = await (from link in links join source in sources on link.SourceId equals (int?)source.Id
                          select new { link.Doc.Id, link.Doc.Number, link.Doc.Date, link.Doc.Amount,
                              SourceId = source.Id, SourceNumber = source.Number, source.PartyId, source.WarehouseId,
                              Income = _db.SaleChequeReturns.Where(r => r.ReturnTransactionId == link.Doc.Id).Select(r => (decimal?)r.IncomeAmount).FirstOrDefault(),
                              Reversed = _db.SaleChequeCancellations.Where(c => c.ReturnTransactionId == link.Doc.Id).Select(c => (decimal?)c.ReversedIncomeDelta).FirstOrDefault() })
            .ToListAsync();
        var ids = rows.Select(r => r.Id).ToList();
        var quantities = (await _db.TransactionLines.AsNoTracking().Where(l => ids.Contains(l.TransactionId))
            .Select(l => new { l.TransactionId, l.Quantity }).ToListAsync()).ToLookup(l => l.TransactionId);
        return rows.Select(r => new PeriodReturnRow(r.Id, r.Number, r.SourceId, r.SourceNumber, r.PartyId ?? 0,
            r.WarehouseId, r.Date, quantities[r.Id].Count(), quantities[r.Id].Sum(l => l.Quantity), r.Amount,
            r.Income ?? Math.Max(0m, -(r.Reversed ?? 0m)), r.Reversed.HasValue)).ToList();
    }

    private sealed class TransactionReportRow
    {
        public TransactionType Type { get; set; }
        public DateTime Date { get; set; }
        public decimal Amount { get; set; }
        public int? ReferrerId { get; set; }
    }
}
