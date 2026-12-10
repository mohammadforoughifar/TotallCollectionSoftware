using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Data
{
    public class User { public int Id { get; set; } public string Username { get; set; } = ""; public string? FirstName { get; set; } public string? LastName { get; set; } public bool IsActive { get; set; } }
    public class AppDbContext(DbContextOptions<AppDbContext> o) : DbContext(o) { public DbSet<User> Users => Set<User>(); }
}
namespace Inventory.Api.Modules.Hrm.Data
{
    public partial class HrmDbContext(DbContextOptions<HrmDbContext> o) : DbContext(o)
    {
        public DbSet<HrmBaseBranch> HrmBaseBranches => Set<HrmBaseBranch>();
        public DbSet<HrmBaseCompany> HrmBaseCompanies => Set<HrmBaseCompany>();
        public DbSet<HrmBaseOrgUnit> HrmBaseOrgUnits => Set<HrmBaseOrgUnit>();
        public DbSet<HrmBasePosition> HrmBasePositions => Set<HrmBasePosition>();
        public DbSet<HrmEmpContact> HrmEmpContacts => Set<HrmEmpContact>();
        public DbSet<HrmEmpBank> HrmEmpBanks => Set<HrmEmpBank>();
        public DbSet<HrmEmpInsurance> HrmEmpInsurances => Set<HrmEmpInsurance>();
        public DbSet<HrmEmpStatusLog> HrmEmpStatusLogs => Set<HrmEmpStatusLog>();
        public DbSet<HrmEmpPerson> HrmEmpPersons => Set<HrmEmpPerson>();
        public DbSet<HrmEmpEmployment> HrmEmpEmployments => Set<HrmEmpEmployment>();
        protected override void OnModelCreating(ModelBuilder mb) { HrmBranchAccessModel.Apply(mb); HrmBranchCalendarModel.Apply(mb); }
    }
}
namespace Inventory.Api.Modules.Hrm.Data.Schema
{
    public static class HrSchemaRunner { public static Task RunAsync(Inventory.Api.Modules.Hrm.Data.HrmDbContext db, string label, IEnumerable<string> statements, CancellationToken ct) => Task.CompletedTask; }
}
namespace Inventory.Api.Controllers
{
    public abstract class RbacControllerBase(Inventory.Api.Data.AppDbContext db) : ControllerBase
    {
        protected readonly Inventory.Api.Data.AppDbContext Db = db;
        protected int MyUserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var n) ? n : 0;
        protected Task<IActionResult?> ForbiddenUnlessAnyAsync(string module, params string[] actions) => Task.FromResult<IActionResult?>(null);
    }
}
namespace Inventory.Api.Modules.Hrm.Controllers
{
    [ApiController, Route("test/base")]
    public class HrBaseController(Inventory.Api.Modules.Hrm.Data.HrmDbContext db, Inventory.Api.Data.AppDbContext app) : HrmControllerBase(db, app)
    {
        [HttpGet("branches")]
        public IQueryable<int> Branches() => _db.HrmBaseBranches.Where(x => User.IsInRole("Admin") || AllowedBranchIds.Contains(x.Id)).Select(x => x.Id);
    }
    [ApiController, Route("test/personnel")]
    public class HrPersonnelController(Inventory.Api.Modules.Hrm.Data.HrmDbContext db, Inventory.Api.Data.AppDbContext app) : HrmControllerBase(db, app)
    {
        [HttpGet("list")]
        public IQueryable<int> List()
        {
            var latest = _db.HrmEmpEmployments.GroupBy(e => e.PersonId).Select(g => new { PersonId = g.Key, MaxId = g.Max(x => x.Id) });
            var q = from p in _db.HrmEmpPersons join l in latest on p.Id equals l.PersonId into gl from l in gl.DefaultIfEmpty()
                    join e0 in _db.HrmEmpEmployments on l.MaxId equals e0.Id into ge from e in ge.DefaultIfEmpty() select new { p, e };
            if (!User.IsInRole("Admin")) q = q.Where(x => x.e != null && x.e.BranchId != null && AllowedBranchIds.Contains(x.e.BranchId.Value));
            return q.Select(x => x.p.Id);
        }
        [HttpGet("{id:int}")]
        public IActionResult Dossier(int id) => Ok();
    }
}
