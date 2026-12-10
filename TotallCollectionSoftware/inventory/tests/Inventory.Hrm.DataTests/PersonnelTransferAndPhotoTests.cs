using System.Security.Claims;
using System.Text.Json;
using Inventory.Api.Modules.Hrm.Controllers;
using Inventory.Api.Modules.Hrm.Data.Seed;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace HrmDataTests;

public class PersonnelTransferAndPhotoTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static DefaultHttpContext AdminContext() => new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"),
            new Claim(ClaimTypes.Name, "آزمون"),
            new Claim(ClaimTypes.Role, "Admin")
        }, "TestAuth"))
    };

    [Fact]
    public async Task Transfer_Validates_And_Records_Before_And_After_Without_False_Success()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await using var app = fx.CreateAppContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await fx.EnsureRbacTablesAsync(app);
        await HrBaseSeeder.SeedAsync(db);
        await HrPersonnelSeeder.SeedAsync(db);
        var emp = await db.HrmEmpEmployments.FirstAsync(e => e.OrgUnitId != null);
        var original = emp.OrgUnitId;
        var target = await db.HrmBaseOrgUnits.FirstAsync(u => u.Id != original && u.IsActive);
        var ctl = new HrPersonnelController(db, app) { ControllerContext = new ControllerContext { HttpContext = AdminContext() } };
        var noChange = new HrPersonnelController.TransferInput(new() { emp.PersonId }, original, null, null, null, null, null);
        var noChangeResult = Assert.IsType<OkObjectResult>(await ctl.Transfer(noChange, default));
        using (var json = JsonDocument.Parse(JsonSerializer.Serialize(noChangeResult.Value, Web)))
        {
            Assert.Equal(0, json.RootElement.GetProperty("transferred").GetInt32());
            Assert.NotEmpty(json.RootElement.GetProperty("errors").EnumerateArray());
        }
        var invalid = noChange with { ToUnitId = 999999 };
        Assert.IsType<BadRequestObjectResult>(await ctl.Transfer(invalid, default));
        Assert.IsType<BadRequestObjectResult>(await ctl.Transfer(noChange with { ToUnitId = target.Id, EffectiveDate = "1405/13/01" }, default));
        await db.Entry(emp).ReloadAsync();
        Assert.Equal(original, emp.OrgUnitId);

        var good = noChange with { ToUnitId = target.Id, Note = "تست" };
        var result = Assert.IsType<OkObjectResult>(await ctl.Transfer(good, default));
        using (var json = JsonDocument.Parse(JsonSerializer.Serialize(result.Value, Web)))
            Assert.Equal(1, json.RootElement.GetProperty("transferred").GetInt32());
        await db.Entry(emp).ReloadAsync();
        Assert.Equal(target.Id, emp.OrgUnitId);
        var log = await db.HrmEmpStatusLogs.OrderByDescending(l => l.Id).FirstAsync(l => l.PersonId == emp.PersonId);
        Assert.Equal(original, log.FromUnitId);
        Assert.Equal(target.Id, log.ToUnitId);

        var withoutEmployment = new HrmEmpPerson { FirstName = "بدون", LastName = "اشتغال", NationalId = "1234567890", PersonnelCode = "TEST-NO-EMP", IsActive = true };
        db.HrmEmpPersons.Add(withoutEmployment);
        await db.SaveChangesAsync();
        var missing = good with { PersonIds = new() { withoutEmployment.Id } };
        var missingResult = Assert.IsType<OkObjectResult>(await ctl.Transfer(missing, default));
        using var missingJson = JsonDocument.Parse(JsonSerializer.Serialize(missingResult.Value, Web));
        Assert.Equal(0, missingJson.RootElement.GetProperty("transferred").GetInt32());
        Assert.NotEmpty(missingJson.RootElement.GetProperty("errors").EnumerateArray());
        Assert.False(await db.HrmEmpStatusLogs.AnyAsync(l => l.PersonId == withoutEmployment.Id));
    }

    [Fact]
    public async Task Avatar_Returns_A_Thumbnail_And_Handles_Missing_Or_Invalid_Photos()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await using var app = fx.CreateAppContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        var person = new HrmEmpPerson { FirstName = "عکس", LastName = "آزمون", PersonnelCode = "PIC", NationalId = "1234567890", IsActive = true };
        db.HrmEmpPersons.Add(person);
        await db.SaveChangesAsync();
        var ctl = new HrPersonnelController(db, app) { ControllerContext = new ControllerContext { HttpContext = AdminContext() } };
        var empty = Assert.IsType<OkObjectResult>(await ctl.Avatar(person.Id, default));
        using (var json = JsonDocument.Parse(JsonSerializer.Serialize(empty.Value, Web)))
            Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("photoDataUrl").ValueKind);
        using var image = new Image<Rgba32>(240, 120);
        using var stream = new MemoryStream();
        await image.SaveAsPngAsync(stream);
        person.PhotoDataUrl = "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
        await db.SaveChangesAsync();
        var photo = Assert.IsType<OkObjectResult>(await ctl.Avatar(person.Id, default));
        using (var json = JsonDocument.Parse(JsonSerializer.Serialize(photo.Value, Web)))
        {
            var data = json.RootElement.GetProperty("photoDataUrl").GetString()!;
            Assert.StartsWith("data:image/png;base64,", data);
            using var thumbnail = Image.Load(Convert.FromBase64String(data.Split(',')[1]));
            Assert.True(thumbnail.Width <= 96 && thumbnail.Height <= 96);
        }
        person.PhotoDataUrl = "data:image/png;base64,not-valid";
        await db.SaveChangesAsync();
        var invalid = Assert.IsType<OkObjectResult>(await ctl.Avatar(person.Id, default));
        using var invalidJson = JsonDocument.Parse(JsonSerializer.Serialize(invalid.Value, Web));
        Assert.Equal(JsonValueKind.Null, invalidJson.RootElement.GetProperty("photoDataUrl").ValueKind);
    }
}
