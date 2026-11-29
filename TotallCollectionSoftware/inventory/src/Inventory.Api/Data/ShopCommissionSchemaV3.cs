using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// فاز ۴ مدیریت پورسانت: سابقهٔ اعلان‌ها (گزارش ارسال/تحویل پیامک).
/// همان الگوی idempotent فاز ۱–۳ — هم SQL Server و هم SQLite.
/// </summary>
public static class ShopCommissionSchemaV3
{
    public const string SqlServer = @"
IF OBJECT_ID(N'dbo.ShopCommissionNotifyLogs', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[ShopCommissionNotifyLogs] (
        [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ShopCommissionNotifyLogs] PRIMARY KEY,
        [CompanyId] int NULL,
        [PaymentId] int NOT NULL DEFAULT 0,
        [ReferrerId] int NOT NULL DEFAULT 0,
        [ReferrerName] nvarchar(200) NULL,
        [Phone] nvarchar(20) NULL,
        [Template] nvarchar(100) NULL,
        [State] nvarchar(40) NOT NULL DEFAULT N'',
        [Sent] bit NOT NULL DEFAULT 0,
        [IsBatch] bit NOT NULL DEFAULT 0,
        [Message] nvarchar(600) NULL,
        [ProviderMessageId] nvarchar(60) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(120) NULL
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.ShopCommissionNotifyLogs') AND [name]=N'IX_ShopCommissionNotifyLogs_PaymentId')
    EXEC(N'CREATE INDEX [IX_ShopCommissionNotifyLogs_PaymentId] ON [dbo].[ShopCommissionNotifyLogs] ([PaymentId])');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.ShopCommissionNotifyLogs') AND [name]=N'IX_ShopCommissionNotifyLogs_CompanyId_CreatedAt')
    EXEC(N'CREATE INDEX [IX_ShopCommissionNotifyLogs_CompanyId_CreatedAt] ON [dbo].[ShopCommissionNotifyLogs] ([CompanyId], [CreatedAt])');";

    public const string SqliteTable = @"
CREATE TABLE IF NOT EXISTS [ShopCommissionNotifyLogs] (
 [Id] INTEGER NOT NULL CONSTRAINT [PK_ShopCommissionNotifyLogs] PRIMARY KEY AUTOINCREMENT,
 [CompanyId] INTEGER NULL,
 [PaymentId] INTEGER NOT NULL DEFAULT 0,
 [ReferrerId] INTEGER NOT NULL DEFAULT 0,
 [ReferrerName] TEXT NULL,
 [Phone] TEXT NULL,
 [Template] TEXT NULL,
 [State] TEXT NOT NULL DEFAULT '',
 [Sent] INTEGER NOT NULL DEFAULT 0,
 [IsBatch] INTEGER NOT NULL DEFAULT 0,
 [Message] TEXT NULL,
 [ProviderMessageId] TEXT NULL,
 [CreatedAt] TEXT NOT NULL,
 [CreatedBy] TEXT NULL
);
CREATE INDEX IF NOT EXISTS [IX_ShopCommissionNotifyLogs_PaymentId] ON [ShopCommissionNotifyLogs] ([PaymentId]);
CREATE INDEX IF NOT EXISTS [IX_ShopCommissionNotifyLogs_CompanyId_CreatedAt] ON [ShopCommissionNotifyLogs] ([CompanyId], [CreatedAt]);";

    public static async Task EnsureAsync(AppDbContext db)
    {
        if (!db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(SqlServer);
            return;
        }
        await db.Database.ExecuteSqlRawAsync(SqliteTable);
    }
}
