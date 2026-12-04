using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز ۷ — DbSetها و نگاشت مدل‌ها (بخش دومِ <see cref="HrmDbContext"/>)
// جدول‌ها با پیشوند Hrm_ در دیتابیس جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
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
    public DbSet<HrmWelLoan> HrmWelLoans => Set<HrmWelLoan>();
    public DbSet<HrmWelLoanInstallment> HrmWelLoanInstallments => Set<HrmWelLoanInstallment>();
    public DbSet<HrmWelInsurance> HrmWelInsurances => Set<HrmWelInsurance>();
    public DbSet<HrmWelInsuranceClaim> HrmWelInsuranceClaims => Set<HrmWelInsuranceClaim>();
    public DbSet<HrmWelVoucher> HrmWelVouchers => Set<HrmWelVoucher>();
    public DbSet<HrmWelFacilityBooking> HrmWelFacilityBookings => Set<HrmWelFacilityBooking>();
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
        mb.Entity<HrmWelLoan>(e => { e.ToTable("Hrm_WEL_Loan"); e.HasKey(x => x.Id); });
        mb.Entity<HrmWelLoanInstallment>(e => { e.ToTable("Hrm_WEL_LoanInstallment"); e.HasKey(x => x.Id); });
        mb.Entity<HrmWelInsurance>(e => { e.ToTable("Hrm_WEL_Insurance"); e.HasKey(x => x.Id); });
        mb.Entity<HrmWelInsuranceClaim>(e => { e.ToTable("Hrm_WEL_InsuranceClaim"); e.HasKey(x => x.Id); });
        mb.Entity<HrmWelVoucher>(e => { e.ToTable("Hrm_WEL_Voucher"); e.HasKey(x => x.Id); });
        mb.Entity<HrmWelFacilityBooking>(e => { e.ToTable("Hrm_WEL_FacilityBooking"); e.HasKey(x => x.Id); });
    }
}
