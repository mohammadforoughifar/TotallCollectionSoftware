using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز ۸ — DbSetها و نگاشت مدل‌ها (بخش دومِ <see cref="HrmDbContext"/>)
// جدول‌ها با پیشوند Hrm_ در دیتابیس جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmIrcCase> HrmIrcCases => Set<HrmIrcCase>();
    public DbSet<HrmIrcCaseAction> HrmIrcCaseActions => Set<HrmIrcCaseAction>();
    public DbSet<HrmIrcWarning> HrmIrcWarnings => Set<HrmIrcWarning>();
    public DbSet<HrmIrcViolation> HrmIrcViolations => Set<HrmIrcViolation>();
    public DbSet<HrmIrcCommittee> HrmIrcCommittees => Set<HrmIrcCommittee>();
    public DbSet<HrmIrcHearing> HrmIrcHearings => Set<HrmIrcHearing>();
    public DbSet<HrmIrcDecision> HrmIrcDecisions => Set<HrmIrcDecision>();
    public DbSet<HrmIrcPenalty> HrmIrcPenalties => Set<HrmIrcPenalty>();
    public DbSet<HrmIrcGrievance> HrmIrcGrievances => Set<HrmIrcGrievance>();
    public DbSet<HrmIrcTermination> HrmIrcTerminations => Set<HrmIrcTermination>();
    public DbSet<HrmIrcClearance> HrmIrcClearances => Set<HrmIrcClearance>();
}

/// <summary>نگاشت جدول‌های فاز ۸ منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase8Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmIrcCase>(e => { e.ToTable("Hrm_IRC_Case"); e.HasKey(x => x.Id); });
        mb.Entity<HrmIrcCaseAction>(e => { e.ToTable("Hrm_IRC_CaseAction"); e.HasKey(x => x.Id); });
        mb.Entity<HrmIrcWarning>(e => { e.ToTable("Hrm_IRC_Warning"); e.HasKey(x => x.Id); });
        mb.Entity<HrmIrcViolation>(e => { e.ToTable("Hrm_IRC_Violation"); e.HasKey(x => x.Id); });
        mb.Entity<HrmIrcCommittee>(e => { e.ToTable("Hrm_IRC_Committee"); e.HasKey(x => x.Id); });
        mb.Entity<HrmIrcHearing>(e => { e.ToTable("Hrm_IRC_Hearing"); e.HasKey(x => x.Id); });
        mb.Entity<HrmIrcDecision>(e => { e.ToTable("Hrm_IRC_Decision"); e.HasKey(x => x.Id); });
        mb.Entity<HrmIrcPenalty>(e => { e.ToTable("Hrm_IRC_Penalty"); e.HasKey(x => x.Id); });
        mb.Entity<HrmIrcGrievance>(e => { e.ToTable("Hrm_IRC_Grievance"); e.HasKey(x => x.Id); });
        mb.Entity<HrmIrcTermination>(e => { e.ToTable("Hrm_IRC_Termination"); e.HasKey(x => x.Id); });
        mb.Entity<HrmIrcClearance>(e =>
        {
            e.ToTable("Hrm_IRC_Clearance");
            e.HasKey(x => x.Id);
            e.Property(x => x.DebtAmount).HasPrecision(18, 4);
            e.HasIndex(x => x.TerminationId);
        });
    }
}
