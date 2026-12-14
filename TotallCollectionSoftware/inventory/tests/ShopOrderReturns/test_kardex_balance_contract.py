"""Kardex running-balance contracts for timed and legacy-midnight returns."""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "src"
API = ROOT / "Inventory.Api"
SERVICE = (API / "Services/Catalog/InventoryService.cs").read_text(encoding="utf8")
RETURNS = (API / "Services/Catalog/InventoryService.OrderReturns.cs").read_text(encoding="utf8")
CHRONOLOGY = (API / "Services/Catalog/ShopStockChronology.cs").read_text(encoding="utf8")
WAREHOUSING = (API / "Services/Warehousing/WarehousingService.cs").read_text(encoding="utf8")
CHARGED = (API / "Services/Invoicing/SaleChequeReturnService.cs").read_text(encoding="utf8")
CANCELLATION = (API / "Services/Invoicing/SaleChequeCancellationService.cs").read_text(encoding="utf8")
PROBE = (Path(__file__).resolve().parent / "Program.cs").read_text(encoding="utf8")


def section(text: str, start: str, end: str) -> str:
    body = text.split(start, 1)[1]
    return body.split(end, 1)[0]


class KardexRunningBalanceContract(unittest.TestCase):
    def test_shop_kardex_sorts_and_computes_opening_balance_with_one_chronology(self):
        body = section(
            SERVICE,
            "public async Task<List<KardexRow>> GetKardexAsync(",
            "// =============================== نقطه سفارش",
        )
        for token in (
            "SourceDate =", "SourceFloor =", "SortDate =", "DisplayDate =",
            "OrderBy(r => r.SortDate)", "r.SortDate < first.SortDate",
            "OrderByDescending(r => r.SortDate)", "r.SortDate > reset.SortDate",
            "Date = r.DisplayDate",
        ):
            self.assertIn(token, body)
        self.assertNotIn("OrderBy(r => r.Date)", body)

    def test_legacy_return_never_precedes_same_day_source_and_never_fakes_a_clock(self):
        self.assertIn("documentDate >= sourceAt || documentDate.Date != sourceAt.Date", CHRONOLOGY)
        self.assertIn("createdAt.Date == documentDate.Date && createdAt >= sourceAt", CHRONOLOGY)
        self.assertIn("return new(createdAt, createdAt);", CHRONOLOGY)
        # If the server timezone differs, use the source only as a sort floor and retain
        # the original display value instead of presenting server time as browser time.
        self.assertIn("return new(sourceAt, documentDate);", CHRONOLOGY)
        self.assertIn("OrderForReplayAsync", CHRONOLOGY)
        self.assertIn("OrderBy(e => e.SortDate)", WAREHOUSING)
        self.assertIn("Date = chronology.DisplayDate", WAREHOUSING)

    def test_return_snapshots_use_the_exact_instant_while_day_based_rules_stay_intact(self):
        self.assertIn("ReadStockAtInstantAsync(_db, date, doc.WarehouseId, stockIds)", RETURNS)
        self.assertIn("ReturnStockAtInstantAsync(_db, computed.Sale.WarehouseId, req.Date", SERVICE)
        self.assertIn("InventoryService.ReturnStockAtInstantAsync(db, sale.WarehouseId, operationDate", CHARGED)
        availability = section(
            SERVICE,
            "private static async Task<Dictionary<(int WarehouseId, int ProductId), InvoiceStockItem>> ReadStockAvailabilityAsync(",
            "private static async Task<(Quantities OnDay, Quantities FinalShortfalls)>",
        )
        self.assertIn("var end = exactInstant ? instant.AddTicks(1) : dayEnd;", availability)
        self.assertIn("if (exactInstant) docs = docs.Where(t => t.Date < dayEnd);", availability)
        self.assertIn("ShopStockChronology.Resolve(l.Date, l.CreatedAt, l.SourceDate).SortDate", availability)
        # Sale/purchase forward-safe availability and the older day-based cancellation
        # workflow deliberately keep their existing calendar-day contracts.
        self.assertIn("else docs = docs.Where(t => t.Date < end);", availability)
        self.assertIn("InventoryService.ReturnStockAtDateAsync(db, sale.WarehouseId, operationDate", CANCELLATION)

    def test_csharp_probe_locks_the_reported_19092_18892_18992_example(self):
        for token in (
            "Quantity = 19092m", "Quantity = 200m", "Quantity = 100m",
            "new[] { 19092m, 18892m, 18992m }",
            "new Paging.Request(1, 1)", "new Paging.Request(2, 1)",
            "legacy midnight return follows its 14:11 sale",
            "instantKardex.Select(r => r.Balance).SequenceEqual(new[] { 100m, 90m, 95m, 75m })",
        ):
            self.assertIn(token, PROBE)


if __name__ == "__main__":
    unittest.main()
