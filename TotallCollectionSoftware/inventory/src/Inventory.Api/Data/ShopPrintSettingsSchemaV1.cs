using Microsoft.EntityFrameworkCore;
namespace Inventory.Api.Data;
public static class ShopPrintSettingsSchemaV1
{
    public const string SqlServer = @"
IF OBJECT_ID(N'dbo.ShopPrintSettings', N'U') IS NULL
BEGIN
 CREATE TABLE [dbo].[ShopPrintSettings] ([Id] int IDENTITY(1,1) NOT NULL PRIMARY KEY, [CompanyId] int NULL, [BanksJson] nvarchar(max) NOT NULL, [DollarEnabled] bit NOT NULL DEFAULT(0), [RepairDeliveryWarrantyEnabled] bit NOT NULL DEFAULT(0));
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.ShopPrintSettings') AND name=N'IX_ShopPrintSettings_CompanyId')
 CREATE UNIQUE INDEX [IX_ShopPrintSettings_CompanyId] ON [dbo].[ShopPrintSettings] ([CompanyId]) WHERE [CompanyId] IS NOT NULL;";
    public const string Sqlite = @"
CREATE TABLE IF NOT EXISTS ShopPrintSettings (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, CompanyId INTEGER NULL, BanksJson TEXT NOT NULL, DollarEnabled INTEGER NOT NULL DEFAULT 0, RepairDeliveryWarrantyEnabled INTEGER NOT NULL DEFAULT 0);
CREATE UNIQUE INDEX IF NOT EXISTS IX_ShopPrintSettings_CompanyId ON ShopPrintSettings (CompanyId);";
    public static async Task EnsureAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync(db.Database.IsSqlite() ? Sqlite : SqlServer);

        // EnsureCreated و مایگریشن‌های قدیمی، ستون‌های تازه را روی دیتابیسِ موجود
        // اضافه نمی‌کنند. هر دو سوئیچ چاپ با مقدار پیش‌فرض خاموش تعمیر می‌شوند.
        if (db.Database.IsSqlite())
        {
            if (!await ColumnExistsAsync(db, "ShopPrintSettings", "DollarEnabled"))
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE ShopPrintSettings ADD COLUMN DollarEnabled INTEGER NOT NULL DEFAULT 0;");
            if (!await ColumnExistsAsync(db, "ShopPrintSettings", "RepairDeliveryWarrantyEnabled"))
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE ShopPrintSettings ADD COLUMN RepairDeliveryWarrantyEnabled INTEGER NOT NULL DEFAULT 0;");
            return;
        }

        await db.Database.ExecuteSqlRawAsync(@"
IF OBJECT_ID(N'dbo.ShopPrintSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.ShopPrintSettings', N'DollarEnabled') IS NULL
    ALTER TABLE [dbo].[ShopPrintSettings] ADD [DollarEnabled] bit NOT NULL DEFAULT(0);
IF OBJECT_ID(N'dbo.ShopPrintSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.ShopPrintSettings', N'RepairDeliveryWarrantyEnabled') IS NULL
    ALTER TABLE [dbo].[ShopPrintSettings] ADD [RepairDeliveryWarrantyEnabled] bit NOT NULL DEFAULT(0);");
    }

    private static async Task<bool> ColumnExistsAsync(AppDbContext db, string table, string column)
    {
        try
        {
            var conn = db.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name='{column}'";
            return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
        }
        catch { return false; }
    }
}
