using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrmDataTests;

/// <summary>
/// ذخیره و خواندن واقعی فیلدهای قرارداد و طب کار روی دیتابیس (نه فقط در حافظهٔ EF):
/// هر خواندن با یک DbContext تازه انجام می‌شود.
/// </summary>
public class PersistenceTests
{
    [Fact]
    public async Task ContractFields_RoundTrip_AndOldNullRecordsStayNull()
    {
        using var fx = new SqliteHrmFixture();
        int withTermsId, withoutTermsId;

        await using (var db = fx.CreateHrmContext())
        {
            await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
            var withTerms = new HrmEmpContract
            {
                PersonId = 1, ContractNo = "CT-1", StartDate = "1405/01/01", MonthlyGross = 90_000_000m,
                GuaranteeTerms = "سفته ۵۰۰ میلیون ریالی + ضامن",
                OccupationalHealthTerms = "معاینهٔ بدو استخدام و ادواری سالانه"
            };
            var withoutTerms = new HrmEmpContract
            {
                PersonId = 2, ContractNo = "CT-2", StartDate = "1405/01/01", MonthlyGross = 70_000_000m,
                TermsNote = "شروط عمومی"
            };
            db.HrmEmpContracts.AddRange(withTerms, withoutTerms);
            await db.SaveChangesAsync();
            withTermsId = withTerms.Id;
            withoutTermsId = withoutTerms.Id;
        }

        await using (var db = fx.CreateHrmContext())
        {
            var a = await db.HrmEmpContracts.AsNoTracking().SingleAsync(c => c.Id == withTermsId);
            Assert.Equal("سفته ۵۰۰ میلیون ریالی + ضامن", a.GuaranteeTerms);
            Assert.Equal("معاینهٔ بدو استخدام و ادواری سالانه", a.OccupationalHealthTerms);

            var b = await db.HrmEmpContracts.AsNoTracking().SingleAsync(c => c.Id == withoutTermsId);
            Assert.Null(b.GuaranteeTerms);
            Assert.Null(b.OccupationalHealthTerms);
            Assert.Equal("شروط عمومی", b.TermsNote);
        }

        // ویرایش: تغییر مقدار و پاک‌کردن با null
        await using (var db = fx.CreateHrmContext())
        {
            var a = await db.HrmEmpContracts.SingleAsync(c => c.Id == withTermsId);
            a.GuaranteeTerms = "چک صیادی";
            a.OccupationalHealthTerms = null;
            await db.SaveChangesAsync();
        }
        await using (var db = fx.CreateHrmContext())
        {
            var a = await db.HrmEmpContracts.AsNoTracking().SingleAsync(c => c.Id == withTermsId);
            Assert.Equal("چک صیادی", a.GuaranteeTerms);
            Assert.Null(a.OccupationalHealthTerms);
        }
    }

    [Fact]
    public async Task MedicalExamFields_RoundTrip_AndOldNullRecordsStayNull()
    {
        using var fx = new SqliteHrmFixture();
        int withFieldsId, oldRecordId;

        await using (var db = fx.CreateHrmContext())
        {
            await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
            var withFields = new HrmEmpMedicalExam
            {
                PersonId = 1, ExamType = "ادواری سالانه", ExamDate = "1405/02/10",
                CenterName = "مرکز طب کار", DoctorName = "دکتر آزمون", Result = "بلامانع",
                TestsPerformed = "شنوایی‌سنجی، بینایی‌سنجی، اسپیرومتری",
                ReferralTo = "چشم‌پزشک"
            };
            var oldRecord = new HrmEmpMedicalExam
            {
                PersonId = 2, ExamType = "بدو استخدام", ExamDate = "1404/03/15",
                CenterName = "مرکز قدیم", Result = "بلامانع"
            };
            db.HrmEmpMedicalExams.AddRange(withFields, oldRecord);
            await db.SaveChangesAsync();
            withFieldsId = withFields.Id;
            oldRecordId = oldRecord.Id;
        }

        await using (var db = fx.CreateHrmContext())
        {
            var a = await db.HrmEmpMedicalExams.AsNoTracking().SingleAsync(x => x.Id == withFieldsId);
            Assert.Equal("شنوایی‌سنجی، بینایی‌سنجی، اسپیرومتری", a.TestsPerformed);
            Assert.Equal("چشم‌پزشک", a.ReferralTo);
            // اطلاعات قبلی معاینه حفظ شده است
            Assert.Equal("ادواری سالانه", a.ExamType);
            Assert.Equal("دکتر آزمون", a.DoctorName);
            Assert.Equal("بلامانع", a.Result);

            var b = await db.HrmEmpMedicalExams.AsNoTracking().SingleAsync(x => x.Id == oldRecordId);
            Assert.Null(b.TestsPerformed);
            Assert.Null(b.ReferralTo);
            Assert.Equal("مرکز قدیم", b.CenterName);
        }
    }

    [Fact]
    public async Task SeniorityRate_PersistsWithFourDecimalScale()
    {
        using var fx = new SqliteHrmFixture();
        int settingId;

        await using (var db = fx.CreateHrmContext())
        {
            await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
            var setting = new HrmPaySetting
            {
                Year = 1405, MinWage = 100_000_000m, InsuranceEmployeeRate = 0.07m,
                InsuranceEmployerRate = 0.23m, StandardHoursPerMonth = 220, OvertimeFactor = 1.4m,
                HousingAllowance = 9_000_000m, FoodAllowance = 14_000_000m, IsActive = true,
                SeniorityAnnualRate = 73_000_000.1234m
            };
            db.HrmPaySettings.Add(setting);
            await db.SaveChangesAsync();
            settingId = setting.Id;
        }

        await using (var db = fx.CreateHrmContext())
        {
            var setting = await db.HrmPaySettings.AsNoTracking().SingleAsync(x => x.Id == settingId);
            Assert.Equal(73_000_000.1234m, setting.SeniorityAnnualRate);
        }
    }
}
