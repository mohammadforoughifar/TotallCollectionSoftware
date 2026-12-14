using System.Net;
using System.Reflection;
using System.Security.Claims;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Controllers;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Historical project name retained so existing CI commands keep working.
// The real shared HRM filter is tested; personnel action bodies/RBAC are test doubles here.
var checks = 0;
void Check(bool result, string message) { if (!result) throw new Exception(message); checks++; Console.WriteLine("PASS " + message); }
static ControllerContext Principal(bool admin, int id = 1)
{
    var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, id.ToString()) };
    if (admin) claims.Add(new Claim(ClaimTypes.Role, "Admin"));
    return new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } };
}
await using var hc = new SqliteConnection("Data Source=:memory:"); await hc.OpenAsync();
await using var ac = new SqliteConnection("Data Source=:memory:"); await ac.OpenAsync();
await using var hr = new HrmDbContext(new DbContextOptionsBuilder<HrmDbContext>().UseSqlite(hc).Options);
await using var app = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(ac).Options);
await hr.Database.EnsureCreatedAsync(); await app.Database.EnsureCreatedAsync();
app.Users.AddRange(new User { Id = 1, Username = "manager", IsActive = true }, new User { Id = 2, Username = "operator", IsActive = true }, new User { Id = 3, Username = "inactive", IsActive = false });
hr.HrmBaseBranches.AddRange(new HrmBaseBranch { Id = 1, Name = "A" }, new HrmBaseBranch { Id = 2, Name = "B" });
hr.HrmUserBranchGrants.Add(new HrmUserBranchGrant { UserId = 2, BranchId = 1 });
hr.HrmEmpPersons.AddRange(new HrmEmpPerson { Id = 10, PersonnelCode = "1" }, new HrmEmpPerson { Id = 11, PersonnelCode = "2" }, new HrmEmpPerson { Id = 12, PersonnelCode = "3" });
hr.HrmEmpEmployments.AddRange(new HrmEmpEmployment { PersonId = 10, BranchId = 1 }, new HrmEmpEmployment { PersonId = 11, BranchId = 2 }, new HrmEmpEmployment { PersonId = 12, BranchId = null });
await app.SaveChangesAsync(); await hr.SaveChangesAsync();
async Task<bool> Gate(HrmControllerBase c, string action, string method = "GET")
{
    c.ControllerContext.HttpContext.Request.Method = method;
    var descriptor = new ControllerActionDescriptor { ControllerTypeInfo = c.GetType().GetTypeInfo(), MethodInfo = c.GetType().GetMethod(action)! };
    var actionContext = new ActionContext(c.HttpContext, new RouteData(), descriptor);
    var filters = new List<IFilterMetadata>();
    var context = new ActionExecutingContext(actionContext, filters, new Dictionary<string, object?>(), c);
    var entered = false;
    await c.OnActionExecutionAsync(context, () => { entered = true; return Task.FromResult(new ActionExecutedContext(actionContext, filters, c)); });
    if (!entered) Check(context.Result is ObjectResult { StatusCode: 403 }, "inactive/unknown request returns 403");
    return entered;
}
var staff = new HrPersonnelController(hr, app) { ControllerContext = Principal(false, 2) };
Check(await Gate(staff, nameof(HrPersonnelController.List)), "active operator can list without grants");
Check(await Gate(staff, nameof(HrPersonnelController.Dossier)), "temporary dossier blockade removed");
Check(await Gate(staff, nameof(HrPersonnelController.Dossier), "POST"), "branch gate no longer blocks writes before ordinary RBAC");
Check((await staff.List().CountAsync()) == 3, "descriptive branches do not hide unassigned or other-branch people");
var inactive = new HrPersonnelController(hr, app) { ControllerContext = Principal(true, 3) };
Check(!await Gate(inactive, nameof(HrPersonnelController.Dossier)), "inactive administrator still denied");
var unknown = new HrPersonnelController(hr, app) { ControllerContext = Principal(true, 99) };
Check(!await Gate(unknown, nameof(HrPersonnelController.Dossier)), "unknown authenticated user still denied");
var webBuilder = WebApplication.CreateBuilder(); webBuilder.Logging.ClearProviders();
webBuilder.WebHost.UseUrls("http://127.0.0.1:0");
webBuilder.Services.AddSingleton(hr); webBuilder.Services.AddSingleton(app);
webBuilder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuth>("test", _ => { });
webBuilder.Services.AddAuthorization(o => o.AddPolicy("HrmAccess", p => p.RequireAuthenticatedUser().RequireClaim("permission", "Hrm.Access")));
webBuilder.Services.AddControllers().AddApplicationPart(typeof(HrPersonnelController).Assembly);
await using (var web = webBuilder.Build())
{
    web.UseAuthentication(); web.UseAuthorization(); web.MapControllers(); await web.StartAsync();
    var address = web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
    using var client = new HttpClient { BaseAddress = new Uri(address) };
    Check((await client.GetAsync("/test/personnel/list")).StatusCode == HttpStatusCode.Unauthorized, "anonymous MVC request requires login");
    client.DefaultRequestHeaders.Add("X-Test-Id", "2"); client.DefaultRequestHeaders.Add("X-Test-Role", "NoAccess");
    Check((await client.GetAsync("/test/personnel/list")).StatusCode == HttpStatusCode.Forbidden, "HrmAccess policy not bypassed");
    client.DefaultRequestHeaders.Remove("X-Test-Role"); client.DefaultRequestHeaders.Add("X-Test-Role", "Operator");
    Check((await client.GetAsync("/test/personnel/12")).StatusCode == HttpStatusCode.OK, "authorized operator can open unassigned dossier");
    Check((await client.GetAsync("/api/hrm/branch-access/users")).StatusCode == HttpStatusCode.Gone, "retired grant GET returns explicit 410");
    Check((await client.PutAsync("/api/hrm/branch-access/2", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"))).StatusCode == HttpStatusCode.Gone, "stale client cannot change branch grants");
    await web.StopAsync();
}
Check(await hr.HrmUserBranchGrants.CountAsync() == 1, "existing branch grant retained unchanged");
Check((await hr.HrmEmpEmployments.SingleAsync(e => e.PersonId == 12)).BranchId == null, "unassigned employment not auto-assigned");
await ImportTests.Run();
Console.WriteLine($"PASS: {checks} shared-access assertions plus isolated personnel import checks (SQLite; test authentication/RBAC).");
