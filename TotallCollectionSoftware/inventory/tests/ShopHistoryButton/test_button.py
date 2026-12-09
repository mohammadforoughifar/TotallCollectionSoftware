from pathlib import Path
import unittest
ROOT = Path(__file__).resolve().parents[2] / 'src/Inventory.Client'
PAGE = (ROOT / 'Pages/Orders/OrderForm.razor').read_text()
CSS = (ROOT / 'Pages/Orders/OrderForm.razor.css').read_text()
class HistoryButtonTests(unittest.TestCase):
    def test_button_and_delete_share_action_row(self):
        actions = PAGE.split('<div class="order-line-actions">')[1].split('</div>')[0]
        self.assertIn('data-order-last-purchase', actions)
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
        button = PAGE.split('data-order-last-purchase', 1)[1].split('</button>', 1)[0]
        self.assertIn('<i class="bi bi-clock-history text-primary" aria-hidden="true"></i>', button)
        self.assertNotIn('<kbd', button)
        self.assertNotIn('<span', button)
        self.assertNotIn('F8', button)
        self.assertIn('title="آخرین فاکتور خرید این کالا"', button)
        self.assertIn('aria-label="آخرین خرید این کالا"', button)
    def test_last_purchase_button_moved_into_each_product_row(self):
        # «آخرین خرید کالاها» از نوار بالای اقلام برداشته شده و در هر ردیف کالا، برای همان کالا قرار دارد.
        self.assertNotIn('data-order-all-last-purchases', PAGE)
        self.assertNotIn('آخرین خرید همهٔ کالاها', PAGE)
        self.assertNotIn('ShowLastPurchases()', PAGE)
        self.assertIn('data-order-add-line data-hotkey="f2"', PAGE)
        self.assertIn('@onclick="() => ShowLastPurchase(l.ProductId)"', PAGE)
    def test_keyboard_and_permissions(self):
        self.assertIn('Type == TransactionType.Sale && CanSeeProfit && l.ProductId > 0 && !IsServiceProduct(l.ProductId)', PAGE)
        js=(ROOT/'wwwroot/js/order-entry.js').read_text()
        self.assertNotIn("event.key === 'F7' && isInvoice", js)
        self.assertIn("event.key === 'F7' && !modal", js)
if __name__ == '__main__': unittest.main()
