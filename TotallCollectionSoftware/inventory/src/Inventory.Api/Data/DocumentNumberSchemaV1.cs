using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// تضمین یکتایی شمارهٔ سند انبار.
/// <para>
/// شماره‌های تکراری یا خالیِ موجود (از مسیر قدیمی «تعداد + ۱») یک‌بار اصلاح می‌شوند و
/// ایندکس یکتای <c>(CompanyId, Number)</c> ساخته می‌شود تا دیگر هیچ مسیری — حتی با دو
/// درخواست هم‌زمان — نتواند شمارهٔ تکراری ثبت کند.
/// </para>
/// <para>
/// شمارهٔ سند جایگزین شناسهٔ سند نیست؛ ارجاع‌ها (برگشت، مؤدیان، پورسانت، صندوق) با <c>Id</c>
/// نگه داشته می‌شوند، پس اصلاح شمارهٔ یک سند تکراری هیچ ارجاعی را نمی‌شکند.
/// </para>
/// </summary>
public static class DocumentNumberSchemaV1
{
    private const string IndexName = "IX_Transactions_CompanyId_Number";

    public const string SqlServerIndex = @"
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Transactions_CompanyId_Number' AND object_id = OBJECT_ID(N'dbo.Transactions'))
    CREATE UNIQUE INDEX [IX_Transactions_CompanyId_Number] ON [dbo].[Transactions] ([CompanyId], [Number]);";

    public static async Task EnsureAsync(AppDbContext db)
    {
        try
        {
            if (await IndexExistsAsync(db)) return;
            // تکراری‌ها را پیش از ساخت ایندکس یکتا اصلاح کن، وگرنه CREATE UNIQUE INDEX شکست می‌خورد.
            await RenumberDuplicatesAsync(db);
            if (db.Database.IsSqlite())
                await ExecuteAsync(db, $"CREATE UNIQUE INDEX IF NOT EXISTS \"{IndexName}\" ON \"Transactions\" (\"CompanyId\", \"Number\")");
            else
                await db.Database.ExecuteSqlRawAsync(SqlServerIndex);
        }
        catch (Exception ex)
        {
            // نباید استارتاپ را متوقف کند؛ در صورت خطا فقط هشدار می‌دهیم.
            Console.WriteLine($"[DB] DocumentNumberSchemaV1 خطا: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static async Task ExecuteAsync(AppDbContext db, string sql)
    {
        var connection = db.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close) await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
        finally { if (close) await connection.CloseAsync(); }
    }

    private static async Task<bool> IndexExistsAsync(AppDbContext db)
    {
        if (!db.Database.IsSqlite())
        {
            // SQL Server: نام ایندکس یکتاست و فقط برای همین جدول جست‌وجو می‌شود.
            var found = await db.Database.SqlQueryRaw<int>(
                $"SELECT COUNT(*) AS [Value] FROM sys.indexes WHERE name = N'{IndexName}' AND object_id = OBJECT_ID(N'dbo.Transactions')")
                .SingleAsync();
            return found > 0;
        }
        var connection = db.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close) await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name=$name";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "$name";
            parameter.Value = IndexName;
            command.Parameters.Add(parameter);
            return Convert.ToInt32(await command.ExecuteScalarAsync()) > 0;
        }
        finally { if (close) await connection.CloseAsync(); }
    }

    /// <summary>شماره‌های تکراری/خالی را به شمارهٔ آزاد بعدیِ همان نوع سند تغییر می‌دهد.</summary>
    private static async Task RenumberDuplicatesAsync(AppDbContext db)
    {
        var rows = await db.Transactions.IgnoreQueryFilters().OrderBy(t => t.Id).ToListAsync();
        var used = new HashSet<string>(rows.Select(t => t.Number ?? ""), StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<(int? CompanyId, string Number)>();
        var nextByPrefix = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var changed = false;
        foreach (var row in rows)
        {
            var number = row.Number ?? "";
            if (number.Length > 0 && seen.Add((row.CompanyId, number))) continue;
            var head = Inventory.Api.Services.DocumentNumbers.PrefixOf(row.Type) + "-";
            if (!nextByPrefix.TryGetValue(head, out var seq)) seq = 0;
            string candidate;
            do { candidate = $"{head}{++seq:0000}"; } while (!used.Add(candidate));
            nextByPrefix[head] = seq;
            row.Number = candidate;
            changed = true;
        }
        if (changed) await db.SaveChangesAsync();
    }
}
