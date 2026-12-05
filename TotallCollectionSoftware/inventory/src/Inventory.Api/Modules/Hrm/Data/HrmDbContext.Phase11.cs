using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز ۱۱ — DbSetها و نگاشت مدل‌ها (بخش دومِ <see cref="HrmDbContext"/>)
// جدول‌ها با پیشوند Hrm_MIG_ در دیتابیس جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmMigSource> HrmMigSources => Set<HrmMigSource>();
    public DbSet<HrmMigBatch> HrmMigBatches => Set<HrmMigBatch>();
    public DbSet<HrmMigMapping> HrmMigMappings => Set<HrmMigMapping>();
    public DbSet<HrmMigRecord> HrmMigRecords => Set<HrmMigRecord>();
    public DbSet<HrmMigError> HrmMigErrors => Set<HrmMigError>();
    public DbSet<HrmMigRule> HrmMigRules => Set<HrmMigRule>();
    public DbSet<HrmMigRun> HrmMigRuns => Set<HrmMigRun>();
    public DbSet<HrmMigCheckpoint> HrmMigCheckpoints => Set<HrmMigCheckpoint>();
    public DbSet<HrmMigLink> HrmMigLinks => Set<HrmMigLink>();
    public DbSet<HrmMigSyncLog> HrmMigSyncLogs => Set<HrmMigSyncLog>();
}

/// <summary>نگاشت جدول‌های فاز ۱۱ منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase11Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmMigSource>(e => { e.ToTable("Hrm_MIG_Source"); e.HasKey(x => x.Id); });
        mb.Entity<HrmMigBatch>(e => { e.ToTable("Hrm_MIG_Batch"); e.HasKey(x => x.Id); });
        mb.Entity<HrmMigMapping>(e => { e.ToTable("Hrm_MIG_Mapping"); e.HasKey(x => x.Id); });
        mb.Entity<HrmMigRecord>(e => { e.ToTable("Hrm_MIG_Record"); e.HasKey(x => x.Id); });
        mb.Entity<HrmMigError>(e => { e.ToTable("Hrm_MIG_Error"); e.HasKey(x => x.Id); });
        mb.Entity<HrmMigRule>(e => { e.ToTable("Hrm_MIG_Rule"); e.HasKey(x => x.Id); });
        mb.Entity<HrmMigRun>(e => { e.ToTable("Hrm_MIG_Run"); e.HasKey(x => x.Id); });
        mb.Entity<HrmMigCheckpoint>(e => { e.ToTable("Hrm_MIG_Checkpoint"); e.HasKey(x => x.Id); });
        mb.Entity<HrmMigLink>(e => { e.ToTable("Hrm_MIG_Link"); e.HasKey(x => x.Id); });
        mb.Entity<HrmMigSyncLog>(e => { e.ToTable("Hrm_MIG_SyncLog"); e.HasKey(x => x.Id); });
    }
}
