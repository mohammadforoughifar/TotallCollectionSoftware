"""Offline source-contract checks; runtime/API integration tests still require .NET."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
def read(path):
    return (ROOT / 'src' / path).read_text(encoding='utf-8')

class ExpenseContracts(unittest.TestCase):
    def test_report_deep_link_is_consumed_once_without_losing_initial_values(self):
        page = read('Inventory.Client/Pages/Finance/Expenses.razor')
        init = page.split('protected override async Task OnInitializedAsync()', 1)[1].split('private List<TrsAccount> AccountsForPayType()', 1)[0]
        for name in ('DocumentNumber', 'DocumentId', 'NewExpense'):
            self.assertIn('= ' + name + ';', init)
        for key in ('document', 'documentId', 'newExpense'):
            self.assertIn('["' + key + '"] = null', init)
        self.assertLess(init.index('var documentId = DocumentId;'), init.index('Nav.NavigateTo(cleanUri, replace: true);'))
        self.assertIn('GetUriWithQueryParameters', init)
        self.assertIn('ExpenseSvc.GetExpenseAsync(documentId.Value)', init)
        self.assertIn('search = documentNumber;', init)
        self.assertIn('else if (newExpense) OpenNew();', init)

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

    def test_receipt_write_permissions_accept_create_or_update(self):
        permissions = read('Inventory.Api/Infrastructure/ModulePermissionFilter.cs')
        self.assertIn('["ExpenseReceipts.Upload"] = new("Expenses", "Update")', permissions)
        self.assertIn('["ExpenseReceipts.Delete"] = new("Expenses", "Update")', permissions)
        self.assertIn('descriptor.ControllerName == "ExpenseReceipts"', permissions)
        self.assertIn('descriptor.ActionName is "Upload" or "Delete"', permissions)
        self.assertIn('permissions, "Expenses", "Create"', permissions)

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

    def test_shop_permissions_cover_new_actions_without_view_granting_write(self):
        auth = read('Inventory.Api/Infrastructure/ShopPermissionAuthorizer.cs')
        section = auth.split('if (module.Equals("Expenses"', 1)[1].split('// ViewProfit', 1)[0]
        for action in ('"ExportReport"', '"Payees"', '"Get"', '"ExpenseReceipts"', '"Upload"', '"Delete"'):
            self.assertIn(action, section)
        self.assertIn('known && Section(permissions, "Expenses", writeShop)', section)
        self.assertIn('var writeShop = !ShopSections.IsViewLike(action)', auth)

    def test_payee_suggestions_are_not_refiltered_by_browser_datalist(self):
        page = read('Inventory.Client/Pages/Finance/Expenses.razor')
        service = read('Inventory.Api/Services/Finance/ExpenseService.cs')
        self.assertNotIn('<datalist id="expense-payees">', page)
        self.assertIn('role="listbox"', page)
        self.assertIn('@onclick="() => ChoosePayee(name)"', page)
        self.assertIn('payeeSearchVersion++', page)
        self.assertIn("Replace('ي', 'ی').Replace('ك', 'ک')", service)
        self.assertIn('StringSplitOptions.RemoveEmptyEntries', service)

    def test_receipt_async_operations_do_not_close_or_switch_target_mid_upload(self):
        page = read('Inventory.Client/Pages/Finance/Expenses.razor')
        self.assertIn('if (!saving && !receiptLoading) { showForm = false; ResetReceipt(); }', page)
        self.assertIn('if (!receiptLoading) { chequeDetail = null; ResetReceipt(); }', page)
        self.assertIn('chequeDetail?.Id != id || version != receiptVersion', page)
        self.assertIn('if (version != receiptVersion) return;', page)
        self.assertIn('@key="receiptInputVersion"', page)

    def test_shop_expenses_do_not_post_to_erp_accounting(self):
        # Bank/cash and shop cheque treasury are deliberately retained; they are
        # not ERP general-ledger vouchers. This checks the expense-specific paths.
        for path in ('Inventory.Api/Services/Finance/ExpenseService.cs',
                     'Inventory.Api/Services/Finance/ShopExpenseChequeService.cs',
                     'Inventory.Api/Controllers/Finance/ExpensesController.cs',
                     'Inventory.Api/Controllers/Finance/ExpenseReceiptsController.cs'):
            text = read(path)
            for erp_symbol in ('AccVoucher', 'AccAccount', 'AccountingService', 'AccountingApi'):
                self.assertNotIn(erp_symbol, text, f'{path}: {erp_symbol}')
        cheque = read('Inventory.Api/Services/Finance/ShopExpenseChequeService.cs')
        self.assertIn('TrsVoucher', cheque)  # existing shop treasury behavior stays intact

    def test_shop_expense_routes_do_not_require_erp_section(self):
        sections = read('Inventory.Shared/ShopSections.cs')
        expense = sections.split('new("Expenses"', 1)[1].split('new("', 1)[0]
        self.assertIn('Array.Empty<string>()', expense)
        self.assertIn('"expenses"', expense)
        self.assertIn('"operations/reports/expenses"', expense)
        auth = read('Inventory.Api/Infrastructure/ShopPermissionAuthorizer.cs')
        self.assertIn('known && Section(permissions, "Expenses", writeShop)', auth)
        # Received-cheque operations intentionally retain their shop sale/installment checks.
        self.assertIn('Section(permissions, "Sale", true) || Section(permissions, "Installments", true)', auth)

    def test_report_uses_document_id(self):
        report = read('Inventory.Client/Pages/Operations/ExpenseReport.razor')
        page = read('Inventory.Client/Pages/Finance/Expenses.razor')
        self.assertIn('&documentId={row.Id}', report)
        self.assertIn('await ExpenseSvc.GetExpenseAsync(documentId.Value)', page)

if __name__ == '__main__':
    unittest.main()
