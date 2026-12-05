using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز ۱۳ — DbSetها و نگاشت مدل‌ها (بخش دومِ <see cref="HrmDbContext"/>)
// کارگزینی و جذب استعداد — جدول‌ها با پیشوند Hrm_REC_ جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmRecRequisition> HrmRecRequisitions => Set<HrmRecRequisition>();
    public DbSet<HrmRecApproval> HrmRecApprovals => Set<HrmRecApproval>();
    public DbSet<HrmRecChannel> HrmRecChannels => Set<HrmRecChannel>();
    public DbSet<HrmRecVacancy> HrmRecVacancies => Set<HrmRecVacancy>();
    public DbSet<HrmRecCandidate> HrmRecCandidates => Set<HrmRecCandidate>();
    public DbSet<HrmRecApplication> HrmRecApplications => Set<HrmRecApplication>();
    public DbSet<HrmRecInterview> HrmRecInterviews => Set<HrmRecInterview>();
    public DbSet<HrmRecAssessment> HrmRecAssessments => Set<HrmRecAssessment>();
    public DbSet<HrmRecOffer> HrmRecOffers => Set<HrmRecOffer>();
    public DbSet<HrmRecHire> HrmRecHires => Set<HrmRecHire>();
}

/// <summary>نگاشت جدول‌های فاز ۱۳ منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase13Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmRecRequisition>(e =>
        {
            e.ToTable("Hrm_REC_Requisition"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Status); e.HasIndex(x => x.Code);
        });
        mb.Entity<HrmRecApproval>(e =>
        {
            e.ToTable("Hrm_REC_Approval"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.RequisitionId);
        });
        mb.Entity<HrmRecChannel>(e =>
        {
            e.ToTable("Hrm_REC_Channel"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code);
        });
        mb.Entity<HrmRecVacancy>(e =>
        {
            e.ToTable("Hrm_REC_Vacancy"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.RequisitionId); e.HasIndex(x => x.Status);
        });
        mb.Entity<HrmRecCandidate>(e =>
        {
            e.ToTable("Hrm_REC_Candidate"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code); e.HasIndex(x => x.Status);
        });
        mb.Entity<HrmRecApplication>(e =>
        {
            e.ToTable("Hrm_REC_Application"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.CandidateId); e.HasIndex(x => x.VacancyId); e.HasIndex(x => x.Stage);
        });
        mb.Entity<HrmRecInterview>(e =>
        {
            e.ToTable("Hrm_REC_Interview"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.ApplicationId);
        });
        mb.Entity<HrmRecAssessment>(e =>
        {
            e.ToTable("Hrm_REC_Assessment"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.ApplicationId);
        });
        mb.Entity<HrmRecOffer>(e =>
        {
            e.ToTable("Hrm_REC_Offer"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.ApplicationId); e.HasIndex(x => x.OfferNo);
        });
        mb.Entity<HrmRecHire>(e =>
        {
            e.ToTable("Hrm_REC_Hire"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.ApplicationId); e.HasIndex(x => x.PersonId);
        });
    }
}
