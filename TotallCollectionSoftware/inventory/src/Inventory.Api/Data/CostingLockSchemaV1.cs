using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>افزودن قفل پایدار روش بهایابی در نصب‌های موجود.</summary>
public static class CostingLockSchemaV1
{
    public static async Task EnsureAsync(AppDbContext db)
    {
        if (!db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(@"IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AppSettings', N'CostingMethodLocked') IS NULL
                ALTER TABLE [dbo].[AppSettings] ADD [CostingMethodLocked] bit NOT NULL CONSTRAINT [DF_AppSettings_CostingMethodLocked] DEFAULT (0);");
            return;
        }
        var conn = db.Database.GetDbConnection();
        var close = conn.State != ConnectionState.Open;
        if (close) await conn.OpenAsync();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('AppSettings') WHERE name = 'CostingMethodLocked'";
            if (Convert.ToInt32(await cmd.ExecuteScalarAsync()) == 0)
            {
                cmd.CommandText = "ALTER TABLE [AppSettings] ADD COLUMN [CostingMethodLocked] INTEGER NOT NULL DEFAULT 0";
                await cmd.ExecuteNonQueryAsync();
            }
        }
        finally { if (close) await conn.CloseAsync(); }
    }
}
