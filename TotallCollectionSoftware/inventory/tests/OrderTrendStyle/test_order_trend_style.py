"""Contracts for the signed vertical columns on both shop order reports."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
CLIENT = ROOT / 'src/Inventory.Client'
CHART = (CLIENT / 'Pages/Operations/OrderReportTrend.razor').read_text()
CSS = (CLIENT / 'wwwroot/css/shop-order-report.css').read_text()
PREVIEW = (ROOT / 'docs/prototypes/invoice-returns-preview.html').read_text()


class OrderTrendStyleTests(unittest.TestCase):
    def test_signed_column_geometry_not_a_line_chart(self):
        self.assertIn('Points.Max(p => Math.Abs(p.Amount))', CHART)
        self.assertIn('var y = Y(p.Amount)', CHART)
        self.assertIn('y="@F(Math.Min(ZeroY, y))"', CHART)
        self.assertIn('height="@F(Math.Abs(y - ZeroY))"', CHART)
        for view in (CHART, PREVIEW):
            self.assertIn('<rect class="trend-bar', view)
            self.assertIn('<line class="trend-flat"', view)  # real zero, not a fake sliver
            self.assertNotIn('<polyline', view)
            self.assertIn('trend-zero-grid', view)

    def test_calendar_slots_respect_missing_days_and_persian_months(self):
        self.assertIn('lastBucket - firstBucket + 1', CHART)
        self.assertIn('(Bucket(p.PeriodStart) - firstBucket + 0.5m) * slotWidth', CHART)
        for term in ('DateOnly.FromDateTime(date).DayNumber', 'PersianDate.FromGregorian(date)',
                     'year * 12 + month - 1', 'Points.Count + 8) / 9'):
            self.assertIn(term, CHART)
        self.assertIn('Math.Min(44m, slotWidth * 0.72m)', CHART)  # singleton cap + space between adjacent bars

    def test_exact_readout_keyboard_touch_and_print(self):
        for term in ('tabindex="0"', '@onpointerenter', '@onfocus', '@onclick', '@onkeydown',
                     'p.Amount.InvoiceMoney(Purchase)', 'aria-live="polite"', 'class="trend-data"', 'width="@F(slotWidth)"'):
            self.assertIn(term, CHART)
        self.assertIn('.trend-hit-group:focus-visible .trend-slot', CSS)
        self.assertIn('.trend-column-chart{overflow-x:auto', CSS)
        self.assertIn('@media print{.shop-order-report .trend-svg{min-width:0}', CSS)

    def test_sales_bars_and_legend_use_the_net_card_accent(self):
        for theme in (CSS, PREVIEW):
            self.assertIn('--net-accent:#3949ab', theme)
            self.assertRegex(theme, r'\.kpi-net:before\s*\{[^}]*background:var\(--net-accent\)')
            self.assertRegex(theme, r'\.trend-card\s*\{\s*--bar-ink:var\(--net-accent\)')
            self.assertRegex(theme, r'\.trend-bar\s*\{\s*fill:var\(--bar-ink\)')
            self.assertRegex(theme, r'\.legend-net\s*\{\s*background:var\(--bar-ink\)')
            self.assertRegex(theme, r'#purchaseReportPage\s+\.trend-card\s*\{\s*--bar-ink:#818cf8')
            self.assertIn('fill:var(--negative-ink)', theme)


if __name__ == '__main__': unittest.main()
