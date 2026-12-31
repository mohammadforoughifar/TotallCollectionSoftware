"""Contracts: self-healing SQL Server migrations must not reference a column they add
in the same batch.

SQL Server compiles a whole batch before executing it, so a column created by an
``ALTER TABLE ... ADD [Col]`` statement is still unknown while the rest of that same
batch is being compiled.  Referencing it there raises
``Invalid column name 'Col'`` at startup.

This is not a cosmetic issue: most self-healing helpers catch their own exceptions and
only log them, so the failed batch leaves the column missing and the *next* query that
EF builds for that table crashes the application with the same error.  That is exactly
what happened with ``TrsCheques.IsOpening``: the backfill ``UPDATE`` lived in the same
batch as the ``ALTER``, the batch failed silently, and the app then died inside
``TreasuryCompanyScopeSchemaV1`` with ``Invalid column name 'IsOpening'``.

The fix (and the rule pinned here): the follow-up statement must be wrapped in
``EXEC(N'...')`` — which compiles lazily — or sent as a separate batch.
"""

from __future__ import annotations

import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DATA = ROOT / "src" / "Inventory.Api" / "Data"
TRS_CHEQUE = DATA / "TrsChequeOpeningSchemaV1.cs"

# `ALTER TABLE [dbo].[Table] ADD [Column]` (schema part optional).
ALTER_ADD = re.compile(r"ALTER TABLE (?:\[dbo\][.])?\[(\w+)\] ADD \[(\w+)\]")
# A reference to a bracketed column that is *written* (SET) or used as a key.
DANGEROUS = re.compile(r"(SET|WHERE|ON|PRIMARY KEY|CREATE INDEX|FOREIGN KEY)")


def batches(source: str):
    """Every verbatim/plain string literal that is executed as one SQL batch."""
    for match in re.finditer(r'=\s*@"(.*?)"\s*;', source, re.S):
        yield match.group(1)
    for match in re.finditer(r'=\s*"((?:[^"\\]|\\.)*)"\s*;', source):
        yield match.group(1)


def regions(source: str, opener: str, closer: str):
    out = []
    for match in re.finditer(re.escape(opener), source):
        end = source.find(closer, match.end())
        if end == -1:
            end = len(source)
        out.append((match.start(), end))
    return out


def unsafe_references(batch: str):
    """Yield (table, column, line) for a column referenced in the batch that adds it."""
    deferred = regions(batch, "EXEC(N'", "');")
    created = regions(batch, "CREATE TABLE", ");")
    for alter in ALTER_ADD.finditer(batch):
        table, column = alter.group(1), alter.group(2)
        for reference in re.finditer(r"\[" + re.escape(column) + r"\]", batch):
            if any(start <= reference.start() <= end for start, end in deferred):
                continue  # lazy compilation: safe
            if any(start <= reference.start() <= end for start, end in created):
                continue  # column list of a table created in this same batch: safe
            line_start = batch.rfind("\n", 0, reference.start()) + 1
            line_end = batch.find("\n", reference.start())
            line = batch[line_start:line_end if line_end != -1 else len(batch)]
            if "ADD [" + column + "]" in line:
                continue
            if "COL_LENGTH" in line or "OBJECT_ID" in line:
                continue  # metadata checks, not column references
            if table not in line:
                continue  # a same-named column of another table
            if DANGEROUS.search(line):
                yield table, column, line.strip()


class BatchCompilationTests(unittest.TestCase):
    def test_every_migration_batch_is_compile_safe(self):
        offenders = []
        for path in sorted(DATA.glob("*.cs")):
            source = path.read_text(encoding="utf-8")
            for batch in batches(source):
                for table, column, line in unsafe_references(batch):
                    offenders.append(f"{path.name}: {table}.{column} -> {line}")
        self.assertEqual(
            offenders, [],
            "a migration batch references a column it adds in the same batch; wrap the "
            "statement in EXEC(N'...') so SQL Server compiles it after the ALTER:\n"
            + "\n".join(offenders),
        )

    def test_opening_cheque_backfill_is_deferred(self):
        source = TRS_CHEQUE.read_text(encoding="utf-8")
        self.assertIn("EXEC(N'UPDATE [dbo].[TrsCheques] SET [IsOpening] = 1", source,
                      "the backfill must be deferred, otherwise the column is never created")
        # the Persian literals inside the EXEC string need doubled quotes
        self.assertIn("N''%اول دوره%''", source)


if __name__ == "__main__":
    unittest.main()
