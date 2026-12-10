using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>One-time, explicitly reviewed branch assignment; never a transfer operation.</summary>
[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/hrm/legacy-branch")]
public sealed class HrLegacyBranchController(HrmDbContext db, AppDbContext app) : HrmControllerBase(db, app)
{
    private async Task<bool> IsCentralAsync(CancellationToken ct) =>
        User.Identity?.IsAuthenticated == true && User.IsInRole("Admin") && MyUserId > 0 &&
        await _rbacDb.Users.AsNoTracking().AnyAsync(u => u.Id == MyUserId && u.IsActive, ct);

    [HttpGet("unassigned")]
    public async Task<IActionResult> Unassigned([FromQuery] string? search, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        if (!await IsCentralAsync(ct)) return Forbid();
        if (page < 1 || page > 100000) return BadRequest(new { message = "شمارهٔ صفحه معتبر نیست." });
        if (search?.Length > 100) return BadRequest(new { message = "عبارت جست‌وجو طولانی است." });
        const int pageSize = 50;
        var latest = _db.HrmEmpEmployments.AsNoTracking().GroupBy(e => e.PersonId)
            .Select(g => new { PersonId = g.Key, MaxId = g.Max(x => x.Id) });
        var query = from p in _db.HrmEmpPersons.AsNoTracking()
                    join l in latest on p.Id equals l.PersonId into gl from l in gl.DefaultIfEmpty()
                    join employment in _db.HrmEmpEmployments.AsNoTracking() on l.MaxId equals employment.Id into ge from e in ge.DefaultIfEmpty()
                    join company in _db.HrmBaseCompanies.AsNoTracking() on e.CompanyId equals company.Id into gc from c in gc.DefaultIfEmpty()
                    where e == null || e.BranchId == null || e.BranchId == 0
                    select new { p, e, c };
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.p.PersonnelCode.Contains(term) || x.p.NationalId.Contains(term) ||
                x.p.FirstName.Contains(term) || x.p.LastName.Contains(term));
        }
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(x => x.p.PersonnelCode).ThenBy(x => x.p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                personId = x.p.Id, x.p.PersonnelCode, x.p.FirstName, x.p.LastName, x.p.NationalId,
                employmentId = x.e == null ? (int?)null : x.e.Id,
                companyId = x.e == null ? (int?)null : x.e.CompanyId,
                branchId = x.e == null ? (int?)null : x.e.BranchId,
                companyName = x.c == null ? null : x.c.Name,
                companyActive = x.c != null && x.c.IsActive,
                hireDate = x.e == null ? null : x.e.HireDate,
                status = x.e == null ? null : x.e.Status
            }).ToListAsync(ct);
        return Ok(new { total, page, pageSize, rows });
    }

    [HttpGet("branches")]
    public async Task<IActionResult> Branches(CancellationToken ct)
    {
        if (!await IsCentralAsync(ct)) return Forbid();
        var rows = await (from b in _db.HrmBaseBranches.AsNoTracking()
                          join c in _db.HrmBaseCompanies.AsNoTracking() on b.CompanyId equals c.Id
                          where b.IsActive && c.IsActive
                          orderby c.Name, b.Name
                          select new { b.Id, b.CompanyId, b.Code, b.Name }).ToListAsync(ct);
        return Ok(rows);
    }

    public sealed record AssignInput(int EmploymentId, int BranchId, string? Note);

    [HttpPost("{personId:int}/assign")]
    public async Task<IActionResult> Assign(int personId, [FromBody] AssignInput input, CancellationToken ct)
    {
        if (!await IsCentralAsync(ct)) return Forbid();
        if (personId <= 0 || input is null || input.EmploymentId <= 0 || input.BranchId <= 0 || input.Note?.Length > 300)
            return BadRequest(new { message = "شناسه یا توضیح تخصیص معتبر نیست." });
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync<IActionResult>(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            if (!await _db.HrmEmpPersons.AsNoTracking().AnyAsync(p => p.Id == personId, ct)) return NotFound();
            var employment = await _db.HrmEmpEmployments.Where(e => e.PersonId == personId).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);
            if (employment == null || employment.Id != input.EmploymentId || employment.BranchId != null)
                return Conflict(new { message = "آخرین اشتغال تغییر کرده یا قبلاً شعبه گرفته است؛ فهرست را بازخوانی کنید." });
            var valid = await (from b in _db.HrmBaseBranches.AsNoTracking()
                               join c in _db.HrmBaseCompanies.AsNoTracking() on b.CompanyId equals c.Id
                               where b.Id == input.BranchId && b.CompanyId == employment.CompanyId && b.IsActive && c.IsActive
                               select b.Id).AnyAsync(ct);
            if (!valid) return BadRequest(new { message = "شعبه باید فعال و متعلق به شرکت فعال همین اشتغال باشد." });
            employment.BranchId = input.BranchId;
            _db.HrmLegacyBranchAssignmentAudits.Add(new HrmLegacyBranchAssignmentAudit
            {
                PersonId = personId, EmploymentId = employment.Id, CompanyId = employment.CompanyId,
                BranchId = input.BranchId, ActorUserId = MyUserId, AssignedAtUtc = DateTime.UtcNow,
                Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim()
            });
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Ok(new { personId, employmentId = employment.Id, branchId = input.BranchId });
        });
    }

    [HttpGet("audit")]
    public async Task<IActionResult> Audit([FromQuery] int page = 1, CancellationToken ct = default)
    {
        if (!await IsCentralAsync(ct)) return Forbid();
        if (page < 1 || page > 100000) return BadRequest(new { message = "شمارهٔ صفحه معتبر نیست." });
        const int pageSize = 50;
        var query = _db.HrmLegacyBranchAssignmentAudits.AsNoTracking();
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return Ok(new { total, page, pageSize, rows });
    }
}
