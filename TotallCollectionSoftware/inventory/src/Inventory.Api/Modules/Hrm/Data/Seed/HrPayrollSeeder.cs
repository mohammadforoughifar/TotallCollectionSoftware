using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// بذر فاز ۴ — پارامترهای سال ۱۴۰۵، پله‌های مالیات، فرهنگ اجزای حقوق، تخصیص ارشدیت،
/// وام‌ها، تعدیلات و دورهٔ آبان/آذر. سپس موتور حقوق، فیش‌های آذر را از کارکرد فاز ۳ می‌سازد.
/// </summary>
public static class HrPayrollSeeder
{
    private const short Year = 1405;
    private const byte Month = 9;

    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (await db.HrmPaySettings.AnyAsync(ct)) return;
        if (!await db.HrmEmpPersons.AnyAsync(ct)) return;
        if (!await db.HrmAttMonthlies.AnyAsync(ct)) return;          // فاز ۳ هنوز محاسبه نشده

        await SeedSettingAsync(db, ct);
        await SeedBracketsAsync(db, ct);
        await SeedComponentsAsync(db, ct);
        await SeedEmployeeComponentsAsync(db, ct);
        await SeedLoansAsync(db, ct);
        await SeedAdjustmentsAsync(db, ct);
        await SeedPeriodsAsync(db, ct);

        await Inventory.Api.Modules.Hrm.Services.HrPayrollEngine.CalculateAsync(db, Year, Month, ct);
    }

    private static async Task SeedSettingAsync(HrmDbContext db, CancellationToken ct)
    {
        db.HrmPaySettings.Add(new HrmPaySetting
        {
            Year = Year, MinWage = 100_000_000m,
            InsuranceEmployeeRate = 0.07m, InsuranceEmployerRate = 0.23m,
            InsuranceCeiling = 700_000_000m, TaxExemption = 24_000_000m,
            StandardHoursPerMonth = 220, OvertimeFactor = 1.4m,
            HousingAllowance = 9_000_000m, FoodAllowance = 14_000_000m,
            MarriageAllowance = 5_000_000m, ChildAllowance = 3_000_000m, IsActive = true
        });
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedBracketsAsync(HrmDbContext db, CancellationToken ct)
    {
        var rows = new (byte Order, decimal From, decimal? To, decimal Rate)[]
        {
            (1, 0m, 24_000_000m, 0m),
            (2, 24_000_000m, 30_000_000m, 0.10m),
            (3, 30_000_000m, 40_000_000m, 0.15m),
            (4, 40_000_000m, 50_000_000m, 0.20m),
            (5, 50_000_000m, null, 0.30m),
        };
        foreach (var r in rows)
            db.HrmPayTaxBrackets.Add(new HrmPayTaxBracket
            {
                Year = Year, OrderNo = r.Order, FromAmount = r.From, ToAmount = r.To, Rate = r.Rate
            });
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedComponentsAsync(HrmDbContext db, CancellationToken ct)
    {
        db.HrmPayComponents.AddRange(
            new HrmPayComponent { Code = "BASIC", Title = "حقوق پایه", Kind = "مزایا", Nature = "ثابت",
                Basis = "حقوق پایه", SortNo = 10, IsInsurable = true, IsTaxable = true, IsActive = true },
            new HrmPayComponent { Code = "HOUSING", Title = "حق مسکن", Kind = "مزایا", Nature = "ثابت",
                Basis = "پارامتر سال", Amount = 9_000_000m, SortNo = 20, IsInsurable = false, IsTaxable = true, IsActive = true },
            new HrmPayComponent { Code = "FOOD", Title = "کمک‌هزینهٔ غذا", Kind = "مزایا", Nature = "ثابت",
                Basis = "پارامتر سال", Amount = 14_000_000m, SortNo = 30, IsInsurable = false, IsTaxable = true, IsActive = true },
            new HrmPayComponent { Code = "SENIOR", Title = "پایهٔ ارشدیت", Kind = "مزایا", Nature = "متغیر",
                Basis = "تخصیص فردی", SortNo = 40, IsInsurable = true, IsTaxable = true, IsActive = true },
            new HrmPayComponent { Code = "CHILD", Title = "حق اولاد", Kind = "مزایا", Nature = "محاسباتی",
                Basis = "تعداد تکفل", Amount = 3_000_000m, SortNo = 50, IsInsurable = false, IsTaxable = true, IsActive = true },
            new HrmPayComponent { Code = "OT", Title = "اضافه‌کاری", Kind = "مزایا", Nature = "محاسباتی",
                Basis = "کارکرد فاز ۳", Percent = 1.4m, SortNo = 60, IsInsurable = true, IsTaxable = true, IsActive = true },
            new HrmPayComponent { Code = "BONUS", Title = "پاداش/کارانه", Kind = "مزایا", Nature = "دستی",
                Basis = "تعدیل دوره", SortNo = 70, IsInsurable = false, IsTaxable = true, IsActive = true },
            new HrmPayComponent { Code = "INSURANCE", Title = "بیمهٔ تأمین اجتماعی", Kind = "کسور", Nature = "محاسباتی",
                Basis = "مشمول بیمه", Percent = 7m, SortNo = 110, IsInsurable = false, IsTaxable = false, IsActive = true },
            new HrmPayComponent { Code = "TAXO", Title = "مالیات بر درآمد", Kind = "کسور", Nature = "محاسباتی",
                Basis = "پله‌های مالیات", SortNo = 120, IsInsurable = false, IsTaxable = false, IsActive = true },
            new HrmPayComponent { Code = "ABSENCE", Title = "کسر غیبت", Kind = "کسور", Nature = "محاسباتی",
                Basis = "روز غیبت فاز ۳", SortNo = 130, IsInsurable = false, IsTaxable = false, IsActive = true },
            new HrmPayComponent { Code = "LOAN", Title = "قسط وام", Kind = "کسور", Nature = "متغیر",
                Basis = "قرارداد وام", SortNo = 150, IsInsurable = false, IsTaxable = false, IsActive = true },
            new HrmPayComponent { Code = "PENALTY", Title = "جریمه/کسور دستی", Kind = "کسور", Nature = "دستی",
                Basis = "تعدیل دوره", SortNo = 140, IsInsurable = false, IsTaxable = false, IsActive = true });
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedEmployeeComponentsAsync(HrmDbContext db, CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        var i = 0;
        foreach (var pid in persons)
        {
            // ارشدیت: ۲ تا ۶ میلیون تومان بر اساس سابقه (به‌صورت تخصیص فردی)
            db.HrmPayEmployeeComponents.Add(new HrmPayEmployeeComponent
            {
                PersonId = pid, ComponentCode = "SENIOR",
                Amount = 2_000_000m + (i % 5) * 1_000_000m,
                FromDate = "1405/01/01", Note = "پایهٔ ارشدیت طبق سابقه"
            });
            i++;
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedLoansAsync(HrmDbContext db, CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.OrderBy(x => x.Id).Select(x => x.Id).Take(8).ToListAsync(ct);
        var titles = new[] { "وام ضروری", "مساعدهٔ مسکن", "وام ازدواج", "وام تعمیرات" };
        for (var i = 0; i < persons.Count; i++)
        {
            var principal = 200_000_000m + i * 50_000_000m;
            var count = 10 + i;
            var installment = Math.Round(principal / count / 1_000_000m) * 1_000_000m;
            db.HrmPayLoans.Add(new HrmPayLoan
            {
                PersonId = persons[i], Title = titles[i % titles.Length], Principal = principal,
                InstallmentCount = count, InstallmentAmount = installment, PaidCount = i % 3,
                Remaining = principal - installment * (i % 3),
                StartDate = $"{Year}/0{1 + i % 6}/10", Status = "جاری", ApprovedBy = "علی اکبری"
            });
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedAdjustmentsAsync(HrmDbContext db, CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        for (var i = 0; i < 12; i++)
        {
            var bonus = i % 3 != 2;
            db.HrmPayAdjustments.Add(new HrmPayAdjustment
            {
                PersonId = persons[(i * 2 + 1) % persons.Count], Year = Year, MonthNo = Month,
                ComponentCode = bonus ? "BONUS" : "PENALTY", Kind = bonus ? "مزایا" : "کسور",
                Amount = bonus ? 5_000_000m + (i % 4) * 2_500_000m : 1_000_000m + (i % 3) * 500_000m,
                Reason = bonus ? "کارانهٔ عملکرد ماه" : "تأخیر مکرر طبق آیین‌نامه",
                Status = i % 4 == 3 ? "در انتظار" : "تأیید", CreatedAt = DateTime.UtcNow.AddDays(-10 + i)
            });
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedPeriodsAsync(HrmDbContext db, CancellationToken ct)
    {
        if (!await db.HrmPayPeriods.AnyAsync(x => x.Year == Year && x.MonthNo == 8, ct))
            db.HrmPayPeriods.Add(new HrmPayPeriod
            {
                Year = Year, MonthNo = 8, Title = "حقوق آبان 1405",
                StartDate = "1405/08/01", EndDate = "1405/08/30", Status = "پیش‌نویس"
            });
        await db.SaveChangesAsync(ct);
    }
}
