using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;
namespace Inventory.Api.Modules.Hrm.Data;

public partial class HrmDbContext
{
    public DbSet<HrmBranchCalendarRule> HrmBranchCalendarRules => Set<HrmBranchCalendarRule>();
    public DbSet<HrmBranchCalendarException> HrmBranchCalendarExceptions => Set<HrmBranchCalendarException>();
}
public static class HrmBranchCalendarModel
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmBranchCalendarRule>(e => { e.ToTable("Hrm_BAS_BranchCalendarRule"); e.HasKey(x => new { x.BranchId, x.Year }); });
        mb.Entity<HrmBranchCalendarException>(e => { e.ToTable("Hrm_BAS_BranchCalendarException"); e.HasKey(x => new { x.BranchId, x.Date }); });
    }
}
