using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>Additive only. Historical cheque returns keep their existing, authoritative links.</summary>
public static class ShopOrderReturnSchemaV1
{
    public const string SqlServer = @"
IF COL_LENGTH('dbo.Transactions','ReturnOfOrderId') IS NULL
    ALTER TABLE dbo.Transactions ADD ReturnOfOrderId int NULL REFERENCES dbo.Transactions(Id);
IF COL_LENGTH('dbo.Transactions','ReturnOperationId') IS NULL
    ALTER TABLE dbo.Transactions ADD ReturnOperationId uniqueidentifier NULL;
IF COL_LENGTH('dbo.Transactions','ReturnBalanceAfter') IS NULL
    ALTER TABLE dbo.Transactions ADD ReturnBalanceAfter decimal(19,2) NULL;
IF COL_LENGTH('dbo.Transactions','ReturnedBy') IS NULL
    ALTER TABLE dbo.Transactions ADD ReturnedBy nvarchar(120) NULL;
IF COL_LENGTH('dbo.TransactionLines','ReturnOfLineId') IS NULL
    ALTER TABLE dbo.TransactionLines ADD ReturnOfLineId int NULL REFERENCES dbo.TransactionLines(Id);
IF COL_LENGTH('dbo.TransactionLines','NonStockReturn') IS NULL
    ALTER TABLE dbo.TransactionLines ADD NonStockReturn bit NOT NULL DEFAULT (0);
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID('dbo.SaleChequeReturnLines') AND name='Quantity' AND scale=2 AND precision=18)
    ALTER TABLE dbo.SaleChequeReturnLines ALTER COLUMN Quantity decimal(19,3) NOT NULL;
IF COL_LENGTH('dbo.TransactionLines','StockBeforeReturn') IS NULL
    ALTER TABLE dbo.TransactionLines ADD StockBeforeReturn decimal(18,3) NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.Transactions') AND name='IX_Transactions_ReturnOperationId')
    EXEC('CREATE UNIQUE INDEX IX_Transactions_ReturnOperationId ON dbo.Transactions(ReturnOperationId) WHERE ReturnOperationId IS NOT NULL');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.Transactions') AND name='IX_Transactions_ReturnOfOrderId')
    EXEC('CREATE INDEX IX_Transactions_ReturnOfOrderId ON dbo.Transactions(ReturnOfOrderId)');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.TransactionLines') AND name='IX_TransactionLines_ReturnOfLineId')
    EXEC('CREATE INDEX IX_TransactionLines_ReturnOfLineId ON dbo.TransactionLines(ReturnOfLineId)');";

    public const string SqliteIndexes = @"
CREATE UNIQUE INDEX IF NOT EXISTS IX_Transactions_ReturnOperationId ON Transactions(ReturnOperationId) WHERE ReturnOperationId IS NOT NULL;
CREATE INDEX IF NOT EXISTS IX_Transactions_ReturnOfOrderId ON Transactions(ReturnOfOrderId);
CREATE INDEX IF NOT EXISTS IX_TransactionLines_ReturnOfLineId ON TransactionLines(ReturnOfLineId);";

    public static async Task EnsureAsync(AppDbContext db)
    {
        if (!db.Database.IsSqlite()) { await db.Database.ExecuteSqlRawAsync(SqlServer); return; }
        var conn = db.Database.GetDbConnection();
        var wasClosed = conn.State == ConnectionState.Closed;
        if (wasClosed) await conn.OpenAsync();
        try
        {
            foreach (var (table, column, definition) in new[] {
                ("Transactions", "ReturnOfOrderId", "INTEGER REFERENCES Transactions(Id)"),
                ("Transactions", "ReturnOperationId", "TEXT"), ("Transactions", "ReturnBalanceAfter", "TEXT"),
                ("Transactions", "ReturnedBy", "TEXT"),
                ("TransactionLines", "ReturnOfLineId", "INTEGER REFERENCES TransactionLines(Id)"),
                ("TransactionLines", "NonStockReturn", "INTEGER NOT NULL DEFAULT 0"),
                ("TransactionLines", "StockBeforeReturn", "TEXT") })
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name='{column}'";
                if (Convert.ToInt32(await cmd.ExecuteScalarAsync()) != 0) continue;
                cmd.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition}";
                await cmd.ExecuteNonQueryAsync();
            }
            await db.Database.ExecuteSqlRawAsync(SqliteIndexes);
        }
        finally { if (wasClosed) await conn.CloseAsync(); }
    }
}
