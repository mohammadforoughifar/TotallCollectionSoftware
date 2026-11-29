using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// خودتعمیرِ اسکیمای «پورسانت دستی فاکتور فروش».
/// دو ستون تازه روی جدول Transactions:
///   • CommissionIsManual        — این سند پورسانت دستی دارد (نه محاسبهٔ درصدی معرف)
///   • CommissionOverrideAmount  — مبلغ دستیِ ثبت‌شدهٔ کاربر (پیش از محدودسازی به سود)
/// هر دو idempotent هستند و هم روی SQL Server و هم SQLite اجرا می‌شوند؛
/// بدون مایگریشن دستی، مطابق الگوی بقیهٔ اسکیماهای خودتعمیر.
/// </summary>
public static class SaleCommissionManualSchemaV1
{
    public static async Task EnsureAsync(AppDbContext db)
    {
        try
        {
            // رشتهٔ اتصال از تنظیمات EF خوانده می‌شود، نه از اتصال باز؛ وگرنه رمز
            // با Persist Security Info=False حذف شده و گام اسکیما «Login failed for 'sa'» می‌دهد.
            if (db.Database.GetDbConnection() is SqliteConnection)
                await EnsureSqliteAsync(SchemaConnectionString.For(db));
            else if (db.Database.GetDbConnection() is SqlConnection)
                await EnsureSqlServerAsync(SchemaConnectionString.For(db));
        }
        catch (Exception ex)
        {
            // نباید استارتاپ را متوقف کند؛ در صورت خطا فقط هشدار می‌دهیم.
            Console.WriteLine($"[DB] SaleCommissionManualSchemaV1 خطا: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static async Task EnsureSqliteAsync(string connectionString)
    {
        using var raw = new SqliteConnection(connectionString);
        await raw.OpenAsync();

        async Task ExecAsync(string sql)
        {
            using var c = raw.CreateCommand();
            c.CommandText = sql;
            await c.ExecuteNonQueryAsync();
        }

        var columns = new List<string>();
        using (var list = raw.CreateCommand())
        {
            list.CommandText = "SELECT name FROM pragma_table_info('Transactions')";
            using var rd = await list.ExecuteReaderAsync();
            while (await rd.ReadAsync()) columns.Add(rd.GetString(0));
        }

        if (!columns.Contains("CommissionIsManual"))
            await ExecAsync("ALTER TABLE [Transactions] ADD COLUMN [CommissionIsManual] INTEGER NOT NULL DEFAULT 0;");
        if (!columns.Contains("CommissionOverrideAmount"))
            await ExecAsync("ALTER TABLE [Transactions] ADD COLUMN [CommissionOverrideAmount] TEXT NULL;");
    }

    private static async Task EnsureSqlServerAsync(string connectionString)
    {
        using var raw = new SqlConnection(connectionString);
        await raw.OpenAsync();

        async Task ExecAsync(string sql)
        {
            using var c = raw.CreateCommand();
            c.CommandText = sql;
            await c.ExecuteNonQueryAsync();
        }

        await ExecAsync(@"
            IF COL_LENGTH('dbo.Transactions', 'CommissionIsManual') IS NULL
                ALTER TABLE [Transactions] ADD [CommissionIsManual] bit NOT NULL CONSTRAINT [DF_Transactions_CommissionIsManual] DEFAULT(0);
            IF COL_LENGTH('dbo.Transactions', 'CommissionOverrideAmount') IS NULL
                ALTER TABLE [Transactions] ADD [CommissionOverrideAmount] decimal(18,2) NULL;");
    }
}
