using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>جداول پیش‌نویس‌های ضایعات؛ مستقل از گردش‌های قطعی انبار.</summary>
public static class ScrapDraftSchemaV1
{
    public static async Task EnsureAsync(AppDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(@"CREATE TABLE IF NOT EXISTS [ScrapDrafts] (
                [Id] INTEGER NOT NULL CONSTRAINT [PK_ScrapDrafts] PRIMARY KEY AUTOINCREMENT,
                [CompanyId] INTEGER NULL, [WarehouseId] INTEGER NOT NULL, [Date] TEXT NOT NULL,
                [Description] TEXT NULL, [CreatedAt] TEXT NOT NULL, [Version] TEXT NOT NULL,
                [PostedTransactionId] INTEGER NULL, [ConfirmationId] TEXT NULL);");
            await db.Database.ExecuteSqlRawAsync(@"CREATE TABLE IF NOT EXISTS [ScrapDraftLines] (
                [Id] INTEGER NOT NULL CONSTRAINT [PK_ScrapDraftLines] PRIMARY KEY AUTOINCREMENT,
                [CompanyId] INTEGER NULL, [ScrapDraftId] INTEGER NOT NULL, [ProductId] INTEGER NOT NULL,
                [Quantity] TEXT NOT NULL, [ReasonId] INTEGER NOT NULL,
                CONSTRAINT [FK_ScrapDraftLines_ScrapDrafts_ScrapDraftId] FOREIGN KEY ([ScrapDraftId])
                    REFERENCES [ScrapDrafts] ([Id]) ON DELETE CASCADE);");
            await db.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS [IX_ScrapDraftLines_ScrapDraftId]
                ON [ScrapDraftLines] ([ScrapDraftId]);");
        }
        else
        {
            await db.Database.ExecuteSqlRawAsync(@"IF OBJECT_ID(N'[dbo].[ScrapDrafts]', N'U') IS NULL
                CREATE TABLE [dbo].[ScrapDrafts] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ScrapDrafts] PRIMARY KEY,
                    [CompanyId] int NULL, [WarehouseId] int NOT NULL, [Date] datetime2 NOT NULL,
                    [Description] nvarchar(300) NULL, [CreatedAt] datetime2 NOT NULL, [Version] nvarchar(32) NOT NULL,
                    [PostedTransactionId] int NULL, [ConfirmationId] uniqueidentifier NULL);");
            await db.Database.ExecuteSqlRawAsync(@"IF OBJECT_ID(N'[dbo].[ScrapDraftLines]', N'U') IS NULL
                CREATE TABLE [dbo].[ScrapDraftLines] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ScrapDraftLines] PRIMARY KEY,
                    [CompanyId] int NULL, [ScrapDraftId] int NOT NULL, [ProductId] int NOT NULL,
                    [Quantity] decimal(18,2) NOT NULL, [ReasonId] int NOT NULL,
                    CONSTRAINT [FK_ScrapDraftLines_ScrapDrafts_ScrapDraftId] FOREIGN KEY ([ScrapDraftId])
                        REFERENCES [dbo].[ScrapDrafts] ([Id]) ON DELETE CASCADE);");
            await db.Database.ExecuteSqlRawAsync(@"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ScrapDraftLines_ScrapDraftId' AND object_id = OBJECT_ID(N'[dbo].[ScrapDraftLines]'))
                CREATE INDEX [IX_ScrapDraftLines_ScrapDraftId] ON [dbo].[ScrapDraftLines] ([ScrapDraftId]);");
        }
    }
}
