using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>
/// اجرای دستورهای DDL ماژول منابع انسانی با پیام خطای گویا.
/// اگر یک دستور در SQL Server شکست بخورد، متن همان دستور در پیام خطا می‌آید تا
/// پیدا کردن ستون یا کلیدواژهٔ مشکل‌دار در چند ثانیه ممکن باشد (نه با حدس‌زدن).
/// </summary>
public static class HrSchemaRunner
{
    public static async Task RunAsync(HrmDbContext db, string label, IEnumerable<string> statements,
                                      CancellationToken ct = default)
    {
        foreach (var sql in statements)
        {
            try
            {
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            }
            catch (Exception ex)
            {
                var snippet = sql.Trim();
                if (snippet.Length > 600) snippet = snippet[..600] + " …";
                throw new InvalidOperationException(
                    $"[{label}] خطای SQL Server: {ex.GetBaseException().Message}\n" +
                    $"--- دستور شکست‌خورده ---\n{snippet}", ex);
            }
        }
    }
}
