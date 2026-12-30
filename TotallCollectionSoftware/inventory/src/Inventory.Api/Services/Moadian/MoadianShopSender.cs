using Inventory.Api.Data;
using Inventory.Shared.Dtos.Moadian;
using Microsoft.EntityFrameworkCore;
using TaxCollectData.Library.Abstraction;
using TaxCollectData.Library.Business;
using TaxCollectData.Library.Dto.Config;
using TaxCollectData.Library.Dto.Content;
using TaxCollectData.Library.Dto.Properties;
using TaxCollectData.Library.Enums;

namespace Inventory.Api.Services.Moadian;

/// <summary>نتیجهٔ یک تلاش ارسال.</summary>
public sealed class MoadianShopSendResult
{
    public bool Success { get; init; }
    /// <summary>خطای گذرا (شبکه/سامانه) → تلاش مجدد مجاز است.</summary>
    public bool Retryable { get; init; }
    /// <summary>ارسال انجام نشد چون شرایطش نبود (خاموش، کلید ناقص، سند ناقص) و نباید تلاش مجدد شود.</summary>
    public bool Skipped { get; init; }
    public string Message { get; init; } = "";
    public string? ReferenceId { get; init; }
    public string? TaxId { get; init; }
    public int? MoadianInvoiceId { get; init; }

    public static MoadianShopSendResult Skip(string message) => new() { Skipped = true, Message = message };
    public static MoadianShopSendResult Fail(string message, bool retryable) => new() { Message = message, Retryable = retryable };
}

/// <summary>
/// ارسال‌کنندهٔ واقعی فاکتور فروشگاهی به سامانهٔ مؤدیان (فاز ۳).
/// <para>
/// چرا از <c>ConnectService.SendInvoiceAsync</c> استفاده نمی‌شود؟ چون آن مسیر به
/// <c>HttpContext</c> (شرکت فعال/مجوز) وابسته است و در سرویس پس‌زمینه وجود ندارد؛
/// همچنین SDK یک نمونهٔ <b>سراسری</b> است، پس همهٔ ارسال‌ها با یک قفل سراسری سریال می‌شوند
/// تا کلید/گواهی دو شرکت هرگز با هم قاطی نشود.
/// </para>
/// <para>
/// ترتیب کار: نگاشت‌ها و payload تازه ساخته می‌شوند → اگر ایرادی باشد ارسال نمی‌شود →
/// رکورد صورتحساب مؤدیان (سریال) ساخته می‌شود → taxid و inno از همان سریال ساخته می‌شوند →
/// بسته ارسال می‌شود → ReferenceId و taxid روی صف و سند ذخیره می‌شوند.
/// </para>
/// </summary>
/// <summary>پارامترهای سرصفحهٔ صورتحساب که بین «فروش»، «برگشت از فروش» و «تجمیعی» فرق می‌کند.</summary>
public sealed class MoadianSendOptions
{
    /// <summary>الگوی صورتحساب (فیلد inp). فروش عادی = ۱؛ تجمیعی از تنظیمات می‌آید.</summary>
    public int Inp { get; init; } = 1;

    /// <summary>نوع صورتحساب (فیلد ins): ۱ اصل، ۲ اصلاحی، ۳ ابطالی، ۴ برگشت از فروش.</summary>
    public int Ins { get; init; } = 1;

    /// <summary>شناسهٔ مالیاتی صورتحساب مرجع (فیلد irtaxid) — فقط برای اصلاحی/ابطالی/برگشت.</summary>
    public string? ReferenceTaxId { get; init; }
}

public static class MoadianShopSender
{
    /// <summary>قفل سراسری SDK — یک نمونهٔ TaxApiService.Instance برای همهٔ شرکت‌ها مشترک است.</summary>
    private static readonly SemaphoreSlim SdkGate = new(1, 1);

    /// <summary>تلاش برای ارسال یک رکورد صف. هیچ‌گاه throw نمی‌کند.</summary>
    public static async Task<MoadianShopSendResult> SendAsync(AppDbContext db, MoadianOutbox row)
    {
        try
        {
            var settings = await MoadianShopSettingsStore.GetAsync(db, row.CompanyId ?? db.ActiveCompanyId);
            if (!settings.SenderEnabled)
                return MoadianShopSendResult.Skip("ارسال به مؤدیان برای این شرکت خاموش است (تنظیمات ← سوئیچ ارسال).");

            if (row.Status is MoadianShopOutbox.StatusSent or MoadianShopOutbox.StatusSending
                or MoadianShopOutbox.StatusCancelled)
                return MoadianShopSendResult.Skip("این سند در وضعیت پایانی است.");

            if (row.Operation is not (MoadianShopOutbox.OpIssue or MoadianShopOutbox.OpCorrective))
                return MoadianShopSendResult.Skip($"عملیات «{row.Operation}» در این نسخه ارسال نمی‌شود.");

            var txn = await db.Transactions.Include(t => t.Lines).FirstOrDefaultAsync(t => t.Id == row.SourceId);
            if (txn is null) return MoadianShopSendResult.Skip("سند مبدأ یافت نشد.");

            var companyId = row.CompanyId ?? txn.CompanyId ?? db.ActiveCompanyId;

            // ---------- ۱) خدمات‌دهنده و اتصال ----------
            var cpInfo = await db.CPInfos.FirstOrDefaultAsync(c => !c.IsDelete && c.Id == row.CpInfoId)
                         ?? await db.CPInfos.Where(c => !c.IsDelete && c.CompanyId == companyId).OrderBy(c => c.Id).FirstOrDefaultAsync();
            if (cpInfo is null) return MoadianShopSendResult.Skip("خدمات‌دهندهٔ مؤدیان برای این شرکت تعریف نشده است.");

            var connection = await db.ConnectInfos.Where(c => !c.IsDelete && c.CpInfo == cpInfo.Id)
                .OrderByDescending(c => c.Id).FirstOrDefaultAsync();
            if (connection is null || string.IsNullOrWhiteSpace(connection.TaxMemoryID) ||
                string.IsNullOrWhiteSpace(connection.PrivateKeyPath) || string.IsNullOrWhiteSpace(connection.WebServiceAddress))
                return MoadianShopSendResult.Skip("اطلاعات اتصال (شناسهٔ حافظه/کلید/آدرس سرویس) این شرکت کامل نیست.");

            var keyPath = MoadianKeyPath.Resolve(cpInfo.PersianName, cpInfo.Id, connection.PrivateKeyPath!);
            if (!System.IO.File.Exists(keyPath))
                return MoadianShopSendResult.Skip("فایل کلید خصوصی روی سرور یافت نشد؛ کلید را دوباره بارگذاری کنید.");

            // ---------- ۲) payload تازه (اگر ایراد دارد اصلاً نمی‌فرستیم) ----------
            var draft = await MoadianPayloadBuilder.BuildAsync(db, txn, settings, row.SubmissionMode);
            MoadianQueueValidation.Apply(row, txn, draft);
            if (!draft.IsReady)
            {
                // نتیجهٔ اعتبارسنجی (وضعیت NeedsFix + فهرست ایرادها) روی صف ذخیره شود.
                await db.SaveChangesAsync();
                return MoadianShopSendResult.Skip("سند ایراد اعتبارسنجی دارد: " +
                    string.Join(" • ", draft.Issues.Where(i => i.IsError).Take(3).Select(i => i.Message)));
            }

            // ---------- ۳) قلم اطلاعات پایهٔ مؤدیان برای هر ردیف ----------
            var goodsFix = settings.AutoCreateTaxGoods
                ? await EnsureTaxGoodsAsync(db, cpInfo.Id, draft)
                : null;
            if (goodsFix is not null) return MoadianShopSendResult.Skip(goodsFix);
            if (draft.Lines.Any(l => l.GoodsOrServiceId is not > 0))
                return MoadianShopSendResult.Skip("برای بعضی ردیف‌ها قلم اطلاعات پایهٔ مؤدیان وجود ندارد؛ از «نقشهٔ نگاشت» پیوند دهید.");

            // ---------- ۴) رکورد صورتحساب مؤدیان (سریال taxid) ----------
            var invoice = await EnsureInvoiceAsync(db, row, txn, cpInfo, draft, connection.TaxMemoryID!,
                row.Operation == MoadianShopOutbox.OpCorrective);
            if (invoice is null) return MoadianShopSendResult.Skip("ساخت رکورد صورتحساب مؤدیان ناموفق بود.");

            // ---------- برگشت از فروش: شناسهٔ مالیاتی صورتحساب اصلی لازم است ----------
            var options = new MoadianSendOptions { Inp = 1, Ins = 1 };
            if (row.Operation == MoadianShopOutbox.OpCorrective)
            {
                var originalRef = txn.ReturnOfOrderId is int originalTxnId
                    ? await db.MoadianOutbox.AsNoTracking().FirstOrDefaultAsync(o =>
                        o.SourceType == MoadianShopOutbox.SourceSale && o.SourceId == originalTxnId &&
                        o.Operation == MoadianShopOutbox.OpIssue)
                    : null;

                if (originalRef is null || originalRef.Status != MoadianShopOutbox.StatusSent ||
                    string.IsNullOrWhiteSpace(originalRef.TaxId))
                    return MoadianShopSendResult.Skip(
                        "صورتحساب اصلی این برگشت هنوز به مؤدیان ارسال نشده است؛ ابتدا سند فروش اصلی ارسال شود.");

                row.ReferenceTaxId = originalRef.TaxId;
                // برگشت از فروش با ins=4 و ارجاع به taxid اصلی می‌رود (همان قاعدهٔ مسیر دستی).
                options = new MoadianSendOptions { Inp = 1, Ins = 4, ReferenceTaxId = originalRef.TaxId };
            }

            // ---------- ۵) ارسال واقعی (سریال، تحت قفل سراسری) ----------
            // قفل وضعیت: جلوی برداشتن دوبارهٔ همین سند توسط ارسال دستی/پس‌زمینه را می‌گیرد.
            row.Status = MoadianShopOutbox.StatusSending;
            row.LastAttemptAt = DateTime.Now;
            if (txn.MoadianStatus is not null) txn.MoadianStatus = MoadianShopOutbox.StatusSending;
            await db.SaveChangesAsync();

            await SdkGate.WaitAsync();
            MoadianShopSendResult result;
            try
            {
                result = await SendCoreAsync(db, invoice, cpInfo, connection, keyPath, draft, options);
            }
            finally { SdkGate.Release(); }

            if (!result.Success) return await MarkFailure(db, row, result.Message, result.Retryable);

            // ---------- موفق: صف و سند فروشگاهی هم‌گام می‌شوند ----------
            row.Status = MoadianShopOutbox.StatusSent;
            row.TaxId = result.TaxId;
            row.ReferenceId = result.ReferenceId;
            row.Attempts += 1;
            row.LastAttemptAt = DateTime.Now;
            row.SentAt = DateTime.Now;
            row.NextAttemptAt = null;
            row.LastError = null;
            row.IssueCount = 0;
            row.MoadianInvoiceId = invoice.Id;
            txn.MoadianInvoiceId = invoice.Id;
            txn.MoadianStatus = MoadianShopOutbox.StatusSent;
            await db.SaveChangesAsync();
            return result;
        }
        catch (Exception ex)
        {
            // اگر خطا بعد از قفل‌شدن وضعیت رخ داده باشد، سند نباید «در حال ارسال» بماند.
            try
            {
                if (row.Status == MoadianShopOutbox.StatusSending)
                {
                    row.Status = MoadianShopOutbox.StatusPending;
                    row.LastError = "خطای غیرمنتظره پیش از ارسال: " + ex.Message;
                    await db.SaveChangesAsync();
                }
            }
            catch { /* ثبت خطای وضعیت هم نباید خودش خطا بدهد */ }
            return MoadianShopSendResult.Fail($"خطای غیرمنتظره در ارسال: {ex.Message}", true);
        }
    }

    // ==================== ساخت رکورد صورتحساب ====================
    private static async Task<Invoice?> EnsureInvoiceAsync(
        AppDbContext db, MoadianOutbox row, Transaction txn, CpInfo cpInfo,
        MoadianDraftInvoice draft, string taxMemoryId, bool isReturn)
    {
        if (row.MoadianInvoiceId is int existingId)
        {
            var existing = await db.Invoices.FirstOrDefaultAsync(i => i.Id == existingId && !i.IsDelete);
            if (existing is not null) return existing;
        }

        // همان سند فروشگاهی قبلاً رکورد صورتحساب گرفته است؟ (کلید یکتا: CpInfo + ImportReference)
        var importReference = $"SHOP-{row.SourceType}-{row.SourceId}";
        var previous = await db.Invoices.FirstOrDefaultAsync(i => !i.IsDelete && i.CpInfo == cpInfo.Id
                                                                 && i.ImportReference == importReference);
        if (previous is not null)
        {
            row.MoadianInvoiceId = previous.Id;
            txn.MoadianInvoiceId = previous.Id;
            await db.SaveChangesAsync();
            return previous;
        }

        var fiscalYearId = await db.FiscalYears
            .Where(f => !f.IsDelete && f.CpInfo == cpInfo.Id && f.StartDate <= txn.Date && f.EndDate >= txn.Date)
            .OrderByDescending(f => f.Id).Select(f => (int?)f.Id).FirstOrDefaultAsync();

        var invoice = new Invoice
        {
            CustomerId = draft.CustomerId,
            CpInfo = cpInfo.Id,
            FiscalYearId = fiscalYearId,
            InvoiceNumber = draft.NumberInvoice,
            TypePattern = draft.InvoiceType,
            DateOrder = DateOnly.FromDateTime(txn.Date),
            PaymentType = draft.PaymentType,
            Description = BuildDescription(row, txn, isReturn),
            StatusSentToSystem = "0",
            ShowButtons = false,
            Subject = isReturn ? "برگشت از فروش" : "اصلی",
            // ماده ۹: پرچم دستی از اعتبارسنجی؛ ارسال دیرهنگام با insr=1 می‌رود.
            IsArticle9 = draft.NeedsArticle9,
            TaxMemoryID = taxMemoryId,
            // کلید یکتای منبع: جلوی ثبت دوبارهٔ یک سند فروشگاهی را می‌گیرد
            ImportReference = importReference
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();

        var items = draft.Lines.Select(line => new InvoiceItem
        {
            InvoiceId = invoice.Id,
            GoodsOrServicesId = line.GoodsOrServiceId ?? 0,
            UniqueIdentifier = line.Irc,
            Count = line.Quantity,
            PriceUnit = line.UnitPrice,
            Discount = line.Discount,
            ValueAddedPercentage = (int)line.VatRate,
            GoodsOrServicesDescripton = null
        }).ToList();
        db.InvoiceItems.AddRange(items);
        await db.SaveChangesAsync();

        row.MoadianInvoiceId = invoice.Id;
        txn.MoadianInvoiceId = invoice.Id;
        await db.SaveChangesAsync();
        return invoice;
    }

    private static string BuildDescription(MoadianOutbox row, Transaction txn, bool isReturn)
    {
        var parts = new List<string> { (isReturn ? "برگشت فروشگاهی " : "فاکتور فروشگاهی ") + txn.Number };
        if (!string.IsNullOrWhiteSpace(txn.Description)) parts.Add(txn.Description!.Trim());
        parts.Add($"[SHOP:{row.SourceId}]");
        var text = string.Join(" — ", parts);
        return text.Length <= 500 ? text : text[..500];
    }

    // ==================== قلم اطلاعات پایهٔ مؤدیان ====================
    /// <summary>
    /// اگر برای ردیفی قلم مؤدیان نبود و شناسهٔ کالا/خدمت موجود باشد، قلم را خودکار می‌سازد
    /// (نام، شناسه، واحد و نرخ ارزش افزوده از همان ردیف). خروجی null یعنی همه‌چیز آماده است.
    /// </summary>
    private static async Task<string?> EnsureTaxGoodsAsync(AppDbContext db, int cpInfoId, MoadianDraftInvoice draft)
    {
        var missing = draft.Lines.Where(l => l.GoodsOrServiceId is not > 0).ToList();
        if (missing.Count == 0) return null;

        var units = await db.UnitOfMeasurements
            .Where(u => !u.IsDelete && (u.CpInfo == cpInfoId || u.CpInfo == null))
            .ToListAsync();

        foreach (var line in missing)
        {
            if (string.IsNullOrWhiteSpace(line.Irc)) return "ردیفی بدون شناسهٔ کالا/خدمت است.";
            var unitName = units.FirstOrDefault(u => string.Equals((u.Code ?? "").Trim(), (line.UnitCode ?? "").Trim(), StringComparison.OrdinalIgnoreCase))?.Name;
            if (string.IsNullOrWhiteSpace(unitName))
                return $"واحد سنجش با کد «{line.UnitCode}» در اطلاعات پایهٔ مؤدیان وجود ندارد؛ ابتدا واحد را تعریف کنید.";

            var goods = new GoodsOrService
            {
                CpInfo = cpInfoId,
                Name = line.Name,
                UniqueIdentifier = line.Irc,
                UnitOfMeasurement = unitName,
                ValueAddedPercentage = (byte)Math.Clamp(line.VatRate, 0, 100),
                Price = line.UnitPrice,
                IsDelete = false
            };
            db.GoodsOrServices.Add(goods);
            await db.SaveChangesAsync();
            line.GoodsOrServiceId = goods.Id;
        }
        return null;
    }

    /// <summary>
    /// کار دلخواهی را زیر قفل سراسری SDK اجرا می‌کند. استعلام وضعیت هم باید از همین قفل
    /// استفاده کند، چون SDK یک نمونهٔ سراسری است و Init شرکت دیگر، کلید قبلی را باطل می‌کند.
    /// </summary>
    internal static async Task<T> WithSdkLockAsync<T>(Func<Task<T>> action)
    {
        await SdkGate.WaitAsync();
        try { return await action(); }
        finally { SdkGate.Release(); }
    }

    /// <summary>راه‌اندازی SDK با کلید همین شرکت. خروجی null یعنی موفق.</summary>
    internal static string? InitSdk(ConnectInfo connection, string keyPath)
    {
        try
        {
            TaxApiService.Instance.Init(
                connection.TaxMemoryID!.Trim(),
                new Pkcs8SignatoryConfig(keyPath, null),
                new NormalProperties(ClientType.SELF_TSP),
                connection.WebServiceAddress!);
            return null;
        }
        catch (Exception ex)
        {
            return $"مقداردهی اولیهٔ SDK ناموفق بود: {ex.Message}";
        }
    }

    /// <summary>
    /// ارسال یک «پیش‌نویس» با رکورد صورتحساب آماده — برای بستهٔ تجمیعی که عضو صفِ تکی نیست.
    /// قفل سراسری SDK این‌جا هم گرفته می‌شود.
    /// </summary>
    internal static async Task<MoadianShopSendResult> SendDraftAsync(
        AppDbContext db, Invoice invoice, CpInfo cpInfo, ConnectInfo connection,
        string keyPath, MoadianDraftInvoice draft, MoadianSendOptions options)
    {
        await SdkGate.WaitAsync();
        try
        {
            return await SendCoreAsync(db, invoice, cpInfo, connection, keyPath, draft, options);
        }
        finally { SdkGate.Release(); }
    }

    // ==================== تماس واقعی با SDK ====================
    private static async Task<MoadianShopSendResult> SendCoreAsync(
        AppDbContext db, Invoice invoice, CpInfo cpInfo, ConnectInfo connection,
        string keyPath, MoadianDraftInvoice draft, MoadianSendOptions options)
    {
        var fiscalId = connection.TaxMemoryID!.Trim();

        // ---------- راه‌اندازی SDK با کلید همین شرکت ----------
        try
        {
            TaxApiService.Instance.Init(
                fiscalId,
                new Pkcs8SignatoryConfig(keyPath, null),
                new NormalProperties(ClientType.SELF_TSP),
                connection.WebServiceAddress!);
        }
        catch (Exception ex)
        {
            return MoadianShopSendResult.Fail($"مقداردهی اولیهٔ SDK ناموفق بود (کلید/شناسهٔ حافظه): {ex.Message}", true);
        }

        // ---------- taxid/inno از سریال همین صورتحساب ----------
        long indatim = MoadianIssueTime.Build(invoice.DateOrder, DateTimeOffset.UtcNow);
        string taxId = TaxApiService.Instance.TaxIdGenerator.GenerateTaxId(
            fiscalId, invoice.Id, MoadianIssueTime.ToUtcDateTime(indatim));
        string inno = invoice.Id.ToString("X").PadLeft(10, '0');
        long indati2m = MoadianIssueTime.NowRegistrationEpochMs(DateTimeOffset.UtcNow);
        if (invoice.IsArticle9) MoadianArticle9.Mark(taxId, indati2m);

        if (MoadianIssueTime.Validate(indatim, indati2m, DateTimeOffset.UtcNow) is { } timeErr)
        {
            MoadianArticle9.Clear();
            return MoadianShopSendResult.Fail(timeErr, false);
        }

        var body = draft.Lines.Select(line => new InvoiceBodyDto
        {
            Sstid = line.Irc,
            Sstt = line.Name,
            Mu = line.UnitCode,
            Am = line.Quantity,
            Fee = line.UnitPrice,
            Prdis = line.BeforeDiscount,
            Dis = line.Discount,
            Adis = line.AfterDiscount,
            Vra = line.VatRate,
            Vam = line.VatAmount,
            Tsstam = line.Total
        }).ToList();

        // صورتحساب نوع دوم/سوم اطلاعات خریدار را افشا نمی‌کند (مطابق منطق ماژول مؤدیان).
        var hideBuyer = MoadianInvoiceRules.IsNoBuyerDisclosureType(draft.InvoiceType);

        var header = new InvoiceHeaderDto
        {
            Taxid = taxId,
            Inno = inno,
            Indatim = indatim,
            Indati2m = invoice.IsArticle9 ? indati2m : null,
            // irtaxid فقط برای اصلاحی/ابطالی/برگشت پر می‌شود (صورتحساب مرجع)؛ برای فروش عادی null است.
            Irtaxid = options.ReferenceTaxId,
            Inty = draft.InvoiceType,
            Inp = options.Inp,
            Ins = options.Ins,
            Tins = cpInfo.EconomicNumber,
            Tinb = hideBuyer ? null : draft.BuyerEconomicCode,
            Bid = hideBuyer ? null : draft.BuyerNationalId,
            Tob = hideBuyer ? (int?)null : MoadianPersonType.TobOf(draft.BuyerPersonType),
            Bpc = hideBuyer ? null : draft.BuyerPostalCode,
            Tprdis = body.Sum(x => x.Prdis),
            Tdis = body.Sum(x => x.Dis),
            Tadis = body.Sum(x => x.Adis),
            Tvam = body.Sum(x => x.Vam),
            Todam = 0,
            Tbill = body.Sum(x => x.Tsstam),
            Setm = draft.SettlementType
        };

        try
        {
            var response = TaxApiService.Instance.TaxApis.SendInvoices(
                new List<InvoiceDto> { new() { Header = header, Body = body } }, null);
            MoadianArticle9.Clear();

            var packet = response?.Body?.Result?.FirstOrDefault();
            if (packet is null)
                return MoadianShopSendResult.Fail("سامانهٔ مؤدیان پاسخ پذیرش برنگرداند. " + DescribeSdkErrors(response), true);

            // ---------- موفق: کارت صورتحساب مؤدیان به‌روزرسانی می‌شود ----------
            invoice.TaxNumber = taxId;
            invoice.ReferenceId = packet.ReferenceNumber;
            invoice.StatusSentToSystem = "4";   // ارسال شده
            await db.SaveChangesAsync();

            return new MoadianShopSendResult
            {
                Success = true,
                Message = $"ارسال شد — ReferenceId: {packet.ReferenceNumber}",
                ReferenceId = packet.ReferenceNumber,
                TaxId = taxId,
                MoadianInvoiceId = invoice.Id
            };
        }
        catch (Exception ex)
        {
            MoadianArticle9.Clear();
            return MoadianShopSendResult.Fail($"خطای ارتباط با سامانهٔ مؤدیان: {ex.Message}", true);
        }
    }

    /// <summary>ثبت خطا با فاصلهٔ نمایی؛ پس از سقف تلاش‌ها → «ناموفق قطعی».</summary>
    private static async Task<MoadianShopSendResult> MarkFailure(
        AppDbContext db, MoadianOutbox row, string message, bool retryable)
    {
        var settings = await MoadianShopSettingsStore.GetAsync(db, row.CompanyId ?? db.ActiveCompanyId);
        row.Attempts += 1;
        row.LastAttemptAt = DateTime.Now;
        row.LastError = message.Length <= 1000 ? message : message[..999] + "…";

        if (!retryable || row.Attempts >= Math.Max(1, settings.MaxAttempts))
        {
            row.Status = MoadianShopOutbox.StatusFailed;
            row.NextAttemptAt = null;
        }
        else
        {
            row.Status = MoadianShopOutbox.StatusPending;
            var minutes = Math.Min(240, 1 * (int)Math.Pow(2, Math.Min(7, row.Attempts - 1)));
            row.NextAttemptAt = DateTime.Now.AddMinutes(minutes);
        }

        var txn = await db.Transactions.FirstOrDefaultAsync(t => t.Id == row.SourceId);
        if (txn is not null) txn.MoadianStatus = row.Status;
        await db.SaveChangesAsync();

        return MoadianShopSendResult.Fail(message, retryable);
    }

    /// <summary>استخراج پیام خطای SDK (بازتابی، مثل مسیر دستی، بدون وابستگی به نوع داخلی).</summary>
    private static string DescribeSdkErrors(object? sdkResult)
    {
        if (sdkResult is null) return "";
        var parts = new List<string>();
        foreach (var name in new[] { "Errors", "ErrorList", "Error", "ErrorsAndWarnings", "ErrorMessage", "Message" })
        {
            var p = sdkResult.GetType().GetProperty(name);
            if (p is null) continue;
            object? val;
            try { val = p.GetValue(sdkResult); } catch { continue; }
            if (val is null) continue;
            if (val is string s) { if (!string.IsNullOrWhiteSpace(s)) parts.Add(s); continue; }
            if (val is System.Collections.IEnumerable coll)
            {
                var i = 0;
                foreach (var item in coll)
                {
                    if (item is null) continue;
                    parts.Add(item.ToString() ?? "");
                    if (++i >= 10) break;
                }
                continue;
            }
            parts.Add(val.ToString() ?? "");
        }
        return parts.Count == 0 ? "" : "فهرست خطای سامانه: " + string.Join(" | ", parts.Distinct());
    }
}
