using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrmDataTests;

/// <summary>
/// موتور واقعی حقوق روی دیتابیس SQLite: ردیف خودکار «پایهٔ سنوات» و ردیف دستی قدیمی SENIOR
/// جدا از هم هستند و مبلغ دستی دوباره‌شماری نمی‌شود.
/// </summary>
public class PayrollSeniorityTests
{
    private const short Year = 1405;
    private const byte Month = 2;                 // اردیبهشت ۱۴۰۵: ۳۱ روز
    private const decimal Rate = 73_000_000m;     // نرخ سالانهٔ سنوات (ریال)
    private const decimal Manual = 5_000_000m;    // مبلغ دستی قدیمی با کد SENIOR

    private static async Task SeedPayrollAsync(HrmDbContext db, string? hireDate, decimal rate,
        int workDays, decimal? manualSenior)
    {
        db.HrmPaySettings.Add(new HrmPaySetting
        {
            Year = Year, MinWage = 100_000_000m, InsuranceEmployeeRate = 0.07m,
            InsuranceEmployerRate = 0.23m, InsuranceCeiling = 0m, TaxExemption = 100_000_000m,
            StandardHoursPerMonth = 220, OvertimeFactor = 1.4m,
            HousingAllowance = 9_000_000m, FoodAllowance = 14_000_000m,
            MarriageAllowance = 0m, ChildAllowance = 0m,
            SeniorityAnnualRate = rate, IsActive = true
        });
        // تقویم مستقل شعبه صریحاً تنظیم می‌شود تا محاسبهٔ حقوق fail-closed باشد (الزام سال ۱۴۰۵).
        db.HrmBaseCompanies.Add(new HrmBaseCompany { Id = 1, Name = "شرکت آزمون", Code = "T" });
        db.HrmBaseBranches.Add(new HrmBaseBranch { Id = 1, CompanyId = 1, Name = "شعبه آزمون", Code = "B1" });
        db.HrmBranchCalendarRules.Add(new HrmBranchCalendarRule
        {
            BranchId = 1, Year = Year, WorkingDaysMask = 127, DayStart = "08:00", DayEnd = "17:00"
        });
        var person = new HrmEmpPerson
        {
            PersonnelCode = "T-1", FirstName = "آزمون", LastName = "سنوات",
            NationalId = "0012345678", IsActive = true, CreatedAt = DateTime.UtcNow
        };
        db.HrmEmpPersons.Add(person);
        await db.SaveChangesAsync();

        db.HrmEmpEmployments.Add(new HrmEmpEmployment
        {
            PersonId = person.Id, CompanyId = 1, BranchId = 1, HireDate = hireDate,
            Status = "فعال", BaseSalary = 100_000_000m
        });
        db.HrmAttMonthlies.Add(new HrmAttMonthly
        {
            PersonId = person.Id, Year = Year, MonthNo = Month,
            WorkDays = workDays, PresentDays = workDays, AbsentDays = 0, LeaveDays = 0,
            OvertimeMinutes = 0, CalcAt = DateTime.UtcNow, Status = "محاسبه‌شده"
        });
        if (manualSenior.HasValue)
            db.HrmPayEmployeeComponents.Add(new HrmPayEmployeeComponent
            {
                PersonId = person.Id, ComponentCode = "SENIOR",
                Amount = manualSenior, FromDate = "1405/01/01"
            });
        await db.SaveChangesAsync();
    }

    private static async Task<List<HrmPayPayslipLine>> LinesAsync(HrmDbContext db)
        => await db.HrmPayPayslipLines.AsNoTracking().ToListAsync();

    [Fact]
    public async Task FullMonth_ManualSeniorAndAutoBase_AreSeparateLines_AndRerunDoesNotDuplicate()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await SeedPayrollAsync(db, hireDate: "1400/01/01", rate: Rate, workDays: 31, manualSenior: Manual);

        var result = await HrPayrollEngine.CalculateAsync(db, Year, Month);
        Assert.Equal(1, result.Payslips);

        var lines = await LinesAsync(db);
        var auto = Assert.Single(lines.Where(l => l.ComponentCode == "SENIOR-BASE"));
        Assert.Equal("پایهٔ سنوات", auto.Title);
        Assert.Equal(6_200_000m, auto.Amount);                 // ۷۳٬۰۰۰٬۰۰۰ × ۳۱ ÷ ۳۶۵
        Assert.Contains("31 روز خدمت در ماه", auto.Basis);

        var manual = Assert.Single(lines.Where(l => l.ComponentCode == "SENIOR"));
        Assert.Equal("پایهٔ ارشدیت (دستی)", manual.Title);
        Assert.Equal(Manual, manual.Amount);

        // جمع ردیف‌های مزایا دقیقاً برابر ناخالص فیش است: مبلغ دستی نه حذف شده و نه دوباره شمرده شده
        var slip = await db.HrmPayPayslips.AsNoTracking().SingleAsync();
        Assert.Equal(slip.GrossAmount, lines.Where(l => l.Kind == "مزایا").Sum(l => l.Amount));

        // اجرای دوبارهٔ محاسبه نباید ردیف تکراری بسازد
        await HrPayrollEngine.CalculateAsync(db, Year, Month);
        var again = await LinesAsync(db);
        Assert.Single(again.Where(l => l.ComponentCode == "SENIOR-BASE"));
        Assert.Single(again.Where(l => l.ComponentCode == "SENIOR"));
    }

    [Fact]
    public async Task MidMonthHire_IsProportionalToRemainingDays_AndPreviousMonthsAreNotRecounted()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        // استخدام ۱۶ اردیبهشت: ۱۶ روز خدمت در ماه (۱۶ تا ۳۱، با احتساب هر دو سر)
        await SeedPayrollAsync(db, hireDate: "1405/02/16", rate: Rate, workDays: 31, manualSenior: null);

        await HrPayrollEngine.CalculateAsync(db, Year, Month);

        var lines = await LinesAsync(db);
        var auto = Assert.Single(lines.Where(l => l.ComponentCode == "SENIOR-BASE"));
        Assert.Equal(3_200_000m, auto.Amount);                 // ۷۳٬۰۰۰٬۰۰۰ × ۱۶ ÷ ۳۶۵
        Assert.Empty(lines.Where(l => l.ComponentCode == "SENIOR"));
    }

    [Fact]
    public async Task MissingHireDate_FallsBackToStoredMonthlyWorkDays()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await SeedPayrollAsync(db, hireDate: null, rate: Rate, workDays: 20, manualSenior: Manual);

        await HrPayrollEngine.CalculateAsync(db, Year, Month);

        var lines = await LinesAsync(db);
        var auto = Assert.Single(lines.Where(l => l.ComponentCode == "SENIOR-BASE"));
        Assert.Equal(4_000_000m, auto.Amount);                 // ۷۳٬۰۰۰٬۰۰۰ × ۲۰ ÷ ۳۶۵
        Assert.Contains("20 روز خدمت در ماه", auto.Basis);
        Assert.Equal(Manual, Assert.Single(lines.Where(l => l.ComponentCode == "SENIOR")).Amount);
    }

    [Fact]
    public async Task ZeroRate_NoAutoLine_AndManualSeniorIsKept()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await SeedPayrollAsync(db, hireDate: "1400/01/01", rate: 0m, workDays: 31, manualSenior: Manual);

        await HrPayrollEngine.CalculateAsync(db, Year, Month);

        var lines = await LinesAsync(db);
        Assert.Empty(lines.Where(l => l.ComponentCode == "SENIOR-BASE"));
        Assert.Equal(Manual, Assert.Single(lines.Where(l => l.ComponentCode == "SENIOR")).Amount);
    }
}
