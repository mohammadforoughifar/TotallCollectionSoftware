"""Source regression contracts for the party-centric shop invoice settlement.

«تسویه فاکتورها» (منوی عملیات) now opens `/shop/settlement`: pick a
counterparty, see their open فروش/خرید invoices AND opening-balance entries
(سند طلب/بدهی افتتاح حساب، برچسب «ماندهٔ اول دوره») with the free-credit
balance, split one receipt/payment across several rows, and post every share
through the existing «تسویهٔ نسیهٔ بدون سند» ledger (ShopOrderCreditPosting) so
account balances and shop reports stay consistent — never through ERP
FacInvoices or TrsVouchers.

These are static contracts; they do not replace a Razor build, a live API test
or a browser test. The .NET SDK is not available in this environment.

    python3 -m unittest discover -s inventory/tests/ShopPartySettlement -p 'test_*.py' -q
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


PAGE = read(CLIENT / 'Pages/Orders/SettleInvoices.razor')
NAV = read(CLIENT / 'Layout/NavMenu.razor')
DTOS = read(SHARED / 'Dtos/OperationDtos.cs')
SERVICE = read(API / 'Services/Catalog/InventoryService.cs')
I_SERVICE = read(API / 'Services/Catalog/IInventoryService.cs')
CONTROLLER = read(API / 'Controllers/Sales/OrdersController.cs')
I_CLIENT = read(CLIENT / 'Services/IInventoryApi.cs')
CLIENT_SVC = read(CLIENT / 'Services/InventoryApiServices.cs')
FORM = read(CLIENT / 'Pages/Treasury/TrsVoucherForm.razor')


def method_block(source: str, signature: str) -> str:
    start = source.index(signature)
    depth = 0
    for i in range(source.index('{', start), len(source)):
        if source[i] == '{':
            depth += 1
        elif source[i] == '}':
            depth -= 1
            if depth == 0:
                return source[start:i + 1]
    raise AssertionError(f'block not closed: {signature}')


class SettlementPageContract(unittest.TestCase):
    def test_route_and_title(self):
        self.assertIn('@page "/shop/settlement"', PAGE)
        self.assertIn('تسویه فاکتورها', PAGE)

    def test_party_picker_and_direction_toggle(self):
        self.assertIn('SearchSelect', PAGE)
        self.assertIn('ValueChanged="OnParty"', PAGE)
        self.assertIn('TransactionType.Sale', PAGE)
        self.assertIn('TransactionType.Purchase', PAGE)
        self.assertIn('SetDirection', PAGE)

    def test_loads_open_invoices_of_party(self):
        self.assertIn('GetOpenOrderCreditAsync(partyId, direction)', PAGE)
        self.assertIn('مانده نسیه آزاد', PAGE)

    def test_split_amounts_and_batch_submit(self):
        self.assertIn('ShopOrderCreditBatchCommand', PAGE)
        self.assertIn('ShopOrderCreditBatchItem', PAGE)
        self.assertIn('SettleOrderCreditAsync(cmd)', PAGE)
        self.assertIn('جمع مبلغ تسویه', PAGE)

    def test_operation_ids_stable_across_retries(self):
        block = method_block(PAGE, 'private void OnAmountInput')
        self.assertIn('operationIds[item.OrderId] = Guid.NewGuid()', block)

    def test_client_side_guards(self):
        self.assertIn('مبلغ پرداخت نسیهٔ خرید باید به ریال صحیح باشد', PAGE)
        self.assertIn('از ماندهٔ نسیهٔ آزاد بیشتر است', PAGE)
        self.assertIn('حساب صندوق یا بانک را انتخاب کنید', PAGE)


class NavigationContract(unittest.TestCase):
    def test_menu_points_to_settlement_page(self):
        self.assertIn('href="shop/settlement"', NAV)

    def test_menu_keeps_settlement_permission(self):
        idx = NAV.index('href="shop/settlement"')
        self.assertIn('Settlement', NAV[max(0, idx - 400):idx])

    def test_erp_form_hint_points_to_new_page(self):
        self.assertIn('«تسویه فاکتورها»', FORM)


class ServerContract(unittest.TestCase):
    def test_dto_shapes(self):
        self.assertIn('class ShopOrderCreditOpenItem', DTOS)
        self.assertIn('public decimal AvailableCredit', DTOS)
        self.assertIn('public bool IsOpening', DTOS)
        self.assertIn('class ShopOrderCreditBatchCommand', DTOS)
        self.assertIn('class ShopOrderCreditBatchItem', DTOS)
        self.assertIn('public Guid OperationId', DTOS)

    def test_interface_contracts(self):
        self.assertIn('Task<List<ShopOrderCreditOpenItem>> GetOpenOrderCreditAsync(int partyId, TransactionType type)', I_SERVICE)
        self.assertIn('Task ReceiveOrderCreditBatchAsync(ShopOrderCreditBatchCommand cmd, string? user)', I_SERVICE)
        self.assertIn('Task<List<ShopOrderCreditOpenItem>> GetOpenOrderCreditAsync(int partyId, TransactionType type)', I_CLIENT)
        self.assertIn('Task SettleOrderCreditAsync(ShopOrderCreditBatchCommand cmd)', I_CLIENT)

    def test_controller_routes(self):
        self.assertIn('[HttpGet("open-credit")]', CONTROLLER)
        self.assertIn('[HttpPost("settle-credit")]', CONTROLLER)
        self.assertIn('ReceiveOrderCreditBatchAsync(cmd, CurrentActor)', CONTROLLER)

    def test_client_urls(self):
        self.assertIn('api/orders/open-credit?partyId=', CLIENT_SVC)
        self.assertIn('api/orders/settle-credit', CLIENT_SVC)

    def test_open_list_uses_shop_ledger_and_includes_opening_balances(self):
        block = method_block(SERVICE, 'public async Task<List<ShopOrderCreditOpenItem>> GetOpenOrderCreditAsync')
        self.assertIn('ShopOrderCreditPosting.GetStateAsync', block)
        self.assertIn('IsolationLevel.Serializable', block)
        self.assertIn('SaleChequeCancellations.Any', block)
        self.assertIn('t.Amount - t.SettledAmount > 0', block)
        # مانده‌های اول دوره (سند طلب/بدهی افتتاح حساب) هم تسویه می‌شوند؛
        # با قاعدهٔ رسمی StrictSectionOf برچسب می‌خورند، نه حذف.
        self.assertIn('OpeningBalanceEdit.StrictSectionOf', block)
        self.assertIn('IsOpening', block)
        self.assertNotIn('Description.StartsWith("[OPENING:")', block)

    def test_opening_rows_are_labelled_in_ui(self):
        self.assertIn('ماندهٔ اول دوره', PAGE)
        self.assertIn('item.IsOpening', PAGE)

    def test_batch_posts_only_shop_receipts_in_one_transaction(self):
        block = method_block(SERVICE, 'public async Task ReceiveOrderCreditBatchAsync')
        self.assertIn('IsolationLevel.Serializable', block)
        self.assertIn('ShopOrderCreditPosting.ReceiveAsync', block)
        # بدون سند خزانه: هیچ TrsVoucherی ساخته نمی‌شود تا موجودی دوباره شمرده نشود.
        self.assertNotIn('TrsVoucher', block)
        self.assertNotIn('TrsInvoiceAllocation', block)
        self.assertIn('همه فروش یا همه خرید', block)  # یک‌دستی جهت تسویه
        self.assertIn('Distinct().Count()', block)  # هر فاکتور فقط یک بار


if __name__ == '__main__':
    unittest.main()
