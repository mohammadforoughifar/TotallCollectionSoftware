"""قرارداد «تاریخچهٔ کامل قیمت خرید کالا» در فاکتور فروش (منبع، بدون اجرای Blazor).

این تست فقط پیوند لایه‌ها را می‌سنجد: دکمهٔ هر ردیف، مودال تاریخچه، سرویس کلاینت،
مسیر API و کوئری سرویس. اجرای واقعی Razor/EF و بررسی مجوزها به بیلد و تست یکپارچه نیاز دارد.
"""
from pathlib import Path
import re
import unittest

SRC = Path(__file__).resolve().parents[2] / 'src'
FORM = (SRC / 'Inventory.Client/Pages/Orders/OrderForm.razor').read_text(encoding='utf-8')
CSS = (SRC / 'Inventory.Client/Pages/Orders/OrderForm.razor.css').read_text(encoding='utf-8')
JS = (SRC / 'Inventory.Client/wwwroot/js/order-entry.js').read_text(encoding='utf-8')
CLIENT_API = (SRC / 'Inventory.Client/Services/IInventoryApi.cs').read_text(encoding='utf-8')
CLIENT_SERVICE = (SRC / 'Inventory.Client/Services/InventoryApiServices.cs').read_text(encoding='utf-8')
CONTROLLER = (SRC / 'Inventory.Api/Controllers/Sales/OrdersController.cs').read_text(encoding='utf-8')
SERVICE = (SRC / 'Inventory.Api/Services/Catalog/InventoryService.cs').read_text(encoding='utf-8')
SERVICE_IFACE = (SRC / 'Inventory.Api/Services/Catalog/IInventoryService.cs').read_text(encoding='utf-8')
AUTH = (SRC / 'Inventory.Api/Infrastructure/ShopPermissionAuthorizer.cs').read_text(encoding='utf-8')
DTO = (SRC / 'Inventory.Shared/Dtos/ShopPurchasePriceHistoryDtos.cs').read_text(encoding='utf-8')


class PriceHistoryContractTests(unittest.TestCase):
    def test_each_sale_row_opens_the_full_history_for_its_product(self):
        button = FORM.split('data-order-purchase-price-history', 1)[1].split('</button>', 1)[0]
        self.assertIn('ShowPurchasePriceHistory(l.ProductId)', button)
        guard = FORM.split('data-order-purchase-price-history', 1)[0][-400:]
        self.assertIn('Type == TransactionType.Sale && CanSeeProfit', guard)
        self.assertIn('!IsServiceProduct(l.ProductId)', guard)

    def test_f8_on_a_focused_row_opens_the_history(self):
        self.assertIn("row.querySelector('[data-order-purchase-price-history]')", JS)
        self.assertIn('if (priceHistory) actions = [priceHistory]', JS)
        self.assertNotIn('data-order-last-purchase', JS)

    def test_modal_is_a_full_timeline_from_the_first_purchase(self):
        modal = FORM.split('@if (showPurchasePriceHistory)', 1)[1].split('@if (purchaseFormOrder is not null)', 1)[0]
        for marker in ('priceHistory.FirstPurchase', 'priceHistory.LastPurchase', 'priceHistory.TotalCount',
                       'priceHistory.AverageUnitCost', 'priceHistory.MinUnitPrice', 'priceHistory.MaxUnitPrice',
                       'data-price-history-row="@row.LineId"', 'row.UnitPrice.MoneyExact()',
                       'row.NetUnitPrice', 'row.ChangeFromPrevious', 'row.ChangePercentFromPrevious',
                       'row.ReturnedQuantity', 'data-price-history-empty'):
            self.assertIn(marker, modal)
        # ردیف‌ها به ترتیب قدیمی‌به‌جدید و بدون سقفِ «فقط آخرین خرید» رندر می‌شوند.
        self.assertNotIn('TakeLast(1)', modal)
        # یک ردیف برای هر نوبت خرید، با شمارهٔ ترتیبی و پیوند سند.
        self.assertIn('@foreach (var row in FilteredPurchasePriceRows)', modal)
        self.assertIn('var rowNumber = priceHistory.Rows.IndexOf(row) + 1;', modal)
        self.assertIn('data-price-history-row="@row.LineId"', modal)

    def test_history_modal_can_reopen_the_purchase_document(self):
        self.assertIn('@onclick="() => OpenPurchaseForm(row.OrderId)"', FORM)
        method = FORM.split('private async Task OpenPurchaseForm(int purchaseId)', 1)[1].split('private void ClosePurchaseForm', 1)[0]
        self.assertIn('await OrderSvc.GetAsync(purchaseId)', method)
        self.assertIn('order.Type != TransactionType.Purchase', method)
        self.assertIn('showPurchasePriceHistory', method)

    def test_loading_errors_and_close_reset_session_state(self):
        method = FORM.split('private async Task ShowPurchasePriceHistory(int productId)', 1)[1].split('private async Task OpenPurchaseForm', 1)[0]
        self.assertIn('priceHistoryLoading = true', method)
        self.assertIn('priceHistoryError = "دریافت تاریخچهٔ قیمت خرید ناموفق بود: " + ex.Message', method)
        self.assertIn('version != priceHistoryVersion', method)
        close = FORM.split('private void ClosePurchasePriceHistory()', 1)[1].split('/// <summary>سود تخمینی سطر', 1)[0]
        for reset in ('priceHistoryVersion++', 'showPurchasePriceHistory = false', 'priceHistory = null',
                      'priceHistoryError = null', 'priceHistorySearch = ""'):
            self.assertIn(reset, close)

    def test_client_and_api_wire_the_same_contract(self):
        self.assertIn('Task<ProductPurchasePriceHistoryDto> GetPurchasePriceHistoryAsync(int productId, int take = 200);', CLIENT_API)
        self.assertIn('api/orders/purchase-price-history?productId={productId}&take={take}', CLIENT_SERVICE)
        self.assertIn('Task<ProductPurchasePriceHistoryDto> GetPurchasePriceHistoryAsync(int productId, int take = 200);', SERVICE_IFACE)
        self.assertIn('[HttpGet("purchase-price-history")]', CONTROLLER)
        endpoint = CONTROLLER.split('[HttpGet("purchase-price-history")]', 1)[1].split('/// <summary>دریافت یک سند.', 1)[0]
        self.assertIn('CanSeeProfitAsync()', endpoint)
        self.assertIn('StatusCode(403', endpoint)
        self.assertIn('GetPurchasePriceHistoryAsync(productId, take)', endpoint)

    def test_history_is_permission_scoped_on_the_server(self):
        section = AUTH.split('ControllerName != "Orders"', 1)[1]
        self.assertIn('name == "LastPurchase" || name == "PurchasePriceHistory"', section)
        self.assertIn('return !write && Section(permissions, "Sale", false);', section)

    def test_service_returns_every_valid_purchase_newest_first(self):
        method = SERVICE.split('public async Task<ProductPurchasePriceHistoryDto> GetPurchasePriceHistoryAsync', 1)[1].split('public async Task<decimal> SuggestPriceAsync', 1)[0]
        # همهٔ ردیف‌های خرید کالا، نه فقط آخرین سند؛ برگشت خدماتی و افتتاحیه کنار می‌روند.
        self.assertIn('where l.ProductId == productId && !l.NonStockReturn && t.Type == TransactionType.Purchase', method)
        self.assertIn('!IsOpeningDocument(r.Description)', method)
        self.assertIn('OrderBy(r => r.Date.Date).ThenBy(r => r.OrderId).ThenBy(r => r.LineId)', method)
        self.assertIn('row.ChangeFromPrevious = row.UnitPrice - previous.UnitPrice', method)
        self.assertIn('row.ChangePercentFromPrevious', method)
        # خلاصه روی همهٔ خریدها، حتی وقتی سقف ردیف‌ها اعمال شده است.
        self.assertIn('result.Truncated = rows.Count > take;', method)
        self.assertIn('var totalQuantity = rows.Where', method)
        self.assertIn('result.AverageUnitCost', method)
        self.assertIn('NetUnitPrice = source.Quantity > 0m ? net / source.Quantity : null', SERVICE)
        # یک کالا با چند خرید در چند سند -> چند ردیف؛ هیچ گروه‌بندی/فقط‌آخری در سرویس نیست.
        self.assertNotIn('GroupBy', method)
        # ترتیب نمایش: جدیدترین خرید در بالا. ترتیب زمانی فقط داخل محاسبه لازم است و
        # فهرست در پایان معکوس می‌شود (تغییر قیمت باید نسبت به خرید قبلیِ همان زمان باشد).
        self.assertIn('result.Rows.Reverse();', method)
        self.assertLess(method.index('row.ChangeFromPrevious ='), method.index('result.Rows.Reverse();'))
        self.assertLess(method.index('result.Rows[0].IsFirst = !result.Truncated;'), method.index('result.Rows.Reverse();'))

    def test_service_keeps_summary_complete_when_rows_are_capped(self):
        method = SERVICE.split('public async Task<ProductPurchasePriceHistoryDto> GetPurchasePriceHistoryAsync', 1)[1].split('public async Task<decimal> SuggestPriceAsync', 1)[0]
        # وقتی فهرست کوتاه می‌شود، نخستین/آخرین خرید خلاصه هم باید نام تأمین‌کننده و برگشتی داشته باشند.
        self.assertIn('var referenced = new List<PurchasePriceHistorySource>(kept);', method)
        self.assertIn('if (rows.Count > 0) { referenced.Add(rows[0]); referenced.Add(rows[^1]); }', method)
        self.assertIn('var warehouseIds = referenced.Select(r => r.WarehouseId).Distinct().ToList();', method)
        # برگشت فقط به سند خرید خودش نسبت داده می‌شود، مثل بقیهٔ گزارش‌های برگشت.
        self.assertIn('sourceOrder == item.ReturnOrderId', method)
        # ردیف کوتاه‌شده نباید «نخستین خرید» برچسب بخورد.
        self.assertIn('result.Rows[0].IsFirst = !result.Truncated;', method)

    def test_service_dto_exposes_first_and_last_purchase(self):
        for member in ('Rows', 'TotalCount', 'Truncated', 'AverageUnitCost', 'MinUnitPrice', 'MaxUnitPrice',
                       'FirstPurchase', 'LastPurchase'):
            self.assertRegex(DTO, rf'public [\w<>?]+ {member} \{{ get; set; \}}')
        for member in ('OrderId', 'LineId', 'DocumentNumber', 'Date', 'PartyName', 'Quantity', 'UnitPrice',
                       'NetAmount', 'NetUnitPrice', 'ReturnedQuantity', 'IsFirst', 'IsLast',
                       'ChangeFromPrevious', 'ChangePercentFromPrevious'):
            self.assertIn(f'public ', DTO)
            self.assertRegex(DTO.split('class ProductPurchasePriceHistoryRow', 1)[1], rf'public [\w<>?]+ {member} \{{ get; set; \}}')

    def test_summary_and_table_have_local_styles(self):
        self.assertIn('.price-history-summary', CSS)
        self.assertIn('.price-history-table', CSS)

    def test_previous_last_purchase_ui_is_gone(self):
        self.assertNotIn('LastPurchaseModalTitle', FORM)
        self.assertNotIn('CloseLastPurchases', FORM)
        self.assertNotIn('lastPurchaseRows', FORM)
        self.assertNotIn('LoadLastPurchaseRowsAsync', FORM)


if __name__ == '__main__':
    unittest.main()
