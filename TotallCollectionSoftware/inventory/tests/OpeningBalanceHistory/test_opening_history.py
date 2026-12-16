"""Source-contract regressions; run with python3 -m unittest discover -s this directory."""
import unittest
from pathlib import Path

SRC = Path(__file__).resolve().parents[2] / 'src'

class OpeningHistoryTests(unittest.TestCase):
    def test_history_is_loaded_on_reopen(self):
        page = (SRC / 'Inventory.Client/Pages/Shop/OpeningBalanceWizard.razor').read_text()
        load = page.split('private async Task LoadDataAsync()', 1)[1].split('private async Task LoadOpeningHistoryAsync()', 1)[0]
        self.assertIn('var historyTask = LoadInitialHistoryAsync();', load)
        self.assertIn('await historyTask;', load)
        self.assertLess(load.index('loading = false;'), load.index('await historyTask;'))
        self.assertIn('openingOnly: true', page)
        self.assertIn('OpeningHistoryPageSize = 200', page)
        self.assertIn('LoadMoreOpeningHistoryAsync', page)
        self.assertIn('Task.WhenAll(saleTask, purchaseTask)', page)
        self.assertIn('recentPartyBalances.Clear();', page)
        self.assertIn('recentInstallmentOrders.Clear();', page)
        self.assertIn('recentStockLines.Clear();', page)
        self.assertIn('recentStockLines.AddRange', page)
        self.assertIn('ProductCode = line.ProductCode', page)
        self.assertIn('ProductCode = p.Code', (SRC / 'Inventory.Api/Services/Catalog/InventoryService.cs').read_text())
        self.assertIn('@sl.ProductCode', page)
        stock_save = page.split('private async Task SaveOpeningStockAsync()', 1)[1].split('private class PartyBalanceItem', 1)[0]
        self.assertIn('Date = DateTime.Now', stock_save)
        self.assertIn('Date = createdOrder.Date', stock_save)
        for kind in ('PARTY', 'INSTALLMENT', 'STOCK'):
            self.assertIn(f'Description = "[OPENING:{kind}] " +', page)
        self.assertNotIn('در این نشست', page)

    def test_initial_requests_are_concurrent_and_history_has_safe_loading_state(self):
        page = (SRC / 'Inventory.Client/Pages/Shop/OpeningBalanceWizard.razor').read_text()
        load = page.split('private async Task LoadDataAsync()', 1)[1].split('private async Task<List<TrsAccount>>', 1)[0]
        self.assertIn('Task.WhenAll(customersTask, suppliersTask, warehousesTask, accountsTask, chequesTask)', load)
        self.assertLess(load.index('var historyTask = LoadInitialHistoryAsync();'), load.index('await ProductSvc.GetProductsAsync(page: productPage, pageSize: 1000)'))
        self.assertIn('while (allProducts.Count < prods.TotalCount)', load)
        self.assertIn('productPage++', load)
        for handler in ('SavePartyBalanceAsync', 'GenerateInstallmentsAsync', 'SaveOpeningStockAsync'):
            self.assertIn(f'@onclick="{handler}" disabled="@(saving || historyLoading)"', page)
        self.assertEqual(page.count('@onclick="LoadInitialHistoryAsync" disabled="@saving"'), 3)
        self.assertIn('historyLoadFailed = true;', page)

    def test_initial_spinner_is_centered_above_loading_text(self):
        page = (SRC / 'Inventory.Client/Pages/Shop/OpeningBalanceWizard.razor').read_text()
        loading = page.split('@if (loading)', 1)[1].split('    else', 1)[0]
        self.assertIn('d-flex flex-column align-items-center text-center', loading)
        self.assertLess(loading.index('spinner-border'), loading.index('در حال بارگذاری اطلاعات پایه‌ای و حساب‌ها'))
        self.assertIn('role="status"', loading)

    def test_filter_is_applied_before_pagination_and_supports_legacy(self):
        service = (SRC / 'Inventory.Api/Services/Catalog/InventoryService.cs').read_text().split('public async Task<PagedResult<Order>> GetOrdersAsync(', 1)[1]
        self.assertLess(service.index('if (openingOnly)'), service.index('var total = await q.CountAsync();'))
        for legacy in ('OPN-SVC', 'OPN-GDS', 'مانده اقساط بدهی باز اول دوره', 'موجودی اولیه اول دوره انبار'):
            self.assertIn(legacy, service)

    def test_opening_history_uses_batched_lightweight_projection(self):
        service = (SRC / 'Inventory.Api/Services/Catalog/InventoryService.cs').read_text()
        listing = service.split('public async Task<PagedResult<Order>> GetOrdersAsync(', 1)[1].split('private async Task<Order> ToOrderDtoAsync', 1)[0]
        self.assertLess(listing.index('return await GetOpeningOrderSummariesAsync(q, total, page, pageSize);'),
                        listing.index('ToOrderDtoAsync(t, chargeBySale.GetValueOrDefault(t.Id))'))
        summary = listing.split('private async Task<PagedResult<Order>> GetOpeningOrderSummariesAsync(', 1)[1]
        self.assertIn('query.AsNoTracking()', summary)
        self.assertIn('.Skip(Paging.Offset(page, pageSize)).Take(pageSize)', summary)
        for collection in ('_db.TransactionLines.AsNoTracking()', '_db.Cheques.AsNoTracking()',
                           '_db.Installments.AsNoTracking()'):
            self.assertIn(collection, summary)
        for field in ('IsCancelled =', 'ShopCashLedgerEnabled =', 'SettledAmount =',
                      'ProductName = p.Name', 'IsCleared = c.IsCleared', 'IsPaid = i.IsPaid'):
            self.assertIn(field, summary)
        self.assertNotIn('ToOrderDtoAsync(', summary)

    def test_filter_is_forwarded_through_api(self):
        client = (SRC / 'Inventory.Client/Services/InventoryApiServices.cs').read_text()
        controller = (SRC / 'Inventory.Api/Controllers/Sales/OrdersController.cs').read_text()
        self.assertIn('&openingOnly={openingOnly.ToString().ToLowerInvariant()}', client)
        self.assertIn('hasChequeIncome, openingOnly);', controller)

if __name__ == '__main__':
    unittest.main()
