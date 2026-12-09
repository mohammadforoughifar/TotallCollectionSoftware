"""Contracts for the signed SVG chart in the shop reports, not the retired column chart."""
from pathlib import Path
import unittest

CLIENT = Path(__file__).resolve().parents[2] / 'src/Inventory.Client'
CHART = (CLIENT / 'Pages/Operations/OrderReportTrend.razor').read_text()
CSS = (CLIENT / 'wwwroot/css/shop-order-report.css').read_text()

class OrderTrendStyleTests(unittest.TestCase):
    def test_plot_places_signed_values_above_and_below_zero(self):
        self.assertIn('147.5m - (amount / scale) * 122.5m', CHART)
        self.assertIn('Points.Max(p => Math.Abs(p.Amount))', CHART)
        self.assertIn('cy="@F(Y(p.Amount))"', CHART)
        self.assertIn('i == 0 ? "trend-zero-grid"', CHART)
        self.assertIn('Points.Select((p, i) => $"{F(X(i))},{F(Y(p.Amount))}")', CHART)

    def test_palette_singleton_and_dense_plot(self):
        self.assertIn('if (End <= Start) return 495m', CHART)
        self.assertIn('Points.Count + 8) / 9', CHART)
        self.assertIn('.ops-line-sale { color:#059669 }', CSS)
        self.assertIn('.ops-line-purchase { color:#818cf8 }', CSS)
        self.assertIn('.trend-line-chart{overflow-x:auto', CSS)

    def test_exact_readout_accessible_without_a_mouse(self):
        for term in ('tabindex="0"', '@onpointerenter', '@onfocus', '@onclick', '@onkeydown',
                     'p.Amount.MoneyExact()', 'aria-live="polite"', 'class="trend-data"'):
            self.assertIn(term, CHART)
        self.assertIn('width="@F(right-left)"', CHART)  # hit region, not just the 4px dot

if __name__ == '__main__': unittest.main()
