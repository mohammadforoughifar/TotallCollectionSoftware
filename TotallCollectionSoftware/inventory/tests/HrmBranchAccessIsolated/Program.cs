using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Reflection;
using System.Security.Claims;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Controllers;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

static void Check(bool result, string message) { if (!result) throw new Exception(message); }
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
app.Users.AddRange(new User { Id = 1, Username = "manager", IsActive = true }, new User { Id = 2, Username = "branch", IsActive = true });
hr.HrmBaseBranches.AddRange(new HrmBaseBranch { Id = 1, Name = "A", IsActive = true }, new HrmBaseBranch { Id = 2, Name = "B", IsActive = true }, new HrmBaseBranch { Id = 3, Name = "off", IsActive = false });
await app.SaveChangesAsync(); await hr.SaveChangesAsync();
var controller = new HrBranchAccessController(hr, app) { ControllerContext = Principal(false) };
Check(await controller.Update(2, new(new() { 1 }), default) is ForbidResult, "non-admin update denied");
Check(await controller.Get(2, default) is ForbidResult, "non-admin read denied");
Check(await hr.HrmUserBranchGrants.CountAsync() == 0, "non-admin no changes");
controller.ControllerContext = Principal(true);
Check(await controller.Update(2, new(new() { 1, 3 }), default) is BadRequestObjectResult, "inactive rejected");
Check(await hr.HrmUserBranchGrants.CountAsync() == 0, "invalid list atomic");
Check(await controller.Update(99, new(new() { 1 }), default) is NotFoundResult, "unknown user denied");
Check(await controller.Update(2, new(new() { 1, 2 }), default) is OkObjectResult, "grant both");
Check(await hr.HrmUserBranchGrants.CountAsync() == 2 && await hr.HrmUserBranchGrantAudits.CountAsync() == 2, "persist and audit");
Check(await controller.Update(2, new(new() { 1, 2 }), default) is OkObjectResult, "repeat succeeds");
Check(await hr.HrmUserBranchGrantAudits.CountAsync() == 2, "repeat idempotent");
Check(await controller.Update(2, new(new() { 2 }), default) is OkObjectResult, "revoke first");
Check(await hr.HrmUserBranchGrants.CountAsync() == 1 && await hr.HrmUserBranchGrantAudits.CountAsync() == 3, "revocation audited");
Check(await hr.HrmUserBranchGrantAudits.AnyAsync(x => x.UserId == 2 && x.BranchId == 1 && !x.Granted && x.ActorUserId == 1), "audit actor");
Check(await controller.Update(2, new(new() { 2, 2 }), default) is BadRequestObjectResult, "duplicate rejected");
// Exercise the real MVC action filter with actual ControllerActionDescriptors (the controller bodies below are stubs).
async Task<bool> Gate(HrmControllerBase c, string action, string method = "GET")
{
    c.ControllerContext.HttpContext.Request.Method = method;
    var descriptor = new ControllerActionDescriptor { ControllerTypeInfo = c.GetType().GetTypeInfo(), MethodInfo = c.GetType().GetMethod(action)! };
    var actionContext = new ActionContext(c.HttpContext, new RouteData(), descriptor);
    var filters = new List<IFilterMetadata>();
    var context = new ActionExecutingContext(actionContext, filters, new Dictionary<string, object?>(), c);
    var entered = false;
    await c.OnActionExecutionAsync(context, () => { entered = true; return Task.FromResult(new ActionExecutedContext(actionContext, filters, c)); });
    if (!entered) Check(context.Result is ObjectResult o && o.StatusCode == 403, "denied request returns 403");
    return entered;
}
var staff = new HrPersonnelController(hr, app) { ControllerContext = Principal(false, 2) };
var staffBase = new HrBaseController(hr, app) { ControllerContext = Principal(false, 2) };
Check(await Gate(staff, nameof(HrPersonnelController.List)), "reviewed list permitted");
Check(await Gate(staffBase, nameof(HrBaseController.Branches)), "reviewed branches permitted");
Check(!await Gate(staff, nameof(HrPersonnelController.Dossier)), "unreviewed dossier denied");
Check(!await Gate(staff, nameof(HrPersonnelController.List), "POST"), "non-GET denied");
var admin = new HrPersonnelController(hr, app) { ControllerContext = Principal(true) };
Check(await Gate(admin, nameof(HrPersonnelController.Dossier)), "active central can access unreviewed routes");
hr.HrmEmpPersons.AddRange(new HrmEmpPerson { Id = 10, PersonnelCode = "1" }, new HrmEmpPerson { Id = 11, PersonnelCode = "2" }, new HrmEmpPerson { Id = 12, PersonnelCode = "3" });
hr.HrmEmpEmployments.AddRange(new HrmEmpEmployment { PersonId = 10, BranchId = 2 }, new HrmEmpEmployment { PersonId = 11, BranchId = 1 }, new HrmEmpEmployment { PersonId = 12, BranchId = null });
await hr.SaveChangesAsync();
Check((await staffBase.Branches().ToListAsync()).SequenceEqual(new[] { 2 }), "only granted active branch returned");
Check((await staff.List().ToListAsync()).SequenceEqual(new[] { 10 }), "list restricts to branch and hides unassigned");
// Exercise the actual ASP.NET Core MVC action-filter pipeline; personnel actions are small stand-ins.
var webBuilder = WebApplication.CreateBuilder();
webBuilder.Logging.ClearProviders();
webBuilder.WebHost.UseUrls("http://127.0.0.1:0");
webBuilder.Services.AddSingleton(hr); webBuilder.Services.AddSingleton(app);
webBuilder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuth>("test", _ => { });
webBuilder.Services.AddAuthorization(o => o.AddPolicy("HrmAccess", p => p.RequireAuthenticatedUser()));
webBuilder.Services.AddControllers().AddApplicationPart(typeof(HrPersonnelController).Assembly);
await using (var web = webBuilder.Build())
{
    web.UseAuthentication(); web.UseAuthorization(); web.MapControllers();
    await web.StartAsync();
    var address = web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
    using var client = new HttpClient { BaseAddress = new Uri(address) };
    client.DefaultRequestHeaders.Add("X-Test-Id", "2"); client.DefaultRequestHeaders.Add("X-Test-Role", "Operator");
    var listResponse = await client.GetAsync("/test/personnel/list");
    Check(listResponse.StatusCode == HttpStatusCode.OK && (await listResponse.Content.ReadAsStringAsync()).Trim() == "[10]", "MVC reviewed list scoped");
    Check((await client.GetAsync("/test/personnel/10")).StatusCode == HttpStatusCode.Forbidden, "MVC unreviewed dossier blocked");
    Check((await client.GetAsync("/api/hrm/branch-access/users")).StatusCode == HttpStatusCode.Forbidden, "MVC grant administration blocked");
    client.DefaultRequestHeaders.Remove("X-Test-Id"); client.DefaultRequestHeaders.Remove("X-Test-Role");
    client.DefaultRequestHeaders.Add("X-Test-Id", "1"); client.DefaultRequestHeaders.Add("X-Test-Role", "Admin");
    Check((await client.GetAsync("/test/personnel/10")).StatusCode == HttpStatusCode.OK, "MVC central passes gate");
    await web.StopAsync();
}
hr.HrmEmpEmployments.Add(new HrmEmpEmployment { PersonId = 10, BranchId = 1 }); await hr.SaveChangesAsync();
Check(!(await staff.List().ToListAsync()).Contains(10), "latest employment moves employee out of visibility");
Check((await admin.List().CountAsync()) == 3, "central sees all including unassigned");
var branch2 = await hr.HrmBaseBranches.FindAsync(2); branch2!.IsActive = false; await hr.SaveChangesAsync();
Check((await staffBase.Branches().ToListAsync()).Count == 0, "inactive granted branch is hidden");
Check((await staff.List().ToListAsync()).Count == 0, "inactive granted branch grants no people");
var worker = await app.Users.FindAsync(2); worker!.IsActive = false; await app.SaveChangesAsync();
Check(!await Gate(staff, nameof(HrPersonnelController.List)), "inactive branch user denied even reviewed route");
var central = await app.Users.FindAsync(1); central!.IsActive = false; await app.SaveChangesAsync();
Check(await controller.Get(2, default) is ForbidResult, "inactive central denied");
Check(await controller.Update(2, new(new()), default) is ForbidResult, "inactive central cannot revoke");
await ImportTests.Run();
Console.WriteLine("PASS: isolated branch enforcement, grant audit and personnel import tests on SQLite.");
