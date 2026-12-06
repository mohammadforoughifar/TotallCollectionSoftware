using Inventory.Api.Modules.Hrm.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrmDataTests;

/// <summary>
/// اعتبارسنجی نرخ سالانهٔ سنوات در API تنظیمات حقوق (از مسیر خود کنترلر).</summary>
public class PayrollSettingsTests
{
    private static HrPayrollController.SettingInput Valid(short year, decimal rate) => new(
        year, 100_000_000m, 0.07m, 0.23m, 0m, 100_000_000m, 220, 1.4m,
        9_000_000m, 14_000_000m, 0m, 0m, rate, true);

    [Fact]
    public async Task SaveSettings_RejectsNegativeAndExcessiveRate_AndPersistsValidRate()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await using var app = fx.CreateAppContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await fx.EnsureRbacTablesAsync(app);

        var controller = fx.CreatePayrollController(db, app, admin: true);

        Assert.IsType<BadRequestObjectResult>(
            await controller.SaveSettings(Valid(1405, -1m), CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(
            await controller.SaveSettings(Valid(1405, 100_000_000_001m), CancellationToken.None));
        Assert.Equal(0, await db.HrmPaySettings.CountAsync());   // هیچ مقدار نامعتبری ذخیره نشد

        Assert.IsType<OkObjectResult>(
            await controller.SaveSettings(Valid(1405, 73_000_000m), CancellationToken.None));
        var saved = await db.HrmPaySettings.AsNoTracking().SingleAsync();
        Assert.Equal(73_000_000m, saved.SeniorityAnnualRate);

        // به‌روزرسانی همان سال
        Assert.IsType<OkObjectResult>(
            await controller.SaveSettings(Valid(1405, 0m), CancellationToken.None));
        Assert.Equal(1, await db.HrmPaySettings.CountAsync());
        Assert.Equal(0m, (await db.HrmPaySettings.AsNoTracking().SingleAsync()).SeniorityAnnualRate);
    }

    [Fact]
    public async Task SaveSettings_WithoutPermission_IsForbidden()
    {
        using var fx = new SqliteHrmFixture();
        await using var db = fx.CreateHrmContext();
        await using var app = fx.CreateAppContext();
        await SqliteHrmFixture.EnsureHrmSchemaAsync(db);
        await fx.EnsureRbacTablesAsync(app);

        var controller = fx.CreatePayrollController(db, app, admin: false);
        var result = await controller.SaveSettings(Valid(1405, 73_000_000m), CancellationToken.None);

        Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
        Assert.Equal(0, await db.HrmPaySettings.CountAsync());
    }
}
