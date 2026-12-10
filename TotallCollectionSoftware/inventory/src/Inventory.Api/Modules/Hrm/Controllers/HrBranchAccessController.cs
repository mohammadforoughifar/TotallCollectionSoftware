using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>Provisioning only. Other HRM APIs do not yet enforce these records.</summary>
[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/hrm/branch-access")]
public class HrBranchAccessController : HrmControllerBase
{
    public HrBranchAccessController(HrmDbContext db, AppDbContext rbacDb) : base(db, rbacDb) { }
    private async Task<bool> IsCentralAsync(CancellationToken ct)
        => User?.Identity?.IsAuthenticated == true && User.IsInRole("Admin") && MyUserId > 0 &&
           await _rbacDb.Users.AsNoTracking().AnyAsync(u => u.Id == MyUserId && u.IsActive, ct);

    public sealed record UpdateInput(List<int> BranchIds);

    [HttpGet("users")]
    public async Task<IActionResult> Users(CancellationToken ct)
    {
        if (!await IsCentralAsync(ct)) return Forbid();
        var users = await _rbacDb.Users.AsNoTracking().Where(u => u.IsActive)
            .OrderBy(u => u.Username).Select(u => new { u.Id, u.Username, u.FirstName, u.LastName }).ToListAsync(ct);
        return Ok(users);
    }

    [HttpGet("users/{userId:int}")]
    public async Task<IActionResult> Get(int userId, CancellationToken ct)
    {
        if (!await IsCentralAsync(ct)) return Forbid();
        if (!await _rbacDb.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.IsActive, ct)) return NotFound();
        var branches = await _db.HrmUserBranchGrants.AsNoTracking().Where(g => g.UserId == userId)
            .OrderBy(g => g.BranchId).Select(g => g.BranchId).ToListAsync(ct);
        return Ok(new { userId, branchIds = branches, enforced = false });
    }

    [HttpPut("users/{userId:int}")]
    public async Task<IActionResult> Update(int userId, [FromBody] UpdateInput input, CancellationToken ct)
    {
        if (!await IsCentralAsync(ct)) return Forbid();
        if (input?.BranchIds == null || input.BranchIds.Count > 500 || input.BranchIds.Any(id => id <= 0) ||
            input.BranchIds.Distinct().Count() != input.BranchIds.Count)
            return BadRequest(new { message = "فهرست شعب نامعتبر است." });
        if (!await _rbacDb.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.IsActive, ct)) return NotFound();
        var requested = input.BranchIds.ToHashSet();
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync<IActionResult>(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var valid = await _db.HrmBaseBranches.AsNoTracking().Where(b => b.IsActive && requested.Contains(b.Id))
                .Select(b => b.Id).ToListAsync(ct);
            if (valid.Count != requested.Count)
                return BadRequest(new { message = "یک یا چند شعبه یافت نشد یا غیرفعال است." });
            var existing = await _db.HrmUserBranchGrants.Where(g => g.UserId == userId).ToListAsync(ct);
            var current = existing.Select(g => g.BranchId).ToHashSet();
            var now = DateTime.UtcNow;
            foreach (var g in existing.Where(g => !requested.Contains(g.BranchId)))
            {
                _db.HrmUserBranchGrants.Remove(g);
                _db.HrmUserBranchGrantAudits.Add(new() { UserId = userId, BranchId = g.BranchId, ActorUserId = MyUserId, Granted = false, ChangedAtUtc = now });
            }
            foreach (var id in requested.Except(current))
            {
                _db.HrmUserBranchGrants.Add(new() { UserId = userId, BranchId = id });
                _db.HrmUserBranchGrantAudits.Add(new() { UserId = userId, BranchId = id, ActorUserId = MyUserId, Granted = true, ChangedAtUtc = now });
            }
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Ok(new { userId, branchIds = requested.OrderBy(id => id), enforced = false });
        });
    }
}
