from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / 'src'

class DirectScrapPostContract(unittest.TestCase):
    def test_post_is_atomic_and_idempotent(self):
        service = (SRC / 'Inventory.Api/Services/Catalog/InventoryService.ScrapPost.cs').read_text()
        self.assertIn('BeginTransactionAsync(IsolationLevel.Serializable)', service)
        self.assertIn('ReturnOperationId = input.OperationId', service)
        self.assertIn('GetSellableQuantitiesAsync(input.Date, warehouse.Id, productIds)', service)
        self.assertIn('group.Sum(l => l.Quantity)', service)
        self.assertIn('await RecalcStockAsync(warehouse.Id, group.Key)', service)
        self.assertIn('await tx.CommitAsync()', service)
        self.assertIn('await tx.RollbackAsync()', service)
        self.assertIn('prior.Type != TransactionType.Scrap', service)

    def test_controller_posts_directly_without_draft_routes(self):
        controller = (SRC / 'Inventory.Api/Controllers/Sales/ScrapController.cs').read_text()
        self.assertIn('[HttpPost]', controller)
        self.assertIn('PostScrapAsync(input)', controller)
        self.assertIn('requestRejected = true', controller)
        self.assertIn('[HttpPost("{id:int}/returns")]', controller)
        self.assertIn('[HttpGet("report")]', controller)
        self.assertNotIn('[HttpGet("drafts")]', controller)
        self.assertNotIn('[HttpPost("drafts")]', controller)

    def test_ui_keeps_exact_pending_operation_for_retries(self):
        page = (SRC / 'Inventory.Client/Pages/Shop/Scrap.razor').read_text()
        self.assertIn('localStorage.setItem", PendingPostStorageKey', page)
        self.assertIn('RecoverPendingPostAsync', page)
        self.assertIn('PostAsync<ScrapPostResult>("api/shop/scrap", pendingPost)', page)
        self.assertIn('تلاش مجدد', page)
        self.assertIn('data-hotkey="f1"', page)
        self.assertIn('pendingPost is null ? "ثبت"', page)
        self.assertNotIn('پیش‌نویس', page)
        self.assertNotIn('ScrapDraft', page)

    def test_interactive_preview_supports_direct_post_and_f1(self):
        preview = (ROOT.parents[1] / 'preview/scrap/app.js').read_text()
        self.assertIn('id="saveDirect"', preview)
        self.assertIn("e.key==='F1'&&!$('#modal').hidden", preview)
        self.assertIn('>ثبت</button>', preview)
        self.assertNotIn('ذخیره پیش‌نویس', preview)
        self.assertNotIn("status==='draft'", preview)
        self.assertNotIn('پیش‌نویس', preview)

if __name__ == '__main__':
    unittest.main()
