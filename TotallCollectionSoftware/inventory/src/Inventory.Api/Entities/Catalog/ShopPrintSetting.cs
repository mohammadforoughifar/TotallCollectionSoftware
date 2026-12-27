namespace Inventory.Api.Data;
/// <summary>Independent shop print settings, never office/company-profile settings.</summary>
public class ShopPrintSetting : ICompanyOwned
{
    public int Id { get; set; }
    public int? CompanyId { get; set; }
    public string BanksJson { get; set; } = "[]";

    /// <summary>
    /// فعال‌بودن بخش «دلار» برای همین شرکت: قیمت دلاری کالا، نوار نرخ در فاکتور و
    /// دسترسی به صفحهٔ نرخ دلار. پیش‌فرض خاموش است تا روی شرکت‌هایی که ارزی کار
    /// نمی‌کنند هیچ تغییری در فرم‌ها دیده نشود.
    /// </summary>
    public bool DollarEnabled { get; set; }

    /// <summary>
    /// نمایش بخش شرایط گارانتی در فیش تحویل تعمیرات برای همین شرکت.
    /// پیش‌فرض خاموش است تا تا زمانی که کاربر فعال نکند، این بخش چاپ نشود.
    /// </summary>
    public bool RepairDeliveryWarrantyEnabled { get; set; }
}
