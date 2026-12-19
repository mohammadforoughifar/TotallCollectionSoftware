using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Data;

/// <summary>علت قابل انتخاب ضایعات؛ عنوان در سند به صورت تاریخی ثبت می‌شود.</summary>
public class ScrapReason : ICompanyOwned
{
    public int Id { get; set; }
    public int? CompanyId { get; set; }
    [MaxLength(120)] public string Name { get; set; } = "";
}
