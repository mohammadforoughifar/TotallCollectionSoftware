using Inventory.Api.Data;
using Inventory.Shared;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services;

/// <summary>
/// شماره‌گذاری یکتای اسناد انبار.
/// <para>
/// شمارهٔ بعدی از <b>بزرگ‌ترین پسوند عددیِ همان پیشوند</b> گرفته می‌شود، نه از تعداد اسناد.
/// روش «تعداد + ۱» پس از حذف یک سند یا در اسناد قدیمی/دستی شماره‌ای تکراری تولید می‌کرد
/// (مثلاً پنج فروش موجود باشد، یکی حذف شود و سند بعدی دوباره SL-0005 بگیرد).
/// </para>
/// <para>
/// تکرار با حلقهٔ بررسی رد می‌شود؛ فراخوان باید داخل تراکنش سریال‌پذیر باشد تا دو درخواست
/// هم‌زمان شمارهٔ یکسان برندارند. ایندکس یکتای <c>(CompanyId, Number)</c> نیز تضمین پایگاه‌داده است.
/// </para>
/// </summary>
public static class DocumentNumbers
{
    public static string PrefixOf(TransactionType type) => type switch
    {
        TransactionType.Purchase => "PR",
        TransactionType.Sale => "SL",
        TransactionType.SaleReturn => "SR",
        TransactionType.PurchaseReturn => "PRR",
        TransactionType.Initial => "INIT",
        _ => "ADJ"
    };

    /// <summary>شمارهٔ آزاد بعدیِ همین نوع سند. داخل تراکنش سریال‌پذیر فراخوانده شود.</summary>
    public static async Task<string> NextAsync(AppDbContext db, TransactionType type)
    {
        var head = PrefixOf(type) + "-";
        var numbers = await db.Transactions.AsNoTracking()
            .Where(t => t.Number.StartsWith(head))
            .Select(t => t.Number)
            .ToListAsync();
        var seq = numbers
            .Select(n => int.TryParse(n[head.Length..], out var value) ? value : 0)
            .DefaultIfEmpty(0)
            .Max();
        string candidate;
        do { candidate = $"{head}{++seq:0000}"; }
        while (await db.Transactions.AsNoTracking().AnyAsync(t => t.Number == candidate));
        return candidate;
    }
}
