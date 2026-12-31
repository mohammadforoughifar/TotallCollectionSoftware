using Inventory.Api.Data;
using Inventory.Api.Services.Moadian;
using Inventory.Shared;
using Inventory.Shared.Dtos.Moadian;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers.Moadian;

/// <summary>
/// پل فروشگاهی ← سامانه مؤدیان.
/// <para>
/// مجوزها از ماژول مستقل <c>MoadianShop</c> می‌آیند (View/Settings/Maps/Send/Inquiry/Reports)
/// تا مدیر بتواند فقط «اتصال فروشگاهی به مؤدیان» را به نقش بدهد، بی‌آنکه کل ماژول مؤدیان
/// (صورتحساب دستی) را باز کند. نگاشت اکشن→سطح در <c>ModulePermissionFilter.Overrides</c> است.
/// </para>
/// </summary>
[ApiController]
[Route("api/moadian/shop")]
[Inventory.Api.Infrastructure.ModulePermission("MoadianShop", "View")]
public class MoadianShopController(AppDbContext db) : ControllerBase
{
    // ---------- تنظیمات شرکت فعال ----------
    [HttpGet("settings")]
    public async Task<ActionResult<MoadianShopResult<MoadianShopSettingsDto>>> GetSettings()
    {
        var row = await MoadianShopSettingsStore.GetAsync(db, db.ActiveCompanyId);
        if (db.Entry(row).State == EntityState.Added) await db.SaveChangesAsync();
        return Ok(MoadianShopResult<MoadianShopSettingsDto>.Ok(ToDto(row)));
    }

    /// <summary>
    /// وضعیت پیش‌نیازهای پل: اتصال/کلید/سال مالی از ماژول مؤدیان، کالا/واحد/مشتری از فروشگاهی.
    /// فقط خواندن است و چیزی را تغییر نمی‌دهد.
    /// </summary>
    [HttpGet("link-status")]
    public async Task<ActionResult<MoadianShopResult<MoadianShopLinkStatusDto>>> GetLinkStatus()
    {
        var companyId = db.ActiveCompanyId;
        var status = new MoadianShopLinkStatusDto();

        var cpInfo = await db.CPInfos.AsNoTracking()
            .Where(c => !c.IsDelete && (companyId == null || c.CompanyId == companyId))
            .OrderBy(c => c.Id)
            .FirstOrDefaultAsync();

        if (cpInfo is not null)
        {
            status.HasCpInfo = true;
            status.CpInfoName = cpInfo.PersianName;
            status.EconomicNumber = cpInfo.EconomicNumber;
            status.NationalId = cpInfo.Nationalid;

            var connection = await db.ConnectInfos.AsNoTracking()
                .Where(c => !c.IsDelete && c.CpInfo == cpInfo.Id)
                .OrderByDescending(c => c.Id)
                .FirstOrDefaultAsync();

            if (connection is not null)
            {
                status.HasConnection = !string.IsNullOrWhiteSpace(connection.TaxMemoryID)
                                    && !string.IsNullOrWhiteSpace(connection.PrivateKeyPath);
                status.TaxMemoryIdMasked = MaskId(connection.TaxMemoryID);
                status.WebServiceAddress = connection.WebServiceAddress;
                status.PrivateKeyPath = connection.PrivateKeyPath;
                if (!string.IsNullOrWhiteSpace(connection.PrivateKeyPath))
                {
                    var keyPath = MoadianKeyPath.Resolve(cpInfo.PersianName, cpInfo.Id, connection.PrivateKeyPath!);
                    status.HasPrivateKeyFile = System.IO.File.Exists(keyPath);
                }
            }

            var today = DateTime.Today;
            var fiscal = await db.FiscalYears.AsNoTracking()
                .Where(f => !f.IsDelete && f.CpInfo == cpInfo.Id && f.StartDate <= today && f.EndDate >= today)
                .OrderByDescending(f => f.Id)
                .FirstOrDefaultAsync();
            if (fiscal is not null)
            {
                status.HasFiscalYear = true;
                status.FiscalYearTitle = fiscal.Title;
                status.FiscalYearStart = fiscal.StartDate;
                status.FiscalYearEnd = fiscal.EndDate;
            }

            status.TaxGoodsCount = await db.GoodsOrServices.AsNoTracking()
                .CountAsync(g => !g.IsDelete && g.CpInfo == cpInfo.Id);
            status.TaxUnitsCount = await db.UnitOfMeasurements.AsNoTracking()
                .CountAsync(u => !u.IsDelete && (u.CpInfo == cpInfo.Id || u.CpInfo == null));
            status.TaxCustomersCount = await db.Customers.AsNoTracking()
                .CountAsync(cu => !cu.IsDelete && cu.CpInfoId == cpInfo.Id);
        }

        status.ShopGoodsCount = await db.Products.AsNoTracking().CountAsync(p => p.IsActive);
        status.ShopPartiesCount = await db.Parties.AsNoTracking().CountAsync();
        status.ShopGoodsMapped = await db.MoadianGoodsMaps.AsNoTracking().CountAsync();
        status.ShopPartiesMapped = await db.MoadianPartyMaps.AsNoTracking().CountAsync();

        return Ok(MoadianShopResult<MoadianShopLinkStatusDto>.Ok(status));
    }

    /// <summary>
    /// پیش‌نیازهای سمت ماژول مؤدیان: خدمات‌دهنده، اتصال (حافظه+کلید)، فایل کلید و سال مالی امروز.
    /// خروجی دوم دلیلِ نبودِ آمادگی است (فارسی، برای نمایش به کاربر).
    /// </summary>
    private async Task<(bool Ready, string? Reason)> CheckLinkAsync()
    {
        var companyId = db.ActiveCompanyId;
        var cpInfo = await db.CPInfos.AsNoTracking()
            .Where(c => !c.IsDelete && (companyId == null || c.CompanyId == companyId))
            .OrderBy(c => c.Id).FirstOrDefaultAsync();
        if (cpInfo is null) return (false, "خدمات‌دهندهٔ مؤدیان (اطلاعات پایه ← شرکت)");

        var connection = await db.ConnectInfos.AsNoTracking()
            .Where(c => !c.IsDelete && c.CpInfo == cpInfo.Id)
            .OrderByDescending(c => c.Id).FirstOrDefaultAsync();
        if (connection is null || string.IsNullOrWhiteSpace(connection.TaxMemoryID)
            || string.IsNullOrWhiteSpace(connection.PrivateKeyPath))
            return (false, "اتصال مؤدیان (شناسهٔ حافظهٔ مالیاتی و کلید خصوصی)");

        var keyPath = MoadianKeyPath.Resolve(cpInfo.PersianName, cpInfo.Id, connection.PrivateKeyPath!);
        if (!System.IO.File.Exists(keyPath))
            return (false, "فایل کلید خصوصی روی سرور");

        var today = DateTime.Today;
        var hasFiscal = await db.FiscalYears.AsNoTracking().AnyAsync(f =>
            !f.IsDelete && f.CpInfo == cpInfo.Id && f.StartDate <= today && f.EndDate >= today);
        if (!hasFiscal) return (false, "سال مالی جاری (اطلاعات پایه ← شرکت مودیان)");

        return (true, null);
    }

    /// <summary>پوشاندن ارقام میانی شناسهٔ حافظهٔ مالیاتی برای نمایش.</summary>
    private static string? MaskId(string? value)
    {
        var text = (value ?? "").Trim();
        if (text.Length <= 4) return string.IsNullOrEmpty(text) ? null : text;
        if (text.Length <= 8) return text[..2] + new string('*', text.Length - 4) + text[^2..];
        return text[..4] + new string('*', text.Length - 8) + text[^4..];
    }

    [HttpPut("settings")]
    public async Task<ActionResult<MoadianShopResult<MoadianShopSettingsDto>>> SaveSettings([FromBody] MoadianShopSettingsDto dto)
    {
        if (dto is null) return BadRequest(MoadianShopResult<MoadianShopSettingsDto>.Fail("بدنهٔ درخواست خالی است."));

        var mode = (dto.DefaultMode ?? "").Trim();
        if (mode is not ("PerInvoice" or "Aggregate"))
            return BadRequest(MoadianShopResult<MoadianShopSettingsDto>.Fail("حالت ارسال باید PerInvoice یا Aggregate باشد."));

        if (dto.InvoicePattern < 1)
            return BadRequest(MoadianShopResult<MoadianShopSettingsDto>.Fail("الگوی صورتحساب باید عددی بزرگ‌تر از صفر باشد."));

        if (dto.RetailInvoicePattern is not (1 or 2))
            return BadRequest(MoadianShopResult<MoadianShopSettingsDto>.Fail(
                "نوع صورتحساب فروش خرد باید ۱ (نوع اول) یا ۲ (نوع دوم، بدون افشای خریدار) باشد."));

        if (dto.BatchCloseHour is < 0 or > 23)
            return BadRequest(MoadianShopResult<MoadianShopSettingsDto>.Fail("ساعت بستن بستهٔ تجمیعی باید بین ۰ و ۲۳ باشد."));

        // فاز ۶: حالت ارسال — «خودکار» یا «با دکمه».
        var sendMode = string.IsNullOrWhiteSpace(dto.SendMode) ? MoadianShopSettingsStore.SendAuto : dto.SendMode.Trim();
        if (sendMode is not (MoadianShopSettingsStore.SendAuto or MoadianShopSettingsStore.SendManual))
            return BadRequest(MoadianShopResult<MoadianShopSettingsDto>.Fail("حالت ارسال باید Auto یا Manual باشد."));

        var code = string.IsNullOrWhiteSpace(dto.GenericServiceCode) ? null : dto.GenericServiceCode.Trim();
        if (code is { Length: > 20 }) return BadRequest(MoadianShopResult<MoadianShopSettingsDto>.Fail("شناسهٔ عمومی خدمات حداکثر ۲۰ کاراکتر است."));

        var row = await MoadianShopSettingsStore.GetAsync(db, db.ActiveCompanyId);

        // فاز ۶: روشن‌کردن «ارسال واقعی» بدون اتصال/کلید/سال مالی کامل معنا ندارد و
        // کاربر را در ابهام «چرا هیچ چیز نمی‌رود» می‌گذارد؛ اجازه نمی‌دهیم.
        if (dto.SenderEnabled && !row.SenderEnabled)
        {
            var (ready, reason) = await CheckLinkAsync();
            if (!ready)
                return BadRequest(MoadianShopResult<MoadianShopSettingsDto>.Fail(
                    $"پیش از روشن‌کردن ارسال واقعی، این موارد را در ماژول مؤدیان تکمیل کنید: {reason}"));
        }

        row.Enabled = dto.Enabled;
        row.CutoverDate = dto.CutoverDate?.Date;
        row.DefaultMode = mode;
        row.InvoicePattern = dto.InvoicePattern;
        row.RetailInvoicePattern = dto.RetailInvoicePattern;
        row.AggregatePattern = dto.AggregatePattern;
        row.GenericServiceCode = code;
        row.BatchCloseHour = dto.BatchCloseHour;
        row.SenderEnabled = dto.SenderEnabled;
        row.MaxAttempts = Math.Clamp(dto.MaxAttempts, 1, 20);
        row.SendIntervalSeconds = Math.Clamp(dto.SendIntervalSeconds, 30, 1800);
        row.AutoCreateTaxGoods = dto.AutoCreateTaxGoods;
        row.InquiryEnabled = dto.InquiryEnabled;
        row.InquiryIntervalMinutes = Math.Clamp(dto.InquiryIntervalMinutes, 5, 720);
        var modeChanged = row.SendMode != sendMode;
        row.SendMode = sendMode;
        row.EnforceProductMoadianFields = dto.EnforceProductMoadianFields;
        row.EnforcePartyMoadianFields = dto.EnforcePartyMoadianFields;
        row.UpdatedAt = DateTime.Now;

        // تغییر حالت ارسال، اسناد در انتظار را هم هم‌گام می‌کند:
        // «با دکمه» → متوقف می‌شوند تا کاربر تصمیم بگیرد؛ «خودکار» → آزاد می‌شوند.
        if (modeChanged)
        {
            var waiting = await db.MoadianOutbox
                .Where(o => o.Status == MoadianShopOutbox.StatusPending
                         || o.Status == MoadianShopOutbox.StatusAwaitingAggregate)
                .ToListAsync();
            var manual = sendMode == MoadianShopSettingsStore.SendManual;
            foreach (var item in waiting.Where(o => o.ManualSend != manual))
                item.ManualSend = manual;
        }

        await db.SaveChangesAsync();

        return Ok(MoadianShopResult<MoadianShopSettingsDto>.Ok(ToDto(row), "تنظیمات ذخیره شد."));
    }

    // ---------- خلاصهٔ صف ----------
    [HttpGet("queue")]
    public async Task<ActionResult<MoadianShopResult<MoadianShopQueueSummaryDto>>> GetQueue()
    {
        var q = db.MoadianOutbox.AsNoTracking();
        var summary = new MoadianShopQueueSummaryDto
        {
            Total             = await q.CountAsync(),
            Pending           = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusPending),
            AwaitingAggregate = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusAwaitingAggregate),
            Sending           = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusSending),
            Sent              = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusSent),
            NeedsFix          = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusNeedsFix),
            Failed            = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusFailed),
            Cancelled         = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusCancelled),
            Disabled          = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusDisabled),
            SkippedBeforeCutover = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusSkippedBeforeCutover),
            SentLast24h = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusSent &&
                                                  o.SentAt != null && o.SentAt > DateTime.Now.AddHours(-24)),
            SenderActive = await db.MoadianSettings.AsNoTracking()
                .Where(s => s.CompanyId == db.ActiveCompanyId).Select(s => s.SenderEnabled).FirstOrDefaultAsync()
        };
        return Ok(MoadianShopResult<MoadianShopQueueSummaryDto>.Ok(summary));
    }


    // ==================== فاز ۲: فهرست صف، پیش‌نمایش و اعتبارسنجی ====================

    /// <summary>فهرست رکوردهای صف با اطلاعات سند مبدأ (برای صفحهٔ صف).</summary>
    [HttpGet("queue/list")]
    public async Task<ActionResult<MoadianShopResult<List<MoadianQueueRowDto>>>> GetQueueList(
        [FromQuery] string? status = null, [FromQuery] string? search = null, [FromQuery] int take = 100)
    {
        take = Math.Clamp(take, 1, 500);
        var q = db.MoadianOutbox.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status) && status != "all")
            q = q.Where(o => o.Status == status);

        var rows = await q.OrderByDescending(o => o.Id).Take(take).ToListAsync();
        var sourceIds = rows.Select(r => r.SourceId).Distinct().ToList();
        var txns = await db.Transactions.AsNoTracking()
            .Where(t => sourceIds.Contains(t.Id))
            .Select(t => new { t.Id, t.Number, t.Date, t.PartyId })
            .ToListAsync();
        var txnById = txns.ToDictionary(t => t.Id);

        var partyIds = txns.Where(t => t.PartyId != null).Select(t => t.PartyId!.Value).Distinct().ToList();
        var partyNames = await db.Parties.AsNoTracking()
            .Where(p => partyIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Name })
            .ToListAsync();
        var partyNameById = partyNames.ToDictionary(p => p.Id, p => p.Name);

        var list = rows.Select(o =>
        {
            txnById.TryGetValue(o.SourceId, out var txn);
            string? buyer = o.BuyerName;
            if (string.IsNullOrWhiteSpace(buyer) && txn?.PartyId is int pid && partyNameById.TryGetValue(pid, out var pn))
                buyer = pn;
            return new MoadianQueueRowDto
            {
                Id = o.Id,
                SourceId = o.SourceId,
                SourceType = o.SourceType,
                Operation = o.Operation,
                SubmissionMode = o.SubmissionMode,
                Status = o.Status,
                CreatedAt = o.CreatedAt,
                RefreshedAt = o.RefreshedAt,
                ShopNumber = txn?.Number,
                DocumentDate = txn?.Date,
                BuyerName = buyer,
                InvoiceAmount = o.InvoiceAmount,
                IssueCount = o.IssueCount,
                LastError = o.LastError,
                SentAt = o.SentAt,
                InquiredAt = o.InquiredAt,
                ProviderStatus = o.ProviderStatus,
                ProviderStatusCode = o.ProviderStatusCode,
                ReferenceId = o.ReferenceId,
                ManualSend = o.ManualSend
            };
        })
        .Where(r => string.IsNullOrWhiteSpace(search) ||
                    (r.ShopNumber ?? "").Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    (r.BuyerName ?? "").Contains(search, StringComparison.OrdinalIgnoreCase))
        .ToList();

        return Ok(MoadianShopResult<List<MoadianQueueRowDto>>.Ok(list));
    }

    /// <summary>پیش‌نمایش صورتحساب پیشنهادی برای یک رکورد صف (بدون ذخیره).</summary>
    [HttpGet("queue/{id:long}/preview")]
    public async Task<ActionResult<MoadianShopResult<MoadianDraftInvoice>>> Preview(long id, [FromQuery] string? mode = null)
    {
        var row = await db.MoadianOutbox.FirstOrDefaultAsync(o => o.Id == id);
        if (row is null) return NotFound(MoadianShopResult<MoadianDraftInvoice>.Fail("رکورد صف یافت نشد."));

        var draft = await MoadianQueueValidation.PreviewAsync(db, row, mode);
        if (draft is null) return NotFound(MoadianShopResult<MoadianDraftInvoice>.Fail("سند مبدأ این رکورد یافت نشد."));
        return Ok(MoadianShopResult<MoadianDraftInvoice>.Ok(draft));
    }

    /// <summary>اعتبارسنجی مجدد یک رکورد صف و ذخیرهٔ نتیجه (payload + ایرادها + وضعیت).</summary>
    [HttpPost("queue/{id:long}/validate")]
    public async Task<ActionResult<MoadianShopResult<MoadianDraftInvoice>>> Validate(long id)
    {
        var row = await db.MoadianOutbox.FirstOrDefaultAsync(o => o.Id == id);
        if (row is null) return NotFound(MoadianShopResult<MoadianDraftInvoice>.Fail("رکورد صف یافت نشد."));

        if (row.Status is MoadianShopOutbox.StatusDisabled or MoadianShopOutbox.StatusSkippedBeforeCutover)
            return BadRequest(MoadianShopResult<MoadianDraftInvoice>.Fail(
                "این سند به‌خاطر خاموش‌بودن ارسال یا تاریخ برش در صف نیست؛ ابتدا تنظیمات شرکت را اصلاح کنید."));

        var draft = await MoadianQueueValidation.RefreshAsync(db, row);
        if (draft is null) return NotFound(MoadianShopResult<MoadianDraftInvoice>.Fail("سند مبدأ این رکورد یافت نشد."));
        return Ok(MoadianShopResult<MoadianDraftInvoice>.Ok(draft, row.Status));
    }

    /// <summary>
    /// تغییر حالت ارسال همین سند (تک‌فاکتور ↔ تجمیعی) — تصمیم ADR-6: کاربر در هر سند انتخاب می‌کند.
    /// پس از تغییر، اعتبارسنجی و وضعیت از نو محاسبه می‌شود.
    /// </summary>
    [HttpPost("queue/{id:long}/mode")]
    public async Task<ActionResult<MoadianShopResult<MoadianDraftInvoice>>> SetMode(long id, [FromQuery] string mode)
    {
        var normalized = (mode ?? "").Trim();
        if (normalized is not ("PerInvoice" or "Aggregate"))
            return BadRequest(MoadianShopResult<MoadianDraftInvoice>.Fail("حالت ارسال باید PerInvoice یا Aggregate باشد."));

        var row = await db.MoadianOutbox.FirstOrDefaultAsync(o => o.Id == id);
        if (row is null) return NotFound(MoadianShopResult<MoadianDraftInvoice>.Fail("رکورد صف یافت نشد."));

        if (row.Status is MoadianShopOutbox.StatusSent or MoadianShopOutbox.StatusSending or MoadianShopOutbox.StatusCancelled)
            return BadRequest(MoadianShopResult<MoadianDraftInvoice>.Fail("این سند در وضعیت پایانی است و حالتش تغییر نمی‌کند."));

        row.SubmissionMode = normalized;
        var draft = await MoadianQueueValidation.RefreshAsync(db, row);
        if (draft is null) return NotFound(MoadianShopResult<MoadianDraftInvoice>.Fail("سند مبدأ این رکورد یافت نشد."));

        // تجمیعی: سند به بستهٔ باز همان روز وصل شود (ADR-6).
        if (row.Status == MoadianShopOutbox.StatusAwaitingAggregate)
        {
            var settingsForMode = await MoadianShopSettingsStore.GetAsync(db, row.CompanyId ?? db.ActiveCompanyId);
            await MoadianAggregateService.AssignAwaitingRowsAsync(db, settingsForMode, row.CompanyId);
        }
        return Ok(MoadianShopResult<MoadianDraftInvoice>.Ok(draft,
            normalized == "Aggregate" ? "حالت به تجمیعی تغییر کرد." : "حالت به تک‌فاکتور تغییر کرد."));
    }

    /// <summary>اعتبارسنجی گروهی همهٔ رکوردهای بازِ صف (حداکثر ۵۰۰ رکورد در هر فراخوانی).</summary>
    [HttpPost("queue/validate-all")]
    public async Task<ActionResult<MoadianShopResult<MoadianShopQueueSummaryDto>>> ValidateAll()
    {
        var rows = await db.MoadianOutbox
            .Where(o => o.Status == MoadianShopOutbox.StatusPending
                     || o.Status == MoadianShopOutbox.StatusAwaitingAggregate
                     || o.Status == MoadianShopOutbox.StatusNeedsFix
                     || o.Status == MoadianShopOutbox.StatusFailed)
            .OrderBy(o => o.Id).Take(500).ToListAsync();

        foreach (var row in rows)
            await MoadianQueueValidation.RefreshAsync(db, row);

        return Ok(MoadianShopResult<MoadianShopQueueSummaryDto>.Ok(
            await BuildQueueSummaryAsync(), $"{rows.Count} رکورد اعتبارسنجی شد."));
    }

    /// <summary>
    /// ارسال دستی همین سند به مؤدیان. سوئیچ «ارسال» شرکت باید روشن باشد؛
    /// در غیر این صورت فقط پیام راهنما برمی‌گردد و هیچ درخواستی به سامانه نمی‌رود.
    /// </summary>
    [HttpPost("queue/{id:long}/send")]
    public async Task<ActionResult<MoadianShopResult<MoadianQueueRowDto>>> SendNow(long id)
    {
        var row = await db.MoadianOutbox.FirstOrDefaultAsync(o => o.Id == id);
        if (row is null) return NotFound(MoadianShopResult<MoadianQueueRowDto>.Fail("رکورد صف یافت نشد."));

        var result = await MoadianShopSender.SendAsync(db, row);
        var dto = await ToQueueRowAsync(row);

        if (result.Success) return Ok(MoadianShopResult<MoadianQueueRowDto>.Ok(dto, result.Message));
        return Ok(MoadianShopResult<MoadianQueueRowDto>.Fail(result.Message));
    }

    // ==================== فاز ۶: ارسال دستی از روی فاکتور ====================

    /// <summary>
    /// ارسال یک فاکتور فروش/برگشت از فروش به مؤدیان با فشردن دکمه (حالت «با دکمه»).
    /// <para>
    /// اگر سند قبلاً صف نشده باشد، همین‌جا صف می‌شود (با همان قواعد تاریخ برش و سوئیچ شرکت).
    /// اگر حالت تجمیعی باشد، بستهٔ باز همان روز بسته و ارسال می‌شود.
    /// </para>
    /// <para>
    /// تا <c>SenderEnabled</c> روشن نباشد هیچ چیزی به سامانه نمی‌رود و همین پیام برگردانده می‌شود.
    /// </para>
    /// </summary>
    [HttpPost("sales/{transactionId:int}/send")]
    public async Task<ActionResult<MoadianShopResult<MoadianQueueRowDto>>> SendSale(int transactionId)
    {
        var txn = await db.Transactions.Include(t => t.Lines)
            .FirstOrDefaultAsync(t => t.Id == transactionId);
        if (txn is null) return NotFound(MoadianShopResult<MoadianQueueRowDto>.Fail("سند یافت نشد."));
        if (txn.Type != TransactionType.Sale && txn.Type != TransactionType.SaleReturn)
            return Ok(MoadianShopResult<MoadianQueueRowDto>.Fail("فقط فاکتور فروش و برگشت از فروش به مؤدیان می‌رود."));

        // تا وقتی اتصال مؤدیان برای «شرکت فعال» ثبت نشده، ارسال انجام نمی‌شود
        // (دکمهٔ ارسال در فهرست فاکتورها هم در همین حالت غیرفعال است؛ اینجا مرز نهایی است).
        var (linkReady, linkReason) = await CheckLinkAsync();
        if (!linkReady)
            return Ok(MoadianShopResult<MoadianQueueRowDto>.Fail(
                $"برای شرکت فعال هنوز اتصال مؤدیان ثبت نشده است؛ ابتدا این مورد را در ماژول مؤدیان تکمیل کنید: {linkReason}"));

        var sourceType = txn.Type == TransactionType.SaleReturn
            ? MoadianShopOutbox.SourceSaleReturn
            : MoadianShopOutbox.SourceSale;
        var operation = txn.Type == TransactionType.SaleReturn
            ? MoadianShopOutbox.OpCorrective
            : MoadianShopOutbox.OpIssue;

        var row = await db.MoadianOutbox
            .FirstOrDefaultAsync(o => o.SourceType == sourceType && o.SourceId == txn.Id && o.Operation == operation);

        if (row is null)
        {
            await MoadianShopOutbox.EnqueueForSaleAsync(db, txn, User?.Identity?.Name);
            row = await db.MoadianOutbox
                .FirstOrDefaultAsync(o => o.SourceType == sourceType && o.SourceId == txn.Id && o.Operation == operation);
        }

        if (row is null)
            return Ok(MoadianShopResult<MoadianQueueRowDto>.Fail(
                "این سند در صف مؤدیان قرار نگرفت (ارسال شرکت خاموش است یا سند پیش از تاریخ برش است)."));

        if (row.Status == MoadianShopOutbox.StatusSent)
            return Ok(MoadianShopResult<MoadianQueueRowDto>.Ok(await ToQueueRowAsync(row), "این سند قبلاً به مؤدیان ارسال شده است."));

        if (row.Status is MoadianShopOutbox.StatusDisabled or MoadianShopOutbox.StatusSkippedBeforeCutover
            or MoadianShopOutbox.StatusCancelled)
            return Ok(MoadianShopResult<MoadianQueueRowDto>.Fail(row.LastError ?? "ارسال این سند مجاز نیست."));

        // کاربر دکمه را زده است: از این لحظه تلاش‌های بعدی هم خودکار ادامه پیدا می‌کند.
        row.ManualSend = false;
        row.NextAttemptAt = null;
        await db.SaveChangesAsync();

        // ---------- حالت تجمیعی: بستن و ارسال بستهٔ همان روز ----------
        if (row.Status == MoadianShopOutbox.StatusAwaitingAggregate)
        {
            if (row.AggregateBatchId is not int batchId)
                return Ok(MoadianShopResult<MoadianQueueRowDto>.Ok(await ToQueueRowAsync(row),
                    "این سند در حالت تجمیعی است ولی هنوز به بسته‌ای وصل نشده؛ چند لحظه بعد دوباره تلاش کنید."));

            var batch = await db.MoadianAggregateBatches.FirstOrDefaultAsync(b => b.Id == batchId);
            if (batch is null)
                return Ok(MoadianShopResult<MoadianQueueRowDto>.Fail("بستهٔ تجمیعی این سند یافت نشد."));

            if (batch.Status == MoadianBatchStatus.Open)
            {
                var draft = await MoadianAggregateService.CloseBatchAsync(db, batch);
                if (draft is null || draft.Issues.Any(i => i.IsError))
                    return Ok(MoadianShopResult<MoadianQueueRowDto>.Fail(
                        "بستهٔ تجمیعی این سند ایراد اعتبارسنجی دارد؛ گزارش صف را ببینید."));
            }

            var batchResult = await MoadianAggregateService.SendBatchAsync(db, batch);
            await db.Entry(row).ReloadAsync();
            var batchDto = await ToQueueRowAsync(row);

            return batchResult.Success
                ? Ok(MoadianShopResult<MoadianQueueRowDto>.Ok(batchDto,
                    $"بستهٔ تجمیعی {batch.BatchDate:yyyy-MM-dd} ارسال شد."))
                : Ok(MoadianShopResult<MoadianQueueRowDto>.Fail(batchResult.Message));
        }

        var result = await MoadianShopSender.SendAsync(db, row);
        var dto = await ToQueueRowAsync(row);

        return result.Success
            ? Ok(MoadianShopResult<MoadianQueueRowDto>.Ok(dto, result.Message))
            : Ok(MoadianShopResult<MoadianQueueRowDto>.Fail(result.Message));
    }


    // ==================== فاز ۴: صورتحساب تجمیعی روزانه ====================

    /// <summary>فهرست بسته‌های تجمیعی شرکت فعال.</summary>
    [HttpGet("batches")]
    public async Task<ActionResult<MoadianShopResult<List<MoadianBatchRowDto>>>> GetBatches(
        [FromQuery] string? status = null, [FromQuery] int take = 60)
    {
        take = Math.Clamp(take, 1, 300);
        var q = db.MoadianAggregateBatches.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status) && status != "all")
            q = q.Where(b => b.Status == status);

        // ابتدا از دیتابیس بخوان، بعد نگاشت کن (متد C# در کوئری EF قابل ترجمه نیست).
        var batches = await q.OrderByDescending(b => b.BatchDate).ThenByDescending(b => b.Id)
            .Take(take).ToListAsync();
        var list = batches.Select(ToBatchDto).ToList();
        return Ok(MoadianShopResult<List<MoadianBatchRowDto>>.Ok(list));
    }

    /// <summary>جزئیات یک بسته (ردیف‌های گروه‌بندی‌شده و اسناد عضو).</summary>
    [HttpGet("batches/{id:int}")]
    public async Task<ActionResult<MoadianShopResult<MoadianBatchDetailDto>>> GetBatch(int id)
    {
        var batch = await db.MoadianAggregateBatches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id);
        if (batch is null) return NotFound(MoadianShopResult<MoadianBatchDetailDto>.Fail("بسته یافت نشد."));

        var draft = string.IsNullOrWhiteSpace(batch.LinesJson)
            ? null
            : System.Text.Json.JsonSerializer.Deserialize<MoadianDraftInvoice>(
                batch.LinesJson!, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

        var members = await db.MoadianOutbox.AsNoTracking()
            .Where(o => o.AggregateBatchId == batch.Id)
            .Select(o => new { o.SourceId, o.InvoiceAmount }).ToListAsync();

        var detail = new MoadianBatchDetailDto
        {
            Batch = ToBatchDto(batch),
            Lines = draft?.Lines ?? new(),
            Issues = draft?.Issues ?? new(),
            MemberSourceIds = members.Select(m => m.SourceId).ToList(),
            MembersShopTotal = members.Sum(m => m.InvoiceAmount ?? 0)
        };
        return Ok(MoadianShopResult<MoadianBatchDetailDto>.Ok(detail));
    }

    /// <summary>بستن بستهٔ باز امروز (دکمهٔ «ارسال تجمیعی امروز»).</summary>
    [HttpPost("batches/close-now")]
    public async Task<ActionResult<MoadianShopResult<MoadianBatchRowDto>>> CloseTodayBatch()
    {
        var settings = await MoadianShopSettingsStore.GetAsync(db, db.ActiveCompanyId);
        var cpInfo = await CurrentCpInfoAsync();
        if (cpInfo is null) return NotFound(MoadianShopResult<MoadianBatchRowDto>.Fail("خدمات‌دهندهٔ مؤدیان برای شرکت فعال تعریف نشده است."));

        await MoadianAggregateService.AssignAwaitingRowsAsync(db, settings, db.ActiveCompanyId);

        var day = MoadianAggregateService.EffectiveBatchDate(DateTime.Now, settings.BatchCloseHour);
        var batch = await db.MoadianAggregateBatches
            .Where(b => b.CpInfoId == cpInfo.Id && b.BatchDate == day && b.Status == MoadianBatchStatus.Open)
            .OrderByDescending(b => b.Id).FirstOrDefaultAsync();

        if (batch is null)
            return Ok(MoadianShopResult<MoadianBatchRowDto>.Fail("بستهٔ بازی برای امروز وجود ندارد (هیچ سند تجمیعی در انتظار نیست)."));

        var draft = await MoadianAggregateService.CloseBatchAsync(db, batch);
        var message = draft is null
            ? "بسته بسته شد ولی ردیف قابل ارسالی نداشت."
            : $"بسته بسته شد: {draft.Lines.Count} ردیف تجمیعی، {draft.TotalPayable:N0} ریال.";
        return Ok(MoadianShopResult<MoadianBatchRowDto>.Ok(ToBatchDto(batch), message));
    }

    /// <summary>بستن یک بستهٔ مشخص.</summary>
    [HttpPost("batches/{id:int}/close")]
    public async Task<ActionResult<MoadianShopResult<MoadianBatchRowDto>>> CloseBatch(int id)
    {
        var batch = await db.MoadianAggregateBatches.FirstOrDefaultAsync(b => b.Id == id);
        if (batch is null) return NotFound(MoadianShopResult<MoadianBatchRowDto>.Fail("بسته یافت نشد."));

        var draft = await MoadianAggregateService.CloseBatchAsync(db, batch);
        return Ok(MoadianShopResult<MoadianBatchRowDto>.Ok(ToBatchDto(batch),
            draft is null ? "بسته ردیف قابل ارسالی نداشت." : $"بسته بسته شد ({draft.Lines.Count} ردیف)."));
    }

    /// <summary>ارسال یک بستهٔ بسته‌شده به مؤدیان.</summary>
    [HttpPost("batches/{id:int}/send")]
    public async Task<ActionResult<MoadianShopResult<MoadianBatchRowDto>>> SendBatch(int id)
    {
        var batch = await db.MoadianAggregateBatches.FirstOrDefaultAsync(b => b.Id == id);
        if (batch is null) return NotFound(MoadianShopResult<MoadianBatchRowDto>.Fail("بسته یافت نشد."));

        var result = await MoadianAggregateService.SendBatchAsync(db, batch);
        return Ok(MoadianShopResult<MoadianBatchRowDto>.Ok(ToBatchDto(batch), result.Message));
    }

    private static MoadianBatchRowDto ToBatchDto(MoadianAggregateBatch b) => new()
    {
        Id = b.Id,
        BatchDate = b.BatchDate,
        Status = b.Status,
        PatternCode = b.PatternCode,
        RowCount = b.RowCount,
        LineCount = b.LineCount,
        TotalAmount = b.TotalAmount,
        TaxId = b.TaxId,
        ReferenceId = b.ReferenceId,
        Attempts = b.Attempts,
        LastError = b.LastError,
        ClosedAt = b.ClosedAt,
        SentAt = b.SentAt
    };

    // ==================== فاز ۵: استعلام، تطبیق و سلامت ====================

    /// <summary>استعلام وضعیت یک سند ارسال‌شده از کارپوشه.</summary>
    [HttpPost("queue/{id:long}/inquire")]
    public async Task<ActionResult<MoadianShopResult<MoadianQueueRowDto>>> Inquire(long id)
    {
        var row = await db.MoadianOutbox.FirstOrDefaultAsync(o => o.Id == id);
        if (row is null) return NotFound(MoadianShopResult<MoadianQueueRowDto>.Fail("رکورد صف یافت نشد."));

        var result = await MoadianShopInquiryService.InquireAsync(db, row);
        var dto = await ToQueueRowAsync(row);
        return Ok(result.Ok
            ? MoadianShopResult<MoadianQueueRowDto>.Ok(dto, result.Message)
            : MoadianShopResult<MoadianQueueRowDto>.Fail(result.Message));
    }

    /// <summary>استعلام گروهی اسناد ارسال‌شدهٔ شرکت فعال (حداکثر ۵۰ سند در هر فراخوانی).</summary>
    [HttpPost("queue/inquire-all")]
    public async Task<ActionResult<MoadianShopResult<MoadianShopQueueSummaryDto>>> InquireAll()
    {
        var (checkedCount, failed) = await MoadianShopInquiryService.InquirePendingAsync(db, db.ActiveCompanyId, 50);
        return Ok(MoadianShopResult<MoadianShopQueueSummaryDto>.Ok(
            await BuildQueueSummaryAsync(),
            checkedCount == 0 ? "سندی برای استعلام نبود." : $"{checkedCount} سند استعلام شد (ناموفق: {failed})."));
    }

    /// <summary>استعلام وضعیت صورتحساب یک بستهٔ تجمیعی.</summary>
    [HttpPost("batches/{id:int}/inquire")]
    public async Task<ActionResult<MoadianShopResult<MoadianBatchRowDto>>> InquireBatch(int id)
    {
        var batch = await db.MoadianAggregateBatches.FirstOrDefaultAsync(b => b.Id == id);
        if (batch is null) return NotFound(MoadianShopResult<MoadianBatchRowDto>.Fail("بسته یافت نشد."));
        if (string.IsNullOrWhiteSpace(batch.ReferenceId))
            return Ok(MoadianShopResult<MoadianBatchRowDto>.Fail("این بسته ارسال نشده است."));

        // استعلام بسته با همان مسیر اسناد عضو انجام می‌شود (ReferenceId مشترک است).
        var member = await db.MoadianOutbox.FirstOrDefaultAsync(o => o.AggregateBatchId == batch.Id);
        if (member is null)
            return Ok(MoadianShopResult<MoadianBatchRowDto>.Fail("سند عضوی برای این بسته یافت نشد."));

        var result = await MoadianShopInquiryService.InquireAsync(db, member);
        return Ok(MoadianShopResult<MoadianBatchRowDto>.Ok(ToBatchDto(batch), result.Message));
    }

    /// <summary>گزارش تطبیق فروش‌های فروشگاهی با ارسال‌های مؤدیان در یک بازه.</summary>
    [HttpGet("reports/reconciliation")]
    public async Task<ActionResult<MoadianShopResult<MoadianReconciliationReportDto>>> GetReconciliation(
        [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
    {
        var end = (to ?? DateTime.Today).Date.AddDays(1).AddTicks(-1);
        var start = (from ?? end.AddDays(-30)).Date;

        var sales = await db.Transactions.AsNoTracking()
            .Where(t => t.Type == TransactionType.Sale && t.Date >= start && t.Date <= end)
            .OrderBy(t => t.Date).ThenBy(t => t.Id)
            .Select(t => new { t.Id, t.Number, t.Date, t.PartyId, t.Amount })
            .ToListAsync();

        var txIds = sales.Select(s => s.Id).ToList();
        var rows = await db.MoadianOutbox.AsNoTracking()
            .Where(o => o.SourceType == MoadianShopOutbox.SourceSale && o.Operation == MoadianShopOutbox.OpIssue
                     && txIds.Contains(o.SourceId))
            .ToListAsync();
        var rowBySource = rows.GroupBy(r => r.SourceId).ToDictionary(g => g.Key, g => g.First());

        var partyIds = sales.Where(s => s.PartyId != null).Select(s => s.PartyId!.Value).Distinct().ToList();
        var partyNames = await db.Parties.AsNoTracking()
            .Where(p => partyIds.Contains(p.Id)).Select(p => new { p.Id, p.Name }).ToListAsync();
        var nameById = partyNames.ToDictionary(p => p.Id, p => p.Name);

        var report = new MoadianReconciliationReportDto { From = start, To = end };

        foreach (var sale in sales)
        {
            rowBySource.TryGetValue(sale.Id, out var row);
            var status = row?.Status ?? "NotQueued";
            var item = new MoadianReconciliationRowDto
            {
                TransactionId = sale.Id,
                Number = sale.Number,
                Date = sale.Date,
                BuyerName = sale.PartyId is int pid && nameById.TryGetValue(pid, out var pn) ? pn : null,
                Amount = sale.Amount,
                QueueStatus = row is null ? null : row.Status,
                ProviderStatus = row?.ProviderStatus,
                ProviderStatusCode = row?.ProviderStatusCode,
                ReferenceId = row?.ReferenceId,
                Reason = row is null ? "این سند هیچ رکورد صفی ندارد."
                    : status switch
                    {
                        MoadianShopOutbox.StatusDisabled => "ارسال این شرکت خاموش است.",
                        MoadianShopOutbox.StatusSkippedBeforeCutover => "سند پیش از تاریخ برش است.",
                        MoadianShopOutbox.StatusNeedsFix => row.LastError,
                        MoadianShopOutbox.StatusFailed => row.LastError,
                        _ => null
                    }
            };
            report.Rows.Add(item);

            report.TotalCount++;
            report.TotalAmount += sale.Amount;
            report.CountByStatus.TryGetValue(status, out var c);
            report.CountByStatus[status] = c + 1;
            report.AmountByStatus.TryGetValue(status, out var a);
            report.AmountByStatus[status] = a + sale.Amount;

            if (item.IsSent) { report.SentCount++; report.SentAmount += sale.Amount; }
            else { report.UnsentCount++; report.UnsentAmount += sale.Amount; }
        }

        return Ok(MoadianShopResult<MoadianReconciliationReportDto>.Ok(report));
    }

    /// <summary>سلامت صف و ارسال برای پایش روزانه.</summary>
    [HttpGet("health")]
    public async Task<ActionResult<MoadianShopResult<MoadianShopHealthDto>>> GetHealth()
    {
        var settings = await db.MoadianSettings.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == db.ActiveCompanyId);
        var cpInfo = await CurrentCpInfoAsync();
        var q = db.MoadianOutbox.AsNoTracking();
        var now = DateTime.Now;

        var health = new MoadianShopHealthDto
        {
            SenderEnabled = settings?.SenderEnabled ?? false,
            InquiryEnabled = settings?.InquiryEnabled ?? true,
            CpInfoName = cpInfo?.PersianName,
            HasConnection = cpInfo is not null && await db.ConnectInfos.AsNoTracking()
                .AnyAsync(c => !c.IsDelete && c.CpInfo == cpInfo.Id && c.PrivateKeyPath != null && c.TaxMemoryID != null),

            Pending = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusPending),
            AwaitingAggregate = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusAwaitingAggregate),
            NeedsFix = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusNeedsFix),
            Failed = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusFailed),
            Sent = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusSent),
            SentLast24h = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusSent && o.SentAt > now.AddHours(-24)),
            StuckSending = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusSending && o.LastAttemptAt < now.AddMinutes(-15)),
            ManualPending = await q.CountAsync(o => o.ManualSend &&
                (o.Status == MoadianShopOutbox.StatusPending || o.Status == MoadianShopOutbox.StatusAwaitingAggregate)),

            OldestPendingAt = await q.Where(o => o.Status == MoadianShopOutbox.StatusPending)
                .MinAsync(o => (DateTime?)o.CreatedAt),
            LastSentAt = await q.Where(o => o.SentAt != null).MaxAsync(o => o.SentAt),
            LastInquiredAt = await q.Where(o => o.InquiredAt != null).MaxAsync(o => o.InquiredAt),

            RejectedByBuyer = await q.CountAsync(o => o.ProviderStatusCode == "8"),
            RejectedWithError = await q.CountAsync(o => o.ProviderStatusCode == "5"),
            Confirmed = await q.CountAsync(o => o.ProviderStatusCode == "7"),

            OpenBatches = await db.MoadianAggregateBatches.AsNoTracking()
                .CountAsync(b => b.Status == MoadianBatchStatus.Open),
            OldestOpenBatchDate = await db.MoadianAggregateBatches.AsNoTracking()
                .Where(b => b.Status == MoadianBatchStatus.Open)
                .MinAsync(b => (DateTime?)b.BatchDate)
        };

        return Ok(MoadianShopResult<MoadianShopHealthDto>.Ok(health));
    }

    // ==================== نگاشت کالا و طرف حساب ====================

    /// <summary>اطلاعات پایهٔ مؤدیان برای کشویی‌های نگاشت.</summary>
    [HttpGet("lookups")]
    public async Task<ActionResult<MoadianShopResult<MoadianShopLookupsDto>>> GetLookups()
    {
        var cpInfo = await CurrentCpInfoAsync();
        if (cpInfo is null) return NotFound(MoadianShopResult<MoadianShopLookupsDto>.Fail("خدمات‌دهندهٔ مؤدیان برای شرکت فعال تعریف نشده است."));

        var goods = await db.GoodsOrServices.AsNoTracking()
            .Where(g => !g.IsDelete && g.CpInfo == cpInfo.Id)
            .OrderBy(g => g.Name).Take(2000)
            .Select(g => new MoadianLookupItem { Id = g.Id, Name = g.Name ?? "", Code = g.UniqueIdentifier, Extra = g.UnitOfMeasurement })
            .ToListAsync();

        var customers = await db.Customers.AsNoTracking()
            .Where(c => !c.IsDelete && c.CpInfoId == cpInfo.Id)
            .OrderBy(c => c.Name).Take(2000)
            .Select(c => new MoadianLookupItem { Id = c.Id, Name = c.Name ?? "", Code = c.NationalID, Extra = c.EconomicNumber })
            .ToListAsync();

        var units = await db.UnitOfMeasurements.AsNoTracking()
            .Where(u => !u.IsDelete && (u.CpInfo == cpInfo.Id || u.CpInfo == null))
            .OrderBy(u => u.Name).Take(500)
            .Select(u => new MoadianLookupItem { Id = u.Id, Name = u.Name ?? "", Code = u.Code })
            .ToListAsync();

        return Ok(MoadianShopResult<MoadianShopLookupsDto>.Ok(new MoadianShopLookupsDto
        {
            Goods = goods, Customers = customers, Units = units
        }));
    }

    /// <summary>
    /// هم‌گام‌سازی فهرست کالا/خدمت و واحد سنجش از سامانهٔ مؤدیان (سرویس GET_SERVICE_STUFF_LIST).
    /// پس از اجرا، فرم کالا کدها را از همین اطلاعات پایه جست‌وجو می‌کند.
    /// </summary>
    [HttpPost("codes/sync")]
    public async Task<ActionResult<MoadianShopResult<MoadianShopStuffSync.SyncResult>>> SyncCodes(
        [FromQuery] int pages = 3, [FromQuery] int size = 100)
    {
        var cpInfo = await CurrentCpInfoAsync();
        if (cpInfo is null) return NotFound(MoadianShopResult<MoadianShopStuffSync.SyncResult>.Fail("خدمات‌دهندهٔ مؤدیان برای شرکت فعال تعریف نشده است."));

        var result = await MoadianShopStuffSync.SyncAsync(db, cpInfo.Id, pages, size);
        return Ok(result.Success
            ? MoadianShopResult<MoadianShopStuffSync.SyncResult>.Ok(result, result.Message)
            : MoadianShopResult<MoadianShopStuffSync.SyncResult>.Fail(result.Message));
    }

    /// <summary>فهرست کالاها با وضعیت نگاشت.</summary>
    [HttpGet("maps/goods")]
    public async Task<ActionResult<MoadianShopResult<List<MoadianGoodsMapRowDto>>>> GetGoodsMaps(
        [FromQuery] string? search = null, [FromQuery] bool onlyNotReady = false, [FromQuery] int take = 300)
    {
        take = Math.Clamp(take, 1, 1000);
        var cpInfo = await CurrentCpInfoAsync();
        if (cpInfo is null) return NotFound(MoadianShopResult<List<MoadianGoodsMapRowDto>>.Fail("خدمات‌دهندهٔ مؤدیان برای شرکت فعال تعریف نشده است."));

        var q = db.Products.AsNoTracking().Where(p => p.IsActive || p.TaxCode != null);
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(p => p.Name.Contains(search) || (p.TaxCode != null && p.TaxCode.Contains(search)));

        var products = await q.OrderBy(p => p.Name).Take(take)
            .Select(p => new { p.Id, p.Name, p.Unit, p.IsService })
            .ToListAsync();

        var settings = await MoadianShopSettingsStore.GetAsync(db, db.ActiveCompanyId);
        var resolutions = await MoadianMappingResolver.ResolveGoodsAsync(
            db, cpInfo.Id, products.Select(p => p.Id).ToList(), settings.GenericServiceCode);
        var productIdsForMaps = products.Select(p => p.Id).ToList();
        var maps = await db.MoadianGoodsMaps.AsNoTracking()
            .Where(m => productIdsForMaps.Contains(m.ProductId))
            .ToListAsync();
        var mapByProduct = maps.GroupBy(m => m.ProductId).ToDictionary(g => g.Key, g => g.First());

        var rows = products.Select(p =>
        {
            resolutions.TryGetValue(p.Id, out var res);
            mapByProduct.TryGetValue(p.Id, out var map);
            return new MoadianGoodsMapRowDto
            {
                ProductId = p.Id,
                ProductName = p.Name,
                ProductUnit = p.Unit,
                IsService = p.IsService,
                GoodsOrServiceId = res?.GoodsOrServiceId,
                IrcCode = res?.Irc,
                UnitCode = res?.UnitCode,
                TaxName = res?.Name,
                IrcSource = res?.IrcSource ?? "none",
                UnitSource = res?.UnitSource ?? "none"
            };
        })
        .Where(r => !onlyNotReady || !r.IsReady)
        .ToList();

        return Ok(MoadianShopResult<List<MoadianGoodsMapRowDto>>.Ok(rows));
    }

    /// <summary>ذخیرهٔ نگاشت یک کالا (ایجاد/به‌روزرسانی/حذف نگاشت با مقادیر خالی).</summary>
    [HttpPut("maps/goods")]
    public async Task<ActionResult<MoadianShopResult<MoadianGoodsMapRowDto>>> SaveGoodsMap([FromBody] MoadianGoodsMapInput input)
    {
        if (input is null || input.ProductId <= 0)
            return BadRequest(MoadianShopResult<MoadianGoodsMapRowDto>.Fail("کالا انتخاب نشده است."));

        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == input.ProductId);
        if (product is null) return NotFound(MoadianShopResult<MoadianGoodsMapRowDto>.Fail("کالا یافت نشد."));

        var map = await db.MoadianGoodsMaps.FirstOrDefaultAsync(m => m.ProductId == input.ProductId);
        var hasValue = input.GoodsOrServiceId is > 0
                       || !string.IsNullOrWhiteSpace(input.IrcCode)
                       || !string.IsNullOrWhiteSpace(input.UnitCode)
                       || !string.IsNullOrWhiteSpace(input.TaxName);

        if (!hasValue)
        {
            // خالی‌کردن فرم = حذف نگاشت و برگشت به شناسهٔ خود کالا
            if (map is not null) db.MoadianGoodsMaps.Remove(map);
            await db.SaveChangesAsync();
            return Ok(MoadianShopResult<MoadianGoodsMapRowDto>.Ok(
                new MoadianGoodsMapRowDto { ProductId = product.Id, ProductName = product.Name }, "نگاشت حذف شد."));
        }

        map ??= new MoadianGoodsMap { ProductId = input.ProductId };
        if (map.Id == 0) db.MoadianGoodsMaps.Add(map);

        map.GoodsOrServiceId = input.GoodsOrServiceId is > 0 ? input.GoodsOrServiceId : null;
        map.IrcCode = Clean(input.IrcCode, 20);
        map.UnitCode = Clean(input.UnitCode, 20);
        map.TaxName = Clean(input.TaxName, 200);
        map.UpdatedAt = DateTime.Now;
        await db.SaveChangesAsync();

        // صف‌های نیازمند اصلاحِ همین کالا خودکار بازبینی می‌شوند (حداکثر ۵۰ سند)
        await RevalidateAffectedAsync(input.ProductId);
        return Ok(MoadianShopResult<MoadianGoodsMapRowDto>.Ok(null, "نگاشت کالا ذخیره شد."));
    }

    /// <summary>فهرست طرف حساب‌ها با وضعیت نگاشت.</summary>
    [HttpGet("maps/parties")]
    public async Task<ActionResult<MoadianShopResult<List<MoadianPartyMapRowDto>>>> GetPartyMaps(
        [FromQuery] string? search = null, [FromQuery] bool onlyNotReady = false, [FromQuery] int take = 300)
    {
        take = Math.Clamp(take, 1, 1000);
        var cpInfo = await CurrentCpInfoAsync();
        if (cpInfo is null) return NotFound(MoadianShopResult<List<MoadianPartyMapRowDto>>.Fail("خدمات‌دهندهٔ مؤدیان برای شرکت فعال تعریف نشده است."));

        var q = db.Parties.AsNoTracking().Where(p => p.Type == PartyType.Customer);
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(p => p.Name.Contains(search) || (p.TaxId != null && p.TaxId.Contains(search)));

        var parties = await q.OrderBy(p => p.Name).Take(take).ToListAsync();
        var ids = parties.Select(p => p.Id).ToList();
        var maps = await db.MoadianPartyMaps.AsNoTracking().Where(m => ids.Contains(m.PartyId)).ToListAsync();
        var mapByParty = maps.GroupBy(m => m.PartyId).ToDictionary(g => g.Key, g => g.First());

        // کل مشتریان مؤدیان یک‌بار خوانده می‌شوند تا حل نگاشت ۳۰۰ طرف حساب به N+1 تبدیل نشود.
        var customers = await db.Customers.AsNoTracking()
            .Where(c => !c.IsDelete && c.CpInfoId == cpInfo.Id).ToListAsync();
        var customersById = customers.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
        var customersByNationalId = customers
            .Where(c => !string.IsNullOrWhiteSpace(c.NationalID))
            .GroupBy(c => c.NationalID!.Trim())
            .ToDictionary(g => g.Key, g => g.First());

        var rows = new List<MoadianPartyMapRowDto>();
        foreach (var party in parties)
        {
            mapByParty.TryGetValue(party.Id, out var map);

            Customer? customer = null;
            if (map?.CustomerId is int customerId) customersById.TryGetValue(customerId, out customer);
            if (customer is null && !string.IsNullOrWhiteSpace(party.TaxId))
                customersByNationalId.TryGetValue(party.TaxId!.Trim(), out customer);

            var nationalId = Clean(map?.NationalId, 20) ?? Clean(customer?.NationalID, 20) ?? Clean(party.TaxId, 20);
            var economicCode = Clean(map?.EconomicCode, 20) ?? Clean(customer?.EconomicNumber, 20);
            var personType = Clean(map?.PersonType, 30) ?? Clean(customer?.Type, 30);
            var postalCode = Clean(map?.PostalCode, 20) ?? Clean(customer?.PostalCode, 20) ?? Clean(party.PostalCode, 20);
            var source = !string.IsNullOrWhiteSpace(map?.NationalId) ? "map"
                : !string.IsNullOrWhiteSpace(customer?.NationalID) ? "customer"
                : !string.IsNullOrWhiteSpace(party.TaxId) ? "party" : "none";

            var row = new MoadianPartyMapRowDto
            {
                PartyId = party.Id,
                PartyName = party.Name,
                Phone = party.Phone,
                CustomerId = customer?.Id,
                EconomicCode = economicCode,
                NationalId = nationalId,
                PersonType = personType,
                PostalCode = postalCode,
                NationalIdSource = source,
                IsReady = MoadianInvoiceRules.ValidateBuyerIdentity(
                    personType ?? MoadianPersonType.Real, nationalId, economicCode, 1) is null
            };
            rows.Add(row);
        }

        if (onlyNotReady) rows = rows.Where(r => !r.IsReady).ToList();
        return Ok(MoadianShopResult<List<MoadianPartyMapRowDto>>.Ok(rows));
    }

    /// <summary>ذخیرهٔ نگاشت یک طرف حساب.</summary>
    [HttpPut("maps/parties")]
    public async Task<ActionResult<MoadianShopResult<MoadianPartyMapRowDto>>> SavePartyMap([FromBody] MoadianPartyMapInput input)
    {
        if (input is null || input.PartyId <= 0)
            return BadRequest(MoadianShopResult<MoadianPartyMapRowDto>.Fail("طرف حساب انتخاب نشده است."));

        var party = await db.Parties.FirstOrDefaultAsync(p => p.Id == input.PartyId);
        if (party is null) return NotFound(MoadianShopResult<MoadianPartyMapRowDto>.Fail("طرف حساب یافت نشد."));

        var map = await db.MoadianPartyMaps.FirstOrDefaultAsync(m => m.PartyId == input.PartyId);
        var hasValue = input.CustomerId is > 0
                       || !string.IsNullOrWhiteSpace(input.EconomicCode)
                       || !string.IsNullOrWhiteSpace(input.NationalId)
                       || !string.IsNullOrWhiteSpace(input.PersonType)
                       || !string.IsNullOrWhiteSpace(input.PostalCode);

        if (!hasValue)
        {
            if (map is not null) db.MoadianPartyMaps.Remove(map);
            await db.SaveChangesAsync();
            return Ok(MoadianShopResult<MoadianPartyMapRowDto>.Ok(null, "نگاشت حذف شد."));
        }

        var personType = Clean(input.PersonType, 30);
        if (personType is not null && !MoadianPersonType.All.Contains(personType))
            return BadRequest(MoadianShopResult<MoadianPartyMapRowDto>.Fail(
                $"نوع شخص «{personType}» مجاز نیست؛ یکی از: {string.Join("، ", MoadianPersonType.All)}"));

        map ??= new MoadianPartyMap { PartyId = input.PartyId };
        if (map.Id == 0) db.MoadianPartyMaps.Add(map);

        map.CustomerId = input.CustomerId is > 0 ? input.CustomerId : null;
        map.EconomicCode = Clean(input.EconomicCode, 20);
        map.NationalId = Clean(input.NationalId, 20);
        map.PersonType = personType;
        map.PostalCode = Clean(input.PostalCode, 20);
        map.TaxAddress = Clean(input.TaxAddress, 250);
        map.UpdatedAt = DateTime.Now;
        await db.SaveChangesAsync();

        await RevalidateAffectedPartyAsync(input.PartyId);
        return Ok(MoadianShopResult<MoadianPartyMapRowDto>.Ok(null, "نگاشت طرف حساب ذخیره شد."));
    }

    /// <summary>پیوند خودکار: کالاها بر اساس شناسهٔ کالای ثبت‌شده و مشتریان بر اساس کد ملی/شناسهٔ ملی.</summary>
    [HttpPost("maps/auto-link")]
    public async Task<ActionResult<MoadianShopResult<MoadianAutoLinkResultDto>>> AutoLink()
    {
        var cpInfo = await CurrentCpInfoAsync();
        if (cpInfo is null) return NotFound(MoadianShopResult<MoadianAutoLinkResultDto>.Fail("خدمات‌دهندهٔ مؤدیان برای شرکت فعال تعریف نشده است."));

        var result = new MoadianAutoLinkResultDto();

        var goods = await db.GoodsOrServices.AsNoTracking()
            .Where(g => !g.IsDelete && g.CpInfo == cpInfo.Id && g.UniqueIdentifier != null)
            .ToListAsync();
        var goodsByIrc = goods
            .Where(g => !string.IsNullOrWhiteSpace(g.UniqueIdentifier))
            .GroupBy(g => g.UniqueIdentifier!.Trim())
            .ToDictionary(g => g.Key, g => g.First().Id);

        var products = await db.Products.AsNoTracking()
            .Where(p => p.TaxCode != null && p.TaxCode != "")
            .Select(p => new { p.Id, p.TaxCode })
            .ToListAsync();
        var existingGoodsMaps = (await db.MoadianGoodsMaps.ToListAsync()).GroupBy(m => m.ProductId)
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var product in products)
        {
            if (existingGoodsMaps.ContainsKey(product.Id)) continue;
            if (!goodsByIrc.TryGetValue(product.TaxCode!.Trim(), out var goodsId)) { result.GoodsUnmatched++; continue; }
            db.MoadianGoodsMaps.Add(new MoadianGoodsMap { ProductId = product.Id, GoodsOrServiceId = goodsId, UpdatedAt = DateTime.Now });
            result.GoodsLinked++;
        }

        var customers = await db.Customers.AsNoTracking()
            .Where(c => !c.IsDelete && c.CpInfoId == cpInfo.Id && c.NationalID != null)
            .ToListAsync();
        var customerByNationalId = customers
            .Where(c => !string.IsNullOrWhiteSpace(c.NationalID))
            .GroupBy(c => c.NationalID!.Trim())
            .ToDictionary(g => g.Key, g => g.First().Id);

        var parties = await db.Parties.AsNoTracking()
            .Where(p => p.Type == PartyType.Customer && p.TaxId != null && p.TaxId != "")
            .Select(p => new { p.Id, p.TaxId })
            .ToListAsync();
        var existingPartyMaps = (await db.MoadianPartyMaps.ToListAsync()).GroupBy(m => m.PartyId)
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var party in parties)
        {
            if (existingPartyMaps.ContainsKey(party.Id)) continue;
            if (!customerByNationalId.TryGetValue(party.TaxId!.Trim(), out var customerId)) { result.PartiesUnmatched++; continue; }
            db.MoadianPartyMaps.Add(new MoadianPartyMap { PartyId = party.Id, CustomerId = customerId, UpdatedAt = DateTime.Now });
            result.PartiesLinked++;
        }

        await db.SaveChangesAsync();
        result.Message = $"{result.GoodsLinked} کالا و {result.PartiesLinked} طرف حساب پیوند خودکار شدند؛ " +
                         $"{result.GoodsUnmatched} کالا و {result.PartiesUnmatched} طرف حساب هم‌شناسه پیدا نکردند.";
        return Ok(MoadianShopResult<MoadianAutoLinkResultDto>.Ok(result, result.Message));
    }

    // ==================== کمکی‌های خصوصی ====================

    private async Task<MoadianQueueRowDto> ToQueueRowAsync(MoadianOutbox row)
    {
        var txn = await db.Transactions.AsNoTracking().FirstOrDefaultAsync(t => t.Id == row.SourceId);
        var buyer = row.BuyerName;
        if (string.IsNullOrWhiteSpace(buyer) && txn?.PartyId is int pid)
            buyer = await db.Parties.Where(p => p.Id == pid).Select(p => p.Name).FirstOrDefaultAsync();
        return new MoadianQueueRowDto
        {
            Id = row.Id,
            SourceId = row.SourceId,
            SourceType = row.SourceType,
            Operation = row.Operation,
            SubmissionMode = row.SubmissionMode,
            Status = row.Status,
            CreatedAt = row.CreatedAt,
            RefreshedAt = row.RefreshedAt,
            ShopNumber = txn?.Number,
            DocumentDate = txn?.Date,
            BuyerName = buyer,
            InvoiceAmount = row.InvoiceAmount,
            IssueCount = row.IssueCount,
            LastError = row.LastError,
            SentAt = row.SentAt,
            InquiredAt = row.InquiredAt,
            ProviderStatus = row.ProviderStatus,
            ProviderStatusCode = row.ProviderStatusCode,
            ReferenceId = row.ReferenceId,
            ManualSend = row.ManualSend
        };
    }

    private Task<CpInfo?> CurrentCpInfoAsync()
        => db.CPInfos.AsNoTracking()
            .Where(c => !c.IsDelete && c.CompanyId == db.ActiveCompanyId)
            .OrderBy(c => c.Id).FirstOrDefaultAsync();

    private async Task RevalidateAffectedAsync(int productId)
    {
        var sourceIds = await db.Transactions.AsNoTracking()
            .Where(t => t.Lines.Any(l => l.ProductId == productId))
            .OrderByDescending(t => t.Id).Take(20).Select(t => t.Id).ToListAsync();

        var rows = await db.MoadianOutbox
            .Where(o => sourceIds.Contains(o.SourceId)
                     && (o.Status == MoadianShopOutbox.StatusNeedsFix
                      || o.Status == MoadianShopOutbox.StatusPending
                      || o.Status == MoadianShopOutbox.StatusAwaitingAggregate))
            .Take(50).ToListAsync();

        foreach (var row in rows)
            await MoadianQueueValidation.RefreshAsync(db, row);
    }

    private async Task RevalidateAffectedPartyAsync(int partyId)
    {
        var sourceIds = await db.Transactions.AsNoTracking()
            .Where(t => t.PartyId == partyId)
            .OrderByDescending(t => t.Id).Take(20).Select(t => t.Id).ToListAsync();

        var rows = await db.MoadianOutbox
            .Where(o => sourceIds.Contains(o.SourceId)
                     && (o.Status == MoadianShopOutbox.StatusNeedsFix
                      || o.Status == MoadianShopOutbox.StatusPending
                      || o.Status == MoadianShopOutbox.StatusAwaitingAggregate))
            .Take(50).ToListAsync();

        foreach (var row in rows)
            await MoadianQueueValidation.RefreshAsync(db, row);
    }

    private async Task<MoadianShopQueueSummaryDto> BuildQueueSummaryAsync()
    {
        var q = db.MoadianOutbox.AsNoTracking();
        return new MoadianShopQueueSummaryDto
        {
            Total = await q.CountAsync(),
            Pending = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusPending),
            AwaitingAggregate = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusAwaitingAggregate),
            Sending = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusSending),
            Sent = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusSent),
            NeedsFix = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusNeedsFix),
            Failed = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusFailed),
            Cancelled = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusCancelled),
            Disabled = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusDisabled),
            SkippedBeforeCutover = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusSkippedBeforeCutover),
            SentLast24h = await q.CountAsync(o => o.Status == MoadianShopOutbox.StatusSent &&
                                                  o.SentAt != null && o.SentAt > DateTime.Now.AddHours(-24)),
            SenderActive = await db.MoadianSettings.AsNoTracking()
                .Where(s => s.CompanyId == db.ActiveCompanyId).Select(s => s.SenderEnabled).FirstOrDefaultAsync()
        };
    }

    private static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var t = value.Trim();
        return t.Length <= max ? t : t[..max];
    }

    private static MoadianShopSettingsDto ToDto(MoadianSettings s) => new()
    {
        Id = s.Id,
        CompanyId = s.CompanyId,
        Enabled = s.Enabled,
        CutoverDate = s.CutoverDate,
        DefaultMode = s.DefaultMode,
        InvoicePattern = s.InvoicePattern,
        AggregatePattern = s.AggregatePattern,
        GenericServiceCode = s.GenericServiceCode,
        BatchCloseHour = s.BatchCloseHour,
        SenderEnabled = s.SenderEnabled,
        MaxAttempts = s.MaxAttempts,
        SendIntervalSeconds = s.SendIntervalSeconds,
        AutoCreateTaxGoods = s.AutoCreateTaxGoods,
        InquiryEnabled = s.InquiryEnabled,
        InquiryIntervalMinutes = s.InquiryIntervalMinutes,
        SendMode = s.SendMode,
        RetailInvoicePattern = s.RetailInvoicePattern,
        EnforceProductMoadianFields = s.EnforceProductMoadianFields,
        EnforcePartyMoadianFields = s.EnforcePartyMoadianFields
    };
}
