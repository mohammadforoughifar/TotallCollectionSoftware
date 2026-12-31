using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// ستون <c>IsOpening</c> روی <c>TrsCheques</c>: نشانگر «چک اول دوره».
/// <para>
/// چک‌های اول دوره در ویزارد افتتاح حساب و مانده‌های اولیه ثبت می‌شوند و در دفتر چک خزانه
/// می‌نشینند. این ستون به مدیریت اقساط و خزانه‌داری اجازه می‌دهد آن‌ها را با نشان جداگانه
/// نمایش دهد و فیلتر کند. فقط نشانگر نمایش است و هیچ قاعدهٔ مالی به آن وابسته نیست.
/// </para>
/// <para>
/// هنگام افزودن ستون، چک‌های قدیمیِ اول دوره که در توضیحاتشان نشانهٔ افتتاحیه دارند
/// یک‌بار علامت می‌خورند (فقط در همان ارتقا، نه در هر بار راه‌اندازی).
/// </para>
/// </summary>
public static class TrsChequeOpeningSchemaV1
{
    private const string BackfillPredicate = "[Description] LIKE N'%اول دوره%' OR [Description] LIKE N'%افتتاح%'";

    /// <summary>
    /// ⚠️ پرکردن ستون جدید باید داخل <c>EXEC(N'…')</c> باشد: SQL Server کل batch را پیش از اجرا
    /// کامپایل می‌کند و در زمان کامپایل ستون تازه‌افزوده‌شده هنوز وجود ندارد، پس استناد به
    /// <c>[IsOpening]</c> در همان batch با خطای «Invalid column name» روبه‌رو می‌شود. چون این کلاس
    /// خطا را فقط لاگ می‌کند، آن خطا بی‌صدا می‌ماند و ستون هرگز ساخته نمی‌شود؛ نتیجه اینکه
    /// راه‌اندازی بعداً با همان خطا در اولین کوئری EF روی TrsCheques متوقف می‌شود.
    /// </summary>
    public const string SqlServer = @"
IF OBJECT_ID(N'dbo.TrsCheques', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.TrsCheques', N'IsOpening') IS NULL
BEGIN
    ALTER TABLE [dbo].[TrsCheques] ADD [IsOpening] bit NOT NULL CONSTRAINT [DF_TrsCheques_IsOpening] DEFAULT(0);
    EXEC(N'UPDATE [dbo].[TrsCheques] SET [IsOpening] = 1 WHERE [Description] LIKE N''%اول دوره%'' OR [Description] LIKE N''%افتتاح%'';');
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
            Console.WriteLine($"[DB] TrsChequeOpeningSchemaV1 خطا: {ex.GetType().Name}: {ex.Message}");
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
                command.CommandText = "PRAGMA table_info([TrsCheques]);";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync()) columns.Add(reader.GetString(1));
            }
            if (columns.Count == 0 || columns.Contains("IsOpening", StringComparer.OrdinalIgnoreCase)) return;

            await db.Database.ExecuteSqlRawAsync("ALTER TABLE [TrsCheques] ADD COLUMN [IsOpening] INTEGER NOT NULL DEFAULT 0;");
            await db.Database.ExecuteSqlRawAsync($"UPDATE [TrsCheques] SET [IsOpening] = 1 WHERE {BackfillPredicate};");
        }
        finally { if (close) await connection.CloseAsync(); }
    }
}
