using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

// ============================================================
//  خودتعمیرِ اسکیمای تنظیمات برنامه — نسخه ۱
//  • Migrate (SQL Server) و EnsureCreated (SQLite) ستون‌های تازه را به
//    دیتابیس‌های قدیمی اضافه نمی‌کنند؛ مثل WorkOrderSchemaV1 اینجا
//    ستون‌های جدید را به‌صورت ایمن و idempotent می‌سازیم.
//  • AppSettings.NotifyBannerMs: مدت نمایش اعلان زندهٔ بالای صفحه (ms) — پیش‌فرض ۲ دقیقه
//  • AppSettings.NotifyToastMs:  مدت نمایش پیام کوتاه/توست (ms) — پیش‌فرض ۲۰ ثانیه
//    (مدیر سامانه این‌ها را از صفحهٔ «تنظیمات» تعیین می‌کند؛ سراسری برای همهٔ کاربران)
//  • AppSettings.Kavenegar*: کلید/خط/سوئیچ سامانهٔ پیامکی — در دیتابیس می‌مانند تا با
//    هر publish پاک نشوند. افزودن ستون‌ها داده‌ای را تغییر نمی‌دهد؛ تا وقتی کلید خالی
//    باشد رفتار قبلی (خواندن از appsettings.json) دست‌نخورده است.
// ============================================================
public static class AppSettingsSchemaV1
{
    public static Task EnsureAsync(AppDbContext db) =>
        db.Database.IsSqlite() ? EnsureSqliteAsync(db) : EnsureSqlServerAsync(db);

    // ==================== SQL Server ====================
    private static async Task EnsureSqlServerAsync(AppDbContext db)
    {
        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AppSettings', N'ProformaValidityDays') IS NULL
    ALTER TABLE dbo.AppSettings ADD ProformaValidityDays int NOT NULL DEFAULT(7);");
        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AppSettings', N'NotifyBannerMs') IS NULL
    ALTER TABLE dbo.AppSettings ADD NotifyBannerMs int NOT NULL DEFAULT(120000);");

        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AppSettings', N'NotifyToastMs') IS NULL
    ALTER TABLE dbo.AppSettings ADD NotifyToastMs int NOT NULL DEFAULT(20000);");

        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AppSettings', N'KavenegarApiKey') IS NULL
    ALTER TABLE dbo.AppSettings ADD KavenegarApiKey nvarchar(200) NULL;");

        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AppSettings', N'KavenegarSender') IS NULL
    ALTER TABLE dbo.AppSettings ADD KavenegarSender nvarchar(30) NULL;");

        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AppSettings', N'KavenegarSdkSendEnabled') IS NULL
    ALTER TABLE dbo.AppSettings ADD KavenegarSdkSendEnabled bit NOT NULL DEFAULT(0);");

        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AppSettings', N'DollarApiUrl') IS NULL
    ALTER TABLE dbo.AppSettings ADD DollarApiUrl nvarchar(300) NULL;");

        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.AppSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AppSettings', N'DollarAutoRefreshHours') IS NULL
    ALTER TABLE dbo.AppSettings ADD DollarAutoRefreshHours int NOT NULL DEFAULT(12);");
    }

    // ==================== SQLite ====================
    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        if (!await ColumnExistsAsync(db, "AppSettings", "ProformaValidityDays"))
            await SafeAsync(db, "ALTER TABLE AppSettings ADD COLUMN ProformaValidityDays INTEGER NOT NULL DEFAULT 7;");
        if (!await ColumnExistsAsync(db, "AppSettings", "NotifyBannerMs"))
            await SafeAsync(db, "ALTER TABLE AppSettings ADD COLUMN NotifyBannerMs INTEGER NOT NULL DEFAULT 120000;");

        if (!await ColumnExistsAsync(db, "AppSettings", "NotifyToastMs"))
            await SafeAsync(db, "ALTER TABLE AppSettings ADD COLUMN NotifyToastMs INTEGER NOT NULL DEFAULT 20000;");

        if (!await ColumnExistsAsync(db, "AppSettings", "KavenegarApiKey"))
            await SafeAsync(db, "ALTER TABLE AppSettings ADD COLUMN KavenegarApiKey TEXT NULL;");

        if (!await ColumnExistsAsync(db, "AppSettings", "KavenegarSender"))
            await SafeAsync(db, "ALTER TABLE AppSettings ADD COLUMN KavenegarSender TEXT NULL;");

        if (!await ColumnExistsAsync(db, "AppSettings", "KavenegarSdkSendEnabled"))
            await SafeAsync(db, "ALTER TABLE AppSettings ADD COLUMN KavenegarSdkSendEnabled INTEGER NOT NULL DEFAULT 0;");

        if (!await ColumnExistsAsync(db, "AppSettings", "DollarApiUrl"))
            await SafeAsync(db, "ALTER TABLE AppSettings ADD COLUMN DollarApiUrl TEXT NULL;");

        if (!await ColumnExistsAsync(db, "AppSettings", "DollarAutoRefreshHours"))
            await SafeAsync(db, "ALTER TABLE AppSettings ADD COLUMN DollarAutoRefreshHours INTEGER NOT NULL DEFAULT 12;");
    }

    private static async Task<bool> ColumnExistsAsync(AppDbContext db, string table, string column)
    {
        try
        {
            var conn = db.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name='{column}'";
            return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
        }
        catch { return false; /* جدول هنوز ساخته نشده — EnsureCreated آن را با ستون جدید می‌سازد */ }
    }

    private static async Task SafeAsync(AppDbContext db, string sql)
    {
        try { await db.Database.ExecuteSqlRawAsync(sql); }
        catch (Exception ex)
        {
            var m = ex.Message ?? "";
            if (!m.Contains("duplicate", StringComparison.OrdinalIgnoreCase) &&
                !m.Contains("already exists", StringComparison.OrdinalIgnoreCase))
                Console.WriteLine($"[DB] AppSettingsSchemaV1: {m}");
        }
    }
}
