using System.Text.Json;
using Inventory.Api.Modules.Hrm.Controllers;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrmDataTests;

public class BulkContractTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static JsonDocument Json(IActionResult result)
        => JsonDocument.Parse(JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(result).Value, Web));

    [Fact]
    public async Task BulkCreation_Revalidates_Honours_Current_Branch_And_Uses_Latest_Effective_Decree()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await using var app = fx.CreateAppContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await fx.EnsureRbacTablesAsync(app);
        var co = new HrmBaseCompany { Code = "TESTCO", Name = "آزمون" };
        db.HrmBaseCompanies.Add(co);
        await db.SaveChangesAsync();
        var b1 = new HrmBaseBranch { CompanyId = co.Id, Code = "B1", Name = "شعبه ۱" };
        var b2 = new HrmBaseBranch { CompanyId = co.Id, Code = "B2", Name = "شعبه ۲" };
        var unit = new HrmBaseOrgUnit { CompanyId = co.Id, Code = "U1", Name = "واحد ۱" };
        db.HrmBaseBranches.AddRange(b1, b2);
        db.HrmBaseOrgUnits.Add(unit);
        await db.SaveChangesAsync();
        var p1 = new HrmEmpPerson { PersonnelCode = "T1", NationalId = "0000000001", FirstName = "الف", LastName = "یک", IsActive = true };
        var p2 = new HrmEmpPerson { PersonnelCode = "T2", NationalId = "0000000002", FirstName = "ب", LastName = "دو", IsActive = true };
        db.HrmEmpPersons.AddRange(p1, p2);
        await db.SaveChangesAsync();
        db.HrmEmpEmployments.AddRange(
            new HrmEmpEmployment { PersonId = p1.Id, CompanyId = co.Id, BranchId = b1.Id, OrgUnitId = unit.Id, Status = "فعال", BaseSalary = 100 },
            new HrmEmpEmployment { PersonId = p2.Id, CompanyId = co.Id, BranchId = b1.Id, OrgUnitId = unit.Id, Status = "فعال" });
        var today = HrmPersianCalendar.Today();
        var current = new HrmEmpDecree { PersonId = p1.Id, DecreeNo = "D-1", Status = "اجرایی", EffectiveDate = today, TotalGross = 250 };
        var future = new HrmEmpDecree { PersonId = p1.Id, DecreeNo = "D-2", Status = "اجرایی", EffectiveDate = HrmPersianCalendar.Format(HrmPersianCalendar.NowIran().AddDays(20)), TotalGross = 900 };
        db.HrmEmpDecrees.AddRange(current, future);
        db.HrmEmpContracts.Add(new HrmEmpContract { PersonId = p1.Id, ContractNo = "EXISTING", StartDate = today, Status = "فعال" });
        await db.SaveChangesAsync();
        var p1Id = p1.Id; var p2Id = p2.Id; var b1Id = b1.Id; var b2Id = b2.Id; var unitId = unit.Id; var decreeId = current.Id;
        var ctl = fx.CreatePersonnelController(db, app, admin: true);

        using (var data = Json(await ctl.BulkContractCandidates(b1Id, unitId, default)))
        {
            var rows = data.RootElement.GetProperty("items").EnumerateArray().ToList();
            var a = rows.Single(x => x.GetProperty("personId").GetInt32() == p1Id);
            Assert.Equal(decreeId, a.GetProperty("decreeId").GetInt32());
            Assert.Equal(250m, a.GetProperty("gross").GetDecimal());
            Assert.Equal(1, a.GetProperty("activeContracts").GetInt32());
            var b = rows.Single(x => x.GetProperty("personId").GetInt32() == p2Id);
            Assert.Equal(JsonValueKind.String, b.GetProperty("reason").ValueKind);
        }
        var requestId = Guid.NewGuid();
        var person = new HrPersonnelEnterpriseController.BulkContractPerson(p1Id, decreeId, 250m, 1);
        var request = new HrPersonnelEnterpriseController.BulkContractInput(requestId, b1Id, unitId,
            new() { person }, "موقت", today, null, 44, "محل شعبه", "شروط", null, null);
        var before = await db.HrmEmpContracts.CountAsync();
        var stale = request with { People = new() { person with { ExpectedGross = 251m } } };
        Assert.IsType<ConflictObjectResult>(await ctl.BulkCreateContracts(stale, default));
        Assert.Equal(before, await db.HrmEmpContracts.CountAsync());
        var mixed = request with { People = new() { person, new(p2Id, decreeId, 250m, 0) } };
        Assert.IsType<ConflictObjectResult>(await ctl.BulkCreateContracts(mixed, default));
        Assert.Equal(before, await db.HrmEmpContracts.CountAsync());
        using (var data = Json(await ctl.BulkCreateContracts(request, default)))
            Assert.Equal(1, data.RootElement.GetProperty("created").GetInt32());
        Assert.Equal(before + 1, await db.HrmEmpContracts.CountAsync());
        var created = await db.HrmEmpContracts.AsNoTracking().SingleAsync(c => c.PersonId == p1Id && c.ContractNo != "EXISTING");
        Assert.Equal(250m, created.MonthlyGross);
        Assert.False(created.SignedByEmployee);
        Assert.IsType<ConflictObjectResult>(await ctl.BulkCreateContracts(request, default));
        Assert.Equal(before + 1, await db.HrmEmpContracts.CountAsync());

        var employment = await db.HrmEmpEmployments.FirstAsync(x => x.PersonId == p1Id);
        employment.BranchId = b2Id;
        await db.SaveChangesAsync();
        using var listed = Json(await ctl.ListContracts(null, null, default));
        var contract = listed.RootElement.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == created.Id);
        Assert.Equal(b2Id, contract.GetProperty("branchId").GetInt32());
        Assert.Equal(unitId, contract.GetProperty("orgUnitId").GetInt32());
    }
}
