"""Execute the upgrade SQL, not an alternative implementation of return posting."""
import re
import sqlite3
import unittest
from pathlib import Path

API = Path(__file__).resolve().parents[2] / 'src/Inventory.Api'
SCHEMA = (API / 'Data/ShopOrderReturnSchemaV1.cs').read_text()
COLUMNS = re.findall(r'\("(Transactions|TransactionLines)", "(\w+)", "([^"]+)"\)', SCHEMA)
INDEXES = SCHEMA.split('public const string SqliteIndexes = @"', 1)[1].split('";', 1)[0]
MIGRATION = (API / 'Migrations/20261207000000_AddShopOrderReturns.cs').read_text()

class ReturnSchema(unittest.TestCase):
    def database(self):
        con = sqlite3.connect(':memory:')
        self.addCleanup(con.close)
        con.executescript('PRAGMA foreign_keys=on; CREATE TABLE Transactions (Id INTEGER PRIMARY KEY); '
                          'CREATE TABLE TransactionLines (Id INTEGER PRIMARY KEY, TransactionId INTEGER REFERENCES Transactions(Id)); '
                          'INSERT INTO Transactions VALUES(1); INSERT INTO TransactionLines VALUES(1,1)')
        return con

    @staticmethod
    def repair(con):
        for table, name, definition in COLUMNS:
            if not con.execute(f"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name=?", (name,)).fetchone()[0]:
                con.execute(f'ALTER TABLE {table} ADD COLUMN {name} {definition}')
        con.executescript(INDEXES)

    def test_legacy_upgrade_repeated_and_replay_index(self):
        con = self.database()
        self.repair(con); self.repair(con)
        self.assertEqual(con.execute('SELECT ReturnOfOrderId, ReturnOperationId, ReturnedBy FROM Transactions').fetchone(), (None, None, None))
        self.assertEqual(con.execute('SELECT ReturnOfLineId, StockBeforeReturn, NonStockReturn FROM TransactionLines').fetchone(), (None, None, 0))
        con.execute("INSERT INTO Transactions(Id,ReturnOfOrderId,ReturnOperationId) VALUES(2,1,'one')")
        with self.assertRaises(sqlite3.IntegrityError):
            con.execute("INSERT INTO Transactions(Id,ReturnOfOrderId,ReturnOperationId) VALUES(3,1,'one')")
        con.execute("INSERT INTO TransactionLines(Id,TransactionId,ReturnOfLineId,StockBeforeReturn) VALUES(2,2,1,'7.125')")
        with self.assertRaises(sqlite3.IntegrityError):
            con.execute('DELETE FROM TransactionLines WHERE Id=1')
        with self.assertRaises(sqlite3.IntegrityError):
            con.execute('INSERT INTO Transactions(Id,ReturnOfOrderId) VALUES(3,99)')

    def test_migration_matches_startup_repair(self):
        con, migrated = self.database(), self.database()
        self.repair(con)
        migrated.executescript(MIGRATION.split('migrationBuilder.Sql(@"', 1)[1].split('");', 1)[0] + INDEXES)
        self.repair(migrated)
        for table in ('Transactions', 'TransactionLines'):
            for pragma in ('table_info', 'index_list', 'foreign_key_list'):
                self.assertEqual(sorted(tuple(row[1:]) for row in con.execute(f'PRAGMA {pragma}({table})')),
                                 sorted(tuple(row[1:]) for row in migrated.execute(f'PRAGMA {pragma}({table})')))
        snapshot = (API / 'Migrations/AppDbContextModelSnapshot.cs').read_text()
        for _, name, _ in COLUMNS:
            self.assertIn(name, snapshot)
        self.assertIn('ALTER COLUMN Quantity decimal(19,3)', SCHEMA)

if __name__ == '__main__': unittest.main()
