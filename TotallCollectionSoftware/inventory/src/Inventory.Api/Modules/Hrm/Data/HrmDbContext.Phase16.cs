using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز ۱۶ — DbSetها و نگاشت مدل‌ها (بخش پنجمِ <see cref="HrmDbContext"/>)
// استودیوی داشبورد بصری — جدول‌ها با پیشوند Hrm_DBV_ جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmDbvTheme> HrmDbvThemes => Set<HrmDbvTheme>();
    public DbSet<HrmDbvBoard> HrmDbvBoards => Set<HrmDbvBoard>();
    public DbSet<HrmDbvCard> HrmDbvCards => Set<HrmDbvCard>();
    public DbSet<HrmDbvChart> HrmDbvCharts => Set<HrmDbvChart>();
    public DbSet<HrmDbvSeries> HrmDbvSeries => Set<HrmDbvSeries>();
    public DbSet<HrmDbvPoint> HrmDbvPoints => Set<HrmDbvPoint>();
    public DbSet<HrmDbvFilter> HrmDbvFilters => Set<HrmDbvFilter>();
    public DbSet<HrmDbvAnnotation> HrmDbvAnnotations => Set<HrmDbvAnnotation>();
    public DbSet<HrmDbvPublish> HrmDbvPublishes => Set<HrmDbvPublish>();
    public DbSet<HrmDbvRenderLog> HrmDbvRenderLogs => Set<HrmDbvRenderLog>();
}

/// <summary>نگاشت جدول‌های فاز ۱۶ منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase16Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmDbvTheme>(e =>
        {
            e.ToTable("Hrm_DBV_Theme"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique(); e.HasIndex(x => x.IsDefault);
        });
        mb.Entity<HrmDbvBoard>(e =>
        {
            e.ToTable("Hrm_DBV_Board"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique(); e.HasIndex(x => x.Status);
        });
        mb.Entity<HrmDbvCard>(e =>
        {
            e.ToTable("Hrm_DBV_Card"); e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.BoardId, x.OrderNo });
            e.HasIndex(x => x.BoardId);
        });
        mb.Entity<HrmDbvChart>(e =>
        {
            e.ToTable("Hrm_DBV_Chart"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.CardId).IsUnique(); e.HasIndex(x => x.Kind);
        });
        mb.Entity<HrmDbvSeries>(e =>
        {
            e.ToTable("Hrm_DBV_Series"); e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ChartId, x.Label }).IsUnique();
            e.HasIndex(x => x.MetricId);
        });
        mb.Entity<HrmDbvPoint>(e =>
        {
            e.ToTable("Hrm_DBV_Point"); e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.SeriesId, x.Period }).IsUnique();
        });
        mb.Entity<HrmDbvFilter>(e =>
        {
            e.ToTable("Hrm_DBV_Filter"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.BoardId);
        });
        mb.Entity<HrmDbvAnnotation>(e =>
        {
            e.ToTable("Hrm_DBV_Annotation"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.CardId); e.HasIndex(x => x.Severity);
        });
        mb.Entity<HrmDbvPublish>(e =>
        {
            e.ToTable("Hrm_DBV_Publish"); e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.BoardId, x.Version }).IsUnique();
            e.HasIndex(x => x.Status);
        });
        mb.Entity<HrmDbvRenderLog>(e =>
        {
            e.ToTable("Hrm_DBV_RenderLog"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.BoardId); e.HasIndex(x => x.RenderedAt);
        });
    }
}
