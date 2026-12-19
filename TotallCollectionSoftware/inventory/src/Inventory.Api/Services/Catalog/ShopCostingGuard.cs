using Inventory.Api.Data;
using Inventory.Shared;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services;

/// <summary>بررسی گردش‌های موجود همه شرکت‌ها برای تنظیم سراسری بهایابی.</summary>
public static class ShopCostingGuard
{
    public static async Task<bool> HasOperationalMovementAsync(AppDbContext db)
    {
        if (await db.AppSettings.AsNoTracking().AnyAsync(s => s.CostingMethodLocked)) return true;
        // افتتاح موجودی هنگام تعریف کالا یا ورود گروهی، گردش عملیاتی نیست.
        if (await db.Transactions.IgnoreQueryFilters().AsNoTracking().AnyAsync(t =>
            t.Type != TransactionType.Initial &&
            !(t.Description != null && t.Description.StartsWith("[OPENING:"))))
            return true;

        // انبارداری یک دفتر جداگانه دارد. اسناد تأییدشده غیر از رسید اول دوره نیز قفل می‌کنند.
        return await (from d in db.InvDocs.IgnoreQueryFilters().AsNoTracking()
                      join type in db.InvDocTypes.AsNoTracking() on d.DocTypeId equals type.Id
                      where d.Status == InvDocStatus.Confirmed && type.Code != "RC-OPEN" &&
                          !(type.Nature == StockNature.Increase && type.NumberPrefix == "RCO")
                      select d.Id).AnyAsync();
    }
}
