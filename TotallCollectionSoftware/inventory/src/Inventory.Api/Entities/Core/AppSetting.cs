using System.ComponentModel.DataAnnotations;
using Inventory.Shared;
namespace Inventory.Api.Data;
public class AppSetting
{
    public int Id { get; set; }
    [MaxLength(20)] public string CostingMethod { get; set; } = "Average";
    public bool AllowNegativeStock { get; set; }

    /// <summary>آدرس سرور مرکزی درخواست‌های IT — خالی یعنی همین سرور، مرکزی است</summary>
    public string? ItServerUrl { get; set; }

    /// <summary>نام این شرکت (برای ارسال درخواست به سرور مرکزی)</summary>
    public string? ItCompanyName { get; set; }

    /// <summary>توکن ربات بله (tapi.bale.ai)</summary>
    public string? BaleBotToken { get; set; }

    /// <summary>
    /// کلید دسترسی سرویس «سفیر» بله (هدر <c>api-access-key</c>) — از پنل کسب‌وکار بله.
    /// با این کلید می‌توان بدون نیاز به استارت ربات، مستقیم به شمارهٔ تلفن پیام فرستاد.
    /// </summary>
    [MaxLength(200)]
    public string? BaleSafirApiAccessKey { get; set; }

    /// <summary>
    /// شناسهٔ عددی بازوی بله برای سرویس سفیر (همان عدد ابتدای توکن ربات، مثلاً 123456789).
    /// </summary>
    public int? BaleSafirBotId { get; set; }

    /// <summary>توکن ایتایار (eitaayar.ir)</summary>
    public string? EitaaToken { get; set; }

    // ---------- سامانهٔ پیامکی کاوه‌نگار (سراسری برای کل سامانه) ----------
    // در دیتابیس نگهداری می‌شوند تا با هر publish از بین نروند. تا وقتی کلید اینجا
    // خالی باشد، مقدارهای appsettings.json استفاده می‌شوند؛ با پر شدن کلید، همین
    // سه مقدار به‌صورت یکجا جای فایل را می‌گیرند. نام الگوها همچنان از فایل خوانده می‌شود.

    /// <summary>کلید API کاوه‌نگار. هرگز در پاسخ API برنمی‌گردد؛ فقط نشانهٔ کوتاه آن.</summary>
    [MaxLength(200)] public string? KavenegarApiKey { get; set; }

    /// <summary>خط فرستندهٔ کاوه‌نگار — فقط برای ارسال متنی ساده؛ Lookup به آن وابسته نیست.</summary>
    [MaxLength(30)] public string? KavenegarSender { get; set; }

    /// <summary>سوئیچ ارسال پیامک تعمیرات و دستور کار. پیش‌فرض خاموش.</summary>
    public bool KavenegarSdkSendEnabled { get; set; }

    /// <summary>شماره معرف سامانه — در امضای پیام‌ها می‌آید</summary>
    [MaxLength(20)] public string? MessengerSenderNumber { get; set; } = "09111189771";

    /// <summary>مدت نمایش اعلان زندهٔ بالای صفحه (میلی‌ثانیه). ۰ = تا بستن دستی. پیش‌فرض ۲ دقیقه.</summary>
    public int NotifyBannerMs { get; set; } = 120_000;

    /// <summary>مدت نمایش پیام کوتاه/توست (میلی‌ثانیه). ۰ = تا بستن دستی. پیش‌فرض ۲۰ ثانیه.</summary>
    public int NotifyToastMs { get; set; } = 20_000;

    // ---------- تنظیمات انبارداری، ارزش افزوده و ساختار کدینگ ----------
    /// <summary>نرخ پیش‌فرض ارزش افزوده در سیستم (درصد)</summary>
    public decimal DefaultVatRate { get; set; } = 10m;

    /// <summary>نرخ پیش‌فرض عوارض قانونی (درصد)</summary>
    public decimal DefaultDutyRate { get; set; } = 0m;

    /// <summary>طول کد هر سطح از گروه‌های کالا (تعداد ارقام، پیش‌فرض: ۲)</summary>
    public int CategoryCodeLength { get; set; } = 2;

    /// <summary>طول کد اختصاصی کالا / گام کالا (تعداد ارقام/کاراکترها، پیش‌فرض: ۴)</summary>
    public int ProductCodeLength { get; set; } = 4;

    /// <summary>تولید خودکار کد کالا بر اساس سلسله‌مراتب گروه کالا</summary>
    public bool AutoCodeFromCategory { get; set; } = true;

    /// <summary>جداکننده اجزای کد کالا (خالی = بدون جداکننده مانند 01020001، یا - یا /)</summary>
    [MaxLength(10)]
    public string? CodeDelimiter { get; set; } = "";

    // ---------- مدیریت پورسانت معرف‌های فروشگاه ----------
    /// <summary>
    /// حساب «هزینهٔ پورسانت فروش» برای سند حسابداری خودکار پرداخت پورسانت.
    /// تا وقتی این دو حساب تنظیم نشده باشند، فقط سند خزانه (گردش صندوق/بانک) صادر می‌شود.
    /// </summary>
    public int? CommissionExpenseAccountId { get; set; }

    /// <summary>حساب «بدهی پورسانت فروش» (بستانکار هنگام پرداخت).</summary>
    public int? CommissionPayableAccountId { get; set; }

    // ---------- ماژول پورسانت (Shop + SalesVisit) ----------
    /// <summary>سوئیچ اصلی ماژول پورسانت. پیش‌فرض روشن برای سازگاری با رفتار فعلی؛ کسب‌وکارهای بدون پورسانت می‌توانند خاموش کنند.</summary>
    public bool CommissionModuleEnabled { get; set; } = true;

    /// <summary>اعمال پورسانت روی فروش‌های فروشگاه (Shop). فقط وقتی ماژول فعال است اثر دارد.</summary>
    public bool CommissionShopEnabled { get; set; } = true;

    /// <summary>اعمال پورسانت روی جریان ویزیتوری (SalesVisit). فقط وقتی ماژول فعال است اثر دارد.</summary>
    public bool CommissionSalesVisitEnabled { get; set; } = true;

    /// <summary>
    /// مبنای پورسانت سطرهای کالا: Profit = درصد از سود ناخالص (فی فروش − بهای تمام‌شده)،
    /// NetSales = درصد از مبلغ خالص فروش سطر (بعد از تخفیف).
    /// </summary>
    [MaxLength(20)] public string CommissionGoodsBasis { get; set; } = "Profit";

    /// <summary>
    /// مبنای پورسانت سطرهای خدمات: NetSales = درصد از مبلغ خالص فروش سطر (بعد از تخفیف)،
    /// Profit = درصد از سود ناخالص.
    /// </summary>
    [MaxLength(20)] public string CommissionServiceBasis { get; set; } = "NetSales";
}