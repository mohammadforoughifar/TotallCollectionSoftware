"""Source contracts: the profit shown for a sales invoice must be one number.

The sales-invoice list and the invoice details modal both render the profit the
server recorded on the document (`Order.TotalProfit` / `OrderLine.Profit`).  The
invoice form used to recompute every line on the client, so the same document
could show one profit in the list/details and another in the form (rounding,
recorded cost, returned quantity).  These contracts keep the form on the
recorded value for untouched lines and keep the client-side preview for new
lines only.
"""

from __future__ import annotations

import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
FORM = ROOT / "src/Inventory.Client/Pages/Orders/OrderForm.razor"
PREVIEW = ROOT / "src/Inventory.Client/Pages/Orders/SaleCostPreview.cs"
ORDERS = ROOT / "src/Inventory.Client/Pages/Orders/Orders.razor"
REPORT = ROOT / "src/Inventory.Client/Pages/Operations/OperationsOrderReport.razor"


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8")


def section(source: str, start: str, end: str) -> str:
    return source.split(start, 1)[1].split(end, 1)[0]


class RecordedProfitContracts(unittest.TestCase):
    def test_form_carries_the_recorded_line_profit(self):
        form = read(FORM)
        self.assertIn("public decimal? RecordedProfit { get; set; }", form)
        self.assertIn("RecordedProfit = l.Profit,", form,
                      "the edit mapping must copy the server-recorded profit onto the line")

    def test_untouched_lines_show_the_recorded_profit(self):
        form = read(FORM)
        profit = re.search(r"private decimal LineProfit\(LineVm l\)(.*?)\n    }", form, re.S)
        self.assertIsNotNone(profit)
        body = profit.group(1)
        self.assertIn("l.RecordedProfit is decimal recorded", body)
        # only an untouched line may reuse the recorded value
        self.assertIn("l.SameOriginalBasis", body)
        self.assertIn("l.SameOriginalDiscount", body)
        self.assertLess(body.index("l.RecordedProfit is decimal recorded"),
                        body.index("var p = products.FirstOrDefault"),
                        "the recorded value is the first branch, not a fallback")

    def test_preview_never_replays_a_saved_line_twice(self):
        form = read(FORM)
        estimate = re.search(r"private SaleCostEstimate\? EstimateLineCost\(LineVm l\)(.*?)\n    }", form, re.S)
        self.assertIsNotNone(estimate)
        body = estimate.group(1)
        self.assertIn("if (l.Id > 0) return null;", body,
                      "a saved line is already in the server history; replaying it again doubles its quantity")
        self.assertIn("x.Id == 0", body, "only new lines may join the unsaved replay")

    def test_new_lines_consume_in_creation_order(self):
        preview = read(PREVIEW)
        self.assertIn("OrderByDescending(x => x.LineId)", preview,
                      "temporary line ids decrease, so descending is creation order")

    def test_list_and_details_render_the_same_recorded_total(self):
        orders = read(ORDERS)
        self.assertIn("@o.TotalProfit.Value.Money()", orders)
        self.assertIn("@viewing.TotalProfit.Value.Money()", orders)
        report = read(REPORT)
        self.assertIn("detail.TotalProfit?.MoneyExact()", report)


if __name__ == "__main__":
    unittest.main()
