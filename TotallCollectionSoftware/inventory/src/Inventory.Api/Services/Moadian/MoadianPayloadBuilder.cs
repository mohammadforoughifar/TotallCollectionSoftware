using Inventory.Api.Data;
using Inventory.Shared;
using Inventory.Shared.Dtos.Moadian;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Moadian;

/// <summary>
/// سازندهٔ «صورتحساب پیشنهادی مؤدیان» از سند فروشگاه (فاز ۲).
/// <para>
/// این کلاس هیچ چیزی نمی‌فرستد و چیزی را در دیتابیس تغییر نمی‌دهد؛ فقط می‌خواند، نگاشت‌ها را
/// حل می‌کند، مبالغ را با همان فرمول مؤدیان بازمحاسبه می‌کند و فهرست ایرادها را برمی‌گرداند.
/// ذخیره‌سازی نتیجه کار <see cref="MoadianQueueValidation"/> است.
/// </para>
/// <para>
/// سه قاعدهٔ سختِ مؤدیان که این‌جا رعایت می‌شوند:
/// ۱) <c>amount = quantity × unitPrice</c> — هیچ میانگین‌گیری و هیچ بازتوزیعی مجاز نیست؛
/// ۲) مبالغ ریالی باید عدد صحیح باشند (اعشار = رد شدن بسته)؛
/// ۳) هر ردیف باید شناسهٔ کالا/خدمت و کد واحد سنجش معتبر داشته باشد.
/// </para>
/// </summary>
public static class MoadianPayloadBuilder
{
    // کدهای ایراد — عمداً کوتاه و پایدار تا در تست و لاگ قابل ارجاع باشند.
    public const string IssueNoCpInfo        = "NoCpInfo";
    public const string IssueNoFiscalYear    = "NoFiscalYear";
    public const string IssueNoBuyer         = "NoBuyer";
    public const string IssueBuyerIdentity   = "BuyerIdentity";
    public const string IssueRetailType2     = "RetailInvoiceType2";
    public const string IssueBuyerPostal     = "BuyerPostalCode";
    public const string IssueIrcMissing      = "IrcMissing";
    public const string IssueUnitMissing     = "UnitMissing";
    public const string IssuePriceFractional = "PriceFractional";
    public const string IssueQuantityScale   = "QuantityScale";
    public const string IssueLineAmount      = "LineAmountMismatch";
    public const string IssueInvoiceAmount   = "InvoiceAmountMismatch";
    public const string IssueArticle9        = "Article9";
    public const string IssueAggregateBuyer  = "AggregateBuyerHasId";
    public const string IssueAggregatePattern = "AggregatePatternPending";
    public const string IssueGenericService  = "GenericServiceCode";
    public const string IssueNoLines         = "NoLines";

    /// <summary>ساخت پیش‌نویس صورتحساب برای یک سند فروش/برگشت فروش.</summary>
    public static async Task<MoadianDraftInvoice> BuildAsync(
        AppDbContext db, Transaction txn, MoadianSettings settings, string submissionMode)
    {
        var aggregate = string.Equals(submissionMode, MoadianShopSettingsStore.ModeAggregate, StringComparison.OrdinalIgnoreCase);
        var draft = new MoadianDraftInvoice
        {
            TransactionId = txn.Id,
            ShopNumber = txn.Number,
            Date = txn.Date,
            Subject = txn.Type == TransactionType.SaleReturn ? "برگشت از فروش" : "فروش",
            Description = Trim(txn.Description, 500),
            SubmissionMode = aggregate ? MoadianShopSettingsStore.ModeAggregate : MoadianShopSettingsStore.ModePerInvoice,
            ShopAmount = txn.Amount
        };
        // الگو از تنظیمات می‌آید (تصمیم کارفرما: الگوی اول = ۱) و هیچ‌جا hard-code نمی‌شود.
        draft.InvoiceType = MoadianInvoiceRules.SafeInvoiceType(settings.InvoicePattern);

        var companyId = txn.CompanyId ?? db.ActiveCompanyId;

        // ---------- ۱) فروشنده: خدمات‌دهندهٔ مؤدیان همان شرکت ----------
        var cpInfo = await db.CPInfos.Where(c => !c.IsDelete && c.CompanyId == companyId)
            .OrderBy(c => c.Id).FirstOrDefaultAsync();
        if (cpInfo is null)
        {
            Add(draft, IssueNoCpInfo, "برای این شرکت هیچ خدمات‌دهندهٔ مؤدیان تعریف نشده است؛ ابتدا در «اطلاعات پایه ← شرکت» ثبت کنید.");
            return Finish(draft);
        }
        draft.CpInfoId = cpInfo.Id;
        draft.CpInfoName = cpInfo.PersianName;
        draft.SellerEconomicCode = cpInfo.EconomicNumber;

        // ---------- ۲) سال مالی جاری ----------
        var fiscal = await db.FiscalYears
            .Where(f => !f.IsDelete && f.CpInfo == cpInfo.Id && f.StartDate <= txn.Date && f.EndDate >= txn.Date)
            .OrderByDescending(f => f.Id).FirstOrDefaultAsync();
        if (fiscal is null)
            Add(draft, IssueNoFiscalYear,
                $"برای تاریخ سند ({txn.Date:yyyy-MM-dd}) هیچ سال مالی فعالی در مؤدیان این شرکت یافت نشد.");
        else draft.FiscalYearTitle = fiscal.Title;

        // ---------- ۳) خریدار: نگاشت طرف حساب ← مشتری مؤدیان ----------
        var party = txn.PartyId is int partyId
            ? await db.Parties.FirstOrDefaultAsync(p => p.Id == partyId)
            : null;
        var buyer = await MoadianMappingResolver.ResolvePartyAsync(db, cpInfo.Id, party);

        var nationalId = buyer.NationalId;
        var economicCode = buyer.EconomicCode;
        var personType = buyer.PersonType ?? MoadianPersonType.Real;
        var postalCode = buyer.PostalCode;

        draft.CustomerId = buyer.CustomerId;
        draft.BuyerName = buyer.Name;
        draft.BuyerNationalId = nationalId;
        draft.BuyerEconomicCode = economicCode;
        draft.BuyerPersonType = personType;
        draft.BuyerPostalCode = postalCode;

        if (party is null)
        {
            Add(draft, IssueNoBuyer, "این سند طرف حساب ندارد؛ سامانهٔ مؤدیان صورتحساب نوع اول را بدون خریدار نمی‌پذیرد.");
        }
        else if (aggregate)
        {
            // تصمیم کارفرما: خریدارِ دارای شناسهٔ معتبرِ اقتصادی/ملی هرگز در تجمیعی نمی‌آید.
            var identityError = MoadianInvoiceRules.ValidateBuyerIdentity(personType, nationalId, economicCode, draft.InvoiceType);
            if (identityError is null)
                Add(draft, IssueAggregateBuyer,
                    "این خریدار شناسهٔ اقتصادی/ملی معتبر دارد؛ طبق قاعدهٔ تجمیع، صورتحساب تجمیعی برای او مجاز نیست. حالت ارسال را «تک‌تک فاکتورها» کنید.");
            if (!settings.AggregatePattern.HasValue)
                Add(draft, IssueAggregatePattern, "الگوی صورتحساب تجمیعی هنوز در تنظیمات تعیین نشده است؛ سند در صف می‌ماند تا تأیید کارپوشه.", "Warning");
        }
        else
        {
            var identityError = MoadianInvoiceRules.ValidateBuyerIdentity(personType, nationalId, economicCode, draft.InvoiceType);
            if (identityError is not null && settings.RetailInvoicePattern == 2)
            {
                // فروش خرد: شرکت انتخاب کرده است که خریدارِ بدون شناسه با «صورتحساب نوع دوم»
                // (بدون افشای اطلاعات خریدار) برود. شرط سامانه: فقط تسویهٔ نقدی —
                // بررسی تسویه در گام ۶ همین متد انجام و در صورت نسیه، خطا ثبت می‌شود.
                draft.InvoiceType = 2;
                if (string.IsNullOrWhiteSpace(draft.BuyerName)) draft.BuyerName = "مصرف‌کنندهٔ نهایی";
                Add(draft, IssueRetailType2,
                    "این سند با «صورتحساب نوع دوم (بدون افشای اطلاعات خریدار)» ساخته شد، چون خریدار شناسهٔ اقتصادی/ملی معتبر ندارد. نوع دوم فقط با تسویهٔ نقدی مجاز است.",
                    "Warning");
            }
            else if (identityError is not null)
                Add(draft, IssueBuyerIdentity,
                    identityError + " اگر خریدار شناسه ندارد (فروش خرد)، یا حالت ارسال این سند را «تجمیعی» کنید، یا در تنظیمات «نوع صورتحساب فروش خرد» را روی «نوع دوم» بگذارید.");
            else if (string.IsNullOrWhiteSpace(postalCode))
                Add(draft, IssueBuyerPostal, "کد پستی خریدار خالی است؛ برای صورتحساب نوع اول درج آن الزامی است.", "Warning");
        }

        // ---------- ۴) ردیف‌ها ----------
        var lines = txn.Lines.Where(l => l.Quantity > 0).OrderBy(l => l.Id).ToList();
        if (lines.Count == 0)
            Add(draft, IssueNoLines, "این سند ردیف قابل فروش ندارد.");

        var productIds = lines.Select(l => l.ProductId).Distinct().ToList();
        // یک نسخه از قاعدهٔ نگاشت، مشترک با فهرست «نقشهٔ نگاشت کالا» و پیش‌نمایش.
        var resolutions = await MoadianMappingResolver.ResolveGoodsAsync(db, cpInfo.Id, productIds, settings.GenericServiceCode);

        var lineNo = 0;
        foreach (var line in lines)
        {
            lineNo++;
            if (!resolutions.TryGetValue(line.ProductId, out var res))
            {
                Add(draft, IssueIrcMissing, $"ردیف {lineNo}: کالای این ردیف در انبار یافت نشد (شناسه {line.ProductId}).", "Error", lineNo, line.ProductId);
                continue;
            }
            var productName = res.Name ?? $"کالا #{line.ProductId}";

            // --- شناسهٔ کالا/خدمت (irc) ---
            if (string.IsNullOrWhiteSpace(res.Irc))
            {
                var hint = res.IsService
                    ? "خدمت بدون شناسهٔ کالا/خدمت و «شناسهٔ عمومی خدمات» در تنظیمات خالی است."
                    : "کالا شناسهٔ کالا/خدمت ندارد؛ آن را در «نقشهٔ نگاشت کالا» یا در اطلاعات پایهٔ کالا ثبت کنید.";
                Add(draft, IssueIrcMissing, $"ردیف {lineNo} — «{productName}»: {hint}", "Error", lineNo, line.ProductId);
            }

            // --- واحد سنجش (mu) ---
            if (string.IsNullOrWhiteSpace(res.UnitCode))
                Add(draft, IssueUnitMissing,
                    $"ردیف {lineNo} — «{productName}»: کد واحد سنجش مؤدیان پیدا نشد؛ در نگاشت کالا یا واحدهای مؤدیان آن را تعیین کنید.",
                    "Error", lineNo, line.ProductId);

            // --- مبالغ: فرمول مؤدیان ---
            var fee = Round0(line.Price);
            if (line.Price != Round0(line.Price))
                Add(draft, IssuePriceFractional,
                    $"ردیف {lineNo} — «{productName}»: قیمت واحد ({line.Price:N2}) اعشار دارد و مؤدیان مبلغ ریالی صحیح می‌پذیرد؛ قیمت را اصلاح کنید.",
                    "Error", lineNo, line.ProductId);

            var quantity = line.Quantity;
            if (decimal.Round(quantity, 3) != quantity)
                Add(draft, IssueQuantityScale,
                    $"ردیف {lineNo} — «{productName}»: مقدار بیش از سه رقم اعشار دارد؛ مؤدیان آن را گرد می‌کند.",
                    "Warning", lineNo, line.ProductId);

            var prdis = Round0(quantity * fee);
            var dis = Round0(line.DiscountAmount);
            if (dis > prdis) dis = prdis;
            var adis = prdis - dis;
            var vra = Math.Max(0m, line.VatValue);
            var vam = Round0(adis * vra / 100m);
            var tsstam = adis + vam;

            var shopVat = Round0(line.VatAmount);
            if (Math.Abs(vam - shopVat) >= 1m)
                Add(draft, IssueLineAmount,
                    $"ردیف {lineNo} — «{productName}»: ارزش افزودهٔ سند {shopVat:N0} ریال است ولی مؤدیان از نرخ {vra:N2}٪ مبلغ {vam:N0} ریال محاسبه می‌کند.",
                    "Warning", lineNo, line.ProductId);

            draft.Lines.Add(new MoadianDraftLine
            {
                LineId = line.Id,
                ProductId = line.ProductId,
                GoodsOrServiceId = res.GoodsOrServiceId,
                Irc = res.Irc,
                Name = Trim(res.Name, 200) ?? "",
                UnitCode = res.UnitCode,
                Quantity = quantity,
                UnitPrice = fee,
                BeforeDiscount = prdis,
                Discount = dis,
                AfterDiscount = adis,
                VatRate = vra,
                VatAmount = vam,
                Total = tsstam,
                UsedGenericServiceCode = res.FromGenericServiceCode
            });
        }

        // ---------- ۵) جمع‌ها ----------
        draft.TotalBeforeDiscount = draft.Lines.Sum(l => l.BeforeDiscount);
        draft.TotalDiscount = draft.Lines.Sum(l => l.Discount);
        draft.TotalAfterDiscount = draft.Lines.Sum(l => l.AfterDiscount);
        draft.TotalVat = draft.Lines.Sum(l => l.VatAmount);
        draft.TotalPayable = draft.Lines.Sum(l => l.Total);
        draft.UsedGenericServiceCode = draft.Lines.Any(l => l.UsedGenericServiceCode);

        if (draft.UsedGenericServiceCode)
            Add(draft, IssueGenericService,
                "دست‌کم یک ردیف خدمت با «شناسهٔ عمومی خدمات» ارسال می‌شود؛ در گزارش مالیاتی قابل ردیابی است.",
                "Warning");

        if (draft.Lines.Count > 0 && Math.Abs(draft.TotalPayable - Round0(txn.Amount)) >= 1m)
            Add(draft, IssueInvoiceAmount,
                $"جمع صورتحساب مؤدیان {draft.TotalPayable:N0} ریال است ولی مبلغ سند فروشگاهی {Round0(txn.Amount):N0} ریال؛ اختلاف {Math.Abs(draft.TotalPayable - Round0(txn.Amount)):N0} ریال.",
                "Warning");

        // ---------- ۶) تسویه و ماده ۹ ----------
        (draft.SettlementType, draft.PaymentType) = txn.PaymentMethod switch
        {
            PaymentMethod.Cash => (1, "نقدی"),
            PaymentMethod.Credit => (2, "نسیه"),
            _ => (3, "نقدی و غیرنقدی")
        };
        if (MoadianInvoiceRules.ValidateSettlementForType(draft.InvoiceType, draft.SettlementType) is { } settleErr)
            Add(draft, IssueBuyerIdentity, settleErr);

        var ageDays = (DateTime.Today - txn.Date.Date).TotalDays;
        if (ageDays > 12)
        {
            draft.NeedsArticle9 = true;
            Add(draft, IssueArticle9,
                $"بیش از ۱۲ روز از تاریخ سند گذشته است ({ageDays:0} روز)؛ ارسال باید با قاعدهٔ ماده ۹ انجام شود.",
                "Warning");
        }

        // ---------- ۷) شمارهٔ صورتحساب پیشنهادی ----------
        var maxNumber = await db.Invoices.Where(i => !i.IsDelete && i.CpInfo == cpInfo.Id)
            .MaxAsync(i => i.InvoiceNumber);
        draft.NumberInvoice = (maxNumber ?? 0) + 1;

        return Finish(draft);
    }

    // ---------- کمکی‌ها ----------
    private static MoadianDraftInvoice Finish(MoadianDraftInvoice draft)
    {
        draft.IsReady = draft.Issues.All(i => !i.IsError);
        return draft;
    }

    private static void Add(MoadianDraftInvoice draft, string code, string message,
        string severity = "Error", int? lineNumber = null, int? productId = null)
        => draft.Issues.Add(new MoadianValidationIssue
        {
            Code = code,
            Message = message,
            Severity = severity,
            LineNumber = lineNumber,
            ProductId = productId
        });

    private static decimal Round0(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);

    private static string? Trim(string? value, int max)
        => string.IsNullOrWhiteSpace(value) ? null
           : value.Trim().Length <= max ? value.Trim() : value.Trim()[..max];
}
