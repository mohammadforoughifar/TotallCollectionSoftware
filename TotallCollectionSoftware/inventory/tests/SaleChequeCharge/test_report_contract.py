"""Safeguard sales report filter wiring; this does not execute EF/Razor."""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / 'src'
def read(path):
    return (ROOT / path).read_text(encoding='utf8')

class ReportContract(unittest.TestCase):
    def test_filter_reaches_both_endpoints_and_services(self):
        for path in ('Inventory.Api/Controllers/Sales/OrdersController.cs',
                     'Inventory.Api/Controllers/Reports/OperationsReportsController.cs',
                     'Inventory.Api/Services/Catalog/InventoryService.cs',
                     'Inventory.Api/Services/Reports/OperationsReportsService.cs',
                     'Inventory.Client/Services/InventoryApiServices.cs'):
            self.assertIn('hasChequeIncome', read(path), path)
        ui = read('Inventory.Client/Pages/Operations/OperationsOrderReport.razor')
        self.assertIn('OrderReportLedger Events="summary.Events"', ui)
        self.assertNotIn('OrderSvc.GetOrdersAsync', ui)
        self.assertIn('warehouseId, SelectedChequeIncome', ui)
        self.assertIn('detail.GoodsAmount + detail.ReturnedGoodsAmount', ui)
        self.assertIn('detail.IssuedChequeIncomeAmount.MoneyExact()', ui)
        self.assertIn('summary.TotalAmount.InvoiceMoney(isPurchase)', ui)

    def test_statistics_use_goods_without_income(self):
        s = read('Inventory.Api/Services/Reports/OperationsReportsService.cs')
        projection = read('Inventory.Api/Services/Reports/OrderReportProjection.cs')
        self.assertIn('var goods = t.Amount - (charge?.Amount ?? 0m)', s)
        self.assertIn('var issued = goods + (charge?.InitialAmount ?? 0m)', s)
        self.assertIn('includeChequeIncome ? e.GoodsWithVat : e.Row.Amount', projection)
        self.assertIn('includeChequeIncome ? issued.Sum(e => e.Row.Amount - e.GoodsWithVat) : 0m', projection)
        self.assertIn('report.GoodsAmount / report.DocumentCount', projection)
        self.assertIn('LineCount = issued.Sum(e => e.Row.LineCount)', projection)
        self.assertIn('issued.Sum(e => e.Row.Quantity) - returns.Sum(e => e.Row.Quantity)', projection)

if __name__ == '__main__': unittest.main()
