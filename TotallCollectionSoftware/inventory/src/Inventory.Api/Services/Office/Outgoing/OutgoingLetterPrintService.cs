using System.Globalization;
using System.Diagnostics;
using System.Collections.Concurrent;
using System.Text;
using System.Security.Cryptography;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using System.Xml.Linq;
using Inventory.Api.Data;
using Inventory.Api.Services.Office;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Inventory.Api.Services.Office.Outgoing;

// ============================================================
//  چاپ نامه صادره روی سربرگ شرکت — سایز A4 و A5
//  • منبع سربرگ به ترتیب:
//    ۱) فایل ثبت‌شده در SystemCompanies.LetterheadFileName (نسبت به wwwroot)
//    ۲) طرح سربرگ جاسازی‌شده در قالب چاپ خودِ شرکت
//       (Reports/OutgoingLetters/Companies/{CompanyId}/Outgoing-{Size}.mrt —
//        Watermark.ImageBytes)؛ این طرح همیشه همراه خروجی سرور منتشر می‌شود
//        و چاپ را از تنظیمات بانک اطلاعاتی مستقل می‌کند.
//    ۳) سربرگ فوروث / لوگوی HR — فقط برای نامه‌های بدون شرکت.
//  • متن نامه با QuestPDF (فونت فارسی وزیرمتن، راست‌به‌چپ) تولید و سپس
//    با PDFsharp روی صفحه سربرگ قرار می‌گیرد (Overlay).
//  • نامه‌ای که «شرکت» دارد هرگز بدون سربرگ (روی صفحهٔ سفید) چاپ نمی‌شود؛
//    اگر سربرگ پیدا نشود یا اعمال آن شکست بخورد، چاپ با پیام دقیق متوقف می‌شود.
// ============================================================

public interface IOutgoingLetterPrintService
{
    /// <summary>
    /// تولید PDF نامه صادره روی سربرگ شرکت
    /// </summary>
    /// <param name="letterId">شناسه نامه صادره</param>
    /// <param name="size">"A4" یا "A5"</param>
    /// <param name="withCopy">
    /// نسخهٔ چاپ: true = «با رونوشت» (بلوک رونوشت چاپ می‌شود)،
    /// false = «بدون رونوشت» (بلوک رونوشت حذف می‌شود — برای نسخه‌ای که به
    /// سازمان مقصد تحویل داده می‌شود و نیازی به اطلاع رونوشت‌گیرندگان ندارد)
    /// </param>
    /// <param name="requireSignatures">
    /// وقتی true است (دبیرخانه/مدیر) تا کامل‌شدن امضاها و وجود تصویر امضای همهٔ امضاکنندگان، چاپ انجام نمی‌شود.
    /// برای ایجادکننده/دریافت‌کنندهٔ نامه false است تا آن‌ها بتوانند نسخهٔ چاپی بگیرند (جای امضا فقط نام و سِمَت می‌آید).
    /// </param>
    /// <param name="useActiveCompanyLetterhead">
    /// قاعدهٔ پیش‌فرض <b>true</b> است: سربرگ از «شرکت فعال کاربر» گرفته می‌شود
    /// (تصمیم کارفرما). اگر در درخواست شرکت فعالی نباشد — مثل ارسال ایمیل خودکار که
    /// HttpContext کاربر ندارد — به شرکت خودِ نامه برمی‌گردد.
    /// </param>
    Task<byte[]?> GeneratePdfAsync(int letterId, string size, bool withCopy = true, bool withMargin = true, bool withLetterhead = true, bool requireSignatures = true,
        int previewInkUserId = 0, int previewSignMode = 0, bool useActiveCompanyLetterhead = true);

    /// <summary>
    /// تشخیص مسیر سربرگ/طرح یک نامه (فقط خواندن) — برای پاسخ به «چرا طرح شرکت خوانده نمی‌شود؟».
    /// </summary>
    Task<OutgoingLetterPrintDiagnosticsDto?> DiagnoseAsync(int letterId, string size);
}

/// <summary>Raised when a company-required letterhead cannot be resolved or applied.</summary>
public sealed class RequiredCompanyLetterheadPrintException : Exception
{
    public RequiredCompanyLetterheadPrintException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

public sealed class OutgoingSignaturePrintException : Exception
{
    public OutgoingSignaturePrintException(string message) : base(message) { }
}

/// <summary>
/// شکست ساخت PDF نامه که پس از همهٔ تلاش‌های جایگزین رخ داده است. متن پیام برای کاربر
/// نهایی فارسی و روشن است (controller همین پیام را نمایش می‌دهد).
/// </summary>
public sealed class OutgoingLetterPrintException : Exception
{
    public OutgoingLetterPrintException(string message, Exception? innerException = null)
        : base(message, innerException) { }
}

public class OutgoingLetterPrintService : IOutgoingLetterPrintService
{
    private sealed record SignatureSvgData(string Svg, int Width, int Height);
    private sealed record CachedSignature(SignatureSvgData? Data);
    private sealed record SematPrintTitle(int SematId, int? UserId, string Title, string? CorrespondenceTitle, bool DefaultSemat, bool IsActive);
    private sealed class CachedLetterheadAsset
    {
        public CachedLetterheadAsset(bool isPdf, XPdfForm? pdf, XImage? image)
        {
            IsPdf = isPdf;
            Pdf = pdf;
            Image = image;
        }

        public bool IsPdf { get; }
        public XPdfForm? Pdf { get; }
        public XImage? Image { get; }
        public object DrawLock { get; } = new();
    }
    private static readonly ConcurrentDictionary<string, Lazy<CachedLetterheadAsset>> LetterheadAssets = new(StringComparer.OrdinalIgnoreCase);

    // ===== کش کوتاه‌مدت خروجی چاپ =====
    // ساخت PDF (QuestPDF + PDFsharp روی تصویر بزرگ سربرگ) چند ثانیه طول می‌کشد. اگر مرورگر
    // پیش از پایان، درخواست را قطع کند (مهلت کلاینت) یا کاربر «تلاش مجدد» بزند، بدون این کش
    // همان رندر سنگین از صفر تکرار می‌شد و چاپ هیچ‌وقت آماده نمی‌شد. اکنون نتیجه ۹۰ ثانیه
    // نگه داشته می‌شود و درخواست‌های هم‌زمان همان Task را به اشتراک می‌گذارند.
    // چاپ دوبارهٔ همان نامه تا ۱۰ دقیقه از حافظه/دیسک فوری برمی‌گردد. قبلاً ۹۰ ثانیه بود و
    // اگر «ساخت PDF» از بودجهٔ کلاینت (۹۰ ثانیه) بیشتر طول می‌کشد، رکورد کش منقضی می‌شد و
    // «تلاش مجدد» دقیقاً همان رندر سنگین را از صفر تکرار می‌کرد.
    private static readonly TimeSpan RenderedPdfLifetime = TimeSpan.FromMinutes(10);

    // کش روی دیسک: خروجی چاپ در فایل موقت نگه داشته می‌شود تا حتی اگر درخواست کلاینت وسط کار
    // قطع شود (تایم‌اوت مرورگر)، اپلیکیشن ری‌استارت شود یا چاپ فردا تکرار شود، «تلاش مجدد»
    // فوری جواب بدهد. کلید همان هش محتوای نامه است، پس با هر ویرایش نامه/امضا عوض می‌شود.
    private static readonly string PrintCacheDirectory =
        Path.Combine(Path.GetTempPath(), "totall-outgoing-print-cache");
    private static readonly TimeSpan PrintCacheLifetime = TimeSpan.FromHours(12);
    private const int PrintCacheMaxFiles = 60;

    // آستانهٔ هشدار: رندری که بیشتر از این طول بکشد با یک خط SLOW در لاگ خلاصه می‌شود.
    private const long SlowPrintWarningMs = 20_000;

    // حداکثر اندازهٔ رستر امضا پیش از برداری‌سازی. جای امضا ۱۰۴×۵۲ پوینت است، پس ۶۰۰×۲۴۰
    // معادل ~۴۱۵ DPI می‌شود — بالاتر از کیفیت چاپ ۳۰۰ DPI و نصفِ سقف قبلی (۱۲۰۰×۴۸۰ ≈ ۸۳۱ DPI).
    private const int SignatureMaxWidth = 600;
    private const int SignatureMaxHeight = 240;
    // مهر مربع/گرد است؛ سقف جداگانه لازم دارد وگرنه با نسبت ۶۰۰×۲۴۰ بی‌جهت کوچک می‌شود.
    private const int StampMaxWidth = 600;
    private const int StampMaxHeight = 600;

    /// <summary>
    /// رندرِ مشترکِ درخواست‌های هم‌زمان. عمداً به‌جای <c>Lazy&lt;Task&lt;T&gt;&gt;</c> نوشته شده است:
    /// خواندن <c>Lazy&lt;Task&lt;T&gt;&gt;.Value</c> قاعدهٔ تحلیل‌گر VSTHRD011 را می‌شکند (خطر deadlock
    /// در زمینهٔ همگام) و ساخت پروژه را با «Error» متوقف می‌کند. اینجا Task یک‌بار ساخته می‌شود و
    /// همهٔ فراخوان‌ها فقط آن را await می‌کنند.
    /// </summary>
    private sealed class CachedRender
    {
        private readonly TaskCompletionSource<byte[]?> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CachedRender(DateTime createdUtc) => CreatedUtc = createdUtc;

        public DateTime CreatedUtc { get; }

        public Task<byte[]?> Render => _completion.Task;

        public void Complete(byte[]? pdf) => _completion.TrySetResult(pdf);

        public void Fail(Exception error) => _completion.TrySetException(error);
    }

    private static readonly ConcurrentDictionary<string, CachedRender> RenderedPdfs = new(StringComparer.Ordinal);

    // These companies must use their own registered letterheads; never substitute Forough's.
    private const int HomepaCompanyId = 1003;
    private const int AriaCompanyId = 1005;

    // Companies whose artwork is the Homepa design. The same company can have a different
    // id in another installation (1003 in the main database, 3 in the sample one), and
    // Reports/OutgoingLetters/Companies/3 as well as /1003 both embed the Homepa artwork.
    // When the id is missing from this list, the letter falls back to the generic layout
    // and its number/date/attachment values land off the printed labels.
    // Override without a rebuild: Reporting:OutgoingLetters:HomepaCompanyIds = "3,1003".
    private static readonly int[] DefaultHomepaCompanyIds = { 3, HomepaCompanyId };

    // چیدمان کامل بدنه «از دل فایل طرح» به‌صورت پیش‌فرض فقط برای شرکت ۱۰۰۳ فعال است.
    // منبع تصویر سربرگ فهرست جدا دارد: آریا/۱۰۰۵ تصویر جدید MRT را می‌گیرد، اما بدنه و
    // امضاهایش همان چیدمان قبلی را دارند. دو کلید مستقل و قابل تنظیم بدون بیلد:
    // Reporting:OutgoingLetters:DesignDrivenCompanyIds / TemplateLetterheadCompanyIds.
    private const int DefaultDesignDrivenCompanyId = 1003;
    private static readonly int[] DefaultDesignDrivenCompanyIds = { DefaultDesignDrivenCompanyId };
    private static readonly int[] DefaultAriaCompanyIds = { AriaCompanyId };
    // Aria's new A4/A5 artwork must come from its MRT, not a stale registered scanned PDF.
    // This changes only the artwork source; Aria's existing flowing body/signature layout is retained.
    private static readonly int[] DefaultTemplateLetterheadCompanyIds = { DefaultDesignDrivenCompanyId, AriaCompanyId };

    private static bool _fontsRegistered;
    private static readonly object FontLock = new();

    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<OutgoingLetterPrintService> _logger;
    private readonly IConfiguration _configuration;
    private readonly IMemoryCache _cache;
    private readonly IHttpContextAccessor? _http;
    private readonly int[] _homepaCompanyIds;
    private readonly int[] _ariaCompanyIds;

    // کش «در محدودهٔ همین درخواست»: شناسایی قالب شرکت چند بار صدا زده می‌شود
    // (سربرگ قالب، هندسهٔ شماره/تاریخ/پیوست، چیدمان طرح). هر بار پوشه‌ها پیمایش و XML پارس
    // می‌شد؛ این‌جا نتیجهٔ همان درخواست نگه داشته می‌شود (سرویس Scoped است).
    private readonly Dictionary<string, string?> _requestTemplatePaths = new(StringComparer.OrdinalIgnoreCase);

    // زمان هر مرحلهٔ همین رندر، برای یک خط خلاصه در لاگ (پشتیبانی فقط همین یک خط را می‌فرستد).
    private readonly List<(string Stage, long Ms)> _stageTimings = new(24);
    private readonly int[] _designDrivenCompanyIds;

    // شرکت‌های «فروغ آریا» (پیش‌فرض ۱ و ۲): سربرگشان همیشه فایل forough-letterhead.pdf است و
    // چیدمان چاپشان از طرح همان شرکت خوانده می‌شود.
    private readonly int[] _foroughCompanyIds;

    // شرکت‌هایی که «طرح قالب» بر «فایل ثبت‌شدهٔ شرکت» اولویت دارد، حتی وقتی
    // PreferTemplateLetterhead خاموش است. پیش‌فرض: ۱۰۰۳ و آریا/۱۰۰۵ (سربرگ جدید داخل MRT).
    private readonly int[] _templateLetterheadCompanyIds;

    // رنگ مقدارهای شماره/تاریخ/پیوست. پیش‌فرض سفید است — همان رنگ برچسب‌های چاپ‌شده روی
    // نوار آبی و همان چیزی که قبلاً بود. برای رنگ دیگر: مقدار رنگ در
    // Reporting:OutgoingLetters:MetaValueColor (مثلاً "#111827")، و برای رنگِ تعریف‌شده
    // در خودِ قالب: "design" (یعنی null و برگشت به field.Color).
    private readonly string? _designMetaColor;

    // حاشیه‌ها و فاصله‌های چیدمان «از دل طرح». پیش‌فرض‌ها همان اعداد تأییدشدهٔ سربرگ هومپا
    // (شرکت ۱۰۰۳) است؛ برای سربرگ شرکتی دیگر همین کد بدون تغییر کار می‌کند:
    //   Reporting:OutgoingLetters:DesignLabelGapPt       فاصلهٔ برچسب از مقدار (پیش‌فرض ۷٫۲pt)
    //   Reporting:OutgoingLetters:DesignMetaSafeLeftMm   حاشیهٔ امن شماره/تاریخ/پیوست (۱۵mm)
    //   Reporting:OutgoingLetters:DesignMetaFontSize     اندازهٔ یکسان مقدارهای سربرگ (۱۰pt)
    //   Reporting:OutgoingLetters:DesignHeaderArtGapPt   فاصلهٔ متن از پایین قوس سربرگ (۸pt)
    //   Reporting:OutgoingLetters:DesignFooterReservePt  رزرو پابرگ (پیش‌فرض ۱۴۲/۱۰۰pt)
    //   Reporting:OutgoingLetters:DesignSideMarginMm     حاشیهٔ چپ/راست برابر (پیش‌فرض ۱۵mm)
    //   Reporting:OutgoingLetters:DesignContentTopGapMm  فاصله از هنر سربرگ (پیش‌فرض ۱۰mm)
    //   Reporting:OutgoingLetters:DesignMetaLabels       printed | drawn
    private readonly DesignPrintSettings _designPrint;

    private sealed record DesignPrintSettings(
        float LabelGap, float MetaSafeLeft, float MetaFontSize, float HeaderArtGap, float? FooterReserve,
        float SideMargin, float ContentTopGap, bool DrawMetaLabels)
    {
        internal static DesignPrintSettings Read(IConfiguration? configuration)
        {
            static float? Number(IConfiguration? source, string key)
                => float.TryParse(source?[key], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                   && parsed > 0f
                    ? parsed
                    : null;

            return new DesignPrintSettings(
                LabelGap: Number(configuration, "Reporting:OutgoingLetters:DesignLabelGapPt") ?? 7.2f,
                // ۱۵ میلی‌متر حاشیهٔ امن؛ کادرهای شماره/تاریخ/پیوست در طرح ≈۵ میلی‌متر از لبه‌اند.
                MetaSafeLeft: Number(configuration, "Reporting:OutgoingLetters:DesignMetaSafeLeftMm") is { } safeMm
                    ? safeMm * 72f / 25.4f
                    : 15f * 72f / 25.4f,
                MetaFontSize: Number(configuration, "Reporting:OutgoingLetters:DesignMetaFontSize") ?? 10f,
                HeaderArtGap: Number(configuration, "Reporting:OutgoingLetters:DesignHeaderArtGapPt") ?? 8f,
                FooterReserve: Number(configuration, "Reporting:OutgoingLetters:DesignFooterReservePt"),
                // حاشیهٔ چپ و راست برابر و دست‌کم ۱۵ میلی‌متر.
                SideMargin: LetterPrintTemplate.MmToPoints(
                    Number(configuration, "Reporting:OutgoingLetters:DesignSideMarginMm")
                    ?? LetterPrintTemplate.SideMarginMillimeters),
                // فاصلهٔ بلوک اطلاعات از پایان طرح بالای سربرگ (۱۰ تا ۱۵ میلی‌متر).
                ContentTopGap: LetterPrintTemplate.MmToPoints(
                    Number(configuration, "Reporting:OutgoingLetters:DesignContentTopGapMm") ?? 10f),
                // برچسب‌های شماره/تاریخ/پیوست روی سربرگ ۱۰۰۳ از قبل چاپ شده‌اند؛ اگر سربرگ
                // برچسب ندارد، با "drawn" خودِ برنامه برچسب‌ها را می‌نویسد.
                DrawMetaLabels: string.Equals(
                    configuration?["Reporting:OutgoingLetters:DesignMetaLabels"]?.Trim(), "drawn",
                    StringComparison.OrdinalIgnoreCase));
        }
    }

    private readonly Dictionary<int, int> _companyTemplateMap;

    public OutgoingLetterPrintService(
        AppDbContext db,
        IWebHostEnvironment env,
        ILogger<OutgoingLetterPrintService> logger,
        IConfiguration? configuration = null,
        IMemoryCache? cache = null,
        IHttpContextAccessor? http = null)
    {
        _db = db;
        _env = env;
        _logger = logger;
        _configuration = configuration ?? new ConfigurationBuilder().Build();
        _cache = cache ?? new MemoryCache(new MemoryCacheOptions());
        _http = http;
        _homepaCompanyIds = CompanyIdsFor("Reporting:OutgoingLetters:HomepaCompanyIds", DefaultHomepaCompanyIds);
        _ariaCompanyIds = CompanyIdsFor("Reporting:OutgoingLetters:AriaCompanyIds", DefaultAriaCompanyIds);
        // شرکت‌هایی که چیدمان چاپشان «از دل فایل طرح» خوانده می‌شود (پیش‌فرض: همان طرح هومپا).
        _designDrivenCompanyIds = CompanyIdsFor(
            "Reporting:OutgoingLetters:DesignDrivenCompanyIds", DefaultDesignDrivenCompanyIds);
        _templateLetterheadCompanyIds = CompanyIdsFor(
            "Reporting:OutgoingLetters:TemplateLetterheadCompanyIds", DefaultTemplateLetterheadCompanyIds);
        // فروغ آریا: پیش‌فرض ۱ و ۲؛ سربرگ این شرکت‌ها همیشه forough-letterhead.pdf است،
        // چه رکورد شرکت فایلی ثبت کرده باشد چه نه. قابل تنظیم بدون بیلد.
        _foroughCompanyIds = CompanyIdsFor("Reporting:ForoughCompanyIds", PrintAssetResolver.DefaultForoughCompanyIds);

        _designPrint = DesignPrintSettings.Read(configuration);

        var metaColor = configuration?["Reporting:OutgoingLetters:MetaValueColor"]?.Trim();
        // "design" → رنگ خودِ قالب؛ خالی → پیش‌فرض سفید؛ غیر آن → همان رنگ تنظیم‌شده.
        _designMetaColor = string.Equals(metaColor, "design", StringComparison.OrdinalIgnoreCase)
            ? null
            : string.IsNullOrWhiteSpace(metaColor) ? LetterPrintTemplate.MetaValueColor : metaColor;
        _companyTemplateMap = ReadCompanyTemplateMap();
        QuestPDF.Settings.License = LicenseType.Community;
        // متن نامه از ویرایشگر می‌آید و ممکن است نویسه‌ای داشته باشد که وزیرمتن ندارد
        // (ایموجی، نویسهٔ چسبانده‌شده از Word، حروف غیرفارسی). با مقدار پیش‌فرضِ true،
        // QuestPDF کل چاپ را با استثنا متوقف می‌کرد؛ همان قاعدهٔ صورتجلسه اینجا هم اعمال
        // می‌شود تا یک نویسهٔ ناشناس نامه را غیرقابل‌چاپ نکند.
        QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false;
    }

    /// <summary>
    /// فهرست شناسهٔ شرکت‌هایی که طرح سربرگ هومپا/آریا دارند. با تنظیم
    /// <c>Reporting:OutgoingLetters:HomepaCompanyIds</c> (مثلاً <c>"3,1003"</c>) می‌توان
    /// شناسهٔ شرکت را روی هر نصب دیگری، بدون تغییر کد، مشخص کرد.
    /// </summary>
    private int[] CompanyIdsFor(string key, int[] fallback)
    {
        var raw = _configuration[key];
        if (string.IsNullOrWhiteSpace(raw)) return fallback;

        var ids = raw.Split(new[] { ',', ';', ' ', '|' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(part => int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0)
            .Where(id => id > 0)
            .Distinct()
            .ToArray();
        if (ids.Length == 0) return fallback;
        return ids;
    }

    /// <summary>
    /// نگاشت «شناسهٔ شرکتِ پایگاه داده ← شناسهٔ پوشهٔ طرح» از
    /// <c>Reporting:OutgoingLetters:CompanyTemplateMap</c>.
    /// تصویر سربرگ و مختصات برچسب‌ها هر دو از همان پوشه خوانده می‌شوند، پس با این نگاشت
    /// هر شرکتی — با هر شناسه‌ای — روی طرح درست خودش چاپ می‌شود.
    /// </summary>
    private Dictionary<int, int> ReadCompanyTemplateMap()
    {
        var map = new Dictionary<int, int>();
        foreach (var entry in _configuration.GetSection("Reporting:OutgoingLetters:CompanyTemplateMap").GetChildren())
        {
            if (!int.TryParse(entry.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var companyId) || companyId <= 0) continue;
            if (!int.TryParse((entry.Value ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var designId) || designId <= 0) continue;
            map[companyId] = designId;
        }
        return map;
    }

    /// <summary>شناسهٔ طرحی که این شرکت باید با آن چاپ شود (نگاشت صریح، وگرنه خودش).</summary>
    private int TemplateDesignId(int companyId) => _companyTemplateMap.TryGetValue(companyId, out var mapped) ? mapped : companyId;

    /// <summary>
    /// آیا چیدمان چاپ این شرکت از فایل طرح (MRT) خوانده شود؟
    /// تنظیم: <c>Reporting:OutgoingLetters:DesignDrivenCompanyIds</c> (پیش‌فرض «3,1003»).
    /// </summary>
    private bool UseDesignLayout(int companyId) => _designDrivenCompanyIds.Contains(TemplateDesignId(companyId));

    /// <summary>
    /// آیا فایل ثبت‌شده روی رکورد شرکت، سربرگ «شرکت دیگری» است؟
    /// ریشهٔ خطای «نامهٔ شرکت ۱۰۰۵ با سربرگ شرکت ۱ چاپ شد» همین بود: SystemCompanies.LetterheadFileName
    /// می‌توانست به فایل شرکت دیگری اشاره کند و کد فقط «وجود فایل» را بررسی می‌کرد.
    /// نام فایل‌های شرکت‌ها/خانواده‌ها را می‌شناسیم (homepa = ۳ و ۱۰۰۳، aria = ۱۰۰۵،
    /// forough = شرکت ۱) و اگر فایل با خانوادهٔ شرکت نخواند، آن را رد می‌کنیم.
    /// </summary>
    private bool RegisteredLetterheadBelongsToAnotherCompany(int companyId, string? resolvedPath)
    {
        if (string.IsNullOrWhiteSpace(resolvedPath)) return false;

        // قاعدهٔ مشترک هر سه چاپ در PrintAssetResolver است (یک منبع، تا سه سرویس از هم جدا نیفتند).
        // شناسه‌ها با CompanyTemplateMap نگاشت می‌شوند (نصب دیگری: هومپا = ۴ و …).
        if (PrintAssetResolver.RegisteredLetterheadBelongsToAnotherCompany(
                TemplateDesignId(companyId), resolvedPath,
                string.Join(",", _homepaCompanyIds), string.Join(",", _ariaCompanyIds),
                string.Join(",", _foroughCompanyIds)))
            return true;

        // خانوادهٔ فروغ آریا: هر شناسه‌ای که به طرح ۱ نگاشت شده باشد هم پذیرفته است.
        var name = Path.GetFileNameWithoutExtension(resolvedPath.Replace('\\', '/')).ToLowerInvariant();
        if (name.Contains("forough", StringComparison.Ordinal))
            return !IsForoughCompany(companyId);

        return false;
    }

    /// <summary>
    /// آیا این شرکت «فروغ آریا» است؟ (پیش‌فرض: شناسه‌های ۱ و ۲، قابل تنظیم با
    /// <c>Reporting:ForoughCompanyIds</c>). سربرگ این شرکت‌ها همیشه فایل
    /// <c>wwwroot/uploads/letterheads/forough-letterhead.pdf</c> است — درخواست کارفرما.
    /// </summary>
    private bool IsForoughCompany(int companyId)
    {
        // قاعدهٔ مشترک در PrintAssetResolver است (یک منبع برای هر سه سرویس چاپ). شناسه هم
        // مستقیم و هم از راه CompanyTemplateMap بررسی می‌شود: در نصب‌هایی که شناسهٔ شرکت و
        // شناسهٔ طرح یکی نیستند (۲ = طرح نمونهٔ شرکت ۱) هر دو حالت درست کار کند.
        var configured = string.Join(",", _foroughCompanyIds);
        return PrintAssetResolver.IsForoughCompany(companyId, configured)
            || PrintAssetResolver.IsForoughCompany(TemplateDesignId(companyId), configured);
    }

    /// <summary>
    /// فایل سربرگ شرکت فروغ آریا. اگر فایل در wwwroot موجود نباشد، از مسیرهای مخزن
    /// (همان قاعدهٔ مشترک) پیدا می‌شود؛ در نهایت مسیر قالبی که تصویر سربرگ شرکت ۱ را
    /// جاسازی کرده است (OutgoingLetters/Companies/1) به‌عنوان آخرین جایگزین برمی‌گردد.
    /// </summary>
    private string? ResolveForoughLetterhead(bool isA5) => ResolveForoughLetterhead(isA5, out _);

    /// <summary>همان متد بالا، با اعلام این‌که فایل از wwwroot آمد یا از طرح جاسازی‌شدهٔ قالب.</summary>
    private string? ResolveForoughLetterhead(bool isA5, out bool fromTemplate)
    {
        var path = ResolveLetterheadPath($"uploads/letterheads/{PrintAssetResolver.ForoughLetterheadFileName}");
        if (path != null)
        {
            fromTemplate = false;
            return path;
        }

        fromTemplate = true;

        _logger.LogWarning(
            "فایل سربرگ فروغ آریا ({File}) پیدا نشد؛ سربرگ جاسازی‌شده در قالب شرکت ۱ استفاده می‌شود.",
            PrintAssetResolver.ForoughLetterheadFileName);
        return ExtractTemplateLetterhead(ForoughDesignId, isA5);
    }

    /// <summary>شناسهٔ پوشهٔ طرح شرکت فروغ آریا (همان پوشه‌ای که تصویر سربرگش را در قالب دارد).</summary>
    private const int ForoughDesignId = 1;

    /// <summary>
    /// خواندن هندسهٔ چاپ از قالب شرکت با کش کوتاه‌مدت؛ کلید کش شامل طول و زمان تغییر فایل است،
    /// بنابراین ویرایش طرح بلافاصله در چاپ بعدی اثر می‌گذارد.
    /// </summary>
    private OutgoingLetterDesignLayout? ReadDesignLayout(int companyId, bool isA5)
    {
        var sizes = isA5 ? new[] { "A5", "A4" } : new[] { "A4", "A5" };
        foreach (var size in sizes)
        {
            var templatePath = FindCompanyTemplate(companyId, size);
            if (templatePath == null) continue;

            try
            {
                var info = new FileInfo(templatePath);
                var cacheKey = $"outgoing-design-layout:{templatePath}:{info.Length}:{info.LastWriteTimeUtc.Ticks}";
                if (_cache.TryGetValue(cacheKey, out OutgoingLetterDesignLayout? cached) && cached != null)
                    return cached;

                var parsed = OutgoingLetterDesignLayout.TryRead(templatePath);
                if (parsed is not { HasFullLayout: true })
                {
                    _logger.LogWarning(
                        "قالب شرکت اجزای گیرنده/عنوان/متن را اعلام نکرد؛ چیدمان کد استفاده می‌شود. CompanyId={CompanyId}, Path={Path}",
                        companyId, templatePath);
                    return null;
                }

                _cache.Set(cacheKey, parsed, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1)
                });
                _logger.LogInformation(
                    "چیدمان چاپ از فایل طرح خوانده شد. CompanyId={CompanyId}, Path={Path}, Elements={Elements}, BodyTop={BodyTop}, ContentBottom={ContentBottom}",
                    companyId, templatePath, parsed.Boxes.Count, parsed.BodyTop, parsed.ContentBottom);
                return parsed;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "خواندن چیدمان از قالب شرکت ناموفق بود. CompanyId={CompanyId}, Path={Path}", companyId, templatePath);
                return null;
            }
        }

        return null;
    }

    /// <summary>ترتیب جست‌وجوی پوشهٔ قالب: طرح نگاشت‌شده، سپس پوشهٔ هم‌نام خود شرکت.</summary>
    private IEnumerable<int> DesignCompanyIds(int companyId)
    {
        var designId = TemplateDesignId(companyId);
        if (designId != companyId) yield return designId;
        yield return companyId;
    }

    /// <summary>شرکت فعالِ همان درخواست (اعتبارسنجی‌شده در ActiveCompanyMiddleware).</summary>
    /// <summary>
    /// آیا طرح جاسازی‌شده در قالب MRT شرکت (Reports/OutgoingLetters/Companies/{id}) بر فایل
    /// ثبت‌شده روی رکورد شرکت اولویت دارد؟ پیش‌فرض: نه (رفتار قبلی).
    /// تنظیم: Reporting:OutgoingLetters:PreferTemplateLetterhead = true
    /// </summary>
    private bool PreferTemplateLetterhead
    {
        get
        {
            var raw = _configuration["Reporting:OutgoingLetters:PreferTemplateLetterhead"];
            return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(raw, "1", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(raw, "yes", StringComparison.OrdinalIgnoreCase);
        }
    }

    private int ActiveCompanyIdFromContext()
    {
        var ctx = _http?.HttpContext;
        if (ctx == null) return 0;
        return ctx.Items.TryGetValue(Inventory.Api.Infrastructure.ActiveCompanyMiddleware.ItemKey, out var v)
               && v is int id ? id : 0;
    }

    // ==================== فونت فارسی ====================

    private static string FontDir => Path.Combine(AppContext.BaseDirectory, "Resources", "fonts");

    private static void EnsureFonts()
    {
        if (_fontsRegistered) return;
        lock (FontLock)
        {
            if (_fontsRegistered) return;
            var reg = Path.Combine(FontDir, "Vazirmatn-Regular.ttf");
            var bold = Path.Combine(FontDir, "Vazirmatn-Bold.ttf");

            // فونت غایب قبلاً بی‌صدا نادیده گرفته می‌شد و بعد QuestPDF با فونت جانشین، متن
            // فارسی را ناخوانا/بریده چاپ می‌کرد (یا خطای مبهم می‌داد). اکنون علت روشن است.
            if (!File.Exists(reg))
                throw new InvalidOperationException(
                    $"فونت چاپ فارسی پیدا نشد: {reg}. پوشهٔ Resources/fonts را همراه خروجی API منتشر کنید " +
                    "(در csproj با «Content Include=\"Resources/fonts/**/*\"» کپی می‌شود).");

            using (var regularStream = File.OpenRead(reg))
                FontManager.RegisterFontWithCustomName("Vazirmatn", regularStream);
            if (File.Exists(bold))
            {
                using var boldStream = File.OpenRead(bold);
                FontManager.RegisterFontWithCustomName("Vazirmatn-Bold", boldStream);
            }
            _fontsRegistered = true;
        }
    }

    // ==================== سربرگ (PDF از مسیر روت API) ====================

    /// <summary>یافتن سربرگ نسبت به wwwroot، با پشتیبانی از نام فایل‌های قدیمی</summary>
    private string? ResolveLetterheadPath(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;

        var clean = fileName.Replace('\\', '/').TrimStart('/');
        if (clean.Contains("..")) return null;

        var webRoot = _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");

        // قاعدهٔ مشترک هر سه چاپ (PrintAssetResolver): مقدار ثبت‌شده ممکن است
        // «uploads/letterheads/x.pdf»، «letterheads/x.pdf» یا فقط «x.pdf» باشد؛ در حالت
        // نامِ تنها فایل داخل wwwroot/uploads/letterheads — و اگر نبود، داخل مخزن سورس —
        // جست‌وجو می‌شود (با نادیده‌گرفتن تفاوت ي/ك عربی و نیم‌فاصله).
        var found = PrintAssetResolver.Letterhead(clean, webRoot, _env.ContentRootPath, AppContext.BaseDirectory);

        if (found == null)
        {
            _logger.LogWarning(
                "فایل سربرگ نامه صادره پیدا نشد. Value={Value}, Searched={Searched}",
                fileName, PrintAssetResolver.Describe(
                    PrintAssetResolver.LetterheadCandidates(clean, webRoot, _env.ContentRootPath,
                        AppContext.BaseDirectory)));
            return null;
        }

        // فقط PDF/تصویر؛ مقدارهایی که به قالب MRT یا فایل دیگر اشاره می‌کنند نادیده گرفته
        // می‌شوند تا طرح جاسازی‌شده در قالب همان شرکت جایگزین شود.
        return PrintAssetResolver.IsRenderable(found) ? found : null;
    }

    /// <summary>
    /// فایل سربرگ ثبت‌شده روی رکورد شرکت — بدون جانشین‌سازی. مقدار نامعتبر
    /// (مسیر قالب MRT، فایل غایب یا نوع غیرقابل‌رندر) نادیده گرفته می‌شود تا
    /// سربرگ جاسازی‌شده در قالب همان شرکت جایگزین شود.
    /// </summary>
    private string? ResolveRegisteredLetterheadFile(SystemCompany? company)
        => ResolveLetterheadPath(company?.LetterheadFileName);

    /// <summary>برای پیام خطا: فایل ثبت‌شده به هر نوعی که باشد، اگر جایی موجود است مسیرش برمی‌گردد.</summary>
    private string? TryResolveAnyPath(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;

        var clean = fileName.Replace('\\', '/').TrimStart('/');
        if (clean.Contains("..")) return null;

        var webRoot = _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");
        var uploadClean = clean.StartsWith("uploads/", StringComparison.OrdinalIgnoreCase)
            ? clean["uploads/".Length..]
            : clean;
        var uploadFileName = Path.GetFileName(uploadClean);
        var candidates = new[]
        {
            Path.Combine(webRoot, "uploads", uploadClean),
            Path.Combine(webRoot, "uploads", "letterheads", uploadFileName),
            Path.Combine(webRoot, clean),
            Path.Combine(_env.ContentRootPath, clean),
            Path.Combine(AppContext.BaseDirectory, clean)
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    // ==================== سربرگ جاسازی‌شده در قالب MRT شرکت ====================

    /// <summary>
    /// طرح سربرگ طراحی‌شدهٔ هر شرکت داخل فایل قالب چاپ همان شرکت
    /// (Reports/OutgoingLetters/Companies/{CompanyId}/Outgoing-{Size}.mrt)
    /// به‌صورت Watermark.ImageBytes ذخیره شده است. این متد همان تصویر را
    /// استخراج و در پوشهٔ موقت کش می‌کند تا نامهٔ هر شرکت روی سربرگ خودش
    /// چاپ شود — حتی اگر رکورد شرکت در بانک اطلاعاتی سربرگی ثبت نکرده باشد
    /// یا فایل‌های wwwroot روی سرور موجود نباشند (قالب‌ها همراه بیلد منتشر می‌شوند).
    /// </summary>
    private string? ExtractTemplateLetterhead(int companyId, bool isA5)
    {
        var sizes = isA5 ? new[] { "A5", "A4" } : new[] { "A4", "A5" };
        foreach (var templateSize in sizes)
        {
            var templatePath = FindCompanyTemplate(companyId, templateSize);
            if (templatePath == null) continue;

            try
            {
                var templateInfo = new FileInfo(templatePath);
                var cacheKey = $"outgoing-letterhead:{templatePath}:{templateInfo.Length}:{templateInfo.LastWriteTimeUtc.Ticks}";
                if (_cache.TryGetValue(cacheKey, out string? cachedPath) && cachedPath != null && File.Exists(cachedPath))
                {
                    _logger.LogDebug("سربرگ MRT از کش آماده است. CompanyId={CompanyId}, TemplateSize={Size}", companyId, templateSize);
                    return cachedPath;
                }

                var watermarkBytes = ReadTemplateWatermark(templatePath);
                if (watermarkBytes is not { Length: > 0 })
                {
                    _logger.LogWarning(
                        "قالب MRT شرکت سربرگ جاسازی‌شده ندارد. CompanyId={CompanyId}, Path={Path}",
                        companyId, templatePath);
                    continue;
                }

                var templateIdentity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(templatePath))))[..16].ToLowerInvariant();
                var cachePath = Path.Combine(
                    Path.GetTempPath(), "totall-letterheads",
                    $"company-{companyId}-outgoing-{templateSize.ToLowerInvariant()}-{templateIdentity}-{templateInfo.Length}-{templateInfo.LastWriteTimeUtc.Ticks}.jpg");
                Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
                if (!File.Exists(cachePath))
                {
                    var temporaryPath = cachePath + $".{Guid.NewGuid():N}.tmp";
                    File.WriteAllBytes(temporaryPath, watermarkBytes);
                    try { File.Move(temporaryPath, cachePath, overwrite: true); }
                    finally { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
                }
                _cache.Set(cacheKey, cachePath, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(12),
                    Size = watermarkBytes.Length
                });

                _logger.LogInformation(
                    "سربرگ MRT بارگذاری و کش شد. CompanyId={CompanyId}, TemplateSize={TemplateSize}, Bytes={Bytes}",
                    companyId, templateSize, watermarkBytes.Length);
                return cachePath;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "استخراج سربرگ از قالب MRT ناموفق بود. CompanyId={CompanyId}, Path={Path}",
                    companyId, templatePath);
            }
        }
        return null;
    }

    /// <summary>
    /// تشخیص مسیر سربرگ یک نامه بدون تولید PDF؛ پاسخ روشن به این پرسش که
    /// «چرا طرح شرکت در Reports/OutgoingLetters/Companies خوانده نمی‌شود؟»
    /// </summary>
    public async Task<OutgoingLetterPrintDiagnosticsDto?> DiagnoseAsync(int letterId, string size)
    {
        var letter = await _db.OutgoingLetters.AsNoTracking()
            .Where(l => l.Id == letterId && !l.IsDelete)
            .Select(l => new { l.Id, l.CompanyId, l.CreatorUserId, l.SadereNumber, l.LetterNumber, l.Title })
            .FirstOrDefaultAsync();

        if (letter == null) return null;

        var normalizedSize = string.Equals(size, "A5", StringComparison.OrdinalIgnoreCase) ? "A5" : "A4";
        var isA5 = normalizedSize == "A5";

        var activeCompanyIds = await _db.SystemCompanies.AsNoTracking()
            .Where(c => c.IsActive).Select(c => c.Id).ToListAsync();

        var letterCompanyId = letter.CompanyId is > 0 ? letter.CompanyId : null;
        var requestCompanyId = ActiveCompanyIdFromContext();
        var effectiveCompanyId = letterCompanyId;
        var companySource = letterCompanyId != null ? "Letter" : "None";

        // قاعدهٔ چاپ و پیش‌نمایش: سربرگ از «شرکت فعال کاربر» گرفته می‌شود؛ این تشخیص هم
        // باید همان را نشان دهد، وگرنه پنل «تشخیص چاپ» شرکت دیگری را گزارش می‌کند.
        if (requestCompanyId > 0 && activeCompanyIds.Contains(requestCompanyId) && requestCompanyId != letterCompanyId)
        {
            effectiveCompanyId = requestCompanyId;
            companySource = "RequestActiveCompany";
        }

        if (effectiveCompanyId == null)
        {
            var pickId = activeCompanyIds.Count == 1
                ? activeCompanyIds[0]
                : requestCompanyId > 0 && activeCompanyIds.Contains(requestCompanyId) ? requestCompanyId : 0;
            if (pickId > 0)
            {
                effectiveCompanyId = pickId;
                companySource = activeCompanyIds.Count == 1 ? "OnlyActiveCompany" : "RequestActiveCompany";
            }
        }

        var company = effectiveCompanyId is int companyKey
            ? await _db.SystemCompanies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyKey)
            : null;

        var designId = effectiveCompanyId is int rawDesignId ? TemplateDesignId(rawDesignId) : (int?)null;
        var templatePath = effectiveCompanyId is int designCandidate
            ? FindCompanyTemplate(designCandidate, normalizedSize)
            : null;

        int? templateImageBytes = null;
        string? templateError = null;
        if (templatePath != null)
        {
            try
            {
                templateImageBytes = ReadTemplateWatermark(templatePath)?.Length ?? 0;
            }
            catch (Exception ex)
            {
                templateError = $"{ex.GetType().Name}: {ex.Message}";
            }
        }

        var registeredPath = company != null ? ResolveRegisteredLetterheadFile(company) : null;
        // همان قاعدهٔ خودِ چاپ: طرح قالب یا با کلید عمومی، یا برای شرکت‌های فهرست‌شده (۱۰۰۳ و ۱۰۰۵).
        var preferTemplate = PreferTemplateLetterhead
            || (effectiveCompanyId is int preferCompany
                && _templateLetterheadCompanyIds.Contains(TemplateDesignId(preferCompany)));

        string letterheadSource;
        if (preferTemplate && templatePath != null) letterheadSource = "Template";
        else if (registeredPath != null) letterheadSource = "Registered";
        else if (templatePath != null) letterheadSource = "Template";
        else letterheadSource = "None";

        var configuredRoot = _configuration["Reporting:Stimulsoft:TemplateRoot"];
        var templateRoot = string.IsNullOrWhiteSpace(configuredRoot)
            ? Path.Combine("Reports", "OutgoingLetters", "Companies")
            : configuredRoot.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        var roots = new[] { _env.ContentRootPath, AppContext.BaseDirectory, Directory.GetCurrentDirectory() }
            .Distinct().ToList();

        // آیا چیدمان چاپ از همین فایل طرح خوانده می‌شود؟
        var designLayout = effectiveCompanyId is int designCompanyId
            && UseDesignLayout(designCompanyId)
            && string.Equals(letterheadSource, "Template", StringComparison.OrdinalIgnoreCase)
            ? ReadDesignLayout(designCompanyId, isA5)
            : null;

        var companyRecordMissing = effectiveCompanyId != null && company == null;
        var hint = BuildDiagnosticsHint(
            letterCompanyId, companySource, effectiveCompanyId, companyRecordMissing,
            templatePath, templateError, registeredPath, preferTemplate, letterheadSource);

        return new OutgoingLetterPrintDiagnosticsDto
        {
            LetterId = letter.Id,
            LetterNumber = letter.SadereNumber ?? letter.LetterNumber,
            Title = letter.Title,
            LetterCompanyId = letterCompanyId,
            RequestActiveCompanyId = requestCompanyId > 0 ? requestCompanyId : null,
            EffectiveCompanyId = effectiveCompanyId,
            CompanySource = companySource,
            CompanyName = company?.Name,
            CompanyRecordMissing = companyRecordMissing,
            LetterheadFileName = company?.LetterheadFileName,
            TemplateDesignId = designId,
            CompanyTemplateMapApplied = designId != null && effectiveCompanyId != null && designId != effectiveCompanyId,
            TemplatePath = templatePath,
            TemplateImageBytes = templateImageBytes,
            TemplateError = templateError,
            RegisteredLetterheadPath = registeredPath,
            PreferTemplateLetterhead = preferTemplate,
            LetterheadSource = letterheadSource,
            DesignDriven = designLayout is { HasFullLayout: true },
            DesignLayoutSummary = designLayout is { HasFullLayout: true } layout
                ? $"از فایل طرح خوانده شد: {layout.Boxes.Count} جزء، بالای متن {layout.BodyTop:0.#}pt، " +
                  $"پایین متن {layout.ContentBottom:0.#}pt، ستون امضا {layout.Signatures.Count}، " +
                  $"کپشن‌ها {layout.HeaderBoxes.Count(box => box.Slot == OutgoingLetterDesignLayout.Slot.Caption)}"
                : null,
            TemplateRoot = templateRoot,
            SearchRoots = roots,
            AvailableDesigns = DescribeAvailableDesigns(templateRoot, roots.ToArray()),
            Hint = hint
        };
    }

    /// <summary>ساخت جملهٔ علت به فارسی — همان چیزی که در لاگ/پاسخ تشخیص دیده می‌شود.</summary>
    private static string BuildDiagnosticsHint(
        int? letterCompanyId,
        string companySource,
        int? effectiveCompanyId,
        bool companyRecordMissing,
        string? templatePath,
        string? templateError,
        string? registeredPath,
        bool preferTemplate,
        string letterheadSource)
    {
        if (letterCompanyId == null)
        {
            var how = companySource switch
            {
                "OnlyActiveCompany" => "چون تنها یک شرکت فعال وجود دارد",
                "RequestActiveCompany" => "بر اساس شرکت فعال انتخاب‌شده در بالای صفحه",
                _ => "و شرکتی هم قابل انتخاب نبود"
            };
            return effectiveCompanyId == null
                ? "این نامه شرکت صادرکننده (CompanyId) ندارد و هیچ شرکت فعالی هم پیدا نشد؛ طرح شرکت قابل انتخاب نیست."
                : $"این نامه شرکت صادرکننده (CompanyId) ندارد؛ شرکت {effectiveCompanyId} {how} انتخاب شد. " +
                  "اگر طرح چاپی متعلق به شرکت دیگری است، نامه را ویرایش کنید و «شرکت صادرکننده» را انتخاب کنید.";
        }

        if (companyRecordMissing)
            return $"شناسهٔ شرکت این نامه ({effectiveCompanyId}) در جدول SystemCompanies نیست یا غیرفعال است؛ " +
                   "رکورد شرکت را درست کنید یا شناسه را با CompanyTemplateMap نگاشت کنید.";

        if (templatePath == null)
            return $"هیچ قالب چاپی برای شرکت {effectiveCompanyId} پیدا نشد؛ پوشهٔ " +
                   $"Reports/OutgoingLetters/Companies/{effectiveCompanyId} یا فایل Outgoing-A4/A5.mrt را بررسی کنید. " +
                   "فهرست پوشه‌های موجود در AvailableDesigns آمده است.";

        if (templateError != null)
            return $"فایل قالب {templatePath} خوانده شد اما تصویر سربرگ آن قابل استخراج نیست ({templateError}).";

        if (registeredPath != null && !preferTemplate)
            return $"سربرگ چاپ از فایل ثبت‌شدهٔ شرکت استفاده می‌کند ({registeredPath}) و طرح داخل قالب نادیده گرفته می‌شود. " +
                   "برای چاپ با طرح پوشهٔ Companies یا مقدار Reporting:OutgoingLetters:PreferTemplateLetterhead=true را تنظیم کنید " +
                   "یا فایل ثبت‌شدهٔ شرکت (LetterheadFileName) را خالی کنید.";

        return letterheadSource == "Template"
            ? $"سربرگ چاپ از طرح داخل قالب شرکت خوانده می‌شود: {templatePath}"
            : "سربرگی برای این نامه پیدا نشد؛ چاپ بدون سربرگ خواهد بود.";
    }

    /// <summary>
    /// مختصات/رنگ سه مقدار شماره، تاریخ و پیوست از قالب خود شرکت — با کش کوتاه‌مدت،
    /// چون هر چاپ یک فایل XML بزرگ را می‌خواند. کلید کش شامل طول و زمان تغییر فایل است،
    /// بنابراین ویرایش قالب بلافاصله اثر می‌گذارد.
    /// </summary>
    private LetterheadMetaFields? ReadDeclaredMetaFields(string? templatePath)
    {
        if (string.IsNullOrWhiteSpace(templatePath)) return null;

        var info = new FileInfo(templatePath);
        if (!info.Exists) return null;

        var cacheKey = $"outgoing-meta-fields:{templatePath}:{info.Length}:{info.LastWriteTimeUtc.Ticks}";
        if (_cache.TryGetValue(cacheKey, out LetterheadMetaFields? cached) && cached != null) return cached;

        var parsed = LetterheadMetaFields.TryRead(templatePath);
        if (parsed != null)
        {
            _cache.Set(cacheKey, parsed, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1)
            });
        }
        return parsed;
    }

    private string? FindCompanyTemplate(int companyId, string size)
    {
        var memoKey = $"{companyId}|{size}";
        if (_requestTemplatePaths.TryGetValue(memoKey, out var memoized)) return memoized;

        var resolved = FindCompanyTemplateCore(companyId, size);
        _requestTemplatePaths[memoKey] = resolved;
        return resolved;
    }

    private string? FindCompanyTemplateCore(int companyId, string size)
    {
        // The active QuestPDF pipeline must honor the same template-root setting as the legacy renderer.
        var configuredRoot = _configuration["Reporting:Stimulsoft:TemplateRoot"];
        var templateRoot = string.IsNullOrWhiteSpace(configuredRoot)
            ? Path.Combine("Reports", "OutgoingLetters", "Companies")
            : configuredRoot.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

        // همان قاعدهٔ نامهٔ داخلی و صورتجلسه: تنظیمات → پوشهٔ داخل مخزن
        // (inventory/src/Inventory.Api/Reports/OutgoingLetters/Companies/{id}) → ContentRoot →
        // BaseDirectory → پوشهٔ جاری. پیش از این پوشهٔ مخزن بررسی نمی‌شد و قالب تازهٔ یک شرکت
        // (مثلاً ۱۰۰۵) تا اولین Publish کامل «وجود نداشت» و چاپ با خطای «سربرگ پیدا نشد» متوقف می‌شد.
        var roots = new[] { _env.ContentRootPath, AppContext.BaseDirectory };

        // شناسهٔ شرکت بین نصب‌ها یکسان نیست (هومپا در یکی 1003 و در دیگری 3)؛ نگاشت صریح
        // جلوی چاپ روی طرح شرکت دیگر را می‌گیرد.
        foreach (var designId in DesignCompanyIds(companyId))
        {
            var folders = PrintAssetResolver
                .TemplateFolders(PrintAssetResolver.OutgoingLetters, designId, templateRoot, roots)
                .ToList();

            foreach (var candidateFolder in folders)
            {
                var found = FindTemplateFile(candidateFolder, size, out var exactName);
                if (found == null) continue;

                if (designId != companyId)
                    _logger.LogInformation(
                        "قالب چاپ شرکت {CompanyId} از طرح شرکت {DesignCompanyId} استفاده می‌کند (Reporting:OutgoingLetters:CompanyTemplateMap). Path={Path}, Size={Size}",
                        companyId, designId, found, size);
                if (!exactName)
                    _logger.LogInformation(
                        "نام فایل قالب شرکت {CompanyId} مطابق استاندارد نیست؛ انتظار «{Expected}» بود و همین فایل استفاده شد: {Path}",
                        companyId, $"Outgoing-{size}.mrt", found);
                return found;
            }
        }

        // آخرین جای جست‌وجو: پوشهٔ طراحی قالب‌ها در ریشهٔ مخزن (Report/outgoingletter/{id}).
        var designFile = PrintAssetResolver.FirstExisting(
            PrintAssetResolver.DesignFolderCandidates("outgoingletter", TemplateDesignId(companyId),
                $"Report_{size}_OutgoingLetter.mrt", roots));
        if (designFile != null) return designFile;

        // قبلاً این حالت فقط LogDebug بود و در سطح پیش‌فرض Information هیچ اثری در لاگ نداشت؛
        // نتیجه: «طرح خوانده نمی‌شود» بدون هیچ سرنخی. اکنون پوشه‌های موجود هم فهرست می‌شوند.
        _logger.LogWarning(
            "هیچ قالب چاپی برای شرکت پیدا نشد. CompanyId={CompanyId}, DesignIds={DesignIds}, Size={Size}, " +
            "TemplateRoot={TemplateRoot}, SearchedRoots={SearchedRoots}, Searched={Searched}, AvailableDesigns={AvailableDesigns}",
            companyId, string.Join(",", DesignCompanyIds(companyId)), size, templateRoot,
            string.Join(" | ", roots.Distinct()),
            PrintAssetResolver.Describe(PrintAssetResolver.TemplateFolders(
                PrintAssetResolver.OutgoingLetters, TemplateDesignId(companyId), templateRoot, roots)),
            DescribeAvailableDesigns(templateRoot, roots));
        return null;
    }

    /// <summary>
    /// یافتن فایل قالب داخل پوشهٔ طرح یک شرکت. اگر نام فایل مطابق استاندارد
    /// (Outgoing-A4.mrt / Outgoing-A5.mrt) نباشد، همان پوشه بررسی می‌شود تا فایلی که
    /// طراح با نام دیگری ذخیره کرده «بی‌صدا نادیده» گرفته نشود.
    /// </summary>
    private static string? FindTemplateFile(string folder, string size, out bool exactName)
    {
        exactName = true;
        if (!Directory.Exists(folder)) return null;

        var expectedName = $"Outgoing-{size}.mrt";
        var expected = Path.Combine(folder, expectedName);
        if (File.Exists(expected)) return expected;

        var files = Directory.EnumerateFiles(folder, "*.mrt")
            .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (files.Length == 0) return null;

        var byName = files.FirstOrDefault(file =>
            string.Equals(Path.GetFileName(file), expectedName, StringComparison.OrdinalIgnoreCase));
        if (byName != null) { exactName = false; return byName; }

        var bySize = files.FirstOrDefault(file =>
            Path.GetFileNameWithoutExtension(file).Contains(size, StringComparison.OrdinalIgnoreCase));
        if (bySize != null) { exactName = false; return bySize; }

        if (files.Length == 1) { exactName = false; return files[0]; }
        return null;
    }

    /// <summary>فهرست پوشه‌های طرح موجود (برای پیام خطای قابل‌فهم در لاگ).</summary>
    private static string DescribeAvailableDesigns(string templateRoot, string[] roots)
    {
        var designs = new List<string>();
        foreach (var root in roots.Distinct())
        {
            var directory = Path.IsPathRooted(templateRoot) ? templateRoot : Path.Combine(root, templateRoot);
            if (!Directory.Exists(directory)) continue;
            foreach (var companyDirectory in Directory.EnumerateDirectories(directory)
                         .OrderBy(entry => entry, StringComparer.OrdinalIgnoreCase))
            {
                var files = Directory.EnumerateFiles(companyDirectory, "*.mrt")
                    .Select(Path.GetFileName);
                designs.Add($"{Path.GetFileName(companyDirectory)}:[{string.Join(",", files)}] @ {companyDirectory}");
            }
        }
        return designs.Count == 0 ? "هیچ پوشهٔ طرحی پیدا نشد" : string.Join(" | ", designs);
    }

    /// <summary>خواندن Watermark.ImageBytes از فایل قالب MRT (XML استیمول‌سافت).</summary>
    private static byte[]? ReadTemplateWatermark(string templatePath)
    {
        using var stream = File.OpenRead(templatePath);
        var document = XDocument.Load(stream, LoadOptions.None);
        var watermark = document.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "Watermark");
        var imageBytesValue = watermark?.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "ImageBytes")?.Value;
        if (string.IsNullOrWhiteSpace(imageBytesValue)) return null;
        return Convert.FromBase64String(imageBytesValue);
    }

    private static string ToPersianDigits(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value ?? string.Empty;

        var chars = value.ToCharArray();
        for (var index = 0; index < chars.Length; index++)
        {
            if (chars[index] is >= '0' and <= '9')
                chars[index] = (char)('\u06F0' + (chars[index] - '0'));
            else if (chars[index] is >= '\u0660' and <= '\u0669')
                chars[index] = (char)('\u06F0' + (chars[index] - '\u0660'));
        }

        return new string(chars);
    }

    private static string FaDate(DateTime? date)
    {
        if (date is null) return "—";
        var calendar = new PersianCalendar();
        var value = date.Value;
        return ToPersianDigits($"{calendar.GetYear(value)}/{calendar.GetMonth(value):00}/{calendar.GetDayOfMonth(value):00}");
    }

    // ==================== تولید PDF ====================

    /// <summary>
    /// تولید PDF نامه صادره — در دو نسخهٔ «با رونوشت» و «بدون رونوشت».
    /// نسخهٔ بدون رونوشت برای تحویل به سازمان مقصد است؛ نسخهٔ با رونوشت
    /// در پروندهٔ دبیرخانه باقی می‌ماند.
    /// </summary>
    public async Task<byte[]?> GeneratePdfAsync(int letterId, string size, bool withCopy = true,
        bool withMargin = true, bool withLetterhead = true, bool requireSignatures = true,
        int previewInkUserId = 0, int previewSignMode = 0, bool useActiveCompanyLetterhead = true)
    {
        var printTimer = Stopwatch.StartNew();
        // کلید کش باید «همهٔ» گزینه‌های مؤثر در خروجی را ببیند، وگرنه چاپ با/بدون سربرگ و
        // با/بدون امضا خروجی یکدیگر را از کش برمی‌داشت.
        var cacheKey = await BuildPrintCacheKeyAsync(letterId, size, withCopy, withMargin, withLetterhead, requireSignatures,
            previewInkUserId, previewSignMode, useActiveCompanyLetterhead);
        if (cacheKey == null) return null;

        // کش دیسک قبل از هر کاری: اگر همین خروجی قبلاً ساخته شده، چاپ فوری است.
        if (TryReadPrintCache(cacheKey) is { Length: > 0 } onDisk)
        {
            _logger.LogInformation(
                "OutgoingLetterPrintTiming LetterId={LetterId} Stage=print-cache-disk-hit TotalMs={TotalMs} Bytes={Bytes}",
                letterId, printTimer.ElapsedMilliseconds, onDisk.Length);
            return onDisk;
        }

        // رکورد پیش از شروع رندر در فرهنگ لغت منتشر می‌شود تا درخواست‌های هم‌زمان
        // (دوبار کلیک، تلاش مجدد پس از قطع مرورگر) همان رندر را await کنند.
        var (cached, startedHere) = RentRenderedPdf(cacheKey);
        if (!startedHere)
        {
            _logger.LogInformation(
                "چاپ نامه {LetterId}: خروجی آمادهٔ همین درخواست استفاده شد (کش {AgeMs}ms).",
                letterId, (int)(DateTime.UtcNow - cached.CreatedUtc).TotalMilliseconds);
            return await cached.Render;
        }

        try
        {
            var pdf = await GeneratePdfCoreAsync(letterId, size, withCopy, withMargin, withLetterhead, requireSignatures,
                previewInkUserId, previewSignMode, useActiveCompanyLetterhead);
            if (pdf == null) RenderedPdfs.TryRemove(new KeyValuePair<string, CachedRender>(cacheKey, cached));
            else WritePrintCache(cacheKey, pdf);

            _logger.LogInformation(
                "OutgoingLetterPrintTiming LetterId={LetterId} Stage=print-complete TotalMs={TotalMs} Bytes={Bytes}",
                letterId, printTimer.ElapsedMilliseconds, pdf?.Length ?? 0);
            if (printTimer.ElapsedMilliseconds >= SlowPrintWarningMs)
            {
                // یک خط برای پشتیبانی: کدام مرحله کند بوده است.
                var breakdown = string.Join("، ", _stageTimings
                    .Where(stage => stage.Ms > 0)
                    .OrderByDescending(stage => stage.Ms)
                    .Select(stage => $"{stage.Stage}={stage.Ms}ms"));
                _logger.LogWarning(
                    "OutgoingLetterPrintTiming SLOW LetterId={LetterId} Size={Size} WithLetterhead={WithLetterhead} TotalMs={TotalMs} Stages(slowest-first)={Stages}",
                    letterId, size, withLetterhead, printTimer.ElapsedMilliseconds,
                    breakdown.Length == 0 ? "—" : breakdown);
            }

            cached.Complete(pdf);
            return pdf;
        }
        catch (Exception ex)
        {
            // خطا هرگز کش نمی‌شود؛ تلاش بعدی باید واقعاً دوباره رندر کند.
            RenderedPdfs.TryRemove(new KeyValuePair<string, CachedRender>(cacheKey, cached));
            cached.Fail(ex);
            throw;
        }
    }

    /// <summary>
    /// رکورد رندرِ این کلید را برمی‌گرداند؛ اگر تازه ساخته شد <c>StartedHere=true</c> است و فقط
    /// همان فراخوان مسئول رندر است. رکورد منقضی با مقایسهٔ خودِ نمونه حذف می‌شود تا رکورد تازهٔ
    /// درخواست دیگری پاک نشود.
    /// </summary>
    private static (CachedRender Render, bool StartedHere) RentRenderedPdf(string cacheKey)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (RenderedPdfs.TryGetValue(cacheKey, out var existing))
            {
                if (DateTime.UtcNow - existing.CreatedUtc < RenderedPdfLifetime)
                    return (existing, false);

                RenderedPdfs.TryRemove(new KeyValuePair<string, CachedRender>(cacheKey, existing));
            }

            PruneRenderedPdfs();
            var fresh = new CachedRender(DateTime.UtcNow);
            if (RenderedPdfs.TryAdd(cacheKey, fresh))
                return (fresh, true);
        }

        // رقابت شدید و غیرمنتظره: بدون کش رندر می‌کنیم تا درخواست کاربر معلق نماند.
        return (new CachedRender(DateTime.UtcNow), true);
    }

    // ==================== کش دیسک ====================

    /// <summary>
    /// خروجی چاپِ همین هش، اگر روی دیسک موجود و تازه باشد. نوشتن اتمیک است (فایل موقت +
    /// Move) تا خواننده هرگز فایل نیمه‌نوشته نبیند.
    /// </summary>
    private byte[]? TryReadPrintCache(string cacheKey)
    {
        try
        {
            var path = PrintCachePath(cacheKey);
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            if (DateTime.UtcNow - info.LastWriteTimeUtc > PrintCacheLifetime)
            {
                try { info.Delete(); } catch { /* پاک‌نشدن فایل، چاپ را متوقف نمی‌کند */ }
                return null;
            }

            var bytes = File.ReadAllBytes(path);
            return bytes.Length > 0 ? bytes : null;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "خواندن کش چاپ از دیسک ناموفق بود (نادیده گرفته می‌شود).");
            return null;
        }
    }

    private void WritePrintCache(string cacheKey, byte[] pdf)
    {
        try
        {
            Directory.CreateDirectory(PrintCacheDirectory);
            var path = PrintCachePath(cacheKey);
            var temporary = path + ".tmp";
            File.WriteAllBytes(temporary, pdf);
            File.Move(temporary, path, overwrite: true);
            PrunePrintCache();
        }
        catch (Exception ex)
        {
            // کش فقط «سرعت» است؛ اگر نوشتن نشد، چاپ همین حالا انجام شده و ادامه می‌دهیم.
            _logger.LogDebug(ex, "نوشتن کش چاپ روی دیسک ناموفق بود (نادیده گرفته می‌شود).");
        }
    }

    private static string PrintCachePath(string cacheKey) =>
        Path.Combine(PrintCacheDirectory, cacheKey.Replace(':', '-') + ".pdf");

    /// <summary>نگه‌داشتن سقف فایل‌ها: قدیمی‌ترین‌ها حذف می‌شوند تا پوشهٔ موقت رشد نکند.</summary>
    private static void PrunePrintCache()
    {
        try
        {
            var directory = new DirectoryInfo(PrintCacheDirectory);
            if (!directory.Exists) return;
            var files = directory.GetFiles("*.pdf");
            if (files.Length <= PrintCacheMaxFiles) return;

            foreach (var file in files.OrderByDescending(file => file.LastWriteTimeUtc).Skip(PrintCacheMaxFiles))
            {
                try { file.Delete(); } catch { /* فایل قفل‌شده در پاک‌سازی بعدی حذف می‌شود */ }
            }
        }
        catch
        {
            // پاک‌سازی بهترین‌تلاش است.
        }
    }

    /// <summary>پاک‌سازی دوره‌ای انقضاشده‌ها تا حافظه با هر چاپ جدید رشد نکند.</summary>
    private static void PruneRenderedPdfs()
    {
        if (RenderedPdfs.Count < 24) return;
        var now = DateTime.UtcNow;
        foreach (var entry in RenderedPdfs)
        {
            if (now - entry.Value.CreatedUtc >= RenderedPdfLifetime)
                RenderedPdfs.TryRemove(entry.Key, out _);
        }
    }

    /// <summary>
    /// اثر انگشت (hash) دادهٔ مؤثر در چاپ: خود نامه، امضاکنندگان، رونوشت‌ها و پیوست‌ها.
    /// با هر ویرایش نامه/امضا، کلید عوض می‌شود و خروجی کهنه چاپ نمی‌شود.
    /// </summary>
    private async Task<string?> BuildPrintCacheKeyAsync(int letterId, string size, bool withCopy, bool withMargin, bool withLetterhead, bool requireSignatures,
        int previewInkUserId = 0, int previewSignMode = 0, bool useActiveCompanyLetterhead = true)
    {
        var row = await _db.OutgoingLetters.AsNoTracking()
            .Where(l => l.Id == letterId && !l.IsDelete)
            .Select(l => new
            {
                l.CompanyId,
                l.SadereNumber,
                l.LetterNumber,
                l.DateSadere,
                l.DateSabt,
                l.Title,
                l.Text,
                l.ReceiverOrganization,
                l.ReceiverName,
                l.ReceiverTitle,
                l.CopyTo,
                l.ExternalRefNumber,
                SignerCount = _db.OutgoingLetterSigners.Count(s => s.SourceId == l.Id && !s.IsDelete),
                SignedCount = _db.OutgoingLetterSigners.Count(s => s.SourceId == l.Id && !s.IsDelete && s.IsSigned),
                SignerOrderSum = _db.OutgoingLetterSigners.Where(s => s.SourceId == l.Id && !s.IsDelete).Sum(s => (int?)s.Order) ?? 0,
                CopyToCount = _db.OutgoingLetterCopyToes.Count(c => c.OutgoingLetterId == l.Id && !c.IsDelete),
                CopyToLastId = _db.OutgoingLetterCopyToes.Where(c => c.OutgoingLetterId == l.Id && !c.IsDelete).Max(c => (int?)c.Id) ?? 0,
                AttachmentCount = _db.AppAttachments.Count(a => a.Module == "OutgoingLetters" && a.RefId == l.Id)
            })
            .FirstOrDefaultAsync();

        if (row == null)
        {
            _logger.LogInformation("چاپ نامه {LetterId}: نامه پیدا نشد.", letterId);
            return null;
        }

        // مبنای سربرگ در «پیش‌نمایش روی سربرگ شرکت فعال» خودِ شرکت فعال کاربر است، نه شرکت
        // نامه؛ پس باید در کلید کش هم بیاید وگرنه خروجی شرکت دیگر از کش برمی‌گردد.
        var letterheadCompanyId = row.CompanyId;
        if (useActiveCompanyLetterhead)
        {
            var activeForLetterhead = ActiveCompanyIdFromContext();
            if (activeForLetterhead > 0) letterheadCompanyId = activeForLetterhead;
        }

        var material = string.Join('\u001f',
            letterId.ToString(CultureInfo.InvariantCulture),
            size.ToUpperInvariant(),
            withCopy ? "1" : "0", withMargin ? "1" : "0", withLetterhead ? "1" : "0", requireSignatures ? "1" : "0",
            // پیش‌نمایش با تصویر امضا/مهرِ خودِ کاربر خروجی دیگری دارد و نباید از کش نسخهٔ عادی بیاید.
            $"ink{previewInkUserId}-{previewSignMode}",
            row.CompanyId?.ToString(CultureInfo.InvariantCulture) ?? "-",
            letterheadCompanyId?.ToString(CultureInfo.InvariantCulture) ?? "-",
            withLetterhead ? PrintTemplateCacheStamp(letterheadCompanyId, size) : "no-letterhead",
            row.SadereNumber, row.LetterNumber,
            row.DateSadere?.Ticks.ToString(CultureInfo.InvariantCulture) ?? "-",
            row.DateSabt.Ticks.ToString(CultureInfo.InvariantCulture),
            row.Title, row.Text, row.ReceiverOrganization, row.ReceiverName, row.ReceiverTitle,
            row.CopyTo, row.ExternalRefNumber,
            row.SignerCount.ToString(CultureInfo.InvariantCulture),
            row.SignedCount.ToString(CultureInfo.InvariantCulture),
            row.SignerOrderSum.ToString(CultureInfo.InvariantCulture),
            row.CopyToCount.ToString(CultureInfo.InvariantCulture),
            row.CopyToLastId.ToString(CultureInfo.InvariantCulture),
            row.AttachmentCount.ToString(CultureInfo.InvariantCulture));

        return "outgoing-print-v3-mrt-meta:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)));
    }

    // Include the same file revision used by the parsed-field cache, not only letter data.
    private string PrintTemplateCacheStamp(int? companyId, string size)
    {
        if (companyId is not > 0) return "no-company-template";
        var path = FindCompanyTemplate(companyId.Value, size.ToUpperInvariant());
        if (path == null) return "missing-template";
        var info = new FileInfo(path);
        return info.Exists
            ? $"{path}:{info.Length}:{info.LastWriteTimeUtc.Ticks}"
            : $"{path}:missing";
    }

    /// <summary>رندر واقعی نامه (بدون کش) — همان پیاده‌سازی قبلی GeneratePdfAsync.</summary>
    private async Task<byte[]?> GeneratePdfCoreAsync(int letterId, string size, bool withCopy = true, bool withMargin = true, bool withLetterhead = true, bool requireSignatures = true,
        int previewInkUserId = 0, int previewSignMode = 0, bool useActiveCompanyLetterhead = true)
    {
        var total = Stopwatch.StartNew();
        long lastStageMs = 0;
        _stageTimings.Clear();
        void MarkStage(string stage)
        {
            var elapsed = total.ElapsedMilliseconds;
            var stageMs = elapsed - lastStageMs;
            _stageTimings.Add((stage, stageMs));
            _logger.LogInformation(
                "OutgoingLetterPrintTiming LetterId={LetterId} Stage={Stage} StageMs={StageMs} TotalMs={TotalMs}",
                letterId, stage, stageMs, elapsed);
            lastStageMs = elapsed;
        }

        // One query returns the letter, its company record (when set), and attachment existence.
        var printData = await (
            from l in _db.OutgoingLetters.AsNoTracking()
            join c in _db.SystemCompanies.AsNoTracking() on l.CompanyId equals (int?)c.Id into companies
            from c in companies.DefaultIfEmpty()
            where l.Id == letterId && !l.IsDelete
            select new
            {
                Letter = l,
                Company = c,
                AttachmentCount = _db.AppAttachments.AsNoTracking()
                    .Count(a => a.Module == "OutgoingLetters" && a.RefId == l.Id)
            }).FirstOrDefaultAsync();
        MarkStage("db-letter-company-attachments");
        if (printData == null)
        {
            MarkStage("complete-not-found");
            return null;
        }

        var letter = printData.Letter;
        var letterCompanyId = letter.CompanyId;
        var hasCompanyId = letterCompanyId is > 0;
        var company = printData.Company;
        var activeCompanies = await _db.SystemCompanies.AsNoTracking().Where(c => c.IsActive)
            .Select(c => new { c.Id, c.LetterheadFileName }).ToListAsync();

        // ── سربرگ «شرکت فعالِ کاربر» — قاعدهٔ پیش‌فرض چاپ و پیش‌نمایش ──
        // تصمیم کارفرما: نامه باید روی سربرگ شرکتی چاپ/نمایش داده شود که کاربر الان در آن
        // کار می‌کند. اگر در درخواست شرکت فعالی نباشد (ارسال ایمیل خودکار، کار پس‌زمینه)
        // به شرکت خودِ نامه برمی‌گردیم تا هیچ چاپی بی‌سربرگ نماند.
        if (useActiveCompanyLetterhead)
        {
            var requestedId = ActiveCompanyIdFromContext();
            if (requestedId > 0 && activeCompanies.Any(c => c.Id == requestedId))
            {
                var overrideCompany = requestedId == company?.Id
                    ? company
                    : await _db.SystemCompanies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == requestedId);
                if (overrideCompany != null)
                {
                    company = overrideCompany;
                    hasCompanyId = true; // مسیر «انتخاب خودکار شرکت» اجرا نشود
                    _logger.LogInformation(
                        "نامه {LetterId} روی سربرگ شرکت فعال چاپ/نمایش داده می‌شود. LetterCompanyId={LetterCompanyId}, ActiveCompanyId={ActiveCompanyId}",
                        letterId, letterCompanyId, requestedId);
                }
            }
        }
        if (!hasCompanyId)
        {
            // نامهٔ بدون شرکت (دادهٔ قدیمی): فقط وقتی مجاز به انتخاب خودکار هستیم که
            // «تنها یک شرکت فعال» وجود داشته باشد یا شرکت فعالِ درخواست مشخص باشد.
            // پیش‌تر اولین شرکتِ دارای سربرگ انتخاب می‌شد و روی نصب چندشرکتی، نامه روی
            // سربرگ شرکت دیگری چاپ می‌شد.
            var activeCompanyId = ActiveCompanyIdFromContext();
            var pickId = activeCompanies.Count == 1
                ? activeCompanies[0].Id
                : activeCompanyId > 0 && activeCompanies.Any(c => c.Id == activeCompanyId)
                    ? activeCompanyId
                    : 0;
            company = pickId > 0
                ? await _db.SystemCompanies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == pickId)
                : null;
            MarkStage("db-default-company");
            _logger.LogWarning(
                "نامه {LetterId} CompanyId ندارد؛ شرکت انتخابی برای چاپ: {SelectedCompanyId} (شرکت‌های فعال: {ActiveCount}, شرکت فعال درخواست: {RequestCompanyId}).",
                letterId, company?.Id, activeCompanies.Count, activeCompanyId);
        }

        var selectedCompanyId = company?.Id ?? letterCompanyId;
        var companyRecordMissing = hasCompanyId && company == null;
        var isA5 = string.Equals(size, "A5", StringComparison.OrdinalIgnoreCase);

        // ── فروغ آریا (پیش‌فرض شرکت‌های ۱ و ۲): سربرگ همیشه از فایل
        //    wwwroot/uploads/letterheads/forough-letterhead.pdf می‌آید ──
        // درخواست کارفرما: نامهٔ صادرهٔ شرکت ۱ (فروغ آریا) با سربرگ شرکت ۱۰۰۵ چاپ می‌شد؛
        // علت این بود که فایل ثبت‌شده روی رکورد شرکت یا طرح جاسازی‌شده در قالب می‌توانست از
        // خانوادهٔ شرکت دیگری باشد. برای شرکت‌های فروغ آریا هیچ منبع دیگری بررسی نمی‌شود.
        string? letterheadPath;
        string? templateLetterheadPath = null;
        bool letterheadFromTemplate;
        OutgoingLetterDesignLayout? designLayout;

        var isForough = withLetterhead && selectedCompanyId is int foroughCandidate && IsForoughCompany(foroughCandidate);
        if (isForough)
        {
            letterheadPath = ResolveForoughLetterhead(isA5, out letterheadFromTemplate);
            _logger.LogInformation(
                "سربرگ نامه {LetterId} از فایل اختصاصی فروغ آریا خوانده شد. CompanyId={CompanyId}, Path={Path}, RegisteredIgnored={Registered}",
                letterId, selectedCompanyId, letterheadPath, company?.LetterheadFileName ?? "—");

            if (letterheadPath == null && hasCompanyId)
                throw new RequiredCompanyLetterheadPrintException(
                    $"سربرگ شرکت «{(string.IsNullOrWhiteSpace(company?.Name) ? "فروغ آریا" : company!.Name)}» پیدا نشد؛ " +
                    $"چاپ متوقف شد. فایل «{PrintAssetResolver.ForoughLetterheadFileName}» را در مسیر " +
                    "wwwroot/uploads/letterheads قرار دهید (یا از مسیر «سیستم ← شرکت‌ها» بارگذاری کنید).");

            // چیدمان چاپ از فایل طرح همان شرکت (Reports/OutgoingLetters/Companies/1) خوانده
            // می‌شود؛ شرکت‌های فروغ آریا همیشه طراحی‌محور چاپ می‌شوند، فارغ از
            // Reporting:OutgoingLetters:DesignDrivenCompanyIds.
            designLayout = withLetterhead && selectedCompanyId is > 0
                ? ReadDesignLayout(selectedCompanyId!.Value, isA5)
                : null;
            if (designLayout != null)
                _logger.LogInformation(
                    "چاپ نامه {LetterId} با چیدمان فایل طرح انجام می‌شود. CompanyId={CompanyId}, BodyTop={BodyTop}, ContentBottom={ContentBottom}",
                    letterId, selectedCompanyId, designLayout.BodyTop, designLayout.ContentBottom);
        }
        else
        {
            var registeredPath = withLetterhead && !companyRecordMissing ? ResolveRegisteredLetterheadFile(company) : null;
            templateLetterheadPath = withLetterhead && selectedCompanyId is > 0
                ? ExtractTemplateLetterhead(selectedCompanyId.Value, isA5)
                : null;
            // اولویت منبع سربرگ: پیش‌فرض = فایل ثبت‌شدهٔ شرکت، وگرنه طرح جاسازی‌شده در قالب MRT.
            // با Reporting:OutgoingLetters:PreferTemplateLetterhead=true طرح پوشهٔ
            // Reports/OutgoingLetters/Companies/{id} اولویت می‌گیرد (همان‌جا که طرح‌ها نگهداری می‌شوند).
            // اولویت طرح قالب: یا با کلید عمومی، یا برای شرکت‌های فهرست‌شده (پیش‌فرض ۱۰۰۳ و ۱۰۰۵).
            var preferTemplate = PreferTemplateLetterhead
                || (selectedCompanyId is int preferCompany && _templateLetterheadCompanyIds.Contains(TemplateDesignId(preferCompany)));
            // گارد «سربرگ شرکت دیگر»: اگر فایل ثبت‌شده از آنِ شرکت دیگری باشد و قالب طرح
            // سربرگ شرکتِ درست را داشته باشد، فایل ثبت‌شده نادیده گرفته می‌شود.
            if (registeredPath != null && RegisteredLetterheadBelongsToAnotherCompany(selectedCompanyId ?? 0, registeredPath))
            {
                var replacement = templateLetterheadPath;
                _logger.LogWarning(
                    "فایل ثبت‌شدهٔ شرکت {CompanyId} سربرگ شرکت دیگری است و نادیده گرفته شد. RegisteredPath={RegisteredPath}, TemplatePath={TemplatePath}, Fallback={Fallback}",
                    selectedCompanyId, registeredPath, templateLetterheadPath,
                    replacement != null ? "طرح قالب" : "همان فایل ثبت‌شده (قالب جایگزین ندارد)");
                if (replacement != null) registeredPath = null;
            }

            letterheadPath = preferTemplate && templateLetterheadPath != null
                ? templateLetterheadPath
                : registeredPath ?? templateLetterheadPath;
            if (withLetterhead && !preferTemplate && registeredPath != null && templateLetterheadPath != null)
                _logger.LogInformation(
                    "فایل ثبت‌شدهٔ شرکت بر طرح قالب اولویت دارد. CompanyId={CompanyId}, RegisteredPath={RegisteredPath}, TemplatePath={TemplatePath}. " +
                    "برای چاپ با طرح پوشهٔ Companies مقدار Reporting:OutgoingLetters:PreferTemplateLetterhead=true را تنظیم کنید " +
                    "یا LetterheadFileName شرکت را خالی کنید.",
                    selectedCompanyId, registeredPath, templateLetterheadPath);
            letterheadFromTemplate = letterheadPath != null && letterheadPath == templateLetterheadPath;

            // چیدمان چاپ از فایل طرح همان شرکت (اگر قالبش گیرنده/عنوان/متن را اعلام کند).
            designLayout = withLetterhead && selectedCompanyId is > 0 && UseDesignLayout(selectedCompanyId.Value)
                ? ReadDesignLayout(selectedCompanyId.Value, isA5)
                : null;
            if (designLayout != null)
                _logger.LogInformation(
                    "چاپ نامه {LetterId} با چیدمان فایل طرح انجام می‌شود. CompanyId={CompanyId}, BodyTop={BodyTop}, ContentBottom={ContentBottom}",
                    letterId, selectedCompanyId, designLayout.BodyTop, designLayout.ContentBottom);
        }

        if (withLetterhead && letterheadPath == null && !hasCompanyId)
        {
            // فقط نصب‌های تک‌شرکتیِ بدون رکورد شرکت: هیچ شرکت دیگری وجود ندارد که
            // اشتباهاً سربرگش استفاده شود. در نصب چندشرکتی هرگز سربرگ نمی‌گذاریم و
            // پایین‌تر خطای روشن داده می‌شود.
            if (activeCompanies.Count == 0)
            {
                letterheadPath = ResolveLetterheadPath(
                    $"uploads/letterheads/{PrintAssetResolver.ForoughLetterheadFileName}");
                if (letterheadPath == null)
                {
                    var hrLogoPath = await _db.HrMainCompanies.AsNoTracking()
                        .Select(c => c.LogoPath)
                        .FirstOrDefaultAsync();
                    MarkStage("db-hr-letterhead-logo");
                    letterheadPath = ResolveLetterheadPath(hrLogoPath);
                }
            }
        }
        MarkStage("letterhead-resolution-cache");

        if (withLetterhead && letterheadPath == null && !hasCompanyId && activeCompanies.Count > 0)
        {
            _logger.LogError(
                "چاپ نامه {LetterId} متوقف شد: نامه به هیچ شرکتی متصل نیست و نصب چندشرکتی است (شرکت‌های فعال: {ActiveCount}).",
                letterId, activeCompanies.Count);
            throw new RequiredCompanyLetterheadPrintException(
                "این نامه به هیچ شرکتی متصل نیست و سامانه چند شرکت فعال دارد؛ برای جلوگیری از چاپ روی سربرگ شرکت دیگر، " +
                "ابتدا شرکتِ نامه را مشخص کنید (ویرایش نامه ← شرکت) یا از بالای صفحه شرکت درست را انتخاب و دوباره چاپ کنید.");
        }

        if (withLetterhead && letterheadPath == null && hasCompanyId)
        {
            var companyName = string.IsNullOrWhiteSpace(company?.Name)
                ? letterCompanyId?.ToString(CultureInfo.InvariantCulture) ?? "شرکت"
                : company!.Name;
            var configuredStatus = companyRecordMissing
                ? "رکورد شرکت در بانک اطلاعاتی پیدا نشد"
                : string.IsNullOrWhiteSpace(company?.LetterheadFileName)
                    ? "روی رکورد شرکت فایلی ثبت نشده است"
                    : TryResolveAnyPath(company?.LetterheadFileName) is { } existing
                        ? $"فایل ثبت‌شده یافت شد ({existing}) اما نوع قابل‌چاپ نیست؛ فقط PDF/تصویر مجاز است"
                        : "فایل ثبت‌شده روی سرور پیدا نشد";
            var searchedTemplates = PrintAssetResolver.TemplateCandidates(
                PrintAssetResolver.OutgoingLetters, TemplateDesignId(selectedCompanyId ?? 0),
                $"Outgoing-{(isA5 ? "A5" : "A4")}.mrt",
                _configuration["Reporting:Stimulsoft:TemplateRoot"], _env.ContentRootPath, AppContext.BaseDirectory);
            var message =
                $"سربرگ شرکت «{companyName}» پیدا نشد؛ چاپ متوقف شد تا نامه روی صفحهٔ سفید چاپ نشود. " +
                $"وضعیت: {configuredStatus}؛ قالب MRT شرکت یافت نشد یا سربرگ جاسازی‌شده ندارد. " +
                $"مسیرهای بررسی‌شدهٔ قالب: {PrintAssetResolver.Describe(searchedTemplates)} | " +
                $"فایل‌های سربرگ ثبت‌شده: {PrintAssetResolver.Describe(PrintAssetResolver.LetterheadCandidates(company?.LetterheadFileName, _env.WebRootPath, _env.ContentRootPath, AppContext.BaseDirectory), 6)}";
            _logger.LogError(
                "چاپ نامه {LetterId} متوقف شد: سربرگ شرکت {CompanyId} یافت نشد. Configured={Configured}, ContentRoot={ContentRoot}, BaseDirectory={BaseDirectory}, WebRoot={WebRoot}",
                letterId, selectedCompanyId, company?.LetterheadFileName,
                _env.ContentRootPath, AppContext.BaseDirectory, _env.WebRootPath);
            throw new RequiredCompanyLetterheadPrintException(message);
        }

        var signers = await _db.OutgoingLetterSigners.AsNoTracking()
            .Include(s => s.User)
            .Where(s => s.SourceId == letterId && !s.IsDelete)
            .OrderBy(s => s.Order).ThenBy(s => s.Id)
            .ToListAsync();
        MarkStage("db-signers");

        var sematIds = signers.Where(s => s.SematId.HasValue).Select(s => s.SematId!.Value)
            .Distinct().ToArray();
        var signerUserIds = signers.Select(s => s.UserId).Distinct().ToArray();
        var sematRows = sematIds.Length == 0 && signerUserIds.Length == 0
            ? new List<SematPrintTitle>()
            : await _db.Semats.AsNoTracking()
                .Where(s => !s.IsDelete &&
                    (sematIds.Contains(s.SematId) ||
                     (s.UserId != null && signerUserIds.Contains(s.UserId.Value) && s.IsActive)))
                .OrderByDescending(s => s.DefaultSemat).ThenBy(s => s.SematId)
                .Select(s => new SematPrintTitle(s.SematId, s.UserId, s.Title, s.OnvanMokatebati, s.DefaultSemat, s.IsActive))
                .ToListAsync();
        var sematTitles = sematRows.Where(s => sematIds.Contains(s.SematId))
            .GroupBy(s => s.SematId)
            .ToDictionary(g => g.Key, g => string.IsNullOrWhiteSpace(g.First().CorrespondenceTitle) ? g.First().Title : g.First().CorrespondenceTitle!);
        var sematTitlesByUser = sematRows.Where(s => s.UserId.HasValue && s.IsActive)
            .GroupBy(s => s.UserId!.Value)
            .ToDictionary(g => g.Key, g => string.IsNullOrWhiteSpace(g.First().CorrespondenceTitle) ? g.First().Title : g.First().CorrespondenceTitle!);
        MarkStage("db-semat-titles");

        var copyTos = withCopy
            ? await _db.OutgoingLetterCopyToes.AsNoTracking()
                .Where(c => c.OutgoingLetterId == letterId && !c.IsDelete)
                .OrderBy(c => c.RowNo).ThenBy(c => c.Id)
                .ToListAsync()
            : new List<OutgoingLetterCopyTo>();
        MarkStage("db-copy-to");

        var missingSignatures = new List<string>();
        foreach (var signer in signers)
        {
            var name = FullName(signer.User);
            // در «پیش‌نمایش چاپ» کاربر جاری امضاشده فرض می‌شود تا جای امضا/مهر خود را ببیند.
            var signedForPrint = signer.IsSigned || (previewInkUserId > 0 && signer.UserId == previewInkUserId);
            // داشتن «امضا» یا «مهر» کافی است؛ کاربری که فقط مهر ثبت کرده هم باید بتواند
            // نامه را امضا و چاپ کند. فقط نبودِ هر دو، چاپ را متوقف می‌کند.
            if (!signedForPrint ||
                (GetCachedSignatureSvg(signer.User?.SignaturePath) == null &&
                 GetCachedStampSvg(signer.User?.StampPath) == null))
                missingSignatures.Add(string.IsNullOrWhiteSpace(name) ? $"کاربر {signer.UserId}" : name);
        }
        MarkStage("signature-read-decode-cache");
        if (missingSignatures.Count > 0)
        {
            if (requireSignatures)
                throw new OutgoingSignaturePrintException(
                    $"چاپ امکان‌پذیر نیست؛ تصویر امضا یا مهر این امضاکننده ثبت نشده است: {string.Join("، ", missingSignatures)}. " +
                    "این محدودیت مربوط به وضعیت امضای نامه است (نه دسترسی شما)؛ پس از تکمیل امضاها چاپ روی سربرگ انجام می‌شود.");

            // ایجادکننده/دریافت‌کنندهٔ نامه (کاربران غیر دبیرخانه) هم باید بتوانند نسخهٔ چاپی بگیرند؛
            // در این حالت جای امضای ناقص خالی/با نام و سِمَت چاپ می‌شود و چاپ متوقف نمی‌شود.
            // چاپ دیگر به تکمیل امضاها گره نمی‌خورد؛ جای امضای ناقص با نام و سِمَت چاپ می‌شود
            // (برای همهٔ کاربران، از جمله دبیرخانه و مدیر) تا پیش‌نمایش همیشه در دسترس باشد.
            _logger.LogInformation(
                "چاپ با امضای ناقص انجام شد. LetterId={LetterId} امضاکنندگان بدون امضا/مهر: {Missing}",
                letterId, string.Join("، ", missingSignatures));
        }

        _logger.LogInformation(
            "سربرگ نامه انتخاب شد. LetterId={LetterId}, CompanyId={CompanyId}, Path={LetterheadPath}, FromTemplate={FromTemplate}",
            letterId, selectedCompanyId, letterheadPath, letterheadFromTemplate);

        // ارتفاع ناحیهٔ سربرگِ همین چاپ: فقط برای تکرار «نوار سربرگ» روی صفحه‌های دوم و بعد.
        // منبعش همان عددی است که چیدمان برای سربرگ رزرو می‌کند (نه یک ثابت تازه).
        var headerBandHeight = designLayout?.HeaderBoxes
            .Where(box => box.Slot is OutgoingLetterDesignLayout.Slot.Number
                or OutgoingLetterDesignLayout.Slot.Date
                or OutgoingLetterDesignLayout.Slot.Attachment)
            .Select(box => box.Top + box.Height)
            .DefaultIfEmpty(0f)
            .Max() ?? 0f;
        if (headerBandHeight <= 0f)
            headerBandHeight = Math.Max(HomepaLetterheadLayout.ContentTop(isA5), isA5 ? 150f : 160f);
        // شرکت ۱: نوار تکراری = همان نوار خاکستریِ بالای هنر + ۱۲mm (نقطه‌ای که بدنه از آن
        // شروع می‌شود). با این عدد، صفحه‌های دوم و بعد سربرگ دارند و متن روی آن نمی‌افتد.
        if (selectedCompanyId is int bandCompany && IsForoughCompany(bandCompany))
        {
            var artwork = ArtworkMetaGeometry.For(isA5);
            headerBandHeight = artwork.Bottom + LetterPrintTemplate.MmToPoints(12f);
        }

        byte[] contentPdf;
        try
        {
            contentPdf = BuildContentPdfWithRecovery(
                letter, signers, sematTitles, sematTitlesByUser, printData.AttachmentCount,
                isA5, withCopy, copyTos,
                hasLetterhead: letterheadPath != null,
                letterheadCompanyId: selectedCompanyId,
                withMargin: withMargin,
                design: designLayout,
                previewInkUserId: previewInkUserId,
                previewSignMode: previewSignMode);
        }
        finally
        {
            MarkStage("questpdf-compose-and-render");
        }

        if (letterheadPath == null)
        {
            if (withLetterhead)
                _logger.LogWarning("سربرگ نامه پیدا نشد؛ PDF بدون سربرگ ساخته شد. LetterId={LetterId}", letterId);
            MarkStage("complete");
            return WithDocumentInfoIfDesignDriven(contentPdf, letter, designLayout);
        }

        try
        {
            byte[] overlaidPdf;
            try
            {
                overlaidPdf = OverlayOnLetterhead(contentPdf, letterheadPath, letterId, headerBandHeight);
            }
            finally
            {
                MarkStage("pdfsharp-letterhead-overlay");
            }
            MarkStage("complete");
            return WithDocumentInfoIfDesignDriven(overlaidPdf, letter, designLayout);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "قرار دادن سربرگ نامه ناموفق بود. LetterId={LetterId}, CompanyId={CompanyId}, Path={LetterheadPath}, FromTemplate={FromTemplate}",
                letterId, selectedCompanyId, letterheadPath, letterheadFromTemplate);

            if (templateLetterheadPath != null && !letterheadFromTemplate)
            {
                try
                {
                    var retriedPdf = OverlayOnLetterhead(contentPdf, templateLetterheadPath, letterId);
                    MarkStage("pdfsharp-template-fallback-overlay");
                    MarkStage("complete");
                    return WithDocumentInfoIfDesignDriven(retriedPdf, letter, designLayout);
                }
                catch (Exception retryEx)
                {
                    _logger.LogError(retryEx,
                        "اعمال سربرگ قالب MRT شرکت هم ناموفق بود. LetterId={LetterId}, CompanyId={CompanyId}, Path={TemplatePath}",
                        letterId, selectedCompanyId, templateLetterheadPath);
                    ex = retryEx;
                }
            }

            if (hasCompanyId)
            {
                var companyName = string.IsNullOrWhiteSpace(company?.Name)
                    ? letterCompanyId?.ToString(CultureInfo.InvariantCulture) ?? "شرکت"
                    : company!.Name;
                throw new RequiredCompanyLetterheadPrintException(
                    $"اعمال سربرگ شرکت «{companyName}» ناموفق بود؛ چاپ متوقف شد تا نامه روی صفحهٔ سفید چاپ نشود. جزئیات: {ex.Message}", ex);
            }
            MarkStage("complete-overlay-failed");
            return WithDocumentInfoIfDesignDriven(contentPdf, letter, designLayout);
        }
    }

    /// <summary>
    /// عنوان/موضوع/کلیدواژه‌های PDF را پر می‌کند تا نامه در بایگانی الکترونیک و جست‌وجوی
    /// سند پیدا شود. لایهٔ متنی PDF را موتور فونت (Skia) می‌سازد و بعضی حروف فارسی را در
    /// ToUnicode از دست می‌دهد؛ این متادیتا جای کپی/جست‌وجوی درون‌سندی را نمی‌گیرد ولی
    /// فهرست‌بندی و آرشیو را سالم نگه می‌دارد. هر خطایی اینجا نادیده گرفته می‌شود چون
    /// چاپ هرگز نباید به‌خاطر متادیتا متوقف شود.
    /// </summary>
    private static byte[] WithDocumentInfoIfDesignDriven(
        byte[] pdf, OutgoingLetter letter, OutgoingLetterDesignLayout? design)
        // فقط برای شرکت‌هایی که چاپشان از طرح خوانده می‌شود (فعلاً ۱۰۰۳)؛ بقیهٔ شرکت‌ها
        // دقیقاً مثل قبل چاپ می‌شوند.
        => design is { HasFullLayout: true } ? WithDocumentInfo(pdf, letter) : pdf;

    private static byte[] WithDocumentInfo(byte[] pdf, OutgoingLetter letter)
    {
        if (pdf.Length == 0) return pdf;
        try
        {
            using var input = new MemoryStream(pdf);
            using var document = PdfReader.Open(input, PdfDocumentOpenMode.Import);

            var title = string.IsNullOrWhiteSpace(letter.Title) ? "نامهٔ صادره" : letter.Title.Trim();
            document.Info.Title = title;
            document.Info.Author = "فروغ آریا — اتوماسیون اداری";
            document.Info.Creator = "Totall ERP";
            document.Info.Subject = PlainTextOf(letter.Text, 900);
            document.Info.Keywords = string.Join(" ", new[]
            {
                letter.SadereNumber, letter.LetterNumber, letter.ReceiverOrganization, title
            }.Where(value => !string.IsNullOrWhiteSpace(value)));

            using var output = new MemoryStream();
            document.Save(output, false);
            return output.Length > 0 ? output.ToArray() : pdf;
        }
        catch
        {
            return pdf;
        }
    }

    /// <summary>متن سادهٔ نامه (بدون تگ) برای متادیتای PDF.</summary>
    private static string PlainTextOf(string? html, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;
        var builder = new StringBuilder();
        var insideTag = false;
        foreach (var character in html)
        {
            if (character == '<') { insideTag = true; continue; }
            if (character == '>') { insideTag = false; builder.Append(' '); continue; }
            if (!insideTag) builder.Append(character);
            if (builder.Length > maxLength * 2) break;
        }

        var text = System.Net.WebUtility.HtmlDecode(builder.ToString())
            .Replace("\u200c", " ")
            .Replace("\n", " ")
            .Replace("\r", " ");
        while (text.Contains("  ", StringComparison.Ordinal)) text = text.Replace("  ", " ");
        text = text.Trim();
        return text.Length <= maxLength ? text : text[..maxLength];
    }

    private string? ResolveSignaturePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return null;
        var clean = relativePath.Replace('\\', '/').TrimStart('/');
        if (clean.Contains("..", StringComparison.Ordinal)) return null;
        var webRoot = _env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot");
        return new[]
        {
            Path.Combine(webRoot, clean),
            Path.Combine(webRoot, "uploads", clean),
            Path.Combine(_env.ContentRootPath, clean),
            Path.Combine(AppContext.BaseDirectory, clean)
        }.FirstOrDefault(File.Exists);
    }

    private byte[]? TryReadSignature(string? relativePath)
    {
        var path = ResolveSignaturePath(relativePath);
        if (path == null) return null;
        var info = new FileInfo(path);
        var key = $"outgoing-signature-bytes:{path}:{info.Length}:{info.LastWriteTimeUtc.Ticks}";
        return _cache.GetOrCreate(key, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(12);
            entry.Size = info.Length;
            return File.ReadAllBytes(path);
        });
    }

    private SignatureSvgData? GetCachedSignatureSvg(string? relativePath)
        => GetCachedInkSvg(relativePath, "signature", SignatureMaxWidth, SignatureMaxHeight);

    private SignatureSvgData? GetCachedStampSvg(string? relativePath)
        => GetCachedInkSvg(relativePath, "stamp", StampMaxWidth, StampMaxHeight);

    private SignatureSvgData? GetCachedInkSvg(string? relativePath, string kind, int maxWidth, int maxHeight)
    {
        var path = ResolveSignaturePath(relativePath);
        if (path == null) return null;
        var info = new FileInfo(path);
        var key = $"outgoing-{kind}-svg:{path}:{maxWidth}x{maxHeight}:{info.Length}:{info.LastWriteTimeUtc.Ticks}";
        var cacheTimer = Stopwatch.StartNew();
        var cacheHit = _cache.TryGetValue(key, out CachedSignature? cached);
        if (!cacheHit)
        {
            cached = _cache.GetOrCreate(key, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(12);
                entry.Size = Math.Max(info.Length, 1);
                return new CachedSignature(TryReadSignatureSvg(TryReadSignature(relativePath), maxWidth, maxHeight));
            });
        }

        if (!cacheHit || cacheTimer.ElapsedMilliseconds >= 100)
            _logger.LogInformation(
                "OutgoingLetterPrintTiming Stage=signature-svg-cache CacheHit={CacheHit} InputBytes={InputBytes} SvgChars={SvgChars} StageMs={StageMs}",
                cacheHit, info.Length, cached?.Data?.Svg.Length ?? 0, cacheTimer.ElapsedMilliseconds);
        return cached?.Data;
    }

    /// <summary>
    /// تبدیل امضا به مسیرهای SVG بدون پس‌زمینه. این مسیر چاپی عمداً PNG را به‌عنوان
    /// Image XObject در PDF نمی‌گذارد تا مشکل SMask/alpha در PDFsharp و درایور چاپگر حذف شود.
    /// </summary>
    private static SignatureSvgData? TryReadSignatureSvg(byte[]? pngBytes, int maxWidth = SignatureMaxWidth, int maxHeight = SignatureMaxHeight)
    {
        if (pngBytes is not { Length: > 0 }) return null;
        try
        {
            using var image = SixLabors.ImageSharp.Image.Load<Rgba32>(pngBytes);
            // Trim legacy uploads at render time too, so printing remains tight even before
            // the one-time disk migration has been run. Keep a four-pixel transparent border.
            var left = image.Width;
            var top = image.Height;
            var right = -1;
            var bottom = -1;
            image.ProcessPixelRows(accessor =>
            {
                for (var y = 0; y < accessor.Height; y++)
                {
                    var row = accessor.GetRowSpan(y);
                    for (var x = 0; x < row.Length; x++)
                    {
                        var px = row[x];
                        var inkAlpha = (int)((255 - Math.Min(px.R, Math.Min(px.G, px.B))) * px.A / 255);
                        if (inkAlpha < 24) continue;
                        left = Math.Min(left, x);
                        top = Math.Min(top, y);
                        right = Math.Max(right, x);
                        bottom = Math.Max(bottom, y);
                    }
                }
            });
            if (right < left || bottom < top) return null;
            var crop = new SixLabors.ImageSharp.Rectangle(left, top, right - left + 1, bottom - top + 1);
            image.Mutate(ctx => ctx.Crop(crop).Pad(crop.Width + 8, crop.Height + 8, new Rgba32(0, 0, 0, 0)));
            // Resize only after trimming; otherwise a large transparent canvas would reduce ink resolution.
            //
            // این سقف مستقیماً روی سنگینی خروجی اثر می‌گذارد: هر پیکسلِ جوهر در ادامه به
            // مستطیل‌های برداری SVG تبدیل می‌شود، پس تعداد مسیرها با مساحت تصویر رشد می‌کند.
            // جای امضا در چیدمان ۱۰۴×۵۲ پوینت (۱٫۴۴ اینچ) است؛ سقف قبلی ۱۲۰۰×۴۸۰ یعنی ۸۳۱ DPI،
            // نزدیک سه برابر کیفیت چاپ ۳۰۰ DPI. سقف ۶۰۰×۲۴۰ هنوز ۴۱۵ DPI می‌دهد (بالاتر از
            // نیاز چاپ) ولی تعداد مسیرها و حجم محتوای PDF را نصف می‌کند.
            if (image.Width > maxWidth || image.Height > maxHeight)
                image.Mutate(x => x.Resize(new ResizeOptions
                {
                    Mode = SixLabors.ImageSharp.Processing.ResizeMode.Max,
                    Size = new SixLabors.ImageSharp.Size(maxWidth, maxHeight),
                    Sampler = KnownResamplers.Lanczos3
                }));

            long red = 0, green = 0, blue = 0, weight = 0;
            image.ProcessPixelRows(accessor =>
            {
                for (var y = 0; y < accessor.Height; y++)
                {
                    var row = accessor.GetRowSpan(y);
                    foreach (var px in row)
                    {
                        var min = Math.Min(px.R, Math.Min(px.G, px.B));
                        var inkAlpha = (int)((255 - min) * px.A / 255);
                        if (inkAlpha < 24) continue; // eliminate white/near-white paper pixels
                        red += (long)px.R * inkAlpha;
                        green += (long)px.G * inkAlpha;
                        blue += (long)px.B * inkAlpha;
                        weight += inkAlpha;
                    }
                }
            });
            if (weight == 0) return null;

            // Eight opacity bands retain antialiased edges without relying on a raster alpha mask.
            // Classify every pixel once, then close/open horizontal runs as the band changes.
            // The previous implementation rescanned every row eight times (once per opacity band).
            var paths = Enumerable.Range(0, 9).Select(_ => new StringBuilder()).ToArray();
            image.ProcessPixelRows(accessor =>
            {
                for (var y = 0; y < accessor.Height; y++)
                {
                    var row = accessor.GetRowSpan(y);
                    var activeLevel = 0;
                    var runStart = -1;
                    for (var x = 0; x <= row.Length; x++)
                    {
                        var pixelLevel = 0;
                        if (x < row.Length)
                        {
                            var px = row[x];
                            var min = Math.Min(px.R, Math.Min(px.G, px.B));
                            var alpha = (int)((255 - min) * px.A / 255);
                            if (alpha >= 24) pixelLevel = Math.Clamp((alpha + 15) / 32, 1, 8);
                        }

                        if (pixelLevel == activeLevel) continue;
                        if (activeLevel > 0 && runStart >= 0)
                        {
                            var length = x - runStart;
                            paths[activeLevel].Append('M').Append(runStart).Append(' ').Append(y)
                                .Append('h').Append(length).Append("v1h-").Append(length).Append('z');
                        }

                        activeLevel = pixelLevel;
                        runStart = pixelLevel > 0 ? x : -1;
                    }
                }
            });

            var color = $"#{(byte)(red / weight):X2}{(byte)(green / weight):X2}{(byte)(blue / weight):X2}";
            var svg = new StringBuilder(256);
            svg.Append("<svg xmlns='http://www.w3.org/2000/svg' width='").Append(image.Width)
                .Append("px' height='").Append(image.Height).Append("px' viewBox='0 0 ")
                .Append(image.Width).Append(' ').Append(image.Height).Append("'>");
            for (var level = 1; level <= 8; level++)
            {
                if (paths[level].Length == 0) continue;
                svg.Append("<path fill='").Append(color).Append("' fill-opacity='")
                    .Append((level / 8d).ToString("0.###", CultureInfo.InvariantCulture))
                    .Append("' d='").Append(paths[level]).Append("'/>");
            }
            svg.Append("</svg>");
            return new SignatureSvgData(svg.ToString(), image.Width, image.Height);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// انتخاب تصویری که در جای امضای این امضاکننده چاپ می‌شود، بر اساس همان گزینه‌ای که
    /// خودِ کاربر هنگام امضا زده است: ۱ = امضا · ۲ = مهر · ۳ = امضا و مهر.
    /// اگر تصویر انتخاب‌شده موجود نباشد، تصویر دیگر چاپ می‌شود تا جای امضا خالی نماند
    /// (کاربری که فقط مهر ثبت کرده هم باید بتواند نامه را امضا کند).
    /// </summary>
    private static SignatureSvgData? ComposeSignerInk(SignatureSvgData? signature, SignatureSvgData? stamp, int signMode)
    {
        var mode = signMode is 2 or 3 ? signMode : 1;
        if (mode == 2) return stamp ?? signature;
        if (mode == 3 && signature != null && stamp != null) return OverlayStampOnSignature(signature, stamp);
        return signature ?? stamp;
    }

    /// <summary>
    /// درج مهر روی امضا با هم‌پوشانی: مهر وسط‌چین و با حفظ نسبت تصویر، روی همان بومِ امضا
    /// سوار می‌شود. خروجی یک SVG واحد است تا چیدمان چاپ دست‌نخورده بماند و فقط یک تصویر
    /// در جای امضا درج شود.
    /// </summary>
    private static SignatureSvgData OverlayStampOnSignature(SignatureSvgData signature, SignatureSvgData stamp)
    {
        const double share = 0.68; // سهم مهر از عرض و ارتفاع امضا
        var targetWidth = Math.Max(1.0, signature.Width * share);
        var targetHeight = Math.Max(1.0, signature.Height * share);
        var scale = Math.Min(targetWidth / Math.Max(1, stamp.Width), targetHeight / Math.Max(1, stamp.Height));
        var stampWidth = stamp.Width * scale;
        var stampHeight = stamp.Height * scale;
        var offsetX = (signature.Width - stampWidth) / 2.0;
        var offsetY = (signature.Height - stampHeight) / 2.0;

        static string Inner(string svg)
        {
            var open = svg.IndexOf('>');
            var close = svg.LastIndexOf("</svg>", StringComparison.OrdinalIgnoreCase);
            return open >= 0 && close > open ? svg[(open + 1)..close] : string.Empty;
        }

        static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        var builder = new StringBuilder(signature.Svg.Length + stamp.Svg.Length + 128);
        builder.Append("<svg xmlns='http://www.w3.org/2000/svg' width='").Append(signature.Width)
            .Append("px' height='").Append(signature.Height).Append("px' viewBox='0 0 ")
            .Append(signature.Width).Append(' ').Append(signature.Height).Append("'>");
        builder.Append(Inner(signature.Svg));
        builder.Append("<g transform='translate(").Append(F(offsetX)).Append(' ').Append(F(offsetY))
            .Append(") scale(").Append(F(scale)).Append(")'>");
        builder.Append(Inner(stamp.Svg));
        builder.Append("</g></svg>");
        return new SignatureSvgData(builder.ToString(), signature.Width, signature.Height);
    }

    /// <summary>
    /// ساخت محتوای نامه با «مسیرهای جایگزین»: چاپ هرگز نباید به‌خاطر یک بلوکِ نشکنِ بزرگ‌تر
    /// از صفحه، کامل شکست بخورد. خطای گزارش‌شدهٔ کارفرما («ساخت PDF نامه ناموفق بود
    /// (DocumentLayoutException)… وقتی متن نامه طولانی باشد») از همین جنس بود: گروه
    /// «آخرین پاراگراف + رونوشت + امضا» با ShowEntire از یک صفحه بزرگ‌تر می‌شد و QuestPDF
    /// کل رندر را رد می‌کرد.
    ///
    /// <para>ترتیب تلاش‌ها:</para>
    /// <list type="number">
    ///   <item>چیدمان عادی (همان خروجی قبلی — هیچ تغییری برای نامه‌های معمولی).</item>
    ///   <item>بدون قفل‌کردن امضا به آخرین پاراگراف (متن و امضا مستقل صفحه‌بندی می‌شوند).</item>
    ///   <item>حالت فشرده: قلم یک پله کوچک‌تر و بدون هیچ بلوک نشکن.</item>
    ///   <item>آخرین سنگر: متنِ ساده بدون هیچ گروه نشکن و بدون تصویر امضا (اگر تصویر امضا
    ///         خراب باشد) — نام و سمت امضاکنندگان به‌صورت یک خط چاپ می‌شود، نه صفحهٔ خالی.</item>
    /// </list>
    /// اگر هیچ‌کدام جواب نداد، استثنای اصلی با متن روشن بالا داده می‌شود (نه صفحهٔ سفید).
    /// </summary>
    private byte[] BuildContentPdfWithRecovery(
        OutgoingLetter letter,
        List<OutgoingLetterSigner> signers,
        IReadOnlyDictionary<int, string> sematTitles,
        IReadOnlyDictionary<int, string> sematTitlesByUser,
        int attachmentCount,
        bool isA5,
        bool withCopy,
        List<OutgoingLetterCopyTo>? copyTos,
        bool hasLetterhead,
        int? letterheadCompanyId,
        bool withMargin,
        OutgoingLetterDesignLayout? design,
        int previewInkUserId = 0,
        int previewSignMode = 0)
    {
        var attempts = new (string Name, bool Compact, bool KeepTail)[]
        {
            ("normal", false, true),
            ("tail-unlocked", false, false),
            ("compact", true, false)
        };

        Exception? firstFailure = null;
        foreach (var attempt in attempts)
        {
            try
            {
                return BuildContentPdf(
                    letter, signers, sematTitles, sematTitlesByUser, attachmentCount,
                    isA5, withCopy, copyTos, hasLetterhead, letterheadCompanyId,
                    withMargin, design, attempt.Compact, attempt.KeepTail,
                    previewInkUserId, previewSignMode);
            }
            // هر نوع خطای موتور چاپ (نه فقط DocumentLayoutException): حتی خطای محدودیت
            // اندازه یا محتوای غیرمنتظره هم نباید نامه را کامل از چاپ بیندازد. لغو درخواست
            // کاربر مستثناست (باید همان‌جا تمام شود).
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                firstFailure ??= ex;
                _logger.LogWarning(ex,
                    "چیدمان چاپ نامه در تلاش «{Attempt}» جا نشد؛ تلاش بعدی. LetterId={LetterId}, Size={Size}, Letters={TextLength}, Kind={Kind}",
                    attempt.Name, letter.Id, isA5 ? "A5" : "A4", letter.Text?.Length ?? 0, ex.GetType().Name);
            }
        }

        _logger.LogError(firstFailure,
            "هیچ‌یک از تلاش‌های چیدمان نامه جواب نداد؛ آخرین راه: متن ساده بدون گروه نشکن. LetterId={LetterId}, Size={Size}",
            letter.Id, isA5 ? "A5" : "A4");

        try
        {
            var fallback = BuildPlainFallbackPdf(letter, signers, sematTitlesByUser, attachmentCount,
                isA5, hasLetterhead, letterheadCompanyId, withMargin, design);
            _logger.LogWarning(
                "نامه {LetterId} در حالت «متن ساده» چاپ شد (بلوک امضا/رونوشت جدا شد). Size={Size}",
                letter.Id, isA5 ? "A5" : "A4");
            return fallback;
        }
        catch (Exception fallbackEx)
        {
            _logger.LogError(fallbackEx, "چاپ جایگزین نامه هم ناموفق بود. LetterId={LetterId}", letter.Id);
            throw new OutgoingLetterPrintException(
                "ساخت PDF نامه ناموفق بود: چیدمان متن روی سربرگ شرکت جا نشد. " +
                $"LetterId={letter.Id}, Size={(isA5 ? "A5" : "A4")}, " +
                $"جزئیات: {firstFailure?.Message ?? fallbackEx.Message}", firstFailure ?? fallbackEx);
        }
    }

    /// <summary>
    /// آخرین سنگر چاپ: همان صفحه/سربرگ، ولی متن به‌صورت پاراگراف‌های ساده — بدون فهرست
    /// نشکن، بدون قفل‌شدن با امضا و بدون <c>Height</c> قطعی. نام و سمت امضاکنندگان با همان
    /// عنوان سِمَتِ چاپ (نه خالی) می‌آید، چون این هم «نسخهٔ چاپی» نامه است.
    /// </summary>
    private byte[] BuildPlainFallbackPdf(
        OutgoingLetter letter,
        List<OutgoingLetterSigner> signers,
        IReadOnlyDictionary<int, string> sematTitlesByUser,
        int attachmentCount,
        bool isA5,
        bool hasLetterhead,
        int? letterheadCompanyId,
        bool withMargin,
        OutgoingLetterDesignLayout? design)
    {
        EnsureFonts();
        var fontSizes = LetterPrintTemplate.FontSizes(isA5, 0f, compact: true);
        var bodyFontSize = fontSizes.Body;
        var sideMargin = withMargin ? _designPrint.SideMargin : 0f;
        var footerReserve = _designPrint.FooterReserve ?? HomepaLetterheadLayout.DesignFooterReserve(isA5);
        var pageWidth = isA5 ? 419.53f : 595.28f;
        var pageHeight = isA5 ? 595.28f : 841.89f;
        // عرض ستون متن: سقف = عرض کاغذ منهای دو حاشیه؛ هیچ‌وقت از کاغذ پهن‌تر نمی‌شود.
        var maxTextWidth = Math.Max(120f, pageWidth - 2f * sideMargin);
        var textWidth = design?.Body is { Width: > 0 } body
            ? Math.Min(body.Width, maxTextWidth)
            : maxTextWidth;
        textWidth = Math.Clamp(textWidth, 120f, maxTextWidth);
        var left = (pageWidth - textWidth) / 2f;

        // ناحیهٔ بالای صفحه: همان رزروی که مسیر اصلی برای سربرگ می‌گذارد (ولی به‌صورت
        // MinHeight و بدون هیچ کادر ثابت — پس هرگز تضاد محدودیت نمی‌سازد).
        // سقف ۳۵٪ ارتفاع صفحه: حتی اگر هندسهٔ قالب عجیب باشد، متن دست‌کم یک‌سوم صفحه را دارد.
        var headerReserve = hasLetterhead
            ? Math.Clamp(
                letterheadCompanyId is int fallbackCompany && IsForoughCompany(fallbackCompany)
                    ? ArtworkMetaGeometry.For(isA5).Bottom + LetterPrintTemplate.MmToPoints(8f)
                    : HomepaLetterheadLayout.ContentTop(isA5),
                40f, pageHeight * 0.35f)
            : 24f;

        var receiverLine = ToPersianDigits(letter.ReceiverOrganization);
        var number = ToPersianDigits(string.IsNullOrWhiteSpace(letter.SadereNumber)
            ? letter.LetterNumber ?? "—" : letter.SadereNumber);
        var date = FaDate(letter.DateSadere ?? letter.DateSabt);
        var title = ToPersianDigits(letter.Title);
        // نام + سمتِ چاپی (هر سه چاپ یک قاعده را برای سِمَت دارند).
        var names = signers
            .Select(signer =>
            {
                var name = ToPersianDigits(FullName(signer.User));
                var semat = sematTitlesByUser.TryGetValue(signer.UserId, out var userTitle)
                    ? userTitle?.Trim()
                    : null;
                return string.IsNullOrWhiteSpace(semat) ? name : $"{name} — {ToPersianDigits(semat)}";
            })
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToList();

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(isA5 ? PageSizes.A5 : PageSizes.A4);
                // همان حاشیهٔ بالای مسیر اصلی: از پایین ناحیهٔ سربرگ شروع می‌شود و متن
                // هرگز روی نوار آبی/قوس‌های سربرگ نمی‌افتد.
                page.MarginTop(headerReserve);
                page.MarginLeft(left);
                page.MarginRight(left);
                page.MarginBottom(footerReserve);
                page.PageColor(hasLetterhead ? Colors.Transparent : Colors.White);
                page.DefaultTextStyle(style => style
                    .FontFamily("Vazirmatn")
                    .FontSize(bodyFontSize)
                    .LineHeight(LetterPrintTemplate.BodyLineHeight)
                    .DirectionFromRightToLeft());

                page.Content().Column(col =>
                {
                    col.Spacing(4);
                    if (!string.IsNullOrWhiteSpace(receiverLine))
                        col.Item().Text($"به: {receiverLine}");
                    if (!string.IsNullOrWhiteSpace(title))
                        col.Item().Text($"موضوع: {title}").FontFamily("Vazirmatn-Bold");
                    LetterPrintTemplate.InfoBlock(col, new List<LetterPrintTemplate.InfoRow>
                    {
                        new("شماره", number),
                        new("تاریخ", date),
                        new("پیوست", attachmentCount > 0 ? "دارد" : "ندارد")
                    }, fontSizes.Small, 4f, _designPrint.LabelGap);
                    LetterPrintTemplate.Spacer(col, 10f);
                    // متن ساده: هر بلوک مستقل روان می‌شود (بدون ShowEntire، بدون قفل با امضا).
                    if (!string.IsNullOrWhiteSpace(letter.Text))
                        RichLetterPdfRenderer.AddTo(col, letter.Text, bodyFontSize,
                            LetterPrintTemplate.BodyLineHeight, keepWithTrailingText: null,
                            forceRtlParagraph: true,
                            paragraphSpacing: LetterPrintTemplate.ParagraphSpacing);
                    if (names.Count > 0)
                    {
                        LetterPrintTemplate.Spacer(col, 16f);
                        col.Item().Text(string.Join("، ", names))
                            .FontFamily("Vazirmatn-Bold").FontSize(bodyFontSize)
                            .AlignRight().DirectionFromRightToLeft();
                    }
                });
            });
        });

        return document.GeneratePdf();
    }

    /// <summary>ساخت محتوای نامه با RTL صریح، فونت وزیرمتن و سربرگ ثبت‌شده.</summary>
    private byte[] BuildContentPdf(
        OutgoingLetter letter,
        List<OutgoingLetterSigner> signers,
        IReadOnlyDictionary<int, string> sematTitles,
        IReadOnlyDictionary<int, string> sematTitlesByUser,
        int attachmentCount,
        bool isA5,
        bool withCopy,
        List<OutgoingLetterCopyTo>? copyTos,
        bool hasLetterhead,
        int? letterheadCompanyId,
        bool withMargin,
        OutgoingLetterDesignLayout? design,
        bool compact = false,          // حالت «فشرده» برای تلاش دوباره پس از شکست چیدمان
        bool keepTailTogether = true,  // قفل‌کردن امضا با آخرین پاراگراف
        int previewInkUserId = 0,      // پیش‌نمایش: این کاربر «امضاشده» نمایش داده می‌شود
        int previewSignMode = 0)       // پیش‌نمایش: ۱ امضا · ۲ مهر · ۳ هر دو
    {
        var hasAttachment = attachmentCount > 0;
        var fontTimer = Stopwatch.StartNew();
        EnsureFonts();
        _logger.LogInformation(
            "OutgoingLetterPrintTiming LetterId={LetterId} Stage=font-registration-or-cache StageMs={StageMs}",
            letter.Id, fontTimer.ElapsedMilliseconds);

        var fontSize = isA5 ? 8f : 10.5f;
        var titleFontSize = isA5 ? 9.5f : 12f;
        var smallFontSize = isA5 ? 7f : 9f;
        var lineHeight = isA5 ? 1.3f : 1.35f;

        // The rich-text body is kept as sanitized HTML and rendered structurally below.

        var number = ToPersianDigits(
            string.IsNullOrWhiteSpace(letter.SadereNumber)
                ? letter.LetterNumber ?? "—"
                : letter.SadereNumber);
        var date = FaDate(letter.DateSadere ?? letter.DateSabt);
        var receiverOrganization = ToPersianDigits(letter.ReceiverOrganization);
        var receiverLine = receiverOrganization;
        if (!string.IsNullOrWhiteSpace(letter.ReceiverName))
        {
            var receiverTitle = string.IsNullOrWhiteSpace(letter.ReceiverTitle)
                ? string.Empty
                : ToPersianDigits(letter.ReceiverTitle) + " ";
            receiverLine += $" — {receiverTitle}{ToPersianDigits(letter.ReceiverName)}";
        }
        else if (!string.IsNullOrWhiteSpace(letter.ReceiverTitle))
        {
            receiverLine += $" — {ToPersianDigits(letter.ReceiverTitle)}";
        }

        var title = ToPersianDigits(letter.Title);
        var externalReference = ToPersianDigits(letter.ExternalRefNumber);
        // The layout follows the *design* (template folder), not the raw database id, so a
        // company mapped to another installation's folder gets that design's spacing too.
        var designCompanyId = letterheadCompanyId is int designSource ? TemplateDesignId(designSource) : 0;
        var isHomepaLetterhead = hasLetterhead && _homepaCompanyIds.Contains(designCompanyId);
        var isAriaLetterhead = hasLetterhead && _ariaCompanyIds.Contains(designCompanyId);
        var signerCards = signers.Select(s =>
        {
            var role = s.SematId is int sematId && sematTitles.TryGetValue(sematId, out var sematTitle)
                ? sematTitle
                : (sematTitlesByUser.TryGetValue(s.UserId, out var userSematTitle) ? userSematTitle : "سمت ثبت نشده");
            // در پیش‌نمایش چاپ، امضا/مهرِ خودِ کاربر جاری نشان داده می‌شود تا جای دقیقشان را ببیند
            // (بدون اینکه امضا واقعاً ثبت شود).
            var isPreviewInk = previewInkUserId > 0 && s.UserId == previewInkUserId;
            var showInk = s.IsSigned || isPreviewInk;
            var mode = (isPreviewInk && (previewSignMode is 2 or 3)) ? previewSignMode : s.SignMode;
            return (
                Name: ToPersianDigits(FullName(s.User)),
                Role: ToPersianDigits(role),
                Signature: showInk
                    ? ComposeSignerInk(
                        GetCachedSignatureSvg(s.User?.SignaturePath),
                        GetCachedStampSvg(s.User?.StampPath),
                        mode)
                    : null);
        }).ToList();

        // ────────────────────────────────────────────────────────────────────
        // اگر قالب شرکت اعلام کرده باشد که گیرنده/عنوان/متن کجا می‌نشینند، همه‌چیز
        // با مختصات خودِ همان فایل طرح چاپ می‌شود (کپشن‌ها، مقادیر، متن، امضاها، رونوشت).
        // ────────────────────────────────────────────────────────────────────
        if (design is { HasFullLayout: true } designLayout)
        {
            var designTimer = Stopwatch.StartNew();
            var designContent = BuildDesignContentPdf(
                letter, isA5, designLayout, number, date, receiverLine, title,
                externalReference, attachmentCount, hasLetterhead: hasLetterhead,
                signerCards: signerCards, copyTos: copyTos, withCopy: withCopy,
                letterheadCompanyId: letterheadCompanyId,
                compact: compact, keepTailTogether: keepTailTogether);
            _logger.LogInformation(
                "OutgoingLetterPrintTiming LetterId={LetterId} Stage=design-content StageMs={StageMs} Bytes={Bytes}",
                letter.Id, designTimer.ElapsedMilliseconds, designContent.Length);
            return designContent;
        }

        // ── بلوک امضا: هر نفر یک ستونِ مستقل، تصویر سپس نام و سمت با فاصلهٔ کم ──
        // عرض/ارتفاع امضا در این مسیر «سقف» است، نه اندازهٔ ثابت: کارت باید خودش را با
        // ستون واقعیِ خودش (منهای پدینگ سلول جدول) هم‌اندازه کند. Width قطعی داخل سلولی که
        // پدینگ دارد باعث تضاد محدودیت‌ها (DocumentLayoutException) می‌شد.
        var maxSignatureWidth = isA5 ? 138f : 205f;
        var maxSignatureHeight = isA5 ? 68f : 72f; // 91–96 CSS px at 96 dpi
        var signerColumns = signerCards.Count == 1 ? 1 : 2;
        // عرض بلوک امضا از طرح یا محاسبهٔ قبلی؛ فقط برای ستون‌های ثابت و AlignLeft.
        var signerBlockWidth = isA5 ? 150f : 220f;

        void AddSignerCard(IContainer container, (string Name, string Role, SignatureSvgData? Signature) signer)
        {
            // بدون Width قطعی: عرض کارت همان عرض در دسترس (ستون جدول منهای پدینگ) است.
            container.Column(card =>
            {
                if (signer.Signature is { } signature)
                {
                    var scale = Math.Min(maxSignatureWidth / signature.Width, maxSignatureHeight / signature.Height);
                    var imageWidth = signature.Width * scale;
                    var imageHeight = signature.Height * scale;
                    // عرض و ارتفاع قبلاً با حفظ نسبت تصویر محاسبه شده‌اند؛ FitArea در کنار
                    // Width/Height صریح در QuestPDF باعث تضاد محدودیت‌های سایز (DocumentLayoutException)
                    // می‌شود، پس فقط dimensions صریح اعمال می‌شود و تصویر پر کانتینر می‌شود.
                    card.Item().AlignCenter().Width(imageWidth).Height(imageHeight)
                        .Svg(signature.Svg);
                    card.Item().PaddingTop(2).Text(signer.Name)
                        .FontFamily("Vazirmatn-Bold").FontSize(fontSize)
                        .LineHeight(1.2f).AlignCenter().DirectionFromRightToLeft();
                    card.Item().Text(signer.Role)
                        .FontFamily("Vazirmatn").FontSize(smallFontSize)
                        .LineHeight(1.2f).AlignCenter().DirectionFromRightToLeft();
                }
                else
                {
                    card.Item().Text(signer.Name)
                        .FontFamily("Vazirmatn-Bold").FontSize(fontSize)
                        .LineHeight(1.2f).AlignCenter().DirectionFromRightToLeft();
                    card.Item().Text(signer.Role)
                        .FontFamily("Vazirmatn").FontSize(smallFontSize)
                        .LineHeight(1.2f).AlignCenter().DirectionFromRightToLeft();
                }
            });
        }

        void AddSignerBlock(ColumnDescriptor target)
        {
            var signerTopPadding = isHomepaLetterhead ? (isA5 ? 4 : 6) : (isA5 ? 8 : 12);
            var tableTopPadding = isHomepaLetterhead ? (isA5 ? 2 : 3) : (isA5 ? 4 : 6);
            var cellPadding = isHomepaLetterhead ? 2 : 4;

            // Keep the complete signer block at the physical lower-left of the flowing letter
            // for every company; individual cards remain centered within their own columns.
            // عرض بلوک = سقفِ مجموع ستون‌ها، نه اندازهٔ ثابت: قبلاً Width(220)·2=۴۴۰pt در A5
            // (که عرض در دسترسش ~۳۶۳pt است) از عرض صفحه بیشتر می‌شد و QuestPDF با
            // «The available horizontal space is less than the minimum width» رندر را
            // شکست می‌داد؛ همان DocumentLayoutException در «ساخت PDF نامه ناموفق بود».
            // MaxWidth فقط سقف می‌گذارد؛ اگر صفحه باریک‌تر باشد، بلوک با عرض واقعی می‌نشیند.
            target.Item().PaddingTop(signerTopPadding)
                .AlignLeft().MaxWidth(signerBlockWidth * signerColumns, Unit.Point)
                .Column(block =>
                {
                    block.Item().PaddingTop(tableTopPadding).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            for (var i = 0; i < signerColumns; i++)
                                columns.RelativeColumn();
                        });

                        foreach (var signer in signerCards)
                            table.Cell().Padding(cellPadding).ShowEntire().AlignCenter()
                                .Element(card => AddSignerCard(card, signer));
                    });
                });
        }

        void AddHomepaField(IContainer container, HomepaLetterheadLayout.Field field, string value,
            float fieldFontSize, bool isolateLtr = false)
        {
            // Captions are part of the enhanced company artwork, so only values are painted.
            // Keep date/number runs isolated in LTR and preserve their fixed row alignment.
            var displayValue = isolateLtr ? $"\u2066{value}\u2069" : value;
            var box = container.PaddingLeft(field.Left).PaddingTop(field.Top)
                .Width(field.Width).Height(field.Height).AlignMiddle().AlignRight();
            var text = box.ScaleToFit().Text(displayValue)
                .FontFamily("Vazirmatn-Bold").FontSize(fieldFontSize)
                .FontColor(Colors.White).LineHeight(1.05f);
            if (isolateLtr)
                text.DirectionFromLeftToRight();
            else
                text.DirectionFromRightToLeft();
        }

        void AddDeclaredField(IContainer container, LetterheadMetaFields.Field field, string value,
            float pageHeaderOrigin)
        {
            // The company template stores physical page coordinates (page margin + ClientRectangle)
            // and the colour/size/alignment the designer set, so any company — not only the two
            // calibrated ones — prints its values on the labels of its own artwork.
            // page.Header() starts after Page.MarginTop, hence the subtraction.
            var left = Math.Max(0f, field.Left);
            var top = Math.Max(0f, field.Top - pageHeaderOrigin);
            var displayValue = field.IsolateLtr ? $"\u2066{value}\u2069" : value;
            var box = container.PaddingLeft(left).PaddingTop(top)
                .Width(field.Width).Height(field.Height).AlignMiddle();
            box = field.Center ? box.AlignCenter() : box.AlignRight();
            // Brush قالب: پلاک سفید پشت مقدار، تا نقطه‌چین سربرگ متن را ناخوانا نکند.
            if (!string.IsNullOrWhiteSpace(field.Fill)) box = box.Background(field.Fill!);
            var text = box.ScaleToFit().Text(displayValue)
                .FontFamily(field.Bold ? "Vazirmatn-Bold" : "Vazirmatn").FontSize(field.FontSize)
                .FontColor(field.Color).LineHeight(1.05f);
            if (field.IsolateLtr)
                text.DirectionFromLeftToRight();
            else
                text.DirectionFromRightToLeft();
        }

        void AddSubjectAndFollowingContent(ColumnDescriptor col, float subjectTopPadding = 0f)
        {
            col.Spacing(isA5 ? 4 : 6);

            col.Item().PaddingTop(subjectTopPadding).Text($"موضوع: {title}")
                .FontFamily("Vazirmatn-Bold").FontSize(titleFontSize).LineHeight(lineHeight)
                .AlignRight().DirectionFromRightToLeft();

            if (!string.IsNullOrWhiteSpace(externalReference))
            {
                col.Item().Text($"عطف به شماره: {externalReference}")
                    .FontSize(smallFontSize).LineHeight(lineHeight)
                    .AlignRight().DirectionFromRightToLeft();
            }

            col.Item().PaddingVertical(isA5 ? 3 : 5)
                .LineHorizontal(0.7f).LineColor("#999999");

            var signersKeptWithTrailingParagraph = false;
            if (!string.IsNullOrWhiteSpace(letter.Text))
            {
                // On 1003, keep a short final paragraph with signatures if pagination would otherwise strand them.
                // Other companies retain their existing body flow and signature placement.
                signersKeptWithTrailingParagraph = isHomepaLetterhead && signerCards.Count > 0
                    ? RichLetterPdfRenderer.AddTo(col, letter.Text, fontSize, lineHeight, AddSignerBlock)
                    : RichLetterPdfRenderer.AddTo(col, letter.Text, fontSize, lineHeight);
            }

            // «رونوشت» زیر متن و بالای امضا (برای همهٔ شرکت‌ها) — با شکستن خط برای هر رونوشت.
            var classicCopyNames = new List<string>();
            if (withCopy)
            {
                if (copyTos is { Count: > 0 })
                {
                    classicCopyNames.AddRange(copyTos
                        .Select(copyTo =>
                        {
                            var details = new[] { copyTo.Desc, copyTo.RefNo }
                                .Where(value => !string.IsNullOrWhiteSpace(value))
                                .Select(ToPersianDigits)
                                .ToArray();
                            var suffix = details.Length == 0 ? string.Empty : $" — {string.Join("، ", details)}";
                            return $"{ToPersianDigits(copyTo.Name)}{suffix}";
                        })
                        .Where(name => !string.IsNullOrWhiteSpace(name)));
                }
                else if (!string.IsNullOrWhiteSpace(letter.CopyTo))
                {
                    classicCopyNames.AddRange(ToPersianDigits(letter.CopyTo!)
                        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                }
            }

            LetterPrintTemplate.CopyToBlock(col, classicCopyNames, smallFontSize,
                LetterPrintTemplate.SeparatorSpacing, isA5 ? 8f : 12f);

            if (signerCards.Count > 0 && !signersKeptWithTrailingParagraph)
            {
                if (isHomepaLetterhead)
                {
                    // Keep heading and all signer cards as one pagination unit, and compact only 1003's block.
                    col.Item().ShowEntire().Column(AddSignerBlock);
                }
                else
                {
                    AddSignerBlock(col);
                }
            }
        }

        // QuestPDF starts page.Header() after Page.MarginTop. The template coordinates are
        // physical page coordinates, so the value renderer has to know this origin.
        var pageTopMargin = isHomepaLetterhead || isAriaLetterhead
            ? (isA5 ? 16f : 24f)
            : (withMargin ? (isA5 ? 16f : 24f) : 0f);

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(isA5 ? PageSizes.A5 : PageSizes.A4);

                // ────────────────────────────────────────────────────────────────
                // چیدمان از دل فایل طرح شرکت (MRT)
                // برای شرکت‌هایی که قالبشان گیرنده/عنوان/متن را اعلام می‌کند (پیش‌فرض: 3 و 1003)
                // این مسیر در ابتدای همین متد و پیش از ساخت سند انتخاب می‌شود.
                // ────────────────────────────────────────────────────────────────
                // Keep the 1003/1005 header coordinates stable even when body margins are toggled;
                // all other companies retain their previous margin behavior.
                page.MarginTop(pageTopMargin);
                // QuestPDF defaults to an opaque white page. When this PDF is drawn OVER the
                // company background by PDFsharp, that white fill would hide the entire letterhead.
                page.PageColor(hasLetterhead ? Colors.Transparent : Colors.White);
                // Keep content clear of company 1003's lower artwork; leave other companies unchanged.
                page.MarginBottom(isHomepaLetterhead
                    ? HomepaLetterheadLayout.FooterReserve(isA5)
                    : isAriaLetterhead
                        ? AriaLetterheadLayout.FooterReserve(isA5)
                        : hasLetterhead ? (isA5 ? 52 : 90) : withMargin ? (isA5 ? 18 : 28) : 0);
                // شمارهٔ صفحه چاپ نمی‌شود (درخواست کارفرما) — حتی در نامهٔ چندصفحه‌ای.
                page.MarginHorizontal(0);

                page.ContentFromRightToLeft();
                page.DefaultTextStyle(style => style
                    .FontFamily("Vazirmatn")
                    .FontSize(fontSize)
                    .LineHeight(lineHeight)
                    .DirectionFromRightToLeft());

                // This offset belongs only to the flowing body. The company 1003
                // metadata fields remain in the separately positioned page header.
                // QuestPDF repeats both regions on every page.
                var contentTopPadding = isHomepaLetterhead
                    ? HomepaLetterheadLayout.ReceiverTopPadding(isA5)
                    : isAriaLetterhead
                        ? AriaLetterheadLayout.BodyTopPadding(isA5)
                        : (withMargin || hasLetterhead ? 30f : 0f);

                // مقادیر اعلام‌شدهٔ قالب (مستطیل، فونت، رنگ، پس‌زمینه) یک‌بار خوانده می‌شوند:
                // اگر طراح جای شماره/تاریخ/پیوست را در Stimulsoft عوض کند، همان در چاپ دیده
                // می‌شود. برای ۱۰۰۵ هم همین مسیر ملاک است و مختصات کالیبرهٔ
                // AriaLetterheadLayout فقط وقتی به کار می‌آید که قالب این سه کادر را نداشته باشد
                // (نسخهٔ قدیمیِ نصب‌شده روی سرور).
                var declared = hasLetterhead
                    ? ReadDeclaredMetaFields(letterheadCompanyId is > 0
                        ? FindCompanyTemplate(letterheadCompanyId.Value, isA5 ? "A5" : "A4")
                        : null)
                    : null;

                if (isAriaLetterhead)
                {
                    // Read all three independent boxes from the same MRT as the new artwork.
                    // The painter fills the complete rectangle before alignment and shrinks a long
                    // number onto one line, without moving or covering the printed captions.
                    var ariaFields = declared ?? AriaLetterheadLayout.MetaFields(isA5);
                    LetterheadMetaFields.Field InHeader(LetterheadMetaFields.Field field)
                        => field with { Top = Math.Max(0f, field.Top - pageTopMargin) };
                    var headerFields = new LetterheadMetaFields(
                        InHeader(ariaFields.Number), InHeader(ariaFields.Date), InHeader(ariaFields.Attachment));
                    page.Header().ContentFromLeftToRight()
                        .Height(AriaLetterheadLayout.HeaderHeight(isA5))
                        .Element(header => OutgoingLetterMetaPainter.Draw(header, headerFields,
                            number, date, hasAttachment ? "دارد" : "ندارد"));
                }
                else if (isHomepaLetterhead)
                {
                    // Match company 1003's MRT rectangles, not the RTL body's default right edge.
                    // Header fields retain their fixed height/coordinates; only page.Content receives the larger gap.
                    page.Header().ContentFromLeftToRight()
                        .Height(HomepaLetterheadLayout.HeaderHeight(isA5))
                        .Layers(layers =>
                        {
                            // لایهٔ اصلی = کادر اول (خالی‌بودنش ارتفاع سربرگ را صفر می‌کرد).
                            AddHomepaField(layers.PrimaryLayer(), HomepaLetterheadLayout.Number(isA5), number,
                                HomepaLetterheadLayout.HeaderValueFontSize(isA5), isolateLtr: true);
                            AddHomepaField(layers.Layer(), HomepaLetterheadLayout.Date(isA5), date,
                                HomepaLetterheadLayout.HeaderValueFontSize(isA5), isolateLtr: true);
                            AddHomepaField(layers.Layer(), HomepaLetterheadLayout.Attachment(isA5),
                                hasAttachment ? "دارد" : "ندارد", HomepaLetterheadLayout.HeaderValueFontSize(isA5));
                        });
                }
                else if (hasLetterhead)
                {
                    // Company templates that declare number/date/attachment (rectangle, colour,
                    // font, alignment) drive the print themselves. The letterhead artwork is read
                    // from the same MRT, so the values land exactly on its printed labels — this is
                    // what makes companies other than the two calibrated ones print correctly
                    // (previously a hard-coded white column hid the values on light letterheads).
                    if (declared != null)
                    {
                        _logger.LogDebug(
                            "مقادیر شماره/تاریخ/پیوست از قالب شرکت خوانده شد. CompanyId={CompanyId}, Size={Size}, Color={Color}, FontSize={FontSize}",
                            letterheadCompanyId, isA5 ? "A5" : "A4", declared.Number.Color, declared.Number.FontSize);

                        // MinHeight نه Height: کادر اعلام‌شدهٔ قالب می‌تواند پایین‌تر از ۱۵۰/۱۶۰pt
                        // باشد (مثلاً در A5 طرح شرکت ۱)؛ ارتفاع قطعی در آن حالت «تضاد
                        // محدودیت» می‌سازد و کل چاپ با DocumentLayoutException متوقف می‌شود.
                        page.Header().ContentFromLeftToRight()
                            .MinHeight(isA5 ? 150 : 160)
                            .Layers(layers =>
                            {
                                // لایهٔ اصلی = کادر اول (خالی‌بودنش ارتفاع سربرگ را صفر می‌کرد).
                                AddDeclaredField(layers.PrimaryLayer(), declared.Number, number, pageTopMargin);
                                AddDeclaredField(layers.Layer(), declared.Date, date, pageTopMargin);
                                AddDeclaredField(layers.Layer(), declared.Attachment,
                                    hasAttachment ? "دارد" : "ندارد", pageTopMargin);
                            });
                    }
                    else
                    {
                        // No declared geometry in the company template: preserve the previous layout.
                        // MinHeight (نه Height): رزرو ناحیهٔ سربرگ هرگز نباید با محتوای
                        // متغیر تضاد محدودیت بسازد؛ ارتفاع ثابت یکی از علت‌های
                        // DocumentLayoutException در «ساخت PDF نامه ناموفق بود» بود.
                        page.Header()
                            .MinHeight(isA5 ? 150 : 160)
                            .PaddingTop(isA5 ? 40 : 60)
                            .PaddingLeft(isA5 ? 7 : 14)
                            .Column(meta =>
                            {
                                meta.Spacing(isA5 ? 4 : 6);
                                meta.Item().Width(isA5 ? 59 : 82).Text(number)
                                    .FontFamily("Vazirmatn-Bold").FontSize(smallFontSize)
                                    .FontColor(Colors.White).LineHeight(1.3f)
                                    .AlignRight().DirectionFromRightToLeft();
                                meta.Item().Width(isA5 ? 59 : 82).Text(date)
                                    .FontFamily("Vazirmatn-Bold").FontSize(smallFontSize)
                                    .FontColor(Colors.White).LineHeight(1.3f)
                                    .AlignRight().DirectionFromRightToLeft();
                                meta.Item().Width(isA5 ? 59 : 82).Text(hasAttachment ? "دارد" : "ندارد")
                                    .FontFamily("Vazirmatn-Bold").FontSize(smallFontSize)
                                    .FontColor(Colors.White).LineHeight(1.3f)
                                    .AlignRight().DirectionFromRightToLeft();
                            });
                    }
                }
                else
                {
                    page.Header()
                        .MinHeight(isA5 ? 150 : 160)
                        .PaddingTop(isA5 ? 40 : 60)
                        .PaddingHorizontal(isA5 ? 48 : 68)
                        .Column(meta =>
                        {
                            meta.Spacing(isA5 ? 4 : 6);
                            meta.Item().AlignRight().Text($"شماره: {number}")
                                .FontFamily("Vazirmatn-Bold").FontSize(smallFontSize)
                                .FontColor(Colors.Black).LineHeight(1.3f)
                                .DirectionFromRightToLeft();
                            meta.Item().AlignRight().Text($"تاریخ: {date}")
                                .FontFamily("Vazirmatn-Bold").FontSize(smallFontSize)
                                .FontColor(Colors.Black).LineHeight(1.3f)
                                .DirectionFromRightToLeft();
                            meta.Item().AlignRight().Text($"پیوست: {(hasAttachment ? "دارد" : "ندارد")}")
                                .FontFamily("Vazirmatn-Bold").FontSize(smallFontSize)
                                .FontColor(Colors.Black).LineHeight(1.3f)
                                .DirectionFromRightToLeft();
                        });
                }

                // Header values live in page.Header with fixed template coordinates.
                // For company 1003, keep the recipient at its existing top offset and
                // add the extra space only before subject/body and all following items.
                // Keep the PDF content transparent on 1003 so the per-page letterhead image remains visible beneath it.
                var contentContainer = isHomepaLetterhead
                    ? page.Content().Background(Colors.Transparent)
                    : page.Content();
                contentContainer.PaddingTop(contentTopPadding)
                    .PaddingHorizontal(withMargin ? (isA5 ? 48 : 68) : 0).Column(col =>
                {
                    col.Spacing(isA5 ? 4 : 6);
                    col.Item().Text($"به: {receiverLine}")
                        .FontFamily("Vazirmatn").FontSize(fontSize).LineHeight(lineHeight)
                        .AlignRight().DirectionFromRightToLeft();
                    AddSubjectAndFollowingContent(col,
                        isHomepaLetterhead ? HomepaLetterheadLayout.SubjectBodyGap(isA5) : 0f);
                });
            });
        });

        var renderTimer = Stopwatch.StartNew();
        var generatedPdf = document.GeneratePdf();
        _logger.LogInformation(
            "OutgoingLetterPrintTiming LetterId={LetterId} Stage=questpdf-generate-pdf StageMs={StageMs} Bytes={Bytes}",
            letter.Id, renderTimer.ElapsedMilliseconds, generatedPdf.Length);


        return generatedPdf;
    }

    /// <summary>
    /// محتوای نامهٔ صادره با همان ساختار چاپ «نامهٔ داخلی» روی سربرگ شرکت:
    /// بلوک اطلاعات (گیرنده بدون برچسب ← «موضوع:» و عنوان ← رونوشت/عطف) ← متن ← امضا.
    /// فقط ابعاد صفحه، حاشیهٔ امن سربرگ و ناحیهٔ شماره/تاریخ/پیوست از فایل طرح شرکت خوانده
    /// می‌شود؛ رنگ، فونت و فاصله‌ها از <see cref="LetterPrintTemplate"/> می‌آید
    /// تا با نامهٔ داخلی یکدست بماند.
    /// </summary>
    private byte[] BuildDesignContentPdf(
        OutgoingLetter letter,
        bool isA5,
        OutgoingLetterDesignLayout design,
        string number,
        string date,
        string receiverLine,
        string title,
        string externalReference,
        int attachmentCount,
        bool hasLetterhead,
        IReadOnlyList<(string Name, string Role, SignatureSvgData? Signature)> signerCards,
        IReadOnlyList<OutgoingLetterCopyTo>? copyTos,
        bool withCopy,
        int? letterheadCompanyId = null,
        bool compact = false,
        bool keepTailTogether = true)
    {
        // فهرست رونوشت بلند (بیش از ۶ مورد) نباید با امضا در یک گروه «نشکن» بماند؛ وگرنه
        // گروه از ارتفاع صفحه بزرگ‌تر می‌شود و RenderPass شکست می‌خورد (DocumentLayoutException).
        // در آن حالت رونوشت‌ها جدا و روان چاپ می‌شوند (هر مورد خط خودش، شکست صفحهٔ طبیعی) و
        // فقط بلوک امضا نشکن می‌ماند. در تلاش دوبارهٔ «فشرده» هیچ‌چیز به متن قفل نمی‌شود.
        const int CopyGroupLimit = 6;

        var pageWidth = design.PageWidth > 0 ? design.PageWidth : (isA5 ? 419.53f : 595.28f);
        var pageHeight = design.PageHeight > 0 ? design.PageHeight : (isA5 ? 595.28f : 841.89f);
        var body = design.Body!;

        // ── آیا مقدارهای شماره/تاریخ/پیوست باید روی برچسب‌های «چاپ‌شده روی خودِ هنر» بنشینند؟ ──
        // فقط برای شرکت فروغ آریا (شرکت ۱) که سربرگش فایل forough-letterhead.pdf با سه خط
        // نقطه‌چین در نوار خاکستری بالای صفحه است. برای شرکت‌های دیگر همان مسیر کالیبره
        // (Homepa/Aria/کادرهای اعلام‌شدهٔ قالب) بدون تغییر اجرا می‌شود.
        var alignMetaToArtwork = hasLetterhead && letterheadCompanyId is int metaCompany
            && IsForoughCompany(metaCompany);
        ArtworkMetaGeometry? artworkMeta = alignMetaToArtwork ? ArtworkMetaGeometry.For(isA5) : null;

        // ستون متن: عرض کادر متنِ طرح، ولی هرگز پهن‌تر از «صفحه منهای دو حاشیهٔ ۱۵mm»؛
        // بعد ستون دقیقاً وسط صفحه می‌نشیند تا حاشیهٔ چپ و راست برابر بمانند.
        var sideMargin = Math.Max(_designPrint.SideMargin, LetterPrintTemplate.MmToPoints(
            LetterPrintTemplate.SideMarginMillimeters));
        var textWidth = Math.Min(Math.Max(1f, body.Width), pageWidth - 2f * sideMargin);
        sideMargin = (pageWidth - textWidth) / 2f;
        var footerReserve = _designPrint.FooterReserve ?? HomepaLetterheadLayout.DesignFooterReserve(isA5);

        // بلوک اطلاعات ۱۰ تا ۱۵ میلی‌متر زیر پایان طرح بالای سربرگ شروع می‌شود؛ نه روی
        // قوس‌های آبی و نه با فاصلهٔ خالی بی‌مورد.
        var artBottom = hasLetterhead ? HomepaLetterheadLayout.HeaderArtBottom(isA5) : 0f;
        var metaBottom = design.HeaderBoxes
            .Where(box => box.Slot is OutgoingLetterDesignLayout.Slot.Number
                or OutgoingLetterDesignLayout.Slot.Date
                or OutgoingLetterDesignLayout.Slot.Attachment)
            .Select(box => box.Top + box.Height)
            .DefaultIfEmpty(0f)
            .Max();
        // فاصلهٔ زیر هنر سربرگ: کلید تازهٔ میلی‌متری (DesignContentTopGapMm) و کلید قدیمی
        // نقطه‌ای (DesignHeaderArtGapPt) هر دو پذیرفته می‌شوند؛ بزرگ‌ترشان ملاک است.
        var artGap = Math.Max(_designPrint.ContentTopGap, _designPrint.HeaderArtGap);
        // شروع بلوک اطلاعات: با سربرگ واقعی، پایین «نوار آبی» + فاصلهٔ تأییدشدهٔ کارفرما
        // (۲۳۲/۱۶۳ پایینِ کلِ گرافیک است و متن را بی‌دلیل پایین می‌انداخت).
        // شرکت ۱: بلوک اطلاعات درست زیر خط «پیوست» همان هنر (پایین نوار خاکستری + ۱۲mm) — و
        // این مبنا بر بقیه اولویت دارد، چون بقیهٔ اعداد برای سربرگ‌های دیگر کالیبره شده‌اند.
        // در حالت فشرده (تلاش دوباره پس از شکست چیدمان) ناحیهٔ سربرگ از پروفایل هنر گرفته
        // می‌شود، نه از اعداد کالیبره‌شدهٔ شرکت‌های دیگر؛ وگرنه فضای صفحه بی‌دلیل کم می‌شود.
        var compactMeta = compact ? ArtworkMetaGeometry.For(isA5) : (ArtworkMetaGeometry?)null;
        float contentTop;
        if (artworkMeta is { } artwork)
            contentTop = artwork.Bottom + LetterPrintTemplate.MmToPoints(12f);
        else if (compactMeta is { } fallbackArtwork)
            contentTop = fallbackArtwork.Bottom + LetterPrintTemplate.MmToPoints(10f);
        else if (hasLetterhead)
            contentTop = Math.Max(HomepaLetterheadLayout.ContentTop(isA5), metaBottom + 6f);
        else
            contentTop = Math.Max(artBottom + artGap, metaBottom + 6f);
        // سقف: دست‌کم ۱۵۰/۲۰۰pt از انتهای صفحه برای متن و امضا بماند.
        contentTop = Math.Min(contentTop,
            Math.Max(0f, pageHeight - footerReserve - (isA5 ? 150f : 200f)));

        // اندازهٔ قلم مثل نامهٔ داخلی: ۱۱pt در A4 و ۹pt در A5 (یکدستی دو چاپ). اگر خودِ طرح
        // عدد کوچک‌تری خواسته باشد همان ملاک است تا متن در کادر طرح جا شود.
        // اندازهٔ قلم از یک منبع مشترک (LetterPrintTemplate.FontSizes) خوانده می‌شود؛
        // «حالت فشرده» فقط در تلاش دوباره پس از شکست چیدمان روشن می‌شود.
        var bodyFontSize = LetterPrintTemplate.FontSizes(isA5, body.FontSize, compact).Body;
        var infoFontSize = bodyFontSize;                       // «فونت یکدست و هم‌اندازه»
        var infoSpacing = Math.Max(LetterPrintTemplate.ParagraphSpacing, infoFontSize * 0.45f);

        // پیوست: فقط «دارد» یا «ندارد» (درخواست کارفرما: تعداد برگ جلوی آن نوشته نشود)،
        // دقیقاً مثل نامهٔ داخلی.
        var attachment = attachmentCount > 0 ? "دارد" : "ندارد";

        // رونوشت‌ها فقط در صورت وجود داده، با ویرگول فارسی.
        var copyNames = new List<string>();
        if (withCopy)
        {
            if (copyTos is { Count: > 0 })
                copyNames.AddRange(copyTos
                    .Select(copyTo =>
                    {
                        var name = ToPersianDigits(copyTo.Name);
                        var desc = ToPersianDigits(copyTo.Desc);
                        return string.IsNullOrWhiteSpace(desc) ? name : $"{name} ({desc})";
                    })
                    .Where(name => !string.IsNullOrWhiteSpace(name)));
            else if (!string.IsNullOrWhiteSpace(letter.CopyTo))
                copyNames.AddRange(ToPersianDigits(letter.CopyTo!)
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        // بلوک اطلاعات ۱۰۰۳ (درخواست کارفرما):
        //   خط اول: گیرنده — بدون برچسب «گیرنده نامه:» و تمام‌عرض
        //   خط دوم: «موضوع:» و روبه‌رویش عنوان نامه
        //   سپس رونوشت / عطف به شماره، فقط اگر داده‌ای داشته باشند.
        // برچسب «عنوان نامه:» دیگر چاپ نمی‌شود؛ نقشش را «موضوع:» گرفته است.
        var infoRows = new List<LetterPrintTemplate.InfoRow>
        {
            new(string.Empty, receiverLine, HideLabel: true),
            new("موضوع", title, BoldValue: true),
            new("عطف به شماره", externalReference)
        };

        var signatureSlot = design.Signatures.OrderBy(box => box.Index).FirstOrDefault();
        var nameBox = design.SignerNames.OrderBy(box => box.Index).FirstOrDefault();
        var roleBox = design.SignerRoles.OrderBy(box => box.Index).FirstOrDefault();
        var signatureWidth = signatureSlot?.Width ?? (isA5 ? 70f : 104f);
        // ارتفاع تصویر امضا سقف دارد (۵۲pt در A4 و ۴۰pt در A5): امضای ۱٫۰۵ اینچی طرح
        // بلوک امضا را آن‌قدر بلند می‌کرد که نامهٔ متوسط بی‌دلیل به صفحهٔ دوم می‌رفت.
        // نسبت تصویر حفظ می‌شود (FillSignerCell با min(scaleX, scaleY) کوچک می‌کند).
        var signatureHeight = Math.Min(signatureSlot?.Height ?? (isA5 ? 40f : 52f), isA5 ? 40f : 52f);
        // فاصلهٔ ستون‌های امضا از خود طرح (A4: ≈۱۱۸٫۸pt) تا سه امضا همان‌جا بنشینند.
        var signerPitch = design.Signatures.Count >= 2
            ? Math.Max(signatureWidth, design.Signatures[1].Left - design.Signatures[0].Left)
            : signatureWidth + (isA5 ? 12f : 14.4f);
        var fixedSignerColumns = signerCards.Count <= Math.Max(1, design.Signatures.Count);

        // «رونوشت» زیر متن و بالای امضا (درخواست کارفرما، برای همهٔ شرکت‌ها).
        // هر رونوشت در خط خودش؛ فهرست بلند خودکار به خطوط بعد می‌رود.
        void RenderCopyTo(ColumnDescriptor target)
            => LetterPrintTemplate.CopyToBlock(target, copyNames, infoFontSize,
                _designPrint.LabelGap, isA5 ? 8f : 12f);

        // امضا، نام و سمت در پایانِ متن و در جریان آن (هیچ‌وقت مختصات ثابت پایین صفحه).
        void RenderSigners(ColumnDescriptor target)
        {
            if (signerCards.Count == 0) return;
            // ShowEntire = page-break-inside: avoid؛ بلوک امضا نصفه نمی‌شود.
            target.Item().PaddingTop(12).ShowEntire().Row(row =>
            {
                foreach (var card in signerCards)
                {
                    var cell = fixedSignerColumns
                        ? row.ConstantItem(signerPitch)
                        : row.RelativeItem();
                    // نام یک پله بزرگ‌تر از متن و سمت هم‌اندازهٔ متن؛ اندازه‌های بزرگ‌ترِ طرح
                    // محدود می‌شوند تا بلوک امضا صفحه را نبلعد.
                    FillSignerCell(cell, card, signatureWidth, signatureHeight,
                        Math.Min(nameBox?.FontSize ?? bodyFontSize + 1f, bodyFontSize + 1f),
                        Math.Min(roleBox?.FontSize ?? bodyFontSize, bodyFontSize));
                }
            });
        }

        // دنبالهٔ نامه: رونوشت ← امضا؛ به‌صورت یک گروه با آخرین پاراگراف قفل می‌شود.
        void RenderTail(ColumnDescriptor target)
        {
            RenderCopyTo(target);
            RenderSigners(target);
        }

        // شمارهٔ صفحه چاپ نمی‌شود (درخواست کارفرما)؛ بنابراین هیچ جزء پویایی در چاپ نیست.
        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(isA5 ? PageSizes.A5 : PageSizes.A4);
                page.MarginTop(0);
                page.MarginLeft(sideMargin);
                page.MarginRight(sideMargin);
                page.MarginBottom(footerReserve);
                // PDF نهایی روی تصویر سربرگ کشیده می‌شود؛ صفحهٔ سفید آن را نمی‌پوشاند.
                page.PageColor(hasLetterhead ? Colors.Transparent : Colors.White);
                page.ContentFromLeftToRight();
                page.DefaultTextStyle(style => style
                    .FontFamily("Vazirmatn")
                    .FontSize(bodyFontSize)
                    .LineHeight(LetterPrintTemplate.BodyLineHeight)
                    .DirectionFromRightToLeft());

                // ── سربرگ (روی هر صفحه): جدول دوستونهٔ شماره/تاریخ/پیوست ──
                // سربرگ فقط ارتفاع ناحیهٔ بالای صفحه را رزرو می‌کند (تا متن روی قوس آبی نرود)؛
                // خودِ مقدارها در لایهٔ Foreground با مختصات مطلق صفحه چاپ می‌شوند.
                // Height → MinHeight: ارتفاع قطعیِ سربرگ با محتوای متغیرِ چیدمان‌ها (مثلاً
                // «گیرنده نامه»ی دوسطری در A5) تضاد محدودیت می‌سازد و کل چاپ را با
                // DocumentLayoutException متوقف می‌کند؛ MinHeight همان رزرو را می‌کند.
                page.Header().ContentFromLeftToRight().MinHeight(contentTop);

                // ── شماره/تاریخ/پیوست در لایهٔ سراسری صفحه (روی هر صفحه) ──
                // مختصات از گوشهٔ بالا-چپ «خودِ صفحه» است، نه داخل حاشیه‌ها؛ وگرنه در A5 که
                // برچسب‌های چاپ‌شده نزدیک لبه‌اند، مقدارها به سمت راست رانده می‌شدند و روی
                // برچسب‌ها می‌افتادند.
                // فروغ آریا: مختصات/ظاهر سه مقدار از MRT همان شرکت خوانده می‌شود؛
                // فقط اگر این کادرها در قالب موجود نباشند از هندسهٔ کالیبره استفاده می‌کنیم.
                // برچسب‌ها بخشی از تصویرند و نباید دوباره چاپ یا با مقدار پوشانده شوند.
                if (alignMetaToArtwork)
                    page.Foreground().Element(fg => AddArtworkMetaValues(fg, isA5, number, date, attachment, letterheadCompanyId));
                else
                    page.Foreground().Element(fg => AddDesignMetaGrid(fg, design, number, date,
                        attachment, sideMargin));

                // ── بدنه: بلوک اطلاعات ← فاصلهٔ خالی ← متن ← امضا ──
                page.Content().Column(col =>
                {
                    LetterPrintTemplate.InfoBlock(col, infoRows, infoFontSize, infoSpacing,
                        _designPrint.LabelGap);
                    // خط جداکنندهٔ خاکستری بین بلوک اطلاعات و متن، به‌درخواست
                    // کارفرما برداشته شد؛ فقط همان فاصلهٔ بالا/پایینِ خط به‌صورت
                    // فضای خالی می‌ماند تا متن به «موضوع» نچسبد.
                    LetterPrintTemplate.Spacer(col, isA5 ? 10f : 12f);

                    var tailKeptWithText = false;
                    if (!string.IsNullOrWhiteSpace(letter.Text))
                    {
                        // آخرین پاراگراف کوتاه به بلوک امضا «قفل» می‌شود تا امضا تنها به
                        // صفحهٔ بعد نرود؛ متن بلند عادی می‌شکند.
                        // در حالت فشرده هیچ گروه «نشکنی» ساخته نمی‌شود: هر بلوک مستقل روان می‌شود.
                        var copySplitsFreely = compact || copyNames.Count > CopyGroupLimit || !keepTailTogether;
                        tailKeptWithText = RichLetterPdfRenderer.AddTo(
                            col, letter.Text, bodyFontSize, LetterPrintTemplate.BodyLineHeight,
                            keepWithTrailingText: copySplitsFreely ? null : RenderTail,
                            forceRtlParagraph: true,
                            paragraphSpacing: LetterPrintTemplate.ParagraphSpacing);
                    }

                    if (!tailKeptWithText)
                    {
                        // فهرست بلند رونوشت بیرون از گروه امضا می‌ماند تا صفحه‌بندی طبیعی داشته باشد.
                        if (copyNames.Count > CopyGroupLimit) RenderCopyTo(col);
                        RenderSigners(col);
                    }
                });
            });
        });

        _logger.LogInformation(
            "چاپ نامهٔ صادره با چیدمان نامهٔ داخلی. LetterId={LetterId}, Size={Size}, SideMargin={SideMargin}, ContentTop={ContentTop}",
            letter.Id, isA5 ? "A5" : "A4", sideMargin, contentTop);

        return document.GeneratePdf();
    }

    /// <summary>
    /// هندسهٔ سه خط نقطه‌چینِ هنر سربرگ فروغ آریا (forough-letterhead.pdf) بر حسب point در
    /// قابِ نهایی A4.
    ///
    /// <para>این اعداد از <b>اندازه‌گیری پیکسلی خودِ تصویر</b> آمده‌اند (۱۸۲۸×۲۵۹۰ پیکسل،
    /// نگاشت‌شده به قاب A4 چون QuestPDF هنر را با <c>FitUnproportionally</c> روی کل کاغذ
    /// می‌کشد). نتیجهٔ اندازه‌گیری در قاب A4:</para>
    /// <list type="bullet">
    ///   <item>خط‌چین ردیف‌ها روی y = <b>۳۵٫۴</b> / <b>۶۳٫۱</b> / <b>۸۹٫۷</b>pt (فاصله ≈۲۷٫۲)</item>
    ///   <item>متن برچسب‌های «تاریخ/شماره/پیوست»: ۲۹٫۶–۴۰٫۶ / ۵۷٫۲–۶۶٫۰ / ۸۵٫۲–۹۳٫۹pt</item>
    ///   <item>خط‌چین از x≈۲۳ تا x≈۸۵ و کپشن از x≈۸۷ شروع می‌شود. کادر مقدار از x=۲۲
    ///   تا x=۸۴ است: زمینهٔ سفید تمام نقطه‌های پشت مقدار را می‌پوشاند، نه خودِ کپشن را.</item>
    /// </list>
    /// <para>یعنی کادر <c>FirstRowTop + RowHeight/2</c> دقیقاً روی خط‌چین می‌افتد:
    /// ۲۸ + ۷٫۵ = ۳۵٫۵ و ۲۸ + ۲۷٫۲ + ۷٫۵ = ۶۲٫۷ و ۲۸ + ۵۴٫۴ + ۷٫۵ = ۸۹٫۹.</para>
    /// <para>در A5 همه در نسبت ارتفاع (۰٫۷۰۷۱) ضرب می‌شوند، چون هنر با
    /// <c>FitUnproportionally</c> روی کل کاغذ کشیده می‌شود.</para>
    /// </summary>
    private readonly record struct ArtworkMetaGeometry(
        float FirstRowTop, float RowPitch, float RowHeight, float ValueLeft, float ValueRight, float Bottom)
    {
        internal static ArtworkMetaGeometry For(bool isA5)
        {
            var scale = isA5 ? 0.7071f : 1f;
            return new ArtworkMetaGeometry(
                // ۲۸ = خط‌چین ۳۵٫۴ منهای نیم ارتفاع کادر (۷٫۵) تا متن دقیقاً وسط خط بنشیند؛
                // ۲۷٫۲ = فاصلهٔ اندازه‌گیری‌شدهٔ سه خط‌چین (۳۵٫۴ → ۶۳٫۱ → ۸۹٫۷).
                FirstRowTop: 28f * scale,
                RowPitch: 27.2f * scale,
                RowHeight: 15f * scale,
                ValueLeft: 22f * scale,
                ValueRight: 84f * scale,
                Bottom: 95f * scale);
        }
    }

    /// <summary>
    /// مقدارهای سربرگ فروغ آریا از مختصات خودِ MRT چاپ می‌شوند؛ هندسهٔ ثابت فقط fallback است.
    /// عرض کادر = لبهٔ راست منهای لبهٔ چپ، نه خودِ لبهٔ راست؛ PaddingLeft عرض داخلی را کم نمی‌کند.
    /// کادر مستقل و زمینهٔ اعلام‌شده در قالب، از برخورد رقم‌ها با برچسب/نقطه‌چین جلوگیری می‌کند.
    /// </summary>
    private void AddArtworkMetaValues(IContainer host, bool isA5, string number, string date, string attachment,
        int? companyId = null)
    {
        var fields = ReadDeclaredMetaFields(companyId is > 0
            ? FindCompanyTemplate(companyId.Value, isA5 ? "A5" : "A4")
            : null);
        if (fields == null)
        {
            var geometry = ArtworkMetaGeometry.For(isA5);
            LetterheadMetaFields.Field Field(int row, bool ltr) => new(
                geometry.ValueLeft, geometry.FirstRowTop + row * geometry.RowPitch,
                geometry.ValueRight - geometry.ValueLeft, geometry.RowHeight,
                "#000000", isA5 ? 6.4f : 9f, false, false, ltr, "#FFFFFF");
            fields = new(Field(1, true), Field(0, true), Field(2, false));
        }
        OutgoingLetterMetaPainter.Draw(host, fields, number, date, attachment);
    }

    /// <summary>
    /// شماره/تاریخ/پیوست: هر مقدار با `Top` خودش از فایل طرح (لایهٔ Foreground صفحه)،
    /// همه با یک اندازه/وزن/رنگ سفید. چون ردیف‌ها پیوستهٔ یک جدول نیستند، فاصلهٔ عمودیِ
    /// خودِ قالب حفظ می‌شود و هیچ‌کدام «یک ردیف بالاتر از برچسبش» نمی‌افتد؛ نه فاصله‌گذاری
    /// کاراکتری و نه جدول.
    /// برچسب‌های شرکت ۱۰۰۳ روی خودِ تصویر سربرگ چاپ شده‌اند؛ در آن حالت ستون برچسب
    /// خالی می‌ماند و فقط مقدارها نوشته می‌شوند (DesignMetaLabels = "drawn" برای سربرگ
    /// بدون برچسب).
    /// </summary>
    private void AddDesignMetaGrid(
        IContainer host,
        OutgoingLetterDesignLayout design,
        string number,
        string date,
        string attachment,
        float sideMargin)
    {
        var fields = design.HeaderBoxes
            .Where(box => box.Slot is OutgoingLetterDesignLayout.Slot.Number
                or OutgoingLetterDesignLayout.Slot.Date
                or OutgoingLetterDesignLayout.Slot.Attachment)
            .OrderBy(box => box.Top)
            .ToList();
        if (fields.Count == 0) return;

        // ۴pt فاصله تا برچسبِ چاپ‌شده روی سربرگ؛ مقدارها راست‌چین در همین ستون می‌نشینند.
        var right = fields.Min(box => box.Left + box.Width) - 4f;
        var safeLeft = Math.Max(fields.Min(box => box.Left), _designPrint.MetaSafeLeft);
        // در A5 که صفحه باریک است، حاشیهٔ امن فقط تا جایی بزرگ می‌شود که مقدار خوانا بماند.
        var left = safeLeft;
        if (right - left < 44f) left = Math.Max(0f, right - 44f);
        var labelWidth = _designPrint.DrawMetaLabels ? Math.Max(38f, _designPrint.MetaFontSize * 4.4f) : 0f;
        var fallbackColor = _designMetaColor ?? LetterPrintTemplate.MetaValueColor;
        var columnWidth = Math.Max(20f, right - left) - labelWidth;
        var values = new Dictionary<OutgoingLetterDesignLayout.Slot, (string Label, string Text)>
        {
            [OutgoingLetterDesignLayout.Slot.Number] = ("شماره", number),
            [OutgoingLetterDesignLayout.Slot.Date] = ("تاریخ", date),
            [OutgoingLetterDesignLayout.Slot.Attachment] = ("پیوست", attachment)
        };

        // هر مقدار با «Top خودش» چاپ می‌شود، نه به‌صورت ردیف‌های پیوستهٔ یک جدول.
        // علت: کادرهای شماره/تاریخ/پیوست در قالب شرکت فاصلهٔ عمودی دارند (۶۰٫۵ / ۷۷ / ۹۶pt)؛
        // چیدن پیوسته آن فاصله‌ها را حذف می‌کرد و مقدار «پیوست» تا ۶٫۷pt بالاتر از برچسبش
        // می‌نشست (همان ایراد «پیوست جای درستش نیست»).
        //
        // نکتهٔ مهم (رفع خطای چاپ): کانتینرِ `page.Foreground()` تک‌فرزند است؛ اگر داخل حلقه
        // چند بار روی همان `host` زنجیرهٔ `.Element(...)` صدا زده شود، QuestPDF استثنای
        // «You should not assign multiple child elements to a single-child container» می‌دهد.
        // پس یک ستون به‌عنوان تنها فرزند ساخته می‌شود و فاصلهٔ عمودیِ هر مقدار با Height
        // تأمین می‌گردد؛ مختصات همان مختصات مطلق صفحه می‌ماند.
        host.AlignLeft().AlignTop().Column(column =>
        {
            var cursor = 0f;
            foreach (var field in fields)
            {
                if (!values.TryGetValue(field.Slot, out var content)) continue;
                var text = string.IsNullOrWhiteSpace(content.Text) ? "—" : content.Text;
                var rowHeight = Math.Max(10f, field.Height);
                // مقادیر بلند (مثل «۲۲۱/۱۴۰۵/IT») با کوچک‌شدن فونت در یک خط جا می‌شوند؛
                // هیچ‌وقت با فاصله‌گذاری کاراکتری یا بریدن ارقام چیده نمی‌شوند.
                var fontSize = FitFontSize(text, columnWidth, _designPrint.MetaFontSize);
                // اگر تنظیمات "design" باشد، رنگ اعلام‌شده در خودِ قالب ملاک است.
                var color = _designMetaColor
                    ?? (string.IsNullOrWhiteSpace(field.Color) ? fallbackColor : field.Color);
                var display = LetterPrintTemplate.IsolateMixedText(text);
                var label = content.Label;

                var gap = Math.Max(0f, field.Top) - cursor;
                if (gap > 0.5f) column.Item().Height(gap);

                column.Item().Height(rowHeight).Row(row =>
                {
                    // مختصات مطلق صفحه: ستون از گوشهٔ بالا-چپ صفحه شروع می‌شود.
                    if (left > 0.5f) row.ConstantItem(left);
                    row.ConstantItem(Math.Max(20f, right - left)).Row(cell =>
                    {
                        cell.RelativeItem().AlignMiddle().AlignRight()
                            .Text(display)
                            .FontFamily("Vazirmatn-Bold")
                            .FontSize(fontSize)
                            .FontColor(color)
                            .LineHeight(1.15f)
                            .AlignRight()
                            .DirectionFromRightToLeft();

                        if (labelWidth > 0f)
                            cell.ConstantItem(labelWidth).AlignMiddle().AlignLeft()
                                // دونقطه با RLM محصور شده تا «شماره:» و نه «:شماره» چاپ شود.
                                .Text(LetterPrintTemplate.RtlLabel(label))
                                .FontFamily("Vazirmatn-Bold")
                                .FontSize(fontSize)
                                .FontColor(color)
                                .LineHeight(1.15f)
                                .AlignLeft()
                                .DirectionFromRightToLeft();
                    });
                });

                cursor = Math.Max(0f, field.Top) + rowHeight;
            }
        });
    }

    /// <summary>
    /// بزرگ‌ترین اندازه‌ای که متن در عرض داده‌شده در «یک خط» جا می‌شود. تخمین محافظه‌کارانه
    /// (۰٫۵۸em برای هر کاراکتر) و کف ۷pt؛ برای مقدارهای کوتاه همان اندازهٔ تنظیمات برمی‌گردد.
    /// </summary>
    private static float FitFontSize(string text, float maxWidth, float preferred, float minimum = 7f)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 0f) return preferred;
        var estimated = text.Length * preferred * 0.58f;
        if (estimated <= maxWidth) return preferred;
        return Math.Max(minimum, preferred * maxWidth / estimated);
    }



    /// <summary>یک ستون امضا: تصویر امضا، نام و سمت — دقیقاً وسط ستون خودش.</summary>
    private static void FillSignerCell(
        IContainer cell,
        (string Name, string Role, SignatureSvgData? Signature) card,
        float signatureWidth,
        float signatureHeight,
        float nameFontSize,
        float roleFontSize)
    {
        cell.Column(column =>
        {
            if (card.Signature is { } signature)
            {
                var scale = Math.Min(signatureWidth / Math.Max(1f, signature.Width),
                                     signatureHeight / Math.Max(1f, signature.Height));
                // عرض و ارتفاع قبلاً با حفظ نسبت تصویر محاسبه شده‌اند؛ FitArea در کنار
                // Width/Height صریح در QuestPDF باعث تضاد محدودیت‌های سایز می‌شود.
                column.Item().AlignCenter()
                    .Width(Math.Max(1f, signature.Width * scale))
                    .Height(Math.Max(1f, signature.Height * scale))
                    .Svg(signature.Svg);
            }
            else
            {
                // بدون تصویر امضا، همان ارتفاع رزرو می‌شود تا نام‌ها هم‌تراز بمانند.
                column.Item().Height(signatureHeight);
            }

            if (!string.IsNullOrWhiteSpace(card.Name))
            {
                column.Item().PaddingTop(2).AlignCenter()
                    .Text($"\u200F{card.Name}\u200F")
                    .FontFamily("Vazirmatn-Bold")
                    .FontSize(nameFontSize)
                    .LineHeight(1.3f).DirectionFromRightToLeft();
            }

            if (!string.IsNullOrWhiteSpace(card.Role))
            {
                column.Item().AlignCenter()
                    .Text($"\u200F{card.Role}\u200F")
                    .FontFamily("Vazirmatn")
                    .FontSize(roleFontSize)
                    .LineHeight(1.3f).DirectionFromRightToLeft();
            }
        });
    }

    /// <summary>مستطیل رسم سربرگ با حفظ نسبت (جزئیات در <see cref="PrintAssetResolver.LetterheadRect"/>).</summary>
    private static XRect ArtRect(PdfSharp.Pdf.PdfPage page, double assetWidth, double assetHeight)
    {
        var (x, y, width, height) = PrintAssetResolver.LetterheadRect(
            page.Width.Point, page.Height.Point, assetWidth, assetHeight);
        return new XRect(x, y, width, height);
    }

    private static string FullName(User? user)
    {
        if (user == null) return string.Empty;
        var value = $"{user.FirstName} {user.LastName}".Trim();
        return string.IsNullOrWhiteSpace(value) ? user.Username : value;
    }

    /// <summary>
    /// باز کردن (و کش کردنِ) سربرگ به‌صورت XImage/XPdfForm. رمزگشایی JPEG بزرگ سربرگ
    /// گران است و نتیجه بین همهٔ چاپ‌ها به اشتراک گذاشته می‌شود. گرم‌کردن اولیه هم از
    /// همین مسیر استفاده می‌کند تا اولین چاپِ کاربر این هزینه را نپردازد.
    /// </summary>
    private static CachedLetterheadAsset OpenLetterheadAsset(string letterheadPath)
    {
        var fullPath = Path.GetFullPath(letterheadPath);
        var info = new FileInfo(fullPath);
        var cacheKey = $"{fullPath}:{info.Length}:{info.LastWriteTimeUtc.Ticks}";
        return LetterheadAssets.GetOrAdd(cacheKey, _ => new Lazy<CachedLetterheadAsset>(() =>
        {
            var isPdf = fullPath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
            return isPdf
                ? new CachedLetterheadAsset(true, XPdfForm.FromFile(fullPath), null)
                : new CachedLetterheadAsset(false, null, XImage.FromFile(fullPath));
        }, LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    /// <summary>
    /// گرم‌کردن مسیر چاپ نامه پیش از اولین کلیک کاربر.
    ///
    /// چرا لازم است؟ همهٔ کش‌های این سرویس «تنبل» هستند و تا اولین چاپ پر نمی‌شوند؛ پس
    /// اولین کاربرِ هر بار بالا آمدن برنامه هزینهٔ یک‌بارهٔ کامل را می‌پرداخت: JIT شدن
    /// QuestPDF/SkiaSharp/PDFsharp، ثبت فونت وزیرمتن، استخراج سربرگ از فایل MRT
    /// (پارس XML + دیکد Base64 + نوشتن JPEG) و رمزگشایی همان JPEG چندمگاپیکسلی.
    /// همین است که پیام «بار اول ممکن است تا دو دقیقه طول بکشد» در رابط کاربری آمده.
    ///
    /// این متد همان کارها را در پس‌زمینه و پیش از درخواست کاربر انجام می‌دهد. هر خطایی
    /// بی‌صدا نادیده گرفته می‌شود: گرم‌کردن نباید بالا آمدن برنامه را خراب کند.
    /// </summary>
    public async Task WarmupAsync(CancellationToken ct = default)
    {
        var timer = Stopwatch.StartNew();
        EnsureFonts();

        // یک سند کوچک: QuestPDF + SkiaSharp + HarfBuzz + شکل‌دهی فارسی را JIT می‌کند.
        var probe = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.DefaultTextStyle(x => x.FontFamily("Vazirmatn").FontSize(10));
            page.Content().Text(LetterPrintTemplate.RtlParagraph("آزمایش گرم‌کردن چاپ ۱۴۰۵"))
                .AlignRight().DirectionFromRightToLeft();
        })).GeneratePdf();

        var companyIds = await _db.SystemCompanies.AsNoTracking()
            .Select(c => c.Id).Distinct().ToListAsync(ct);

        var warmed = 0;
        foreach (var companyId in companyIds)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                var letterhead = ExtractTemplateLetterhead(companyId, isA5: false);
                if (letterhead == null) continue;
                // همان مسیر واقعی چاپ: رمزگشایی سربرگ + یک overlay کامل با PDFsharp.
                OpenLetterheadAsset(letterhead);
                OverlayOnLetterhead(probe, letterhead, letterId: 0);
                warmed++;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "گرم‌کردن سربرگ شرکت {CompanyId} ناموفق بود (چاپ همچنان کار می‌کند).", companyId);
            }
        }

        _logger.LogInformation(
            "OutgoingLetterPrintTiming Stage=warmup Companies={Companies} Warmed={Warmed} StageMs={StageMs}",
            companyIds.Count, warmed, timer.ElapsedMilliseconds);
    }

    /// <summary>قرار دادن صفحات نامه روی سربرگ یا لوگوی شرکت (PDF یا تصویر)</summary>
    /// <param name="repeatHeaderTo">
    /// ارتفاع ناحیهٔ سربرگ (pt). اگر مقدار داشته باشد، روی صفحه‌های دوم و بعد فقط همین نوارِ
    /// بالای سربرگ تکرار می‌شود (به‌جای تکرار کل صفحهٔ اول که صفحه را شلوغ می‌کرد).
    /// </param>
    private byte[] OverlayOnLetterhead(byte[] contentPdf, string letterheadPath, int letterId,
        float? repeatHeaderTo = null)
    {
        using var contentStream = new MemoryStream(contentPdf);
        using var contentDoc = PdfReader.Open(contentStream, PdfDocumentOpenMode.Import);
        using var output = new PdfDocument();

        var assetTimer = Stopwatch.StartNew();
        var asset = OpenLetterheadAsset(letterheadPath);
        _logger.LogInformation(
            "OutgoingLetterPrintTiming LetterId={LetterId} Stage=letterhead-image-pdf-cache-open StageMs={StageMs} AssetType={AssetType}",
            letterId, assetTimer.ElapsedMilliseconds, asset.IsPdf ? "PDF" : "Image");

        using var contentFormStream = new MemoryStream(contentPdf);
        using var contentForm = XPdfForm.FromStream(contentFormStream);


        // PDFsharp forms have mutable page selection. Serialize drawing through this cached
        // source while reusing its decoded pages/pixels across concurrent print requests.
        lock (asset.DrawLock)
        {
            for (var index = 0; index < contentDoc.PageCount; index++)
            {
                var sourcePage = contentDoc.Pages[index];
                var page = output.AddPage();
                page.Width = sourcePage.Width;
                page.Height = sourcePage.Height;

                using var graphics = XGraphics.FromPdfPage(page);
                var bounds = new XRect(0, 0, page.Width.Point, page.Height.Point);
                // سربرگِ با نسبت نامناسب بی‌کشیدگی رسم می‌شود تا شماره/تاریخ/پیوست که روی
                // نقطه‌چین‌های چاپ‌شده کالیبره شده‌اند جابه‌جا نشوند.
                var artBounds = asset.IsPdf && asset.Pdf != null
                    ? ArtRect(page, asset.Pdf.PointWidth, asset.Pdf.PointHeight)
                    : asset.Image != null
                        ? ArtRect(page, asset.Image.PointWidth, asset.Image.PointHeight)
                        : bounds;
                // صفحهٔ اول: کل هنر سربرگ. صفحه‌های دوم و بعد: همان هنر با همان مقیاس، ولی
                // بریده به «نوار بالای سربرگ» (برش، نه تغییر اندازه) — سربرگ شرکت ۱ فقط یک
                // صفحهٔ کامل است و تکرار کاملِ آن روی هر صفحه، صفحه را شلوغ می‌کرد.
                // PDF و تصویر هر دو یک قاعده دارند (قبلاً تصویرها روی هر صفحه کامل تکرار
                // می‌شدند و نوار سربرگ نداشتند).
                var bandHeight = repeatHeaderTo ?? 0f;
                var repeatBand = index > 0 && bandHeight > 1f;
                var artWidth = asset.IsPdf && asset.Pdf != null
                    ? asset.Pdf.PointWidth
                    : asset.Image?.PointWidth ?? page.Width.Point;

                void DrawArtwork()
                {
                    if (asset.IsPdf && asset.Pdf != null)
                    {
                        asset.Pdf.PageNumber = 1;
                        graphics.DrawImage(asset.Pdf, artBounds);
                    }
                    else if (asset.Image != null)
                    {
                        graphics.DrawImage(asset.Image, artBounds);
                    }
                }

                if (repeatBand)
                {
                    var saved = false;
                    try
                    {
                        var strip = PrintAssetResolver.LetterheadBandRect(
                            page.Width.Point, Math.Min(artWidth, page.Width.Point), bandHeight);
                        graphics.Save();
                        saved = true;
                        graphics.IntersectClip(new XRect(strip.X, strip.Y, strip.Width, strip.Height));
                        DrawArtwork();
                    }
                    catch (Exception bandFailure)
                    {
                        // اگر برش به هر دلیلی ممکن نبود، هنر کامل رسم می‌شود (رفتار قبلی)؛
                        // صفحهٔ دوم هرگز «بی‌سربرگ» نمی‌ماند و چاپ شکست نمی‌خورد.
                        _logger.LogWarning(bandFailure,
                            "رسم نوار سربرگ روی صفحهٔ دوم ناموفق بود؛ هنر کامل رسم می‌شود. LetterId={LetterId}, BandHeight={BandHeight}",
                            letterId, bandHeight);
                        try { DrawArtwork(); }
                        catch (Exception artFailure)
                        {
                            _logger.LogWarning(artFailure,
                                "رسم هنر سربرگ روی صفحهٔ {Page} هم ناموفق بود؛ این صفحه بدون سربرگ می‌ماند. LetterId={LetterId}",
                                index + 1, letterId);
                        }
                    }
                    finally
                    {
                        // برش باید در هر حالتی برداشته شود، وگرنه محتوای همین صفحه هم بریده
                        // می‌شد (و Restore بدون Save استثنا می‌دهد).
                        if (saved)
                        {
                            try { graphics.Restore(); }
                            catch (Exception restoreFailure)
                            {
                                _logger.LogWarning(restoreFailure,
                                    "برداشتن برش نوار سربرگ ناموفق بود. LetterId={LetterId}, Page={Page}", letterId, index + 1);
                            }
                        }
                    }
                }
                else
                {
                    DrawArtwork();
                }

                contentForm.PageNumber = index + 1;
                graphics.DrawImage(contentForm, bounds);

            }
        }

        using var outputStream = new MemoryStream();
        output.Save(outputStream);
        return outputStream.ToArray();
    }
}
