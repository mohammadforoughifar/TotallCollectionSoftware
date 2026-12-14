using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

// ============================================================
//  خودتعمیرِ اسکیمای «ماتریس آیزنهاور» دستور کار — نسخهٔ ۱
//  • جدول WorkOrderMatrixPlacements: چیدمان شخصی هر کاربر (خانهٔ ۱..۴) برای هر دستور کار.
//  • دیتابیس‌های قدیمی با EnsureCreated/Migrate این جدول را نمی‌گیرند؛ اینجا
//    به‌صورت idempotent برای SQLite و SQL Server ساخته می‌شود.
// ============================================================
public static class WorkOrderMatrixSchemaV1
{
    public static Task EnsureAsync(AppDbContext db) =>
        db.Database.IsSqlite() ? EnsureSqliteAsync(db) : EnsureSqlServerAsync(db);

    // ==================== SQL Server ====================
    private static async Task EnsureSqlServerAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync(@"
IF OBJECT_ID(N'dbo.WorkOrderMatrixPlacements', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[WorkOrderMatrixPlacements](
        [Id] int NOT NULL IDENTITY(1,1) PRIMARY KEY,
        [OrderId] int NOT NULL,
        [UserId] int NOT NULL,
        [Quadrant] int NOT NULL,
        [UpdatedAt] datetime2 NOT NULL DEFAULT(SYSDATETIME())
    );
END");

        await db.Database.ExecuteSqlRawAsync(@"
IF OBJECT_ID(N'dbo.WorkOrderMatrixPlacements', N'U') IS NOT NULL
AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_WorkOrderMatrixPlacements_OrderId_UserId' AND object_id = OBJECT_ID(N'dbo.WorkOrderMatrixPlacements'))
    CREATE UNIQUE INDEX [IX_WorkOrderMatrixPlacements_OrderId_UserId] ON [dbo].[WorkOrderMatrixPlacements] ([OrderId], [UserId]);");

        await db.Database.ExecuteSqlRawAsync(@"
IF OBJECT_ID(N'dbo.WorkOrderMatrixPlacements', N'U') IS NOT NULL
AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_WorkOrderMatrixPlacements_UserId' AND object_id = OBJECT_ID(N'dbo.WorkOrderMatrixPlacements'))
    CREATE INDEX [IX_WorkOrderMatrixPlacements_UserId] ON [dbo].[WorkOrderMatrixPlacements] ([UserId]);");
    }

    // ==================== SQLite ====================
    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync(@"
CREATE TABLE IF NOT EXISTS WorkOrderMatrixPlacements (
    Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
    OrderId INTEGER NOT NULL,
    UserId INTEGER NOT NULL,
    Quadrant INTEGER NOT NULL,
    UpdatedAt TEXT NOT NULL
);");
        await db.Database.ExecuteSqlRawAsync(
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_WorkOrderMatrixPlacements_OrderId_UserId ON WorkOrderMatrixPlacements (OrderId, UserId);");
        await db.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS IX_WorkOrderMatrixPlacements_UserId ON WorkOrderMatrixPlacements (UserId);");
    }
}
