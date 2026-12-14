using Inventory.Api.Modules.Hrm.Data.Seed;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrmDataTests;

public class CalendarConsumerTests
{
    [Theory]
    [InlineData("1405/02/01", "1405/01/01")]
    [InlineData("1405/01/01", "1408/01/01")]
    [InlineData("1405/12/30", "1405/12/30")]
    public async Task EmptyPersonnel_DoesNotBypassRangeValidation(string from, string to)
    {
        using var fx = new SqliteHrmFixture(); await using var db = fx.CreateHrmContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await Assert.ThrowsAsync<ArgumentException>(() => HrmAttendanceEngine.RebuildDailyAsync(db, from, to));
        await Assert.ThrowsAsync<ArgumentException>(() => HrmAttendanceEngine.RebuildRangeAndMonthsAsync(db, from, to));
        Assert.Empty(await db.HrmAttDailies.ToListAsync());
        Assert.Empty(await db.HrmAttMonthlies.ToListAsync());
    }

    [Fact]
    public void CalendarRange_AllowsExactly731InclusiveDays()
    {
        var first = HrWorkCalendarService.ParseStrict("1403/01/01")!.Value;
        var last = HrmPersianCalendar.Format(first.AddDays(730));
        Assert.Equal(("1403/01/01", last), HrWorkCalendarService.NormalizeRange("1403/01/01", last));
        Assert.Throws<ArgumentException>(() => HrWorkCalendarService.NormalizeRange("1403/01/01", HrmPersianCalendar.Format(first.AddDays(731))));
    }

    [Fact]
    public async Task PersianDigitRange_UsesCanonicalPunches_AndDoesNotDuplicateDailies()
    {
        using var fx = new SqliteHrmFixture(); await using var db = fx.CreateHrmContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        db.HrmEmpPersons.Add(new HrmEmpPerson { Id = 1, PersonnelCode = "DIGITS", IsActive = true });
        for (byte day = 1; day <= 2; day++)
            db.HrmBaseCalendarDays.Add(new HrmBaseCalendarDay { Year = 1405, MonthNo = 1, DayNo = day, IsWorkday = true });
        db.HrmAttPunches.AddRange(
            new HrmAttPunch { PersonId = 1, WorkDate = "1405/01/01", PunchTime = "08:00", Kind = "ورود" },
            new HrmAttPunch { PersonId = 1, WorkDate = "1405/01/01", PunchTime = "16:00", Kind = "خروج" });
        await db.SaveChangesAsync();
        await HrmAttendanceEngine.RebuildRangeAndMonthsAsync(db, " ۱۴۰۵/۰۱/۰۱ ", "۱۴۰۵/۰۱/۰۲");
        var originalIds = await db.HrmAttDailies.OrderBy(d => d.Id).Select(d => d.Id).ToListAsync();
        await HrmAttendanceEngine.RebuildDayAndMonthAsync(db, "۱۴۰۵/۰۱/۰۱");
        await HrmAttendanceEngine.RebuildRangeAndMonthsAsync(db, "1405/01/01", "1405/01/02");
        Assert.Equal(originalIds, await db.HrmAttDailies.OrderBy(d => d.Id).Select(d => d.Id).ToListAsync());
        Assert.Equal(2, originalIds.Count);
        Assert.Equal(480, (await db.HrmAttDailies.SingleAsync(d => d.WorkDate == "1405/01/01")).WorkedMinutes);
        var month = await db.HrmAttMonthlies.SingleAsync();
        Assert.Equal(1, month.PresentDays); Assert.Equal(1, month.AbsentDays);
        Assert.Empty(await db.HrmEmpEmployments.ToListAsync());
    }

    [Fact]
    public async Task BiometricAutoRebuild_RequiresSharedCalendar_NotAnEmploymentOrBranch()
    {
        using var fx = new SqliteHrmFixture(); await using var db = fx.CreateHrmContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        db.HrmEmpPersons.Add(new HrmEmpPerson { Id = 1, PersonnelCode = "123", IsActive = true });
        await db.SaveChangesAsync();
        const string input = "123,1405/07/01,08:00,ورود\n123,1405/07/01,16:00,خروج";
        var preview = await HrBiometricSyncService.PreviewAsync(db, input, "test", "csv");
        Assert.Equal(2, preview.ReadyCount); Assert.Empty(await db.HrmAttPunches.ToListAsync());
        var rejected = await HrBiometricSyncService.CommitAsync(db, input, "test", "csv", autoRebuild: true);
        Assert.Equal(0, rejected.InsertedCount); Assert.NotEmpty(rejected.Problems!);
        Assert.Empty(await db.HrmAttPunches.ToListAsync()); Assert.Empty(await db.HrmAttDailies.ToListAsync());
        for (byte day = 1; day <= 30; day++)
            db.HrmBaseCalendarDays.Add(new HrmBaseCalendarDay { Year = 1405, MonthNo = 7, DayNo = day, IsWorkday = true });
        await db.SaveChangesAsync();
        var accepted = await HrBiometricSyncService.CommitAsync(db, input, "test", "csv", autoRebuild: true);
        Assert.Equal(2, accepted.InsertedCount); Assert.Contains("1405/07", accepted.RebuiltPeriods);
        Assert.Equal(30, await db.HrmAttDailies.CountAsync());
        var month = await db.HrmAttMonthlies.SingleAsync();
        Assert.Equal(1, month.PresentDays); Assert.Equal(30, month.WorkDays); Assert.Equal(480, month.PayableMinutes);
        Assert.Equal(0, (await HrBiometricSyncService.CommitAsync(db, input, "test", "csv", autoRebuild: true)).InsertedCount);
        Assert.Equal(2, await db.HrmAttPunches.CountAsync());
        Assert.Empty(await db.HrmEmpEmployments.ToListAsync()); Assert.Empty(await db.HrmBranchCalendarRules.ToListAsync());
    }

    [Fact]
    public async Task ExplicitDemoSeed_PreparesSharedCalendar_ButPreservesManualDaysAndOldBranchRules()
    {
        using var fx = new SqliteHrmFixture(); await using var db = fx.CreateHrmContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        db.HrmBaseCompanies.Add(new HrmBaseCompany { Id = 1, Code = "TEST", Name = "Test" });
        db.HrmBaseBranches.AddRange(
            new HrmBaseBranch { Id = 1, CompanyId = 1, Code = "A", Name = "A" },
            new HrmBaseBranch { Id = 2, CompanyId = 1, Code = "B", Name = "B" });
        db.HrmBranchCalendarRules.Add(new HrmBranchCalendarRule { BranchId = 1, Year = 1405, WorkingDaysMask = 1, DayStart = "01:00", DayEnd = "02:00" });
        db.HrmEmpPersons.Add(new HrmEmpPerson { Id = 1, PersonnelCode = "DEMO", IsActive = true });
        db.HrmBaseCalendarDays.Add(new HrmBaseCalendarDay { Year = 1405, MonthNo = 9, DayNo = 1, IsManual = true, IsHoliday = true, IsWorkday = false, Note = "keep" });
        await db.SaveChangesAsync();
        await HrAttendanceSeeder.SeedAsync(db);
        Assert.Equal(HrCalendarEngine.DaysInYear(1405), await db.HrmBaseCalendarDays.CountAsync());
        var manual = await db.HrmBaseCalendarDays.SingleAsync(d => d.Year == 1405 && d.MonthNo == 9 && d.DayNo == 1);
        Assert.True(manual.IsManual && manual.IsHoliday && !manual.IsWorkday); Assert.Equal("keep", manual.Note);
        var oldRule = await db.HrmBranchCalendarRules.SingleAsync();
        Assert.Equal(1, oldRule.BranchId); Assert.Equal(1, oldRule.WorkingDaysMask); Assert.Equal("01:00", oldRule.DayStart);
        Assert.Equal(30, await db.HrmAttDailies.CountAsync()); Assert.Single(await db.HrmAttMonthlies.ToListAsync());
        Assert.NotEmpty(await db.HrmAttPunches.ToListAsync()); Assert.Empty(await db.HrmEmpEmployments.ToListAsync());
    }
}
