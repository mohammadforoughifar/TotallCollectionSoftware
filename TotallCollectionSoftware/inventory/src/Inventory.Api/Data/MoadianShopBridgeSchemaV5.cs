using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// خودتعمیرِ اسکیمای فاز ۵ (استعلام و پایداری): سوئیچ/فاصلهٔ استعلام + وضعیت برگشتی سامانه.
/// </summary>
public static class MoadianShopBridgeSchemaV5
{
    public static Task EnsureAsync(AppDbContext db) =>
        db.Database.IsSqlite() ? EnsureSqliteAsync(db) : EnsureSqlServerAsync(db);

    private static async Task EnsureSqlServerAsync(AppDbContext db)
    {
        await AddColumnAsync(db, "MoadianSettings", "InquiryEnabled",
            "bit NOT NULL CONSTRAINT DF_MoadianSettings_Inquiry DEFAULT(1)");
        await AddColumnAsync(db, "MoadianSettings", "InquiryIntervalMinutes",
            "int NOT NULL CONSTRAINT DF_MoadianSettings_InquiryInterval DEFAULT(60)");
        await AddColumnAsync(db, "MoadianOutbox", "ProviderStatus", "nvarchar(32) NULL");
        await AddColumnAsync(db, "MoadianOutbox", "ProviderStatusCode", "nvarchar(8) NULL");
        await AddColumnAsync(db, "MoadianOutbox", "InquiredAt", "datetime2 NULL");
        await AddColumnAsync(db, "MoadianOutbox", "InquiryAttempts", "int NOT NULL CONSTRAINT DF_MoadianOutbox_InquiryAttempts DEFAULT(0)");
    }

    private static async Task AddColumnAsync(AppDbContext db, string table, string column, string sqlType)
        => await SafeAsync(db, $@"
IF OBJECT_ID(N'dbo.{table}', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.{table}', N'{column}') IS NULL
    ALTER TABLE dbo.{table} ADD [{column}] {sqlType};");

    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        var settingsColumns = new (string Name, string Type)[]
        {
            ("InquiryEnabled", "INTEGER NOT NULL DEFAULT(1)"),
            ("InquiryIntervalMinutes", "INTEGER NOT NULL DEFAULT(60)")
        };
        foreach (var (name, type) in settingsColumns)
            if (!await ColumnExistsAsync(db, "MoadianSettings", name))
                await SafeAsync(db, $"ALTER TABLE MoadianSettings ADD COLUMN {name} {type};");

        var outboxColumns = new (string Name, string Type)[]
        {
            ("ProviderStatus", "TEXT NULL"),
            ("ProviderStatusCode", "TEXT NULL"),
            ("InquiredAt", "TEXT NULL"),
            ("InquiryAttempts", "INTEGER NOT NULL DEFAULT(0)")
        };
        foreach (var (name, type) in outboxColumns)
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
                Console.WriteLine($"[DB] MoadianShopBridgeSchemaV5: {m}");
        }
    }
}
