"""Contracts for the responsive visit controls covered by the Chromium fixture."""
from pathlib import Path
import re
import unittest


CLIENT = Path(__file__).resolve().parents[2] / 'src/Inventory.Client'


def source(path):
    return (CLIENT / path).read_text(encoding='utf-8')


class VisitResponsiveControls(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.form = source('Pages/SalesVisit/VisitForm.razor')
        cls.finance = source('Pages/SalesVisit/VisFinanceModal.razor')
        cls.catalog = source('Pages/SalesVisit/VisitCatalog.razor')
        cls.css = source('wwwroot/css/app.css')
        cls.menu = source('wwwroot/js/order-entry.js')

    def test_catalog_drawer_can_close_at_every_drawer_width(self):
        button = re.search(r'<button[^>]*class="catord-cart-close[^>]*>[^<]*<i[^>]*></i></button>', self.catalog, re.S)
        self.assertIsNotNone(button)
        for value in ('type="button"', 'd-xl-none', 'title="بستن سبد"', 'aria-label="بستن سبد"', 'cartOpen = false'):
            self.assertIn(value, button.group())
        self.assertIn('.catord:has(.catord-cart.is-open) .catord-mobilebar { display: none; }', self.css)

    def test_both_installment_tables_keep_semantics_and_mobile_labels(self):
        for markup, row in ((self.form, 'data-vis-inst-row'), (self.finance, 'data-fin-inst-row')):
            with self.subTest(row=row):
                self.assertRegex(markup, r'class="(?:vis-inst-table|table-responsive) vis-installments"')
                self.assertIn('class="table table-sm align-middle mb-1" role="table"', markup)
                self.assertIn(row + '="@' + ('i' if row.startswith('data-vis') else 'idx') + '" role="row"', markup)
                self.assertIn('data-label="سررسید" role="cell"', markup)
                self.assertIn('data-label="مبلغ (ریال)" role="cell"', markup)
                self.assertIn('data-label="باقی‌مانده" role="cell"', markup)
                self.assertIn('title="حذف قسط" aria-label="حذف قسط"', markup)
        mobile = self.css.split('.vis-installments .vis-inst-date {', 1)[1].split('/* ============================================================', 1)[0]
        for value in ('@media (max-width: 767.98px)', 'grid-template-columns: repeat(2, minmax(0, 1fr))',
                      '.vis-installments .vis-inst-actions { grid-column: 2; grid-row: 1;',
                      '.vis-installments .vis-inst-date { grid-column: 1 / -1; grid-row: 2;',
                      'content: attr(data-label)'):
            self.assertIn(value, mobile)

    def test_shared_combos_reopen_when_input_stays_focused(self):
        for name in ('SearchSelect', 'SearchSelectStr'):
            with self.subTest(name=name):
                src = source('Shared/' + name + '.razor')
                self.assertIn('@onclick="OnClick"', src)
                self.assertIn('!open && !opening ? OnFocus() : Task.CompletedTask', src)
                self.assertIn('if (open || opening) return;', src)
                self.assertIn('finally { opening = false; }', src)
                self.assertIn('if (e.Key is "ArrowDown" or "ArrowUp")', src)
                self.assertIn('await OnFocus();', src)
        self.assertIn('@onclick="@(() => OnComboClick(l))"', self.form)
        self.assertIn('IsComboOpen(l) ? Task.CompletedTask : OpenCombo(l)', self.form)
        self.assertIn('if (IsComboOpen(l)) return;', self.form)

    def test_local_payment_lists_show_all_options_on_focus(self):
        for component in ('SearchSelect Items="CashTypeLookup"', 'SearchSelect Items="@CashAccountLookup"',
                          'SearchSelectStr Items="@ChequeBankNames"'):
            with self.subTest(component=component):
                block = self.form.split('<' + component, 1)[1].split('/>', 1)[0]
                self.assertIn('ShowAllOnFocus="true"', block)
                self.assertIn('ConstrainToModal="true"', block)

    def test_report_date_columns_leave_room_for_the_full_persian_date(self):
        report = source('Pages/SalesVisit/RequestsReport.razor')
        for label in ('از تاریخ', 'تا تاریخ'):
            with self.subTest(label=label):
                match = re.search(r'<div class="([^"]+)">\s*<label class="form-label">' + label + '</label>', report)
                self.assertIsNotNone(match)
                self.assertIn('col-12', match.group(1).split())
                self.assertIn('col-sm-6', match.group(1).split())
                self.assertIn('col-md-3', match.group(1).split())
                self.assertIn('col-xl-2', match.group(1).split())

    def test_page_animation_and_sticky_menu_boundaries(self):
        self.assertIn('.vis-form.fade-in, .stripe-dashboard.fade-in, .vmo.fade-in, .sales-finance-queue.fade-in', self.css)
        animation = re.search(r'@keyframes salesVisitFadeIn\s*\{([^}]*)\}', self.css)
        self.assertIsNotNone(animation)
        self.assertIn('opacity:', animation.group(1))
        self.assertNotIn('transform', animation.group(1))
        self.assertIn('class="fin-page-container fade-in sales-finance-queue"', source('Pages/SalesVisit/FinanceQueue.razor'))
        clip = self.menu.split('function menuClipBox(anchor, menu)', 1)[1].split('function isRtl', 1)[0]
        self.assertIn("querySelector('.tabbar')", clip)
        self.assertIn("querySelector('.app-bottom-nav')", clip)
        self.assertIn('safeTop = Math.max(safeTop, r.bottom + margin)', clip)
        self.assertIn('safeBottom = Math.min(safeBottom, r.top - margin)', clip)


if __name__ == '__main__':
    unittest.main()
