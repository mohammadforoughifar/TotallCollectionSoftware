using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// خودتعمیرِ اسکیمای «مشخصات مؤدیانی طرف حساب» (فاز ۸).
/// <para>
/// چون اطلاعات خریدار از خودِ سامانهٔ فروشگاهی می‌آید (نه از ماژول مؤدیان)، خودِ رکورد مشتری باید
/// <b>نوع شخص</b> (حقیقی/حقوقی/مشارکت مدنی/اتباع غیرایرانی) و <b>شمارهٔ اقتصادی</b> را داشته باشد؛
/// وگرنه صورتحساب نوع اول با ایراد شناسه در صف می‌ماند. شناسهٔ ملی/کد ملی از همان ستون قدیمی
/// <c>TaxId</c> خوانده می‌شود تا داده‌های موجود دست‌نخورده بمانند.
/// </para>
/// </summary>
public static class PartyMoadianSchemaV1
{
    public static Task EnsureAsync(AppDbContext db) =>
        db.Database.IsSqlite() ? EnsureSqliteAsync(db) : EnsureSqlServerAsync(db);

    private static async Task EnsureSqlServerAsync(AppDbContext db)
    {
        await AddColumnAsync(db, "Parties", "PersonType", "nvarchar(20) NULL");
        await AddColumnAsync(db, "Parties", "EconomicCode", "nvarchar(20) NULL");
        await AddColumnAsync(db, "MoadianSettings", "EnforcePartyMoadianFields",
            "bit NOT NULL CONSTRAINT DF_MoadianSettings_EnforceParty DEFAULT(1)");
    }

    private static async Task AddColumnAsync(AppDbContext db, string table, string column, string sqlType)
        => await SafeAsync(db, $@"
IF OBJECT_ID(N'dbo.{table}', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.{table}', N'{column}') IS NULL
    ALTER TABLE dbo.{table} ADD [{column}] {sqlType};");

    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        if (!await ColumnExistsAsync(db, "Parties", "PersonType"))
            await SafeAsync(db, "ALTER TABLE Parties ADD COLUMN PersonType TEXT NULL;");
        if (!await ColumnExistsAsync(db, "Parties", "EconomicCode"))
            await SafeAsync(db, "ALTER TABLE Parties ADD COLUMN EconomicCode TEXT NULL;");
        if (!await ColumnExistsAsync(db, "MoadianSettings", "EnforcePartyMoadianFields"))
            await SafeAsync(db, "ALTER TABLE MoadianSettings ADD COLUMN EnforcePartyMoadianFields INTEGER NOT NULL DEFAULT(1);");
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
                Console.WriteLine($"[DB] PartyMoadianSchemaV1: {message}");
        }
    }
}
