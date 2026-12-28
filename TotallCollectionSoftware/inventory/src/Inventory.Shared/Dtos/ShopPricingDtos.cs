namespace Inventory.Shared.Dtos;

public class ShopPricingPolicyDto
{
    public bool MinimumProfitEnabled { get; set; }
    public decimal MinimumMarkupPercent { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

public class ShopPriceAdjustmentRequest
{
    /// <summary>-1 = محدوده انتخاب نشده (از جمله درخواست بدون این فیلد)، 0 = همهٔ کالاهای شرکت فعال، مثبت = گروه کالا.</summary>
    public int CategoryId { get; set; } = -1;
    public bool IncludeDescendants { get; set; }
    public bool Increase { get; set; } = true;
    public decimal Percent { get; set; }
    public DateTime EffectiveDate { get; set; }
}

public class ShopPriceAdjustmentCommand : ShopPriceAdjustmentRequest
{
    public Guid OperationId { get; set; }
    public string PreviewHash { get; set; } = "";
}

public class ShopPriceAdjustmentRow
{
    public int ProductId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; }
    public decimal? PreviousPrice { get; set; }
    public decimal? NewPrice { get; set; }
    public string? Reason { get; set; }
}

public class ShopPriceAdjustmentPreview
{
    public List<ShopPriceAdjustmentRow> Rows { get; set; } = new();
    public string PreviewHash { get; set; } = "";
}

public class ShopPriceHistoryItem
{
    public long Id { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public string ProductCode { get; set; } = "";
    public DateTime EffectiveDate { get; set; }
    public decimal Price { get; set; }
    public decimal? PreviousPrice { get; set; }
    public string Source { get; set; } = "";
    public int? PurchaseTransactionId { get; set; }
    public Guid? OperationId { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
}

/// <summary>Nullable price distinguishes an unknown historical price from zero.</summary>
public class DatedSalePriceDto
{
    /// <summary>قیمت از تاریخچهٔ قیمت همان روز (یا آخرین قیمت پیش از آن) آمده است.</summary>
    public const string HistorySource = "history";
    /// <summary>برای آن تاریخ قیمتی ثبت نشده و «قیمت فروش تعریف کالا» مبنا قرار گرفته است.</summary>
    public const string CatalogSource = "catalog";

    public decimal? Price { get; set; }
    public DateTime? EffectiveDate { get; set; }
    /// <summary>
    /// نرخ دلارِ همان روزی که این قیمت فروش ثبت شده (ریال). اگر مقدار داشته باشد،
    /// پیشنهاد فاکتور فروش از «قیمت ثبت‌شده × نسبت نرخ امروز به نرخ آن روز» ساخته می‌شود.
    /// </summary>
    public decimal? DollarRate { get; set; }
    /// <summary>history | catalog؛ خالی یعنی هیچ قیمتی پیدا نشد.</summary>
    public string? Source { get; set; }
    /// <summary>قیمت از تعریف کالا آمده، نه از تاریخچه؛ کلاینت باید این را به کاربر بگوید.</summary>
    public bool IsCatalogFallback => Source == CatalogSource;
}

/// <summary>
/// تاریخچهٔ حرکات یک کالا در یک انبار تا تاریخ سند — ورودی پیش‌نمایش بهای تمام‌شده.
/// فقط با مجوز «مشاهده سود» برگردانده می‌شود؛ محاسبه در کلاینت با
/// <see cref="SaleCostLayers"/> و همان روش قیمت‌گذاری تنظیمات انجام می‌شود.
/// </summary>
public class SaleCostHistoryDto
{
    public int ProductId { get; set; }
    public int WarehouseId { get; set; }
    /// <summary>تاریخ سند (مبنا: حرکات تا پایان همین روز).</summary>
    public DateTime Date { get; set; }
    /// <summary>روش مؤثر قیمت‌گذاری: Average | FIFO | LIFO — همان که ثبت سند استفاده می‌کند.</summary>
    public string Method { get; set; } = SaleCostLayers.Average;
    /// <summary>توضیح فارسی روش برای نمایش کنار ستون سود.</summary>
    public string MethodTitle { get; set; } = "";
    /// <summary>بهای پیش‌فرض کالا؛ فقط وقتی لایه‌ای برای مصرف نمانده باشد.</summary>
    public decimal DefaultCost { get; set; }
    /// <summary>حرکات مرتب‌شده تا تاریخ سند (خرید، فروش، برگشت، اصلاح).</summary>
    public List<SaleCostHistoryMove> Moves { get; set; } = new();
}

/// <summary>یک حرکت تاریخچه برای محاسبهٔ بهای تمام‌شده در کلاینت.</summary>
public class SaleCostHistoryMove
{
    public int LineId { get; set; }
    public TransactionType Type { get; set; }
    public DateTime Date { get; set; }
    public string Number { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal Price { get; set; }
    public decimal? UnitCostSnapshot { get; set; }
    public bool NonStockReturn { get; set; }

    public SaleCostMove ToMove() => new(LineId, Type, Quantity, Price, UnitCostSnapshot, NonStockReturn);
}

/// <summary>Profit-authorized explanation of the exact purchase used at an invoice date.</summary>
public class ShopMinimumProfitBasisDto
{
    public int? CompanyId { get; set; }
    public bool PolicyConfigured { get; set; }
    public bool MinimumProfitEnabled { get; set; }
    public decimal MinimumMarkupPercent { get; set; }
    public int? PurchaseId { get; set; }
    public string? PurchaseNumber { get; set; }
    public DateTime? PurchaseDate { get; set; }
    public decimal? PurchaseQuantity { get; set; }
    public decimal? PurchaseGross { get; set; }
    public decimal? PurchaseDiscount { get; set; }
    public decimal? NetUnitCost { get; set; }
    public decimal? MinimumUnitRevenueBeforeSaleDiscountAndCommission { get; set; }
    public string? Reason { get; set; }
}
