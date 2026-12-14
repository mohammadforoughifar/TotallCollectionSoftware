using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Inventory.Api.Services.Moadian;

/// <summary>
/// صورتحساب موضوع ماده ۹ قانون پایانه‌های فروشگاهی و سامانهٔ مؤدیان.
///
/// ── ماده ۹ چیست؟
/// وقتی فاصلهٔ «تاریخ صدور صورتحساب» تا «ارسال آن به سامانه» از مهلت مجاز
/// (قاعدهٔ عمومی: ۱۲ روز) بیشتر شود، صورتحساب را نمی‌توان با روال عادی فرستاد.
/// در دستورالعمل **RC_IITP.IS_V7.9** سازوکاری افزوده شد: فیلد
/// «قاعدهٔ ارسال صورتحساب» (<c>insr</c>) با مقدار **۱** + فیلد
/// «تاریخ و زمان ثبت» (<c>indati2m</c>).
///
/// ── چرا تزریق JSON لازم است؟
/// SDK نسخهٔ **0.0.27** فیلد <c>insr</c> را در <c>InvoiceHeaderDto</c> ندارد
/// (۵۴ فیلد دارد، اما نه این یکی). نسخهٔ 2.0.29 هم ندارد. چون گواهی امضای
/// الکترونیکی در دسترس نیست، ارتقا ممکن نیست → ناچاریم <c>insr</c> را بیرون از
/// DTO، در لایهٔ سریال‌سازی، به JSON اضافه کنیم.
///
/// ── چرا این کار امن است؟
/// ترتیب کار در SDK (از IL متد <c>ObjectTransferApi.GetAsyncSendData</c> استخراج شد):
/// <code>
///   Normalizer.Normalize(data)     ← JSON اینجا ساخته می‌شود، پس insr داخلش هست
///        ↓
///   TransferSignatory.Sign(json)   ← امضا روی همان JSON  ✅
///        ↓
///   GetKeyId()
/// </code>
/// یعنی تزریق **قبل از امضا** انجام می‌شود و امضا معتبر می‌ماند.
///
/// ── هشدار دربارهٔ «خارج از الگو»
/// <c>insr</c> فقط وقتی مجاز است که صورتحساب واقعاً خارج از مهلت باشد. اگر
/// داخل مهلت باشد و <c>insr=1</c> بفرستیم، سامانه خطای **۱۴۰۰۳** می‌دهد.
/// برای همین تزریق **مشروط** است، نه دائمی — به‌کمک
/// <see cref="Mark"/> / <see cref="ShouldInject"/>.
/// </summary>
public static class MoadianArticle9
{
    /// <summary>مقدار مجاز فیلد «قاعدهٔ ارسال صورتحساب» برای ماده ۹.</summary>
    private const int Article9SendRule = 1;

    /// <summary>
    /// شناسهٔ صورتحساب‌هایی که در همین درخواست «موضوع ماده ۹» هستند.
    ///
    /// چرا ThreadStatic و نه پارامتر؟ چون SDK اجازهٔ تزریق converter با context
    /// نمی‌دهد (<c>JsonSerializerOptions</c> یک فیلد static است و converter فقط
    /// خود رأی شیء را می‌بیند). پس شرایط را قبل از ساخت header علامت می‌زنیم و
    /// converter بر اساس <c>Taxid</c> — که یکتاست — تصمیم می‌گیرد.
    /// </summary>
    [ThreadStatic]
    private static HashSet<string>? _article9TaxIds;

    private static HashSet<string> Set => _article9TaxIds ??= new(StringComparer.Ordinal);

    /// <summary>
    /// اعلام اینکه صورتحسابِ با این <c>taxid</c> موضوع ماده ۹ است.
    /// باید **پیش از** ساخت <c>InvoiceHeaderDto</c> فراخوانی شود.
    /// </summary>
    public static void Mark(string? taxId, long indati2m)
    {
        if (string.IsNullOrWhiteSpace(taxId)) return;
        Set.Add(taxId);
        _indati2mByTaxId ??= new(StringComparer.Ordinal);
        _indati2mByTaxId[taxId] = indati2m;
    }

    [ThreadStatic]
    private static Dictionary<string, long>? _indati2mByTaxId;

    private static Dictionary<string, long> RegMap => _indati2mByTaxId ??= new(StringComparer.Ordinal);

    /// <summary>آیا این صورتحساب باید <c>insr=1</c> بگیرد؟</summary>
    public static bool ShouldInject(string? taxId) =>
        !string.IsNullOrWhiteSpace(taxId) && Set.Contains(taxId);

    /// <summary>مقدار <c>indati2m</c> برای این صورتحساب (اگر ماده ۹ باشد).</summary>
    public static long? RegistrationTime(string? taxId) =>
        taxId is not null && RegMap.TryGetValue(taxId, out var v) ? v : null;

    /// <summary>پس از ارسال، حالت را پاک کن تا درخواست بعدی آلوده نشود.</summary>
    public static void Clear()
    {
        Set.Clear();
        RegMap.Clear();
    }

    /// <summary>
    /// ثبت converter در serializer خودِ SDK. باید **یک‌بار** و **قبل از هر ارسال** اجرا شود.
    ///
    /// تله‌های شناخته‌شده:
    ///   • <c>JsonSerializerOptions</c> یک فیلد <c>static readonly</c> است ⇒
    ///     قابل جایگزینی نیست، فقط درجا تغییر می‌کند.
    ///   • بعد از نخستین سریال‌سازی قفل می‌شود ⇒ محل فراخوانی باید ابتدای
    ///     شروع برنامه باشد، نه داخل سرویس.
    ///   • <c>MakeReadOnly()</c> بدون <c>TypeInfoResolver</c> استثنا می‌دهد ⇒ صدا نزنید.
    /// </summary>
    public static bool RegisterConverter(out string? error)
    {
        error = null;
        try
        {
            var cfg = typeof(TaxCollectData.Library.Business.TaxApiService).Assembly
                        .GetType("TaxCollectData.Library.Business.JsonSerializerConfig");
            var field = cfg?.GetField("JsonSerializerOptions",
                            BindingFlags.Public | BindingFlags.Static);
            if (field?.GetValue(null) is not JsonSerializerOptions opts)
            {
                error = "فیلد JsonSerializerConfig.JsonSerializerOptions پیدا نشد.";
                return false;
            }

            if (opts.IsReadOnly)
            {
                error = "تنظیمات سریال‌سازی SDK پیش‌تر قفل شده است؛ converter اضافه نشد.";
                return false;
            }

            foreach (var c in opts.Converters)
                if (c is Article9HeaderConverterFactory) return true;   // از قبل ثبت شده

            opts.Converters.Add(new Article9HeaderConverterFactory());
            return true;
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// نام نوع header در SDK، برای محدودکردن converter به همین نوع.
    /// با نام رشته‌ای تطبیق می‌دهیم تا به نسخهٔ خاصی گره نخوریم.
    /// </summary>
    internal const string HeaderTypeName = "InvoiceHeaderDto";

    internal const string TaxIdProperty = "Taxid";
}
