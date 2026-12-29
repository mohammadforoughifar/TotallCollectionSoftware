using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// نجاتِ جدول «MoadianSettings» از نسخهٔ قدیمی ماژول مؤدیان.
/// <para>
/// مایگریشن اولیهٔ سامانه (<c>SquashedInitial</c>) جدولی به نام <c>MoadianSettings</c> می‌سازد
/// که ستون‌هایش مربوط به طراحی قدیمی مؤدیان است (<c>TaxId</c>، <c>BaseUrl</c>، <c>PrivateKeyPem</c>، …)
/// و ستون‌های پل فروشگاهی (<c>CompanyId</c>، <c>Enabled</c>، <c>CutoverDate</c>، …) را ندارد.
/// چون خودتعمیرهای V1..V6 جدول را «موجود» می‌بینند، فقط ستون‌های تازهٔ خودشان را اضافه می‌کردند و
/// نتیجه می‌شد: <c>Invalid column name 'CompanyId'</c> در فرم تنظیمات ارسال فروشگاهی.
/// </para>
/// <para>
/// این گام، تنها وقتی جدولِ هم‌نام ولی «بی‌ستون CompanyId» ببیند، داده‌هایش را به
/// <c>MoadianSettings_Legacy</c> منتقل می‌کند و جدول قدیمی را برمی‌دارد تا V1 نسخهٔ درست را بسازد.
/// هیچ داده‌ای حذف نمی‌شود و روی دیتابیس‌های سالم اصلاً کاری نمی‌کند.
/// </para>
/// </summary>
public static class MoadianShopLegacyTableFix
{
    /// <summary>باید پیش از <c>MoadianShopBridgeSchemaV1</c> اجرا شود.</summary>
    public static Task EnsureAsync(AppDbContext db) =>
        db.Database.IsSqlite() ? EnsureSqliteAsync(db) : EnsureSqlServerAsync(db);

    private static async Task EnsureSqlServerAsync(AppDbContext db)
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync(@"
IF OBJECT_ID(N'dbo.MoadianSettings', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.MoadianSettings', N'CompanyId') IS NULL
BEGIN
    -- جدول قدیمی ماژول مؤدیان: پشتیبان‌گیری با نام دیگر، بعد آزادکردن نام برای نسخهٔ پل فروشگاهی.
    IF OBJECT_ID(N'dbo.MoadianSettings_Legacy', N'U') IS NOT NULL
        DROP TABLE [dbo].[MoadianSettings_Legacy];

    SELECT * INTO [dbo].[MoadianSettings_Legacy] FROM [dbo].[MoadianSettings];
    DROP TABLE [dbo].[MoadianSettings];

    PRINT N'[DB] جدول قدیمی MoadianSettings به MoadianSettings_Legacy منتقل شد تا جدول پل فروشگاهی ساخته شود.';
END;");
        }
        catch (Exception ex)
        {
            // هرگز نباید مانع بالا آمدن برنامه شود؛ فقط در لاگ می‌نشیند.
            Console.WriteLine($"[DB] MoadianShopLegacyTableFix (SQL Server): {ex.GetBaseException().Message}");
        }
    }

    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        try
        {
            if (!await TableExistsAsync(db, "MoadianSettings")) return;
            if (await ColumnExistsAsync(db, "MoadianSettings", "CompanyId")) return;

            if (await TableExistsAsync(db, "MoadianSettings_Legacy"))
                await db.Database.ExecuteSqlRawAsync("DROP TABLE MoadianSettings_Legacy;");

            await db.Database.ExecuteSqlRawAsync("ALTER TABLE MoadianSettings RENAME TO MoadianSettings_Legacy;");
            Console.WriteLine("[DB] جدول قدیمی MoadianSettings (SQLite) به MoadianSettings_Legacy منتقل شد.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DB] MoadianShopLegacyTableFix (SQLite): {ex.GetBaseException().Message}");
        }
    }

    private static async Task<bool> TableExistsAsync(AppDbContext db, string table)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='{table}'";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
    }

    private static async Task<bool> ColumnExistsAsync(AppDbContext db, string table, string column)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name='{column}'";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
    }
}
