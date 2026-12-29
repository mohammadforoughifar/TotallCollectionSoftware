using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// خودتعمیرِ اسکیمای فاز ۴: جدول بستهٔ تجمیعی + پیوند صف به بسته و شناسهٔ مالیاتی مرجع
/// (برای صورتحساب برگشت از فروش/اصلاحی).
/// </summary>
public static class MoadianShopBridgeSchemaV4
{
    public static Task EnsureAsync(AppDbContext db) =>
        db.Database.IsSqlite() ? EnsureSqliteAsync(db) : EnsureSqlServerAsync(db);

    private static async Task EnsureSqlServerAsync(AppDbContext db)
    {
        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.MoadianAggregateBatches', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MoadianAggregateBatches](
        [Id] int NOT NULL IDENTITY(1,1) CONSTRAINT PK_MoadianAggregateBatches PRIMARY KEY,
        [CompanyId] int NULL,
        [CpInfoId] int NULL,
        [BatchDate] datetime2 NOT NULL,
        [PatternCode] int NULL,
        [Status] nvarchar(16) NOT NULL CONSTRAINT DF_MoadianBatch_Status DEFAULT('Open'),
        [RowCount] int NOT NULL CONSTRAINT DF_MoadianBatch_RowCount DEFAULT(0),
        [LineCount] int NOT NULL CONSTRAINT DF_MoadianBatch_LineCount DEFAULT(0),
        [TotalAmount] decimal(18,0) NOT NULL CONSTRAINT DF_MoadianBatch_Total DEFAULT(0),
        [LinesJson] nvarchar(max) NULL,
        [MoadianInvoiceId] int NULL,
        [TaxId] nvarchar(32) NULL,
        [ReferenceId] nvarchar(64) NULL,
        [Attempts] int NOT NULL CONSTRAINT DF_MoadianBatch_Attempts DEFAULT(0),
        [LastError] nvarchar(1000) NULL,
        [CreatedAt] datetime2 NOT NULL CONSTRAINT DF_MoadianBatch_Created DEFAULT(GETDATE()),
        [ClosedAt] datetime2 NULL,
        [SentAt] datetime2 NULL
    );
END;
-- فیلترِ چندمقداری در ایندکس فیلترشدهٔ SQL Server مجاز نیست؛ یکتایی «بستهٔ باز»
-- را کد (MoadianAggregateService) تضمین می‌کند و این‌جا فقط ایندکس جست‌وجو می‌گذاریم.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.MoadianAggregateBatches') AND [name]=N'IX_MoadianBatch_Key')
    EXEC(N'CREATE INDEX [IX_MoadianBatch_Key] ON [dbo].[MoadianAggregateBatches]([CompanyId],[CpInfoId],[BatchDate],[Status]);');
");

        await AddColumnAsync(db, "MoadianOutbox", "AggregateBatchId", "int NULL");
        await AddColumnAsync(db, "MoadianOutbox", "ReferenceTaxId", "nvarchar(32) NULL");
    }

    private static async Task AddColumnAsync(AppDbContext db, string table, string column, string sqlType)
        => await SafeAsync(db, $@"
IF OBJECT_ID(N'dbo.{table}', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.{table}', N'{column}') IS NULL
    ALTER TABLE dbo.{table} ADD [{column}] {sqlType};");

    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        await SafeAsync(db, @"
CREATE TABLE IF NOT EXISTS MoadianAggregateBatches (
    Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
    CompanyId INTEGER NULL,
    CpInfoId INTEGER NULL,
    BatchDate TEXT NOT NULL,
    PatternCode INTEGER NULL,
    Status TEXT NOT NULL DEFAULT('Open'),
    RowCount INTEGER NOT NULL DEFAULT(0),
    LineCount INTEGER NOT NULL DEFAULT(0),
    TotalAmount TEXT NOT NULL DEFAULT(0),
    LinesJson TEXT NULL,
    MoadianInvoiceId INTEGER NULL,
    TaxId TEXT NULL,
    ReferenceId TEXT NULL,
    Attempts INTEGER NOT NULL DEFAULT(0),
    LastError TEXT NULL,
    CreatedAt TEXT NOT NULL DEFAULT (datetime('now')),
    ClosedAt TEXT NULL,
    SentAt TEXT NULL
);");
        await SafeAsync(db, "CREATE INDEX IF NOT EXISTS IX_MoadianBatch_Key ON MoadianAggregateBatches (CompanyId, CpInfoId, BatchDate, Status);");
        await SafeAsync(db, "CREATE INDEX IF NOT EXISTS IX_MoadianBatch_Status ON MoadianAggregateBatches (Status, BatchDate);");

        if (!await ColumnExistsAsync(db, "MoadianOutbox", "AggregateBatchId"))
            await SafeAsync(db, "ALTER TABLE MoadianOutbox ADD COLUMN AggregateBatchId INTEGER NULL;");
        if (!await ColumnExistsAsync(db, "MoadianOutbox", "ReferenceTaxId"))
            await SafeAsync(db, "ALTER TABLE MoadianOutbox ADD COLUMN ReferenceTaxId TEXT NULL;");
    }

    private static async Task<bool> ColumnExistsAsync(AppDbContext db, string table, string column)
    {
        try
        {
            var conn = db.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name='{column}'";
            return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
        }
        catch { return false; }
    }

    private static async Task SafeAsync(AppDbContext db, string sql)
    {
        try { await db.Database.ExecuteSqlRawAsync(sql); }
        catch (Exception ex)
        {
            var m = ex.Message ?? "";
            if (!m.Contains("already exists", StringComparison.OrdinalIgnoreCase) &&
                !m.Contains("duplicate", StringComparison.OrdinalIgnoreCase))
                Console.WriteLine($"[DB] MoadianShopBridgeSchemaV4: {m}");
        }
    }
}
