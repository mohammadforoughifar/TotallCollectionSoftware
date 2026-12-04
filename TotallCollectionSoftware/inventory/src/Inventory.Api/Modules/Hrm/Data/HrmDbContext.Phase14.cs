using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز ۱۴ — DbSetها و نگاشت مدل‌ها (بخش سومِ <see cref="HrmDbContext"/>)
// توسعه و جانشین‌پروری — جدول‌ها با پیشوند Hrm_SUC_ جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmSucTrack> HrmSucTracks => Set<HrmSucTrack>();
    public DbSet<HrmSucTrackLevel> HrmSucTrackLevels => Set<HrmSucTrackLevel>();
    public DbSet<HrmSucPool> HrmSucPools => Set<HrmSucPool>();
    public DbSet<HrmSucMember> HrmSucMembers => Set<HrmSucMember>();
    public DbSet<HrmSucKeyPosition> HrmSucKeyPositions => Set<HrmSucKeyPosition>();
    public DbSet<HrmSucSuccessor> HrmSucSuccessors => Set<HrmSucSuccessor>();
    public DbSet<HrmSucAssessment> HrmSucAssessments => Set<HrmSucAssessment>();
    public DbSet<HrmSucDevPlan> HrmSucDevPlans => Set<HrmSucDevPlan>();
    public DbSet<HrmSucPlanItem> HrmSucPlanItems => Set<HrmSucPlanItem>();
    public DbSet<HrmSucReview> HrmSucReviews => Set<HrmSucReview>();
}

/// <summary>نگاشت جدول‌های فاز ۱۴ منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase14Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmSucTrack>(e =>
        {
            e.ToTable("Hrm_SUC_Track"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique(); e.HasIndex(x => x.Status);
        });
        mb.Entity<HrmSucTrackLevel>(e =>
        {
            e.ToTable("Hrm_SUC_TrackLevel"); e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.TrackId, x.LevelNo }).IsUnique();
        });
        mb.Entity<HrmSucPool>(e =>
        {
            e.ToTable("Hrm_SUC_Pool"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique(); e.HasIndex(x => x.Status);
        });
        mb.Entity<HrmSucMember>(e =>
        {
            e.ToTable("Hrm_SUC_Member"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.PoolId); e.HasIndex(x => x.PersonId);
            e.HasIndex(x => new { x.PoolId, x.FullName });
            e.HasIndex(x => x.Tier); e.HasIndex(x => x.Status);
        });
        mb.Entity<HrmSucKeyPosition>(e =>
        {
            e.ToTable("Hrm_SUC_KeyPosition"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.Criticality); e.HasIndex(x => x.Status);
        });
        mb.Entity<HrmSucSuccessor>(e =>
        {
            e.ToTable("Hrm_SUC_Successor"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.KeyPositionId); e.HasIndex(x => x.MemberId);
            e.HasIndex(x => x.ReadinessPercent);
        });
        mb.Entity<HrmSucAssessment>(e =>
        {
            e.ToTable("Hrm_SUC_Assessment"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.MemberId); e.HasIndex(x => x.AssessDate);
        });
        mb.Entity<HrmSucDevPlan>(e =>
        {
            e.ToTable("Hrm_SUC_DevPlan"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.MemberId); e.HasIndex(x => x.Status);
        });
        mb.Entity<HrmSucPlanItem>(e =>
        {
            e.ToTable("Hrm_SUC_PlanItem"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.PlanId); e.HasIndex(x => x.Status);
        });
        mb.Entity<HrmSucReview>(e =>
        {
            e.ToTable("Hrm_SUC_Review"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.ReviewDate); e.HasIndex(x => x.Status);
        });
    }
}
