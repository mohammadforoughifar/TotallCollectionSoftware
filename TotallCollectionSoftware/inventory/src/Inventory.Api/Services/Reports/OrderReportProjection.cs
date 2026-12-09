using Inventory.Shared;
using Inventory.Shared.Dtos;

namespace Inventory.Api.Services.Reports;

/// <summary>Row.Amount includes the cheque component. Both it and GoodsWithVat are signed, on the posting date.</summary>
internal sealed record OrderReportEntry(OrderReportEvent Row, decimal GoodsWithVat);

/// <summary>One period ledger drives the KPIs, trend, and ranking; none is derived from a UI page of invoices.</summary>
internal static class OrderReportProjection
{
    internal static OperationsOrderReportDto Build(TransactionType type, DateTime? from, DateTime? to,
        List<OrderReportEntry> entries, bool includeChequeIncome, decimal purchaseInterest)
    {
        var issued = entries.Where(e => !e.Row.IsReturn).ToList();
        var returns = entries.Where(e => e.Row.IsReturn).ToList();
        // A goods/combined split is only returned to callers with the independent profit permission.
        decimal Basis(OrderReportEntry e) => includeChequeIncome ? e.GoodsWithVat : e.Row.Amount;
        var report = new OperationsOrderReportDto
        {
            Type = type, From = from, To = to, Events = entries.Select(e => e.Row).ToList(),
            DocumentCount = issued.Count, ReturnCount = returns.Count, LineCount = issued.Sum(e => e.Row.LineCount),
            TotalQuantity = issued.Sum(e => e.Row.Quantity) - returns.Sum(e => e.Row.Quantity),
            GrossAmount = issued.Sum(e => e.Row.Amount), ReturnAmount = -returns.Sum(e => e.Row.Amount),
            GoodsAmount = entries.Sum(Basis), PurchaseChequeInterestAmount = purchaseInterest,
            ChequeIncomeAmount = includeChequeIncome ? issued.Sum(e => e.Row.Amount - e.GoodsWithVat) : 0m,
            DailyTrend = GroupByDay(from, to, entries.Select(e => e.Row.Date))
        };
        report.TotalAmount = report.GrossAmount - report.ReturnAmount;
        report.AverageDocumentAmount = report.DocumentCount == 0 ? 0m : report.GoodsAmount / report.DocumentCount;
        report.Trend = entries.GroupBy(e => BucketStart(e.Row.Date, report.DailyTrend)).OrderBy(g => g.Key)
            .Select(g => new OperationsOrderTrendPoint
            {
                PeriodStart = g.Key, Label = PeriodLabel(g.Key, report.DailyTrend),
                DocumentCount = g.Count(e => !e.Row.IsReturn), ReturnCount = g.Count(e => e.Row.IsReturn),
                Gross = g.Where(e => !e.Row.IsReturn).Sum(Basis), Returned = -g.Where(e => e.Row.IsReturn).Sum(Basis),
                Amount = g.Sum(Basis)
            }).ToList();
        report.TopParties = entries.Where(e => e.Row.PartyId > 0).GroupBy(e => e.Row.PartyId)
            .Select(g => new OperationsPartyReportRow
            {
                PartyId = g.Key, PartyName = g.First().Row.PartyName,
                DocumentCount = g.Count(e => !e.Row.IsReturn), ReturnCount = g.Count(e => e.Row.IsReturn),
                LineCount = g.Where(e => !e.Row.IsReturn).Sum(e => e.Row.LineCount),
                TotalQuantity = g.Sum(e => e.Row.IsReturn ? -e.Row.Quantity : e.Row.Quantity), TotalAmount = g.Sum(Basis)
            }).OrderByDescending(p => p.TotalAmount).ThenBy(p => p.PartyName).ToList();
        return report;
    }

    internal static bool GroupByDay(DateTime? from, DateTime? to, IEnumerable<DateTime> dates)
    {
        var values = dates.Select(d => d.Date).ToList();
        var start = from?.Date ?? (values.Count > 0 ? values.Min() : DateTime.Today.AddDays(-29));
        var end = to?.Date ?? (values.Count > 0 ? values.Max() : DateTime.Today);
        return Math.Abs((end - start).TotalDays) + 1 <= 45;
    }

    internal static DateTime BucketStart(DateTime date, bool byDay)
    {
        if (byDay) return date.Date;
        var (year, month, _) = PersianDate.FromGregorian(date);
        return PersianDate.ToGregorian(year, month, 1);
    }

    internal static string PeriodLabel(DateTime date, bool byDay)
        => byDay ? PersianDate.ToShortFa(date) : PersianDate.MonthLabel(date);
}
