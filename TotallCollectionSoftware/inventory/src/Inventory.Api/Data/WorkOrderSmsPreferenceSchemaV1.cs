using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>Additive per-order SMS opt-out. Existing orders remain opted in.</summary>
public static class WorkOrderSmsPreferenceSchemaV1
{
    public const string SqlServer = @"
IF OBJECT_ID(N'dbo.WorkOrders', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.WorkOrders', N'SmsEnabled') IS NULL
    ALTER TABLE [dbo].[WorkOrders] ADD [SmsEnabled] bit NOT NULL CONSTRAINT [DF_WorkOrders_SmsEnabled] DEFAULT 1;";

    public const string SqliteAlter = "ALTER TABLE [WorkOrders] ADD COLUMN [SmsEnabled] INTEGER NOT NULL DEFAULT 1;";

    public static async Task EnsureAsync(AppDbContext db)
    {
        if (!db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(SqlServer);
            return;
        }
        var connection = db.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close) await connection.OpenAsync();
        try
        {
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var check = connection.CreateCommand())
            {
                check.CommandText = "PRAGMA table_info([WorkOrders]);";
                await using var reader = await check.ExecuteReaderAsync();
                while (await reader.ReadAsync()) columns.Add(reader.GetString(1));
            }
            if (columns.Count == 0 || columns.Contains("SmsEnabled")) return;
            await using var alter = connection.CreateCommand();
            alter.CommandText = SqliteAlter;
            await alter.ExecuteNonQueryAsync();
        }
        finally { if (close) await connection.CloseAsync(); }
    }
}
