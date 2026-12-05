using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز 5 — DbSetها و نگاشت مدل‌ها (بخش دومِ <see cref="HrmDbContext"/>)
// جدول‌ها با پیشوند Hrm_ در دیتابیس جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmPrfCycle> HrmPrfCycles => Set<HrmPrfCycle>();
    public DbSet<HrmPrfTemplate> HrmPrfTemplates => Set<HrmPrfTemplate>();
    public DbSet<HrmPrfCriterion> HrmPrfCriteria => Set<HrmPrfCriterion>();
    public DbSet<HrmPrfGoal> HrmPrfGoals => Set<HrmPrfGoal>();
    public DbSet<HrmPrfEvaluation> HrmPrfEvaluations => Set<HrmPrfEvaluation>();
    public DbSet<HrmPrfScore> HrmPrfScores => Set<HrmPrfScore>();
    public DbSet<HrmPrfCompetency> HrmPrfCompetencies => Set<HrmPrfCompetency>();
    public DbSet<HrmPrfPersonCompetency> HrmPrfPersonCompetencies => Set<HrmPrfPersonCompetency>();
    public DbSet<HrmPrfReview> HrmPrfReviews => Set<HrmPrfReview>();
    public DbSet<HrmPrfPlan> HrmPrfPlans => Set<HrmPrfPlan>();
}

/// <summary>نگاشت جدول‌های فاز 5 منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase5Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmPrfCycle>(e => { e.ToTable("Hrm_PRF_Cycle"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPrfTemplate>(e => { e.ToTable("Hrm_PRF_Template"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPrfCriterion>(e => { e.ToTable("Hrm_PRF_Criterion"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPrfGoal>(e => { e.ToTable("Hrm_PRF_Goal"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPrfEvaluation>(e => { e.ToTable("Hrm_PRF_Evaluation"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPrfScore>(e => { e.ToTable("Hrm_PRF_Score"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPrfCompetency>(e => { e.ToTable("Hrm_PRF_Competency"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPrfPersonCompetency>(e => { e.ToTable("Hrm_PRF_PersonCompetency"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPrfReview>(e => { e.ToTable("Hrm_PRF_Review"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPrfPlan>(e => { e.ToTable("Hrm_PRF_Plan"); e.HasKey(x => x.Id); });
    }
}
