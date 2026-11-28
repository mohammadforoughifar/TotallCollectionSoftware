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

    public ShopCommissionService(AppDbContext db, IInventoryService inventory)
    {
        _db = db;
        _inventory = inventory;
    }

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

        return new CommissionLedgerPage
        {
            Total = total,
            Items = rows.Select(e => ToDto(e, names)).ToList(),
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
        if (!referrer.IsActive) throw new InvalidOperationException("این معرف غیرفعال است؛ پرداخت پورسانت برای او مجاز نیست.");

        var account = await _db.TrsAccounts.FirstOrDefaultAsync(a => a.Id == cmd.TrsAccountId)
            ?? throw new InvalidOperationException("صندوق/بانک پرداخت‌کننده یافت نشد.");
        if (!account.IsActive) throw new InvalidOperationException("صندوق/بانک انتخاب‌شده غیرفعال است.");

        // ضد ثبت تکراری (دوبار کلیک یا ارسال مجدد)
        if (cmd.OperationId is Guid operationId && operationId != Guid.Empty)
        {
            var existing = await _db.ReferrerPayments.AsNoTracking()
                .FirstOrDefaultAsync(p => p.OperationId == operationId);
            if (existing is not null)
                return new CommissionPaymentResultDto
                {
                    Payment = ToPaymentDto(existing, new() { [referrer.Id] = referrer.Name },
                        new() { [account.Id] = account.Name }, new()),
                    Balance = await ShopCommissionLedger.BalanceAsync(_db, referrer.Id),
                    VoucherSkipped = existing.AccVoucherId is null
                };
        }

        await using var trx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var balance = await ShopCommissionLedger.BalanceAsync(_db, referrer.Id);
            if (cmd.Amount > balance)
                throw new InvalidOperationException(
                    $"مبلغ پرداخت ({cmd.Amount:N0} ریال) از ماندهٔ پورسانت این معرف ({balance:N0} ریال) بیشتر است؛ " +
                    "ابتدا پورسانت فاکتورها را بازسازی یا مبلغ را اصلاح کنید.");

            var accountBalance = await TreasuryBalanceCalculator.GetAmountAsync(_db, account.Id);
            if (accountBalance.HasValue && accountBalance.Value < cmd.Amount)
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
                RefNumber = ShopCommissionLedger.Truncate(cmd.TrackingNumber, 60),
                Status = TreasuryStatus.Confirmed,
                TotalAmount = cmd.Amount,
                CashAmount = cmd.Amount,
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
                        Amount = cmd.Amount,
                        RefNumber = ShopCommissionLedger.Truncate(cmd.TrackingNumber, 60),
                        Description = ShopCommissionLedger.Truncate($"پورسانت {referrer.Name}", 500)
                    }
                }
            };
            _db.TrsVouchers.Add(voucher);
            await _db.SaveChangesAsync();

            // ---------- ۲) سند حسابداری خودکار ----------
            var (accVoucherId, voucherNote) = await CreatePaymentAccVoucherAsync(date, cmd.Amount, account,
                $"پرداخت پورسانت — {referrer.Name}", cmd.TrackingNumber, actor);

            // ---------- ۳) سند پرداخت ----------
            var count = await _db.ReferrerPayments.CountAsync();
            string number;
            do { number = $"PY-{++count:0000}"; }
            while (await _db.ReferrerPayments.AnyAsync(p => p.Number == number));

            var payment = new Db.ReferrerPayment
            {
                CompanyId = _db.ActiveCompanyId,
                ReferrerId = referrer.Id,
                Number = number,
                Amount = cmd.Amount,
                Date = date,
                Description = ShopCommissionLedger.Truncate(cmd.Description, 300),
                TrsAccountId = account.Id,
                TrsVoucherId = voucher.Id,
                AccVoucherId = accVoucherId,
                TrackingNumber = ShopCommissionLedger.Truncate(cmd.TrackingNumber, 60),
                Status = CommissionDocStatus.Posted,
                OperationId = cmd.OperationId is Guid op && op != Guid.Empty ? op : Guid.NewGuid(),
                CreatedBy = actor,
                CreatedAt = now
            };
            _db.ReferrerPayments.Add(payment);
            await _db.SaveChangesAsync();

            // ---------- ۴) سطر دفتر پورسانت (منفی = کاهش مانده) ----------
            _db.ShopCommissionEntries.Add(new ShopCommissionEntry
            {
                CompanyId = payment.CompanyId,
                ReferrerId = referrer.Id,
                Kind = CommissionEntryKind.Payment,
                Amount = -cmd.Amount,
                Date = date,
                PaymentId = payment.Id,
                PaymentNumber = payment.Number,
                Description = ShopCommissionLedger.Truncate(
                    string.IsNullOrWhiteSpace(cmd.Description) ? $"پرداخت پورسانت — {account.Name}" : cmd.Description, 400),
                OperationId = Guid.NewGuid(),
                CreatedAt = now,
                CreatedBy = actor
            });
            await _db.SaveChangesAsync();
            await trx.CommitAsync();

            return new CommissionPaymentResultDto
            {
                Payment = ToPaymentDto(payment, new() { [referrer.Id] = referrer.Name },
                    new() { [account.Id] = account.Name },
                    accVoucherId.HasValue ? new() { [accVoucherId.Value] = 0 } : new()),
                Balance = decimal.Round(balance - cmd.Amount, 2),
                VoucherSkipped = accVoucherId is null,
                VoucherNote = voucherNote
            };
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

                    var reversalAccId = await CreateReversalAccVoucherAsync(payment, account, reason, actor);
                    payment.ReversalAccVoucherId = reversalAccId;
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
            return ToPaymentDto(payment,
                names.ToDictionary(x => x.Id, x => x.Name),
                accountName.ToDictionary(x => x.Id, x => x.Name),
                new());
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await trx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    // ==========================================================
    //  سند حسابداری خودکار
    // ==========================================================

    /// <summary>بدهکار: حساب بدهی/هزینهٔ پورسانت — بستانکار: حساب صندوق/بانک.</summary>
    private async Task<(int? VoucherId, string? Note)> CreatePaymentAccVoucherAsync(DateTime date, decimal amount,
        Db.TrsAccount account, string title, string? refNumber, string? actor)
    {
        var settings = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync();
        var debitAccountId = settings?.CommissionPayableAccountId ?? settings?.CommissionExpenseAccountId;
        if (debitAccountId is not > 0)
            return (null, "سند حسابداری صادر نشد: حساب «بدهی/هزینهٔ پورسانت» در تنظیمات تعریف نشده است.");
        if (account.AccountId is not > 0)
            return (null, $"سند حسابداری صادر نشد: حساب حسابداری برای «{account.Name}» تعیین نشده است.");

        var fiscalYear = await _db.AccFiscalYears.FirstOrDefaultAsync(f => f.IsCurrent)
                         ?? await _db.AccFiscalYears.OrderByDescending(f => f.StartDate).FirstOrDefaultAsync();
        if (fiscalYear is null) return (null, "سند حسابداری صادر نشد: هیچ سال مالی تعریف نشده است.");
        if (fiscalYear.IsClosed) return (null, "سند حسابداری صادر نشد: سال مالی جاری بسته شده است.");

        var maxNumber = await _db.AccVouchers.Where(v => v.FiscalYearId == fiscalYear.Id)
            .Select(v => (int?)v.Number).MaxAsync() ?? 0;

        var voucher = new AccVoucher
        {
            FiscalYearId = fiscalYear.Id,
            Number = maxNumber + 1,
            Date = date,
            Description = ShopCommissionLedger.Truncate($"سند خودکار — {title}", 600),
            Status = VoucherStatus.Confirmed,
            Source = VoucherSource.Manual,
            SourceTitle = ShopCommissionLedger.Truncate(title, 200),
            RefNumber = ShopCommissionLedger.Truncate(refNumber, 60),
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
                    RowNo = 1,
                    AccountId = debitAccountId.Value,
                    Debit = amount,
                    Credit = 0m,
                    Description = ShopCommissionLedger.Truncate(title, 600),
                    RefNumber = ShopCommissionLedger.Truncate(refNumber, 60)
                },
                new AccVoucherLine
                {
                    RowNo = 2,
                    AccountId = account.AccountId.Value,
                    Debit = 0m,
                    Credit = amount,
                    Description = ShopCommissionLedger.Truncate(title, 600),
                    RefNumber = ShopCommissionLedger.Truncate(refNumber, 60)
                }
            }
        };
        _db.AccVouchers.Add(voucher);
        await _db.SaveChangesAsync();
        return (voucher.Id, null);
    }

    private async Task<int?> CreateReversalAccVoucherAsync(Db.ReferrerPayment payment, Db.TrsAccount account,
        string reason, string? actor)
    {
        if (payment.AccVoucherId is not > 0) return null;
        var original = await _db.AccVouchers.Include(v => v.Lines)
            .FirstOrDefaultAsync(v => v.Id == payment.AccVoucherId.Value);
        if (original is null) return null;
        var fiscalYear = await _db.AccFiscalYears.FirstOrDefaultAsync(f => f.IsCurrent);
        if (fiscalYear is null || fiscalYear.IsClosed) return null;

        var maxNumber = await _db.AccVouchers.Where(v => v.FiscalYearId == fiscalYear.Id)
            .Select(v => (int?)v.Number).MaxAsync() ?? 0;

        var voucher = new AccVoucher
        {
            FiscalYearId = fiscalYear.Id,
            Number = maxNumber + 1,
            Date = DateTime.Today,
            Description = ShopCommissionLedger.Truncate($"سند خودکار — ابطال پرداخت پورسانت {payment.Number}", 600),
            Status = VoucherStatus.Confirmed,
            Source = VoucherSource.Manual,
            SourceTitle = ShopCommissionLedger.Truncate($"ابطال پرداخت پورسانت {payment.Number}", 200),
            RefNumber = payment.Number,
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
                Description = ShopCommissionLedger.Truncate($"ابطال — {reason}", 600),
                RefNumber = payment.Number
            });
        }
        voucher.TotalDebit = voucher.Lines.Sum(l => l.Debit);
        voucher.TotalCredit = voucher.Lines.Sum(l => l.Credit);
        _db.AccVouchers.Add(voucher);
        await _db.SaveChangesAsync();
        return voucher.Id;
    }

    // ==========================================================
    //  بازسازی پورسانت دوره
    // ==========================================================

    /// <summary>
    /// بازسازی دفتر پورسانت برای فاکتورهای فروش یک بازه — برای فاکتورهای پیش از فعال شدن
    /// این قابلیت و پس از برگشت کالا/چک که سود فاکتور را تغییر می‌دهد.
    /// </summary>
    public async Task<CommissionResyncResult> ResyncAsync(DateTime? from, DateTime? to, string? actor)
    {
        var (start, end) = Normalize(from, to);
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
