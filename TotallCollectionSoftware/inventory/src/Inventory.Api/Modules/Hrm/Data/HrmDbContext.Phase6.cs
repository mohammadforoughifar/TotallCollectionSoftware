using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز ۶ — DbSetها و نگاشت مدل‌ها (بخش دومِ <see cref="HrmDbContext"/>)
// جدول‌ها با پیشوند Hrm_ در دیتابیس جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmLmsCategory> HrmLmsCategories => Set<HrmLmsCategory>();
    public DbSet<HrmLmsInstructor> HrmLmsInstructors => Set<HrmLmsInstructor>();
    public DbSet<HrmLmsCourse> HrmLmsCourses => Set<HrmLmsCourse>();
    public DbSet<HrmLmsSession> HrmLmsSessions => Set<HrmLmsSession>();
    public DbSet<HrmLmsEnrollment> HrmLmsEnrollments => Set<HrmLmsEnrollment>();
    public DbSet<HrmLmsAttendance> HrmLmsAttendances => Set<HrmLmsAttendance>();
    public DbSet<HrmLmsExam> HrmLmsExams => Set<HrmLmsExam>();
    public DbSet<HrmLmsExamResult> HrmLmsExamResults => Set<HrmLmsExamResult>();
    public DbSet<HrmLmsSkill> HrmLmsSkills => Set<HrmLmsSkill>();
    public DbSet<HrmLmsPlan> HrmLmsPlans => Set<HrmLmsPlan>();
    public DbSet<HrmLmsJobRequirement> HrmLmsJobRequirements => Set<HrmLmsJobRequirement>();
    public DbSet<HrmLmsUnitRequest> HrmLmsUnitRequests => Set<HrmLmsUnitRequest>();
    public DbSet<HrmLmsNeed> HrmLmsNeeds => Set<HrmLmsNeed>();
    public DbSet<HrmLmsBudget> HrmLmsBudgets => Set<HrmLmsBudget>();
    public DbSet<HrmLmsCostEstimate> HrmLmsCostEstimates => Set<HrmLmsCostEstimate>();
    public DbSet<HrmLmsEvaluation> HrmLmsEvaluations => Set<HrmLmsEvaluation>();
    public DbSet<HrmLmsCertificate> HrmLmsCertificates => Set<HrmLmsCertificate>();
}

/// <summary>نگاشت جدول‌های فاز ۶ منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase6Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmLmsCategory>(e => { e.ToTable("Hrm_LMS_Category"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsInstructor>(e => { e.ToTable("Hrm_LMS_Instructor"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsCourse>(e => { e.ToTable("Hrm_LMS_Course"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsSession>(e => { e.ToTable("Hrm_LMS_Session"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsEnrollment>(e => { e.ToTable("Hrm_LMS_Enrollment"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsAttendance>(e => { e.ToTable("Hrm_LMS_Attendance"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsExam>(e => { e.ToTable("Hrm_LMS_Exam"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsExamResult>(e => { e.ToTable("Hrm_LMS_ExamResult"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsSkill>(e => { e.ToTable("Hrm_LMS_Skill"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsPlan>(e => { e.ToTable("Hrm_LMS_Plan"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsJobRequirement>(e => { e.ToTable("Hrm_LMS_JobRequirement"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsUnitRequest>(e => { e.ToTable("Hrm_LMS_UnitRequest"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsNeed>(e => { e.ToTable("Hrm_LMS_Need"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsBudget>(e => { e.ToTable("Hrm_LMS_Budget"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsCostEstimate>(e => { e.ToTable("Hrm_LMS_CostEstimate"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsEvaluation>(e => { e.ToTable("Hrm_LMS_Evaluation"); e.HasKey(x => x.Id); });
        mb.Entity<HrmLmsCertificate>(e => { e.ToTable("Hrm_LMS_Certificate"); e.HasKey(x => x.Id); });
    }
}
