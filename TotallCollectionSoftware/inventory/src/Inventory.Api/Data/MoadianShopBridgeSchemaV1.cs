using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// خودتعمیرِ اسکیمای «پل فروشگاهی ← مؤدیان» (فاز ۱).
/// <para>
/// جدول صف ارسال (<c>MoadianOutbox</c>)، تنظیمات هر شرکت (<c>MoadianSettings</c>) و دو ستون
/// وضعیت روی خود سند فروشگاهی. مثل بقیهٔ <c>*SchemaV1</c> ها idempotent است: روی دیتابیس تازه
/// هیچ کاری نمی‌کند و روی دیتابیس موجود فقط چیزهای نبوده را اضافه می‌کند.
/// </para>
/// </summary>
public static class MoadianShopBridgeSchemaV1
{
    public static Task EnsureAsync(AppDbContext db) =>
        db.Database.IsSqlite() ? EnsureSqliteAsync(db) : EnsureSqlServerAsync(db);

    // ==================== SQL Server ====================
    private static async Task EnsureSqlServerAsync(AppDbContext db)
    {
        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.MoadianSettings', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MoadianSettings](
        [Id] int NOT NULL IDENTITY(1,1) CONSTRAINT PK_MoadianSettings PRIMARY KEY,
        [CompanyId] int NULL,
        [Enabled] bit NOT NULL CONSTRAINT DF_MoadianSettings_Enabled DEFAULT(1),
        [CutoverDate] datetime2 NULL,
        [DefaultMode] nvarchar(16) NOT NULL CONSTRAINT DF_MoadianSettings_Mode DEFAULT('PerInvoice'),
        [InvoicePattern] int NOT NULL CONSTRAINT DF_MoadianSettings_Pattern DEFAULT(1),
        [AggregatePattern] int NULL,
        [GenericServiceCode] nvarchar(20) NULL,
        [BatchCloseHour] int NOT NULL CONSTRAINT DF_MoadianSettings_BatchHour DEFAULT(23),
        [UpdatedAt] datetime2 NOT NULL CONSTRAINT DF_MoadianSettings_Updated DEFAULT(GETDATE())
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.MoadianSettings') AND [name]=N'UX_MoadianSettings_Company')
    EXEC(N'CREATE UNIQUE INDEX [UX_MoadianSettings_Company] ON [dbo].[MoadianSettings]([CompanyId]) WHERE [CompanyId] IS NOT NULL;');
");

        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.MoadianOutbox', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MoadianOutbox](
        [Id] bigint NOT NULL IDENTITY(1,1) CONSTRAINT PK_MoadianOutbox PRIMARY KEY,
        [CompanyId] int NULL,
        [CpInfoId] int NULL,
        [SourceType] nvarchar(24) NOT NULL,
        [SourceId] int NOT NULL,
        [Operation] nvarchar(16) NOT NULL,
        [SubmissionMode] nvarchar(16) NOT NULL CONSTRAINT DF_MoadianOutbox_Mode DEFAULT('PerInvoice'),
        [Status] nvarchar(24) NOT NULL CONSTRAINT DF_MoadianOutbox_Status DEFAULT('Pending'),
        [Attempts] int NOT NULL CONSTRAINT DF_MoadianOutbox_Attempts DEFAULT(0),
        [NextAttemptAt] datetime2 NULL,
        [LastError] nvarchar(1000) NULL,
        [ReferenceId] nvarchar(64) NULL,
        [TaxId] nvarchar(32) NULL,
        [MoadianInvoiceId] int NULL,
        [UsedGenericServiceCode] bit NOT NULL CONSTRAINT DF_MoadianOutbox_Generic DEFAULT(0),
        [CreatedAt] datetime2 NOT NULL CONSTRAINT DF_MoadianOutbox_Created DEFAULT(GETDATE()),
        [SentAt] datetime2 NULL
    );
END;
-- یک سند فروشگاهی، یک رکورد برای هر نوع عملیات: جلوی سند تکراری در مؤدیان را می‌گیرد.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.MoadianOutbox') AND [name]=N'UX_MoadianOutbox_Source')
    EXEC(N'CREATE UNIQUE INDEX [UX_MoadianOutbox_Source] ON [dbo].[MoadianOutbox]([SourceType],[SourceId],[Operation]);');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.MoadianOutbox') AND [name]=N'IX_MoadianOutbox_Queue')
    EXEC(N'CREATE INDEX [IX_MoadianOutbox_Queue] ON [dbo].[MoadianOutbox]([Status],[NextAttemptAt]) INCLUDE([CompanyId],[CreatedAt]);');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [object_id]=OBJECT_ID(N'dbo.MoadianOutbox') AND [name]=N'IX_MoadianOutbox_Company')
    EXEC(N'CREATE INDEX [IX_MoadianOutbox_Company] ON [dbo].[MoadianOutbox]([CompanyId],[Status]);');
IF OBJECT_ID(N'dbo.MoadianOutbox', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.MoadianOutbox', N'MoadianInvoiceId') IS NULL
    ALTER TABLE dbo.MoadianOutbox ADD MoadianInvoiceId int NULL;
");

        // اگر جدول از قبل وجود داشته باشد ولی شکل دیگری داشته باشد (مثلاً نسخهٔ طراحی قدیمی
        // مؤدیان)، ستون‌های پایه هم تکمیل می‌شوند تا «Invalid column name» رخ ندهد.
        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.MoadianSettings', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.MoadianSettings', N'CompanyId') IS NULL
        ALTER TABLE dbo.MoadianSettings ADD [CompanyId] int NULL;
    IF COL_LENGTH(N'dbo.MoadianSettings', N'Enabled') IS NULL
        ALTER TABLE dbo.MoadianSettings ADD [Enabled] bit NOT NULL CONSTRAINT DF_MoadianSettings_Enabled DEFAULT(1);
    IF COL_LENGTH(N'dbo.MoadianSettings', N'CutoverDate') IS NULL
        ALTER TABLE dbo.MoadianSettings ADD [CutoverDate] datetime2 NULL;
    IF COL_LENGTH(N'dbo.MoadianSettings', N'DefaultMode') IS NULL
        ALTER TABLE dbo.MoadianSettings ADD [DefaultMode] nvarchar(16) NOT NULL CONSTRAINT DF_MoadianSettings_Mode DEFAULT('PerInvoice');
    IF COL_LENGTH(N'dbo.MoadianSettings', N'InvoicePattern') IS NULL
        ALTER TABLE dbo.MoadianSettings ADD [InvoicePattern] int NOT NULL CONSTRAINT DF_MoadianSettings_Pattern DEFAULT(1);
    IF COL_LENGTH(N'dbo.MoadianSettings', N'AggregatePattern') IS NULL
        ALTER TABLE dbo.MoadianSettings ADD [AggregatePattern] int NULL;
    IF COL_LENGTH(N'dbo.MoadianSettings', N'GenericServiceCode') IS NULL
        ALTER TABLE dbo.MoadianSettings ADD [GenericServiceCode] nvarchar(20) NULL;
    IF COL_LENGTH(N'dbo.MoadianSettings', N'BatchCloseHour') IS NULL
        ALTER TABLE dbo.MoadianSettings ADD [BatchCloseHour] int NOT NULL CONSTRAINT DF_MoadianSettings_BatchHour DEFAULT(23);
    IF COL_LENGTH(N'dbo.MoadianSettings', N'UpdatedAt') IS NULL
        ALTER TABLE dbo.MoadianSettings ADD [UpdatedAt] datetime2 NOT NULL CONSTRAINT DF_MoadianSettings_Updated DEFAULT(GETDATE());
END;");

        // ستون‌های وضعیت روی خود سند فروشگاهی — تا فهرست فاکتورها بدون join نشان بدهد.
        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.Transactions', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.Transactions', N'MoadianStatus') IS NULL
    ALTER TABLE dbo.Transactions ADD MoadianStatus nvarchar(24) NULL;
IF OBJECT_ID(N'dbo.Transactions', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.Transactions', N'MoadianInvoiceId') IS NULL
    ALTER TABLE dbo.Transactions ADD MoadianInvoiceId int NULL;");
    }

    // ==================== SQLite ====================
    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        await SafeAsync(db, @"
CREATE TABLE IF NOT EXISTS MoadianSettings (
    Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
    CompanyId INTEGER NULL,
    Enabled INTEGER NOT NULL DEFAULT(1),
    CutoverDate TEXT NULL,
    DefaultMode TEXT NOT NULL DEFAULT('PerInvoice'),
    InvoicePattern INTEGER NOT NULL DEFAULT(1),
    AggregatePattern INTEGER NULL,
    GenericServiceCode TEXT NULL,
    BatchCloseHour INTEGER NOT NULL DEFAULT(23),
    UpdatedAt TEXT NOT NULL DEFAULT (datetime('now'))
);");
        await SafeAsync(db, "CREATE UNIQUE INDEX IF NOT EXISTS UX_MoadianSettings_Company ON MoadianSettings (CompanyId);");

        // همان تکمیل ستون‌های پایه برای دیتابیس‌های SQLite با جدول هم‌نامِ قدیمی.
        foreach (var (name, ddl) in new[]
        {
            ("CompanyId", "ALTER TABLE MoadianSettings ADD COLUMN CompanyId INTEGER NULL;"),
            ("Enabled", "ALTER TABLE MoadianSettings ADD COLUMN Enabled INTEGER NOT NULL DEFAULT(1);"),
            ("CutoverDate", "ALTER TABLE MoadianSettings ADD COLUMN CutoverDate TEXT NULL;"),
            ("DefaultMode", "ALTER TABLE MoadianSettings ADD COLUMN DefaultMode TEXT NOT NULL DEFAULT('PerInvoice');"),
            ("InvoicePattern", "ALTER TABLE MoadianSettings ADD COLUMN InvoicePattern INTEGER NOT NULL DEFAULT(1);"),
            ("AggregatePattern", "ALTER TABLE MoadianSettings ADD COLUMN AggregatePattern INTEGER NULL;"),
            ("GenericServiceCode", "ALTER TABLE MoadianSettings ADD COLUMN GenericServiceCode TEXT NULL;"),
            ("BatchCloseHour", "ALTER TABLE MoadianSettings ADD COLUMN BatchCloseHour INTEGER NOT NULL DEFAULT(23);"),
            ("UpdatedAt", "ALTER TABLE MoadianSettings ADD COLUMN UpdatedAt TEXT NOT NULL DEFAULT (datetime('now'));")
        })
            if (!await ColumnExistsAsync(db, "MoadianSettings", name))
                await SafeAsync(db, ddl);

        await SafeAsync(db, @"
CREATE TABLE IF NOT EXISTS MoadianOutbox (
    Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
    CompanyId INTEGER NULL,
    CpInfoId INTEGER NULL,
    SourceType TEXT NOT NULL,
    SourceId INTEGER NOT NULL,
    Operation TEXT NOT NULL,
    SubmissionMode TEXT NOT NULL DEFAULT('PerInvoice'),
    Status TEXT NOT NULL DEFAULT('Pending'),
    Attempts INTEGER NOT NULL DEFAULT(0),
    NextAttemptAt TEXT NULL,
    LastError TEXT NULL,
    ReferenceId TEXT NULL,
    TaxId TEXT NULL,
    MoadianInvoiceId INTEGER NULL,
    UsedGenericServiceCode INTEGER NOT NULL DEFAULT(0),
    CreatedAt TEXT NOT NULL DEFAULT (datetime('now')),
    SentAt TEXT NULL
);");
        await SafeAsync(db, "CREATE UNIQUE INDEX IF NOT EXISTS UX_MoadianOutbox_Source ON MoadianOutbox (SourceType, SourceId, Operation);");
        await SafeAsync(db, "CREATE INDEX IF NOT EXISTS IX_MoadianOutbox_Queue ON MoadianOutbox (Status, NextAttemptAt);");
        await SafeAsync(db, "CREATE INDEX IF NOT EXISTS IX_MoadianOutbox_Company ON MoadianOutbox (CompanyId, Status);");

        if (!await ColumnExistsAsync(db, "MoadianOutbox", "MoadianInvoiceId"))
            await SafeAsync(db, "ALTER TABLE MoadianOutbox ADD COLUMN MoadianInvoiceId INTEGER NULL;");
        if (!await ColumnExistsAsync(db, "Transactions", "MoadianStatus"))
            await SafeAsync(db, "ALTER TABLE Transactions ADD COLUMN MoadianStatus TEXT NULL;");
        if (!await ColumnExistsAsync(db, "Transactions", "MoadianInvoiceId"))
            await SafeAsync(db, "ALTER TABLE Transactions ADD COLUMN MoadianInvoiceId INTEGER NULL;");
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
        catch { return false; }
    }

    private static async Task SafeAsync(AppDbContext db, string sql)
    {
        try { await db.Database.ExecuteSqlRawAsync(sql); }
        catch (Exception ex)
        {
            var m = ex.Message ?? "";
            if (!m.Contains("already exists", StringComparison.OrdinalIgnoreCase) &&
                !m.Contains("duplicate", StringComparison.OrdinalIgnoreCase))
                Console.WriteLine($"[DB] MoadianShopBridgeSchemaV1: {m}");
        }
    }
}
