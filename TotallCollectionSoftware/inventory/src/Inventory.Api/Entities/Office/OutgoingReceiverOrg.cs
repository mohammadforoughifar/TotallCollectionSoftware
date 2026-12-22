using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Data;

/// <summary>
/// یک ردیف از فهرست شخصی «سازمان‌های مقصد» در فرم نامه صادره.
/// فهرست هر کاربر جداست. خود نامه نام سازمان را به‌صورت متن نگه می‌دارد و به این جدول وابسته نیست.
/// </summary>
public class OutgoingReceiverOrg
{
    public int Id { get; set; }

    /// <summary>صاحب فهرست</summary>
    public int UserId { get; set; }

    /// <summary>نام سازمان — هم‌طول با OutgoingLetter.ReceiverOrganization</summary>
    [MaxLength(250)] public string Title { get; set; } = "";
}
