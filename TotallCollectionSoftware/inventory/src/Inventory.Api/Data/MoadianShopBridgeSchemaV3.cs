using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// خودتعمیرِ اسکیمای فاز ۳: سوئیچ و پارامترهای ارسال واقعی + زمان آخرین تلاش روی صف.
/// پیش‌فرضِ «ارسال» عمداً <c>خاموش</c> است تا هیچ سندی تا تصمیم صریح مدیر به مؤدیان نرود.
/// </summary>
public static class MoadianShopBridgeSchemaV3
{
    public static Task EnsureAsync(AppDbContext db) =>
        db.Database.IsSqlite() ? EnsureSqliteAsync(db) : EnsureSqlServerAsync(db);

    private static async Task EnsureSqlServerAsync(AppDbContext db)
    {
        await AddColumnAsync(db, "MoadianSettings", "SenderEnabled",
            "bit NOT NULL CONSTRAINT DF_MoadianSettings_SenderEnabled DEFAULT(0)");
        await AddColumnAsync(db, "MoadianSettings", "MaxAttempts",
            "int NOT NULL CONSTRAINT DF_MoadianSettings_MaxAttempts DEFAULT(5)");
        await AddColumnAsync(db, "MoadianSettings", "SendIntervalSeconds",
            "int NOT NULL CONSTRAINT DF_MoadianSettings_SendInterval DEFAULT(120)");
        await AddColumnAsync(db, "MoadianSettings", "AutoCreateTaxGoods",
            "bit NOT NULL CONSTRAINT DF_MoadianSettings_AutoGoods DEFAULT(1)");
        await AddColumnAsync(db, "MoadianOutbox", "LastAttemptAt", "datetime2 NULL");
    }

    private static async Task AddColumnAsync(AppDbContext db, string table, string column, string sqlType)
        => await SafeAsync(db, $@"
IF OBJECT_ID(N'dbo.{table}', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.{table}', N'{column}') IS NULL
    ALTER TABLE dbo.{table} ADD [{column}] {sqlType};");

    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        var settingsColumns = new (string Name, string Type)[]
        {
            ("SenderEnabled", "INTEGER NOT NULL DEFAULT(0)"),
            ("MaxAttempts", "INTEGER NOT NULL DEFAULT(5)"),
            ("SendIntervalSeconds", "INTEGER NOT NULL DEFAULT(120)"),
            ("AutoCreateTaxGoods", "INTEGER NOT NULL DEFAULT(1)")
        };
        foreach (var (name, type) in settingsColumns)
            if (!await ColumnExistsAsync(db, "MoadianSettings", name))
                await SafeAsync(db, $"ALTER TABLE MoadianSettings ADD COLUMN {name} {type};");

        if (!await ColumnExistsAsync(db, "MoadianOutbox", "LastAttemptAt"))
            await SafeAsync(db, "ALTER TABLE MoadianOutbox ADD COLUMN LastAttemptAt TEXT NULL;");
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
                Console.WriteLine($"[DB] MoadianShopBridgeSchemaV3: {m}");
        }
    }
}
