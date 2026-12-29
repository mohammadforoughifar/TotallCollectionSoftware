using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// خودتعمیرِ اسکیمای فاز ۶ (کنترل ارسال و الزام اطلاعات پایهٔ کالا):
/// حالت ارسال (خودکار / با دکمه)، نشانهٔ «منتظر ارسال دستی» روی صف، و سوئیچ الزام فیلدهای مؤدیانی کالا.
/// </summary>
public static class MoadianShopBridgeSchemaV6
{
    public static Task EnsureAsync(AppDbContext db) =>
        db.Database.IsSqlite() ? EnsureSqliteAsync(db) : EnsureSqlServerAsync(db);

    private static async Task EnsureSqlServerAsync(AppDbContext db)
    {
        await AddColumnAsync(db, "MoadianSettings", "SendMode",
            "nvarchar(16) NOT NULL CONSTRAINT DF_MoadianSettings_SendMode DEFAULT('Auto')");
        await AddColumnAsync(db, "MoadianSettings", "EnforceProductMoadianFields",
            "bit NOT NULL CONSTRAINT DF_MoadianSettings_EnforceProd DEFAULT(1)");
        await AddColumnAsync(db, "MoadianOutbox", "ManualSend",
            "bit NOT NULL CONSTRAINT DF_MoadianOutbox_ManualSend DEFAULT(0)");
        await AddColumnAsync(db, "MoadianOutbox", "MoadianInvoiceId", "int NULL");
    }

    private static async Task AddColumnAsync(AppDbContext db, string table, string column, string sqlType)
        => await SafeAsync(db, $@"
IF OBJECT_ID(N'dbo.{table}', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.{table}', N'{column}') IS NULL
    ALTER TABLE dbo.{table} ADD [{column}] {sqlType};");

    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        var settingsColumns = new (string Name, string Type)[]
        {
            ("SendMode", "TEXT NOT NULL DEFAULT('Auto')"),
            ("EnforceProductMoadianFields", "INTEGER NOT NULL DEFAULT(1)")
        };
        foreach (var (name, type) in settingsColumns)
            if (!await ColumnExistsAsync(db, "MoadianSettings", name))
                await SafeAsync(db, $"ALTER TABLE MoadianSettings ADD COLUMN {name} {type};");

        if (!await ColumnExistsAsync(db, "MoadianOutbox", "ManualSend"))
            await SafeAsync(db, "ALTER TABLE MoadianOutbox ADD COLUMN ManualSend INTEGER NOT NULL DEFAULT(0);");

        if (!await ColumnExistsAsync(db, "MoadianOutbox", "MoadianInvoiceId"))
            await SafeAsync(db, "ALTER TABLE MoadianOutbox ADD COLUMN MoadianInvoiceId INTEGER NULL;");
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
            var message = ex.GetBaseException().Message ?? "";
            if (!message.Contains("already exists", StringComparison.OrdinalIgnoreCase) &&
                !message.Contains("duplicate", StringComparison.OrdinalIgnoreCase))
                Console.WriteLine($"[DB] MoadianShopBridgeSchemaV6: {message}");
        }
    }
}
