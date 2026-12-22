using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

// ============================================================
//  فهرست شخصی «سازمان‌های مقصد» در فرم نامه صادره — نسخه ۱
//  EnsureCreated/Migrate جدول را به دیتابیس‌های موجود اضافه نمی‌کند؛ مثل سایر
//  اسکیماهای پروژه، این‌جا برای SQL Server و SQLite به‌صورت idempotent ساخته می‌شود.
// ============================================================
public static class OutgoingReceiverOrgSchemaV1
{
    public static async Task EnsureAsync(AppDbContext db)
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync(db.Database.IsSqlite() ? SqliteTable : SqlServerTable);
            await db.Database.ExecuteSqlRawAsync(db.Database.IsSqlite() ? SqliteIndex : SqlServerIndex);
        }
        catch (Exception ex)
        {
            // نبودِ این فهرست فقط پیشنهادها را از کار می‌اندازد؛ نباید جلوی بالا آمدن برنامه را بگیرد
            Console.WriteLine($"[DB] هشدار OutgoingReceiverOrgSchemaV1: {ex.Message}");
        }
    }

    // ==================== SQL Server ====================
    private const string SqlServerTable = @"
IF OBJECT_ID(N'dbo.OutgoingReceiverOrgs', N'U') IS NULL
    CREATE TABLE [dbo].[OutgoingReceiverOrgs](
        [Id] int NOT NULL IDENTITY(1,1) CONSTRAINT [PK_OutgoingReceiverOrgs] PRIMARY KEY,
        [UserId] int NOT NULL,
        [Title] nvarchar(250) NOT NULL
    );";

    private const string SqlServerIndex = @"
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OutgoingReceiverOrgs_UserId_Title' AND object_id = OBJECT_ID(N'dbo.OutgoingReceiverOrgs'))
    CREATE UNIQUE INDEX [IX_OutgoingReceiverOrgs_UserId_Title] ON [dbo].[OutgoingReceiverOrgs] ([UserId], [Title]);";

    // ==================== SQLite ====================
    private const string SqliteTable = @"
CREATE TABLE IF NOT EXISTS OutgoingReceiverOrgs (
    Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
    UserId INTEGER NOT NULL,
    Title TEXT NOT NULL
);";

    private const string SqliteIndex =
        "CREATE UNIQUE INDEX IF NOT EXISTS IX_OutgoingReceiverOrgs_UserId_Title ON OutgoingReceiverOrgs (UserId, Title);";
}
