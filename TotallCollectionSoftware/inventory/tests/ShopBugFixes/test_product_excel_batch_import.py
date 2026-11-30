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
OPENING = (SHARED / 'OpeningBalanceEdit.cs').read_text()


class ProductExcelBatchImport(unittest.TestCase):
    def test_bounded_rows_and_continuation(self):
        self.assertIn('startRow.Value, 100', CONTROLLER)
        self.assertIn('startRow < 2 || maxRows < 1', SERVICE)
        self.assertIn('Math.Min(lastRow, (long)startRow + maxRows - 1)', SERVICE)
        self.assertIn('for (int r = startRow; r <= endRow; r++)', SERVICE)
        self.assertIn('result.NextRow = endRow < lastRow ? endRow + 1 : 0', SERVICE)
        self.assertIn('public int NextRow { get; set; }', DTO)
        self.assertIn('public int TotalRows { get; set; }', DTO)

    def test_import_creates_one_opening_purchase_after_all_rows(self):
        self.assertIn('SaveProductAsync(new Product', SERVICE)
        self.assertIn('}, idOnly: true);', SERVICE)
        row_loop = SERVICE.split('for (int r = startRow; r <= endRow; r++)', 1)[1].split(
            'public async Task<ExcelImportStockResult> CreateOpeningStockImportAsync', 1)[0]
        self.assertIn('result.StockLines.Add(new ExcelImportStockLine', row_loop)
        self.assertNotIn('CreateOrderAsync(', row_loop)
        self.assertIn('result.StockImported = 1;', SERVICE)
        self.assertIn('result.StockFailed = result.StockLines.Count;', SERVICE)
        self.assertIn('await CreateOrderAsync(new OrderCommand', SERVICE)
        self.assertIn('Type = TransactionType.Purchase', SERVICE)
        self.assertIn('[OPENING:STOCK]', SERVICE)
        self.assertIn('StockOpeningTitle = "موجودی اولیه"', OPENING)
        self.assertIn('OpeningBalanceSection.Stock => StockOpeningTitle', OPENING)
        self.assertIn('request.Lines.Select(l => new OrderLineInput', SERVICE)
        self.assertIn('IsolationLevel.Serializable', SERVICE)
        self.assertIn('t.Description == description', SERVICE)
        self.assertIn('await trx.CommitAsync();', SERVICE)
        self.assertIn('_db.ChangeTracker.Clear();', SERVICE)
        self.assertIn('var result = idOnly ? new Product { Id = entity.Id }', SERVICE)
        self.assertIn('.Include(t => t.Lines.Where(l => l.ProductId == productId))', SERVICE)
        self.assertIn('[HttpPost("import/stock")]', CONTROLLER)

    def test_client_tracks_progress_without_auto_retrying_unknown_batches(self):
        self.assertIn('&startRow={startRow}', CLIENT_SVC)
        self.assertIn('while (nextRow > 0)', PAGE)
        self.assertIn('nextRow = batch.NextRow;', PAGE)
        self.assertIn('importResult.Errors.AddRange(batch.Errors)', PAGE)
        self.assertIn('pendingStockRequest.Lines.AddRange(batch.StockLines)', PAGE)
        self.assertIn('await FinalizeOpeningStock();', PAGE)
        self.assertIn('CreateOpeningStockImportAsync(pendingStockRequest)', PAGE)
        self.assertIn('OperationId = Guid.NewGuid()', PAGE)
        self.assertIn('RetryOpeningStock', PAGE)
        self.assertIn('localStorage.setItem', PAGE)
        self.assertIn('localStorage.getItem', PAGE)
        self.assertIn('localStorage.removeItem', PAGE)
        self.assertIn('importStockStorageKey != await GetImportStockStorageKey()', PAGE)
        self.assertIn('PostLongAsync<ExcelImportStockResult>', CLIENT_SVC)
        self.assertIn('importFile = null;', PAGE)
        self.assertIn('پیش از تلاش دوباره کالاهای ثبت‌شده را بررسی کنید', PAGE)
        self.assertNotIn('ImportExcelAsync(ms, importFile.Name, importWarehouseId, importKind)', PAGE)


if __name__ == '__main__':
    unittest.main()
