using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

// =====================================================================
// فاز 2 — DbSetها و نگاشت مدل‌ها (بخش دومِ <see cref="AppDbContext"/>)
// جدول‌ها با پیشوند Hrm_ در دیتابیس جدا نگه داشته می‌شوند.
// =====================================================================

public partial class AppDbContext
{
    public DbSet<HrmEmpPerson> HrmEmpPersons => Set<HrmEmpPerson>();
    public DbSet<HrmEmpEmployment> HrmEmpEmployments => Set<HrmEmpEmployment>();
    public DbSet<HrmEmpContact> HrmEmpContacts => Set<HrmEmpContact>();
    public DbSet<HrmEmpEducation> HrmEmpEducations => Set<HrmEmpEducation>();
    public DbSet<HrmEmpExperience> HrmEmpExperiences => Set<HrmEmpExperience>();
    public DbSet<HrmEmpBank> HrmEmpBanks => Set<HrmEmpBank>();
    public DbSet<HrmEmpInsurance> HrmEmpInsurances => Set<HrmEmpInsurance>();
    public DbSet<HrmEmpDocument> HrmEmpDocuments => Set<HrmEmpDocument>();
    public DbSet<HrmEmpFamily> HrmEmpFamilies => Set<HrmEmpFamily>();
    public DbSet<HrmEmpStatusLog> HrmEmpStatusLogs => Set<HrmEmpStatusLog>();
}

/// <summary>نگاشت جدول‌های فاز 2 منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase2Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmEmpPerson>(e => { e.ToTable("Hrm_EMP_Person"); e.HasKey(x => x.Id); });
        mb.Entity<HrmEmpEmployment>(e => { e.ToTable("Hrm_EMP_Employment"); e.HasKey(x => x.Id); });
        mb.Entity<HrmEmpContact>(e => { e.ToTable("Hrm_EMP_Contact"); e.HasKey(x => x.Id); });
        mb.Entity<HrmEmpEducation>(e => { e.ToTable("Hrm_EMP_Education"); e.HasKey(x => x.Id); });
        mb.Entity<HrmEmpExperience>(e => { e.ToTable("Hrm_EMP_Experience"); e.HasKey(x => x.Id); });
        mb.Entity<HrmEmpBank>(e => { e.ToTable("Hrm_EMP_Bank"); e.HasKey(x => x.Id); });
        mb.Entity<HrmEmpInsurance>(e => { e.ToTable("Hrm_EMP_Insurance"); e.HasKey(x => x.Id); });
        mb.Entity<HrmEmpDocument>(e => { e.ToTable("Hrm_EMP_Document"); e.HasKey(x => x.Id); });
        mb.Entity<HrmEmpFamily>(e => { e.ToTable("Hrm_EMP_Family"); e.HasKey(x => x.Id); });
        mb.Entity<HrmEmpStatusLog>(e => { e.ToTable("Hrm_EMP_StatusLog"); e.HasKey(x => x.Id); });
    }
}
