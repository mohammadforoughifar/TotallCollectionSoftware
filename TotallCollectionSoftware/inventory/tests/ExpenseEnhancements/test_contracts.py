"""Offline source-contract checks; runtime/API integration tests still require .NET."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
def read(path):
    return (ROOT / 'src' / path).read_text(encoding='utf-8')

class ExpenseContracts(unittest.TestCase):
    def test_receipt_is_not_served_by_static_files(self):
        program = read('Inventory.Api/Program.cs')
        guard = program.index('path.StartsWithSegments("/uploads/expense-receipts"')
        self.assertLess(guard, program.index('app.UseStaticFiles('))

    def test_receipt_checks_expense_and_file_signature(self):
        controller = read('Inventory.Api/Controllers/Finance/ExpenseReceiptsController.cs')
        self.assertIn('[ModulePermission("Expenses")]', controller)
        self.assertEqual(controller.count('if (!await Exists(id)) return NotFound();'), 3)
        self.assertIn('ProductImageService.SniffImageFormat(data)', controller)
        self.assertIn('MaxBytes = 5 * 1024 * 1024', controller)
        self.assertIn('"expense-receipts"', controller)

    def test_receipt_permissions_are_update(self):
        permissions = read('Inventory.Api/Infrastructure/ModulePermissionFilter.cs')
        self.assertIn('["ExpenseReceipts.Upload"] = new("Expenses", "Update")', permissions)
        self.assertIn('["ExpenseReceipts.Delete"] = new("Expenses", "Update")', permissions)

    def test_export_uses_applied_filters_and_server_report(self):
        report = read('Inventory.Client/Pages/Operations/ExpenseReport.razor')
        api = read('Inventory.Api/Controllers/Finance/ExpensesController.cs')
        self.assertIn('appliedStart:yyyy-MM-dd', report)
        self.assertIn('Uri.EscapeDataString(appliedPayment)', report)
        self.assertIn('_svc.GetReportAsync(categoryId, from, to, payment)', api)
        self.assertIn('using var workbook = new XLWorkbook()', api)

    def test_receipt_failure_does_not_resubmit_expense(self):
        page = read('Inventory.Client/Pages/Finance/Expenses.razor')
        self.assertIn('سند هزینه ثبت شد، اما تغییر رسید ذخیره نشد', page)
        self.assertIn('showForm = false; await LoadCats(); await Load(); return;', page)
        self.assertIn('form.Id = created.Id;', page)
        self.assertIn('await SaveReceipt(form.Id)', page)

    def test_report_uses_document_id(self):
        report = read('Inventory.Client/Pages/Operations/ExpenseReport.razor')
        page = read('Inventory.Client/Pages/Finance/Expenses.razor')
        self.assertIn('&documentId={row.Id}', report)
        self.assertIn('await ExpenseSvc.GetExpenseAsync(DocumentId.Value)', page)

if __name__ == '__main__':
    unittest.main()
