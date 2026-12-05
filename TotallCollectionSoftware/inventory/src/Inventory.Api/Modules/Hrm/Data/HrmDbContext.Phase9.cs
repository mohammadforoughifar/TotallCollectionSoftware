using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز ۹ — DbSetها و نگاشت مدل‌ها (بخش دومِ <see cref="HrmDbContext"/>)
// جدول‌ها با پیشوند Hrm_RPT_ در دیتابیس جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmRptDefinition> HrmRptDefinitions => Set<HrmRptDefinition>();
    public DbSet<HrmRptDashboard> HrmRptDashboards => Set<HrmRptDashboard>();
    public DbSet<HrmRptWidget> HrmRptWidgets => Set<HrmRptWidget>();
    public DbSet<HrmRptKpi> HrmRptKpis => Set<HrmRptKpi>();
    public DbSet<HrmRptSnapshot> HrmRptSnapshots => Set<HrmRptSnapshot>();
    public DbSet<HrmRptSchedule> HrmRptSchedules => Set<HrmRptSchedule>();
    public DbSet<HrmRptRun> HrmRptRuns => Set<HrmRptRun>();
    public DbSet<HrmRptExport> HrmRptExports => Set<HrmRptExport>();
    public DbSet<HrmRptAlert> HrmRptAlerts => Set<HrmRptAlert>();
    public DbSet<HrmRptScorecard> HrmRptScorecards => Set<HrmRptScorecard>();
}

/// <summary>نگاشت جدول‌های فاز ۹ منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase9Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmRptDefinition>(e => { e.ToTable("Hrm_RPT_Definition"); e.HasKey(x => x.Id); });
        mb.Entity<HrmRptDashboard>(e => { e.ToTable("Hrm_RPT_Dashboard"); e.HasKey(x => x.Id); });
        mb.Entity<HrmRptWidget>(e => { e.ToTable("Hrm_RPT_Widget"); e.HasKey(x => x.Id); });
        mb.Entity<HrmRptKpi>(e => { e.ToTable("Hrm_RPT_Kpi"); e.HasKey(x => x.Id); });
        mb.Entity<HrmRptSnapshot>(e => { e.ToTable("Hrm_RPT_Snapshot"); e.HasKey(x => x.Id); });
        mb.Entity<HrmRptSchedule>(e => { e.ToTable("Hrm_RPT_Schedule"); e.HasKey(x => x.Id); });
        mb.Entity<HrmRptRun>(e => { e.ToTable("Hrm_RPT_Run"); e.HasKey(x => x.Id); });
        mb.Entity<HrmRptExport>(e => { e.ToTable("Hrm_RPT_Export"); e.HasKey(x => x.Id); });
        mb.Entity<HrmRptAlert>(e => { e.ToTable("Hrm_RPT_Alert"); e.HasKey(x => x.Id); });
        mb.Entity<HrmRptScorecard>(e => { e.ToTable("Hrm_RPT_Scorecard"); e.HasKey(x => x.Id); });
    }
}
