using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز ۱۲ — DbSetها و نگاشت مدل‌ها (بخش سومِ <see cref="HrmDbContext"/>)
// جدول‌ها با پیشوند Hrm_AIT_ در دیتابیس جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmAitModel> HrmAitModels => Set<HrmAitModel>();
    public DbSet<HrmAitFeature> HrmAitFeatures => Set<HrmAitFeature>();
    public DbSet<HrmAitPrediction> HrmAitPredictions => Set<HrmAitPrediction>();
    public DbSet<HrmAitScoreFactor> HrmAitScoreFactors => Set<HrmAitScoreFactor>();
    public DbSet<HrmAitSuccession> HrmAitSuccessions => Set<HrmAitSuccession>();
    public DbSet<HrmAitCareerPath> HrmAitCareerPaths => Set<HrmAitCareerPath>();
    public DbSet<HrmAitSkillGap> HrmAitSkillGaps => Set<HrmAitSkillGap>();
    public DbSet<HrmAitRecommendation> HrmAitRecommendations => Set<HrmAitRecommendation>();
    public DbSet<HrmAitRun> HrmAitRuns => Set<HrmAitRun>();
    public DbSet<HrmAitScenario> HrmAitScenarios => Set<HrmAitScenario>();
}

/// <summary>نگاشت جدول‌های فاز ۱۲ منابع انسانی (تحلیل استعداد و هوش مصنوعی).</summary>
public static class HrmPhase12Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmAitModel>(e => { e.ToTable("Hrm_AIT_Model"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAitFeature>(e => { e.ToTable("Hrm_AIT_Feature"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAitPrediction>(e => { e.ToTable("Hrm_AIT_Prediction"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAitScoreFactor>(e => { e.ToTable("Hrm_AIT_ScoreFactor"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAitSuccession>(e => { e.ToTable("Hrm_AIT_Succession"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAitCareerPath>(e => { e.ToTable("Hrm_AIT_CareerPath"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAitSkillGap>(e => { e.ToTable("Hrm_AIT_SkillGap"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAitRecommendation>(e => { e.ToTable("Hrm_AIT_Recommendation"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAitRun>(e => { e.ToTable("Hrm_AIT_Run"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAitScenario>(e => { e.ToTable("Hrm_AIT_Scenario"); e.HasKey(x => x.Id); });
    }
}
