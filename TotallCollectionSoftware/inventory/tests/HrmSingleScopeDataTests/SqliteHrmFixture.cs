using System.Security.Claims;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Controllers;
using Inventory.Api.Modules.Hrm.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]
namespace HrmDataTests;

/// <summary>SQLite fixture using the complete HRM EF model; not production initialization or production RBAC.</summary>
public sealed class SqliteHrmFixture : IDisposable
{
    private readonly SqliteConnection _hr = new("Data Source=:memory:");
    private readonly SqliteConnection _app = new("Data Source=:memory:");
    public SqliteHrmFixture() { _hr.Open(); _app.Open(); }
    public HrmDbContext CreateHrmContext() => new(new DbContextOptionsBuilder<HrmDbContext>().UseSqlite(_hr).Options);
    public AppDbContext CreateAppContext() => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_app).Options);
    public static Task EnsureHrmSchemaAsync(HrmDbContext db) => db.Database.EnsureCreatedAsync();
    public async Task EnsureRbacTablesAsync(AppDbContext db)
    {
        await db.Database.EnsureCreatedAsync();
        if (!await db.Users.AnyAsync()) { db.Users.Add(new User { Id = 1, Username = "test-admin", IsActive = true }); await db.SaveChangesAsync(); }
    }
    public HrPersonnelEnterpriseController CreatePersonnelController(HrmDbContext db, AppDbContext app, bool admin)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, "1"), new(ClaimTypes.Name, "test-admin") };
        if (admin) claims.Add(new Claim(ClaimTypes.Role, "Admin"));
        return new HrPersonnelEnterpriseController(db, app)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext
                { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth")) } }
        };
    }
    public void Dispose() { _hr.Dispose(); _app.Dispose(); }
}
