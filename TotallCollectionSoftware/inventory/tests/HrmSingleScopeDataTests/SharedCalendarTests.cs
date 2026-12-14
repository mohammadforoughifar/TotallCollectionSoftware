using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrmDataTests;

public class SharedCalendarTests
{
    [Fact]
    public async Task Calculate_IsReadOnly_And_RejectsMissingDays_InsteadOfUsingOldBranchRules()
    {
        using var fx = new SqliteHrmFixture(); await using var db = fx.CreateHrmContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        db.HrmBranchCalendarRules.Add(new HrmBranchCalendarRule { BranchId = 1, Year = 1405, WorkingDaysMask = 127 });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<HrWorkCalendarService.WorkCalendarNotConfiguredException>(
            () => HrWorkCalendarService.CalculateAsync(db, "1405/01/01", "1405/01/03"));
        Assert.Empty(await db.HrmBaseCalendarDays.ToListAsync());
        Assert.Single(await db.HrmBranchCalendarRules.ToListAsync());
    }

    [Fact]
    public async Task DuplicateOrMissingDays_DoNotProducePartialAttendance()
    {
        using var fx = new SqliteHrmFixture(); await using var db = fx.CreateHrmContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        db.HrmEmpPersons.Add(new HrmEmpPerson { Id = 1, PersonnelCode = "ONE", IsActive = true });
        db.HrmBaseCalendarDays.Add(new HrmBaseCalendarDay { Year = 1405, MonthNo = 1, DayNo = 1, IsWorkday = true });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<HrWorkCalendarService.WorkCalendarNotConfiguredException>(
            () => HrmAttendanceEngine.RebuildDailyAsync(db, "1405/01/01", "1405/01/02"));
        Assert.Empty(await db.HrmAttDailies.ToListAsync());
        db.HrmBaseCalendarDays.Add(new HrmBaseCalendarDay { Year = 1405, MonthNo = 1, DayNo = 1, IsWorkday = true });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<HrWorkCalendarService.WorkCalendarNotConfiguredException>(
            () => HrmAttendanceEngine.RebuildDailyAsync(db, "1405/01/01", "1405/01/01"));
        Assert.Empty(await db.HrmAttDailies.ToListAsync());
    }

    [Fact]
    public async Task ShiftRefinesCommonCalendar_ButCannotCancelCommonHoliday_WithoutEmployment()
    {
        using var fx = new SqliteHrmFixture(); await using var db = fx.CreateHrmContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        db.HrmEmpPersons.Add(new HrmEmpPerson { Id = 1, PersonnelCode = "NO-EMPLOYMENT", IsActive = true });
        db.HrmBaseCalendarDays.AddRange(
            new HrmBaseCalendarDay { Year = 1405, MonthNo = 1, DayNo = 1, IsWorkday = true },
            new HrmBaseCalendarDay { Year = 1405, MonthNo = 1, DayNo = 2, IsWorkday = false, IsHoliday = true });
        db.HrmAttShifts.Add(new HrmAttShift { Id = 1, Code = "TEST", Title = "Day", StartTime = "08:00", EndTime = "16:00", IsActive = true });
        for (byte day = 0; day < 7; day++) db.HrmAttShiftDays.Add(new HrmAttShiftDay { ShiftId = 1, WeekDay = day, IsWorkday = true, StartTime = "08:00", EndTime = "16:00" });
        db.HrmAttAssignments.Add(new HrmAttAssignment { PersonId = 1, ShiftId = 1, FromDate = "1405/01/01" });
        db.HrmAttPunches.AddRange(new HrmAttPunch { PersonId = 1, WorkDate = "1405/01/01", PunchTime = "08:15", Kind = "ورود" }, new HrmAttPunch { PersonId = 1, WorkDate = "1405/01/01", PunchTime = "16:00", Kind = "خروج" });
        await db.SaveChangesAsync();
        await HrmAttendanceEngine.RebuildRangeAndMonthsAsync(db, "1405/01/01", "1405/01/02");
        var first = await db.HrmAttDailies.SingleAsync(d => d.WorkDate == "1405/01/01");
        var holiday = await db.HrmAttDailies.SingleAsync(d => d.WorkDate == "1405/01/02");
        Assert.Equal(15, first.LateMinutes); Assert.Equal(465, first.WorkedMinutes);
        Assert.True(holiday.IsHoliday); Assert.Equal("تعطیل", holiday.Status);
        Assert.Equal(1, (await db.HrmAttMonthlies.SingleAsync()).WorkDays);
        Assert.Empty(await db.HrmEmpEmployments.ToListAsync());
    }
}
