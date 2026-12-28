using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// خودتعمیرِ اسکیمای «نرخ دلار» — idempotent برای SQL Server و SQLite (بدون migration).
/// جدول تاریخچهٔ نرخ‌ها را می‌سازد تا دیتابیس‌های موجود هم بدون کار دستی آن را بگیرند.
/// </summary>
public static class DollarRateSchemaV1
{
    public static async Task EnsureAsync(AppDbContext db)
    {
        if (db.Database.IsSqlite()) await EnsureSqliteAsync(db);
        else await EnsureSqlServerAsync(db);
        // قیمت دلاری کالا (مبنای تبدیل در فاکتور)
        await EnsureProductPriceUsdAsync(db);
        await EnsureSalePriceDollarRateAsync(db);
    }

    private static async Task EnsureSqlServerAsync(AppDbContext db)
    {
        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.DollarRates', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DollarRates(
        Id int NOT NULL IDENTITY(1,1) CONSTRAINT PK_DollarRates PRIMARY KEY,
        Rate decimal(18,4) NOT NULL CONSTRAINT DF_DollarRates_Rate DEFAULT(0),
        Source nvarchar(20) NOT NULL CONSTRAINT DF_DollarRates_Source DEFAULT('auto'),
        SourceDetail nvarchar(300) NULL,
        CreatedAt datetime2 NOT NULL CONSTRAINT DF_DollarRates_Created DEFAULT(GETDATE()),
        CreatedByUserId int NULL,
        CreatedByName nvarchar(150) NULL
    );
    CREATE INDEX IX_DollarRates_CreatedAt ON dbo.DollarRates (CreatedAt DESC);
END");
    }

    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        await SafeAsync(db, @"
CREATE TABLE IF NOT EXISTS DollarRates(
    Id INTEGER NOT NULL CONSTRAINT PK_DollarRates PRIMARY KEY AUTOINCREMENT,
    Rate TEXT NOT NULL DEFAULT '0',
    Source TEXT NOT NULL DEFAULT 'auto',
    SourceDetail TEXT NULL,
    CreatedAt TEXT NOT NULL DEFAULT (datetime('now')),
    CreatedByUserId INTEGER NULL,
    CreatedByName TEXT NULL
);");
        await SafeAsync(db, "CREATE INDEX IF NOT EXISTS IX_DollarRates_CreatedAt ON DollarRates (CreatedAt DESC);");
    }

    private static async Task SafeAsync(AppDbContext db, string sql)
    {
        try { await db.Database.ExecuteSqlRawAsync(sql); }
        catch (Exception ex)
        {
            var m = ex.Message ?? "";
            if (!m.Contains("already exists", StringComparison.OrdinalIgnoreCase))
                Console.WriteLine($"[DB] DollarRateSchemaV1: {m}");
        }
    }

    /// <summary>ستون «قیمت دلاری» کالا — دیتابیس‌های موجود هم خودکار آن را می‌گیرند.</summary>
    private static async Task EnsureProductPriceUsdAsync(AppDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            if (!await ColumnExistsAsync(db, "Products", "PriceUsd"))
                await SafeAsync(db, "ALTER TABLE Products ADD COLUMN PriceUsd TEXT NULL;");
            if (!await ColumnExistsAsync(db, "ShopPrintSettings", "DollarEnabled"))
                await SafeAsync(db, "ALTER TABLE ShopPrintSettings ADD COLUMN DollarEnabled INTEGER NOT NULL DEFAULT 0;");
            return;
        }

        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.Products', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.Products', N'PriceUsd') IS NULL
    ALTER TABLE dbo.Products ADD PriceUsd decimal(18,4) NULL;");

        // سوئیچ «دلار» به‌تفکیک شرکت در تنظیمات فروشگاهی
        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.ShopPrintSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.ShopPrintSettings', N'DollarEnabled') IS NULL
    ALTER TABLE dbo.ShopPrintSettings ADD DollarEnabled bit NOT NULL DEFAULT(0);");
    }

    /// <summary>
    /// نرخ دلارِ روزِ ثبت هر قیمت فروش (روی ShopSalePrices) — مبنای محاسبهٔ مابه‌التفاوت
    /// نوسان ارز در فاکتور فروش. دیتابیس‌های موجود هم خودکار ستون را می‌گیرند.
    /// </summary>
    private static async Task EnsureSalePriceDollarRateAsync(AppDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            if (!await ColumnExistsAsync(db, "ShopSalePrices", "DollarRate"))
                await SafeAsync(db, "ALTER TABLE ShopSalePrices ADD COLUMN DollarRate TEXT NULL;");
            return;
        }
        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.ShopSalePrices', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.ShopSalePrices', N'DollarRate') IS NULL
    ALTER TABLE dbo.ShopSalePrices ADD DollarRate decimal(18,4) NULL;");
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
}
