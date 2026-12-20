from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2] / 'src'

class ScrapReportContract(unittest.TestCase):
    def test_report_uses_period_movements_and_historical_cost(self):
        source = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.ScrapReport.cs').read_text()
        self.assertIn('TransactionType.Scrap || t.Type == TransactionType.ScrapReturn', source)
        self.assertIn('t.Date >= start', source)
        self.assertIn('t.Date < end', source)
        self.assertIn('l.UnitCostSnapshot', source)
        self.assertNotIn('PurchasePrice', source)
        self.assertIn('entries.Count > maxLines', source)
        projection = (ROOT / 'Inventory.Shared/ScrapReportProjection.cs').read_text()
        self.assertIn('x.UnitCost is null or < 0', projection)
        self.assertIn('scrapValue.Value - returnValue.Value', projection)
        self.assertIn('g.Where(x => x.IsReturn).Sum(x => x.Quantity)', projection)

    def test_report_available_from_both_locations_and_scoped(self):
        menu = (ROOT / 'Inventory.Client/Layout/NavMenu.razor').read_text()
        self.assertIn('href="operations/reports/scrap"', menu)
        self.assertIn('"Expenses", "Repairs", "Scrap"', menu)
        section = (ROOT / 'Inventory.Shared/ShopSections.cs').read_text()
        self.assertIn('["shop/scrap", "operations/reports/scrap"]', section)
        page = (ROOT / 'Inventory.Client/Pages/Shop/Scrap.razor').read_text()
        self.assertIn('<ScrapReportPanel />', page)
        self.assertIn('role="tablist"', page)
        standalone = (ROOT / 'Inventory.Client/Pages/Operations/ScrapReport.razor').read_text()
        self.assertIn('<ScrapReportPanel />', standalone)
        controller = (ROOT / 'Inventory.Api/Controllers/Sales/ScrapController.cs').read_text()
        start = controller.index('[HttpGet("report")]')
        self.assertIn('[RequirePermission("Shop", "Scrap.View")]', controller[start:start+180])

if __name__ == '__main__':
    unittest.main()
