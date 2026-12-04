using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز 1 — DbSetها و نگاشت مدل‌ها (بخش دومِ <see cref="HrmDbContext"/>)
// جدول‌ها با پیشوند Hrm_ در دیتابیس جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmBaseCompany> HrmBaseCompanies => Set<HrmBaseCompany>();
    public DbSet<HrmBaseBranch> HrmBaseBranches => Set<HrmBaseBranch>();
    public DbSet<HrmBaseOrgUnit> HrmBaseOrgUnits => Set<HrmBaseOrgUnit>();
    public DbSet<HrmBaseGrade> HrmBaseGrades => Set<HrmBaseGrade>();
    public DbSet<HrmBasePosition> HrmBasePositions => Set<HrmBasePosition>();
    public DbSet<HrmBaseLocale> HrmBaseLocales => Set<HrmBaseLocale>();
    public DbSet<HrmBaseCalendarSetting> HrmBaseCalendarSettings => Set<HrmBaseCalendarSetting>();
    public DbSet<HrmBaseCalendarDay> HrmBaseCalendarDays => Set<HrmBaseCalendarDay>();
    public DbSet<HrmBaseHoliday> HrmBaseHolidays => Set<HrmBaseHoliday>();
    public DbSet<HrmBaseLookup> HrmBaseLookups => Set<HrmBaseLookup>();
}

/// <summary>نگاشت جدول‌های فاز 1 منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase1Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmBaseCompany>(e => { e.ToTable("Hrm_BAS_Company"); e.HasKey(x => x.Id); });
        mb.Entity<HrmBaseBranch>(e => { e.ToTable("Hrm_BAS_Branch"); e.HasKey(x => x.Id); });
        mb.Entity<HrmBaseOrgUnit>(e => { e.ToTable("Hrm_BAS_OrgUnit"); e.HasKey(x => x.Id); });
        mb.Entity<HrmBaseGrade>(e => { e.ToTable("Hrm_BAS_Grade"); e.HasKey(x => x.Id); });
        mb.Entity<HrmBasePosition>(e => { e.ToTable("Hrm_BAS_Position"); e.HasKey(x => x.Id); });
        mb.Entity<HrmBaseLocale>(e => { e.ToTable("Hrm_BAS_Locale"); e.HasKey(x => x.Id); });
        mb.Entity<HrmBaseCalendarSetting>(e => { e.ToTable("Hrm_BAS_CalendarSetting"); e.HasKey(x => x.Id); });
        mb.Entity<HrmBaseCalendarDay>(e => { e.ToTable("Hrm_BAS_CalendarDay"); e.HasKey(x => x.Id); });
        mb.Entity<HrmBaseHoliday>(e => { e.ToTable("Hrm_BAS_Holiday"); e.HasKey(x => x.Id); });
        mb.Entity<HrmBaseLookup>(e => { e.ToTable("Hrm_BAS_Lookup"); e.HasKey(x => x.Id); });
    }
}
