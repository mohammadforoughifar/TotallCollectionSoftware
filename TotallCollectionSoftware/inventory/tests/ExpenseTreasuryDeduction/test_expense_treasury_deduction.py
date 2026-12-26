"""Source contracts for: recording an ordinary expense deducts the bank/cash balance.

Root cause this guards against: ExpenseService.SaveExpenseAsync used to only
copy TrsAccountId/TrsAccountName onto the Expense row. Treasury balances are
computed (TreasuryBalanceCalculator) solely from confirmed TrsVoucher lines,
transfers and cleared cheques, so a selected account alone never moved the
balance. Ordinary expenses now create a confirmed Payment voucher in the same
Serializable transaction (same rules as replacement payment / issued-cheque
clearing in ShopExpenseChequeService), the account is required, edits keep the
voucher in sync, and deleting the expense removes its voucher.

Live .NET integration (real balance before/after) still requires a buildable
checkout; these checks pin the wiring so the deduction cannot silently regress.
"""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
S = ROOT / 'src'


def read(path):
    return (S / path).read_text(encoding='utf-8')


SERVICE = read('Inventory.Api/Services/Finance/ExpenseService.cs')
SAVE = SERVICE.split('public async Task<ExpenseDto> SaveExpenseAsync', 1)[1].split('public async Task DeleteExpenseAsync', 1)[0]
DELETE = SERVICE.split('public async Task DeleteExpenseAsync', 1)[1].split('public async Task<decimal> GetTotalAsync', 1)[0]
PAGE = read('Inventory.Client/Pages/Finance/Expenses.razor')
ENTITY = read('Inventory.Api/Entities/Finance/Expense.cs')
CONTEXT = read('Inventory.Api/Data/AppDbContext.cs')
SCHEMA = read('Inventory.Api/Data/ShopExpenseChequeSchemaV1.cs')
TREASURY = read('Inventory.Api/Services/Treasury/TreasuryService.cs')
CALCULATOR = read('Inventory.Api/Services/Treasury/TreasuryBalanceCalculator.cs')

ACCOUNT_REQUIRED = 'صندوق/بانک پرداخت را انتخاب کنید؛ مبلغ هزینه از موجودی همان حساب کسر می‌شود.'


class OrdinaryExpenseDeductsFromAccount(unittest.TestCase):
    def test_account_is_required_on_server_and_form(self):
        self.assertIn(ACCOUNT_REQUIRED, SAVE)
        self.assertIn(ACCOUNT_REQUIRED, PAGE)
        # فرم: انتخاب حساب پیش از فراخوانی API بررسی می‌شود
        self.assertLess(PAGE.index(ACCOUNT_REQUIRED), PAGE.index('await ExpenseSvc.SaveExpenseAsync(form)'))
        self.assertIn('صندوق / بانک پرداخت <span class="text-danger">*</span>', PAGE)
        self.assertIn('مبلغ هزینه از موجودی همین حساب کسر می‌شود.', PAGE)

    def test_confirmed_payment_voucher_is_created_with_the_expense(self):
        for part in ('IsolationLevel.Serializable',
                     'TreasuryStatus.Confirmed',
                     'Kind = TreasuryKind.Payment',
                     'entity.PaymentVoucher = voucher',
                     'await transaction.CommitAsync()'):
            self.assertIn(part, SAVE)
        # سطر سند روی همان حساب انتخاب‌شده و با ابزار متناسب با روش پرداخت است
        self.assertIn('TrsAccountId = account.Id, Amount = dto.Amount, Method = method', SAVE)
        self.assertIn('CashType.Cash => PayMethod.Cash', SAVE)
        self.assertIn('CashType.CardReader or CashType.CardTransfer => PayMethod.Card', SAVE)

    def test_dated_balance_and_company_checks_match_other_expense_payments(self):
        self.assertIn('VerifyCompanyOwnershipAsync', SAVE)
        self.assertIn('نوع حساب با روش پرداخت مطابقت ندارد.', SAVE)
        # سند تازه: کنترل پیش از درج با مبلغ کامل؛ سندِ اصلاح‌شده: پس از ذخیره با صفر
        self.assertIn('EnsureAvailableOnAndAfterAsync(_db, account.Id, date, dto.Amount)', SAVE)
        self.assertIn('EnsureAvailableOnAndAfterAsync(_db, account.Id, date, 0m)', SAVE)

    def test_edit_keeps_voucher_in_sync_without_renumbering(self):
        self.assertIn('Include(e => e.PaymentVoucher).ThenInclude(v => v!.Lines)', SAVE)
        self.assertIn('voucher.TotalAmount = dto.Amount;', SAVE)
        self.assertIn('voucher.Lines[0].TrsAccountId = account.Id;', SAVE)
        self.assertIn('voucher.Lines[0].Amount = dto.Amount;', SAVE)

    def test_delete_removes_voucher_so_balance_is_restored(self):
        self.assertIn('_db.TrsVoucherLines.RemoveRange(e.PaymentVoucher.Lines);', DELETE)
        self.assertIn('_db.TrsVouchers.Remove(e.PaymentVoucher);', DELETE)
        self.assertIn('await transaction.CommitAsync();', DELETE)

    def test_schema_and_model_link_the_voucher(self):
        self.assertIn('public int? PaymentVoucherId { get; set; }', ENTITY)
        self.assertIn('HasIndex(e => e.PaymentVoucherId).IsUnique()', CONTEXT)
        self.assertIn('HasForeignKey(e => e.PaymentVoucherId).OnDelete(DeleteBehavior.Restrict)', CONTEXT)
        self.assertIn('ADD COLUMN PaymentVoucherId INTEGER NULL', SCHEMA)          # SQLite
        self.assertIn("COL_LENGTH('dbo.Expenses','PaymentVoucherId')", SCHEMA)    # SQL Server
        self.assertIn('IX_Expenses_PaymentVoucherId', SCHEMA)

    def test_voucher_cannot_be_detached_from_treasury_side(self):
        self.assertIn('e.PaymentVoucherId == id', TREASURY)

    def test_balance_calculator_counts_the_voucher(self):
        # مانده از سطرهای سند پرداختِ قطعی کم می‌شود؛ همین مسیرِ خواندنِ موجودی است
        self.assertIn('l.TrsVoucher!.Status == TreasuryStatus.Confirmed', CALCULATOR)
        self.assertIn('mine.Where(l => l.Kind == TreasuryKind.Payment).Sum(l => l.Amount)', CALCULATOR)

    def test_expense_paths_still_do_not_post_to_erp(self):
        for erp_symbol in ('AccVoucher', 'AccAccount', 'AccountingService', 'AccountingApi'):
            self.assertNotIn(erp_symbol, SERVICE, erp_symbol)


if __name__ == '__main__':
    unittest.main()
