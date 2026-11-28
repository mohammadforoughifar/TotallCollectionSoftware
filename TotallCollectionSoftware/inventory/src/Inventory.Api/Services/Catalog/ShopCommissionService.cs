using System.Data;
using Inventory.Api.Data;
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

        var lifetimeQuery = _db.ShopCommissionEntries.AsNoTracking().Where(e => e.Date <= EndOfDay(to));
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
        var q = _db.ShopCommissionEntries.AsNoTracking().Where(e => e.Date >= from && e.Date <= EndOfDay(to));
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

        var q = _db.ReferrerPayments.AsNoTracking().Where(p => p.Date >= from && p.Date <= EndOfDay(to));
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

    /// <summary>صندوق/بانک‌های فعال برای پرداخت + ماندهٔ جاری.</summary>
    public async Task<List<CommissionAccountOption>> GetAccountsAsync()
    {
        var accounts = await _db.TrsAccounts.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.SortOrder)
            .Select(a => new CommissionAccountOption
            {
                Id = a.Id,
                Name = a.Name,
                Code = a.Code,
                KindTitle = a.Kind == TreasuryAccountKind.Cash ? "صندوق"
                    : a.Kind == TreasuryAccountKind.Bank ? "بانک" : "کارتخوان",
                HasAccountingAccount = a.AccountId != null
            }).ToListAsync();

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
        var name = referrer?.Name ?? "معرف";
        var text = $"پورسانت شما به مبلغ {payment.Amount:N0} ریال پرداخت شد. سند {payment.Number} — {PersianDate.ToShort(payment.Date)}";

        var phone = ReferrerSmsPhone(referrer?.Phone);
        if (phone is null)
            return new CommissionNotifyResult
            {
                Sent = false,
                State = "NoPhone",
                Message = "شمارهٔ همراه معتبر برای این معرف ثبت نشده است؛ متن پیام را دستی بفرستید.",
                Text = text
            };

        if (!_sms.IsEnabled || !_sms.IsConfigured)
        {
            payment.NotifyState = 2;
            payment.NotifiedAt = DateTime.Now;
            payment.NotifiedTo = phone;
            await _db.SaveChangesAsync();
            return new CommissionNotifyResult
            {
                Sent = false,
                State = "NotConfigured",
                Message = "سامانهٔ پیامکی (کاوه‌نگار) فعال یا تنظیم نشده است؛ متن پیام را دستی بفرستید.",
                Recipient = phone,
                Text = text
            };
        }

        var result = await _sms.SendAsync(phone, text);
        var sent = result.State is KavenegarSmsSendState.Accepted or KavenegarSmsSendState.Delivered;
        payment.NotifyState = sent ? 1 : 2;
        payment.NotifiedAt = DateTime.Now;
        payment.NotifiedTo = phone;
        await _db.SaveChangesAsync();
        _ = actor;

        return new CommissionNotifyResult
        {
            Sent = sent,
            State = result.State.ToString(),
            Message = sent
                ? $"پیام برای {name} به شمارهٔ {phone} ارسال شد."
                : "ارسال پیامک ناموفق بود؛ متن پیام را دستی بفرستید.",
            Recipient = phone,
            Text = text
        };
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
