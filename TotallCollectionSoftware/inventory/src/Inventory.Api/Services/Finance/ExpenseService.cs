using System.Data;
using Db = Inventory.Api.Data;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Inventory.Api.Services.Finance;
using Inventory.Api.Services.Invoicing;
using Inventory.Api.Services.Treasury;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services;

/// <summary>سرویس هزینه‌ها — دسته‌های قابل مدیریت + اسناد هزینه.</summary>
public class ExpenseService : IExpenseService
{
    private readonly Db.AppDbContext _db;

    public ExpenseService(Db.AppDbContext db) => _db = db;

    // =============================== دسته‌ها ===============================

    public async Task<List<ExpenseCategoryDto>> GetCategoriesAsync(bool activeOnly = false, Paging.Request? pagination = null)
    {
        var q = _db.ExpenseCategories.AsNoTracking().AsQueryable();
        if (activeOnly) q = q.Where(c => c.IsActive);
        var cats = await q.OrderBy(c => c.Name).ThenBy(x => x.Id).ToPageListAsync(pagination);

        // آمار در حافظه (SQLite جمع decimal در SQL ندارد)
        var ids = cats.Select(c => c.Id).ToList();
        var expenses = await _db.Expenses.AsNoTracking().Where(e => ids.Contains(e.CategoryId)).ToListAsync();
        var stats = expenses.GroupBy(e => e.CategoryId)
            .ToDictionary(g => g.Key, g => new { Count = g.Count(), Total = g.Sum(x => x.Amount) });

        return cats.Select(c => new ExpenseCategoryDto
        {
            Id = c.Id,
            Name = c.Name,
            IsActive = c.IsActive,
            CreatedAt = c.CreatedAt,
            ExpenseCount = stats.TryGetValue(c.Id, out var s) ? s.Count : 0,
            TotalAmount = stats.TryGetValue(c.Id, out var s2) ? s2.Total : 0
        }).ToList();
    }

    public async Task<ExpenseCategoryDto> SaveCategoryAsync(ExpenseCategoryDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new InvalidOperationException("نام دسته هزینه را وارد کنید.");

        var name = dto.Name.Trim();
        var dup = await _db.ExpenseCategories.AnyAsync(c => c.Name == name && c.Id != dto.Id);
        if (dup) throw new InvalidOperationException("دسته‌ای با این نام از قبل وجود دارد.");

        Db.ExpenseCategory entity;
        if (dto.Id == 0)
        {
            entity = new Db.ExpenseCategory { CreatedAt = DateTime.Now };
            _db.ExpenseCategories.Add(entity);
        }
        else
        {
            entity = await _db.ExpenseCategories.FindAsync(dto.Id)
                ?? throw new InvalidOperationException("دسته هزینه یافت نشد.");
        }

        entity.Name = name;
        entity.IsActive = dto.IsActive;
        await _db.SaveChangesAsync();

        dto.Id = entity.Id;
        dto.CreatedAt = entity.CreatedAt;
        return dto;
    }

    public async Task DeleteCategoryAsync(int id)
    {
        var used = await _db.Expenses.AnyAsync(e => e.CategoryId == id);
        if (used) throw new InvalidOperationException("این دسته دارای سند هزینه است و قابل حذف نیست؛ می‌توانید آن را غیرفعال کنید.");
        var c = await _db.ExpenseCategories.FindAsync(id);
        if (c is null) return;
        _db.ExpenseCategories.Remove(c);
        await _db.SaveChangesAsync();
    }

    // =============================== اسناد هزینه ===============================

    public async Task<PagedResult<ExpenseDto>> GetExpensesAsync(string? search, int? categoryId, DateTime? from, DateTime? to, int page, int pageSize)
    {
        DateRangeFilter.EnsureValid(from, to);
        var q = _db.Expenses.AsNoTracking().AsQueryable();
        if (categoryId is > 0) q = q.Where(e => e.CategoryId == categoryId);
        if (from.HasValue) q = q.Where(e => e.Date >= from.Value.Date);
        if (to.HasValue) q = q.Where(e => e.Date < to.Value.Date.AddDays(1));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(e => e.Number.Contains(s) ||
                             (e.Payee != null && e.Payee.Contains(s)) ||
                             (e.Description != null && e.Description.Contains(s)));
        }

        var total = await q.CountAsync();
        if (pageSize <= 0) pageSize = 15;
        if (page <= 0) page = 1;

        var items = await q.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

        var catNames = await _db.ExpenseCategories.ToDictionaryAsync(c => c.Id, c => c.Name);

        var mapped = items.Select(e => new ExpenseDto
            {
                Id = e.Id,
                Number = e.Number,
                CategoryId = e.CategoryId,
                CategoryName = catNames.TryGetValue(e.CategoryId, out var n) ? n : "—",
                Amount = e.Amount,
                Date = e.Date,
                PayType = e.PayType,
                TrsAccountId = e.TrsAccountId,
                TrsAccountName = e.TrsAccountName,
                ReplacementVoucherId = e.ReplacementVoucherId,
                PaymentVoucherId = e.PaymentVoucherId,
                Payee = e.Payee,
                Description = e.Description,
                CreatedAt = e.CreatedAt
            }).ToList();
        await AttachChequeHistoryAsync(mapped);
        return new PagedResult<ExpenseDto> { Items = mapped, TotalCount = total };
    }

    public async Task<ExpenseDto?> GetExpenseAsync(int id)
    {
        var entity = await _db.Expenses.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id);
        if (entity is null) return null;
        var categoryName = await _db.ExpenseCategories.AsNoTracking().Where(c => c.Id == entity.CategoryId).Select(c => c.Name).FirstOrDefaultAsync();
        var dto = new ExpenseDto
        {
            Id = entity.Id, Number = entity.Number, CategoryId = entity.CategoryId, CategoryName = categoryName,
            Amount = entity.Amount, Date = entity.Date, PayType = entity.PayType, TrsAccountId = entity.TrsAccountId,
            TrsAccountName = entity.TrsAccountName, ReplacementVoucherId = entity.ReplacementVoucherId,
            PaymentVoucherId = entity.PaymentVoucherId,
            Payee = entity.Payee, Description = entity.Description, CreatedAt = entity.CreatedAt
        };
        await AttachChequeHistoryAsync(new List<ExpenseDto> { dto });
        return dto;
    }

    private async Task AttachChequeHistoryAsync(List<ExpenseDto> rows)
    {
        var ids = rows.Select(r => r.Id).ToList();
        if (ids.Count == 0) return;
        // بخش نقدی هزینهٔ ترکیبی (چک+نقد) روی سند پرداخت Expense است؛ برای اعتبارسنجی
        // یکپارچگی (چک + بخش نقدی = مبلغ کل) باید همراه چک‌ها بارگذاری شود.
        var cheques = await _db.ShopExpenseCheques.AsNoTracking().Include(c => c.Expense).ThenInclude(e => e.PaymentVoucher).ThenInclude(v => v!.Lines)
            .Include(c => c.SettlementVoucher).ThenInclude(v => v!.Lines)
            .Where(c => ids.Contains(c.ExpenseId)).OrderBy(c => c.Id).ToListAsync();
        foreach (var cheque in cheques) ShopExpenseChequeIntegrity.Validate(cheque);
        var byExpense = cheques.ToLookup(c => c.ExpenseId);
        foreach (var row in rows) row.Cheques = byExpense[row.Id].Select(c => new ExpenseChequeDto
        {
            Id = c.Id, Kind = c.Kind, State = c.State, SourceChequeId = c.SourceChequeId, IssuingAccountId = c.IssuingAccountId,
            IssuingAccountName = c.Kind == ExpenseChequeKind.Issued ? c.BankName : null, Number = c.Number,
            BankName = c.BankName, Recipient = c.Recipient, Amount = c.Amount, DueDate = c.DueDate,
            HandedAt = c.HandedAt, SettledAt = c.SettledAt, Reason = c.Reason
        }).ToList();
        // بخش آنی (نقد/کارت) هزینهٔ ترکیبی برای نمایش کنار نشان چک؛ پرداخت جایگزین خودش نشان جدا دارد.
        foreach (var row in rows)
        {
            var last = byExpense[row.Id].LastOrDefault();
            if (last is not null && last.Kind == ExpenseChequeKind.Issued && !row.ReplacementVoucherId.HasValue)
                row.CashAmount = row.Amount - last.Amount;
        }
    }

    public async Task<ExpenseReportDto> GetReportAsync(int? categoryId, DateTime? from, DateTime? to, string? payment = null)
    {
        DateRangeFilter.EnsureValid(from, to);
        if (from.HasValue && to.HasValue && from.Value.Date > to.Value.Date)
            throw new InvalidOperationException("تاریخ شروع نمی‌تواند پس از تاریخ پایان باشد.");
        var q = _db.Expenses.AsNoTracking().AsQueryable();
        if (categoryId is > 0) q = q.Where(e => e.CategoryId == categoryId);
        if (from.HasValue) q = q.Where(e => e.Date >= from.Value.Date);
        if (to.HasValue && to.Value.Date < DateTime.MaxValue.Date)
            q = q.Where(e => e.Date < to.Value.Date.AddDays(1));
        // SQLite cannot SUM decimal natively. Project only report columns and total in memory;
        // the rows and totals come from the same filtered snapshot, never from a page.
        var rows = await q.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id)
            .Select(e => new ExpenseDto
            {
                Id = e.Id, Number = e.Number, CategoryId = e.CategoryId, Amount = e.Amount,
                Date = e.Date, PayType = e.PayType, TrsAccountId = e.TrsAccountId,
                TrsAccountName = e.TrsAccountName, ReplacementVoucherId = e.ReplacementVoucherId, PaymentVoucherId = e.PaymentVoucherId, Payee = e.Payee, Description = e.Description,
                CreatedAt = e.CreatedAt
            }).ToListAsync();
        var ids = rows.Select(r => r.CategoryId).Distinct().ToList();
        var names = await _db.ExpenseCategories.AsNoTracking().Where(c => ids.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name);
        foreach (var row in rows)
            row.CategoryName = names.TryGetValue(row.CategoryId, out var name) ? name : "—";
        await AttachChequeHistoryAsync(rows);
        if (!string.IsNullOrEmpty(payment))
            rows = rows.Where(r => ExpensePaymentFilter.Matches(r, payment)).ToList();
        return new ExpenseReportDto
        {
            Count = rows.Count, TotalAmount = rows.Sum(r => r.Amount), Items = rows,
            Categories = rows.GroupBy(r => r.CategoryId).Select(g => new ExpenseReportCategoryDto
            {
                CategoryId = g.Key, Name = names.TryGetValue(g.Key, out var name) ? name : "—",
                Count = g.Count(), Amount = g.Sum(r => r.Amount)
            }).OrderByDescending(c => c.Amount).ThenBy(c => c.Name).ToList()
        };
    }

    public async Task<List<string>> SuggestPayeesAsync(string term)
    {
        var key = NormalizePayee(term);
        if (key.Length == 0) return new();
        var names = await _db.Expenses.AsNoTracking().Where(e => e.Payee != null && e.Payee != "")
            .OrderByDescending(e => e.Id).Select(e => e.Payee!).Distinct().ToListAsync();
        return names.Where(n => NormalizePayee(n).Contains(key, StringComparison.OrdinalIgnoreCase))
            .GroupBy(NormalizePayee, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).Take(8).ToList();
    }

    private static string NormalizePayee(string value) => string.Join(" ", value.Replace('ي', 'ی').Replace('ك', 'ک')
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public async Task<ExpenseDto> SaveExpenseAsync(ExpenseDto dto)
    {
        if (dto.Cheques is { Count: > 0 } || (dto.Id > 0 && await _db.ShopExpenseCheques.AnyAsync(c => c.ExpenseId == dto.Id)))
            throw new InvalidOperationException("هزینه دارای تاریخچه چک از مسیر معمول قابل ویرایش نیست.");
        if (dto.CategoryId <= 0)
            throw new InvalidOperationException("نوع هزینه را انتخاب کنید.");
        if (dto.Amount <= 0)
            throw new InvalidOperationException("مبلغ هزینه باید بزرگ‌تر از صفر باشد.");
        var category = await _db.ExpenseCategories.FindAsync(dto.CategoryId)
            ?? throw new InvalidOperationException("دسته هزینه یافت نشد.");

        // هزینهٔ عادی یعنی پول واقعاً پرداخت شده است. قبلاً TrsAccountId فقط نام حساب را
        // روی سند هزینه می‌نوشت و هیچ سند پرداخت خزانه‌ای ساخته نمی‌شد؛ موجودی صندوق/بانک
        // فقط از اسناد خزانهٔ قطعی خوانده می‌شود، پس با ثبت هزینه کم نمی‌شد. حالا حساب
        // اجباری است و سند پرداخت قطعیِ همین هزینه هم‌زمان با آن ثبت می‌شود (دقیقاً مثل
        // پرداخت جایگزین پس از برگشت چک و پاس‌شدن چک صادره در ShopExpenseChequeService).
        if (dto.TrsAccountId is not > 0)
            throw new InvalidOperationException("صندوق/بانک پرداخت را انتخاب کنید؛ مبلغ هزینه از موجودی همان حساب کسر می‌شود.");
        var account = await _db.TrsAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == dto.TrsAccountId!.Value && a.IsActive)
            ?? throw new InvalidOperationException("حساب صندوق/بانک انتخاب‌شده فعال نیست یا یافت نشد.");
        var method = dto.PayType switch
        {
            CashType.Cash => PayMethod.Cash,
            CashType.CardReader or CashType.CardTransfer => PayMethod.Card,
            _ => throw new InvalidOperationException("نوع پرداخت معتبر نیست.")
        };
        var validKind = dto.PayType == CashType.Cash
            ? account.Kind is TreasuryAccountKind.Cash or TreasuryAccountKind.PettyCash
            : account.Kind is TreasuryAccountKind.Bank or TreasuryAccountKind.Pos;
        if (!validKind) throw new InvalidOperationException("نوع حساب با روش پرداخت مطابقت ندارد.");

        var date = (dto.Date == default ? DateTime.Now : dto.Date).Date;
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        Db.Expense entity;
        if (dto.Id == 0)
        {
            var count = await _db.Expenses.CountAsync();
            entity = new Db.Expense { Number = $"EX-{count + 1:0000}", CreatedAt = DateTime.Now, CompanyId = category.CompanyId };
            _db.Expenses.Add(entity);
        }
        else
        {
            entity = await _db.Expenses.Include(e => e.PaymentVoucher).ThenInclude(v => v!.Lines)
                       .FirstOrDefaultAsync(e => e.Id == dto.Id)
                ?? throw new InvalidOperationException("سند هزینه یافت نشد.");
        }

        var companyId = entity.CompanyId ?? category.CompanyId ?? _db.ActiveCompanyId;
        await SaleChequeTreasuryGuard.VerifyCompanyOwnershipAsync(_db, account, companyId);

        var user = _db.CurrentUserName;
        var title = $"پرداخت هزینه {entity.Number} — {category.Name}";
        var voucher = entity.PaymentVoucher;
        var voucherCreated = false;
        var paymentChanged = voucher is null
            || voucher.Date.Date != date
            || voucher.TotalAmount != dto.Amount
            || voucher.Lines.Count != 1
            || voucher.Lines[0].TrsAccountId != account.Id
            || voucher.Lines[0].Method != method;

        if (voucher is null)
        {
            // کنترل موجودی تاریخ‌دار پیش از درج بدهی تازه: ماندهٔ حساب در روز هزینه و در
            // همهٔ روزهای ثبت‌شدهٔ بعدی نباید منفی شود (همان قاعدهٔ پرداخت جایگزین/چک).
            await TreasuryBalanceCalculator.EnsureAvailableOnAndAfterAsync(_db, account.Id, date, dto.Amount);
            var no = (await _db.TrsVouchers.IgnoreQueryFilters().Where(v => v.Kind == TreasuryKind.Payment).Select(v => (int?)v.Number).MaxAsync() ?? 0) + 1;
            voucher = new Db.TrsVoucher { CompanyId = companyId, Number = no, Kind = TreasuryKind.Payment,
                Date = date, Description = title, Status = TreasuryStatus.Confirmed, TotalAmount = dto.Amount,
                CashAmount = dto.Amount, CreatedBy = user, ConfirmedBy = user, CreatedAt = DateTime.Now, ConfirmedAt = DateTime.Now,
                Lines = new() { new Db.TrsVoucherLine { RowNo = 1, TrsAccountId = account.Id, Amount = dto.Amount, Method = method, Description = title } } };
            entity.PaymentVoucher = voucher;
            voucherCreated = true;
        }
        else if (paymentChanged)
        {
            // سند پرداخت درجا اصلاح می‌شود تا شمارهٔ سند خزانه ثابت بماند؛ اعتبار موجودی
            // پس از ذخیره با مبلغ صفر سنجیده می‌شود (بدهی تازه همین حالا در تراکنش است).
            voucher.Date = date;
            voucher.Description = title;
            voucher.TotalAmount = dto.Amount;
            voucher.CashAmount = dto.Amount;
            voucher.ChequeAmount = 0;
            if (voucher.Lines.Count == 0)
            {
                voucher.Lines.Add(new Db.TrsVoucherLine { RowNo = 1, TrsAccountId = account.Id, Amount = dto.Amount, Method = method, Description = title });
            }
            else
            {
                voucher.Lines[0].TrsAccountId = account.Id;
                voucher.Lines[0].Amount = dto.Amount;
                voucher.Lines[0].Method = method;
                voucher.Lines[0].Description = title;
                if (voucher.Lines.Count > 1)
                    _db.TrsVoucherLines.RemoveRange(voucher.Lines.Skip(1).ToList());
            }
        }
        else
        {
            voucher.Description = title;
            voucher.Lines[0].Description = title;
        }

        entity.CategoryId = dto.CategoryId;
        entity.Amount = dto.Amount;
        entity.Date = date;
        entity.PayType = dto.PayType;
        entity.TrsAccountId = account.Id;
        entity.TrsAccountName = account.Name;
        entity.Payee = string.IsNullOrWhiteSpace(dto.Payee) ? null : dto.Payee.Trim();
        entity.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
        await _db.SaveChangesAsync();

        if (!voucherCreated && paymentChanged)
            await TreasuryBalanceCalculator.EnsureAvailableOnAndAfterAsync(_db, account.Id, date, 0m);

        await transaction.CommitAsync();
        dto.Id = entity.Id;
        dto.Number = entity.Number;
        dto.CategoryName = category.Name;
        dto.CreatedAt = entity.CreatedAt;
        dto.TrsAccountId = entity.TrsAccountId;
        dto.TrsAccountName = entity.TrsAccountName;
        dto.PaymentVoucherId = entity.PaymentVoucherId;
        return dto;
    }

    public async Task DeleteExpenseAsync(int id)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var e = await _db.Expenses.Include(x => x.PaymentVoucher).ThenInclude(v => v!.Lines)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return;
        if (await _db.ShopExpenseCheques.AnyAsync(c => c.ExpenseId == id))
            throw new InvalidOperationException("هزینه دارای سابقه چک برای حفظ تاریخچه قابل حذف نیست.");
        // حذف هزینه یعنی برگشت مبلغ به موجودی حساب؛ سند پرداخت خزانهٔ آن هم در همان
        // تراکنش حذف می‌شود تا موجودی و سند هزینه هیچ‌وقت از هم جدا نمانند.
        if (e.PaymentVoucher is not null)
        {
            _db.TrsVoucherLines.RemoveRange(e.PaymentVoucher.Lines);
            _db.TrsVouchers.Remove(e.PaymentVoucher);
        }
        _db.Expenses.Remove(e);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    public async Task<decimal> GetTotalAsync(DateTime from, DateTime to)
    {
        var list = await _db.Expenses.AsNoTracking()
            .Where(e => e.Date >= from && e.Date < to).ToListAsync();
        return list.Sum(e => e.Amount);
    }
}
