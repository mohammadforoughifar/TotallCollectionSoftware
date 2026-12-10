using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Data;

public partial class HrmDbContext
{
    public DbSet<HrmLegacyBranchAssignmentAudit> HrmLegacyBranchAssignmentAudits => Set<HrmLegacyBranchAssignmentAudit>();
}

public static class HrmLegacyBranchModel
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmLegacyBranchAssignmentAudit>(e =>
        {
            e.ToTable("Hrm_EMP_LegacyBranchAssignmentAudit");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.EmploymentId).IsUnique();
            e.HasIndex(x => new { x.PersonId, x.AssignedAtUtc });
        });
    }
}
