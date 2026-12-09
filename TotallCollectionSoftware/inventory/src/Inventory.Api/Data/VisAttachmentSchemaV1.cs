using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// خودتعمیر اسکیمای مشترک پیوست‌ها برای «عکس چک سفارش ویزیتور» — نسخه ۱.
/// <para>
/// ستون‌های تازه روی جدول عمومی <c>AppAttachments</c> اضافه می‌شوند: دسته (چک/عمومی)،
/// شرکت، تصمیم مالی و اندازه/زمان تغییر. همهٔ ستون‌ها nullable یا با پیش‌فرض‌اند، پس
/// روی دیتابیس موجود فقط «افزودنی» است و به رکوردهای قبلی کاری ندارد.
/// </para>
/// </summary>
public static class VisAttachmentSchemaV1
{
    private static readonly (string Column, string SqlServerType, string SqliteType)[] Columns =
    {
        ("Category", "nvarchar(40) NULL", "TEXT NULL"),
        ("CompanyId", "int NULL", "INTEGER NULL"),
        ("FinancialStatus", "int NOT NULL CONSTRAINT [DF_AppAttachments_FinancialStatus] DEFAULT(0)", "INTEGER NOT NULL DEFAULT 0"),
        ("FinancialDecidedAt", "datetime2 NULL", "TEXT NULL"),
        ("FinancialDecidedBy", "nvarchar(150) NULL", "TEXT NULL"),
        ("FinancialNote", "nvarchar(500) NULL", "TEXT NULL"),
        ("UpdatedAt", "datetime2 NULL", "TEXT NULL"),
        ("Size", "bigint NULL", "INTEGER NULL")
    };

    public static readonly string SqlServer = string.Join("\n", Columns.Select(c => $@"
IF OBJECT_ID(N'dbo.AppAttachments', N'U') IS NOT NULL AND COL_LENGTH('dbo.AppAttachments','{c.Column}') IS NULL
    ALTER TABLE [dbo].[AppAttachments] ADD [{c.Column}] {c.SqlServerType};"));

    public static async Task EnsureAsync(AppDbContext db)
    {
        if (!await TableExistsAsync(db, "AppAttachments")) return;

        if (db.Database.IsSqlite())
        {
            foreach (var (column, _, sqliteType) in Columns)
            {
                if (await SqliteHasColumnAsync(db, "AppAttachments", column)) continue;
                await SafeAsync(db, $"ALTER TABLE AppAttachments ADD COLUMN {column} {sqliteType};");
            }
            return;
        }

        await SafeAsync(db, SqlServer);
        await RelaxSizeIfNotNullAsync(db);
    }

    // ==================== ترمیم ستون Size ====================

    /// <summary>
    /// در برخی نصب‌های قدیمی‌تر، ستون <c>AppAttachments.Size</c> به‌صورت NOT NULL ساخته شده
    /// (یا با پیش‌فرض نامناسب)؛ در حالی که موجودیت EF آن را <c>long?</c> (nullable) می‌بیند و
    /// برخی مسیرهای ثبت پیوست مقداری برای آن نمی‌فرستادند:
    ///   «Cannot insert the value NULL into column 'Size' … INSERT fails»
    /// این متد ستون را nullable می‌کند و پیش‌فرض ۰ می‌گذارد تا هم رکوردهای قدیمی سالم بمانند
    /// و هم ثبت پیوست در هیچ مسیری (نامه وارده/داخلی/صادره، دستور کار، آرشیو و…) شکست نخورد.
    /// idempotent است.
    /// </summary>
    private static async Task RelaxSizeIfNotNullAsync(AppDbContext db)
    {
        await SafeAsync(db, @"
IF OBJECT_ID(N'dbo.AppAttachments', N'U') IS NOT NULL
BEGIN
    -- پیش‌فرض برای INSERTهایی که Size نمی‌فرستند
    IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc
                    JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
                    WHERE dc.parent_object_id = OBJECT_ID(N'dbo.AppAttachments') AND c.name = N'Size')
        ALTER TABLE [dbo].[AppAttachments] ADD CONSTRAINT [DF_AppAttachments_Size] DEFAULT(0) FOR [Size];

    -- ستون NOT NULL قدیمی → nullable (بدون حدس‌زدن مقدار، فقط ALTER ستون)
    IF EXISTS (SELECT 1 FROM sys.columns
                WHERE object_id = OBJECT_ID(N'dbo.AppAttachments') AND name = N'Size' AND is_nullable = 0)
        ALTER TABLE [dbo].[AppAttachments] ALTER COLUMN [Size] bigint NULL;
END;");
    }

    private static async Task<bool> TableExistsAsync(AppDbContext db, string table)
    {
        try
        {
            var conn = db.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = db.Database.IsSqlite()
                ? $"SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='{table}';"
                : $"SELECT COUNT(*) FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name='dbo' AND t.name='{table}';";
            return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> SqliteHasColumnAsync(AppDbContext db, string table, string column)
    {
        try
        {
            var conn = db.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name='{column}';";
            return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
        }
        catch
        {
            return true;
        }
    }

    private static async Task SafeAsync(AppDbContext db, string sql)
    {
        try { await db.Database.ExecuteSqlRawAsync(sql); }
        catch (Exception ex)
        {
            var m = ex.Message ?? "";
            if (!m.Contains("duplicate", StringComparison.OrdinalIgnoreCase) &&
                !m.Contains("already exists", StringComparison.OrdinalIgnoreCase))
                Console.WriteLine($"[DB] VisAttachmentSchemaV1: {m}");
        }
    }
}
