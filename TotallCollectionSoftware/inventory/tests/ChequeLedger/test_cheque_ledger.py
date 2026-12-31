"""Contracts: opening-balance cheques and invoice cheques must be visible in both ledgers.

Two separate tables hold cheques:
  * `Cheques`      — cheques attached to a sale/purchase invoice
  * `TrsCheques`   — the treasury cheque ledger (also used by the opening-balance wizard)

Previously the shop's "credit & treasury management" page only read `Cheques`
(so opening-balance cheques were invisible), and the treasury "unified ledger of
received/paid documents" page only read `TrsCheques` (so purchase/sale cheques
were invisible).  These tests pin the unification:

  1. an explicit `IsOpening` marker on `TrsCheques` (schema + wizard stamping),
  2. the treasury ledger merges invoice cheques and marks their `Source`,
  3. the credit page lists opening cheques with the marker,
  4. operations that act on a single table are never offered for rows of the
     other table (their ids live in different id spaces).
"""

from __future__ import annotations

import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / "src"

ENUM = SRC / "Inventory.Shared/Enums.cs"
TREASURY_DTO = SRC / "Inventory.Shared/Dtos/TreasuryDtos.cs"
OPERATION_DTO = SRC / "Inventory.Shared/Dtos/OperationDtos.cs"
ENTITY = SRC / "Inventory.Api/Entities/Treasury/Treasury.cs"
SCHEMA = SRC / "Inventory.Api/Data/TrsChequeOpeningSchemaV1.cs"
INITIALIZER = SRC / "Inventory.Api/Data/DbInitializer.cs"
SERVICE = SRC / "Inventory.Api/Services/Treasury/TreasuryService.cs"
CONTRACT = SRC / "Inventory.Api/Services/Treasury/ITreasuryService.cs"
CONTROLLER = SRC / "Inventory.Api/Controllers/Treasury/TreasuryController.cs"
INVENTORY = SRC / "Inventory.Api/Services/Catalog/InventoryService.cs"
CLIENT_IFACE = SRC / "Inventory.Client/Services/ITreasuryApi.cs"
CLIENT_IMPL = SRC / "Inventory.Client/Services/TreasuryApiServices.cs"
LEDGER_PAGE = SRC / "Inventory.Client/Pages/Treasury/TrsCheques.razor"
CREDIT_PAGE = SRC / "Inventory.Client/Pages/Shop/ShopCreditManagement.razor"
WIZARD = SRC / "Inventory.Client/Pages/Shop/OpeningBalanceWizard.razor"


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8")


def method_body(source: str, signature: str) -> str:
    """Return the brace-balanced body of the first method whose signature contains `signature`."""
    index = source.find(signature)
    assert index >= 0, f"signature not found: {signature}"
    start = source.index("{", index)
    depth = 0
    for position in range(start, len(source)):
        if source[position] == "{":
            depth += 1
        elif source[position] == "}":
            depth -= 1
            if depth == 0:
                return source[start:position + 1]
    raise AssertionError("unbalanced braces")


class OpeningMarkerTests(unittest.TestCase):
    def test_enum_distinguishes_both_sources(self):
        source = read(ENUM)
        self.assertIn("public enum ChequeSource", source)
        self.assertRegex(source, r"enum ChequeSource[\s\S]*?Treasury\s*=\s*0[\s\S]*?Invoice\s*=\s*1")

    def test_entity_has_persisted_marker_and_non_mapped_projection_fields(self):
        source = read(ENTITY)
        self.assertIn("public bool IsOpening { get; set; }", source)
        self.assertRegex(source, r"NotMapped[\s\S]*?public ChequeSource Source")
        self.assertIn("public string? OrderNumber { get; set; }", source)
        self.assertIn("public int? OrderTransactionId { get; set; }", source)

    def test_schema_adds_the_column_for_both_providers(self):
        source = read(SCHEMA)
        self.assertIn("COL_LENGTH(N'dbo.TrsCheques', N'IsOpening')", source)
        self.assertIn("ALTER TABLE [dbo].[TrsCheques] ADD [IsOpening]", source)
        self.assertIn("ALTER TABLE [TrsCheques] ADD COLUMN [IsOpening]", source)
        self.assertIn("PRAGMA table_info([TrsCheques])", source)
        initializer = read(INITIALIZER)
        self.assertEqual(initializer.count("TrsChequeOpeningSchemaV1.EnsureAsync(db)"), 2,
                         "both the SQLite and SQL Server startup paths must repair the column")
        # older opening cheques are flagged once, at the moment the column is added
        self.assertIn("SET [IsOpening] = 1", source)
        self.assertIn("اول دوره", source)
        self.assertIn("UPDATE [TrsCheques] SET [IsOpening] = 1", source)

    def test_wizard_stamps_the_marker(self):
        source = read(WIZARD)
        self.assertIn("newCheque.IsOpening = true;", source)
        self.assertIn("IsOpening = ch.IsOpening", source, "editing an existing cheque must keep its marker")

    def test_save_persists_the_marker(self):
        body = method_body(read(SERVICE), "public async Task<TrsCheque> SaveChequeAsync")
        self.assertIn("e.IsOpening = dto.IsOpening;", body)


class LedgerMergeTests(unittest.TestCase):
    def test_service_reads_invoice_cheques_and_marks_them(self):
        body = method_body(read(SERVICE), "public async Task<PagedResult<TrsCheque>> GetChequesAsync")
        self.assertIn("_db.Cheques.AsNoTracking()", body)
        self.assertIn("_db.TrsCheques.AsNoTracking()", body)
        self.assertIn("Source = ChequeSource.Invoice", body)
        self.assertIn("Source = ChequeSource.Treasury", body)
        self.assertIn("IsOpening = c.IsOpening", body)

    def test_pagination_is_correct_for_the_merged_list(self):
        body = method_body(read(SERVICE), "public async Task<PagedResult<TrsCheque>> GetChequesAsync")
        self.assertIn("treasuryTotal + invoiceTotal", body, "total must cover both sources")
        # each source is capped at the end of the requested page before merging
        self.assertIn("var limit = page * pageSize;", body)
        self.assertGreaterEqual(body.count(".Take(limit)"), 2)
        self.assertIn(".Skip((page - 1) * pageSize).Take(pageSize)", body)

    def test_contract_and_controller_expose_the_filters(self):
        self.assertIn("ChequeSource? source = null, bool? isOpening = null", read(CONTRACT))
        controller = read(CONTROLLER)
        self.assertIn("[FromQuery] ChequeSource? source = null, [FromQuery] bool? isOpening = null", controller)
        self.assertIn("Paging.ToPageSize(take, pageSize), source, isOpening", controller)

    def test_client_service_passes_the_filters(self):
        interface = read(CLIENT_IFACE)
        self.assertIn("int page = 1, int pageSize = 15, ChequeSource? source = null, bool? isOpening = null", interface)
        impl = read(CLIENT_IMPL)
        self.assertIn('q += $"&source={source}";', impl)
        self.assertIn('q += $"&isOpening=', impl)

    def test_dto_carries_source_and_order(self):
        dto = read(TREASURY_DTO)
        self.assertIn("public ChequeSource Source { get; set; } = ChequeSource.Treasury;", dto)
        self.assertIn("public bool IsOpening { get; set; }", dto)
        self.assertIn("public string? OrderNumber { get; set; }", dto)
        self.assertIn("public int? OrderTransactionId { get; set; }", dto)

    def test_ledger_page_filters_and_guards_actions(self):
        page = read(LEDGER_PAGE)
        self.assertIn("private ChequeSource? source;", page)
        self.assertIn("private bool? isOpening;", page)
        self.assertIn("OnSource(ChangeEventArgs", page)
        self.assertIn("OnIsOpening(ChangeEventArgs", page)
        self.assertIn("فقط چک‌های اول دوره", page)
        self.assertIn("اسناد فاکتور خرید و فروش", page)
        # treasury-only operations must not be offered for invoice cheques
        self.assertIn("if (ch.Source == ChequeSource.Treasury)", page)
        self.assertIn("چک اول دوره", page)

    def test_ledger_page_keeps_treasury_operations_for_treasury_rows(self):
        page = read(LEDGER_PAGE)
        # the guard must wrap the operation buttons, not just the detail link
        guard = page.index("if (ch.Source == ChequeSource.Treasury)")
        detail = page.index("OpenDetail(ch)", guard)
        action = page.index("OpenAction(ch)", guard)
        delete = page.index("Delete(ch)", guard)
        self.assertLess(detail, action)
        self.assertLess(action, delete)
        self.assertLess(delete, page.index("else", detail))


class CreditPageTests(unittest.TestCase):
    def test_service_lists_opening_cheques(self):
        body = method_body(read(INVENTORY), "public async Task<List<ShopChequeItem>> GetShopChequesAsync")
        self.assertIn("_db.TrsCheques.AsNoTracking()", body)
        self.assertIn(".Where(c => c.IsOpening)", body)
        self.assertIn("IsOpening = true", body)

    def test_summary_counts_opening_cheques(self):
        body = method_body(read(INVENTORY), "public async Task<ShopCreditSummary> GetShopCreditSummaryAsync")
        self.assertIn("_db.TrsCheques.AsNoTracking().Where(c => c.IsOpening)", body)
        self.assertIn("inHand.Count + inHandOpening.Count", body)

    def test_item_dto_has_the_marker(self):
        self.assertIn("public bool IsOpening { get; set; }", read(OPERATION_DTO))

    def test_page_filters_and_guards_actions(self):
        page = read(CREDIT_PAGE)
        self.assertIn("private string chequeSourceFilter = \"\";", page)
        self.assertIn('if (chequeSourceFilter == "opening")', page)
        self.assertIn('else if (chequeSourceFilter == "invoice")', page)
        self.assertIn("چک‌های اول دوره", page)
        # the action cell guards opening cheques before offering any invoice-cheque operation
        guard = page.index('href="/trs/cheques"')
        guard = page.rindex("if (c.IsOpening)", 0, guard)
        self.assertIn("else", page[guard:guard + 1200])
        self.assertLess(guard, page.index("ConfirmClearCheque(c)"))


class MergeMathTests(unittest.TestCase):
    """The merge rule itself: totals and paging across two independent sources."""

    @staticmethod
    def page(treasury, invoice, page_index, page_size):
        limit = page_index * page_size
        merged = sorted(treasury[:limit] + invoice[:limit], key=lambda row: (0 if row["open"] else 1, row["due"]))
        skip = (page_index - 1) * page_size
        return merged[skip:skip + page_size], len(treasury) + len(invoice)

    def test_total_covers_both_sources(self):
        treasury = [{"open": True, "due": 1}, {"open": True, "due": 3}]
        invoice = [{"open": False, "due": 2}]
        rows, total = self.page(treasury, invoice, 1, 2)
        self.assertEqual(total, 3)
        self.assertEqual([r["due"] for r in rows], [1, 3])

    def test_second_page_needs_only_the_requested_prefix(self):
        treasury = [{"open": True, "due": i} for i in range(1, 11)]
        invoice = [{"open": True, "due": i + 0.5} for i in range(1, 11)]
        rows, total = self.page(treasury, invoice, 2, 5)
        self.assertEqual(total, 20)
        self.assertEqual(len(rows), 5)
        self.assertEqual([r["due"] for r in rows], [3.5, 4, 4.5, 5, 5.5])


if __name__ == "__main__":
    unittest.main()
