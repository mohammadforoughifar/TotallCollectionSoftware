using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>جدول علت‌های ضایعات برای پایگاه‌های موجود، بدون دست‌کاری اسناد قبلی.</summary>
public static class ScrapReasonSchemaV1
{
    public static async Task EnsureAsync(AppDbContext db)
    {
        if (db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(@"CREATE TABLE IF NOT EXISTS [ScrapReasons] (
                [Id] INTEGER NOT NULL CONSTRAINT [PK_ScrapReasons] PRIMARY KEY AUTOINCREMENT,
                [CompanyId] INTEGER NULL, [Name] TEXT NOT NULL);");
            await db.Database.ExecuteSqlRawAsync(@"CREATE UNIQUE INDEX IF NOT EXISTS [IX_ScrapReasons_CompanyId_Name]
                ON [ScrapReasons] ([CompanyId], [Name]);");
        }
        else
        {
            await db.Database.ExecuteSqlRawAsync(@"IF OBJECT_ID(N'[dbo].[ScrapReasons]', N'U') IS NULL
                CREATE TABLE [dbo].[ScrapReasons] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ScrapReasons] PRIMARY KEY,
                    [CompanyId] int NULL, [Name] nvarchar(120) NOT NULL);
                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ScrapReasons_CompanyId_Name' AND object_id = OBJECT_ID(N'[dbo].[ScrapReasons]'))
                    CREATE UNIQUE INDEX [IX_ScrapReasons_CompanyId_Name] ON [dbo].[ScrapReasons] ([CompanyId], [Name]) WHERE [CompanyId] IS NOT NULL;");
        }
    }
}
