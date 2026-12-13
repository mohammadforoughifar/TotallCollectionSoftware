"""Source regression contracts for the «تسویه فاکتورها» fixes.

1) «انتقال وجه» is removed from the «تسویه فاکتورها» page (button + «انتقال»
   filter tab); existing transfer documents stay visible under «همه» and the
   transfer card in the voucher form stays for direct/legacy links.

2) The invoice picker now explains exactly why «فاکتور باز» is empty: the API
   returns the assignable invoices plus diagnostic counters (settled credit,
   cash, draft, opposite-direction, and open shop-module invoices) and the form
   renders a precise per-case message instead of a silent/blank state.

These are static contracts; they do not replace a Razor build, a live API test
or a browser test. The .NET SDK is not available in this environment.

    python3 -m unittest discover -s inventory/tests/SettlementOpenInvoices -p 'test_*.py' -q
"""
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / 'src'
API = ROOT / 'Inventory.Api'
CLIENT = ROOT / 'Inventory.Client'
SHARED = ROOT / 'Inventory.Shared'


def read(path: Path) -> str:
    return path.read_text(encoding='utf-8')


VOUCHERS = read(CLIENT / 'Pages/Treasury/TrsVouchers.razor')
FORM = read(CLIENT / 'Pages/Treasury/TrsVoucherForm.razor')
DTOS = read(SHARED / 'Dtos/TreasuryDtos.cs')
SERVICE = read(API / 'Services/Treasury/TreasuryService.cs')
I_SERVICE = read(API / 'Services/Treasury/ITreasuryService.cs')
CONTROLLER = read(API / 'Controllers/Treasury/TreasuryController.cs')
I_CLIENT = read(CLIENT / 'Services/ITreasuryApi.cs')
CLIENT_SVC = read(CLIENT / 'Services/TreasuryApiServices.cs')


class TransferRemovedFromSettlementPage(unittest.TestCase):
    def test_transfer_button_removed(self):
        self.assertNotIn('انتقال وجه', VOUCHERS)
        self.assertNotIn('/trs/vouchers/new/Transfer', VOUCHERS)

    def test_transfer_tab_removed(self):
        self.assertNotIn('SetKind(TreasuryKind.Transfer)', VOUCHERS)

    def test_receipt_and_payment_entries_kept(self):
        self.assertIn('/trs/vouchers/new/Receipt', VOUCHERS)
        self.assertIn('/trs/vouchers/new/Payment', VOUCHERS)

    def test_transfer_rows_still_visible_in_all_tab(self):
        # تاریخچهٔ اسناد انتقال زیر «همه» می‌ماند؛ فقط ساخت/فیلتر حذف شده است.
        self.assertIn('SetKind(null)', VOUCHERS)
        self.assertIn('TreasuryKind.Transfer', VOUCHERS)  # نشان/عنوان سطرهای قدیمی

    def test_form_transfer_card_kept(self):
        # کارت «مبلغ انتقال» و بلوک از/به حساب فرم برای لینک مستقیم و سندهای قدیمی می‌مانند.
        self.assertIn('مبلغ انتقال', FORM)
        self.assertIn('OnTransferAmount', FORM)
        self.assertIn('از حساب', FORM)


class OpenInvoicesDiagnosticContract(unittest.TestCase):
    def test_result_dto_shape(self):
        self.assertIn('class TrsOpenInvoicesResult', DTOS)
        for name in ('Invoices', 'SettledCreditCount', 'CashCount',
                     'DraftCount', 'OppositeKindCount', 'ShopOpenCount'):
            self.assertIn(f'public int {name}' if name != 'Invoices' else
                          'public List<TrsSettlementInvoice> Invoices', DTOS)

    def test_service_returns_result(self):
        self.assertIn('Task<TrsOpenInvoicesResult> GetOpenInvoicesAsync', I_SERVICE)
        self.assertIn('Task<TrsOpenInvoicesResult> GetOpenInvoicesAsync', SERVICE)

    def test_service_keeps_universe_and_filters(self):
        # فقط فاکتورهای قطعیِ نسیهٔ FacInvoice با جهت سند و مانده تخصیص می‌گیرند.
        self.assertIn('_db.FacInvoices.AsNoTracking()', SERVICE)
        self.assertIn('i.Status == InvoiceStatus.Confirmed', SERVICE)
        self.assertIn('i.Settlement == SettlementType.Credit', SERVICE)
        self.assertIn('i.TotalNet > 0', SERVICE)
        self.assertIn('InvoiceKind.Sale, InvoiceKind.PurchaseReturn', SERVICE)

    def test_service_counts_diagnostic_buckets(self):
        self.assertIn('result.SettledCreditCount', SERVICE)
        self.assertIn('result.CashCount', SERVICE)
        self.assertIn('result.DraftCount', SERVICE)
        self.assertIn('result.OppositeKindCount', SERVICE)
        self.assertIn('result.ShopOpenCount = await GetShopOpenInvoiceCountAsync', SERVICE)

    def test_shop_counter_counts_transactions_with_cancellation_guard(self):
        self.assertIn('private async Task<int> GetShopOpenInvoiceCountAsync', SERVICE)
        self.assertIn('_db.Transactions.AsNoTracking()', SERVICE)
        self.assertIn('t.Amount - t.SettledAmount > 0', SERVICE)
        self.assertIn('SaleChequeCancellations.Any(c => c.SaleTransactionId == t.Id)', SERVICE)

    def test_controller_and_client_contracts_match(self):
        self.assertIn('ActionResult<TrsOpenInvoicesResult>> OpenInvoices', CONTROLLER)
        self.assertIn('Task<TrsOpenInvoicesResult> GetOpenInvoicesAsync', I_CLIENT)
        self.assertIn('GetAsync<TrsOpenInvoicesResult>', CLIENT_SVC)


class FormExplainsEmptyInvoices(unittest.TestCase):
    def test_no_party_hint(self):
        self.assertIn('ابتدا طرف حساب را انتخاب کنید', FORM)

    def test_empty_state_uses_computed_message(self):
        self.assertIn('OpenInvoicesEmptyMessage()', FORM)

    def test_message_covers_all_cases_with_shop_first(self):
        pos_shop = FORM.index('info.ShopOpenCount > 0')
        pos_opp = FORM.index('info.OppositeKindCount > 0')
        pos_settled = FORM.index('info.SettledCreditCount > 0')
        pos_cash = FORM.index('info.CashCount > 0')
        pos_draft = FORM.index('info.DraftCount > 0')
        self.assertLess(pos_shop, pos_opp)
        self.assertLess(pos_opp, pos_settled)
        self.assertLess(pos_settled, pos_cash)
        self.assertLess(pos_cash, pos_draft)
        self.assertIn('فروشگاه', FORM)  # پیام به فاکتورهای فروشگاه اشاره می‌کند

    def test_client_loads_result_and_keeps_party_flow(self):
        self.assertIn('openInvoices = res.Invoices', FORM)
        self.assertIn('openInvoicesInfo = res', FORM)
        # ترتیب OnParty حفظ شده: ابتدا PartyId، سپس بارگذاری فاکتورهای باز.
        pos_party = FORM.index('doc.PartyId = nextPartyId')
        pos_load = FORM.index('await LoadOpenInvoicesAsync()', pos_party)
        self.assertGreater(pos_load, pos_party)


if __name__ == '__main__':
    unittest.main()
