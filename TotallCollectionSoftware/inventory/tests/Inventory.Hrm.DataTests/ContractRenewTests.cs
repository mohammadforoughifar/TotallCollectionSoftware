using System.Text.Json;
using Inventory.Api.Modules.Hrm.Controllers;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrmDataTests;

/// <summary>
/// تمدید تکی و گروهی قرارداد از مسیر خودِ کنترلر (با بررسی مجوز واقعی روی جداول RBAC).
/// قرارداد: null = انتقال از قرارداد قبلی، رشتهٔ خالی = پاک‌شدن.
/// </summary>
public class ContractRenewTests
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private static async Task<HrmEmpContract> SeedContractAsync(
        Inventory.Api.Modules.Hrm.Data.HrmDbContext db, int personId, string no,
        string? guarantee, string? health, string endDate)
    {
        var contract = new HrmEmpContract
        {
            PersonId = personId, ContractNo = no, StartDate = "1404/01/01", EndDate = endDate,
            MonthlyGross = 90_000_000m, Status = "فعال",
            GuaranteeTerms = guarantee, OccupationalHealthTerms = health
        };
        db.HrmEmpContracts.Add(contract);
        db.HrmEmpEmployments.Add(new HrmEmpEmployment
        {
            PersonId = personId, CompanyId = 1, HireDate = "1400/01/01", Status = "فعال"
        });
        await db.SaveChangesAsync();
        return contract;
    }

    [Fact]
    public async Task BulkRenew_CarriesOverGuaranteeAndHealthTerms()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await using var app = fx.CreateAppContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await fx.EnsureRbacTablesAsync(app);

        var withTerms = await SeedContractAsync(db, 1, "CT-1404-001",
            "سفته ۵۰۰ میلیون ریالی", "معاینهٔ ادواری سالانه", "1404/12/29");
        var withoutTerms = await SeedContractAsync(db, 2, "CT-1404-002", null, null, "1405/01/31");

        var controller = fx.CreatePersonnelController(db, app, admin: true);
        var result = await controller.BulkRenewContracts(
            new HrPersonnelEnterpriseController.BulkRenewInput(
                new List<int> { withTerms.Id, withoutTerms.Id }, 12), CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);

        var renewed = await db.HrmEmpContracts.AsNoTracking()
            .Where(c => c.ParentContractId != null).OrderBy(c => c.PersonId).ToListAsync();
        Assert.Equal(2, renewed.Count);

        Assert.Equal(withTerms.Id, renewed[0].ParentContractId);
        Assert.Equal("سفته ۵۰۰ میلیون ریالی", renewed[0].GuaranteeTerms);
        Assert.Equal("معاینهٔ ادواری سالانه", renewed[0].OccupationalHealthTerms);

        Assert.Equal(withoutTerms.Id, renewed[1].ParentContractId);
        Assert.Null(renewed[1].GuaranteeTerms);
        Assert.Null(renewed[1].OccupationalHealthTerms);

        // قراردادهای قبلی «تمدیدشده» می‌شوند و پایان اشتغال با قرارداد جدید هماهنگ می‌گردد
        var olds = await db.HrmEmpContracts.AsNoTracking()
            .Where(c => c.ParentContractId == null).OrderBy(c => c.PersonId).ToListAsync();
        Assert.All(olds, c => Assert.Equal("تمدیدشده", c.Status));
        foreach (var r in renewed)
        {
            var emp = await db.HrmEmpEmployments.AsNoTracking().SingleAsync(e => e.PersonId == r.PersonId);
            Assert.Equal(r.EndDate, emp.EndDate);
        }
    }

    [Fact]
    public async Task SingleRenew_NullCarriesOver_EmptyClears_NewValueReplaces()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await using var app = fx.CreateAppContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await fx.EnsureRbacTablesAsync(app);

        var old = await SeedContractAsync(db, 1, "CT-1404-001",
            "سفته ۵۰۰ میلیون ریالی", "معاینهٔ ادواری سالانه", "1404/12/29");
        var controller = fx.CreatePersonnelController(db, app, admin: true);

        // ۱) کلاینت قدیمی: فقط سه فیلد قبلی را می‌فرستد ← رفتار قبلی حفظ می‌شود (انتقال)
        Assert.IsType<OkObjectResult>(await controller.RenewContract(old.Id,
            new HrPersonnelEnterpriseController.RenewInput(12, null, null), CancellationToken.None));
        var n1 = await db.HrmEmpContracts.AsNoTracking().SingleAsync(c => c.ParentContractId == old.Id);
        Assert.Equal("سفته ۵۰۰ میلیون ریالی", n1.GuaranteeTerms);
        Assert.Equal("معاینهٔ ادواری سالانه", n1.OccupationalHealthTerms);

        // ۲) ارسال صریح رشتهٔ خالی = پاک‌کردن
        Assert.IsType<OkObjectResult>(await controller.RenewContract(n1.Id,
            new HrPersonnelEnterpriseController.RenewInput(6, null, null, "", ""), CancellationToken.None));
        var n2 = await db.HrmEmpContracts.AsNoTracking().SingleAsync(c => c.ParentContractId == n1.Id);
        Assert.Null(n2.GuaranteeTerms);
        Assert.Null(n2.OccupationalHealthTerms);

        // ۳) مقدار جدید جایگزین می‌شود
        Assert.IsType<OkObjectResult>(await controller.RenewContract(n2.Id,
            new HrPersonnelEnterpriseController.RenewInput(6, null, null, "چک صیادی", "معاینهٔ بدو استخدام"),
            CancellationToken.None));
        var n3 = await db.HrmEmpContracts.AsNoTracking().SingleAsync(c => c.ParentContractId == n2.Id);
        Assert.Equal("چک صیادی", n3.GuaranteeTerms);
        Assert.Equal("معاینهٔ بدو استخدام", n3.OccupationalHealthTerms);
    }

    [Fact]
    public async Task Renew_WithoutPermission_IsForbidden_AndChangesNothing()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await using var app = fx.CreateAppContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await fx.EnsureRbacTablesAsync(app);

        var contract = await SeedContractAsync(db, 1, "CT-1404-001", "سفته", "طب کار", "1404/12/29");

        var controller = fx.CreatePersonnelController(db, app, admin: false);
        var bulk = await controller.BulkRenewContracts(
            new HrPersonnelEnterpriseController.BulkRenewInput(new List<int> { contract.Id }, 12),
            CancellationToken.None);
        var single = await controller.RenewContract(contract.Id,
            new HrPersonnelEnterpriseController.RenewInput(12, null, null), CancellationToken.None);

        Assert.Equal(403, Assert.IsType<ObjectResult>(bulk).StatusCode);
        Assert.Equal(403, Assert.IsType<ObjectResult>(single).StatusCode);
        Assert.Equal(1, await db.HrmEmpContracts.CountAsync());
        Assert.Equal("فعال", (await db.HrmEmpContracts.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public void OldClientPayloads_WithoutNewFields_StillBind()
    {
        // سازگاری رو به عقب DTOها: JSON قدیمی بدون فیلدهای تازه
        var renew = JsonSerializer.Deserialize<HrPersonnelEnterpriseController.RenewInput>(
            """
            {"months":12,"newMonthlyGross":null,"termsNote":"تمدید"}
            """, Json);
        Assert.NotNull(renew);
        Assert.Equal(12, renew!.Months);
        Assert.Null(renew.GuaranteeTerms);
        Assert.Null(renew.OccupationalHealthTerms);

        var setting = JsonSerializer.Deserialize<HrPayrollController.SettingInput>(
            """
            {"year":1405,"minWage":100000000,"insuranceEmployeeRate":0.07,"insuranceEmployerRate":0.23,
             "insuranceCeiling":0,"taxExemption":100000000,"standardHoursPerMonth":220,"overtimeFactor":1.4,
             "housingAllowance":9000000,"foodAllowance":14000000,"marriageAllowance":0,"childAllowance":0,
             "isActive":true}
            """, Json);
        Assert.NotNull(setting);
        Assert.Equal(0m, setting!.SeniorityAnnualRate);   // نبودن فیلد ← صفر، یعنی بدون پایهٔ سنوات خودکار
    }
}
