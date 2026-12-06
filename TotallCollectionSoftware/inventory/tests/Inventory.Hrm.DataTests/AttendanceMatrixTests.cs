using System.Text.Json;
using Inventory.Api.Modules.Hrm.Controllers;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Data.Seed;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Client.Pages;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrmDataTests;

/// <summary>
/// نقشهٔ حرارتی ماه (GET /api/hrm/HrAttendance/matrix) روی دیتابیس SQLite واقعی با دادهٔ سیدر.
/// هدف: جدول «پرسنل × روز» واقعاً پر شود، پاسخ سرور با DTO کلاینت خوانده شود، و یک تاریخ بدفرمت
/// کل نقشه را از کار نیندازد.
/// </summary>
public class AttendanceMatrixTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static async Task<(SqliteHrmFixture Fx, HrmDbContext Db, HrAttendanceController Ctl)> SeededAsync()
    {
        var fx = new SqliteHrmFixture();
        var db = fx.CreateHrmContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await HrBaseSeeder.SeedAsync(db);
        await HrPersonnelSeeder.SeedAsync(db);
        await HrAttendanceSeeder.SeedAsync(db);
        return (fx, db, new HrAttendanceController(db, fx.CreateAppContext()));
    }

    /// <summary>JSON واقعی همان چیزی است که سرور برمی‌گرداند (از جمله ارزیابی تنبلِ سلول‌ها).</summary>
    private static string Json(IActionResult res)
    {
        var ok = Assert.IsType<OkObjectResult>(res);
        return JsonSerializer.Serialize(ok.Value, Web);
    }

    [Fact]
    public async Task SeededMonth_Returns_Days_And_Persons()
    {
        var (fx, db, ctl) = await SeededAsync();
        using (fx)
        await using (db)
        {
            var matrix = JsonSerializer.Deserialize<MatrixDto>(Json(await ctl.Matrix(1405, 9, null, default)), Web)!;

            Assert.Equal(1405, matrix.Year);
            Assert.Equal(9, matrix.Month);
            Assert.Equal(30, matrix.Days.Count);                 // آذر ۳۰ روز دارد
            Assert.NotEmpty(matrix.Persons);                     // قبلاً به‌خاطر خطای تبدیل JSON خالی می‌شد
            Assert.All(matrix.Days, d => Assert.InRange(d.WeekDay, (byte)0, (byte)6));
            Assert.All(matrix.Persons, p => Assert.Equal(30, p.Cells.Count));
            Assert.All(matrix.Persons, p => Assert.All(p.Cells, c => Assert.InRange(c.Day, 1, 30)));
            Assert.Equal(matrix.Persons.Sum(p => p.Present), matrix.Totals.Present);
            Assert.True(matrix.Totals.Present > 0);
        }
    }

    [Fact]
    public async Task Month_Without_Attendance_Returns_Calendar_Days_Only()
    {
        var (fx, db, ctl) = await SeededAsync();
        using (fx)
        await using (db)
        {
            var matrix = JsonSerializer.Deserialize<MatrixDto>(Json(await ctl.Matrix(1405, 8, null, default)), Web)!;

            Assert.Equal(30, matrix.Days.Count);     // تقویم ۱۴۰۵ برای همهٔ ماه‌ها روز دارد
            Assert.Empty(matrix.Persons);            // ولی کارکردی برای آبان ثبت نشده است
            Assert.Equal(0, matrix.Totals.Present);
        }
    }

    [Fact]
    public async Task Year_Without_Calendar_Returns_Empty_Days()
    {
        var (fx, db, ctl) = await SeededAsync();
        using (fx)
        await using (db)
        {
            var matrix = JsonSerializer.Deserialize<MatrixDto>(Json(await ctl.Matrix(1404, 9, null, default)), Web)!;

            Assert.Empty(matrix.Days);
            Assert.Empty(matrix.Persons);
        }
    }

    [Fact]
    public async Task NonPadded_WorkDate_Is_Read_As_Its_Day()
    {
        var (fx, db, ctl) = await SeededAsync();
        using (fx)
        await using (db)
        {
            var before = JsonSerializer.Deserialize<MatrixDto>(Json(await ctl.Matrix(1405, 9, null, default)), Web)!;

            // روز بدون صفر ابتدایی: «1405/09/5» — قبلاً باعث ArgumentOutOfRangeException و خطای ۵۰۰ می‌شد.
            var any = await db.HrmAttDailies.AsNoTracking().FirstAsync();
            db.HrmAttDailies.Add(new HrmAttDaily
            {
                PersonId = any.PersonId,
                WorkDate = "1405/09/5",
                Status = "حاضر",
                WorkedMinutes = 480,
                LateMinutes = 0,
                OvertimeMinutes = 0
            });
            await db.SaveChangesAsync();

            var after = JsonSerializer.Deserialize<MatrixDto>(Json(await ctl.Matrix(1405, 9, null, default)), Web)!;

            Assert.Equal(before.Days.Count, after.Days.Count);
            Assert.Equal(before.Persons.Count, after.Persons.Count);
            Assert.Equal(before.Totals.Present + 1, after.Totals.Present);          // در روز ۵ شمرده شد
            Assert.All(after.Persons, p => Assert.All(p.Cells, c => Assert.InRange(c.Day, 1, 30)));
        }
    }

    [Fact]
    public async Task Unparsable_WorkDate_Is_Ignored_Instead_Of_Failing_The_Whole_Matrix()
    {
        var (fx, db, ctl) = await SeededAsync();
        using (fx)
        await using (db)
        {
            var before = JsonSerializer.Deserialize<MatrixDto>(Json(await ctl.Matrix(1405, 9, null, default)), Web)!;

            var any = await db.HrmAttDailies.AsNoTracking().FirstAsync();
            foreach (var bad in new[] { "1405/09/xx", "1405/09/45", "1405/09/" })
            {
                db.HrmAttDailies.Add(new HrmAttDaily
                {
                    PersonId = any.PersonId,
                    WorkDate = bad,
                    Status = "حاضر",
                    WorkedMinutes = 480,
                    LateMinutes = 0,
                    OvertimeMinutes = 0
                });
            }
            await db.SaveChangesAsync();

            var after = JsonSerializer.Deserialize<MatrixDto>(Json(await ctl.Matrix(1405, 9, null, default)), Web)!;

            Assert.Equal(before.Days.Count, after.Days.Count);
            Assert.Equal(before.Persons.Count, after.Persons.Count);
            Assert.Equal(before.Totals.Present, after.Totals.Present);   // ردیف‌های نامعتبر در هیچ شمارشی نیامده‌اند
            Assert.All(after.Persons, p => Assert.All(p.Cells, c => Assert.InRange(c.Day, 1, 30)));
        }
    }

    [Fact]
    public async Task Unit_Filter_Limits_Persons_To_That_Unit()
    {
        var (fx, db, ctl) = await SeededAsync();
        using (fx)
        await using (db)
        {
            var all = JsonSerializer.Deserialize<MatrixDto>(Json(await ctl.Matrix(1405, 9, null, default)), Web)!;
            var unit = all.Persons.Select(p => p.Unit).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u));
            Assert.False(string.IsNullOrWhiteSpace(unit));

            // شناسهٔ واحد از روی دادهٔ واقعی: اولین پرسنلِ همان واحد
            var unitId = await db.HrmEmpEmployments.AsNoTracking()
                .Where(e => e.OrgUnitId != null)
                .Join(db.HrmBaseOrgUnits.AsNoTracking(), e => e.OrgUnitId, u => u.Id, (e, u) => new { e.OrgUnitId, u.Name })
                .Where(x => x.Name == unit)
                .Select(x => x.OrgUnitId)
                .FirstAsync();

            var filtered = JsonSerializer.Deserialize<MatrixDto>(Json(await ctl.Matrix(1405, 9, unitId, default)), Web)!;

            Assert.NotEmpty(filtered.Persons);
            Assert.True(filtered.Persons.Count < all.Persons.Count);
            Assert.All(filtered.Persons, p => Assert.Equal(unit, p.Unit));
        }
    }
}
