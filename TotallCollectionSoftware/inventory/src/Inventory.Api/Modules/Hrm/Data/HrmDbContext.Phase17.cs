using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز ۱۷ — DbSetها و نگاشت سابقهٔ بیمهٔ ماه‌به‌ماه (Hrm_INS_*)
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmInsRecord> HrmInsRecords => Set<HrmInsRecord>();
    public DbSet<HrmInsSetting> HrmInsSettings => Set<HrmInsSetting>();
}

/// <summary>نگاشت جدول‌های فاز ۱۷ منابع انسانی.</summary>
public static class HrmPhase17Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmInsRecord>(e =>
        {
            e.ToTable("Hrm_INS_Record");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.PersonId, x.Year, x.MonthNo }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Year, x.MonthNo });
        });

        mb.Entity<HrmInsSetting>(e =>
        {
            e.ToTable("Hrm_INS_Setting");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.CompanyId, x.Year }).IsUnique();
        });
    }
}
