from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2] / 'src'

class ScrapReturnContract(unittest.TestCase):
    def test_return_uses_source_cost_and_cumulative_limit(self):
        service = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.ScrapReturn.cs').read_text()
        self.assertIn('IsolationLevel.Serializable', service)
        self.assertIn('ReturnOperationId == input.OperationId', service)
        self.assertIn('original.Quantity - returned.GetValueOrDefault(original.Id)', service)
        self.assertIn('UnitCostSnapshot = sourceLines[l.OriginalLineId].UnitCostSnapshot', service)
        self.assertIn('ReturnOfLineId = l.OriginalLineId', service)
        self.assertIn('await RecalcStockAsync(source.WarehouseId, productId)', service)
        self.assertNotIn('ShopCashLedgerEnabled = true', service)
        self.assertNotIn('گردش بعد از تاریخ برگشت وجود دارد', service)
        self.assertNotIn('برگشت کالای دارای گردش انبارداری مستقل هنوز پشتیبانی نمی‌شود', service)
        self.assertIn('ShopStockChronology.OrderForReplayAsync', (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.cs').read_text())

    def test_scrap_costing_combines_independent_warehouse_layers(self):
        scrap = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.Scrap.cs').read_text()
        draft = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.ScrapDraft.cs').read_text()
        self.assertIn('ComputeUnifiedShopCostAsync', scrap)
        self.assertIn('InvLedger.AsNoTracking()', scrap)
        self.assertIn('entry.QtyIn, entry.UnitCost', scrap)
        self.assertIn('GetUnifiedSaleCostMovesAsync', scrap)
        service = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.cs').read_text()
        self.assertIn('ComputeUnifiedShopCostAsync(sale', service)
        self.assertIn('ComputeUnifiedShopCostAsync', draft)
        self.assertNotIn('بهای کالای دارای گردش انبارداری هنوز برای ضایعات پشتیبانی نمی‌شود', scrap + draft)

    def test_return_is_an_incoming_movement_not_an_adjustment(self):
        shared = (ROOT / 'Inventory.Shared/SaleCostLayers.cs').read_text()
        self.assertIn('case TransactionType.SaleReturn:\n                case TransactionType.ScrapReturn:', shared)
        api = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.cs').read_text()
        self.assertIn('TransactionType.SaleReturn or TransactionType.ScrapReturn => balance + Quantity', api)
        warehouse = (ROOT / 'Inventory.Api/Services/Warehousing/WarehousingService.cs').read_text()
        self.assertIn('case TransactionType.ScrapReturn:\n                        ev.Nature = StockNature.Increase;', warehouse)

    def test_ui_retains_pending_id_for_safe_retry(self):
        page = (ROOT / 'Inventory.Client/Pages/Shop/Scrap.razor').read_text()
        self.assertIn('localStorage.setItem", ReturnStorageKey(returning.Id)', page)
        self.assertIn('localStorage.getItem", ReturnStorageKey(document.Id)', page)
        self.assertIn('catch (ApiException ex) when (ex.RequestRejected)', page)
        self.assertIn('OriginalLineId = r.Line.Id', page)
        controller = (ROOT / 'Inventory.Api/Controllers/Sales/ScrapController.cs').read_text()
        self.assertIn('[HttpPost("{id:int}/returns")]', controller)
        self.assertIn('catch (ScrapReturnRejectedException ex)', controller)

if __name__ == '__main__':
    unittest.main()
