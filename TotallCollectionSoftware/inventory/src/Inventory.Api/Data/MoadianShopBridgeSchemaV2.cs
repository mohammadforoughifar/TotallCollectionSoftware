using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// خودتعمیرِ اسکیمای فاز ۲ «پل فروشگاهی ← مؤدیان»: دو جدول نگاشت + ستون‌های
/// پیش‌نمایش/اعتبارسنجی روی صف. idempotent — روی دیتابیس موجود فقط نبوده‌ها را اضافه می‌کند.
/// </summary>
public static class MoadianShopBridgeSchemaV2
{
    public static Task EnsureAsync(AppDbContext db) =>
        db.Database.IsSqlite() ? EnsureSqliteAsync(db) : EnsureSqlServerAsync(db);

    // ==================== SQL Server ====================
    private static async Task EnsureSqlServerAsync(AppDbContext db)
    {
        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.MoadianGoodsMaps', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MoadianGoodsMaps](
        [Id] int NOT NULL IDENTITY(1,1) CONSTRAINT PK_MoadianGoodsMaps PRIMARY KEY,
        [CompanyId] int NULL,
        [ProductId] int NOT NULL,
        [GoodsOrServiceId] int NULL,
        [IrcCode] nvarchar(20) NULL,
        [UnitCode] nvarchar(20) NULL,
        [TaxName] nvarchar(200) NULL,
        [UpdatedAt] datetime2 NOT NULL CONSTRAINT DF_MoadianGoodsMaps_Updated DEFAULT(GETDATE())
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.MoadianGoodsMaps') AND [name]=N'UX_MoadianGoodsMaps_Company_Product')
    EXEC(N'CREATE UNIQUE INDEX [UX_MoadianGoodsMaps_Company_Product] ON [dbo].[MoadianGoodsMaps]([CompanyId],[ProductId]);');
");

        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.MoadianPartyMaps', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MoadianPartyMaps](
        [Id] int NOT NULL IDENTITY(1,1) CONSTRAINT PK_MoadianPartyMaps PRIMARY KEY,
        [CompanyId] int NULL,
        [PartyId] int NOT NULL,
        [CustomerId] int NULL,
        [EconomicCode] nvarchar(20) NULL,
        [NationalId] nvarchar(20) NULL,
        [PersonType] nvarchar(30) NULL,
        [PostalCode] nvarchar(20) NULL,
        [TaxAddress] nvarchar(250) NULL,
        [UpdatedAt] datetime2 NOT NULL CONSTRAINT DF_MoadianPartyMaps_Updated DEFAULT(GETDATE())
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.MoadianPartyMaps') AND [name]=N'UX_MoadianPartyMaps_Company_Party')
    EXEC(N'CREATE UNIQUE INDEX [UX_MoadianPartyMaps_Company_Party] ON [dbo].[MoadianPartyMaps]([CompanyId],[PartyId]);');
");

        // ستون‌های پیش‌نمایش/اعتبارسنجی روی صف
        await AddColumnIfMissingAsync(db, "MoadianOutbox", "IssueCount", "int NOT NULL CONSTRAINT DF_MoadianOutbox_IssueCount DEFAULT(0)");
        await AddColumnIfMissingAsync(db, "MoadianOutbox", "InvoiceAmount", "decimal(18,0) NULL");
        await AddColumnIfMissingAsync(db, "MoadianOutbox", "BuyerName", "nvarchar(200) NULL");
        await AddColumnIfMissingAsync(db, "MoadianOutbox", "PayloadJson", "nvarchar(max) NULL");
        await AddColumnIfMissingAsync(db, "MoadianOutbox", "RefreshedAt", "datetime2 NULL");
    }

    private static async Task AddColumnIfMissingAsync(AppDbContext db, string table, string column, string sqlType)
        => await SafeAsync(db, $@"
IF OBJECT_ID(N'dbo.{table}', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.{table}', N'{column}') IS NULL
    ALTER TABLE dbo.{table} ADD [{column}] {sqlType};");

    // ==================== SQLite ====================
    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        await SafeAsync(db, @"
CREATE TABLE IF NOT EXISTS MoadianGoodsMaps (
    Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
    CompanyId INTEGER NULL,
    ProductId INTEGER NOT NULL,
    GoodsOrServiceId INTEGER NULL,
    IrcCode TEXT NULL,
    UnitCode TEXT NULL,
    TaxName TEXT NULL,
    UpdatedAt TEXT NOT NULL DEFAULT (datetime('now'))
);");
        await SafeAsync(db, "CREATE UNIQUE INDEX IF NOT EXISTS UX_MoadianGoodsMaps_Company_Product ON MoadianGoodsMaps (CompanyId, ProductId);");

        await SafeAsync(db, @"
CREATE TABLE IF NOT EXISTS MoadianPartyMaps (
    Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
    CompanyId INTEGER NULL,
    PartyId INTEGER NOT NULL,
    CustomerId INTEGER NULL,
    EconomicCode TEXT NULL,
    NationalId TEXT NULL,
    PersonType TEXT NULL,
    PostalCode TEXT NULL,
    TaxAddress TEXT NULL,
    UpdatedAt TEXT NOT NULL DEFAULT (datetime('now'))
);");
        await SafeAsync(db, "CREATE UNIQUE INDEX IF NOT EXISTS UX_MoadianPartyMaps_Company_Party ON MoadianPartyMaps (CompanyId, PartyId);");

        var columns = new (string Name, string Type)[]
        {
            ("IssueCount", "INTEGER NOT NULL DEFAULT(0)"),
            ("InvoiceAmount", "TEXT NULL"),
            ("BuyerName", "TEXT NULL"),
            ("PayloadJson", "TEXT NULL"),
            ("RefreshedAt", "TEXT NULL")
        };
        foreach (var (name, type) in columns)
            if (!await ColumnExistsAsync(db, "MoadianOutbox", name))
                await SafeAsync(db, $"ALTER TABLE MoadianOutbox ADD COLUMN {name} {type};");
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
                Console.WriteLine($"[DB] MoadianShopBridgeSchemaV2: {m}");
        }
    }
}
