"""Contract probes for the costing-method profit preview (no .NET needed).

The real numbers are computed by a direct port of `Inventory.Shared/SaleCostLayers.cs`
(FIFO/LIFO/weighted average over cost layers). These tests protect the contract the UI
and the API must keep:

* the profit column of the sales invoice is driven by the configured costing method,
  not by the product's average cost;
* the engine lives in Inventory.Shared so the form preview and the posting path cannot
  drift apart;
* the preview endpoint is profit-permission protected and date based;
* the layer rules (sale return at recorded cost, shortfall/first-row ordering) hold.

Run: python3 -m unittest discover -s tests/SaleCostLayers -p 'test*.py' -v
"""
from __future__ import annotations

import re
import unittest
from decimal import Decimal
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SHARED_ENGINE = ROOT / "src/Inventory.Shared/SaleCostLayers.cs"
API_SERVICE = ROOT / "src/Inventory.Api/Services/Catalog/InventoryService.cs"
API_CONTROLLER = ROOT / "src/Inventory.Api/Controllers/Sales/OrdersController.cs"
CLIENT_PREVIEW = ROOT / "src/Inventory.Client/Pages/Orders/SaleCostPreview.cs"
CLIENT_FORM = ROOT / "src/Inventory.Client/Pages/Orders/OrderForm.razor"
CLIENT_FORM_CSS = ROOT / "src/Inventory.Client/Pages/Orders/OrderForm.razor.css"
SETTINGS_PAGE = ROOT / "src/Inventory.Client/Pages/Settings/Index.razor"
PREVIEW_PAGE = ROOT.parent.parent / "preview/sale-profit-preview.html"


def layers_compute(moves: list[tuple[str, Decimal, Decimal, Decimal | None, bool]], targets: set[int],
                   method: str, default_cost: Decimal) -> dict[int, tuple[Decimal, bool]]:
    """Port of SaleCostLayers.Compute — mirrors the C# control flow line by line."""
    method = (method or "Average").strip().upper()
    method = {"FIFO": "FIFO", "LIFO": "LIFO"}.get(method, "Average")
    layers: list[list[Decimal]] = []
    avg_qty, avg_cost = Decimal(0), Decimal(0)
    estimated = False
    result: dict[int, tuple[Decimal, bool]] = {}

    def consume_first(qty: Decimal) -> None:
        remaining = qty
        while remaining > 0 and layers:
            if layers[0][0] <= remaining:
                remaining -= layers[0][0]
                layers.pop(0)
            else:
                layers[0][0] -= remaining
                remaining = Decimal(0)

    def consume(qty: Decimal) -> tuple[Decimal, Decimal]:
        nonlocal avg_qty
        if method == "Average":
            unit = avg_cost if (avg_qty > 0 or avg_cost > 0) else default_cost
            consume_first(qty)
            avg_qty -= qty
            return unit, max(Decimal(0), -avg_qty)
        remaining, cost_sum, taken = qty, Decimal(0), Decimal(0)
        while remaining > 0 and layers:
            index = 0 if method == "FIFO" else len(layers) - 1
            layer = layers[index]
            take = min(layer[0], remaining)
            cost_sum += take * layer[1]
            taken += take
            remaining -= take
            if layer[0] - take <= 0:
                layers.pop(index)
            else:
                layer[0] -= take
        if remaining > 0:
            fallback = (cost_sum / taken) if taken > 0 else (avg_cost if avg_cost > 0 else default_cost)
            cost_sum += remaining * fallback
            taken += remaining
        avg_qty -= qty
        return (cost_sum / taken if taken > 0 else default_cost), remaining

    for line_id, kind, qty, price, snapshot, non_stock in moves:
        if non_stock:
            continue
        if kind in ("Purchase",):
            if qty <= 0 or price < 0:
                estimated = True
            if qty > 0:
                layers.append([qty, price])
                purchased = avg_qty + qty
                if purchased != 0:
                    avg_cost = (avg_qty * avg_cost + qty * price) / purchased
                avg_qty = purchased
        elif kind == "SaleReturn":
            if qty <= 0:
                estimated = True
            elif snapshot is None or snapshot < 0:
                estimated = True
            else:
                layers.append([qty, snapshot])
                returned = avg_qty + qty
                if returned != 0:
                    avg_cost = (avg_qty * avg_cost + qty * snapshot) / returned
                avg_qty = returned
        elif kind in ("Sale", "PurchaseReturn", "WarrantyOut", "Scrap"):
            if qty <= 0:
                estimated = True
            unit, shortfall = consume(max(Decimal(0), qty))
            if shortfall > 0:
                estimated = True
            if line_id in targets:
                result[line_id] = (unit, estimated)
        else:  # Initial / Adjustment
            if qty <= 0:
                estimated = True
            layers.clear()
            base = price if price > 0 else (avg_cost if avg_cost > 0 else default_cost)
            if qty > 0:
                layers.append([qty, base])
            avg_qty = qty
            if avg_cost == 0:
                avg_cost = base
    return result


SCENARIO = [
    (1, "Purchase", Decimal(91), Decimal(790_000), None, False),
    (2, "Purchase", Decimal(9), Decimal(900_000), None, False),
    (3, "Purchase", Decimal(19_000), Decimal(1_000_000), None, False),
]
SALE = (10, "Sale", Decimal(200), Decimal(1_200_000), None, False)
REVENUE = Decimal(200) * Decimal(1_200_000)


class CostingMathTests(unittest.TestCase):
    def test_fifo_cost_and_profit(self):
        result = layers_compute(SCENARIO + [SALE], {10}, "FIFO", Decimal(0))[10]
        unit, estimated = result
        self.assertEqual(unit, Decimal(899_950))
        self.assertFalse(estimated)
        self.assertEqual(unit * 200, Decimal(179_990_000))
        self.assertEqual(REVENUE - unit * 200, Decimal("60010000"))

    def test_lifo_cost_and_profit(self):
        unit, estimated = layers_compute(SCENARIO + [SALE], {10}, "LIFO", Decimal(0))[10]
        self.assertEqual(unit, Decimal(1_000_000))
        self.assertFalse(estimated)
        self.assertEqual(REVENUE - unit * 200, Decimal("40000000"))

    def test_average_matches_the_number_the_old_form_showed(self):
        unit, _ = layers_compute(SCENARIO + [SALE], {10}, "Average", Decimal(0))[10]
        self.assertAlmostEqual(unit, Decimal("998952.3560209424"), places=6)
        profit = REVENUE - unit * 200
        self.assertEqual(round(profit, 2), Decimal("40209528.80"))

    def test_lifo_spills_into_the_previous_layer(self):
        # جدیدترین لایه (۹۱ عدد ۸۰۰٬۰۰۰ ریالی) اول مصرف می‌شود، بعد لایهٔ ۱٬۰۰۰٬۰۰۰ ریالی.
        moves = [
            (1, "Purchase", Decimal(19_000), Decimal(1_000_000), None, False),
            (2, "Purchase", Decimal(91), Decimal(800_000), None, False),
            (9, "Sale", Decimal(19_050), Decimal(0), None, False),
        ]
        unit, _ = layers_compute(moves, {9}, "LIFO", Decimal(0))[9]
        expected = (Decimal(91) * Decimal(800_000) + Decimal(18_959) * Decimal(1_000_000)) / Decimal(19_050)
        self.assertAlmostEqual(unit, expected, places=6)

    def test_two_rows_of_one_invoice_consume_in_order(self):
        moves = SCENARIO + [
            (10, "Sale", Decimal(200), Decimal(0), None, False),
            (11, "Sale", Decimal(50), Decimal(0), None, False),
        ]
        first, _ = layers_compute(moves, {10}, "FIFO", Decimal(0))[10]
        both = layers_compute(moves, {10, 11}, "FIFO", Decimal(0))
        self.assertEqual(first, Decimal(899_950))
        self.assertEqual(both[11][0], Decimal(1_000_000))

    def test_sale_return_uses_recorded_cost(self):
        moves = SCENARIO + [
            (20, "SaleReturn", Decimal(50), Decimal(1_200_000), Decimal(1_000_000), False),
            (21, "Sale", Decimal(200), Decimal(0), None, False),
        ]
        unit, estimated = layers_compute(moves, {21}, "LIFO", Decimal(0))[21]
        self.assertEqual(unit, Decimal(1_000_000))
        self.assertFalse(estimated)

    def test_missing_recorded_return_cost_is_estimated(self):
        moves = SCENARIO + [
            (20, "SaleReturn", Decimal(50), Decimal(1_200_000), None, False),
            (21, "Sale", Decimal(200), Decimal(0), None, False),
        ]
        _, estimated = layers_compute(moves, {21}, "FIFO", Decimal(0))[21]
        self.assertTrue(estimated)

    def test_shortfall_is_estimated(self):
        moves = [
            (1, "Purchase", Decimal(10), Decimal(100_000), None, False),
            (2, "Sale", Decimal(15), Decimal(0), None, False),
        ]
        unit, estimated = layers_compute(moves, {2}, "LIFO", Decimal(0))[2]
        self.assertTrue(estimated)
        self.assertEqual(unit, Decimal(100_000))

    def test_non_stock_return_keeps_layers(self):
        moves = [
            (1, "Purchase", Decimal(10), Decimal(100), None, False),
            (2, "SaleReturn", Decimal(4), Decimal(0), Decimal(0), True),
            (3, "Sale", Decimal(10), Decimal(0), None, False),
        ]
        unit, estimated = layers_compute(moves, {3}, "FIFO", Decimal(0))[3]
        self.assertEqual(unit, Decimal(100))
        self.assertFalse(estimated)

    def test_new_invoice_lines_consume_in_creation_order(self):
        # دو سطر تازهٔ یک فاکتور با همان شناسهٔ موقت منفی فرم: سطر نخست باید نخست
        # از لایهٔ ارزان‌تر مصرف کند (همان ترتیبی که سرور با شناسهٔ سطر رعایت می‌کند).
        moves = [
            (1, "Purchase", Decimal(10), Decimal(100), None, False),
            (2, "Purchase", Decimal(10), Decimal(200), None, False),
            (-1_000_001, "Sale", Decimal(8), Decimal(0), None, False),
            (-1_000_002, "Sale", Decimal(8), Decimal(0), None, False),
        ]
        result = layers_compute(moves, {-1_000_001, -1_000_002}, "FIFO", Decimal(0))
        self.assertEqual(result[-1_000_001][0], Decimal(100))
        self.assertEqual(result[-1_000_002][0], Decimal(175))

    def test_reversed_new_line_order_would_swap_the_line_profits(self):
        # همان دو سطر اگر برعکس مصرف شوند، سود هر سطر جابه‌جا می‌شود (جمع سند ثابت می‌ماند).
        moves = [
            (1, "Purchase", Decimal(10), Decimal(100), None, False),
            (2, "Purchase", Decimal(10), Decimal(200), None, False),
            (-1_000_002, "Sale", Decimal(8), Decimal(0), None, False),
            (-1_000_001, "Sale", Decimal(8), Decimal(0), None, False),
        ]
        result = layers_compute(moves, {-1_000_001, -1_000_002}, "FIFO", Decimal(0))
        self.assertEqual(result[-1_000_001][0], Decimal(175))
        self.assertEqual(result[-1_000_002][0], Decimal(100))

    def test_opening_balance_resets_basis(self):
        moves = [
            (1, "Purchase", Decimal(10), Decimal(100), None, False),
            (2, "Initial", Decimal(5), Decimal(300), None, False),
            (3, "Sale", Decimal(3), Decimal(0), None, False),
        ]
        unit, _ = layers_compute(moves, {3}, "FIFO", Decimal(0))[3]
        self.assertEqual(unit, Decimal(300))


class ContractTests(unittest.TestCase):
    def test_engine_lives_in_shared(self):
        source = SHARED_ENGINE.read_text(encoding="utf-8")
        self.assertIn("public static class SaleCostLayers", source)
        self.assertIn('public const string Fifo = "FIFO"', source)
        self.assertIn("public const string Lifo = \"LIFO\"", source)
        self.assertIn("public const string Average = \"Average\"", source)

    def test_posting_path_uses_the_shared_engine(self):
        source = API_SERVICE.read_text(encoding="utf-8")
        self.assertIn("SaleCostLayers.Compute(moves, targets, method, defaultCost)", source)
        # the inline duplicate inside ComputeSaleCosts must be gone: that method is now a thin adapter
        compute = re.search(r"private static Dictionary<int, decimal> ComputeSaleCosts\((.*?)\n    }", source, re.S)
        self.assertIsNotNone(compute)
        self.assertNotIn("layers.Count - 1", compute.group(1), "no second FIFO/LIFO implementation")
        self.assertNotIn("avgCost =", compute.group(1), "no second average implementation")

    def test_preview_endpoint_is_profit_protected(self):
        source = API_CONTROLLER.read_text(encoding="utf-8")
        endpoint = re.search(r'\[HttpGet\("sale-cost-history"\)\](.*?)\n    }', source, re.S)
        self.assertIsNotNone(endpoint, "sale-cost-history endpoint exists")
        body = endpoint.group(1)
        self.assertIn("CanSeeProfitAsync()", body)
        self.assertIn("DateQuery.Parse(date)", body)

    def test_preview_uses_the_configured_method(self):
        service = API_SERVICE.read_text(encoding="utf-8")
        history = re.search(r"public async Task<SaleCostHistoryDto> GetSaleCostHistoryAsync(.*?)\n    }", service, re.S)
        self.assertIsNotNone(history)
        body = history.group(1)
        self.assertIn("CostingMethod", body)
        self.assertIn("SaleCostLayers.NormalizeMethod", body)
        self.assertIn("_db.InvStocks.AnyAsync", body, "warehouse-ledger costing is not guessed")

    def test_client_preview_is_method_based(self):
        preview = CLIENT_PREVIEW.read_text(encoding="utf-8")
        self.assertIn("SaleCostLayers.Compute(moves, rows.Select(r => r.LineId).ToList(), dto.Method, dto.DefaultCost)", preview)
        self.assertIn("batches", preview, "the column is not replayed once per row")
        self.assertIn("InFlight", preview, "render-time calls cannot create request storms")
        self.assertIn("x.ProductId == productId", preview, "rows of another product never consume these layers")

    def test_form_no_longer_uses_average_cost_for_the_profit_column(self):
        form = CLIENT_FORM.read_text(encoding="utf-8")
        self.assertIn("EstimateLineCost(l)", form)
        # the old average-only calculation must be gone from LineProfit
        profit = re.search(r"private decimal LineProfit\(LineVm l\)(.*?)\n    }", form, re.S)
        self.assertIsNotNone(profit)
        self.assertNotIn("p.AvgCost > 0 ? p.AvgCost : p.PurchasePrice", profit.group(1))
        # average cost may only remain as the labelled fallback
        self.assertIn("return p.AvgCost > 0 ? p.AvgCost : p.PurchasePrice;",
                      re.search(r"private decimal LineUnitCost\(LineVm l, Product p\)(.*?)\n    }", form, re.S).group(1))

    def test_test_project_does_not_reference_the_api(self):
        project = (ROOT / "tests/SaleCostLayers/SaleCostLayers.csproj").read_text(encoding="utf-8")
        self.assertIn("Inventory.Shared.csproj", project)
        self.assertNotIn("Inventory.Api.csproj", project, "the pure engine test needs no API/EF dependency")

    def test_costing_badge_above_invoice_lines(self):
        form = CLIENT_FORM.read_text(encoding="utf-8")
        # the badge lives in the "اقلام فاکتور" header row, only for sales
        header = form[form.index("اقلام فاکتور"):form.index("اقلام فاکتور") + 2000]
        self.assertIn("costing-badge", header)
        self.assertNotIn("@onclick=\"OpenCostingMethodDialog\"", header, "the badge is read-only")
        self.assertIn("data-costing-method", header)
        self.assertIn("saleCostMethodTitle", header)
        # the read-only method is available even without profit-history permission
        self.assertIn('ApiClient.GetAsync<ShopCostingMethodDto>("api/orders/costing-method")', form)
        css = CLIENT_FORM_CSS.read_text(encoding="utf-8")
        self.assertIn(".costing-badge", css)
        self.assertIn(".costing-badge.is-pending", css)
        self.assertIn("@media (max-width: 576px)", css)

    def test_preview_settings_page_reads_the_saved_method(self):
        page = (PREVIEW_PAGE.parent / "settings.html").read_text(encoding="utf-8")
        self.assertIn("tcs.settings.inventory", page, "same shared settings key as the invoice modal")
        self.assertIn("costingMethod", page)
        self.assertIn("?tab=inventory", page)

    def test_costing_method_is_read_only_in_sale_form(self):
        form = CLIENT_FORM.read_text(encoding="utf-8")
        self.assertIn("روش قیمت‌گذاری خروج انبار", form)
        self.assertNotIn("data-costing-dialog", form)
        self.assertNotIn("SettingsSvc.SaveAsync", form)
        self.assertNotIn("OpenCostingMethodDialog", form)
        self.assertNotIn("costingSavedNote", form)

    def test_settings_page_accepts_a_direct_tab_link(self):
        settings = SETTINGS_PAGE.read_text(encoding="utf-8")
        self.assertIn("QueryTab()", settings)
        self.assertIn('?tab=', settings)
        self.assertIn("Tabs.Any(x => x.Key == requested)", settings)

    def test_interactive_preview_exists_and_uses_the_same_engine(self):
        page = PREVIEW_PAGE.read_text(encoding="utf-8")
        self.assertIn("function compute(moves, targetIds, method, defaultCost)", page, "same engine shape")
        self.assertIn("میانگین موزون", page)
        self.assertIn("costing-badge", page, "the method badge is shown above the lines")
        # requested change: the modal only saves; it must not navigate to the settings page
        self.assertNotIn("saveOnlyModal", page, "a single save button remains")
        self.assertNotIn("ذخیره و رفتن به تنظیمات", page)
        self.assertNotIn("location.href = 'settings.html?tab=inventory'", page)
        self.assertIn("$('saveModal').onclick = () => { persistMethod(); closeModal(); };", page)
        self.assertIn("این بخش در تنظیمات هم قابل تغییر است", page)
        self.assertNotIn("پس اگر بعداً تنظیمات را باز کنید", page)
        self.assertIn("تخمینی", page, "the estimated label is part of the preview")
        # requested cleanup: the two extra panels are gone
        self.assertNotIn('class="grid2"', page)
        self.assertNotIn("چرا این عدد؟", page)
        self.assertNotIn("مقایسهٔ سه روش", page)
        # the modal writes into the shared settings store; the settings page reads the same key
        self.assertIn("tcs.settings.inventory", page)
        settings_page = (PREVIEW_PAGE.parent / "settings.html").read_text(encoding="utf-8")
        self.assertIn("tcs.settings.inventory", settings_page)
        self.assertIn("?tab=inventory", settings_page)
        self.assertIn("1,200,000".replace(",", "") if False else "1200000", page, "reported scenario is the default")

    def test_profit_column_shows_the_method(self):
        form = CLIENT_FORM.read_text(encoding="utf-8")
        self.assertIn("profitMethodCaption", form)
        self.assertIn("profitHasFallback", form)
        # render-time refresh is guarded by an explicit stale flag
        self.assertIn("private void MarkSaleCostStale()", form)
        self.assertIn("private bool saleCostStale;", form)


if __name__ == "__main__":
    unittest.main()
