using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// خودتعمیرِ اسکیمای فاز ۷: «نوع صورتحساب فروش خرد».
/// <para>
/// تصمیم کارفرما: فروش به خریدارِ بدون شناسهٔ اقتصادی/ملی می‌تواند به‌جای خطا، با
/// «صورتحساب نوع دوم (بدون افشای اطلاعات خریدار)» برود — به‌شرط تسویهٔ نقدی.
/// مقدار پیش‌فرض ۱ است تا رفتار فعلی (الزام شناسه در نوع اول) برای شرکت‌های موجود عوض نشود.
/// </para>
/// </summary>
public static class MoadianShopBridgeSchemaV7
{
    public static Task EnsureAsync(AppDbContext db) =>
        db.Database.IsSqlite() ? EnsureSqliteAsync(db) : EnsureSqlServerAsync(db);

    private static async Task EnsureSqlServerAsync(AppDbContext db)
        => await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.MoadianSettings', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.MoadianSettings', N'RetailInvoicePattern') IS NULL
    ALTER TABLE dbo.MoadianSettings
        ADD [RetailInvoicePattern] int NOT NULL CONSTRAINT DF_MoadianSettings_RetailPattern DEFAULT(1);");

    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        if (!await ColumnExistsAsync(db, "MoadianSettings", "RetailInvoicePattern"))
            await SafeAsync(db, "ALTER TABLE MoadianSettings ADD COLUMN RetailInvoicePattern INTEGER NOT NULL DEFAULT(1);");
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
                Console.WriteLine($"[DB] MoadianShopBridgeSchemaV7: {message}");
        }
    }
}
