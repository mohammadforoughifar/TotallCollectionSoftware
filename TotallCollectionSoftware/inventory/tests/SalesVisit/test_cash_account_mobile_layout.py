"""Regression contracts for the visit-order cash account field on narrow screens."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
FORM = (ROOT / 'src/Inventory.Client/Pages/SalesVisit/VisitForm.razor').read_text(encoding='utf-8')
SEARCH = (ROOT / 'src/Inventory.Client/Shared/SearchSelect.razor').read_text(encoding='utf-8')


class CashAccountMobileLayout(unittest.TestCase):
    def test_selector_and_add_button_share_a_dedicated_flex_row(self):
        account = FORM.split('data-vis-cash-account', 1)[1].split('</div>', 1)[0]
        self.assertIn('class="vis-pay-account"', FORM)
        self.assertNotIn('input-group', account)
        self.assertRegex(account, r'<SearchSelect Items="@CashAccountLookup"[\s\S]*?ValueChanged="OnCashAccountPicked"')
        self.assertRegex(account, r'<button[^>]*aria-label="تعریف صندوق/بانک جدید"')
        self.assertLess(account.index('<SearchSelect'), account.index('<button'))
        self.assertIn('@onclick="() => OpenQuickBank(CashKind == CashType.Cash ? TreasuryAccountKind.Cash : TreasuryAccountKind.Bank)"', account)

    def test_selector_can_shrink_without_moving_clear_or_add_button(self):
        rules = FORM.split('/* صندوق/بانک: SearchSelect', 1)[1].split('@@media (max-width: 576px)', 1)[0]
        self.assertIn('.vis-form .vis-pay-account { display: flex; align-items: stretch; width: 100%; min-width: 0; }', rules)
        self.assertRegex(rules, r'\.vis-pay-account > \.ss\s*\{[^}]*flex: 1 1 0; min-width: 0;')
        self.assertRegex(rules, r'\.vis-pay-account > \.ss > \.form-control\s*\{[^}]*width: 100%; min-width: 0;[^}]*padding-left: 2\.35rem;')
        self.assertRegex(rules, r'\.vis-pay-account > \.btn\s*\{[^}]*flex: 0 0 auto;[^}]*margin-inline-start: \.4rem;')
        self.assertIn('class="ss-clear"', SEARCH)
        self.assertIn('ValueChanged.InvokeAsync(0)', SEARCH)


if __name__ == '__main__':
    unittest.main()
