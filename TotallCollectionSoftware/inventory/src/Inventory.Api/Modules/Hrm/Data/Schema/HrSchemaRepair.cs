using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>
/// «ترمیم اسکیمای نصب‌های موجود» — افزودن ایدمپوتنت ستون‌هایی که در مدل EF هست ولی
/// در جداول موجود دیتابیس نیست.
///
/// چرا لازم است؟ اسکیمای هر فاز با الگوی
/// <c>IF OBJECT_ID('dbo.Hrm_X','U') IS NULL CREATE TABLE ...</c> ساخته می‌شود. روی نصب تازه
/// همهٔ ستون‌ها ساخته می‌شوند، ولی روی دیتابیسی که از نسخهٔ قبلی وجود دارد، CREATE اجرا
/// نمی‌شود و ستون‌های تازه‌اضافه‌شده هرگز ساخته نمی‌شوند. نتیجه: اولین پرس‌وجوی EF
/// (که همهٔ ستون‌های مدل را SELECT می‌کند) با خطای
/// <c>Invalid column name ... (Error Number: 208)</c> شکست می‌خورد — حتی اگر خود جدول باشد.
/// همین ایراد در مسیر SQLite هم وجود داشت (فهرست ALTER دستی و ناقص بود).
///
/// این کلاس مدل EF را با کاتالوگ واقعی دیتابیس (INFORMATION_SCHEMA در SQL Server،
/// PRAGMA table_info در SQLite) مقایسه می‌کند و ستون‌های گمشده را با همان نوع مدل اضافه می‌کند.
/// ستون‌ها فقط «اضافه» می‌شوند؛ هیچ ستون/داده‌ای حذف یا تغییر نمی‌کند.
/// کلیدها دست‌نخورده می‌مانند و ستون‌های کلیدی گمشده فقط گزارش می‌شوند.
/// </summary>
public static class HrSchemaRepair
{
    public sealed record Result(int Added, int Failed, IReadOnlyList<string> AddedColumns, IReadOnlyList<string> Problems)
    {
        public static readonly Result Empty = new(0, 0, Array.Empty<string>(), Array.Empty<string>());
    }

    /// <summary>ستون‌های گمشدهٔ همهٔ موجودیت‌های DbContext را در دیتابیس اضافه می‌کند.</summary>
    public static async Task<Result> EnsureModelColumnsAsync(DbContext db, ILogger? logger = null,
        CancellationToken ct = default)
    {
        var isSqlServer = db.Database.IsSqlServer();
        var isSqlite = db.Database.IsSqlite();
        if (!isSqlServer && !isSqlite) return Result.Empty;

        var added = new List<string>();
        var problems = new List<string>();
        var failed = 0;

        var conn = db.Database.GetDbConnection();
        var openedHere = conn.State != ConnectionState.Open;
        if (openedHere) await conn.OpenAsync(ct);
        try
        {
            var existing = await ReadColumnsAsync(db, conn, isSqlServer, ct);

            foreach (var entity in db.Model.GetEntityTypes())
            {
                var table = entity.GetTableName();
                if (string.IsNullOrWhiteSpace(table)) continue;          // TPH / بدون جدول
                var schema = entity.GetSchema();
                if (isSqlServer && !string.IsNullOrEmpty(schema) &&
                    !schema.Equals("dbo", StringComparison.OrdinalIgnoreCase)) continue;
                // جدول در دیتابیس نیست → مرحلهٔ schema خودش می‌سازد
                if (!existing.TryGetValue(table!, out var columns)) continue;

                foreach (var prop in entity.GetProperties())
                {
                    var column = prop.GetColumnName();
                    if (string.IsNullOrWhiteSpace(column)) continue;
                    if (columns.Contains(column)) continue;

                    if (prop.IsPrimaryKey() || prop.IsForeignKey())
                    {
                        problems.Add($"{table}.{column} (کلید — دستی بررسی شود)");
                        continue;
                    }

                    var storeType = prop.GetColumnType();
                    if (string.IsNullOrWhiteSpace(storeType)) continue;
                    if (storeType.Contains("rowversion", StringComparison.OrdinalIgnoreCase) ||
                        storeType.Contains("timestamp", StringComparison.OrdinalIgnoreCase)) continue;

                    var sql = isSqlServer
                        ? BuildAlterSqlServer(table!, column!, storeType)
                        : BuildAlterSqlite(table!, column!, storeType, prop.ClrType, prop.IsNullable);
                    if (sql is null) continue;   // SQLite: ستون بدون DEFAULT نمی‌تواند NOT NULL باشد

                    try
                    {
                        await db.Database.ExecuteSqlRawAsync(sql, ct);
                        added.Add($"{table}.{column} {storeType}");
                        logger?.LogWarning("[HRM-REPAIR] ستون گمشده اضافه شد: {Table}.{Column} ({Type})",
                            table, column, storeType);
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        problems.Add($"{table}.{column}: {ex.GetBaseException().Message}");
                        logger?.LogError("[HRM-REPAIR] افزودن {Table}.{Column} ناموفق بود: {Message}",
                            table, column, ex.GetBaseException().Message);
                    }
                }

                if (entity.GetProperties().Any(p => p.IsPrimaryKey() &&
                        !columns.Contains(p.GetColumnName() ?? "")))
                {
                    logger?.LogError("[HRM-REPAIR] جدول {Table} ستون کلیدی ندارد؛ این جدول باید بازسازی شود.", table);
                }
            }
        }
        finally
        {
            if (openedHere) await conn.CloseAsync();
        }

        if (added.Count > 0)
            logger?.LogWarning("[HRM-REPAIR] جمعاً {Count} ستون گمشده به دیتابیس اضافه شد.", added.Count);
        return new Result(added.Count, failed, added, problems);
    }

    /// <summary>فهرست ستون‌های موجودِ همهٔ جداول: دیکشنری «جدول → مجموعهٔ ستون».</summary>
    private static async Task<Dictionary<string, HashSet<string>>> ReadColumnsAsync(
        DbContext db, DbConnection conn, bool isSqlServer, CancellationToken ct)
    {
        var existing = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        if (isSqlServer)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT TABLE_NAME, COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = 'dbo'";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                Add(existing, reader.GetString(0), reader.GetString(1));
            return existing;
        }

        // SQLite: نام دقیق جدول‌ها را از sqlite_master می‌خوانیم، بعد ستون‌های هرکدام را
        var tables = new List<string>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table'";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) tables.Add(reader.GetString(0));
        }

        foreach (var table in tables)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info({QuoteSqlite(table)})";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                Add(existing, table, reader.GetString(1));   // ستون ۱ = نام ستون
        }

        return existing;

        static void Add(Dictionary<string, HashSet<string>> map, string table, string column)
        {
            if (!map.TryGetValue(table, out var set))
                map[table] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            set.Add(column);
        }
    }

    /// <summary>
    /// ALTER TABLE ... ADD برای یک ستون گمشده در SQL Server. ستون غیرقابل‌null با DEFAULT امن
    /// اضافه می‌شود تا روی ردیف‌های موجود هم معتبر باشد (SQL Server افزودن NOT NULL بدون DEFAULT
    /// را رد می‌کند).
    /// </summary>
    private static string BuildAlterSqlServer(string table, string column, string storeType)
    {
        var t = QuoteSqlServer(table);
        var c = QuoteSqlServer(column);
        var nullable = !storeType.EndsWith("NOT NULL", StringComparison.OrdinalIgnoreCase);
        if (nullable) return $"ALTER TABLE {t} ADD {c} {storeType} NULL;";

        var defaultValue = DefaultExpression(storeType, null);
        var constraint = QuoteSqlServer($"DF_HrmAuto_{Sanitize(table)}_{Sanitize(column)}");
        if (constraint.Length > 128) constraint = constraint[..128] + "]";
        return $"ALTER TABLE {t} ADD {c} {storeType} NOT NULL CONSTRAINT {constraint} DEFAULT ({defaultValue});";
    }

    /// <summary>
    /// ALTER TABLE ... ADD COLUMN برای SQLite. SQLite ستون NOT NULL را فقط با DEFAULT می‌پذیرد؛
    /// اگر مقدار پیش‌فرض ممکن نبود، ستون nullable اضافه می‌شود (بهتر از شکست کامل).
    /// </summary>
    private static string? BuildAlterSqlite(string table, string column, string storeType, Type clrType, bool nullable)
    {
        var t = QuoteSqlite(table);
        var c = QuoteSqlite(column);
        var type = storeType.Split('(')[0].Trim();
        if (nullable) return $"ALTER TABLE {t} ADD COLUMN {c} {type} NULL";

        var defaultValue = DefaultExpression(type, clrType, sqlite: true);
        if (defaultValue == "NULL") return $"ALTER TABLE {t} ADD COLUMN {c} {type} NULL";
        return $"ALTER TABLE {t} ADD COLUMN {c} {type} NOT NULL DEFAULT ({defaultValue})";
    }

    /// <summary>
    /// مقدار پیش‌فرض امن برای ستونی که NOT NULL اضافه می‌شود. نحوِ T-SQL و SQLite متفاوت است
    /// (مثلاً N'' یا NEWID() در SQLite معتبر نیست)، پس هر provider عبارت خودش را می‌گیرد.
    /// </summary>
    private static string DefaultExpression(string storeType, Type? clrType, bool sqlite = false)
    {
        var st = storeType.ToLowerInvariant();
        var emptyString = sqlite ? "''" : "N''";
        var now = sqlite ? "CURRENT_TIMESTAMP" : "SYSUTCDATETIME()";
        var guid = sqlite ? "lower(hex(randomblob(16)))" : "NEWID()";

        // روی SQLite نوع ستون برای decimal/DateTime/Guid همگی TEXT است و از روی نام نوع نمی‌توان نوع واقعی
        // را فهمید؛ بنابراین وقتی نوع CLR در دسترس است (فقط مسیر SQLite) اولویت با آن است. وگرنه ستون
        // decimal با پیش‌فرض '' اضافه می‌شد و خواندن ردیف‌های قدیمی با FormatException می‌شکست.
        // مسیر SQL Server نوع CLR را پاس نمی‌دهد و مثل قبل بر اساس نام نوع ستون تصمیم می‌گیرد.
        if (clrType != null)
        {
            var t = Nullable.GetUnderlyingType(clrType) ?? clrType;
            if (t == typeof(string)) return emptyString;
            if (t == typeof(bool)) return "0";
            if (t == typeof(DateTime) || t == typeof(DateTimeOffset)) return now;
            if (t == typeof(Guid)) return guid;
            if (t == typeof(byte[])) return sqlite ? "X''" : "0x";
            if (t.IsEnum || t == typeof(decimal) || t == typeof(double) || t == typeof(float)
                || t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte)
                || t == typeof(uint) || t == typeof(ulong) || t == typeof(ushort) || t == typeof(sbyte))
                return "0";
        }

        if (st.Contains("char") || st.Contains("text") || st.Contains("clob")) return emptyString;
        if (st is "bit" or "bool" or "boolean") return "0";
        if (st.Contains("date") || st.Contains("time")) return now;
        if (st.Contains("uniqueidentifier")) return guid;
        if (st.Contains("binary") || st.Contains("image") || st.Contains("blob")) return sqlite ? "X''" : "0x";
        if (st.Contains("decimal") || st.Contains("numeric") || st.Contains("money")) return "0";
        if (st.Contains("float") || st.Contains("real") || st.Contains("double")) return "0";
        if (st.Contains("int")) return "0";
        if (clrType == typeof(bool)) return "0";
        if (clrType == typeof(string)) return emptyString;
        if (clrType == typeof(DateTime) || clrType == typeof(DateTimeOffset)) return now;
        if (clrType == typeof(Guid)) return guid;
        if (clrType is not null && clrType.IsValueType) return "0";
        return "NULL";
    }

    private static string QuoteSqlServer(string name) => "[" + name.Replace("]", "]]") + "]";

    private static string QuoteSqlite(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    private static string Sanitize(string name)
        => new(name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
}
