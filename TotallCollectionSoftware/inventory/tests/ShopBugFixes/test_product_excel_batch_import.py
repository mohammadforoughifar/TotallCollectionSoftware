"""Contract checks for bounded product Excel imports (run even without dotnet)."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2] / 'src'
API = ROOT / 'Inventory.Api'
CLIENT = ROOT / 'Inventory.Client'
SHARED = ROOT / 'Inventory.Shared'
SERVICE = (API / 'Services/Catalog/InventoryService.cs').read_text()
CONTROLLER = (API / 'Controllers/Catalog/ProductsController.cs').read_text()
PAGE = (CLIENT / 'Pages/Catalog/Products.razor').read_text()
CLIENT_SVC = (CLIENT / 'Services/InventoryApiServices.cs').read_text()
DTO = (SHARED / 'Dtos/CatalogDtos.cs').read_text()


class ProductExcelBatchImport(unittest.TestCase):
    def test_bounded_rows_and_continuation(self):
        self.assertIn('startRow.Value, 100', CONTROLLER)
        self.assertIn('startRow < 2 || maxRows < 1', SERVICE)
        self.assertIn('Math.Min(lastRow, (long)startRow + maxRows - 1)', SERVICE)
        self.assertIn('for (int r = startRow; r <= endRow; r++)', SERVICE)
        self.assertIn('result.NextRow = endRow < lastRow ? endRow + 1 : 0', SERVICE)
        self.assertIn('public int NextRow { get; set; }', DTO)
        self.assertIn('public int TotalRows { get; set; }', DTO)

    def test_import_preserves_existing_row_validation_and_stock_path(self):
        self.assertIn('SaveProductAsync(new Product', SERVICE)
        self.assertIn('}, idOnly: true);', SERVICE)
        self.assertIn('await CreateOrderAsync(new OrderCommand', SERVICE)
        self.assertIn('result.StockImported++', SERVICE)
        self.assertIn('result.StockFailed++', SERVICE)
        self.assertIn('result.Errors.Add($"سطر {r}:', SERVICE)
        self.assertIn('_db.ChangeTracker.Clear();', SERVICE)
        self.assertIn('var result = idOnly ? new Product { Id = entity.Id }', SERVICE)
        self.assertIn('openingStockPartyId ??= await ResolveOpeningStockPartyAsync()', SERVICE)

    def test_client_tracks_progress_without_auto_retrying_unknown_batches(self):
        self.assertIn('&startRow={startRow}', CLIENT_SVC)
        self.assertIn('while (nextRow > 0)', PAGE)
        self.assertIn('nextRow = batch.NextRow;', PAGE)
        self.assertIn('importResult.Errors.AddRange(batch.Errors)', PAGE)
        self.assertIn('importFile = null;', PAGE)
        self.assertIn('پیش از تلاش دوباره کالاهای ثبت‌شده را بررسی کنید', PAGE)
        self.assertNotIn('ImportExcelAsync(ms, importFile.Name, importWarehouseId, importKind)', PAGE)


if __name__ == '__main__':
    unittest.main()
