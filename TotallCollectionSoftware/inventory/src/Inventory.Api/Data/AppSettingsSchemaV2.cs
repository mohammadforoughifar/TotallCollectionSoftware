using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

// ============================================================
//  خودتعمیرِ اسکیمای تنظیمات برنامه — نسخه ۲
//  • تنظیمات ماژول پورسانت (Shop + SalesVisit): اختیاری/قابل خاموش کردن.
//  • پیش‌فرض روشن برای سازگاری با رفتار فعلی؛ کسب‌وکارهای بدون پورسانت می‌توانند خاموش کنند.
// ============================================================
public static class AppSettingsSchemaV2
{
    public static Task EnsureAsync(AppDbContext db) =>
        db.Database.IsSqlite() ? EnsureSqliteAsync(db) : EnsureSqlServerAsync(db);

    private static async Task EnsureSqlServerAsync(AppDbContext db)
    {
        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AppSettings', N'CommissionModuleEnabled') IS NULL
    ALTER TABLE dbo.AppSettings ADD CommissionModuleEnabled bit NOT NULL DEFAULT(1);");

        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AppSettings', N'CommissionShopEnabled') IS NULL
    ALTER TABLE dbo.AppSettings ADD CommissionShopEnabled bit NOT NULL DEFAULT(1);");

        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AppSettings', N'CommissionSalesVisitEnabled') IS NULL
    ALTER TABLE dbo.AppSettings ADD CommissionSalesVisitEnabled bit NOT NULL DEFAULT(1);");

        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AppSettings', N'CommissionGoodsBasis') IS NULL
    ALTER TABLE dbo.AppSettings ADD CommissionGoodsBasis nvarchar(20) NOT NULL DEFAULT(N'Profit');");

        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AppSettings', N'CommissionServiceBasis') IS NULL
    ALTER TABLE dbo.AppSettings ADD CommissionServiceBasis nvarchar(20) NOT NULL DEFAULT(N'NetSales');");
    }

    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        if (!await ColumnExistsAsync(db, "AppSettings", "CommissionModuleEnabled"))
            await SafeAsync(db, "ALTER TABLE AppSettings ADD COLUMN CommissionModuleEnabled INTEGER NOT NULL DEFAULT 1;");

        if (!await ColumnExistsAsync(db, "AppSettings", "CommissionShopEnabled"))
            await SafeAsync(db, "ALTER TABLE AppSettings ADD COLUMN CommissionShopEnabled INTEGER NOT NULL DEFAULT 1;");

        if (!await ColumnExistsAsync(db, "AppSettings", "CommissionSalesVisitEnabled"))
            await SafeAsync(db, "ALTER TABLE AppSettings ADD COLUMN CommissionSalesVisitEnabled INTEGER NOT NULL DEFAULT 1;");

        if (!await ColumnExistsAsync(db, "AppSettings", "CommissionGoodsBasis"))
            await SafeAsync(db, "ALTER TABLE AppSettings ADD COLUMN CommissionGoodsBasis TEXT NOT NULL DEFAULT 'Profit';");

        if (!await ColumnExistsAsync(db, "AppSettings", "CommissionServiceBasis"))
            await SafeAsync(db, "ALTER TABLE AppSettings ADD COLUMN CommissionServiceBasis TEXT NOT NULL DEFAULT 'NetSales';");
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
            if (!m.Contains("duplicate", StringComparison.OrdinalIgnoreCase) &&
                !m.Contains("already exists", StringComparison.OrdinalIgnoreCase))
                Console.WriteLine($"[DB] AppSettingsSchemaV2: {m}");
        }
    }
}
