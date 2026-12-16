from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2] / 'src'

class ScrapUiContract(unittest.TestCase):
    def test_navigation_and_print_entry_points(self):
        menu = (ROOT / 'Inventory.Client/Layout/NavMenu.razor').read_text()
        section = menu[menu.index('gOpsActions ? "open"'):menu.index('ShopAccess.CanSee(Auth, "Repairs")', menu.index('gOpsActions ? "open"'))]
        self.assertIn('href="shop/scrap"', section)
        self.assertIn('ShopAccess.CanSee(Auth, "Scrap")', section)
        page = (ROOT / 'Inventory.Client/Pages/Shop/Scrap.razor').read_text()
        self.assertIn('viewing = doc', page)
        self.assertIn('ScrapPrint.Build(document, profile, paper)', page)
        self.assertIn('shopPrintPreview.choosePaper', page)
        self.assertIn('shopPrintPreview.openHtml', page)
        self.assertGreaterEqual(page.count('Print(item)'), 2)
        self.assertIn('printing', page)

if __name__ == '__main__':
    unittest.main()
