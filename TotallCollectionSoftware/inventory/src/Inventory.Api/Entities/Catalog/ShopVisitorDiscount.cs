namespace Inventory.Api.Data;

/// <summary>سقف تخفیف هر کاربر ویزیتور در هر شرکت، مستقل از معرف و پورسانت.</summary>
public class ShopVisitorDiscount
{
    public int CompanyId { get; set; }
    public int UserId { get; set; }
    public decimal MaxDiscountPercent { get; set; }

    /// <summary>پورسانت کالا ویزیتور (درصد از مبلغ کالای بدون ارزش افزوده) — مدیر فروش تعیین می‌کند.</summary>
    public decimal GoodsCommissionPercent { get; set; }

    /// <summary>پورسانت خدمت ویزیتور (درصد از مبلغ خدمت بدون ارزش افزوده) — مدیر فروش تعیین می‌کند.</summary>
    public decimal ServiceCommissionPercent { get; set; }
}
