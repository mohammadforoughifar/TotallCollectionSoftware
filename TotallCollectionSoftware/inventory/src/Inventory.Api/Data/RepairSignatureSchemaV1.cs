using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>ستون‌های دو امضای مستقل مشتری در پذیرش‌های تعمیرات.</summary>
public static class RepairSignatureSchemaV1
{
    public const string SqlServer = @"
IF OBJECT_ID(N'dbo.RepairOrders', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.RepairOrders', N'ReceivedSignatureDataUrl') IS NULL
    ALTER TABLE [dbo].[RepairOrders] ADD [ReceivedSignatureDataUrl] nvarchar(max) NULL;
IF OBJECT_ID(N'dbo.RepairOrders', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.RepairOrders', N'ReceivedSignatureSignerName') IS NULL
    ALTER TABLE [dbo].[RepairOrders] ADD [ReceivedSignatureSignerName] nvarchar(200) NULL;
IF OBJECT_ID(N'dbo.RepairOrders', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.RepairOrders', N'ReceivedSignatureDeviceSummary') IS NULL
    ALTER TABLE [dbo].[RepairOrders] ADD [ReceivedSignatureDeviceSummary] nvarchar(max) NULL;
IF OBJECT_ID(N'dbo.RepairOrders', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.RepairOrders', N'ReceivedSignatureSignedAt') IS NULL
    ALTER TABLE [dbo].[RepairOrders] ADD [ReceivedSignatureSignedAt] datetime2 NULL;
IF OBJECT_ID(N'dbo.RepairOrders', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.RepairOrders', N'DeliverySignatureDataUrl') IS NULL
    ALTER TABLE [dbo].[RepairOrders] ADD [DeliverySignatureDataUrl] nvarchar(max) NULL;
IF OBJECT_ID(N'dbo.RepairOrders', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.RepairOrders', N'DeliverySignatureSignerName') IS NULL
    ALTER TABLE [dbo].[RepairOrders] ADD [DeliverySignatureSignerName] nvarchar(200) NULL;
IF OBJECT_ID(N'dbo.RepairOrders', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.RepairOrders', N'DeliverySignatureDeviceSummary') IS NULL
    ALTER TABLE [dbo].[RepairOrders] ADD [DeliverySignatureDeviceSummary] nvarchar(max) NULL;
IF OBJECT_ID(N'dbo.RepairOrders', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.RepairOrders', N'DeliverySignatureSignedAt') IS NULL
    ALTER TABLE [dbo].[RepairOrders] ADD [DeliverySignatureSignedAt] datetime2 NULL;";

    public static async Task EnsureAsync(AppDbContext db)
    {
        if (!db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(SqlServer);
            return;
        }

        await EnsureSqliteColumnAsync(db, "ReceivedSignatureDataUrl", "TEXT NULL");
        await EnsureSqliteColumnAsync(db, "ReceivedSignatureSignerName", "TEXT NULL");
        await EnsureSqliteColumnAsync(db, "ReceivedSignatureDeviceSummary", "TEXT NULL");
        await EnsureSqliteColumnAsync(db, "ReceivedSignatureSignedAt", "TEXT NULL");
        await EnsureSqliteColumnAsync(db, "DeliverySignatureDataUrl", "TEXT NULL");
        await EnsureSqliteColumnAsync(db, "DeliverySignatureSignerName", "TEXT NULL");
        await EnsureSqliteColumnAsync(db, "DeliverySignatureDeviceSummary", "TEXT NULL");
        await EnsureSqliteColumnAsync(db, "DeliverySignatureSignedAt", "TEXT NULL");
    }

    private static async Task EnsureSqliteColumnAsync(AppDbContext db, string column, string definition)
    {
        if (await ColumnExistsAsync(db, column)) return;
        await db.Database.ExecuteSqlRawAsync($"ALTER TABLE RepairOrders ADD COLUMN {column} {definition};");
    }

    private static async Task<bool> ColumnExistsAsync(AppDbContext db, string column)
    {
        try
        {
            var conn = db.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('RepairOrders') WHERE name='{column}'";
            return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
        }
        catch
        {
            return false;
        }
    }
}
