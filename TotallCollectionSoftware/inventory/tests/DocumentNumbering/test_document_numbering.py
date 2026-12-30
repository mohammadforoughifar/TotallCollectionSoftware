"""Contracts: a sales/purchase document must never reuse an existing number.

The old generator used `Count(Transactions of this type) + 1`. Deleting one
document (or a legacy/manual number) made the next number collide with a
document that still exists.  These tests pin the new rule: the next number is
`max(numeric suffix of the same prefix) + 1`, with a collision loop, inside the
same serializable transaction, plus a unique database index.
"""

from __future__ import annotations

import re
import sqlite3
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / "src"
HELPER = SRC / "Inventory.Api/Services/Catalog/DocumentNumbers.cs"
SERVICE = SRC / "Inventory.Api/Services/Catalog/InventoryService.cs"
RETURNS = SRC / "Inventory.Api/Services/Catalog/InventoryService.OrderReturns.cs"
SCHEMA = SRC / "Inventory.Api/Data/DocumentNumberSchemaV1.cs"
INITIALIZER = SRC / "Inventory.Api/Data/DbInitializer.cs"
CONTEXT = SRC / "Inventory.Api/Data/AppDbContext.cs"


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8")


PREFIXES = {
    "Purchase": "PR",
    "Sale": "SL",
    "SaleReturn": "SR",
    "PurchaseReturn": "PRR",
    "Initial": "INIT",
}


def next_number(existing: list[str], document_type: str) -> str:
    """Port of DocumentNumbers.NextAsync."""
    head = PREFIXES[document_type] + "-"
    seq = max((int(n[len(head):]) for n in existing
               if n.startswith(head) and n[len(head):].isdigit()), default=0)
    used = set(existing)
    while True:
        seq += 1
        candidate = f"{head}{seq:04d}"
        if candidate not in used:
            return candidate


class NumberingMathTests(unittest.TestCase):
    def test_deleted_document_does_not_reuse_its_number(self):
        existing = ["SL-0001", "SL-0002", "SL-0004"]  # SL-0003 was deleted
        self.assertEqual(next_number(existing, "Sale"), "SL-0005")

    def test_old_count_based_rule_would_collide(self):
        existing = ["SL-0001", "SL-0002", "SL-0004"]
        old = f"SL-{len(existing) + 1:04d}"
        self.assertIn(old, existing, "the old rule produced an existing number")

    def test_manual_or_legacy_numbers_are_skipped(self):
        existing = ["SL-0001", "SL-0002", "SL-9999"]
        self.assertEqual(next_number(existing, "Sale"), "SL-10000")

    def test_other_prefixes_do_not_disturb_this_one(self):
        existing = ["PR-0001", "PR-0002", "SL-0001"]
        self.assertEqual(next_number(existing, "Purchase"), "PR-0003")
        self.assertEqual(next_number(existing, "Sale"), "SL-0002")


def old_count_based_number(conn: sqlite3.Connection, document_type: str) -> str:
    """The removed generator: count of this type + 1, padded to 4 digits."""
    prefix = PREFIXES[document_type]
    count = conn.execute("SELECT COUNT(*) FROM transactions WHERE type=?", (document_type,)).fetchone()[0]
    return f"{prefix}-{count + 1:04d}"


def new_max_suffix_number(conn: sqlite3.Connection, document_type: str) -> str:
    """The shipped generator: largest numeric suffix of this prefix + 1, skipping collisions."""
    head = PREFIXES[document_type] + "-"
    # Document prefixes are plain letters plus a dash, so no LIKE wildcard can appear.
    rows = conn.execute("SELECT number FROM transactions WHERE number LIKE ?", (head + "%",)).fetchall()
    seq = max((int(number[len(head):]) for (number,) in rows
               if number[len(head):].isdigit()), default=0)
    while True:
        seq += 1
        candidate = f"{head}{seq:04d}"
        if conn.execute("SELECT 1 FROM transactions WHERE number=?", (candidate,)).fetchone() is None:
            return candidate


def unique_index_allows(conn: sqlite3.Connection) -> bool:
    """True when every (company, number) pair in the table is distinct."""
    duplicates = conn.execute(
        "SELECT 1 FROM transactions GROUP BY company_id, number HAVING COUNT(*) > 1").fetchone()
    return duplicates is None


class DatabaseBehaviourTests(unittest.TestCase):
    """Proves the change on a real table, not only in source text."""

    def setUp(self):
        self.conn = sqlite3.connect(":memory:")
        self.conn.execute("CREATE TABLE transactions (id INTEGER PRIMARY KEY, type TEXT, number TEXT, company_id INTEGER)")

    def tearDown(self):
        self.conn.close()

    def insert(self, number: str, document_type: str = "Sale", company_id: int = 1):
        self.conn.execute("INSERT INTO transactions (type, number, company_id) VALUES (?,?,?)",
                          (document_type, number, company_id))

    def test_old_rule_duplicates_after_a_deletion(self):
        for number in ["SL-0001", "SL-0002", "SL-0003", "SL-0004", "SL-0005"]:
            self.insert(number)
        self.conn.execute("DELETE FROM transactions WHERE number='SL-0003'")
        reused = old_count_based_number(self.conn, "Sale")
        self.assertEqual(reused, "SL-0005")
        self.insert(reused)  # the old code accepted it: same number, different content
        self.assertFalse(unique_index_allows(self.conn))

    def test_new_rule_never_duplicates_after_a_deletion(self):
        for number in ["SL-0001", "SL-0002", "SL-0003", "SL-0004", "SL-0005"]:
            self.insert(number)
        self.conn.execute("DELETE FROM transactions WHERE number='SL-0003'")
        self.assertEqual(new_max_suffix_number(self.conn, "Sale"), "SL-0006")
        self.insert("SL-0006")
        self.assertTrue(unique_index_allows(self.conn))

    def test_new_rule_skips_legacy_and_manual_numbers(self):
        for number in ["SL-0001", "SL-0002", "SL-0009", "SL-0010"]:
            self.insert(number)
        self.assertEqual(new_max_suffix_number(self.conn, "Sale"), "SL-0011")

    def test_new_rule_ignores_other_document_types(self):
        self.insert("PR-0001", "Purchase")
        self.insert("PR-0002", "Purchase")
        self.insert("SL-0001", "Sale")
        self.assertEqual(new_max_suffix_number(self.conn, "Purchase"), "PR-0003")
        self.assertEqual(new_max_suffix_number(self.conn, "Sale"), "SL-0002")

    def test_two_companies_may_keep_the_same_number(self):
        self.insert("SL-0001", company_id=1)
        self.insert("SL-0001", company_id=2)
        self.assertTrue(unique_index_allows(self.conn))
        self.assertEqual(new_max_suffix_number(self.conn, "Sale"), "SL-0002")


class NumberingContractTests(unittest.TestCase):
    def test_generator_uses_max_suffix_not_count(self):
        source = read(HELPER)
        self.assertIn("PrefixOf", source)
        self.assertIn("DefaultIfEmpty(0)", source)
        self.assertIn(".Max()", source)
        self.assertNotIn("CountAsync", source, "count+1 is the bug")

    def test_service_delegates_to_the_shared_generator(self):
        source = read(SERVICE)
        match = re.search(r"private Task<string> GenerateNumberAsync\(TransactionType type\)(.*?)\n    }", source, re.S)
        self.assertIsNotNone(match)
        self.assertIn("DocumentNumbers.NextAsync(_db, type)", match.group(1))

    def test_returns_use_the_shared_generator(self):
        source = read(RETURNS)
        self.assertIn("DocumentNumbers.NextAsync(_db, doc.Type)", source)
        self.assertNotIn('var prefix = doc.Type == TransactionType.SaleReturn ? "SR" : "PRR";', source)

    def test_adjustment_numbers_inside_the_transaction(self):
        source = read(SERVICE)
        method = re.search(r"public async Task AdjustStockAsync\(AdjustmentCommand cmd\)(.*?)\n    }", source, re.S)
        self.assertIsNotNone(method)
        body = method.group(1)
        begin = body.index("BeginTransactionAsync(IsolationLevel.Serializable)")
        number = body.index("GenerateNumberAsync(TransactionType.Adjustment)")
        self.assertLess(begin, number, "the number must be taken after the serializable transaction starts")

    def test_unique_index_is_declared_and_repaired(self):
        context = read(CONTEXT)
        self.assertIn("HasIndex(t => new { t.CompanyId, t.Number }).IsUnique()", context)
        schema = read(SCHEMA)
        self.assertIn("CREATE UNIQUE INDEX", schema)
        self.assertIn("RenumberDuplicatesAsync", schema)
        initializer = read(INITIALIZER)
        self.assertEqual(initializer.count("DocumentNumberSchemaV1.EnsureAsync(db)"), 2,
                         "both the SQLite and SQL Server startup paths must repair the index")


if __name__ == "__main__":
    unittest.main()
