using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// فاز ۳ مدیریت پورسانت: سند حسابداری تعهد، اعلان پرداخت، گروه پرداخت و دورهٔ بسته.
/// همان الگوی idempotent فاز ۱ — هم SQL Server و هم SQLite.
/// </summary>
public static class ShopCommissionSchemaV2
{
    public const string SqlServer = @"
IF OBJECT_ID(N'dbo.ShopCommissionEntries', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.ShopCommissionEntries', N'AccVoucherId') IS NULL
        ALTER TABLE [dbo].[ShopCommissionEntries] ADD [AccVoucherId] int NULL;
    IF COL_LENGTH(N'dbo.ShopCommissionEntries', N'ReversalAccVoucherId') IS NULL
        ALTER TABLE [dbo].[ShopCommissionEntries] ADD [ReversalAccVoucherId] int NULL;
END;

IF OBJECT_ID(N'dbo.ReferrerPayments', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'BatchKey') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [BatchKey] uniqueidentifier NULL;
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'NotifyState') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [NotifyState] int NULL;
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'NotifiedAt') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [NotifiedAt] datetime2 NULL;
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'NotifiedTo') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [NotifiedTo] nvarchar(20) NULL;
END;

IF OBJECT_ID(N'dbo.ShopCommissionPeriodLocks', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[ShopCommissionPeriodLocks] (
        [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ShopCommissionPeriodLocks] PRIMARY KEY,
        [CompanyId] int NULL,
        [FromDate] datetime2 NOT NULL,
        [ToDate] datetime2 NOT NULL,
        [IsClosed] bit NOT NULL DEFAULT 1,
        [Note] nvarchar(300) NULL,
        [ClosedAt] datetime2 NOT NULL,
        [ClosedBy] nvarchar(120) NULL,
        [EntryCount] int NOT NULL DEFAULT 0,
        [AccruedSnapshot] decimal(18,2) NOT NULL DEFAULT 0,
        [PaidSnapshot] decimal(18,2) NOT NULL DEFAULT 0,
        [ReopenedAt] datetime2 NULL,
        [ReopenedBy] nvarchar(120) NULL,
        [ReopenReason] nvarchar(300) NULL
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.ShopCommissionPeriodLocks') AND [name]=N'IX_ShopCommissionPeriodLocks_CompanyId_FromDate')
    EXEC(N'CREATE INDEX [IX_ShopCommissionPeriodLocks_CompanyId_FromDate] ON [dbo].[ShopCommissionPeriodLocks] ([CompanyId], [FromDate])');";

    public const string SqliteTable = @"
CREATE TABLE IF NOT EXISTS [ShopCommissionPeriodLocks] (
 [Id] INTEGER NOT NULL CONSTRAINT [PK_ShopCommissionPeriodLocks] PRIMARY KEY AUTOINCREMENT,
 [CompanyId] INTEGER NULL,
 [FromDate] TEXT NOT NULL,
 [ToDate] TEXT NOT NULL,
 [IsClosed] INTEGER NOT NULL DEFAULT 1,
 [Note] TEXT NULL,
 [ClosedAt] TEXT NOT NULL,
 [ClosedBy] TEXT NULL,
 [EntryCount] INTEGER NOT NULL DEFAULT 0,
 [AccruedSnapshot] TEXT NOT NULL DEFAULT '0',
 [PaidSnapshot] TEXT NOT NULL DEFAULT '0',
 [ReopenedAt] TEXT NULL,
 [ReopenedBy] TEXT NULL,
 [ReopenReason] TEXT NULL
);
CREATE INDEX IF NOT EXISTS [IX_ShopCommissionPeriodLocks_CompanyId_FromDate] ON [ShopCommissionPeriodLocks] ([CompanyId], [FromDate]);";

    private static readonly (string Table, (string Name, string Definition)[] Columns)[] SqliteColumns =
    [
        ("ShopCommissionEntries", [("AccVoucherId", "INTEGER NULL"), ("ReversalAccVoucherId", "INTEGER NULL")]),
        ("ReferrerPayments", [("BatchKey", "TEXT NULL"), ("NotifyState", "INTEGER NULL"),
                              ("NotifiedAt", "TEXT NULL"), ("NotifiedTo", "TEXT NULL")])
    ];

    public static async Task EnsureAsync(AppDbContext db)
    {
        if (!db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(SqlServer);
            return;
        }

        await db.Database.ExecuteSqlRawAsync(SqliteTable);

        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open) await connection.OpenAsync();

        foreach (var (table, columns) in SqliteColumns)
        {
            var existing = await ColumnsAsync(connection, table);
            if (existing.Count == 0) continue;
            foreach (var (name, definition) in columns)
            {
                if (existing.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                await db.Database.ExecuteSqlRawAsync($"ALTER TABLE [{table}] ADD COLUMN [{name}] {definition};");
            }
        }

        await db.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS [IX_ReferrerPayments_BatchKey] ON [ReferrerPayments] ([BatchKey]) WHERE [BatchKey] IS NOT NULL;");
    }

    private static async Task<List<string>> ColumnsAsync(System.Data.Common.DbConnection connection, string table)
    {
        var names = new List<string>();
        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info([{table}]);";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) names.Add(reader.GetString(1));
        return names;
    }
}
