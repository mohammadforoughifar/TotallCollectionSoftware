from pathlib import Path
import unittest
ROOT = Path(__file__).resolve().parents[2] / 'src/Inventory.Client'
PAGE = (ROOT / 'Pages/Orders/OrderForm.razor').read_text()
CSS = (ROOT / 'Pages/Orders/OrderForm.razor.css').read_text()
class HistoryButtonTests(unittest.TestCase):
    def test_button_and_delete_share_action_row(self):
        actions = PAGE.split('<div class="order-line-actions">')[1].split('</div>')[0]
        self.assertIn('data-order-purchase-price-history', actions)
        self.assertIn('RemoveLine(l)', actions)
        self.assertIn('SaleActionsColumnRem = 6m', PAGE)
        self.assertIn('flex-wrap: nowrap', CSS)
    def test_footer_is_compact_and_local(self):
        self.assertIn('class="invoice-footer-actions"', PAGE)
        footer = PAGE.split('class="invoice-footer-actions"')[1].split('</Footer>')[0]
        self.assertNotIn('me-auto', footer)
        self.assertIn('.invoice-footer-actions > .btn { flex: 0 0 auto; width: auto;', CSS)
        self.assertIn('min-height: 40px', CSS)
    def test_button_is_a_minimal_icon_only(self):
        # دکمه فقط یک آیکون مینیمال است؛ نه برچسب متنی، نه نشان F8.
        button = PAGE.split('data-order-purchase-price-history', 1)[1].split('</button>', 1)[0]
        self.assertIn('<i class="bi bi-clock-history text-primary" aria-hidden="true"></i>', button)
        self.assertNotIn('<kbd', button)
        self.assertNotIn('<span', button)
        self.assertNotIn('F8', button)
        self.assertIn('title="تاریخچهٔ کامل قیمت خرید این کالا"', button)
        self.assertIn('aria-label="تاریخچهٔ قیمت خرید این کالا"', button)
    def test_price_history_button_moved_into_each_product_row(self):
        # تاریخچهٔ قیمت در هر ردیف کالا برای همان کالا باز می‌شود، نه به‌صورت فهرست سراسری.
        self.assertNotIn('data-order-all-last-purchases', PAGE)
        self.assertNotIn('آخرین خرید همهٔ کالاها', PAGE)
        self.assertNotIn('ShowLastPurchases()', PAGE)
        self.assertIn('data-order-add-line data-hotkey="f2"', PAGE)
        self.assertIn('@onclick="() => ShowPurchasePriceHistory(l.ProductId)"', PAGE)
    def test_keyboard_and_permissions(self):
        self.assertIn('Type == TransactionType.Sale && CanSeeProfit && l.ProductId > 0 && !IsServiceProduct(l.ProductId)', PAGE)
        js=(ROOT/'wwwroot/js/order-entry.js').read_text()
        self.assertNotIn("event.key === 'F7' && isInvoice", js)
        self.assertIn("event.key === 'F7' && !modal", js)
        self.assertIn("row.querySelector('[data-order-purchase-price-history]')", js)

    def test_modal_shows_full_history_not_only_the_last_purchase(self):
        # فهرست از زمان کالا باز می‌شود: خلاصهٔ نخستین/آخرین خرید و نام سرویس، نه فقط عدد آخرین خرید.
        self.assertIn('data-price-history-summary', PAGE)
        self.assertIn('data-price-history-row="@row.LineId"', PAGE)
        self.assertIn('priceHistory.FirstPurchase', PAGE)
        self.assertIn('priceHistory.LastPurchase', PAGE)
        self.assertIn('priceHistory.AverageUnitCost', PAGE)
        self.assertIn('ShowPurchasePriceHistory(int productId)', PAGE)
if __name__ == '__main__': unittest.main()
