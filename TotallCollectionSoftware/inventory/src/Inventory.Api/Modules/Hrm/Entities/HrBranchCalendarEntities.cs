using System.ComponentModel.DataAnnotations;
namespace Inventory.Api.Modules.Hrm.Entities;

/// <summary>Explicit weekly rule. Bit 0 = Saturday, bit 6 = Friday; zero is an explicit no-workday week.</summary>
public sealed class HrmBranchCalendarRule
{
    public int BranchId { get; set; }
    public short Year { get; set; }
    public byte WorkingDaysMask { get; set; }
    [MaxLength(5)] public string DayStart { get; set; } = "";
    [MaxLength(5)] public string DayEnd { get; set; } = "";
}

/// <summary>Branch/year-specific manual exception, not shared or copied from another calendar.</summary>
public sealed class HrmBranchCalendarException
{
    public int BranchId { get; set; }
    [MaxLength(10)] public string Date { get; set; } = "";
    public bool IsWorkday { get; set; }
    [MaxLength(120)] public string? Note { get; set; }
}
