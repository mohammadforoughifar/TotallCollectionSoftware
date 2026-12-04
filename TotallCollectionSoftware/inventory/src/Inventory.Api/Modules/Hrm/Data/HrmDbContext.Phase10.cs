using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز ۱۰ — DbSetها و نگاشت مدل‌ها (بخش دومِ <see cref="HrmDbContext"/>)
// جدول‌ها با پیشوند Hrm_SSP_ در دیتابیس جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmSspAccount> HrmSspAccounts => Set<HrmSspAccount>();
    public DbSet<HrmSspSession> HrmSspSessions => Set<HrmSspSession>();
    public DbSet<HrmSspRequestType> HrmSspRequestTypes => Set<HrmSspRequestType>();
    public DbSet<HrmSspRequest> HrmSspRequests => Set<HrmSspRequest>();
    public DbSet<HrmSspRequestStep> HrmSspRequestSteps => Set<HrmSspRequestStep>();
    public DbSet<HrmSspNotification> HrmSspNotifications => Set<HrmSspNotification>();
    public DbSet<HrmSspDocument> HrmSspDocuments => Set<HrmSspDocument>();
    public DbSet<HrmSspPayslipView> HrmSspPayslipViews => Set<HrmSspPayslipView>();
    public DbSet<HrmSspProfileChange> HrmSspProfileChanges => Set<HrmSspProfileChange>();
    public DbSet<HrmSspHelpTopic> HrmSspHelpTopics => Set<HrmSspHelpTopic>();
}

/// <summary>نگاشت جدول‌های فاز ۱۰ منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase10Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmSspAccount>(e => { e.ToTable("Hrm_SSP_Account"); e.HasKey(x => x.Id); });
        mb.Entity<HrmSspSession>(e => { e.ToTable("Hrm_SSP_Session"); e.HasKey(x => x.Id); });
        mb.Entity<HrmSspRequestType>(e => { e.ToTable("Hrm_SSP_RequestType"); e.HasKey(x => x.Id); });
        mb.Entity<HrmSspRequest>(e => { e.ToTable("Hrm_SSP_Request"); e.HasKey(x => x.Id); });
        mb.Entity<HrmSspRequestStep>(e => { e.ToTable("Hrm_SSP_RequestStep"); e.HasKey(x => x.Id); });
        mb.Entity<HrmSspNotification>(e => { e.ToTable("Hrm_SSP_Notification"); e.HasKey(x => x.Id); });
        mb.Entity<HrmSspDocument>(e => { e.ToTable("Hrm_SSP_Document"); e.HasKey(x => x.Id); });
        mb.Entity<HrmSspPayslipView>(e => { e.ToTable("Hrm_SSP_PayslipView"); e.HasKey(x => x.Id); });
        mb.Entity<HrmSspProfileChange>(e => { e.ToTable("Hrm_SSP_ProfileChange"); e.HasKey(x => x.Id); });
        mb.Entity<HrmSspHelpTopic>(e => { e.ToTable("Hrm_SSP_HelpTopic"); e.HasKey(x => x.Id); });
    }
}
