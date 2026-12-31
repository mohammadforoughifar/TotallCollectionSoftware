using Inventory.Api.Data;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services;

/// <summary>
/// موتور «قفل پورسانت»: پورسانت هر فاکتور فروش یک‌بار در لحظهٔ ثبت/ویرایش همان فاکتور
/// در دفتر پورسانت نوشته می‌شود و از آن پس گزارش‌ها و ماندهٔ معرف فقط از همین دفتر
/// خوانده می‌شود. بنابراین بهای تمام‌شدهٔ جاری (FIFO/Average) دیگر ماندهٔ معرف را
/// جابه‌جا نمی‌کند؛ این همان ناپایداری قبلی کیف پول معرف‌ها است.
/// <para>
/// علامت مبالغ: پورسانت مثبت، پرداخت منفی، معکوسِ پرداخت مثبت و معکوسِ پورسانت منفی؛
/// پس ماندهٔ هر معرف دقیقاً «جمع Amount» است.
/// </para>
/// </summary>
public static class ShopCommissionLedger
{
    private const decimal MaxMoney = 9999999999999999.99m;

    /// <summary>مبلغ قابل قفل‌شدن برای یک فاکتور (صفر یعنی پورسانتی وجود ندارد).</summary>
    public static decimal AccrualAmountOf(Order order) =>
        order.ReferrerId is > 0 ? Math.Max(0m, order.CommissionAmount ?? 0m) : 0m;

    /// <summary>
    /// همگام‌سازی پورسانت یک فاکتور فروش با محاسبهٔ جاری آن.
    /// سطر فعال قبلی (اگر باشد) با سطر معکوس بایگانی می‌شود و سطر تازه با نرخ/سود امروز قفل می‌شود.
    /// </summary>
    /// <returns>true اگر دفتر تغییر کرده باشد.</returns>
    public static async Task<bool> SyncAccrualAsync(AppDbContext db, Order order, string? user)
    {
        if (order.Type != TransactionType.Sale) return false;

        var active = await db.ShopCommissionEntries
            .Where(e => e.TransactionId == order.Id && e.ReversalDate == null && e.Kind == CommissionEntryKind.Accrual
                        && e.VisitorUserId == null)
            .ToListAsync();

        var referrerId = order.ReferrerId is > 0 ? order.ReferrerId!.Value : 0;
        var amount = AccrualAmountOf(order);

        if (referrerId <= 0 || amount <= 0)
        {
            if (active.Count == 0) return false;
            foreach (var entry in active)
                await ReverseAccrualAsync(db, entry, order.Date.Date,
                    referrerId <= 0 ? "حذف معرف از فاکتور" : "پورسانت این فاکتور صفر شد", user);
            await db.SaveChangesAsync();
            return true;
        }

        var goods = decimal.Round(order.Lines.Where(l => !l.IsService).Sum(l => l.Commission ?? 0m), 2);
        var service = decimal.Round(order.Lines.Where(l => l.IsService).Sum(l => l.Commission ?? 0m), 2);
        var allService = order.Lines.Count > 0 && order.Lines.All(l => l.IsService);

        if (active.Count == 1)
        {
            var current = active[0];
            if (current.ReferrerId == referrerId && current.Amount == amount &&
                current.GoodsCommission == goods && current.ServiceCommission == service)
                return false; // بدون تغییر — هیچ سطری نوشته نمی‌شود
        }

        foreach (var entry in active)
            await ReverseAccrualAsync(db, entry, order.Date.Date, "بازسازی پورسانت پس از ویرایش فاکتور", user);
        if (active.Count > 0) await db.SaveChangesAsync(); // آزادسازی قید سطر فعال

        // سند تعهد: بدهکار هزینهٔ پورسانت — بستانکار بدهی پورسانت (اگر حساب‌ها تعریف شده باشند).
        var (accrualVoucherId, accrualNote) = await ShopCommissionVouchers.AccrueAsync(db, order.Date.Date, amount,
            order.Number, $"پورسانت فاکتور {order.Number}", user);

        db.ShopCommissionEntries.Add(new ShopCommissionEntry
        {
            CompanyId = db.ActiveCompanyId,
            ReferrerId = referrerId,
            Kind = CommissionEntryKind.Accrual,
            Amount = amount,
            Date = order.Date.Date,
            TransactionId = order.Id,
            TransactionNumber = order.Number,
            BaseAmount = decimal.Round(order.TotalProfit ?? 0m, 2),
            GoodsPercent = order.ReferrerGoodsCommissionPercent ?? 0m,
            ServicePercent = order.ReferrerServiceCommissionPercent ?? 0m,
            GoodsCommission = goods,
            ServiceCommission = service,
            IsService = allService,
            Description = order.CommissionAmount.HasValue
                ? $"پورسانت فاکتور {order.Number}"
                : $"پورسانت برآوردی فاکتور {order.Number}",
            AccVoucherId = accrualVoucherId,
            OperationId = Guid.NewGuid(),
            CreatedAt = DateTime.Now,
            CreatedBy = user
        });
        await db.SaveChangesAsync();
        _ = accrualNote; // سند تعهد اختیاری است؛ نبودِ حساب فقط در توضیح سند دیده می‌شود.
        return true;
    }

    /// <summary>
    /// معکوس‌کردن یک سطر پورسانت همراه با سند حسابداری تعهدش.
    /// اگر سند تعهد صادر شده باشد، سند معکوس آن هم ساخته می‌شود تا بدهی پورسانت در ترازنامه برگردد.
    /// </summary>
    private static async Task ReverseAccrualAsync(AppDbContext db, ShopCommissionEntry entry, DateTime date,
        string reason, string? user)
    {
        if (entry.ReversalDate.HasValue) return;
        if (entry.AccVoucherId is > 0)
            entry.ReversalAccVoucherId = await ShopCommissionVouchers.ReverseAsync(db, entry.AccVoucherId.Value,
                ShopCommissionLedger.Truncate($"ابطال پورسانت فاکتور {entry.TransactionNumber} — {reason}", 300) ?? reason, user);
        Reverse(entry, date, reason, user, db);
    }

    /// <summary>معکوس‌کردن پورسانت یک فاکتور (حذف فاکتور یا خارج شدن آن از دایرهٔ پورسانت).</summary>
    public static async Task<bool> ReverseForOrderAsync(AppDbContext db, int transactionId, string reason, string? user)
    {
        var active = await db.ShopCommissionEntries
            .Where(e => e.TransactionId == transactionId && e.ReversalDate == null && e.Kind == CommissionEntryKind.Accrual)
            .ToListAsync();
        if (active.Count == 0) return false;
        foreach (var entry in active) await ReverseAccrualAsync(db, entry, entry.Date, reason, user);
        await db.SaveChangesAsync();
        return true;
    }

    /// <summary>
    /// پورسانت ویزیتور یک فاکتور فروش؛ فقط یک سطر در دفتر پورسانت فروشگاه (بدون سند یا حساب ERP).
    /// مبنا مبلغ کالا و خدمت بدون ارزش افزوده است و هر کدام با نرخ خودش به ریال صحیح گرد می‌شود.
    /// </summary>
    /// <returns>true اگر سطری نوشته شد (مبلغ صفر سطری نمی‌سازد).</returns>
    public static async Task<bool> AccrueVisitorAsync(AppDbContext db, int transactionId, string number, DateTime date,
        int visitorUserId, decimal goodsBase, decimal serviceBase, decimal goodsPercent, decimal servicePercent,
        string? user)
    {
        if (visitorUserId <= 0) return false;
        goodsBase = Math.Max(0m, goodsBase);
        serviceBase = Math.Max(0m, serviceBase);
        var goods = SaleReferrerCommission.Round(goodsBase * Math.Max(0m, goodsPercent) / 100m);
        var service = SaleReferrerCommission.Round(serviceBase * Math.Max(0m, servicePercent) / 100m);
        var amount = goods + service;
        if (amount <= 0m) return false;

        db.ShopCommissionEntries.Add(new ShopCommissionEntry
        {
            CompanyId = db.ActiveCompanyId,
            ReferrerId = 0,
            VisitorUserId = visitorUserId,
            Kind = CommissionEntryKind.Accrual,
            Amount = amount,
            Date = date.Date,
            TransactionId = transactionId,
            TransactionNumber = number,
            BaseAmount = decimal.Round(goodsBase + serviceBase, 2),
            GoodsPercent = goodsPercent,
            ServicePercent = servicePercent,
            GoodsCommission = goods,
            ServiceCommission = service,
            IsService = goodsBase <= 0m && serviceBase > 0m,
            Description = Truncate($"پورسانت ویزیتور فاکتور {number}", 400),
            OperationId = Guid.NewGuid(),
            CreatedAt = DateTime.Now,
            CreatedBy = user
        });
        await db.SaveChangesAsync();
        return true;
    }

    /// <summary>ماندهٔ تجمعی (از ابتدا) یک ویزیتور از دفتر پورسانت.</summary>
    public static async Task<decimal> VisitorBalanceAsync(AppDbContext db, int visitorUserId)
    {
        var amounts = await db.ShopCommissionEntries.AsNoTracking()
            .Where(e => e.VisitorUserId == visitorUserId)
            .Select(e => e.Amount).ToListAsync();
        return decimal.Round(amounts.Sum(), 2);
    }

    /// <summary>ماندهٔ تجمعی (از ابتدا) یک معرف از دفتر پورسانت.</summary>
    public static async Task<decimal> BalanceAsync(AppDbContext db, int referrerId)
    {
        var amounts = await db.ShopCommissionEntries.AsNoTracking()
            .Where(e => e.ReferrerId == referrerId)
            .Select(e => e.Amount).ToListAsync();
        return decimal.Round(amounts.Sum(), 2);
    }

    /// <summary>سطر معکوس را می‌سازد و سطر اصلی را مهر می‌زند (بدون SaveChanges).</summary>
    internal static void Reverse(ShopCommissionEntry entry, DateTime date, string reason, string? user, AppDbContext db)
    {
        if (entry.ReversalDate.HasValue) return;
        var now = DateTime.Now;
        var isAccrualSide = entry.TransactionId.HasValue;
        entry.ReversalDate = date.Date;
        entry.ReversedAt = now;
        entry.ReversedBy = user;
        entry.ReversalReason = Truncate(reason, 300);

        var reversalAmount = -entry.Amount;
        if (reversalAmount > MaxMoney || reversalAmount < -MaxMoney) reversalAmount = 0m;

        db.ShopCommissionEntries.Add(new ShopCommissionEntry
        {
            CompanyId = entry.CompanyId,
            ReferrerId = entry.ReferrerId,
            VisitorUserId = entry.VisitorUserId,
            Kind = CommissionEntryKind.Reversal,
            Amount = reversalAmount,
            Date = date.Date,
            // سمت پورسانت/پرداخت با همین دو شناسه در گزارش‌ها تفکیک می‌شود.
            TransactionId = isAccrualSide ? entry.TransactionId : null,
            TransactionNumber = entry.TransactionNumber,
            PaymentId = isAccrualSide ? null : entry.PaymentId,
            PaymentNumber = entry.PaymentNumber,
            BaseAmount = isAccrualSide ? entry.BaseAmount : 0m,
            GoodsPercent = entry.GoodsPercent,
            ServicePercent = entry.ServicePercent,
            GoodsCommission = -entry.GoodsCommission,
            ServiceCommission = -entry.ServiceCommission,
            IsService = entry.IsService,
            Description = Truncate($"معکوس: {reason}", 400),
            OperationId = Guid.NewGuid(),
            ReversalOfId = entry.Id,
            CreatedAt = now,
            CreatedBy = user
        });
    }

    internal static string? Truncate(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : (value.Length <= max ? value : value[..max]);
}
