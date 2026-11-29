using Inventory.Api.Data;
using Inventory.Shared;
using Microsoft.EntityFrameworkCore;
using AccVoucher = Inventory.Api.Data.AccVoucher;
using AccVoucherLine = Inventory.Api.Data.AccVoucherLine;

namespace Inventory.Api.Services;

/// <summary>
/// سندهای حسابداری خودکار پورسانت (فاز ۳).
/// <para>
/// قاعدهٔ حسابداری که واحد مالی انتخاب کرده: پورسانت <b>در لحظهٔ فروش شناسایی می‌شود</b>
/// (<b>بدهکار</b> هزینهٔ پورسانت — <b>بستانکار</b> بدهی پورسانت) و پرداخت، همان بدهی را
/// تسویه می‌کند (<b>بدهکار</b> بدهی پورسانت — <b>بستانکار</b> صندوق/بانک).
/// ابطال هر سند، سند معکوس می‌سازد و سند اصلی دست‌نخورده می‌ماند.
/// </para>
/// </summary>
public static class ShopCommissionVouchers
{
    /// <summary>تنظیمات حساب‌ها؛ خالی یعنی سند خودکار صادر نمی‌شود.</summary>
    public sealed record Accounts(int? ExpenseAccountId, int? PayableAccountId, int? CashAccountOfTrs)
    {
        public bool CanAccrue => ExpenseAccountId is > 0 && PayableAccountId is > 0;
        /// <summary>طرف بدهکار پرداخت: بدهی پورسانت و در نبود آن هزینهٔ پورسانت.</summary>
        public int? PaymentDebitAccountId => PayableAccountId is > 0 ? PayableAccountId : ExpenseAccountId;
        public bool CanPay => PaymentDebitAccountId is > 0 && CashAccountOfTrs is > 0;
    }

    public static async Task<Accounts> LoadAccountsAsync(AppDbContext db, int? trsAccountId = null)
    {
        var settings = await db.AppSettings.AsNoTracking().FirstOrDefaultAsync();
        int? cash = null;
        if (trsAccountId is > 0)
            cash = await db.TrsAccounts.AsNoTracking().Where(a => a.Id == trsAccountId.Value)
                .Select(a => a.AccountId).FirstOrDefaultAsync();
        return new Accounts(settings?.CommissionExpenseAccountId, settings?.CommissionPayableAccountId, cash);
    }

    /// <summary>سند تعهد پورسانت یک فاکتور فروش. خروجی null یعنی حساب‌ها تنظیم نشده یا سال مالی بسته است.</summary>
    public static async Task<(int? VoucherId, string? Note)> AccrueAsync(AppDbContext db, DateTime date, decimal amount,
        string reference, string description, string? actor)
    {
        var accounts = await LoadAccountsAsync(db);
        if (!accounts.CanAccrue)
            return (null, "سند تعهد صادر نشد: حساب «هزینهٔ پورسانت» و «بدهی پورسانت» در تنظیمات تعریف نشده‌اند.");

        return await CreateAsync(db, date, amount, accounts.ExpenseAccountId!.Value, accounts.PayableAccountId!.Value,
            reference, description, VoucherSource.StoreCommission, actor);
    }

    /// <summary>سند پرداخت پورسانت: بدهکار بدهی پورسانت — بستانکار صندوق/بانک.</summary>
    public static async Task<(int? VoucherId, string? Note)> PayAsync(AppDbContext db, DateTime date, decimal amount,
        int trsAccountId, string reference, string description, string? actor)
    {
        var accounts = await LoadAccountsAsync(db, trsAccountId);
        if (accounts.PaymentDebitAccountId is not > 0)
            return (null, "سند حسابداری صادر نشد: حساب «بدهی/هزینهٔ پورسانت» در تنظیمات تعریف نشده است.");
        if (accounts.CashAccountOfTrs is not > 0)
            return (null, "سند حسابداری صادر نشد: حساب حسابداری صندوق/بانک انتخاب‌شده تعیین نشده است.");

        return await CreateAsync(db, date, amount, accounts.PaymentDebitAccountId!.Value, accounts.CashAccountOfTrs!.Value,
            reference, description, VoucherSource.StoreCommissionPayment, actor);
    }

    /// <summary>سند معکوس یک سند پورسانت (تعهد یا پرداخت).</summary>
    public static async Task<int?> ReverseAsync(AppDbContext db, int voucherId, string reason, string? actor)
    {
        var original = await db.AccVouchers.Include(v => v.Lines).AsNoTracking()
            .FirstOrDefaultAsync(v => v.Id == voucherId);
        if (original is null) return null;

        var fiscalYear = await db.AccFiscalYears.FirstOrDefaultAsync(f => f.IsCurrent)
                         ?? await db.AccFiscalYears.OrderByDescending(f => f.StartDate).FirstOrDefaultAsync();
        if (fiscalYear is null || fiscalYear.IsClosed) return null;

        var maxNumber = await db.AccVouchers.Where(v => v.FiscalYearId == fiscalYear.Id)
            .Select(v => (int?)v.Number).MaxAsync() ?? 0;

        var voucher = new AccVoucher
        {
            FiscalYearId = fiscalYear.Id,
            Number = maxNumber + 1,
            Date = DateTime.Today,
            Description = ShopCommissionLedger.Truncate($"سند خودکار — سند معکوس {original.Number}: {reason}", 600),
            Status = VoucherStatus.Confirmed,
            Source = VoucherSource.StoreCommissionReversal,
            SourceTitle = ShopCommissionLedger.Truncate($"معکوس سند {original.Number}", 200),
            RefNumber = original.RefNumber,
            CreatedBy = actor,
            CreatedAt = DateTime.Now,
            ConfirmedBy = actor,
            ConfirmedAt = DateTime.Now
        };
        var row = 1;
        foreach (var line in original.Lines)
        {
            voucher.Lines.Add(new AccVoucherLine
            {
                RowNo = row++,
                AccountId = line.AccountId,
                Debit = line.Credit,
                Credit = line.Debit,
                Description = ShopCommissionLedger.Truncate($"معکوس — {reason}", 600),
                RefNumber = original.RefNumber
            });
        }
        voucher.TotalDebit = voucher.Lines.Sum(l => l.Debit);
        voucher.TotalCredit = voucher.Lines.Sum(l => l.Credit);
        if (voucher.TotalDebit != voucher.TotalCredit || voucher.TotalDebit == 0) return null;

        db.AccVouchers.Add(voucher);
        await db.SaveChangesAsync();
        return voucher.Id;
    }

    private static async Task<(int? VoucherId, string? Note)> CreateAsync(AppDbContext db, DateTime date, decimal amount,
        int debitAccountId, int creditAccountId, string reference, string description, VoucherSource source, string? actor)
    {
        if (amount <= 0) return (null, "مبلغ سند صفر است.");

        var fiscalYear = await db.AccFiscalYears.FirstOrDefaultAsync(f => f.IsCurrent)
                         ?? await db.AccFiscalYears.OrderByDescending(f => f.StartDate).FirstOrDefaultAsync();
        if (fiscalYear is null) return (null, "سند حسابداری صادر نشد: هیچ سال مالی تعریف نشده است.");
        if (fiscalYear.IsClosed) return (null, "سند حسابداری صادر نشد: سال مالی جاری بسته شده است.");

        var accounts = await db.AccAccounts.AsNoTracking()
            .Where(a => a.Id == debitAccountId || a.Id == creditAccountId)
            .Select(a => a.Id).ToListAsync();
        if (!accounts.Contains(debitAccountId) || !accounts.Contains(creditAccountId))
            return (null, "سند حسابداری صادر نشد: حساب انتخاب‌شده در کدینگ حسابداری یافت نشد.");

        var maxNumber = await db.AccVouchers.Where(v => v.FiscalYearId == fiscalYear.Id)
            .Select(v => (int?)v.Number).MaxAsync() ?? 0;

        var voucher = new AccVoucher
        {
            FiscalYearId = fiscalYear.Id,
            Number = maxNumber + 1,
            Date = date.Date,
            Description = ShopCommissionLedger.Truncate($"سند خودکار — {description}", 600),
            Status = VoucherStatus.Confirmed,
            Source = source,
            SourceTitle = ShopCommissionLedger.Truncate(description, 200),
            RefNumber = ShopCommissionLedger.Truncate(reference, 60),
            CreatedBy = actor,
            CreatedAt = DateTime.Now,
            ConfirmedBy = actor,
            ConfirmedAt = DateTime.Now,
            TotalDebit = amount,
            TotalCredit = amount,
            Lines =
            {
                new AccVoucherLine
                {
                    RowNo = 1, AccountId = debitAccountId, Debit = amount, Credit = 0m,
                    Description = ShopCommissionLedger.Truncate(description, 600),
                    RefNumber = ShopCommissionLedger.Truncate(reference, 60)
                },
                new AccVoucherLine
                {
                    RowNo = 2, AccountId = creditAccountId, Debit = 0m, Credit = amount,
                    Description = ShopCommissionLedger.Truncate(description, 600),
                    RefNumber = ShopCommissionLedger.Truncate(reference, 60)
                }
            }
        };
        db.AccVouchers.Add(voucher);
        await db.SaveChangesAsync();
        return (voucher.Id, null);
    }
}
