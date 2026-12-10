using System.Text.Json;
using Inventory.Api.Modules.Hrm.Controllers;
using Inventory.Api.Modules.Hrm.Data.Seed;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrmDataTests;

/// <summary>Values needed to populate edit forms must survive the read API.</summary>
public class BaseOrgFormProjectionTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Branches_Include_Stored_Address()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await using var app = fx.CreateAppContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await HrBaseSeeder.SeedAsync(db);
        var branch = await db.HrmBaseBranches.FirstAsync(x => x.Address != null);
        var controller = new HrBaseController(db, app);

        var result = Assert.IsType<OkObjectResult>(await controller.Branches(default));
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result.Value, Web));
        var row = json.RootElement.EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == branch.Id);
        Assert.Equal(branch.Address, row.GetProperty("address").GetString());
    }

    [Fact]
    public async Task Positions_Include_Unit_And_Grade_Ids_For_Editing()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await using var app = fx.CreateAppContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await HrBaseSeeder.SeedAsync(db);
        var position = await db.HrmBasePositions.FirstAsync(x => x.OrgUnitId != null && x.GradeId != null);
        var controller = new HrBaseController(db, app);

        var result = Assert.IsType<OkObjectResult>(await controller.Positions(default));
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result.Value, Web));
        var row = json.RootElement.EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == position.Id);
        Assert.Equal(position.OrgUnitId, row.GetProperty("orgUnitId").GetInt32());
        Assert.Equal(position.GradeId, row.GetProperty("gradeId").GetInt32());
    }
}
