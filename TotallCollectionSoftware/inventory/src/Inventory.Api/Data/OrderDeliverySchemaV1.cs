using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// ستون‌های «تحویل فاکتور» روی جدول <c>Transactions</c>:
/// <c>Delivered</c>، <c>DeliveredAt</c>، <c>DeliveryReceiverName</c>، <c>DeliveryNote</c> و چهار ستون
/// امضای الکترونیکی مشتری. این قابلیت به پذیرش تعمیر وابسته نیست و برای همهٔ اسناد خرید/فروش
/// کار می‌کند؛ فقط وضعیت نمایشی و امضاست و هیچ قاعدهٔ مالی را تغییر نمی‌دهد.
/// <para>
/// هنگام افزودن ستون، همهٔ اسناد موجود به‌صورت «تحویل‌شده» علامت می‌خورند، چون در عمل تحویل
/// داده شده‌اند؛ زمان و امضای تحویل برای آن‌ها خالی می‌ماند (تنها اسنادی که بعداً تحویل
/// گرفته شوند زمان و امضا دارند). همچنین <c>Delivered</c> برای اسناد ابطال‌شده هرگز برقرار
/// نیست — ابطال در محل نمایش تعیین می‌شود و در دیتابیس بازنویسی نمی‌شود.
/// </para>
/// </summary>
public static class OrderDeliverySchemaV1
{
    public const string SqlServer = @"
IF OBJECT_ID(N'dbo.Transactions', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.Transactions', N'Delivered') IS NULL
        ALTER TABLE [dbo].[Transactions] ADD [Delivered] bit NOT NULL CONSTRAINT [DF_Transactions_Delivered] DEFAULT(1);
    IF COL_LENGTH(N'dbo.Transactions', N'DeliveredAt') IS NULL
        ALTER TABLE [dbo].[Transactions] ADD [DeliveredAt] datetime2 NULL;
    IF COL_LENGTH(N'dbo.Transactions', N'DeliveryReceiverName') IS NULL
        ALTER TABLE [dbo].[Transactions] ADD [DeliveryReceiverName] nvarchar(200) NULL;
    IF COL_LENGTH(N'dbo.Transactions', N'DeliveryNote') IS NULL
        ALTER TABLE [dbo].[Transactions] ADD [DeliveryNote] nvarchar(500) NULL;
    IF COL_LENGTH(N'dbo.Transactions', N'DeliverySignatureDataUrl') IS NULL
        ALTER TABLE [dbo].[Transactions] ADD [DeliverySignatureDataUrl] nvarchar(max) NULL;
    IF COL_LENGTH(N'dbo.Transactions', N'DeliverySignatureSignerName') IS NULL
        ALTER TABLE [dbo].[Transactions] ADD [DeliverySignatureSignerName] nvarchar(200) NULL;
    IF COL_LENGTH(N'dbo.Transactions', N'DeliverySignatureDeviceSummary') IS NULL
        ALTER TABLE [dbo].[Transactions] ADD [DeliverySignatureDeviceSummary] nvarchar(max) NULL;
    IF COL_LENGTH(N'dbo.Transactions', N'DeliverySignatureSignedAt') IS NULL
        ALTER TABLE [dbo].[Transactions] ADD [DeliverySignatureSignedAt] datetime2 NULL;
END;";

    public static async Task EnsureAsync(AppDbContext db)
    {
        try
        {
            if (!db.Database.IsSqlite()) { await db.Database.ExecuteSqlRawAsync(SqlServer); return; }
            await EnsureSqliteAsync(db);
        }
        catch (Exception ex)
        {
            // نباید استارتاپ را متوقف کند؛ در صورت خطا فقط هشدار می‌دهیم.
            Console.WriteLine($"[DB] OrderDeliverySchemaV1 خطا: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close) await connection.OpenAsync();
        try
        {
            var columns = new List<string>();
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA table_info([Transactions]);";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync()) columns.Add(reader.GetString(1));
            }
            if (columns.Count == 0) return;

            // ستون‌های جدید به‌ترتیب اضافه می‌شوند؛ پرش به ستون موجود بی‌ضرر است.
            await EnsureSqliteColumnAsync(db, columns, "Delivered", "INTEGER NOT NULL DEFAULT 1");
            await EnsureSqliteColumnAsync(db, columns, "DeliveredAt", "TEXT NULL");
            await EnsureSqliteColumnAsync(db, columns, "DeliveryReceiverName", "TEXT NULL");
            await EnsureSqliteColumnAsync(db, columns, "DeliveryNote", "TEXT NULL");
            await EnsureSqliteColumnAsync(db, columns, "DeliverySignatureDataUrl", "TEXT NULL");
            await EnsureSqliteColumnAsync(db, columns, "DeliverySignatureSignerName", "TEXT NULL");
            await EnsureSqliteColumnAsync(db, columns, "DeliverySignatureDeviceSummary", "TEXT NULL");
            await EnsureSqliteColumnAsync(db, columns, "DeliverySignatureSignedAt", "TEXT NULL");
        }
        finally { if (close) await connection.CloseAsync(); }
    }

    private static async Task EnsureSqliteColumnAsync(AppDbContext db, List<string> existing, string name, string definition)
    {
        if (existing.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
        await db.Database.ExecuteSqlRawAsync($"ALTER TABLE [Transactions] ADD COLUMN [{name}] {definition};");
        existing.Add(name);
    }
}
