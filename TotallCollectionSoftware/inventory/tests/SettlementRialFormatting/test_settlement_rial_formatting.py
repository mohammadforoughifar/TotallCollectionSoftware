"""Source regression contracts for the Rial/Persian-number display of «تسویه فاکتورها».

The shop settlement page (`/shop/settlement`, فروشگاهی کایر) must show every
number as Persian digits with three-digit grouping, and make it explicit that
all amounts are in ریال:

1) amount columns and the «مبلغ تسویه» input column are labeled «(ریال)» and
   the footer repeats the unit after the summed amount;
2) amounts keep rendering through `.Money()` (grouping + Persian digits from
   Inventory.Shared/PersianText.Fa);
3) identifiers and dates switch to Persian digits too — doc number via
   `FaDigits()` (no grouping: it is an identifier, not a quantity) and the
   Jalali date via `ToFaDate()` (۰۱۲۳۴۵۶۷۸۹), matching PersianDate.ToShortFa;
4) the «مبلغ تسویه» input formats live: `Fa.FormatTyping` (three-digit
   grouping) wrapped in `Fa.Digits` (Persian digits) with the Persian decimal
   separator «٫» — parsing stays on `Fa.ParseDecimal`, which accepts Persian/
   Arabic digits and both separators, so nothing changes server-side.

These are static contracts; they do not replace a Razor build, a live API test
or a browser test. The .NET SDK is not available in this environment.

    python3 -m unittest discover -s inventory/tests/SettlementRialFormatting -p 'test_*.py' -q
"""
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / 'src'
CLIENT = ROOT / 'Inventory.Client'
SHARED = ROOT / 'Inventory.Shared'


def read(path: Path) -> str:
    return path.read_text(encoding='utf-8')


PAGE = read(CLIENT / 'Pages/Orders/SettleInvoices.razor')
SHARED_FMT = read(SHARED / 'PersianText.cs')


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


class RialLabels(unittest.TestCase):
    def test_amount_column_headers_carry_rial(self):
        for header in ('کل فاکتور (ریال)', 'تسویه‌شده (ریال)',
                       'مانده نسیه آزاد (ریال)', 'مبلغ تسویه (ریال)'):
            self.assertIn(header, PAGE)

    def test_footer_sum_is_labeled_rial(self):
        self.assertIn('جمع مبلغ تسویه (ریال)', PAGE)
        self.assertIn('@TotalAllocated.Money() ریال', PAGE)

    def test_input_is_labeled_for_screen_readers(self):
        self.assertIn('aria-label="مبلغ تسویه (ریال)"', PAGE)


class GroupedPersianAmounts(unittest.TestCase):
    def test_amount_cells_keep_money_formatter(self):
        # Fa.Money: Round + "#,##0" + Digits → جداکنندهٔ سه‌رقمی با ارقام فارسی.
        for cell in ('@item.TotalAmount.Money()', '@item.SettledAmount.Money()',
                     '@item.AvailableCredit.Money()', '@TotalAllocated.Money()'):
            self.assertIn(cell, PAGE)

    def test_fa_money_still_groups_and_farsi_digits(self):
        block = method_block(SHARED_FMT, 'public static string Money(decimal amount)')
        self.assertIn('"#,##0"', block)
        self.assertIn('Digits(', block)


class PersianDigitsEverywhere(unittest.TestCase):
    def test_doc_number_digits_are_persian_without_grouping(self):
        # شمارهٔ سند شناسه است؛ ارقام فارسی بدون جداکننده (قرارداد NoGroup/FaDigits).
        self.assertIn('@item.Number.FaDigits()', PAGE)

    def test_date_uses_persian_digit_variant(self):
        self.assertIn('@item.Date.ToFaDate()', PAGE)
        self.assertNotIn('@item.Date.ToFa()', PAGE)

    def test_to_fa_date_maps_to_short_fa(self):
        ext = read(CLIENT / 'Extensions/PersianExtensions.cs')
        self.assertIn('public static string ToFaDate(this DateTime dt) => PersianDate.ToShortFa(dt);', ext)
        self.assertIn('Fa.Digits(ToShort(dt))', read(SHARED / 'PersianDate.cs'))

    def test_over_limit_toast_keeps_contract_text_and_persian_number(self):
        block = method_block(PAGE, 'private async Task SubmitAsync()')
        self.assertIn('از ماندهٔ نسیهٔ آزاد بیشتر است.', block)
        self.assertIn('{item.Number.FaDigits()}', block)


class PersianAmountInput(unittest.TestCase):
    def test_input_formats_live_through_helper(self):
        self.assertIn('value="@AmountText(item)" @oninput="e => OnAmountInput(item, e)"', PAGE)
        self.assertIn('placeholder="۰"', PAGE)
        self.assertIn('FaAmountInput(e.Value?.ToString())',
                      method_block(PAGE, 'private void OnAmountInput'))

    def test_helper_builds_on_format_typing_and_digits(self):
        block = method_block(PAGE, 'private static string FaAmountInput')
        self.assertIn('Fa.FormatTyping(raw)', block)
        self.assertIn('Fa.Digits(', block)
        self.assertIn("Replace('.', '٫')", block)

    def test_format_typing_keeps_three_digit_grouping(self):
        block = method_block(SHARED_FMT, 'public static string FormatTyping(string? value)')
        self.assertIn('"#,##0"', block)

    def test_parsing_stays_on_fa_parse_decimal(self):
        self.assertIn('Fa.ParseDecimal(AmountText(item))',
                      method_block(PAGE, 'private decimal AmountOf'))
        block = method_block(SHARED_FMT, 'public static decimal ParseDecimal(string? input)')
        for frag in ('ToEn(input)', 'Replace(",", "")', 'Replace("٬", "")', 'Replace("٫", ".")'):
            self.assertIn(frag, block)

    def test_operation_ids_still_stable_across_retries(self):
        block = method_block(PAGE, 'private void OnAmountInput')
        self.assertIn('operationIds[item.OrderId] = Guid.NewGuid()', block)


if __name__ == '__main__':
    unittest.main()
