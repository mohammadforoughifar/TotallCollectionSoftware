using System.ComponentModel.DataAnnotations;

namespace Inventory.Api.Modules.Hrm.Entities;

/// <summary>Immutable audit for a manager's one-time assignment of an unassigned current employment.</summary>
public sealed class HrmLegacyBranchAssignmentAudit
{
    public long Id { get; set; }
    public int PersonId { get; set; }
    public int EmploymentId { get; set; }
    public int CompanyId { get; set; }
    public int BranchId { get; set; }
    public int ActorUserId { get; set; }
    public DateTime AssignedAtUtc { get; set; }
    [MaxLength(300)] public string? Note { get; set; }
}
