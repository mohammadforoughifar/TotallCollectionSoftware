using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Data;

public partial class HrmDbContext
{
    public DbSet<HrmUserBranchGrant> HrmUserBranchGrants => Set<HrmUserBranchGrant>();
    public DbSet<HrmUserBranchGrantAudit> HrmUserBranchGrantAudits => Set<HrmUserBranchGrantAudit>();
}

public static class HrmBranchAccessModel
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmUserBranchGrant>(e =>
        {
            e.ToTable("Hrm_SEC_UserBranchGrant");
            e.HasKey(x => new { x.UserId, x.BranchId });
            e.HasOne<HrmBaseBranch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        });
        mb.Entity<HrmUserBranchGrantAudit>(e =>
        {
            e.ToTable("Hrm_SEC_UserBranchGrantAudit");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.ChangedAtUtc });
        });
    }
}
