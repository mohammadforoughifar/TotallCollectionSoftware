"""Source regression contracts for the mixed expense payment (ترکیبی: چک + نقد).

«هزینه‌ها» must let the user pay part of an expense with an issued cheque and
the rest instantly (وجه نقد / کارت‌خوان / کارت به کارت) in ONE document:

1) shared rules live in Inventory.Shared.ExpenseMixedPayment (same messages on
   client and server): instant part > 0, < total, ≤ 2 decimals; cheque part =
   total − instant part; mixed is for ISSUED cheques only — spending a received
   cheque stays full-amount;
2) ExpenseChequeCreateCommand carries CashAmount/CashPayType/CashTrsAccountId;
   ShopExpenseChequeService.CreateAsync deducts the instant part immediately via
   a confirmed Payment voucher (same treasury path as ordinary expenses, with
   the dated-balance guard before AND after the in-transaction save) and keeps
   the cheque as the remainder; operation-id idempotency compares the cheque
   part, not the total;
3) replacement after a returned cheque pays only the unpaid cheque part
   (expense.Amount − PaymentVoucher.TotalAmount), never re-paying the instant
   part; legacy full-cheque expenses keep the old full-amount behavior;
4) integrity: cheque.Amount + cash part == expense.Amount, and the instant-part
   voucher must be a confirmed single-line Payment from the expense account;
5) the form offers «ترکیبی (چک + نقد)» with its own due-date warning, the list
   shows an extra instant-part badge, and the payment filter/export names the
   row «ترکیبی (چک + نقد)».

These are static contracts; they do not replace a Razor build, a live API test
or a browser test. The .NET SDK is not available in this environment.

    python3 -m unittest discover -s inventory/tests/ExpenseMixedPayment -p 'test_*.py' -q
"""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / 'src'


def read(path: str) -> str:
    return (ROOT / path).read_text(encoding='utf-8')


RULE = read('Inventory.Shared/ExpenseMixedPayment.cs')
CHEQUE_DTOS = read('Inventory.Shared/Dtos/ShopExpenseChequeDtos.cs')
OPERATION_DTOS = read('Inventory.Shared/Dtos/OperationDtos.cs')
FILTER = read('Inventory.Shared/ExpensePaymentFilter.cs')
SERVICE = read('Inventory.Api/Services/Finance/ShopExpenseChequeService.cs')
INTEGRITY = read('Inventory.Api/Services/Finance/ShopExpenseChequeIntegrity.cs')
EXPENSE_SERVICE = read('Inventory.Api/Services/Finance/ExpenseService.cs')
BALANCE = read('Inventory.Api/Services/Treasury/TreasuryBalanceCalculator.cs')
FORM = read('Inventory.Client/Pages/Finance/Expenses.razor')
GUIDE = read('Inventory.Client/Pages/Shop/ShopGuide.razor')


def block(source: str, start: str, end: str) -> str:
    return source.split(start, 1)[1].split(end, 1)[0]


class SharedMixedRule(unittest.TestCase):
    def test_rules_and_messages_live_in_shared(self):
        self.assertIn('namespace Inventory.Shared;', RULE)
        self.assertIn('public static class ExpenseMixedPayment', RULE)
        self.assertIn('public static string? ValidateAmounts(decimal total, decimal cashPart)', RULE)
        self.assertIn('if (cashPart <= 0) return CashPartRequiredMessage;', RULE)
        self.assertIn('if (decimal.Round(cashPart, 2) != cashPart) return CashPartInvalidMessage;', RULE)
        self.assertIn('if (cashPart >= total) return CashPartNotSmallerMessage;', RULE)

    def test_cheque_part_is_total_minus_instant(self):
        self.assertIn('public static decimal ChequeAmount(decimal total, decimal cashPart) => total - cashPart;', RULE)

    def test_messages_guide_the_user(self):
        self.assertIn('مبلغ بخش نقدی/کارت را وارد کنید.', RULE)
        self.assertIn('مبلغ بخش نقدی/کارت باید کمتر از مبلغ هزینه باشد', RULE)
        self.assertIn('پرداخت ترکیبی فقط برای چک صادره است', RULE)


class CommandAndDtoContract(unittest.TestCase):
    def test_create_command_carries_instant_part(self):
        block_cmd = CHEQUE_DTOS.split('public class ExpenseChequeCreateCommand', 1)[1].split('\n}', 1)[0]
        for part in ('public decimal CashAmount { get; set; }',
                     'public Inventory.Shared.CashType CashPayType { get; set; }',
                     'public int? CashTrsAccountId { get; set; }'):
            self.assertIn(part, block_cmd)

    def test_expense_dto_exposes_instant_part(self):
        dto = OPERATION_DTOS.split('public class ExpenseDto', 1)[1].split('public class ExpenseReportDto', 1)[0]
        self.assertIn('public decimal CashAmount { get; set; }', dto)
        self.assertIn('هزینهٔ ترکیبی چک+نقد', dto)


class ServerCreateContract(unittest.TestCase):
    def test_mixed_amount_rules_run_before_the_transaction(self):
        head = block(SERVICE, 'public async Task<int> CreateAsync', 'await using var transaction')
        self.assertIn('throw new InvalidOperationException(ExpenseMixedPayment.MixedReceivedMessage);', head)
        self.assertIn('ExpenseMixedPayment.ValidateAmounts(dto.Amount, cmd.CashAmount)', head)
        self.assertIn('dto.Id == 0 && cmd.CashAmount > 0m', head)

    def test_cheque_amount_is_the_remainder_of_the_total(self):
        body = block(SERVICE, 'public async Task<int> CreateAsync', 'public async Task ChangeStatusAsync')
        self.assertIn('Amount = expense.Amount - cashAmount, HandedAt', body)
        # شناسهٔ عملیات تکراری: چک = کل − بخش آنی، نه کل مبلغ
        self.assertIn('prior.Amount != dto.Amount - cmd.CashAmount', body)
        self.assertIn('(cmd.CashAmount > 0m && (prior.Expense.PayType != cmd.CashPayType || prior.Expense.TrsAccountId != cmd.CashTrsAccountId))', body)

    def test_instant_part_is_a_confirmed_payment_voucher_with_balance_guard(self):
        body = block(SERVICE, 'public async Task<int> CreateAsync', 'public async Task ChangeStatusAsync')
        self.assertIn('حساب بخش نقدی/کارت فعال نیست یا یافت نشد.', body)
        self.assertIn('نوع حساب با روش بخش نقدی/کارت مطابقت ندارد.', body)
        self.assertIn('VerifyCompanyOwnershipAsync(_db, cashAccount, expense.CompanyId)', body)
        self.assertIn('EnsureAvailableOnAndAfterAsync(_db, cashAccount.Id, expense.Date.Date, cashAmount)', body)
        self.assertIn('expense.PaymentVoucher = new TrsVoucher', body)
        self.assertIn('بخش نقدی هزینه {expense.Number}', body)
        self.assertIn('expense.PayType = cmd.CashPayType;', body)
        # پس از ذخیره در تراکنش، ماندهٔ روزهای بعدی با بدهیِ درج‌شده سنجیده می‌شود (مثل هزینهٔ عادی).
        self.assertIn('EnsureAvailableOnAndAfterAsync(_db, cashAccount.Id, expense.Date.Date, 0m)', body)

    def test_replacement_recheque_matches_the_existing_instant_part(self):
        body = block(SERVICE, 'public async Task<int> CreateAsync', 'public async Task ChangeStatusAsync')
        self.assertIn('Include(e => e.PaymentVoucher).FirstOrDefaultAsync(e => e.Id == dto.Id)', body)
        self.assertIn('مبلغ بخش نقدی با سند هزینه هم‌خوانی ندارد.', body)

    def test_received_cheques_cannot_be_mixed(self):
        head = block(SERVICE, 'public async Task<int> CreateAsync', 'await using var transaction')
        self.assertIn('routeKind == ExpenseChequeKind.Received && cmd.CashAmount != 0m', head)


class ReplacementPaysOnlyUnpaidPart(unittest.TestCase):
    def test_settle_returned_covers_only_the_cheque_part(self):
        settle = block(SERVICE, 'public async Task SettleReturnedAsync', 'public async Task<int> CreateAsync')
        self.assertIn('var unpaid = expense.Amount - (expense.PaymentVoucher?.TotalAmount ?? 0m);', settle)
        self.assertIn('بخش پرداخت‌نشده‌ای برای پرداخت جایگزین وجود ندارد.', settle)
        self.assertIn('TotalAmount = unpaid', settle)
        self.assertIn('CashAmount = unpaid', settle)
        self.assertIn('Amount = unpaid, Method = method', settle)
        self.assertIn('Include(e => e.ReplacementVoucher).Include(e => e.PaymentVoucher)', settle)


class IntegrityContract(unittest.TestCase):
    def test_cheque_plus_instant_part_equals_total(self):
        self.assertIn('var cashPart = c.Expense.PaymentVoucher?.TotalAmount ?? 0m;', INTEGRITY)
        self.assertIn('c.Amount + cashPart != c.Expense.Amount', INTEGRITY)
        self.assertNotIn('c.Amount != c.Expense.Amount', INTEGRITY)

    def test_instant_part_voucher_shape_is_validated(self):
        self.assertIn('بخش نقدی هزینهٔ ترکیبی با سند پرداخت مطابقت ندارد.', INTEGRITY)
        self.assertIn('cash.Lines[0].TrsAccountId != c.Expense.TrsAccountId', INTEGRITY)
        self.assertIn('cash.Lines[0].Method is PayMethod.Cheque or PayMethod.Discount', INTEGRITY)

    def test_every_validator_caller_loads_the_payment_voucher(self):
        include = '.Include(c => c.Expense).ThenInclude(e => e.PaymentVoucher).ThenInclude(v => v!.Lines)'
        self.assertIn(include, EXPENSE_SERVICE)
        self.assertIn(include, BALANCE)
        settle = block(SERVICE, 'public async Task SettleReturnedAsync', 'public async Task<int> CreateAsync')
        self.assertIn(include, settle)


class HistoryAndFilterContract(unittest.TestCase):
    def test_attach_history_maps_the_instant_part(self):
        attach = block(EXPENSE_SERVICE, 'private async Task AttachChequeHistoryAsync', 'public async Task<ExpenseReportDto>')
        self.assertIn('row.CashAmount = row.Amount - last.Amount;', attach)
        self.assertIn('!row.ReplacementVoucherId.HasValue', attach)

    def test_payment_filter_names_mixed_rows(self):
        self.assertIn('"issued" => row.CashAmount > 0 ? "ترکیبی (چک + نقد)" : "چک صادره",', FILTER)
        # کلید فیلتر تغییر نکرده تا گزارش‌ها و فیلترهای موجود نشکنند.
        self.assertIn('row.Cheques.Count > 0', FILTER)


class ClientFormContract(unittest.TestCase):
    def test_mode_radio_offers_mixed_for_new_expenses(self):
        self.assertIn('id="epMixed"', FORM)
        self.assertIn('ترکیبی (چک + نقد)', FORM)
        radio = FORM.split('id="epMixed"', 1)[1].split('</div>', 1)[0]
        self.assertIn('checked="@(paymentMode == "mixed")"', radio)
        self.assertIn('@onchange=\'() => PrepareMode("mixed")\'', radio)
        # پرداخت جایگزین، حالت ترکیبی ندارد.
        self.assertLess(FORM.index('id="epMixed"'), FORM.index('@if (paymentMode == "mixed")'))

    def test_mixed_section_splits_the_amount(self):
        mixed = FORM.split('@if (paymentMode == "mixed")', 1)[1]
        self.assertIn('مبلغ بخش نقدی/کارت (ریال)', mixed)
        self.assertIn('{MixedCheque.Money()}', mixed)
        self.assertIn('SelectMixedCashType(CashType.Cash)', mixed)
        self.assertIn('SelectMixedCashType(CashType.CardReader)', mixed)
        self.assertIn('SelectMixedCashType(CashType.CardTransfer)', mixed)
        self.assertIn('OpenQuickBankMixedCash', mixed)
        self.assertIn('data-expense-mixed-due-warning', mixed)
        self.assertIn('@ExpenseChequeDates.DueBeforeHandoverMessage', mixed)

    def test_due_date_rule_is_wired_for_the_mixed_mode_too(self):
        self.assertIn('private bool MixedDueBeforeHandover => paymentMode == "mixed" && '
                      'ExpenseChequeDates.DueIsBeforeHandover(chequeDue, handedAt);', FORM)
        self.assertIn('private string MixedDueCss => MixedDueBeforeHandover ? "is-invalid" : "";', FORM)
        mixed = FORM.split('@if (paymentMode == "mixed")', 1)[1]
        self.assertIn('<DatePicker @bind-Value="chequeDue" MinDate="@HandedAtDate"', mixed)
        self.assertIn('CssClass="@MixedDueCss"', mixed)

    def test_save_validates_mixed_before_calling_the_api(self):
        save = FORM.split('private async Task Save()', 1)[1]
        self.assertIn('else if (paymentMode == "mixed")', save)
        self.assertIn('ExpenseMixedPayment.ValidateAmounts(form.Amount, MixedCash)', save)
        self.assertIn('حساب بخش نقدی/کارت را انتخاب کنید', save)
        self.assertLess(save.index('ValidateAmounts(form.Amount, MixedCash)'),
                        save.index('CreateChequeExpenseAsync'))
        # ارسال اجزای ترکیبی به سرور
        self.assertIn('CashAmount = MixedCash, CashPayType = mixedCashPayType, CashTrsAccountId = mixedCashAccountId', save)

    def test_mode_switch_prepares_banks_and_resets_instant_part(self):
        prepare = block(FORM, 'private async Task PrepareMode(string mode)', 'catch (Exception ex)')
        self.assertIn('mode == "issued" || mode == "mixed"', prepare)
        self.assertIn('chequeDue = handedAt;', prepare)
        self.assertIn('mixedCashText = ""; mixedCashPayType = CashType.Cash; mixedCashAccountId = 0;', prepare)

    def test_quick_bank_routes_to_the_right_field(self):
        created = block(FORM, 'private async Task OnQuickBankCreated(TrsAccount acc)', 'private async Task LoadCats()')
        self.assertIn('quickBankForMixedCash', created)
        self.assertIn('mixedCashAccountId = acc.Id;', created)
        self.assertIn('OpenQuickBank(TreasuryAccountKind.Bank)', FORM)

    def test_list_shows_the_instant_part_badge(self):
        self.assertIn('@PayTypeName(e.PayType) @e.CashAmount.Money() ریال', FORM)
        self.assertIn('private static string PayTypeName(CashType t) => t switch', FORM)

    def test_cheque_detail_modal_explains_the_instant_part(self):
        self.assertIn('@chequeDetail.CashAmount.Money() ریال</b>', FORM)

    def test_replacement_only_compensates_the_cheque_part(self):
        self.assertIn('CashAmount = expense.CashAmount };', FORM)
        self.assertIn('پرداخت جایگزین فقط بخش چک برگشتی است', FORM)

    def test_guide_mentions_the_mixed_option(self):
        self.assertIn('ترکیبی (بخشی چک، بقیه نقد/کارت)', GUIDE)


if __name__ == '__main__':
    unittest.main()
