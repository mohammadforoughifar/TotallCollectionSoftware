namespace Inventory.Api.Modules.Hrm.Entities;

/// <summary>Administrative record of explicit access; enforcement must be applied separately to each HRM route.</summary>
public class HrmUserBranchGrant
{
    public int UserId { get; set; }
    public int BranchId { get; set; }
}

/// <summary>Append-only history of changes made by a central administrator.</summary>
public class HrmUserBranchGrantAudit
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public int BranchId { get; set; }
    public int ActorUserId { get; set; }
    public bool Granted { get; set; }
    public DateTime ChangedAtUtc { get; set; }
}
