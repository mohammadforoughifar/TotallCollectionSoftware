using System.ComponentModel.DataAnnotations;
using Inventory.Shared;
using Inventory.Shared.Dtos;
namespace Inventory.Api.Data;

/// <summary>
/// سند پرداخت پورسانت به معرف — از «مدیریت پورسانت» ثبت می‌شود.
/// <para>
/// هر سند یک سند پرداخت خزانه (گردش واقعی صندوق/بانک) و — در صورت تنظیم حساب‌ها —
/// یک سند حسابداری خودکار دارد. حذف مستقیم ممنوع است: ابطال، سطر معکوس می‌سازد و
/// سند در گزارش‌ها می‌ماند.
/// </para>
/// </summary>
public class ReferrerPayment : ICompanyOwned
{
    public int Id { get; set; }
    /// <summary>شرکت مالک رکورد — دادهٔ هر شرکت مستقل نگه‌داری می‌شود (فیلتر خودکار).</summary>
    public int? CompanyId { get; set; }
    public int ReferrerId { get; set; }

    /// <summary>کاربر ویزیتور طرف این پرداخت (پرداخت پورسانت ویزیتور). null = پرداخت معرف.</summary>
    public int? VisitorUserId { get; set; }

    [MaxLength(30)]
    public string Number { get; set; } = "";

    public decimal Amount { get; set; }
    public DateTime Date { get; set; }

    [MaxLength(300)]
    public string? Description { get; set; }

    /// <summary>صندوق/بانکی که پرداخت از آن انجام شد.</summary>
    public int? TrsAccountId { get; set; }

    /// <summary>سند پرداخت خزانه (گردش صندوق/بانک).</summary>
    public int? TrsVoucherId { get; set; }

    /// <summary>سند حسابداری خودکار (اختیاری — بسته به تنظیم حساب‌ها).</summary>
    public int? AccVoucherId { get; set; }

    [MaxLength(60)] public string? TrackingNumber { get; set; }

    /// <summary>وضعیت سند؛ ابطال‌شده در گزارش‌ها می‌ماند.</summary>
    public CommissionDocStatus Status { get; set; } = CommissionDocStatus.Posted;

    /// <summary>کلید یکتای عملیات ثبت (ضد ثبت تکراری).</summary>
    public Guid? OperationId { get; set; }

    public DateTime? ReversalDate { get; set; }
    public int? ReversalTrsVoucherId { get; set; }
    public int? ReversalAccVoucherId { get; set; }
    public DateTime? ReversedAt { get; set; }
    [MaxLength(120)] public string? ReversedBy { get; set; }
    [MaxLength(300)] public string? ReversalReason { get; set; }

    /// <summary>کلید گروه پرداخت (ثبت گروهی چند معرف در یک مرحله).</summary>
    public Guid? BatchKey { get; set; }

    /// <summary>وضعیت اعلان به معرف: null = ارسال نشده، 1 = ارسال شد، 2 = ناموفق/تنظیم‌نشده.</summary>
    public int? NotifyState { get; set; }
    public DateTime? NotifiedAt { get; set; }
    [MaxLength(20)] public string? NotifiedTo { get; set; }

    [MaxLength(120)] public string? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
}
