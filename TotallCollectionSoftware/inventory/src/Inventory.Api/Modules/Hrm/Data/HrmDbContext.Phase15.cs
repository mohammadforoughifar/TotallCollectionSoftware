using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز ۱۵ — DbSetها و نگاشت مدل‌ها (بخش چهارمِ <see cref="HrmDbContext"/>)
// داشبورد تحلیلی منابع انسانی — جدول‌ها با پیشوند Hrm_ANL_ جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmAnlDashboard> HrmAnlDashboards => Set<HrmAnlDashboard>();
    public DbSet<HrmAnlWidget> HrmAnlWidgets => Set<HrmAnlWidget>();
    public DbSet<HrmAnlMetric> HrmAnlMetrics => Set<HrmAnlMetric>();
    public DbSet<HrmAnlSnapshot> HrmAnlSnapshots => Set<HrmAnlSnapshot>();
    public DbSet<HrmAnlSnapshotValue> HrmAnlSnapshotValues => Set<HrmAnlSnapshotValue>();
    public DbSet<HrmAnlTarget> HrmAnlTargets => Set<HrmAnlTarget>();
    public DbSet<HrmAnlAlertRule> HrmAnlAlertRules => Set<HrmAnlAlertRule>();
    public DbSet<HrmAnlAlert> HrmAnlAlerts => Set<HrmAnlAlert>();
    public DbSet<HrmAnlForecast> HrmAnlForecasts => Set<HrmAnlForecast>();
    public DbSet<HrmAnlInsight> HrmAnlInsights => Set<HrmAnlInsight>();
}

/// <summary>نگاشت جدول‌های فاز ۱۵ منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase15Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmAnlDashboard>(e =>
        {
            e.ToTable("Hrm_ANL_Dashboard"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique(); e.HasIndex(x => x.Status);
        });
        mb.Entity<HrmAnlWidget>(e =>
        {
            e.ToTable("Hrm_ANL_Widget"); e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.DashboardId, x.OrderNo });
            e.HasIndex(x => x.MetricId);
        });
        mb.Entity<HrmAnlMetric>(e =>
        {
            e.ToTable("Hrm_ANL_Metric"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique(); e.HasIndex(x => x.Category);
        });
        mb.Entity<HrmAnlSnapshot>(e =>
        {
            e.ToTable("Hrm_ANL_Snapshot"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => new { x.Period, x.Scope }).IsUnique();
            e.HasIndex(x => x.Status);
        });
        mb.Entity<HrmAnlSnapshotValue>(e =>
        {
            e.ToTable("Hrm_ANL_SnapshotValue"); e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.SnapshotId, x.MetricId }).IsUnique();
        });
        mb.Entity<HrmAnlTarget>(e =>
        {
            e.ToTable("Hrm_ANL_Target"); e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.MetricId, x.Period }).IsUnique();
        });
        mb.Entity<HrmAnlAlertRule>(e =>
        {
            e.ToTable("Hrm_ANL_AlertRule"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique(); e.HasIndex(x => x.MetricId);
        });
        mb.Entity<HrmAnlAlert>(e =>
        {
            e.ToTable("Hrm_ANL_Alert"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.MetricId); e.HasIndex(x => x.Status);
            e.HasIndex(x => new { x.RuleId, x.Period });
        });
        mb.Entity<HrmAnlForecast>(e =>
        {
            e.ToTable("Hrm_ANL_Forecast"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique(); e.HasIndex(x => x.Period);
        });
        mb.Entity<HrmAnlInsight>(e =>
        {
            e.ToTable("Hrm_ANL_Insight"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique(); e.HasIndex(x => x.Status);
        });
    }
}
