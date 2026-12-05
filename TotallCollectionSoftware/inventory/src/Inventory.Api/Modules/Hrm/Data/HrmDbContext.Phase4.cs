using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز 4 — DbSetها و نگاشت مدل‌ها (بخش دومِ <see cref="HrmDbContext"/>)
// جدول‌ها با پیشوند Hrm_ در دیتابیس جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmPayPeriod> HrmPayPeriods => Set<HrmPayPeriod>();
    public DbSet<HrmPaySetting> HrmPaySettings => Set<HrmPaySetting>();
    public DbSet<HrmPayTaxBracket> HrmPayTaxBrackets => Set<HrmPayTaxBracket>();
    public DbSet<HrmPayComponent> HrmPayComponents => Set<HrmPayComponent>();
    public DbSet<HrmPayEmployeeComponent> HrmPayEmployeeComponents => Set<HrmPayEmployeeComponent>();
    public DbSet<HrmPayPayslip> HrmPayPayslips => Set<HrmPayPayslip>();
    public DbSet<HrmPayPayslipLine> HrmPayPayslipLines => Set<HrmPayPayslipLine>();
    public DbSet<HrmPayLoan> HrmPayLoans => Set<HrmPayLoan>();
    public DbSet<HrmPayLoanInstallment> HrmPayLoanInstallments => Set<HrmPayLoanInstallment>();
    public DbSet<HrmPayAdjustment> HrmPayAdjustments => Set<HrmPayAdjustment>();
}

/// <summary>نگاشت جدول‌های فاز 4 منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase4Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmPayPeriod>(e => { e.ToTable("Hrm_PAY_Period"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPaySetting>(e => { e.ToTable("Hrm_PAY_Setting"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPayTaxBracket>(e => { e.ToTable("Hrm_PAY_TaxBracket"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPayComponent>(e => { e.ToTable("Hrm_PAY_Component"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPayEmployeeComponent>(e => { e.ToTable("Hrm_PAY_EmployeeComponent"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPayPayslip>(e => { e.ToTable("Hrm_PAY_Payslip"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPayPayslipLine>(e => { e.ToTable("Hrm_PAY_PayslipLine"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPayLoan>(e => { e.ToTable("Hrm_PAY_Loan"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPayLoanInstallment>(e => { e.ToTable("Hrm_PAY_LoanInstallment"); e.HasKey(x => x.Id); });
        mb.Entity<HrmPayAdjustment>(e => { e.ToTable("Hrm_PAY_Adjustment"); e.HasKey(x => x.Id); });
    }
}
