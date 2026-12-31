using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// پورسانت ویزیتور (مستقل از معرف و از ERP): دو ستون نرخ کالا/خدمت روی سقف تخفیف ویزیتور،
/// و ستون طرف حساب ویزیتور روی دفتر پورسانت فروشگاه.
/// <para>
/// idempotent و بدون مایگریشن دستی: SQL Server با <c>COL_LENGTH</c>، SQLite با <c>PRAGMA table_info</c>.
/// این اسکریپت هیچ جدول یا ستون حسابداری/ERP را لمس نمی‌کند.
/// </para>
/// </summary>
public static class ShopVisitorCommissionSchemaV1
{
    public const string SqlServer = @"
IF OBJECT_ID(N'dbo.ShopVisitorDiscounts', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.ShopVisitorDiscounts', N'GoodsCommissionPercent') IS NULL
        ALTER TABLE [dbo].[ShopVisitorDiscounts] ADD [GoodsCommissionPercent] decimal(5,2) NOT NULL CONSTRAINT [DF_ShopVisitorDiscounts_GoodsCommissionPercent] DEFAULT 0;
    IF COL_LENGTH(N'dbo.ShopVisitorDiscounts', N'ServiceCommissionPercent') IS NULL
        ALTER TABLE [dbo].[ShopVisitorDiscounts] ADD [ServiceCommissionPercent] decimal(5,2) NOT NULL CONSTRAINT [DF_ShopVisitorDiscounts_ServiceCommissionPercent] DEFAULT 0;
END;
IF OBJECT_ID(N'dbo.ShopCommissionEntries', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.ShopCommissionEntries', N'VisitorUserId') IS NULL
        ALTER TABLE [dbo].[ShopCommissionEntries] ADD [VisitorUserId] int NULL;
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.ShopCommissionEntries') AND [name]=N'IX_ShopCommissionEntries_VisitorUserId')
        CREATE INDEX [IX_ShopCommissionEntries_VisitorUserId] ON [dbo].[ShopCommissionEntries] ([VisitorUserId]);
END;
IF OBJECT_ID(N'dbo.ReferrerPayments', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'VisitorUserId') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [VisitorUserId] int NULL;
END;";

    public static async Task EnsureAsync(AppDbContext db)
    {
        if (!db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(SqlServer);
            return;
        }

        // SQLite: ALTER TABLE ADD COLUMN ستون تکراری را رد می‌کند، پس قبلش بررسی می‌شود.
        if (await SqliteTableExistsAsync(db, "ShopVisitorDiscounts"))
        {
            if (!await SqliteColumnExistsAsync(db, "ShopVisitorDiscounts", "GoodsCommissionPercent"))
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE ShopVisitorDiscounts ADD COLUMN GoodsCommissionPercent TEXT NOT NULL DEFAULT '0';");
            if (!await SqliteColumnExistsAsync(db, "ShopVisitorDiscounts", "ServiceCommissionPercent"))
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE ShopVisitorDiscounts ADD COLUMN ServiceCommissionPercent TEXT NOT NULL DEFAULT '0';");
        }

        if (await SqliteTableExistsAsync(db, "ShopCommissionEntries"))
        {
            if (!await SqliteColumnExistsAsync(db, "ShopCommissionEntries", "VisitorUserId"))
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE ShopCommissionEntries ADD COLUMN VisitorUserId INTEGER NULL;");
            await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS IX_ShopCommissionEntries_VisitorUserId ON ShopCommissionEntries (VisitorUserId);");
        }

        if (await SqliteTableExistsAsync(db, "ReferrerPayments")
            && !await SqliteColumnExistsAsync(db, "ReferrerPayments", "VisitorUserId"))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE ReferrerPayments ADD COLUMN VisitorUserId INTEGER NULL;");
    }

    private static async Task<bool> SqliteTableExistsAsync(AppDbContext db, string table)
    {
        var names = await SqliteColumnNamesAsync(db, table);
        return names.Count > 0;
    }

    private static async Task<bool> SqliteColumnExistsAsync(AppDbContext db, string table, string column)
    {
        var names = await SqliteColumnNamesAsync(db, table);
        return names.Contains(column, StringComparer.OrdinalIgnoreCase);
    }

    private static async Task<List<string>> SqliteColumnNamesAsync(AppDbContext db, string table)
    {
        var result = new List<string>();
        var conn = db.Database.GetDbConnection();
        var wasClosed = conn.State != ConnectionState.Open;
        if (wasClosed) await conn.OpenAsync();
        try
        {
            using DbCommand cmd = conn.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info({table});";
            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                result.Add(reader.GetString(1));
        }
        finally
        {
            if (wasClosed) await conn.CloseAsync();
        }
        return result;
    }
}
