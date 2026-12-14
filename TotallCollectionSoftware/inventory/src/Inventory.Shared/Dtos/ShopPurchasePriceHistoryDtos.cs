namespace Inventory.Shared.Dtos;

/// <summary>
/// تاریخچهٔ کامل قیمت خرید یک کالا از نخستین خرید تا امروز — برای بررسی سطرهای
/// فاکتور فروش. مبالغ به ریال‌اند و همهٔ ردیف‌های خرید همان شرکت فعال را شامل
/// می‌شوند؛ تخفیف خرید به‌صورت مبلغ ریالی ردیف حفظ و «بهای خالص هر واحد» جدا
/// محاسبه می‌شود تا قیمت واحد پیش از تخفیف با قیمت مؤثر اشتباه نشود.
/// </summary>
public class ProductPurchasePriceHistoryDto
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public string ProductCode { get; set; } = "";
    public string Unit { get; set; } = "";

    /// <summary>ردیف‌ها همیشه از جدیدترین خرید به قدیمی‌ترین مرتب‌اند (تاریخ نزولی).</summary>
    public List<ProductPurchasePriceHistoryRow> Rows { get; set; } = new();

    /// <summary>تعداد کل ردیف‌های یافت‌شده (ممکن است از <see cref="Rows"/> بیشتر باشد).</summary>
    public int TotalCount { get; set; }

    /// <summary>به سقف ردیف‌های پاسخ رسیده‌ایم و ردیف‌های قدیمی‌تر نمایش داده نشده‌اند.</summary>
    public bool Truncated { get; set; }

    /// <summary>هزینه‌های واحد: میانگین موزون همهٔ خریدهای معتبر + بازهٔ قیمت.</summary>
    public decimal AverageUnitCost { get; set; }
    public decimal MinUnitPrice { get; set; }
    public decimal MaxUnitPrice { get; set; }

    public ProductPurchasePriceHistoryRow? FirstPurchase { get; set; }
    public ProductPurchasePriceHistoryRow? LastPurchase { get; set; }
}

/// <summary>یک ردیف خرید در تاریخچهٔ قیمت کالا؛ مبالغ ریالی و مقدار با واحد کالا.</summary>
public class ProductPurchasePriceHistoryRow
{
    public int OrderId { get; set; }

    /// <summary>شناسهٔ سطر خرید؛ کلید یکتا برای نمایش.</summary>
    public int LineId { get; set; }

    public string DocumentNumber { get; set; } = "";
    public DateTime Date { get; set; }
    public string PartyName { get; set; } = "";
    public string? WarehouseName { get; set; }
    public decimal Quantity { get; set; }

    /// <summary>قیمت واحد ثبت‌شده پیش از تخفیف/مالیات (ریال).</summary>
    public decimal UnitPrice { get; set; }

    /// <summary>مبلغ کل ردیف پس از تخفیف و پیش از مالیات (ریال).</summary>
    public decimal? NetAmount { get; set; }

    /// <summary>بهای خالص هر واحد پس از تخفیف خرید (ریال) — مبنای حداقل سود.</summary>
    public decimal? NetUnitPrice { get; set; }

    /// <summary>مقدار برگشت‌خورده از همین ردیف خرید.</summary>
    public decimal ReturnedQuantity { get; set; }

    /// <summary>این قدیمی‌ترین خرید ثبت‌شدهٔ کالاست.</summary>
    public bool IsFirst { get; set; }

    /// <summary>این جدیدترین خرید ثبت‌شدهٔ کالاست.</summary>
    public bool IsLast { get; set; }

    /// <summary>تغییر قیمت واحد نسبت به خرید پیشین در زمان (آخرین/قدیمی‌ترین ردیف فهرست: null).</summary>
    public decimal? ChangeFromPrevious { get; set; }

    /// <summary>درصد تغییر نسبت به خرید پیشین در زمان (پیشین صفر یا نامعلوم: null).</summary>
    public decimal? ChangePercentFromPrevious { get; set; }
}
