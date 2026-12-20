from pathlib import Path
import re
import sqlite3
import unittest

ROOT = Path(__file__).resolve().parents[2] / 'src'

class ScrapReasonContract(unittest.TestCase):
    def test_sqlite_schema_is_idempotent_and_company_scoped(self):
        source = (ROOT / 'Inventory.Api/Data/ScrapReasonSchemaV1.cs').read_text()
        statements = re.findall(r'ExecuteSqlRawAsync\(@"(.*?)"\)', source, re.S)
        self.assertGreaterEqual(len(statements), 2)
        db = sqlite3.connect(':memory:')
        for _ in range(2):
            for statement in statements[:2]:
                db.execute(statement)
        db.execute('INSERT INTO ScrapReasons (CompanyId, Name) VALUES (?, ?)', (1, 'شکستگی'))
        db.execute('INSERT INTO ScrapReasons (CompanyId, Name) VALUES (?, ?)', (2, 'شکستگی'))
        with self.assertRaises(sqlite3.IntegrityError):
            db.execute('INSERT INTO ScrapReasons (CompanyId, Name) VALUES (?, ?)', (1, 'شکستگی'))

    def test_reason_is_selected_and_snapshotted(self):
        service = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.Scrap.cs').read_text()
        self.assertIn('Description = reason', service)
        self.assertIn('Reason = l.Description', service)
        page = (ROOT / 'Inventory.Client/Pages/Shop/Scrap.razor').read_text()
        self.assertIn('api/shop/scrap/reasons', page)
        self.assertIn('@bind="form.ReasonId"', page)
        self.assertIn('form.ReasonId = reason.Id', page)
        context = (ROOT / 'Inventory.Api/Data/AppDbContext.cs').read_text()
        self.assertIn('Entity<ScrapReason>().HasQueryFilter', context)
        controller = (ROOT / 'Inventory.Api/Controllers/Sales/ScrapController.cs').read_text()
        self.assertIn('[RequirePermission("Shop", "Scrap.Manage")]', controller[controller.index('[HttpPost("reasons")]'):])
        self.assertIn('ScrapReasonSchemaV1.EnsureAsync(db)', (ROOT / 'Inventory.Api/Data/DbInitializer.cs').read_text())

if __name__ == '__main__':
    unittest.main()
