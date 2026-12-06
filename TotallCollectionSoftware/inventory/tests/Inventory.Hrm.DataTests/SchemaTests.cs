using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrmDataTests;

/// <summary>
/// اسکیما روی دیتابیس واقعی SQLite: دیتابیس تازه، دیتابیس موجودِ نسخهٔ قبلی، و اجرای دوباره.
/// ترتیب اجرا همان ترتیب واقعی راه‌اندازی ماژول است (EnsureSqliteHrmTablesAsync سپس EnsureModelColumnsAsync).
/// </summary>
public class SchemaTests
{
    [Fact]
    public async Task FreshDatabase_HasAllFiveColumns_AndRepairAddsNothing()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();

        var repair = await SqliteHrmFixture.EnsureHrmSchemaAsync(db);

        Assert.Equal(0, repair.Failed);
        Assert.Empty(repair.Problems);
        // روی دیتابیس تازه، اسکریپت ساخت همهٔ ستون‌های مدل را می‌سازد؛ ترمیم نباید کاری داشته باشد
        Assert.Equal(0, repair.Added);

        foreach (var (entity, column) in SqliteHrmFixture.NewColumns)
        {
            var table = SqliteHrmFixture.TableOf(db, entity);
            Assert.Contains(column, await SqliteHrmFixture.ColumnsAsync(db, table));
        }
    }

    [Fact]
    public async Task Rerun_IsIdempotent_AndKeepsData()
    {
        using var fx = new SqliteHrmFixture();
        await using (var db = fx.CreateHrmContext())
        {
            await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
            db.HrmEmpContracts.Add(new HrmEmpContract
            {
                PersonId = 1, ContractNo = "CT-1405-001", StartDate = "1405/01/01",
                MonthlyGross = 90_000_000m,
                GuaranteeTerms = "سفته ۵۰۰ میلیون ریالی",
                OccupationalHealthTerms = "معاینهٔ ادواری سالانه"
            });
            await db.SaveChangesAsync();
        }

        // اجرای دوبارهٔ راه‌اندازی روی همان فایل (مثلاً ری‌استارت سرویس) نباید خطای «ستون از قبل موجود است» بدهد
        for (var run = 0; run < 2; run++)
        {
            await using var db = fx.CreateHrmContext();
            var repair = await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
            Assert.Equal(0, repair.Added);
            Assert.Equal(0, repair.Failed);

            var contract = await db.HrmEmpContracts.AsNoTracking().SingleAsync();
            Assert.Equal("CT-1405-001", contract.ContractNo);
            Assert.Equal("سفته ۵۰۰ میلیون ریالی", contract.GuaranteeTerms);
            Assert.Equal("معاینهٔ ادواری سالانه", contract.OccupationalHealthTerms);
        }
    }

    [Fact]
    public async Task ExistingDatabase_MissingNewColumns_IsUpgraded_WithoutLosingOldRows()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);

        // داده‌های «نسخهٔ قبلی» (بدون هیچ‌کدام از پنج فیلد تازه)
        db.HrmPaySettings.Add(new HrmPaySetting
        {
            Year = 1404, MinWage = 76_000_000m, InsuranceEmployeeRate = 0.07m,
            InsuranceEmployerRate = 0.23m, StandardHoursPerMonth = 220, OvertimeFactor = 1.4m,
            HousingAllowance = 9_000_000m, FoodAllowance = 14_000_000m, IsActive = true
        });
        db.HrmEmpContracts.Add(new HrmEmpContract
        {
            PersonId = 1, ContractNo = "CT-OLD-1", StartDate = "1404/01/01", EndDate = "1404/12/29",
            MonthlyGross = 80_000_000m, TermsNote = "یادداشت مشترک قدیمی"
        });
        db.HrmEmpMedicalExams.Add(new HrmEmpMedicalExam
        {
            PersonId = 1, ExamType = "بدو استخدام", ExamDate = "1404/03/15", CenterName = "مرکز طب کار قدیم"
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // شبیه‌سازی دیتابیس نصب‌شدهٔ قدیمی: حذف پنج ستون تازه از جدول‌های موجود
        foreach (var (entity, column) in SqliteHrmFixture.NewColumns)
            await db.Database.ExecuteSqlRawAsync(
                $"ALTER TABLE \"{SqliteHrmFixture.TableOf(db, entity)}\" DROP COLUMN \"{column}\"");
        foreach (var (entity, column) in SqliteHrmFixture.NewColumns)
            Assert.DoesNotContain(column, await SqliteHrmFixture.ColumnsAsync(db, SqliteHrmFixture.TableOf(db, entity)));

        // راه‌اندازی نسخهٔ جدید روی همان دیتابیس موجود
        var repair = await SqliteHrmFixture.EnsureHrmSchemaAsync(db);

        Assert.Equal(0, repair.Failed);
        Assert.Empty(repair.Problems);
        foreach (var (entity, column) in SqliteHrmFixture.NewColumns)
        {
            var table = SqliteHrmFixture.TableOf(db, entity);
            Assert.True(repair.AddedColumns.Any(c => c.StartsWith($"{table}.{column} ", StringComparison.OrdinalIgnoreCase)),
                $"ستون {table}.{column} باید توسط ترمیم اضافه می‌شد؛ اضافه‌شده‌ها: {string.Join(" | ", repair.AddedColumns)}");
            Assert.Contains(column, await SqliteHrmFixture.ColumnsAsync(db, table));
        }

        // ردیف‌های قدیمی سالم مانده‌اند و EF می‌تواند آن‌ها را بخواند (قبلاً با «no such column» می‌شکست)
        db.ChangeTracker.Clear();
        var setting = await db.HrmPaySettings.AsNoTracking().SingleAsync();
        Assert.Equal(1404, setting.Year);
        Assert.Equal(76_000_000m, setting.MinWage);
        Assert.Equal(0m, setting.SeniorityAnnualRate);      // NOT NULL با پیش‌فرض صفر

        var contract = await db.HrmEmpContracts.AsNoTracking().SingleAsync();
        Assert.Equal("CT-OLD-1", contract.ContractNo);
        Assert.Equal("یادداشت مشترک قدیمی", contract.TermsNote);
        Assert.Null(contract.GuaranteeTerms);               // nullable: رکورد قدیمی دست‌نخورده
        Assert.Null(contract.OccupationalHealthTerms);

        var exam = await db.HrmEmpMedicalExams.AsNoTracking().SingleAsync();
        Assert.Equal("مرکز طب کار قدیم", exam.CenterName);
        Assert.Null(exam.TestsPerformed);
        Assert.Null(exam.ReferralTo);

        // اجرای دوباره پس از ارتقا دیگر چیزی اضافه نمی‌کند
        var again = await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        Assert.Equal(0, again.Added);
        Assert.Equal(0, again.Failed);
    }
}
