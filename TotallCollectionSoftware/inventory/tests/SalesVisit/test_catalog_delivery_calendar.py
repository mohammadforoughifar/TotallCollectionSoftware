"""The photo-style order drawer must not trap its fixed-position date calendar."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2] / 'src/Inventory.Client'
CSS = (ROOT / 'wwwroot/css/app.css').read_text(encoding='utf-8')
CATALOG = (ROOT / 'Pages/SalesVisit/VisitCatalog.razor').read_text(encoding='utf-8')


class CatalogDeliveryCalendar(unittest.TestCase):
    def test_delivery_date_stays_inside_cart_and_uses_shared_picker(self):
        cart = CATALOG.split('<aside class="catord-cart', 1)[1]
        self.assertIn('<DatePicker @bind-Value="deliveryDate" />', cart.split('catord-cart-body', 1)[0])

    def test_open_drawer_has_no_transform_or_clipping_ancestor(self):
        # translateY(0) still establishes a containing block for position:fixed!
        mobile = CSS.split('/* ---------- واکنش‌گرا ---------- */', 1)[1]
        self.assertIn('transform: translateY(105%);', mobile)
        self.assertIn('.catord-cart.is-open { transform: none; transition: none; overflow: visible; }', mobile)
        self.assertIn('.catord-cart-body { min-height: 0; }', mobile)
        self.assertIn('.catord-cart .dp-popover { overflow-y: auto;', mobile)


if __name__ == '__main__':
    unittest.main()
