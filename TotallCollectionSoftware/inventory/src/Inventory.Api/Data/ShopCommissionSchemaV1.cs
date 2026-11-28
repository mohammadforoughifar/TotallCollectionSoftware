using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// اسکیمای «مدیریت پورسانت»: جدول دفتر پورسانت، ستون‌های سند پرداخت پورسانت
/// (خزانه/حسابداری/ابطال) و دو حساب سند خودکار.
/// <para>
/// همان الگوی خودتعمیر بقیهٔ بخش‌ها: روی SQLite با <c>EnsureCreated</c> جدول تازه ساخته
/// نمی‌شود و روی SQL Server مایگریشن squash‌شده دیتابیس‌های قدیمی را رد می‌کند؛ بنابراین
/// هر دو طرف همین اسکریپت idempotent را اجرا می‌کنند.
/// </para>
/// </summary>
public static class ShopCommissionSchemaV1
{
    public const string SqlServer = @"
IF OBJECT_ID(N'dbo.ShopCommissionEntries', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[ShopCommissionEntries] (
        [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ShopCommissionEntries] PRIMARY KEY,
        [CompanyId] int NULL,
        [ReferrerId] int NOT NULL,
        [Kind] int NOT NULL,
        [Amount] decimal(18,2) NOT NULL,
        [Date] datetime2 NOT NULL,
        [TransactionId] int NULL,
        [TransactionNumber] nvarchar(30) NULL,
        [PaymentId] int NULL,
        [PaymentNumber] nvarchar(30) NULL,
        [BaseAmount] decimal(18,2) NOT NULL,
        [GoodsPercent] decimal(9,6) NOT NULL,
        [ServicePercent] decimal(9,6) NOT NULL,
        [GoodsCommission] decimal(18,2) NOT NULL,
        [ServiceCommission] decimal(18,2) NOT NULL,
        [IsService] bit NOT NULL DEFAULT 0,
        [Description] nvarchar(400) NULL,
        [OperationId] uniqueidentifier NOT NULL,
        [ReversalOfId] int NULL,
        [ReversalDate] datetime2 NULL,
        [ReversedAt] datetime2 NULL,
        [ReversedBy] nvarchar(120) NULL,
        [ReversalReason] nvarchar(300) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(120) NULL
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.ShopCommissionEntries') AND [name]=N'IX_ShopCommissionEntries_CompanyId_ReferrerId_Date')
    EXEC(N'CREATE INDEX [IX_ShopCommissionEntries_CompanyId_ReferrerId_Date] ON [dbo].[ShopCommissionEntries] ([CompanyId], [ReferrerId], [Date])');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.ShopCommissionEntries') AND [name]=N'IX_ShopCommissionEntries_TransactionId')
    EXEC(N'CREATE INDEX [IX_ShopCommissionEntries_TransactionId] ON [dbo].[ShopCommissionEntries] ([TransactionId])');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.ShopCommissionEntries') AND [name]=N'IX_ShopCommissionEntries_PaymentId')
    EXEC(N'CREATE INDEX [IX_ShopCommissionEntries_PaymentId] ON [dbo].[ShopCommissionEntries] ([PaymentId])');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.ShopCommissionEntries') AND [name]=N'IX_ShopCommissionEntries_OperationId')
    EXEC(N'CREATE UNIQUE INDEX [IX_ShopCommissionEntries_OperationId] ON [dbo].[ShopCommissionEntries] ([OperationId])');

IF OBJECT_ID(N'dbo.ReferrerPayments', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'TrsAccountId') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [TrsAccountId] int NULL;
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'TrsVoucherId') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [TrsVoucherId] int NULL;
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'AccVoucherId') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [AccVoucherId] int NULL;
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'TrackingNumber') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [TrackingNumber] nvarchar(60) NULL;
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'Status') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [Status] int NOT NULL CONSTRAINT [DF_ReferrerPayments_Status] DEFAULT(0);
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'OperationId') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [OperationId] uniqueidentifier NULL;
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'ReversalDate') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [ReversalDate] datetime2 NULL;
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'ReversalTrsVoucherId') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [ReversalTrsVoucherId] int NULL;
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'ReversalAccVoucherId') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [ReversalAccVoucherId] int NULL;
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'ReversedAt') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [ReversedAt] datetime2 NULL;
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'ReversedBy') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [ReversedBy] nvarchar(120) NULL;
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'ReversalReason') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [ReversalReason] nvarchar(300) NULL;
    IF COL_LENGTH(N'dbo.ReferrerPayments', N'CreatedBy') IS NULL
        ALTER TABLE [dbo].[ReferrerPayments] ADD [CreatedBy] nvarchar(120) NULL;
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.ReferrerPayments') AND [name]=N'IX_ReferrerPayments_OperationId')
        EXEC(N'CREATE UNIQUE INDEX [IX_ReferrerPayments_OperationId] ON [dbo].[ReferrerPayments] ([OperationId]) WHERE [OperationId] IS NOT NULL');
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.ReferrerPayments') AND [name]=N'IX_ReferrerPayments_CompanyId_ReferrerId_Date')
        EXEC(N'CREATE INDEX [IX_ReferrerPayments_CompanyId_ReferrerId_Date] ON [dbo].[ReferrerPayments] ([CompanyId], [ReferrerId], [Date])');
END;

IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.AppSettings', N'CommissionExpenseAccountId') IS NULL
        ALTER TABLE [dbo].[AppSettings] ADD [CommissionExpenseAccountId] int NULL;
    IF COL_LENGTH(N'dbo.AppSettings', N'CommissionPayableAccountId') IS NULL
        ALTER TABLE [dbo].[AppSettings] ADD [CommissionPayableAccountId] int NULL;
END;";

    public const string SqliteTable = @"
CREATE TABLE IF NOT EXISTS [ShopCommissionEntries] (
 [Id] INTEGER NOT NULL CONSTRAINT [PK_ShopCommissionEntries] PRIMARY KEY AUTOINCREMENT,
 [CompanyId] INTEGER NULL,
 [ReferrerId] INTEGER NOT NULL,
 [Kind] INTEGER NOT NULL,
 [Amount] TEXT NOT NULL,
 [Date] TEXT NOT NULL,
 [TransactionId] INTEGER NULL,
 [TransactionNumber] TEXT NULL,
 [PaymentId] INTEGER NULL,
 [PaymentNumber] TEXT NULL,
 [BaseAmount] TEXT NOT NULL,
 [GoodsPercent] TEXT NOT NULL,
 [ServicePercent] TEXT NOT NULL,
 [GoodsCommission] TEXT NOT NULL,
 [ServiceCommission] TEXT NOT NULL,
 [IsService] INTEGER NOT NULL DEFAULT 0,
 [Description] TEXT NULL,
 [OperationId] TEXT NOT NULL,
 [ReversalOfId] INTEGER NULL,
 [ReversalDate] TEXT NULL,
 [ReversedAt] TEXT NULL,
 [ReversedBy] TEXT NULL,
 [ReversalReason] TEXT NULL,
 [CreatedAt] TEXT NOT NULL,
 [CreatedBy] TEXT NULL
);
CREATE INDEX IF NOT EXISTS [IX_ShopCommissionEntries_CompanyId_ReferrerId_Date] ON [ShopCommissionEntries] ([CompanyId], [ReferrerId], [Date]);
CREATE INDEX IF NOT EXISTS [IX_ShopCommissionEntries_TransactionId] ON [ShopCommissionEntries] ([TransactionId]);
CREATE INDEX IF NOT EXISTS [IX_ShopCommissionEntries_PaymentId] ON [ShopCommissionEntries] ([PaymentId]);
CREATE UNIQUE INDEX IF NOT EXISTS [IX_ShopCommissionEntries_OperationId] ON [ShopCommissionEntries] ([OperationId]);";

    /// <summary>ستون‌های تازهٔ سند پرداخت پورسانت (SQLite).</summary>
    private static readonly (string Name, string Definition)[] PaymentColumns =
    [
        ("TrsAccountId", "INTEGER NULL"),
        ("TrsVoucherId", "INTEGER NULL"),
        ("AccVoucherId", "INTEGER NULL"),
        ("TrackingNumber", "TEXT NULL"),
        ("Status", "INTEGER NOT NULL DEFAULT 0"),
        ("OperationId", "TEXT NULL"),
        ("ReversalDate", "TEXT NULL"),
        ("ReversalTrsVoucherId", "INTEGER NULL"),
        ("ReversalAccVoucherId", "INTEGER NULL"),
        ("ReversedAt", "TEXT NULL"),
        ("ReversedBy", "TEXT NULL"),
        ("ReversalReason", "TEXT NULL"),
        ("CreatedBy", "TEXT NULL")
    ];

    private static readonly (string Name, string Definition)[] SettingColumns =
    [
        ("CommissionExpenseAccountId", "INTEGER NULL"),
        ("CommissionPayableAccountId", "INTEGER NULL")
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

        var paymentColumns = await ColumnsAsync(connection, "ReferrerPayments");
        if (paymentColumns.Count > 0)
        {
            foreach (var (name, definition) in PaymentColumns)
            {
                if (paymentColumns.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                await db.Database.ExecuteSqlRawAsync(
                    $"ALTER TABLE [ReferrerPayments] ADD COLUMN [{name}] {definition};");
            }
            await db.Database.ExecuteSqlRawAsync(
                "CREATE UNIQUE INDEX IF NOT EXISTS [IX_ReferrerPayments_OperationId] ON [ReferrerPayments] ([OperationId]) WHERE [OperationId] IS NOT NULL;");
            await db.Database.ExecuteSqlRawAsync(
                "CREATE INDEX IF NOT EXISTS [IX_ReferrerPayments_CompanyId_ReferrerId_Date] ON [ReferrerPayments] ([CompanyId], [ReferrerId], [Date]);");
        }

        var settingColumns = await ColumnsAsync(connection, "AppSettings");
        if (settingColumns.Count > 0)
        {
            foreach (var (name, definition) in SettingColumns)
            {
                if (settingColumns.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                await db.Database.ExecuteSqlRawAsync(
                    $"ALTER TABLE [AppSettings] ADD COLUMN [{name}] {definition};");
            }
        }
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
