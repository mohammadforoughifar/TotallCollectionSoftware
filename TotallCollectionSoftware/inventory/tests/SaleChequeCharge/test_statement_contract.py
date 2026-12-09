"""Contract checks only; the EF statement probe must also be run with .NET."""
import unittest
from pathlib import Path
ROOT = Path(__file__).resolve().parents[2] / 'src'
class StatementContract(unittest.TestCase):
    def test_detail_keeps_charge_separate_from_goods_and_balance(self):
        source = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.cs').read_text(encoding='utf8')
        detail = source[source.index('public async Task<PartyStatementDetailDto> GetPartyStatementDetailAsync'):]
        for part in ('LoadChequeStatementHistoryAsync(new[] { partyId })', 'saleHistory?.CurrentIncome',
                     'saleHistory?.InitialIncome', 'result.SaleGoodsTotal += debit', 'result.SaleChequeIncomeTotal += income',
                     'Title = "تاخیر تادیه چک"', 'Title = "تعدیل تاخیر تادیه چک"',
                     'result.SaleChequeIncomeTotal += adjustment.Amount', 'result.TotalDebit += income',
                     'saleHistory is not null ? t.CashAmount :', '"لغو وصول چک" : "وصول چک"', 'activeOrdinaryCheques.GetValueOrDefault(t.Id)'):
            self.assertIn(part, detail)
        integrity = (ROOT / 'Inventory.Api/Services/Invoicing/SaleChequeShopLedgerIntegrity.cs').read_text(encoding='utf8')
        self.assertIn('events.Sum(e => e.IncomeDelta) != charge.Amount - charge.CustomerCredit', integrity)
        self.assertIn('Matches(r.SaleChequeChargeEventId', integrity)
        self.assertIn('allowUnpostedLegacy', integrity)

    def test_last_day_is_inclusive_in_summary_and_detail(self):
        source = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.cs').read_text(encoding='utf8')
        reports = source[source.index('public async Task<PartyStatementReportDto> GetPartyStatementSummaryReportAsync'):]
        self.assertGreaterEqual(reports.count('t.Date.Date <= to.Value.Date'), 2)
        self.assertGreaterEqual(reports.count('t.Date.Date < from.Value.Date'), 2)
        self.assertIn('adjustment.Date.Date <= to.Value.Date', reports)
        self.assertIn('x.Date.Date < from.Value.Date', reports)

    def test_customer_list_uses_verified_history_and_net_settlement(self):
        source = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.cs').read_text(encoding='utf8')
        section = source[source.index('public async Task<List<Party>> GetPartiesAsync'):source.index('public async Task<Party> SavePartyAsync')]
        for item in ('LoadChequeStatementHistoryAsync(ids)', 'history.Adjustments.Sum(a => a.Amount)',
                     'history.Receipts.Sum(r => r.Amount)', 't.Amount - Math.Max(0, t.SettledAmount)',
                     '-t.Amount - purchaseInterestByTxn.GetValueOrDefault(t.Id) + Math.Max(0, t.SettledAmount)'):
            self.assertIn(item, section)

    def test_dashboard_does_not_subtract_cash_or_cheque_receipts_twice(self):
        source = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.cs').read_text(encoding='utf8')
        dashboard = source[source.index('public async Task<AdminDashboard> GetAdminDashboardAsync'):source.index('public async Task<SaleChequeReschedulePreview> PreviewSaleChequeRescheduleAsync')]
        self.assertIn('t.Amount - customerCredit - CashOf(t) - ChequeOf(t) - InstOf(t)', dashboard)
        self.assertIn('t.SettledAmount - CashOf(t) - paidInstallments - collectedCheques.GetValueOrDefault(t.Id)', dashboard)
        self.assertIn('Amount = outstandingCredit', dashboard)
        self.assertIn('if (outstandingCredit == 0) continue', dashboard)

    def test_confirmed_credit_return_invoices_flow_into_party_ledger(self):
        source = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.cs').read_text(encoding='utf8')
        helper = source[source.index('private async Task<Dictionary<int, List<PartyFacInvoiceStatementEvent>>>'):
                        source.index('public async Task<PartyStatementReportDto> GetPartyStatementSummaryReportAsync')]
        self.assertIn('InvoiceKind.Sale or InvoiceKind.PurchaseReturn', helper)
        self.assertIn('InvoiceKind.SaleReturn', helper)
        self.assertIn('InvoiceKind.PurchaseReturn', helper)
        self.assertIn('i.Status == InvoiceStatus.Confirmed', helper)
        self.assertIn('i.Settlement == SettlementType.Credit', helper)
        summary = source[source.index('public async Task<PartyStatementReportDto> GetPartyStatementSummaryReportAsync'):
                         source.index('public async Task<PartyStatementDetailDto> GetPartyStatementDetailAsync')]
        self.assertIn('facInvoiceEvents.GetValueOrDefault(p.Id)', summary)
        detail = source[source.index('public async Task<PartyStatementDetailDto> GetPartyStatementDetailAsync'):]
        self.assertIn('برگشت از فروش', detail)
        self.assertIn('برگشت از خرید', detail)
        self.assertIn('e.ReferenceNumber', detail)
        probe = (ROOT.parent / 'tests/ShopInvoiceEnhancements/Program.cs').read_text(encoding='utf8')
        self.assertIn('credit sale returns reduce customer receivable', probe)
        self.assertIn('credit purchase returns reduce supplier payable', probe)

    def test_ui_displays_period_sums(self):
        s = (ROOT / 'Inventory.Client/Pages/Operations/PartyStatementsReport.razor').read_text(encoding='utf8')
        self.assertIn('selectedPartyDetail.SaleGoodsTotal.MoneyExact()', s)
        self.assertIn('selectedPartyDetail.SaleChequeIncomeTotal.MoneyExact()', s)

    def test_statement_history_validation_is_batched_not_per_sale(self):
        inventory = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.cs').read_text(encoding='utf8')
        loader = inventory.split('private async Task<Dictionary<int, ChequeStatementHistory>> LoadChequeStatementHistoryAsync', 1)[1]
        loader = loader.split('private static string DescribeChequeIncome', 1)[0]
        self.assertIn('await SaleChequeSettlementLedger.EnsureStatementConsistencyAsync(_db, charges);', loader)
        self.assertNotIn('EnsureSettledAmountConsistentAsync(_db, sale', loader)
        ledger = (ROOT / 'Inventory.Api/Services/Invoicing/SaleChequeSettlementLedger.cs').read_text(encoding='utf8')
        self.assertIn('public static async Task EnsureStatementConsistencyAsync', ledger)
        self.assertIn('SaleChequeShopLedgerIntegrity.EnsureManyAsync(db, charges', ledger)

    def test_report_uses_the_shared_shop_calendar_size(self):
        report = (ROOT / 'Inventory.Client/Pages/Operations/PartyStatementsReport.razor').read_text(encoding='utf8')
        shop_page = (ROOT / 'Inventory.Client/Pages/Shop/Commissions.razor').read_text(encoding='utf8')
        css = (ROOT / 'Inventory.Client/wwwroot/css/app.css').read_text(encoding='utf8')
        self.assertEqual(report.count('<DatePicker '), 4)
        self.assertIn('<DatePicker @bind-Value="from" />', shop_page)
        popover = css[css.index('.dp-popover {'):css.index('.dp-head {')]
        self.assertIn('width: 292px;', popover)

    def test_summary_date_range_is_applied_and_period_movements_are_distinct(self):
        s = (ROOT / 'Inventory.Client/Pages/Operations/PartyStatementsReport.razor').read_text(encoding='utf8')
        self.assertIn('Value="fromDate" ValueChanged="OnFromDateChanged" AllowClear="true"', s)
        self.assertIn('Value="toDate" ValueChanged="OnToDateChanged" AllowClear="true"', s)
        self.assertIn('GetPartyStatementsSummaryAsync(t, from, to, search)', s)
        self.assertIn('GetPartyStatementDetailAsync(partyId, from, to)', s)
        self.assertIn('Value="detailFromDate" ValueChanged="OnDetailFromDateChanged" AllowClear="true"', s)
        self.assertIn('Value="detailToDate" ValueChanged="OnDetailToDateChanged" AllowClear="true"', s)
        self.assertIn('data-detail-date-range-filter', s)
        self.assertIn('ApplyDetailDateRangeAsync', s)
        self.assertIn('ResetDetailDateRangeAsync', s)
        self.assertIn('await LoadReportAsync();', s[s.index('private async Task OnFromDateChanged'):s.index('private void ApplyBalanceFilter')])
        self.assertIn('ResetDateRangeAsync', s)
        filter_row = s.split('<!-- نوار فیلترهای ارگونومیک و مدرن -->', 1)[1].split('<!-- جدول خلاصه مانده‌های کلی اشخاص -->', 1)[0]
        self.assertEqual(filter_row.count('col-6 col-md-4 col-xl-2'), 4)
        self.assertIn('col-12 col-md-4 col-xl-2">\n                <div class="d-flex gap-2">', filter_row)
        self.assertIn('item.PeriodDebit.Money()', s)
        self.assertIn('item.PeriodCredit.Money()', s)
        self.assertNotIn('item.TotalDebit.Money()', s)
        self.assertNotIn('item.TotalCredit.Money()', s)
if __name__ == '__main__': unittest.main()
