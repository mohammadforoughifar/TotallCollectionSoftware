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
        self.assertIn('viewing = document', page)
        self.assertNotIn('api/shop/scrap/drafts', page)
        self.assertNotIn('ScrapDraft', page)
        self.assertNotIn('پیش‌نویس', page)
        self.assertIn('PostAsync<ScrapPostResult>("api/shop/scrap", pendingPost)', page)
        self.assertIn('AddLine', page)
        self.assertIn('pendingPost is null ? "ثبت" : "تلاش مجدد"', page)
        self.assertIn('data-hotkey="f1"', page)
        self.assertIn('PendingPostStorageKey', page)
        self.assertIn('ScrapPrint.Build(document, profile, paper)', page)
        self.assertIn('shopPrintPreview.choosePaper', page)
        self.assertIn('shopPrintPreview.openHtml', page)
        self.assertIn('api/shop/scrap/costing-method', page)
        self.assertIn('روش قیمت‌گذاری: @CostingMethodTitle', page)
        controller = (ROOT / 'Inventory.Api/Controllers/Sales/ScrapController.cs').read_text()
        self.assertIn('[HttpGet("costing-method")]', controller)
        self.assertIn('new ShopCostingMethodDto { Method = settings.CostingMethod }', controller)
        self.assertIn('PostScrapAsync(input)', controller)
        self.assertNotIn('StatusCodes.Status410Gone', controller)
        self.assertIn('"Scrap.Manage"', controller)
        self.assertNotIn('[HttpGet("drafts")]', controller)
        self.assertNotIn('[HttpPost("drafts")]', controller)
        self.assertIn('ثبت شد و موجودی کسر شد', page)
        self.assertGreaterEqual(page.count('Print(item)'), 2)
        self.assertIn('printing', page)

if __name__ == '__main__':
    unittest.main()
