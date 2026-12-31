using System.Data;
using Inventory.Api.Data;
using Inventory.Api.Services.Export;
using Inventory.Api.Services.Invoicing;
using Inventory.Api.Services.Treasury;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Db = Inventory.Api.Data;
using TrsVoucher = Inventory.Api.Data.TrsVoucher;
using TrsVoucherLine = Inventory.Api.Data.TrsVoucherLine;
using AccVoucher = Inventory.Api.Data.AccVoucher;
using AccVoucherLine = Inventory.Api.Data.AccVoucherLine;

namespace Inventory.Api.Services;

/// <summary>
/// «مدیریت پورسانت» برای واحد مالی: دفتر پورسانت، ماندهٔ هر معرف، ثبت پرداخت
/// (سند خزانه + سند حسابداری خودکار) و ابطال با سطر معکوس.
/// پورسانت از قبل قفل شده است (<see cref="ShopCommissionLedger"/>)؛ این سرویس هیچ‌گاه
/// پورسانت را از سود جاری بازمحاسبه نمی‌کند.
/// </summary>
public class ShopCommissionService
{
    private readonly AppDbContext _db;
    private readonly IInventoryService _inventory;
    private readonly IKavenegarSmsGateway _sms;

    public ShopCommissionService(AppDbContext db, IInventoryService inventory, IKavenegarSmsGateway sms)
    {
        _db = db;
        _inventory = inventory;
        _sms = sms;
    }

    // ==========================================================
    //  قفل دورهٔ پورسانت
    // ==========================================================

    /// <summary>
    /// تاریخ مورد نظر نباید داخل دورهٔ بسته‌شده باشد؛ وگرنه گزارش پایان دوره عقب‌گرد می‌کند.
    /// </summary>
    private async Task EnsurePeriodOpenAsync(DateTime date)
    {
        var day = date.Date;
        var closed = await _db.ShopCommissionPeriodLocks.AsNoTracking()
            .Where(p => p.IsClosed && p.ReopenedAt == null && p.FromDate <= day && p.ToDate >= day)
            .Select(p => new { p.FromDate, p.ToDate })
            .FirstOrDefaultAsync();
        if (closed is null) return;
        throw new InvalidOperationException(
            $"بازهٔ {closed.FromDate:yyyy/MM/dd} تا {closed.ToDate:yyyy/MM/dd} بسته شده است؛ ثبت یا تغییر سند پورسانت در این بازه مجاز نیست." +
            " برای اصلاح، ابتدا دوره را (با دلیل) باز کنید.");
    }

    public async Task<List<CommissionPeriodDto>> GetPeriodsAsync()
    {
        var rows = await _db.ShopCommissionPeriodLocks.AsNoTracking()
            .OrderByDescending(p => p.FromDate).Take(60).ToListAsync();
        return rows.Select(ToPeriodDto).ToList();
    }

    public async Task<CommissionPeriodDto> ClosePeriodAsync(CommissionPeriodCommand cmd, string? actor)
    {
        if (cmd is null) throw new InvalidOperationException("بازهٔ مورد نظر را انتخاب کنید.");
        var (from, to) = Normalize(cmd.From == default ? null : cmd.From, cmd.To == default ? null : cmd.To);
        if ((to - from).TotalDays > 400)
            throw new InvalidOperationException("بازهٔ بستن دوره بیش از یک سال است؛ بازهٔ کوتاه‌تری انتخاب کنید.");

        var overlap = await _db.ShopCommissionPeriodLocks.AsNoTracking()
            .AnyAsync(p => p.IsClosed && p.ReopenedAt == null && p.FromDate <= to && p.ToDate >= from);
        if (overlap) throw new InvalidOperationException("این بازه (یا بخشی از آن) قبلاً بسته شده است.");

        var entries = await _db.ShopCommissionEntries.AsNoTracking()
            .Where(e => e.VisitorUserId == null)
            .Where(e => e.Date >= from && e.Date <= EndOfDay(to))
            .Select(e => new { e.Kind, e.Amount, e.TransactionId, e.PaymentId }).ToListAsync();

        var lockRow = new ShopCommissionPeriodLock
        {
            CompanyId = _db.ActiveCompanyId,
            FromDate = from,
            ToDate = to,
            IsClosed = true,
            Note = ShopCommissionLedger.Truncate(cmd.Note, 300),
            ClosedAt = DateTime.Now,
            ClosedBy = actor,
            EntryCount = entries.Count,
            AccruedSnapshot = decimal.Round(entries
                .Where(e => e.Kind == CommissionEntryKind.Accrual ||
                            (e.Kind == CommissionEntryKind.Reversal && e.TransactionId.HasValue))
                .Sum(e => e.Amount), 2),
            PaidSnapshot = decimal.Round(-entries
                .Where(e => e.Kind == CommissionEntryKind.Payment ||
                            (e.Kind == CommissionEntryKind.Reversal && e.PaymentId.HasValue))
                .Sum(e => e.Amount), 2)
        };
        _db.ShopCommissionPeriodLocks.Add(lockRow);
        await _db.SaveChangesAsync();
        return ToPeriodDto(lockRow);
    }

    public async Task<CommissionPeriodDto> ReopenPeriodAsync(int id, CommissionPeriodCommand cmd, string? actor)
    {
        var reason = (cmd?.Reason ?? "").Trim();
        if (reason.Length < 3) throw new InvalidOperationException("دلیل بازکردن دوره را بنویسید (حداقل سه حرف).");
        var row = await _db.ShopCommissionPeriodLocks.FirstOrDefaultAsync(p => p.Id == id)
            ?? throw new InvalidOperationException("دورهٔ بسته یافت نشد.");
        if (row.ReopenedAt.HasValue) throw new InvalidOperationException("این دوره قبلاً باز شده است.");
        row.ReopenedAt = DateTime.Now;
        row.ReopenedBy = actor;
        row.ReopenReason = ShopCommissionLedger.Truncate(reason, 300);
        await _db.SaveChangesAsync();
        return ToPeriodDto(row);
    }

    private static CommissionPeriodDto ToPeriodDto(ShopCommissionPeriodLock p) => new()
    {
        Id = p.Id,
        From = p.FromDate,
        To = p.ToDate,
        IsClosed = p.IsClosed,
        Note = p.Note,
        ClosedAt = p.ClosedAt,
        ClosedBy = p.ClosedBy,
        EntryCount = p.EntryCount,
        AccruedSnapshot = p.AccruedSnapshot,
        PaidSnapshot = p.PaidSnapshot,
        ReopenedAt = p.ReopenedAt,
        ReopenedBy = p.ReopenedBy,
        ReopenReason = p.ReopenReason
    };

    // ==========================================================
    //  خواندن دفتر
    // ==========================================================

    private static (DateTime From, DateTime To) Normalize(DateTime? from, DateTime? to)
    {
        var today = DateTime.Today;
        var start = from?.Date ?? new DateTime(today.Year, today.Month, 1);
        var end = to?.Date ?? today;
        if (end < start) (start, end) = (end, start);
        return (start, end);
    }

    private static DateTime EndOfDay(DateTime date) => date.Date.AddDays(1).AddTicks(-1);

    public async Task<CommissionLedgerPage> GetLedgerAsync(CommissionFilter filter)
    {
        filter ??= new CommissionFilter();
        var (from, to) = Normalize(filter.From, filter.To);
        var pageSize = filter.PageSize is > 0 and <= 500 ? filter.PageSize : 50;
        var page = filter.Page is > 0 ? filter.Page : 1;

        var q = _db.ShopCommissionEntries.AsNoTracking()
            .Where(e => e.VisitorUserId == null)
            .Where(e => e.Date >= from && e.Date <= EndOfDay(to));
        if (filter.ReferrerId is > 0) q = q.Where(e => e.ReferrerId == filter.ReferrerId);
        var status = (filter.Status ?? "all").Trim().ToLowerInvariant();
        if (status == "posted") q = q.Where(e => e.ReversalDate == null);
        else if (status == "reversed") q = q.Where(e => e.ReversalDate != null);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            q = q.Where(e => (e.TransactionNumber != null && e.TransactionNumber.Contains(term)) ||
                             (e.PaymentNumber != null && e.PaymentNumber.Contains(term)) ||
                             (e.Description != null && e.Description.Contains(term)));
        }

        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

        var refIds = await q.Select(e => e.ReferrerId).Distinct().ToListAsync();
        var names = await _db.Referrers.AsNoTracking().Where(r => refIds.Contains(r.Id))
            .Select(r => new { r.Id, r.Name }).ToDictionaryAsync(r => r.Id, r => r.Name);

        // شمارهٔ سندهای حسابداری تعهد/معکوس برای نمایش روی سطرهای دفتر
        var vIds = rows.Where(e => e.AccVoucherId.HasValue).Select(e => e.AccVoucherId!.Value)
            .Concat(rows.Where(e => e.ReversalAccVoucherId.HasValue).Select(e => e.ReversalAccVoucherId!.Value))
            .Distinct().ToList();
        var vNumbers = vIds.Count == 0
            ? new Dictionary<int, int>()
            : await _db.AccVouchers.AsNoTracking().Where(v => vIds.Contains(v.Id))
                .Select(v => new { v.Id, v.Number }).ToDictionaryAsync(v => v.Id, v => v.Number);

        var items = rows.Select(e => ToDto(e, names)).ToList();
        foreach (var dto in items)
        {
            var source = rows.FirstOrDefault(e => e.Id == dto.Id);
            if (source is null) continue;
            if (source.AccVoucherId is > 0 && vNumbers.TryGetValue(source.AccVoucherId.Value, out var vn))
                dto.AccVoucherNumber = $"حسابداری {vn}";
            if (source.ReversalAccVoucherId is > 0 && vNumbers.TryGetValue(source.ReversalAccVoucherId.Value, out var rvn))
                dto.ReversalAccVoucherNumber = $"حسابداری {rvn}";
        }

        return new CommissionLedgerPage
        {
            Total = total,
            Items = items,
            Summary = await BuildOverviewAsync(from, to, filter.ReferrerId),
            Rows = await GetSummaryRowsAsync(from, to, filter.ReferrerId)
        };
    }

    private static CommissionEntryDto ToDto(ShopCommissionEntry e, Dictionary<int, string> names) => new()
    {
        Id = e.Id,
        ReferrerId = e.ReferrerId,
        ReferrerName = names.TryGetValue(e.ReferrerId, out var n) ? n : "",
        Kind = e.Kind,
        KindTitle = KindTitle(e),
        Amount = e.Amount,
        Date = e.Date,
        TransactionId = e.TransactionId,
        TransactionNumber = e.TransactionNumber,
        PaymentId = e.PaymentId,
        PaymentNumber = e.PaymentNumber,
        BaseAmount = e.BaseAmount,
        GoodsPercent = e.GoodsPercent,
        ServicePercent = e.ServicePercent,
        GoodsCommission = e.GoodsCommission,
        ServiceCommission = e.ServiceCommission,
        IsService = e.IsService,
        Description = e.Description,
        CreatedBy = e.CreatedBy,
        CreatedAt = e.CreatedAt,
        AccVoucherId = e.AccVoucherId,
        ReversalAccVoucherId = e.ReversalAccVoucherId,
        ReversalDate = e.ReversalDate,
        ReversalReason = e.ReversalReason
    };

    private static string KindTitle(ShopCommissionEntry e) => e.Kind switch
    {
        CommissionEntryKind.Accrual => "پورسانت فاکتور",
        CommissionEntryKind.Payment => "پرداخت به معرف",
        CommissionEntryKind.Adjustment => "اصلاح مانده",
        _ => e.PaymentId.HasValue ? "معکوس پرداخت" : "معکوس پورسانت"
    };

    /// <summary>جمع‌بندی بازه: پورسانت، پرداخت، مانده و شاخص‌های سلامت دفتر.</summary>
    public async Task<CommissionOverviewDto> BuildOverviewAsync(DateTime from, DateTime to, int? referrerId = null)
    {
        var scoped = _db.ShopCommissionEntries.AsNoTracking()
            .Where(e => e.VisitorUserId == null)
            .Where(e => e.Date >= from && e.Date <= EndOfDay(to));
        if (referrerId is > 0) scoped = scoped.Where(e => e.ReferrerId == referrerId);

        var entries = await scoped.Select(e => new { e.ReferrerId, e.Kind, e.Amount, e.TransactionId, e.PaymentId, e.ReversalDate })
            .ToListAsync();

        var accrued = entries
            .Where(e => e.Kind == CommissionEntryKind.Accrual ||
                        (e.Kind == CommissionEntryKind.Reversal && e.TransactionId.HasValue))
            .Sum(e => e.Amount);
        var paid = -entries
            .Where(e => e.Kind == CommissionEntryKind.Payment ||
                        (e.Kind == CommissionEntryKind.Reversal && e.PaymentId.HasValue))
            .Sum(e => e.Amount);
        var balance = entries.Sum(e => e.Amount);

        var lifetimeQuery = _db.ShopCommissionEntries.AsNoTracking().Where(e => e.VisitorUserId == null).Where(e => e.Date <= EndOfDay(to));
        if (referrerId is > 0) lifetimeQuery = lifetimeQuery.Where(e => e.ReferrerId == referrerId);
        // SQLite روی decimal تابع Sum را پشتیبانی نمی‌کند؛ ستون منتقل و در حافظه جمع می‌شود.
        var lifetimeValues = await lifetimeQuery.Select(e => e.Amount).ToListAsync();
        var lifetime = lifetimeValues.Sum();

        var invoiceCount = entries.Where(e => e.Kind == CommissionEntryKind.Accrual && e.ReversalDate == null)
            .Select(e => e.TransactionId).Distinct().Count();

        var settings = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync();
        var debitAccount = settings?.CommissionPayableAccountId ?? settings?.CommissionExpenseAccountId;
        var accountTitles = await _db.AccAccounts.AsNoTracking()
            .Where(a => (debitAccount != null && a.Id == debitAccount) ||
                        (settings != null && settings.CommissionExpenseAccountId != null && a.Id == settings.CommissionExpenseAccountId))
            .Select(a => new { a.Id, a.Name }).ToListAsync();

        // فاکتورهای دارای معرف که هنوز پورسانتشان قفل نشده (فاکتورهای پیش از این قابلیت)
        var missing = await _db.Transactions.AsNoTracking()
            .Where(t => t.Type == TransactionType.Sale && t.ReferrerId != null && t.ReferrerId > 0 &&
                        t.Date >= from && t.Date <= EndOfDay(to))
            .Where(t => !_db.ShopCommissionEntries.Any(e => e.TransactionId == t.Id &&
                        e.Kind == CommissionEntryKind.Accrual && e.ReversalDate == null))
            .CountAsync();

        var paymentDocs = await _db.ReferrerPayments.AsNoTracking()
            .Where(p => p.VisitorUserId == null)
            .Where(p => p.Date >= from && p.Date <= EndOfDay(to))
            .Select(p => new { p.Id, p.Status }).ToListAsync();

        return new CommissionOverviewDto
        {
            From = from,
            To = to,
            Accrued = decimal.Round(accrued, 2),
            Paid = decimal.Round(paid, 2),
            Balance = decimal.Round(balance, 2),
            LifetimeBalance = decimal.Round(lifetime, 2),
            InvoiceCount = invoiceCount,
            PaymentCount = paymentDocs.Count(p => p.Status == CommissionDocStatus.Posted),
            ReversedPaymentCount = paymentDocs.Count(p => p.Status == CommissionDocStatus.Reversed),
            ReferrerCount = entries.Select(e => e.ReferrerId).Distinct().Count(),
            ReferrerWithDebtCount = entries.GroupBy(e => e.ReferrerId).Count(g => g.Sum(x => x.Amount) > 0.005m),
            AccountingVoucherReady = debitAccount is > 0,
            ExpenseAccountTitle = accountTitles.FirstOrDefault(a => a.Id == settings?.CommissionExpenseAccountId)?.Name,
            PayableAccountTitle = accountTitles.FirstOrDefault(a => a.Id == settings?.CommissionPayableAccountId)?.Name,
            MissingAccrualCount = missing,
            StaleAccrualCount = 0,
        };
    }

    /// <summary>ردیف گزارش به تفکیک معرف.</summary>
    public async Task<List<CommissionSummaryRow>> GetSummaryRowsAsync(DateTime from, DateTime to, int? referrerId = null)
    {
        var q = _db.ShopCommissionEntries.AsNoTracking().Where(e => e.VisitorUserId == null).Where(e => e.Date >= from && e.Date <= EndOfDay(to));
        if (referrerId is > 0) q = q.Where(e => e.ReferrerId == referrerId);
        var entries = await q.Select(e => new
        {
            e.ReferrerId, e.Kind, e.Amount, e.TransactionId, e.PaymentId, e.Date,
            e.GoodsCommission, e.ServiceCommission, e.ReversalDate
        }).ToListAsync();
        if (entries.Count == 0) return new List<CommissionSummaryRow>();

        var refIds = entries.Select(e => e.ReferrerId).Distinct().ToList();
        var referrers = await _db.Referrers.AsNoTracking().Where(r => refIds.Contains(r.Id))
            .Select(r => new CommissionSummaryRow
            {
                ReferrerId = r.Id,
                ReferrerName = r.Name,
                Phone = r.Phone,
                CardNumber = r.CardNumber,
                Iban = r.Iban,
                IsActive = r.IsActive,
                GoodsPercent = r.GoodsCommissionPercent,
                ServicePercent = r.ServiceCommissionPercent
            }).ToListAsync();
        var byId = referrers.ToDictionary(r => r.ReferrerId);

        var lifetimeRows = await _db.ShopCommissionEntries.AsNoTracking()
            .Where(e => refIds.Contains(e.ReferrerId) && e.Date <= EndOfDay(to))
            .Select(e => new { e.ReferrerId, e.Amount }).ToListAsync();
        var lifetime = lifetimeRows.GroupBy(x => x.ReferrerId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var invoiceIds = entries.Where(e => e.Kind == CommissionEntryKind.Accrual && e.TransactionId.HasValue)
            .Select(e => e.TransactionId!.Value).Distinct().ToList();
        var invoiceAmounts = invoiceIds.Count == 0
            ? new Dictionary<int, decimal>()
            : await _db.Transactions.AsNoTracking().Where(t => invoiceIds.Contains(t.Id))
                .Select(t => new { t.Id, t.Amount }).ToDictionaryAsync(t => t.Id, t => t.Amount);

        var result = new List<CommissionSummaryRow>();
        foreach (var group in entries.GroupBy(e => e.ReferrerId))
        {
            var row = byId.TryGetValue(group.Key, out var meta)
                ? meta
                : new CommissionSummaryRow { ReferrerId = group.Key, ReferrerName = "(معرف حذف‌شده)" };
            var items = group.ToList();

            var accrualSide = items.Where(e => e.Kind == CommissionEntryKind.Accrual ||
                                               (e.Kind == CommissionEntryKind.Reversal && e.TransactionId.HasValue)).ToList();
            var paymentSide = items.Where(e => e.Kind == CommissionEntryKind.Payment ||
                                               (e.Kind == CommissionEntryKind.Reversal && e.PaymentId.HasValue)).ToList();
            row.GoodsCommission = decimal.Round(accrualSide.Sum(e => e.GoodsCommission), 2);
            row.ServiceCommission = decimal.Round(accrualSide.Sum(e => e.ServiceCommission), 2);
            row.Accrued = decimal.Round(accrualSide.Sum(e => e.Amount), 2);
            row.Paid = decimal.Round(-paymentSide.Sum(e => e.Amount), 2);
            row.Balance = decimal.Round(items.Sum(e => e.Amount), 2);
            row.LifetimeBalance = decimal.Round(lifetime.TryGetValue(group.Key, out var life) ? life : items.Sum(e => e.Amount), 2);

            var accrualLines = items.Where(e => e.Kind == CommissionEntryKind.Accrual && e.ReversalDate == null).ToList();
            var invoiced = accrualLines.Where(e => e.TransactionId.HasValue).Select(e => e.TransactionId!.Value).Distinct().ToList();
            row.InvoiceCount = invoiced.Count;
            row.SalesAmount = decimal.Round(invoiced.Sum(id => invoiceAmounts.TryGetValue(id, out var amount) ? amount : 0m), 2);
            row.PaymentCount = items.Where(e => e.Kind == CommissionEntryKind.Payment).Select(e => e.PaymentId).Distinct().Count();
            row.LastAccrualDate = accrualLines.Count > 0 ? accrualLines.Max(e => e.Date) : null;
            var payments = items.Where(e => e.Kind == CommissionEntryKind.Payment).ToList();
            row.LastPaymentDate = payments.Count > 0 ? payments.Max(e => e.Date) : null;

            result.Add(row);
        }

        return result.OrderByDescending(r => r.LifetimeBalance).ThenBy(r => r.ReferrerName).ToList();
    }

    /// <summary>همهٔ معرف‌های فعال/غیرفعال با ماندهٔ قفل‌شدهٔ دفتر (برای فرم پرداخت).</summary>
    public async Task<List<CommissionSummaryRow>> GetReferrerBalancesAsync()
    {
        var referrers = await _db.Referrers.AsNoTracking()
            .Select(r => new CommissionSummaryRow
            {
                ReferrerId = r.Id,
                ReferrerName = r.Name,
                Phone = r.Phone,
                CardNumber = r.CardNumber,
                Iban = r.Iban,
                IsActive = r.IsActive,
                GoodsPercent = r.GoodsCommissionPercent,
                ServicePercent = r.ServiceCommissionPercent
            }).ToListAsync();

        var balanceRows = await _db.ShopCommissionEntries.AsNoTracking()
            .Where(e => e.VisitorUserId == null)
            .Select(e => new { e.ReferrerId, e.Amount }).ToListAsync();
        var balances = balanceRows.GroupBy(x => x.ReferrerId)
            .ToDictionary(g => g.Key, g => new { Balance = g.Sum(x => x.Amount), Count = g.Count() });

        foreach (var row in referrers)
        {
            if (!balances.TryGetValue(row.ReferrerId, out var agg)) continue;
            row.LifetimeBalance = decimal.Round(agg.Balance, 2);
            row.Balance = row.LifetimeBalance;
        }

        return referrers.OrderByDescending(r => r.LifetimeBalance).ThenBy(r => r.ReferrerName).ToList();
    }

    // ==========================================================
    //  اسناد پرداخت
    // ==========================================================

    public async Task<CommissionPaymentPage> GetPaymentsAsync(CommissionFilter filter)
    {
        filter ??= new CommissionFilter();
        var (from, to) = Normalize(filter.From, filter.To);
        var pageSize = filter.PageSize is > 0 and <= 500 ? filter.PageSize : 50;
        var page = filter.Page is > 0 ? filter.Page : 1;

        var q = _db.ReferrerPayments.AsNoTracking().Where(p => p.VisitorUserId == null)
            .Where(p => p.Date >= from && p.Date <= EndOfDay(to));
        if (filter.ReferrerId is > 0) q = q.Where(p => p.ReferrerId == filter.ReferrerId);
        var status = (filter.Status ?? "all").Trim().ToLowerInvariant();
        if (status == "posted") q = q.Where(p => p.Status == CommissionDocStatus.Posted);
        else if (status == "reversed") q = q.Where(p => p.Status == CommissionDocStatus.Reversed);

        var total = await q.CountAsync();
        var amountRows = await q.Select(p => new { p.Status, p.Amount }).ToListAsync();
        var amount = amountRows.Where(p => p.Status == CommissionDocStatus.Posted).Sum(p => p.Amount);
        var reversedAmount = amountRows.Where(p => p.Status == CommissionDocStatus.Reversed).Sum(p => p.Amount);
        var rows = await q.OrderByDescending(p => p.Date).ThenByDescending(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

        var refIds = rows.Select(p => p.ReferrerId).Distinct().ToList();
        var names = await _db.Referrers.AsNoTracking().Where(r => refIds.Contains(r.Id))
            .Select(r => new { r.Id, r.Name }).ToDictionaryAsync(r => r.Id, r => r.Name);
        var accountIds = rows.Where(p => p.TrsAccountId.HasValue).Select(p => p.TrsAccountId!.Value).Distinct().ToList();
        var accounts = await _db.TrsAccounts.AsNoTracking().Where(a => accountIds.Contains(a.Id))
            .Select(a => new { a.Id, a.Name }).ToDictionaryAsync(a => a.Id, a => a.Name);
        var voucherIds = rows.Where(p => p.AccVoucherId.HasValue).Select(p => p.AccVoucherId!.Value).Distinct().ToList();
        var vouchers = await _db.AccVouchers.AsNoTracking().Where(v => voucherIds.Contains(v.Id))
            .Select(v => new { v.Id, v.Number }).ToDictionaryAsync(v => v.Id, v => v.Number);

        return new CommissionPaymentPage
        {
            Total = total,
            TotalAmount = decimal.Round(amount, 2),
            ReversedAmount = decimal.Round(reversedAmount, 2),
            Items = rows.Select(p => ToPaymentDto(p, names, accounts, vouchers)).ToList()
        };
    }

    private static CommissionPaymentDto ToPaymentDto(Db.ReferrerPayment p, Dictionary<int, string> names,
        Dictionary<int, string> accounts, Dictionary<int, int> vouchers) => new()
    {
        Id = p.Id,
        Number = p.Number,
        ReferrerId = p.ReferrerId,
        ReferrerName = names.TryGetValue(p.ReferrerId, out var n) ? n : "",
        Amount = p.Amount,
        Date = p.Date,
        TrsAccountId = p.TrsAccountId,
        TrsAccountName = p.TrsAccountId.HasValue && accounts.TryGetValue(p.TrsAccountId.Value, out var an) ? an : null,
        TrackingNumber = p.TrackingNumber,
        Description = p.Description,
        Status = p.Status,
        StatusTitle = p.Status == CommissionDocStatus.Posted ? "ثبت‌شده" : "ابطال‌شده",
        TrsVoucherId = p.TrsVoucherId,
        AccVoucherId = p.AccVoucherId,
        AccVoucherNumber = p.AccVoucherId.HasValue && vouchers.TryGetValue(p.AccVoucherId.Value, out var vn)
            ? $"حسابداری {vn}" : null,
        ReversalDate = p.ReversalDate,
        ReversalReason = p.ReversalReason,
        ReversedBy = p.ReversedBy,
        ReversalTrsVoucherId = p.ReversalTrsVoucherId,
        ReversalAccVoucherId = p.ReversalAccVoucherId,
        BatchKey = p.BatchKey,
        NotifyState = p.NotifyState,
        NotifiedAt = p.NotifiedAt,
        NotifiedTo = p.NotifiedTo,
        CreatedBy = p.CreatedBy,
        CreatedAt = p.CreatedAt
    };

    /// <summary>صندوق/بانک‌های فعال شرکت جاری برای پرداخت + ماندهٔ جاری.</summary>
    public async Task<List<CommissionAccountOption>> GetAccountsAsync()
    {
        var entities = await SaleChequeTreasuryGuard.ListCompanyAccountsAsync(_db);
        var accounts = entities
            .Select(a => new CommissionAccountOption
            {
                Id = a.Id,
                Name = a.Name,
                Code = a.Code,
                KindTitle = a.Kind == TreasuryAccountKind.Cash ? "صندوق"
                    : a.Kind == TreasuryAccountKind.Bank ? "بانک" : "کارتخوان",
                HasAccountingAccount = a.AccountId != null
            }).ToList();

        if (accounts.Count == 0) return accounts;

        try
        {
            var balances = await TreasuryBalanceCalculator.CalculateAsync(_db, accounts.Select(a => a.Id).ToList());
            foreach (var account in accounts)
                if (balances.TryGetValue(account.Id, out var balance)) account.Balance = decimal.Round(balance.Amount, 2);
        }
        catch
        {
            // محاسبهٔ مانده (کنترل‌های سخت‌گیرانهٔ گردش نقدی) نباید فرم پرداخت را از کار بیندازد؛
            // در این حالت مانده صفر نمایش داده می‌شود و کنترل نهایی در سرور انجام می‌شود.
        }

        return accounts;
    }

    /// <summary>
    /// ثبت پرداخت پورسانت: کنترل ماندهٔ معرف، سند پرداخت خزانه (گردش واقعی صندوق/بانک)
    /// و سند حسابداری خودکار (اگر حساب‌ها تنظیم شده باشند).
    /// </summary>
    public async Task<CommissionPaymentResultDto> AddPaymentAsync(CommissionPaymentCommand cmd, string? actor)
    {
        if (cmd is null) throw new InvalidOperationException("اطلاعات پرداخت ارسال نشده است.");
        if (cmd.ReferrerId <= 0) throw new InvalidOperationException("معرف را انتخاب کنید.");
        if (cmd.Amount <= 0) throw new InvalidOperationException("مبلغ پرداخت باید بزرگ‌تر از صفر باشد.");
        if (decimal.Round(cmd.Amount, 2) != cmd.Amount)
            throw new InvalidOperationException("مبلغ پرداخت حداکثر دو رقم اعشار دارد.");
        if (cmd.TrsAccountId <= 0) throw new InvalidOperationException("صندوق یا بانک پرداخت‌کننده را انتخاب کنید.");

        var date = cmd.Date == default ? DateTime.Today : cmd.Date.Date;
        var referrer = await _db.Referrers.AsNoTracking().FirstOrDefaultAsync(r => r.Id == cmd.ReferrerId)
            ?? throw new InvalidOperationException("معرف یافت نشد.");

        // ضد ثبت تکراری (دوبار کلیک یا ارسال مجدد)
        if (cmd.OperationId is Guid operationId && operationId != Guid.Empty)
        {
            var existing = await _db.ReferrerPayments.AsNoTracking()
                .FirstOrDefaultAsync(p => p.OperationId == operationId);
            if (existing is not null)
                return new CommissionPaymentResultDto
                {
                    Payment = ToPaymentDto(existing, new() { [referrer.Id] = referrer.Name }, new(), new()),
                    Balance = await ShopCommissionLedger.BalanceAsync(_db, referrer.Id),
                    VoucherSkipped = existing.AccVoucherId is null
                };
        }

        await EnsurePeriodOpenAsync(date);

        await using var trx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var account = await _db.TrsAccounts.FirstOrDefaultAsync(a => a.Id == cmd.TrsAccountId)
                ?? throw new InvalidOperationException("صندوق/بانک پرداخت‌کننده یافت نشد.");
            var details = await CreatePaymentCoreAsync(referrer, account, cmd.Amount, date, cmd.TrackingNumber,
                cmd.Description, cmd.OperationId, batchKey: null, actor);
            await trx.CommitAsync();
            return details;
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await trx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// هستهٔ ثبت پرداخت (مشترک بین پرداخت تک‌نفره و گروهی): کنترل مانده، سند خزانه،
    /// سند حسابداری تسویهٔ بدهی، سند پرداخت و سطر منفی دفتر.
    /// باید داخل تراکنش Serializable صدا زده شود.
    /// </summary>
    private async Task<CommissionPaymentResultDto> CreatePaymentCoreAsync(Db.Referrer referrer, Db.TrsAccount account,
        decimal amount, DateTime date, string? trackingNumber, string? description, Guid? operationId,
        Guid? batchKey, string? actor)
    {
        if (!referrer.IsActive)
            throw new InvalidOperationException($"معرف «{referrer.Name}» غیرفعال است؛ پرداخت پورسانت برای او مجاز نیست.");
        await SaleChequeTreasuryGuard.VerifyCompanyOwnershipAsync(_db, account, referrer.CompanyId);
        if (!account.IsActive)
            throw new InvalidOperationException("صندوق/بانک انتخاب‌شده غیرفعال است.");

        var balance = await ShopCommissionLedger.BalanceAsync(_db, referrer.Id);
        if (amount > balance)
            throw new InvalidOperationException(
                $"مبلغ پرداخت ({amount:N0} ریال) از ماندهٔ پورسانت «{referrer.Name}» ({balance:N0} ریال) بیشتر است؛ " +
                "ابتدا پورسانت فاکتورها را بازسازی یا مبلغ را اصلاح کنید.");

        var accountBalance = await TreasuryBalanceCalculator.GetAmountAsync(_db, account.Id);
        if (accountBalance.HasValue && accountBalance.Value < amount)
            throw new InvalidOperationException(
                $"ماندهٔ «{account.Name}» ({accountBalance.Value:N0} ریال) برای این پرداخت کافی نیست.");

        var now = DateTime.Now;

        // ---------- ۱) سند پرداخت خزانه ----------
        var lastNumber = await _db.TrsVouchers.Where(v => v.Kind == TreasuryKind.Payment)
            .Select(v => (int?)v.Number).MaxAsync() ?? 0;
        var method = account.Kind switch
        {
            TreasuryAccountKind.Cash => PayMethod.Cash,
            TreasuryAccountKind.Pos => PayMethod.Card,
            _ => PayMethod.Transfer
        };
        var voucher = new TrsVoucher
        {
            CompanyId = account.CompanyId ?? _db.ActiveCompanyId,
            Number = lastNumber + 1,
            Kind = TreasuryKind.Payment,
            Date = date,
            Description = ShopCommissionLedger.Truncate($"پرداخت پورسانت — {referrer.Name}", 600),
            RefNumber = ShopCommissionLedger.Truncate(trackingNumber, 60),
            Status = TreasuryStatus.Confirmed,
            TotalAmount = amount,
            CashAmount = amount,
            CreatedBy = actor,
            CreatedAt = now,
            ConfirmedBy = actor,
            ConfirmedAt = now,
            Lines =
            {
                new TrsVoucherLine
                {
                    RowNo = 1,
                    Method = method,
                    TrsAccountId = account.Id,
                    Amount = amount,
                    RefNumber = ShopCommissionLedger.Truncate(trackingNumber, 60),
                    Description = ShopCommissionLedger.Truncate($"پورسانت {referrer.Name}", 500)
                }
            }
        };
        _db.TrsVouchers.Add(voucher);
        await _db.SaveChangesAsync();

        // ---------- ۲) سند پرداخت ----------
        var count = await _db.ReferrerPayments.CountAsync();
        string number;
        do { number = $"PY-{++count:0000}"; }
        while (await _db.ReferrerPayments.AnyAsync(p => p.Number == number));

        var payment = new Db.ReferrerPayment
        {
            CompanyId = _db.ActiveCompanyId,
            ReferrerId = referrer.Id,
            Number = number,
            Amount = amount,
            Date = date,
            Description = ShopCommissionLedger.Truncate(description, 300),
            TrsAccountId = account.Id,
            TrsVoucherId = voucher.Id,
            TrackingNumber = ShopCommissionLedger.Truncate(trackingNumber, 60),
            Status = CommissionDocStatus.Posted,
            OperationId = operationId is Guid op && op != Guid.Empty ? op : Guid.NewGuid(),
            BatchKey = batchKey,
            CreatedBy = actor,
            CreatedAt = now
        };
        _db.ReferrerPayments.Add(payment);
        await _db.SaveChangesAsync();

        // ---------- ۳) سند حسابداری تسویهٔ بدهی پورسانت ----------
        var (accVoucherId, voucherNote) = await ShopCommissionVouchers.PayAsync(_db, date, amount, account.Id,
            payment.Number, $"پرداخت پورسانت {referrer.Name} — سند {payment.Number}", actor);
        payment.AccVoucherId = accVoucherId;
        await _db.SaveChangesAsync();

        // ---------- ۴) سطر دفتر پورسانت (منفی = کاهش مانده) ----------
        _db.ShopCommissionEntries.Add(new ShopCommissionEntry
        {
            CompanyId = payment.CompanyId,
            ReferrerId = referrer.Id,
            Kind = CommissionEntryKind.Payment,
            Amount = -amount,
            Date = date,
            PaymentId = payment.Id,
            PaymentNumber = payment.Number,
            Description = ShopCommissionLedger.Truncate(
                string.IsNullOrWhiteSpace(description) ? $"پرداخت پورسانت — {account.Name}" : description, 400),
            OperationId = Guid.NewGuid(),
            CreatedAt = now,
            CreatedBy = actor
        });
        await _db.SaveChangesAsync();

        var voucherNumbers = new Dictionary<int, int>();
        if (accVoucherId is > 0)
        {
            var vn = await _db.AccVouchers.AsNoTracking().Where(v => v.Id == accVoucherId.Value)
                .Select(v => v.Number).FirstOrDefaultAsync();
            if (vn > 0) voucherNumbers[accVoucherId.Value] = vn;
        }

        return new CommissionPaymentResultDto
        {
            Payment = ToPaymentDto(payment, new() { [referrer.Id] = referrer.Name },
                new() { [account.Id] = account.Name }, voucherNumbers),
            Balance = decimal.Round(balance - amount, 2),
            VoucherSkipped = accVoucherId is null,
            VoucherNote = voucherNote
        };
    }

    /// <summary>
    /// پرداخت پورسانت یک ویزیتور از صندوق/بانک فروشگاه. همان مسیر پرداخت معرف است (سند خزانه، سند پرداخت PY-،
    /// سطر منفی دفتر) با یک تفاوت: هیچ سند حسابداری ERP ساخته یا خوانده نمی‌شود.
    /// </summary>
    public async Task<CommissionPaymentResultDto> AddVisitorPaymentAsync(VisitorPaymentCommand cmd, string? actor)
    {
        if (cmd is null) throw new InvalidOperationException("اطلاعات پرداخت ارسال نشده است.");
        if (cmd.UserId <= 0) throw new InvalidOperationException("ویزیتور را انتخاب کنید.");
        if (cmd.Amount <= 0) throw new InvalidOperationException("مبلغ پرداخت باید بزرگ‌تر از صفر باشد.");
        if (decimal.Round(cmd.Amount, 2) != cmd.Amount)
            throw new InvalidOperationException("مبلغ پرداخت حداکثر دو رقم اعشار دارد.");
        if (cmd.TrsAccountId <= 0) throw new InvalidOperationException("صندوق یا بانک پرداخت‌کننده را انتخاب کنید.");
        if (_db.ActiveCompanyId is not > 0) throw new InvalidOperationException("شرکت فعال انتخاب نشده است.");
        var companyId = _db.ActiveCompanyId.Value;

        var date = cmd.Date == default ? DateTime.Today : cmd.Date.Date;
        var visitor = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == cmd.UserId)
            ?? throw new InvalidOperationException("ویزیتور یافت نشد.");
        var hasRates = await _db.ShopVisitorDiscounts.AsNoTracking()
            .AnyAsync(x => x.CompanyId == companyId && x.UserId == cmd.UserId);
        if (!hasRates)
            throw new InvalidOperationException("این کاربر در تنظیمات ویزیتورهای شرکت تعریف نشده است.");
        var visitorName = string.IsNullOrWhiteSpace($"{visitor.FirstName} {visitor.LastName}".Trim())
            ? visitor.Username : $"{visitor.FirstName} {visitor.LastName}".Trim();

        // ضد ثبت تکراری (دوبار کلیک یا ارسال مجدد)
        if (cmd.OperationId is Guid operationId && operationId != Guid.Empty)
        {
            var existing = await _db.ReferrerPayments.AsNoTracking()
                .FirstOrDefaultAsync(p => p.OperationId == operationId);
            if (existing is not null)
                return new CommissionPaymentResultDto
                {
                    Payment = ToPaymentDto(existing, new(), new(), new()),
                    Balance = await ShopCommissionLedger.VisitorBalanceAsync(_db, cmd.UserId),
                    VoucherSkipped = true
                };
        }

        await EnsurePeriodOpenAsync(date);

        await using var trx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var account = await _db.TrsAccounts.FirstOrDefaultAsync(a => a.Id == cmd.TrsAccountId)
                ?? throw new InvalidOperationException("صندوق/بانک پرداخت‌کننده یافت نشد.");
            await SaleChequeTreasuryGuard.VerifyCompanyOwnershipAsync(_db, account, companyId);
            if (!account.IsActive)
                throw new InvalidOperationException("صندوق/بانک انتخاب‌شده غیرفعال است.");

            var balance = await ShopCommissionLedger.VisitorBalanceAsync(_db, cmd.UserId);
            if (cmd.Amount > balance)
                throw new InvalidOperationException(
                    $"مبلغ پرداخت ({cmd.Amount:N0} ریال) از ماندهٔ پورسانت «{visitorName}» ({balance:N0} ریال) بیشتر است.");

            var accountBalance = await TreasuryBalanceCalculator.GetAmountAsync(_db, account.Id);
            if (accountBalance.HasValue && accountBalance.Value < cmd.Amount)
                throw new InvalidOperationException(
                    $"ماندهٔ «{account.Name}» ({accountBalance.Value:N0} ریال) برای این پرداخت کافی نیست.");

            var amount = cmd.Amount;
            var now = DateTime.Now;

            // ---------- ۱) سند پرداخت خزانه فروشگاه ----------
            var lastNumber = await _db.TrsVouchers.Where(v => v.Kind == TreasuryKind.Payment)
                .Select(v => (int?)v.Number).MaxAsync() ?? 0;
            var method = account.Kind switch
            {
                TreasuryAccountKind.Cash => PayMethod.Cash,
                TreasuryAccountKind.Pos => PayMethod.Card,
                _ => PayMethod.Transfer
            };
            var voucher = new TrsVoucher
            {
                CompanyId = account.CompanyId ?? companyId,
                Number = lastNumber + 1,
                Kind = TreasuryKind.Payment,
                Date = date,
                Description = ShopCommissionLedger.Truncate($"پرداخت پورسانت ویزیتور — {visitorName}", 600),
                RefNumber = ShopCommissionLedger.Truncate(cmd.TrackingNumber, 60),
                Status = TreasuryStatus.Confirmed,
                TotalAmount = amount,
                CashAmount = amount,
                CreatedBy = actor,
                CreatedAt = now,
                ConfirmedBy = actor,
                ConfirmedAt = now,
                Lines =
                {
                    new TrsVoucherLine
                    {
                        RowNo = 1,
                        Method = method,
                        TrsAccountId = account.Id,
                        Amount = amount,
                        RefNumber = ShopCommissionLedger.Truncate(cmd.TrackingNumber, 60),
                        Description = ShopCommissionLedger.Truncate($"پورسانت ویزیتور {visitorName}", 500)
                    }
                }
            };
            _db.TrsVouchers.Add(voucher);
            await _db.SaveChangesAsync();

            // ---------- ۲) سند پرداخت پورسانت (شمارهٔ مشترک PY-) ----------
            var count = await _db.ReferrerPayments.CountAsync();
            string number;
            do { number = $"PY-{++count:0000}"; }
            while (await _db.ReferrerPayments.AnyAsync(p => p.Number == number));

            var payment = new Db.ReferrerPayment
            {
                CompanyId = companyId,
                ReferrerId = 0,
                VisitorUserId = cmd.UserId,
                Number = number,
                Amount = amount,
                Date = date,
                Description = ShopCommissionLedger.Truncate(cmd.Description, 300),
                TrsAccountId = account.Id,
                TrsVoucherId = voucher.Id,
                TrackingNumber = ShopCommissionLedger.Truncate(cmd.TrackingNumber, 60),
                Status = CommissionDocStatus.Posted,
                OperationId = cmd.OperationId is Guid op && op != Guid.Empty ? op : Guid.NewGuid(),
                CreatedBy = actor,
                CreatedAt = now
            };
            _db.ReferrerPayments.Add(payment);
            await _db.SaveChangesAsync();

            // ---------- ۳) سطر دفتر پورسانت (منفی = کاهش مانده ویزیتور). هیچ سند ERP ساخته نمی‌شود. ----------
            _db.ShopCommissionEntries.Add(new ShopCommissionEntry
            {
                CompanyId = companyId,
                ReferrerId = 0,
                VisitorUserId = cmd.UserId,
                Kind = CommissionEntryKind.Payment,
                Amount = -amount,
                Date = date,
                PaymentId = payment.Id,
                PaymentNumber = payment.Number,
                Description = ShopCommissionLedger.Truncate(
                    string.IsNullOrWhiteSpace(cmd.Description) ? $"پرداخت پورسانت ویزیتور — {account.Name}" : cmd.Description, 400),
                OperationId = Guid.NewGuid(),
                CreatedAt = now,
                CreatedBy = actor
            });
            await _db.SaveChangesAsync();
            await trx.CommitAsync();

            return new CommissionPaymentResultDto
            {
                Payment = ToPaymentDto(payment, new(), new() { [account.Id] = account.Name }, new()),
                Balance = decimal.Round(balance - amount, 2),
                VoucherSkipped = true,
                VoucherNote = "پرداخت ویزیتور بدون سند حسابداری ERP ثبت شد."
            };
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await trx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    // ==========================================================
    //  پورسانت ویزیتور: فهرست، سوابق پرداخت و کارت حساب
    // ==========================================================

    private async Task<string> VisitorDisplayNameAsync(int userId)
    {
        var u = await _db.Users.AsNoTracking().Where(x => x.Id == userId)
            .Select(x => new { x.Username, x.FirstName, x.LastName }).FirstOrDefaultAsync();
        if (u is null) return $"#{userId}";
        var full = $"{u.FirstName} {u.LastName}".Trim();
        return string.IsNullOrWhiteSpace(full) ? u.Username : full;
    }

    /// <summary>فهرست ویزیتورهای تعریف‌شدهٔ شرکت فعال با نرخ‌ها و مانده پورسانت.</summary>
    public async Task<List<VisitorCommissionRow>> GetVisitorBalancesAsync()
    {
        if (_db.ActiveCompanyId is not > 0) throw new InvalidOperationException("شرکت فعال انتخاب نشده است.");
        var companyId = _db.ActiveCompanyId.Value;
        var rates = await _db.ShopVisitorDiscounts.AsNoTracking()
            .Where(x => x.CompanyId == companyId).ToListAsync();
        if (rates.Count == 0) return new();

        var ids = rates.Select(x => x.UserId).ToList();
        var users = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.Username, u.FirstName, u.LastName }).ToListAsync();
        var balances = await _db.ShopCommissionEntries.AsNoTracking()
            .Where(e => e.VisitorUserId != null && ids.Contains(e.VisitorUserId.Value))
            .Select(e => new { Visitor = e.VisitorUserId!.Value, e.Amount }).ToListAsync();
        var balanceMap = balances.GroupBy(x => x.Visitor)
            .ToDictionary(g => g.Key, g => decimal.Round(g.Sum(x => x.Amount), 2));

        var result = new List<VisitorCommissionRow>();
        foreach (var r in rates)
        {
            var u = users.FirstOrDefault(x => x.Id == r.UserId);
            var full = u is null ? "" : $"{u.FirstName} {u.LastName}".Trim();
            result.Add(new VisitorCommissionRow
            {
                UserId = r.UserId,
                UserName = u is null ? $"#{r.UserId}" : (string.IsNullOrWhiteSpace(full) ? u.Username : full),
                GoodsPercent = r.GoodsCommissionPercent,
                ServicePercent = r.ServiceCommissionPercent,
                Balance = balanceMap.TryGetValue(r.UserId, out var b) ? b : 0m
            });
        }
        return result.OrderBy(x => x.UserName).ToList();
    }

    /// <summary>سوابق پرداخت پورسانت یک ویزیتور (جدیدترین اول).</summary>
    public async Task<List<CommissionPaymentDto>> GetVisitorPaymentsAsync(int userId)
    {
        var list = await _db.ReferrerPayments.AsNoTracking()
            .Where(p => p.VisitorUserId == userId)
            .OrderByDescending(p => p.Date).ThenByDescending(p => p.Id)
            .Take(200).ToListAsync();
        var accountIds = list.Where(p => p.TrsAccountId is > 0).Select(p => p.TrsAccountId!.Value).Distinct().ToList();
        var accounts = accountIds.Count == 0
            ? new Dictionary<int, string>()
            : await _db.TrsAccounts.AsNoTracking().Where(a => accountIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Name);
        return list.Select(p => ToPaymentDto(p, new(), accounts, new())).ToList();
    }

    /// <summary>کارت حساب پورسانت یک ویزیتور: ماندهٔ ابتدای بازه، ریز سطرها و ماندهٔ پایان.</summary>
    public async Task<VisitorStatementDto> GetVisitorStatementAsync(int userId, DateTime? from, DateTime? to)
    {
        var (f, t) = Normalize(from, to);
        var entries = await _db.ShopCommissionEntries.AsNoTracking()
            .Where(e => e.VisitorUserId == userId && e.Date <= EndOfDay(t))
            .OrderBy(e => e.Date).ThenBy(e => e.Id).ToListAsync();

        var opening = decimal.Round(entries.Where(e => e.Date < f).Sum(e => e.Amount), 2);
        var running = opening;
        var rows = new List<VisitorStatementRow>();
        foreach (var e in entries.Where(e => e.Date >= f))
        {
            running = decimal.Round(running + e.Amount, 2);
            rows.Add(new VisitorStatementRow
            {
                Date = e.Date,
                Kind = e.Kind switch
                {
                    CommissionEntryKind.Accrual => "پورسانت",
                    CommissionEntryKind.Payment => "پرداخت",
                    CommissionEntryKind.Reversal => "معکوس",
                    _ => "تعدیل"
                },
                Description = e.Description ?? "",
                Number = e.TransactionNumber ?? e.PaymentNumber,
                Amount = e.Amount,
                Balance = running
            });
        }

        return new VisitorStatementDto
        {
            UserId = userId,
            UserName = await VisitorDisplayNameAsync(userId),
            From = f,
            To = t,
            Opening = opening,
            Closing = running,
            Rows = rows
        };
    }

    /// <summary>
    /// پرداخت گروهی: چند معرف در یک مرحله از یک صندوق/بانک.
    /// اتمی است — اگر یکی رد شود (مثلاً ماندهٔ صندوق کافی نباشد) هیچ سندی ثبت نمی‌شود.
    /// </summary>
    public async Task<CommissionBatchResult> AddBatchAsync(CommissionBatchPaymentCommand cmd, string? actor)
    {
        if (cmd is null) throw new InvalidOperationException("اطلاعات پرداخت گروهی ارسال نشده است.");
        if (cmd.Items is null || cmd.Items.Count == 0)
            throw new InvalidOperationException("حداقل یک معرف برای پرداخت انتخاب کنید.");
        if (cmd.Items.Count > 100) throw new InvalidOperationException("در هر مرحله حداکثر ۱۰۰ معرف قابل پرداخت است.");
        if (cmd.TrsAccountId <= 0) throw new InvalidOperationException("صندوق یا بانک پرداخت‌کننده را انتخاب کنید.");
        if (cmd.Items.Any(i => i.Amount <= 0))
            throw new InvalidOperationException("مبلغ همهٔ ردیف‌ها باید بزرگ‌تر از صفر باشد.");
        if (cmd.Items.GroupBy(i => i.ReferrerId).Any(g => g.Count() > 1))
            throw new InvalidOperationException("هر معرف در یک پرداخت گروهی فقط یک‌بار می‌آید.");

        var date = cmd.Date == default ? DateTime.Today : cmd.Date.Date;
        await EnsurePeriodOpenAsync(date);

        var batchKey = cmd.OperationId is Guid op && op != Guid.Empty ? op : Guid.NewGuid();
        var existing = await _db.ReferrerPayments.AsNoTracking().Where(p => p.BatchKey == batchKey)
            .ToListAsync();
        if (existing.Count > 0)
            throw new InvalidOperationException("این پرداخت گروهی قبلاً ثبت شده است؛ فهرست را دوباره بارگذاری کنید.");

        await using var trx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var account = await _db.TrsAccounts.FirstOrDefaultAsync(a => a.Id == cmd.TrsAccountId)
                ?? throw new InvalidOperationException("صندوق/بانک پرداخت‌کننده یافت نشد.");
            var ids = cmd.Items.Select(i => i.ReferrerId).ToList();
            var referrers = await _db.Referrers.Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id);

            var result = new CommissionBatchResult { BatchKey = batchKey };
            foreach (var item in cmd.Items)
            {
                if (!referrers.TryGetValue(item.ReferrerId, out var referrer))
                {
                    throw new InvalidOperationException($"معرف با شناسهٔ {item.ReferrerId} یافت نشد.");
                }
                var details = await CreatePaymentCoreAsync(referrer, account, item.Amount, date,
                    cmd.TrackingNumber, cmd.Description, null, batchKey, actor);
                result.Payments.Add(details.Payment);
                result.Total += item.Amount;
            }
            await trx.CommitAsync();
            result.Count = result.Payments.Count;
            return result;
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await trx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }


    /// <summary>ابطال پرداخت: سطر معکوس در دفتر + سند دریافت جبرانی خزانه + سند حسابداری معکوس.</summary>
    public async Task<CommissionPaymentDto> ReversePaymentAsync(int id, CommissionReverseCommand cmd, string? actor)
    {
        var reason = (cmd?.Reason ?? "").Trim();
        if (reason.Length < 3) throw new InvalidOperationException("دلیل ابطال سند را بنویسید (حداقل سه حرف).");

        await EnsurePeriodOpenAsync(DateTime.Today);

        await using var trx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var payment = await _db.ReferrerPayments.FirstOrDefaultAsync(p => p.Id == id)
                ?? throw new InvalidOperationException("سند پرداخت یافت نشد.");
            if (payment.Status == CommissionDocStatus.Reversed)
                throw new InvalidOperationException("این سند قبلاً ابطال شده است.");

            var today = DateTime.Today;
            var now = DateTime.Now;

            var entries = await _db.ShopCommissionEntries
                .Where(e => e.PaymentId == payment.Id && e.ReversalDate == null &&
                            (e.Kind == CommissionEntryKind.Payment || e.Kind == CommissionEntryKind.Adjustment))
                .ToListAsync();
            foreach (var entry in entries)
                ShopCommissionLedger.Reverse(entry, today, reason, actor, _db);
            await _db.SaveChangesAsync();

            // سند دریافت جبرانی: پول به همان حساب برمی‌گردد (تاریخچهٔ سند اول دست‌نخورده می‌ماند).
            if (payment.TrsAccountId is > 0)
            {
                var account = await _db.TrsAccounts.FirstOrDefaultAsync(a => a.Id == payment.TrsAccountId.Value);
                if (account is not null)
                {
                    var lastNumber = await _db.TrsVouchers.Where(v => v.Kind == TreasuryKind.Receipt)
                        .Select(v => (int?)v.Number).MaxAsync() ?? 0;
                    var voucher = new TrsVoucher
                    {
                        CompanyId = account.CompanyId ?? _db.ActiveCompanyId,
                        Number = lastNumber + 1,
                        Kind = TreasuryKind.Receipt,
                        Date = today,
                        Description = ShopCommissionLedger.Truncate(
                            $"برگشت پرداخت پورسانت {payment.Number} — {reason}", 600),
                        RefNumber = payment.Number,
                        Status = TreasuryStatus.Confirmed,
                        TotalAmount = payment.Amount,
                        CashAmount = payment.Amount,
                        CreatedBy = actor,
                        CreatedAt = now,
                        ConfirmedBy = actor,
                        ConfirmedAt = now,
                        Lines =
                        {
                            new TrsVoucherLine
                            {
                                RowNo = 1,
                                Method = account.Kind switch
                                {
                                    TreasuryAccountKind.Cash => PayMethod.Cash,
                                    TreasuryAccountKind.Pos => PayMethod.Card,
                                    _ => PayMethod.Transfer
                                },
                                TrsAccountId = account.Id,
                                Amount = payment.Amount,
                                Description = ShopCommissionLedger.Truncate($"ابطال پرداخت پورسانت {payment.Number}", 500)
                            }
                        }
                    };
                    _db.TrsVouchers.Add(voucher);
                    await _db.SaveChangesAsync();
                    payment.ReversalTrsVoucherId = voucher.Id;

                    if (payment.AccVoucherId is > 0)
                        payment.ReversalAccVoucherId = await ShopCommissionVouchers.ReverseAsync(_db,
                            payment.AccVoucherId.Value, ShopCommissionLedger.Truncate($"ابطال پرداخت پورسانت {payment.Number} — {reason}", 300) ?? reason, actor);
                }
            }

            payment.Status = CommissionDocStatus.Reversed;
            payment.ReversalDate = today;
            payment.ReversedAt = now;
            payment.ReversedBy = actor;
            payment.ReversalReason = ShopCommissionLedger.Truncate(reason, 300);
            await _db.SaveChangesAsync();
            await trx.CommitAsync();

            var names = await _db.Referrers.AsNoTracking().Where(r => r.Id == payment.ReferrerId)
                .Select(r => new { r.Id, r.Name }).ToListAsync();
            var accountName = payment.TrsAccountId.HasValue
                ? await _db.TrsAccounts.AsNoTracking().Where(a => a.Id == payment.TrsAccountId.Value)
                    .Select(a => new { a.Id, a.Name }).ToListAsync()
                : new();
            var vIds = new[] { payment.AccVoucherId, payment.ReversalAccVoucherId }
                .Where(x => x is > 0).Select(x => x!.Value).ToList();
            var vNums = vIds.Count == 0
                ? new Dictionary<int, int>()
                : await _db.AccVouchers.AsNoTracking().Where(v => vIds.Contains(v.Id))
                    .Select(v => new { v.Id, v.Number }).ToDictionaryAsync(v => v.Id, v => v.Number);
            return ToPaymentDto(payment,
                names.ToDictionary(x => x.Id, x => x.Name),
                accountName.ToDictionary(x => x.Id, x => x.Name),
                vNums);
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await trx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    // ==========================================================
    //  کارت حساب معرف
    // ==========================================================

    /// <summary>صورت‌حساب (کارت حساب) یک معرف: ماندهٔ ابتدای بازه، ریز سطرها و ماندهٔ پایان.</summary>
    public async Task<CommissionStatementDto> GetStatementAsync(int referrerId, DateTime? from, DateTime? to)
    {
        if (referrerId <= 0) throw new InvalidOperationException("معرف را انتخاب کنید.");
        var (start, end) = Normalize(from, to);
        var referrer = await _db.Referrers.AsNoTracking().FirstOrDefaultAsync(r => r.Id == referrerId)
            ?? throw new InvalidOperationException("معرف یافت نشد.");

        var rows = await _db.ShopCommissionEntries.AsNoTracking()
            .Where(e => e.ReferrerId == referrerId && e.Date <= EndOfDay(end))
            .OrderBy(e => e.Date).ThenBy(e => e.Id).ToListAsync();

        var opening = rows.Where(e => e.Date < start).Sum(e => e.Amount);
        var scoped = rows.Where(e => e.Date >= start).ToList();

        var voucherIds = scoped.Where(e => e.AccVoucherId.HasValue).Select(e => e.AccVoucherId!.Value).Distinct().ToList();
        var voucherNumbers = voucherIds.Count == 0
            ? new Dictionary<int, int>()
            : await _db.AccVouchers.AsNoTracking().Where(v => voucherIds.Contains(v.Id))
                .Select(v => new { v.Id, v.Number }).ToDictionaryAsync(v => v.Id, v => v.Number);

        var dto = new CommissionStatementDto
        {
            ReferrerId = referrer.Id,
            ReferrerName = referrer.Name,
            Phone = referrer.Phone,
            CardNumber = referrer.CardNumber,
            Iban = referrer.Iban,
            GoodsPercent = referrer.GoodsCommissionPercent,
            ServicePercent = referrer.ServiceCommissionPercent,
            From = start,
            To = end,
            OpeningBalance = decimal.Round(opening, 2)
        };

        var running = opening;
        foreach (var e in scoped)
        {
            // ستون‌ها مثل کارت حساب حسابداری: افزایش مانده در «بدهکار» و کاهش در «بستانکار»؛
            // معکوس پرداخت، بدهکار می‌شود (پول برگشته) و معکوس پورسانت، بدهکار منفی.
            var debitSide = e.Kind == CommissionEntryKind.Accrual ||
                            e.Kind == CommissionEntryKind.Adjustment ||
                            (e.Kind == CommissionEntryKind.Reversal && e.PaymentId.HasValue);
            var debit = debitSide ? e.Amount : 0m;
            var credit = debitSide ? 0m : -e.Amount;
            running += e.Amount;
            dto.DebitTotal += debit;
            dto.CreditTotal += credit;
            dto.Lines.Add(new CommissionStatementLine
            {
                Date = e.Date,
                Kind = e.Kind,
                KindTitle = e.Kind switch
                {
                    CommissionEntryKind.Accrual => "پورسانت فاکتور",
                    CommissionEntryKind.Payment => "پرداخت به معرف",
                    CommissionEntryKind.Adjustment => "اصلاح مانده",
                    _ => e.PaymentId.HasValue ? "معکوس پرداخت" : "معکوس پورسانت"
                },
                Reference = e.TransactionNumber ?? e.PaymentNumber,
                Description = e.Description,
                Debit = debit,
                Credit = credit,
                Running = decimal.Round(running, 2),
                PaymentNumber = e.PaymentNumber,
                AccVoucherNumber = e.AccVoucherId.HasValue && voucherNumbers.TryGetValue(e.AccVoucherId.Value, out var vn)
                    ? $"#{vn}" : null
            });
        }

        dto.DebitTotal = decimal.Round(dto.DebitTotal, 2);
        dto.CreditTotal = decimal.Round(dto.CreditTotal, 2);
        dto.ClosingBalance = decimal.Round(opening + dto.DebitTotal - dto.CreditTotal, 2);
        dto.LifetimeBalance = decimal.Round(rows.Sum(e => e.Amount), 2);
        return dto;
    }

    // ==========================================================
    //  اعلان پرداخت به معرف
    // ==========================================================

    /// <summary>
    /// ارسال پیامک اطلاع پرداخت به معرف. اگر سامانهٔ پیامکی تنظیم نشده باشد، متن پیام
    /// برگردانده می‌شود تا واحد مالی آن را دستی بفرستد؛ ثبت پرداخت هرگز به این وابسته نیست.
    /// </summary>
    public async Task<CommissionNotifyResult> NotifyPaymentAsync(int paymentId, string? actor)
    {
        var payment = await _db.ReferrerPayments.FirstOrDefaultAsync(p => p.Id == paymentId)
            ?? throw new InvalidOperationException("سند پرداخت یافت نشد.");
        var referrer = await _db.Referrers.AsNoTracking().FirstOrDefaultAsync(r => r.Id == payment.ReferrerId);
        var result = await SendNotifyCoreAsync(payment, referrer, isBatch: false, actor);
        await _db.SaveChangesAsync();
        return result;
    }

    /// <summary>
    /// اعلان دسته‌ای چند سند پرداخت (حداکثر ۱۰۰ سند). هر سند نتیجهٔ جدا دارد؛
    /// یک شمارهٔ نامعتبر بقیهٔ ارسال‌ها را متوقف نمی‌کند.
    /// </summary>
    public async Task<CommissionNotifyBatchResult> NotifyBatchAsync(CommissionNotifyBatchCommand cmd, string? actor)
    {
        if (cmd?.PaymentIds is null || cmd.PaymentIds.Count == 0)
            throw new InvalidOperationException("حداقل یک سند پرداخت را انتخاب کنید.");
        var ids = cmd.PaymentIds.Distinct().ToList();
        if (ids.Count > 100) throw new InvalidOperationException("در هر مرحله حداکثر ۱۰۰ سند اعلان می‌شود.");

        var payments = await _db.ReferrerPayments.Where(p => ids.Contains(p.Id)).ToListAsync();
        if (payments.Count == 0) throw new InvalidOperationException("سند پرداختی برای اعلان یافت نشد.");

        var referrers = await _db.Referrers.AsNoTracking()
            .Where(r => payments.Select(p => p.ReferrerId).Contains(r.Id))
            .Select(r => new { r.Id, r.Name, r.Phone, r.CardNumber, r.Iban })
            .ToListAsync();
        var map = referrers.ToDictionary(r => r.Id);

        var batch = new CommissionNotifyBatchResult();
        foreach (var payment in payments.OrderBy(p => p.Number))
        {
            map.TryGetValue(payment.ReferrerId, out var r);
            var referrer = r is null
                ? null
                : new Db.Referrer { Id = r.Id, Name = r.Name, Phone = r.Phone, CardNumber = r.CardNumber, Iban = r.Iban };
            var result = await SendNotifyCoreAsync(payment, referrer, isBatch: true, actor);
            batch.Results.Add(result);
            batch.Attempted++;
            if (result.Sent) batch.Sent++; else batch.Failed++;
        }
        await _db.SaveChangesAsync();

        batch.Message = batch.Sent > 0
            ? $"{batch.Sent} پیام از {batch.Attempted} سند ارسال شد."
            : "هیچ پیامی ارسال نشد؛ سامانهٔ پیامکی تنظیم نشده یا شمارهٔ معرف‌ها ناقص است.";
        return batch;
    }

    /// <summary>سابقهٔ اعلان‌ها برای گزارش ارسال/تحویل.</summary>
    public async Task<List<CommissionNotifyLogDto>> GetNotifyLogsAsync(DateTime? from, DateTime? to, int take = 50)
    {
        var (start, end) = Normalize(from, to);
        var logs = await _db.ShopCommissionNotifyLogs.AsNoTracking()
            .Where(l => l.CreatedAt >= start && l.CreatedAt <= end.Date.AddDays(1))
            .OrderByDescending(l => l.Id)
            .Take(take is > 0 and <= 500 ? take : 50)
            .ToListAsync();
        return logs.Select(l => new CommissionNotifyLogDto
        {
            Id = l.Id,
            PaymentId = l.PaymentId,
            ReferrerId = l.ReferrerId,
            ReferrerName = l.ReferrerName,
            Phone = l.Phone,
            Template = l.Template,
            State = l.State,
            Sent = l.Sent,
            IsBatch = l.IsBatch,
            Message = l.Message,
            CreatedAt = l.CreatedAt,
            CreatedBy = l.CreatedBy
        }).ToList();
    }

    /// <summary>
    /// هستهٔ اعلان: اگر قالب تأییدشده (Lookup) تنظیم باشد با قالب ارسال می‌شود، وگرنه متن آزاد،
    /// و در نبود تنظیمات، متن آماده برمی‌گردد. نتیجه در سابقهٔ اعلان‌ها ثبت می‌شود.
    /// </summary>
    private async Task<CommissionNotifyResult> SendNotifyCoreAsync(Db.ReferrerPayment payment, Db.Referrer? referrer,
        bool isBatch, string? actor)
    {
        var name = referrer?.Name ?? "معرف";
        var text = $"پورسانت شما به مبلغ {payment.Amount:N0} ریال پرداخت شد. سند {payment.Number} — {PersianDate.ToShort(payment.Date)}";
        var phone = ReferrerSmsPhone(referrer?.Phone);

        string state;
        bool sent;
        string message;
        string? providerId = null;
        string? template = null;

        if (phone is null)
        {
            state = "NoPhone";
            sent = false;
            message = "شمارهٔ همراه معتبر برای این معرف ثبت نشده است؛ متن پیام را دستی بفرستید.";
        }
        else if (_sms.IsLookupConfigured)
        {
            // قالب تأییدشده: token = مبلغ (فقط رقم)، token10 = «پورسانت»، token20 = رقم شمارهٔ سند.
            var templateName = await TemplateNameAsync();
            var digits = new string(payment.Number.Where(char.IsDigit).ToArray());
            if (digits.Length == 0) digits = "0";
            var lookup = await _sms.SendLookupWithToken20Async(phone, ((long)payment.Amount).ToString(),
                "پورسانت", digits, templateName);
            state = lookup.State.ToString();
            sent = lookup.State is KavenegarSmsSendState.Accepted or KavenegarSmsSendState.Delivered;
            providerId = lookup.MessageId?.ToString();
            template = templateName;
            message = sent
                ? $"پیام قالب «{templateName}» برای {name} به شمارهٔ {phone} ارسال شد."
                : "ارسال پیامک با قالب ناموفق بود؛ متن پیام را دستی بفرستید.";
        }
        else if (_sms.IsEnabled && _sms.IsConfigured)
        {
            var plain = await _sms.SendAsync(phone, text);
            state = plain.State.ToString();
            sent = plain.State is KavenegarSmsSendState.Accepted or KavenegarSmsSendState.Delivered;
            providerId = plain.MessageId?.ToString();
            template = "متن آزاد";
            message = sent
                ? $"پیام برای {name} به شمارهٔ {phone} ارسال شد."
                : "ارسال پیامک ناموفق بود؛ متن پیام را دستی بفرستید.";
        }
        else
        {
            state = "NotConfigured";
            sent = false;
            message = "سامانهٔ پیامکی (کاوه‌نگار) فعال یا تنظیم نشده است؛ متن پیام را دستی بفرستید.";
        }

        payment.NotifyState = sent ? 1 : 2;
        payment.NotifiedAt = DateTime.Now;
        if (phone is not null) payment.NotifiedTo = phone;

        _db.ShopCommissionNotifyLogs.Add(new ShopCommissionNotifyLog
        {
            CompanyId = _db.ActiveCompanyId,
            PaymentId = payment.Id,
            ReferrerId = payment.ReferrerId,
            ReferrerName = ShopCommissionLedger.Truncate(name, 200),
            Phone = phone,
            Template = ShopCommissionLedger.Truncate(template, 100),
            State = ShopCommissionLedger.Truncate(state, 40) ?? "",
            Sent = sent,
            IsBatch = isBatch,
            Message = ShopCommissionLedger.Truncate(message, 600),
            ProviderMessageId = ShopCommissionLedger.Truncate(providerId, 60),
            CreatedAt = DateTime.Now,
            CreatedBy = actor
        });

        return new CommissionNotifyResult
        {
            Sent = sent,
            State = state,
            Message = message,
            Recipient = phone,
            Text = text
        };
    }

    private async Task<string> TemplateNameAsync()
    {
        var template = _sms is KavenegarSmsGateway gateway ? gateway.CommissionTemplate : "CommissionPayment";
        return string.IsNullOrWhiteSpace(template) ? "CommissionPayment" : template.Trim();
    }

    private static string? ReferrerSmsPhone(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var digits = new string(raw.Where(char.IsDigit).ToArray());
        if (digits.StartsWith("98") && digits.Length == 12) digits = "0" + digits[2..];
        if (digits.Length == 10 && digits.StartsWith("9")) digits = "0" + digits;
        return digits.Length == 11 && digits.StartsWith("09") ? digits : null;
    }

    // ==========================================================
    //  داشبورد مدیریتی (فاز ۴)
    // ==========================================================

    /// <summary>
    /// داشبورد پورسانت: روند ماهانهٔ تعهد/پرداخت، بدهی انباشته، سطل‌های سنی بدهی،
    /// معرف‌های بزرگ و فهرست کارهای لازم (دورهٔ بسته‌نشده، بدون شماره، بدون شبا، بدهی قدیمی).
    /// </summary>
    public async Task<CommissionDashboardDto> GetDashboardAsync(DateTime? from, DateTime? to)
    {
        var (start, end) = Normalize(from, to);
        var (sy, sm, _) = PersianDate.FromGregorian(start);
        var (ey, em, _) = PersianDate.FromGregorian(end);

        var slice = await _db.ShopCommissionEntries.AsNoTracking()
            .Where(e => e.VisitorUserId == null)
            .Where(e => e.Date >= start && e.Date <= EndOfDay(end))
            .Select(e => new { e.ReferrerId, e.Kind, e.Amount, e.Date, e.TransactionId, e.PaymentId })
            .ToListAsync();

        var lifetimeRows = await _db.ShopCommissionEntries.AsNoTracking()
            .Where(e => e.VisitorUserId == null)
            .Where(e => e.Date <= EndOfDay(end))
            .Select(e => new { e.ReferrerId, e.Kind, e.Amount, e.Date, e.TransactionId, e.PaymentId })
            .ToListAsync();

        var dto = new CommissionDashboardDto { From = start, To = end };

        foreach (var e in slice)
        {
            if (IsDebitSide(e.Kind, e.TransactionId, e.PaymentId)) dto.Accrued += e.Amount;
            else dto.Paid += -e.Amount;
            if (e.Kind == CommissionEntryKind.Reversal) dto.ReversalCount++;
        }
        dto.Accrued = decimal.Round(dto.Accrued, 2);
        dto.Paid = decimal.Round(dto.Paid, 2);
        dto.Balance = decimal.Round(lifetimeRows.Sum(e => e.Amount), 2);
        dto.PaidRate = dto.Accrued > 0 ? decimal.Round(dto.Paid * 100m / dto.Accrued, 1) : 0m;
        dto.InvoiceCount = slice.Where(e => e.TransactionId.HasValue && e.Kind == CommissionEntryKind.Accrual)
            .Select(e => e.TransactionId).Distinct().Count();
        dto.PaymentCount = slice.Count(e => e.Kind == CommissionEntryKind.Payment);

        // ---------- سری ماهانه (فارسی) ----------
        var opening = lifetimeRows.Where(e => e.Date < start).Sum(e => e.Amount);
        var running = opening;
        var (cy, cm) = (sy, sm);
        for (var guard = 0; guard < 36; guard++)
        {
            var monthStart = PersianDate.ToGregorian(cy, cm, 1);
            var monthDays = PersianDate.DaysInMonth(cy, cm);
            var monthEnd = PersianDate.ToGregorian(cy, cm, monthDays);
            var inMonth = slice.Where(e => e.Date >= monthStart && e.Date <= monthEnd).ToList();
            var point = new CommissionMonthPoint
            {
                Label = $"{cy:0000}/{cm:00}",
                From = monthStart,
                To = monthEnd,
                Accrued = decimal.Round(inMonth.Where(e => IsDebitSide(e.Kind, e.TransactionId, e.PaymentId)).Sum(e => e.Amount), 2),
                Paid = decimal.Round(-inMonth.Where(e => !IsDebitSide(e.Kind, e.TransactionId, e.PaymentId)).Sum(e => e.Amount), 2),
                Invoices = inMonth.Where(e => e.Kind == CommissionEntryKind.Accrual && e.TransactionId.HasValue)
                    .Select(e => e.TransactionId).Distinct().Count(),
                Payments = inMonth.Count(e => e.Kind == CommissionEntryKind.Payment)
            };
            running += point.Accrued - point.Paid;
            point.RunningBalance = decimal.Round(running, 2);
            dto.Months.Add(point);
            if (cy == ey && cm == em) break;
            (cy, cm) = PersianDate.AddMonths(cy, cm, 1);
        }

        // ---------- سطل‌های سنی بدهی (بر اساس قدیمی‌ترین پورسانت فعال هر معرف) ----------
        var balances = lifetimeRows.GroupBy(e => e.ReferrerId)
            .Select(g => new { ReferrerId = g.Key, Balance = g.Sum(e => e.Amount) })
            .Where(x => x.Balance > 0).ToList();
        var oldest = lifetimeRows
            .Where(e => e.Kind == CommissionEntryKind.Accrual)
            .GroupBy(e => e.ReferrerId)
            .Select(g => new { ReferrerId = g.Key, Date = g.Min(e => e.Date) })
            .ToDictionary(x => x.ReferrerId, x => x.Date);

        var buckets = new (string Title, int Min, int Max, string Hint)[]
        {
            ("تا ۳۰ روز", 0, 30, "بدهی جاری"),
            ("۳۱ تا ۶۰ روز", 31, 60, "در محدودهٔ نرمال"),
            ("۶۱ تا ۹۰ روز", 61, 90, "نیاز به پیگیری"),
            ("بیش از ۹۰ روز", 91, int.MaxValue, "بدهی قدیمی — تسویه کنید")
        };
        foreach (var b in buckets)
        {
            var ids = balances.Where(x =>
            {
                var date = oldest.TryGetValue(x.ReferrerId, out var d) ? d : end;
                var days = (end.Date - date.Date).Days;
                return days >= b.Min && days <= b.Max;
            }).ToList();
            dto.Aging.Add(new CommissionAgingBucket
            {
                Title = b.Title,
                Hint = b.Hint,
                Amount = decimal.Round(ids.Sum(x => x.Balance), 2),
                Referrers = ids.Count
            });
        }

        // ---------- معرف‌های بزرگ ----------
        var rows = await GetSummaryRowsAsync(start, end, null);
        dto.TopReferrers = rows.OrderByDescending(r => r.LifetimeBalance).Take(8).ToList();
        dto.ReferrersWithBalance = balances.Count;
        dto.ActiveReferrers = rows.Count(r => r.InvoiceCount > 0 || r.Paid > 0);
        dto.AveragePerReferrer = balances.Count > 0 ? decimal.Round(balances.Sum(x => x.Balance) / balances.Count, 0) : 0m;
        var largest = dto.TopReferrers.FirstOrDefault(r => r.LifetimeBalance > 0);
        if (largest is not null)
        {
            dto.LargestBalance = largest.LifetimeBalance;
            dto.LargestBalanceReferrer = largest.ReferrerName;
        }

        // ---------- دوره‌های باز ----------
        var lastClosed = await _db.ShopCommissionPeriodLocks.AsNoTracking()
            .Where(p => p.IsClosed && p.ReopenedAt == null)
            .OrderByDescending(p => p.ToDate).Select(p => (DateTime?)p.ToDate).FirstOrDefaultAsync();
        var earliest = await _db.ShopCommissionEntries.AsNoTracking()
            .Where(e => e.VisitorUserId == null)
            .OrderBy(e => e.Date).Select(e => (DateTime?)e.Date).FirstOrDefaultAsync();
        dto.OldestOpenPeriodFrom = lastClosed.HasValue ? lastClosed.Value.AddDays(1) : earliest;
        if (earliest.HasValue)
        {
            var openFrom = lastClosed.HasValue ? lastClosed.Value.AddDays(1) : earliest.Value;
            if (openFrom <= end.Date.AddDays(-1))
            {
                var (oy, om, _) = PersianDate.FromGregorian(openFrom);
                var (ty, tm, _) = PersianDate.FromGregorian(end);
                dto.OpenPeriodCount = Math.Max(1, (ty - oy) * 12 + (tm - om) + 1);
            }
        }

        // ---------- هشدارها ----------
        var overview = await BuildOverviewAsync(start, end, null);
        if (dto.OpenPeriodCount > 0 && dto.OldestOpenPeriodFrom.HasValue)
            dto.Alerts.Add(new CommissionAlert
            {
                Level = "warn",
                Title = "دورهٔ بسته‌نشده",
                Text = $"از {PersianDate.ToShort(dto.OldestOpenPeriodFrom.Value)} به بعد دوره بسته نشده است؛ پایان دوره قابل اتکا نیست.",
                Count = dto.OpenPeriodCount,
                Target = "periods"
            });

        if (overview.StaleAccrualCount > 0)
            dto.Alerts.Add(new CommissionAlert
            {
                Level = "danger",
                Title = "فاکتور بدون پورسانت قفل‌شده",
                Text = "پورسانت تعدادی فاکتور با مقدار فعلی همگام نیست؛ «بازسازی دوره» را اجرا کنید.",
                Count = overview.StaleAccrualCount,
                Target = "ledger"
            });

        var referrerInfo = await _db.Referrers.AsNoTracking()
            .Select(r => new { r.Id, r.Name, r.Phone, r.CardNumber, r.Iban, r.IsActive })
            .ToListAsync();
        var infoMap = referrerInfo.ToDictionary(r => r.Id);
        var noPhone = balances.Where(x => !infoMap.TryGetValue(x.ReferrerId, out var r) || ReferrerSmsPhone(r.Phone) is null)
            .ToList();
        if (noPhone.Count > 0)
            dto.Alerts.Add(new CommissionAlert
            {
                Level = "warn",
                Title = "معرف بدون شمارهٔ همراه",
                Text = "برای این معرف‌ها اعلان پرداخت فرستاده نمی‌شود.",
                Count = noPhone.Count,
                Target = "report"
            });

        var noIban = balances.Where(x =>
                !infoMap.TryGetValue(x.ReferrerId, out var r) || (string.IsNullOrWhiteSpace(r.Iban) && string.IsNullOrWhiteSpace(r.CardNumber)))
            .ToList();
        if (noIban.Count > 0)
            dto.Alerts.Add(new CommissionAlert
            {
                Level = "info",
                Title = "معرف بدون شبا/کارت",
                Text = "برای این معرف‌ها ساخت فایل واریز بانکی ممکن نیست.",
                Count = noIban.Count,
                Target = "report"
            });

        var overpaid = lifetimeRows.GroupBy(e => e.ReferrerId)
            .Select(g => new { ReferrerId = g.Key, Balance = g.Sum(e => e.Amount) })
            .Where(x => x.Balance < 0).ToList();
        if (overpaid.Count > 0)
            dto.Alerts.Add(new CommissionAlert
            {
                Level = "danger",
                Title = "پرداخت بیش از پورسانت",
                Text = "ماندهٔ این معرف‌ها منفی است؛ اصلاح/بازگشت پرداخت لازم است.",
                Count = overpaid.Count,
                Target = "payments"
            });

        var oldDebt = dto.Aging.FirstOrDefault(a => a.Title == "بیش از ۹۰ روز");
        if (oldDebt is { Amount: > 0 })
            dto.Alerts.Add(new CommissionAlert
            {
                Level = "warn",
                Title = "بدهی بیش از ۹۰ روز",
                Text = $"{oldDebt.Referrers} معرف با مجموع {oldDebt.Amount:N0} ریال بدهی قدیمی.",
                Count = oldDebt.Referrers,
                Target = "report"
            });

        if (!overview.AccountingVoucherReady)
            dto.Alerts.Add(new CommissionAlert
            {
                Level = "info",
                Title = "حساب سند خودکار تعیین نشده",
                Text = "بدون حساب هزینه و بدهی پورسانت، سند تعهد و پرداخت صادر نمی‌شود.",
                Count = 0,
                Target = "report"
            });

        dto.LastNotifications = await GetNotifyLogsAsync(end.AddMonths(-1), end, 8);
        return dto;
    }

    /// <summary>جهت سطر: بدهکار (افزایش مانده) یا بستانکار (کاهش مانده).</summary>
    private static bool IsDebitSide(CommissionEntryKind kind, int? transactionId, int? paymentId) =>
        kind == CommissionEntryKind.Accrual || kind == CommissionEntryKind.Adjustment ||
        (kind == CommissionEntryKind.Reversal && paymentId.HasValue);

    // ==========================================================
    //  فایل واریز بانکی (فاز ۴)
    // ==========================================================

    /// <summary>پیش‌نمایش ردیف‌های فایل واریز با کنترل شبا/کارت و مبلغ.</summary>
    public async Task<CommissionBankFilePreview> PreviewBankFileAsync(CommissionBankFileCommand cmd)
    {
        if (cmd is null) throw new InvalidOperationException("اطلاعات فایل واریز ارسال نشده است.");
        var preview = new CommissionBankFilePreview();

        var items = new List<(int ReferrerId, decimal Amount)>();
        if (cmd.BatchKey is Guid batchKey && batchKey != Guid.Empty)
        {
            var payments = await _db.ReferrerPayments.AsNoTracking()
                .Where(p => p.BatchKey == batchKey && p.Status == CommissionDocStatus.Posted)
                .OrderBy(p => p.Id).ToListAsync();
            if (payments.Count == 0)
                throw new InvalidOperationException("برای این گروه پرداخت، سند فعالی یافت نشد.");
            items.AddRange(payments.Select(p => (p.ReferrerId, p.Amount)));
        }
        else
        {
            if (cmd.Items is null || cmd.Items.Count == 0)
                throw new InvalidOperationException("برای فایل واریز حداقل یک معرف انتخاب کنید.");
            items.AddRange(cmd.Items.Select(i => (i.ReferrerId, i.Amount)));
        }

        var ids = items.Select(i => i.ReferrerId).Distinct().ToList();
        var referrers = await _db.Referrers.AsNoTracking().Where(r => ids.Contains(r.Id))
            .Select(r => new { r.Id, r.Name, r.Iban, r.CardNumber })
            .ToDictionaryAsync(r => r.Id);

        var date = cmd.Date == default ? DateTime.Today : cmd.Date.Date;
        var rowNo = 0;
        foreach (var item in items)
        {
            rowNo++;
            if (!referrers.TryGetValue(item.ReferrerId, out var r))
            {
                preview.Problems.Add($"معرف با شناسهٔ {item.ReferrerId} یافت نشد.");
                continue;
            }
            if (item.Amount <= 0)
            {
                preview.Problems.Add($"{r.Name}: مبلغ باید بزرگ‌تر از صفر باشد.");
                continue;
            }

            var iban = NormalizeIban(r.Iban);
            var card = NormalizeCard(r.CardNumber);
            if (iban is null && card is null)
            {
                preview.Problems.Add($"{r.Name}: شبا یا شمارهٔ کارت ثبت نشده است.");
                continue;
            }
            if (iban is not null && !IsValidIban(iban))
            {
                preview.Problems.Add($"{r.Name}: شبا نامعتبر است ({iban}).");
                continue;
            }

            preview.Rows.Add(new CommissionBankFileRow
            {
                RowNo = rowNo,
                ReferrerId = item.ReferrerId,
                ReferrerName = r.Name,
                Iban = iban,
                CardNumber = card,
                BankName = iban is null ? null : IbanBankName(iban),
                Amount = item.Amount,
                Reference = $"BNK-{date:yyMMdd}-{rowNo:000}",
                Note = string.IsNullOrWhiteSpace(cmd.Description) ? "پورسانت" : cmd.Description.Trim()
            });
        }

        preview.Count = preview.Rows.Count;
        preview.Total = decimal.Round(preview.Rows.Sum(r => r.Amount), 2);
        return preview;
    }

    /// <summary>ساخت فایل واریز (xlsx یا csv) با کنترل کامل ردیف‌ها.</summary>
    public async Task<(byte[] Bytes, string FileName, string ContentType)> BuildBankFileAsync(CommissionBankFileCommand cmd)
    {
        var preview = await PreviewBankFileAsync(cmd);
        if (preview.Problems.Count > 0)
            throw new InvalidOperationException("فایل واریز ساخته نشد: " + string.Join(" | ", preview.Problems.Take(4)) +
                (preview.Problems.Count > 4 ? $" و {preview.Problems.Count - 4} مورد دیگر." : ""));

        var date = cmd.Date == default ? DateTime.Today : cmd.Date.Date;
        var isCsv = string.Equals(cmd.Format, "csv", StringComparison.OrdinalIgnoreCase);
        if (isCsv)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append('\uFEFF');
            sb.AppendLine("ردیف,نام معرف,شبا,شماره کارت,بانک,مبلغ (ریال),شناسه واریز,شرح");
            foreach (var r in preview.Rows)
            {
                sb.AppendLine(string.Join(",", new[]
                {
                    r.RowNo.ToString(),
                    Csv(r.ReferrerName),
                    Csv(r.Iban ?? ""),
                    Csv(r.CardNumber ?? ""),
                    Csv(r.BankName ?? ""),
                    r.Amount.ToString("0"),
                    Csv(r.Reference),
                    Csv(r.Note ?? "")
                }));
            }
            sb.AppendLine($",,,,,{preview.Total:0},,");
            var bytes = System.Text.Encoding.UTF8.GetBytes(sb.ToString());
            return (bytes, $"commission-bank-file-{date:yyyyMMdd}.csv", "text/csv; charset=utf-8");
        }

        var spec = new ExportSpec
        {
            Title = "فایل واریز گروهی پورسانت",
            Subtitle = "پرداخت به معرف‌ها — پایا / شبا",
            Module = "مدیریت پورسانت",
            FileBaseName = $"commission-bank-file-{date:yyyyMMdd}",
            Landscape = true,
            Columns =
            {
                new("ردیف", ExportValueKind.Int, 36) { Sum = false },
                new("نام معرف", ExportValueKind.Text) { Wrap = true },
                new("شبا", ExportValueKind.Text, 150),
                new("شماره کارت", ExportValueKind.Text, 100),
                new("بانک", ExportValueKind.Text, 70),
                new("مبلغ (ریال)", ExportValueKind.Money, 80) { Sum = true },
                new("شناسه واریز", ExportValueKind.Text, 80),
                new("شرح", ExportValueKind.Text, 90) { ExcelOnly = true }
            }
        };
        spec.Meta.Add(new ExportMeta("تاریخ پرداخت", PersianDate.ToShort(date)));
        spec.Meta.Add(new ExportMeta("تعداد ردیف", preview.Count.ToString()));
        spec.Summary.Add(new ExportMeta("جمع مبلغ", $"{preview.Total:N0}"));
        spec.Summary.Add(new ExportMeta("معرف‌های یکتا", preview.Rows.Select(r => r.ReferrerId).Distinct().Count().ToString()));

        foreach (var r in preview.Rows)
        {
            spec.Rows.Add(new ExportRow(r.RowNo, r.ReferrerName, r.Iban ?? "—", r.CardNumber ?? "—",
                r.BankName ?? "—", r.Amount, r.Reference, r.Note ?? ""));
        }

        spec.Notes.Add("شناسهٔ واریز برای تطبیق ردیف‌های صورت‌حساب بانک با اسناد پرداخت سامانه استفاده می‌شود.");
        spec.Notes.Add("پیش از ارسال به بانک، شبا و مبلغ را با لیست تأییدشدهٔ واحد مالی مقایسه کنید.");

        var bytesXlsx = ExcelWriter.Build(spec);
        return (bytesXlsx, spec.FileName("xlsx"),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    private static string Csv(string value) =>
        value.Contains(',') || value.Contains('"')
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;

    /// <summary>شبا: IR + ۲۴ رقم؛ حذف فاصله و خط تیره و تبدیل ارقام فارسی.</summary>
    public static string? NormalizeIban(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var text = Fa.ToEn(raw).ToUpperInvariant().Replace(" ", "").Replace("-", "");
        if (text.StartsWith("IR")) text = text[2..];
        if (text.Length != 24 || !text.All(char.IsDigit)) return null;
        return "IR" + text;
    }

    /// <summary>شمارهٔ کارت ۱۶ رقمی.</summary>
    public static string? NormalizeCard(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var digits = new string(Fa.ToEn(raw).Where(char.IsDigit).ToArray());
        return digits.Length == 16 ? digits : null;
    }

    /// <summary>کنترل رقم کنترلی شبا (ISO 13616 / mod 97).</summary>
    public static bool IsValidIban(string iban)
    {
        if (iban.Length != 26 || !iban.StartsWith("IR")) return false;
        var rearranged = iban[4..] + iban[..4];
        var digits = new System.Text.StringBuilder();
        foreach (var c in rearranged)
        {
            if (char.IsDigit(c)) digits.Append(c);
            else if (c is >= 'A' and <= 'Z') digits.Append((c - 'A' + 10).ToString());
            else return false;
        }
        var remainder = 0;
        foreach (var c in digits.ToString()) remainder = (remainder * 10 + (c - '0')) % 97;
        return remainder == 1;
    }

    private static string? IbanBankName(string iban)
    {
        // کد بانک = سه رقم اول بعد از IR و دو رقم کنترلی (مثلاً IR0629… → 062).
        var code = iban.Substring(4, 3);
        return code switch
        {
            "017" => "ملت", "019" => "صادرات", "012" => "ملی", "018" => "تجارت",
            "013" => "رفاه", "011" => "صنعت و معدن", "015" => "سپه", "016" => "کشاورزی",
            "021" => "پست بانک", "054" => "پارسیان", "057" => "پاسارگاد", "058" => "سامان",
            "059" => "سرمایه", "061" => "شهر", "062" => "آینده", "063" => "انصار",
            "069" => "دی", "070" => "رسالت", "078" => "خاورمیانه", "066" => "مهراقتصاد",
            _ => null
        };
    }

    // ==========================================================
    //  بازسازی پورسانت دوره
    // ==========================================================

    /// <summary>
    /// بازسازی دفتر پورسانت برای فاکتورهای فروش یک بازه — برای فاکتورهای پیش از فعال شدن
    /// این قابلیت و پس از برگشت کالا/چک که سود فاکتور را تغییر می‌دهد.
    /// </summary>
    public async Task<CommissionResyncResult> ResyncAsync(CommissionResyncCommand command, string? actor)
    {
        var (start, end) = Normalize(command?.From, command?.To);
        await EnsurePeriodOpenAsync(start);
        await EnsurePeriodOpenAsync(end);
        var result = new CommissionResyncResult { From = start, To = end };

        var saleIds = await _db.Transactions.AsNoTracking()
            .Where(t => t.Type == TransactionType.Sale && t.ReferrerId != null && t.ReferrerId > 0 &&
                        t.Date >= start && t.Date <= EndOfDay(end))
            .OrderBy(t => t.Date).ThenBy(t => t.Id)
            .Select(t => t.Id).Take(3000).ToListAsync();

        if (saleIds.Count == 0)
        {
            result.Notes.Add("در این بازه فاکتور فروش دارای معرف پیدا نشد.");
            return result;
        }

        foreach (var saleId in saleIds)
        {
            var hadEntry = await _db.ShopCommissionEntries.AsNoTracking()
                .AnyAsync(e => e.TransactionId == saleId && e.Kind == CommissionEntryKind.Accrual && e.ReversalDate == null);
            var order = await _inventory.GetOrderAsync(saleId);
            if (order is null) continue;

            var changed = await ShopCommissionLedger.SyncAccrualAsync(_db, order, actor);

            // در صورت درخواست، برای فاکتورهای بازسازی‌شده سند تعهد هم صادر می‌شود
            // (فاکتورهایی که پیش از فعال شدن سند خودکار ثبت شده‌اند).
            if (command?.WithVoucher == true)
            {
                var entry = await _db.ShopCommissionEntries
                    .Where(e => e.TransactionId == saleId && e.Kind == CommissionEntryKind.Accrual && e.ReversalDate == null)
                    .FirstOrDefaultAsync();
                if (entry is not null && entry.AccVoucherId is null)
                {
                    var (voucherId, _) = await ShopCommissionVouchers.AccrueAsync(_db, entry.Date, entry.Amount,
                        entry.TransactionNumber ?? $"TX-{saleId}",
                        $"پورسانت فاکتور {entry.TransactionNumber ?? saleId.ToString()}", actor);
                    if (voucherId.HasValue)
                    {
                        entry.AccVoucherId = voucherId;
                        await _db.SaveChangesAsync();
                    }
                }
            }

            _db.ChangeTracker.Clear();

            result.SaleCount++;
            if (!changed) { result.Unchanged++; continue; }

            var hasEntry = await _db.ShopCommissionEntries.AsNoTracking()
                .AnyAsync(e => e.TransactionId == saleId && e.Kind == CommissionEntryKind.Accrual && e.ReversalDate == null);
            if (hasEntry && !hadEntry) result.Created++;
            else if (hasEntry) result.Updated++;
            else result.Removed++;
        }

        result.Notes.Add($"دفتر پورسانت {result.SaleCount} فاکتور بررسی و همگام شد.");
        return result;
    }
}
