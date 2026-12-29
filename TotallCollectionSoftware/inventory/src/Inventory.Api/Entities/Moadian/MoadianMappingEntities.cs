using System.ComponentModel.DataAnnotations;
using Inventory.Shared;

namespace Inventory.Api.Data;

/// <summary>
/// نقشهٔ نگاشت «کالای فروشگاهی ← قلم اطلاعات پایهٔ مؤدیان» (فاز ۲).
/// <para>
/// چرا جدول جدا و نه ستون روی <c>Products</c>؟ چون نگاشت یک تصمیم مالیاتی است، نه بخشی از
/// اطلاعات کالا: با تغییر خدمات‌دهندهٔ مؤدیان باید بازبینی شود، تاریخ تغییر داشته باشد و
/// بتوان بی‌خطر پاکش کرد. «شناسهٔ کالا/خدمت» و «کد واحد» هم می‌توانند دستی override شوند
/// بدون دست‌زدن به رکورد اصلی کالا.
/// </para>
/// </summary>
public class MoadianGoodsMap : ICompanyOwned
{
    public int Id { get; set; }
    public int? CompanyId { get; set; }

    /// <summary>کالای فروشگاهی (Products.Id).</summary>
    public int ProductId { get; set; }

    /// <summary>قلم متناظر در اطلاعات پایهٔ مؤدیان (GoodsOrServices.Id) — منبع نام و واحد.</summary>
    public int? GoodsOrServiceId { get; set; }

    /// <summary>شناسهٔ کالا/خدمت (irc / sstid) — اگر خالی باشد از خود کالا خوانده می‌شود.</summary>
    [MaxLength(20)] public string? IrcCode { get; set; }

    /// <summary>کد واحد سنجش مؤدیان (mu) — override روی واحد کالا/قلم مؤدیان.</summary>
    [MaxLength(20)] public string? UnitCode { get; set; }

    /// <summary>نامی که در صورتحساب می‌آید (sstt) — override روی نام کالا.</summary>
    [MaxLength(200)] public string? TaxName { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}

/// <summary>
/// نقشهٔ نگاشت «طرف حساب فروشگاهی ← مشتری مؤدیان» (فاز ۲).
/// شناسه‌های هویتی (شمارهٔ اقتصادی، شناسهٔ ملی، نوع شخص، کد پستی) این‌جا override می‌شوند
/// تا رکورد اصلی طرف حساب دست‌نخورده بماند.
/// </summary>
public class MoadianPartyMap : ICompanyOwned
{
    public int Id { get; set; }
    public int? CompanyId { get; set; }

    /// <summary>طرف حساب فروشگاهی (Parties.Id).</summary>
    public int PartyId { get; set; }

    /// <summary>مشتری متناظر در اطلاعات پایهٔ مؤدیان (Customers.Id).</summary>
    public int? CustomerId { get; set; }

    /// <summary>شمارهٔ اقتصادی (tinb) — برای اشخاص حقوقی الزامی است.</summary>
    [MaxLength(20)] public string? EconomicCode { get; set; }

    /// <summary>شناسهٔ ملی/کد ملی (bid).</summary>
    [MaxLength(20)] public string? NationalId { get; set; }

    /// <summary>نوع شخص: حقیقی | حقوقی | مشارکت مدنی | اتباع غیرایرانی.</summary>
    [MaxLength(30)] public string? PersonType { get; set; }

    [MaxLength(20)] public string? PostalCode { get; set; }

    [MaxLength(250)] public string? TaxAddress { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}
