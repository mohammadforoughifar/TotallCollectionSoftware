using System.Security.Claims;
using Inventory.Api.Data;
using Inventory.Api.Services;
using Inventory.Api.Hubs;
using Inventory.Api.Services.Core;
using Inventory.Api.Services.Invoicing;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

// این نام‌ها هم در DTOهای مشترک و هم در انتیتی‌های API وجود دارند. قرارداد سرویس
// فاکتور (IInvoicingService) نسخهٔ DTO را می‌گیرد و برمی‌گرداند؛ پس همین‌ها را صریح می‌کنیم.
using FacInvoice = Inventory.Shared.Dtos.FacInvoice;
using FacInvoiceLine = Inventory.Shared.Dtos.FacInvoiceLine;
using PartyEntity = Inventory.Api.Data.Party;

namespace Inventory.Api.Services.SalesVisit;

/// <summary>
/// هویت و توان‌های کاربر جاری در ماژول ویزیتوری.
/// فقط در سرور ساخته می‌شود؛ کلاینت هیچ‌گاه آن را تعیین نمی‌کند.
/// </summary>
public sealed record VisActor(
    int UserId,
    string UserName,
    int? ReferrerId,
    string ReferrerName,
    bool IsAdmin,
    bool CanCreate,
    bool CanApprove,
    bool CanFinance,
    decimal MaxDiscountPercent)
{
    /// <summary>
    /// شرکت مؤثر کاربر (کمپانی). همهٔ فهرست‌های فروش و ویزیتوری — مشتری، انبار، کالا —
    /// بر اساس همین شرکت دیده می‌شوند. null یعنی زمینهٔ شرکتی تعیین نشده (نصب تک‌شرکتی).
    /// </summary>
    public int? CompanyId { get; init; }

    /// <summary>نام شرکت مؤثر — برای نمایش در فرم سفارش.</summary>
    public string CompanyName { get; init; } = "";
    public bool CanManagePricing { get; init; }
    // Exemption is based on the active SalesManager role, not approval/admin permissions.
    public bool IsSalesManager { get; init; }
    public bool IsSalesVisitor { get; init; }
    public bool CanEditVisitPrice => IsSalesManager && !IsSalesVisitor;

    /// <summary>دیدن همهٔ سفارش‌های شرکت (مدیر فروش/مالی) در مقابل فقط سفارش‌های خودش (ویزیتور).</summary>
    public bool CanSeeAll => IsAdmin || CanApprove || (CanFinance && !IsSalesVisitor);
}

/// <summary>سرویس سفارش ویزیتور — پیش‌سند فروش با چرخهٔ تأیید.</summary>
public interface IVisOrderService
{
    /// <summary>ساخت هویت ماژول برای کاربر جاری (از توکن + پایگاه‌داده).</summary>
    Task<VisActor> ResolveActorAsync(ClaimsPrincipal user);

    Task<List<VisOrderDto>> GetListAsync(VisActor actor, VisOrderStatus? status, int? partyId,
        DateTime? from, DateTime? to, string? search, int take = 200, bool mine = false);

    Task<VisOrderDto?> GetAsync(VisActor actor, int id);

    Task<VisOrderDto> SaveAsync(VisActor actor, VisOrderCommand cmd);

    Task<VisOrderDto> SubmitAsync(VisActor actor, int id);

    /// <summary>تأیید سفارش + تعیین تاریخ نهایی تحویل (خالی = پذیرش تاریخ ویزیتور).</summary>
    Task<VisOrderDto> ApproveAsync(VisActor actor, int id, string? comment,
        bool createInvoiceDraft = true, DateTime? finalDeliveryDate = null);

    Task<VisOrderDto> ReturnAsync(VisActor actor, int id, string comment);

    Task<VisOrderDto> RejectAsync(VisActor actor, int id, string comment);

    Task<VisOrderDto> CancelAsync(VisActor actor, int id, string? comment);

    /// <summary>
    /// تأیید مالی: ثبت «فروش فروشگاه» از سفارش تأییدشده + سند خودکار + چک/اقساط.
    /// </summary>
    Task<VisOrderDto> FinanceApproveAsync(VisActor actor, int id, VisFinanceCommand cmd);

    /// <summary>
    /// تصمیم مالی روی پیوست‌ها (عکس چک و مدارک): تأیید یا رد، با دلیل.
    /// رد شدن مدرک، سفارش را به «برگشت برای اصلاح» می‌برد (اگر RejectOrder=true باشد).
    /// </summary>
    Task<VisOrderDto> FinanceDecideAsync(VisActor actor, int id, VisFinanceDecision decision);

    /// <summary>ساخت (یا بازگردانی) پیش‌نویس فاکتور فروش از سفارش تأییدشده — گام مالی.</summary>
    Task<VisOrderDto> CreateInvoiceDraftAsync(VisActor actor, int id);

    /// <summary>همگام‌سازی وضعیت با فاکتور: قطعی → Invoiced، ابطال → Canceled.</summary>
    Task<VisOrderDto> SyncInvoiceStateAsync(VisActor actor, int id);

    /// <summary>صف تأیید مدیر فروش — با هشدار کسری موجودی و اعتبار مشتری.</summary>
    Task<List<VisApprovalItem>> ApprovalsQueueAsync(VisActor actor, int take = 100);

    /// <summary>صف مالی: سفارش‌های تأییدشده / فاکتورشده.</summary>
    Task<List<VisOrderDto>> FinanceQueueAsync(VisActor actor, int take = 200);

    /// <summary>
    /// گزارش تجمیع درخواست‌های ویزیتوری بر اساس کالا در یک بازهٔ زمانی:
    /// یک سطر برای هر کالا، جمع مقدار سفارش‌شده، موجودی کل شرکت و «کسری».
    /// </summary>
    Task<VisRequestsReportDto> RequestsReportAsync(VisActor actor, DateTime from, DateTime to,
        bool includeCanceled = false);

    Task<VisQueueStats> StatsAsync(VisActor actor, bool mine = false);

    Task<List<VisCustomerLite>> CustomersAsync(VisActor actor, string? search, int take = 50);

    Task<VisCustomerLite> CreateCustomerAsync(VisActor actor, string name, string? phone, string? mobile, string? address);

    Task<VisProductPage> ProductsAsync(VisActor actor, int? warehouseId, string? search,
        int page = 1, int take = 50, string? category = null, bool onlyInStock = false,
        string? sort = null, bool includeCategories = false);
    Task<List<VisProductLite>> ProductPricesAsync(VisActor actor, List<int> productIds, int? warehouseId);

    /// <summary>انبارهای فعالِ شرکتِ کاربر.</summary>
    Task<List<VisWarehouseLite>> WarehousesAsync(VisActor actor);

    /// <summary>پاک‌سازی سفارش‌های ارسال‌شدهٔ منقضی (کار زمان‌بندی‌شده/فراخوانی دستی).</summary>
    Task<int> ExpireStaleAsync(int expireAfterDays = 7);
}

public class VisOrderService : IVisOrderService
{
    private const string ModuleKey = "SalesVisit";
    private const string FormName = "سفارش ویزیتور";

    private readonly AppDbContext _db;
    private readonly IEffectivePermissions _permissions;
    private readonly IInvoicingService _invoicing;
    private readonly IInventoryService _inventory;
    private readonly INotifyService _notify;
    private readonly ILogger<VisOrderService> _log;
    private readonly IVisAttachmentService? _attachments;

    public VisOrderService(AppDbContext db, IEffectivePermissions permissions,
        IInvoicingService invoicing, IInventoryService inventory,
        INotifyService notify, ILogger<VisOrderService> log, IVisAttachmentService? attachments = null)
    {
        _db = db;
        _permissions = permissions;
        _invoicing = invoicing;
        _inventory = inventory;
        _notify = notify;
        _log = log;
        _attachments = attachments;
    }

    // ==================================================================
    //  هویت کاربر
    // ==================================================================

    public async Task<VisActor> ResolveActorAsync(ClaimsPrincipal user)
    {
        var uid = int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var v) ? v : 0;
        var perms = uid > 0 ? await _permissions.GetAsync(user) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var isAdmin = uid > 0 && await _permissions.IsLegacyAdminAsync(user);

        bool Has(string action) => isAdmin || perms.Contains($"{ModuleKey}.{action}");

        var dbUser = uid > 0
            ? await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == uid)
            : null;

        var isSalesManager = dbUser?.IsActive == true && await _db.UserRoles.AsNoTracking()
            .Where(ur => ur.UserId == uid)
            .Join(_db.Roles.AsNoTracking(), ur => ur.RoleId, role => role.Id, (ur, role) => role)
            .AnyAsync(role => role.IsActive && role.Name == "SalesManager");

        var isSalesVisitor = dbUser?.IsActive == true && await _db.UserRoles.AsNoTracking()
            .Where(ur => ur.UserId == uid)
            .Join(_db.Roles.AsNoTracking(), ur => ur.RoleId, role => role.Id, (ur, role) => role)
            .AnyAsync(role => role.IsActive && role.Name == "SalesVisitor");

        int? referrerId = dbUser?.ReferrerId;
        if (referrerId is not > 0 && int.TryParse(user.FindFirstValue("referrerId"), out var rid) && rid > 0)
            referrerId = rid;

        var referrer = referrerId is > 0
            ? await _db.Referrers.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(r => r.Id == referrerId)
            : null;

        var name = string.IsNullOrWhiteSpace($"{dbUser?.FirstName} {dbUser?.LastName}".Trim())
            ? (dbUser?.Username ?? user.Identity?.Name ?? "")
            : $"{dbUser?.FirstName} {dbUser?.LastName}".Trim();

        var (companyId, companyName) = await ResolveCompanyAsync(uid, referrer?.Id, isAdmin);

        var discountCap = companyId is > 0
            ? await _db.ShopVisitorDiscounts.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.UserId == uid)
                .Select(x => x.MaxDiscountPercent).FirstOrDefaultAsync()
            : 0m;

        return new VisActor(
            UserId: uid,
            UserName: name,
            ReferrerId: referrer?.Id,
            ReferrerName: referrer?.Name ?? "",
            IsAdmin: isAdmin,
            CanCreate: Has("Create"),
            CanApprove: isAdmin || (isSalesManager && Has("Approve")),
            CanFinance: Has("FinanceView"),
            MaxDiscountPercent: discountCap)
        {
            CompanyId = companyId,
            CompanyName = companyName,
            IsSalesManager = isSalesManager,
            IsSalesVisitor = isSalesVisitor,
            CanManagePricing = isAdmin || perms.Contains("Shop.Pricing.Manage")
        };
    }

    // ==================================================================
    //  شرکت (کمپانی) مؤثر — پایهٔ دیدن مشتری/انبار/کالا
    // ==================================================================

    /// <summary>
    /// شرکت مؤثر کاربر، به ترتیب اولویت:
    /// <list type="number">
    /// <item>شرکت فعالِ درخواست (کمبوی بالای برنامه / هدر <c>X-Company-Id</c>) — انتخاب صریح کاربر.</item>
    /// <item>شرکت پیش‌فرض ثبت‌شده برای کاربر در «دسترسی شرکت‌های کاربر».</item>
    /// <item>شرکت روی خود کاربر (دادهٔ نسخهٔ قدیمی).</item>
    /// <item>شرکت معرفِ ویزیتور — ویزیتوری که در یک کمپانی قرار گرفته، مشتری/انبار/کالای همان کمپانی را می‌بیند.</item>
    /// <item>نصب تک‌شرکتی (فقط یک شرکت فعال) — همان شرکت.</item>
    /// <item>در غیر این صورت null = زمینه تعیین نشده → هیچ فیلتری اعمال نمی‌شود (سازگاری با دادهٔ قدیمی).</item>
    /// </list>
    /// نکتهٔ مهم: اگر شرکت فعال ۰ باشد (کاربر به هیچ شرکتی دسترسی ندارد) دیگر مثل قبل همه‌چیز
    /// «خالی» نمی‌شود؛ شرکتِ معرف/کاربر جایگزین می‌شود تا ویزیتور کالا و مشتری خودش را ببیند.
    /// </summary>
    private async Task<(int? Id, string Name)> ResolveCompanyAsync(int userId, int? referrerId, bool isAdmin)
    {
        async Task<(int?, string)> NameOf(int id)
        {
            var name = await _db.SystemCompanies.AsNoTracking()
                .Where(c => c.Id == id).Select(c => c.Name).FirstOrDefaultAsync() ?? "";
            return ((int?)id, name);
        }

        // ۱) شرکت فعالِ درخواست
        var active = _db.ActiveCompanyId;
        if (active == 0) throw new InvalidOperationException("به هیچ شرکت فعالی دسترسی ندارید.");
        if (active is > 0) return await NameOf(active.Value);

        // ۲) دسترسی‌های ثبت‌شدهٔ کاربر (پیش‌فرض، وگرنه اولین شرکت مجاز)
        var byAccess = await _db.UserCompanyAccesses.AsNoTracking()
            .Where(x => x.UserId == userId && x.Company.IsActive)
            .OrderByDescending(x => x.IsDefault).ThenBy(x => x.Company.Name).ThenBy(x => x.CompanyId)
            .Select(x => (int?)x.CompanyId).FirstOrDefaultAsync();
        if (byAccess is > 0) return await NameOf(byAccess.Value);

        // ۳) شرکت روی خود کاربر (نسخهٔ قدیمی) — در جدول کاربران سیستم
        var username = await _db.Users.AsNoTracking()
            .Where(u => u.Id == userId).Select(u => u.Username).FirstOrDefaultAsync();
        if (!string.IsNullOrWhiteSpace(username))
        {
            var legacy = await _db.SystemUsers.AsNoTracking()
                .Where(u => u.Username == username && u.CompanyId != null)
                .Select(u => u.CompanyId).FirstOrDefaultAsync();
            if (legacy is > 0) return await NameOf(legacy.Value);
        }

        // ۴) شرکت معرفِ ویزیتور
        if (referrerId is > 0)
        {
            var refCompany = await _db.Referrers.IgnoreQueryFilters().AsNoTracking()
                .Where(r => r.Id == referrerId && r.CompanyId != null)
                .Select(r => r.CompanyId).FirstOrDefaultAsync();
            if (refCompany is > 0) return await NameOf(refCompany.Value);
        }

        // ۵) نصب تک‌شرکتی
        if (isAdmin) return (null, "");
        var companies = await _db.SystemCompanies.AsNoTracking()
            .Where(c => c.IsActive).OrderBy(c => c.Id).Select(c => c.Id).Take(2).ToListAsync();
        if (companies.Count == 1) return await NameOf(companies[0]);

        return (null, "");
    }

    /// <summary>
    /// قاعدهٔ دیدن دادهٔ شرکت: رکوردهای همان شرکت + رکوردهای بدون شرکت (میراثی/مشترک).
    /// بدون این قاعده، دادهٔ قدیمیِ قبل از فعال‌شدن چندشرکتی برای همه نامرئی می‌شد
    /// (دلیل «ویزیتور هیچ کالایی نمی‌بیند»).
    /// </summary>
    private static bool InCompany(int? recordCompanyId, int? companyId)
        => companyId is not > 0 || recordCompanyId is null || recordCompanyId == companyId;

    // ==================================================================
    //  خواندن
    // ==================================================================

    public async Task<List<VisOrderDto>> GetListAsync(VisActor actor, VisOrderStatus? status, int? partyId,
        DateTime? from, DateTime? to, string? search, int take = 200, bool mine = false)
    {
        var q = ScopedQuery(actor);
        if (mine) q = q.Where(o => o.CreatedByUserId == actor.UserId);

        if (status is not null) q = q.Where(o => o.Status == status);
        if (partyId is > 0) q = q.Where(o => o.PartyId == partyId);
        if (from is not null) q = q.Where(o => o.Date >= from.Value.Date);
        if (to is not null) q = q.Where(o => o.Date <= to.Value.Date.AddDays(1).AddTicks(-1));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(o => o.Number.Contains(s) || o.PartyName.Contains(s) || o.ReferrerName.Contains(s)
                             || (o.Note != null && o.Note.Contains(s))
                             || _db.Parties.MatchingPhone(s).Any(p => p.Id == o.PartyId));
        }

        var list = await q.Include(o => o.Lines).AsNoTracking()
            .OrderByDescending(o => o.Id)
            .Take(Math.Clamp(take, 1, 500))
            .ToListAsync();

        var dtos = list.Select(ToDto).ToList();
        await FillSaleNumbersAsync(dtos);
        await FillAttachmentsAsync(dtos);
        return dtos;
    }

    public async Task<VisOrderDto?> GetAsync(VisActor actor, int id)
    {
        var order = await ScopedQuery(actor)
            .Include(o => o.Lines)
            .Include(o => o.History)
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == id);

        if (order is null) return null;
        var dto = ToDto(order);
        dto.History = order.History.OrderByDescending(h => h.At).Select(ToHistoryDto).ToList();
        await FillSaleNumbersAsync(new List<VisOrderDto> { dto });
        await FillAttachmentsAsync(new List<VisOrderDto> { dto });
        return dto;
    }

    /// <summary>
    /// پیوست‌های سفارش‌ها را پر می‌کند (عکس چک‌ها و مدارک مالی) با یک کوئری گروهی.
    /// پیش‌نویس‌هایی که هنوز شناسهٔ سفارش ندارند، پیوستشان بعد از ذخیره منتقل می‌شود.
    /// </summary>
    private async Task FillAttachmentsAsync(List<VisOrderDto> dtos)
    {
        if (_attachments is null || dtos.Count == 0) return;
        var ids = dtos.Where(d => d.Id > 0).Select(d => d.Id).Distinct().ToList();
        var map = await _attachments.ListForOrdersAsync(ids);
        foreach (var dto in dtos)
        {
            if (!map.TryGetValue(dto.Id, out var list)) continue;
            dto.Attachments = list;
        }
    }

    /// <summary>محدودهٔ داده: ویزیتور فقط سفارش‌های خودش، مدیر/مالی همهٔ شرکت.</summary>
    private IQueryable<VisOrder> ScopedQuery(VisActor actor)
    {
        var q = _db.VisOrders.AsQueryable();
        if (actor.CanSeeAll) return q;
        // مالک سفارش کاربر ثبت‌کننده است، نه معرف مشترک چند حساب.
        var myUserId = actor.UserId;
        return q.Where(o => o.CreatedByUserId == myUserId && myUserId > 0);
    }

    /// <summary>
    /// نتیجهٔ هر عملیات (ذخیره/ارسال/تأیید/...) که به کلاینت برگردانده میشود.
    /// <para>GetAsync وابسته به محدودهٔ دید کاربر است و مجاز است null برگرداند؛
    /// ولی برگرداندن null از یک عملیات موفق یعنی <c>Ok(null)</c> ← بدنهٔ JSON
    /// برابر null ← <c>default!</c> در ApiClient ← دسترسی بدون نالچک به
    /// <c>saved.Number</c> در VisitForm و خطای NullReferenceException.</para>
    /// این متد تضمین میکند عملیات موفق هرگز null برنگرداند.
    /// </summary>
    private async Task<VisOrderDto> OperationResultAsync(VisActor actor, int id)
    {
        var dto = await GetAsync(actor, id);
        if (dto is not null) return dto;

        // راه جایگزین: همان سفارش را فقط با شناسه و بدون فیلتر محدوده میخوانیم.
        // فیلتر سراسری «شرکت فعال» (HasQueryFilter) نیز ممکن است سفارش تازهساختهشده
        // را پنهان کند: وقتی ActiveCompanyId==0 باشد، CompanyId رکورد null ذخیره
        // میشود ولی فیلتر x.CompanyId==0 آن را پس میزند. چون مالکیت سفارش درست
        // در ادامه بررسی میشود، این خواندن تکرکوردی بدون فیلتر شرکت انجام میشود.
        var order = await _db.VisOrders.IgnoreQueryFilters().AsNoTracking()
            .Include(o => o.Lines)
            .Include(o => o.History)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new InvalidOperationException("سفارش پس از ذخیره یافت نشد؛ لطفاً فهرست را بازخوانی کنید.");

        if (actor.CompanyId is > 0 && order.CompanyId != actor.CompanyId)
            throw new InvalidOperationException("این سفارش متعلق به شرکت فعال نیست.");
        if (!actor.CanSeeAll && (actor.UserId <= 0 || order.CreatedByUserId != actor.UserId))
            throw new InvalidOperationException("این سفارش متعلق به شما نیست.");

        var result = ToDto(order);
        result.History = order.History.OrderByDescending(h => h.At).Select(ToHistoryDto).ToList();
        await FillSaleNumbersAsync(new List<VisOrderDto> { result });
        await FillAttachmentsAsync(new List<VisOrderDto> { result });
        return result;
    }

    // ==================================================================
    //  ثبت / ویرایش پیش‌نویس
    // ==================================================================

    public async Task<VisOrderDto> SaveAsync(VisActor actor, VisOrderCommand cmd)
    {
        if (!actor.CanCreate && !actor.CanApprove)
            throw new InvalidOperationException("شما مجوز ثبت سفارش ویزیتوری را ندارید.");
        if (actor.CompanyId is not > 0) throw new InvalidOperationException("شرکت فعال انتخاب نشده است.");
        if (cmd is null) throw new InvalidOperationException("اطلاعات سفارش دریافت نشد؛ فرم را دوباره باز کنید.");
        // بدنهٔ JSON ممکن است lines:null یا آرایهای با عضو null بفرستد؛ پیش از
        // هر دسترسی به Count/Quantity نرمالسازی میشود تا خطای NullReference ندهد.
        cmd.Lines ??= new List<VisOrderLineDto>();
        cmd.Lines.RemoveAll(l => l is null);
        if (cmd.Lines.Count == 0) throw new InvalidOperationException("حداقل یک سطر کالا وارد کنید.");
        if (cmd.Lines.Any(l => l.ProductId <= 0))
            throw new InvalidOperationException("کالای یکی از سطرها انتخاب نشده است؛ سطر خالی را حذف کنید یا کالا را انتخاب کنید.");
        if (cmd.Lines.Any(l => l.Quantity <= 0)) throw new InvalidOperationException("مقدار هر سطر باید بزرگ‌تر از صفر باشد.");
        if (cmd.Lines.Any(l => l.Quantity != decimal.Round(l.Quantity, 2)))
            throw new InvalidOperationException("مقدار هر سطر حداکثر تا دو رقم اعشار قابل ثبت است.");
        if (cmd.Lines.Any(l => l.UnitPrice < 0)) throw new InvalidOperationException("قیمت واحد نمی‌تواند منفی باشد.");
        if (cmd.Lines.Any(l => l.DiscountPercent is < 0 or > 100))
            throw new InvalidOperationException("درصد تخفیف باید بین ۰ تا ۱۰۰ باشد.");
        if (cmd.WarehouseId <= 0) throw new InvalidOperationException("انبار را انتخاب کنید.");
        if (cmd.PartyId <= 0) throw new InvalidOperationException("مشتری را انتخاب کنید.");

        // تاریخ دریافت محصول نباید پیش از تاریخ سفارش باشد.
        var orderDate = cmd.Date == default ? DateTime.Today : cmd.Date.Date;
        if (cmd.DeliveryDate.HasValue && cmd.DeliveryDate.Value.Date < orderDate)
            throw new InvalidOperationException("تاریخ دریافت محصول نمی‌تواند پیش از تاریخ سفارش باشد.");

        var party = await _db.Parties.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == cmd.PartyId)
                    ?? throw new InvalidOperationException("مشتری انتخاب‌شده یافت نشد؛ از فهرست مشتری‌ها دوباره انتخاب کنید.");
        var warehouse = await _db.Warehouses.IgnoreQueryFilters().FirstOrDefaultAsync(w => w.Id == cmd.WarehouseId)
                        ?? throw new InvalidOperationException("انبار انتخاب‌شده یافت نشد.");

        // محدودهٔ شرکت: مشتری و انبار باید از شرکت همین کاربر باشند
        if (!InCompany(party.CompanyId, actor.CompanyId))
            throw new InvalidOperationException("این مشتری مربوط به شرکت دیگری است و در سفارش این شرکت قابل انتخاب نیست.");
        if (!InCompany(warehouse.CompanyId, actor.CompanyId))
            throw new InvalidOperationException("این انبار مربوط به شرکت دیگری است؛ انبار شرکت خودتان را انتخاب کنید.");

        // محدودهٔ مشتری همان محدودهٔ شرکت است (هم‌راستا با فهرستی که کاربر می‌بیند):
        // هر مشتری فعالِ شرکت قابل انتخاب است؛ مشتری شرکت دیگر یا غیرفعال رد می‌شود.
        if (party.Type != PartyType.Customer)
            throw new InvalidOperationException("طرف‌حساب انتخاب‌شده مشتری نیست؛ از فهرست مشتری‌ها انتخاب کنید.");
        if (!party.IsActive)
            throw new InvalidOperationException("این مشتری غیرفعال است؛ از فهرست مشتری‌های فعال انتخاب کنید.");

        var productIds = cmd.Lines.Select(l => l.ProductId).Where(id => id > 0).Distinct().ToList();
        var products = await _db.Products.IgnoreQueryFilters()
            .Where(p => productIds.Contains(p.Id) && (actor.CompanyId == null
                        || p.CompanyId == null || p.CompanyId == actor.CompanyId))
            .ToDictionaryAsync(p => p.Id);
        if (products.Count != productIds.Count)
            throw new InvalidOperationException("یکی از کالاهای انتخاب‌شده یافت نشد؛ فهرست کالاها را دوباره بارگذاری کنید.");

        // نوع مقدار کالا: کالایی که واحدش «فقط صحیح» تعیین شده مقدار اعشاری نمی‌پذیرد.
        // واحدِ نامشخص مانع ثبت نمی‌شود (فقط قاعدهٔ صریح «صحیح» اجرا می‌شود).
        var unitRules = await UnitRulesAsync(productIds);
        foreach (var line in cmd.Lines.Where(l => l.ProductId > 0))
        {
            var product = products[line.ProductId];
            if (product.IsService) continue;
            if (unitRules.TryGetValue(product.Id, out var allows) && allows == false && !ShopQuantityRules.IsWhole(line.Quantity))
                throw new InvalidOperationException(
                    $"مقدار «{product.Name}» با واحد «{(product.Unit ?? "").Trim()}» باید عدد صحیح باشد؛ مقدار اعشاری مجاز نیست.");
        }

        VisOrder entity;
        var isNew = cmd.Id == 0;
        // ویرایش سفارشِ ارسال‌شده (پیش از تأیید مدیر) باید «ارسال‌شده» بماند و مدیر بداند تغییر کرده است
        var wasSubmitted = false;
        if (isNew)
        {
            var referrerId = actor.ReferrerId ?? 0;
            var referrerName = actor.UserName;

            entity = new VisOrder
            {
                // رکورد متعلق به همان شرکتی باشد که ویزیتور مشتری/انبار/کالا را از آن میبیند؛
                // وگرنه فیلتر شرکتی بعد از ذخیره آن را نامرئی میکند.
                CompanyId = actor.CompanyId,
                Number = await GenerateNumberAsync(),
                CreatedAt = DateTime.Now,
                CreatedByUserId = actor.UserId,
                CreatedByName = actor.UserName,
                ReferrerId = referrerId,
                ReferrerName = referrerName,
                Status = VisOrderStatus.Draft
            };
            _db.VisOrders.Add(entity);
        }
        else
        {
            entity = await _db.VisOrders.Include(o => o.Lines).Include(o => o.History)
                .FirstOrDefaultAsync(o => o.Id == cmd.Id)
                ?? throw new InvalidOperationException("سفارش یافت نشد.");

            if (!actor.CanSeeAll && (actor.UserId <= 0 || entity.CreatedByUserId != actor.UserId))
                throw new InvalidOperationException("این سفارش متعلق به شما نیست.");

            // پنجرهٔ ویرایش: ویزیتور تا قبل از تأیید مدیر (پیش‌نویس، ارسال‌شده، برگشتی) حق ویرایش دارد؛
            // مدیر (Approve/Admin) در کارتابل و پنل خود در وضعیت تأییدشده هم می‌تواند تخفیف یا اقلام را اصلاح کند (تا قبل از فاکتورشدن نهایی).
            var allowedStatus = (actor.CanApprove || actor.IsAdmin)
                ? (entity.Status is VisOrderStatus.Draft or VisOrderStatus.Submitted or VisOrderStatus.Returned or VisOrderStatus.Approved)
                : (entity.Status is VisOrderStatus.Draft or VisOrderStatus.Submitted or VisOrderStatus.Returned);

            if (!allowedStatus)
                throw new InvalidOperationException(entity.Status switch
                {
                    VisOrderStatus.Approved => "این سفارش تأیید شده و فقط توسط مدیر قابل ویرایش است.",
                    VisOrderStatus.Invoiced => "این سفارش فاکتور و ثبت فروش شده و قابل ویرایش نیست.",
                    VisOrderStatus.Rejected => "این سفارش رد شده است؛ برای ثبت مجدد، سفارش جدید بسازید.",
                    VisOrderStatus.Canceled => "این سفارش ابطال شده و قابل ویرایش نیست.",
                    _ => "این سفارش در وضعیتی نیست که قابل ویرایش باشد."
                });

            wasSubmitted = entity.Status == VisOrderStatus.Submitted;

            _db.VisOrderLines.RemoveRange(entity.Lines);
            entity.Lines.Clear();
        }

        entity.Date = cmd.Date == default ? DateTime.Now : cmd.Date;

        // تاریخ دریافت محصول: پیش‌فرض امروز. اگر مدیر قبلاً تاریخ نهایی گذاشته و ویزیتور
        // دوباره ویرایش می‌کند، تاریخ نهایی دست نمی‌خورد (بازنویسی نمی‌شود).
        entity.DeliveryDate = (cmd.DeliveryDate ?? entity.DeliveryDate)?.Date ?? DateTime.Today;
        entity.PartyId = party.Id;
        entity.PartyName = party.Name;
        entity.WarehouseId = warehouse.Id;
        entity.WarehouseName = warehouse.Name;
        entity.PaymentMethod = cmd.PaymentMethod;
        entity.Note = string.IsNullOrWhiteSpace(cmd.Note) ? null : cmd.Note.Trim();

        var effectivePrices = await ShopPricingService.ResolveAsync(_db, productIds, DateTime.Today);
        var row = 1;
        foreach (var l in cmd.Lines)
        {
            if (!products.TryGetValue(l.ProductId, out var p))
                throw new InvalidOperationException("کالای یکی از سطرها یافت نشد؛ فهرست کالاها را دوباره بارگذاری کنید.");
            if (p.IsService && l.Quantity <= 0)
                throw new InvalidOperationException($"مقدار خدمت «{p.Name}» باید بزرگ‌تر از صفر باشد.");

            var unitPrice = actor.CanEditVisitPrice ? l.UnitPrice
                : effectivePrices.TryGetValue(p.Id, out var price) ? price.Price : p.SalePrice;
            if (!actor.CanEditVisitPrice && l.UnitPrice != unitPrice)
                throw new InvalidOperationException("قیمت فروش تغییر کرده است؛ سفارش را باز و قیمت‌ها را بازخوانی کنید.");
            var gross = l.Quantity * unitPrice;

            // تخفیف دو حالته: ورودی تا ۹۹ درصد است و از ۱۰۰ به بالا مبلغ ریالی.
            // (قاعدهٔ فرم؛ کلاینت همان را اعمال می‌کند و اینجا هم مستقل بازمحاسبه می‌شود
            //  تا فراخوانی مستقیم API نتواند مبلغی بیش از سطر تخفیف بزند.)
            var isAmount = l.DiscountIsAmount;
            var pct = Math.Clamp(l.DiscountPercent, 0, 99);
            decimal discount;
            if (isAmount)
            {
                discount = Math.Clamp(Math.Round(l.DiscountAmount, 0), 0, Math.Round(gross, 0));
                pct = gross > 0 ? Math.Round(discount * 100m / gross, 2) : 0;
            }
            else
            {
                discount = Math.Round(gross * pct / 100m, 0);
            }

            entity.Lines.Add(new VisOrderLine
            {
                RowNo = row++,
                ProductId = p.Id,
                ProductCode = p.Code,
                ProductName = p.Name,
                Unit = p.Unit,
                Quantity = l.Quantity,
                UnitPrice = unitPrice,
                DiscountPercent = pct,
                DiscountAmount = discount,
                DiscountIsAmount = isAmount,
                LineTotal = gross - discount,
                Note = string.IsNullOrWhiteSpace(l.Note) ? null : l.Note.Trim()
            });
        }

        Recalculate(entity);

        // ---------- پرداخت ترکیبی ----------
        // همان سه جزء فاکتور خرید و فروش: نقد + چک + اقساط؛ باقی‌مانده = نسیه.
        // اگر کلاینت (نسخهٔ قدیمی) این اجزا را نفرستد، مقدار قبلی دست‌نخورده می‌ماند
        // تا ویرایشِ ساده سابقهٔ پرداخت را پاک نکند.
        await ApplyPaymentPlanAsync(actor, entity, cmd);

        // هشدار سفارش بر اساس سقف ثبت‌کننده؛ اعمال محدودیت بر اساس سقف کاربر فعلی است.
        var cap = entity.CompanyId is > 0
            ? await _db.ShopVisitorDiscounts.AsNoTracking()
                .Where(x => x.CompanyId == entity.CompanyId && x.UserId == entity.CreatedByUserId)
                .Select(x => x.MaxDiscountPercent).FirstOrDefaultAsync()
            : 0m;
        entity.DiscountOverLimit = entity.Lines.Any(l => l.DiscountIsAmount
            ? l.DiscountAmount * 100m > l.Quantity * l.UnitPrice * cap
            : l.DiscountPercent > cap);

        var actorCap = actor.MaxDiscountPercent;
        var exceedsActorCap = entity.Lines.Any(l => l.DiscountIsAmount
            ? l.DiscountAmount * 100m > l.Quantity * l.UnitPrice * actorCap
            : l.DiscountPercent > actorCap);
        if (!actor.IsSalesManager && exceedsActorCap)
        {
            throw new InvalidOperationException($"درصد تخفیف واردشده بیش از سقف مجاز شما ({actorCap}٪) است.");
        }

        await _db.SaveChangesAsync();

        // ------------------------------------------------------------
        //  انتقال پیوست‌های پیش‌نویس فرم به شناسهٔ واقعی سفارش
        //  عمداً «بعد از» SaveChanges: شناسهٔ سفارش تازه همین‌جا ساخته می‌شود و
        //  اگر پیش از ذخیره انجام شود، RefId صفر می‌ماند و عکس چک گم می‌شود.
        // ------------------------------------------------------------
        if (_attachments is not null)
        {
            try
            {
                await _attachments.MoveDraftAttachmentsAsync(entity.Id, actor.UserId, entity.CompanyId,
                    cmd.AttachmentIds, cmd.ChequeAttachmentIds);
            }
            catch (Exception ex)
            {
                // پیوست نباید ثبت سفارش را شکست دهد؛ فایل پیش‌نویس می‌ماند و کاربر
                // در صفحهٔ جزئیات دوباره بارگذاری می‌کند.
                _log.LogWarning(ex, "انتقال پیوست‌های سفارش {Number} ناموفق بود", entity.Number);
            }
        }

        // پروندهٔ مشتری: آخرین سفارش
        await TouchCustomerLinkAsync(entity);

        if (cmd.SubmitAfterSave)
        {
            // ثبت/ویرایش + ارسال برای تأیید (اعلان ارسال داخل SubmitAsync انجام می‌شود)
            if (!isNew)
            {
                AddHistory(entity, entity.Status, entity.Status, actor,
                    wasSubmitted ? "ویرایش سفارش در انتظار تأیید و ارسال دوباره" : "ویرایش و ارسال برای تأیید");
                await _db.SaveChangesAsync();
            }
            return await SubmitAsync(actor, entity.Id);
        }

        // ذخیرهٔ پیش‌نویس (بدون ارسال): مدیر فروش هم در جریان قرار می‌گیرد
        if (isNew)
        {
            AddHistory(entity, VisOrderStatus.Draft, VisOrderStatus.Draft, actor, "پیش‌نویس سفارش ثبت شد");
            await _db.SaveChangesAsync();
            await NotifyOrderEventAsync(entity, VisOrderEvent.DraftCreated, actor);
        }
        else
        {
            AddHistory(entity, entity.Status, entity.Status, actor,
                wasSubmitted ? "ویرایش سفارش ارسال‌شده (پیش از تأیید مدیر)" : "ویرایش پیش‌نویس");
            await _db.SaveChangesAsync();
            await NotifyOrderEventAsync(entity, wasSubmitted ? VisOrderEvent.ModifiedAfterSubmit : VisOrderEvent.DraftUpdated, actor);
        }
        await SafeBroadcastAsync(entity);

        return await OperationResultAsync(actor, entity.Id);
    }

    // ==================================================================
    //  چرخهٔ وضعیت
    // ==================================================================

    public async Task<VisOrderDto> SubmitAsync(VisActor actor, int id)
    {
        var order = await LoadOwnedAsync(actor, id);
        if (order.Status is not (VisOrderStatus.Draft or VisOrderStatus.Returned))
            throw new InvalidOperationException("این سفارش قبلاً ارسال شده است.");
        if (order.Lines.Count == 0) throw new InvalidOperationException("سفارش بدون سطر کالا قابل ارسال نیست.");

        // ---------- پرداخت ترکیبی و پیوست چک ----------
        // همان قاعدهٔ فرم: اجزای چک/اقساط کامل و برای پرداخت چکی حداقل یک عکس چک.
        // این کنترل در سرور هم اعمال می‌شود تا ارسال مستقیم API از آن عبور نکند.
        var cheques = ParseJson<List<ChequeDto>>(order.ChequesJson) ?? new();
        var installments = ParseJson<List<InstallmentDto>>(order.InstallmentsJson) ?? new();
        var hasChequePart = order.PaymentMethod is PaymentMethod.Cheque ||
                            order.PaymentChequeSum > PaymentMix.Tolerance / 2 || cheques.Count > 0;
        var chequeProblem = SalesVisitPaymentPlan.ValidateCheques(hasChequePart, cheques);
        if (chequeProblem is not null) throw new InvalidOperationException(chequeProblem);
        var installmentProblem = SalesVisitPaymentPlan.ValidateInstallments(
            order.PaymentMethod is PaymentMethod.Installment || installments.Count > 0, installments);
        if (installmentProblem is not null) throw new InvalidOperationException(installmentProblem);
        if (hasChequePart && _attachments is not null)
        {
            var chequePhotos = await _attachments.PendingChequeAttachmentsAsync(order.Id);
            if (chequePhotos.Count == 0)
                throw new InvalidOperationException("نوع پرداخت چکی است؛ عکس چک را در بخش پیوست بارگذاری کنید.");
        }

        if (!actor.IsSalesManager)
        {
            var cap = actor.MaxDiscountPercent;
            if (order.Lines.Any(l => l.DiscountIsAmount
                ? l.DiscountAmount * 100m > l.Quantity * l.UnitPrice * cap
                : l.DiscountPercent > cap))
                throw new InvalidOperationException("تخفیف سفارش بیش از سقف فعلی شماست؛ سفارش را ویرایش کنید.");
        }
        if (!actor.CanEditVisitPrice)
        {
            var ids = order.Lines.Select(l => l.ProductId).Distinct().ToList();
            var prices = await ShopPricingService.ResolveAsync(_db, ids, DateTime.Today);
            var products = await _db.Products.IgnoreQueryFilters().AsNoTracking()
                .Where(p => ids.Contains(p.Id) && (p.CompanyId == null || p.CompanyId == actor.CompanyId))
                .ToDictionaryAsync(p => p.Id);
            if (order.Lines.Any(l => !products.ContainsKey(l.ProductId) || l.UnitPrice !=
                (prices.TryGetValue(l.ProductId, out var price) ? price.Price : products[l.ProductId].SalePrice)))
                throw new InvalidOperationException("قیمت فروش تغییر کرده است؛ سفارش را باز و مجدداً ذخیره کنید.");
        }

        var from = order.Status;
        order.Status = VisOrderStatus.Submitted;
        order.SubmittedAt = DateTime.Now;
        order.DecidedAt = null;
        order.DecidedBy = null;
        order.DecisionNote = null;
        order.ExpiresAt = DateTime.Now.AddDays(7);

        AddHistory(order, from, VisOrderStatus.Submitted, actor, "ارسال برای تأیید مدیر فروش");
        await _db.SaveChangesAsync();

        await NotifyOrderEventAsync(order, VisOrderEvent.Submitted, actor);
        await SafeBroadcastAsync(order);

        return await OperationResultAsync(actor, id);
    }

    public async Task<VisOrderDto> ApproveAsync(VisActor actor, int id, string? comment,
        bool createInvoiceDraft = true, DateTime? finalDeliveryDate = null)
    {
        if (!actor.CanApprove) throw new InvalidOperationException("شما مجوز تأیید سفارش ویزیتور را ندارید.");

        var order = await _db.VisOrders.Include(o => o.Lines).Include(o => o.History)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new InvalidOperationException("سفارش یافت نشد.");
        if (order.Status != VisOrderStatus.Submitted)
            throw new InvalidOperationException("فقط سفارش ارسال‌شده قابل تأیید است.");

        var from = order.Status;
        order.Status = VisOrderStatus.Approved;
        order.DecidedAt = DateTime.Now;
        order.DecidedBy = actor.UserName;
        order.DecisionNote = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();

        // ---------- تاریخ نهایی تحویل ----------
        // مدیر می‌تواند تاریخ ویزیتور را بپذیرد یا اصلاح کند. تاریخ ویزیتور در
        // DeliveryDate دست‌نخورده می‌ماند و تصمیم مدیر در FinalDeliveryDate ثبت می‌شود
        // تا هر دو برای پیگیری در سابقه باشد.
        var visitorDate = order.DeliveryDate ?? order.Date.Date;
        var chosen = (finalDeliveryDate ?? visitorDate).Date;
        // تاریخ نهایی تحویل هم نباید پیش از تاریخ سفارش باشد.
        if (chosen < order.Date.Date)
            throw new InvalidOperationException("تاریخ تحویل نهایی نمی‌تواند پیش از تاریخ سفارش باشد.");
        order.FinalDeliveryDate = chosen;
        order.FinalDateSetAt = DateTime.Now;
        order.FinalDateSetBy = actor.UserName;

        var dateComment = chosen == visitorDate.Date
            ? $"تاریخ تحویل نهایی: {PersianDate.ToShortFa(chosen)} (مطابق تاریخ ویزیتور)"
            : $"تاریخ تحویل نهایی: {PersianDate.ToShortFa(chosen)} — اصلاح‌شده از تاریخ ویزیتور {PersianDate.ToShortFa(visitorDate.Date)}";
        var historyComment = string.IsNullOrWhiteSpace(order.DecisionNote)
            ? dateComment
            : $"{order.DecisionNote} — {dateComment}";

        AddHistory(order, from, VisOrderStatus.Approved, actor, historyComment);
        await _db.SaveChangesAsync();

        // گام مالی: ساخت پیش‌نویس فاکتور. اگر پیکربندی فاکتور کامل نباشد، تأیید باطل نمی‌شود
        // و مالی می‌تواند از صف مالی دوباره تلاش کند (خطا در گردش ثبت می‌شود).
        if (createInvoiceDraft)
        {
            try
            {
                await BuildInvoiceDraftAsync(actor, order);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "ساخت پیش‌نویس فاکتور برای سفارش {Number} ناموفق بود", order.Number);
                order.History.Add(new VisOrderHistory
                {
                    OrderId = order.Id,
                    FromStatus = VisOrderStatus.Approved,
                    ToStatus = VisOrderStatus.Approved,
                    UserId = actor.UserId,
                    UserName = actor.UserName,
                    At = DateTime.Now,
                    Comment = $"پیش‌نویس فاکتور ساخته نشد: {ex.Message}"
                });
                await _db.SaveChangesAsync();
            }
        }

        await NotifyOrderEventAsync(order, VisOrderEvent.Approved, actor);
        await SafeBroadcastAsync(order);
        return await OperationResultAsync(actor, id);
    }

    public async Task<VisOrderDto> ReturnAsync(VisActor actor, int id, string comment)
    {
        if (!actor.CanApprove) throw new InvalidOperationException("شما مجوز برگشت سفارش را ندارید.");
        if (string.IsNullOrWhiteSpace(comment)) throw new InvalidOperationException("دلیل برگشت الزامی است.");

        var order = await _db.VisOrders.Include(o => o.History).FirstOrDefaultAsync(o => o.Id == id)
                    ?? throw new InvalidOperationException("سفارش یافت نشد.");
        if (order.Status != VisOrderStatus.Submitted)
            throw new InvalidOperationException("فقط سفارش ارسال‌شده قابل برگشت است.");

        var from = order.Status;
        order.Status = VisOrderStatus.Returned;
        order.ReturnCount += 1;
        order.DecidedAt = DateTime.Now;
        order.DecidedBy = actor.UserName;
        order.DecisionNote = comment.Trim();

        AddHistory(order, from, VisOrderStatus.Returned, actor, order.DecisionNote);
        await _db.SaveChangesAsync();

        await NotifyOrderEventAsync(order, VisOrderEvent.Returned, actor);
        await SafeBroadcastAsync(order);

        return await OperationResultAsync(actor, id);
    }

    public async Task<VisOrderDto> RejectAsync(VisActor actor, int id, string comment)
    {
        if (!actor.CanApprove) throw new InvalidOperationException("شما مجوز رد سفارش را ندارید.");
        if (string.IsNullOrWhiteSpace(comment)) throw new InvalidOperationException("دلیل رد الزامی است.");

        var order = await _db.VisOrders.Include(o => o.History).FirstOrDefaultAsync(o => o.Id == id)
                    ?? throw new InvalidOperationException("سفارش یافت نشد.");
        if (order.Status is not (VisOrderStatus.Submitted or VisOrderStatus.Returned))
            throw new InvalidOperationException("این سفارش در وضعیتی نیست که قابل رد باشد.");

        var from = order.Status;
        order.Status = VisOrderStatus.Rejected;
        order.DecidedAt = DateTime.Now;
        order.DecidedBy = actor.UserName;
        order.DecisionNote = comment.Trim();

        AddHistory(order, from, VisOrderStatus.Rejected, actor, order.DecisionNote);
        await _db.SaveChangesAsync();

        await NotifyOrderEventAsync(order, VisOrderEvent.Rejected, actor);
        await SafeBroadcastAsync(order);

        return await OperationResultAsync(actor, id);
    }

    public async Task<VisOrderDto> CancelAsync(VisActor actor, int id, string? comment)
    {
        var order = await _db.VisOrders.Include(o => o.History).FirstOrDefaultAsync(o => o.Id == id)
                    ?? throw new InvalidOperationException("سفارش یافت نشد.");

        var isOwner = actor.UserId > 0 && order.CreatedByUserId == actor.UserId;
        if (!isOwner && !actor.CanApprove && !actor.IsAdmin)
            throw new InvalidOperationException("این سفارش متعلق به شما نیست.");
        if (order.Status is VisOrderStatus.Invoiced or VisOrderStatus.Closed or VisOrderStatus.Canceled)
            throw new InvalidOperationException("سفارش فاکتورشده یا بسته‌شده قابل ابطال نیست.");

        // ویزیتور فقط پیش از تأیید مدیر می‌تواند سفارش را ابطال کند؛ از «تأییدشده» به بعد
        // سفارش در اختیار مدیر/مالی است (برای جلوگیری از ابطال سفارشی که در صف تسویه است).
        if (!actor.CanApprove && !actor.IsAdmin && order.Status is not
            (VisOrderStatus.Draft or VisOrderStatus.Submitted or VisOrderStatus.Returned))
            throw new InvalidOperationException("سفارش تأییدشده قابل ابطال توسط ویزیتور نیست؛ با مدیر فروش تماس بگیرید.");

        var from = order.Status;
        order.Status = VisOrderStatus.Canceled;
        order.DecidedAt = DateTime.Now;
        order.DecidedBy = actor.UserName;
        order.DecisionNote = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();

        AddHistory(order, from, VisOrderStatus.Canceled, actor, order.DecisionNote);
        await _db.SaveChangesAsync();
        await NotifyOrderEventAsync(order, VisOrderEvent.Canceled, actor);
        await SafeBroadcastAsync(order);

        return await OperationResultAsync(actor, id);
    }

    // ==================================================================
    //  گام مالی
    // ==================================================================

    /// <summary>
    /// گام مالی نهایی: سفارش تأییدشدهٔ مدیر به **سند فروش فروشگاه** تبدیل می‌شود.
    /// <para>
    /// ۱) سند فروش با اقلام سفارش (قیمت خالص پس از تخفیف سطر) و روش پرداختِ انتخاب مالی ثبت می‌شود؛
    /// چک‌ها و دفترچهٔ اقساط مثل ماژول فروش ساخته می‌شوند و موجودی انبار کم می‌شود.<br/>
    /// ۲) سند حسابداری خودکار زده می‌شود: نقدی → صندوق/بانک، چک و اقساط → حساب دریافتنی.<br/>
    /// ۳) سفارش «فاکتورشده» می‌شود و شمارهٔ فروش روی آن ثبت می‌گردد — بدون هیچ دکمهٔ همگام‌سازی.
    /// </para>
    /// </summary>
    public async Task<VisOrderDto> FinanceApproveAsync(VisActor actor, int id, VisFinanceCommand cmd)
    {
        if (!actor.CanFinance && !actor.CanApprove)
            throw new InvalidOperationException("شما مجوز تأیید مالی سفارش را ندارید.");

        var order = await _db.VisOrders.Include(o => o.Lines).Include(o => o.History)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new InvalidOperationException("سفارش یافت نشد.");

        if (order.Status == VisOrderStatus.Invoiced)
            throw new InvalidOperationException("برای این سفارش قبلاً فروش ثبت شده است.");
        if (order.Status != VisOrderStatus.Approved)
            throw new InvalidOperationException("فقط سفارش تأییدشدهٔ مدیر قابل تأیید مالی است.");
        if (order.Lines.Count == 0)
            throw new InvalidOperationException("سفارش سطر کالا ندارد.");

        // ---------- کنترل پیوست چک پیش از ثبت فروش ----------
        // مالی باید عکس چک را دیده و تأیید کرده باشد. اگر عکسی ثبت شده و هنوز
        // تصمیمی ندارد (یا رد شده)، ثبت فروش متوقف می‌شود تا تأیید واقعی اتفاق بیفتد.
        if (_attachments is not null)
        {
            var chequePhotos = await _attachments.PendingChequeAttachmentsAsync(order.Id);
            if (chequePhotos.Count > 0)
            {
                if (chequePhotos.Any(a => a.FinancialStatus == VisAttachmentFinancialStatus.Rejected))
                    throw new InvalidOperationException("عکس چک این سفارش توسط مالی رد شده است؛ پیش از ثبت فروش، مدرک اصلاح‌شده بارگذاری و تأیید شود.");
                if (chequePhotos.Any(a => a.FinancialStatus == VisAttachmentFinancialStatus.Pending))
                    throw new InvalidOperationException("پیش از تأیید مالی، عکس چک‌ها را بررسی و تأیید کنید (دکمهٔ «تأیید مدارک چک»).");
            }
        }

        // ---------- اگر مالی هیچ جزئی نفرستاده باشد، اجزای خودِ ویزیتور به ارث می‌رسد ----------
        // (مالی معمولاً فقط «تأیید» می‌زند؛ در این حالت نباید چک‌ها و اقساط ثبت‌شده گم شوند.)
        var planCheques = ParseJson<List<ChequeDto>>(order.ChequesJson) ?? new();
        var planInstallments = ParseJson<List<InstallmentDto>>(order.InstallmentsJson) ?? new();
        // مالی اگر اجزا را بازبینی کرده باشد (PartsReviewed) یا واقعاً جزئی فرستاده باشد،
        // همان اعمال می‌شود؛ وگرنه اجزای خودِ ویزیتور به ارث می‌رسد.
        var clientSentParts = cmd.PartsReviewed || (cmd.Cheques?.Count ?? 0) > 0 ||
                              (cmd.Installments?.Count ?? 0) > 0 || cmd.CashAmount > 0;
        if (!clientSentParts && (planCheques.Count > 0 || planInstallments.Count > 0 || order.CashAmount > 0))
        {
            cmd.PaymentMethod = order.PaymentMethod;
            cmd.CashType = order.CashType;
            cmd.TrsAccountId = order.TrsAccountId;
            cmd.CashAmount = order.CashAmount;
            cmd.DueDate = order.DueDate;
            cmd.Cheques = planCheques;
            cmd.Installments = planInstallments;
        }

        // قیمت واحد پس از تخفیف سطر — سند فروش ستون تخفیف ندارد، پس تخفیف در فی واحد نشسته می‌شود
        var lines = order.Lines
            .OrderBy(l => l.RowNo)
            .Select(l => new OrderLineInput
            {
                ProductId = l.ProductId,
                Quantity = l.Quantity,
                Price = l.Quantity > 0
                    ? Math.Round((l.Quantity * l.UnitPrice - l.DiscountAmount) / l.Quantity, 4)
                    : l.UnitPrice
            })
            .ToList();

        // ---------- روش پرداخت سند فروش ----------
        // اگر مالی اجزای متفاوت بفرستد ولی روش را «نقدی» بگذارد، سند فروش کل مبلغ را نقد
        // حساب می‌کرد و چک/اقساط در سند گم می‌شد. روش را از اجزای واقعی بازمحاسبه می‌کنیم
        // (همان قاعدهٔ PaymentMix.Derive که ثبت فروشگاه هم استفاده می‌کند).
        var cashSent = cmd.PaymentMethod == PaymentMethod.Cash && (cmd.Cheques?.Count ?? 0) == 0 &&
                       (cmd.Installments?.Count ?? 0) == 0
            ? Math.Max(0, order.TotalNet)
            : Math.Max(0, cmd.CashAmount);
        var chequeSent = (cmd.Cheques ?? new()).Sum(c => c.Amount);
        var installSent = (cmd.Installments ?? new()).Sum(i => i.Amount);
        var creditSent = Math.Max(0, order.TotalNet - cashSent - chequeSent - installSent);
        cmd.PaymentMethod = PaymentMix.Derive(cashSent, chequeSent, installSent, creditSent);

        var saleCmd = new OrderCommand
        {
            Type = TransactionType.Sale,
            Date = order.Date,
            WarehouseId = order.WarehouseId,
            PartyId = order.PartyId,
            // ویزیتور جدا از معرف است: فروش ویزیتور پورسانت معرف نمی‌سازد؛ پورسانت ویزیتور جداگانه ثبت می‌شود.
            ReferrerId = null,
            Description = $"سفارش ویزیتور {order.Number}" +
                          (string.IsNullOrWhiteSpace(cmd.Comment) ? "" : $" — {cmd.Comment!.Trim()}"),
            PaymentMethod = cmd.PaymentMethod,
            CashType = cmd.CashType,
            TrsAccountId = cmd.TrsAccountId,
            CashAmount = cmd.PaymentMethod == PaymentMethod.Cash ? 0 : Math.Max(0, cmd.CashAmount),
            DueDate = cmd.DueDate,
            Cheques = cmd.Cheques ?? new(),
            Installments = cmd.Installments ?? new(),
            Lines = lines
        };

        // Backdated financial posting has the same explicit shop permission as the order API.
        if (saleCmd.Date.Date < DateTime.Today && !actor.CanManagePricing)
            throw new InvalidOperationException("ثبت فروش تاریخ‌گذشته به مجوز مدیریت قیمت‌گذاری نیاز دارد.");
        // ---------- ۱) سند فروش فروشگاه (موجودی، چک‌ها، اقساط) ----------
        var sale = await _inventory.CreateOrderAsync(saleCmd, actor.UserName, trackShopCash: false);

        // ---------- ۱-ب) پورسانت ویزیتور (دفتر پورسانت فروشگاه؛ هیچ سند یا حساب ERP ساخته نمی‌شود) ----------
        try
        {
            await AccrueVisitorCommissionAsync(order, sale.Id, actor.UserName);
        }
        catch (Exception ex)
        {
            // سند فروش تازه برمی‌گردد (ریز پورسانت هم با همان سند معکوس می‌شود) و خطا برای مالی نمایش داده می‌شود
            try { await _inventory.DeleteOrderAsync(sale.Id, allowUntrackedRollback: true); } catch { /* ignore */ }
            _log.LogError(ex, "ثبت پورسانت ویزیتور سفارش {Number} ناموفق بود", order.Number);
            throw new InvalidOperationException($"ثبت فروش انجام نشد؛ پورسانت ویزیتور ثبت نشد: {ex.Message}");
        }

        // ---------- ۲) سند حسابداری خودکار ----------
        int? voucherId = null;
        try
        {
            voucherId = await _invoicing.PostStoreSaleVoucherAsync(sale.Id, actor.UserName);
        }
        catch (Exception ex)
        {
            // تراکنش نباید نیمه‌کاره بماند: سند فروش برمی‌گردد و خطا برای مالی نمایش داده می‌شود
            try { await _inventory.DeleteOrderAsync(sale.Id, allowUntrackedRollback: true); } catch { /* ignore */ }
            _log.LogError(ex, "صدور سند حسابداری فروش سفارش {Number} ناموفق بود", order.Number);
            throw new InvalidOperationException($"ثبت فروش انجام نشد: {ex.Message}");
        }

        // ---------- ۳) اتصال سفارش به فروش ----------
        var from = order.Status;
        order.InvoiceId = sale.Id;              // شناسهٔ سند فروش فروشگاه
        order.InvoiceNumber = sale.Number;      // شمارهٔ فروش
        order.Status = VisOrderStatus.Invoiced;
        order.DecidedAt ??= DateTime.Now;

        // روش پرداخت مؤثر را از خود سند فروش می‌خوانیم (ممکن است ترکیبی شده باشد)
        var effChequeSum = (sale.Cheques ?? new()).Sum(c => c.Amount);
        var effInstSum = (sale.Installments ?? new()).Sum(i => i.Amount);
        var effCash = sale.PaymentMethod == PaymentMethod.Cash ? sale.TotalAmount : sale.CashAmount;
        var effCredit = Math.Max(0, sale.TotalAmount - effCash - effChequeSum - effInstSum);
        var payText = PaymentMix.Describe(sale.PaymentMethod, effCash, effChequeSum, effInstSum, effCredit);
        order.PaymentMethod = sale.PaymentMethod;

        var comment = $"تأیید مالی — فروش {sale.Number} ثبت شد ({payText})" +
                      (voucherId is null ? " — سند حسابداری خودکار صادر نشد" : " — سند حسابداری صادر شد") +
                      (string.IsNullOrWhiteSpace(cmd.Comment) ? "" : $" — {cmd.Comment!.Trim()}");
        AddHistory(order, from, VisOrderStatus.Invoiced, actor, comment);
        await _db.SaveChangesAsync();
        await SafeBroadcastAsync(order);

        await NotifyOrderEventAsync(order, VisOrderEvent.Sold, actor, $"فروش {sale.Number}");

        return await OperationResultAsync(actor, id);
    }

    /// <summary>
    /// پورسانت ویزیتور یک سفارش قطعی‌شده: نرخ کالا/خدمت همان ویزیتور ثبت‌کننده (مدیر فروش در تعریف ویزیتور)،
    /// مبنا مبلغ سطرها بدون ارزش افزوده. کاملاً مستقل از معرف و ERP.
    /// </summary>
    private async Task AccrueVisitorCommissionAsync(VisOrder order, int saleId, string user)
    {
        if (order.CreatedByUserId <= 0 || _db.ActiveCompanyId is not > 0) return;
        var companyId = _db.ActiveCompanyId.Value;
        var rates = await _db.ShopVisitorDiscounts.AsNoTracking()
            .FirstOrDefaultAsync(x => x.CompanyId == companyId && x.UserId == order.CreatedByUserId);
        if (rates is null) return;

        var productIds = order.Lines.Select(l => l.ProductId).Distinct().ToList();
        var serviceIds = (await _db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.Id) && p.IsService)
            .Select(p => p.Id).ToListAsync()).ToHashSet();

        decimal goodsBase = 0m, serviceBase = 0m;
        foreach (var l in order.Lines)
        {
            // مبلغ سطر پس از تخفیف و بدون ارزش افزوده (سفارش ویزیتور ارزش افزوده ندارد)
            var net = Math.Max(0m, l.Quantity * l.UnitPrice - l.DiscountAmount);
            if (serviceIds.Contains(l.ProductId)) serviceBase += net;
            else goodsBase += net;
        }

        await ShopCommissionLedger.AccrueVisitorAsync(_db, saleId, order.Number, order.Date, order.CreatedByUserId,
            goodsBase, serviceBase, rates.GoodsCommissionPercent, rates.ServiceCommissionPercent, user);
    }

    /// <summary>
    /// تصمیم مالی روی پیوست‌های سفارش (عکس چک‌ها و مدارک). این اقدام دادنی است:
    /// <list type="bullet">
    /// <item>تأیید — مدارک تأیید می‌شوند و سفارش برای «تأیید مالی نهایی» آماده است.</item>
    /// <item>رد — دلیل الزامی است و در گردش سفارش ثبت می‌شود؛ اگر RejectOrder روشن باشد،
    /// سفارش به «برگشت برای اصلاح» برمی‌گردد تا ویزیتور مدرک را اصلاح کند.</item>
    /// </list>
    /// </summary>
    public async Task<VisOrderDto> FinanceDecideAsync(VisActor actor, int id, VisFinanceDecision decision)
    {
        if (!actor.CanFinance && !actor.CanApprove)
            throw new InvalidOperationException("شما مجوز بررسی مالی مدرک سفارش را ندارید.");
        if (decision is null) throw new InvalidOperationException("تصمیم مالی ارسال نشده است.");
        if (!decision.Approved && string.IsNullOrWhiteSpace(decision.Comment))
            throw new InvalidOperationException("دلیل رد مدرک الزامی است؛ ویزیتور بر همان مبنا اصلاح می‌کند.");
        if (_attachments is null)
            throw new InvalidOperationException("سرویس پیوست در دسترس نیست؛ کارتابل مالی را بازخوانی کنید.");

        var order = await _db.VisOrders.Include(o => o.History).FirstOrDefaultAsync(o => o.Id == id)
                    ?? throw new InvalidOperationException("سفارش یافت نشد.");
        if (order.Status is VisOrderStatus.Canceled or VisOrderStatus.Rejected or VisOrderStatus.Invoiced or VisOrderStatus.Closed)
            throw new InvalidOperationException("این سفارش در وضعیتی نیست که بررسی مالی مدرک داشته باشد.");

        var attachments = decision.ChequeOnly
            ? await _attachments.PendingChequeAttachmentsAsync(order.Id)
            : await _db.AppAttachments
                .Where(a => a.Module == VisAttachmentService.ModuleName && a.RefId == order.Id)
                .OrderBy(a => a.Id).ToListAsync();
        if (decision.AttachmentIds is { Count: > 0 })
        {
            var picked = decision.AttachmentIds.ToHashSet();
            attachments = attachments.Where(a => picked.Contains(a.Id)).ToList();
        }
        if (attachments.Count == 0)
            throw new InvalidOperationException("مدرکی برای بررسی مالی ثبت نشده است؛ ابتدا عکس چک یا مدرک را بارگذاری کنید.");

        var at = DateTime.Now;
        foreach (var a in attachments)
            await _attachments.SetDecisionAsync(a, decision.Approved, decision.Comment, actor.UserName, at);

        order.FinanceAttachmentsApproved = decision.Approved;
        order.FinanceAttachmentDecidedAt = at;
        order.FinanceAttachmentDecidedBy = actor.UserName;
        order.FinanceAttachmentNote = decision.Approved ? null :
            (string.IsNullOrWhiteSpace(decision.Comment) ? null : decision.Comment.Trim());

        var from = order.Status;
        var count = Fa.Digits(attachments.Count);
        if (decision.Approved)
        {
            AddHistory(order, from, order.Status, actor,
                $"تأیید مالی مدارک ({count} فایل)" +
                (string.IsNullOrWhiteSpace(decision.Comment) ? "" : $" — {decision.Comment.Trim()}"));
        }
        else
        {
            var note = decision.Comment!.Trim();
            AddHistory(order, from, decision.RejectOrder ? VisOrderStatus.Returned : order.Status, actor,
                (decision.RejectOrder
                    ? $"رد مدارک مالی توسط مالی — سفارش برای اصلاح برگشت ({count} فایل): "
                    : $"رد مدارک مالی ({count} فایل): ") + note);
            if (decision.RejectOrder)
            {
                order.Status = VisOrderStatus.Returned;
                order.ReturnCount += 1;
                order.DecidedAt = at;
                order.DecidedBy = actor.UserName;
                order.DecisionNote = note.Length <= 500 ? note : note[..500];
                // مدرک ردشده با اصلاح بعدی جایگزین می‌شود؛ تصمیم مالی قبلی پاک می‌شود.
                foreach (var a in attachments)
                {
                    a.FinancialStatus = VisAttachmentFinancialStatus.Pending;
                    a.FinancialDecidedAt = null;
                    a.FinancialDecidedBy = null;
                    a.FinancialNote = null;
                }
            }
        }

        await _db.SaveChangesAsync();
        await SafeBroadcastAsync(order);

        if (decision.RejectOrder && !decision.Approved)
            await NotifyOrderEventAsync(order, VisOrderEvent.Returned, actor, "رد مدارک مالی");
        else
            await NotifyOrderEventAsync(order, VisOrderEvent.DocumentsDecided, actor,
                decision.Approved ? "تأیید مدارک مالی" : "رد مدرک مالی");

        return await OperationResultAsync(actor, id);
    }

    private static string PayTitle(PaymentMethod m) => m switch
    {
        PaymentMethod.Cash => "نقدی",
        PaymentMethod.Credit => "نسیه",
        PaymentMethod.Cheque => "چک",
        PaymentMethod.Installment => "اقساطی",
        PaymentMethod.Mixed => "ترکیبی",
        _ => "—"
    };

    public async Task<VisOrderDto> CreateInvoiceDraftAsync(VisActor actor, int id)
    {
        if (!actor.CanFinance && !actor.CanApprove)
            throw new InvalidOperationException("شما مجوز اقدام مالی روی سفارش را ندارید.");

        var order = await _db.VisOrders.Include(o => o.Lines).Include(o => o.History)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new InvalidOperationException("سفارش یافت نشد.");
        if (order.Status is not (VisOrderStatus.Approved or VisOrderStatus.Invoiced))
            throw new InvalidOperationException("فقط سفارش تأییدشده قابل تبدیل به فاکتور است.");

        if (order.InvoiceId is > 0)
            return await OperationResultAsync(actor, id);   // پیش‌نویس قبلاً ساخته شده است

        await BuildInvoiceDraftAsync(actor, order);
        await _db.SaveChangesAsync();
        await NotifyOrderEventAsync(order, VisOrderEvent.InvoiceDraftCreated, actor);
        await SafeBroadcastAsync(order);

        return await OperationResultAsync(actor, id);
    }

    /// <summary>ساخت پیش‌نویس فاکتور فروش از سفارش — بدون قطعی‌سازی (اثر انبار/حسابداری ندارد).</summary>
    private async Task BuildInvoiceDraftAsync(VisActor actor, VisOrder order)
    {
        if (order.Lines.Count == 0) throw new InvalidOperationException("سفارش سطر کالا ندارد.");

        var lines = new List<FacInvoiceLine>();
        foreach (var l in order.Lines)
        {
            FacInvoiceLine line;
            try
            {
                // قیمت، نرخ مالیات و کد مالیاتی پیش‌فرض از قواعد ماژول فاکتور
                line = await _invoicing.BuildLineAsync(l.ProductId, InvoiceKind.Sale, order.WarehouseId);
            }
            catch
            {
                line = new FacInvoiceLine { ProductId = l.ProductId, VatRate = 0 };
            }

            line.ProductId = l.ProductId;
            line.Quantity = l.Quantity;
            line.UnitPrice = l.UnitPrice;          // قیمت توافق‌شدهٔ ویزیتور ملاک است
            line.DiscountPercent = l.DiscountPercent;
            line.Discount = 0;                      // از درصد محاسبه می‌شود
            line.Description = l.Note;
            lines.Add(line);
        }

        var invoice = new FacInvoice
        {
            Kind = InvoiceKind.Sale,
            WarehouseId = order.WarehouseId,
            PartyId = order.PartyId,
            Date = DateTime.Now.Date,
            // پیش‌نویس فاکتور فقط دو حالت تسویه دارد؛ هر روشی که باقی‌مانده دارد (چک/اقساط/ترکیبی/نسیه)
            // «اعتباری» است و نقدی صرفاً «نقدی». جزئیات واقعی در سند فروشگاه ثبت می‌شود.
            Settlement = order.PaymentMethod == PaymentMethod.Cash && order.PaymentCreditRemainder <= PaymentMix.Tolerance / 2
                ? SettlementType.Cash
                : SettlementType.Credit,
            Description = $"سفارش ویزیتور {order.Number} — {order.PartyName}",
            Lines = lines
        };

        var saved = await _invoicing.SaveInvoiceAsync(invoice, actor.UserName);

        order.InvoiceId = saved.Id;
        order.InvoiceNumber = saved.Number.ToString();
        order.History.Add(new VisOrderHistory
        {
            OrderId = order.Id,
            FromStatus = order.Status,
            ToStatus = order.Status,
            UserId = actor.UserId,
            UserName = actor.UserName,
            At = DateTime.Now,
            Comment = $"پیش‌نویس فاکتور شمارهٔ {saved.Number} ساخته شد"
        });
        await _db.SaveChangesAsync();
    }

    public async Task<VisOrderDto> SyncInvoiceStateAsync(VisActor actor, int id)
    {
        var order = await _db.VisOrders.Include(o => o.History).FirstOrDefaultAsync(o => o.Id == id)
                    ?? throw new InvalidOperationException("سفارش یافت نشد.");
        if (order.InvoiceId is not > 0) return await OperationResultAsync(actor, id);

        var invoice = await _db.FacInvoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == order.InvoiceId);
        if (invoice is null) return await OperationResultAsync(actor, id);

        var from = order.Status;
        if (invoice.Status == InvoiceStatus.Confirmed && order.Status != VisOrderStatus.Invoiced)
        {
            order.Status = VisOrderStatus.Invoiced;
            AddHistory(order, from, VisOrderStatus.Invoiced, actor,
                $"فاکتور {invoice.Number} قطعی شد — سند انبار و حسابداری صادر شد");
            await _db.SaveChangesAsync();
            await NotifyOrderEventAsync(order, VisOrderEvent.InvoiceStateChanged, actor,
                $"فاکتور {invoice.Number} قطعی شد");
            await SafeBroadcastAsync(order);
        }
        else if (invoice.Status == InvoiceStatus.Cancelled && order.Status != VisOrderStatus.Canceled)
        {
            order.Status = VisOrderStatus.Canceled;
            AddHistory(order, from, VisOrderStatus.Canceled, actor, $"فاکتور {invoice.Number} ابطال شد");
            await _db.SaveChangesAsync();
            await NotifyOrderEventAsync(order, VisOrderEvent.InvoiceStateChanged, actor,
                $"فاکتور {invoice.Number} ابطال شد");
            await SafeBroadcastAsync(order);
        }

        return await OperationResultAsync(actor, id);
    }

    // ==================================================================
    //  صف‌ها و آمار
    // ==================================================================

    public async Task<List<VisApprovalItem>> ApprovalsQueueAsync(VisActor actor, int take = 100)
    {
        if (!actor.CanApprove) return new List<VisApprovalItem>();

        var orders = await _db.VisOrders.Include(o => o.Lines).AsNoTracking()
            .Where(o => o.Status == VisOrderStatus.Submitted)
            // جدیدترین ارسال‌ها ابتدا؛ قبل از Take مرتب شود تا ۱۰۰ سفارش آخر دیده شوند.
            .OrderByDescending(o => o.SubmittedAt ?? o.CreatedAt)
            .ThenByDescending(o => o.Id)
            .Take(Math.Clamp(take, 1, 200))
            .ToListAsync();

        var productIds = orders.SelectMany(o => o.Lines).Select(l => l.ProductId).Distinct().ToList();
        var warehouseIds = orders.Select(o => o.WarehouseId).Distinct().ToList();
        var stocks = await _db.Stocks.AsNoTracking()
            .Where(s => productIds.Contains(s.ProductId) && warehouseIds.Contains(s.WarehouseId))
            .Select(s => new { s.WarehouseId, s.ProductId, s.Quantity })
            .ToListAsync();

        var links = await _db.VisCustomerLinks.AsNoTracking()
            .Where(l => l.ReferrerId == (actor.ReferrerId ?? 0) || l.CreditLimit != null)
            .Select(l => new { l.PartyId, l.CreditLimit })
            .ToListAsync();

        var result = new List<VisApprovalItem>();
        foreach (var o in orders)
        {
            var item = new VisApprovalItem { Order = ToDto(o) };

            foreach (var l in o.Lines)
            {
                var available = stocks
                    .Where(s => s.WarehouseId == o.WarehouseId && s.ProductId == l.ProductId)
                    .Select(s => s.Quantity).FirstOrDefault();
                if (available < l.Quantity)
                    item.StockWarnings.Add(new VisStockWarning
                    {
                        ProductId = l.ProductId,
                        ProductName = l.ProductName,
                        Required = l.Quantity,
                        Available = available
                    });
            }

            var limit = links.Where(x => x.PartyId == o.PartyId).Select(x => x.CreditLimit).FirstOrDefault();
            if (limit is > 0)
            {
                item.CreditLimit = limit;
                item.CustomerBalance = 0;   // مانده واقعی در صفحهٔ طرف حساب؛ اینجا فقط سقف نمایش داده می‌شود
            }

            result.Add(item);
        }

        return result;
    }

    /// <summary>
    /// گزارش تجمیع درخواست‌های ویزیتوری در یک بازهٔ زمانی — سه نمای هم‌زمان:
    /// «بر اساس کالا» (با موجودی و کسری)، «به تفکیک ویزیتور» و «به تفکیک مشتری».
    /// <para>
    /// قواعد: هر کالا فقط یک سطر؛ جمع مقدار و مبلغ سفارش؛ موجودی «کل شرکت» (جمع همهٔ
    /// انبارها)؛ کسری = سفارش − موجودی و تنها وقتی مثبت شود مقدار می‌گیرد. کالاهای
    /// خدماتی موجودی ندارند و ستون کسری‌شان «—» است.
    /// </para>
    /// <para>
    /// جمع‌ها در حافظه محاسبه می‌شوند (نه در SQL) چون SQLite روی ستون‌های decimal
    /// عملگر SUM را پشتیبانی نمی‌کند و نتیجه در SQL Server هم یکسان می‌ماند.
    /// </para>
    /// </summary>
    public async Task<VisRequestsReportDto> RequestsReportAsync(VisActor actor, DateTime from, DateTime to,
        bool includeCanceled = false)
    {
        var start = from.Date;
        var end = to.Date;
        if (end < start) (start, end) = (end, start);
        var endExclusive = end.AddDays(1);

        if (actor.CompanyId is not > 0) throw new InvalidOperationException("شرکت فعال انتخاب نشده است.");
        var query = _db.VisOrders.AsNoTracking()
            .Where(o => o.CompanyId == actor.CompanyId && o.Date >= start && o.Date < endExclusive);

        if (!includeCanceled)
            query = query.Where(o => o.Status != VisOrderStatus.Canceled && o.Status != VisOrderStatus.Rejected);

        // فقط نقش فعال مدیر فروش گزارش تمام سفارش‌های شرکت را می‌بیند.
        if (!actor.IsSalesManager)
        {
            query = query.Where(o => actor.UserId > 0 && o.CreatedByUserId == actor.UserId);
        }

        var orders = await query
            .Select(o => new ReportOrderRow(
                o.Id,
                o.CreatedByUserId,
                o.CreatedByName,
                o.PartyId,
                o.PartyName,
                o.TotalNet,
                o.TotalDiscount,
                o.Lines.Select(l => new ReportLineRow(
                    l.ProductId, l.ProductCode, l.ProductName, l.Unit, l.Quantity, l.LineTotal)).ToList()))
            .ToListAsync();

        // ---------- تجمیع بر اساس کالا ----------
        var map = new Dictionary<int, VisRequestsReportRow>();
        var orderSets = new Dictionary<int, HashSet<int>>();

        // ---------- تجمیع بر اساس ویزیتور و مشتری ----------
        var refMap = new Dictionary<int, VisRequestsGroupRow>();
        var cusMap = new Dictionary<int, VisRequestsGroupRow>();
        var refProducts = new Dictionary<int, HashSet<int>>();
        var cusProducts = new Dictionary<int, HashSet<int>>();
        var refQtyByProduct = new Dictionary<int, Dictionary<int, decimal>>();
        var cusQtyByProduct = new Dictionary<int, Dictionary<int, decimal>>();

        foreach (var o in orders)
        {
            foreach (var l in o.Lines)
            {
                if (l.ProductId <= 0) continue;

                if (!map.TryGetValue(l.ProductId, out var row))
                {
                    row = new VisRequestsReportRow
                    {
                        ProductId = l.ProductId,
                        ProductCode = l.ProductCode,
                        ProductName = l.ProductName,
                        Unit = l.Unit
                    };
                    map[l.ProductId] = row;
                    orderSets[l.ProductId] = new HashSet<int>();
                }
                else
                {
                    // snapshot قدیمی ممکن است ناقص باشد؛ اولین مقدار غیرخالی نگه داشته می‌شود.
                    if (string.IsNullOrWhiteSpace(row.ProductName) && !string.IsNullOrWhiteSpace(l.ProductName))
                        row.ProductName = l.ProductName;
                    if (string.IsNullOrWhiteSpace(row.ProductCode) && !string.IsNullOrWhiteSpace(l.ProductCode))
                        row.ProductCode = l.ProductCode;
                    if (string.IsNullOrWhiteSpace(row.Unit) && !string.IsNullOrWhiteSpace(l.Unit))
                        row.Unit = l.Unit;
                }

                row.OrderedQty += l.Quantity;
                row.Amount += l.LineTotal;
                orderSets[l.ProductId].Add(o.Id);
            }

            var orderQty = o.Lines.Where(l => l.ProductId > 0).Sum(l => l.Quantity);
            var lineCount = o.Lines.Count(l => l.ProductId > 0);

            var visitorName = !string.IsNullOrWhiteSpace(o.CreatedByName) ? o.CreatedByName
                : o.CreatedByUserId > 0 ? $"ویزیتور #{o.CreatedByUserId}" : "ثبت‌کننده نامشخص";
            AccumulateGroup(refMap, refProducts, refQtyByProduct, o.CreatedByUserId,
                visitorName, o, orderQty, lineCount, includeUnknown: true);

            AccumulateGroup(cusMap, cusProducts, cusQtyByProduct, o.PartyId,
                string.IsNullOrWhiteSpace(o.PartyName) ? $"مشتری #{o.PartyId}" : o.PartyName,
                o, orderQty, lineCount);
        }

        var productIds = map.Keys.ToList();

        if (productIds.Count > 0)
        {
            // موجودی کل شرکت برای این کالاها (فیلتر شرکت به‌صورت خودکار اعمال می‌شود).
            var stocks = await _db.Stocks.AsNoTracking()
                .Where(s => productIds.Contains(s.ProductId))
                .Select(s => new { s.ProductId, s.Quantity })
                .ToListAsync();
            var stockByProduct = new Dictionary<int, decimal>();
            foreach (var s in stocks)
                stockByProduct[s.ProductId] = stockByProduct.GetValueOrDefault(s.ProductId) + s.Quantity;

            var serviceIds = (await _db.Products.AsNoTracking()
                    .Where(p => productIds.Contains(p.Id) && p.IsService)
                    .Select(p => p.Id)
                    .ToListAsync())
                .ToHashSet();

            // تکمیل نام/کد کالاهایی که در سطر قدیمی خالی مانده‌اند.
            var missingNames = map.Values
                .Where(r => string.IsNullOrWhiteSpace(r.ProductName) || string.IsNullOrWhiteSpace(r.ProductCode))
                .Select(r => r.ProductId)
                .ToList();
            if (missingNames.Count > 0)
            {
                var infos = await _db.Products.AsNoTracking()
                    .Where(p => missingNames.Contains(p.Id))
                    .Select(p => new { p.Id, p.Name, p.Code })
                    .ToListAsync();
                foreach (var info in infos)
                {
                    var row = map[info.Id];
                    if (string.IsNullOrWhiteSpace(row.ProductName)) row.ProductName = info.Name;
                    if (string.IsNullOrWhiteSpace(row.ProductCode)) row.ProductCode = info.Code;
                }
            }

            foreach (var row in map.Values)
            {
                row.OrderCount = orderSets[row.ProductId].Count;
                row.IsService = serviceIds.Contains(row.ProductId);
                row.StockQty = stockByProduct.GetValueOrDefault(row.ProductId);
                var shortage = row.OrderedQty - row.StockQty;
                row.ShortageQty = !row.IsService && shortage > 0 ? shortage : 0;
            }
        }

        // سهم هر ویزیتور/مشتری از کسری: به نسبت مقدار سفارش همان کالا در آن گروه.
        // (کسری در سطح «کالا و شرکت» تعریف می‌شود؛ این تقسیم فقط برای ردیف‌بندی مدیریتی است.)
        ApplyGroupShortage(refMap, refQtyByProduct, map);
        ApplyGroupShortage(cusMap, cusQtyByProduct, map);

        var rows = map.Values
            .OrderByDescending(r => r.HasShortage)
            .ThenByDescending(r => r.ShortageQty)
            .ThenByDescending(r => r.OrderedQty)
            .ThenBy(r => r.ProductName)
            .ToList();

        var referrerRows = refMap.Values
            .OrderByDescending(g => g.TotalAmount)
            .ThenByDescending(g => g.TotalQty)
            .ToList();

        var customerRows = cusMap.Values
            .OrderByDescending(g => g.TotalAmount)
            .ThenByDescending(g => g.TotalQty)
            .ToList();

        return new VisRequestsReportDto
        {
            From = start,
            To = end,
            OrderCount = orders.Count,
            Rows = rows,
            ReferrerRows = referrerRows,
            CustomerRows = customerRows,
            TotalOrderedQty = rows.Sum(r => r.OrderedQty),
            TotalAmount = rows.Sum(r => r.Amount),
            TotalDiscount = orders.Sum(o => o.TotalDiscount),
            TotalShortageQty = rows.Where(r => r.HasShortage).Sum(r => r.ShortageQty),
            ShortageRowCount = rows.Count(r => r.HasShortage),
            IncludesCanceled = includeCanceled,
            ScopedToMe = !actor.IsSalesManager,
            GeneratedAt = DateTime.Now
        };
    }

    /// <summary>سطر خام گزارش: سرسفارش + خطوط (بدون موجودی؛ محاسبه در حافظه).</summary>
    private sealed record ReportLineRow(int ProductId, string ProductCode, string ProductName,
        string? Unit, decimal Quantity, decimal LineTotal);

    private sealed record ReportOrderRow(int Id, int CreatedByUserId, string CreatedByName, int PartyId,
        string PartyName, decimal TotalNet, decimal TotalDiscount, List<ReportLineRow> Lines);

    /// <summary>افزودن یک سفارش به تجمیع «ویزیتور» یا «مشتری».</summary>
    private static void AccumulateGroup(
        Dictionary<int, VisRequestsGroupRow> map,
        Dictionary<int, HashSet<int>> productSets,
        Dictionary<int, Dictionary<int, decimal>> qtyByProduct,
        int id, string title, ReportOrderRow order, decimal orderQty, int lineCount, bool includeUnknown = false)
    {
        if (id < 0 || (id == 0 && !includeUnknown)) return;

        if (!map.TryGetValue(id, out var group))
        {
            group = new VisRequestsGroupRow { Id = id, Title = title };
            map[id] = group;
            productSets[id] = new HashSet<int>();
            qtyByProduct[id] = new Dictionary<int, decimal>();
        }
        else if (!string.IsNullOrWhiteSpace(title)
                 && (string.IsNullOrWhiteSpace(group.Title)
                     || group.Title.StartsWith("ویزیتور #", StringComparison.Ordinal)
                     || group.Title.StartsWith("مشتری #", StringComparison.Ordinal)))
        {
            // نام واقعی جای نام موقت «ویزیتور #۱۲» را می‌گیرد.
            group.Title = title;
        }

        group.OrderCount += 1;
        group.LineCount += lineCount;
        group.TotalQty += orderQty;
        group.TotalAmount += order.TotalNet;
        group.TotalDiscount += order.TotalDiscount;

        foreach (var l in order.Lines)
        {
            if (l.ProductId <= 0) continue;
            productSets[id].Add(l.ProductId);
            var perProduct = qtyByProduct[id];
            perProduct[l.ProductId] = perProduct.GetValueOrDefault(l.ProductId) + l.Quantity;
        }
    }

    /// <summary>تقسیم کسری کالاها بین گروه‌ها به نسبت مقدار سفارش همان کالا در گروه.</summary>
    private static void ApplyGroupShortage(
        Dictionary<int, VisRequestsGroupRow> groups,
        Dictionary<int, Dictionary<int, decimal>> qtyByProduct,
        Dictionary<int, VisRequestsReportRow> productRows)
    {
        foreach (var group in groups.Values)
        {
            group.ProductCount = qtyByProduct.TryGetValue(group.Id, out var perProduct) ? perProduct.Count : 0;

            if (!qtyByProduct.TryGetValue(group.Id, out var qty)) { group.ShortageQty = 0; continue; }

            decimal share = 0;
            foreach (var (productId, groupQty) in qty)
            {
                if (!productRows.TryGetValue(productId, out var p) || !p.HasShortage || p.OrderedQty <= 0) continue;
                share += p.ShortageQty * (groupQty / p.OrderedQty);
            }
            group.ShortageQty = Math.Round(share, 3);
        }
    }

    public async Task<List<VisOrderDto>> FinanceQueueAsync(VisActor actor, int take = 200)
    {
        if (!actor.CanFinance && !actor.CanApprove) return new List<VisOrderDto>();

        var list = await _db.VisOrders.Include(o => o.Lines).AsNoTracking()
            .Where(o => o.Status == VisOrderStatus.Approved || o.Status == VisOrderStatus.Invoiced)
            .OrderByDescending(o => o.DecidedAt ?? o.CreatedAt)
            .Take(Math.Clamp(take, 1, 500))
            .ToListAsync();

        var dtos = list.Select(ToDto).ToList();

        // کسری موجودی برای سفارش‌های تأییدشده — مالی پیش از ثبت فروش می‌بیند که چه چیزی کم است.
        var pending = dtos.Where(d => d.Status == VisOrderStatus.Approved).ToList();
        if (pending.Count > 0)
        {
            var allProducts = pending.SelectMany(d => d.Lines).Select(l => l.ProductId).Distinct().ToList();
            var stocks = await _db.Stocks.AsNoTracking()
                .Where(s => allProducts.Contains(s.ProductId))
                .Select(s => new { s.WarehouseId, s.ProductId, s.Quantity })
                .ToListAsync();
            var serviceIds = await _db.Products.AsNoTracking()
                .Where(p => allProducts.Contains(p.Id) && p.IsService)
                .Select(p => p.Id).ToListAsync();

            foreach (var d in pending)
            {
                foreach (var l in d.Lines)
                {
                    if (serviceIds.Contains(l.ProductId)) continue;   // خدمات موجودی ندارند
                    var available = stocks.Where(s => s.WarehouseId == d.WarehouseId && s.ProductId == l.ProductId)
                                          .Select(s => s.Quantity).FirstOrDefault();
                    if (available < l.Quantity)
                        d.StockWarnings.Add(new VisStockWarning
                        {
                            ProductId = l.ProductId,
                            ProductName = l.ProductName,
                            Required = l.Quantity,
                            Available = available
                        });
                }
            }
        }

        await FillSaleNumbersAsync(dtos);
        // عکس چک‌ها برای کارتابل مالی — همان کوئری مشترک پیوست‌ها (بدون N+1).
        await FillAttachmentsAsync(dtos);
        return dtos;
    }

    /// <summary>
    /// شمارهٔ سند فروش فروشگاه را روی سفارش‌های «فروش‌شده» می‌نشاند.
    /// فقط وقتی معتبر است که شناسه به یک «سند فروش» واقعی اشاره کند و شماره هم همان باشد؛
    /// در غیر این صورت مقادیر جاماندهٔ گردش قدیمی (فاکتور ماژول فاکتور) پاک می‌شوند.
    /// </summary>
    private async Task FillSaleNumbersAsync(List<VisOrderDto> dtos)
    {
        var targets = dtos.Where(d => d.Status == VisOrderStatus.Invoiced && d.InvoiceId is > 0).ToList();
        if (targets.Count == 0) return;

        var ids = targets.Select(d => d.InvoiceId!.Value).Distinct().ToList();
        var sales = await _db.Transactions.AsNoTracking()
            .Where(t => ids.Contains(t.Id) && t.Type == TransactionType.Sale)
            .Select(t => new { t.Id, t.Number })
            .ToListAsync();

        foreach (var d in targets)
        {
            var sale = sales.FirstOrDefault(t => t.Id == d.InvoiceId);
            var matches = sale is not null &&
                          (string.IsNullOrWhiteSpace(d.InvoiceNumber) || d.InvoiceNumber == sale.Number);
            if (!matches)
            {
                d.InvoiceId = null;
                d.InvoiceNumber = null;
                d.InvoiceStatus = null;
                continue;
            }
            d.InvoiceNumber = sale!.Number;
            d.InvoiceStatus = null;
        }
    }

    public async Task<VisQueueStats> StatsAsync(VisActor actor, bool mine = false)
    {
        var q = ScopedQuery(actor).AsNoTracking();
        if (mine) q = q.Where(o => o.CreatedByUserId == actor.UserId && actor.UserId > 0);

        var stats = new VisQueueStats
        {
            Draft = await q.CountAsync(o => o.Status == VisOrderStatus.Draft),
            Submitted = await q.CountAsync(o => o.Status == VisOrderStatus.Submitted),
            Approved = await q.CountAsync(o => o.Status == VisOrderStatus.Approved),
            Returned = await q.CountAsync(o => o.Status == VisOrderStatus.Returned),
            Invoiced = await q.CountAsync(o => o.Status == VisOrderStatus.Invoiced),
            Rejected = await q.CountAsync(o => o.Status == VisOrderStatus.Rejected),
            Canceled = await q.CountAsync(o => o.Status == VisOrderStatus.Canceled),
            // توجه: SQLite عملگر Sum روی decimal را پشتیبانی نمی‌کند؛ جمع در حافظه انجام می‌شود
            // (تعداد ردیف‌های این جمع کوچک است: سفارش‌های تأییدشده/فاکتورشدهٔ شرکت).
            ApprovedAmount = (await q.Where(o => o.Status == VisOrderStatus.Approved
                                                 || o.Status == VisOrderStatus.Invoiced)
                .Select(o => o.TotalNet).ToListAsync()).Sum(),
            InvoicedAmount = (await q.Where(o => o.Status == VisOrderStatus.Invoiced)
                .Select(o => o.TotalNet).ToListAsync()).Sum()
        };

        // Commission is a separate referrer setting, never the visitor discount cap.
        if (actor.ReferrerId is > 0)
        {
            var pct = await _db.Referrers.IgnoreQueryFilters().Where(r => r.Id == actor.ReferrerId)
                .Select(r => r.GoodsCommissionPercent).FirstOrDefaultAsync();
            if (pct > 0) stats.CommissionEstimate = Math.Round(stats.InvoicedAmount * pct / 100m, 0);
        }

        return stats;
    }

    // ==================================================================
    //  دادهٔ کمکی فرم (بدون وابستگی به کنترلرهای «فقط اپراتور»)
    // ==================================================================

    public async Task<List<VisCustomerLite>> CustomersAsync(VisActor actor, string? search, int take = 50)
    {
        // فقط «مشتری» — تأمین‌کنندگان هرگز نباید در فهرست مشتری ویزیتور/مدیر فروش ظاهر شوند.
        // فیلتر شرکت صریح اعمال می‌شود (و رکوردهای بدون شرکت هم دیده می‌شوند) تا فیلتر سراسری
        // نتواند کل فهرست را خالی کند.
        var q = _db.Parties.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.IsActive && p.Type == PartyType.Customer);

        if (actor.CompanyId is > 0)
        {
            var cid = actor.CompanyId.Value;
            q = q.Where(p => p.CompanyId == null || p.CompanyId == cid);
        }

        // محدودهٔ مشتری = محدودهٔ **شرکت** کاربر.
        // قبلاً فقط «پروندهٔ خودِ ویزیتور» دیده می‌شد؛ نتیجه: ویزیتوری که پرونده‌اش خالی بود
        // (یا مشتری‌ها به ویزیتور دیگری/به هیچ‌کس تخصیص داشتند) پیام «مشتری‌ای در پروندهٔ شما نیست»
        // می‌گرفت و نمی‌توانست سفارش ثبت کند. حالا همهٔ مشتریان فعال شرکت دیده می‌شوند و
        // مشتریان پروندهٔ خودِ ویزیتور اول فهرست می‌آیند (IsMine) تا تفکیک پورسانت روشن بماند.

        if (!string.IsNullOrWhiteSpace(search))
        {
            // همان قاعدهٔ جستجوی مشتری در بقیهٔ سامانه فروشگاهی: نام، موبایل، تلفن
            // ثابت + همسانسازی ارقام فارسی/عربی، صفر آغازین و پیششمارهٔ کشور.
            q = q.MatchingPhone(search.Trim());
        }

        var myRef = actor.ReferrerId ?? 0;
        var myLinked = myRef > 0
            ? await _db.VisCustomerLinks.AsNoTracking()
                .Where(l => l.ReferrerId == myRef && l.IsActive)
                .Select(l => l.PartyId).ToListAsync()
            : new List<int>();

        var rows = await q
            .OrderBy(p => p.Name)
            .Take(Math.Clamp(take, 1, 200))
            .Select(p => new VisCustomerLite
            {
                Id = p.Id,
                Name = p.Name,
                Phone = p.Phone,
                Mobile = p.Mobile,
                Address = p.Address,
                ReferrerName = null,
                OwnedByMe = myRef > 0 && p.ReferrerId == myRef,
                OwnerRefId = p.ReferrerId
            })
            .ToListAsync();

        // نام معرف مشتری برای نمایش جداگانه از کاربر ثبت‌کنندهٔ سفارش
        var refIds = rows.Where(r => r.OwnerRefId is > 0).Select(r => r.OwnerRefId!.Value).Distinct().ToList();
        var refNames = refIds.Count == 0
            ? new Dictionary<int, string>()
            : await _db.Referrers.IgnoreQueryFilters().AsNoTracking()
                .Where(r => refIds.Contains(r.Id))
                .ToDictionaryAsync(r => r.Id, r => r.Name);
        foreach (var r in rows)
        {
            if (!r.OwnedByMe && myLinked.Contains(r.Id)) r.OwnedByMe = true;
            if (r.OwnerRefId is > 0 && refNames.TryGetValue(r.OwnerRefId.Value, out var nm)) r.ReferrerName = nm;
        }

        return rows
            .OrderByDescending(r => r.OwnedByMe)
            .ThenBy(r => r.Name, StringComparer.CurrentCulture)
            .Take(Math.Clamp(take, 1, 200))
            .ToList();
    }

    public async Task<VisCustomerLite> CreateCustomerAsync(VisActor actor, string name, string? phone,
        string? mobile, string? address)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length < 2)
            throw new InvalidOperationException("نام مشتری را وارد کنید.");
        if (actor.ReferrerId is not > 0 && !actor.CanApprove)
            throw new InvalidOperationException("حساب شما به ویزیتور متصل نیست؛ برای ثبت مشتری جدید با مدیر تماس بگیرید.");

        var party = new PartyEntity
        {
            Type = PartyType.Customer,
            Name = name.Trim(),
            Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim(),
            Mobile = string.IsNullOrWhiteSpace(mobile) ? null : mobile.Trim(),
            Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim(),
            ReferrerId = actor.ReferrerId,
            IsActive = true,
            // «چه ویزیتوری این مشتری را ثبت کرد» — همان رکورد تعریف مشتری، با سابقهٔ ثبت‌کننده
            RegisteredByUserId = actor.UserId > 0 ? actor.UserId : null,
            RegisteredByName = string.IsNullOrWhiteSpace(actor.UserName) ? null : actor.UserName.Trim(),
            RegisteredByReferrerId = actor.ReferrerId,
            RegisteredAt = DateTime.Now,
            // مشتری جدید در شرکتِ همان ویزیتور ثبت می‌شود تا در فهرست خودش بماند
            CompanyId = actor.CompanyId
        };
        _db.Parties.Add(party);
        await _db.SaveChangesAsync();

        if (actor.ReferrerId is > 0)
        {
            _db.VisCustomerLinks.Add(new VisCustomerLink
            {
                ReferrerId = actor.ReferrerId.Value,
                PartyId = party.Id,
                IsActive = true
            });
            await _db.SaveChangesAsync();

            // اطلاع به مدیر فروش (تخصیص مشتری جدید ثبت‌شده توسط ویزیتور)
            var managers = await UsersWithPermissionAsync("Approve");
            await SafeNotifyManyAsync(managers, null,
                "مشتری جدید توسط ویزیتور ثبت شد",
                $"{actor.ReferrerName} مشتری «{party.Name}» را به پروندهٔ خود افزود.", "#6d28d9", "/parties");
        }

        return new VisCustomerLite
        {
            Id = party.Id,
            Name = party.Name,
            Phone = party.Phone,
            Mobile = party.Mobile,
            Address = party.Address
        };
    }

    public async Task<VisProductPage> ProductsAsync(VisActor actor, int? warehouseId, string? search,
        int page = 1, int take = 50, string? category = null, bool onlyInStock = false,
        string? sort = null, bool includeCategories = false)
    {
        // کالاهای شرکتِ همان ویزیتور/مدیر + کالاهای بدون شرکت (میراثی).
        var q = _db.Products.IgnoreQueryFilters().AsNoTracking().Where(p => p.IsActive);

        if (actor.CompanyId is > 0)
        {
            var cid = actor.CompanyId.Value;
            q = q.Where(p => p.CompanyId == null || p.CompanyId == cid);
        }

        // کالای دارای «انبار اختصاصی» فقط در همان انبار قابل ثبت است (هم‌قاعده با ماژول فروش)؛
        // پس در فهرست کالاهای این انبار هم نباید پیشنهاد شود تا سفارشِ غیرقابل‌فروش ساخته نشود.
        if (warehouseId is > 0)
            q = q.Where(p => p.WarehouseId == null || p.WarehouseId == warehouseId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLowerInvariant();
            q = q.Where(p => p.Name.ToLower().Contains(s) || p.Code.ToLower().Contains(s)
                             || (p.Barcode != null && p.Barcode.ToLower().Contains(s))
                             || (p.Category != null && p.Category.ToLower().Contains(s)));
        }

        if (onlyInStock)
            q = warehouseId is > 0
                ? q.Where(p => p.IsService || _db.Stocks.Any(s => s.WarehouseId == warehouseId
                    && s.ProductId == p.Id && s.Quantity > 0))
                : q.Where(p => p.IsService);

        take = Math.Clamp(take, 1, 100);
        var allCount = await q.CountAsync();
        var categoryCounts = includeCategories
            ? await q.Where(p => p.Category != null && p.Category != "")
                .GroupBy(p => p.Category!)
                .Select(g => new { Name = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.Name, g => g.Count)
            : new Dictionary<string, int>();

        if (!string.IsNullOrEmpty(category)) q = q.Where(p => p.Category == category);
        var total = string.IsNullOrEmpty(category) ? allCount : await q.CountAsync();
        page = Math.Min(Math.Max(1, page), Math.Max(1, (int)Math.Ceiling(total / (double)take)));

        var tomorrow = DateTime.Today.AddDays(1);
        // Sort before paging; price must match the dated shop price shown on each card.
        var ordered = sort switch
        {
            "price-asc" => q.OrderBy(p => _db.ShopSalePrices
                .Where(h => h.ProductId == p.Id && h.EffectiveDate < tomorrow)
                .OrderByDescending(h => h.EffectiveDate).ThenByDescending(h => h.Id)
                .Select(h => (double?)h.Price).FirstOrDefault() ?? (double)p.SalePrice).ThenBy(p => p.Id),
            "price-desc" => q.OrderByDescending(p => _db.ShopSalePrices
                .Where(h => h.ProductId == p.Id && h.EffectiveDate < tomorrow)
                .OrderByDescending(h => h.EffectiveDate).ThenByDescending(h => h.Id)
                .Select(h => (double?)h.Price).FirstOrDefault() ?? (double)p.SalePrice).ThenBy(p => p.Id),
            "stock" => q.OrderByDescending(p => _db.Stocks
                .Where(s => s.WarehouseId == warehouseId && s.ProductId == p.Id)
                .Select(s => (double?)s.Quantity).FirstOrDefault() ?? 0d).ThenBy(p => p.Id),
            _ => q.OrderBy(p => p.Name).ThenBy(p => p.Id)
        };

        var list = await ordered.Skip(Paging.Offset(page, take)).Take(take)
            .Select(p => new VisProductLite
            {
                Id = p.Id,
                Code = p.Code,
                Name = p.Name,
                Unit = p.Unit,
                SalePrice = p.SalePrice,
                IsService = p.IsService,
                Category = p.Category,
                ImageUrl = p.ImageUrl
            })
            .ToListAsync();

        await PopulateProductDetailsAsync(list, warehouseId);
        return new VisProductPage
        {
            Items = list, TotalCount = total, AllCount = allCount,
            CategoryCounts = categoryCounts, Page = page, PageSize = take
        };
    }

    private async Task PopulateProductDetailsAsync(List<VisProductLite> list, int? warehouseId)
    {
        var effectivePrices = await ShopPricingService.ResolveAsync(_db, list.Select(p => p.Id), DateTime.Today);
        foreach (var product in list) if (effectivePrices.TryGetValue(product.Id, out var price)) product.SalePrice = price.Price;

        // نوع مقدار واحد هر کالا — همان قاعدهٔ فاکتور فروش: واحدِ «صحیح» اعشار نمی‌پذیرد
        if (list.Count > 0)
        {
            var rules = await UnitRulesAsync(list.Select(p => p.Id).ToList());
            foreach (var product in list)
                if (rules.TryGetValue(product.Id, out var rule)) product.AllowsFractionalQuantity = rule;
        }

        if (warehouseId is > 0 && list.Count > 0)
        {
            var ids = list.Select(p => p.Id).ToList();
            var stocks = await _db.Stocks.AsNoTracking()
                .Where(s => s.WarehouseId == warehouseId && ids.Contains(s.ProductId))
                .Select(s => new { s.ProductId, s.Quantity })
                .ToDictionaryAsync(s => s.ProductId, s => s.Quantity);
            foreach (var p in list)
                p.Stock = stocks.GetValueOrDefault(p.Id);
        }
    }

    /// <summary>
    /// قاعدهٔ «نوع مقدار» کالاها: از «واحدهای شمارش» همان شرکت (که با فیلتر خودکار شرکت
    /// خوانده می‌شود)، وگرنه پیش‌فرض واحدهای شناخته‌شده (<see cref="ShopQuantityRules"/>).
    /// null یعنی نوع مقدار واحد نامشخص است و باید تعیین شود.
    /// </summary>
    private async Task<Dictionary<int, bool?>> UnitRulesAsync(IReadOnlyCollection<int> productIds)
    {
        if (productIds.Count == 0) return new();
        var products = await _db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Unit, p.CompanyId, p.IsService }).ToListAsync();

        var names = products.Where(p => !p.IsService)
            .Select(p => (p.Unit ?? "").Trim()).Where(n => n.Length > 0).Distinct().ToList();
        var rules = new Dictionary<(int? CompanyId, string Name), bool?>();
        if (names.Count > 0)
            rules = (await _db.MeasureUnits.AsNoTracking().Where(u => names.Contains(u.Name))
                    .Select(u => new { u.CompanyId, u.Name, u.AllowsFractionalQuantity }).ToListAsync())
                .GroupBy(u => (u.CompanyId, u.Name))
                .ToDictionary(g => g.Key, g => g.Count() == 1 ? g.First().AllowsFractionalQuantity : null);

        var result = new Dictionary<int, bool?>();
        foreach (var p in products)
        {
            if (p.IsService) { result[p.Id] = true; continue; }
            var unit = (p.Unit ?? "").Trim();
            // واحدهای شناخته‌شده‌ای که در «واحدهای شمارش» ثبت نشده‌اند، پیش‌فرض seeder را می‌گیرند؛
            // نام ناشناختهٔ سفارشی نامشخص می‌ماند. هرگز از رکورد شرکت دیگر استفاده نمی‌شود.
            result[p.Id] = rules.TryGetValue((p.CompanyId, unit), out var rule)
                ? rule
                : ShopQuantityRules.DefaultAllowsFraction(unit);
        }
        return result;
    }

    public async Task<List<VisProductLite>> ProductPricesAsync(VisActor actor, List<int> productIds, int? warehouseId)
    {
        if (actor.CompanyId is not > 0) throw new InvalidOperationException("شرکت فعال انتخاب نشده است.");
        var ids = (productIds ?? new()).Where(id => id > 0).Distinct().ToList();
        if (ids.Count > 500) throw new InvalidOperationException("تعداد کالاهای سفارش بیش از حد مجاز است.");
        var products = await _db.Products.IgnoreQueryFilters().AsNoTracking()
            .Where(p => ids.Contains(p.Id) && (p.CompanyId == null || p.CompanyId == actor.CompanyId))
            .Select(p => new VisProductLite
            {
                Id = p.Id, Code = p.Code, Name = p.Name, Unit = p.Unit,
                SalePrice = p.SalePrice, IsService = p.IsService,
                Category = p.Category, ImageUrl = p.ImageUrl
            })
            .ToListAsync();
        await PopulateProductDetailsAsync(products, warehouseId);
        return products;
    }

    /// <summary>انبارهای فعالِ شرکتِ کاربر — ویزیتور فقط انبار کمپانی خودش را می‌بیند.</summary>
    public async Task<List<VisWarehouseLite>> WarehousesAsync(VisActor actor)
    {
        var q = _db.Warehouses.IgnoreQueryFilters().AsNoTracking().Where(w => w.IsActive);

        if (actor.CompanyId is > 0)
        {
            var cid = actor.CompanyId.Value;
            q = q.Where(w => w.CompanyId == null || w.CompanyId == cid);
        }

        // انبار پیش‌فرض شرکت اول می‌آید تا فرم ویزیتور با انباری باز شود که کالا دارد
        return await q.OrderByDescending(w => w.IsDefault).ThenBy(w => w.Name)
            .Select(w => new VisWarehouseLite { Id = w.Id, Name = w.Name })
            .ToListAsync();
    }

    // ==================================================================
    //  انقضای سفارش‌های بدون اقدام
    // ==================================================================

    public async Task<int> ExpireStaleAsync(int expireAfterDays = 7)
    {
        var threshold = DateTime.Now.AddDays(-Math.Clamp(expireAfterDays, 1, 90));
        var stale = await _db.VisOrders.Include(o => o.History)
            .Where(o => o.Status == VisOrderStatus.Submitted
                        && (o.ExpiresAt != null ? o.ExpiresAt < DateTime.Now : o.SubmittedAt < threshold))
            .Take(500)
            .ToListAsync();

        foreach (var o in stale)
        {
            o.History.Add(new VisOrderHistory
            {
                OrderId = o.Id,
                FromStatus = o.Status,
                ToStatus = VisOrderStatus.Canceled,
                UserId = 0,
                UserName = "سیستم",
                At = DateTime.Now,
                Comment = "انقضای خودکار — سفارش در بازهٔ مجاز بررسی نشد"
            });
            o.Status = VisOrderStatus.Canceled;
        }

        if (stale.Count > 0)
        {
            await _db.SaveChangesAsync();
            // اعلان انقضای خودکار به ویزیتور و مدیر فروش
            foreach (var o in stale)
                await NotifyOrderEventAsync(o, VisOrderEvent.Expired, null);
        }

        // پاک‌سازی پیوست‌های پیش‌نویس رهاشده (عکس چکِ سفارشی که هرگز ذخیره نشد) —
        // فایل‌های بی‌صاحب روی دیسک سرور نمی‌مانند. عمداً جدا و بی‌خطر است.
        await CleanupDraftAttachmentsAsync();

        return stale.Count;
    }

    /// <summary>
    /// پیوست‌های پیش‌نویس قدیمی‌تر از <see cref="VisAttachmentCategories.DraftRetentionDays"/>
    /// حذف می‌شوند. شکست این کار نباید شکست پاک‌سازی سفارش‌ها شود.
    /// </summary>
    private async Task CleanupDraftAttachmentsAsync()
    {
        if (_attachments is null) return;
        try
        {
            var cutoff = DateTime.Now.AddDays(-VisAttachmentCategories.DraftRetentionDays);
            // فقط شناسه خوانده می‌شود (AsNoTracking) تا حذف از مسیر سرویس پیوست انجام شود:
            // آن سرویس «رکورد + فایل روی دیسک» را با هم پاک می‌کند. حذف مستقیم رکورد،
            // فایل را روی سرور جا می‌گذاشت. (ChangeTracker دست نمی‌خورد.)
            var abandonedIds = await _db.AppAttachments.AsNoTracking()
                .Where(a => a.Module == VisAttachmentService.ModuleName &&
                            a.RefId == VisAttachmentCategories.DraftRefId &&
                            a.UploadedAt < cutoff)
                .OrderBy(a => a.Id)
                .Take(500)
                .Select(a => a.Id)
                .ToListAsync();
            foreach (var id in abandonedIds)
                await _attachments.DeleteAsync(id, VisAttachmentCategories.DraftRefId, allowAfterDecision: true);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "پاک‌سازی پیوست‌های پیش‌نویس رهاشده ناموفق بود");
        }
    }

    // ==================================================================
    //  کمکی‌ها
    // ==================================================================

    private async Task<VisOrder> LoadOwnedAsync(VisActor actor, int id)
    {
        // همراستا با OperationResultAsync: مالکیت صریحاً در خط بعد بررسی میشود،
        // پس فیلتر شرکت نباید سفارش همین کاربر را (بهویژه درست بعد از ذخیره)
        // از دسترس عملیات ارسال/تأیید خارج کند.
        var order = await _db.VisOrders.IgnoreQueryFilters()
            .Include(o => o.Lines).Include(o => o.History)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new InvalidOperationException("سفارش یافت نشد.");
        if (actor.CompanyId is > 0 && order.CompanyId != actor.CompanyId)
            throw new InvalidOperationException("این سفارش متعلق به شرکت فعال نیست.");
        if (!actor.CanSeeAll && (actor.UserId <= 0 || order.CreatedByUserId != actor.UserId))
            throw new InvalidOperationException("این سفارش متعلق به شما نیست.");
        return order;
    }


    private async Task TouchCustomerLinkAsync(VisOrder order)
    {
        if (order.ReferrerId <= 0) return;
        var link = await _db.VisCustomerLinks
            .FirstOrDefaultAsync(l => l.ReferrerId == order.ReferrerId && l.PartyId == order.PartyId);
        if (link is null)
        {
            _db.VisCustomerLinks.Add(new VisCustomerLink
            {
                ReferrerId = order.ReferrerId,
                PartyId = order.PartyId,
                LastOrderAt = DateTime.Now
            });
        }
        else
        {
            link.LastOrderAt = DateTime.Now;
        }
        await _db.SaveChangesAsync();
    }

    private static void Recalculate(VisOrder order)
    {
        order.TotalGross = order.Lines.Sum(l => l.Quantity * l.UnitPrice);
        order.TotalDiscount = order.Lines.Sum(l => l.DiscountAmount);
        order.TotalNet = order.TotalGross - order.TotalDiscount;
    }

    // ==================================================================
    //  پرداخت ترکیبی — همان قاعدهٔ فاکتور خرید و فروش
    // ==================================================================

    /// <summary>
    /// ذخیرهٔ اجزای پرداخت روی سفارش. قواعد:
    /// <list type="bullet">
    /// <item>ترکیبی/تک‌جزء از همین اجزا استخراج می‌شود (Mixed وقتی بیش از یک جزء مبلغ دارد).</item>
    /// <item>جمع نقد + چک + اقساط از مبلغ سفارش بیشتر نمی‌شود؛ باقی‌مانده = نسیه.</item>
    /// <item>پرداخت نقدی به حساب فعال صندوق/بانک نیاز دارد (همان قاعدهٔ فروشگاه).</item>
    /// <item>اگر فرمان اجزای پرداخت نداشته باشد (کلاینت قدیمی)، مقدار قبلی حفظ می‌شود.</item>
    /// </list>
    /// </summary>
    private async Task ApplyPaymentPlanAsync(VisActor actor, VisOrder entity, VisOrderCommand cmd)
    {
        if (!cmd.HasPaymentPlan) return;

        var cheques = (cmd.Cheques ?? new List<ChequeDto>())
            .Where(c => !string.IsNullOrWhiteSpace(c.Number) || c.Amount > 0 || c.DueDate != default)
            .Select(c => new ChequeDto
            {
                Id = c.Id,
                Number = (c.Number ?? "").Trim(),
                TrsAccountId = c.TrsAccountId,
                BankName = string.IsNullOrWhiteSpace(c.BankName) ? null : c.BankName.Trim(),
                OwnerName = string.IsNullOrWhiteSpace(c.OwnerName) ? null : c.OwnerName.Trim(),
                AccountInfo = string.IsNullOrWhiteSpace(c.AccountInfo) ? null : c.AccountInfo.Trim(),
                Amount = c.Amount,
                DueDate = c.DueDate.Date,
                IsCleared = false
            })
            .ToList();
        var installments = (cmd.Installments ?? new List<InstallmentDto>())
            .Where(i => i.Amount > 0 || i.DueDate != default)
            .OrderBy(i => i.DueDate)
            .Select((i, index) => new InstallmentDto
            {
                Id = i.Id,
                No = index + 1,
                Amount = i.Amount,
                DueDate = i.DueDate.Date,
                IsPaid = false
            })
            .ToList();

        var declared = cmd.PaymentMethod;
        // جزءِ واقعی مهم است، نه فقط عنوان اعلامی: «ترکیبی» می‌تواند نقد+نسیه باشد و
        // چک نداشته باشد؛ پیش‌تر هر سفارش Mixed را مجبور به داشتن چک می‌کرد و
        // نقد+نسیه با خطای «حداقل یک چک…» رد می‌شد.
        var useCheque = declared is PaymentMethod.Cheque || cheques.Count > 0;
        var useInstallment = declared is PaymentMethod.Installment || installments.Count > 0;

        // اعتبارسنجی اجزا — همان پیام‌های فرم فاکتور، تا کلاینت و سرور یکسان بگویند.
        var chequeProblem = SalesVisitPaymentPlan.ValidateCheques(useCheque, cheques);
        if (chequeProblem is not null) throw new InvalidOperationException(chequeProblem);
        var installmentProblem = SalesVisitPaymentPlan.ValidateInstallments(useInstallment, installments);
        if (installmentProblem is not null) throw new InvalidOperationException(installmentProblem);

        var total = entity.TotalNet;

        // «نقدی» یعنی کل مبلغ نقد است، مگر اینکه واقعاً اجزای دیگری هم آمده باشد.
        // (اگر کلاینت نقدی + چک بفرستد، ترکیبی است و نقد فقط «بخشی از مبلغ» می‌شود.)
        var onlyCash = cheques.Count == 0 && installments.Count == 0 && !cmd.DueDate.HasValue;
        var cash = onlyCash
            ? Math.Max(0, cmd.CashAmount > 0 ? Math.Min(cmd.CashAmount, Math.Max(0, total)) : total)
            : Math.Max(0, cmd.CashAmount);
        if (!onlyCash && cash > 0 && total > 0 && cash >= total)
            throw new InvalidOperationException("پیش‌دریافت نقدی نمی‌تواند برابر یا بیشتر از مبلغ سفارش باشد؛ " +
                                                "در این صورت فقط جزء «نقدی» را فعال کنید.");
        var chequeSum = cheques.Sum(c => c.Amount);
        var installmentSum = installments.Sum(i => i.Amount);
        var remaining = SalesVisitPaymentPlan.RemainingAfterPayments(total, cash, chequeSum, installmentSum);

        // «نسیه» یعنی باقی‌ماندهٔ منفی/صفر نیست؛ کلاینت با فرستادن سررسید آن را اعلام می‌کند.
        var useCredit = declared is PaymentMethod.Credit or PaymentMethod.Mixed || cmd.DueDate.HasValue;
        var remainderProblem = SalesVisitPaymentPlan.ValidateRemainder(
            total, cash, chequeSum, installmentSum, useCredit, cmd.DueDate);
        if (remainderProblem is not null) throw new InvalidOperationException(remainderProblem);

        // پرداخت نقدی به حساب صندوق/بانک نیاز دارد (همان قاعدهٔ فاکتور فروش فروشگاه).
        if (cash > 0)
        {
            if (cmd.TrsAccountId is not > 0)
                throw new InvalidOperationException("برای دریافت نقدی، حساب صندوق یا بانک را انتخاب کنید.");
            var account = await _db.TrsAccounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == cmd.TrsAccountId.Value && a.IsActive)
                ?? throw new InvalidOperationException("حساب صندوق یا بانک انتخاب‌شده فعال نیست یا یافت نشد.");
            if (entity.CompanyId is > 0 && account.CompanyId is > 0 && account.CompanyId != entity.CompanyId)
                throw new InvalidOperationException("حساب صندوق یا بانک باید متعلق به شرکت همین سفارش باشد.");
            var kind = cmd.CashType ?? Inventory.Shared.CashType.Cash;
            var compatible = kind switch
            {
                Inventory.Shared.CashType.Cash => account.Kind is TreasuryAccountKind.Cash or TreasuryAccountKind.PettyCash,
                Inventory.Shared.CashType.CardReader => account.Kind is TreasuryAccountKind.Pos or TreasuryAccountKind.Bank,
                Inventory.Shared.CashType.CardTransfer => account.Kind is TreasuryAccountKind.Bank or TreasuryAccountKind.Pos,
                _ => true
            };
            if (!compatible)
                throw new InvalidOperationException("نوع حساب با نوع دریافت نقدی انتخاب‌شده مطابقت ندارد.");
            entity.CashType = kind;
            entity.TrsAccountId = account.Id;
        }
        else
        {
            entity.CashType = null;
            entity.TrsAccountId = null;
        }

        entity.CashAmount = cash;
        entity.ChequesJson = ToJson(cheques);
        entity.InstallmentsJson = ToJson(installments);
        entity.PaymentCashAmount = cash;
        entity.PaymentChequeSum = chequeSum;
        entity.PaymentInstallmentSum = installmentSum;
        entity.PaymentCreditRemainder = Math.Max(0, remaining);
        entity.DueDate = remaining > -PaymentMix.Tolerance && cmd.DueDate.HasValue ? cmd.DueDate.Value.Date : null;
        entity.PaymentMethod = AcceptedMethod(declared, cash, chequeSum, installmentSum, Math.Max(0, remaining));

        static PaymentMethod AcceptedMethod(PaymentMethod declaredMethod, decimal cashPart, decimal chequeSum,
            decimal installSum, decimal creditRemainder)
        {
            var parts = (cashPart > PaymentMix.Tolerance / 2 ? 1 : 0) + (chequeSum > PaymentMix.Tolerance / 2 ? 1 : 0)
                        + (installSum > PaymentMix.Tolerance / 2 ? 1 : 0) + (creditRemainder > PaymentMix.Tolerance / 2 ? 1 : 0);
            if (parts > 1) return PaymentMethod.Mixed;
            if (parts == 0)
            {
                // سفارش بدون مبلغ (صفر) — همان انتخاب ویزیتور
                return declaredMethod;
            }
            if (chequeSum > PaymentMix.Tolerance / 2) return PaymentMethod.Cheque;
            if (installSum > PaymentMix.Tolerance / 2) return PaymentMethod.Installment;
            if (creditRemainder > PaymentMix.Tolerance / 2) return PaymentMethod.Credit;
            return PaymentMethod.Cash;
        }
    }

    private static void AddHistory(VisOrder order, VisOrderStatus? from, VisOrderStatus to, VisActor actor, string? comment)
    {
        order.History.Add(new VisOrderHistory
        {
            OrderId = order.Id,
            FromStatus = from,
            ToStatus = to,
            UserId = actor.UserId,
            UserName = actor.UserName,
            At = DateTime.Now,
            Comment = comment
        });
    }

    private async Task<string> GenerateNumberAsync()
    {
        var (jy, _, _) = PersianDate.FromGregorian(DateTime.Now);
        var prefix = $"VS-{jy}-";
        var count = await _db.VisOrders.CountAsync(o => o.Number.StartsWith(prefix)) + 1;
        return $"{prefix}{count:0000}";
    }

    /// <summary>کاربران دارای یک اکشن مشخص از ماژول (برای اعلان مدیر/مالی).</summary>
    private async Task<List<int>> UsersWithPermissionAsync(string action)
    {
        var roleIds = await _db.RolePermissions
            .Where(rp => _db.Permissions.Any(p => p.Id == rp.PermissionId && p.Module == ModuleKey && p.Action == action))
            .Select(rp => rp.RoleId).Distinct().ToListAsync();
        if (roleIds.Count == 0) return new List<int>();

        var users = _db.UserRoles.Where(ur => roleIds.Contains(ur.RoleId))
            .Select(ur => ur.UserId).Distinct();
        if (action == "Approve")
            users = users.Where(id => _db.Users.Any(u => u.Id == id && u.IsActive &&
                (u.Role == "Admin" || _db.UserRoles.Any(ur => ur.UserId == id &&
                    _db.Roles.Any(r => r.Id == ur.RoleId && r.IsActive && r.Name == "SalesManager")))));
        return await users.ToListAsync();
    }

    /// <summary>رخدادهای ماژول ویزیتوری که هرکدام یک اعلان مشخص دارند.</summary>
    private enum VisOrderEvent
    {
        DraftCreated,          // پیش‌نویس جدید
        DraftUpdated,          // ویرایش پیش‌نویس
        ModifiedAfterSubmit,   // ویرایش سفارش ارسال‌شده (پیش از تأیید)
        Submitted,             // ارسال برای تأیید
        Approved,              // تأیید مدیر
        Returned,              // برگشت برای اصلاح
        Rejected,              // رد
        Canceled,              // ابطال
        Sold,                  // تأیید مالی و ثبت فروش
        InvoiceDraftCreated,   // ساخت پیش‌نویس فاکتور
        InvoiceStateChanged,   // قطعی/ابطال فاکتور
        DocumentsDecided,      // تصمیم مالی روی عکس چک/مدارک
        Expired                // انقضای خودکار
    }

    /// <summary>
    /// موتور اعلان ماژول ویزیتوری — **هر رخداد** یک اعلان با متن، رنگ، مقصد و لینک مشخص دارد.
    /// <para>قاعده: عمل‌کننده (actor) خودش اعلان نمی‌گیرد؛ ذی‌نفع‌های دیگر مطلع می‌شوند.</para>
    /// <list type="bullet">
    /// <item>مدیر فروش (مجوز Approve) — پیش‌نویس‌ها، ارسال‌ها، ویرایش‌ها، غیرفعال‌شدن‌ها</item>
    /// <item>مالی (مجوز FinanceView) — تأیید مدیر و فروش نهایی</item>
    /// <item>ویزیتور ثبت‌کننده — تأیید/برگشت/رد/فروش/انقضا</item>
    /// </list>
    /// </summary>
    private async Task NotifyOrderEventAsync(VisOrder order, VisOrderEvent kind, VisActor? actor,
        string? extra = null)
    {
        try
        {
            var approvers = await UsersWithPermissionAsync("Approve");
            var finance = await UsersWithPermissionAsync("FinanceView");
            var creator = order.CreatedByUserId;
            var actorId = actor?.UserId ?? 0;
            var amount = order.TotalNet.ToString("N0");
            var who = string.IsNullOrWhiteSpace(actor?.UserName) ? order.ReferrerName : actor!.UserName;
            var link = "/sales/visits/" + order.Id;
            var summary = $"{order.Number} — {order.PartyName} — {amount} ریال";

            // فهرست‌های گیرنده: عمل‌کننده هرگز به خودش اعلان نمی‌گیرد؛
            // ویزیتور ثبت‌کننده اعلان اختصاصی خودش را جدا می‌گیرد، پس از فهرست‌های گروهی حذف می‌شود.
            var approversOnly = approvers.Where(id => id != creator).ToList();
            var financeOnly = finance.Where(id => id != creator).ToList();
            var watchers = approversOnly.Union(financeOnly).ToList();

            async Task Send(List<int> targets, string title, string body, string color, string to)
                => await SafeNotifyManyAsync(targets.Where(id => id != actorId).Distinct().ToList(),
                    order, title, body, color, to);

            switch (kind)
            {
                case VisOrderEvent.DraftCreated:
                    await Send(approversOnly, "پیش‌نویس سفارش جدید ثبت شد",
                        $"{who} پیش‌نویس {summary} را ذخیره کرد (هنوز ارسال نشده).", "#64748b", "/sales/requests");
                    break;

                case VisOrderEvent.DraftUpdated:
                    await Send(approversOnly, "پیش‌نویس سفارش ویرایش شد",
                        $"{who} پیش‌نویس {summary} را ویرایش کرد.", "#64748b", "/sales/requests");
                    break;

                case VisOrderEvent.ModifiedAfterSubmit:
                    await Send(approversOnly, "سفارش ارسال‌شده ویرایش شد — بازبینی لازم است",
                        $"{who} سفارش {summary} را پیش از تأیید ویرایش کرد؛ مقدار و اقلام را دوباره بررسی کنید.",
                        "#b45309", "/sales/approvals");
                    if (creator != actorId)
                        await NotifyAsync(creator, order, "سفارش شما ویرایش شد",
                            $"سفارش {order.Number} توسط {who} ویرایش شد.", "#b45309", link);
                    break;

                case VisOrderEvent.Submitted:
                {
                    var shortages = await ShortageSummaryAsync(order);
                    await Send(approversOnly, shortages is null
                            ? "سفارش جدید ویزیتور در انتظار تأیید"
                            : "سفارش جدید با کسری موجودی — در انتظار تأیید",
                        $"{who} سفارش {summary} را برای تأیید ارسال کرد." +
                        (shortages is null ? "" : $" کسری موجودی: {shortages}"),
                        shortages is null ? "#1d4ed8" : "#b45309", "/sales/approvals");
                    // رسید عملیات برای ویزیتور — همیشه (حتی وقتی خودش ارسال کرده است)
                    await NotifyAsync(creator, order, "سفارش شما ارسال شد",
                        $"سفارش {order.Number} برای تأیید مدیر فروش ارسال شد.", "#1d4ed8", link);
                    break;
                }

                case VisOrderEvent.Approved:
                    await NotifyAsync(creator, order, "سفارش شما تأیید شد",
                        $"سفارش {order.Number} تأیید شد و به صف مالی رفت.", "#0f766e", link);
                    await Send(watchers, "سفارش تأییدشده آمادهٔ اقدام مالی",
                        $"سفارش {summary} تأیید شد؛ صف مالی را بررسی کنید.", "#1d4ed8", "/sales/finance-queue");
                    break;

                case VisOrderEvent.DocumentsDecided:
                {
                    // تصمیم روی عکس چک/مدارک: ویزیتور باید بداند مدرکش تأیید یا رد شده است.
                    var docsApproved = (extra ?? "").Contains("تأیید", StringComparison.Ordinal);
                    await NotifyAsync(creator, order,
                        docsApproved ? "مدارک سفارش شما تأیید شد" : "مدرک سفارش شما رد شد",
                        docsApproved
                            ? $"سفارش {order.Number}: مالی مدارک (عکس چک) را تأیید کرد."
                            : $"سفارش {order.Number}: مالی مدرک را رد کرد — {order.FinanceAttachmentNote ?? "دلیل در گردش سفارش ثبت شده است"}.",
                        docsApproved ? "#0f766e" : "#b45309", link);
                    await Send(watchers, docsApproved ? "مدارک سفارش ویزیتور تأیید شد" : "مدرک سفارش ویزیتور رد شد",
                        $"{who}: سفارش {summary} — {extra}.", docsApproved ? "#0f766e" : "#b45309", "/sales/finance-queue");
                    break;
                }

                case VisOrderEvent.Returned:
                    await NotifyAsync(creator, order, "سفارش برای اصلاح برگشت خورد",
                        $"سفارش {order.Number}: {order.DecisionNote}", "#b45309", link);
                    await Send(approversOnly, "سفارش برای اصلاح برگشت داده شد",
                        $"{who} سفارش {summary} را برگشت داد: {order.DecisionNote}", "#b45309", "/sales/requests");
                    break;

                case VisOrderEvent.Rejected:
                    await NotifyAsync(creator, order, "سفارش رد شد",
                        $"سفارش {order.Number}: {order.DecisionNote}", "#be123c", link);
                    await Send(approversOnly, "سفارش رد شد",
                        $"{who} سفارش {summary} را رد کرد: {order.DecisionNote}", "#be123c", "/sales/requests");
                    break;

                case VisOrderEvent.Canceled:
                    await NotifyAsync(creator, order, "سفارش ابطال شد",
                        $"سفارش {order.Number} توسط {who} ابطال شد." +
                        (string.IsNullOrWhiteSpace(order.DecisionNote) ? "" : $" دلیل: {order.DecisionNote}"),
                        "#be123c", link);
                    await Send(approversOnly, "سفارش ابطال شد",
                        $"{who} سفارش {summary} را ابطال کرد." +
                        (string.IsNullOrWhiteSpace(order.DecisionNote) ? "" : $" دلیل: {order.DecisionNote}"),
                        "#be123c", "/sales/requests");
                    await Send(financeOnly, "سفارش از صف مالی خارج شد",
                        $"سفارش {summary} ابطال شد و نباید تسویه شود.", "#be123c", "/sales/finance-queue");
                    break;

                case VisOrderEvent.Sold:
                    await NotifyAsync(creator, order, "سفارش شما فروش شد",
                        $"سفارش {order.Number} در مالی تأیید و به فروش فروشگاه ({extra}) منتقل شد.",
                        "#0f766e", link);
                    await Send(watchers, "سفارش در مالی به فروش تبدیل شد",
                        $"سفارش {summary} تسویه و به فروش {extra} منتقل شد.", "#0f766e", "/sales/requests");
                    await Send(financeOnly, "فروش سفارش ویزیتوری ثبت شد",
                        $"سفارش {summary} → فروش {extra}.", "#0f766e", "/sales/finance-queue");
                    break;

                case VisOrderEvent.InvoiceDraftCreated:
                    await NotifyAsync(creator, order, "پیش‌نویس فاکتور ساخته شد",
                        $"برای سفارش {order.Number} پیش‌نویس فاکتور ساخته شد.", "#1d4ed8", link);
                    break;

                case VisOrderEvent.InvoiceStateChanged:
                    await NotifyAsync(creator, order, "وضعیت فاکتور سفارش تغییر کرد",
                        $"سفارش {order.Number}: {extra}", "#1d4ed8", link);
                    await Send(watchers, "وضعیت فاکتور سفارش تغییر کرد",
                        $"{order.Number} — {order.PartyName}: {extra}", "#1d4ed8", "/sales/requests");
                    break;

                case VisOrderEvent.Expired:
                    await NotifyAsync(creator, order, "سفارش به‌دلیل انقضا بسته شد",
                        $"سفارش {order.Number} در بازهٔ مجاز بررسی نشد و به‌صورت خودکار بسته شد.",
                        "#be123c", link);
                    await Send(approversOnly, "سفارش منقضی و بسته شد",
                        $"سفارش {summary} به‌دلیل بررسی‌نشدن در بازهٔ مجاز بسته شد.", "#be123c", "/sales/requests");
                    break;
            }
        }
        catch (Exception ex)
        {
            // اعلان هرگز نباید عملیات اصلی را بشکند
            _log.LogWarning(ex, "ارسال اعلان رخداد {Kind} سفارش {Number} ناموفق بود", kind, order.Number);
        }
    }

    /// <summary>خلاصهٔ کسری موجودی سفارش برای متن اعلان (null = موجودی تأمین است).</summary>
    private async Task<string?> ShortageSummaryAsync(VisOrder order)
    {
        var lines = order.Lines?.ToList() ?? new List<VisOrderLine>();
        if (lines.Count == 0) return null;

        var productIds = lines.Select(l => l.ProductId).Distinct().ToList();
        var stocks = await _db.Stocks.AsNoTracking()
            .Where(s => s.WarehouseId == order.WarehouseId && productIds.Contains(s.ProductId))
            .Select(s => new { s.ProductId, s.Quantity })
            .ToListAsync();

        var parts = new List<string>();
        foreach (var l in lines)
        {
            var available = stocks.Where(s => s.ProductId == l.ProductId).Select(s => s.Quantity).FirstOrDefault();
            if (available < l.Quantity)
                parts.Add($"{l.ProductName} (موجود {available:N0} از {l.Quantity:N0})");
        }
        return parts.Count == 0 ? null : string.Join("، ", parts.Take(5));
    }

    private async Task NotifyAsync(int userId, VisOrder order, string title, string body, string color, string link)
    {
        if (userId <= 0) return;
        try
        {
            // شرکتِ سفارش (نه شرکتِ درخواست): اعلان فقط در همان شرکت فعال نمایش داده می‌شود.
            await _notify.SendAsync(userId, title, body, "سامانه ویزیتوری", FormName, link, order.CompanyId);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "ارسال اعلان سفارش {Number} ناموفق بود", order.Number);
        }
    }

    private async Task SafeNotifyManyAsync(List<int> userIds, VisOrder? order, string title, string body,
        string color, string link)
    {
        if (userIds.Count == 0) return;
        try
        {
            await _notify.SendManyAsync(userIds, title, body, "سامانه ویزیتوری", FormName, link, order?.CompanyId);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "ارسال اعلان گروهی سفارش {Number} ناموفق بود", order?.Number ?? "-");
        }
    }

    private async Task SafeBroadcastAsync(VisOrder order)
    {
        try { await _notify.BroadcastChangedAsync("cartable"); }
        catch (Exception ex) { _log.LogDebug(ex, "به‌روزرسانی بلادرنگ کارتابل ناموفق بود"); }
    }

    private static VisOrderDto ToDto(VisOrder o) => new()
    {
        Id = o.Id,
        Number = o.Number,
        Date = o.Date,
        DeliveryDate = o.DeliveryDate,
        FinalDeliveryDate = o.FinalDeliveryDate,
        FinalDateSetAt = o.FinalDateSetAt,
        FinalDateSetBy = o.FinalDateSetBy,
        ReferrerId = o.ReferrerId,
        ReferrerName = o.ReferrerName,
        PartyId = o.PartyId,
        PartyName = o.PartyName,
        WarehouseId = o.WarehouseId,
        WarehouseName = o.WarehouseName,
        Status = o.Status,
        PaymentMethod = o.PaymentMethod,
        TotalGross = o.TotalGross,
        TotalDiscount = o.TotalDiscount,
        TotalNet = o.TotalNet,
        // ---------- پرداخت ترکیبی ---------- (همان اجزای فاکتور خرید و فروش)
        CashAmount = o.CashAmount,
        CashType = o.CashType,
        TrsAccountId = o.TrsAccountId,
        DueDate = o.DueDate,
        Cheques = ParseJson<List<ChequeDto>>(o.ChequesJson) ?? new(),
        Installments = ParseJson<List<InstallmentDto>>(o.InstallmentsJson) ?? new(),
        Note = o.Note,
        CreatedAt = o.CreatedAt,
        CreatedByUserId = o.CreatedByUserId,
        CreatedByName = o.CreatedByName,
        SubmittedAt = o.SubmittedAt,
        DecidedAt = o.DecidedAt,
        DecidedBy = o.DecidedBy,
        DecisionNote = o.DecisionNote,
        ReturnCount = o.ReturnCount,
        DiscountOverLimit = o.DiscountOverLimit,
        // شناسه/شمارهٔ فروش فقط برای سفارش «فروش‌شده» معنا دارد؛ مقادیر جاماندهٔ گردش قدیمی
        // (پیش‌نویس فاکتور) نباید به‌عنوان شمارهٔ فروش دیده شوند.
        InvoiceId = o.Status == VisOrderStatus.Invoiced ? o.InvoiceId : null,
        InvoiceNumber = o.Status == VisOrderStatus.Invoiced ? o.InvoiceNumber : null,
        ExpiresAt = o.ExpiresAt,
        Lines = o.Lines.OrderBy(l => l.RowNo).Select(l => new VisOrderLineDto
        {
            Id = l.Id,
            ProductId = l.ProductId,
            ProductCode = l.ProductCode,
            ProductName = l.ProductName,
            Unit = l.Unit,
            Quantity = l.Quantity,
            UnitPrice = l.UnitPrice,
            DiscountPercent = l.DiscountPercent,
            DiscountAmount = l.DiscountAmount,
            DiscountIsAmount = l.DiscountIsAmount,
            LineTotal = l.LineTotal,
            Note = l.Note
        }).ToList()
    };

    /// <summary>
    /// بازخوانی اجزای پرداخت ذخیره‌شده (JSON). دادهٔ خراب/قدیمی نباید فهرست سفارش‌ها را بشکند،
    /// پس خطای خواندن به فهرست خالی تبدیل می‌شود (رفتار «بدون جزء پرداخت»).
    /// </summary>
    private static T? ParseJson<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return System.Text.Json.JsonSerializer.Deserialize<T>(json, PaymentJsonOptions); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private static readonly System.Text.Json.JsonSerializerOptions PaymentJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static string? ToJson<T>(T? value) where T : class =>
        value is null ? null : System.Text.Json.JsonSerializer.Serialize(value, PaymentJsonOptions);

    private static VisOrderHistoryDto ToHistoryDto(VisOrderHistory h) => new()
    {
        Id = h.Id,
        FromStatus = h.FromStatus,
        ToStatus = h.ToStatus,
        UserId = h.UserId,
        UserName = h.UserName,
        At = h.At,
        Comment = h.Comment
    };
}
