using System.Security.Claims;
using Inventory.Api.Modules.Hrm.Controllers;
using Inventory.Api.Modules.Hrm.Data.Seed;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrmDataTests;

public class PersonnelBranchCreateTests
{
    private static HrPersonnelController.CreateInput Input(int companyId, int? branchId) => new(
        FirstName: "آزمون", LastName: "شعبه", NationalId: "9876543210",
        FatherName: null, BirthDate: null, BirthPlace: null, Gender: 1, MaritalStatus: 2,
        EducationLevel: null, Mobile: null, City: null, CompanyId: companyId, BranchId: branchId,
        OrgUnitId: null, PositionId: null, GradeId: null, EmploymentType: "قراردادی", ContractType: "تمام‌وقت",
        HireDate: "1405/01/01", BaseSalary: null);

    [Fact]
    public async Task Create_Validates_An_Optional_Branch_And_Preserves_It()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await using var app = fx.CreateAppContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await fx.EnsureRbacTablesAsync(app);
        await HrBaseSeeder.SeedAsync(db);
        var company = await db.HrmBaseCompanies.FirstAsync();
        var branch = await db.HrmBaseBranches.FirstAsync(x => x.CompanyId == company.Id);
        var other = new HrmBaseCompany { Code = "OTHER", Name = "شرکت دیگر", IsActive = true };
        db.HrmBaseCompanies.Add(other);
        await db.SaveChangesAsync();
        var inactive = new HrmBaseBranch { CompanyId = company.Id, Code = "OFF", Name = "غیرفعال", IsActive = false };
        db.HrmBaseBranches.Add(inactive);
        await db.SaveChangesAsync();
        var controller = new HrPersonnelController(db, app)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, "1"),
                        new Claim(ClaimTypes.Name, "مدیر آزمون"),
                        new Claim(ClaimTypes.Role, "Admin")
                    }, "TestAuth"))
                }
            }
        };
        var before = await db.HrmEmpPersons.CountAsync();
        Assert.IsType<BadRequestObjectResult>(await controller.Create(Input(other.Id, branch.Id), default));
        Assert.IsType<BadRequestObjectResult>(await controller.Create(Input(company.Id, inactive.Id), default));
        Assert.Equal(before, await db.HrmEmpPersons.CountAsync());

        var response = Assert.IsType<ObjectResult>(await controller.Create(Input(company.Id, branch.Id), default));
        Assert.Equal(StatusCodes.Status201Created, response.StatusCode);
        var person = await db.HrmEmpPersons.SingleAsync(p => p.NationalId == "9876543210");
        var employment = await db.HrmEmpEmployments.SingleAsync(e => e.PersonId == person.Id);
        Assert.Equal(branch.Id, employment.BranchId);
        Assert.Equal(company.Id, employment.CompanyId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task Create_Allows_Omitted_Or_Zero_Branch_Without_Assignment(int? branchId)
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await using var app = fx.CreateAppContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await fx.EnsureRbacTablesAsync(app);
        var company = new HrmBaseCompany { Code = "ONLY", Name = "Company without branches", IsActive = true };
        db.HrmBaseCompanies.Add(company);
        await db.SaveChangesAsync();
        var controller = new HrPersonnelController(db, app)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
                    new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, "Admin") }, "TestAuth"))
            } }
        };
        var response = Assert.IsType<ObjectResult>(await controller.Create(Input(company.Id, branchId), default));
        Assert.Equal(StatusCodes.Status201Created, response.StatusCode);
        Assert.Null((await db.HrmEmpEmployments.SingleAsync()).BranchId);
        Assert.Empty(await db.HrmBaseBranches.ToListAsync());
    }
}
