from pathlib import Path
import re
import sqlite3
import unittest

ROOT = Path(__file__).resolve().parents[2] / 'src'

class ScrapDraftContract(unittest.TestCase):
    def test_sqlite_schema_is_idempotent_and_cascades(self):
        source = (ROOT / 'Inventory.Api/Data/ScrapDraftSchemaV1.cs').read_text()
        commands = re.findall(r'ExecuteSqlRawAsync\(@"(.*?)"\)', source, re.S)
        self.assertGreaterEqual(len(commands), 3)
        db = sqlite3.connect(':memory:')
        db.execute('PRAGMA foreign_keys = ON')
        for _ in range(2):
            for command in commands[:3]:
                db.execute(command)
        db.execute("INSERT INTO ScrapDrafts (CompanyId,WarehouseId,Date,CreatedAt,Version) VALUES (1,2,'2026-01-01','2026-01-01','a')")
        for product in (1, 2):
            db.execute('INSERT INTO ScrapDraftLines (CompanyId,ScrapDraftId,ProductId,Quantity,ReasonId) VALUES (1,1,?,?,1)', (product, '2.5'))
        self.assertEqual(db.execute('SELECT COUNT(*) FROM ScrapDraftLines').fetchone()[0], 2)
        db.execute('DELETE FROM ScrapDrafts WHERE Id=1')
        self.assertEqual(db.execute('SELECT COUNT(*) FROM ScrapDraftLines').fetchone()[0], 0)

    def test_draft_storage_is_not_posting(self):
        service = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.ScrapDraft.cs').read_text()
        draft_save = service[service.index('public async Task<ScrapDraftDto> SaveScrapDraftAsync'):service.index('public async Task<ConfirmScrapDraftResult> ConfirmScrapDraftAsync')]
        self.assertNotIn('_db.Transactions.Add', draft_save)
        self.assertNotIn('RecalcStockAsync(', draft_save)
        self.assertIn('ValidateShopLineRulesAsync(validation, products)', draft_save)
        self.assertIn('IsolationLevel.Serializable', service)
        self.assertIn('draft.ConfirmationId != input.OperationId', service)
        self.assertIn('input.Version != draft.Version', service)
        context = (ROOT / 'Inventory.Api/Data/AppDbContext.cs').read_text()
        self.assertIn('Entity<ScrapDraft>().HasQueryFilter', context)
        self.assertIn('Entity<ScrapDraftLine>().HasQueryFilter', context)
        self.assertIn('Property(x => x.Version).IsConcurrencyToken()', context)
        self.assertIn('ScrapDraftSchemaV1.EnsureAsync(db)', (ROOT / 'Inventory.Api/Data/DbInitializer.cs').read_text())

if __name__ == '__main__':
    unittest.main()
