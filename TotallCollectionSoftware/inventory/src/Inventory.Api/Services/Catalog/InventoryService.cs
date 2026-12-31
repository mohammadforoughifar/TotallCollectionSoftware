using System.Globalization;
using System.Data;
using Inventory.Api.Services.Invoicing;
using Inventory.Api.Services.Treasury;
using Db = Inventory.Api.Data;
using Quantities = System.Collections.Generic.Dictionary<(int WarehouseId, int ProductId), decimal>;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Inventory.Api.Services;

/// <summary>
/// پیاده‌سازی منطق اصلی برنامه: کالا، انبار، طرف حساب، خرید/فروش، کاردکس، نقطه سفارش و داشبورد.
/// </summary>
public partial class InventoryService : IInventoryService
{
    private const string ProductInitialStockDescriptionPrefix = "موجودی اولیه هنگام تعریف کالا —";

    private readonly Db.AppDbContext _db;
    private readonly ILogger<InventoryService> _log;

    public InventoryService(Db.AppDbContext db, ILogger<InventoryService> log, IConfiguration? configuration = null)
    {
        _db = db;
        _log = log;
    }

    // =============================== تنظیمات ===============================

    public async Task<AppSettings> GetSettingsAsync()
    {
        var s = await _db.AppSettings.FirstOrDefaultAsync();
        var locked = await ShopCostingGuard.HasOperationalMovementAsync(_db);
        return s is null
            ? new AppSettings { CostingMethodLocked = locked }
            : new AppSettings { ProformaValidityDays = s.ProformaValidityDays, CostingMethod = s.CostingMethod, CostingMethodLocked = locked, AllowNegativeStock = s.AllowNegativeStock, ItServerUrl = s.ItServerUrl, ItCompanyName = s.ItCompanyName, BaleBotToken = s.BaleBotToken, BaleSafirApiAccessKey = s.BaleSafirApiAccessKey, BaleSafirBotId = s.BaleSafirBotId, EitaaToken = s.EitaaToken, MessengerSenderNumber = s.MessengerSenderNumber, NotifyBannerMs = s.NotifyBannerMs, NotifyToastMs = s.NotifyToastMs,
                // کلید پیامک هرگز بیرون نمی‌رود؛ فقط نشانهٔ کوتاه آن تا مدیر بداند ذخیره شده است.
                KavenegarApiKey = null, KavenegarApiKeyHint = MaskKey(s.KavenegarApiKey),
                KavenegarSender = s.KavenegarSender, KavenegarSdkSendEnabled = s.KavenegarSdkSendEnabled };
    }

    public async Task<AppSettings> SaveSettingsAsync(AppSettings dto)
    {
        var method = (dto.CostingMethod ?? "Average").Trim();
        if (method is not ("Average" or "FIFO" or "LIFO"))
            throw new InvalidOperationException("روش قیمت‌گذاری باید یکی از مقادیر Average، FIFO یا LIFO باشد.");

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var s = await _db.AppSettings.FirstOrDefaultAsync();
        var currentMethod = s?.CostingMethod ?? "Average";
        if (!string.Equals(currentMethod, method, StringComparison.Ordinal) &&
            await ShopCostingGuard.HasOperationalMovementAsync(_db))
            throw new InvalidOperationException("پس از ثبت گردش عملیاتی تغییر روش بهایابی مجاز نیست.");
        if (s is null)
        {
            s = new Db.AppSetting();
            _db.AppSettings.Add(s);
        }
        if (dto.ProformaValidityDays < 0 || dto.ProformaValidityDays > 3650)
            throw new InvalidOperationException("مدت اعتبار پیش‌فاکتور باید بین صفر و ۳۶۵۰ روز باشد.");
        s.ProformaValidityDays = dto.ProformaValidityDays;
        s.CostingMethod = method;
        s.AllowNegativeStock = dto.AllowNegativeStock;
        s.ItServerUrl = string.IsNullOrWhiteSpace(dto.ItServerUrl) ? null : dto.ItServerUrl.Trim().TrimEnd('/');
        s.ItCompanyName = string.IsNullOrWhiteSpace(dto.ItCompanyName) ? null : dto.ItCompanyName.Trim();
        s.BaleBotToken = string.IsNullOrWhiteSpace(dto.BaleBotToken) ? null : dto.BaleBotToken.Trim();
        s.BaleSafirApiAccessKey = string.IsNullOrWhiteSpace(dto.BaleSafirApiAccessKey) ? null : dto.BaleSafirApiAccessKey.Trim();
        // شناسهٔ بازو: اگر مدیر آن را وارد نکرده باشد، از عدد ابتدای توکن ربات استخراج می‌شود
        // (قالب توکن بله: 123456789:abc…) — چون سرویس سفیر همین شناسه را می‌خواهد.
        s.BaleSafirBotId = dto.BaleSafirBotId is > 0
            ? dto.BaleSafirBotId
            : ExtractBotId(s.BaleBotToken);
        s.EitaaToken = string.IsNullOrWhiteSpace(dto.EitaaToken) ? null : dto.EitaaToken.Trim();
        s.MessengerSenderNumber = string.IsNullOrWhiteSpace(dto.MessengerSenderNumber) ? "09111189771" : dto.MessengerSenderNumber.Trim();
        // مدت نمایش اعلان‌ها و پیام‌ها (سراسری): ۰ = تا بستن دستی، در غیر این‌صورت بین ۵ ثانیه تا ۱ ساعت؛ مقدار نامعتبر → پیش‌فرض
        s.NotifyBannerMs = SanitizeNotifyMs(dto.NotifyBannerMs, 120_000);
        s.NotifyToastMs = SanitizeNotifyMs(dto.NotifyToastMs, 20_000);
        // کلید پیامک فقط‌نوشتنی است: چون خواندن آن را برنمی‌گرداند، یک ذخیرهٔ معمولی
        // نباید کلید را پاک کند. خالی = دست‌نخورده، مقدار تازه = جایگزینی،
        // و پاک کردن فقط با درخواست صریح مدیر انجام می‌شود.
        if (dto.ClearKavenegarApiKey) s.KavenegarApiKey = null;
        else if (!string.IsNullOrWhiteSpace(dto.KavenegarApiKey)) s.KavenegarApiKey = dto.KavenegarApiKey.Trim();
        s.KavenegarSender = string.IsNullOrWhiteSpace(dto.KavenegarSender) ? null : dto.KavenegarSender.Trim();
        s.KavenegarSdkSendEnabled = dto.KavenegarSdkSendEnabled;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return await GetSettingsAsync();
    }

    /// <summary>تغییر مستقل روش بدون دسترسی به سایر تنظیمات حساس.</summary>
    public async Task<ShopCostingMethodDto> SaveCostingMethodAsync(string? method)
    {
        method = method?.Trim();
        if (method is not ("Average" or "FIFO" or "LIFO"))
            throw new InvalidOperationException("روش قیمت‌گذاری باید یکی از مقادیر Average، FIFO یا LIFO باشد.");
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var setting = await _db.AppSettings.FirstOrDefaultAsync();
        if (!string.Equals(setting?.CostingMethod ?? "Average", method, StringComparison.Ordinal) &&
            await ShopCostingGuard.HasOperationalMovementAsync(_db))
            throw new InvalidOperationException("پس از ثبت گردش عملیاتی تغییر روش بهایابی مجاز نیست.");
        if (setting is null) { setting = new Db.AppSetting(); _db.AppSettings.Add(setting); }
        setting.CostingMethod = method;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return new ShopCostingMethodDto { Method = setting.CostingMethod, Locked = await ShopCostingGuard.HasOperationalMovementAsync(_db) };
    }

    private static string? MaskKey(string? key)
    {
        var trimmed = key?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        return trimmed.Length <= 4 ? new string('\u2022', 8) : new string('\u2022', 8) + trimmed[^4..];
    }

    /// <summary>اعتبارسنجی مدت نمایش (میلی‌ثانیه): ۰ = تا بستن دستی؛ در غیر این‌صورت بین ۵۰۰۰ تا ۳۶۰۰۰۰۰؛ خارج از بازه → مقدار پیش‌فرض.</summary>
    private static int SanitizeNotifyMs(int ms, int fallback)
        => ms == 0 ? 0 : (ms >= 5_000 && ms <= 3_600_000 ? ms : fallback);

    /// <summary>
    /// استخراج شناسهٔ عددی بازو از توکن ربات بله (قالب «123456789:abc…»).
    /// سرویس سفیر همین عدد را به‌عنوان <c>bot_id</c> می‌خواهد.
    /// </summary>
    internal static int? ExtractBotId(string? botToken)
    {
        if (string.IsNullOrWhiteSpace(botToken)) return null;
        var token = botToken.Trim();
        var colon = token.IndexOf(':');
        var head = colon > 0 ? token[..colon] : token;
        return int.TryParse(head, out var id) && id > 0 ? id : null;
    }

    // =============================== معرف (بازاریاب) ===============================

    public async Task<List<Referrer>> GetReferrersAsync(bool activeOnly = false, Paging.Request? pagination = null, string? search = null)
    {
        var q = _db.Referrers.AsQueryable();
        if (activeOnly) q = q.Where(r => r.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            q = q.Where(r => r.Name.Contains(term));
        }
        var list = await q.OrderBy(r => r.Name).ThenBy(x => x.Id).ToPageListAsync(pagination);

        var counts = await _db.Transactions
            .Where(t => t.ReferrerId != null && list.Select(r => r.Id).Contains(t.ReferrerId.Value))
            .GroupBy(t => t.ReferrerId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToListAsync();

        return list.Select(r => new Referrer
        {
            Id = r.Id,
            Name = r.Name,
            CompanyName = r.CompanyName,
            Phone = r.Phone,
            GoodsCommissionPercent = r.GoodsCommissionPercent,
            ServiceCommissionPercent = r.ServiceCommissionPercent,
            CardNumber = r.CardNumber,
            Iban = r.Iban,
            CanViewProducts = r.CanViewProducts,
                MaxDiscountPercent = r.MaxDiscountPercent,
            IsActive = r.IsActive,
            CreatedAt = r.CreatedAt,
            OrderCount = counts.FirstOrDefault(x => x.Id == r.Id)?.Count ?? 0
        }).ToList();
    }

    public async Task<Referrer> SaveReferrerAsync(Referrer dto)
    {
        var phoneError = ShopIdentifierRules.ValidatePhone(dto.Phone, "تلفن معرف");
        if (phoneError is not null) throw new InvalidOperationException(phoneError);
        dto.Phone = ShopIdentifierRules.NormalizePhone(dto.Phone);
        var bank = new TrsAccount { CardNumber = dto.CardNumber, Iban = dto.Iban };
        var bankError = ShopIdentifierRules.ValidateBank(bank);
        if (bankError is not null) throw new InvalidOperationException(bankError);
        dto.CardNumber = bank.CardNumber;
        dto.Iban = bank.Iban;
        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new InvalidOperationException("نام معرف را وارد کنید.");
        if (dto.GoodsCommissionPercent is < 0 or > 100 || dto.ServiceCommissionPercent is < 0 or > 100)
            throw new InvalidOperationException("درصد پورسانت باید بین ۰ و ۱۰۰ باشد.");

        var card = NullIfEmpty(dto.CardNumber)?.Replace(" ", "").Replace("-", "");
        if (card is not null && (card.Length != 16 || !card.All(char.IsDigit)))
            throw new InvalidOperationException("شماره کارت باید ۱۶ رقم باشد.");
        dto.CardNumber = card;

        var iban = NullIfEmpty(dto.Iban)?.Replace(" ", "").ToUpperInvariant();
        if (iban is not null)
        {
            if (iban.StartsWith("IR")) iban = iban[2..];
            if (iban.Length != 24 || !iban.All(char.IsDigit))
                throw new InvalidOperationException("شماره شبا باید ۲۴ رقم (بدون IR) باشد.");
        }
        dto.Iban = iban;

        var name = dto.Name.Trim();
        var dup = await _db.Referrers.AnyAsync(r => r.Name == name && r.Id != dto.Id);
        if (dup) throw new InvalidOperationException("معرفی با این نام از قبل وجود دارد.");

        Db.Referrer entity;
        if (dto.Id == 0)
        {
            entity = new Db.Referrer { CreatedAt = DateTime.Now };
            _db.Referrers.Add(entity);
        }
        else
        {
            entity = await _db.Referrers.FindAsync(dto.Id)
                ?? throw new InvalidOperationException("معرف یافت نشد.");
        }

        entity.Name = name;
        entity.CompanyName = NullIfEmpty(dto.CompanyName);
        entity.Phone = NullIfEmpty(dto.Phone);
        entity.GoodsCommissionPercent = dto.GoodsCommissionPercent;
        entity.ServiceCommissionPercent = dto.ServiceCommissionPercent;
        entity.CardNumber = NullIfEmpty(dto.CardNumber);
        entity.Iban = NullIfEmpty(dto.Iban);
        entity.CanViewProducts = dto.CanViewProducts;
        entity.IsActive = dto.IsActive;
        await _db.SaveChangesAsync();

        dto.Id = entity.Id;
        dto.CreatedAt = entity.CreatedAt;
        return dto;
    }

    public async Task DeleteReferrerAsync(int id)
    {
        var r = await _db.Referrers.FindAsync(id);
        if (r is null) return;
        var used = await _db.Transactions.AnyAsync(t => t.ReferrerId == id);
        if (used) throw new InvalidOperationException("این معرف دارای اسناد فروش است و قابل حذف نیست؛ می‌توانید آن را غیرفعال کنید.");
        var hasPayments = await _db.ReferrerPayments.AnyAsync(p => p.ReferrerId == id);
        if (hasPayments) throw new InvalidOperationException("این معرف دارای سند پرداخت است و قابل حذف نیست؛ می‌توانید آن را غیرفعال کنید.");
        _db.Referrers.Remove(r);
        await _db.SaveChangesAsync();
    }

    // =============================== کیف پول و پرداخت معرف ===============================

    /// <summary>جمع پورسانت یک معرف روی همه اسناد فروش او.</summary>
    private async Task<decimal> ComputeReferrerCommissionAsync(int referrerId)
    {
        var txns = await _db.Transactions.Include(t => t.Lines)
            .Where(t => t.ReferrerId == referrerId && t.Type == TransactionType.Sale)
            .ToListAsync();

        var saleIds = txns.Select(t => t.Id).ToList();
        var charges = await _db.SaleChequeCharges.AsNoTracking().Where(c => saleIds.Contains(c.TransactionId))
            .ToDictionaryAsync(c => c.TransactionId, c => c.Amount);
        decimal total = 0;
        foreach (var t in txns)
        {
            var order = await ToOrderDtoAsync(t, charges.GetValueOrDefault(t.Id), includeDeliverySignature: false); // شامل محاسبه سود و پورسانت
            // Never turn unknown rates into zero or treat a newly recorded sale's
            // estimated goods cost as a definite, payable wallet liability. Old
            // documents retain their prior estimated wallet behavior.
            if (!order.CommissionAmount.HasValue || (order.CommissionRatesAreHistorical && order.HasEstimatedSaleCost))
                throw new InvalidOperationException("پورسانت قطعی یکی از فروش‌های معرف قابل محاسبه نیست؛ نرخ معرف و بهای ثبت‌شده کالا را بررسی کنید.");
            total += order.CommissionAmount.Value;
        }
        return total;
    }

    /// <summary>نگاشت سبک معرف به DTO کیف پول (بدون مبالغ).</summary>
    private static Referrer MapWallet(Db.Referrer r, int orderCount = 0) => new()
    {
        Id = r.Id,
        Name = r.Name,
        CompanyName = r.CompanyName,
        Phone = r.Phone,
        GoodsCommissionPercent = r.GoodsCommissionPercent,
        ServiceCommissionPercent = r.ServiceCommissionPercent,
        CardNumber = r.CardNumber,
        Iban = r.Iban,
        CanViewProducts = r.CanViewProducts,
                MaxDiscountPercent = r.MaxDiscountPercent,
        IsActive = r.IsActive,
        CreatedAt = r.CreatedAt,
        OrderCount = orderCount
    };

    public async Task<Referrer?> GetReferrerWalletAsync(int referrerId)
    {
        var referrer = await _db.Referrers.AsNoTracking().FirstOrDefaultAsync(r => r.Id == referrerId);
        if (referrer is null) return null;
        var count = await _db.Transactions.CountAsync(t => t.ReferrerId == referrerId);
        // Sum in memory, as in the list implementation, for SQLite decimal support.
        var payments = await _db.ReferrerPayments.AsNoTracking().Where(p => p.ReferrerId == referrerId).ToListAsync();
        var dto = MapWallet(referrer, count);
        dto.TotalCommission = await ComputeReferrerCommissionAsync(referrerId);
        dto.TotalPaid = payments.Sum(p => p.Amount);
        dto.WalletBalance = dto.TotalCommission - dto.TotalPaid;
        return dto;
    }

    public async Task<List<Referrer>> GetReferrerWalletsAsync(string? search, string? sortBy, bool desc,
        Paging.Request? pagination = null)
    {
        // فیلتر جست‌وجو در SQL.
        var q = _db.Referrers.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(r => r.Name.Contains(s) || (r.CompanyName != null && r.CompanyName.Contains(s)));
        }

        var mode = sortBy?.ToLowerInvariant();
        if (mode != "commission" && mode != "paid" && mode != "balance") mode = "name";

        if (mode is "commission" or "balance")
        {
            // کلید این دو مرتب‌سازی (پورسانت/مانده) به محاسبهٔ پورسانت روی زنجیرهٔ بهای تمام‌شدهٔ
            // FIFO/LIFO/میانگین وابسته است و در SQL قابل بیان نیست؛ بنابراین فقط برای این دو حالت،
            // مبالغ همهٔ معرف‌ها محاسبه و در حافظه مرتب می‌شود و سپس صفحهٔ درخواستی برش می‌خورد.
            // راه‌حل بلندمدتِ Database-level: ذخیرهٔ پورسانت روی سند فروش هنگام ثبت است.
            var all = await q.OrderBy(r => r.Name).ThenBy(r => r.Id).ToListAsync();
            var allIds = all.Select(r => r.Id).ToList();
            var orderCounts = allIds.Count == 0
                ? new Dictionary<int, int>()
                : await _db.Transactions
                    .Where(t => t.ReferrerId != null && allIds.Contains(t.ReferrerId.Value))
                    .GroupBy(t => t.ReferrerId!.Value)
                    .Select(g => new { Id = g.Key, Count = g.Count() })
                    .ToDictionaryAsync(x => x.Id, x => x.Count);
            var paidMap = (await _db.ReferrerPayments.AsNoTracking().ToListAsync())
                .GroupBy(p => p.ReferrerId).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

            var walletList = new List<Referrer>();
            foreach (var r in all)
            {
                var dto = MapWallet(r, orderCounts.TryGetValue(r.Id, out var oc) ? oc : 0);
                dto.TotalCommission = await ComputeReferrerCommissionAsync(r.Id);
                dto.TotalPaid = paidMap.TryGetValue(r.Id, out var paid) ? paid : 0;
                dto.WalletBalance = dto.TotalCommission - dto.TotalPaid;
                walletList.Add(dto);
            }

            var sorted = mode == "commission"
                ? (desc ? walletList.OrderByDescending(r => r.TotalCommission) : walletList.OrderBy(r => r.TotalCommission))
                : (desc ? walletList.OrderByDescending(r => r.WalletBalance) : walletList.OrderBy(r => r.WalletBalance));
            var list = sorted.ThenBy(r => r.Name).ThenBy(r => r.Id).ToList();
            if (pagination is { IsPaged: true })
            {
                pagination.SetTotal(list.Count);
                if (pagination.Skip > 0) list = list.Skip(pagination.Skip).ToList();
                if (pagination.Take is > 0) list = list.Take(pagination.Take.Value).ToList();
            }
            return list;
        }

        // name/paid: فیلتر → ترتیب → شمارش → صفحه در SQL؛ مبالغ فقط برای رکوردهای صفحه محاسبه می‌شود.
        // مرتب‌سازی paid روی SUM پرداختی‌ها در SQL (به‌خاطر نبود Sum دسیمال در SQLite با معادل double).
        IOrderedQueryable<Db.Referrer> ordered;
        if (mode == "paid")
        {
            ordered = _db.Database.IsSqlite()
                ? (desc
                    ? q.OrderByDescending(r => _db.ReferrerPayments.Where(p => p.ReferrerId == r.Id).Sum(p => (double?)p.Amount) ?? 0)
                    : q.OrderBy(r => _db.ReferrerPayments.Where(p => p.ReferrerId == r.Id).Sum(p => (double?)p.Amount) ?? 0))
                : (desc
                    ? q.OrderByDescending(r => _db.ReferrerPayments.Where(p => p.ReferrerId == r.Id).Sum(p => (decimal?)p.Amount) ?? 0m)
                    : q.OrderBy(r => _db.ReferrerPayments.Where(p => p.ReferrerId == r.Id).Sum(p => (decimal?)p.Amount) ?? 0m));
        }
        else
        {
            ordered = desc ? q.OrderByDescending(r => r.Name) : q.OrderBy(r => r.Name);
        }

        var page = await ordered.ThenBy(r => r.Name).ThenBy(r => r.Id).ToPageListAsync(pagination);
        var pageIds = page.Select(r => r.Id).ToList();
        var pageOrderCounts = pageIds.Count == 0
            ? new Dictionary<int, int>()
            : await _db.Transactions
                .Where(t => t.ReferrerId != null && pageIds.Contains(t.ReferrerId.Value))
                .GroupBy(t => t.ReferrerId!.Value)
                .Select(g => new { Id = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Id, x => x.Count);
        var pagePaid = pageIds.Count == 0
            ? new List<Db.ReferrerPayment>()
            : await _db.ReferrerPayments.AsNoTracking().Where(p => pageIds.Contains(p.ReferrerId)).ToListAsync();
        var pagePaidMap = pagePaid.GroupBy(p => p.ReferrerId).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var result = new List<Referrer>();
        foreach (var r in page)
        {
            var dto = MapWallet(r, pageOrderCounts.TryGetValue(r.Id, out var pc) ? pc : 0);
            dto.TotalCommission = await ComputeReferrerCommissionAsync(r.Id);
            dto.TotalPaid = pagePaidMap.TryGetValue(r.Id, out var paid) ? paid : 0;
            dto.WalletBalance = dto.TotalCommission - dto.TotalPaid;
            result.Add(dto);
        }
        return result;
    }

    public async Task<List<ReferrerPayment>> GetReferrerPaymentsAsync(int? referrerId, Paging.Request? pagination = null)
    {
        var q = _db.ReferrerPayments.AsQueryable();
        if (referrerId is > 0) q = q.Where(p => p.ReferrerId == referrerId);
        var list = await q.OrderByDescending(p => p.Date).ThenByDescending(p => p.Id).ToPageListAsync(pagination);

        var names = await _db.Referrers.ToDictionaryAsync(r => r.Id, r => r.Name);
        return list.Select(p => new ReferrerPayment
        {
            Id = p.Id,
            ReferrerId = p.ReferrerId,
            ReferrerName = names.TryGetValue(p.ReferrerId, out var n) ? n : "",
            Number = p.Number,
            Amount = p.Amount,
            Date = p.Date,
            Description = p.Description,
            CreatedAt = p.CreatedAt
        }).ToList();
    }

    public async Task<ReferrerPayment> AddReferrerPaymentAsync(ReferrerPayment dto)
    {
        if (dto.ReferrerId <= 0) throw new InvalidOperationException("معرف را انتخاب کنید.");
        if (dto.Amount <= 0) throw new InvalidOperationException("مبلغ پرداخت باید بزرگ‌تر از صفر باشد.");
        _ = await _db.Referrers.FindAsync(dto.ReferrerId)
            ?? throw new InvalidOperationException("معرف یافت نشد.");

        // شماره سند پرداخت: PY-0001
        var count = await _db.ReferrerPayments.CountAsync();
        string number;
        do { number = $"PY-{++count:0000}"; }
        while (await _db.ReferrerPayments.AnyAsync(p => p.Number == number));

        var entity = new Db.ReferrerPayment
        {
            ReferrerId = dto.ReferrerId,
            Number = number,
            Amount = dto.Amount,
            Date = dto.Date == default ? DateTime.Now : dto.Date,
            Description = NullIfEmpty(dto.Description),
            CreatedAt = DateTime.Now
        };
        _db.ReferrerPayments.Add(entity);
        await _db.SaveChangesAsync();

        dto.Id = entity.Id;
        dto.Number = entity.Number;
        dto.Date = entity.Date;
        dto.CreatedAt = entity.CreatedAt;
        return dto;
    }

    public async Task DeleteReferrerPaymentAsync(int id)
    {
        var p = await _db.ReferrerPayments.FindAsync(id);
        if (p is null) return;
        _db.ReferrerPayments.Remove(p);
        await _db.SaveChangesAsync();
    }

    // =============================== محاسبه بهای تمام‌شده (Average / FIFO / LIFO) ===============================

    /// <summary>
    /// محاسبه بهای تمام‌شده واحد برای هر سطر فروش یک کالا در یک انبار، طبق روش قیمت‌گذاری.
    /// خروجی: نگاشت شناسه سطر فروش ← بهای تمام‌شده واحد.
    /// </summary>
    private static Dictionary<int, decimal> ComputeSaleCosts(
        List<Db.Transaction> orderedTxns, int productId, string method, decimal defaultCost)
    {
        // محاسبهٔ لایه‌ها در Inventory.Shared انجام می‌شود تا پیش‌نمایش فرم فاکتور و همین
        // مسیر ثبت سند یک پیاده‌سازی داشته باشند؛ اختلاف روش/فرمول پذیرفته نیست.
        var moves = new List<SaleCostMove>();
        foreach (var t in orderedTxns)
            foreach (var l in t.Lines.Where(l => l.ProductId == productId).OrderBy(l => l.Id))
                moves.Add(new SaleCostMove(l.Id, t.Type, l.Quantity, l.Price, l.UnitCostSnapshot, l.NonStockReturn));

        var targets = moves.Where(m => m.Type is TransactionType.Sale or TransactionType.PurchaseReturn
                or TransactionType.WarrantyOut or TransactionType.Scrap)
            .Select(m => m.LineId).ToList();
        var estimates = SaleCostLayers.Compute(moves, targets, method, defaultCost);
        var result = new Dictionary<int, decimal>(estimates.Count);
        foreach (var (lineId, estimate) in estimates)
            result[lineId] = estimate.UnitCost;
        return result;
    }

    /// <summary>
    /// بهای فروش دارای ردیف مالی را پیش از ثبت سند و در همان تراکنش نگه می‌دارد.
    /// برای برگشت آتی نباید قیمت فروش را به جای بهای کالای خارج‌شده وارد انبار کرد.
    /// </summary>
    private async Task FreezeChargedSaleCostsAsync(Db.Transaction sale, Dictionary<int, Db.Product> products, string costingMethod)
    {
        if (_db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("ثبت بهای فروش باید داخل تراکنش فاکتور انجام شود.");
        foreach (var group in sale.Lines.GroupBy(l => l.ProductId))
        {
            if (!products.TryGetValue(group.Key, out var product))
                throw new InvalidOperationException("کالای فاکتور برای تعیین بهای تمام‌شده یافت نشد.");
            // Services do not create stock. Internal repair/warranty rows already carry
            // their actual cost and must not be overwritten by the stock estimate.
            if (product.IsService) continue;
            var unpricedLines = group.Where(l => !l.UnitCostSnapshot.HasValue).ToList();
            if (unpricedLines.Count == 0) continue;
            // Combine legacy shop movements with the separate warehouse ledger; never
            // estimate from catalogue price when the unified history is incomplete.
            var mixedLedger = await _db.InvStocks.AnyAsync(s => s.ProductId == group.Key && s.WarehouseId == sale.WarehouseId) ||
                              await _db.InvLedger.AnyAsync(e => e.ProductId == group.Key && e.WarehouseId == sale.WarehouseId);
            if (mixedLedger)
            {
                foreach (var line in unpricedLines)
                {
                    var cost = await ComputeUnifiedShopCostAsync(sale, group.Key, line.Id, costingMethod, product.PurchasePrice);
                    if (cost < 0 || cost > 9999999999999999.99m)
                        throw new InvalidOperationException("بهای تمام‌شده کالا در کاردکس یکپارچه قابل تعیین نیست.");
                    line.UnitCostSnapshot = decimal.Round(cost, 2);
                }
                continue;
            }
            var txns = await _db.Transactions.Include(t => t.Lines)
                .Where(t => t.WarehouseId == sale.WarehouseId && t.Lines.Any(l => l.ProductId == group.Key))
                .OrderBy(t => t.Date).ThenBy(t => t.Id).ToListAsync();
            var saleIndex = txns.FindIndex(t => t.Id == sale.Id);
            if (saleIndex < 0) throw new InvalidOperationException("فاکتور برای تعیین بهای تمام‌شده یافت نشد.");
            var throughSale = txns.Take(saleIndex + 1).ToList();
            var reliableLines = ReliableSaleCostLines(throughSale, sale.Id, group.Key);
            var costs = reliableLines.Count == 0 ? new Dictionary<int, decimal>()
                : ComputeSaleCosts(throughSale, group.Key, costingMethod, product.PurchasePrice);
            foreach (var line in unpricedLines)
            {
                // When prior quantities or adjustments cannot substantiate the
                // cost, retain an explicitly estimated result rather than freezing
                // a fallback purchase price as historical fact.
                if (!reliableLines.Contains(line.Id)) { line.UnitCostSnapshot = null; continue; }
                if (!costs.TryGetValue(line.Id, out var cost) || cost < 0 || cost > 9999999999999999.99m)
                    throw new InvalidOperationException("بهای تمام‌شده کالا قابل تعیین نیست؛ ثبت متوقف شد.");
                line.UnitCostSnapshot = decimal.Round(cost, 2);
            }
        }
        await _db.SaveChangesAsync();
    }

    // Conservative confidence check for the same stock chronology consumed by
    // ComputeSaleCosts. An unexplained opening/adjustment or a historical
    // shortfall makes later values estimates, even if a fallback price exists.
    private static HashSet<int> ReliableSaleCostLines(List<Db.Transaction> ordered, int saleId, int productId)
    {
        var reliable = true;
        var available = 0m;
        var hasMovement = false;
        var result = new HashSet<int>();
        foreach (var txn in ordered)
        {
            foreach (var line in txn.Lines.Where(l => l.ProductId == productId && !l.NonStockReturn).OrderBy(l => l.Id))
            {
                if (line.Quantity <= 0) reliable = false;
                switch (txn.Type)
                {
                    case TransactionType.Initial:
                        // Only a priced opening before all other movements is an
                        // unambiguous layer. Later openings/adjustments can reset
                        // history and must not be treated as a reliable cost.
                        if (hasMovement || line.Price <= 0) reliable = false;
                        available = line.Quantity;
                        break;
                    case TransactionType.Purchase:
                        if (line.Price < 0) reliable = false;
                        available += line.Quantity;
                        break;
                    case TransactionType.SaleReturn:
                    case TransactionType.ScrapReturn:
                        if (!line.UnitCostSnapshot.HasValue || line.UnitCostSnapshot.Value < 0) reliable = false;
                        available += line.Quantity;
                        break;
                    case TransactionType.Sale:
                    case TransactionType.PurchaseReturn:
                    case TransactionType.WarrantyOut:
                    case TransactionType.Scrap:
                        if (line.Quantity > available) reliable = false;
                        if (txn.Id == saleId && reliable) result.Add(line.Id);
                        available -= line.Quantity;
                        break;
                    default:
                        reliable = false;
                        available = line.Quantity;
                        break;
                }
                hasMovement = true;
            }
        }
        return result;
    }

    private async Task SnapshotReferrerRatesAsync(Db.Transaction sale)
    {
        sale.ReferrerGoodsPercentSnapshot = null;
        sale.ReferrerServicePercentSnapshot = null;
        if (sale.Type != TransactionType.Sale || sale.ReferrerId is not > 0) return;
        // Query filters enforce the active company. Never infer an old rate from a
        // different company or fill missing historical snapshots automatically.
        var referrer = await _db.Referrers.AsNoTracking().FirstOrDefaultAsync(r => r.Id == sale.ReferrerId.Value)
            ?? throw new InvalidOperationException("معرف مشتری در شرکت جاری یافت نشد؛ مشخصات مشتری را اصلاح کنید.");
        if (referrer.GoodsCommissionPercent is < 0 or > 100 || referrer.ServiceCommissionPercent is < 0 or > 100 ||
            decimal.Round(referrer.GoodsCommissionPercent, 6) != referrer.GoodsCommissionPercent ||
            decimal.Round(referrer.ServiceCommissionPercent, 6) != referrer.ServiceCommissionPercent)
            throw new InvalidOperationException("درصد پورسانت معرف معتبر نیست؛ نرخ کالا و خدمات باید بین صفر و صد و حداکثر شش رقم اعشار باشد.");
        sale.ReferrerGoodsPercentSnapshot = referrer.GoodsCommissionPercent;
        sale.ReferrerServicePercentSnapshot = referrer.ServiceCommissionPercent;
    }

    /// <summary>
    /// مبلغ پورسانت دستی را از دستور ثبت روی سند می‌نشاند.
    /// نبودِ مقدار در دستور یعنی «دست نزن» (در ویرایش، مقدار قبلی حفظ می‌شود)؛
    /// پاک‌کردن آگاهانه با ClearCommissionOverride انجام می‌شود.
    /// </summary>
    private static void ApplyManualCommission(Db.Transaction txn, OrderCommand cmd)
    {
        if (txn.Type != TransactionType.Sale)
        {
            txn.CommissionIsManual = false;
            txn.CommissionOverrideAmount = null;
            return;
        }
        if (cmd.ClearCommissionOverride)
        {
            txn.CommissionIsManual = false;
            txn.CommissionOverrideAmount = null;
            return;
        }
        if (cmd.CommissionOverride is not decimal amount) return;

        if (amount < 0)
            throw new InvalidOperationException("مبلغ پورسانت نمی‌تواند منفی باشد.");
        // مبالغ سامانه اعشار ندارند: پورسانت هم باید ریال صحیح باشد.
        if (amount != decimal.Round(amount, 0))
            throw new InvalidOperationException("مبلغ پورسانت باید به ریال صحیح و بدون اعشار باشد.");
        if (txn.ReferrerId is not > 0)
            throw new InvalidOperationException("برای ثبت پورسانت، ابتدا معرف سند فروش را انتخاب کنید.");

        txn.CommissionIsManual = true;
        txn.CommissionOverrideAmount = SaleReferrerCommission.Round(amount);
    }

    /// <summary>
    /// نگهبان سود: پورسانت دستی نباید سود خالص سند را منفی کند.
    /// (سود نامشخص — کالای بدون بهای تمام‌شده — قابل داوری نیست و رد نمی‌شود.)
    /// </summary>
    private static void EnsureCommissionWithinProfit(Order order)
    {
        if (order.Type != TransactionType.Sale) return;
        if (!order.CommissionIsManual || order.CommissionOverrideAmount is not decimal manual) return;
        if (order.TotalProfit is not decimal profit) return;

        var cap = Math.Max(0m, profit);
        if (manual <= cap) return;

        throw new InvalidOperationException(profit <= 0m
            ? $"پورسانت {manual:N0} ریال مجاز نیست: سود این سند {profit:N0} ریال است و سود خالص منفی می‌شود."
            : $"پورسانت {manual:N0} ریال از سود سند ({profit:N0} ریال) بیشتر است و سود خالص را منفی می‌کند؛ حداکثر مبلغ مجاز {cap:N0} ریال است.");
    }

    /// <summary>تقسیم مبلغ پورسانت دستی روی سطرها به نسبت پورسانت محاسباتی، برای گزارش‌های سطری.</summary>
    private static void DistributeManualCommission(Order order, decimal amount)
    {
        if (order.Lines.Count == 0) return;
        var total = amount < 0m ? 0m : amount;
        var basis = order.Lines.Sum(l => Math.Max(0m, l.Commission ?? 0m));
        if (basis <= 0m)
        {
            foreach (var l in order.Lines) l.Commission = 0m;
            order.Lines[0].Commission = total;
            return;
        }

        decimal assigned = 0m;
        for (var i = 0; i < order.Lines.Count; i++)
        {
            var line = order.Lines[i];
            decimal part;
            if (i == order.Lines.Count - 1)
                part = Math.Max(0m, total - assigned);
            else
                // پورسانت سطری هم ریال صحیح است؛ باقی‌ماندهٔ گرد کردن به سطر آخر می‌رود.
                part = SaleReferrerCommission.Round(total * Math.Max(0m, line.Commission ?? 0m) / basis);
            assigned += part;
            line.Commission = part;
        }
    }

    /// <summary>محاسبه سود سطرهای فروش یک سند + پورسانت معرف.</summary>
    private async Task EnrichSaleProfitAsync(Order order)
    {
        if (order.Type != TransactionType.Sale) return;

        var settings = await GetSettingsAsync();
        var productIds = order.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await _db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

        // واکشی فاکتور در دیتابیس برای دسترسی به Snapshotهای ثبت‌شده روی سطرهای TransactionLine
        var dbTxn = await _db.Transactions.Include(t => t.Lines).FirstOrDefaultAsync(t => t.Id == order.Id);
        var snapshotMap = dbTxn?.Lines.ToDictionary(l => l.Id, l => l.UnitCostSnapshot)
                          ?? new Dictionary<int, decimal?>();
        order.HasEstimatedSaleCost = order.Lines.Any(l => !l.IsService &&
            (!snapshotMap.TryGetValue(l.Id, out var cost) || !cost.HasValue));
        // اسناد افتتاحیه (مانده طرف حساب / دفترچهٔ اقساط) فروش واقعی نیستند؛ «سود» آن‌ها
        // همیشه صفر است تا مبلغ ماندهٔ افتتاحیه هیچ‌جای سامانه به‌عنوان سود شناسایی نشود.
        // قاعده همان OpeningBalanceEdit.StrictSectionOf است (پیشوند، شرح قدیمی یا کالای ساختگی).
        var hasOpeningProductLine = order.Lines.Any(l => products.TryGetValue(l.ProductId, out var op) &&
            (op.Code == OpeningBalanceEdit.ServiceProductCode || op.Code == OpeningBalanceEdit.GoodsProductCode));
        if (OpeningBalanceEdit.IsOpeningDocument(order.Description, order.PaymentMethod, hasOpeningProductLine))
        {
            foreach (var l in order.Lines)
            {
                l.Profit = 0;
                l.Commission = 0;
            }
            order.TotalProfit = 0;
            order.CommissionAmount = 0;
            order.NetProfit = 0;
            order.HasEstimatedSaleCost = false;
            return;
        }
        if (await _db.SaleChequeCancellations.AsNoTracking().AnyAsync(c => c.SaleTransactionId == order.Id))
        {
            foreach (var l in order.Lines)
            {
                l.ReturnedQuantity = l.Quantity;
                l.Profit = 0;
                l.Commission = 0;
            }
            order.TotalProfit = 0;
            order.CommissionAmount = 0;
            order.NetProfit = 0;
            order.HasEstimatedSaleCost = false;
            return;
        }
        // A missing product may have been a service or goods. Do not turn an
        // unresolvable cost/category into a false zero profit or commission.
        if (order.Lines.Any(l => !products.ContainsKey(l.ProductId)))
        {
            order.HasEstimatedSaleCost = true;
            order.TotalProfit = null;
            order.CommissionAmount = null;
            order.NetProfit = null;
            return;
        }
        var retGoodsMap = order.ChequeReturns.SelectMany(r => r.Items).GroupBy(r => r.OriginalLineId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.GoodsBeforeVat));

        foreach (var pid in productIds)
        {
            if (!products.TryGetValue(pid, out var product)) continue;
            var productLines = order.Lines.Where(x => x.ProductId == pid).ToList();

            if (product.IsService)
            {
                // خدمات / اجرت تعمیرات:
                // سود خالص = مبلغ کل سطر (پس از تخفیف) − (هزینه/دستمزد تعمیرکار × تعداد)
                foreach (var l in productLines)
                {
                    l.IsService = true;
                    var netQty = Math.Max(0m, l.Quantity - l.ReturnedQuantity);
                    // بهای تمام‌شده/دستمزد اگر روی سطر نباشد از دیتابیس (UnitCostSnapshot) خوانده می‌شود
                    var unitCost = l.UnitCost ?? (snapshotMap.TryGetValue(l.Id, out var sn) && sn.HasValue ? sn.Value : 0m);
                    l.UnitCost = decimal.Round(unitCost, 2);
                    // سود دقیق با کسر تخفیف و کسر دستمزد تعمیرکار:
                    l.Profit = decimal.Round(l.AfterDiscount - retGoodsMap.GetValueOrDefault(l.Id) - (unitCost * netQty), 2);
                }
                continue;
            }

            foreach (var l in productLines)
            {
                if (!l.UnitCost.HasValue && snapshotMap.TryGetValue(l.Id, out var sn) && sn.HasValue)
                {
                    l.UnitCost = sn.Value;
                }
            }

            foreach (var l in productLines.Where(x => x.UnitCost.HasValue))
            {
                // بهای ذخیره‌شده روی خود سطر (مثل بهای قطعه تعمیری) بر روش عمومی اولویت دارد.
                // سود دقیق = مبلغ کل سطر (پس از تخفیف) − (بهای تمام‌شده × تعداد)
                var unitCost = l.UnitCost!.Value;
                var netQty = Math.Max(0m, l.Quantity - l.ReturnedQuantity);
                var netGoods = Math.Max(0m, l.AfterDiscount - retGoodsMap.GetValueOrDefault(l.Id));
                l.UnitCost = decimal.Round(unitCost, 2);
                l.Profit = decimal.Round(netGoods - (unitCost * netQty), 2);
            }

            var linesNeedingCost = productLines.Where(x => !x.UnitCost.HasValue).ToList();
            if (linesNeedingCost.Count == 0) continue;

            var txns = await _db.Transactions.Include(t => t.Lines)
                .Where(t => t.WarehouseId == order.WarehouseId && t.Lines.Any(l => l.ProductId == pid))
                .OrderBy(t => t.Date).ThenBy(t => t.Id)
                .ToListAsync();

            var costs = ComputeSaleCosts(txns, pid, settings.CostingMethod, product.PurchasePrice);

            foreach (var l in linesNeedingCost)
            {
                var unitCost = costs.TryGetValue(l.Id, out var c) ? c : product.PurchasePrice;
                var netQty = Math.Max(0m, l.Quantity - l.ReturnedQuantity);
                var netGoods = Math.Max(0m, l.AfterDiscount - retGoodsMap.GetValueOrDefault(l.Id));
                l.UnitCost = decimal.Round(unitCost, 2);
                l.Profit = decimal.Round(netGoods - (unitCost * netQty), 2);
            }
        }

        order.TotalProfit = order.Lines.Sum(l => l.Profit ?? 0);

        // پورسانت فقط از سود فروشگاه کم می‌شود، نه از مبلغ یا گردش مشتری.
        // برای فاکتورهای جدید نرخ در زمان ثبت نگهداری شده و پس از برگشت،
        // خدمات از مبلغ پس از تخفیفِ باقیمانده و کالا از سود مثبت محاسبه می‌شود.
        if (order.ReferrerId is > 0 && order.ReferrerGoodsCommissionPercent is decimal goodsRate &&
            order.ReferrerServiceCommissionPercent is decimal serviceRate)
        {
            foreach (var l in order.Lines)
            {
                var profit = l.Profit ?? 0m;
                var remainingAfterDiscount = Math.Max(0m, l.AfterDiscount - retGoodsMap.GetValueOrDefault(l.Id));
                l.Commission = l.IsService && !order.UsesLegacyCommissionPolicy
                    ? SaleReferrerCommission.Service(remainingAfterDiscount, serviceRate)
                    : SaleReferrerCommission.Goods(profit, l.IsService ? serviceRate : goodsRate);
            }
            order.CommissionAmount = order.Lines.Sum(l => l.Commission ?? 0m);
        }

        // پورسانت دستی (توافقی): کاربر مبلغ را در فرم سند فروش وارد کرده است.
        // این مبلغ جای محاسبهٔ درصدی معرف را می‌گیرد، ولی سود خالص هرگز منفی نمی‌شود:
        // مبلغ بیشتر از سود سند به سود سند محدود می‌شود (CommissionClamped) تا نمایش
        // هیچ‌گاه سود منفی نشان ندهد؛ در مسیر ثبت، سرور چنین سندی را با خطای فارسی رد می‌کند.
        if (order.Type == TransactionType.Sale && order.CommissionIsManual &&
            order.CommissionOverrideAmount is decimal manualCommission)
        {
            // پورسانت همیشه ریال صحیح است؛ سقف هم به ریال کامل (به پایین) گرفته می‌شود تا
            // سود خالص هیچ‌گاه منفی نشود.
            var cap = Math.Max(0m, decimal.Floor(order.TotalProfit ?? 0m));
            var rounded = SaleReferrerCommission.Round(manualCommission);
            order.CommissionClamped = rounded > cap;
            order.CommissionAmount = order.CommissionClamped ? cap : rounded;
            DistributeManualCommission(order, order.CommissionAmount.Value);
        }

        // نرخ تاریخی اسناد قدیمی بازسازی نمی‌شود؛ سیاست قبلی آن‌ها تغییر نمی‌کند.
        // اگر معرف موجود نباشد، مبلغ نامشخص را صفر قطعی وانمود نمی‌کنیم.
        order.NetProfit = order.ReferrerId is > 0 && !order.CommissionAmount.HasValue
            ? null : order.TotalProfit - (order.CommissionAmount ?? 0m);
    }

    /// <summary>بررسی منفی نشدن موجودی جفت‌های (انبار، کالا) — با توجه به تنظیمات.</summary>
    private async Task EnsureNoNegativeStockAsync(IEnumerable<(int Wh, int Pid)> pairs)
    {
        var settings = await GetSettingsAsync();
        if (settings.AllowNegativeStock) return;

        foreach (var (wh, pid) in pairs.Distinct())
        {
            var product = await _db.Products.FindAsync(pid);
            if (product is null || product.IsService) continue;
            var st = await _db.Stocks.FirstOrDefaultAsync(s => s.WarehouseId == wh && s.ProductId == pid);
            if (st is not null && st.Quantity < 0)
                throw new InvalidOperationException(
                    $"با این عملیات، موجودی «{product.Name}» منفی می‌شود ({st.Quantity:0.##})؛ عملیات انجام نشد. " +
                    "در صورت نیاز می‌توانید در تنظیمات، موجودی منفی را مجاز کنید.");
        }
    }

    // =============================== گروه کالا ===============================

    public async Task<List<ProductCategory>> GetCategoriesAsync(bool activeOnly = false, Paging.Request? pagination = null)
    {
        var scope = _db.ProductCategories.AsNoTracking().AsQueryable();
        if (activeOnly) scope = scope.Where(c => c.IsActive);
        IOrderedQueryable<Db.ProductCategory> Order(IQueryable<Db.ProductCategory> q) => q
            .OrderBy(c => c.Name).ThenBy(c => c.Id);

        // الگوی DatabaseTreePaging: شمارش و صفحه‌بندی ریشه‌ها در SQL و واکشی کامل
        // زیرشاخه‌های ریشه‌های منتخب؛ total تعداد ریشه‌هاست و ساختار درختی حفظ می‌شود.
        var cats = await Order(scope).ReadTreePageAsync(
            Order(scope.Where(c => c.ParentId == null || c.ParentId == 0 || !scope.Any(p => p.Id == c.ParentId))),
            ids => Order(scope.Where(c => c.ParentId != null && ids.Contains(c.ParentId.Value))),
            c => c.Id, pagination);

        // شمارش کالاهای هر گروه (بر اساس نام گروه ذخیره‌شده روی کالا) — فقط برای گره‌های صفحهٔ جاری
        var catNames = cats.Select(c => c.Name).Distinct().ToList();
        var counts = catNames.Count == 0
            ? new Dictionary<string, int>()
            : await _db.Products
                .Where(p => p.Category != null && catNames.Contains(p.Category))
                .GroupBy(p => p.Category!)
                .Select(g => new { Name = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Name, x => x.Count);

        // ---------- چینش درختی: والدها اول، فرزندان زیر والد با محاسبه عمق ----------
        var byParent = cats.GroupBy(c => c.ParentId).ToDictionary(g => g.Key ?? 0, g => g.OrderBy(c => c.Name).ToList());
        var result = new List<ProductCategory>();

        void Walk(int parentId, int depth, string parentPath)
        {
            if (!byParent.TryGetValue(parentId, out var children)) return;
            foreach (var c in children)
            {
                var path = string.IsNullOrEmpty(parentPath) ? c.Name : $"{parentPath} ← {c.Name}";
                result.Add(new ProductCategory
                {
                    Id = c.Id,
                    Name = c.Name,
                    ParentId = c.ParentId,
                    Description = c.Description,
                    IsActive = c.IsActive,
                    CreatedAt = c.CreatedAt,
                    ProductCount = counts.TryGetValue(c.Name, out var pc) ? pc : 0,
                    Depth = depth,
                    FullPath = path
                });
                Walk(c.Id, depth + 1, path);
            }
        }

        Walk(0, 0, "");

        // گروه‌هایی که والدشان (به هر دلیل) در فهرست نیست، به انتها اضافه می‌شوند
        var seen = result.Select(r => r.Id).ToHashSet();
        foreach (var c in cats.Where(c => !seen.Contains(c.Id)))
            result.Add(new ProductCategory
            {
                Id = c.Id, Name = c.Name, ParentId = c.ParentId, Description = c.Description,
                IsActive = c.IsActive, CreatedAt = c.CreatedAt,
                ProductCount = counts.TryGetValue(c.Name, out var pc2) ? pc2 : 0,
                Depth = 0, FullPath = c.Name
            });

        return result;
    }

    public async Task<ProductCategory> SaveCategoryAsync(ProductCategory dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new InvalidOperationException("نام گروه کالا را وارد کنید.");

        var name = dto.Name.Trim();
        var dup = await _db.ProductCategories.AnyAsync(c => c.Name == name && c.Id != dto.Id);
        if (dup) throw new InvalidOperationException("گروه کالایی با این نام از قبل وجود دارد.");

        // اعتبارسنجی والد: وجود داشته باشد و حلقه در درخت ایجاد نشود
        if (dto.ParentId is > 0)
        {
            if (dto.ParentId == dto.Id)
                throw new InvalidOperationException("یک گروه نمی‌تواند والد خودش باشد.");
            var parent = await _db.ProductCategories.FindAsync(dto.ParentId)
                ?? throw new InvalidOperationException("گروه والد یافت نشد.");

            // افزودن زیرگروه به گروهی که خودش کالا دارد، آن کالاها را روی «گروه والد»
            // رها میکند؛ پیش از ایجاد چنین درختی جلوگیری میشود.
            if (await _db.Products.AnyAsync(p => p.Category == parent.Name || p.CategoryId == parent.Id))
                throw new InvalidOperationException(
                    "این گروه دارای کالا است؛ ابتدا کالاها را به یک زیرگروه منتقل کنید تا گروه فعلی والد نشود.");

            // بررسی حلقه: والد انتخابی نباید از نوادگان همین گروه باشد
            var cursor = parent;
            while (cursor?.ParentId != null)
            {
                if (cursor.ParentId == dto.Id)
                    throw new InvalidOperationException("گروه والد نمی‌تواند زیرگروهِ خود این گروه باشد.");
                cursor = await _db.ProductCategories.FindAsync(cursor.ParentId);
            }
        }

        Db.ProductCategory entity;
        string? oldName = null;
        if (dto.Id == 0)
        {
            entity = new Db.ProductCategory { CreatedAt = DateTime.Now };
            _db.ProductCategories.Add(entity);
        }
        else
        {
            entity = await _db.ProductCategories.FindAsync(dto.Id)
                ?? throw new InvalidOperationException("گروه کالا یافت نشد.");
            oldName = entity.Name;
        }

        entity.Name = name;
        entity.ParentId = dto.ParentId is > 0 ? dto.ParentId : null;
        entity.Description = NullIfEmpty(dto.Description);
        entity.IsActive = dto.IsActive;

        // در صورت تغییر نام گروه، نام روی کالاهای مرتبط هم به‌روزرسانی می‌شود
        if (oldName != null && oldName != name)
        {
            var related = await _db.Products.Where(p => p.Category == oldName).ToListAsync();
            foreach (var p in related) p.Category = name;
        }

        await _db.SaveChangesAsync();

        var count = await _db.Products.CountAsync(p => p.Category == entity.Name);
        return new ProductCategory
        {
            Id = entity.Id,
            Name = entity.Name,
            ParentId = entity.ParentId,
            Description = entity.Description,
            IsActive = entity.IsActive,
            CreatedAt = entity.CreatedAt,
            ProductCount = count
        };
    }

    public async Task DeleteCategoryAsync(int id)
    {
        var c = await _db.ProductCategories.FindAsync(id);
        if (c is null) return;
        var used = await _db.Products.AnyAsync(p => p.Category == c.Name);
        if (used) throw new InvalidOperationException("این گروه دارای کالا است و قابل حذف نیست؛ می‌توانید آن را غیرفعال کنید.");
        var hasChildren = await _db.ProductCategories.AnyAsync(x => x.ParentId == id);
        if (hasChildren) throw new InvalidOperationException("این گروه دارای زیرگروه است؛ ابتدا زیرگروه‌ها را حذف یا جابه‌جا کنید.");
        _db.ProductCategories.Remove(c);
        await _db.SaveChangesAsync();
    }

    // =============================== واحد شمارش ===============================

    public async Task<List<MeasureUnit>> GetUnitsAsync(bool activeOnly = false, Paging.Request? pagination = null, string? search = null)
    {
        var q = _db.MeasureUnits.AsQueryable();
        if (activeOnly) q = q.Where(u => u.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            q = q.Where(u => u.Name.Contains(term));
        }
        var units = await q.OrderBy(u => u.Name).ThenBy(x => x.Id).ToPageListAsync(pagination);

        var counts = await _db.Products
            .GroupBy(p => new { p.CompanyId, p.Unit })
            .Select(g => new { g.Key.CompanyId, Name = g.Key.Unit, Count = g.Count() })
            .ToListAsync();

        return units.Select(u => new MeasureUnit
        {
            Id = u.Id,
            Name = u.Name,
            IsActive = u.IsActive,
            AllowsFractionalQuantity = u.AllowsFractionalQuantity,
            CreatedAt = u.CreatedAt,
            ProductCount = counts.FirstOrDefault(x => x.CompanyId == u.CompanyId && x.Name == u.Name)?.Count ?? 0
        }).ToList();
    }

    public async Task<MeasureUnit> SaveUnitAsync(MeasureUnit dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new InvalidOperationException("نام واحد شمارش را وارد کنید.");

        var name = dto.Name.Trim();
        Db.MeasureUnit entity;
        string? oldName = null;
        if (dto.Id == 0)
        {
            var owner = _db.ActiveCompanyId is > 0 ? _db.ActiveCompanyId : _db.ResolveDefaultCompanyId();
            entity = new Db.MeasureUnit { CompanyId = owner, CreatedAt = DateTime.Now };
        }
        else
        {
            entity = await _db.MeasureUnits.FirstOrDefaultAsync(u => u.Id == dto.Id)
                ?? throw new InvalidOperationException("واحد شمارش یافت نشد.");
            oldName = entity.Name;
        }
        var dup = await _db.MeasureUnits.AnyAsync(u => u.CompanyId == entity.CompanyId && u.Name == name && u.Id != dto.Id);
        if (dup) throw new InvalidOperationException("واحد شمارشی با این نام از قبل وجود دارد.");
        if (dto.Id == 0) _db.MeasureUnits.Add(entity);

        entity.Name = name;
        entity.IsActive = dto.IsActive;
        // Old clients may omit the new field; never erase a saved decision.
        entity.AllowsFractionalQuantity = dto.AllowsFractionalQuantity ?? entity.AllowsFractionalQuantity
            ?? ShopQuantityRules.DefaultAllowsFraction(name);

        // در صورت تغییر نام واحد، روی کالاهای مرتبط هم اعمال می‌شود
        if (oldName != null && oldName != name)
        {
            var related = await _db.Products.Where(p => p.CompanyId == entity.CompanyId && p.Unit == oldName).ToListAsync();
            foreach (var p in related) p.Unit = name;
        }

        await _db.SaveChangesAsync();

        var count = await _db.Products.CountAsync(p => p.CompanyId == entity.CompanyId && p.Unit == entity.Name);
        return new MeasureUnit
        {
            Id = entity.Id, Name = entity.Name, IsActive = entity.IsActive,
            AllowsFractionalQuantity = entity.AllowsFractionalQuantity,
            CreatedAt = entity.CreatedAt, ProductCount = count
        };
    }

    public async Task DeleteUnitAsync(int id)
    {
        var u = await _db.MeasureUnits.FirstOrDefaultAsync(unit => unit.Id == id);
        if (u is null) return;
        var used = await _db.Products.AnyAsync(p => p.CompanyId == u.CompanyId && p.Unit == u.Name);
        if (used) throw new InvalidOperationException("این واحد روی کالاها استفاده شده و قابل حذف نیست؛ می‌توانید آن را غیرفعال کنید.");
        _db.MeasureUnits.Remove(u);
        await _db.SaveChangesAsync();
    }

    // =============================== ورود اکسل کالا / خدمات ===============================

    // نگاشت ستونها بر اساس «عنوان» انجام میشود تا فایلهای قدیمی ۱۰ستونه هم
    // بدون تغییر کار کنند و ستونهای تازه (ارزش افزوده، وضعیت، شناسه مالیاتی)
    // فقط در صورت وجود خوانده شوند. مقادیر پیشفرض، چینش قدیمی اکسل کالا است.
    private static readonly (string Key, string[] Aliases)[] ProductImportColumnAliases =
    {
        ("code", new[] { "کد کالا", "کد خدمت", "کد" }),
        ("name", new[] { "نام کالا", "نام خدمت", "نام" }),
        ("category", new[] { "گروه", "گروه کالا", "دستهبندی", "دسته بندی" }),
        ("unit", new[] { "واحد", "واحد شمارش" }),
        ("purchase", new[] { "قیمت خرید" }),
        ("sale", new[] { "قیمت فروش" }),
        ("reorder", new[] { "نقطه سفارش", "حداقل موجودی" }),
        ("max", new[] { "حداکثر موجودی", "حداکثر موجودی مطلوب", "تعداد مطلوب" }),
        ("barcode", new[] { "بارکد" }),
        ("desc", new[] { "توضیحات", "شرح" }),
        // موجودی اول دوره (فقط کالا): مقدار مثبت، سند خرید افتتاحیه در انبار انتخاب‌شده می‌سازد.
        ("fraction", new[] { "اعشار مجاز" }),
        ("warehouse", new[] { "انبار کالا", "انبار" }),
        ("image", new[] { "آدرس تصویر" }),
        ("initialQty", new[] { "موجودی اول دوره", "تعداد اولیه", "موجودی اولیه", "موجودی ابتدای دوره",
                               "تعداد اول دوره", "موجودی", "تعداد موجودی", "موجودی افتتاحیه", "مانده اولیه", "افتتاحیه" }),
        ("vat", new[] { "ارزش افزوده", "مالیات بر ارزش افزوده", "VAT" }),
        ("status", new[] { "وضعیت کالا", "وضعیت خدمت", "وضعیت" }),
        ("taxCode", new[] { "شناسه مالیاتی", "کد مالیاتی" })
    };

    private static string NormalizeImportHeader(string? value) =>
        Fa.ToEn(value ?? "").Trim()
          .Replace("\u200c", "").Replace("\u00A0", " ").Replace("-", " ")
          .ToLowerInvariant();

    private static Dictionary<string, int> ResolveImportColumns(ClosedXML.Excel.IXLRow headerRow)
    {
        var cols = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["code"] = 1, ["name"] = 2, ["category"] = 3, ["unit"] = 4,
            ["purchase"] = 5, ["sale"] = 6, ["reorder"] = 7, ["max"] = 8,
            ["barcode"] = 9, ["desc"] = 10, ["vat"] = 0, ["status"] = 0, ["taxCode"] = 0,
            ["initialQty"] = 0
        };
        // حداکثر ۲۰ ستون کافی است (قالب کالا ۱۷ ستون دارد). خواندن سلول خالی
        // در ClosedXML بیخطر است و وابستگی به LastCellUsed روی سطر خالی نداریم.
        var headers = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var c = 1; c <= 20; c++)
        {
            var key = NormalizeImportHeader(headerRow.Cell(c).GetString());
            if (key.Length > 0 && !headers.ContainsKey(key)) headers[key] = c;
        }
        foreach (var (key, aliases) in ProductImportColumnAliases)
        {
            foreach (var alias in aliases)
            {
                if (!headers.TryGetValue(NormalizeImportHeader(alias), out var column)) continue;
                cols[key] = column;
                break;
            }
        }
        return cols;
    }

    /// <summary>
    /// ورود گروهی «کالا» یا «خدمات» از اکسل. علاوه بر ستون‌های قدیمی، ستون‌های
    /// «ارزش افزوده»، «وضعیت کالا/خدمت»، «شناسه مالیاتی» و «تعداد اولیه» خوانده
    /// می‌شوند؛ فایل‌های قدیمی بدون این ستون‌ها همچنان با مقادیر پیش‌فرض وارد می‌شوند.
    /// ردیف‌های موجودی در پایان کل فایل در یک سند خرید افتتاحیه ثبت می‌شوند.
    /// </summary>
    public async Task<ExcelImportResult> ImportProductsAsync(Stream excelStream, int? warehouseId = null,
        ProductImportKind kind = ProductImportKind.Goods)
    {
        var result = await ImportProductsCoreAsync(excelStream, warehouseId, kind, 2, int.MaxValue);
        if (result.StockLines.Count > 0)
        {
            try
            {
                await CreateOpeningStockImportAsync(new ExcelImportStockRequest
                {
                    OperationId = Guid.NewGuid(), WarehouseId = warehouseId!.Value, Lines = result.StockLines
                });
                result.StockImported = 1;
                result.StockLines.Clear();
            }
            catch (Exception ex)
            {
                result.StockFailed = result.StockLines.Count;
                result.Errors.Add($"کالاها ثبت شدند اما سند مشترک موجودی اولیه ثبت نشد: {ex.Message}");
                // Keep StockLines in the response so a caller can repair the
                // document without importing the products a second time.
            }
        }
        return result;
    }

    // Each HTTP request processes only a bounded range. The caller sends the next row
    // from the response, so a large spreadsheet never depends on one 15-minute request.
    public Task<ExcelImportResult> ImportProductsBatchAsync(Stream excelStream, int? warehouseId,
        ProductImportKind kind, int startRow, int maxRows)
        => ImportProductsCoreAsync(excelStream, warehouseId, kind, startRow, maxRows);

    private async Task<ExcelImportResult> ImportProductsCoreAsync(Stream excelStream, int? warehouseId,
        ProductImportKind kind, int startRow, int maxRows)
    {
        var result = new ExcelImportResult();
        var isService = kind == ProductImportKind.Services;

        using var wb = new ClosedXML.Excel.XLWorkbook(excelStream);
        var expectedSheet = isService ? "خدمات" : "کالاها";
        var oppositeSheet = isService ? "کالاها" : "خدمات";
        var ws = wb.Worksheets.FirstOrDefault(x =>
            x.Name.Equals(expectedSheet, StringComparison.OrdinalIgnoreCase));
        if (ws is null && wb.Worksheets.Any(x =>
                x.Name.Equals(oppositeSheet, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(
                $"نوع ورود انتخاب‌شده با برگهٔ «{oppositeSheet}» سازگار نیست؛ نوع ورود درست را انتخاب کنید.");
        ws ??= wb.Worksheets.FirstOrDefault()
               ?? throw new InvalidOperationException("فایل اکسل فاقد کاربرگ (Sheet) است.");

        var lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
        if (lastRow < 2)
            throw new InvalidOperationException("فایل اکسل خالی است؛ دادهها باید از سطر ۲ (بعد از عنوان) شروع شوند.");
        if (startRow < 2 || maxRows < 1)
            throw new ArgumentOutOfRangeException(nameof(startRow));
        result.TotalRows = lastRow - 1;
        var endRow = (int)Math.Min(lastRow, (long)startRow + maxRows - 1);
        result.NextRow = endRow < lastRow ? endRow + 1 : 0;

        var cols = ResolveImportColumns(ws.Row(1));
        var warehouses = await _db.Warehouses.AsNoTracking().Where(w => w.IsActive)
            .Select(w => new { w.Id, w.Name }).ToListAsync();
        string Text(ClosedXML.Excel.IXLRow row, string key)
            => cols.TryGetValue(key, out var c) && c > 0 ? row.Cell(c).GetString().Trim() : "";
        decimal Whole(ClosedXML.Excel.IXLRow row, string key)
            => cols.TryGetValue(key, out var c) && c > 0 ? ReadWholePrice(row.Cell(c)) : 0m;
        decimal Number(ClosedXML.Excel.IXLRow row, string key)
            => cols.TryGetValue(key, out var c) && c > 0 ? ReadDecimal(row.Cell(c)) : 0m;
        decimal? Vat(ClosedXML.Excel.IXLRow row)
            => cols.TryGetValue("vat", out var c) && c > 0 ? ReadOptionalVat(row.Cell(c)) : null;
        bool Active(ClosedXML.Excel.IXLRow row)
            => !cols.TryGetValue("status", out var c) || c <= 0 || ReadImportActive(row.Cell(c));

        for (int r = startRow; r <= endRow; r++)
        {
            var row = ws.Row(r);
            if (row.IsEmpty()) continue;

            try
            {
                var code = Text(row, "code");
                var name = Text(row, "name");
                var category = Text(row, "category");
                var unit = Text(row, "unit");
                var purchase = isService ? 0m : Whole(row, "purchase");
                var sale = Whole(row, "sale");
                var reorder = isService ? 0m : Number(row, "reorder");
                var maxStock = isService ? 0m : Number(row, "max");
                var barcode = isService ? "" : Text(row, "barcode");
                var desc = Text(row, "desc");
                var taxCode = Text(row, "taxCode");
                var vat = Vat(row);
                var active = Active(row);
                bool? fraction = isService ? null : Fa.ToEn(Text(row, "fraction")).ToLowerInvariant() switch
                {
                    "" => null,
                    "بله" or "1" or "true" or "yes" => true,
                    "خیر" or "0" or "false" or "no" => false,
                    _ => throw new InvalidOperationException("ستون «اعشار مجاز» باید بله یا خیر باشد.")
                };
                var warehouse = isService ? "" : Text(row, "warehouse");
                var destination = warehouseId;
                if (warehouse.Length > 0)
                {
                    var matches = warehouses.Where(w => w.Name.Trim() == warehouse).ToList();
                    if (matches.Count != 1)
                        throw new InvalidOperationException($"انبار فعال «{warehouse}» یافت نشد یا نام آن تکراری است.");
                    destination = matches[0].Id;
                }
                var image = isService ? "" : Text(row, "image");
                if (image.Length > 0 && !await _db.Products.AnyAsync(p => p.ImageUrl == image))
                    throw new InvalidOperationException("آدرس تصویر باید متعلق به تصویر ثبت‌شده در همین مجموعه باشد.");
                var openingQty = isService ? 0m : Number(row, "initialQty");
                var initialQty = openingQty;

                if (string.IsNullOrWhiteSpace(name))
                    throw new InvalidOperationException(isService ? "نام خدمت خالی است." : "نام کالا خالی است.");
                if (purchase < 0 || sale < 0 || reorder < 0 || maxStock < 0 || initialQty < 0)
                    throw new InvalidOperationException("مقادیر عددی نمیتوانند منفی باشند.");
                // A shared purchase has one warehouse and two decimal places.
                // Use the manual form's atomic Initial document for other rows.
                var manualOpening = openingQty > 0 &&
                    (warehouse.Length > 0 || !ShopQuantityRules.IsWhole(openingQty));

                var savedProduct = await SaveProductAsync(new Product
                {
                    Code = code,
                    Name = name,
                    Category = isService || string.IsNullOrWhiteSpace(category) ? null : category,
                    Unit = isService ? "خدمت" : string.IsNullOrWhiteSpace(unit) ? "عدد" : unit,
                    PurchasePrice = purchase,
                    SalePrice = sale,
                    ReorderPoint = reorder,
                    MaxStock = maxStock,
                    Barcode = string.IsNullOrWhiteSpace(barcode) ? null : barcode,
                    Description = string.IsNullOrWhiteSpace(desc) ? null : desc,
                    TaxCode = string.IsNullOrWhiteSpace(taxCode) ? null : taxCode,
                    InvoiceVatValue = vat,
                    IsActive = active,
                    IsService = isService,
                    WarehouseId = isService ? null : destination,
                    ImageUrl = NullIfEmpty(image),
                    InitialQuantity = manualOpening ? openingQty : null
                }, idOnly: true, importedFraction: fraction);

                if (!manualOpening && openingQty > 0)
                    result.StockLines.Add(new ExcelImportStockLine
                    {
                        Row = r, ProductId = savedProduct.Id, Quantity = openingQty, Price = purchase
                    });

                result.Imported++;
                // Each row and its opening document are committed. Keeping the
                // previous rows tracked makes DetectChanges increasingly expensive.
                _db.ChangeTracker.Clear();
            }
            catch (Exception ex)
            {
                // A failed row may already have attached an Added product/unit; do
                // not let a later successful row accidentally persist it.
                _db.ChangeTracker.Clear();
                result.Failed++;
                result.Errors.Add($"سطر {r}: {ex.Message}");
            }
        }

        // SaveProductAsync creates each missing unit for that product's own company.
        return result;
    }

    /// <summary>ثبت یک سند خریدِ موجودی اولیه برای تمام اقلام مثبت یک فایل اکسل.</summary>
    public async Task<ExcelImportStockResult> CreateOpeningStockImportAsync(ExcelImportStockRequest request)
    {
        if (request.OperationId == Guid.Empty || request.WarehouseId <= 0 ||
            request.Lines is null || request.Lines.Count is < 1 or > 10000 ||
            request.Lines.Any(l => l.ProductId <= 0 || l.Quantity <= 0 ||
                l.Quantity != decimal.Round(l.Quantity, 2) || l.Price < 0) ||
            request.Lines.Select(l => l.ProductId).Distinct().Count() != request.Lines.Count)
            throw new InvalidOperationException("اقلام سند موجودی اولیه معتبر نیستند.");

        // The same operation ID is sent again if the browser lost the response.
        // Keep the check and the insertion in one serializable transaction so a
        // retry cannot create a second purchase document for the same import.
        var description = $"[OPENING:STOCK] موجودی اول دوره — ورود گروهی از اکسل [EXCEL:{request.OperationId:N}]";
        await using var trx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var existing = await _db.Transactions.AsNoTracking()
                .Where(t => t.Type == TransactionType.Purchase && t.Description == description)
                .Select(t => new { t.Id, Count = t.Lines.Count }).FirstOrDefaultAsync();
            if (existing is not null)
            {
                if (existing.Count != request.Lines.Count)
                    throw new InvalidOperationException("شناسهٔ ورود اکسل پیش‌تر برای سند دیگری استفاده شده است.");
                await trx.CommitAsync();
                return new ExcelImportStockResult { OrderId = existing.Id, LineCount = existing.Count };
            }

            var partyId = await ResolveOpeningStockPartyAsync();
            if (partyId == 0)
                throw new InvalidOperationException("طرف حساب سند موجودی اولیه یافت نشد.");
            var order = await CreateOrderAsync(new OrderCommand
            {
                Type = TransactionType.Purchase,
                PartyId = partyId,
                WarehouseId = request.WarehouseId,
                Date = DateTime.Now,
                PaymentMethod = PaymentMethod.Cash,
                Description = description,
                Lines = request.Lines.Select(l => new OrderLineInput
                {
                    ProductId = l.ProductId, Quantity = l.Quantity, Price = l.Price
                }).ToList()
            }, user: "ورود اکسل", trackShopCash: false);
            await trx.CommitAsync();
            return new ExcelImportStockResult { OrderId = order.Id, LineCount = request.Lines.Count };
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await trx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// طرف حساب سند موجودی اول دوره: ترجیح با تأمین‌کننده است؛ اگر تأمین‌کننده‌ای نبود،
    /// اولین طرف حساب موجود. صفر = هیچ طرف حسابی تعریف نشده است.
    /// </summary>
    private async Task<int> ResolveOpeningStockPartyAsync()
    {
        var supplier = await _db.Parties.Where(p => p.Type == PartyType.Supplier)
            .OrderBy(p => p.Id).Select(p => p.Id).FirstOrDefaultAsync();
        if (supplier > 0) return supplier;

        // روی دیتابیس تازه (اولین روز راه‌اندازی) هنوز هیچ طرف حسابی تعریف نشده است؛ ولی سند
        // موجودی اول دوره بدون طرف حساب ثبت نمی‌شود. در این حالت یک تأمین‌کنندهٔ سیستمی ساخته
        // می‌شود تا «افتتاح حساب و مانده اولیه» در همان گام اول قفل نشود؛ نامش گویاست و
        // کاربر می‌تواند بعداً ویرایش/غیرفعالش کند.
        var placeholder = new Db.Party
        {
            Type = PartyType.Supplier,
            Name = "تأمین‌کننده افتتاحیه (سیستمی)",
            Note = "ساختهٔ خودکار برای ثبت موجودی اول دوره از اکسل",
            IsActive = true
        };
        _db.Parties.Add(placeholder);
        await _db.SaveChangesAsync();
        return placeholder.Id;
    }


    /// <summary>ارزش افزوده اختیاری: خالی = پیشفرض، ۰..۱۰۰ = درصد، بالای ۱۰۰ = مبلغ ریالی.</summary>
    private static decimal? ReadOptionalVat(ClosedXML.Excel.IXLCell cell)
    {
        if (cell.IsEmpty()) return null;
        var raw = Fa.ToEn(cell.GetString()).Trim()
            .Replace("%", "").Replace("٪", "").Replace(",", "").Replace("\u066c", "").Trim();
        if (raw.Length == 0) return null;
        if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
            throw new InvalidOperationException($"ارزش افزوده «{cell.GetString()}» عدد معتبری نیست.");
        if (!OrderLineAmounts.IsValidVatValue(value))
            throw new InvalidOperationException("ارزش افزوده باید عددی غیرمنفی با حداکثر دو رقم اعشار باشد.");
        return value;
    }

    /// <summary>ستون «وضعیت کالا/خدمت»: خالی = فعال؛ فعال/غیرفعال (و معادلهایش) پذیرفته میشود.</summary>
    private static bool ReadImportActive(ClosedXML.Excel.IXLCell cell)
    {
        if (cell.IsEmpty()) return true;
        var raw = NormalizeImportHeader(cell.GetString()).Trim();
        if (raw.Length == 0) return true;
        return raw switch
        {
            "فعال" or "active" or "1" or "true" or "بله" or "yes" => true,
            "غیرفعال" or "غیر فعال" or "inactive" or "0" or "false" or "خیر" or "no" => false,
            _ => throw new InvalidOperationException($"وضعیت «{cell.GetString()}» معتبر نیست؛ از «فعال» یا «غیرفعال» استفاده کنید.")
        };
    }

    private static decimal ReadWholePrice(ClosedXML.Excel.IXLCell cell)
    {
        if (cell.IsEmpty()) return 0m;
        decimal value;
        if (cell.DataType == ClosedXML.Excel.XLDataType.Number)
        {
            if (!cell.TryGetValue<decimal>(out value))
                throw new InvalidOperationException("قیمت عدد معتبری نیست.");
        }
        else
        {
            var raw = Fa.ToEn(cell.GetString()).Trim().Replace('\u066C', ',');
            // Text cells must be digits or properly grouped thousands. A comma
            // used as a decimal separator must never turn 100,50 into 10050.
            if (!System.Text.RegularExpressions.Regex.IsMatch(raw, @"^(?:[0-9]+|[0-9]{1,3}(?:,[0-9]{3})+)$") ||
                !decimal.TryParse(raw.Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture, out value))
                throw new InvalidOperationException($"قیمت «{cell.GetString()}» باید به ریال صحیح و بدون اعشار باشد.");
        }
        ShopPricingService.ValidatePrice(value);
        return value;
    }

    private static decimal ReadDecimal(ClosedXML.Excel.IXLCell cell)
    {
        if (cell.IsEmpty()) return 0;
        if (cell.DataType == ClosedXML.Excel.XLDataType.Number && cell.TryGetValue<decimal>(out var v)) return v;
        var s = Fa.ToEn(cell.GetString()).Trim().Replace('٫', '.').Replace('٬', ',');
        if (!System.Text.RegularExpressions.Regex.IsMatch(s, @"^-?(?:[0-9]+|[0-9]{1,3}(?:,[0-9]{3})+)(?:\.[0-9]+)?$"))
            throw new InvalidOperationException($"مقدار «{cell.GetString()}» عدد معتبری نیست.");
        return decimal.TryParse(s, NumberStyles.Number,
            CultureInfo.InvariantCulture, out var d)
            ? d
            : throw new InvalidOperationException($"مقدار «{cell.GetString()}» عدد معتبری نیست.");
    }

    public async Task<Dictionary<int, Product>> GetExcelProductDetailsAsync(int[] ids, int? warehouseId)
    {
        var names = await _db.Warehouses.ToDictionaryAsync(w => w.Id, w => w.Name);
        var rows = await _db.Products.AsNoTracking().Where(p => ids.Contains(p.Id))
            .Select(p => new Db.Product { Id = p.Id, Category = p.Category, WarehouseId = p.WarehouseId,
                ImageUrl = p.ImageUrl, CompanyId = p.CompanyId, Unit = p.Unit, IsService = p.IsService }).ToListAsync();
        var rules = await ResolveUnitRulesAsync(rows);
        var products = rows.ToDictionary(p => p.Id, p => new Product
        {
            Id = p.Id, Category = p.Category, WarehouseId = p.WarehouseId, ImageUrl = p.ImageUrl,
            WarehouseName = names.GetValueOrDefault(p.WarehouseId ?? 0), InitialQuantity = 0m,
            AllowsFractionalQuantity = UnitRule(p, rules) == true
        });

        var lines = await _db.Transactions.AsNoTracking()
            .Where(t => (!warehouseId.HasValue || t.WarehouseId == warehouseId) &&
                (t.Type == TransactionType.Initial || (t.Type == TransactionType.Purchase &&
                    t.Description != null && t.Description.StartsWith("[OPENING:STOCK]"))))
            .SelectMany(t => t.Lines).Where(l => ids.Contains(l.ProductId))
            .Select(l => new { l.ProductId, l.Quantity }).ToListAsync();
        foreach (var line in lines)
            if (products.TryGetValue(line.ProductId, out var product))
                product.InitialQuantity += line.Quantity;
        return products;
    }

    internal static string[] ProductTemplateHeaders(ProductImportKind kind)
    {
        var isService = kind == ProductImportKind.Services;
        // ترتیب ۱۰ ستون اول با فایلهای قدیمی یکسان است؛ ستونهای تازه به انتها اضافه شدهاند.
        var headers = new[]
        {
            isService ? "کد خدمت" : "کد کالا",
            isService ? "نام خدمت" : "نام کالا",
            "گروه", "واحد", "قیمت خرید", "قیمت فروش", "نقطه سفارش",
            "حداکثر موجودی", "بارکد", "توضیحات", "ارزش افزوده",
            isService ? "وضعیت خدمت" : "وضعیت کالا", "شناسه مالیاتی",
            isService ? "تعداد اولیه" : "موجودی اول دوره"
        };
        return isService ? headers : headers.Concat(new[] { "انبار کالا", "آدرس تصویر", "اعشار مجاز" }).ToArray();
    }

    /// <summary>ساخت فایل اکسل نمونه برای ورود گروهی کالا «یا» خدمات (با دو سطر مثال).</summary>
    public byte[] BuildProductTemplate(ProductImportKind kind = ProductImportKind.Goods)
    {
        var isService = kind == ProductImportKind.Services;
        using var wb = new ClosedXML.Excel.XLWorkbook();
        var ws = wb.Worksheets.Add(isService ? "خدمات" : "کالاها");
        ws.RightToLeft = true;

        var headers = ProductTemplateHeaders(kind);
        for (int i = 0; i < headers.Length; i++)
        {
            var c = ws.Cell(1, i + 1);
            c.Value = headers[i];
            c.Style.Font.Bold = true;
            c.Style.Fill.BackgroundColor = ClosedXML.Excel.XLColor.FromHtml("#DDEBF7");
            c.Style.Border.OutsideBorder = ClosedXML.Excel.XLBorderStyleValues.Thin;
        }

        // دو سطر نمونه (شامل ارزش افزوده و وضعیت)
        if (isService)
        {
            ws.Cell(2, 1).Value = "";                 ws.Cell(3, 1).Value = "S-9001";
            ws.Cell(2, 2).Value = "نصب و راهاندازی";   ws.Cell(3, 2).Value = "سرویس دورهای";
            ws.Cell(2, 3).Value = "";                 ws.Cell(3, 3).Value = "";
            ws.Cell(2, 4).Value = "خدمت";             ws.Cell(3, 4).Value = "خدمت";
            ws.Cell(2, 5).Value = 0;                  ws.Cell(3, 5).Value = 0;
            ws.Cell(2, 6).Value = 850000;             ws.Cell(3, 6).Value = 1200000;
            ws.Cell(2, 10).Value = "سطر نمونه — قابل حذف"; ws.Cell(3, 10).Value = "سطر نمونه — قابل حذف";
            ws.Cell(2, 11).Value = 10;                ws.Cell(3, 11).Value = 0;
            ws.Cell(2, 12).Value = "فعال";            ws.Cell(3, 12).Value = "غیرفعال";
            ws.Cell(2, 13).Value = "";                ws.Cell(3, 13).Value = "";
            ws.Cell(2, 14).Value = "";                ws.Cell(3, 14).Value = "";
        }
        else
        {
            ws.Cell(2, 1).Value = "";              ws.Cell(3, 1).Value = "P-9001";
            ws.Cell(2, 2).Value = "روغن ترمز DOT4"; ws.Cell(3, 2).Value = "کمک فنر جلو";
            ws.Cell(2, 3).Value = "روغن";           ws.Cell(3, 3).Value = "جلوبندی";
            ws.Cell(2, 4).Value = "لیتر";           ws.Cell(3, 4).Value = "عدد";
            ws.Cell(2, 5).Value = 450000;           ws.Cell(3, 5).Value = 3200000;
            ws.Cell(2, 6).Value = 590000;           ws.Cell(3, 6).Value = 4100000;
            ws.Cell(2, 7).Value = 10;               ws.Cell(3, 7).Value = 4;
            ws.Cell(2, 8).Value = 60;               ws.Cell(3, 8).Value = 20;
            ws.Cell(2, 9).Value = "6260001112223";  ws.Cell(3, 9).Value = "";
            ws.Cell(2, 10).Value = "سطر نمونه — قابل حذف"; ws.Cell(3, 10).Value = "سطر نمونه — قابل حذف";
            ws.Cell(2, 11).Value = 10;              ws.Cell(3, 11).Value = 0;
            ws.Cell(2, 12).Value = "فعال";          ws.Cell(3, 12).Value = "غیرفعال";
            ws.Cell(2, 13).Value = "";              ws.Cell(3, 13).Value = "";
            ws.Cell(2, 17).Value = "";             ws.Cell(3, 17).Value = "خیر";
            ws.Cell(2, 14).Value = 24;              ws.Cell(3, 14).Value = 6;
        }

        // Preserve leading zeros and long identifiers when users paste new rows.
        foreach (var column in new[] { 1, 9, 13 })
            ws.Column(column).Style.NumberFormat.Format = "@";
        foreach (var column in new[] { 5, 6 })
            ws.Column(column).Style.NumberFormat.Format = "0";
        ws.Columns(1, headers.Length).AdjustToContents();

        // راهنما در کاربرگ دوم
        var help = wb.Worksheets.Add("راهنما");
        help.RightToLeft = true;
        help.Cell(1, 1).Value = isService ? "راهنمای ورود خدمات از اکسل" : "راهنمای ورود کالا از اکسل";
        help.Cell(1, 1).Style.Font.Bold = true;
        help.Cell(3, 1).Value = $"• دادهها را از سطر ۲ کاربرگ «{(isService ? "خدمات" : "کالاها")}» وارد کنید (سطر ۱ عنوان است).";
        help.Cell(4, 1).Value = $"• «{(isService ? "نام خدمت" : "نام کالا")}» اجباری است؛ بقیه ستونها اختیاریاند.";
        help.Cell(5, 1).Value = "• «ارزش افزوده»: ۰ تا ۱۰۰ درصد، بالای ۱۰۰ مبلغ ثابت ریالی؛ خالی = بدون ارزش افزوده.";
        help.Cell(6, 1).Value = "• «وضعیت کالا/خدمت»: فعال یا غیرفعال؛ خالی = فعال.";
        help.Cell(7, 1).Value = isService
            ? "• خدمات موجودی انبار، بارکد، گروه و واحد ندارند؛ فقط نام، قیمت فروش، ارزش افزوده و وضعیت خوانده میشود."
            : "• گروه یا واحد جدید باشد، خودکار در اطلاعات پایه ساخته میشود؛ گروه دارای زیرگروه قابل انتخاب نیست.";
        help.Cell(8, 1).Value = "• «شناسه مالیاتی» اختیاری است و در صورت ورود باید ۵ تا ۲۰ نویسه و یکتا باشد.";
        help.Cell(9, 1).Value = isService
            ? "• ستون موجودی برای خدمات کاربردی ندارد و نادیده گرفته می‌شود."
            : "• «موجودی اول دوره» ماندهٔ ابتدای دورهٔ هر کالا در انبار انتخابی است؛ سطرهای دارای نام انبار یا مقدار اعشاری مانند فرم دستی ثبت می‌شوند؛ خالی یا صفر = بدون موجودی اولیه.";
        help.Cell(10, 1).Value = "• ستونها بر اساس عنوان شناسایی میشوند؛ فایلهای ۱۰ستونه قدیمی هم پذیرفته میشوند.";
        help.Cell(11, 1).Value = "• دو سطر نمونه را قبل از ورود نهایی حذف کنید.";
        help.Cell(12, 1).Value = "• قیمت‌ها را به ریال صحیح و بدون ممیز وارد کنید. برای مقادیر صحیح ممیز نگذارید؛ نمونهٔ مقدار اعشاری مجاز: ۲٫۵";
        if (!isService)
            help.Cell(13, 1).Value = "• اعشار مجاز: بله یا خیر. خالی برای واحد جدید یعنی فقط صحیح؛ برای واحد موجود تنظیم قبلی حفظ می‌شود.";
        help.Columns(1, 1).AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // =============================== کالا ===============================

    private Task<Dictionary<(int? CompanyId, string Name), bool?>> ResolveUnitRulesAsync(IEnumerable<Db.Product> source)
        => ResolveUnitRulesAsync(_db, source);

    internal static async Task<Dictionary<(int? CompanyId, string Name), bool?>> ResolveUnitRulesAsync(Db.AppDbContext db, IEnumerable<Db.Product> source)
    {
        var products = source.Where(p => !p.IsService).ToList();
        var names = products.Select(p => (p.Unit ?? "").Trim()).Where(n => n.Length > 0).Distinct().ToList();
        if (names.Count == 0) return new();
        var rows = await db.MeasureUnits.AsNoTracking().Where(u => names.Contains(u.Name))
            .Select(u => new { u.CompanyId, u.Name, u.AllowsFractionalQuantity }).ToListAsync();
        var result = rows.GroupBy(u => (u.CompanyId, u.Name))
            .ToDictionary(g => g.Key, g => g.Count() == 1 ? g.First().AllowsFractionalQuantity : null);
        foreach (var product in products)
        {
            var key = (product.CompanyId, (product.Unit ?? "").Trim());
            // Never use another company's unit rule.
            if (!result.ContainsKey(key)) result[key] = ShopQuantityRules.DefaultAllowsFraction(key.Item2);
        }
        return result;
    }

    internal static bool? UnitRule(Db.Product product, Dictionary<(int? CompanyId, string Name), bool?> rules)
        => product.IsService ? true : rules.GetValueOrDefault((product.CompanyId, (product.Unit ?? "").Trim()));

    public async Task<PagedResult<Product>> GetProductsAsync(string? search, bool belowReorderOnly, int page, int pageSize, int? warehouseId = null, int? categoryId = null)
    {
        var q = _db.Products.AsNoTracking().AsQueryable();

        // هر کالای فیزیکی فقط زیر انبار تخصیص‌یافته نمایش داده می‌شود؛ خدمات موجودی انبار ندارند.
        if (warehouseId is > 0)
            q = q.Where(p => p.IsService || p.WarehouseId == warehouseId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(p => p.Name.Contains(s) || p.Code.Contains(s) || (p.Category != null && p.Category.Contains(s)) || (p.Barcode != null && p.Barcode.Contains(s)) || (p.TaxCode != null && p.TaxCode.Contains(s)));
        }

        // گروه انتخابی شامل همهٔ زیرگروه‌هاست، همانند فیلترهای موجودی انبار.
        // نام گروه هم بررسی می‌شود تا کالاهای قدیمیِ بدون CategoryId از فیلتر جا نمانند.
        if (categoryId is > 0)
        {
            var categoryTree = await _db.ProductCategories.AsNoTracking()
                .Select(c => new { c.Id, c.ParentId, c.Name })
                .ToListAsync();
            var categoryIds = new List<int> { categoryId.Value };
            var added = true;
            var guard = 0;
            while (added && guard++ < 50)
            {
                added = false;
                foreach (var category in categoryTree)
                {
                    if (category.ParentId is > 0 && categoryIds.Contains(category.ParentId.Value)
                        && !categoryIds.Contains(category.Id))
                    {
                        categoryIds.Add(category.Id);
                        added = true;
                    }
                }
            }
            var categoryNames = categoryTree.Where(c => categoryIds.Contains(c.Id))
                .Select(c => c.Name).Distinct().ToList();
            q = q.Where(p =>
                (p.CategoryId.HasValue && categoryIds.Contains(p.CategoryId.Value))
                || (p.Category != null && categoryNames.Contains(p.Category)));
        }

        // Filtering belongs to the same SQL query as COUNT and OFFSET/LIMIT.
        if (belowReorderOnly)
        {
            if (_db.Database.IsSqlite())
                q = q.Where(p => p.ReorderPoint > 0 &&
                    Math.Round(_db.Stocks.Where(s => s.ProductId == p.Id)
                        .Sum(s => (double?)s.Quantity) ?? 0, 3) <= (double)p.ReorderPoint);
            else
                q = q.Where(p => p.ReorderPoint > 0 &&
                    (_db.Stocks.Where(s => s.ProductId == p.Id).Sum(s => (decimal?)s.Quantity) ?? 0) <= p.ReorderPoint);
        }

        page = Math.Max(1, page);
        pageSize = pageSize <= 0 ? 15 : pageSize;
        var total = await q.CountAsync();
        var products = await q.OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Skip(Paging.Offset(page, pageSize)).Take(pageSize).ToListAsync();
        var ids = products.Select(p => p.Id).ToList();
        var stocks = await _db.Stocks.AsNoTracking().Where(s => ids.Contains(s.ProductId)).ToListAsync();
        var stocksByProduct = stocks.ToLookup(s => s.ProductId);
        var warehouseIds = products.Where(p => p.WarehouseId != null).Select(p => p.WarehouseId!.Value).ToList();
        var whNames = await _db.Warehouses.Where(w => warehouseIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Name);
        var effectivePrices = await ShopPricingService.ResolveAsync(_db, ids, DateTime.Today);
        var unitRules = await ResolveUnitRulesAsync(products);
        var mapped = products.Select(p =>
        {
            var dto = ToProductDto(p, stocksByProduct[p.Id], whNames);
            dto.AllowsFractionalQuantity = UnitRule(p, unitRules);
            if (effectivePrices.TryGetValue(p.Id, out var price)) dto.SalePrice = price.Price;
            return dto;
        }).ToList();
        return new PagedResult<Product>
        {
            Items = mapped,
            TotalCount = total, Page = page, PageSize = pageSize
        };
    }

    public Task<List<LookupItem>> GetProductLookupsAsync(Paging.Request? pagination = null)
        => _db.Products.AsNoTracking().OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Select(p => new LookupItem { Id = p.Id, Name = p.Code + " — " + p.Name })
            .ToPageListAsync(pagination, defaultCap: 100000);

    private static Product ToProductDto(Db.Product p, IEnumerable<Db.Stock> stocks, Dictionary<int, string>? whNames = null)
    {
        var ps = stocks.ToList();
        var qty = ps.Sum(s => s.Quantity);
        var totalCost = ps.Sum(s => s.Quantity * s.AvgCost);
        var avg = qty > 0 ? totalCost / qty : p.PurchasePrice;
        return new Product
        {
            Id = p.Id,
            Code = p.Code,
            Name = p.Name,
            Unit = p.Unit,
            Category = p.Category,
            Barcode = p.Barcode,
            TaxCode = p.TaxCode,
            SalePrice = p.SalePrice,
            PurchasePrice = p.PurchasePrice,
            PriceUsd = p.PriceUsd,
            InvoiceVatValue = p.InvoiceVatValue ?? (p.IsVatIncluded && p.VatRate >= 0 && p.VatRate <= 100 ? p.VatRate : 0),
            ReorderPoint = p.ReorderPoint,
            MaxStock = p.MaxStock,
            Description = p.Description,
            ImageUrl = p.ImageUrl,
            IsActive = p.IsActive,
            IsService = p.IsService,
            WarehouseId = p.WarehouseId,
            WarehouseName = p.WarehouseId.HasValue && whNames != null && whNames.TryGetValue(p.WarehouseId.Value, out var wn) ? wn : null,
            CreatedAt = p.CreatedAt,
            TotalStock = qty,
            AvgCost = avg
        };
    }

    public async Task<Product?> GetProductAsync(int id)
    {
        var p = await _db.Products.FindAsync(id);
        if (p is null) return null;
        var stocks = await _db.Stocks.Where(s => s.ProductId == id).ToListAsync();
        var whNames = await _db.Warehouses.ToDictionaryAsync(w => w.Id, w => w.Name);
        var dto = ToProductDto(p, stocks, whNames);
        dto.AllowsFractionalQuantity = UnitRule(p, await ResolveUnitRulesAsync(new[] { p }));
        if (!p.IsService)
        {
            var initialTransactions = await _db.Transactions.AsNoTracking()
                .Include(t => t.Lines)
                .Where(t => t.Type == TransactionType.Initial && t.Lines.Any(l => l.ProductId == id))
                .OrderBy(t => t.Date).ThenBy(t => t.Id)
                .Take(2).ToListAsync();
            var initialLines = initialTransactions
                .SelectMany(t => t.Lines.Where(l => l.ProductId == id).Select(l => (Transaction: t, Line: l)))
                .ToList();
            if (initialLines.Count == 1 && initialTransactions.Count == 1)
            {
                // Return the real opening quantity so the basic-info form can display and edit it.
                // Stock-safety (e.g. negative stock after invoices) is enforced when saving.
                dto.InitialQuantity = initialLines[0].Line.Quantity;
            }
            else if (initialLines.Count > 0)
                dto.InitialQuantity = null; // multiple opening docs for this product — ambiguous
            else
            {
                // Opening-balance wizard stores stock as a marked Purchase document,
                // not TransactionType.Initial. Show its opening quantity in the catalog
                // editor, but keep it read-only there to avoid editing the wrong source.
                var openingPurchaseQuantities = await _db.Transactions.AsNoTracking()
                    .Where(t => t.Type == TransactionType.Purchase && t.Description != null &&
                        t.Description.StartsWith("[OPENING:STOCK]") && t.Lines.Any(l => l.ProductId == id))
                    .SelectMany(t => t.Lines.Where(l => l.ProductId == id).Select(l => l.Quantity))
                    .ToListAsync();
                if (openingPurchaseQuantities.Count > 0)
                {
                    dto.InitialQuantity = openingPurchaseQuantities.Sum();
                    dto.InitialQuantityManagedByOpeningBalance = true;
                }
                else
                {
                    var hasStockHistory = await _db.TransactionLines.AsNoTracking().AnyAsync(l => l.ProductId == id)
                        || await _db.InvLedger.AsNoTracking().AnyAsync(l => l.ProductId == id)
                        || await _db.InvStocks.AsNoTracking().AnyAsync(s => s.ProductId == id)
                        || await _db.InvDocLines.AsNoTracking().AnyAsync(l => l.ProductId == id)
                        || await _db.Stocks.AsNoTracking().AnyAsync(s => s.ProductId == id);
                    dto.InitialQuantity = hasStockHistory ? null : 0m;
                }
            }
        }
        var prices = await ShopPricingService.ResolveAsync(_db, new[] { id }, DateTime.Today);
        if (prices.TryGetValue(id, out var price)) dto.SalePrice = price.Price;
        return dto;
    }

    public Task<Product> SaveProductAsync(Product dto) => SaveProductAsync(dto, idOnly: false);

    // Imports need only the new ID for the opening-stock document. Rehydrating
    // the full product (stock, warehouses, unit rules and dated price) for every
    // one of thousands of rows adds several unnecessary database round-trips.
    private async Task<Product> SaveProductAsync(Product dto, bool idOnly, bool? importedFraction = null)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            if (!dto.IsService)
            {
                if (dto.WarehouseId is not > 0)
                    throw new InvalidOperationException("برای هر کالا باید یک انبار مشخص انتخاب شود.");
                if (!await _db.Warehouses.AnyAsync(w => w.Id == dto.WarehouseId.Value))
                    throw new InvalidOperationException("انبار انتخاب‌شده برای کالا یافت نشد.");
            }

            Db.ProductCategory? newCategory = null;
            Db.Product entity;
            if (dto.Id == 0)
            {
                entity = new Db.Product { CreatedAt = DateTime.Now };
                _db.Products.Add(entity);
            }
            else
            {
                entity = await _db.Products.FirstOrDefaultAsync(p => p.Id == dto.Id) ?? throw new InvalidOperationException("کالا یافت نشد.");
            }

            var currentPrices = entity.Id == 0 ? new Dictionary<int, Db.ShopSalePrice>()
                : await ShopPricingService.ResolveAsync(_db, new[] { entity.Id }, DateTime.Today);
            decimal? previousSalePrice = entity.Id == 0 ? null : currentPrices.TryGetValue(entity.Id, out var currentPrice)
                ? currentPrice.Price : entity.SalePrice;
            // Preserve unchanged legacy fractional catalog prices; new/changed prices must be whole rials.
            if (entity.Id == 0 || previousSalePrice != dto.SalePrice) ShopPricingService.ValidatePrice(dto.SalePrice);
            if (!dto.IsService && (entity.Id == 0 || entity.PurchasePrice != dto.PurchasePrice))
                ShopPricingService.ValidatePrice(dto.PurchasePrice);

            if (dto.InvoiceVatValue.HasValue && !OrderLineAmounts.IsValidVatValue(dto.InvoiceVatValue.Value))
                throw new InvalidOperationException("ارزش افزوده باید عددی غیرمنفی با حداکثر دو رقم اعشار باشد.");
            await ShopCommissionProductKindGuard.EnsureChangeAllowedAsync(_db, entity, dto.IsService);
            if (dto.InvoiceVatValue.HasValue) entity.InvoiceVatValue = dto.InvoiceVatValue.Value;

            entity.Name = dto.Name.Trim();
            entity.IsService = dto.IsService;

            if (dto.IsService)
            {
                // خدمات: بدون گروه، بارکد، واحد، قیمت خرید، نقطه سفارش، حداکثر موجودی و انبار
                entity.Unit = "خدمت";
                entity.Category = null;
                entity.CategoryId = null;
                entity.Barcode = null;
                entity.SalePrice = dto.SalePrice;
                entity.PurchasePrice = 0;
                // خدمات هم می‌توانند قیمت دلاری داشته باشند (مثلاً خدمت ارزی)
                // قیمت دلاری از فاکتور خرید می‌آید، نه از فرم اطلاعات پایه؛ null = «دست نزن».
                if (dto.PriceUsd.HasValue)
                    entity.PriceUsd = dto.PriceUsd.Value > 0 ? decimal.Round(dto.PriceUsd.Value, 4) : null;
                entity.ReorderPoint = 0;
                entity.MaxStock = 0;
                entity.WarehouseId = null;
            }
            else
            {
                entity.Unit = string.IsNullOrWhiteSpace(dto.Unit) ? "عدد" : dto.Unit.Trim();
                var unitOwner = entity.Id == 0
                    ? (_db.ActiveCompanyId is > 0 ? _db.ActiveCompanyId : _db.ResolveDefaultCompanyId())
                    : entity.CompanyId;
                // Do not borrow a same-named unit from another company, even when
                // this service is invoked without an HTTP company filter.
                var unitRuleRows = await _db.MeasureUnits.AsNoTracking()
                    .Where(u => u.CompanyId == unitOwner && u.Name == entity.Unit)
                    .Select(u => (bool?)u.AllowsFractionalQuantity).ToListAsync();
                var allowsFraction = unitRuleRows.Count == 1 && unitRuleRows[0] == true;
                if (unitRuleRows.Count == 0 && (unitOwner.HasValue || !_db.ResolveDefaultCompanyId().HasValue))
                {
                    allowsFraction = importedFraction ?? false;
                    _db.MeasureUnits.Add(new Db.MeasureUnit { CompanyId = unitOwner, Name = entity.Unit,
                        AllowsFractionalQuantity = allowsFraction, CreatedAt = DateTime.Now });
                }
                else if (importedFraction.HasValue && importedFraction.Value != allowsFraction)
                    throw new InvalidOperationException($"ستون «اعشار مجاز» با تنظیمات واحد «{entity.Unit}» مغایرت دارد.");
                entity.Category = NullIfEmpty(dto.Category);

                // گروه والد (دارای زیرگروه) نباید مستقیماً کالا بگیرد؛ کالا فقط روی
                // برگ درخت گروهها ثبت میشود. قانون روی سرور هم اعمال میشود تا ورود
                // اکسل یا کلاینتهای قدیمی نتوانند آن را دور بزنند.
                if (entity.Category is not null)
                {
                    var leafIds = await _db.ProductCategories.AsNoTracking()
                        .Where(c => c.Name == entity.Category).Select(c => c.Id).ToListAsync();
                    if (leafIds.Count > 0 && await _db.ProductCategories.AsNoTracking()
                        .AnyAsync(c => c.ParentId.HasValue && leafIds.Contains(c.ParentId.Value)))
                        throw new InvalidOperationException(
                            $"گروه «{entity.Category}» دارای زیرگروه است؛ یکی از زیرگروهها را انتخاب کنید. ثبت کالا روی گروه والد مجاز نیست.");
                }

                // Keep the keyed and legacy text representation consistent when the shop form changes group.
                if (entity.Category == null) entity.CategoryId = null;
                else
                {
                    var matching = await _db.ProductCategories.Where(c => c.Name == entity.Category).Select(c => c.Id).ToListAsync();
                    if (matching.Count == 0)
                    {
                        newCategory = new Db.ProductCategory { Name = entity.Category, CreatedAt = DateTime.Now };
                        _db.ProductCategories.Add(newCategory);
                        entity.CategoryId = null;
                    }
                    else if (entity.CategoryId is not > 0 || !matching.Contains(entity.CategoryId.Value))
                        entity.CategoryId = matching.Count == 1 ? matching[0] : null;
                }
                // واحد «فقط صحیح» (مثلاً عدد) نباید آستانههای اعشاری داشته باشد؛
                // همان قانون هم در فرم کالای جدید و هم در ورود اکسل اعمال میشود.
                if (dto.ReorderPoint < 0 || dto.MaxStock < 0)
                    throw new InvalidOperationException("نقطهٔ سفارش و حداکثر موجودی نمیتوانند منفی باشند.");
                if (allowsFraction == false &&
                    (!ShopQuantityRules.IsWhole(dto.ReorderPoint) || !ShopQuantityRules.IsWhole(dto.MaxStock)))
                    throw new InvalidOperationException(
                        $"واحد «{entity.Unit}» فقط مقدار صحیح میپذیرد؛ نقطهٔ سفارش و حداکثر موجودی نمیتوانند اعشاری باشند.");

                entity.Barcode = NullIfEmpty(dto.Barcode);
                entity.SalePrice = dto.SalePrice;
                entity.PurchasePrice = dto.PurchasePrice;
                // قیمت دلاری از فاکتور خرید می‌آید، نه از فرم اطلاعات پایه؛ null = «دست نزن».
                if (dto.PriceUsd.HasValue)
                    entity.PriceUsd = dto.PriceUsd.Value > 0 ? decimal.Round(dto.PriceUsd.Value, 4) : null;
                entity.ReorderPoint = dto.ReorderPoint;
                entity.MaxStock = dto.MaxStock;
                entity.WarehouseId = dto.WarehouseId;
            }

            entity.Description = NullIfEmpty(dto.Description);
            // خالی بودن آدرس در ورود اکسل و کلاینت‌های قدیمی به معنی حذف عکس نیست.
            if (dto.ClearImage)
                entity.ImageUrl = null;
            else if (!string.IsNullOrWhiteSpace(dto.ImageUrl))
                entity.ImageUrl = dto.ImageUrl.Trim();
            var taxCode = NullIfEmpty(dto.TaxCode)?.Trim();
            if (taxCode is { Length: < 5 or > 20 })
                throw new InvalidOperationException("شناسه مالیاتی کالا باید بین ۵ تا ۲۰ نویسه باشد.");
            if (taxCode is not null && await _db.Products.AnyAsync(p => p.TaxCode == taxCode && p.Id != entity.Id))
                throw new InvalidOperationException($"شناسه مالیاتی «{taxCode}» برای کالای دیگری ثبت شده است.");
            entity.TaxCode = taxCode;
            // کد واحد سنجش مؤدیان: کوتاه، اختیاری و مستقل از واحد فروشگاهی.
            entity.TaxUnitCode = NullIfEmpty(dto.TaxUnitCode)?.Trim();
            entity.IsActive = dto.IsActive;

            if (string.IsNullOrWhiteSpace(dto.Code))
            {
                entity.Code = await GenerateProductCodeAsync(entity.Id, dto.IsService);
            }
            else
            {
                var code = dto.Code.Trim();
                var dup = await _db.Products.AnyAsync(p => p.Code == code && p.Id != entity.Id);
                if (dup) throw new InvalidOperationException(dto.IsService ? "کد خدمت تکراری است." : "کد کالا تکراری است.");
                entity.Code = code;
            }

            if (entity.Id == 0 || previousSalePrice != dto.SalePrice ||
                (!currentPrices.ContainsKey(entity.Id) && ShopInvoiceAmounts.IsWholePrice(dto.SalePrice)))
                ShopPricingService.RecordCatalogPrice(_db, entity, previousSalePrice, _db.CurrentUserName);
            await _db.SaveChangesAsync();
            // The generated category key is available only after the first save.
            // Link the first product before posting stock or committing this transaction.
            if (newCategory is not null)
            {
                entity.CategoryId = newCategory.Id;
                await _db.SaveChangesAsync();
            }
            if (dto.Id == 0)
                await ApplyInitialQuantityAsync(entity, dto);
            else if (dto.InitialQuantity.HasValue)
                await ApplyEditedInitialQuantityAsync(entity, dto);
            var result = idOnly ? new Product { Id = entity.Id }
                : await GetProductAsync(entity.Id) ?? throw new InvalidOperationException();
            await transaction.CommitAsync();
            return result;
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await transaction.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<string> GenerateProductCodeAsync(int id, bool isService = false)
    {
        var prefix = isService ? "S" : "P";
        string code;
        int n = id == 0 ? await _db.Products.CountAsync() + 1 : id;
        do
        {
            code = $"{prefix}-{n:0000}";
            n++;
        } while (await _db.Products.AnyAsync(p => p.Code == code));
        return code;
    }


    /// <summary>ویرایش موجودی اول دوره از فرم اطلاعات پایه: مقدار سند اولیهٔ کالا را اصلاح و موجودی را بازمحاسبه می‌کند.</summary>
    private async Task ApplyEditedInitialQuantityAsync(Db.Product entity, Product dto)
    {
        if (!dto.InitialQuantity.HasValue) return;
        var quantity = dto.InitialQuantity.Value;
        if (quantity < 0)
            throw new InvalidOperationException("موجودی اول دوره نمی‌تواند منفی باشد.");
        if (entity.IsService)
        {
            if (quantity > 0)
                throw new InvalidOperationException("خدمات موجودی انبار ندارد؛ «موجودی اول دوره» فقط برای کالا معنا دارد.");
            return;
        }
        await ValidateInitialQuantityAsync(entity, quantity);

        var initialTransactions = await _db.Transactions.Include(t => t.Lines)
            .Where(t => t.Type == TransactionType.Initial && t.Lines.Any(l => l.ProductId == entity.Id))
            .OrderBy(t => t.Date).ThenBy(t => t.Id)
            .Take(2).ToListAsync();
        var initialLines = initialTransactions
            .SelectMany(t => t.Lines.Where(l => l.ProductId == entity.Id).Select(l => (Transaction: t, Line: l)))
            .ToList();
        if (initialLines.Count > 1)
            throw new InvalidOperationException(
                "برای این کالا بیش از یک سند موجودی اول دوره ثبت شده است. ابتدا سندهای موجودی اول دوره این کالا را بررسی کنید.");

        if (initialLines.Count == 0)
        {
            if (quantity == 0) return;
            var hasStockHistory = await _db.TransactionLines.AsNoTracking().AnyAsync(l => l.ProductId == entity.Id)
                || await _db.InvLedger.AsNoTracking().AnyAsync(l => l.ProductId == entity.Id)
                || await _db.InvStocks.AsNoTracking().AnyAsync(s => s.ProductId == entity.Id)
                || await _db.InvDocLines.AsNoTracking().AnyAsync(l => l.ProductId == entity.Id)
                || await _db.Stocks.AsNoTracking().AnyAsync(s => s.ProductId == entity.Id);
            if (hasStockHistory)
            {
                // A wizard/Excel opening-stock Purchase exists (or other movements without an Initial tx).
                // Creating a second opening record would double-count stock.
                var hasOpeningPurchase = await _db.Transactions.AsNoTracking()
                    .AnyAsync(t => t.Type == TransactionType.Purchase
                        && t.Description != null && t.Description.StartsWith("[OPENING:STOCK]")
                        && t.Lines.Any(l => l.ProductId == entity.Id));
                if (hasOpeningPurchase)
                    throw new InvalidOperationException(
                        "موجودی اول دوره این کالا از بخش «افتتاح حساب و مانده‌های اولیه» ثبت شده است. برای اصلاح، از همان بخش استفاده کنید.");
                throw new InvalidOperationException(
                    "برای این کالا قبلاً گردش موجودی ثبت شده و سند موجودی اول دوره قابل شناسایی نیست. ابتدا گردش‌ها را بررسی کنید.");
            }

            // اجازه می‌دهد برای کالای تازه‌ای که هنوز هیچ گردش موجودی ندارد، سند اولیه ثبت شود.
            await ApplyInitialQuantityAsync(entity, dto);
            return;
        }

        var (transaction, line) = initialLines[0];
        if (line.Quantity == quantity) return;

        // Returns/scrap keep frozen cost snapshots; changing the opening layer would invalidate them.
        if (await _db.Transactions.AnyAsync(t => t.WarehouseId == transaction.WarehouseId &&
            (t.Type == TransactionType.Scrap || t.Type == TransactionType.SaleReturn || t.Type == TransactionType.PurchaseReturn) &&
            t.Lines.Any(l => l.ProductId == entity.Id)))
            throw new InvalidOperationException("برای این کالا برگشت یا ضایعات ثبت شده است و ویرایش موجودی اول دوره ممکن نیست؛ چون بر بهای اسناد بعدی اثر می‌گذارد.");

        // Update the opening line, then recalculate stock and block negative stock.
        // This keeps kardex/reports consistent while preventing negative inventory when invoices exist.
        line.Quantity = quantity;
        await _db.SaveChangesAsync();
        await RecalcStockAsync(transaction.WarehouseId, entity.Id);
        await _db.SaveChangesAsync();
        var st = await _db.Stocks.FirstOrDefaultAsync(s => s.WarehouseId == transaction.WarehouseId && s.ProductId == entity.Id);
        if (st is not null && st.Quantity < 0)
            throw new InvalidOperationException(
                $"با این تغییر، موجودی «{entity.Name}» در انبار منفی می‌شود ({st.Quantity:0.##}). ابتدا گردش‌ها یا فاکتورهای ثبت‌شده برای این کالا را بررسی کنید.");
    }

    private async Task ValidateInitialQuantityAsync(Db.Product entity, decimal quantity)
    {
        if (entity.IsService)
            throw new InvalidOperationException("خدمات موجودی انبار ندارد؛ «موجودی اول دوره» فقط برای کالا معنا دارد.");
        if (quantity < 0)
            throw new InvalidOperationException("موجودی اول دوره نمی‌تواند منفی باشد.");
        if (quantity != decimal.Round(quantity, 3))
            throw new InvalidOperationException("موجودی اول دوره حداکثر تا سه رقم اعشار قابل ثبت است.");

        var unitRuleRows = await _db.MeasureUnits.AsNoTracking()
            .Where(u => u.CompanyId == entity.CompanyId && u.Name == entity.Unit)
            .Select(u => (bool?)u.AllowsFractionalQuantity).ToListAsync();
        var allowsFraction = unitRuleRows.Count == 1
            ? unitRuleRows[0] : ShopQuantityRules.DefaultAllowsFraction(entity.Unit);
        if (allowsFraction != true && !ShopQuantityRules.IsWhole(quantity))
            throw new InvalidOperationException(
                $"واحد «{entity.Unit}» فقط مقدار صحیح می‌پذیرد؛ موجودی اول دوره نمی‌تواند اعشاری باشد.");
    }

    /// <summary>
    /// موجودی اولیهٔ مثبت کالای تازه را به‌صورت سند Initial روی همان تراکنشِ ذخیرهٔ کالا ثبت می‌کند؛
    /// کاردکس، موجودی فاکتور و ماندهٔ تجمیعی از یک مسیر به‌روز می‌شوند.
    /// </summary>
    private async Task ApplyInitialQuantityAsync(Db.Product entity, Product dto)
    {
        if (!dto.InitialQuantity.HasValue) return;
        var quantity = dto.InitialQuantity.Value;
        if (quantity < 0)
            throw new InvalidOperationException("موجودی اول دوره نمی‌تواند منفی باشد.");
        if (entity.IsService)
        {
            if (quantity > 0)
                throw new InvalidOperationException("خدمات موجودی انبار ندارد؛ «موجودی اول دوره» فقط برای کالا معنا دارد.");
            return;
        }
        if (quantity == 0) return;
        await ValidateInitialQuantityAsync(entity, quantity);

        var warehouseId = entity.WarehouseId
            ?? (await _db.Warehouses.AsNoTracking().Where(w => w.IsDefault).OrderBy(w => w.Id)
                .Select(w => (int?)w.Id).FirstOrDefaultAsync())
            ?? (await _db.Warehouses.AsNoTracking().Where(w => w.IsActive).OrderBy(w => w.Id)
                .Select(w => (int?)w.Id).FirstOrDefaultAsync())
            ?? (await _db.Warehouses.AsNoTracking().OrderBy(w => w.Id)
                .Select(w => (int?)w.Id).FirstOrDefaultAsync())
            ?? throw new InvalidOperationException(
                "برای ثبت تعداد اولیه، ابتدا حداقل یک انبار تعریف کنید یا انبار اختصاصی کالا را انتخاب کنید.");

        var txn = new Db.Transaction
        {
            Type = TransactionType.Initial,
            Number = await GenerateNumberAsync(TransactionType.Initial),
            Date = DateTime.Now,
            Description = $"{ProductInitialStockDescriptionPrefix} {entity.Code} {entity.Name}".Trim(),
            WarehouseId = warehouseId,
            CreatedAt = DateTime.Now
        };
        txn.Lines.Add(new Db.TransactionLine
        {
            ProductId = entity.Id,
            Quantity = quantity,
            Price = entity.PurchasePrice,
            Description = "تعداد اولیه کالا"
        });
        _db.Transactions.Add(txn);
        await _db.SaveChangesAsync();
        await RecalcStockAsync(warehouseId, entity.Id);
        await _db.SaveChangesAsync();
    }

    public async Task DeleteProductAsync(int id)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            // A product with substantive price changes is retained for audit.
            if (await _db.ShopSalePrices.CountAsync(h => h.ProductId == id) > 1 ||
                await _db.ShopSalePrices.AnyAsync(h => h.ProductId == id && (h.Source == "group" || h.Source == "purchase")))
                throw new InvalidOperationException("کالا دارای سابقه تغییر قیمت است؛ برای حفظ سابقه می‌توانید آن را غیرفعال کنید.");
            var used = await _db.TransactionLines.AnyAsync(l => l.ProductId == id) ||
                await _db.ShopWarrantyItems.AnyAsync(i => i.ProductId == id) ||
                await _db.RepairItems.AnyAsync(i => i.ProductId == id && i.WarrantyDecision != WarrantyDecision.Unspecified);
            if (used) throw new InvalidOperationException("این کالا دارای گردش/سابقه موجودی است و قابل حذف نیست؛ می‌توانید آن را غیرفعال کنید.");
            var p = await _db.Products.FirstOrDefaultAsync(p => p.Id == id);
            if (p is null) { await transaction.CommitAsync(); return; }
            var stocks = await _db.Stocks.Where(s => s.ProductId == id).ToListAsync();
            _db.Stocks.RemoveRange(stocks);
            _db.Products.Remove(p);
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await transaction.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    // =============================== انبار ===============================

    public async Task<List<Warehouse>> GetWarehousesAsync(Paging.Request? pagination = null)
    {
        var list = await _db.Warehouses.OrderBy(w => w.Name).ThenBy(x => x.Id).ToPageListAsync(pagination);
        var ids = list.Select(w => w.Id).ToList();
        var stocks = await _db.Stocks.Where(s => ids.Contains(s.WarehouseId)).ToListAsync();
        return list.Select(w => new Warehouse
        {
            Id = w.Id,
            Name = w.Name,
            Address = w.Address,
            Phone = w.Phone,
            Note = w.Note,
            IsActive = w.IsActive,
            ItemCount = stocks.Count(s => s.WarehouseId == w.Id && s.Quantity > 0)
        }).ToList();
    }

    public async Task<Warehouse> SaveWarehouseAsync(Warehouse dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name)) throw new InvalidOperationException("نام انبار را وارد کنید.");
        var phoneError = ShopIdentifierRules.ValidatePhone(dto.Phone, "تلفن انبار");
        if (phoneError is not null) throw new InvalidOperationException(phoneError);
        dto.Phone = ShopIdentifierRules.NormalizePhone(dto.Phone);
        Db.Warehouse entity;
        if (dto.Id == 0) { entity = new Db.Warehouse(); _db.Warehouses.Add(entity); }
        else entity = await _db.Warehouses.FindAsync(dto.Id) ?? throw new InvalidOperationException("انبار یافت نشد.");

        entity.Name = dto.Name.Trim();
        entity.Address = NullIfEmpty(dto.Address);
        entity.Phone = NullIfEmpty(dto.Phone);
        entity.Note = NullIfEmpty(dto.Note);
        entity.IsActive = dto.IsActive;

        await _db.SaveChangesAsync();
        return (await GetWarehousesAsync()).First(w => w.Id == entity.Id);
    }

    public async Task DeleteWarehouseAsync(int id)
    {
        var used = await _db.Transactions.AnyAsync(t => t.WarehouseId == id);
        if (used) throw new InvalidOperationException("این انبار دارای سوابق است و قابل حذف نیست؛ می‌توانید آن را غیرفعال کنید.");
        var w = await _db.Warehouses.FindAsync(id);
        if (w is null) return;
        _db.Warehouses.Remove(w);
        await _db.SaveChangesAsync();
    }

    // =============================== طرف حساب ===============================

    /// <param name="referrerScope">
    /// اگر مقدار داشته باشد، فقط طرف حساب‌های همین پروندهٔ معرف برگردانده می‌شوند
    /// (ویزیتوری که مجوز دیدن کل مشتریان را ندارد).
    /// </param>
    public async Task<List<Party>> GetInvoicePartiesAsync(PartyType type)
    {
        var parties = await _db.Parties.AsNoTracking().Where(p => p.Type == type)
            .OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Select(p => new Party { Id = p.Id, Type = p.Type, Name = p.Name, Phone = p.Phone, Mobile = p.Mobile, IsActive = p.IsActive, ReferrerId = p.ReferrerId })
            .ToListAsync();
        var referrerIds = parties.Where(p => p.ReferrerId.HasValue).Select(p => p.ReferrerId!.Value).Distinct().ToList();
        var names = await _db.Referrers.AsNoTracking().Where(r => referrerIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name);
        foreach (var party in parties)
            if (party.ReferrerId is int id && names.TryGetValue(id, out var name)) party.ReferrerName = name;
        return parties;
    }

    public async Task<List<Party>> GetPartiesAsync(PartyType type, Paging.Request? pagination = null,
        int? referrerScope = null)
    {
        var q = _db.Parties.Where(p => p.Type == type);
        if (referrerScope is > 0)
            q = q.Where(p => p.ReferrerId == referrerScope || p.RegisteredByReferrerId == referrerScope);

        var list = await q.OrderBy(p => p.Name).ThenBy(x => x.Id).ToPageListAsync(pagination);
        var ids = list.Select(p => p.Id).ToList();
        var txns = await _db.Transactions.Include(t => t.Cheques).Include(t => t.Installments)
            .Where(t => t.PartyId != null && ids.Contains(t.PartyId.Value)).ToListAsync();
        // Use the same verified history as the detailed statement; a gross invoice total
        // is not a customer balance, particularly after receipts or a negative adjustment.
        var chequeHistory = await LoadChequeStatementHistoryAsync(ids);
        var (_, activeShopCredits) = await LoadShopCreditStatementEventsAsync(ids);
        var (tradeInBalanceEvents, tradeInAllocations) = await LoadTradeInStatementEventsAsync(ids);
        var tradeInByParty = tradeInBalanceEvents.ToLookup(e => e.PartyId);
        var purchaseInterestByTxn = await LoadPurchaseChequeInterestAsync(ids);
        var facInvoiceEvents = await LoadPartyFacInvoiceStatementEventsAsync(ids);
        var cancelledTxnIds = (await _db.SaleChequeCancellations.AsNoTracking()
            .Where(c => c.SaleTransaction.PartyId != null && ids.Contains(c.SaleTransaction.PartyId.Value))
            .Select(c => c.SaleTransactionId).ToListAsync()).ToHashSet();
        var refNames = await _db.Referrers.ToDictionaryAsync(r => r.Id, r => r.Name);
        var today = DateTime.Today;

        return list.Select(p =>
        {
            var pTxns = txns.Where(t => t.PartyId == p.Id).ToList();
            var bounced = pTxns.Where(t => !cancelledTxnIds.Contains(t.Id)).SelectMany(t => t.Cheques).Where(c => c.Status == ChequeStatus.Bounced).ToList();
            var overdueInst = pTxns.Where(t => !cancelledTxnIds.Contains(t.Id)).SelectMany(t => t.Installments).Where(i => !i.IsPaid && i.DueDate.Date < today).ToList();

            return new Party
            {
                Id = p.Id,
                Type = p.Type,
                Name = p.Name,
                Phone = p.Phone,
                Mobile = p.Mobile,
                Address = p.Address,
                TaxId = p.TaxId,
                PostalCode = p.PostalCode,
                Note = p.Note,
                IsActive = p.IsActive,
                ReferrerId = p.ReferrerId,
                ReferrerName = p.ReferrerId.HasValue && refNames.TryGetValue(p.ReferrerId.Value, out var rn) ? rn : null,
                RegisteredByUserId = p.RegisteredByUserId,
                RegisteredByName = p.RegisteredByName,
                RegisteredByReferrerId = p.RegisteredByReferrerId,
                RegisteredByReferrerName = p.RegisteredByReferrerId.HasValue
                                           && refNames.TryGetValue(p.RegisteredByReferrerId.Value, out var rrn) ? rrn : null,
                RegisteredAt = p.RegisteredAt,
                Balance = pTxns.Sum(t => t.Type switch
                {
                    TransactionType.Sale when chequeHistory.TryGetValue(t.Id, out var history)
                        => t.Amount - history.CurrentIncome + history.InitialIncome
                           + history.Adjustments.Sum(a => a.Amount)
                           - history.Returns.Sum(r => r.GoodsWithVat + r.IncomeAmount)
                           - history.Cancellations.Sum(c => c.ReversedGoodsWithVat - c.ReversedIncomeDelta - c.RefundedCashAmount)
                           + history.CreditSettlements.Sum(s => s.Amount)
                           - history.InboundAllocations.Sum(a => a.Amount)
                           - history.InstallmentReceipts.Sum(r => r.Amount)
                           - t.CashAmount - history.Receipts.Sum(r => r.Amount) - activeShopCredits.GetValueOrDefault(t.Id),
                    TransactionType.Sale => t.Amount - Math.Max(0, t.SettledAmount) + tradeInAllocations.GetValueOrDefault(t.Id),
                    TransactionType.PurchaseReturn when t.ReturnOfOrderId.HasValue => t.Amount,
                    TransactionType.SaleReturn when t.ReturnOfOrderId.HasValue => -t.Amount,
                    TransactionType.Purchase => -t.Amount - purchaseInterestByTxn.GetValueOrDefault(t.Id) + Math.Max(0, t.SettledAmount),
                    _ => 0m
                }) + tradeInByParty[p.Id].Sum(e => e.Debit - e.Credit)
                   + (facInvoiceEvents.GetValueOrDefault(p.Id)?.Sum(e => e.Debit - e.Credit) ?? 0m),
                BouncedChequesCount = bounced.Count,
                BouncedChequesTotal = bounced.Sum(c => c.Amount),
                OverdueInstallmentsCount = overdueInst.Count,
                OverdueInstallmentsTotal = overdueInst.Sum(i => i.Amount)
            };
        }).ToList();
    }

    public async Task<Party> SavePartyAsync(Party dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name)) throw new InvalidOperationException("نام طرف حساب را وارد کنید.");
        // قواعد مشترک مشتری و تأمینکننده: کد پستی ۱۰ رقم، تلفن/موبایل ۱۱ رقم، شناسهٔ ملی معتبر.
        var identifierError = ShopIdentifierRules.ValidateParty(dto);
        if (identifierError is not null) throw new InvalidOperationException(identifierError);
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            Db.Party entity;
            if (dto.Id == 0) { entity = new Db.Party(); _db.Parties.Add(entity); }
            else entity = await _db.Parties.FirstOrDefaultAsync(p => p.Id == dto.Id) ?? throw new InvalidOperationException("طرف حساب یافت نشد.");
            if (entity.Id > 0 && entity.Type != dto.Type &&
                (await _db.ShopWarranties.AnyAsync(w => w.PartyId == entity.Id) ||
                 await _db.RepairOrders.AnyAsync(r => r.PartyId == entity.Id && r.Items.Any(i => i.WarrantyDecision != WarrantyDecision.Unspecified))))
                throw new InvalidOperationException("نوع مشتری دارای پذیرش گارانتی برای حفظ سابقه قابل تغییر نیست.");

            entity.Type = dto.Type;
            entity.Name = dto.Name.Trim();
            entity.Phone = NullIfEmpty(dto.Phone);
            entity.Mobile = NullIfEmpty(dto.Mobile);
            entity.Address = NullIfEmpty(dto.Address);
            entity.TaxId = NullIfEmpty(dto.TaxId)?.Trim();
            entity.PostalCode = NullIfEmpty(dto.PostalCode)?.Trim();
            if (entity.TaxId is not null && (entity.TaxId.Length is not (10 or 11 or 12 or 14) || entity.TaxId.Any(c => !char.IsAsciiDigit(c))))
                throw new InvalidOperationException("شناسه مالیاتی خریدار باید ۱۰، ۱۱، ۱۲ یا ۱۴ رقم لاتین باشد.");
            if (entity.PostalCode is not null && (entity.PostalCode.Length != 10 || entity.PostalCode.Any(c => !char.IsAsciiDigit(c))))
                throw new InvalidOperationException("کد پستی خریدار باید دقیقاً ۱۰ رقم لاتین باشد.");
            entity.Note = NullIfEmpty(dto.Note);
            entity.IsActive = dto.IsActive;
            // معرف فقط برای مشتری معنا دارد؛ مقدار 0/null = بدون معرف
            entity.ReferrerId = dto.Type == PartyType.Customer && dto.ReferrerId is > 0 ? dto.ReferrerId : null;

            // «چه کسی این طرف حساب را ثبت کرد» فقط در ایجاد نوشته می‌شود؛ ویرایش آن را عوض نمی‌کند.
            if (dto.Id == 0)
            {
                entity.RegisteredByUserId = dto.RegisteredByUserId is > 0 ? dto.RegisteredByUserId : null;
                entity.RegisteredByName = NullIfEmpty(dto.RegisteredByName);
                entity.RegisteredByReferrerId = dto.RegisteredByReferrerId is > 0 ? dto.RegisteredByReferrerId : null;
                entity.RegisteredAt = dto.RegisteredAt ?? DateTime.Now;
            }

            await _db.SaveChangesAsync();
            var result = (await GetPartiesAsync(dto.Type)).First(p => p.Id == entity.Id);
            await transaction.CommitAsync();
            return result;
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await transaction.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task DeletePartyAsync(int id)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var used = await _db.Transactions.AnyAsync(t => t.PartyId == id) ||
                await _db.ShopWarranties.AnyAsync(w => w.PartyId == id) ||
                await _db.RepairOrders.AnyAsync(r => r.PartyId == id && r.Items.Any(i => i.WarrantyDecision != WarrantyDecision.Unspecified));
            if (used) throw new InvalidOperationException("این طرف حساب دارای سوابق است و قابل حذف نیست؛ می‌توانید آن را غیرفعال کنید.");
            var p = await _db.Parties.FirstOrDefaultAsync(p => p.Id == id);
            if (p is null) { await transaction.CommitAsync(); return; }
            _db.Parties.Remove(p);
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await transaction.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    // =============================== موجودی ===============================

    /// <summary>
    /// موجودی «تا تاریخ» را از روی اسناد تاریخدار بازسازی میکند. جدول Stocks یک
    /// تجمیع بدون تاریخ است و خرید فردا را در موجودی فاکتور دیروز نشان میدهد؛
    /// این متد همان ترتیب و علائم RecalcStockAsync را فقط تا asOf اعمال میکند.
    /// </summary>
    public Task<Dictionary<(int WarehouseId, int ProductId), decimal>> GetStockQuantitiesAsOfAsync(
        DateTime asOf, int? warehouseId = null, IReadOnlyCollection<int>? productIds = null,
        int? excludeTransactionId = null)
        => ReadStockAtDateAsync(_db, asOf, warehouseId, productIds, excludeTransactionId);

    // The return and cancellation services need the same physical ledger in their own transaction.
    internal static async Task<Quantities> ReadStockAtDateAsync(Db.AppDbContext db, DateTime asOf, int? warehouseId,
        IReadOnlyCollection<int>? productIds, int? excludeTransactionId = null)
        => (await ReadStockAvailabilityAsync(db, asOf, warehouseId, productIds, excludeTransactionId, includeFuture: false))
            .ToDictionary(p => p.Key, p => p.Value.Quantity);

    /// <summary>موجودی دقیقاً پیش از درج سند برگشت در همان ساعت؛ گردش‌های بعداز آن ساعت دیده نمی‌شوند.</summary>
    internal static async Task<Quantities> ReadStockAtInstantAsync(Db.AppDbContext db, DateTime asOf, int? warehouseId,
        IReadOnlyCollection<int>? productIds)
        => (await ReadStockAvailabilityAsync(db, asOf, warehouseId, productIds, excludeTransactionId: null,
                includeFuture: false, exactInstant: true))
            .ToDictionary(p => p.Key, p => p.Value.Quantity);

    public async Task<Quantities> GetSellableQuantitiesAsync(DateTime asOf, int? warehouseId = null,
        IReadOnlyCollection<int>? productIds = null, int? excludeTransactionId = null)
        => (await ReadStockAvailabilityAsync(_db, asOf, warehouseId, productIds, excludeTransactionId, includeFuture: true))
            .ToDictionary(p => p.Key, p => p.Value.SellableQuantity);

    public async Task<PagedResult<InvoiceStockItem>> GetInvoiceStockPageAsync(
        DateTime asOf, int warehouseId, int page, int pageSize, int? editingSaleId = null)
    {
        // Stocks is an all-time cache, not the ledger. Keep its known items in the menu,
        // but do not hide a dated receipt just because its cache row is missing.
        var shopIds = from t in _db.Transactions
                      join l in _db.TransactionLines on t.Id equals l.TransactionId
                      where t.WarehouseId == warehouseId && !l.NonStockReturn select l.ProductId;
        var keys = shopIds.Union(_db.Stocks.Where(s => s.WarehouseId == warehouseId).Select(s => s.ProductId))
            .Union(_db.InvLedger.Where(e => e.WarehouseId == warehouseId).Select(e => e.ProductId));
        var goods = _db.Products.AsNoTracking().Where(p => !p.IsService && keys.Contains(p.Id));
        var total = await goods.CountAsync();
        var productIds = await goods.OrderBy(p => p.Name).ThenBy(p => p.Id).Select(p => p.Id)
            .Skip(Paging.Offset(page, pageSize)).Take(pageSize).ToListAsync();

        // Preview only. A charged edit retains the original sale and posts a dated full
        // return; an ordinary edit replaces the old movement. Posting never uses a forecast.
        var sale = editingSaleId is > 0 ? await _db.Transactions.AsNoTracking()
            .Where(t => t.Id == editingSaleId && t.Type == TransactionType.Sale && t.WarehouseId == warehouseId)
            .Select(t => new {
                t.Id, Charged = _db.SaleChequeCharges.Any(c => c.TransactionId == t.Id),
                Returned = _db.SaleChequeCancellations.Any(c => c.SaleTransactionId == t.Id) ||
                    _db.SaleChequeReturns.Any(r => r.SaleTransactionId == t.Id) ||
                    _db.Transactions.Any(r => r.ReturnOfOrderId == t.Id)
            }).SingleOrDefaultAsync() : null;
        var stock = await ReadStockAvailabilityAsync(_db, asOf, warehouseId, productIds,
            excludeTransactionId: sale is { Charged: false, Returned: false } ? sale.Id : null, includeFuture: true,
            previewReturnForSaleId: sale is { Charged: true, Returned: false } ? sale.Id : null);
        return new PagedResult<InvoiceStockItem>
        {
            Items = productIds.Select(id => stock.GetValueOrDefault((warehouseId, id))
                ?? new InvoiceStockItem { WarehouseId = warehouseId, ProductId = id }).ToList(),
            TotalCount = total, Page = page, PageSize = pageSize
        };
    }

    /// <summary>
    /// تاریخچهٔ حرکات یک کالا در یک انبار تا تاریخ سند + روش قیمت‌گذاری مؤثر.
    /// <para>
    /// چرا این اندپوینت؟ ستون سود فرم فاکتور پیش از این از <c>AvgCost</c> کالا (همیشه میانگین)
    /// استفاده می‌کرد، ولی سند ثبت‌شده با روش تنظیمات (FIFO/LIFO/میانگین) قیمت می‌خورد؛
    /// نتیجه اینکه عدد پیش از ثبت با عدد پس از ثبت یکی نبود. کلاینت با همین حرکات و
    /// <see cref="SaleCostLayers"/> بهای تمام‌شده را می‌سازد و سطر «در حال فروش» خودش را به
    /// انتهای صف اضافه می‌کند. تاریخ سند مبناست: خرید بعد از آن، بهای فروش امروز را عوض نمی‌کند.
    /// </para>
    /// <para>در صورت وجود دفتر انبارداری جداگانه، گردش‌های آن هم در همان ترتیب زمانی به پیش‌نمایش افزوده می‌شوند.</para>
    /// </summary>
    public async Task<SaleCostHistoryDto> GetSaleCostHistoryAsync(int productId, int warehouseId, DateTime asOf)
    {
        var day = Inventory.Api.Helpers.DateQuery.Normalize(asOf);
        if (day == DateTime.MaxValue.Date)
            throw new InvalidOperationException("تاریخ سند معتبر نیست.");
        var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId)
            ?? throw new InvalidOperationException("کالا یافت نشد.");
        if (product.IsService)
            throw new InvalidOperationException("خدمات دارای بهای انبار نیست.");

        var method = SaleCostLayers.NormalizeMethod((await GetSettingsAsync()).CostingMethod);
        var dto = new SaleCostHistoryDto
        {
            ProductId = productId,
            WarehouseId = warehouseId,
            Date = day,
            Method = method,
            MethodTitle = SaleCostLayers.MethodTitle(method),
            DefaultCost = product.PurchasePrice
        };

        if (warehouseId <= 0) return dto;
        var end = day.AddDays(1); // همهٔ حرکات همان روز سند هم باید دیده شوند
        if (await _db.InvStocks.AnyAsync(s => s.ProductId == productId && s.WarehouseId == warehouseId) ||
            await _db.InvLedger.AnyAsync(e => e.ProductId == productId && e.WarehouseId == warehouseId))
        {
            dto.MethodTitle += " — کاردکس یکپارچهٔ انبار و فروشگاه";
            dto.Moves = await GetUnifiedSaleCostMovesAsync(productId, warehouseId, end);
            return dto;
        }
        // ترتیب دقیقاً همان ترتیب محاسبهٔ ثبت سند است: (تاریخ، شناسهٔ سند، شناسهٔ سطر).
        var txns = await _db.Transactions.AsNoTracking()
            .Include(t => t.Lines)
            .Where(t => t.WarehouseId == warehouseId && t.Date < end &&
                        t.Lines.Any(l => l.ProductId == productId))
            .OrderBy(t => t.Date).ThenBy(t => t.Id)
            .ToListAsync();
        foreach (var t in txns)
            foreach (var l in t.Lines.Where(l => l.ProductId == productId).OrderBy(l => l.Id))
                dto.Moves.Add(new SaleCostHistoryMove
                {
                    LineId = l.Id,
                    Type = t.Type,
                    Date = t.Date,
                    Number = t.Number,
                    Quantity = l.Quantity,
                    Price = l.Price,
                    UnitCostSnapshot = l.UnitCostSnapshot,
                    NonStockReturn = l.NonStockReturn
                });
        return dto;
    }

    private sealed record StockMove(DateTime Date, long DocId, int LineId, int WarehouseId, int ProductId,
        TransactionType? ShopType, decimal Quantity)
    {
        // null = dated movement from the separate warehousing ledger (already signed).
        public bool FromWarehouse => ShopType is null;
        public (int WarehouseId, int ProductId) Key => (WarehouseId, ProductId);
        public decimal Next(decimal balance, decimal warehouseBalance) => ShopType switch
        {
            TransactionType.Sale or TransactionType.PurchaseReturn or TransactionType.WarrantyOut or TransactionType.Scrap => balance - Quantity,
            null or TransactionType.Purchase or TransactionType.SaleReturn or TransactionType.ScrapReturn => balance + Quantity,
            _ => warehouseBalance + Quantity // Initial/Adjustment resets the shop balance only
        };
    }

    private static DateTime ReplacementReturnDay(DateTime oldDate, DateTime newDate)
        => oldDate.Date > newDate.Date ? oldDate.Date : newDate.Date;

    private static async Task<Dictionary<(int WarehouseId, int ProductId), InvoiceStockItem>> ReadStockAvailabilityAsync(
        Db.AppDbContext db, DateTime asOf, int? warehouseId, IReadOnlyCollection<int>? productIds, int? excludeTransactionId, bool includeFuture,
        int? previewReturnForSaleId = null, bool exactInstant = false)
    {
        var day = Inventory.Api.Helpers.DateQuery.Normalize(asOf);
        if (day == DateTime.MaxValue.Date) throw new InvalidOperationException("تاریخ مبنای موجودی معتبر نیست.");
        var dayEnd = day.AddDays(1);
        var instant = asOf.Date == day ? asOf : day.Add(asOf.TimeOfDay); // also preserve time if Normalize converted a Jalali date
        // Day-based invoice lookups include the whole day. A return snapshot instead
        // includes existing documents through its exact instant (its future ID sorts last
        // on a tie), never later movements from the same afternoon.
        var end = exactInstant ? instant.AddTicks(1) : dayEnd;
        var ids = productIds?.ToArray();
        if (ids is { Length: 0 }) return new();

        var docs = db.Transactions.AsNoTracking().AsQueryable();
        if (warehouseId.HasValue) docs = docs.Where(t => t.WarehouseId == warehouseId);
        if (!includeFuture)
        {
            // Load the whole day for an instant lookup because a recovered legacy return
            // may move from 00:00 to its persisted registration time within that day.
            if (exactInstant) docs = docs.Where(t => t.Date < dayEnd);
            else docs = docs.Where(t => t.Date < end);
        }
        if (excludeTransactionId is > 0) docs = docs.Where(t => t.Id != excludeTransactionId.Value);
        var rows = from t in docs from l in t.Lines where !l.NonStockReturn
                   select new { t.Date, t.CreatedAt, t.Id, t.ReturnOfOrderId, LineId = l.Id, t.WarehouseId, l.ProductId, t.Type, l.Quantity };
        if (ids is not null) rows = rows.Where(l => ids.Contains(l.ProductId));
        List<StockMove> moves;
        if (exactInstant)
        {
            var timed = await rows.Select(l => new
            {
                l.Date, l.CreatedAt, l.Id, l.LineId, l.WarehouseId, l.ProductId, l.Type, l.Quantity,
                SourceDate = l.ReturnOfOrderId.HasValue
                    ? db.Transactions.Where(s => s.Id == l.ReturnOfOrderId.Value).Select(s => (DateTime?)s.Date).FirstOrDefault()
                    : l.Type == TransactionType.SaleReturn
                        ? db.SaleChequeReturns.Where(r => r.ReturnTransactionId == l.Id)
                              .Select(r => (DateTime?)r.SaleTransaction.Date).FirstOrDefault()
                          ?? db.SaleChequeCancellations.Where(c => c.ReturnTransactionId == l.Id)
                              .Select(c => (DateTime?)c.SaleTransaction.Date).FirstOrDefault()
                        : null
            }).ToListAsync();
            moves = timed.Select(l => new StockMove(
                ShopStockChronology.Resolve(l.Date, l.CreatedAt, l.SourceDate).SortDate,
                l.Id, l.LineId, l.WarehouseId, l.ProductId, l.Type, l.Quantity)).ToList();
        }
        else
        {
            moves = await rows.Select(l => new StockMove(l.Date, l.Id, l.LineId, l.WarehouseId, l.ProductId, l.Type, l.Quantity)).ToListAsync();
        }
        if (previewReturnForSaleId is > 0)
        {
            var projectedReturn = moves.Where(m => m.DocId == previewReturnForSaleId && m.ShopType == TransactionType.Sale)
                .Select(m => m with { Date = ReplacementReturnDay(m.Date, day), DocId = long.MaxValue, ShopType = TransactionType.SaleReturn }).ToList();
            moves.AddRange(projectedReturn);
        }

        var (warehousing, finalShortfalls) = await ReadWarehouseLedgerAsOfAsync(db, end, warehouseId, ids);
        var balance = new Quantities(warehousing);
        foreach (var m in moves.Where(m => m.Date < end).OrderBy(m => m.Date).ThenBy(m => m.DocId).ThenBy(m => m.LineId))
            balance[m.Key] = m.Next(balance.GetValueOrDefault(m.Key), warehousing.GetValueOrDefault(m.Key));
        var availability = balance.ToDictionary(p => p.Key, p => new InvoiceStockItem
        {
            WarehouseId = p.Key.WarehouseId, ProductId = p.Key.ProductId,
            Quantity = p.Value, SellableQuantity = p.Value
        });
        if (!includeFuture) return availability;

        // Walk later shop and warehouse movements in order. The floor starts at the
        // invoice day's quantity, *including zero when the first receipt is in the future*.
        moves.RemoveAll(m => m.Date < end);
        var ledgerQuery = db.InvLedger.AsNoTracking().Where(e => e.Date >= end);
        if (warehouseId.HasValue) ledgerQuery = ledgerQuery.Where(e => e.WarehouseId == warehouseId);
        if (ids is not null) ledgerQuery = ledgerQuery.Where(e => ids.Contains(e.ProductId));
        moves.AddRange(await ledgerQuery.Select(e => new StockMove(e.Date, e.Id, 0, e.WarehouseId, e.ProductId, null, e.QtyIn - e.QtyOut)).ToListAsync());
        foreach (var m in moves.OrderBy(m => m.Date).ThenBy(m => m.FromWarehouse).ThenBy(m => m.DocId).ThenBy(m => m.LineId))
        {
            var warehouseBalance = warehousing.GetValueOrDefault(m.Key);
            var next = m.Next(balance.GetValueOrDefault(m.Key), warehouseBalance);
            if (m.FromWarehouse) warehousing[m.Key] = warehouseBalance + m.Quantity;
            balance[m.Key] = next;
            if (!availability.TryGetValue(m.Key, out var item))
                availability[m.Key] = item = new InvoiceStockItem { WarehouseId = m.WarehouseId, ProductId = m.ProductId };
            item.SellableQuantity = Math.Min(item.SellableQuantity, next);
        }
        // A lower all-time warehouse summary is a final cap, not a dated movement.
        // Never backdate that discrepancy (or an undated surplus) into Quantity.
        foreach (var (key, shortfall) in finalShortfalls)
        {
            var item = availability[key];
            item.SellableQuantity = Math.Min(item.SellableQuantity, balance[key] - shortfall);
        }
        return availability;
    }

    private static async Task<(Quantities OnDay, Quantities FinalShortfalls)> ReadWarehouseLedgerAsOfAsync(
        Db.AppDbContext db, DateTime end, int? warehouseId, int[]? filterIds)
    {
        var ledgerQuery = db.InvLedger.AsNoTracking().AsQueryable();
        if (warehouseId.HasValue) ledgerQuery = ledgerQuery.Where(e => e.WarehouseId == warehouseId);
        if (filterIds is not null) ledgerQuery = ledgerQuery.Where(e => filterIds.Contains(e.ProductId));
        var ledger = new Dictionary<(int WarehouseId, int ProductId), (decimal Total, decimal UpToDate)>();
        if (db.Database.IsSqlite())
        {
            // SQLite تجمیع decimal را پشتیبانی نمی‌کند؛ فقط در تست‌ها/پروب‌ها رخ می‌دهد.
            var rows = await ledgerQuery
                .Select(e => new { e.WarehouseId, e.ProductId, e.Date, e.QtyIn, e.QtyOut })
                .ToListAsync();
            foreach (var group in rows.GroupBy(r => (r.WarehouseId, r.ProductId)))
                ledger[group.Key] = (group.Sum(r => r.QtyIn - r.QtyOut),
                    group.Sum(r => r.Date < end ? r.QtyIn - r.QtyOut : 0m));
        }
        else
        {
            var aggregates = await ledgerQuery
                .GroupBy(e => new { e.WarehouseId, e.ProductId })
                .Select(g => new
                {
                    g.Key,
                    Total = g.Sum(e => e.QtyIn - e.QtyOut),
                    UpToDate = g.Sum(e => e.Date < end ? e.QtyIn - e.QtyOut : 0m)
                })
                .ToListAsync();
            foreach (var row in aggregates)
                ledger[(row.Key.WarehouseId, row.Key.ProductId)] = (row.Total, row.UpToDate);
        }

        var invQuery = db.InvStocks.AsNoTracking().AsQueryable();
        if (warehouseId.HasValue) invQuery = invQuery.Where(s => s.WarehouseId == warehouseId);
        if (filterIds is not null) invQuery = invQuery.Where(s => filterIds.Contains(s.ProductId));
        var aggregatesByKey = await invQuery.Select(s => new { s.WarehouseId, s.ProductId, s.Quantity })
            .ToDictionaryAsync(s => (s.WarehouseId, s.ProductId), s => s.Quantity);
        var warehousing = new Quantities();
        var finalShortfalls = new Quantities();
        foreach (var key in ledger.Keys.Union(aggregatesByKey.Keys))
        {
            var dated = ledger.GetValueOrDefault(key);
            warehousing[key] = dated.UpToDate;
            var shortfall = dated.Total - aggregatesByKey.GetValueOrDefault(key);
            if (shortfall > 0) finalShortfalls[key] = shortfall;
        }
        return (warehousing, finalShortfalls);
    }

    // Called inside the invoice's serializable transaction, never from the client stock snapshot.
    private async Task EnsureSaleStockAsync(OrderCommand cmd, DateTime date, IReadOnlyDictionary<int, Db.Product> products,
        int? excludeTransactionId = null)
    {
        // DateQuery accepts Jalali text on the lookup endpoint. An OrderCommand carries a
        // typed date: never validate one calendar day and persist a different one in Kardex.
        if (date.Date != Inventory.Api.Helpers.DateQuery.Normalize(date) || date.Date == DateTime.MaxValue.Date)
            throw new InvalidOperationException("تاریخ فاکتور فروش معتبر نیست؛ تاریخ سند را از تقویم انتخاب کنید.");
        var requested = cmd.Lines.Where(l => !products[l.ProductId].IsService).GroupBy(l => l.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        if (requested.Count == 0) return;
        var stock = await ReadStockAvailabilityAsync(_db, date, cmd.WarehouseId, requested.Keys, excludeTransactionId, includeFuture: true);
        foreach (var (id, quantity) in requested)
        {
            var item = stock.GetValueOrDefault((cmd.WarehouseId, id));
            var error = ShopQuantityRules.SaleStockError(products[id].Name, date, quantity,
                item?.Quantity ?? 0m, item?.SellableQuantity ?? 0m);
            if (error is not null) throw new InvalidOperationException(error);
        }
    }

    public async Task<PagedResult<StockItem>> GetStockAsync(int? warehouseId, string? search, bool belowOnly, int page, int pageSize)
    {
        var query = from stock in _db.Stocks.AsNoTracking()
                    join product in _db.Products on stock.ProductId equals product.Id
                    join warehouse in _db.Warehouses on stock.WarehouseId equals warehouse.Id into warehouses
                    from warehouse in warehouses.DefaultIfEmpty()
                    select new StockItem
                    {
                        WarehouseId = stock.WarehouseId, WarehouseName = warehouse == null ? null : warehouse.Name,
                        ProductId = product.Id, ProductName = product.Name, ProductCode = product.Code,
                        Unit = product.Unit, Category = product.Category,
                        Quantity = stock.Quantity, AvgCost = stock.AvgCost, LastSalePrice = product.SalePrice,
                        ReorderPoint = product.ReorderPoint, MaxStock = product.MaxStock
                    };
        if (warehouseId.HasValue) query = query.Where(r => r.WarehouseId == warehouseId.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(r => r.ProductName.Contains(term) || r.ProductCode.Contains(term));
        }
        if (belowOnly) query = query.Where(r => r.ReorderPoint > 0 && r.Quantity <= r.ReorderPoint);
        page = Math.Max(1, page);
        pageSize = pageSize <= 0 ? 15 : pageSize;
        var total = await query.CountAsync();
        var items = await query.OrderBy(r => r.ProductName).ThenBy(r => r.WarehouseName)
            .ThenBy(r => r.ProductId).ThenBy(r => r.WarehouseId)
            .Skip(Paging.Offset(page, pageSize)).Take(pageSize).ToListAsync();
        var prices = await ShopPricingService.ResolveAsync(_db, items.Select(i => i.ProductId), DateTime.Today);
        foreach (var item in items) if (prices.TryGetValue(item.ProductId, out var price)) item.LastSalePrice = price.Price;
        return new PagedResult<StockItem> { Items = items, TotalCount = total, Page = page, PageSize = pageSize };
    }

    public async Task AdjustStockAsync(AdjustmentCommand cmd)
    {
        if (cmd.Quantity < 0) throw new InvalidOperationException("مقدار موجودی نمی‌تواند منفی باشد.");
        var p = await _db.Products.FindAsync(cmd.ProductId) ?? throw new InvalidOperationException("کالا یافت نشد.");

        var date = cmd.Date == default ? DateTime.Now : cmd.Date;

        // شمارهٔ سند داخل همان تراکنش سریال‌پذیر گرفته می‌شود تا دو اصلاح هم‌زمان شمارهٔ یکسان نگیرند.
        await using var trx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var txn = new Db.Transaction
        {
            Number = await GenerateNumberAsync(TransactionType.Adjustment),
            Type = TransactionType.Adjustment,
            Date = date,
            Description = cmd.Description,
            WarehouseId = cmd.WarehouseId,
            CreatedAt = DateTime.Now
        };
        txn.Lines.Add(new Db.TransactionLine { ProductId = cmd.ProductId, Quantity = cmd.Quantity, Price = p.PurchasePrice, Description = "اصلاح موجودی" });

        _db.Transactions.Add(txn);
        await _db.SaveChangesAsync();  // ابتدا سند ذخیره می‌شود تا در بازمحاسبه دیده شود
        await RecalcStockAsync(cmd.WarehouseId, cmd.ProductId);
        await _db.SaveChangesAsync();
        await trx.CommitAsync();
    }

    // =============================== خرید و فروش ===============================

    public async Task<Order> CreateOrderAsync(OrderCommand cmd, string? user = null, bool trackShopCash = true)
    {
        // اسناد افتتاحیه ([OPENING:STOCK] / [OPENING:PARTY] / [OPENING:INSTALLMENT]) پول نقد
        // جابه‌جا نمی‌کنند؛ حتی اگر با روش پرداخت نقدی ثبت شوند، گردش نقدی/خزانه برایشان ساخته
        // نمی‌شود. وگرنه سرور برای فاکتور نقدی، حساب صندوق/بانک می‌خواهد و ثبت موجودی اول دوره
        // با خطای «حساب صندوق/بانک» متوقف می‌شود.
        if (IsOpeningDocument(cmd.Description))
            trackShopCash = false;

        // A repair/warranty owner may already hold the serializable transaction. Do not
        // commit, roll back or clear its tracked state here; propagate failures to it.
        var current = _db.Database.CurrentTransaction;
        if (current is not null && current.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("ثبت فاکتور مرتبط نیازمند تراکنش سریال‌پذیر است.");
        var ownsTransaction = current is null;
        await using var ownedTransaction = ownsTransaction
            ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable) : null;
        try
        {
            ShopPricingService.ValidatePurchasePriceInputs(cmd);
            if (cmd.Type is TransactionType.SaleReturn or TransactionType.PurchaseReturn)
                throw new InvalidOperationException("برگشت کالا فقط از گردش ویژه فاکتور قابل ثبت است.");
            if (cmd.Type == TransactionType.WarrantyOut)
                throw new InvalidOperationException("خروج گارانتی فقط از پذیرش گارانتی قابل ثبت است.");
            if (cmd.Type is TransactionType.Scrap or TransactionType.ScrapReturn)
                throw new InvalidOperationException("ضایعات و برگشت آن فقط از بخش ضایعات قابل ثبت است.");
            if (cmd.ChequeCharge is not null && cmd.Type != TransactionType.Sale)
                throw new InvalidOperationException("تاخیر تادیه چک فقط برای فاکتور فروش مجاز است.");
            if (cmd.PurchaseChequeInterest is not null && cmd.Type != TransactionType.Purchase)
                throw new InvalidOperationException("سود چک دستی فقط برای فاکتور خرید مجاز است.");
            if ((cmd.ChequeCharge is not null || trackShopCash) && cmd.Installments.Any(i => i.IsPaid))
                throw new InvalidOperationException("تسویه قسط هنگام ثبت اولیه فاکتور سوددار مجاز نیست؛ دریافت قسط جداگانه ثبت می‌شود.");
            if ((cmd.ChequeCharge is not null || trackShopCash) && cmd.Cheques.Any(c => c.IsCleared))
                throw new InvalidOperationException("وصول چک هنگام ثبت اولیه فاکتور مجاز نیست؛ وصول باید جداگانه ثبت شود.");
            if (cmd.Lines.Count == 0) throw new InvalidOperationException("حداقل یک سطر کالا وارد کنید.");
            if (cmd.Lines.Any(l => l.VatValue.HasValue && !OrderLineAmounts.IsValidVatValue(l.VatValue.Value)))
                throw new InvalidOperationException("ارزش افزوده هر سطر باید عددی غیرمنفی با حداکثر دو رقم اعشار باشد.");
            if (cmd.Lines.Any(l => l.Quantity <= 0)) throw new InvalidOperationException("مقدار هر سطر باید بزرگ‌تر از صفر باشد.");
            if (cmd.Lines.Any(l => l.Quantity != decimal.Round(l.Quantity, 2)))
                throw new InvalidOperationException("مقدار هر سطر حداکثر تا دو رقم اعشار قابل ثبت است.");
            if (cmd.WarehouseId == 0) throw new InvalidOperationException("انبار را انتخاب کنید.");
            if (cmd.PartyId == 0) throw new InvalidOperationException("طرف حساب را انتخاب کنید.");

            // Older clients do not send VAT on creation; a missing value means zero.
            foreach (var line in cmd.Lines) line.VatValue ??= 0;
            ValidateTaxedLinePrecision(cmd.Lines);
            var productIds = cmd.Lines.Select(l => l.ProductId).Distinct().ToList();
            var products = await _db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            await ValidateOrderReferencesAsync(cmd, productIds, products.Count);

            var date = cmd.Date == default ? DateTime.Now : cmd.Date;
            var settings = await GetSettingsAsync();

            // خدمات فقط در فروش مجاز است
            if (cmd.Type == TransactionType.Purchase)
            {
                var svc = cmd.Lines.FirstOrDefault(l => products.TryGetValue(l.ProductId, out var p) && p.IsService);
                if (svc is not null)
                {
                    var name = products.TryGetValue(svc.ProductId, out var pp) ? pp.Name : "";
                    throw new InvalidOperationException($"«{name}» از نوع خدمات است و در سند خرید قابل انتخاب نیست.");
                }
            }

            // کالای دارای انبار اختصاصی فقط در همان انبار قابل خرید/فروش است
            foreach (var l in cmd.Lines)
            {
                if (products.TryGetValue(l.ProductId, out var prod) &&
                    !prod.IsService && prod.WarehouseId is > 0 && prod.WarehouseId != cmd.WarehouseId)
                {
                    throw new InvalidOperationException($"کالای «{prod.Name}» مخصوص انبار دیگری است و در این انبار قابل ثبت نیست.");
                }
            }

            if (cmd.Type == TransactionType.Sale)
            {
                // Keep the warranty delivery's additional chronology restriction.
                if (cmd.IsWarrantyInvoice && !settings.AllowNegativeStock)
                {
                    var physicalIds = productIds.Where(id => !products[id].IsService).ToList();
                    if (physicalIds.Count > 0 && await _db.Transactions.AnyAsync(t => t.WarehouseId == cmd.WarehouseId && t.Date > date &&
                        t.Lines.Any(l => physicalIds.Contains(l.ProductId))))
                        throw new InvalidOperationException("برای کالای گارانتی گردش آینده ثبت شده است؛ پیش از خروج، ترتیب موجودی را بررسی کنید.");
                }
                await EnsureSaleStockAsync(cmd, date, products);
            }

            // معرف سند فروش: اگر از کلاینت نیامده باشد، خودکار از مشتری خوانده می‌شود (فاز ۹)
            int? saleReferrerId = null;
            if (cmd.Type == TransactionType.Sale)
            {
                if (cmd.ReferrerId is > 0) saleReferrerId = cmd.ReferrerId;
                else if (cmd.PartyId > 0)
                    saleReferrerId = await _db.Parties.Where(p => p.Id == cmd.PartyId)
                        .Select(p => p.ReferrerId).FirstOrDefaultAsync();
            }

            var shopPosting = (trackShopCash || cmd.ChequeCharge is not null) && (cmd.Type is TransactionType.Sale or TransactionType.Purchase);
            var linePolicy = cmd.Type == TransactionType.Purchase ? InvoiceLinePolicy.Purchase
                : shopPosting ? InvoiceLinePolicy.ShopSale : InvoiceLinePolicy.Legacy;
            if (shopPosting) await ValidateShopLineRulesAsync(cmd, products);
            var txn = new Db.Transaction
            {
                ShopCashLedgerEnabled = trackShopCash && cmd.ChequeCharge is null && (cmd.Type is TransactionType.Sale or TransactionType.Purchase),
                Number = await GenerateNumberAsync(cmd.Type),
                Type = cmd.Type,
                Date = date,
                Description = cmd.Description,
                WarehouseId = cmd.WarehouseId,
                PartyId = cmd.PartyId,
                ReferrerId = saleReferrerId,
                CreatedAt = DateTime.Now
            };
            await SnapshotReferrerRatesAsync(txn);
            // پورسانت دستی (توافقی) — اختیاری؛ اگر نیامده باشد سیستمی محاسبه می‌شود.
            ApplyManualCommission(txn, cmd);

            // در این مسیر، کل قابل پرداخت شامل سود محاسبه‌شده در سرور است؛
            // مبلغ چک‌ها را تغییر نمی‌دهیم و ثبت نهایی دوباره کنترل می‌شود.
            var goodsOnlyTotal = ShopInvoiceLineMath.Total(cmd.Lines, linePolicy);
            decimal? paymentTotal = null;
            if (cmd.ChequeCharge is { } chargeInput)
            {
                decimal income;
                try
                {
                    income = SaleChequeInitialCalculation.Calculate(chargeInput.CalculatorBaseAmount,
                        chargeInput.CalculatorRatePercent, chargeInput.CalculatorMonths);
                }
                catch (ArgumentOutOfRangeException)
                {
                    throw new InvalidOperationException("ورودی‌های ماشین‌حساب اولیه تاخیر تادیه چک معتبر نیست.");
                }
                if (income <= 0 || chargeInput.CalculatorBaseAmount > goodsOnlyTotal)
                    throw new InvalidOperationException("مبنای ماشین‌حساب یا سود اولیه معتبر نیست.");
                if (chargeInput.ConfirmedCreditDueDate?.Date != cmd.DueDate?.Date)
                    throw new InvalidOperationException("تأیید سررسید نسیه با اجزای پرداخت مطابقت ندارد.");
                paymentTotal = SaleChequeVoucherAmounts.Create(goodsOnlyTotal, 0, income).CustomerDebit;
            }

            // سود (هزینهٔ مالی) چک دستی در خرید: مبلغ از همان ورودی‌های ماشین‌حساب
            // دوباره در سرور محاسبه می‌شود، مبلغ فاکتور را بالا نمی‌برد و در ردیف
            // مستقل خودش ذخیره می‌شود تا گزارش خرید آن را جدا نشان دهد.
            var purchaseInterest = cmd.Type == TransactionType.Purchase
                ? PurchaseChequeInterestMath.Validate(cmd.PurchaseChequeInterest, goodsOnlyTotal)
                : 0m;

            // خرید: تعهد پرداخت به تأمین‌کننده «مبلغ کالا + سود چک» است، در حالی که
            // مبلغ خودِ فاکتور همچنان فقط مبلغ کالا می‌ماند.
            if (purchaseInterest > 0)
                paymentTotal = PurchaseChequeInterestMath.PayableTotal(goodsOnlyTotal, purchaseInterest);

            // پرداخت سند (خرید و فروش): نقدی / نسیه / چک / اقساط
            if (cmd.Type is TransactionType.Sale or TransactionType.Purchase)
                ApplyPayment(txn, cmd, paymentTotal ?? goodsOnlyTotal);
            if (purchaseInterest > 0)
            {
                // بیش از «مبلغ کالا + سود» دیگر سود نیست، مازاد پرداخت واقعی است.
                // اجزای واقعیِ ثبت‌شده بررسی می‌شوند، نه ورودی خام کاربر.
                var interestPayments = txn.CashAmount + txn.Cheques.Sum(c => c.Amount) + txn.Installments.Sum(i => i.Amount);
                PurchaseChequeInterestMath.EnsurePaymentsWithinPayable(goodsOnlyTotal, purchaseInterest, interestPayments);
            }

            foreach (var l in cmd.Lines)
            {
                var amounts = ShopInvoiceLineMath.Calculate(l, linePolicy);
                txn.Lines.Add(new Db.TransactionLine
                {
                    ProductId = l.ProductId, Quantity = l.Quantity, Price = l.Price,
                    DiscountPercent = amounts.DiscountPercent, DiscountAmount = amounts.DiscountAmount,
                    DiscountIsAmount = amounts.DiscountIsAmount, GrossAmount = amounts.Gross,
                    VatValue = amounts.VatValue, VatAmount = amounts.VatAmount,
                    // Charged stock returns must restore the warehouse valuation, never a caller's goods price.
                    // Internal repair/warranty lines (no cheque charge) retain their own documented costs.
                    UnitCostSnapshot = cmd.ChequeCharge is null || products[l.ProductId].IsService ? l.UnitCostSnapshot : null,
                    Description = l.SourceDescription
                });
                txn.Amount += amounts.Total;
            }

            _db.Transactions.Add(txn);
            await _db.SaveChangesAsync();  // ابتدا سند ذخیره می‌شود تا در بازمحاسبه دیده شود

            foreach (var pid in productIds)
            {
                // Warranty labor is a service, not inventory consumption. Preserve
                // the established ordinary-invoice path while avoiding synthetic
                // negative stock for these new warranty-priced service rows.
                if (cmd.IsWarrantyInvoice && products[pid].IsService) continue;
                await RecalcStockAsync(cmd.WarehouseId, pid);
            }

            await _db.SaveChangesAsync();

            // کنترل نهایی: با احتساب همه اسناد (حتی اسناد آینده) موجودی منفی نشود
            await EnsureNoNegativeStockAsync(productIds.Select(pid => (cmd.WarehouseId, pid)));

            if (txn.ShopCashLedgerEnabled)
                await ShopOrderCashLedger.RecordInitialAsync(_db, txn, user);
            if (purchaseInterest > 0)
                await PurchaseChequeInterestRegistration.RegisterAsync(_db, txn.Id,
                    new PurchaseChequeInterestRegistrationInput(cmd.PurchaseChequeInterest!.CalculatorBaseAmount,
                        cmd.PurchaseChequeInterest.CalculatorRatePercent, cmd.PurchaseChequeInterest.CalculatorMonths),
                    user);
            if (cmd.ChequeCharge is { } registration)
            {
                await FreezeChargedSaleCostsAsync(txn, products, settings.CostingMethod);
                await SaleChequeChargeRegistration.RegisterAsync(_db, txn.Id,
                    new SaleChequeChargeRegistrationInput(registration.CalculatorBaseAmount, registration.CalculatorRatePercent,
                        registration.CalculatorMonths, registration.AdjustmentRatePercent, registration.AdjustmentPeriodDays,
                        registration.ConfirmedCreditDueDate), user);
            }
            else if (txn.Type == TransactionType.Sale && !IsOpeningDocument(txn.Description) &&
                txn.Lines.Any(l => !products[l.ProductId].IsService && !l.UnitCostSnapshot.HasValue))
            {
                // A later return restores the cost of THIS sale, not a later catalogue price or costing method.
                // The existing method leaves mixed-ledger costs unknown rather than inventing them.
                await FreezeChargedSaleCostsAsync(txn, products, settings.CostingMethod);
            }
            if (txn.Type == TransactionType.Sale)
                await ShopMinimumProfitGuard.ValidateAsync(_db, txn, products);
            if (trackShopCash && txn.Type == TransactionType.Purchase)
                await ShopPricingService.RecordPurchasePricesAsync(_db, txn, cmd, user);
            // «قیمت دلاری» کالا از همین فاکتور خرید ساخته می‌شود (فرم اطلاعات پایه دیگر آن را نمی‌فرستد).
            await ShopPricingService.SyncDollarPricesAsync(_db, txn, cmd);
            var savedOrder = await GetOrderAsync(txn.Id) ?? throw new InvalidOperationException();
            // پورسانتی که سود سند را منفی کند ثبت نمی‌شود.
            EnsureCommissionWithinProfit(savedOrder);
            // قفل پورسانت در لحظهٔ ثبت: نرخ و سود همین سند، دیگر با تغییر بهای تمام‌شده جابه‌جا نمی‌شود.
            if (txn.Type == TransactionType.Sale)
                await ShopCommissionLedger.SyncAccrualAsync(_db, savedOrder, user);
            // فاز ۱ مؤدیان: فقط صف‌کردن داخل همان تراکنش — ارسال واقعی فاز ۳ است.
            await Inventory.Api.Services.Moadian.MoadianShopOutbox.EnqueueForSaleAsync(_db, txn, user);
            if (ownsTransaction) await ownedTransaction!.CommitAsync();
            return savedOrder;
        }
        catch
        {
            if (ownsTransaction)
            {
                try { if (_db.Database.CurrentTransaction is not null) await ownedTransaction!.RollbackAsync(); } catch { }
                _db.ChangeTracker.Clear();
            }
            throw;
        }
    }

    public async Task<Order?> GetOrderAsync(int id)
    {
        var t = await _db.Transactions.Include(x => x.Lines)
            .Include(x => x.Cheques).Include(x => x.Installments)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (t is null) return null;
        // جزئیات سند: تصویر امضای تحویل (برای نمایش و چاپ فیش تحویل) لازم است.
        return await ToOrderDtoAsync(t, includeDeliverySignature: true);
    }

    // ============ تحویل فاکتور به مشتری ============

    /// <summary>
    /// ثبت تحویل فاکتور فروش به مشتری همراه امضای الکترونیکی. سند باید فروش باشد،
    /// ابطال‌نشده باشد و قبلاً تحویل داده نشده باشد؛ امضا الزامی است و تصویرش
    /// (PNG/JPEG data-url) اعتبارسنجی می‌شود.
    /// </summary>
    public async Task<Order> DeliverOrderAsync(int id, OrderDeliveryCommand cmd, string? user = null)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        if (cmd.Signature is null || string.IsNullOrWhiteSpace(cmd.Signature.DataUrl))
            throw new InvalidOperationException("برای تحویل فاکتور، امضای الکترونیکی مشتری الزامی است.");
        ValidateDeliverySignatureDataUrl(cmd.Signature.DataUrl);

        await using var trx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var t = await _db.Transactions.Include(x => x.Lines).Include(x => x.Cheques).Include(x => x.Installments)
            .FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new InvalidOperationException("سند یافت نشد.");
        if (t.Type != TransactionType.Sale)
            throw new InvalidOperationException("تحویل فقط برای فاکتور فروش ثبت می‌شود؛ سند خرید و برگشت خارج از این قابلیت هستند.");
        var isCancelled = await _db.SaleChequeCancellations.IgnoreQueryFilters().AnyAsync(c => c.SaleTransactionId == t.Id);
        if (isCancelled)
            throw new InvalidOperationException("فاکتور ابطال‌شده تحویل داده نمی‌شود.");
        if (t.Delivered)
            throw new InvalidOperationException("این فاکتور قبلاً تحویل داده شده است.");

        var partyName = t.PartyId.HasValue
            ? await _db.Parties.AsNoTracking().Where(p => p.Id == t.PartyId && p.CompanyId == t.CompanyId)
                .Select(p => p.Name).FirstOrDefaultAsync()
            : null;
        var signerName = string.IsNullOrWhiteSpace(cmd.Signature.SignerName) ? partyName : cmd.Signature.SignerName.Trim();

        t.Delivered = true;
        t.DeliveredAt = DateTime.Now;
        t.DeliveryReceiverName = string.IsNullOrWhiteSpace(cmd.ReceiverName) ? signerName : cmd.ReceiverName.Trim();
        t.DeliveryNote = string.IsNullOrWhiteSpace(cmd.Note) ? null : cmd.Note.Trim();
        t.DeliverySignatureDataUrl = cmd.Signature.DataUrl;
        t.DeliverySignatureSignerName = signerName ?? "مشتری";
        t.DeliverySignatureDeviceSummary = BuildDeliverySignatureSummary(t, partyName);
        t.DeliverySignatureSignedAt = DateTime.Now;
        await _db.SaveChangesAsync();
        await trx.CommitAsync();

        return await GetOrderAsync(t.Id) ?? throw new InvalidOperationException("سند تحویل‌شده یافت نشد.");
    }

    /// <summary>snapshot اطلاعات تحویل در لحظهٔ امضا؛ برای اثبات و بدون وابستگی به تغییرات بعدی.</summary>
    private static string BuildDeliverySignatureSummary(Db.Transaction t, string? partyName) =>
        $"فاکتور {t.Number} — مبلغ {t.Amount:0} ریال — طرف حساب: {partyName ?? "—"}";

    private static void ValidateDeliverySignatureDataUrl(string dataUrl)
    {
        var isPng = dataUrl.StartsWith("data:image/png;base64,", StringComparison.OrdinalIgnoreCase);
        var isJpeg = dataUrl.StartsWith("data:image/jpeg;base64,", StringComparison.OrdinalIgnoreCase);
        if (!isPng && !isJpeg)
            throw new InvalidOperationException("فرمت امضا نامعتبر است؛ تصویر PNG یا JPEG لازم است.");
        if (dataUrl.Length > 2_000_000)
            throw new InvalidOperationException("حجم تصویر امضا بیش از حد مجاز است.");
    }

    // ============ ویرایش مانده‌های اول دوره (ماژول افتتاح حساب) ============

    /// <summary>
    /// وضعیت ویرایش یک سند افتتاحیه. تصمیم «آزاد / غیرفعال» از قاعدهٔ مشترک
    /// <see cref="OpeningBalanceEdit"/> گرفته می‌شود تا کلاینت و سرور یکسان باشند.
    /// </summary>
    public async Task<OpeningBalanceEditState> GetOpeningBalanceEditStateAsync(int id)
    {
        var state = await ReadOpeningBalanceEditStateAsync(id);
        return new OpeningBalanceEditState
        {
            CanEdit = OpeningBalanceEdit.CanEdit(state.Settlement),
            BlockedReason = state.Settlement.BlockedReason,
            IsCancelled = state.Settlement.IsCancelled,
            HasSettlementHistory = !state.Settlement.IsUntouched,
            // ماهیت مانده و نوع چک هرگز از مسیر ویرایش تغییر نمی‌کند.
            NatureLocked = true,
            // حذف کامل با همان شرط ویرایش باز است؛ دلیلش جدا از دلیل ویرایش گفته می‌شود.
            CanDelete = OpeningBalanceEdit.CanDelete(state.Settlement),
            DeleteBlockedReason = OpeningBalanceEdit.DeleteBlockedReason(state.Settlement)
        };
    }

    private sealed record OpeningEditState(
        Db.Transaction Transaction, OpeningBalanceSection Section, OpeningBalanceEdit.SettlementState Settlement);

    private async Task<OpeningEditState> ReadOpeningBalanceEditStateAsync(int id)
    {
        var txn = await _db.Transactions.Include(t => t.Lines).Include(t => t.Cheques)
            .Include(t => t.Installments).AsSplitQuery().FirstOrDefaultAsync(t => t.Id == id)
            ?? throw new InvalidOperationException("سند افتتاحیه یافت نشد.");
        var section = await ClassifyOpeningSectionAsync(txn);
        if (section == OpeningBalanceSection.None)
            throw new InvalidOperationException("این سند یک مانده اول دوره نیست و از این مسیر ویرایش نمی‌شود.");
        var settlement = await ReadSettlementStateAsync(txn, section);
        return new OpeningEditState(txn, section, settlement);
    }

    /// <summary>بخش ماژول افتتاحیه که این سند در آن دیده می‌شود.</summary>
    private async Task<OpeningBalanceSection> ClassifyOpeningSectionAsync(Db.Transaction txn)
    {
        var productIds = txn.Lines.Select(l => l.ProductId).Distinct().ToList();
        var hasOpeningProductLine = productIds.Count > 0 && await _db.Products.AnyAsync(p =>
            productIds.Contains(p.Id) &&
            (p.Code == OpeningBalanceEdit.ServiceProductCode || p.Code == OpeningBalanceEdit.GoodsProductCode));
        return OpeningBalanceEdit.SectionOf(txn.Description, txn.PaymentMethod, hasOpeningProductLine);
    }

    /// <summary>
    /// گردш مالی ثبت‌شده روی سند افتتاحیه. هر جزء با همان جدولی سنجیده می‌شود که
    /// گردش را می‌نویسد؛ پس دکمهٔ ویرایش بی‌دلیل باز نمی‌ماند و سابقه هم دستکاری نمی‌شود.
    /// </summary>
    private async Task<OpeningBalanceEdit.SettlementState> ReadSettlementStateAsync(
        Db.Transaction txn, OpeningBalanceSection section)
    {
        var hasCashHistory = await _db.ShopOrderCashEntries.IgnoreQueryFilters()
            .AnyAsync(e => e.TransactionId == txn.Id);
        var hasCreditReceipts = await _db.ShopOrderCreditReceipts.IgnoreQueryFilters()
            .AnyAsync(r => r.TransactionId == txn.Id);
        var hasChequeHistory = txn.Cheques.Any(c => c.IsCleared || c.Status != ChequeStatus.InHand) ||
            await _db.SaleChequeReceipts.IgnoreQueryFilters().AnyAsync(r => r.TransactionId == txn.Id) ||
            await _db.ShopExpenseCheques.IgnoreQueryFilters().AnyAsync(c => c.SourceTransactionId == txn.Id);
        var hasInstallmentHistory = txn.Installments.Any(i => i.IsPaid) ||
            await _db.SaleChequeInstallmentReceipts.IgnoreQueryFilters().AnyAsync(r => r.TransactionId == txn.Id);
        // سند ابطال‌شده دیگر «افتتاحیه» نیست؛ سند معکوس آن سابقه را نگه می‌دارد.
        var isCancelled = await _db.SaleChequeCancellations.IgnoreQueryFilters()
            .AnyAsync(c => c.SaleTransactionId == txn.Id);
        return OpeningBalanceEdit.State(isCancelled, txn.Description,
            hasCashHistory, hasCreditReceipts, hasChequeHistory, hasInstallmentHistory);
    }

    /// <summary>
    /// ویرایش سند افتتاحیه در همان سند. شناسه حفظ می‌شود تا شمارهٔ سند، تاریخچه و
    /// ارجاع‌های گزارش‌ها ثابت بمانند. اگر سند گردش تسویه/وصول/پرداخت داشته باشد،
    /// ویرایش با همان علتی که دکمهٔ فرم غیرفعال است رد می‌شود.
    /// </summary>
    public async Task<Order> UpdateOpeningBalanceAsync(int id, OpeningBalanceEditCommand cmd, string? user = null)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        await using var trx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var state = await ReadOpeningBalanceEditStateAsync(id);
            var blocked = OpeningBalanceEdit.BlockedReason(state.Settlement);
            if (blocked is not null) throw new InvalidOperationException(blocked);
            var txn = state.Transaction;
            // Opening sales represent monetary balances (service lines). A description that
            // looks like an opening must not route a goods sale around the invoice stock check.
            if (txn.Type == TransactionType.Sale && (state.Section == OpeningBalanceSection.Stock ||
                await _db.TransactionLines.Where(l => l.TransactionId == txn.Id)
                    .AnyAsync(l => !_db.Products.Any(p => p.Id == l.ProductId && p.IsService))))
                throw new InvalidOperationException("ویرایش فروش کالا فقط از فرم فاکتور فروش و با کنترل موجودی تاریخ فاکتور مجاز است.");
            if (cmd.Date == default) throw new InvalidOperationException("تاریخ سند افتتاحیه را وارد کنید.");
            if (cmd.Date.Date == DateTime.MaxValue.Date) throw new InvalidOperationException("تاریخ سند افتتاحیه معتبر نیست.");
            if ((cmd.Description ?? "").Trim().Length > 400)
                throw new InvalidOperationException("شرح سند افتتاحیه حداکثر ۴۰۰ نویسه است.");
            // گردش نقدی فعلی پیش از هر تغییری تأیید و نگه داشته می‌شود؛ اگر بعد از
            // ویرایش بررسی شود، مبلغ جدید با ردیف قدیمی نمی‌خواند و بی‌دلیل خطا می‌دهد.
            var previousCash = txn.ShopCashLedgerEnabled
                ? await ShopOrderCashLedger.VerifyCurrentAsync(_db, txn) : null;
            // طرف حساب فقط وقتی عوض می‌شود که گردش تسویه‌ای وجود نداشته باشد؛ همین
            // شرط بالاتر بررسی شد، پس تغییر طرف حساب سابقهٔ کسی را دست‌نخورده می‌گذارد.
            if (cmd.PartyId is > 0)
            {
                var party = await _db.Parties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == cmd.PartyId)
                    ?? throw new InvalidOperationException("طرف حساب متعلق به شرکت جاری نیست یا یافت نشد.");
                var requiredType = txn.Type == TransactionType.Sale ? PartyType.Customer : PartyType.Supplier;
                if (state.Section != OpeningBalanceSection.Stock && party.Type != requiredType)
                    throw new InvalidOperationException(requiredType == PartyType.Customer
                        ? "برای سند طلب، طرف حساب باید مشتری باشد."
                        : "برای سند بدهی، طرف حساب باید تأمین‌کننده باشد.");
                txn.PartyId = party.Id;
            }

            List<(int Wh, int Pid)> stockPairs;
            switch (state.Section)
            {
                case OpeningBalanceSection.Party:
                    ApplyOpeningPartyEdit(txn, cmd);
                    stockPairs = new();
                    break;
                case OpeningBalanceSection.Installment:
                    ApplyOpeningInstallmentEdit(txn, cmd);
                    stockPairs = new();
                    break;
                case OpeningBalanceSection.Stock:
                    stockPairs = await ApplyOpeningStockEditAsync(txn, cmd);
                    break;
                case OpeningBalanceSection.Cheque:
                    throw new InvalidOperationException("ویرایش چک اول دوره از مسیر دفتر چک انجام می‌شود.");
                default:
                    throw new InvalidOperationException("این سند یک مانده اول دوره نیست و از این مسیر ویرایش نمی‌شود.");
            }

            txn.Date = cmd.Date.Date;
            txn.Description = cmd.Description is null ? txn.Description : cmd.Description;
            await _db.SaveChangesAsync();
            // فقط موجودی اولیه جفت (انبار، کالا) را جابه‌جا می‌کند؛ مانده‌های پولی سطر
            // خدماتی دارند و بازمحاسبهٔ انبار لازم ندارند.
            if (stockPairs.Count > 0)
            {
                foreach (var (wh, pid) in stockPairs.Distinct().ToList())
                    await RecalcStockAsync(wh, pid);
                await _db.SaveChangesAsync();
                await EnsureNoNegativeStockAsync(stockPairs);
            }

            // گردش نقدی موجودی اولیه (بهای تمام‌شده) با مبلغ جدید هم‌گام می‌شود؛
            // در غیر این صورت دفتر نقدی با سند ناسازگار می‌ماند.
            if (txn.ShopCashLedgerEnabled && OpeningBalanceEdit.IsOpeningStock(txn.Description))
            {
                await ShopOrderCashLedger.SyncAfterEditAsync(_db, txn, previousCash, user);
                await _db.SaveChangesAsync();
            }

            var saved = await GetOrderAsync(txn.Id) ?? throw new InvalidOperationException("سند افتتاحیه یافت نشد.");
            await trx.CommitAsync();
            return saved;
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await trx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// حذف کامل یک ردیف ماندهٔ اول دوره (هر سه بخش سندی: طرف حساب، اقساط، موجودی کالا).
    /// فقط سندی که هیچ گردش تسویه/دریافت/وصول/قسط ندارد حذف می‌شود؛ چون در آن حالت هیچ
    /// سابقهٔ مالی به سند ارجاع نمی‌دهد و حذف، دفتر دیگران را دگرگون نمی‌کند.
    ///
    /// ترتیب کار: تأیید تراز نقدی، معکوس‌کردن ردیف نقدی، حذف سند، بازمحاسبهٔ کاردکس
    /// همان (انبار، کالا)های سند و در پایان کنترل موجودی منفی. همه در یک تراکنش
    /// <c>Serializable</c>؛ هر خطا کل عملیات را برمی‌گرداند.
    /// </summary>
    public async Task DeleteOpeningBalanceAsync(int id, string? user = null)
    {
        await using var trx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var state = await ReadOpeningBalanceEditStateAsync(id);
            var blocked = OpeningBalanceEdit.DeleteBlockedReason(state.Settlement);
            if (blocked is not null) throw new InvalidOperationException(blocked);
            var txn = state.Transaction;
            if (state.Section == OpeningBalanceSection.Cheque)
                throw new InvalidOperationException("چک اول دوره از مسیر دفتر چک حذف می‌شود، نه از سند افتتاحیه.");

            // گردش نقدی موجودی اولیه (بهای تمام‌شده) پیش از حذف معکوس می‌شود تا دفتر
            // نقدی و صورت‌حساب طرف حساب با سند حذف‌شده ناسازگار نمانند.
            var previousCash = txn.ShopCashLedgerEnabled
                ? await ShopOrderCashLedger.VerifyCurrentAsync(_db, txn) : null;

            var productIds = txn.Lines.Select(l => l.ProductId).Distinct().ToList();
            var warehouseId = txn.WarehouseId;

            await ShopOrderCashLedger.ReverseForDeleteAsync(_db, txn, previousCash, user);
            _db.Transactions.Remove(txn);
            // ابتدا حذف اعمال می‌شود تا کاردکس سند حذف‌شده را دوباره حساب نکند.
            await _db.SaveChangesAsync();

            if (state.Section == OpeningBalanceSection.Stock)
            {
                foreach (var pid in productIds)
                    await RecalcStockAsync(warehouseId, pid);
                await _db.SaveChangesAsync();
                await EnsureNoNegativeStockAsync(productIds.Select(pid => (warehouseId, pid)));
            }

            await trx.CommitAsync();
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await trx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>ویرایش ماندهٔ طرف حساب: مبلغ، تاریخ سند، سررسید نسیه و شرح.</summary>
    private static void ApplyOpeningPartyEdit(Db.Transaction txn, OpeningBalanceEditCommand cmd)
    {
        if (cmd.Amount <= 0) throw new InvalidOperationException("مبلغ افتتاح حساب باید بزرگ‌تر از صفر باشد.");
        if (!ShopInvoiceAmounts.IsWholePrice(cmd.Amount))
            throw new InvalidOperationException("مبلغ افتتاح حساب باید عددی غیرمنفی و بدون اعشار، به ریال صحیح باشد.");
        var line = txn.Lines.OrderBy(l => l.Id).FirstOrDefault()
            ?? throw new InvalidOperationException("سند افتتاحیه سطر کالا ندارد و قابل ویرایش نیست.");
        if (txn.Lines.Count != 1)
            throw new InvalidOperationException("سند افتتاحیه بیش از یک سطر دارد و از این مسیر ویرایش نمی‌شود.");
        // مبلغ سند همان «تعداد × قیمت» است؛ سطر افتتاحیه یک واحد است تا مبلغ سطر
        // دقیقاً با مبلغ سند یکی بماند.
        line.Quantity = 1m;
        var gross = ShopInvoiceAmounts.Gross(line.Quantity, cmd.Amount);
        line.Price = cmd.Amount;
        line.GrossAmount = gross;
        line.DiscountPercent = 0m;
        line.DiscountAmount = 0m;
        line.DiscountIsAmount = false;
        line.VatValue = 0m;
        line.VatAmount = 0m;
        txn.Amount = gross;
        // سند افتتاحیه نسیه است: تمام مبلغ سند بدهی/طلب باقی می‌ماند.
        txn.PaymentMethod = PaymentMethod.Credit;
        txn.CashAmount = 0m;
        txn.CashType = null;
        txn.CashTrackingNumber = null;
        txn.TrsAccountId = null;
        txn.SettledAmount = 0m;
        var due = (cmd.DueDate ?? cmd.Date.Date.AddMonths(1)).Date;
        if (due < cmd.Date.Date)
            throw new InvalidOperationException("سررسید نسیه نمی‌تواند پیش از تاریخ سند افتتاحیه باشد.");
        txn.DueDate = due;
    }

    /// <summary>
    /// ویرایش دفترچهٔ اقساط: مبلغ کل، تعداد، فاصله و سررسید اولین قسط. اقساط تازه
    /// با شناسهٔ جدید ساخته می‌شوند و قسط پرداخت‌نشدهٔ قبلی حذف می‌شود؛ شرط «هیچ قسط
    /// پرداخت‌شده‌ای نیست» بالاتر بررسی شده است.
    /// </summary>
    private void ApplyOpeningInstallmentEdit(Db.Transaction txn, OpeningBalanceEditCommand cmd)
    {
        if (cmd.Amount <= 0) throw new InvalidOperationException("مبلغ بدهی اقساطی باید بزرگ‌تر از صفر باشد.");
        if (txn.Type == TransactionType.Purchase && !ShopInvoiceAmounts.IsWholePrice(cmd.Amount))
            throw new InvalidOperationException("مبلغ بدهی اقساطی خرید باید به ریال صحیح باشد.");
        if (cmd.InstallmentCount < 1 || cmd.InstallmentCount > RoundedInstallmentDistribution.MaximumCount)
            throw new InvalidOperationException("تعداد اقساط باید بین ۱ و ۶۰ باشد.");
        if (cmd.IntervalMonths is < 1 or > 12)
            throw new InvalidOperationException("فاصلهٔ زمانی اقساط باید بین ۱ و ۱۲ ماه باشد.");
        if (txn.Installments.Count == 0)
            throw new InvalidOperationException("این سند قسطی ندارد و از این مسیر ویرایش نمی‌شود.");
        var line = txn.Lines.OrderBy(l => l.Id).FirstOrDefault()
            ?? throw new InvalidOperationException("سند اقساط سطر کالا ندارد و قابل ویرایش نیست.");
        if (txn.Lines.Count != 1)
            throw new InvalidOperationException("سند اقساط بیش از یک سطر دارد و از این مسیر ویرایش نمی‌شود.");

        var start = (cmd.FirstDueDate ?? txn.Installments.OrderBy(i => i.DueDate).First().DueDate).Date;
        if (start < cmd.Date.Date)
            throw new InvalidOperationException("سررسید اولین قسط نمی‌تواند پیش از تاریخ سند افتتاحیه باشد.");
        var amounts = OpeningBalanceEdit.SplitInstallments(cmd.Amount, cmd.InstallmentCount);
        if (amounts.Any(a => a <= 0m))
            throw new InvalidOperationException("مبلغ برای ساخت این تعداد قسط مثبت کافی نیست.");

        // ردیف‌های قبلی به‌عنوان «تاریخچه» نمی‌مانند: سند همان سند است و فقط تعداد و
        // مبالغ اقساط بازچینی می‌شود. برای همین اقساط قدیمی حذف و اقساط تازه ساخته می‌شوند.
        _db.Installments.RemoveRange(txn.Installments.ToList());
        txn.Installments.Clear();
        for (var i = 0; i < amounts.Length; i++)
        {
            txn.Installments.Add(new Db.InstallmentLine
            {
                CompanyId = txn.CompanyId,
                No = i + 1,
                Amount = amounts[i],
                DueDate = start.AddMonths(i * cmd.IntervalMonths),
                IsPaid = false,
                CreatedAt = DateTime.Now
            });
        }

        line.Quantity = 1m;
        var gross = ShopInvoiceAmounts.Gross(line.Quantity, cmd.Amount);
        line.Price = cmd.Amount;
        line.GrossAmount = gross;
        line.DiscountPercent = 0m;
        line.DiscountAmount = 0m;
        line.DiscountIsAmount = false;
        line.VatValue = 0m;
        line.VatAmount = 0m;
        txn.Amount = gross;
        txn.PaymentMethod = PaymentMethod.Installment;
        txn.CashAmount = 0m;
        txn.CashType = null;
        txn.CashTrackingNumber = null;
        txn.TrsAccountId = null;
        txn.SettledAmount = 0m;
        // Include: سررسید سند همان آخرین قسط است (سند اقساطی نسیه‌ای ندارد).
        txn.DueDate = start.AddMonths((amounts.Length - 1) * cmd.IntervalMonths).Date;
    }

    /// <summary>
    /// ویرایش موجودی اولیه: کالا، انبار، تعداد، بهای تمام‌شده و تاریخ. جفت‌های
    /// (انبار، کالا) که موجودی‌شان باید بازمحاسبه شود برگردانده می‌شوند.
    /// </summary>
    private async Task<List<(int Wh, int Pid)>> ApplyOpeningStockEditAsync(
        Db.Transaction txn, OpeningBalanceEditCommand cmd)
    {
        if (cmd.Quantity <= 0) throw new InvalidOperationException("تعداد کالا باید بزرگ‌تر از صفر باشد.");
        if (cmd.Quantity != decimal.Round(cmd.Quantity, 2))
            throw new InvalidOperationException("مقدار کالا حداکثر دو رقم اعشار دارد.");
        if (cmd.Amount < 0) throw new InvalidOperationException("بهای تمام‌شده واحد نمی‌تواند منفی باشد.");
        if (!ShopInvoiceAmounts.IsWholePrice(cmd.Amount))
            throw new InvalidOperationException("بهای واحد باید عددی غیرمنفی و بدون اعشار، به ریال صحیح باشد.");
        if (cmd.WarehouseId <= 0) throw new InvalidOperationException("انبار را انتخاب کنید.");
        if (cmd.ProductId <= 0) throw new InvalidOperationException("کالا را انتخاب کنید.");
        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == cmd.WarehouseId)
            ?? throw new InvalidOperationException("انبار متعلق به شرکت جاری نیست یا یافت نشد.");
        var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == cmd.ProductId)
            ?? throw new InvalidOperationException("کالا متعلق به شرکت جاری نیست یا یافت نشد.");
        if (product.IsService) throw new InvalidOperationException("موجودی اولیه فقط برای کالا ثبت می‌شود.");
        if (product.WarehouseId is > 0 && product.WarehouseId != cmd.WarehouseId)
            throw new InvalidOperationException($"کالای «{product.Name}» مخصوص انبار دیگری است و در این انبار قابل ثبت نیست.");
        var rules = await ResolveUnitRulesAsync(new[] { product });
        var allows = UnitRule(product, rules);
        if (!allows.HasValue)
            throw new InvalidOperationException($"نوع مقدار واحد «{product.Unit}» برای «{product.Name}» مشخص نیست؛ آن را در واحدهای شمارش تعیین کنید.");
        if (!allows.Value && !ShopQuantityRules.IsWhole(cmd.Quantity))
            throw new InvalidOperationException($"مقدار «{product.Name}» با واحد «{product.Unit}» باید عدد صحیح باشد.");
        if (txn.Lines.Count != 1)
            throw new InvalidOperationException("سند موجودی اولیه بیش از یک سطر دارد و از این مسیر ویرایش نمی‌شود.");
        var line = txn.Lines.OrderBy(l => l.Id).First();
        var oldWarehouse = txn.WarehouseId;
        var oldProduct = line.ProductId;

        txn.WarehouseId = warehouse.Id;
        // طرف حساب سند موجودی، فقط برای سازگاری دفتر نقدی نگه داشته می‌شود؛ اگر فرم
        // آن را نفرستد، مقدار قبلی دست‌نخورده می‌ماند.
        if (cmd.PartyId is > 0) txn.PartyId = cmd.PartyId;
        line.ProductId = product.Id;
        line.Quantity = cmd.Quantity;
        line.Price = cmd.Amount;
        line.GrossAmount = ShopInvoiceAmounts.Gross(cmd.Quantity, cmd.Amount);
        line.DiscountPercent = 0m;
        line.DiscountAmount = 0m;
        line.DiscountIsAmount = false;
        line.VatValue = 0m;
        line.VatAmount = 0m;
        txn.Amount = line.GrossAmount ?? 0m;
        txn.PaymentMethod = PaymentMethod.Cash;
        txn.DueDate = null;
        // جزء نقدی موجودی اولیه همان بهای تمام‌شدهٔ کالاست و کامل تسویه‌شده می‌ماند.
        txn.CashAmount = txn.Amount;
        txn.SettledAmount = txn.CashAmount;
        return new List<(int Wh, int Pid)> { (oldWarehouse, oldProduct), (txn.WarehouseId, line.ProductId) };
    }

    public async Task<PagedResult<Order>> GetOrdersAsync(TransactionType type, DateTime? from, DateTime? to, int? partyId, int? warehouseId, int page, int pageSize, bool? hasChequeIncome = null, bool openingOnly = false)
    {
        DateRangeFilter.EnsureValid(from, to);
        // The opening wizard uses a lean batched projection below; eager-loading
        // all three collections here causes row multiplication and unnecessary
        // materialization on large histories. Keep Includes only for regular orders.
        IQueryable<Db.Transaction> q = _db.Transactions.Where(t => t.Type == type);
        if (from.HasValue) q = q.Where(t => t.Date >= from.Value.Date);
        if (to.HasValue) q = q.Where(t => t.Date < to.Value.Date.AddDays(1));
        if (partyId.HasValue) q = q.Where(t => t.PartyId == partyId.Value);
        if (warehouseId.HasValue) q = q.Where(t => t.WarehouseId == warehouseId.Value);
        if (hasChequeIncome.HasValue)
            q = q.Where(t => _db.SaleChequeCharges.Any(c => c.TransactionId == t.Id && c.Amount > 0) == hasChequeIncome.Value);

        // Filter before paging: ordinary invoices must not hide older opening entries.
        if (openingOnly)
            q = q.Where(t => (t.Description != null &&
                    (t.Description.StartsWith("[OPENING:") || t.Description.Contains("افتتاح") ||
                     t.Description == "مانده اقساط بدهی باز اول دوره" ||
                     t.Description == "موجودی اولیه اول دوره انبار")) ||
                t.Lines.Any(l => _db.Products.Any(p => p.Id == l.ProductId &&
                    (p.Code == "OPN-SVC" || p.Code == "OPN-GDS"))));
        else
            // اسناد افتتاحیه ([OPENING:...]، شرح‌های قدیمی یا دو کالای ساختگی OPN-SVC/OPN-GDS)
            // ماندهٔ اول دوره‌اند نه فاکتور واقعی خرید/فروش؛ از فهرست عادی کنار گذاشته می‌شوند
            // تا ارقام خرید/فروش تورم ندهند و به‌عنوان «فروش با سود» نمایش داده نشوند.
            // قاعده همان OpeningBalanceEdit.StrictSectionOf است: فاکتور عادی که فقط واژهٔ
            // «افتتاح» در شرحش آمده، همچنان در فهرست می‌ماند.
            q = q.Where(t => !((t.Description != null &&
                    (t.Description.StartsWith("[OPENING:") ||
                     t.Description == "مانده اقساط بدهی باز اول دوره" ||
                     t.Description == "موجودی اولیه اول دوره انبار")) ||
                t.Lines.Any(l => _db.Products.Any(p => p.Id == l.ProductId &&
                    (p.Code == "OPN-SVC" || p.Code == "OPN-GDS")))));

        var total = await q.CountAsync();
        // The opening wizard needs a summary, not full invoice costing, returns,
        // commissions and pricing. ToOrderDtoAsync performs many DB reads per row;
        // on a large history that makes opening the wizard take minutes.
        if (openingOnly)
            return await GetOpeningOrderSummariesAsync(q, total, page, pageSize);

        var pageItems = await q.Include(x => x.Lines).Include(x => x.Cheques).Include(x => x.Installments)
                               .OrderByDescending(t => t.Date).ThenByDescending(t => t.Id)
                               .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

        var saleIds = pageItems.Where(t => t.Type == TransactionType.Sale).Select(t => t.Id).ToList();
        var chargeBySale = await _db.SaleChequeCharges.AsNoTracking().Where(c => saleIds.Contains(c.TransactionId))
            .ToDictionaryAsync(c => c.TransactionId, c => c.Amount);
        var items = new List<Order>();
        // فهرست اسناد به تصویر امضا نیاز ندارد؛ فقط پرچم تحویل و زمانش را نشان می‌دهد.
        foreach (var t in pageItems) items.Add(await ToOrderDtoAsync(t, chargeBySale.GetValueOrDefault(t.Id), includeDeliverySignature: false));

        return new PagedResult<Order> { Items = items, TotalCount = total };
    }

    /// <summary>Only fields displayed by the opening wizard; batched children instead of per-document queries.</summary>
    private async Task<PagedResult<Order>> GetOpeningOrderSummariesAsync(
        IQueryable<Db.Transaction> query, int total, int page, int pageSize)
    {
        var orders = await query.AsNoTracking()
            .OrderByDescending(t => t.Date).ThenByDescending(t => t.Id)
            .Skip(Paging.Offset(page, pageSize)).Take(pageSize)
            .Select(t => new Order
            {
                Id = t.Id, Type = t.Type, Number = t.Number, Date = t.Date,
                Description = t.Description ?? "", TotalAmount = t.Amount,
                PartyId = t.PartyId ?? 0, WarehouseId = t.WarehouseId,
                PartyName = _db.Parties.Where(p => p.Id == t.PartyId).Select(p => p.Name).FirstOrDefault(),
                WarehouseName = _db.Warehouses.Where(w => w.Id == t.WarehouseId).Select(w => w.Name).FirstOrDefault(),
                PaymentMethod = t.PaymentMethod, DueDate = t.DueDate,
                CashAmount = t.CashAmount, SettledAmount = t.SettledAmount,
                ShopCashLedgerEnabled = t.ShopCashLedgerEnabled,
                IsCancelled = _db.SaleChequeCancellations.Any(c => c.SaleTransactionId == t.Id),
                // رکورد افتتاحیه خارج از چرخهٔ تحویل است؛ ستون تحویل را از دیتابیس می‌خوانیم
                // تا مقادیر پیش‌فرض DTO (که برای اسناد عادی «تحویل‌شده» است) روی آن نیفتد.
                Delivered = t.Delivered,
                DeliveredAt = t.DeliveredAt,
                DeliveryReceiverName = t.DeliveryReceiverName,
                DeliveryNote = t.DeliveryNote
            }).ToListAsync();
        if (orders.Count == 0) return new PagedResult<Order> { Items = orders, TotalCount = total };

        var ids = orders.Select(o => o.Id).ToArray();
        // No Include of three collections: that would multiply line/cheque/installment rows.
        var lines = await (from l in _db.TransactionLines.AsNoTracking()
                           join p in _db.Products.AsNoTracking() on l.ProductId equals p.Id
                           where ids.Contains(l.TransactionId)
                           select new { l.TransactionId, Line = new OrderLine
                           {
                               Id = l.Id, ProductId = l.ProductId, ProductName = p.Name, ProductCode = p.Code,
                               Quantity = l.Quantity, Price = l.Price
                           } }).ToListAsync();
        var cheques = await _db.Cheques.AsNoTracking().Where(c => ids.Contains(c.TransactionId))
            .Select(c => new { c.TransactionId, Cheque = new ChequeDto
            {
                Id = c.Id, IsCleared = c.IsCleared, Status = c.Status
            } }).ToListAsync();
        var installments = await _db.Installments.AsNoTracking().Where(i => ids.Contains(i.TransactionId))
            .Select(i => new { i.TransactionId, Installment = new InstallmentDto
            {
                Id = i.Id, No = i.No, DueDate = i.DueDate, IsPaid = i.IsPaid
            } }).ToListAsync();
        var linesByOrder = lines.ToLookup(x => x.TransactionId, x => x.Line);
        var chequesByOrder = cheques.ToLookup(x => x.TransactionId, x => x.Cheque);
        var installmentsByOrder = installments.ToLookup(x => x.TransactionId, x => x.Installment);
        foreach (var order in orders)
        {
            order.Lines = linesByOrder[order.Id].ToList();
            order.Cheques = chequesByOrder[order.Id].ToList();
            order.Installments = installmentsByOrder[order.Id].OrderBy(i => i.No).ToList();
        }
        return new PagedResult<Order> { Items = orders, TotalCount = total };
    }

    private async Task<Order> ToOrderDtoAsync(Db.Transaction t, decimal? knownChequeIncome = null, bool includeDeliverySignature = true)
    {
        var chargeRow = t.Type == TransactionType.Sale
            ? await _db.SaleChequeCharges.AsNoTracking().FirstOrDefaultAsync(c => c.TransactionId == t.Id)
            : null;
        // سود چک خرید جدا از مبلغ فاکتور ذخیره می‌شود؛ گزارش خرید باید تفکیک
        // «مبلغ کالا» و «سود چک» را از همین ردیف بخواند.
        var purchaseInterestRow = t.Type == TransactionType.Purchase
            ? await _db.PurchaseChequeInterests.AsNoTracking().FirstOrDefaultAsync(c => c.TransactionId == t.Id)
            : null;
        var chequeIncome = knownChequeIncome ?? chargeRow?.Amount ?? 0m;
        if (chequeIncome < 0 || chequeIncome > t.Amount)
            throw new InvalidOperationException("مبلغ تاخیر تادیه چک با مبلغ فاکتور مطابقت ندارد.");
        var ordinaryReturns = await _db.Transactions.AsNoTracking().Include(r => r.Lines)
            .Where(r => r.ReturnOfOrderId == t.Id).OrderBy(r => r.Id).ToListAsync();
        var returnRecords = chargeRow is not null
            ? await _db.SaleChequeReturns.AsNoTracking().Include(r => r.Lines).ThenInclude(l => l.ReturnLine).Include(r => r.ReturnTransaction)
                .Where(r => r.SaleTransactionId == t.Id).OrderBy(r => r.Id).ToListAsync()
            : new List<Db.SaleChequeReturn>();
        var cancelRecord = t.Type == TransactionType.Sale
            ? await _db.SaleChequeCancellations.AsNoTracking().Include(c => c.ReturnTransaction).ThenInclude(rt => rt!.Lines).FirstOrDefaultAsync(c => c.SaleTransactionId == t.Id)
            : null;
        var returnedGoods = ordinaryReturns.Sum(r => r.Amount) + returnRecords.Sum(r => r.GoodsAmount + r.VatAmount)
                          + (cancelRecord is not null ? cancelRecord.ReversedGoodsAmount + cancelRecord.ReversedVatAmount : 0m);
        var returnedIncome = returnRecords.Sum(r => r.IncomeAmount)
                           + (cancelRecord is not null && cancelRecord.ReversedIncomeDelta < 0 ? -cancelRecord.ReversedIncomeDelta : 0m);
        decimal availableCustomerCredit = 0m;
        if (chargeRow is not null && cancelRecord is null)
        {
            var signed = await SaleChequeSettlementLedger.SignedChargedSaleBalanceAsync(_db, t, chargeRow);
            availableCustomerCredit = Math.Max(0m, -signed);
        }
        var products = await _db.Products.Where(p => t.Lines.Select(l => l.ProductId).Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var unitRules = await ResolveUnitRulesAsync(products.Values);
        var invoiceParty = t.PartyId.HasValue
            ? await _db.Parties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == t.PartyId.Value)
            : null;
        var partyName = invoiceParty?.Name;
        string? whName = await _db.Warehouses.Where(w => w.Id == t.WarehouseId).Select(w => w.Name).FirstOrDefaultAsync();
        var referrer = t.ReferrerId.HasValue
            ? await _db.Referrers.AsNoTracking().FirstOrDefaultAsync(r => r.Id == t.ReferrerId.Value)
            : null;
        var hasAnyCommissionRateSnapshot = t.ReferrerGoodsPercentSnapshot.HasValue || t.ReferrerServicePercentSnapshot.HasValue;
        var hasCommissionRateSnapshot = t.ReferrerGoodsPercentSnapshot.HasValue && t.ReferrerServicePercentSnapshot.HasValue;
        // A partial snapshot is corrupt, not a legacy document. Never silently
        // replace its missing half with today's rate or the old commission rule.
        decimal? goodsRate = hasCommissionRateSnapshot ? t.ReferrerGoodsPercentSnapshot
            : !hasAnyCommissionRateSnapshot ? referrer?.GoodsCommissionPercent : null;
        decimal? serviceRate = hasCommissionRateSnapshot ? t.ReferrerServicePercentSnapshot
            : !hasAnyCommissionRateSnapshot ? referrer?.ServiceCommissionPercent : null;
        if (goodsRate is < 0 or > 100 || serviceRate is < 0 or > 100)
            goodsRate = serviceRate = null;

        string? trsAccountName = null;
        if (t.TrsAccountId.HasValue)
            trsAccountName = await _db.TrsAccounts.Where(a => a.Id == t.TrsAccountId.Value).Select(a => a.Name).FirstOrDefaultAsync();

        var order = new Order
        {
            Id = t.Id,
            // تحویل فاکتور: سند ابطال‌شده هرگز «تحویل‌شده» نمایش داده نمی‌شود، حتی اگر
            // ستون دیتابیس در رکورد قدیمی مقدار دیگری داشته باشد.
            Delivered = t.Delivered && cancelRecord is null,
            DeliveredAt = cancelRecord is null ? t.DeliveredAt : null,
            DeliveryReceiverName = cancelRecord is null ? t.DeliveryReceiverName : null,
            DeliveryNote = cancelRecord is null ? t.DeliveryNote : null,
            // تصویر امضا فقط در جزئیات سند بارگذاری می‌شود؛ در فهرست (و گزارش‌ها) نه،
            // چون data-url تصویر سنگین است و فهرست بدون آن ساخته می‌شود.
            DeliverySignature = includeDeliverySignature
                ? new OrderDeliverySignatureDto
                {
                    DataUrl = t.DeliverySignatureDataUrl,
                    SignerName = t.DeliverySignatureSignerName,
                    DeviceSummary = t.DeliverySignatureDeviceSummary,
                    SignedAt = t.DeliverySignatureSignedAt
                }
                : null,
            HasDeliverySignature = cancelRecord is null && !string.IsNullOrWhiteSpace(t.DeliverySignatureDataUrl),
            IssuedChequeIncomeAmount = chargeRow?.InitialAmount ?? 0m,
            ChequeIncomeAmount = chequeIncome,
            HasChequeCharge = chargeRow is not null,
            IsCancelled = cancelRecord is not null,
            ReturnedGoodsAmount = returnedGoods,
            ReturnedChequeIncomeAmount = returnedIncome,
            CustomerCreditAmount = chargeRow?.CustomerCredit ?? 0m,
            AvailableCustomerCredit = availableCustomerCredit,
            PurchaseChequeInterestAmount = purchaseInterestRow?.Amount ?? 0m,
            PurchaseChequeInterestSnapshot = purchaseInterestRow is null
                ? null
                : new PurchaseChequeInterestInput
                {
                    CalculatorBaseAmount = purchaseInterestRow.CalculatorBaseAmount,
                    CalculatorRatePercent = purchaseInterestRow.CalculatorRatePercent,
                    CalculatorMonths = purchaseInterestRow.CalculatorMonths
                },
            ChequeChargeSnapshot = chargeRow is { CalculatorBaseAmount: not null, CalculatorRatePercent: not null, CalculatorMonths: not null }
                ? new SaleChequeChargeInput
                {
                    CalculatorBaseAmount = chargeRow.CalculatorBaseAmount.Value,
                    CalculatorRatePercent = chargeRow.CalculatorRatePercent.Value,
                    CalculatorMonths = chargeRow.CalculatorMonths.Value,
                    AdjustmentRatePercent = chargeRow.RatePercent,
                    AdjustmentPeriodDays = chargeRow.PeriodDays,
                    ConfirmedCreditDueDate = t.DueDate
                }
                : null,
            ChequeReturns = returnRecords.Select(r => new SaleChequeReturnSummaryDto
            {
                Id = r.Id,
                ReturnNumber = r.ReturnTransaction.Number,
                Date = r.ReturnTransaction.Date,
                GoodsAmount = r.GoodsAmount,
                VatAmount = r.VatAmount,
                IncomeAmount = r.IncomeAmount,
                BalanceAfter = r.BalanceAfter,
                UncollectedChequeExcess = r.UncollectedChequeExcess,
                Decision = r.Decision,
                Items = r.Lines.Select(l => HistoryItem(l.ReturnLine, l.OriginalLineId, products, false)).ToList()
            }).ToList(),
            WarehouseId = t.WarehouseId,
            WarehouseName = whName,
            PartyId = t.PartyId ?? 0,
            PartyName = partyName,
            PartyPhone = string.IsNullOrWhiteSpace(invoiceParty?.Mobile) ? invoiceParty?.Phone : invoiceParty?.Mobile,
            PartyAddress = invoiceParty?.Address,
            PartyTaxId = invoiceParty?.TaxId,
            ReferrerId = t.ReferrerId,
            ReferrerName = referrer?.Name,
            ReferrerGoodsCommissionPercent = goodsRate,
            ReferrerServiceCommissionPercent = serviceRate,
            CommissionRatesAreHistorical = hasCommissionRateSnapshot && goodsRate.HasValue && serviceRate.HasValue,
            UsesLegacyCommissionPolicy = t.ReferrerId is > 0 && !hasAnyCommissionRateSnapshot,
            CommissionIsManual = t.CommissionIsManual,
            CommissionOverrideAmount = t.CommissionOverrideAmount,
            Type = t.Type,
            Number = t.Number,
            Date = t.Date,
            Description = t.Description ?? "",
            TotalAmount = t.Amount - returnedGoods,
            PaymentMethod = t.PaymentMethod,
            CashType = t.CashType,
            CashTrackingNumber = t.CashTrackingNumber,
            CashAmount = t.CashAmount,
            ShopCashLedgerEnabled = t.ShopCashLedgerEnabled,
            TrsAccountId = t.TrsAccountId,
            TrsAccountName = trsAccountName,
            DueDate = t.DueDate,
            SettledAmount = t.SettledAmount,
            // نوع سند: همان قاعدهٔ بخش‌بندی ماژول افتتاحیه، تا «فاکتور فروش» و
            // «ردیف آمده از افتتاح حساب» در فهرست از هم جدا شوند.
            DocumentKind = OpeningBalanceEdit.DocumentKindTitle(t.Type, t.Description, t.PaymentMethod,
                t.Lines.Any(l => products.TryGetValue(l.ProductId, out var lp) &&
                    (lp.Code == OpeningBalanceEdit.ServiceProductCode ||
                     lp.Code == OpeningBalanceEdit.GoodsProductCode))),
            IsOpeningDocument = OpeningBalanceEdit.IsOpeningDocument(t.Description, t.PaymentMethod,
                t.Lines.Any(l => products.TryGetValue(l.ProductId, out var lo) &&
                    (lo.Code == OpeningBalanceEdit.ServiceProductCode ||
                     lo.Code == OpeningBalanceEdit.GoodsProductCode))),
            Cheques = t.Cheques.OrderBy(c => c.DueDate).Select(c => new ChequeDto
            {
                Id = c.Id, Number = c.Number, TrsAccountId = c.TrsAccountId, BankName = c.BankName, AccountInfo = c.AccountInfo,
                OwnerName = c.OwnerName, Amount = c.Amount, DueDate = c.DueDate,
                IsCleared = c.IsCleared, ClearedAt = c.ClearedAt, Status = c.Status,
                BouncedAt = c.BouncedAt, BounceReason = c.BounceReason, Note = c.Note
            }).ToList(),
            Installments = t.Installments.OrderBy(i => i.No).Select(i => new InstallmentDto
            {
                Id = i.Id, No = i.No, Amount = i.Amount, DueDate = i.DueDate, IsPaid = i.IsPaid, PaidAt = i.PaidAt
            }).ToList(),
            Lines = t.Lines.OrderBy(l => l.Id).Select(l => new OrderLine
            {
                Id = l.Id,
                ProductId = l.ProductId,
                ProductName = products.TryGetValue(l.ProductId, out var p) ? p.Name : "",
                Description = l.Description,
                Unit = products.TryGetValue(l.ProductId, out var p2) ? p2.Unit : "",
                IsService = products.TryGetValue(l.ProductId, out var p3) && p3.IsService,
                AllowsFractionalQuantity = p3 is not null ? UnitRule(p3, unitRules) : null,
                Quantity = l.Quantity,
                Price = l.Price,
                DiscountPercent = l.DiscountPercent,
                DiscountAmount = l.DiscountAmount,
                DiscountIsAmount = l.DiscountIsAmount,
                GrossAmount = l.GrossAmount,
                VatValue = l.VatValue,
                VatAmount = l.VatAmount,
                UnitCost = l.UnitCostSnapshot
            }).ToList()
        };

        foreach (var ret in ordinaryReturns)
        {
            var summary = OrdinarySummary(ret);
            summary.Items = ret.Lines.Select(l => HistoryItem(l, l.ReturnOfLineId!.Value, products, order.IsPurchase)).ToList();
            order.ChequeReturns.Add(summary);
        }
        if (cancelRecord?.ReturnTransaction is { } reversed)
        {
            order.ChequeReturns.Add(new() { Id = reversed.Id, ReturnNumber = reversed.Number, Date = reversed.Date,
                GoodsAmount = cancelRecord.ReversedGoodsAmount, VatAmount = cancelRecord.ReversedVatAmount,
                IncomeAmount = Math.Max(0, -cancelRecord.ReversedIncomeDelta), IsCancellation = true,
                Items = reversed.Lines.Select(l => HistoryItem(l, l.ReturnOfLineId ?? 0, products, false)).ToList() });
        }
        order.ChequeReturns = order.ChequeReturns.OrderBy(r => r.Date).ThenBy(r => r.Id).ToList();
        var byLine = order.ChequeReturns.SelectMany(r => r.Items).ToLookup(l => l.OriginalLineId);
        foreach (var line in order.Lines)
            line.ReturnedQuantity = order.IsCancelled ? line.Quantity : byLine[line.Id].Sum(l => l.Quantity);

        // محاسبه سود هر سطر و پورسانت معرف (فقط برای فروش)
        await EnrichSaleProfitAsync(order);

        return order;
    }

    public async Task ReconcileLegacyOrderCashAsync(int id, ShopCashReconciliationCommand cmd, string? user)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var order = await _db.Transactions.FirstOrDefaultAsync(t => t.Id == id)
                ?? throw new InvalidOperationException("فاکتور در شرکت جاری یافت نشد.");
            await ShopOrderCashLedger.ReconcileLegacyAsync(_db, order, cmd, user);
            await tx.CommitAsync();
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await tx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<ShopOrderCreditState> GetOrderCreditStateAsync(int id)
    {
        // Read a coherent invoice, payment and reserved-obligation snapshot; the cash verifier
        // also deliberately requires the same serializable transaction as mutations.
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var state = await ShopOrderCreditPosting.GetStateAsync(_db, id);
            await tx.CommitAsync();
            return state;
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await tx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task ReceiveOrderCreditAsync(int id, ShopOrderCreditReceiptCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            await ShopOrderCreditPosting.ReceiveAsync(_db, id, cmd, user);
            await tx.CommitAsync();
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await tx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// فاکتورهای بازِ نسیهٔ فروش/خرید یک طرف حساب برای تسویهٔ طرف‌حساب‌محور؛
    /// ماندهٔ آزاد هر فاکتور از همان دفتر تسویهٔ «بدون سند» خوانده می‌شود.
    /// </summary>
    public async Task<List<ShopOrderCreditOpenItem>> GetOpenOrderCreditAsync(int partyId, TransactionType type)
    {
        if (partyId <= 0 || type is not (TransactionType.Sale or TransactionType.Purchase))
            throw new InvalidOperationException("طرف حساب یا نوع فاکتور تسویه معتبر نیست.");
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var company = _db.ActiveCompanyId;
            // فاکتور واقعی و ماندهٔ اول دوره (سند طلب/بدهی افتتاح حساب) — هر دو با ماندهٔ باز
            // این‌جا تسویه می‌شوند؛ فقط اسناد ابطالی کنار می‌روند. ماندهٔ اقساطیِ اول دوره
            // را منطق «مانده نسیه آزاد» از تعهد قسط‌ها محافظت می‌کند.
            var q = _db.Transactions.AsNoTracking()
                .Where(t => t.PartyId == partyId && t.Type == type
                            && t.Amount - t.SettledAmount > 0
                            && !_db.SaleChequeCancellations.Any(c => c.SaleTransactionId == t.Id));
            if (company is > 0) q = q.Where(t => t.CompanyId == company);
            var orders = await q.OrderBy(t => t.Date).ThenBy(t => t.Id).ToListAsync();

            // برچسب «ماندهٔ اول دوره» با همان قاعدهٔ OpeningBalanceEdit.StrictSectionOf.
            var orderIds = orders.Select(o => o.Id).ToList();
            var openingLineIds = orderIds.Count == 0 ? new List<int>() :
                await _db.TransactionLines.AsNoTracking()
                    .Where(l => orderIds.Contains(l.TransactionId) &&
                                _db.Products.Any(p => p.Id == l.ProductId &&
                                    (p.Code == OpeningBalanceEdit.ServiceProductCode ||
                                     p.Code == OpeningBalanceEdit.GoodsProductCode)))
                    .Select(l => l.TransactionId)
                    .Distinct()
                    .ToListAsync();

            var items = new List<ShopOrderCreditOpenItem>();
            foreach (var order in orders)
            {
                var state = await ShopOrderCreditPosting.GetStateAsync(_db, order.Id);
                items.Add(new ShopOrderCreditOpenItem
                {
                    OrderId = order.Id,
                    Number = order.Number,
                    Date = order.Date,
                    Type = order.Type,
                    TotalAmount = order.Amount,
                    SettledAmount = order.SettledAmount,
                    Outstanding = state.Outstanding,
                    ReservedForCheques = state.ReservedForCheques,
                    ReservedForInstallments = state.ReservedForInstallments,
                    AvailableCredit = state.AvailableCredit,
                    IsCancelled = state.IsCancelled,
                    IsOpening = OpeningBalanceEdit.StrictSectionOf(
                        order.Description, order.PaymentMethod, openingLineIds.Contains(order.Id))
                        != OpeningBalanceSection.None
                });
            }
            await tx.CommitAsync();
            return items;
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await tx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// تقسیم یک دریافت/پرداخت بین چند فاکتور بازِ یک طرف حساب؛
    /// هر سطر از همان مسیر «تسویهٔ نسیهٔ بدون سند» ثبت می‌شود تا موجودی حساب‌ها و دفتر فروشگاه یکی بماند.
    /// </summary>
    public async Task ReceiveOrderCreditBatchAsync(ShopOrderCreditBatchCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        if (cmd.Items is not { Count: > 0 })
            throw new InvalidOperationException("حداقل یک فاکتور برای تسویه انتخاب کنید.");
        if (cmd.Items.Any(i => i.Amount <= 0))
            throw new InvalidOperationException("مبلغ تسویهٔ هر فاکتور باید بیشتر از صفر باشد.");
        if (cmd.Items.Select(i => i.OrderId).Distinct().Count() != cmd.Items.Count)
            throw new InvalidOperationException("هر فاکتور فقط یک بار می‌تواند در یک تسویه بیاید.");
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            TransactionType? kind = null;
            foreach (var item in cmd.Items)
            {
                var order = await _db.Transactions.AsNoTracking().FirstOrDefaultAsync(t => t.Id == item.OrderId)
                    ?? throw new InvalidOperationException("فاکتور یافت نشد.");
                if (order.Type is not (TransactionType.Sale or TransactionType.Purchase))
                    throw new InvalidOperationException("فقط فاکتور فروش یا خرید قابل تسویه است.");
                kind ??= order.Type;
                if (kind != order.Type)
                    throw new InvalidOperationException("تسویهٔ یک‌جا فقط برای فاکتورهای هم‌نوع (همه فروش یا همه خرید) مجاز است.");
                await ShopOrderCreditPosting.ReceiveAsync(_db, item.OrderId, new ShopOrderCreditReceiptCommand
                {
                    OperationId = item.OperationId,
                    TrsAccountId = cmd.TrsAccountId,
                    Amount = item.Amount,
                    Date = cmd.Date
                }, user);
            }
            await tx.CommitAsync();
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await tx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task ReverseOrderCreditAsync(int id, int receiptId, ShopOrderCreditReversalCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            await ShopOrderCreditPosting.ReverseAsync(_db, id, receiptId, cmd, user);
            await tx.CommitAsync();
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await tx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>ویرایش سند خرید/فروش: جایگزینی سرصفحه و اقلام + بازمحاسبه موجودی انبارهای قدیم و جدید.</summary>
    public async Task<Order> UpdateOrderAsync(int id, OrderCommand cmd, string? user = null, bool allowCashHistoryOverride = false)
    {
        ShopPricingService.ValidatePurchasePriceInputs(cmd);
        if (cmd.ChequeCharge is not null)
            throw new InvalidOperationException("افزودن یا ویرایش تاخیر تادیه چک از مسیر قدیمی ویرایش پشتیبانی نمی‌شود.");
        if (cmd.Lines.Count == 0) throw new InvalidOperationException("حداقل یک سطر کالا وارد کنید.");
        if (cmd.Lines.Any(l => l.VatValue.HasValue && !OrderLineAmounts.IsValidVatValue(l.VatValue.Value)))
            throw new InvalidOperationException("ارزش افزوده هر سطر باید عددی غیرمنفی با حداکثر دو رقم اعشار باشد.");
        if (cmd.Lines.Any(l => l.Quantity <= 0)) throw new InvalidOperationException("مقدار هر سطر باید بزرگ‌تر از صفر باشد.");
        if (cmd.WarehouseId == 0) throw new InvalidOperationException("انبار را انتخاب کنید.");
        if (cmd.PartyId == 0) throw new InvalidOperationException("طرف حساب را انتخاب کنید.");

        await using var trx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var txn = await _db.Transactions.Include(t => t.Lines)
                .Include(t => t.Cheques).Include(t => t.Installments)
                .FirstOrDefaultAsync(t => t.Id == id)
                ?? throw new InvalidOperationException("سند یافت نشد.");
            if (txn.Type is not (TransactionType.Purchase or TransactionType.Sale))
                throw new InvalidOperationException("فقط اسناد خرید و فروش قابل ویرایش هستند.");
            await RejectLinkedWarrantyInvoiceMutationAsync(txn.Id);
            await RejectUnimplementedChequeChargeMutationAsync(txn.Id);
            if (await _db.ShopExpenseCheques.AnyAsync(c => c.SourceTransactionId == txn.Id))
                throw new InvalidOperationException("فاکتور دارای سابقه چک خرج‌شده است و تغییر مستقیم آن مجاز نیست.");
            if (await _db.ShopTradeInUses.AnyAsync(u => u.TargetSaleId == txn.Id))
                throw new InvalidOperationException("فاکتور دارای مصرف اعتبار تعویض است و ویرایش مستقیم آن مجاز نیست.");
            if (cmd.Type != txn.Type) throw new InvalidOperationException("نوع فاکتور قابل تغییر نیست.");
            if (await _db.SaleChequeReceipts.AnyAsync(r => r.TransactionId == txn.Id))
                throw new InvalidOperationException("فاکتور دارای تاریخچه وصول چک است؛ ویرایش مستقیم آن برای حفظ سابقه مجاز نیست.");
            if (txn.Cheques.Any(c => c.IsCleared || c.Status != ChequeStatus.InHand) ||
                txn.Installments.Any(i => i.IsPaid) || txn.SettledAmount != txn.CashAmount ||
                cmd.Cheques.Any(c => c.IsCleared) || cmd.Installments.Any(i => i.IsPaid))
                throw new InvalidOperationException("فاکتور دارای وصول یا تغییر وضعیت است؛ ابتدا گردش پرداخت آن را بررسی و اصلاح کنید.");
            var previousCash = await ShopOrderCashLedger.VerifyCurrentAsync(_db, txn);
            var hasCashHistory = await _db.ShopOrderCashEntries.IgnoreQueryFilters().AnyAsync(e => e.TransactionId == txn.Id);
            // تغییر طرف حساب، تاریخ یا نوع افتتاح روی فاکتور دارای گردش نقدی به‌طور پیش‌فرض
            // مسدود است تا تاریخچهٔ نقدی حفظ شود. دارندگان مجوز «Orders.EditCashHistory»
            // (از جمله مدیر) می‌توانند این تغییر را انجام دهند؛ گردش نقدی در ادامه توسط
            // ShopOrderCashLedger.SyncAfterEditAsync با ثبتِ معکوسِ بایگانی‌شده و ایجادِ
            // ردیف جدید (با طرف‌حساب/تاریخ جدید) هم‌گام می‌شود، پس تاریخچه همچنان محفوظ است.
            if (hasCashHistory && !allowCashHistoryOverride && (cmd.PartyId != txn.PartyId || (cmd.Date != default && cmd.Date.Date != txn.Date.Date) ||
                ((cmd.Description?.Contains("افتتاح") == true) != (txn.Description?.Contains("افتتاح") == true))))
                throw new InvalidOperationException("تغییر طرف حساب، تاریخ یا نوع افتتاحِ فاکتور دارای گردش نقدی مجاز نیست؛ تاریخچه باید حفظ شود.");
            var oldCash = (txn.CashAmount, txn.CashType, txn.TrsAccountId, txn.CashTrackingNumber, txn.PartyId, txn.Date);

            var originalLines = txn.Lines.ToDictionary(l => l.Id);
            var existingLineQuantities = txn.Lines.ToDictionary(l => l.Id, l => (l.ProductId, l.Quantity));
            var existingLineCosts = txn.Lines.ToDictionary(l => l.Id, l => (l.ProductId, l.UnitCostSnapshot));
            var existingLineVat = txn.Lines.ToDictionary(l => l.Id, l => (l.ProductId, l.VatValue));
            foreach (var line in cmd.Lines)
                line.VatValue ??= existingLineVat.TryGetValue(line.Id, out var oldVat) && oldVat.ProductId == line.ProductId
                    ? oldVat.VatValue : 0m;
            ValidateTaxedLinePrecision(cmd.Lines);
            if (cmd.Lines.Any(l => l.Quantity != decimal.Round(l.Quantity, 2)
                                   && (!existingLineQuantities.TryGetValue(l.Id, out var original)
                                       || original.ProductId != l.ProductId || original.Quantity != l.Quantity)))
                throw new InvalidOperationException("مقدار هر سطر حداکثر تا دو رقم اعشار قابل ثبت است؛ فقط مقدار قدیمیِ بدون تغییر قابل حفظ است.");

            // سود چک خرید روی مبلغ فاکتور نمی‌نشیند؛ اجزای پرداخت با «مبلغ کالا + سود»
            // مقایسه می‌شوند تا سود به‌اشتباه مازاد/ماندهٔ نسیه دیده نشود.
            var linePolicy = txn.Type == TransactionType.Purchase ? InvoiceLinePolicy.Purchase : InvoiceLinePolicy.ShopSale;
            var goodsOnlyTotal = ShopInvoiceLineMath.Total(cmd.Lines, linePolicy, originalLines);
            // سکوت دربارهٔ سود یعنی «همان مقدار ثبت‌شده حفظ شود»؛ حذف باید صریح باشد.
            var storedInterestRow = txn.Type == TransactionType.Purchase
                ? await _db.PurchaseChequeInterests.FirstOrDefaultAsync(x => x.TransactionId == txn.Id)
                : null;
            if (cmd.PurchaseChequeInterest is not null && cmd.ClearPurchaseChequeInterest)
                throw new InvalidOperationException("ثبت و حذف سود چک خرید هم‌زمان ممکن نیست.");
            var purchaseInterest = txn.Type != TransactionType.Purchase
                ? 0m
                : cmd.PurchaseChequeInterest is not null
                    ? PurchaseChequeInterestMath.Validate(cmd.PurchaseChequeInterest, goodsOnlyTotal)
                    : cmd.ClearPurchaseChequeInterest ? 0m : storedInterestRow?.Amount ?? 0m;
            if (txn.Type is TransactionType.Sale or TransactionType.Purchase)
                ApplyPayment(txn, cmd, purchaseInterest > 0
                    ? PurchaseChequeInterestMath.PayableTotal(goodsOnlyTotal, purchaseInterest)
                    : goodsOnlyTotal);
            if (purchaseInterest > 0)
            {
                var interestPayments = txn.CashAmount + txn.Cheques.Sum(c => c.Amount) + txn.Installments.Sum(i => i.Amount);
                PurchaseChequeInterestMath.EnsurePaymentsWithinPayable(goodsOnlyTotal, purchaseInterest, interestPayments);
                // سود ثبت‌شده باید مبنایش با مبلغ کالای جدید بخواند.
                var storedBase = cmd.PurchaseChequeInterest?.CalculatorBaseAmount ?? storedInterestRow?.CalculatorBaseAmount ?? 0m;
                if (!ShopInvoiceAmounts.IsWholePrice(storedBase) ||
                    (cmd.PurchaseChequeInterest is null && storedInterestRow is not null && !ShopInvoiceAmounts.IsWholePrice(storedInterestRow.BaseAmount)))
                    throw new InvalidOperationException("مبنای سود چک خرید باید به ریال صحیح باشد؛ سود چک را دوباره محاسبه یا حذف کنید.");
                if (storedBase > goodsOnlyTotal)
                    throw new InvalidOperationException("مبلغ کالا از مبنای محاسبهٔ سود چک کمتر است؛ سود چک را دوباره محاسبه کنید.");
            }
            if (!txn.ShopCashLedgerEnabled && !IsOpeningDocument(txn.Description) && !IsOpeningDocument(cmd.Description) &&
                (txn.CashAmount != oldCash.CashAmount || ((oldCash.CashAmount > 0 || txn.CashAmount > 0) &&
                    (txn.CashType != oldCash.CashType || txn.TrsAccountId != oldCash.TrsAccountId ||
                     txn.CashTrackingNumber != oldCash.CashTrackingNumber || cmd.PartyId != oldCash.PartyId ||
                     (cmd.Date != default && cmd.Date.Date != oldCash.Date.Date)))))
                throw new InvalidOperationException("پرداخت نقدی فاکتور قدیمی تطبیق نشده است؛ برای جلوگیری از ثبت تکراری، ابتدا گردش آن را بررسی و تطبیق کنید.");

            var productIds = cmd.Lines.Select(l => l.ProductId).Distinct().ToList();
            var products = await _db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            await ValidateOrderReferencesAsync(cmd, productIds, products.Count);
            await ValidateShopLineRulesAsync(cmd, products, originalLines);

            // A frozen goods cost is only reusable while the stock chronology and
            // ordered goods quantities stay unchanged. A changed quantity can use
            // a different FIFO/LIFO layer even when the product ID is the same.
            var goodsCostBasisChanged = false;
            if (txn.Type == TransactionType.Sale)
            {
                var oldProductIds = txn.Lines.Select(l => l.ProductId).Distinct().ToList();
                var oldServiceIds = (await _db.Products.Where(p => oldProductIds.Contains(p.Id) && p.IsService)
                    .Select(p => p.Id).ToListAsync()).ToHashSet();
                var oldBasis = txn.Lines.Where(l => !oldServiceIds.Contains(l.ProductId)).OrderBy(l => l.Id)
                    .Select(l => (l.Id, l.ProductId, l.Quantity)).ToList();
                var newBasis = cmd.Lines.Where(l => !products.TryGetValue(l.ProductId, out var p) || !p.IsService)
                    .Select(l => (l.Id, l.ProductId, l.Quantity)).ToList();
                goodsCostBasisChanged = txn.WarehouseId != cmd.WarehouseId ||
                    (cmd.Date != default && cmd.Date != txn.Date) || !oldBasis.SequenceEqual(newBasis);
            }

            // کالای دارای انبار اختصاصی فقط در همان انبار قابل ثبت است
            foreach (var l in cmd.Lines)
            {
                if (products.TryGetValue(l.ProductId, out var prod) &&
                    !prod.IsService && prod.WarehouseId is > 0 && prod.WarehouseId != cmd.WarehouseId)
                {
                    throw new InvalidOperationException($"کالای «{prod.Name}» مخصوص انبار دیگری است و در این انبار قابل ثبت نیست.");
                }
            }

            // An in-place edit replaces the old lines; do not count their consumption twice.
            if (txn.Type == TransactionType.Sale)
                await EnsureSaleStockAsync(cmd, cmd.Date == default ? txn.Date : cmd.Date, products, txn.Id);

            if (txn.Type == TransactionType.Purchase)
            {
                var pricedProductIds = await _db.ShopSalePrices.AsNoTracking().Where(h => h.PurchaseTransactionId == txn.Id)
                    .Select(h => h.ProductId).Distinct().ToListAsync();
                if (pricedProductIds.Count > 0)
                {
                    if ((cmd.Date != default && cmd.Date.Date != txn.Date.Date) || cmd.WarehouseId != txn.WarehouseId || cmd.PartyId != txn.PartyId)
                        throw new InvalidOperationException("تاریخ، انبار و طرف حساب خریدی که منبع سابقه قیمت است قابل تغییر مستقیم نیست.");
                    foreach (var productId in pricedProductIds)
                    {
                        var oldLines = txn.Lines.Where(l => l.ProductId == productId).ToList();
                        var newLines = cmd.Lines.Where(l => l.ProductId == productId).ToList();
                        if (oldLines.Count != newLines.Count || oldLines.Any(old => !newLines.Any(line => line.Id == old.Id &&
                            line.Quantity == old.Quantity && line.Price == old.Price &&
                            ShopInvoiceLineMath.Calculate(line, linePolicy, old).DiscountAmount == old.DiscountAmount)))
                            throw new InvalidOperationException("سطر خریدی که منبع سابقه قیمت فروش است قابل تغییر مستقیم نیست؛ سابقه باید حفظ شود.");
                    }
                }
            }
            int? floorReferrer = txn.Type == TransactionType.Sale
                ? (cmd.ReferrerId is > 0 ? cmd.ReferrerId : await _db.Parties.Where(p => p.Id == cmd.PartyId).Select(p => p.ReferrerId).FirstOrDefaultAsync())
                : null;
            var unchangedFloorLines = txn.Type == TransactionType.Sale
                ? ShopMinimumProfitGuard.UnchangedLineIndexes(txn, cmd, floorReferrer) : new HashSet<int>();

            // جفت‌های (انبار، کالا) متأثر: هم اقلام قدیم و هم جدید
            var affected = txn.Lines.Select(l => (Wh: txn.WarehouseId, Pid: l.ProductId))
                .Concat(cmd.Lines.Select(l => (Wh: cmd.WarehouseId, Pid: l.ProductId)))
                .Distinct().ToList();

            // جایگزینی اقلام و سرصفحه
            _db.TransactionLines.RemoveRange(txn.Lines);
            txn.Lines.Clear();
            txn.WarehouseId = cmd.WarehouseId;
            txn.PartyId = cmd.PartyId;
            // معرف سند فروش: اگر از کلاینت نیامده باشد، خودکار از مشتری خوانده می‌شود (فاز ۹)
            int? updReferrerId = null;
            if (txn.Type == TransactionType.Sale)
            {
                if (cmd.ReferrerId is > 0) updReferrerId = cmd.ReferrerId;
                else if (cmd.PartyId > 0)
                    updReferrerId = await _db.Parties.Where(p => p.Id == cmd.PartyId)
                        .Select(p => p.ReferrerId).FirstOrDefaultAsync();
            }
            if (txn.ReferrerId != updReferrerId)
            {
                txn.ReferrerId = updReferrerId;
                await SnapshotReferrerRatesAsync(txn);
            }
            // پورسانت دستی ویرایش‌شده؛ اگر کاربر مقدار نفرستاده باشد، مقدار قبلی سند حفظ می‌شود.
            ApplyManualCommission(txn, cmd);
            // An unchanged old referrer retains its original snapshot, including
            // null for a legacy document whose historical rates are unknown.
            txn.Date = cmd.Date == default ? txn.Date : cmd.Date;
            txn.Description = cmd.Description;
            txn.Amount = 0;
            foreach (var l in cmd.Lines)
            {
                var unitCostSnapshot = existingLineCosts.TryGetValue(l.Id, out var oldCost) && oldCost.ProductId == l.ProductId
                    ? oldCost.UnitCostSnapshot
                    : l.UnitCostSnapshot;
                if (txn.Type == TransactionType.Sale && goodsCostBasisChanged &&
                    (!products.TryGetValue(l.ProductId, out var costProduct) || !costProduct.IsService))
                    unitCostSnapshot = null;

                var oldLine = originalLines.TryGetValue(l.Id, out var existingLine) ? existingLine : null;
                var amounts = ShopInvoiceLineMath.Calculate(l, linePolicy, oldLine);
                txn.Lines.Add(new Db.TransactionLine
                {
                    ProductId = l.ProductId, Quantity = l.Quantity, Price = l.Price,
                    DiscountPercent = amounts.DiscountPercent, DiscountAmount = amounts.DiscountAmount,
                    DiscountIsAmount = amounts.DiscountIsAmount, GrossAmount = amounts.Gross,
                    VatValue = amounts.VatValue, VatAmount = amounts.VatAmount, UnitCostSnapshot = unitCostSnapshot
                });
                txn.Amount += amounts.Total;
            }
            // ⚠️ ریشهٔ «ویرایش سند خرید کار نمی‌کند»: هر خرید نقدی یک گردش نقدی دارد؛ با تغییر
            // مقدار/فی، مبلغ فاکتور عوض می‌شد و همین گارد ویرایش را با پیام
            // «تغییر مبلغ کالای فاکتور دارای گردش نقدی مستقیم مجاز نیست» رد می‌کرد.
            // این کار لازم نیست: ShopOrderCashLedger.SyncAfterEditAsync پایین‌تر، گردش قبلی را
            // با سند معکوس بایگانی می‌کند و گردش جدید را با مبلغ/حساب جدید می‌سازد و کفایت
            // ماندهٔ صندوق/بانک را هم بررسی می‌کند. پس فقط تغییرهایی که تاریخچه را بی‌مبنا
            // می‌کنند (طرف حساب/تاریخ — بالا) قفل می‌شوند و تغییر مبلغ آزاد است.
            await _db.SaveChangesAsync();

            // بازمحاسبه موجودی همه جفت‌های متأثر
            foreach (var (wh, pid) in affected)
                await RecalcStockAsync(wh, pid);
            await _db.SaveChangesAsync();

            // اعتبارسنجی: هیچ موجودی‌ای نباید منفی شود (با احتساب اسناد بعدی — طبق تنظیمات)
            try
            {
                await EnsureNoNegativeStockAsync(affected);
            }
            catch
            {
                await trx.RollbackAsync();
                throw;
            }

            if (txn.Type == TransactionType.Purchase)
                await PurchaseChequeInterestRegistration.SyncAsync(_db, txn,
                    cmd.PurchaseChequeInterest, cmd.ClearPurchaseChequeInterest);
            if (goodsCostBasisChanged && txn.Type == TransactionType.Sale && !IsOpeningDocument(txn.Description))
            {
                var settings = await GetSettingsAsync();
                await FreezeChargedSaleCostsAsync(txn, products, settings.CostingMethod);
            }
            if (txn.Type == TransactionType.Sale)
                await ShopMinimumProfitGuard.ValidateAsync(_db, txn, products, unchangedFloorLines);
            if (txn.Type == TransactionType.Purchase)
                await ShopPricingService.RecordPurchasePricesAsync(_db, txn, cmd, user);
            // «قیمت دلاری» کالا از همین فاکتور خرید ساخته می‌شود (فرم اطلاعات پایه دیگر آن را نمی‌فرستد).
            await ShopPricingService.SyncDollarPricesAsync(_db, txn, cmd);
            if (txn.ShopCashLedgerEnabled)
                await ShopOrderCashLedger.SyncAfterEditAsync(_db, txn, previousCash, user);
            var savedOrder = await GetOrderAsync(txn.Id) ?? throw new InvalidOperationException();
            // پورسانتی که سود سند را منفی کند ثبت نمی‌شود.
            EnsureCommissionWithinProfit(savedOrder);
            // ویرایش فاکتور: سطر پورسانت قبلی معکوس و سطر تازه با مقادیر جدید قفل می‌شود.
            if (txn.Type == TransactionType.Sale)
                await ShopCommissionLedger.SyncAccrualAsync(_db, savedOrder, user);
            // فاز ۱ مؤدیان: ویرایش فاکتور فقط وضعیت صف را تازه می‌کند (رکورد تکراری نمی‌سازد).
            await Inventory.Api.Services.Moadian.MoadianShopOutbox.EnqueueForSaleAsync(_db, txn, user);
            await trx.CommitAsync();
            return savedOrder;
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await trx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task DeleteOrderAsync(int id, string? user = null, bool allowUntrackedRollback = false)
    {
        await using var trx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var t = await _db.Transactions.Include(x => x.Lines).Include(x => x.Cheques).Include(x => x.Installments).FirstOrDefaultAsync(x => x.Id == id)
                ?? throw new InvalidOperationException("سند یافت نشد.");

            if (!allowUntrackedRollback)
                throw new InvalidOperationException("حذف اسناد مالی (فاکتورهای خرید و فروش) در ماژول فروشگاهی مجاز نیست.");
            if (t.Type is TransactionType.WarrantyOut or TransactionType.Scrap or TransactionType.ScrapReturn)
                throw new InvalidOperationException("این سند خروج انبار از مسیر فاکتور قابل حذف نیست.");
            await RejectLinkedWarrantyInvoiceMutationAsync(t.Id);
            await RejectUnimplementedChequeChargeMutationAsync(t.Id);
            if (await _db.ShopExpenseCheques.AnyAsync(c => c.SourceTransactionId == t.Id))
                throw new InvalidOperationException("فاکتور دارای سابقه چک خرج‌شده است و تغییر مستقیم آن مجاز نیست.");
            if (await _db.ShopTradeInUses.AnyAsync(u => u.TargetSaleId == t.Id))
                throw new InvalidOperationException("فاکتور دارای مصرف اعتبار تعویض است و حذف مستقیم آن مجاز نیست.");
            if (t.Type == TransactionType.Purchase && await _db.ShopSalePrices.AnyAsync(h => h.PurchaseTransactionId == t.Id))
                throw new InvalidOperationException("این خرید منبع سابقه قیمت فروش است و حذف مستقیم آن مجاز نیست.");
            if (await _db.SaleChequeReceipts.AnyAsync(r => r.TransactionId == t.Id))
                throw new InvalidOperationException("فاکتور دارای تاریخچه وصول چک است و حذف مستقیم آن مجاز نیست.");
            // سند افتتاحیه گردش پرداخت واقعی ندارد (نه چک، نه قسط، نه تسویهٔ نقدی ثبت‌شده)؛
            // وضعیت تسویهٔ نقدی برای آن معنا ندارد و حذفش را نباید قفل کند.
            var openingDoc = IsOpeningDocument(t.Description);
            if (t.Cheques.Any(c => c.IsCleared || c.Status != ChequeStatus.InHand) || t.Installments.Any(i => i.IsPaid) ||
                (!openingDoc && t.SettledAmount != t.CashAmount))
                throw new InvalidOperationException("فاکتور دارای گردش پرداخت یا تغییر وضعیت است و حذف مستقیم آن مجاز نیست.");
            var previousCash = await ShopOrderCashLedger.VerifyCurrentAsync(_db, t);
            if (await _db.ShopOrderCashEntries.IgnoreQueryFilters().AnyAsync(e => e.TransactionId == t.Id))
                throw new InvalidOperationException("فاکتور دارای تاریخچه نقدی است؛ حذف مستقیم آن برای حفظ صورت‌حساب دوره‌های قبل مجاز نیست.");
            if (!t.ShopCashLedgerEnabled && t.CashAmount > 0 && !allowUntrackedRollback && !IsOpeningDocument(t.Description))
                throw new InvalidOperationException("نقد فاکتور قدیمی تطبیق نشده است؛ حذف آن پیش از بررسی سوابق مالی مجاز نیست.");
            var productIds = t.Lines.Select(l => l.ProductId).Distinct().ToList();
            var wh = t.WarehouseId;

            await ShopOrderCashLedger.ReverseForDeleteAsync(_db, t, previousCash, user);
            // حذف سند فروش: پورسانت قفل‌شده‌اش با سطر معکوس بایگانی می‌شود (ماندهٔ معرف برمی‌گردد).
            await ShopCommissionLedger.ReverseForOrderAsync(_db, t.Id, "حذف فاکتور فروش", user);
            _db.Transactions.Remove(t);
            await _db.SaveChangesAsync();  // ابتدا حذف اعمال می‌شود تا از بازمحاسبه خارج شود

            foreach (var pid in productIds)
                await RecalcStockAsync(wh, pid);

            await _db.SaveChangesAsync();

            // کنترل: حذف سند خرید نباید موجودی را منفی کند (مثلاً وقتی کالای آن قبلاً فروخته شده)
            try
            {
                await EnsureNoNegativeStockAsync(productIds.Select(pid => (wh, pid)));
            }
            catch
            {
                await trx.RollbackAsync();
                throw;
            }

            await trx.CommitAsync();
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await trx.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>آخرین سند خرید شامل کالای موردنظر.</summary>
    public async Task<Order?> GetLastPurchaseAsync(int productId)
    {
        var t = await _db.Transactions.Include(x => x.Lines)
            .Where(x => x.Type == TransactionType.Purchase && x.Lines.Any(l => l.ProductId == productId))
            .OrderByDescending(x => x.Date).ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync();
        if (t is null) return null;
        // سند خرید خارج از چرخهٔ تحویل است؛ تصویر امضای تحویل اینجا لازم نیست.
        return await ToOrderDtoAsync(t, includeDeliverySignature: false);
    }

    /// <summary>
    /// تاریخچهٔ کامل قیمت خرید کالا از نخستین خرید. برخلاف «آخرین خرید»، همهٔ ردیف‌های
    /// خرید معتبر (به‌جز برگشت‌های خدماتی و اسناد افتتاحیه) را برمی‌گرداند — فهرست از
    /// جدیدترین خرید به قدیمی‌ترین، ولی تغییر هر ردیف نسبت به خرید قبلیِ خودش در زمان
    /// محاسبه می‌شود. تخفیف خرید به بهای خالص هر واحد تبدیل می‌شود تا همان مبنایی باشد
    /// که کنترل حداقل سود به کار می‌برد.
    /// </summary>
    public async Task<ProductPurchasePriceHistoryDto> GetPurchasePriceHistoryAsync(int productId, int take = 200)
    {
        if (productId <= 0) throw new InvalidOperationException("کالای تاریخچهٔ قیمت معتبر نیست.");
        take = Math.Clamp(take, 1, 500);
        var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId)
            ?? throw new InvalidOperationException("کالا یافت نشد.");
        var result = new ProductPurchasePriceHistoryDto
        {
            ProductId = product.Id, ProductName = product.Name, ProductCode = product.Code, Unit = product.Unit
        };
        // خدمات خرید انباری ندارند؛ تاریخچهٔ بهای خرید برایشان معنا ندارد.
        if (product.IsService) return result;

        // برگشت‌های خدماتی سهم انبار ندارند (NonStockReturn) و در تاریخچهٔ بهای خرید نمی‌آیند.
        // شماره/تاریخ/شرح سند نیز خوانده می‌شود تا اسناد افتتاحیه کنار گذاشته شوند.
        // ردیف‌ها ابتدا زمانی (قدیمی → جدید) چیده می‌شوند تا سقف «جدیدترین‌ها» و درصد
        // تغییر هر خرید نسبت به خرید قبلی درست حساب شود؛ معکوس‌سازی در پایان انجام می‌شود.
        var rows = (await (from l in _db.TransactionLines.AsNoTracking()
                           join t in _db.Transactions.AsNoTracking() on l.TransactionId equals t.Id
                           where l.ProductId == productId && !l.NonStockReturn && t.Type == TransactionType.Purchase
                           select new
                           {
                               LineId = l.Id, l.Quantity, l.Price, l.GrossAmount, l.DiscountAmount,
                               OrderId = t.Id, t.Number, t.Date, t.PartyId, t.WarehouseId, t.Description
                           }).ToListAsync())
            .Select(r => new PurchasePriceHistorySource
            {
                LineId = r.LineId, Quantity = r.Quantity, Price = r.Price, GrossAmount = r.GrossAmount,
                DiscountAmount = r.DiscountAmount, OrderId = r.OrderId, Number = r.Number, Date = r.Date,
                PartyId = r.PartyId, WarehouseId = r.WarehouseId, Description = r.Description
            })
            // اسناد افتتاحیه (ماندهٔ اول دوره) خرید واقعی از تأمین‌کننده نیستند.
            .Where(r => !IsOpeningDocument(r.Description))
            // سندهای هم‌روز با ترتیب شناسه (ترتیب ثبت) مرتب می‌شوند تا تغییر قیمت روزانه هم دیده شود.
            .OrderBy(r => r.Date.Date).ThenBy(r => r.OrderId).ThenBy(r => r.LineId)
            .ToList();

        result.TotalCount = rows.Count;
        // سقف ردیف‌ها برای پاسخ سبک: نزدیک‌ترین خریدها به امروز می‌مانند و «نخستین خرید»
        // جداگانه در خلاصه برمی‌گردد تا تاریخ شروع همیشه دیده شود.
        result.Truncated = rows.Count > take;
        var kept = result.Truncated ? rows.Skip(rows.Count - take).ToList() : rows;

        // خلاصهٔ نخستین/آخرین خرید ممکن است بیرون از فهرست کوتاه‌شده بیفتد؛ برای همان
        // ردیف‌ها هم نام تأمین‌کننده/انبار و مقدار برگشتی خوانده می‌شود تا خلاصه ناقص نباشد.
        var referenced = new List<PurchasePriceHistorySource>(kept);
        if (rows.Count > 0) { referenced.Add(rows[0]); referenced.Add(rows[^1]); }
        var partyIds = referenced.Where(r => r.PartyId.HasValue).Select(r => r.PartyId!.Value).Distinct().ToList();
        var parties = partyIds.Count == 0
            ? new Dictionary<int, string>()
            : await _db.Parties.AsNoTracking().Where(p => partyIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
        var warehouseIds = referenced.Select(r => r.WarehouseId).Distinct().ToList();
        var warehouses = warehouseIds.Count == 0
            ? new Dictionary<int, string>()
            : await _db.Warehouses.AsNoTracking().Where(w => warehouseIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Name);
        var returned = new Dictionary<int, decimal>();
        // برگشت فقط وقتی به این خرید نسبت داده می‌شود که سند برگشت واقعاً برگشتِ همان سند باشد.
        var orderOfLine = new Dictionary<int, int>();
        foreach (var source in referenced) orderOfLine[source.LineId] = source.OrderId;
        foreach (var chunk in orderOfLine.Keys.Chunk(500))
        {
            var part = await (from r in _db.Transactions.AsNoTracking()
                              join l in _db.TransactionLines.AsNoTracking() on r.Id equals l.TransactionId
                              where r.ReturnOfOrderId != null && l.ReturnOfLineId != null && chunk.Contains(l.ReturnOfLineId.Value)
                              select new { LineId = l.ReturnOfLineId!.Value, ReturnOrderId = r.ReturnOfOrderId!.Value, l.Quantity }).ToListAsync();
            foreach (var item in part)
                if (orderOfLine.TryGetValue(item.LineId, out var sourceOrder) && sourceOrder == item.ReturnOrderId)
                    returned[item.LineId] = returned.GetValueOrDefault(item.LineId) + item.Quantity;
        }

        ProductPurchasePriceHistoryRow? previous = null;
        foreach (var source in kept)
        {
            var row = ToPurchasePriceHistoryRow(source, parties, warehouses, returned);
            if (previous is not null && previous.UnitPrice > 0m)
            {
                row.ChangeFromPrevious = row.UnitPrice - previous.UnitPrice;
                row.ChangePercentFromPrevious = decimal.Round(
                    (row.UnitPrice - previous.UnitPrice) * 100m / previous.UnitPrice, 2);
            }
            previous = row;
            result.Rows.Add(row);
        }
        if (result.Rows.Count > 0)
        {
            // برچسب‌ها پیش از معکوس‌سازی روی ترتیب زمانی (قدیمی → جدید) گذاشته می‌شوند.
            // اگر سقف اعمال شده باشد، قدیمی‌ترین ردیفِ فهرست نخستین خرید واقعی نیست.
            result.Rows[0].IsFirst = !result.Truncated;
            result.Rows[^1].IsLast = true;
        }
        // نمایش از جدیدترین به قدیمی‌ترین؛ ترتیب زمانی فقط برای محاسبهٔ تغییر قیمت لازم بود.
        result.Rows.Reverse();

        // خلاصه روی همهٔ خریدها (نه فقط ردیف‌های نمایش‌داده‌شده) محاسبه می‌شود.
        var totalQuantity = rows.Where(r => r.Quantity > 0m).Sum(r => r.Quantity);
        result.AverageUnitCost = totalQuantity > 0m
            ? decimal.Round(rows.Where(r => r.Quantity > 0m)
                .Sum(r => Math.Max(0m, (r.GrossAmount ?? OrderLineAmounts.Gross(r.Quantity, r.Price)) - r.DiscountAmount))
                / totalQuantity, 2)
            : 0m;
        var unitPrices = rows.Select(r => r.Price).Where(price => price > 0m).ToList();
        if (unitPrices.Count > 0) { result.MinUnitPrice = unitPrices.Min(); result.MaxUnitPrice = unitPrices.Max(); }
        if (rows.Count > 0)
        {
            result.FirstPurchase = ToPurchasePriceHistoryRow(rows[0], parties, warehouses, returned);
            result.FirstPurchase.IsFirst = true;
            result.FirstPurchase.IsLast = rows.Count == 1;
            result.LastPurchase = rows.Count == 1 ? result.FirstPurchase
                : ToPurchasePriceHistoryRow(rows[^1], parties, warehouses, returned);
            if (rows.Count > 1) result.LastPurchase.IsLast = true;
        }
        return result;
    }

    /// <summary>ردیف خام خرید برای تاریخچهٔ قیمت؛ فقط ستون‌های لازم، بدون navigation.</summary>
    private sealed class PurchasePriceHistorySource
    {
        public int LineId { get; init; }
        public int OrderId { get; init; }
        public decimal Quantity { get; init; }
        public decimal Price { get; init; }
        public decimal? GrossAmount { get; init; }
        public decimal DiscountAmount { get; init; }
        public string Number { get; init; } = "";
        public DateTime Date { get; init; }
        public int? PartyId { get; init; }
        public int WarehouseId { get; init; }
        public string? Description { get; init; }
    }

    private static ProductPurchasePriceHistoryRow ToPurchasePriceHistoryRow(PurchasePriceHistorySource source,
        Dictionary<int, string> parties, Dictionary<int, string> warehouses, Dictionary<int, decimal> returned)
    {
        var gross = source.GrossAmount ?? OrderLineAmounts.Gross(source.Quantity, source.Price);
        // مبنای کنترل حداقل سود، بهای خالص پس از تخفیف خرید است.
        var net = Math.Max(0m, gross - source.DiscountAmount);
        return new ProductPurchasePriceHistoryRow
        {
            OrderId = source.OrderId,
            LineId = source.LineId,
            DocumentNumber = source.Number,
            Date = source.Date,
            PartyName = source.PartyId.HasValue ? parties.GetValueOrDefault(source.PartyId.Value) ?? "" : "",
            WarehouseName = warehouses.GetValueOrDefault(source.WarehouseId),
            Quantity = source.Quantity,
            UnitPrice = source.Price,
            NetAmount = net,
            NetUnitPrice = source.Quantity > 0m ? net / source.Quantity : null,
            ReturnedQuantity = returned.GetValueOrDefault(source.LineId)
        };
    }

    public async Task<decimal> SuggestPriceAsync(int productId, TransactionType type)
    {
        var p = await _db.Products.FindAsync(productId);
        if (p is null) return 0;
        if (type == TransactionType.Sale)
        {
            var prices = await ShopPricingService.ResolveAsync(_db, new[] { productId }, DateTime.Today);
            return prices.TryGetValue(productId, out var price) ? price.Price : 0m;
        }
        return p.PurchasePrice;
    }

    // =============================== کاردکس ===============================

    public async Task<List<KardexRow>> GetKardexAsync(int productId, int? warehouseId, DateTime? from, DateTime? to, Paging.Request? pagination = null)
    {
        DateRangeFilter.EnsureValid(from, to);
        // دو کالای ساختگی افتتاحیه (OPN-SVC/OPN-GDS) گردش انبار واقعی ندارند؛ «فروش/خرید»
        // آن‌ها در کاردکس فقط جای‌گیرندهٔ ماندهٔ افتتاح حساب است. سند موجودی اولیهٔ واقعی
        // ([OPENING:STOCK] با کالای واقعی) همچنان در کاردکس می‌ماند.
        var isOpeningPlaceholder = await _db.Products.AsNoTracking()
            .AnyAsync(p => p.Id == productId &&
                (p.Code == OpeningBalanceEdit.ServiceProductCode || p.Code == OpeningBalanceEdit.GoodsProductCode));
        if (isOpeningPlaceholder) return new List<KardexRow>();
        var source = _db.Transactions.AsNoTracking()
            .Where(t => !warehouseId.HasValue || t.WarehouseId == warehouseId.Value)
            .SelectMany(t => t.Lines.Where(l => l.ProductId == productId && !l.NonStockReturn), (t, l) => new
            {
                TransactionId = t.Id, LineId = l.Id, t.Date, t.CreatedAt, t.Type, t.Number, t.PartyId, t.Description,
                l.Quantity, l.Price, l.UnitCostSnapshot,
                SourceDate = t.ReturnOfOrderId.HasValue
                    ? _db.Transactions.Where(s => s.Id == t.ReturnOfOrderId.Value).Select(s => (DateTime?)s.Date).FirstOrDefault()
                    : t.Type == TransactionType.SaleReturn
                        ? _db.SaleChequeReturns.Where(r => r.ReturnTransactionId == t.Id)
                              .Select(r => (DateTime?)r.SaleTransaction.Date).FirstOrDefault()
                          ?? _db.SaleChequeCancellations.Where(c => c.ReturnTransactionId == t.Id)
                              .Select(c => (DateTime?)c.SaleTransaction.Date).FirstOrDefault()
                        : null
            });
        // Old returns were saved at 00:00 and could therefore sort before a same-day
        // invoice at 14:11. Recover a valid persisted registration time, or at least
        // floor the sort key at the source invoice. Display never invents a clock time.
        var chronological = source.Select(r => new
        {
            r.TransactionId, r.LineId, r.Date, r.CreatedAt, r.Type, r.Number, r.PartyId, r.Description,
            r.Quantity, r.Price, r.UnitCostSnapshot,
            SourceFloor = r.SourceDate.HasValue && r.Date < r.SourceDate.Value && r.Date.Date == r.SourceDate.Value.Date
                ? r.SourceDate : null
        }).Select(r => new
        {
            r.TransactionId, r.LineId, r.Type, r.Number, r.PartyId, r.Description, r.Quantity, r.Price, r.UnitCostSnapshot,
            SortDate = r.SourceFloor.HasValue
                ? r.CreatedAt.Date == r.Date.Date && r.CreatedAt >= r.SourceFloor.Value ? r.CreatedAt : r.SourceFloor.Value
                : r.Date,
            DisplayDate = r.SourceFloor.HasValue && r.CreatedAt.Date == r.Date.Date && r.CreatedAt >= r.SourceFloor.Value
                ? r.CreatedAt : r.Date
        });
        var filtered = chronological;
        if (from.HasValue) { var start = from.Value.Date; filtered = filtered.Where(r => r.SortDate >= start); }
        if (to.HasValue && to.Value.Date < DateTime.MaxValue.Date)
        {
            var end = to.Value.Date.AddDays(1);
            filtered = filtered.Where(r => r.SortDate < end);
        }
        var selected = await filtered.OrderBy(r => r.SortDate).ThenBy(r => r.TransactionId).ThenBy(r => r.LineId)
            .ToPageListAsync(pagination);
        if (selected.Count == 0) return new();

        // The first row's opening balance includes history before both the date
        // filter and offset. Adjustment/Initial replace (rather than add to) stock.
        // Use the exact same chronology as the visible rows, including legacy returns.
        var first = selected[0];
        var preceding = chronological.Where(r => r.SortDate < first.SortDate || (r.SortDate == first.SortDate &&
            (r.TransactionId < first.TransactionId || (r.TransactionId == first.TransactionId && r.LineId < first.LineId))));
        var reset = await preceding.Where(r => r.Type != TransactionType.Sale && r.Type != TransactionType.WarrantyOut && r.Type != TransactionType.Scrap && r.Type != TransactionType.PurchaseReturn && r.Type != TransactionType.Purchase && r.Type != TransactionType.SaleReturn && r.Type != TransactionType.ScrapReturn)
            .OrderByDescending(r => r.SortDate).ThenByDescending(r => r.TransactionId).ThenByDescending(r => r.LineId)
            .FirstOrDefaultAsync();
        decimal balance = reset?.Quantity ?? 0;
        if (reset != null)
            preceding = preceding.Where(r => r.SortDate > reset.SortDate || (r.SortDate == reset.SortDate &&
                (r.TransactionId > reset.TransactionId || (r.TransactionId == reset.TransactionId && r.LineId > reset.LineId))));
        var deltas = preceding.Where(r => r.Type == TransactionType.Sale || r.Type == TransactionType.WarrantyOut || r.Type == TransactionType.Scrap || r.Type == TransactionType.PurchaseReturn || r.Type == TransactionType.Purchase || r.Type == TransactionType.SaleReturn || r.Type == TransactionType.ScrapReturn)
            .Select(r => r.Type == TransactionType.Sale || r.Type == TransactionType.WarrantyOut || r.Type == TransactionType.Scrap || r.Type == TransactionType.PurchaseReturn ? -r.Quantity : r.Quantity);
        balance += _db.Database.IsSqlite()
            ? (decimal)Math.Round(await deltas.SumAsync(q => (double?)q) ?? 0, 3)
            : await deltas.SumAsync(q => (decimal?)q) ?? 0m;

        var partyIds = selected.Where(r => r.PartyId.HasValue).Select(r => r.PartyId!.Value).Distinct().ToList();
        var parties = await _db.Parties.AsNoTracking().Where(p => partyIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
        var rows = new List<KardexRow>();
        foreach (var r in selected)
        {
            decimal inQty = 0, outQty = 0;
            if (r.Type is TransactionType.Sale or TransactionType.PurchaseReturn or TransactionType.WarrantyOut or TransactionType.Scrap) { outQty = r.Quantity; balance -= r.Quantity; }
            else if (r.Type == TransactionType.Purchase || r.Type == TransactionType.SaleReturn || r.Type == TransactionType.ScrapReturn) { inQty = r.Quantity; balance += r.Quantity; }
            else
            {
                var delta = r.Quantity - balance;
                if (delta >= 0) inQty = delta; else outQty = -delta;
                balance = r.Quantity;
            }
            rows.Add(new KardexRow
            {
                Date = r.DisplayDate, Type = r.Type, DocumentNo = r.Number,
                PartyName = r.PartyId.HasValue && parties.TryGetValue(r.PartyId.Value, out var name) ? name : "",
                Description = r.Description ?? "", InQty = inQty, OutQty = outQty,
                Balance = balance, UnitPrice = r.Type is TransactionType.WarrantyOut or TransactionType.SaleReturn or TransactionType.Scrap or TransactionType.ScrapReturn ? (r.UnitCostSnapshot ?? r.Price) : r.Price
            });
        }
        return rows;
    }

    // =============================== نقطه سفارش ===============================

    public async Task<List<ReorderItem>> GetReorderAsync(int? warehouseId, Paging.Request? pagination = null)
    {
        var products = _db.Products.AsNoTracking().Where(p => p.IsActive && p.ReorderPoint > 0);
        var stocks = _db.Stocks.AsNoTracking().Where(s => !warehouseId.HasValue || s.WarehouseId == warehouseId.Value);
        if (_db.Database.IsSqlite())
        {
            // SQLite has no decimal SUM. Quantities are stored at three decimal places.
            var quantities = products.Select(p => new
            {
                Product = p,
                Quantity = Math.Round(stocks.Where(s => s.ProductId == p.Id).Sum(s => (double?)s.Quantity) ?? 0, 3)
            });
            return await quantities.Where(x => x.Quantity <= (double)x.Product.ReorderPoint)
                .OrderByDescending(x => (double)x.Product.ReorderPoint - x.Quantity).ThenBy(x => x.Product.Id)
                .Select(x => new ReorderItem
                {
                    ProductId = x.Product.Id, ProductCode = x.Product.Code, ProductName = x.Product.Name,
                    Unit = x.Product.Unit, Category = x.Product.Category, ReorderPoint = x.Product.ReorderPoint,
                    MaxStock = x.Product.MaxStock, TotalStock = (decimal)x.Quantity
                }).ToPageListAsync(pagination);
        }
        var query = products.Select(p => new
        {
            Product = p,
            Quantity = stocks.Where(s => s.ProductId == p.Id).Sum(s => (decimal?)s.Quantity) ?? 0m
        });
        return await query.Where(x => x.Quantity <= x.Product.ReorderPoint)
            .OrderByDescending(x => x.Product.ReorderPoint - x.Quantity).ThenBy(x => x.Product.Id)
            .Select(x => new ReorderItem
            {
                ProductId = x.Product.Id, ProductCode = x.Product.Code, ProductName = x.Product.Name,
                Unit = x.Product.Unit, Category = x.Product.Category, ReorderPoint = x.Product.ReorderPoint,
                MaxStock = x.Product.MaxStock, TotalStock = x.Quantity
            }).ToPageListAsync(pagination);
    }

    // =============================== داشبورد ===============================

    private async Task<Dictionary<int, decimal>> LoadSaleChequeIncomesAsync(DateTime? from = null)
    {
        var query = _db.SaleChequeCharges.AsNoTracking()
            .Where(c => c.Transaction.Type == TransactionType.Sale);
        if (from.HasValue) query = query.Where(c => c.Transaction.Date >= from.Value);
        return await query.ToDictionaryAsync(c => c.TransactionId, c => c.Amount);
    }

    private static decimal GoodsAmount(Db.Transaction sale, IReadOnlyDictionary<int, decimal> incomes)
        => SaleChequeChargeMath.GoodsTotal(sale.Amount, incomes.GetValueOrDefault(sale.Id));

    public async Task<DashboardSummary> GetDashboardAsync()
    {
        var now = DateTime.Now;
        var products = await _db.Products.CountAsync();
        var warehouses = await _db.Warehouses.CountAsync();
        var customers = await _db.Parties.CountAsync(p => p.Type == PartyType.Customer);
        var suppliers = await _db.Parties.CountAsync(p => p.Type == PartyType.Supplier);

        var stocks = await _db.Stocks.ToListAsync();
        var productList = await _db.Products.Where(p => p.IsActive).ToListAsync();
        int below = 0;
        foreach (var p in productList.Where(p => p.ReorderPoint > 0))
        {
            var qty = stocks.Where(s => s.ProductId == p.Id).Sum(s => s.Quantity);
            if (qty <= p.ReorderPoint) below++;
        }

        var invValue = stocks.Sum(s => s.Quantity * s.AvgCost);

        // اسناد افتتاحیه ([OPENING:...]، شرح‌های قدیمی یا کالای ساختگی OPN) ماندهٔ اول دوره‌اند
        // نه خرید/فروش واقعی؛ از KPI امروز/ماه داشبورد کنار گذاشته می‌شوند تا ثبت افتتاح حساب
        // فروش امروز را متورم نکند. قاعده همان OpeningBalanceEdit.StrictSectionOf است.
        var txns = await _db.Transactions
            .Where(t => !((t.Description != null &&
                    (t.Description.StartsWith("[OPENING:") ||
                     t.Description == "مانده اقساط بدهی باز اول دوره" ||
                     t.Description == "موجودی اولیه اول دوره انبار")) ||
                t.Lines.Any(l => _db.Products.Any(p => p.Id == l.ProductId &&
                    (p.Code == "OPN-SVC" || p.Code == "OPN-GDS")))))
            .ToListAsync();
        var chequeIncomes = await LoadSaleChequeIncomesAsync();
        var todaySales = txns.Where(t => t.Type == TransactionType.Sale && t.Date.Date == now.Date).Sum(t => GoodsAmount(t, chequeIncomes))
                       - txns.Where(t => t.Type == TransactionType.SaleReturn && t.Date.Date == now.Date).Sum(t => t.Amount);
        var todayPurchases = txns.Where(t => t.Type == TransactionType.Purchase && t.Date.Date == now.Date).Sum(t => t.Amount)
                           - txns.Where(t => t.Type == TransactionType.PurchaseReturn && t.Date.Date == now.Date).Sum(t => t.Amount);

        var (jy, jm, _) = PersianDate.FromGregorian(now);
        var monthStart = PersianDate.ToGregorian(jy, jm, 1);
        var monthEnd = PersianDate.ToGregorian(jm == 12 ? jy + 1 : jy, jm == 12 ? 1 : jm + 1, 1).AddDays(-1);

        var monthSales = txns.Where(t => t.Type == TransactionType.Sale && t.Date >= monthStart && t.Date <= monthEnd).Sum(t => GoodsAmount(t, chequeIncomes))
                       - txns.Where(t => t.Type == TransactionType.SaleReturn && t.Date >= monthStart && t.Date <= monthEnd).Sum(t => t.Amount);
        var monthPurchases = txns.Where(t => t.Type == TransactionType.Purchase && t.Date >= monthStart && t.Date <= monthEnd).Sum(t => t.Amount)
                           - txns.Where(t => t.Type == TransactionType.PurchaseReturn && t.Date >= monthStart && t.Date <= monthEnd).Sum(t => t.Amount);

        return new DashboardSummary
        {
            ProductCount = products,
            WarehouseCount = warehouses,
            CustomerCount = customers,
            SupplierCount = suppliers,
            BelowReorderCount = below,
            InventoryValue = invValue,
            TodaySales = todaySales,
            TodayPurchases = todayPurchases,
            MonthSales = monthSales,
            MonthPurchases = monthPurchases,
            LowStockThreshold = 0
        };
    }

    public async Task<List<RecentActivity>> GetRecentAsync(int count)
    {
        // اسناد افتتاحیه ([OPENING:...]، شرح‌های قدیمی یا کالای ساختگی OPN) فروش/خرید واقعی
        // نیستند؛ در فید «فعالیت‌های اخیر» هم به‌عنوان سند عادی نشان داده نمی‌شوند تا با
        // لیست فاکتورها و داشبورد یکسان رفتار کنند. سابقهٔ کامل آن‌ها در ماژول افتتاح حساب است.
        var txns = await _db.Transactions
            .Where(t => !((t.Description != null &&
                    (t.Description.StartsWith("[OPENING:") ||
                     t.Description == "مانده اقساط بدهی باز اول دوره" ||
                     t.Description == "موجودی اولیه اول دوره انبار")) ||
                t.Lines.Any(l => _db.Products.Any(p => p.Id == l.ProductId &&
                    (p.Code == "OPN-SVC" || p.Code == "OPN-GDS")))))
            .OrderByDescending(t => t.Date).ThenByDescending(t => t.Id).Take(count).ToListAsync();
        var parties = await _db.Parties.ToDictionaryAsync(p => p.Id);

        return txns.Select(t => new RecentActivity
        {
            Date = t.Date,
            Type = t.Type.ToString(),
            Number = t.Number,
            PartyName = t.PartyId.HasValue && parties.TryGetValue(t.PartyId.Value, out var p) ? p.Name : "",
            Amount = t.Amount
        }).ToList();
    }

    /// <summary>خروج قطعات تحویل‌شده گارانتی بدون فروش، وجه، پورسانت یا درآمد.</summary>
    public async Task<int?> ConsumeWarrantyStockAsync(int warehouseId, int partyId, string warrantyNumber, DateTime at,
        IReadOnlyCollection<ShopWarrantyItemDto> supplied)
    {
        var tx = _db.Database.CurrentTransaction;
        if (tx is null || tx.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("خروج گارانتی باید در تراکنش سریال‌پذیر پذیرش انجام شود.");
        if (supplied.Count == 0) return null;
        if (warehouseId <= 0 || partyId <= 0 || at == default || string.IsNullOrWhiteSpace(warrantyNumber) ||
            supplied.Any(i => i.ProductId is not > 0 || !i.Supplied || i.Quantity <= 0 ||
                i.Quantity != decimal.Round(i.Quantity, 2) || i.UnitCost < 0 ||
                i.UnitCost > 9999999999999999.99m || decimal.Round(i.UnitCost, 2) != i.UnitCost))
            throw new InvalidOperationException("مشخصات کالای مصرف‌شده گارانتی معتبر نیست.");
        var ids = supplied.Select(i => i.ProductId!.Value).Distinct().ToList();
        var products = await _db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var cmd = new OrderCommand { Type = TransactionType.WarrantyOut, WarehouseId = warehouseId, PartyId = partyId,
            Lines = supplied.Select(i => new OrderLineInput { ProductId = i.ProductId!.Value, Quantity = i.Quantity, Price = 0 }).ToList() };
        await ValidateOrderReferencesAsync(cmd, ids, products.Count);
        if (products.Values.Any(p => p.IsService || !p.IsActive || (p.WarehouseId is > 0 && p.WarehouseId != warehouseId)))
            throw new InvalidOperationException("کالای مصرف‌شده باید کالای فعال و متعلق به انبار انتخاب‌شده باشد.");
        await ValidateShopLineRulesAsync(cmd, products);
        if (await _db.Transactions.AnyAsync(t => t.WarehouseId == warehouseId && t.Date > at && t.Lines.Any(l => ids.Contains(l.ProductId))))
            throw new InvalidOperationException("برای کالای گارانتی گردش آینده ثبت شده است؛ پیش از خروج، ترتیب موجودی را بررسی کنید.");
        var asOfStock = await GetStockQuantitiesAsOfAsync(at, warehouseId, ids);
        foreach (var group in supplied.GroupBy(i => i.ProductId!.Value))
        {
            var available = asOfStock.TryGetValue((warehouseId, group.Key), out var aq) ? aq : 0m;
            if (available < group.Sum(i => i.Quantity))
                throw new InvalidOperationException($"موجودی «{products[group.Key].Name}» برای خروج گارانتی کافی نیست.");
        }
        var movement = new Db.Transaction
        {
            Type = TransactionType.WarrantyOut, Number = $"WG-{warrantyNumber}", Date = at,
            WarehouseId = warehouseId, PartyId = partyId, Description = $"خروج گارانتی — پذیرش {warrantyNumber}",
            Amount = 0m, CashAmount = 0m, SettledAmount = 0m, ShopCashLedgerEnabled = false,
            Lines = supplied.Select(i => new Db.TransactionLine { ProductId = i.ProductId!.Value,
                Quantity = i.Quantity, Price = 0m, UnitCostSnapshot = i.UnitCost, Description = i.Description }).ToList()
        };
        _db.Transactions.Add(movement);
        await _db.SaveChangesAsync();
        foreach (var id in ids) await RecalcStockAsync(warehouseId, id);
        await _db.SaveChangesAsync();
        await EnsureNoNegativeStockAsync(ids.Select(id => (warehouseId, id)));
        return movement.Id;
    }

    // =============================== ابزار ===============================

    /// <summary>
    /// اعتبارسنجی و اعمال اطلاعات پرداخت روی سند فروش (نقدی/نسیه/چک/اقساط).
    /// پرداخت ترکیبی: در نسیه/چک/اقساط می‌توان «پیش‌دریافت نقدی» هم داشت؛
    /// در این حالت جمع چک‌ها/اقساط باید برابر «مبلغ فاکتور منهای نقد» باشد.
    /// </summary>
    /// <summary>
    /// ثبت پرداخت سند (خرید/فروش) به‌صورت «ترکیبی»:
    /// هر سند می‌تواند هم‌زمان چند جزء داشته باشد — نقد (پیش‌دریافت) + چند چک + چند قسط.
    /// اگر جمع اجزا کمتر از مبلغ سند باشد، مابقی «نسیه» با تاریخ سررسید ثبت می‌شود؛
    /// اگر بیشتر باشد، مازاد همان سود مدت‌دار (چک/اقساط) است و پذیرفته می‌شود.
    /// روش پرداخت مؤثر خودکار تعیین می‌شود: تک‌جزء ⇒ همان جزء، چندجزء ⇒ Mixed.
    /// </summary>
    private async Task ValidateShopLineRulesAsync(OrderCommand cmd, Dictionary<int, Db.Product> products,
        IReadOnlyDictionary<int, Db.TransactionLine>? originals = null)
    {
        var existingIds = cmd.Lines.Where(l => l.Id > 0).Select(l => l.Id).ToList();
        if (existingIds.Count != existingIds.Distinct().Count())
            throw new InvalidOperationException("شناسه سطر فاکتور تکراری است.");
        var rules = await ResolveUnitRulesAsync(products.Values);
        foreach (var line in cmd.Lines)
        {
            var old = originals is not null && originals.TryGetValue(line.Id, out var saved) ? saved : null;
            if (line.Quantity > ShopInvoiceAmounts.MaximumQuantity &&
                !(old is not null && old.ProductId == line.ProductId && old.Quantity == line.Quantity))
                throw new InvalidOperationException("مقدار سطر خارج از محدوده قابل ثبت است.");
            if (!ShopInvoiceLineMath.SameBasis(line, old) && !ShopInvoiceAmounts.IsWholePrice(line.Price))
                throw new InvalidOperationException("قیمت هر سطر باید عددی غیرمنفی و بدون اعشار، به ریال صحیح باشد.");
            if (!products.TryGetValue(line.ProductId, out var product) || product.IsService) continue;
            // Preserve a historical quantity only when that same product and quantity remain unchanged.
            if (old is not null && old.ProductId == line.ProductId && old.Quantity == line.Quantity) continue;
            var allows = UnitRule(product, rules);
            if (!allows.HasValue)
                throw new InvalidOperationException($"نوع مقدار واحد «{product.Unit}» برای «{product.Name}» مشخص نیست؛ آن را در واحدهای شمارش تعیین کنید.");
            if (!allows.Value && !ShopQuantityRules.IsWhole(line.Quantity))
                throw new InvalidOperationException($"مقدار «{product.Name}» با واحد «{product.Unit}» باید عدد صحیح باشد.");
        }
    }

    private static void ValidateTaxedLinePrecision(IEnumerable<OrderLineInput> lines)
    {
        // SQL Server stores price and discount percent with two decimals. Reject values
        // which would otherwise make the persisted line disagree with its VAT snapshot.
        if (lines.Any(l => l.VatValue.GetValueOrDefault() > 0 &&
            (l.Price != decimal.Round(l.Price, 2) || (!l.DiscountIsAmount && l.DiscountPercent != decimal.Round(l.DiscountPercent, 2)))))
            throw new InvalidOperationException("در سطر مشمول ارزش افزوده، قیمت و درصد تخفیف حداکثر دو رقم اعشار دارند.");
    }

    private async Task ValidateOrderReferencesAsync(OrderCommand cmd, IReadOnlyCollection<int> productIds, int visibleProductCount)
    {
        if (visibleProductCount != productIds.Count || productIds.Any(id => id <= 0))
            throw new InvalidOperationException("یکی از کالاها متعلق به شرکت جاری نیست یا یافت نشد.");
        if (!await _db.Warehouses.AnyAsync(w => w.Id == cmd.WarehouseId) || !await _db.Parties.AnyAsync(p => p.Id == cmd.PartyId))
            throw new InvalidOperationException("انبار یا طرف حساب متعلق به شرکت جاری نیست یا یافت نشد.");
        if (cmd.ReferrerId is > 0 && !await _db.Referrers.AnyAsync(r => r.Id == cmd.ReferrerId))
            throw new InvalidOperationException("معرف متعلق به شرکت جاری نیست یا یافت نشد.");
        var accounts = cmd.Cheques.Where(c => c.TrsAccountId is > 0).Select(c => c.TrsAccountId!.Value).Distinct().ToList();
        foreach (var id in accounts)
        {
            var account = await _db.TrsAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id && a.IsActive)
                ?? throw new InvalidOperationException("حساب بانکی چک فعال نیست یا یافت نشد.");
            await SaleChequeTreasuryGuard.VerifyCompanyOwnershipAsync(_db, account,
                _db.ActiveCompanyId is > 0 ? _db.ActiveCompanyId : _db.ResolveDefaultCompanyId());
        }
    }

    /// <summary>
    /// آیا این سند، سند «افتتاحیه» است؟ اسناد افتتاحیه ([OPENING:STOCK] / [OPENING:PARTY] /
    /// [OPENING:INSTALLMENT]) فقط برای ثبت ماندهٔ اول دوره‌اند و پول نقد جابه‌جا نمی‌کنند؛
    /// بنابراین نه گردش نقدی/خزانه دارند و نه در بررسی «تطبیق نقدی» گرفتار می‌شوند.
    /// </summary>
    private static bool IsOpeningDocument(string? description)
        => !string.IsNullOrWhiteSpace(description)
           && description.TrimStart().StartsWith("[OPENING:", StringComparison.Ordinal);

    private static void ApplyPayment(Db.Transaction txn, OrderCommand cmd, decimal total)
    {
        if (txn.Type == TransactionType.Purchase)
        {
            if (!ShopInvoiceAmounts.IsWholePrice(total))
                throw new InvalidOperationException("مبلغ قابل پرداخت خرید باید به ریال صحیح و در محدودهٔ مجاز باشد.");
            if (!ShopInvoiceAmounts.IsWholePrice(cmd.CashAmount) || cmd.Cheques.Any(c => !ShopInvoiceAmounts.IsWholePrice(c.Amount)) ||
                cmd.Installments.Any(i => !ShopInvoiceAmounts.IsWholePrice(i.Amount)))
                throw new InvalidOperationException("مبلغ نقد، هر چک و هر قسط خرید باید به ریال صحیح و بدون اعشار باشد.");
        }

        txn.TrsAccountId = cmd.TrsAccountId > 0 ? cmd.TrsAccountId : null;
        txn.CashType = null;
        txn.CashAmount = 0;
        txn.DueDate = null;
        txn.SettledAmount = 0;
        // Preserve a known original date only for the same persisted cheque ID.
        // For legacy clients that omit IDs on edits, do not invent historical dates.
        var originalDueDates = txn.Cheques.Where(c => c.Id > 0).ToDictionary(c => c.Id, c => c.OriginalDueDate);
        txn.Cheques.Clear();
        txn.Installments.Clear();

        // ---------- ۱) جزء نقدی ----------
        // انتخاب صریح «نقدی» یعنی تمام مبلغ نقد است؛ در بقیهٔ روش‌ها نقد یک جزء اختیاری است.
        // جزء نقدی مثل قبل محاسبه می‌شود؛ برای سند افتتاحیه فقط «گردش نقدی/خزانه» ساخته
        // نمی‌شود (trackShopCash=false) و در بررسی تطبیق نقدی هم مستثناست، وگرنه مبلغ
        // پرداخت از مبلغ سند کمتر می‌شد و سرور نسیه می‌خواست.
        var cash = cmd.PaymentMethod == PaymentMethod.Cash ? total : Math.Max(0, cmd.CashAmount);
        if (cmd.PaymentMethod != PaymentMethod.Cash && cash > 0 && cash >= total && total > 0)
            throw new InvalidOperationException("پیش‌دریافت نقدی نمی‌تواند برابر یا بیشتر از مبلغ فاکتور باشد؛ در این صورت روش پرداخت را «نقدی» انتخاب کنید.");

        // ---------- ۲) جزء چک ----------
        var chequeSum = 0m;
        foreach (var c in cmd.Cheques)
        {
            if (string.IsNullOrWhiteSpace(c.Number))
                throw new InvalidOperationException("شماره چک را وارد کنید.");
            if (c.Amount <= 0)
                throw new InvalidOperationException("مبلغ چک باید بزرگ‌تر از صفر باشد.");
            if (c.DueDate == default)
                throw new InvalidOperationException("تاریخ سررسید چک را وارد کنید.");
            chequeSum += c.Amount;
            txn.Cheques.Add(new Db.Cheque
            {
                Number = c.Number.Trim(),
                TrsAccountId = c.TrsAccountId > 0 ? c.TrsAccountId : null,
                BankName = string.IsNullOrWhiteSpace(c.BankName) ? null : c.BankName.Trim(),
                AccountInfo = string.IsNullOrWhiteSpace(c.AccountInfo) ? null : c.AccountInfo.Trim(),
                OwnerName = string.IsNullOrWhiteSpace(c.OwnerName) ? null : c.OwnerName.Trim(),
                Amount = c.Amount,
                DueDate = c.DueDate.Date,
                OriginalDueDate = txn.Id == 0 ? c.DueDate.Date :
                    c.Id > 0 && originalDueDates.TryGetValue(c.Id, out var originalDate) ? originalDate : null,
                IsCleared = c.IsCleared,
                ClearedAt = c.IsCleared ? (c.ClearedAt ?? DateTime.Now) : null,
                Note = string.IsNullOrWhiteSpace(c.Note) ? null : c.Note.Trim(),
                CreatedAt = DateTime.Now
            });
        }
        if (cmd.PaymentMethod == PaymentMethod.Cheque && txn.Cheques.Count == 0)
            throw new InvalidOperationException("حداقل یک چک ثبت کنید.");

        // ---------- ۳) جزء اقساط ----------
        var instSum = 0m;
        var no = 1;
        foreach (var i in cmd.Installments.OrderBy(x => x.DueDate))
        {
            if (i.Amount <= 0)
                throw new InvalidOperationException("مبلغ هر قسط باید بزرگ‌تر از صفر باشد.");
            if (i.DueDate == default)
                throw new InvalidOperationException("تاریخ سررسید هر قسط را وارد کنید.");
            instSum += i.Amount;
            txn.Installments.Add(new Db.InstallmentLine
            {
                No = no++,
                Amount = i.Amount,
                DueDate = i.DueDate.Date,
                IsPaid = i.IsPaid,
                PaidAt = i.IsPaid ? (i.PaidAt ?? DateTime.Now) : null,
                CreatedAt = DateTime.Now
            });
        }
        if (cmd.PaymentMethod == PaymentMethod.Installment && txn.Installments.Count == 0)
            throw new InvalidOperationException("حداقل یک قسط تعریف کنید.");

        // ---------- ۴) باقی‌مانده = نسیه ----------
        var paid = cash + chequeSum + instSum;
        var remainder = total - paid;
        var creditRemainder = remainder > (cmd.IsWarrantyInvoice ? 0m : PaymentMix.Tolerance) ? remainder : 0;

        if (creditRemainder > 0)
        {
            if (!cmd.DueDate.HasValue)
                throw new InvalidOperationException(
                    $"جمع پرداخت‌ها ({paid:#,0}) کمتر از مبلغ سند ({total:#,0}) است؛ " +
                    "برای ثبت مابقی به‌صورت نسیه، تاریخ سررسید نسیه را وارد کنید.");
            txn.DueDate = cmd.DueDate.Value.Date;
        }

        // ---------- ۵) ثبت اجزای نقدی و روش مؤثر ----------
        if (cash > 0)
        {
            txn.CashAmount = cash;
            txn.CashType = cmd.CashType ?? Inventory.Shared.CashType.Cash;
            txn.SettledAmount = cash; // بخش نقدی همان ابتدا تسویه شده است
        }
        else if (cmd.PaymentMethod == PaymentMethod.Cash)
        {
            txn.CashType = cmd.CashType ?? Inventory.Shared.CashType.Cash;
        }

        // Missing values from older clients preserve an existing reference on edits.
        var reference = cmd.CashTrackingNumber?.Trim();
        if (reference?.Length > 100) throw new InvalidOperationException("شماره پیگیری حداکثر ۱۰۰ نویسه است.");
        txn.CashTrackingNumber = txn.Type == TransactionType.Sale && cash > 0 && txn.CashType == CashType.CardTransfer
            ? reference ?? txn.CashTrackingNumber : null;
        txn.PaymentMethod = PaymentMix.Derive(cash, chequeSum, instSum, creditRemainder);
    }

    public async Task<AdminDashboard> GetAdminDashboardAsync()
    {
        var now = DateTime.Now;
        var today = now.Date;
        var tomorrow = today.AddDays(1);

        // بازه‌های شمسی: هفته از شنبه، ماه از ۱ ماه شمسی، فصل از ماه ۱/۴/۷/۱۰
        var dow = (int)today.DayOfWeek; // Saturday=6
        var weekStart = today.AddDays(-((dow + 1) % 7));
        var (jy, jm, _) = PersianDate.FromGregorian(today);
        var monthStart = PersianDate.ToGregorian(jy, jm, 1);
        var quarterFirstMonth = jm <= 3 ? 1 : jm <= 6 ? 4 : jm <= 9 ? 7 : 10;
        var quarterStart = PersianDate.ToGregorian(jy, quarterFirstMonth, 1);
        var m6y = jy; var m6m = jm;
        for (var i = 0; i < 5; i++) { m6m--; if (m6m == 0) { m6m = 12; m6y--; } }
        var sixMonthStart = PersianDate.ToGregorian(m6y, m6m, 1);
        var chequeIncomes = await LoadSaleChequeIncomesAsync(sixMonthStart < quarterStart ? sixMonthStart : quarterStart);

        // A week or the 30-day window may cross the current Persian quarter boundary.
        var salesStart = new[] { quarterStart, weekStart, today.AddDays(-29) }.Min();
        // اسناد افتتاحیه ([OPENING:...]، شرح‌های قدیمی یا کالای ساختگی OPN) فروش واقعی نیستند؛
        // از همهٔ ارقام فروش/سود/روند داشبورد مالی کنار گذاشته می‌شوند تا ثبت افتتاح حساب
        // سود امروز/هفته/ماه/فصل را متورم نکند. قاعده: OpeningBalanceEdit.StrictSectionOf.
        var sales = await _db.Transactions
            .Include(t => t.Cheques)
            .Include(t => t.Installments)
            .Where(t => t.Type == TransactionType.Sale && t.Date >= salesStart && t.Date < tomorrow &&
                !((t.Description != null &&
                    (t.Description.StartsWith("[OPENING:") ||
                     t.Description == "مانده اقساط بدهی باز اول دوره" ||
                     t.Description == "موجودی اولیه اول دوره انبار")) ||
                t.Lines.Any(l => _db.Products.Any(p => p.Id == l.ProductId &&
                    (p.Code == "OPN-SVC" || p.Code == "OPN-GDS")))))
            .ToListAsync();
        var returnsQuarter = await _db.Transactions.AsNoTracking()
            .Where(t => t.Type == TransactionType.SaleReturn && t.Date >= salesStart && t.Date < tomorrow)
            .ToListAsync();

        var dash = new AdminDashboard
        {
            SalesToday = sales.Where(t => t.Date.Date == today).Sum(t => GoodsAmount(t, chequeIncomes)) - returnsQuarter.Where(r => r.Date.Date == today).Sum(r => r.Amount),
            SalesWeek = sales.Where(t => t.Date >= weekStart).Sum(t => GoodsAmount(t, chequeIncomes)) - returnsQuarter.Where(r => r.Date >= weekStart).Sum(r => r.Amount),
            SalesMonth = sales.Where(t => t.Date >= monthStart).Sum(t => GoodsAmount(t, chequeIncomes)) - returnsQuarter.Where(r => r.Date >= monthStart).Sum(r => r.Amount),
            SalesQuarter = sales.Where(t => t.Date >= quarterStart).Sum(t => GoodsAmount(t, chequeIncomes))
        };
        dash.SalesQuarter -= returnsQuarter.Where(r => r.Date >= quarterStart).Sum(r => r.Amount);

        // سود دوره‌ای بعد از محاسبه profitById (پایین‌تر) انجام می‌شود

        // ---------- داده نمودارها ----------
        // روند ۳۰ روز اخیر (فروش + سود) — سود از GetOrderAsync قبلاً برای فصل محاسبه شده؛
        // بازهٔ خواندن از ابتدای فصل یا ۲۹ روز قبل (هرکدام قدیمی‌تر است) شروع می‌شود.
        var profitById = new Dictionary<int, decimal>();
        foreach (var t in sales)
        {
            var o = await GetOrderAsync(t.Id);
            profitById[t.Id] = o?.TotalProfit ?? 0;
        }

        // سود دوره‌ای (با روش قیمت‌گذاری تنظیمات)
        foreach (var t in sales)
        {
            var profit = profitById.TryGetValue(t.Id, out var pv0) ? pv0 : 0;
            if (t.Date.Date == today) dash.ProfitToday += profit;
            if (t.Date >= weekStart) dash.ProfitWeek += profit;
            if (t.Date >= monthStart) dash.ProfitMonth += profit;
            if (t.Date >= quarterStart) dash.ProfitQuarter += profit;
        }

        for (var d = 29; d >= 0; d--)
        {
            var day = today.AddDays(-d);
            var dayTxns = sales.Where(t => t.Date.Date == day).ToList();
            var (djy, djm, djd) = PersianDate.FromGregorian(day);
            dash.DailyTrend.Add(new TrendPoint
            {
                Label = $"{djm}/{djd}",
                Sales = dayTxns.Sum(t => GoodsAmount(t, chequeIncomes)) - returnsQuarter.Where(r => r.Date.Date == day).Sum(r => r.Amount),
                Profit = dayTxns.Sum(t => profitById.TryGetValue(t.Id, out var pv) ? pv : 0)
            });
        }

        // ۶ ماه شمسی اخیر — نیاز به همه اسناد ۶ ماه (فراتر از فصل)
        var sales6m = await _db.Transactions
            .Where(t => t.Type == TransactionType.Sale && t.Date >= sixMonthStart && t.Date < tomorrow &&
                !((t.Description != null &&
                    (t.Description.StartsWith("[OPENING:") ||
                     t.Description == "مانده اقساط بدهی باز اول دوره" ||
                     t.Description == "موجودی اولیه اول دوره انبار")) ||
                t.Lines.Any(l => _db.Products.Any(p => p.Id == l.ProductId &&
                    (p.Code == "OPN-SVC" || p.Code == "OPN-GDS")))))
            .ToListAsync();
        var returns6m = await _db.Transactions.AsNoTracking()
            .Where(t => t.Type == TransactionType.SaleReturn && t.Date >= sixMonthStart && t.Date < tomorrow)
            .ToListAsync();
        var profit6m = new Dictionary<int, decimal>(profitById);
        foreach (var t in sales6m.Where(t => !profit6m.ContainsKey(t.Id)))
        {
            var o = await GetOrderAsync(t.Id);
            profit6m[t.Id] = o?.TotalProfit ?? 0;
        }
        var my = m6y; var mm = m6m;
        for (var i = 0; i < 6; i++)
        {
            var mStart = PersianDate.ToGregorian(my, mm, 1);
            var (ny, nm) = PersianDate.AddMonths(my, mm, 1);
            var mEnd = PersianDate.ToGregorian(ny, nm, 1);
            var mTxns = sales6m.Where(t => t.Date >= mStart && t.Date < mEnd).ToList();
            dash.MonthlyTrend.Add(new TrendPoint
            {
                Label = PersianDate.MonthName(mm),
                Sales = mTxns.Sum(t => GoodsAmount(t, chequeIncomes)) - returns6m.Where(r => r.Date >= mStart && r.Date < mEnd).Sum(r => r.Amount),
                Profit = mTxns.Sum(t => profit6m.TryGetValue(t.Id, out var pv) ? pv : 0)
            });
            my = ny; mm = nm;
        }

        // تفکیک روش پرداخت (فصل جاری) — بر اساس «اجزای واقعی» پرداخت تا اسناد ترکیبی هم درست شمرده شوند
        static decimal CashOf(Db.Transaction t) => t.PaymentMethod == PaymentMethod.Cash ? t.Amount : t.CashAmount;
        static decimal ChequeOf(Db.Transaction t) => t.Cheques.Where(c => c.Status is not (ChequeStatus.Cancelled or ChequeStatus.Refunded)).Sum(c => c.Amount);
        static decimal InstOf(Db.Transaction t) => t.Installments.Sum(i => i.Amount);
        static decimal CreditOf(Db.Transaction t, decimal customerCredit, decimal returnedGoods = 0m) =>
            Math.Max(0, t.Amount - customerCredit - CashOf(t) - ChequeOf(t) - InstOf(t) - returnedGoods);
        var quarterIds = sales.Where(t => t.Date >= quarterStart).Select(t => t.Id).ToList();
        var quarterCredits = quarterIds.Count == 0 ? new Dictionary<int, decimal>() :
            (await _db.SaleChequeCharges.AsNoTracking().Where(c => quarterIds.Contains(c.TransactionId))
                .Select(c => new { c.TransactionId, c.CustomerCredit }).ToListAsync())
                .ToDictionary(c => c.TransactionId, c => c.CustomerCredit);
        var quarterReturnedGoods = quarterIds.Count == 0 ? new Dictionary<int, decimal>() :
            (await _db.SaleChequeReturns.AsNoTracking().Where(r => quarterIds.Contains(r.SaleTransactionId))
                .Select(r => new { r.SaleTransactionId, Total = r.GoodsAmount + r.VatAmount }).ToListAsync())
                .GroupBy(r => r.SaleTransactionId).ToDictionary(g => g.Key, g => g.Sum(x => x.Total));

        var cancelledAll = (await _db.SaleChequeCancellations.AsNoTracking()
            .Select(c => c.SaleTransactionId).ToListAsync()).ToHashSet();
        var activeQuarterSales = sales.Where(t => t.Date >= quarterStart && !cancelledAll.Contains(t.Id)).ToList();
        dash.PayCash = activeQuarterSales.Sum(CashOf);
        dash.PayCheque = activeQuarterSales.Sum(ChequeOf);
        dash.PayInstallment = activeQuarterSales.Sum(InstOf);
        dash.PayCredit = activeQuarterSales.Sum(t => CreditOf(t, quarterCredits.GetValueOrDefault(t.Id), quarterReturnedGoods.GetValueOrDefault(t.Id)));

        var partyNames = await _db.Parties.ToDictionaryAsync(p => p.Id, p => p);

        // بدهکاران سررسیدشده: نسیه‌های پرداخت‌نشده + اقساط سررسیدشده
        // نسیهٔ سررسیدشده — شامل ماندهٔ نسیهٔ اسناد ترکیبی (بعد از کسر نقد/چک/اقساط)
        var creditTxns = await _db.Transactions
            .Include(t => t.Cheques)
            .Include(t => t.Installments)
            .Where(t => t.Type == TransactionType.Sale &&
                        t.DueDate != null && t.DueDate < tomorrow)
            .ToListAsync();
        creditTxns = creditTxns.Where(t => !cancelledAll.Contains(t.Id)).ToList();
        var overdueIds = creditTxns.Select(t => t.Id).ToList();
        var overdueCharges = overdueIds.Count == 0 ? new Dictionary<int, decimal>() :
            (await _db.SaleChequeCharges.AsNoTracking().Where(c => overdueIds.Contains(c.TransactionId))
                .Select(c => new { c.TransactionId, c.CustomerCredit }).ToListAsync())
                .ToDictionary(c => c.TransactionId, c => c.CustomerCredit);
        var overdueReturnedGoods = overdueIds.Count == 0 ? new Dictionary<int, decimal>() :
            (await _db.SaleChequeReturns.AsNoTracking().Where(r => overdueIds.Contains(r.SaleTransactionId))
                .Select(r => new { r.SaleTransactionId, Total = r.GoodsAmount + r.VatAmount }).ToListAsync())
                .GroupBy(r => r.SaleTransactionId).ToDictionary(g => g.Key, g => g.Sum(x => x.Total));
        var collectedCheques = new Dictionary<int, decimal>();
        if (overdueIds.Count > 0)
        {
            var overdueReceipts = await _db.SaleChequeReceipts.AsNoTracking()
                .Where(r => overdueIds.Contains(r.TransactionId) && r.ReversalDate == null)
                .Select(r => new { r.TransactionId, r.Amount }).ToListAsync();
            collectedCheques = overdueReceipts.GroupBy(r => r.TransactionId).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
        }
        foreach (var t in creditTxns)
        {
            var credit = CreditOf(t, overdueCharges.GetValueOrDefault(t.Id), overdueReturnedGoods.GetValueOrDefault(t.Id));
            // SettledAmount already contains initial cash and, on charged sales, collected cheques.
            // Deduct them once, not a second time from the overdue credit component.
            var paidInstallments = t.Installments.Where(i => i.IsPaid).Sum(i => i.Amount);
            var paidCredit = Math.Max(0, t.SettledAmount - CashOf(t) - paidInstallments - collectedCheques.GetValueOrDefault(t.Id));
            var outstandingCredit = Math.Max(0, credit - paidCredit);
            if (outstandingCredit == 0) continue;
            var party = t.PartyId.HasValue && partyNames.TryGetValue(t.PartyId.Value, out var pp) ? pp : null;
            dash.OverdueDebtors.Add(new DebtorItem
            {
                PartyId = t.PartyId ?? 0,
                PartyName = party?.Name ?? "—",
                Mobile = party?.Mobile,
                Number = t.Number,
                TransactionId = t.Id,
                Kind = "نسیه",
                Amount = outstandingCredit,
                DueDate = t.DueDate!.Value,
                DaysOverdue = (int)(today - t.DueDate.Value.Date).TotalDays
            });
        }

        var dueInstallments = await _db.Installments
            .Where(i => !i.IsPaid && i.DueDate < tomorrow)
            .ToListAsync();
        if (dueInstallments.Count > 0)
        {
            var instTxnIds = dueInstallments.Select(i => i.TransactionId).Distinct().ToList();
            var instTxns = await _db.Transactions.Where(t => instTxnIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id);
            foreach (var i in dueInstallments)
            {
                if (cancelledAll.Contains(i.TransactionId)) continue;
                if (!instTxns.TryGetValue(i.TransactionId, out var t) || t.Type != TransactionType.Sale) continue;
                var party = t.PartyId.HasValue && partyNames.TryGetValue(t.PartyId.Value, out var pp) ? pp : null;
                dash.OverdueDebtors.Add(new DebtorItem
                {
                    PartyId = t.PartyId ?? 0,
                    PartyName = party?.Name ?? "—",
                    Mobile = party?.Mobile,
                    Number = t.Number,
                    TransactionId = t.Id,
                    Kind = $"قسط {i.No}",
                    Amount = i.Amount,
                    DueDate = i.DueDate,
                    DaysOverdue = (int)(today - i.DueDate.Date).TotalDays
                });
            }
        }
        dash.OverdueDebtors = dash.OverdueDebtors.OrderByDescending(d => d.DaysOverdue).ThenByDescending(d => d.Amount).ToList();

        // ---------- نسیه‌های خرید (بدهی ما به تأمین‌کننده) ----------
        // آینهٔ «نسیه‌های فروش» که در OverdueDebtors آمده است؛ اما مستقل از سررسید: هر فاکتور خرید
        // با سهم نسیهٔ باز در این فهرست نمایش داده می‌شود (سررسید گذشته/آینده در ستون «تأخیر» دیده می‌شود).
        // سهم نسیه = مبلغ سند − نقد − چک‌های باز − اقساط − پرداخت‌های نسیه، و برای اسناد قدیمی
        // با سقف «ماندهٔ ناخالص» (مبلغ − تسویه) محدود می‌شود تا مانده‌ای از هیچ ساخته نشود.
        // چک پرداختی یا قسط پرداخت‌نشده جزء نسیهٔ آزاد نیست؛ هر کدام کارت/فهرست جداگانه دارند.
        var purchaseCredits = await _db.Transactions
            .Include(t => t.Cheques)
            .Include(t => t.Installments)
            // پیش‌فیلتر معتبر: مانده هرگز از (مبلغ − تسویه) بیشتر نیست
            .Where(t => t.Type == TransactionType.Purchase && t.PartyId != null && t.SettledAmount < t.Amount)
            .ToListAsync();
        if (purchaseCredits.Count > 0)
        {
            var purchaseIds = purchaseCredits.Select(t => t.Id).ToList();
            var purchaseCreditPaid = (await _db.ShopOrderCreditReceipts.AsNoTracking()
                    .Where(r => purchaseIds.Contains(r.TransactionId) && r.ReversalDate == null)
                    .Select(r => new { r.TransactionId, r.Amount }).ToListAsync())
                .GroupBy(r => r.TransactionId).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
            foreach (var t in purchaseCredits)
            {
                // سقف بالا: همان ماندهٔ ناخالص صورت‌حساب (مبلغ − تسویه‌ها)، تا اسناد قدیمی که
                // تسویه‌شان با نقد/قسط ثبت نشده، به‌اشتباه «نسیهٔ باز» نشان داده نشوند.
                var unpaidGross = Math.Max(0m, t.Amount - Math.Max(0m, t.SettledAmount));
                var creditShare = Math.Max(0m,
                    t.Amount - CashOf(t) - ChequeOf(t) - InstOf(t) - purchaseCreditPaid.GetValueOrDefault(t.Id));
                var outstanding = Math.Min(creditShare, unpaidGross);
                if (outstanding == 0) continue;
                var dueDate = t.DueDate ?? t.Date;
                var party = partyNames.TryGetValue(t.PartyId!.Value, out var sp) ? sp : null;
                dash.OpenPurchaseCredits.Add(new DebtorItem
                {
                    PartyId = t.PartyId.Value,
                    PartyName = party?.Name ?? "—",
                    Mobile = party?.Mobile,
                    Number = t.Number,
                    TransactionId = t.Id,
                    Kind = "نسیه خرید",
                    Amount = outstanding,
                    DueDate = dueDate,
                    DaysOverdue = (int)(today - dueDate.Date).TotalDays
                });
            }
            dash.OpenPurchaseCreditsTotal = dash.OpenPurchaseCredits.Sum(x => x.Amount);
            dash.OpenPurchaseCredits = dash.OpenPurchaseCredits
                .OrderByDescending(c => c.DaysOverdue).ThenByDescending(c => c.Amount).ToList();
        }

        // چک‌های دریافتی از مشتری و چک‌های پرداختی ما (شامل سررسید امروز/گذشته یا برگشتی‌ها)
        // Use the same persisted shop cheque source as credit management. Do not mix
        // treasury IDs into these alerts: their settlement endpoints are different.
        var openCheques = await _db.Cheques.AsNoTracking()
            .Where(c => !c.IsCleared && c.Status != ChequeStatus.Cleared &&
                        c.Status is not (ChequeStatus.Cancelled or ChequeStatus.Refunded) && c.Status != ChequeStatus.Endorsed &&
                        !cancelledAll.Contains(c.TransactionId))
            .OrderBy(c => c.DueDate).ToListAsync();
        var openTxnIds = openCheques.Select(c => c.TransactionId).Distinct().ToList();
        var openTxnTypes = await _db.Transactions.AsNoTracking()
            .Where(t => openTxnIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Type);
        dash.PendingReceivedChequesCount = openCheques.Count(c => openTxnTypes.TryGetValue(c.TransactionId, out var type) && type == TransactionType.Sale);
        dash.PendingIssuedChequesCount = openCheques.Count(c => openTxnTypes.TryGetValue(c.TransactionId, out var type) && type == TransactionType.Purchase);
        var uncleanedCheques = openCheques.Where(c => c.DueDate < tomorrow || c.Status == ChequeStatus.Bounced).ToList();

        if (uncleanedCheques.Count > 0)
        {
            var chTxnIds = uncleanedCheques.Select(c => c.TransactionId).Distinct().ToList();
            var chTxns = await _db.Transactions.Where(t => chTxnIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id);
            foreach (var c in uncleanedCheques)
            {
                if (!chTxns.TryGetValue(c.TransactionId, out var t) ||
                    t.Type is not (TransactionType.Sale or TransactionType.Purchase)) continue;
                var party = t?.PartyId != null && partyNames.TryGetValue(t.PartyId.Value, out var pp) ? pp : null;
                var alertItem = new ChequeAlertItem
                {
                    ChequeId = c.Id,
                    Number = c.Number,
                    BankName = c.BankName,
                    OwnerName = c.OwnerName,
                    PartyName = party?.Name ?? "—",
                    OrderNumber = t?.Number ?? "",
                    Amount = c.Amount,
                    DueDate = c.DueDate,
                    Status = c.Status,
                    BounceReason = c.BounceReason
                };

                if (t != null && t.Type == TransactionType.Purchase)
                {
                    // چک پرداختی ما به فروشنده/تأمین‌کننده
                    dash.IssuedCheques.Add(alertItem);
                }
                else if (t?.Type == TransactionType.Sale)
                {
                    // چک دریافتی از مشتری (فروش)
                    dash.TodayCheques.Add(alertItem);
                }
            }
        }

        // Opening-balance/manual cheques are stored in treasury, not invoice Cheques.
        // Keep company query filters intact. Only read here; actions remain in their owning screen.
        var treasuryCheques = await _db.TrsCheques.AsNoTracking()
            .Where(c => (c.Status == ChequeStatus.InHand || c.Status == ChequeStatus.InCollection || c.Status == ChequeStatus.Bounced) &&
                        (c.DueDate < tomorrow || c.Status == ChequeStatus.Bounced))
            .OrderBy(c => c.DueDate).ToListAsync();
        foreach (var c in treasuryCheques)
        {
            var alert = new ChequeAlertItem
            {
                Source = "Treasury", ChequeId = c.Id, Number = c.Number, BankName = c.BankName,
                OwnerName = c.OwnerName, Amount = c.Amount, DueDate = c.DueDate, Status = c.Status,
                PartyName = c.PartyId.HasValue && partyNames.TryGetValue(c.PartyId.Value, out var party) ? party.Name : "—",
                OrderNumber = "ثبت مستقل / افتتاح حساب"
            };
            if (c.Kind == ChequeKind.Issued) dash.IssuedCheques.Add(alert);
            else dash.TodayCheques.Add(alert);
        }

        // Own issued expense cheques are a third source. Endorsed customer cheques
        // are not our issued cheques and must not be counted twice.
        var expenseCheques = await _db.ShopExpenseCheques.AsNoTracking()
            .Where(c => c.Kind == ExpenseChequeKind.Issued && c.State == ExpenseChequeState.Outstanding && c.DueDate < tomorrow)
            .OrderBy(c => c.DueDate).ToListAsync();
        foreach (var c in expenseCheques)
            dash.IssuedCheques.Add(new ChequeAlertItem
            {
                Source = "Expense", ChequeId = c.Id, Number = c.Number, BankName = c.BankName,
                PartyName = c.Recipient, Amount = c.Amount, DueDate = c.DueDate,
                Status = ChequeStatus.InHand, OrderNumber = "چک هزینه"
            });
        dash.TodayCheques = dash.TodayCheques.OrderBy(c => c.DueDate).ThenBy(c => c.Number).ToList();
        dash.IssuedCheques = dash.IssuedCheques.OrderBy(c => c.DueDate).ThenBy(c => c.Number).ToList();

        return dash;
    }

    public async Task<List<ReferrerProductItem>> GetReferrerProductsAsync(int referrerId, string? search, bool bypassFlag = false, Paging.Request? pagination = null)
    {
        var referrer = await _db.Referrers.FindAsync(referrerId)
            ?? throw new InvalidOperationException("معرف یافت نشد.");
        // bypassFlag: کاربر از طریق نقش‌های RBAC مجوز «محصولات من» را دارد
        if (!bypassFlag && !referrer.CanViewProducts)
            throw new InvalidOperationException("دسترسی مشاهده کالاها برای شما فعال نشده است.");

        var q = _db.Products.AsNoTracking().Where(p => p.IsActive && !p.IsService);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(p => p.Name.Contains(s) || p.Code.Contains(s) || (p.Category != null && p.Category.Contains(s)));
        }
        if (_db.Database.IsSqlite())
            q = q.Where(p => Math.Round(_db.Stocks.Where(s => s.ProductId == p.Id)
                .Sum(s => (double?)s.Quantity) ?? 0, 3) > 0);
        else
            q = q.Where(p => (_db.Stocks.Where(s => s.ProductId == p.Id)
                .Sum(s => (decimal?)s.Quantity) ?? 0) > 0);
        var products = await q.OrderBy(p => p.Name).ThenBy(p => p.Id).ToPageListAsync(pagination);
        return products
            .Select(p => new ReferrerProductItem
            {
                Name = p.Name,
                Code = p.Code,
                Unit = p.Unit,
                Category = p.Category,
                // قیمت فروش عمداً ارسال نمی‌شود — معرف فقط موجود بودن کالا را می‌بیند
                InStock = true
            }).ToList();
    }

    /// <summary>پیش‌نمایش تعدیل؛ سرور مبلغ را از شرایط ذخیره‌شده محاسبه می‌کند.</summary>
    public async Task<SaleChequeReschedulePreview> PreviewSaleChequeRescheduleAsync(int chequeId, DateTime expectedDueDate, DateTime newDueDate)
    {
        if (expectedDueDate == default || newDueDate == default || expectedDueDate.Date == newDueDate.Date)
            throw new InvalidOperationException("سررسید جدید معتبر و متفاوت از سررسید قبلی باشد.");
        var cheque = await _db.Cheques.AsNoTracking().FirstOrDefaultAsync(c => c.Id == chequeId)
            ?? throw new InvalidOperationException("چک یافت نشد.");
        if (cheque.DueDate.Date != expectedDueDate.Date)
            throw new InvalidOperationException("سررسید چک تغییر کرده است؛ اطلاعات را دوباره بارگذاری کنید.");
        if (cheque.IsCleared || cheque.Status is not (ChequeStatus.InHand or ChequeStatus.Bounced))
            throw new InvalidOperationException("تغییر سررسید فقط برای چک نزد صندوق یا برگشتی مجاز است.");
        var charge = await _db.SaleChequeCharges.AsNoTracking().FirstOrDefaultAsync(c => c.TransactionId == cheque.TransactionId)
            ?? throw new InvalidOperationException("ردیف تاخیر تادیه چک یافت نشد.");
        decimal effectiveBase, delta;
        try { (effectiveBase, delta) = await SaleChequeRescheduling.CalculatePlanAsync(_db, cheque, charge, newDueDate); }
        catch (Exception ex) when (ex is OverflowException or ArgumentOutOfRangeException)
        { throw new InvalidOperationException("شرایط یا مبلغ تعدیل سررسید معتبر نیست.", ex); }
        return new SaleChequeReschedulePreview { BaseAmount = effectiveBase, RatePercent = charge.RatePercent,
            PeriodDays = charge.PeriodDays, IncomeDelta = delta };
    }

    public async Task<SaleChequeReschedulePreview> RescheduleSaleChequeAsync(int chequeId, SaleChequeRescheduleCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var result = await SaleChequeRescheduling.ApplyAsync(_db, chequeId, cmd.OperationId,
            cmd.ExpectedDueDate, cmd.NewDueDate, cmd.OperationDate, user, cmd.ConfirmedIncomeDelta);
        await transaction.CommitAsync();
        return new SaleChequeReschedulePreview { BaseAmount = result.BaseAmount, RatePercent = result.RatePercent,
            PeriodDays = result.PeriodDays, IncomeDelta = result.IncomeDelta };
    }

    public async Task ReceiveSaleChequeAsync(int chequeId, SaleChequeReceiptCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await SaleChequeReceiptPosting.ReceiveAsync(_db, chequeId, cmd.OperationId, cmd.TrsAccountId, cmd.Date, user);
        await transaction.CommitAsync();
    }

    public async Task ReverseSaleChequeReceiptAsync(int chequeId, SaleChequeReceiptReversalCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await SaleChequeReceiptReversal.ReverseAsync(_db, chequeId, cmd.OperationId, cmd.Date, user);
        await transaction.CommitAsync();
    }

    public async Task<List<SaleChequeStatusHistoryItem>> GetSaleChequeStatusHistoryAsync(int chequeId)
    {
        var cheque = await _db.Cheques.AsNoTracking().FirstOrDefaultAsync(c => c.Id == chequeId)
            ?? throw new InvalidOperationException("چک یافت نشد.");
        if (!await _db.SaleChequeCharges.AnyAsync(c => c.TransactionId == cheque.TransactionId))
            throw new InvalidOperationException("ردیف تاخیر تادیه چک یافت نشد.");
        return await _db.SaleChequeStatusEvents.AsNoTracking().Where(e => e.ChequeId == chequeId)
            .OrderByDescending(e => e.Id).Select(e => new SaleChequeStatusHistoryItem
            {
                CreatedAt = e.CreatedAt, CreatedBy = e.CreatedBy, PreviousStatus = e.PreviousStatus,
                NewStatus = e.NewStatus, Reason = e.Reason
            }).ToListAsync();
    }

    public async Task ChangeSaleChequeStatusAsync(int chequeId, SaleChequeStatusCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        if (cmd.OperationId == Guid.Empty) throw new InvalidOperationException("شناسه عملیات الزامی است.");
        var target = cmd.Target ?? (cmd.Bounced ? ChequeStatus.Bounced : throw new InvalidOperationException("وضعیت مقصد چک مشخص نشده است."));
        var isCorrection = target == ChequeStatus.InHand;
        if (!isCorrection && !ShopChequeTransitions.IsGenericTarget(target))
            throw new InvalidOperationException($"تغییر به وضعیت «{ShopChequeTransitions.Label(target)}» از این مسیر انجام نمی‌شود.");
        var reason = target == ChequeStatus.Bounced
            ? (string.IsNullOrWhiteSpace(cmd.Reason) ? "عدم موجودی کافی" : cmd.Reason.Trim())
            : (string.IsNullOrWhiteSpace(cmd.Reason) ? null : cmd.Reason.Trim());
        if (reason?.Length > 200 || user?.Length > 120)
            throw new InvalidOperationException("علت یا نام کاربر بیش از حد طولانی است.");
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var prior = await _db.SaleChequeStatusEvents.FirstOrDefaultAsync(e => e.OperationId == cmd.OperationId);
        if (prior is not null)
        {
            if (prior.ChequeId != chequeId || prior.NewStatus != target || prior.Reason != reason)
                throw new InvalidOperationException("شناسه عملیات قبلاً برای تغییر دیگری استفاده شده است.");
            await transaction.CommitAsync();
            return;
        }
        var cheque = await _db.Cheques.FirstOrDefaultAsync(c => c.Id == chequeId)
            ?? throw new InvalidOperationException("چک یافت نشد.");
        if (!await _db.SaleChequeCharges.AnyAsync(c => c.TransactionId == cheque.TransactionId))
            throw new InvalidOperationException("ردیف تاخیر تادیه چک یافت نشد.");
        var sale = await _db.Transactions.AsNoTracking().FirstOrDefaultAsync(t => t.Id == cheque.TransactionId)
            ?? throw new InvalidOperationException("فاکتور فروش یافت نشد.");
        await SaleChequeSettlementLedger.EnsureSettledAmountConsistentAsync(_db, sale);
        if (cheque.IsCleared || await _db.SaleChequeReceipts.AnyAsync(r => r.ChequeId == cheque.Id && r.ReversalDate == null))
            throw new InvalidOperationException("ابتدا وصول چک را لغو کنید.");
        if (isCorrection)
        {
            if (!ShopChequeTransitions.IsCorrectionReset(cheque.Status) || await _db.ShopExpenseCheques.AnyAsync(x => x.SourceChequeId == cheque.Id))
                throw new InvalidOperationException("بازگردانی فقط برای چک برگشت‌خورده یا عودت‌شده بدون سابقه هزینه مجاز است.");
            reason = "اصلاح ثبت (بازگردانی به نزد ما)";
        }
        else if (!ShopChequeTransitions.CanMove(cheque.Status, target))
            throw new InvalidOperationException($"تغییر وضعیت از «{ShopChequeTransitions.Label(cheque.Status)}» به «{ShopChequeTransitions.Label(target)}» مجاز نیست.");
        var oldStatus = cheque.Status;
        if (isCorrection) { cheque.BouncedAt = null; cheque.BounceReason = null; }
        if (target == ChequeStatus.Bounced)
        {
            cheque.BouncedAt = DateTime.Now;
            cheque.BounceReason = reason;
        }
        cheque.Status = target;
        _db.SaleChequeStatusEvents.Add(new Db.SaleChequeStatusEvent
        {
            CompanyId = cheque.CompanyId, OperationId = cmd.OperationId, ChequeId = cheque.Id,
            PreviousStatus = oldStatus, NewStatus = target, CreatedAt = DateTime.Now, CreatedBy = user, Reason = reason
        });
        await _db.SaveChangesAsync();
        await transaction.CommitAsync(); // صرف برگشت چک هیچ تغییر سودی ایجاد نمی‌کند.
    }

    public async Task<SaleChequeReturnPreviewDto> PreviewSaleChequeReturnAsync(int saleId, SaleChequeReturnPreviewRequest req)
    {
        ArgumentNullException.ThrowIfNull(req);
        await RejectLinkedWarrantyInvoiceMutationAsync(saleId);
        var inputs = req.Lines.Select(l => new SaleChequeReturnLineInput(l.OriginalLineId, l.Quantity)).ToList();
        var computed = await SaleChequeReturnService.PreviewAsync(_db, saleId, req.Date, inputs);
        var stock = await ReturnStockAtInstantAsync(_db, computed.Sale.WarehouseId, req.Date,
            computed.Items.Where(i => !i.Product.IsService).Select(i => i.Product.Id));
        var details = new List<OrderReturnItemDto>();
        foreach (var item in computed.Items.OrderBy(i => i.OriginalLine.Id))
        {
            decimal? before = item.Product.IsService ? null : stock.GetValueOrDefault(item.Product.Id);
            if (before.HasValue) stock[item.Product.Id] = before.Value + item.Quantity;
            details.Add(new() { OriginalLineId = item.OriginalLine.Id, ProductName = item.Product.Name, Unit = item.Product.Unit,
                Quantity = item.Quantity, GoodsBeforeVat = item.Amounts.GoodsBeforeVat, Vat = item.Amounts.Vat,
                StockBefore = before, StockAfter = before + item.Quantity });
        }
        var p = computed.Plan;
        return new SaleChequeReturnPreviewDto
        {
            Items = details, GoodsBeforeVat = p.GoodsBeforeVat,
            Vat = p.Vat,
            Income = p.Income,
            TotalCredit = p.TotalCredit,
            BalanceBefore = p.BalanceBefore,
            BalanceAfter = p.BalanceAfter,
            UncollectedChequeExcess = p.UncollectedChequeExcess
        };
    }

    public async Task<SaleChequeReturnSummaryDto> ReturnSaleChequeOrderAsync(int saleId, SaleChequeReturnCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var inputs = cmd.Lines.Select(l => new SaleChequeReturnLineInput(l.OriginalLineId, l.Quantity)).ToList();
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await RejectLinkedWarrantyInvoiceMutationAsync(saleId);
        var record = await SaleChequeReturnService.ApplyAsync(
            _db, saleId, cmd.OperationId, cmd.Date, inputs, cmd.Decision, cmd.ConfirmedTotalCredit, user);
        var returnNumber = await _db.Transactions.Where(t => t.Id == record.ReturnTransactionId)
            .Select(t => t.Number).FirstOrDefaultAsync() ?? "";
        await transaction.CommitAsync();
        return new SaleChequeReturnSummaryDto
        {
            Id = record.Id,
            ReturnNumber = returnNumber,
            Date = record.ReturnTransaction.Date,
            GoodsAmount = record.GoodsAmount,
            VatAmount = record.VatAmount,
            IncomeAmount = record.IncomeAmount,
            BalanceAfter = record.BalanceAfter,
            UncollectedChequeExcess = record.UncollectedChequeExcess,
            Decision = record.Decision
        };
    }

    public async Task ReplaceSaleChequeAsync(int chequeId, SaleChequeReplaceCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await SaleChequeReplacementService.ReplaceAsync(_db, chequeId, new SaleChequeReplacementInput(
            cmd.OperationId, cmd.OperationDate, cmd.Number, cmd.Amount, cmd.DueDate,
            cmd.BankName, cmd.AccountInfo, cmd.OwnerName, cmd.Note, cmd.Reason, cmd.ConfirmedCreditDueDate), user);
        await transaction.CommitAsync();
    }

    public async Task RefundSaleChequeCreditAsync(int saleId, SaleChequeCreditRefundCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await SaleChequeCreditSettlementService.RefundAsync(
            _db, saleId, cmd.OperationId, cmd.TrsAccountId, cmd.Amount, cmd.Date, cmd.Note, user);
        await transaction.CommitAsync();
    }

    public async Task ApplySaleChequeCreditAsync(int saleId, SaleChequeCreditAllocationCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await SaleChequeCreditSettlementService.ApplyToSaleAsync(
            _db, saleId, cmd.TargetSaleId, cmd.OperationId, cmd.Amount, cmd.Date, cmd.Note, user);
        await transaction.CommitAsync();
    }

    public async Task ReceiveSaleChequeInstallmentAsync(int installmentId, SaleChequeInstallmentReceiptCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await SaleChequeInstallmentPosting.ReceiveAsync(_db, installmentId, cmd.OperationId, cmd.TrsAccountId, cmd.Date, user);
        await transaction.CommitAsync();
    }

    public async Task ReverseSaleChequeInstallmentReceiptAsync(int installmentId, SaleChequeInstallmentReversalCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await SaleChequeInstallmentPosting.ReverseAsync(_db, installmentId, cmd.OperationId, cmd.Date, user);
        await transaction.CommitAsync();
    }

    public async Task CancelSaleChequeOrderAsync(int saleId, SaleChequeCancelCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await RejectLinkedWarrantyInvoiceMutationAsync(saleId);
        await SaleChequeCancellationService.VoidAsync(_db, saleId, cmd.OperationId, cmd.Date, cmd.Reason, user);
        await transaction.CommitAsync();
    }

    public async Task<Order> EditSaleChequeOrderAsync(int saleId, OrderCommand cmd, string? user)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        ShopPricingService.ValidatePurchasePriceInputs(cmd);
        if (cmd.ChequeCharge is null || cmd.Type != TransactionType.Sale)
            throw new InvalidOperationException("ویرایش فاکتور سوددار نیازمند اطلاعات تاخیر تادیه چک است.");
        if (cmd.Lines.Count == 0 || cmd.Lines.Any(l => l.Quantity <= 0) ||
            cmd.Lines.Any(l => l.VatValue.HasValue && !OrderLineAmounts.IsValidVatValue(l.VatValue.Value)) ||
            cmd.WarehouseId <= 0 || cmd.PartyId <= 0)
            throw new InvalidOperationException("مشخصات اقلام، انبار یا مشتری برای ویرایش فاکتور معتبر نیست.");
        if (cmd.Cheques.Any(c => c.IsCleared) || cmd.Installments.Any(i => i.IsPaid))
            throw new InvalidOperationException("در ویرایش فاکتور سوددار، چک‌ها و اقساط باید در وضعیت تسویه‌نشده ثبت شوند.");

        await using var trx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            await RejectLinkedWarrantyInvoiceMutationAsync(saleId);
            var oldSale = await _db.Transactions.AsNoTracking().Include(t => t.Lines).FirstOrDefaultAsync(t => t.Id == saleId)
                ?? throw new InvalidOperationException("فاکتور مورد ویرایش یافت نشد.");
            if (await _db.SaleChequeReturns.AnyAsync(r => r.SaleTransactionId == saleId) ||
                await _db.SaleChequeReschedules.AnyAsync(r => r.SaleChequeCharge.TransactionId == saleId) ||
                await _db.SaleChequeReceipts.AnyAsync(r => r.TransactionId == saleId) ||
                await _db.SaleChequeInstallmentReceipts.AnyAsync(r => r.TransactionId == saleId) ||
                await _db.ShopOrderCreditReceipts.IgnoreQueryFilters().AnyAsync(r => r.TransactionId == saleId) ||
                await _db.SaleChequeCreditSettlements.AnyAsync(s => s.SaleTransactionId == saleId || s.TargetSaleTransactionId == saleId))
                throw new InvalidOperationException("این فاکتور دارای گردش بعدی است؛ از گزینه‌های برگشت کالا، تغییر سررسید یا تعویض چک استفاده کنید.");

            var editDate = cmd.Date == default ? oldSale.Date : cmd.Date;
            var voidDate = ReplacementReturnDay(oldSale.Date, editDate);
            await SaleChequeCancellationService.VoidInTransactionAsync(
                _db, saleId, Guid.NewGuid(), voidDate, $"ابطال سیستمی جهت ویرایش فاکتور {oldSale.Number}", user);

            var originalLines = oldSale.Lines.ToDictionary(l => l.Id);
            if (cmd.Lines.Any(l => l.Quantity != decimal.Round(l.Quantity, 2) &&
                (!originalLines.TryGetValue(l.Id, out var oldQuantity) || oldQuantity.ProductId != l.ProductId || oldQuantity.Quantity != l.Quantity)))
                throw new InvalidOperationException("مقدار هر سطر حداکثر تا دو رقم اعشار قابل ثبت است؛ فقط مقدار قدیمیِ بدون تغییر قابل حفظ است.");
            foreach (var line in cmd.Lines)
                line.VatValue ??= originalLines.TryGetValue(line.Id, out var oldVat) && oldVat.ProductId == line.ProductId
                    ? oldVat.VatValue : 0m;
            ValidateTaxedLinePrecision(cmd.Lines);
            var productIds = cmd.Lines.Select(l => l.ProductId).Distinct().ToList();
            var products = await _db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            await ValidateOrderReferencesAsync(cmd, productIds, products.Count);
            await ValidateShopLineRulesAsync(cmd, products, originalLines);
            var settings = await GetSettingsAsync();

            foreach (var l in cmd.Lines)
            {
                if (products.TryGetValue(l.ProductId, out var prod) &&
                    !prod.IsService && prod.WarehouseId is > 0 && prod.WarehouseId != cmd.WarehouseId)
                    throw new InvalidOperationException($"کالای «{prod.Name}» مخصوص انبار دیگری است.");
            }
            // This edit posts a replacement after a dated stock return. The original sale
            // remains in the ledger; excluding it here would credit the returned units twice.
            await EnsureSaleStockAsync(cmd, editDate, products);

            int? saleReferrerId = cmd.ReferrerId is > 0 ? cmd.ReferrerId
                : await _db.Parties.Where(p => p.Id == cmd.PartyId).Select(p => p.ReferrerId).FirstOrDefaultAsync();

            var unchangedFloorLines = ShopMinimumProfitGuard.UnchangedLineIndexes(oldSale, cmd, saleReferrerId);
            var chargeInput = cmd.ChequeCharge;
            decimal income = SaleChequeInitialCalculation.Calculate(
                chargeInput.CalculatorBaseAmount, chargeInput.CalculatorRatePercent, chargeInput.CalculatorMonths);
            var goodsTotal = ShopInvoiceLineMath.Total(cmd.Lines, InvoiceLinePolicy.ShopSale, originalLines);
            if (income <= 0 || chargeInput.CalculatorBaseAmount > goodsTotal)
                throw new InvalidOperationException("مبنای ماشین‌حساب یا سود اولیه معتبر نیست.");
            if (chargeInput.ConfirmedCreditDueDate?.Date != cmd.DueDate?.Date)
                throw new InvalidOperationException("تأیید سررسید نسیه با اجزای پرداخت مطابقت ندارد.");
            var paymentTotal = SaleChequeVoucherAmounts.Create(goodsTotal, 0, income).CustomerDebit;

            var newTxn = new Db.Transaction
            {
                Number = await GenerateNumberAsync(TransactionType.Sale),
                Type = TransactionType.Sale,
                Date = editDate,
                Description = string.IsNullOrWhiteSpace(cmd.Description) ? $"ویرایش‌شده از {oldSale.Number}" : cmd.Description,
                WarehouseId = cmd.WarehouseId,
                PartyId = cmd.PartyId,
                ReferrerId = saleReferrerId,
                CreatedAt = DateTime.Now
            };
            if (oldSale.ReferrerId == saleReferrerId)
            {
                newTxn.ReferrerGoodsPercentSnapshot = oldSale.ReferrerGoodsPercentSnapshot;
                newTxn.ReferrerServicePercentSnapshot = oldSale.ReferrerServicePercentSnapshot;
            }
            else await SnapshotReferrerRatesAsync(newTxn);
            foreach (var c in cmd.Cheques) c.Id = 0;
            foreach (var i in cmd.Installments) i.Id = 0;
            ApplyPayment(newTxn, cmd, paymentTotal);

            foreach (var l in cmd.Lines)
            {
                var oldLine = originalLines.TryGetValue(l.Id, out var existingLine) ? existingLine : null;
                var amounts = ShopInvoiceLineMath.Calculate(l, InvoiceLinePolicy.ShopSale, oldLine);
                newTxn.Lines.Add(new Db.TransactionLine
                {
                    ProductId = l.ProductId, Quantity = l.Quantity, Price = l.Price,
                    DiscountPercent = amounts.DiscountPercent, DiscountAmount = amounts.DiscountAmount,
                    DiscountIsAmount = amounts.DiscountIsAmount, GrossAmount = amounts.Gross,
                    VatValue = amounts.VatValue, VatAmount = amounts.VatAmount
                });
                newTxn.Amount += amounts.Total;
            }

            _db.Transactions.Add(newTxn);
            await _db.SaveChangesAsync();
            foreach (var pid in productIds)
                await RecalcStockAsync(cmd.WarehouseId, pid);
            await _db.SaveChangesAsync();
            await EnsureNoNegativeStockAsync(productIds.Select(pid => (cmd.WarehouseId, pid)));

            await FreezeChargedSaleCostsAsync(newTxn, products, settings.CostingMethod);
            await ShopMinimumProfitGuard.ValidateAsync(_db, newTxn, products, unchangedFloorLines,
                editDate.Date == oldSale.Date.Date ? oldSale.Id : null);
            await SaleChequeChargeRegistration.RegisterAsync(_db, newTxn.Id,
                new SaleChequeChargeRegistrationInput(chargeInput.CalculatorBaseAmount, chargeInput.CalculatorRatePercent,
                    chargeInput.CalculatorMonths, chargeInput.AdjustmentRatePercent, chargeInput.AdjustmentPeriodDays,
                    chargeInput.ConfirmedCreditDueDate), user);
            var savedOrder = await GetOrderAsync(newTxn.Id) ?? throw new InvalidOperationException();
            await trx.CommitAsync();
            return savedOrder;
        }
        catch
        {
            if (_db.Database.CurrentTransaction is not null)
            {
                try { await trx.RollbackAsync(); } catch { }
            }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<List<TrsAccount>> GetActiveCompanyTreasuryAccountsAsync(TreasuryAccountKind? kind = null)
    {
        var entities = await SaleChequeTreasuryGuard.ListCompanyAccountsAsync(_db, kind);
        // Invoice selection needs identity and account kind, not ERP mappings or balances.
        return entities.Select(e => new TrsAccount
        {
            Id = e.Id, CompanyId = e.CompanyId, Code = e.Code, Name = e.Name, Kind = e.Kind,
            BankName = e.BankName, IsDefault = e.IsDefault, IsActive = e.IsActive
        }).ToList();
    }

    // The finalized source and its customer-facing invoice must stay in agreement.
    // Settlement is still allowed through the separate receipt ledger.
    private async Task RejectLinkedWarrantyInvoiceMutationAsync(int transactionId)
    {
        if (await _db.ShopWarranties.IgnoreQueryFilters().AnyAsync(w => w.ChargeTransactionId == transactionId) ||
            await _db.RepairOrders.IgnoreQueryFilters().AnyAsync(r => r.WarrantyProcessed && r.InvoiceTransactionId == transactionId))
            throw new InvalidOperationException("فاکتور مرتبط با پذیرش گارانتی نهایی‌شده قابل ویرایش یا حذف مستقیم نیست.");
    }

    // مسیرهای قدیمی رکورد مالی و سند مرتبط را اصلاح نمی‌کنند. تا تکمیل گردش اصلاحی
    // نباید داده‌ای را تغییر دهند که منجر به دوگانگی حساب و صورت‌حساب می‌شود.
    private async Task RejectUnimplementedChequeChargeMutationAsync(int transactionId)
    {
        if (await _db.Transactions.AnyAsync(t => t.ReturnOfOrderId == transactionId || (t.Id == transactionId && t.ReturnOfOrderId != null)))
            throw new InvalidOperationException("سند دارای سابقه برگشت است؛ برای حفظ سوابق، ویرایش و حذف آن مجاز نیست.");
        if (await _db.ShopOrderCreditReceipts.IgnoreQueryFilters().AnyAsync(r => r.TransactionId == transactionId))
            throw new InvalidOperationException("فاکتور دارای تاریخچه تسویه نسیه است؛ ویرایش یا حذف مستقیم آن برای حفظ سابقه مجاز نیست.");
        if (await _db.SaleChequeReceipts.AnyAsync(r => r.TransactionId == transactionId) ||
            await _db.SaleChequeInstallmentReceipts.AnyAsync(r => r.TransactionId == transactionId) ||
            await _db.SaleChequeCharges.AnyAsync(c => c.TransactionId == transactionId) ||
            await _db.SaleChequeReturns.AnyAsync(r => r.SaleTransactionId == transactionId || r.ReturnTransactionId == transactionId) ||
            await _db.SaleChequeCancellations.AnyAsync(c => c.SaleTransactionId == transactionId || c.ReturnTransactionId == transactionId) ||
            await _db.SaleChequeCreditSettlements.AnyAsync(s => s.SaleTransactionId == transactionId || s.TargetSaleTransactionId == transactionId))
            throw new InvalidOperationException("عملیات روی فاکتور دارای تاخیر تادیه چک فقط از گردش اختصاصی فاکتور فروشگاهی مجاز است.");
    }

    /// <summary>پاس کردن چک.</summary>
    public Task ClearChequeAsync(int chequeId)
    {
        // The old status-only endpoint did not record a bank movement.
        throw new InvalidOperationException("برای وصول یا پرداخت چک، حساب بانکی و تاریخ را در مدیریت چک‌های فروشگاه انتخاب کنید.");
    }

    /// <summary>برگشت زدن چک. فقط چک «ارائه‌شده به بانک» قابل برگشت است.</summary>
    public Task BounceChequeAsync(int chequeId, string? reason)
        => MoveShopChequeAsync(chequeId, ChequeStatus.Bounced, reason, null);

    /// <summary>ارائه چک به بانک (نزد ما / برگشت‌خورده / عودت‌شده ← در جریان وصول).</summary>
    public Task PresentChequeToBankAsync(int chequeId, string? user)
        => MoveShopChequeAsync(chequeId, ChequeStatus.InCollection, null, user);

    /// <summary>ثبت عودت چک توسط بانک (بدون گواهی عدم پرداخت؛ ابطال نیست).</summary>
    public Task MarkChequeReturnedAsync(int chequeId, string? reason, string? user)
        => MoveShopChequeAsync(chequeId, ChequeStatus.Returned, reason, user);

    /// <summary>استرداد لاشه چک به صادرکننده بنا به توافق (وضعیت نهایی).</summary>
    public Task RefundChequeAsync(int chequeId, string? reason, string? user)
        => MoveShopChequeAsync(chequeId, ChequeStatus.Refunded, reason, user);

    /// <summary>
    /// تنها نقطهٔ تغییر وضعیت عمومی چک فروشگاه (بدون وصول/خرج/ابطال) که قوانین
    /// <see cref="ShopChequeTransitions"/> را اعمال و در تاریخچه ثبت می‌کند.
    /// </summary>
    private async Task MoveShopChequeAsync(int chequeId, ChequeStatus target, string? reason, string? user)
    {
        if (reason?.Trim().Length > 200 || user?.Length > 120)
            throw new InvalidOperationException("علت یا نام کاربر حداکثر ۲۰۰ نویسه است.");
        if (!ShopChequeTransitions.IsGenericTarget(target))
            throw new InvalidOperationException($"تغییر به وضعیت «{ShopChequeTransitions.Label(target)}» از این مسیر انجام نمی‌شود.");
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var c = await _db.Cheques.FindAsync(chequeId)
            ?? throw new InvalidOperationException("چک یافت نشد.");
        if (await _db.SaleChequeCharges.AnyAsync(x => x.TransactionId == c.TransactionId))
            throw new InvalidOperationException("وضعیت چک این فاکتور از گردش اختصاصی تغییر می‌کند.");
        if (c.IsCleared || c.Status == ChequeStatus.Cleared || await _db.SaleChequeReceipts.AnyAsync(r => r.ChequeId == c.Id && r.ReversalDate == null))
            throw new InvalidOperationException("ابتدا وصول چک را از مسیر لغو وصول با حفظ گردش بانکی لغو کنید.");
        if (!ShopChequeTransitions.CanMove(c.Status, target))
            throw new InvalidOperationException($"تغییر وضعیت از «{ShopChequeTransitions.Label(c.Status)}» به «{ShopChequeTransitions.Label(target)}» مجاز نیست.");
        var note = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (target == ChequeStatus.Returned && note is null) note = "عودت توسط بانک";
        var oldStatus = c.Status;
        if (target == ChequeStatus.Bounced)
        {
            c.BouncedAt = DateTime.Now;
            c.BounceReason = note ?? "عدم موجودی کافی";
        }
        c.Status = target;
        _db.SaleChequeStatusEvents.Add(new Db.SaleChequeStatusEvent
        {
            CompanyId = c.CompanyId, OperationId = Guid.NewGuid(), ChequeId = c.Id,
            PreviousStatus = oldStatus, NewStatus = target, CreatedAt = DateTime.Now, CreatedBy = user,
            Reason = target == ChequeStatus.Bounced ? c.BounceReason : note
        });
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    /// <summary>بازگردانی وضعیت چک به در جریان (InHand).</summary>
    public async Task ResetChequeAsync(int chequeId, string? user)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var c = await _db.Cheques.FindAsync(chequeId)
            ?? throw new InvalidOperationException("چک یافت نشد.");
        if (await _db.SaleChequeCharges.AnyAsync(x => x.TransactionId == c.TransactionId))
            throw new InvalidOperationException("وضعیت چک این فاکتور از گردش اختصاصی تغییر می‌کند.");
        if (c.IsCleared || c.Status == ChequeStatus.Cleared || await _db.SaleChequeReceipts.AnyAsync(r => r.ChequeId == c.Id && r.ReversalDate == null))
            throw new InvalidOperationException("ابتدا وصول چک را از مسیر لغو وصول با حفظ گردش بانکی لغو کنید.");
        if (!ShopChequeTransitions.IsCorrectionReset(c.Status))
            throw new InvalidOperationException("بازگردانی فقط برای چک برگشت‌خورده یا عودت‌شده و به‌عنوان اصلاح ثبت مجاز است.");
        if (await _db.ShopExpenseCheques.AnyAsync(x => x.SourceChequeId == c.Id))
            throw new InvalidOperationException("این چک در هزینه‌ها استفاده شده است و قابل بازگردانی نیست.");
        var oldStatus = c.Status;
        c.Status = ChequeStatus.InHand;
        c.BouncedAt = null;
        c.BounceReason = null;
        _db.SaleChequeStatusEvents.Add(new Db.SaleChequeStatusEvent
        {
            CompanyId = c.CompanyId, OperationId = Guid.NewGuid(), ChequeId = c.Id,
            PreviousStatus = oldStatus, NewStatus = ChequeStatus.InHand, CreatedAt = DateTime.Now, CreatedBy = user,
            Reason = "اصلاح ثبت (بازگردانی به نزد ما)"
        });
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    /// <summary>ثبت پرداخت قسط.</summary>
    public Task PayInstallmentAsync(int installmentId)
    {
        // A status-only update has no account/date history and makes the bank
        // balance incorrect. New clients must use the explicit receipt route.
        throw new InvalidOperationException("برای تسویه قسط، حساب صندوق/بانک و تاریخ را در مدیریت اقساط فروشگاه انتخاب کنید.");
    }

    /// <summary>لغو پرداخت قسط (برگشت به حالت پرداخت‌نشده / بدهکار).</summary>
    public Task UnpayInstallmentAsync(int installmentId)
    {
        // Status-only legacy payments have no account history to reverse safely.
        throw new InvalidOperationException("تسویه قدیمی قسط فاقد گردش حساب قابل احراز است؛ پیش از لغو، سوابق آن باید بررسی شود.");
    }

    /// <summary>تسویه نسیه با مسیر وضعیت‌محور قدیمی قابل ثبت مالی قابل اتکا نیست.</summary>
    public Task SettleCreditAsync(int transactionId, decimal amount)
    {
        throw new InvalidOperationException("تسویه نسیه از مسیر قدیمی حساب و تاریخ گردش ندارد؛ از گزینه نسیه و سوابق در فهرست فاکتورها استفاده کنید.");
    }

    private Task<string> GenerateNumberAsync(TransactionType type) => DocumentNumbers.NextAsync(_db, type);

    /// <summary>بازسازی موجودی و قیمت میانگین یک کالا در یک انبار بر اساس کل اسناد (فقط در حافظه؛ ذخیره توسط فراخواننده).</summary>
    private async Task RecalcStockAsync(int warehouseId, int productId)
    {
        // A single Excel purchase can contain thousands of lines. Fetch only this
        // product's lines; loading the entire document once PER product is quadratic.
        var txns = await _db.Transactions.AsNoTracking()
            .Include(t => t.Lines.Where(l => l.ProductId == productId))
            .Where(t => t.WarehouseId == warehouseId && t.Lines.Any(l => l.ProductId == productId))
            .ToListAsync();
        txns = await ShopStockChronology.OrderForReplayAsync(_db, txns);

        decimal qty = 0, cost = 0;
        var product = await _db.Products.FindAsync(productId);
        var defaultCost = product?.PurchasePrice ?? 0;

        foreach (var t in txns)
        {
            foreach (var l in t.Lines.Where(l => l.ProductId == productId && !l.NonStockReturn))
            {
                switch (t.Type)
                {
                    case TransactionType.Purchase:
                        var newQty = qty + l.Quantity;
                        if (newQty != 0)
                            cost = (qty * cost + l.Quantity * l.Price) / newQty;
                        qty = newQty;
                        break;
                    case TransactionType.Sale:
                    case TransactionType.PurchaseReturn:
                    case TransactionType.WarrantyOut:
                    case TransactionType.Scrap:
                        qty -= l.Quantity;
                        break;
                    case TransactionType.SaleReturn:
                    case TransactionType.ScrapReturn:
                        if (!l.UnitCostSnapshot.HasValue || l.UnitCostSnapshot.Value < 0)
                            throw new InvalidOperationException("بهای ثبت‌شده کالای برگشتی معتبر نیست.");
                        var returnedQty = qty + l.Quantity;
                        if (returnedQty != 0)
                            cost = (qty * cost + l.Quantity * l.UnitCostSnapshot.Value) / returnedQty;
                        qty = returnedQty;
                        break;
                    default: // Adjustment / Initial
                        qty = l.Quantity;
                        if (cost == 0 && qty > 0) cost = l.Price > 0 ? l.Price : defaultCost;
                        break;
                }
            }
        }

        // ---------- ماژول انبارداری ----------
        // گردش اسناد رسید/حواله انبار هم به مانده اضافه می‌شود تا مانده «یکپارچه» بماند.
        var invStock = await _db.InvStocks.AsNoTracking()
            .FirstOrDefaultAsync(s => s.WarehouseId == warehouseId && s.ProductId == productId);
        if (invStock is not null)
        {
            qty += invStock.Quantity;
            if (invStock.AvgCost > 0) cost = invStock.AvgCost;
        }

        var stock = await _db.Stocks.FirstOrDefaultAsync(s => s.WarehouseId == warehouseId && s.ProductId == productId);
        if (qty == 0 && stock is null) return;

        if (stock is null)
        {
            stock = new Db.Stock { WarehouseId = warehouseId, ProductId = productId };
            _db.Stocks.Add(stock);
        }
        stock.Quantity = qty;
        stock.AvgCost = qty > 0 ? cost : defaultCost;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ================== مدیریت اقساط و چک‌های سامانه فروشگاهی ==================

    public async Task<ShopCreditSummary> GetShopCreditSummaryAsync()
    {
        var today = DateTime.Today;
        var cheques = await _db.Cheques.AsNoTracking().ToListAsync();
        // چک‌های اول دوره در دفتر چک خزانه ثبت شده‌اند؛ در همین داشبورد هم شمرده می‌شوند
        // تا شاخص‌ها با فهرست چک‌ها (که این دسته را هم نشان می‌دهد) هم‌خوان بمانند.
        var openingCheques = await _db.TrsCheques.AsNoTracking().Where(c => c.IsOpening).ToListAsync();
        var installments = await _db.Installments.AsNoTracking().ToListAsync();

        var cancelledIds = (await _db.SaleChequeCancellations.AsNoTracking()
            .Select(c => c.SaleTransactionId).ToListAsync()).ToHashSet();

        var inHand = cheques.Where(c => !c.IsCleared && c.Status != ChequeStatus.Cleared && c.Status != ChequeStatus.Bounced && c.Status is not (ChequeStatus.Cancelled or ChequeStatus.Refunded) && c.Status != ChequeStatus.Endorsed && !cancelledIds.Contains(c.TransactionId)).ToList();
        var cleared = cheques.Where(c => c.IsCleared || c.Status == ChequeStatus.Cleared).ToList();
        var bounced = cheques.Where(c => c.Status == ChequeStatus.Bounced && !cancelledIds.Contains(c.TransactionId)).ToList();

        var inHandOpening = openingCheques.Where(c => c.Status == ChequeStatus.InHand || c.Status == ChequeStatus.InCollection).ToList();
        var clearedOpening = openingCheques.Where(c => c.Status == ChequeStatus.Cleared).ToList();
        var bouncedOpening = openingCheques.Where(c => c.Status == ChequeStatus.Bounced).ToList();

        var pendingInst = installments.Where(i => !i.IsPaid && !cancelledIds.Contains(i.TransactionId)).ToList();
        var paidInst = installments.Where(i => i.IsPaid).ToList();
        var overdueInst = installments.Where(i => !i.IsPaid && i.DueDate.Date < today && !cancelledIds.Contains(i.TransactionId)).ToList();

        return new ShopCreditSummary
        {
            InHandChequesCount = inHand.Count + inHandOpening.Count,
            InHandChequesTotal = inHand.Sum(x => x.Amount) + inHandOpening.Sum(x => x.Amount),
            ClearedChequesCount = cleared.Count + clearedOpening.Count,
            ClearedChequesTotal = cleared.Sum(x => x.Amount) + clearedOpening.Sum(x => x.Amount),
            BouncedChequesCount = bounced.Count + bouncedOpening.Count,
            BouncedChequesTotal = bounced.Sum(x => x.Amount) + bouncedOpening.Sum(x => x.Amount),

            PendingInstallmentsCount = pendingInst.Count,
            PendingInstallmentsTotal = pendingInst.Sum(x => x.Amount),
            PaidInstallmentsCount = paidInst.Count,
            PaidInstallmentsTotal = paidInst.Sum(x => x.Amount),
            OverdueInstallmentsCount = overdueInst.Count,
            OverdueInstallmentsTotal = overdueInst.Sum(x => x.Amount)
        };
    }

    public async Task<List<ShopChequeItem>> GetShopChequesAsync(ChequeStatus? status, TransactionType? txnType, string? search)
    {
        var today = DateTime.Today;
        var q = _db.Cheques.AsNoTracking().AsQueryable();

        if (status.HasValue)
        {
            if (status.Value == ChequeStatus.Cleared)
                q = q.Where(c => c.IsCleared || c.Status == ChequeStatus.Cleared);
            else if (status.Value == ChequeStatus.Bounced)
                q = q.Where(c => c.Status == ChequeStatus.Bounced);
            else if (status.Value == ChequeStatus.Cancelled)
                q = q.Where(c => c.Status == ChequeStatus.Cancelled);
            else if (status.Value == ChequeStatus.Returned)
                q = q.Where(c => c.Status == ChequeStatus.Returned);
            else if (status.Value == ChequeStatus.Refunded)
                q = q.Where(c => c.Status == ChequeStatus.Refunded);
            else
                q = q.Where(c => !c.IsCleared && c.Status != ChequeStatus.Cleared && c.Status != ChequeStatus.Bounced && c.Status is not (ChequeStatus.Cancelled or ChequeStatus.Refunded) && c.Status != ChequeStatus.Endorsed);
        }

        var list = await q.OrderBy(c => c.DueDate).ToListAsync();
        if (list.Count == 0) return new List<ShopChequeItem>();

        var txnIds = list.Select(c => c.TransactionId).Distinct().ToList();
        var txns = await _db.Transactions.AsNoTracking()
            .Where(t => txnIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id);

        var partyIds = txns.Values.Where(t => t.PartyId.HasValue).Select(t => t.PartyId!.Value).Distinct().ToList();
        var parties = await _db.Parties.AsNoTracking()
            .Where(p => partyIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id);
        var chargedTxnIds = (await _db.SaleChequeCharges.AsNoTracking()
            .Where(c => txnIds.Contains(c.TransactionId)).Select(c => c.TransactionId).ToListAsync()).ToHashSet();

        var cancelledTxnIds = (await _db.SaleChequeCancellations.AsNoTracking()
            .Where(c => txnIds.Contains(c.SaleTransactionId)).Select(c => c.SaleTransactionId).ToListAsync()).ToHashSet();
        var result = new List<ShopChequeItem>();
        foreach (var c in list)
        {
            if (cancelledTxnIds.Contains(c.TransactionId) && !c.IsCleared && c.Status != ChequeStatus.Cleared && c.Status is not (ChequeStatus.Cancelled or ChequeStatus.Refunded)) continue;
            txns.TryGetValue(c.TransactionId, out var t);
            if (t is null || t.CompanyId != c.CompanyId)
                throw new InvalidOperationException("شرکت چک با فاکتور آن مطابقت ندارد؛ سابقه نیازمند بررسی است.");
            if (txnType.HasValue && t.Type != txnType.Value) continue;

            Db.Party? party = null;
            if (t?.PartyId.HasValue == true) parties.TryGetValue(t.PartyId.Value, out party);

            var item = new ShopChequeItem
            {
                Id = c.Id,
                TransactionId = c.TransactionId,
                HasChequeCharge = chargedTxnIds.Contains(c.TransactionId),
                OrderNumber = t?.Number ?? "—",
                TransactionType = t?.Type ?? TransactionType.Sale,
                PartyId = t?.PartyId ?? 0,
                PartyName = party?.Name ?? (c.OwnerName ?? "—"),
                PartyMobile = party?.Mobile,
                PartyPhone = party?.Phone,
                Number = c.Number,
                TrsAccountId = c.TrsAccountId,
                BankName = c.BankName,
                AccountInfo = c.AccountInfo,
                OwnerName = c.OwnerName,
                Amount = c.Amount,
                DueDate = c.DueDate,
                IsCleared = c.IsCleared || c.Status == ChequeStatus.Cleared,
                ClearedAt = c.ClearedAt,
                Status = c.Status,
                BouncedAt = c.BouncedAt,
                BounceReason = c.BounceReason,
                Note = c.Note,
                DaysOverdue = c.DueDate.Date < today ? (int)(today - c.DueDate.Date).TotalDays : 0
            };

            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim().ToLower();
                bool match = item.Number.ToLower().Contains(s) ||
                             item.PartyName.ToLower().Contains(s) ||
                             (item.BankName != null && item.BankName.ToLower().Contains(s)) ||
                             item.OrderNumber.ToLower().Contains(s) ||
                             PhoneSearch.Matches(s, item.PartyMobile, item.PartyPhone);
                if (!match) continue;
            }

            result.Add(item);
        }

        // چک‌های اول دوره در دفتر چک خزانه ثبت می‌شوند، نه در جدول چک فاکتور؛ بدون این بخش
        // در مدیریت اقساط و خزانه‌داری پنهان می‌مانند. با نشان «چک اول دوره» برگردانده می‌شوند.
        {
            var opening = await _db.TrsCheques.AsNoTracking()
                .Where(c => c.IsOpening)
                .OrderBy(c => c.DueDate)
                .ToListAsync();

            var openingPartyIds = opening.Select(c => c.PartyId).Where(id => id is > 0).Select(id => id!.Value).Distinct().ToList();
            var openingParties = openingPartyIds.Count == 0
                ? new Dictionary<int, Db.Party>()
                : await _db.Parties.AsNoTracking().Where(p => openingPartyIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

            foreach (var c in opening)
            {
                // نوع چک اول دوره از خود چک به دست می‌آید؛ فیلتر نوع سند همین‌جا اعمال می‌شود.
                var openingTxnType = c.Kind == ChequeKind.Issued ? TransactionType.Purchase : TransactionType.Sale;
                if (txnType.HasValue && txnType.Value != openingTxnType) continue;

                if (status.HasValue)
                {
                    var matches = status.Value switch
                    {
                        ChequeStatus.Cleared => c.Status == ChequeStatus.Cleared,
                        ChequeStatus.Bounced => c.Status == ChequeStatus.Bounced,
                        ChequeStatus.Cancelled => c.Status == ChequeStatus.Cancelled,
                        ChequeStatus.Returned => c.Status == ChequeStatus.Returned,
                        ChequeStatus.Refunded => c.Status == ChequeStatus.Refunded,
                        _ => c.Status == ChequeStatus.InHand || c.Status == ChequeStatus.InCollection || c.Status == ChequeStatus.Returned
                    };
                    if (!matches) continue;
                }

                Db.Party? openingParty = null;
                if (c.PartyId is > 0) openingParties.TryGetValue(c.PartyId.Value, out openingParty);
                var openingItem = new ShopChequeItem
                {
                    Id = c.Id,
                    TransactionId = 0,
                    HasChequeCharge = false,
                    OrderNumber = "مانده اول دوره",
                    TransactionType = openingTxnType,
                    PartyId = c.PartyId ?? 0,
                    PartyName = openingParty?.Name ?? (c.OwnerName ?? "—"),
                    PartyMobile = openingParty?.Mobile,
                    PartyPhone = openingParty?.Phone,
                    Number = c.Number,
                    TrsAccountId = c.TrsAccountId,
                    BankName = c.BankName,
                    AccountInfo = c.BranchName,
                    OwnerName = c.OwnerName,
                    Amount = c.Amount,
                    DueDate = c.DueDate,
                    IsCleared = c.Status == ChequeStatus.Cleared,
                    ClearedAt = c.StatusDate,
                    Status = c.Status,
                    Note = c.Description,
                    DaysOverdue = c.DueDate.Date < today ? (int)(today - c.DueDate.Date).TotalDays : 0,
                    IsOpening = true
                };

                if (!string.IsNullOrWhiteSpace(search))
                {
                    var s = search.Trim().ToLower();
                    bool match = openingItem.Number.ToLower().Contains(s) ||
                                 openingItem.PartyName.ToLower().Contains(s) ||
                                 (openingItem.BankName != null && openingItem.BankName.ToLower().Contains(s)) ||
                                 PhoneSearch.Matches(s, openingItem.PartyMobile, openingItem.PartyPhone);
                    if (!match) continue;
                }

                result.Add(openingItem);
            }
        }

        return result.OrderBy(c => c.DueDate).ToList();
    }

    public async Task<List<ShopInstallmentItem>> GetShopInstallmentsAsync(bool? isPaid, string? search)
    {
        var today = DateTime.Today;
        var q = _db.Installments.AsNoTracking().AsQueryable();

        if (isPaid.HasValue)
            q = q.Where(i => i.IsPaid == isPaid.Value);

        var list = await q.OrderBy(i => i.DueDate).ToListAsync();
        if (list.Count == 0) return new List<ShopInstallmentItem>();

        var txnIds = list.Select(i => i.TransactionId).Distinct().ToList();
        var txns = await _db.Transactions.AsNoTracking()
            .Where(t => txnIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id);
        var chargedTxnIds = (await _db.SaleChequeCharges.AsNoTracking()
            .Where(c => txnIds.Contains(c.TransactionId)).Select(c => c.TransactionId).ToListAsync()).ToHashSet();
        var cancelledTxnIds = (await _db.SaleChequeCancellations.AsNoTracking()
            .Where(c => txnIds.Contains(c.SaleTransactionId)).Select(c => c.SaleTransactionId).ToListAsync()).ToHashSet();

        var installmentIds = list.Select(i => i.Id).ToList();
        var trackedReceiptIds = (await _db.SaleChequeInstallmentReceipts.AsNoTracking()
            .Where(r => installmentIds.Contains(r.InstallmentId) && r.ReversalDate == null)
            .Select(r => r.InstallmentId).ToListAsync()).ToHashSet();

        var partyIds = txns.Values.Where(t => t.PartyId.HasValue).Select(t => t.PartyId!.Value).Distinct().ToList();
        var parties = await _db.Parties.AsNoTracking()
            .Where(p => partyIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id);

        var result = new List<ShopInstallmentItem>();
        foreach (var i in list)
        {
            if (cancelledTxnIds.Contains(i.TransactionId)) continue;
            txns.TryGetValue(i.TransactionId, out var t);
            if (t is null || t.CompanyId != i.CompanyId)
                throw new InvalidOperationException("شرکت قسط با فاکتور آن مطابقت ندارد؛ سابقه نیازمند بررسی است.");
            Db.Party? party = null;
            if (t?.PartyId.HasValue == true) parties.TryGetValue(t.PartyId.Value, out party);

            var item = new ShopInstallmentItem
            {
                Id = i.Id,
                TransactionId = i.TransactionId,
                HasChequeCharge = chargedTxnIds.Contains(i.TransactionId),
                TransactionType = t?.Type ?? TransactionType.Sale,
                HasTrackedReceipt = trackedReceiptIds.Contains(i.Id),
                OrderNumber = t?.Number ?? "—",
                PartyId = t?.PartyId ?? 0,
                PartyName = party?.Name ?? "—",
                PartyMobile = party?.Mobile,
                PartyPhone = party?.Phone,
                No = i.No,
                Amount = i.Amount,
                DueDate = i.DueDate,
                IsPaid = i.IsPaid,
                PaidAt = i.PaidAt,
                DaysOverdue = !i.IsPaid && i.DueDate.Date < today ? (int)(today - i.DueDate.Date).TotalDays : 0
            };

            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim().ToLower();
                bool match = item.PartyName.ToLower().Contains(s) ||
                             item.OrderNumber.ToLower().Contains(s) ||
                             PhoneSearch.Matches(s, item.PartyMobile, item.PartyPhone);
                if (!match) continue;
            }

            result.Add(item);
        }

        return result;
    }


    // ================== گزارش گردش حساب و مانده اشخاص (طلب و بدهی) ==================

    private sealed record ChequeStatementAdjustment(DateTime Date, decimal Amount);
    private sealed record ChequeStatementReceipt(DateTime Date, decimal Amount, bool IsEndorsement = false);
    private sealed record ChequeStatementReturn(DateTime Date, string ReturnNumber, decimal GoodsWithVat, decimal IncomeAmount);
    private sealed record ChequeStatementCancellation(DateTime Date, decimal ReversedGoodsWithVat, decimal ReversedIncomeDelta, decimal RefundedCashAmount);
    private sealed record ChequeStatementCreditSettlement(DateTime Date, SaleChequeCreditSettlementKind Kind, string? TargetNumber, decimal Amount);
    private sealed record ChequeStatementInboundAllocation(DateTime Date, string SourceNumber, decimal Amount);
    private sealed record ChequeStatementHistory(decimal CurrentIncome, decimal InitialIncome,
        decimal? CalculatorBaseAmount, decimal? CalculatorRatePercent, int? CalculatorMonths,
        List<ChequeStatementAdjustment> Adjustments,
        List<ChequeStatementReceipt> Receipts,
        List<ChequeStatementReturn> Returns,
        List<ChequeStatementReceipt> InstallmentReceipts,
        List<ChequeStatementCancellation> Cancellations,
        List<ChequeStatementCreditSettlement> CreditSettlements,
        List<ChequeStatementInboundAllocation> InboundAllocations);

    private async Task<Dictionary<int, ChequeStatementHistory>> LoadChequeStatementHistoryAsync(IReadOnlyCollection<int> partyIds)
    {
        if (partyIds.Count == 0) return new();
        var charges = await _db.SaleChequeCharges.AsNoTracking().Include(c => c.Transaction)
            .Where(c => c.Transaction.PartyId.HasValue && partyIds.Contains(c.Transaction.PartyId.Value) && c.Transaction.Type == TransactionType.Sale)
            .ToListAsync();
        var saleIds = charges.Select(c => c.TransactionId).ToList();
        var chargeIds = charges.Select(c => c.Id).ToList();
        var events = (await _db.SaleChequeChargeEvents.AsNoTracking().Where(e => chargeIds.Contains(e.SaleChequeChargeId)).ToListAsync())
            .ToLookup(e => e.SaleChequeChargeId);
        var receipts = (await _db.SaleChequeReceipts.AsNoTracking().Where(r => saleIds.Contains(r.TransactionId)).ToListAsync())
            .ToLookup(r => r.TransactionId);
        var endorsedReceipts = (await _db.ShopExpenseCheques.AsNoTracking()
            .Where(c => c.SourceTransactionId.HasValue && saleIds.Contains(c.SourceTransactionId.Value) && c.State == ExpenseChequeState.Cleared)
            .ToListAsync()).ToLookup(c => c.SourceTransactionId!.Value);
        var instReceipts = (await _db.SaleChequeInstallmentReceipts.AsNoTracking().Where(r => saleIds.Contains(r.TransactionId)).ToListAsync())
            .ToLookup(r => r.TransactionId);
        var returns = (await _db.SaleChequeReturns.AsNoTracking().Include(r => r.ReturnTransaction)
            .Where(r => saleIds.Contains(r.SaleTransactionId)).ToListAsync()).ToLookup(r => r.SaleTransactionId);
        var cancellations = (await _db.SaleChequeCancellations.AsNoTracking()
            .Where(c => saleIds.Contains(c.SaleTransactionId)).ToListAsync()).ToLookup(c => c.SaleTransactionId);
        var settlements = await _db.SaleChequeCreditSettlements.AsNoTracking().Include(s => s.SaleTransaction)
            .Include(s => s.TargetSaleTransaction)
            .Where(s => saleIds.Contains(s.SaleTransactionId) || (s.TargetSaleTransactionId.HasValue && saleIds.Contains(s.TargetSaleTransactionId.Value)))
            .ToListAsync();
        var outbound = settlements.ToLookup(s => s.SaleTransactionId);
        var inbound = settlements.Where(s => s.Kind == SaleChequeCreditSettlementKind.ApplyToSale && s.TargetSaleTransactionId.HasValue)
            .ToLookup(s => s.TargetSaleTransactionId!.Value);
        await SaleChequeSettlementLedger.EnsureStatementConsistencyAsync(_db, charges);
        var result = new Dictionary<int, ChequeStatementHistory>();
        foreach (var charge in charges)
        {
            var sale = charge.Transaction;
            var history = events[charge.Id];
            var saleReceipts = receipts[sale.Id];
            var saleInstReceipts = instReceipts[sale.Id];
            var receiptRows = saleReceipts.Select(r => new ChequeStatementReceipt(r.Date, r.Amount)).ToList();
            receiptRows.AddRange(saleReceipts.Where(r => r.ReversalDate.HasValue)
                .Select(r => new ChequeStatementReceipt(r.ReversalDate!.Value, -r.Amount)));
            receiptRows.AddRange(endorsedReceipts[sale.Id].Select(c => new ChequeStatementReceipt(c.SettledAt!.Value, c.Amount, true)));
            var instRows = saleInstReceipts.Select(r => new ChequeStatementReceipt(r.Date, r.Amount)).ToList();
            instRows.AddRange(saleInstReceipts.Where(r => r.ReversalDate.HasValue)
                .Select(r => new ChequeStatementReceipt(r.ReversalDate!.Value, -r.Amount)));
            result.Add(sale.Id, new ChequeStatementHistory(charge.Amount, charge.InitialAmount,
                charge.CalculatorBaseAmount, charge.CalculatorRatePercent, charge.CalculatorMonths,
                history.Where(e => e.Kind == SaleChequeChargeEventKind.DueDateAdjustment)
                    .Select(e => new ChequeStatementAdjustment(e.Date, e.IncomeDelta)).OrderBy(e => e.Date).ToList(),
                receiptRows.OrderBy(r => r.Date).ToList(),
                returns[sale.Id].OrderBy(r => r.Date).ThenBy(r => r.Id)
                    .Select(r => new ChequeStatementReturn(r.Date, r.ReturnTransaction.Number, r.GoodsAmount + r.VatAmount, r.IncomeAmount)).ToList(),
                instRows.OrderBy(r => r.Date).ToList(),
                cancellations[sale.Id].OrderBy(c => c.Date).ThenBy(c => c.Id)
                    .Select(c => new ChequeStatementCancellation(c.Date, c.ReversedGoodsAmount + c.ReversedVatAmount, c.ReversedIncomeDelta, c.RefundedCashAmount)).ToList(),
                outbound[sale.Id].OrderBy(c => c.Date).ThenBy(c => c.Id)
                    .Select(c => new ChequeStatementCreditSettlement(c.Date, c.Kind, c.TargetSaleTransaction?.Number, c.Amount)).ToList(),
                inbound[sale.Id].OrderBy(c => c.Date).ThenBy(c => c.Id)
                    .Select(c => new ChequeStatementInboundAllocation(c.Date, c.SaleTransaction.Number, c.Amount)).ToList()));
        }
        return result;
    }

    private static string DescribeChequeIncome(ChequeStatementHistory? history, string saleNumber)
    {
        var text = $"سود توافق‌شده بابت پرداخت چکی فاکتور {saleNumber}؛ جدا از کالا و بدون ارزش افزوده";
        // Old records may not contain calculator snapshots. Never invent their terms.
        if (history?.CalculatorBaseAmount is decimal amount &&
            history.CalculatorRatePercent is decimal rate && history.CalculatorMonths is int months)
        {
            var basis = Fa.Digits(amount.ToString("#,##0.##", CultureInfo.InvariantCulture));
            var percent = Fa.Digits(rate.ToString("0.######", CultureInfo.InvariantCulture));
            text += $" (مبنا {basis} ریال، {percent}٪ ماهانه، {Fa.Digits(months)} ماه)";
        }
        return text;
    }

    private sealed record ShopCashStatementEvent(int TransactionId, int PartyId, string OrderNumber,
        TransactionType Type, DateTime Date, decimal Amount, bool IsReversal, bool IsOpening);

    private async Task<List<ShopCashStatementEvent>> LoadShopCashStatementEventsAsync(IReadOnlyCollection<int> partyIds)
    {
        if (partyIds.Count == 0) return new();
        var entries = await _db.ShopOrderCashEntries.AsNoTracking()
            .Where(e => e.PartyId.HasValue && partyIds.Contains(e.PartyId.Value)).ToListAsync();
        await ShopOrderCashLedger.EnsureMatchedVouchersValidAsync(_db, entries);
        var trackedOrders = await _db.Transactions.AsNoTracking().Where(t => t.ShopCashLedgerEnabled && t.CashAmount > 0 &&
            t.PartyId.HasValue && partyIds.Contains(t.PartyId.Value)).ToListAsync();
        var activeEntriesByOrder = entries.Where(e => !e.ReversalDate.HasValue).ToLookup(e => e.TransactionId);
        if (trackedOrders.Any(t => activeEntriesByOrder[t.Id].Count(e =>
                e.CompanyId == t.CompanyId && e.PartyId == t.PartyId && e.Amount == t.CashAmount &&
                e.TrsAccountId == t.TrsAccountId && e.OrderType == t.Type) != 1 || t.CashAmount > t.SettledAmount))
            throw new InvalidOperationException("گردش نقدی فعال فاکتور در صورت‌حساب یافت نشد یا با فاکتور مطابقت ندارد.");
        var activeIds = entries.Where(e => !e.ReversalDate.HasValue).Select(e => e.TransactionId).Distinct().ToList();
        var activeOrders = activeIds.Count == 0 ? new List<Db.Transaction>() : await _db.Transactions.AsNoTracking()
            .Where(t => activeIds.Contains(t.Id)).ToListAsync();
        var byId = activeOrders.ToDictionary(t => t.Id);
        var result = new List<ShopCashStatementEvent>();
        foreach (var e in entries)
        {
            if (e.Amount <= 0 || e.OperationId == Guid.Empty || e.OrderType is not (TransactionType.Sale or TransactionType.Purchase) ||
                e.ReversalDate.HasValue != e.ReversalOperationId.HasValue || e.ReversalOperationId == Guid.Empty ||
                (e.ReversalDate.HasValue && e.ReversalDate.Value.Date < e.Date.Date))
                throw new InvalidOperationException("گردش نقدی صورت‌حساب ناقص است.");
            if (!e.ReversalDate.HasValue && (!byId.TryGetValue(e.TransactionId, out var order) ||
                !order.ShopCashLedgerEnabled || order.CompanyId != e.CompanyId || order.PartyId != e.PartyId ||
                order.Type != e.OrderType || order.CashAmount != e.Amount || order.TrsAccountId != e.TrsAccountId))
                throw new InvalidOperationException("گردش نقدی صورت‌حساب با فاکتور مطابقت ندارد.");
            result.Add(new ShopCashStatementEvent(e.TransactionId, e.PartyId!.Value, e.OrderNumber, e.OrderType, e.Date, e.Amount, false, e.IsOpening));
            if (e.ReversalDate.HasValue)
                result.Add(new ShopCashStatementEvent(e.TransactionId, e.PartyId.Value, e.OrderNumber, e.OrderType, e.ReversalDate.Value, e.Amount, true, false));
        }
        return result;
    }

    /// <summary>
    /// سود چک ثبت‌شدهٔ فاکتورهای خرید این طرف‌حساب‌ها. مبلغ فاکتور خرید این سود را
    /// شامل نمی‌شود، پس صورت‌حساب باید آن را جدا اضافه کند.
    /// </summary>
    private async Task<Dictionary<int, decimal>> LoadPurchaseChequeInterestAsync(IReadOnlyCollection<int> partyIds)
    {
        if (partyIds.Count == 0) return new();
        return await _db.PurchaseChequeInterests.AsNoTracking()
            .Where(x => x.Transaction.PartyId.HasValue && partyIds.Contains(x.Transaction.PartyId.Value))
            // TransactionId is unique. No decimal aggregate is needed (or supported by EF8 on SQLite).
            .Select(x => new { x.TransactionId, x.Amount })
            .ToDictionaryAsync(x => x.TransactionId, x => x.Amount);
    }

    private sealed record OrdinaryChequeStatementEvent(int TransactionId, int PartyId, string OrderNumber,
        TransactionType Type, DateTime Date, decimal Amount, bool IsReversal, bool IsEndorsement = false);

    private async Task<(List<OrdinaryChequeStatementEvent> Events, Dictionary<int, decimal> Active)> LoadOrdinaryChequeStatementEventsAsync(IReadOnlyCollection<int> partyIds)
    {
        if (partyIds.Count == 0) return (new(), new());
        var receipts = await _db.SaleChequeReceipts.AsNoTracking().Include(r => r.Transaction).Include(r => r.Cheque)
            .Where(r => r.Transaction.PartyId.HasValue && partyIds.Contains(r.Transaction.PartyId.Value) &&
                !_db.SaleChequeCharges.IgnoreQueryFilters().Any(c => c.TransactionId == r.TransactionId)).ToListAsync();
        var events = new List<OrdinaryChequeStatementEvent>();
        var active = new Dictionary<int, decimal>();
        foreach (var r in receipts)
        {
            var t = r.Transaction;
            if (r.CompanyId != t.CompanyId || r.Cheque.CompanyId != t.CompanyId || r.Cheque.TransactionId != t.Id ||
                t.Type is not (TransactionType.Sale or TransactionType.Purchase) || r.OperationId == Guid.Empty || r.Amount <= 0 || r.Date.Date < t.Date.Date ||
                r.ReversalDate.HasValue != r.ReversalOperationId.HasValue || r.ReversalOperationId == Guid.Empty ||
                (r.ReversalDate.HasValue && r.ReversalDate.Value.Date < r.Date.Date) ||
                (!r.ReversalDate.HasValue && (!r.Cheque.IsCleared || r.Cheque.Status != ChequeStatus.Cleared ||
                    r.Cheque.TrsAccountId != r.TrsAccountId || r.Cheque.Amount != r.Amount)))
                throw new InvalidOperationException("تاریخچه وصول چک با صورت‌حساب مطابقت ندارد.");
            events.Add(new OrdinaryChequeStatementEvent(t.Id, t.PartyId!.Value, t.Number, t.Type, r.Date, r.Amount, false));
            if (r.ReversalDate.HasValue)
                events.Add(new OrdinaryChequeStatementEvent(t.Id, t.PartyId.Value, t.Number, t.Type, r.ReversalDate.Value, r.Amount, true));
            else active[t.Id] = active.GetValueOrDefault(t.Id) + r.Amount;
        }
        var endorsements = await _db.ShopExpenseCheques.AsNoTracking().Include(c => c.SourceTransaction)
            .Include(c => c.SourceCheque).Include(c => c.Expense)
            .Where(c => c.State == ExpenseChequeState.Cleared && c.SourceTransaction != null &&
                c.SourceTransaction.PartyId.HasValue && partyIds.Contains(c.SourceTransaction.PartyId.Value) &&
                !_db.SaleChequeCharges.IgnoreQueryFilters().Any(x => x.TransactionId == c.SourceTransactionId)).ToListAsync();
        foreach (var c in endorsements)
        {
            var t = c.SourceTransaction!;
            if (c.Kind != ExpenseChequeKind.Received || c.CompanyId != t.CompanyId || c.Expense.CompanyId != t.CompanyId ||
                c.SourceCheque is null || c.SourceCheque.CompanyId != t.CompanyId || c.SourceCheque.TransactionId != t.Id ||
                c.SourceCheque.Status != ChequeStatus.Endorsed || c.SourceCheque.IsCleared || c.SourceCheque.Amount != c.Amount ||
                c.Amount != c.Expense.Amount || c.Amount <= 0 || c.OperationId == Guid.Empty || c.StatusOperationId is null ||
                !c.SettledAt.HasValue || c.SettledAt.Value.Date < c.HandedAt.Date || c.HandedAt.Date < t.Date.Date ||
                t.Type != TransactionType.Sale)
                throw new InvalidOperationException("تاریخچه چک خرج‌شده با صورت‌حساب مطابقت ندارد.");
            events.Add(new OrdinaryChequeStatementEvent(t.Id, t.PartyId!.Value, t.Number, t.Type, c.SettledAt.Value, c.Amount, false, true));
            active[t.Id] = active.GetValueOrDefault(t.Id) + c.Amount;
        }
        return (events, active);
    }

    private sealed record OrdinaryInstallmentStatementEvent(int TransactionId, int PartyId, string OrderNumber,
        TransactionType Type, DateTime Date, decimal Amount, bool IsReversal);

    private async Task<(List<OrdinaryInstallmentStatementEvent> Events, Dictionary<int, decimal> Active)> LoadOrdinaryInstallmentStatementEventsAsync(IReadOnlyCollection<int> partyIds)
    {
        if (partyIds.Count == 0) return (new(), new());
        var receipts = await _db.SaleChequeInstallmentReceipts.AsNoTracking().Include(r => r.Transaction).Include(r => r.Installment)
            .Where(r => r.Transaction.PartyId.HasValue && partyIds.Contains(r.Transaction.PartyId.Value) &&
                !_db.SaleChequeCharges.IgnoreQueryFilters().Any(c => c.TransactionId == r.TransactionId)).ToListAsync();
        var events = new List<OrdinaryInstallmentStatementEvent>();
        var active = new Dictionary<int, decimal>();
        foreach (var r in receipts)
        {
            var t = r.Transaction;
            if (r.CompanyId != t.CompanyId || r.Installment.CompanyId != t.CompanyId || r.Installment.TransactionId != t.Id ||
                t.Type is not (TransactionType.Sale or TransactionType.Purchase) || r.OperationId == Guid.Empty || r.Amount <= 0 || r.Date.Date < t.Date.Date ||
                r.ReversalDate.HasValue != r.ReversalOperationId.HasValue || r.ReversalOperationId == Guid.Empty ||
                (r.ReversalDate.HasValue && r.ReversalDate.Value.Date < r.Date.Date) ||
                (!r.ReversalDate.HasValue && (!r.Installment.IsPaid || r.Installment.Amount != r.Amount)))
                throw new InvalidOperationException("تاریخچه دریافت یا پرداخت قسط با صورت‌حساب مطابقت ندارد.");
            events.Add(new OrdinaryInstallmentStatementEvent(t.Id, t.PartyId!.Value, t.Number, t.Type, r.Date, r.Amount, false));
            if (r.ReversalDate.HasValue)
                events.Add(new OrdinaryInstallmentStatementEvent(t.Id, t.PartyId.Value, t.Number, t.Type, r.ReversalDate.Value, r.Amount, true));
            else active[t.Id] = active.GetValueOrDefault(t.Id) + r.Amount;
        }
        return (events, active);
    }

    private sealed record ShopCreditStatementEvent(int TransactionId, int PartyId, string OrderNumber,
        TransactionType Type, DateTime Date, decimal Amount, bool IsReversal);

    private async Task<(List<ShopCreditStatementEvent> Events, Dictionary<int, decimal> Active)> LoadShopCreditStatementEventsAsync(IReadOnlyCollection<int> partyIds)
    {
        if (partyIds.Count == 0) return (new(), new());
        var companyId = _db.ActiveCompanyId;
        // Include mismatched snapshots and parents so corruption cannot disappear behind company or party filters.
        var receipts = await _db.ShopOrderCreditReceipts.IgnoreQueryFilters().AsNoTracking().Include(r => r.Transaction).Include(r => r.TrsAccount)
            .Where(r => (!companyId.HasValue || r.CompanyId == companyId || r.Transaction.CompanyId == companyId) &&
                (partyIds.Contains(r.PartyId) || (r.Transaction.PartyId.HasValue && partyIds.Contains(r.Transaction.PartyId.Value))))
            .ToListAsync();
        var events = new List<ShopCreditStatementEvent>();
        var active = new Dictionary<int, decimal>();
        var multiCompany = receipts.Count > 0 && await _db.SystemCompanies.CountAsync() > 1;
        foreach (var r in receipts)
        {
            var t = r.Transaction;
            if (r.CompanyId != t.CompanyId || r.OrderType != t.Type || r.OrderNumber != t.Number || r.PartyId != t.PartyId ||
                (r.TrsAccount.CompanyId.HasValue && r.TrsAccount.CompanyId != t.CompanyId) ||
                (multiCompany && (t.CompanyId is not > 0 || r.TrsAccount.CompanyId != t.CompanyId)) ||
                t.Type is not (TransactionType.Sale or TransactionType.Purchase) || r.TrsAccountId <= 0 ||
                r.OperationId == Guid.Empty || r.Amount <= 0 || decimal.Round(r.Amount, 2) != r.Amount || r.Date == default || r.Date.Date < t.Date.Date ||
                r.ReversalDate.HasValue != r.ReversalOperationId.HasValue || r.ReversalDate.HasValue != r.ReversedAt.HasValue ||
                r.ReversalOperationId == Guid.Empty || (r.ReversalDate.HasValue && r.ReversalDate.Value.Date < r.Date.Date))
                throw new InvalidOperationException("تاریخچه نسیه با فاکتور و صورت‌حساب مطابقت ندارد.");
            events.Add(new ShopCreditStatementEvent(t.Id, r.PartyId, r.OrderNumber, r.OrderType, r.Date, r.Amount, false));
            if (r.ReversalDate.HasValue)
                events.Add(new ShopCreditStatementEvent(t.Id, r.PartyId, r.OrderNumber, r.OrderType, r.ReversalDate.Value, r.Amount, true));
            else active[t.Id] = active.GetValueOrDefault(t.Id) + r.Amount;
        }
        return (events, active);
    }

    private sealed record TradeInStatementEvent(int PartyId, DateTime Date, string Number, int? TransactionId,
        string Title, string Description, decimal Debit, decimal Credit);

    private async Task<(List<TradeInStatementEvent> Events, Dictionary<int, decimal> Allocations)> LoadTradeInStatementEventsAsync(IReadOnlyCollection<int> partyIds)
    {
        if (partyIds.Count == 0) return (new(), new());
        var company = _db.ActiveCompanyId;
        var sources = await _db.ShopTradeIns.IgnoreQueryFilters().AsNoTracking().Include(t => t.Party)
            .Where(t => partyIds.Contains(t.PartyId) && (!company.HasValue || t.CompanyId == company || t.Party.CompanyId == company))
            .ToListAsync();
        var sourceIds = sources.Select(t => t.Id).ToList();
        var uses = sourceIds.Count == 0 ? new List<Db.ShopTradeInUse>() : await _db.ShopTradeInUses.IgnoreQueryFilters()
            .AsNoTracking().Include(u => u.TradeIn).Include(u => u.TargetSale).Include(u => u.TrsAccount)
            .Include(u => u.TrsVoucher).ThenInclude(v => v!.Lines)
            .Where(u => sourceIds.Contains(u.TradeInId)).ToListAsync();
        var usesByTradeIn = uses.ToLookup(u => u.TradeInId);
        var events = new List<TradeInStatementEvent>();
        var allocations = new Dictionary<int, decimal>();
        foreach (var source in sources)
        {
            var own = usesByTradeIn[source.Id].ToList();
            if (source.CompanyId != source.Party.CompanyId || source.OperationId == Guid.Empty || source.Value <= 0 ||
                source.ReceivedAt == default || (source.FinalizedAt.HasValue && source.FinalizedAt.Value.Date < source.ReceivedAt.Date) ||
                (!source.FinalizedAt.HasValue && own.Count != 0) || own.Sum(u => u.Amount) > source.Value)
                throw new InvalidOperationException("پذیرش یا اعتبار تعویض با صورت‌حساب مطابقت ندارد.");
            if (!source.FinalizedAt.HasValue) continue;
            events.Add(new TradeInStatementEvent(source.PartyId, source.FinalizedAt.Value, source.Number, null,
                "اعتبار طرح تعویض", $"ارزش دستگاه {source.DeviceType} در پذیرش {source.Number}", 0m, source.Value));
            foreach (var use in own)
            {
                if (use.CompanyId != source.CompanyId || use.OperationId == Guid.Empty || use.Amount <= 0 ||
                    use.Date == default || use.Date.Date < source.FinalizedAt.Value.Date)
                    throw new InvalidOperationException("گردش اعتبار تعویض با پذیرش مطابقت ندارد.");
                if (use.Kind == TradeInUseKind.ApplyToSale)
                {
                    var sale = use.TargetSale;
                    if (sale is null || sale.Type != TransactionType.Sale || sale.CompanyId != source.CompanyId ||
                        sale.PartyId != source.PartyId || use.Date.Date < sale.Date.Date ||
                        use.TrsAccountId.HasValue || use.TrsVoucherId.HasValue)
                        throw new InvalidOperationException("فاکتور مقصد اعتبار تعویض معتبر نیست.");
                    allocations[sale.Id] = allocations.GetValueOrDefault(sale.Id) + use.Amount;
                    events.Add(new TradeInStatementEvent(source.PartyId, use.Date, source.Number, sale.Id,
                        "مصرف اعتبار تعویض", $"انتقال از پذیرش {source.Number} به فاکتور {sale.Number}", use.Amount, 0m));
                    events.Add(new TradeInStatementEvent(source.PartyId, use.Date, sale.Number, sale.Id,
                        "تسویه از اعتبار تعویض", $"تسویه فاکتور {sale.Number} از اعتبار پذیرش {source.Number}", 0m, use.Amount));
                }
                else if (use.Kind == TradeInUseKind.Refund)
                {
                    var v = use.TrsVoucher;
                    if (use.TargetSaleId.HasValue || use.TrsAccountId is not > 0 || use.TrsAccount is null || v is null ||
                        v.CompanyId != source.CompanyId || v.Kind != TreasuryKind.Payment || v.Status != TreasuryStatus.Confirmed ||
                        v.PartyId != source.PartyId || v.Date.Date != use.Date.Date || v.TotalAmount != use.Amount ||
                        v.Lines.Count != 1 || v.Lines[0].TrsAccountId != use.TrsAccountId || v.Lines[0].Amount != use.Amount ||
                        v.Lines[0].Method is PayMethod.Cheque or PayMethod.Discount ||
                        (use.TrsAccount.CompanyId.HasValue && use.TrsAccount.CompanyId != source.CompanyId))
                        throw new InvalidOperationException("سند پرداخت اعتبار تعویض با گردش مشتری مطابقت ندارد.");
                    events.Add(new TradeInStatementEvent(source.PartyId, use.Date, source.Number, null,
                        "پرداخت اعتبار تعویض", $"پرداخت اعتبار پذیرش {source.Number}", use.Amount, 0m));
                }
                else throw new InvalidOperationException("نوع گردش اعتبار تعویض معتبر نیست.");
            }
        }
        return (events, allocations);
    }

    private sealed record PartyFacInvoiceStatementEvent(
        int InvoiceId, int PartyId, DateTime Date, string DocumentNumber, string? ReferenceNumber, InvoiceKind Kind,
        decimal Debit, decimal Credit, bool IsSettlement, int? VoucherNumber, bool IsReversal = false);

    /// <summary>
    /// گردش فاکتورهای قطعیِ اعتباری را وارد دفتر اشخاص می‌کند. فاکتور برگشت فروش
    /// بستانکار و برگشت خرید بدهکار است؛ تخصیص دریافت/پرداخت خزانه اثر معکوس دارد.
    /// برگشت نقدی روی حساب شخص نمی‌نشیند و در گردش صندوق/بانک ثبت شده است.
    /// </summary>
    private async Task<Dictionary<int, List<PartyFacInvoiceStatementEvent>>> LoadPartyFacInvoiceStatementEventsAsync(
        IReadOnlyCollection<int> partyIds)
    {
        if (partyIds.Count == 0) return new();

        var invoices = await _db.FacInvoices.AsNoTracking()
            .Where(i => i.PartyId.HasValue && partyIds.Contains(i.PartyId.Value)
                        && !i.IsDeleted && i.Status == InvoiceStatus.Confirmed
                        && i.Settlement == SettlementType.Credit && i.TotalNet > 0
                        && (i.Kind == InvoiceKind.Sale || i.Kind == InvoiceKind.Purchase || i.Kind == InvoiceKind.SaleReturn || i.Kind == InvoiceKind.PurchaseReturn))
            .Select(i => new { i.Id, PartyId = i.PartyId!.Value, i.Number, i.RefNumber, i.Kind, i.Date, i.TotalNet })
            .ToListAsync();
        if (invoices.Count == 0) return new();

        var invoiceIds = invoices.Select(i => i.Id).ToList();
        var invoiceById = invoices.ToDictionary(i => i.Id);
        var result = new List<PartyFacInvoiceStatementEvent>();
        foreach (var invoice in invoices)
        {
            var isDebit = invoice.Kind is InvoiceKind.Sale or InvoiceKind.PurchaseReturn;
            result.Add(new PartyFacInvoiceStatementEvent(invoice.Id, invoice.PartyId, invoice.Date,
                invoice.Number.ToString(), invoice.RefNumber, invoice.Kind, isDebit ? invoice.TotalNet : 0m,
                isDebit ? 0m : invoice.TotalNet, false, null));
        }

        var allocationRows = await _db.TrsInvoiceAllocations.AsNoTracking()
            .Where(a => invoiceIds.Contains(a.InvoiceId) && a.TrsVoucher != null
                        && a.TrsVoucher.Status == TreasuryStatus.Confirmed)
            .Select(a => new { a.TrsVoucherId, a.InvoiceId, a.Amount,
                VoucherTotal = a.TrsVoucher!.TotalAmount, a.TrsVoucher.Date, a.TrsVoucher.Number })
            .ToListAsync();
        var voucherIds = allocationRows.Select(a => a.TrsVoucherId).Distinct().ToList();
        var allAllocationRows = new List<(int VoucherId, int InvoiceId, decimal Amount, decimal VoucherTotal)>();
        if (voucherIds.Count > 0)
        {
            var allRows = await _db.TrsInvoiceAllocations.AsNoTracking()
                .Where(a => voucherIds.Contains(a.TrsVoucherId))
                .Select(a => new { a.TrsVoucherId, a.InvoiceId, a.Amount, VoucherTotal = a.TrsVoucher!.TotalAmount })
                .ToListAsync();
            allAllocationRows.AddRange(allRows.Select(a => (a.TrsVoucherId, a.InvoiceId, a.Amount, a.VoucherTotal)));
        }

        // تخصیص‌های قدیمیِ تک‌فاکتوری پیش از جدول TrsInvoiceAllocations.
        var legacyRows = await _db.TrsVouchers.AsNoTracking()
            .Where(v => v.InvoiceId.HasValue && invoiceIds.Contains(v.InvoiceId.Value)
                        && v.Status == TreasuryStatus.Confirmed && !v.InvoiceAllocations.Any())
            .Select(v => new { VoucherId = v.Id, InvoiceId = v.InvoiceId!.Value, v.TotalAmount, v.Date, v.Number })
            .ToListAsync();
        foreach (var legacy in legacyRows)
            allAllocationRows.Add((legacy.VoucherId, legacy.InvoiceId, legacy.TotalAmount, legacy.TotalAmount));

        var allVoucherIds = allAllocationRows.Select(a => a.VoucherId).Distinct().ToList();
        if (allVoucherIds.Count == 0) return result.GroupBy(e => e.PartyId).ToDictionary(g => g.Key, g => g.ToList());

        var voucherMeta = allocationRows.GroupBy(a => a.TrsVoucherId).ToDictionary(g => g.Key,
            g => (g.First().Date, g.First().Number));
        foreach (var legacy in legacyRows) voucherMeta[legacy.VoucherId] = (legacy.Date, legacy.Number);
        // A later bounce must not erase a valid refund from a previous period. Replay only the
        // dated changes to the reversed cheque total, then apportion each delta with treasury's math.
        var cheques = (await _db.TrsCheques.AsNoTracking().Include(c => c.Actions)
            .Where(c => c.TrsVoucherId.HasValue && allVoucherIds.Contains(c.TrsVoucherId.Value)).ToListAsync())
            .ToLookup(c => c.TrsVoucherId!.Value);
        foreach (var group in allAllocationRows.GroupBy(a => a.VoucherId))
        {
            var meta = voucherMeta[group.Key];
            var sources = group.Select(a => new InvoiceSettlementSource { VoucherId = a.VoucherId, InvoiceId = a.InvoiceId,
                Amount = a.Amount, VoucherTotal = a.VoucherTotal }).ToList();
            var changes = new SortedDictionary<DateTime, decimal> { [meta.Date.Date] = 0m };
            foreach (var cheque in cheques[group.Key])
            {
                bool reversed = false;
                void Change(DateTime date, ChequeStatus status)
                {
                    var next = status is ChequeStatus.Bounced or ChequeStatus.Cancelled;
                    if (next == reversed) return;
                    var day = date.Date < meta.Date.Date ? meta.Date.Date : date.Date;
                    changes[day] = changes.GetValueOrDefault(day) + (next ? cheque.Amount : -cheque.Amount);
                    reversed = next;
                }
                foreach (var action in cheque.Actions.OrderBy(a => a.Date).ThenBy(a => a.Id)) Change(action.Date, action.Status);
                if ((cheque.Status is ChequeStatus.Bounced or ChequeStatus.Cancelled) != reversed)
                {
                    if (cheque.StatusDate is not DateTime date || cheque.Actions.Any(a => a.Date.Date > date.Date))
                        throw new InvalidOperationException("تاریخ تغییر وضعیت چک خزانه مشخص نیست؛ برای صورت‌حساب، سوابق چک را بررسی کنید.");
                    Change(date, cheque.Status);
                }
            }
            var reversedAmount = 0m;
            var previous = new Dictionary<int, decimal>();
            foreach (var (day, change) in changes)
            {
                reversedAmount += change;
                var effective = InvoiceSettlementMath.Calculate(sources, new Dictionary<int, decimal> { [group.Key] = reversedAmount });
                foreach (var (id, amount) in effective)
                {
                    var delta = amount - previous.GetValueOrDefault(id);
                    if (delta == 0 || !invoiceById.TryGetValue(id, out var invoice)) continue;
                    var signed = invoice.Kind is InvoiceKind.Sale or InvoiceKind.PurchaseReturn ? -delta : delta;
                    result.Add(new PartyFacInvoiceStatementEvent(id, invoice.PartyId, day, invoice.Number.ToString(),
                        invoice.RefNumber, invoice.Kind, Math.Max(0m, signed), Math.Max(0m, -signed), true, meta.Number, delta < 0));
                }
                previous = effective;
            }
        }

        return result.GroupBy(e => e.PartyId).ToDictionary(g => g.Key, g => g.OrderBy(e => e.Date).ThenBy(e => e.InvoiceId).ToList());
    }

    public async Task<PartyStatementReportDto> GetPartyStatementSummaryReportAsync(PartyType? type = null, DateTime? from = null, DateTime? to = null, string? search = null)
    {
        DateRangeFilter.EnsureValid(from, to);
        if (from.HasValue && to.HasValue && from.Value.Date > to.Value.Date)
            throw new InvalidOperationException("تاریخ شروع صورت‌حساب نمی‌تواند پس از تاریخ پایان باشد.");
        var partiesQ = _db.Parties.AsNoTracking().AsQueryable();
        if (type.HasValue) partiesQ = partiesQ.Where(p => p.Type == type.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            // نام، موبایل و تلفن ثابت — با همسانسازی شماره (ارقام فارسی، +98، صفر آغازین)
            partiesQ = partiesQ.MatchingPhone(search.Trim());
        }

        var parties = await partiesQ.OrderBy(p => p.Name).ToListAsync();
        var partyIds = parties.Select(p => p.Id).ToList();
        var chequeHistory = await LoadChequeStatementHistoryAsync(partyIds);
        var shopCashEvents = (await LoadShopCashStatementEventsAsync(partyIds)).ToLookup(e => e.PartyId);
        var (ordinaryChequeEvents, activeOrdinaryCheques) = await LoadOrdinaryChequeStatementEventsAsync(partyIds);
        var ordinaryChequesByParty = ordinaryChequeEvents.ToLookup(e => e.PartyId);
        var (ordinaryInstallmentEvents, activeOrdinaryInstallments) = await LoadOrdinaryInstallmentStatementEventsAsync(partyIds);
        var ordinaryInstallmentsByParty = ordinaryInstallmentEvents.ToLookup(e => e.PartyId);
        var (shopCreditEvents, activeShopCredits) = await LoadShopCreditStatementEventsAsync(partyIds);
        var shopCreditsByParty = shopCreditEvents.ToLookup(e => e.PartyId);
        var (tradeInEvents, activeTradeInAllocations) = await LoadTradeInStatementEventsAsync(partyIds);
        var tradeInsByParty = tradeInEvents.ToLookup(e => e.PartyId);
        var legacyInboundAllocations = (await _db.SaleChequeCreditSettlements.AsNoTracking()
            .Include(s => s.SaleTransaction)
            .Where(s => s.Kind == SaleChequeCreditSettlementKind.ApplyToSale &&
                        s.TargetSaleTransactionId.HasValue &&
                        s.TargetSaleTransaction!.PartyId.HasValue &&
                        partyIds.Contains(s.TargetSaleTransaction.PartyId.Value))
            .ToListAsync())
            .Where(s => !chequeHistory.ContainsKey(s.TargetSaleTransactionId!.Value))
            .ToLookup(s => s.TargetSaleTransactionId!.Value);
        var purchaseInterestByTxn = await LoadPurchaseChequeInterestAsync(partyIds);
        var facInvoiceEvents = await LoadPartyFacInvoiceStatementEventsAsync(partyIds);

        // اسناد فروشگاه
        var txns = await _db.Transactions.AsNoTracking()
            .Where(t => t.PartyId != null && partyIds.Contains(t.PartyId.Value))
            .OrderBy(t => t.Date).ThenBy(t => t.Id)
            .ToListAsync();

        var report = new PartyStatementReportDto();

        foreach (var p in parties)
        {
            var pTxns = txns.Where(t => t.PartyId == p.Id).ToList();

            decimal openDebit = 0;
            decimal openCredit = 0;
            decimal periodDebit = 0;
            decimal periodCredit = 0;

            foreach (var t in pTxns)
            {
                if (!chequeHistory.ContainsKey(t.Id) && t.SettledAmount < (t.ShopCashLedgerEnabled ? t.CashAmount : 0m) +
                    activeOrdinaryCheques.GetValueOrDefault(t.Id) + activeOrdinaryInstallments.GetValueOrDefault(t.Id) + activeShopCredits.GetValueOrDefault(t.Id) + activeTradeInAllocations.GetValueOrDefault(t.Id) + legacyInboundAllocations[t.Id].Sum(a => a.Amount))
                    throw new InvalidOperationException("تسویه فاکتور با گردش‌های ثبت‌شده صورت‌حساب مطابقت ندارد.");
                var isOpening = t.Description != null && t.Description.Contains("افتتاح");
                var isBefore = from.HasValue && t.Date.Date < from.Value.Date;

                // در منطق فروشگاهی:
                // فروش = افزایش طلب ما از شخص (بدهکار شدن طرف حساب)
                // خرید = افزایش بدهی ما به شخص (بستانکار شدن طرف حساب)
                var initialSaleTotal = t.Type == TransactionType.Sale && chequeHistory.TryGetValue(t.Id, out var saleHistory)
                    ? t.Amount - saleHistory.CurrentIncome + saleHistory.InitialIncome : t.Amount;
                decimal debit = t.Type == TransactionType.Sale ? initialSaleTotal : t.Type == TransactionType.PurchaseReturn && t.ReturnOfOrderId.HasValue ? t.Amount : 0;
                // سود چک خرید تعهد ما به تأمین‌کننده است (هزینهٔ مالی) و مبلغ فاکتور
                // (کالا) را بالا نمی‌برد؛ در صورت‌حساب طرف حساب هر دو بستانکار می‌شوند.
                decimal credit = t.Type == TransactionType.Purchase
                    ? t.Amount + purchaseInterestByTxn.GetValueOrDefault(t.Id) : t.Type == TransactionType.SaleReturn && t.ReturnOfOrderId.HasValue ? t.Amount : 0;

                // برای فروش دارای سود، فقط نقد اولیه در تاریخ فاکتور قرار می‌گیرد؛ وصول‌ها تاریخ مستقل دارند.
                if (t.Type == TransactionType.Sale && (t.SettledAmount > 0 ||
                    (chequeHistory.ContainsKey(t.Id) && t.CashAmount > 0)))
                {
                    var legacyAllocSum = legacyInboundAllocations[t.Id].Sum(a => a.Amount);
                    credit += chequeHistory.ContainsKey(t.Id) ? t.CashAmount :
                        Math.Max(0m, t.SettledAmount - legacyAllocSum - (t.ShopCashLedgerEnabled ? t.CashAmount : 0m) - activeOrdinaryCheques.GetValueOrDefault(t.Id) - activeOrdinaryInstallments.GetValueOrDefault(t.Id) - activeShopCredits.GetValueOrDefault(t.Id) - activeTradeInAllocations.GetValueOrDefault(t.Id));
                }
                // اگر بخشی از خرید پرداخت شده باشد، بدهکار می‌شود (کاهش بدهی)
                if (t.Type == TransactionType.Purchase && t.SettledAmount > 0)
                {
                    debit += Math.Max(0m, t.SettledAmount - (t.ShopCashLedgerEnabled ? t.CashAmount : 0m) - activeOrdinaryCheques.GetValueOrDefault(t.Id) - activeOrdinaryInstallments.GetValueOrDefault(t.Id) - activeShopCredits.GetValueOrDefault(t.Id));
                }

                if (isBefore || (isOpening && (!to.HasValue || t.Date.Date <= to.Value.Date)))
                {
                    openDebit += debit;
                    openCredit += credit;
                }
                else if (!isOpening)
                {
                    if (!to.HasValue || t.Date.Date <= to.Value.Date)
                    {
                        periodDebit += debit;
                        periodCredit += credit;
                    }
                }
                foreach (var alloc in legacyInboundAllocations[t.Id])
                {
                    if (from.HasValue && alloc.Date.Date < from.Value.Date) openCredit += alloc.Amount;
                    else if (!to.HasValue || alloc.Date.Date <= to.Value.Date) periodCredit += alloc.Amount;
                }
                if (t.Type == TransactionType.Sale && chequeHistory.TryGetValue(t.Id, out var adjustments))
                {
                    foreach (var adjustment in adjustments.Adjustments)
                    {
                        var adjustmentDebit = Math.Max(0, adjustment.Amount);
                        var adjustmentCredit = Math.Max(0, -adjustment.Amount);
                        if (from.HasValue && adjustment.Date.Date < from.Value.Date)
                        {
                            openDebit += adjustmentDebit;
                            openCredit += adjustmentCredit;
                        }
                        else if (!to.HasValue || adjustment.Date.Date <= to.Value.Date)
                        {
                            periodDebit += adjustmentDebit;
                            periodCredit += adjustmentCredit;
                        }
                    }
                    foreach (var receipt in adjustments.Receipts.Concat(adjustments.InstallmentReceipts))
                    {
                        var receiptDebit = Math.Max(0, -receipt.Amount);
                        var receiptCredit = Math.Max(0, receipt.Amount);
                        if (from.HasValue && receipt.Date.Date < from.Value.Date)
                        { openDebit += receiptDebit; openCredit += receiptCredit; }
                        else if (!to.HasValue || receipt.Date.Date <= to.Value.Date)
                        { periodDebit += receiptDebit; periodCredit += receiptCredit; }
                    }
                    foreach (var ret in adjustments.Returns)
                    {
                        var returnCredit = ret.GoodsWithVat + ret.IncomeAmount;
                        if (from.HasValue && ret.Date.Date < from.Value.Date)
                            openCredit += returnCredit;
                        else if (!to.HasValue || ret.Date.Date <= to.Value.Date)
                            periodCredit += returnCredit;
                    }
                    foreach (var cn in adjustments.Cancellations)
                    {
                        var cnCredit = cn.ReversedGoodsWithVat + Math.Max(0m, -cn.ReversedIncomeDelta);
                        var cnDebit = Math.Max(0m, cn.ReversedIncomeDelta) + cn.RefundedCashAmount;
                        if (from.HasValue && cn.Date.Date < from.Value.Date)
                        { openDebit += cnDebit; openCredit += cnCredit; }
                        else if (!to.HasValue || cn.Date.Date <= to.Value.Date)
                        { periodDebit += cnDebit; periodCredit += cnCredit; }
                    }
                    foreach (var cs in adjustments.CreditSettlements)
                    {
                        if (from.HasValue && cs.Date.Date < from.Value.Date) openDebit += cs.Amount;
                        else if (!to.HasValue || cs.Date.Date <= to.Value.Date) periodDebit += cs.Amount;
                    }
                    foreach (var ia in adjustments.InboundAllocations)
                    {
                        if (from.HasValue && ia.Date.Date < from.Value.Date) openCredit += ia.Amount;
                        else if (!to.HasValue || ia.Date.Date <= to.Value.Date) periodCredit += ia.Amount;
                    }
                }
            }

            foreach (var e in shopCashEvents[p.Id])
            {
                var isDebit = (e.Type == TransactionType.Purchase) != e.IsReversal;
                if ((e.IsOpening && (!to.HasValue || e.Date.Date <= to.Value.Date)) || (from.HasValue && e.Date.Date < from.Value.Date))
                { if (isDebit) openDebit += e.Amount; else openCredit += e.Amount; }
                else if (!to.HasValue || e.Date.Date <= to.Value.Date)
                { if (isDebit) periodDebit += e.Amount; else periodCredit += e.Amount; }
            }

            foreach (var e in ordinaryChequesByParty[p.Id])
            {
                var isDebit = (e.Type == TransactionType.Purchase) != e.IsReversal;
                if (from.HasValue && e.Date.Date < from.Value.Date)
                { if (isDebit) openDebit += e.Amount; else openCredit += e.Amount; }
                else if (!to.HasValue || e.Date.Date <= to.Value.Date)
                { if (isDebit) periodDebit += e.Amount; else periodCredit += e.Amount; }
            }

            foreach (var e in ordinaryInstallmentsByParty[p.Id])
            {
                var isDebit = (e.Type == TransactionType.Purchase) != e.IsReversal;
                if (from.HasValue && e.Date.Date < from.Value.Date)
                { if (isDebit) openDebit += e.Amount; else openCredit += e.Amount; }
                else if (!to.HasValue || e.Date.Date <= to.Value.Date)
                { if (isDebit) periodDebit += e.Amount; else periodCredit += e.Amount; }
            }

            foreach (var e in shopCreditsByParty[p.Id])
            {
                var isDebit = (e.Type == TransactionType.Purchase) != e.IsReversal;
                if (from.HasValue && e.Date.Date < from.Value.Date)
                { if (isDebit) openDebit += e.Amount; else openCredit += e.Amount; }
                else if (!to.HasValue || e.Date.Date <= to.Value.Date)
                { if (isDebit) periodDebit += e.Amount; else periodCredit += e.Amount; }
            }

            foreach (var e in tradeInsByParty[p.Id])
            {
                if (from.HasValue && e.Date.Date < from.Value.Date) { openDebit += e.Debit; openCredit += e.Credit; }
                else if (!to.HasValue || e.Date.Date <= to.Value.Date) { periodDebit += e.Debit; periodCredit += e.Credit; }
            }

            foreach (var e in facInvoiceEvents.GetValueOrDefault(p.Id) ?? new())
            {
                if (from.HasValue && e.Date.Date < from.Value.Date)
                { openDebit += e.Debit; openCredit += e.Credit; }
                else if (!to.HasValue || e.Date.Date <= to.Value.Date)
                { periodDebit += e.Debit; periodCredit += e.Credit; }
            }

            var item = new PartyBalanceSummaryDto
            {
                PartyId = p.Id,
                PartyName = p.Name,
                Mobile = p.Mobile,
                PartyType = p.Type,
                OpeningDebit = openDebit,
                OpeningCredit = openCredit,
                PeriodDebit = periodDebit,
                PeriodCredit = periodCredit
            };

            report.Items.Add(item);

            if (item.RemainingBalance > 0)
            {
                report.TotalReceivable += item.RemainingBalance;
                report.DebtorCount++;
            }
            else if (item.RemainingBalance < 0)
            {
                report.TotalPayable += Math.Abs(item.RemainingBalance);
                report.CreditorCount++;
            }
        }

        return report;
    }

    public async Task<PartyStatementDetailDto> GetPartyStatementDetailAsync(int partyId, DateTime? from = null, DateTime? to = null)
    {
        DateRangeFilter.EnsureValid(from, to);
        if (from.HasValue && to.HasValue && from.Value.Date > to.Value.Date)
            throw new InvalidOperationException("تاریخ شروع صورت‌حساب نمی‌تواند پس از تاریخ پایان باشد.");
        var party = await _db.Parties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == partyId)
            ?? throw new InvalidOperationException("طرف حساب یافت نشد.");

        var txns = await _db.Transactions.AsNoTracking()
            .Include(t => t.Lines)
            .Where(t => t.PartyId == partyId)
            .OrderBy(t => t.Date).ThenBy(t => t.Id)
            .ToListAsync();

        // اصل سود و تعدیلات در تاریخ واقعی خودشان نمایش داده می‌شوند.
        var chequeHistory = await LoadChequeStatementHistoryAsync(new[] { partyId });
        var shopCashEvents = await LoadShopCashStatementEventsAsync(new[] { partyId });
        var (ordinaryChequeEvents, activeOrdinaryCheques) = await LoadOrdinaryChequeStatementEventsAsync(new[] { partyId });
        var (ordinaryInstallmentEvents, activeOrdinaryInstallments) = await LoadOrdinaryInstallmentStatementEventsAsync(new[] { partyId });
        var (shopCreditEvents, activeShopCredits) = await LoadShopCreditStatementEventsAsync(new[] { partyId });
        var (tradeInEvents, activeTradeInAllocations) = await LoadTradeInStatementEventsAsync(new[] { partyId });
        var legacyInboundAllocations = (await _db.SaleChequeCreditSettlements.AsNoTracking()
            .Include(s => s.SaleTransaction)
            .Where(s => s.Kind == SaleChequeCreditSettlementKind.ApplyToSale &&
                        s.TargetSaleTransactionId.HasValue &&
                        s.TargetSaleTransaction!.PartyId == partyId)
            .ToListAsync())
            .Where(s => !chequeHistory.ContainsKey(s.TargetSaleTransactionId!.Value))
            .ToLookup(s => s.TargetSaleTransactionId!.Value);
        var purchaseInterestByTxn = await LoadPurchaseChequeInterestAsync(new[] { partyId });
        var facInvoiceEvents = await LoadPartyFacInvoiceStatementEventsAsync(new[] { partyId });
        var partyFacInvoiceEvents = facInvoiceEvents.GetValueOrDefault(partyId) ?? new List<PartyFacInvoiceStatementEvent>();

        var result = new PartyStatementDetailDto
        {
            PartyId = party.Id,
            PartyName = party.Name,
            Mobile = party.Mobile,
            PartyType = party.Type
        };

        decimal runningBalance = 0; // مثبت = طلب ما (بدهکار)، منفی = بدهی ما (بستانکار)
        decimal openDebit = 0;
        decimal openCredit = 0;

        foreach (var t in txns)
        {
            if (!chequeHistory.ContainsKey(t.Id) && t.SettledAmount < (t.ShopCashLedgerEnabled ? t.CashAmount : 0m) +
                activeOrdinaryCheques.GetValueOrDefault(t.Id) + activeOrdinaryInstallments.GetValueOrDefault(t.Id) + activeShopCredits.GetValueOrDefault(t.Id) + activeTradeInAllocations.GetValueOrDefault(t.Id) + legacyInboundAllocations[t.Id].Sum(a => a.Amount))
                throw new InvalidOperationException("تسویه فاکتور با گردش‌های ثبت‌شده صورت‌حساب مطابقت ندارد.");
            var isOpening = t.Description != null && t.Description.Contains("افتتاح");
            var isBefore = from.HasValue && t.Date.Date < from.Value.Date;

            var initialSaleTotal = t.Type == TransactionType.Sale && chequeHistory.TryGetValue(t.Id, out var saleHistory)
                ? t.Amount - saleHistory.CurrentIncome + saleHistory.InitialIncome : t.Amount;
            decimal debit = t.Type == TransactionType.Sale ? initialSaleTotal : t.Type == TransactionType.PurchaseReturn && t.ReturnOfOrderId.HasValue ? t.Amount : 0;
            decimal credit = t.Type == TransactionType.Purchase
                ? t.Amount + purchaseInterestByTxn.GetValueOrDefault(t.Id) : t.Type == TransactionType.SaleReturn && t.ReturnOfOrderId.HasValue ? t.Amount : 0;
            // Initial cash still occurred even when cancellation later brought SettledAmount to zero.
            if (t.SettledAmount > 0 || (t.Type == TransactionType.Sale && chequeHistory.ContainsKey(t.Id) && t.CashAmount > 0))
            {
                if (t.Type == TransactionType.Sale)
                {
                    var baseSettled = chequeHistory.ContainsKey(t.Id) ? t.CashAmount :
                        t.SettledAmount - (t.ShopCashLedgerEnabled ? t.CashAmount : 0m) - activeOrdinaryCheques.GetValueOrDefault(t.Id) - activeOrdinaryInstallments.GetValueOrDefault(t.Id) - activeShopCredits.GetValueOrDefault(t.Id);
                    credit += Math.Max(0m, baseSettled - legacyInboundAllocations[t.Id].Sum(a => a.Amount) - (chequeHistory.ContainsKey(t.Id) ? 0m : activeTradeInAllocations.GetValueOrDefault(t.Id)));
                }
                if (t.Type == TransactionType.Purchase) debit += Math.Max(0m, t.SettledAmount - (t.ShopCashLedgerEnabled ? t.CashAmount : 0m) - activeOrdinaryCheques.GetValueOrDefault(t.Id) - activeOrdinaryInstallments.GetValueOrDefault(t.Id) - activeShopCredits.GetValueOrDefault(t.Id));
            }

            if (isBefore || (isOpening && (!to.HasValue || t.Date.Date <= to.Value.Date)))
            {
                openDebit += debit;
                openCredit += credit;
                runningBalance += (debit - credit);
            }
        }

        if (from.HasValue)
        {
            foreach (var adjustment in chequeHistory.Values.SelectMany(x => x.Adjustments).Where(x => x.Date.Date < from.Value.Date))
            {
                openDebit += Math.Max(0, adjustment.Amount);
                openCredit += Math.Max(0, -adjustment.Amount);
                runningBalance += adjustment.Amount;
            }
            foreach (var receipt in chequeHistory.Values.SelectMany(x => x.Receipts.Concat(x.InstallmentReceipts)).Where(x => x.Date.Date < from.Value.Date))
            {
                openDebit += Math.Max(0, -receipt.Amount);
                openCredit += Math.Max(0, receipt.Amount);
                runningBalance -= receipt.Amount;
            }
            foreach (var ret in chequeHistory.Values.SelectMany(x => x.Returns).Where(x => x.Date.Date < from.Value.Date))
            {
                var returnCredit = ret.GoodsWithVat + ret.IncomeAmount;
                openCredit += returnCredit;
                runningBalance -= returnCredit;
            }
            foreach (var cn in chequeHistory.Values.SelectMany(x => x.Cancellations).Where(x => x.Date.Date < from.Value.Date))
            {
                var cnCredit = cn.ReversedGoodsWithVat + Math.Max(0m, -cn.ReversedIncomeDelta);
                var cnDebit = Math.Max(0m, cn.ReversedIncomeDelta) + cn.RefundedCashAmount;
                openDebit += cnDebit;
                openCredit += cnCredit;
                runningBalance += cnDebit - cnCredit;
            }
            foreach (var cs in chequeHistory.Values.SelectMany(x => x.CreditSettlements).Where(x => x.Date.Date < from.Value.Date))
            {
                openDebit += cs.Amount;
                runningBalance += cs.Amount;
            }
            foreach (var ia in chequeHistory.Values.SelectMany(x => x.InboundAllocations).Where(x => x.Date.Date < from.Value.Date))
            {
                openCredit += ia.Amount;
                runningBalance -= ia.Amount;
            }
            foreach (var alloc in legacyInboundAllocations.SelectMany(g => g).Where(x => x.Date.Date < from.Value.Date))
            {
                openCredit += alloc.Amount;
                runningBalance -= alloc.Amount;
            }
        }
        foreach (var e in shopCashEvents.Where(e => (e.IsOpening && (!to.HasValue || e.Date.Date <= to.Value.Date)) ||
                     (from.HasValue && e.Date.Date < from.Value.Date)))
        {
            var isDebit = (e.Type == TransactionType.Purchase) != e.IsReversal;
            if (isDebit) { openDebit += e.Amount; runningBalance += e.Amount; }
            else { openCredit += e.Amount; runningBalance -= e.Amount; }
        }
        foreach (var e in ordinaryChequeEvents.Where(e => from.HasValue && e.Date.Date < from.Value.Date))
        {
            var isDebit = (e.Type == TransactionType.Purchase) != e.IsReversal;
            if (isDebit) { openDebit += e.Amount; runningBalance += e.Amount; }
            else { openCredit += e.Amount; runningBalance -= e.Amount; }
        }
        foreach (var e in ordinaryInstallmentEvents.Where(e => from.HasValue && e.Date.Date < from.Value.Date))
        {
            var isDebit = (e.Type == TransactionType.Purchase) != e.IsReversal;
            if (isDebit) { openDebit += e.Amount; runningBalance += e.Amount; }
            else { openCredit += e.Amount; runningBalance -= e.Amount; }
        }
        foreach (var e in shopCreditEvents.Where(e => from.HasValue && e.Date.Date < from.Value.Date))
        {
            var isDebit = (e.Type == TransactionType.Purchase) != e.IsReversal;
            if (isDebit) { openDebit += e.Amount; runningBalance += e.Amount; }
            else { openCredit += e.Amount; runningBalance -= e.Amount; }
        }
        foreach (var e in tradeInEvents.Where(e => from.HasValue && e.Date.Date < from.Value.Date))
        {
            openDebit += e.Debit; openCredit += e.Credit; runningBalance += e.Debit - e.Credit;
        }
        foreach (var e in partyFacInvoiceEvents.Where(e => from.HasValue && e.Date.Date < from.Value.Date))
        {
            openDebit += e.Debit;
            openCredit += e.Credit;
            runningBalance += e.Debit - e.Credit;
        }
        result.OpeningBalance = runningBalance;

        // سطر ابتدایی: مانده اول دوره / افتتاحیه
        if (runningBalance != 0 || openDebit > 0 || openCredit > 0)
        {
            result.Rows.Add(new PartyStatementRowDto
            {
                Date = from ?? (txns.FirstOrDefault()?.Date ?? DateTime.Today),
                Title = "مانده افتتاح حساب (اول دوره)",
                Description = "مانده منتقل‌شده از دوره‌های قبل و اسناد افتتاحیه",
                IsOpening = true,
                Debit = runningBalance > 0 ? runningBalance : 0,
                Credit = runningBalance < 0 ? Math.Abs(runningBalance) : 0,
                Balance = runningBalance
            });
        }

        foreach (var ret in txns.Where(t => t.ReturnOfOrderId.HasValue && (!from.HasValue || t.Date >= from.Value.Date) && (!to.HasValue || t.Date.Date <= to.Value.Date)))
        {
            bool purchaseReturn = ret.Type == TransactionType.PurchaseReturn;
            if (!purchaseReturn) result.SaleGoodsTotal -= ret.Amount;
            result.TotalDebit += purchaseReturn ? ret.Amount : 0m;
            result.TotalCredit += purchaseReturn ? 0m : ret.Amount;
            result.Rows.Add(new PartyStatementRowDto { Date = ret.Date, TransactionId = ret.ReturnOfOrderId!.Value,
                DocumentNumber = ret.Number, Title = purchaseReturn ? "برگشت از خرید" : "برگشت از فروش", Description = ret.Description ?? "",
                Debit = purchaseReturn ? ret.Amount : 0m, Credit = purchaseReturn ? 0m : ret.Amount });
        }

        // سطرهای گردش طی دوره
        var periodTxns = txns.Where(t =>
            (t.Type == TransactionType.Sale || t.Type == TransactionType.Purchase) &&
            !(t.Description != null && t.Description.Contains("افتتاح")) &&
            (!from.HasValue || t.Date.Date >= from.Value.Date) &&
            (!to.HasValue || t.Date.Date <= to.Value.Date)
        ).ToList();

        foreach (var t in periodTxns)
        {
            ChequeStatementHistory? saleHistory = null;
            if (t.Type == TransactionType.Sale) chequeHistory.TryGetValue(t.Id, out saleHistory);
            var income = saleHistory?.InitialIncome ?? 0m;
            decimal debit = t.Type == TransactionType.Sale ? t.Amount - (saleHistory?.CurrentIncome ?? 0m) : 0;
            decimal credit = t.Type == TransactionType.Purchase ? t.Amount : 0;
            decimal? saleDiscount = t.Type == TransactionType.Sale ? t.Lines.Sum(l => l.DiscountAmount) : null;
            if (t.Type == TransactionType.Sale)
            {
                result.SaleGoodsTotal += debit;
                result.SaleIssuedDiscountTotal += saleDiscount ?? 0m;
                result.SaleChequeIncomeTotal += income;
            }

            runningBalance += (debit - credit);
            result.TotalDebit += debit;
            result.TotalCredit += credit;

            result.Rows.Add(new PartyStatementRowDto
            {
                Date = t.Date,
                TransactionId = t.Id,
                DocumentNumber = t.Number.ToString(),
                Title = t.Type == TransactionType.Sale ? "فاکتور فروش" : "فاکتور خرید",
                Description = t.Description ?? "",
                SaleInvoiceDiscount = saleDiscount,
                Debit = debit,
                Credit = credit,
                Balance = runningBalance
            });

            if (income > 0)
            {
                runningBalance += income;
                result.TotalDebit += income;
                result.Rows.Add(new PartyStatementRowDto
                {
                    Date = t.Date,
                    TransactionId = t.Id,
                    DocumentNumber = t.Number,
                    Title = "تاخیر تادیه چک",
                    Description = DescribeChequeIncome(saleHistory, t.Number),
                    Debit = income,
                    Balance = runningBalance
                });
            }

            if (t.Type == TransactionType.Purchase && purchaseInterestByTxn.TryGetValue(t.Id, out var interest) && interest > 0)
            {
                runningBalance -= interest;
                result.TotalCredit += interest;
                result.Rows.Add(new PartyStatementRowDto { Date = t.Date, TransactionId = t.Id, DocumentNumber = t.Number,
                    Title = "سود چک خرید", Description = $"هزینه مالی ثبت‌شده برای فاکتور {t.Number}", Credit = interest, Balance = runningBalance });
            }

            // در فاکتور دارای سود فقط دریافت نقدی اولیه در تاریخ فاکتور قرار می‌گیرد.
            var baseInitialSettled = saleHistory is not null ? t.CashAmount :
                t.SettledAmount - (t.ShopCashLedgerEnabled ? t.CashAmount : 0m) - activeOrdinaryCheques.GetValueOrDefault(t.Id) - activeOrdinaryInstallments.GetValueOrDefault(t.Id) - activeShopCredits.GetValueOrDefault(t.Id);
            var initialSettled = t.Type == TransactionType.Sale
                ? Math.Max(0m, baseInitialSettled - legacyInboundAllocations[t.Id].Sum(a => a.Amount) - (saleHistory is null ? activeTradeInAllocations.GetValueOrDefault(t.Id) : 0m))
                : baseInitialSettled;
            if (initialSettled > 0)
            {
                var settleDebit = t.Type == TransactionType.Purchase ? initialSettled : 0;
                var settleCredit = t.Type == TransactionType.Sale ? initialSettled : 0;
                runningBalance += (settleDebit - settleCredit);
                result.TotalDebit += settleDebit;
                result.TotalCredit += settleCredit;

                result.Rows.Add(new PartyStatementRowDto
                {
                    Date = t.Date,
                    TransactionId = t.Id,
                    DocumentNumber = t.Number.ToString(),
                    Title = t.Type == TransactionType.Sale ? "تسویه / دریافتی فاکتور" : "پرداختی فاکتور خرید",
                    Description = $"تسویه بابت فاکتور شماره {t.Number}",
                    Debit = settleDebit,
                    Credit = settleCredit,
                    Balance = runningBalance
                });
            }
        }

        foreach (var t in txns.Where(t => t.Type == TransactionType.Sale))
        {
            if (!chequeHistory.TryGetValue(t.Id, out var history)) continue;
            foreach (var adjustment in history.Adjustments.Where(x =>
                         (!from.HasValue || x.Date.Date >= from.Value.Date) &&
                         (!to.HasValue || x.Date.Date <= to.Value.Date)))
            {
                var debit = Math.Max(0, adjustment.Amount);
                var credit = Math.Max(0, -adjustment.Amount);
                result.TotalDebit += debit;
                result.TotalCredit += credit;
                result.SaleChequeIncomeTotal += adjustment.Amount;
                result.Rows.Add(new PartyStatementRowDto
                {
                    Date = adjustment.Date, TransactionId = t.Id, DocumentNumber = t.Number,
                    Title = "تعدیل تاخیر تادیه چک", Description = $"تغییر سررسید فاکتور شماره {t.Number}",
                    Debit = debit, Credit = credit
                });
            }
            foreach (var receipt in history.Receipts.Where(x =>
                         (!from.HasValue || x.Date.Date >= from.Value.Date) &&
                         (!to.HasValue || x.Date.Date <= to.Value.Date)))
            {
                var receiptDebit = Math.Max(0, -receipt.Amount);
                var receiptCredit = Math.Max(0, receipt.Amount);
                result.TotalDebit += receiptDebit;
                result.TotalCredit += receiptCredit;
                result.Rows.Add(new PartyStatementRowDto
                {
                    Date = receipt.Date, TransactionId = t.Id, DocumentNumber = t.Number,
                    Title = receipt.IsEndorsement ? "پاس چک خرج‌شده بابت هزینه" : receipt.Amount < 0 ? "لغو وصول چک" : "وصول چک",
                    Description = $"گردش چک فاکتور شماره {t.Number}", Debit = receiptDebit, Credit = receiptCredit
                });
            }
            foreach (var ret in history.Returns.Where(x =>
                         (!from.HasValue || x.Date.Date >= from.Value.Date) &&
                         (!to.HasValue || x.Date.Date <= to.Value.Date)))
            {
                result.TotalCredit += ret.GoodsWithVat;
                result.SaleGoodsTotal -= ret.GoodsWithVat;
                result.Rows.Add(new PartyStatementRowDto
                {
                    Date = ret.Date, TransactionId = t.Id, DocumentNumber = ret.ReturnNumber,
                    Title = "برگشت از فروش",
                    Description = $"برگشت کالا از فاکتور شماره {t.Number}",
                    Credit = ret.GoodsWithVat
                });
                if (ret.IncomeAmount > 0)
                {
                    result.TotalCredit += ret.IncomeAmount;
                    result.SaleChequeIncomeTotal -= ret.IncomeAmount;
                    result.Rows.Add(new PartyStatementRowDto
                    {
                        Date = ret.Date, TransactionId = t.Id, DocumentNumber = ret.ReturnNumber,
                        Title = "برگشت تاخیر تادیه چک",
                        Description = $"کسر نسبی سود فاکتور شماره {t.Number}",
                        Credit = ret.IncomeAmount
                    });
                }
            }
            foreach (var instRec in history.InstallmentReceipts.Where(x =>
                         (!from.HasValue || x.Date.Date >= from.Value.Date) &&
                         (!to.HasValue || x.Date.Date <= to.Value.Date)))
            {
                var instDebit = Math.Max(0, -instRec.Amount);
                var instCredit = Math.Max(0, instRec.Amount);
                result.TotalDebit += instDebit;
                result.TotalCredit += instCredit;
                result.Rows.Add(new PartyStatementRowDto
                {
                    Date = instRec.Date, TransactionId = t.Id, DocumentNumber = t.Number,
                    Title = instRec.Amount < 0 ? "لغو دریافت قسط" : "دریافت قسط",
                    Description = $"گردش قسط فاکتور شماره {t.Number}",
                    Debit = instDebit, Credit = instCredit
                });
            }
            foreach (var cn in history.Cancellations.Where(x =>
                         (!from.HasValue || x.Date.Date >= from.Value.Date) &&
                         (!to.HasValue || x.Date.Date <= to.Value.Date)))
            {
                if (cn.ReversedGoodsWithVat > 0)
                {
                    result.TotalCredit += cn.ReversedGoodsWithVat;
                    result.SaleGoodsTotal -= cn.ReversedGoodsWithVat;
                    result.Rows.Add(new PartyStatementRowDto
                    {
                        Date = cn.Date, TransactionId = t.Id, DocumentNumber = t.Number,
                        Title = "ابطال فاکتور فروش",
                        Description = $"برگشت اقلام باقی‌مانده بابت ابطال فاکتور {t.Number}",
                        Credit = cn.ReversedGoodsWithVat
                    });
                }
                if (cn.ReversedIncomeDelta != 0)
                {
                    var incDebit = Math.Max(0m, cn.ReversedIncomeDelta);
                    var incCredit = Math.Max(0m, -cn.ReversedIncomeDelta);
                    result.TotalDebit += incDebit;
                    result.TotalCredit += incCredit;
                    result.SaleChequeIncomeTotal += cn.ReversedIncomeDelta;
                    result.Rows.Add(new PartyStatementRowDto
                    {
                        Date = cn.Date, TransactionId = t.Id, DocumentNumber = t.Number,
                        Title = "معکوس تاخیر تادیه چک (ابطال)",
                        Description = $"تسویه ردیف مالی بابت ابطال فاکتور {t.Number}",
                        Debit = incDebit, Credit = incCredit
                    });
                }
                if (cn.RefundedCashAmount > 0)
                {
                    result.TotalDebit += cn.RefundedCashAmount;
                    result.Rows.Add(new PartyStatementRowDto
                    {
                        Date = cn.Date, TransactionId = t.Id, DocumentNumber = t.Number,
                        Title = "استرداد پیش‌دریافت نقدی",
                        Description = $"استرداد نقد اولیه بابت ابطال فاکتور {t.Number}",
                        Debit = cn.RefundedCashAmount
                    });
                }
            }
            foreach (var cs in history.CreditSettlements.Where(x =>
                         (!from.HasValue || x.Date.Date >= from.Value.Date) &&
                         (!to.HasValue || x.Date.Date <= to.Value.Date)))
            {
                result.TotalDebit += cs.Amount;
                result.Rows.Add(new PartyStatementRowDto
                {
                    Date = cs.Date, TransactionId = t.Id, DocumentNumber = t.Number,
                    Title = cs.Kind == SaleChequeCreditSettlementKind.RefundPayment ? "پرداخت بستانکاری به مشتری" : "انتقال بستانکاری به فاکتور دیگر",
                    Description = cs.Kind == SaleChequeCreditSettlementKind.RefundPayment
                        ? $"پرداخت وجه بستانکاری فاکتور {t.Number}"
                        : $"انتقال بستانکاری فاکتور {t.Number} به فاکتور {cs.TargetNumber}",
                    Debit = cs.Amount
                });
            }
            foreach (var ia in history.InboundAllocations.Where(x =>
                         (!from.HasValue || x.Date.Date >= from.Value.Date) &&
                         (!to.HasValue || x.Date.Date <= to.Value.Date)))
            {
                result.TotalCredit += ia.Amount;
                result.Rows.Add(new PartyStatementRowDto
                {
                    Date = ia.Date, TransactionId = t.Id, DocumentNumber = t.Number,
                    Title = "تسویه از محل بستانکاری",
                    Description = $"تسویه فاکتور {t.Number} از محل بستانکاری فاکتور {ia.SourceNumber}",
                    Credit = ia.Amount
                });
            }
        }
        foreach (var t in txns.Where(t => t.Type == TransactionType.Sale && !chequeHistory.ContainsKey(t.Id)))
        {
            foreach (var ia in legacyInboundAllocations[t.Id].Where(x =>
                         (!from.HasValue || x.Date.Date >= from.Value.Date) &&
                         (!to.HasValue || x.Date.Date <= to.Value.Date)))
            {
                result.TotalCredit += ia.Amount;
                result.Rows.Add(new PartyStatementRowDto
                {
                    Date = ia.Date, TransactionId = t.Id, DocumentNumber = t.Number,
                    Title = "تسویه از محل بستانکاری",
                    Description = $"تسویه فاکتور {t.Number} از محل بستانکاری فاکتور {ia.SaleTransaction.Number}",
                    Credit = ia.Amount
                });
            }
        }
        foreach (var e in partyFacInvoiceEvents.Where(e =>
                     (!from.HasValue || e.Date.Date >= from.Value.Date) &&
                     (!to.HasValue || e.Date.Date <= to.Value.Date)))
        {
            var kindTitle = e.Kind switch
            {
                InvoiceKind.Sale => "فاکتور فروش",
                InvoiceKind.Purchase => "فاکتور خرید",
                InvoiceKind.SaleReturn => "برگشت از فروش",
                InvoiceKind.PurchaseReturn => "برگشت از خرید",
                _ => "فاکتور"
            };
            var source = string.IsNullOrWhiteSpace(e.ReferenceNumber) ? "شماره عطف ثبت نشده" : $"شماره عطف {e.ReferenceNumber}";
            var title = e.IsSettlement
                ? (e.Kind switch
                {
                    InvoiceKind.SaleReturn => "تسویه بستانکاری برگشت از فروش",
                    InvoiceKind.PurchaseReturn => "تسویه طلب برگشت از خرید",
                    InvoiceKind.Sale => "تسویه فاکتور فروش",
                    InvoiceKind.Purchase => "تسویه فاکتور خرید",
                    _ => "تسویه فاکتور"
                })
                : kindTitle;
            var description = e.IsSettlement
                ? $"سند خزانه شماره {e.VoucherNumber}؛ تسویه بابت {kindTitle} شماره {e.DocumentNumber}"
                : (e.Kind switch
                {
                    InvoiceKind.SaleReturn => $"برگشت ثبت‌شده از فروش در ماژول فاکتور؛ مرجع: {source}",
                    InvoiceKind.PurchaseReturn => $"برگشت ثبت‌شده از خرید در ماژول فاکتور؛ مرجع: {source}",
                    _ => $"فاکتور اعتباری قطعی در ماژول فاکتور شماره {e.DocumentNumber}"
                });
            result.TotalDebit += e.Debit;
            result.TotalCredit += e.Credit;
            result.Rows.Add(new PartyStatementRowDto
            {
                Date = e.Date,
                TransactionId = e.InvoiceId,
                DocumentNumber = e.IsSettlement ? $"خزانه {e.VoucherNumber}" : e.DocumentNumber,
                Title = e.IsReversal ? $"برگشت {title}" : title,
                Description = description,
                Debit = e.Debit,
                Credit = e.Credit
            });
        }

        foreach (var e in shopCashEvents.Where(e => !e.IsOpening &&
                     (!from.HasValue || e.Date.Date >= from.Value.Date) && (!to.HasValue || e.Date.Date <= to.Value.Date)))
        {
            var isDebit = (e.Type == TransactionType.Purchase) != e.IsReversal;
            var debit = isDebit ? e.Amount : 0m;
            var credit = isDebit ? 0m : e.Amount;
            result.TotalDebit += debit;
            result.TotalCredit += credit;
            result.Rows.Add(new PartyStatementRowDto
            {
                Date = e.Date, TransactionId = e.TransactionId, DocumentNumber = e.OrderNumber,
                Title = e.IsReversal ? "اصلاح نقد فاکتور" : e.Type == TransactionType.Sale ? "دریافت نقدی فاکتور" : "پرداخت نقدی فاکتور",
                Description = $"گردش نقدی فاکتور شماره {e.OrderNumber}", Debit = debit, Credit = credit
            });
        }
        foreach (var e in ordinaryChequeEvents.Where(e =>
                     (!from.HasValue || e.Date.Date >= from.Value.Date) && (!to.HasValue || e.Date.Date <= to.Value.Date)))
        {
            var isDebit = (e.Type == TransactionType.Purchase) != e.IsReversal;
            var debit = isDebit ? e.Amount : 0m;
            var credit = isDebit ? 0m : e.Amount;
            result.TotalDebit += debit;
            result.TotalCredit += credit;
            result.Rows.Add(new PartyStatementRowDto
            {
                Date = e.Date, TransactionId = e.TransactionId, DocumentNumber = e.OrderNumber,
                Title = e.IsEndorsement ? "پاس چک خرج‌شده بابت هزینه" : e.IsReversal ? (e.Type == TransactionType.Sale ? "لغو وصول چک" : "لغو پرداخت چک") :
                    (e.Type == TransactionType.Sale ? "وصول چک فروش" : "پرداخت چک خرید"),
                Description = $"گردش چک فاکتور شماره {e.OrderNumber}", Debit = debit, Credit = credit
            });
        }
        foreach (var e in ordinaryInstallmentEvents.Where(e =>
                     (!from.HasValue || e.Date.Date >= from.Value.Date) && (!to.HasValue || e.Date.Date <= to.Value.Date)))
        {
            var isDebit = (e.Type == TransactionType.Purchase) != e.IsReversal;
            var debit = isDebit ? e.Amount : 0m;
            var credit = isDebit ? 0m : e.Amount;
            result.TotalDebit += debit;
            result.TotalCredit += credit;
            result.Rows.Add(new PartyStatementRowDto
            {
                Date = e.Date, TransactionId = e.TransactionId, DocumentNumber = e.OrderNumber,
                Title = e.IsReversal ? (e.Type == TransactionType.Sale ? "لغو دریافت قسط" : "لغو پرداخت قسط") :
                    (e.Type == TransactionType.Sale ? "دریافت قسط فروش" : "پرداخت قسط خرید"),
                Description = $"گردش قسط فاکتور شماره {e.OrderNumber}", Debit = debit, Credit = credit
            });
        }
        foreach (var e in shopCreditEvents.Where(e =>
                     (!from.HasValue || e.Date.Date >= from.Value.Date) && (!to.HasValue || e.Date.Date <= to.Value.Date)))
        {
            var isDebit = (e.Type == TransactionType.Purchase) != e.IsReversal;
            var debit = isDebit ? e.Amount : 0m;
            var credit = isDebit ? 0m : e.Amount;
            result.TotalDebit += debit;
            result.TotalCredit += credit;
            result.Rows.Add(new PartyStatementRowDto
            {
                Date = e.Date, TransactionId = e.TransactionId, DocumentNumber = e.OrderNumber,
                Title = e.IsReversal ? (e.Type == TransactionType.Sale ? "لغو دریافت نسیه" : "لغو پرداخت نسیه") :
                    (e.Type == TransactionType.Sale ? "دریافت نسیه فروش" : "پرداخت نسیه خرید"),
                Description = $"گردش نسیه فاکتور شماره {e.OrderNumber}", Debit = debit, Credit = credit
            });
        }
        foreach (var e in tradeInEvents.Where(e => (!from.HasValue || e.Date.Date >= from.Value.Date) &&
                     (!to.HasValue || e.Date.Date <= to.Value.Date)))
        {
            result.TotalDebit += e.Debit; result.TotalCredit += e.Credit;
            result.Rows.Add(new PartyStatementRowDto
            {
                Date = e.Date, TransactionId = e.TransactionId, DocumentNumber = e.Number,
                Title = e.Title, Description = e.Description, Debit = e.Debit, Credit = e.Credit
            });
        }
        var openingRows = result.Rows.Where(r => r.IsOpening).ToList();
        // ترتیب زمانی واقعی (با ساعت ثبت)، نه فقط روز؛ در تساوی کامل، برگشت/تسویه پس از فاکتور
        // مبدأ خودش می‌نشیند (سطر برگشت همان TransactionId فاکتور را دارد و پیش از آن ساخته می‌شود).
        var datedRows = result.Rows.Where(r => !r.IsOpening)
            .Select((row, index) => (row, index))
            .OrderBy(x => x.row.Date)
            .ThenBy(x => x.row.TransactionId)
            .ThenBy(x => StatementRowRank(x.row))
            .ThenBy(x => x.index)
            .Select(x => x.row)
            .ToList();
        runningBalance = result.OpeningBalance;
        foreach (var row in datedRows)
        {
            runningBalance += row.Debit - row.Credit;
            row.Balance = runningBalance;
        }
        result.Rows = openingRows.Concat(datedRows).ToList();
        result.ClosingBalance = runningBalance;
        return result;
    }

    /// <summary>
    /// رتبهٔ هم‌زمان‌ها در گردش حساب: ابتدا خود فاکتور، سپس گردش‌های وابسته به آن
    /// (تسویه، سود، تعدیل) و در آخر برگشت/ابطال که منطقاً نمی‌تواند پیش از فاکتور رخ دهد.
    /// </summary>
    private static int StatementRowRank(PartyStatementRowDto row)
    {
        if (row.Title is "فاکتور فروش" or "فاکتور خرید") return 0;
        if (row.Title.StartsWith("برگشت", StringComparison.Ordinal) || row.Title.StartsWith("ابطال", StringComparison.Ordinal)) return 2;
        return 1;
    }

}
