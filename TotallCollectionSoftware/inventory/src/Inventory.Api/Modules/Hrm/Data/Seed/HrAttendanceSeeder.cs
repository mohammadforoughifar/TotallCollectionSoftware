using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// بذر فاز ۳ — شیفت‌ها، روزهای هفته، تخصیص شیفت، انواع مرخصی، ماندهٔ مرخصی،
/// درخواست‌های مرخصی/مأموریت، اصلاح تردد و تردد خام یک ماه (آذر ۱۴۰۵).
/// سپس موتور <see cref="Inventory.Api.Modules.Hrm.Services.HrmAttendanceEngine"/> کارکرد روزانه و
/// جمع ماهانه را از همین داده حساب می‌کند؛ هیچ ردیف کارکردی دستی ساخته نمی‌شود.
/// </summary>
public static class HrAttendanceSeeder
{
    private const short Year = 1405;
    private const byte Month = 9;                    // آذر
    private static readonly Random Rnd = new(1405);

    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!await db.HrmAttGeofences.AnyAsync(ct))
        {
            db.HrmAttGeofences.Add(new HrmAttGeofence
            {
                Code = "GEO-HQ",
                Title = "دفتر مرکزی (محدوده نمونه — قابل ویرایش روی نقشه)",
                Address = "تهران، محدودهٔ مرکزی",
                Latitude = 35.7219,
                Longitude = 51.3347,
                RadiusMeters = 200,
                RequireSelfie = true,
                OutsidePolicy = "AllowWithFlag",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
        }

        if (await db.HrmAttShifts.AnyAsync(ct)) return;
        if (!await db.HrmEmpPersons.AnyAsync(ct)) return;      // فاز ۲ هنوز بذر نشده

        var shifts = await SeedShiftsAsync(db, ct);
        await SeedShiftDaysAsync(db, shifts, ct);
        await SeedLeaveTypesAsync(db, ct);
        await SeedAssignmentsAsync(db, shifts, ct);
        await SeedBalancesAsync(db, ct);
        var leaves = await SeedLeaveRequestsAsync(db, ct);
        await SeedExceptionsAsync(db, ct);
        await SeedPunchesAsync(db, leaves, ct);

        // بذر توسعه‌دهنده (فقط دیتابیس ایزوله): تقویم مستقل همهٔ شعب دمو را صریحاً می‌سازد تا موتور fail-closed اجرا شود.
        // هیچ تنظیمی در نسخه‌های بعدی از سال/شعبهٔ دیگر جایگزین نمی‌شود.
        var demoBranchIds = await db.HrmBaseBranches.Select(b => b.Id).ToListAsync(ct);
        foreach (var branchId in demoBranchIds)
        {
            if (!await db.HrmBranchCalendarRules.AnyAsync(r => r.BranchId == branchId && r.Year == Year, ct))
                db.HrmBranchCalendarRules.Add(new HrmBranchCalendarRule
                {
                    BranchId = branchId, Year = Year, WorkingDaysMask = 127,
                    DayStart = "08:00", DayEnd = "17:00"
                });
        }
        await db.SaveChangesAsync(ct);

        // محاسبهٔ واقعی: تردد → کارکرد روزانه → جمع ماهانه
        var monthEnd = HrmPersianCalendar.MonthEndDate(Year, Month) ?? $"{Year}/{Month:00}/30";
        await Inventory.Api.Modules.Hrm.Services.HrmAttendanceEngine
            .RebuildDailyAsync(db, $"{Year}/{Month:00}/01", monthEnd, ct);
        await Inventory.Api.Modules.Hrm.Services.HrmAttendanceEngine.RebuildMonthlyAsync(db, Year, Month, ct);
    }

    // ------------------------------------------------------------------ شیفت‌ها
    private static async Task<Dictionary<string, int>> SeedShiftsAsync(HrmDbContext db, CancellationToken ct)
    {
        var rows = new[]
        {
            new HrmAttShift { Code = "SH-ADMIN", Title = "اداری ۸ تا ۱۶", Kind = "اداری", StartTime = "08:00",
                EndTime = "16:00", BreakMinutes = 60, GraceInMinutes = 10, GraceOutMinutes = 5,
                OvertimeFactor = 1.4m, NightFactor = 1m, ColorHex = "#1a56db", IsActive = true },
            new HrmAttShift { Code = "SH-MORN", Title = "صبح ۶ تا ۱۴", Kind = "صبح", StartTime = "06:00",
                EndTime = "14:00", BreakMinutes = 30, GraceInMinutes = 8, GraceOutMinutes = 5,
                OvertimeFactor = 1.5m, NightFactor = 1m, ColorHex = "#0f9d58", IsActive = true },
            new HrmAttShift { Code = "SH-EVEN", Title = "عصر ۱۴ تا ۲۲", Kind = "عصر", StartTime = "14:00",
                EndTime = "22:00", BreakMinutes = 30, GraceInMinutes = 8, GraceOutMinutes = 5,
                OvertimeFactor = 1.5m, NightFactor = 1.1m, ColorHex = "#b45309", IsActive = true },
            new HrmAttShift { Code = "SH-NIGHT", Title = "شب ۲۲ تا ۶", Kind = "شب", StartTime = "22:00",
                EndTime = "06:00", BreakMinutes = 45, GraceInMinutes = 10, GraceOutMinutes = 5,
                OvertimeFactor = 1.6m, NightFactor = 1.35m, ColorHex = "#4338ca", IsActive = true },
            new HrmAttShift { Code = "SH-FLEX", Title = "شناور ۹ تا ۱۷", Kind = "شناور", StartTime = "09:00",
                EndTime = "17:00", BreakMinutes = 45, GraceInMinutes = 60, GraceOutMinutes = 10,
                OvertimeFactor = 1.3m, NightFactor = 1m, ColorHex = "#0891b2", IsActive = true },
        };
        db.HrmAttShifts.AddRange(rows);
        await db.SaveChangesAsync(ct);
        return rows.ToDictionary(r => r.Code, r => r.Id);
    }

    private static async Task SeedShiftDaysAsync(HrmDbContext db, Dictionary<string, int> shifts, CancellationToken ct)
    {
        var holidayDays = new Dictionary<string, byte[]> { ["SH-NIGHT"] = new byte[] { 6 } };
        foreach (var (code, id) in shifts)
        {
            for (byte d = 0; d < 7; d++)
            {
                var off = code == "SH-NIGHT" ? d == 6 : d >= 5;
                db.HrmAttShiftDays.Add(new HrmAttShiftDay
                {
                    ShiftId = id, WeekDay = d, IsWorkday = !off,
                    StartTime = off ? null : (code == "SH-MORN" ? "06:00" : code == "SH-EVEN" ? "14:00"
                        : code == "SH-NIGHT" ? "22:00" : code == "SH-FLEX" ? "09:00" : "08:00"),
                    EndTime = off ? null : (code == "SH-MORN" ? "14:00" : code == "SH-EVEN" ? "22:00"
                        : code == "SH-NIGHT" ? "06:00" : code == "SH-FLEX" ? "17:00" : "16:00"),
                    BreakMinutes = off ? 0 : (code == "SH-ADMIN" ? 60 : code == "SH-NIGHT" ? 45 : 30)
                });
            }
        }
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------ انواع مرخصی
    private static async Task SeedLeaveTypesAsync(HrmDbContext db, CancellationToken ct)
    {
        db.HrmAttLeaveTypes.AddRange(
            new HrmAttLeaveType { Code = "ANNUAL", Title = "استحقاقی", IsPaid = true, AnnualQuotaDays = 26,
                MaxPerRequestDays = 15, NeedsDoc = false, AffectsPayroll = true, ColorHex = "#0f9d58" },
            new HrmAttLeaveType { Code = "SICK", Title = "استعلاجی", IsPaid = true, AnnualQuotaDays = 10,
                MaxPerRequestDays = 7, NeedsDoc = true, AffectsPayroll = true, ColorHex = "#f59e0b" },
            new HrmAttLeaveType { Code = "UNPAID", Title = "بدون حقوق", IsPaid = false, AnnualQuotaDays = 0,
                MaxPerRequestDays = 30, NeedsDoc = false, AffectsPayroll = true, ColorHex = "#64748b" },
            new HrmAttLeaveType { Code = "MATERNITY", Title = "زایمان", IsPaid = true, AnnualQuotaDays = 90,
                MaxPerRequestDays = 90, NeedsDoc = true, AffectsPayroll = true, ColorHex = "#db2777" },
            new HrmAttLeaveType { Code = "MISSION", Title = "مأموریت", IsPaid = true, AnnualQuotaDays = 0,
                MaxPerRequestDays = 20, NeedsDoc = false, AffectsPayroll = false, ColorHex = "#0ea5e9" },
            new HrmAttLeaveType { Code = "HOURLY", Title = "مرخصی ساعتی", IsPaid = true, AnnualQuotaDays = 0,
                MaxPerRequestDays = 1, NeedsDoc = false, AffectsPayroll = true, ColorHex = "#8b5cf6" });
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------ تخصیص شیفت
    private static async Task SeedAssignmentsAsync(HrmDbContext db, Dictionary<string, int> shifts,
        CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        var plan = new[] { "SH-ADMIN", "SH-ADMIN", "SH-ADMIN", "SH-MORN", "SH-FLEX", "SH-EVEN", "SH-NIGHT" };
        var i = 0;
        foreach (var pid in persons)
        {
            db.HrmAttAssignments.Add(new HrmAttAssignment
            {
                PersonId = pid, ShiftId = shifts[plan[i % plan.Length]],
                FromDate = "1405/01/01", IsPrimary = true,
                Note = plan[i % plan.Length] == "SH-ADMIN" ? "شیفت پیش‌فرض اداری" : "بر اساس برنامهٔ عملیات"
            });
            i++;
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedBalancesAsync(HrmDbContext db, CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        foreach (var pid in persons)
        {
            var used = Rnd.Next(0, 120) / 10m;
            db.HrmAttLeaveBalances.Add(new HrmAttLeaveBalance
            {
                PersonId = pid, Year = Year, LeaveTypeCode = "ANNUAL",
                EntitledDays = 26, UsedDays = used, RemainingDays = 26 - used, CarriedDays = Rnd.Next(0, 4)
            });
            var sickUsed = Rnd.Next(0, 40) / 10m;
            db.HrmAttLeaveBalances.Add(new HrmAttLeaveBalance
            {
                PersonId = pid, Year = Year, LeaveTypeCode = "SICK",
                EntitledDays = 10, UsedDays = sickUsed, RemainingDays = 10 - sickUsed, CarriedDays = 0
            });
        }
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------ مرخصی‌ها
    private static async Task<List<HrmAttLeaveRequest>> SeedLeaveRequestsAsync(HrmDbContext db, CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        var list = new List<HrmAttLeaveRequest>();
        var kinds = new[] { "ANNUAL", "SICK", "MISSION", "UNPAID", "HOURLY" };
        for (var i = 0; i < 16; i++)
        {
            var pid = persons[(i * 3 + 1) % persons.Count];
            var day = 2 + (i * 17) % 27;
            var span = kinds[i % kinds.Length] is "ANNUAL" ? Rnd.Next(1, 4) : 1;
            var to = Math.Min(30, day + span - 1);
            list.Add(new HrmAttLeaveRequest
            {
                PersonId = pid, LeaveTypeCode = kinds[i % kinds.Length],
                FromDate = $"{Year}/{Month:00}/{day:00}", ToDate = $"{Year}/{Month:00}/{to:00}",
                Days = span,
                Reason = kinds[i % kinds.Length] switch
                {
                    "ANNUAL" => "سفر خانوادگی",
                    "SICK" => "استراحت پزشکی",
                    "MISSION" => "مأموریت اداری — شعبهٔ شهرستان",
                    "UNPAID" => "امور شخصی",
                    _ => "مرخصی ساعتی"
                },
                Status = i % 5 == 4 ? "در انتظار" : "تأیید",
                ApproverName = i % 5 == 4 ? null : "مریم رضایی",
                CreatedAt = DateTime.UtcNow.AddDays(-20 + i)
            });
        }
        db.HrmAttLeaveRequests.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    private static async Task SeedExceptionsAsync(HrmDbContext db, CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        var kinds = new[] { "فراموشی تردد", "اصلاح ساعت ورود", "اصلاح ساعت خروج", "ماموریت روزانه" };
        for (var i = 0; i < 9; i++)
        {
            var day = 3 + (i * 11) % 26;
            db.HrmAttExceptions.Add(new HrmAttException
            {
                PersonId = persons[(i * 5 + 2) % persons.Count],
                WorkDate = $"{Year}/{Month:00}/{day:00}",
                Kind = kinds[i % kinds.Length],
                RequestedIn = i % 2 == 0 ? "08:00" : null,
                RequestedOut = i % 2 == 1 ? "16:05" : null,
                Reason = i % 3 == 0 ? "دستگاه تردد خراب بود" : "فراموشی ثبت تردد",
                Status = i % 3 == 2 ? "در انتظار" : "تأیید",
                ApproverName = i % 3 == 2 ? null : "علی اکبری",
                ActionDate = i % 3 == 2 ? null : $"{Year}/{Month:00}/{(day + 1):00}"
            });
        }
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------ تردد خام
    private static async Task SeedPunchesAsync(HrmDbContext db, List<HrmAttLeaveRequest> leaves,
        CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.Where(p => p.IsActive)
            .OrderBy(p => p.Id).Select(p => p.Id).ToListAsync(ct);
        var assigns = await db.HrmAttAssignments.ToDictionaryAsync(a => a.PersonId, a => a.ShiftId, ct);
        var shifts = await db.HrmAttShifts.ToDictionaryAsync(s => s.Id, ct);

        var workdays = await db.HrmBaseCalendarDays
            .Where(d => d.Year == Year && d.MonthNo == Month && d.IsWorkday && !d.IsHoliday)
            .OrderBy(d => d.DayNo).ToListAsync(ct);

        var approved = leaves.Where(l => l.Status == "تأیید").ToList();

        foreach (var pid in persons)
        {
            var shift = shifts[assigns[pid]];
            var open = HrmAttendanceTime(shift.StartTime);
            var close = HrmAttendanceTime(shift.EndTime);
            if (close <= open) close += 24 * 60;                       // شیفت شب

            foreach (var day in workdays)
            {
                var date = $"{Year}/{Month:00}/{day.DayNo:00}";
                var onLeave = approved.Any(l => l.PersonId == pid &&
                    string.CompareOrdinal(l.FromDate, date) <= 0 && string.CompareOrdinal(l.ToDate, date) >= 0);
                if (onLeave) continue;
                if (Rnd.NextDouble() < 0.055) continue;                // غیبت

                var late = Rnd.NextDouble();
                var inMin = open + (late < 0.14 ? Rnd.Next(5, 45) : Rnd.Next(-6, 4));
                var outMin = close + (late > 0.55 ? Rnd.Next(10, 70) : Rnd.Next(-8, 6));

                db.HrmAttPunches.AddRange(
                    new HrmAttPunch
                    {
                        PersonId = pid, WorkDate = date, PunchTime = Clock(inMin), Kind = "ورود",
                        Source = "دستگاه", DeviceName = "دستگاه تردد اصلی", IsManual = false
                    },
                    new HrmAttPunch
                    {
                        PersonId = pid, WorkDate = date, PunchTime = Clock(outMin), Kind = "خروج",
                        Source = late < 0.08 ? "موبایل" : "دستگاه", DeviceName = "دستگاه تردد اصلی",
                        IsManual = late < 0.04
                    });
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private static int HrmAttendanceTime(string hhmm)
    {
        var p = hhmm.Split(':');
        return int.Parse(p[0]) * 60 + int.Parse(p[1]);
    }

    private static string Clock(int minutes)
    {
        minutes %= 24 * 60;
        if (minutes < 0) minutes += 24 * 60;
        return $"{minutes / 60:00}:{minutes % 60:00}";
    }
}
