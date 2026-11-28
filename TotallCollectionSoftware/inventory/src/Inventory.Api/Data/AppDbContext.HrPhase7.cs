using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

// =====================================================================
// فاز ۷ — DbSetها و نگاشت مدل‌ها (بخش دومِ <see cref="AppDbContext"/>)
// جدول‌ها با پیشوند Hrm_ در دیتابیس جدا نگه داشته می‌شوند.
// =====================================================================

public partial class AppDbContext
{
    public DbSet<HrmWelPackage> HrmWelPackages => Set<HrmWelPackage>();
    public DbSet<HrmWelItem> HrmWelItems => Set<HrmWelItem>();
    public DbSet<HrmWelRule> HrmWelRules => Set<HrmWelRule>();
    public DbSet<HrmWelEntitlement> HrmWelEntitlements => Set<HrmWelEntitlement>();
    public DbSet<HrmWelRequest> HrmWelRequests => Set<HrmWelRequest>();
    public DbSet<HrmWelApproval> HrmWelApprovals => Set<HrmWelApproval>();
    public DbSet<HrmWelPayment> HrmWelPayments => Set<HrmWelPayment>();
    public DbSet<HrmWelRoute> HrmWelRoutes => Set<HrmWelRoute>();
    public DbSet<HrmWelTransport> HrmWelTransports => Set<HrmWelTransport>();
    public DbSet<HrmWelFacility> HrmWelFacilities => Set<HrmWelFacility>();
}

/// <summary>نگاشت جدول‌های فاز ۷ منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase7Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmWelPackage>(e => { e.ToTable("Hrm_WEL_Package"); e.HasKey(x => x.Id); });
        mb.Entity<HrmWelItem>(e => { e.ToTable("Hrm_WEL_Item"); e.HasKey(x => x.Id); });
        mb.Entity<HrmWelRule>(e => { e.ToTable("Hrm_WEL_Rule"); e.HasKey(x => x.Id); });
        mb.Entity<HrmWelEntitlement>(e => { e.ToTable("Hrm_WEL_Entitlement"); e.HasKey(x => x.Id); });
        mb.Entity<HrmWelRequest>(e => { e.ToTable("Hrm_WEL_Request"); e.HasKey(x => x.Id); });
        mb.Entity<HrmWelApproval>(e => { e.ToTable("Hrm_WEL_Approval"); e.HasKey(x => x.Id); });
        mb.Entity<HrmWelPayment>(e => { e.ToTable("Hrm_WEL_Payment"); e.HasKey(x => x.Id); });
        mb.Entity<HrmWelRoute>(e => { e.ToTable("Hrm_WEL_Route"); e.HasKey(x => x.Id); });
        mb.Entity<HrmWelTransport>(e => { e.ToTable("Hrm_WEL_Transport"); e.HasKey(x => x.Id); });
        mb.Entity<HrmWelFacility>(e => { e.ToTable("Hrm_WEL_Facility"); e.HasKey(x => x.Id); });
    }
}
