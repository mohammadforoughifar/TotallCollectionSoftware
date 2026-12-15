"""فروش عقب‌تاریخ‌خورده نباید همان قلم را دوبار بفروشد.

گزارش کاربر: «در فاکتور فروش اگر بیشتر از موجودی آن کالا در آن تاریخ وارد شد، چک
شه که بعد از آن تاریخ فروشی نداشته باشیم... موجودی بعد از آن تاریخ انتخابی هم باید
چک شود و اگر آن یک دانه کالا موجود نبود نباید بگذار برایش فاکتور فروش زد.»

منطق: موجودی «تا تاریخ سند» فقط گذشته را می‌بیند. اگر کالا بعد از تاریخ سند فروش
رفته باشد، فاکتور عقب‌تاریخ‌خورده همان مقدار را «دوباره» می‌فروشد. حد مجاز ثبت =
کمینهٔ موجودی از پایان همان روز تا آخر (forward-safe availability).

این تست قرارداد متنی است و جایگزین بیلد دات‌نت و تست زندهٔ API نیست (SDK در این
محیط نصب نیست).

    cd inventory
    python3 tests/BackdatedSaleStock/test_backdated_sale_stock.py -v
"""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / 'src'
API = ROOT / 'Inventory.Api'
CLIENT = ROOT / 'Inventory.Client'
SHARED = ROOT / 'Inventory.Shared'

SERVICE = (API / 'Services/Catalog/InventoryService.cs').read_text(encoding='utf-8')
IFACE = (API / 'Services/Catalog/IInventoryService.cs').read_text(encoding='utf-8')
ORDERS_CTRL = (API / 'Controllers/Sales/OrdersController.cs').read_text(encoding='utf-8')
DTOS = (SHARED / 'Dtos/OperationDtos.cs').read_text(encoding='utf-8')
SNAPSHOT = (CLIENT / 'Pages/Orders/InvoiceWarehouseStock.cs').read_text(encoding='utf-8')
FORM = (CLIENT / 'Pages/Orders/OrderForm.razor').read_text(encoding='utf-8')
RULES = (SHARED / 'ShopQuantityRules.cs').read_text(encoding='utf-8')


def section(text, start, end):
    """قطعهٔ بین دو نشانه؛ خطای روشن اگر نشانه پیدا نشود."""
    assert start in text, f'missing start marker: {start}'
    rest = text.split(start, 1)[1]
    assert end in rest, f'missing end marker: {end}'
    return rest.split(end, 1)[0]


class ServerContract(unittest.TestCase):
    """سرور مقدار «قابل ثبت» را حساب و در ثبت/ویرایش اعمال می‌کند."""

    def test_service_exposes_both_dated_and_forward_safe_availability(self):
        signature = 'Task<PagedResult<InvoiceStockItem>> GetInvoiceStockPageAsync('
        self.assertIn(signature, IFACE)
        body = section(SERVICE, signature, 'private async Task EnsureSaleStockAsync(')
        self.assertIn('ReadStockAvailabilityAsync(_db, asOf, warehouseId, productIds,', body)
        self.assertIn('Quantity = p.Value, SellableQuantity = p.Value', body)
        self.assertIn('moves.RemoveAll(m => m.Date < end)', body)
        self.assertIn('db.InvLedger.AsNoTracking().Where(e => e.Date >= end)', body)
        self.assertIn('where !l.NonStockReturn', body)
        self.assertIn('TransactionType.Sale or TransactionType.PurchaseReturn or TransactionType.WarrantyOut or TransactionType.Scrap => balance - Quantity', body)
        self.assertIn('_ => warehouseBalance + Quantity', body)
        self.assertIn('item.SellableQuantity = Math.Min(item.SellableQuantity, next);', body)

    def test_goods_are_checked_for_the_selected_warehouse_and_summed_before_comparison(self):
        guard = section(SERVICE, 'private async Task EnsureSaleStockAsync(', 'public async Task<PagedResult<StockItem>>')
        self.assertIn('!products[l.ProductId].IsService', guard)
        self.assertIn('.GroupBy(l => l.ProductId)', guard)
        self.assertIn('g => g.Sum(l => l.Quantity)', guard)
        self.assertIn('ReadStockAvailabilityAsync(_db, date, cmd.WarehouseId, requested.Keys, excludeTransactionId, includeFuture: true)', guard)
        self.assertIn('item?.Quantity ?? 0m, item?.SellableQuantity ?? 0m', guard)
        self.assertNotIn('AllowNegativeStock', guard)
        self.assertIn('requested <= atDate && requested <= sellable', RULES)

    def test_sale_create_is_mandatory_and_transactional(self):
        create = section(SERVICE, 'public async Task<Order> CreateOrderAsync(', 'public async Task<Order?> GetOrderAsync(')
        self.assertIn('BeginTransactionAsync(IsolationLevel.Serializable)', create)
        self.assertNotIn('TransactionType.Sale && !settings.AllowNegativeStock', create)
        self.assertLess(create.index('await EnsureSaleStockAsync(cmd, date, products);'), create.index('_db.Transactions.Add(txn)'))

    def test_updates_use_replacement_date_and_do_not_credit_a_return_twice(self):
        self.assertIn('await EnsureSaleStockAsync(cmd, cmd.Date == default ? txn.Date : cmd.Date, products, txn.Id);', SERVICE)
        charged = section(SERVICE, 'public async Task<Order> EditSaleChequeOrderAsync(', 'public async Task<List<TrsAccount>>')
        self.assertLess(charged.index('VoidInTransactionAsync'), charged.index('await EnsureSaleStockAsync(cmd, editDate, products);'))
        self.assertNotIn('AllowNegativeStock', charged)

    def test_error_identifies_day_and_counts(self):
        self.assertIn('PersianDate.ToShortFa(day)', RULES)
        self.assertIn('Qty(requested)', RULES)
        self.assertIn('Qty(atDate)', RULES)
        self.assertIn('بعد از این تاریخ', RULES)

    def test_stock_endpoint_reports_the_same_availability(self):
        self.assertIn('GetInvoiceStockPageAsync(asOfDate, warehouseId,', ORDERS_CTRL)
        self.assertIn('stock.GetValueOrDefault((warehouseId, id))', SERVICE)
        dto = section(DTOS, 'public class InvoiceStockItem', '/// <summary>موجودی فعلی یک کالا در یک انبار</summary>')
        self.assertIn('public decimal Quantity { get; set; }', dto)
        self.assertIn('public decimal SellableQuantity { get; set; }', dto)


class ClientContract(unittest.TestCase):
    """فرم فروش پیش از ثبت، همان قاعده را با عدد دقیق نشان می‌دهد و جلوی ثبت را می‌گیرد."""

    def test_snapshot_keeps_sellable_quantities(self):
        self.assertIn('public IReadOnlyDictionary<int, decimal> Sellables { get; private set; }', SNAPSHOT)
        self.assertIn('public decimal SellableFor(int productId)', SNAPSHOT)
        self.assertIn('sellables.TryAdd(item.ProductId, item.SellableQuantity)', SNAPSHOT)
        self.assertIn('public decimal? SellableQuantity { get; private init; }', SNAPSHOT)
        self.assertIn('public bool IsSellableShort => SoldAfterDate > 0m;', SNAPSHOT)

    def test_form_blocks_over_sellable_quantity(self):
        validator = section(FORM, 'private bool ValidateSellableStock(', 'private async Task SaveProforma()')
        self.assertIn('if (Type != TransactionType.Sale || IsProforma) return true;', validator)
        self.assertIn('if (goods.Count == 0) return true;', validator)
        self.assertIn('!warehouseStock.IsLoaded || warehouseStock.WarehouseId != warehouseId || warehouseStock.AsOf != date?.Date', validator)
        self.assertIn('ShopQuantityRules.SaleStockError(ProductLabel(group.Key), StockAsOf, group.Sum(l => l.Qty)', validator)
        self.assertIn('ShowFormError(error); return false;', validator)
        self.assertIn('if (!ValidateSellableStock(validLines)) return false;', FORM)

    def test_editing_uses_server_snapshot_not_a_blind_quantity_addback(self):
        self.assertIn('IsEdit && Type == TransactionType.Sale ? EditOrder!.Id : null', FORM)
        self.assertNotIn('OwnInvoiceQuantity(', FORM)
        self.assertIn('DateTime.SpecifyKind(value, DateTimeKind.Unspecified)', FORM)
        # تاریخ تقویمی (۰۰:۰۰) ساعت سیستم کاربر را می‌گیرد تا فاکتور پیش از برگشت همان روز بنشیند.
        self.assertIn('value = value.Date.Add(DateTime.Now.TimeOfDay);', FORM)
        self.assertIn('Date = InvoiceDocumentDate,', FORM)
        self.assertIn('t.Id == editingSaleId && t.Type == TransactionType.Sale && t.WarehouseId == warehouseId', SERVICE)
        self.assertIn('_db.Transactions.Any(r => r.ReturnOfOrderId == t.Id)', SERVICE)
        self.assertIn('excludeTransactionId: sale is { Charged: false, Returned: false }', SERVICE)
        self.assertIn('previewReturnForSaleId: sale is { Charged: true, Returned: false }', SERVICE)
        self.assertIn('Date = ReplacementReturnDay(m.Date, day)', SERVICE)

    def test_no_negative_stock_setting_bypass(self):
        self.assertNotIn('allowNegativeStock', FORM)
        self.assertNotIn('AllowNegativeStock', FORM)

    def test_row_and_picker_show_the_sellable_limit(self):
        self.assertIn('data-sellable-stock="@l.ProductId"', FORM)
        self.assertIn('قابل فروش برای این فاکتور:', FORM)
        self.assertIn('data-sellable-short="@option.Id"', FORM)


class AvailabilityMirror(unittest.TestCase):
    """آینهٔ الگوریتم: کمینهٔ موجودی از پایان روز سند به بعد."""

    @staticmethod
    def sellable(balance_at_date, moves):
        """moves: [(delta, is_reset)] به ترتیب تاریخ، فقط گردش بعد از تاریخ سند."""
        running = balance_at_date
        lowest = running
        for delta, is_reset in moves:
            running = delta if is_reset else running + delta
            lowest = min(lowest, running)
        return lowest

    def test_extra_unit_already_sold_after_the_date_is_blocked(self):
        # موجودی تا تاریخ سند ۴؛ بعد از آن ۱ عدد فروش رفته ⇒ فقط ۳ عدد قابل ثبت است.
        sellable = self.sellable(4, [(-1, False)])
        self.assertEqual(
            self.sellable(4, [(-1, False)]), 3,
            'a unit sold after the invoice date cannot be sold again by a backdated invoice')
        self.assertTrue(5 > sellable, 'requesting 5 on a date with 4 in stock must be rejected')
        self.assertTrue(3 <= sellable, 'requesting 3 stays within the forward-safe amount')

    def test_whole_stock_sold_later_leaves_nothing(self):
        self.assertEqual(self.sellable(4, [(-4, False)]), 0)

    def test_later_purchase_never_raises_the_floor(self):
        # فروش ۱ بعد از تاریخ (۳) و سپس خرید ۱۰: کمینه همان ۳ می‌ماند.
        self.assertEqual(self.sellable(4, [(-1, False), (10, False)]), 3)

    def test_future_first_receipt_and_opening_cannot_fund_the_prior_day(self):
        for is_reset in (True, False):
            with self.subTest(is_reset=is_reset):
                self.assertEqual(self.sellable(0, [(8, is_reset)]), 0)

    def test_reset_is_not_an_increase(self):
        # تنظیم موجودی = «reset»؛ نباید مثل افزایش جمع شود.
        self.assertEqual(self.sellable(4, [(-4, False), (20, True)]), 0)

    def test_charge_return_and_in_place_edit_have_different_timelines(self):
        # Two bought, two sold, then a count of one. On the later replacement day,
        # ignoring the sale leaves one; posting the full return gives three.
        def end_balance(moves):
            running = 0
            for quantity, reset in moves:
                running = quantity if reset else running + quantity
            return running
        self.assertEqual(end_balance([(2, False), (1, True)]), 1)
        self.assertEqual(end_balance([(2, False), (-2, False), (1, True), (2, False)]), 3)


if __name__ == '__main__':
    unittest.main()
