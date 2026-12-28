namespace Inventory.Shared.Dtos;

/// <summary>یک رکورد نرخ دلار (تاریخچه).</summary>
public class DollarRateDto
{
    public int Id { get; set; }
    /// <summary>نرخ هر دلار به ریال.</summary>
    public decimal Rate { get; set; }
    /// <summary>auto = از API | manual = ثبت دستی</summary>
    public string Source { get; set; } = "auto";
    public string? SourceDetail { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedByName { get; set; }
}

/// <summary>ثبت نرخ دستی (مثلاً نرخ بازار آزاد).</summary>
public class SetDollarRateDto
{
    public decimal Rate { get; set; }
    public string? Note { get; set; }
}

/// <summary>تنظیمات دریافت نرخ از API.</summary>
public class DollarSettingsDto
{
    /// <summary>آدرس API؛ خالی یعنی دریافت خودکار غیرفعال.</summary>
    public string? ApiUrl { get; set; }
    /// <summary>اگر نرخ موجود از این تعداد ساعت قدیمی‌تر باشد، صفحه خودکار به‌روزرسانی می‌کند (۰ = هرگز).</summary>
    public int AutoRefreshHours { get; set; } = 12;
    /// <summary>آیا سرور به API دسترسی دارد (آخرین تلاش موفق).</summary>
    public bool LastFetchOk { get; set; }
}

/// <summary>
/// نرخ دلار مؤثر در یک تاریخ مشخص — مبنای پیشنهاد نرخ در فاکتور با تاریخ سند.
/// <para>
/// اگر برای آن تاریخ نرخی ثبت نشده باشد (تاریخ قدیمی‌تر از اولین رکورد)، قدیمی‌ترین نرخ
/// برگردانده می‌شود و <see cref="OlderThanFirstRecord"/> = true تا UI بگوید نرخ از تاریخ
/// دیگری آمده و کاربر بتواند دستی اصلاح کند.
/// </para>
/// </summary>
public class DollarRateAtDateDto
{
    public decimal? Rate { get; set; }
    public DateTime? EffectiveAt { get; set; }
    public bool OlderThanFirstRecord { get; set; }
    public string? Source { get; set; }
}

/// <summary>یک نقطهٔ تاریخی نرخ دلار (برای نمودار نوسان در فاکتور).</summary>
public class DollarRangePointDto
{
    public DateTime At { get; set; }
    /// <summary>نرخ آن روز؛ <c>null</c> یعنی برای آن روز نرخی ثبت نشده (شکاف نمودار).</summary>
    public decimal? Rate { get; set; }
}

/// <summary>
/// نوسان نرخ دلار در یک بازهٔ تاریخ — مبنای «قیمت پیشنهادی دلار» در فاکتور فروش.
/// <para>
/// <see cref="RateFrom"/> نرخ مؤثر در ابتدای بازه (مثلاً تاریخ ورود کالا) و
/// <see cref="RateTo"/> نرخ مؤثر در انتهای بازه (تاریخ فاکتور) است.
/// </para>
/// </summary>
public class DollarRangeDto
{
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public decimal? RateFrom { get; set; }
    public DateTime? AtFrom { get; set; }
    public decimal? RateTo { get; set; }
    public DateTime? AtTo { get; set; }
    /// <summary>درصد تغییر نرخ نسبت به ابتدای بازه (مثبت = گران‌شدن دلار).</summary>
    public decimal DeltaPercent { get; set; }
    public bool HasBothRates { get; set; }
    public List<DollarRangePointDto> Points { get; set; } = new();
    /// <summary>هیچ نرخی پیش از تاریخ شروع بازه ثبت نشده؛ «نرخ ابتدا» در واقع اولین نرخ موجود است.</summary>
    public bool FromBeforeFirstRecord { get; set; }
}

/// <summary>
/// تاریخ مبنای محاسبهٔ نوسان دلار برای یک کالا.
/// <para>
/// <c>Product.CreatedAt</c> فقط روز ساخته‌شدن ردیف کالاست و با تاریخ واقعی ورود کالا
/// یکی نیست؛ بنابراین مبنا از خود اسناد گرفته می‌شود: آخرین فاکتور خرید، سپس اولین
/// گردش انبار و در نهایت تاریخ ایجاد کالا.
/// </para>
/// </summary>
public class ProductPriceBaseDto
{
    public int ProductId { get; set; }
    public DateTime BaseDate { get; set; }
    /// <summary>last-purchase | first-movement | created</summary>
    public string Source { get; set; } = "created";
    public DateTime? LastPurchaseDate { get; set; }
    public DateTime? FirstMovementDate { get; set; }
    public DateTime CreatedAt { get; set; }
}
