using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Data;

/// <summary>
/// سابقهٔ اعلان پرداخت پورسانت به معرف (فاز ۴).
/// <para>
/// هر تلاش ارسال — موفق یا ناموفق — یک ردیف می‌سازد تا گزارش «چه کسی، چه زمانی، به چه شماره‌ای،
/// با چه قالبی و چه نتیجه‌ای» برای واحد مالی و حسابرسی باقی بماند. متن پیام هم ذخیره می‌شود
/// تا در نبود سامانهٔ پیامکی، همان متن دستی فرستاده شود.
/// </para>
/// </summary>
public class ShopCommissionNotifyLog : ICompanyOwned
{
    public int Id { get; set; }

    public int? CompanyId { get; set; }

    public int PaymentId { get; set; }

    public int ReferrerId { get; set; }

    [MaxLength(200)] public string? ReferrerName { get; set; }

    [MaxLength(20)] public string? Phone { get; set; }

    /// <summary>نام قالب تأییدشده در کاوه‌نگار (یا «متن آزاد» در ارسال عادی).</summary>
    [MaxLength(100)] public string? Template { get; set; }

    /// <summary>Accepted / Delivered / NotConfigured / NoPhone / Failed / InvalidRequest …</summary>
    [MaxLength(40)] public string State { get; set; } = "";

    public bool Sent { get; set; }

    /// <summary>ارسال دسته‌ای (چند سند در یک مرحله).</summary>
    public bool IsBatch { get; set; }

    [MaxLength(600)] public string? Message { get; set; }

    [MaxLength(60)] public string? ProviderMessageId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    [MaxLength(120)] public string? CreatedBy { get; set; }
}
