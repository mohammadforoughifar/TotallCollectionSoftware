using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data;

// =====================================================================
// فاز 3 — DbSetها و نگاشت مدل‌ها (بخش دومِ <see cref="HrmDbContext"/>)
// جدول‌ها با پیشوند Hrm_ در دیتابیس جدا نگه داشته می‌شوند.
// =====================================================================

public partial class HrmDbContext
{
    public DbSet<HrmAttShift> HrmAttShifts => Set<HrmAttShift>();
    public DbSet<HrmAttShiftDay> HrmAttShiftDays => Set<HrmAttShiftDay>();
    public DbSet<HrmAttAssignment> HrmAttAssignments => Set<HrmAttAssignment>();
    public DbSet<HrmAttPunch> HrmAttPunches => Set<HrmAttPunch>();
    public DbSet<HrmAttDaily> HrmAttDailies => Set<HrmAttDaily>();
    public DbSet<HrmAttMonthly> HrmAttMonthlies => Set<HrmAttMonthly>();
    public DbSet<HrmAttLeaveType> HrmAttLeaveTypes => Set<HrmAttLeaveType>();
    public DbSet<HrmAttLeaveBalance> HrmAttLeaveBalances => Set<HrmAttLeaveBalance>();
    public DbSet<HrmAttLeaveRequest> HrmAttLeaveRequests => Set<HrmAttLeaveRequest>();
    public DbSet<HrmAttException> HrmAttExceptions => Set<HrmAttException>();
    public DbSet<HrmAttGeofence> HrmAttGeofences => Set<HrmAttGeofence>();
}

/// <summary>نگاشت جدول‌های فاز 3 منابع انسانی (مستقل از مدل هسته).</summary>
public static class HrmPhase3Model
{
    public static void Apply(ModelBuilder mb)
    {
        mb.Entity<HrmAttShift>(e => { e.ToTable("Hrm_ATT_Shift"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAttShiftDay>(e => { e.ToTable("Hrm_ATT_ShiftDay"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAttAssignment>(e => { e.ToTable("Hrm_ATT_Assignment"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAttPunch>(e => { e.ToTable("Hrm_ATT_Punch"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAttDaily>(e => { e.ToTable("Hrm_ATT_Daily"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAttMonthly>(e => { e.ToTable("Hrm_ATT_Monthly"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAttLeaveType>(e => { e.ToTable("Hrm_ATT_LeaveType"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAttLeaveBalance>(e => { e.ToTable("Hrm_ATT_LeaveBalance"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAttLeaveRequest>(e => { e.ToTable("Hrm_ATT_LeaveRequest"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAttException>(e => { e.ToTable("Hrm_ATT_Exception"); e.HasKey(x => x.Id); });
        mb.Entity<HrmAttGeofence>(e => { e.ToTable("Hrm_ATT_Geofence"); e.HasKey(x => x.Id); });
    }
}
