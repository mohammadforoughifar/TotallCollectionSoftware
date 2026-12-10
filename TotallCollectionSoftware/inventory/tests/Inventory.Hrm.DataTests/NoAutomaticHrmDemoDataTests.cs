using Inventory.Api.Modules.Hrm;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HrmDataTests;

public class NoAutomaticHrmDemoDataTests
{
    [Fact]
    public async Task Initialization_And_EnterpriseRequests_DoNotSeedOrAlterExistingPeople()
    {
        using var fx = new SqliteHrmFixture();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Services.AddHrmModule("Sqlite", fx.HrmConnectionString);
        await using var web = builder.Build();
        await web.InitializeHrmModuleAsync(isDesignTime: false, failOnError: true);

        await using var db = fx.CreateHrmContext();
        await using var app = fx.CreateAppContext();
        await fx.EnsureRbacTablesAsync(app);
        Assert.Empty(await db.HrmEmpPersons.ToListAsync());
        Assert.Empty(await db.HrmBaseCompanies.ToListAsync());
        Assert.Empty(await db.HrmPaySettings.ToListAsync());

        var person = new HrmEmpPerson { PersonnelCode = "REAL-1", FirstName = "آزمایش", LastName = "واقعی", NationalId = "0000000001", IsActive = true };
        db.HrmEmpPersons.Add(person);
        await db.SaveChangesAsync();
        db.HrmEmpEmployments.Add(new HrmEmpEmployment { PersonId = person.Id, CompanyId = 0, BranchId = null, Status = "فعال" });
        await db.SaveChangesAsync();

        await web.InitializeHrmModuleAsync(isDesignTime: false, failOnError: true);
        var controller = fx.CreatePersonnelController(db, app, admin: true);
        await controller.Dashboard(default);
        await controller.ListContracts(null, null, default);
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.HrmEmpPersons.CountAsync());
        Assert.Null((await db.HrmEmpPersons.SingleAsync()).InsuranceJobCode);
        Assert.Null((await db.HrmEmpEmployments.SingleAsync()).BranchId);
        Assert.Empty(await db.HrmEmpDecrees.ToListAsync());
        Assert.Empty(await db.HrmEmpContracts.ToListAsync());
        Assert.Empty(await db.HrmPaySettings.ToListAsync());
        Assert.Empty(await db.HrmBaseCompanies.ToListAsync());
    }
}
