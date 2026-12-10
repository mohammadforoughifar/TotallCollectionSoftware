using System.Globalization;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/hrm/branch-calendar")]
public sealed class HrBranchCalendarController(HrmDbContext db, AppDbContext app) : HrmControllerBase(db, app)
{
    private async Task<bool> IsCentralAsync(CancellationToken ct) => User.Identity?.IsAuthenticated == true && User.IsInRole("Admin") && MyUserId > 0 &&
        await _rbacDb.Users.AsNoTracking().AnyAsync(u => u.Id == MyUserId && u.IsActive, ct);
    private Task<bool> ValidBranch(int id, CancellationToken ct) => (from b in _db.HrmBaseBranches.AsNoTracking()
        join c in _db.HrmBaseCompanies.AsNoTracking() on b.CompanyId equals c.Id
        where b.Id == id && b.IsActive && c.IsActive select b.Id).AnyAsync(ct);
    private static bool ValidYear(short y) => y is >= 1200 and <= 1600;
    private static bool ValidTime(string? s) => s != null && TimeOnly.TryParseExact(s, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    [HttpGet("{branchId:int}/{year:int}")]
    public async Task<IActionResult> Get(int branchId, short year, CancellationToken ct)
    {
        if (!await IsCentralAsync(ct)) return Forbid();
        if (!ValidYear(year) || !await ValidBranch(branchId, ct)) return BadRequest(new { message = "شعبهٔ فعال و سال معتبر الزامی است." });
        var rule = await _db.HrmBranchCalendarRules.AsNoTracking().FirstOrDefaultAsync(x => x.BranchId == branchId && x.Year == year, ct);
        if (rule == null) return NotFound(new { message = "تقویم این شعبه و سال تعریف نشده است." });
        var prefix = $"{year:0000}/";
        var exceptions = await _db.HrmBranchCalendarExceptions.AsNoTracking().Where(x => x.BranchId == branchId && x.Date.StartsWith(prefix))
            .OrderBy(x => x.Date).ToListAsync(ct);
        return Ok(new { rule, exceptions });
    }

    public sealed record RuleInput(byte? WorkingDaysMask, string? DayStart, string? DayEnd);
    [HttpPut("{branchId:int}/{year:int}")]
    public async Task<IActionResult> SaveRule(int branchId, short year, [FromBody] RuleInput input, CancellationToken ct)
    {
        if (!await IsCentralAsync(ct)) return Forbid();
        if (!ValidYear(year) || input == null || input.WorkingDaysMask is null or > 127 || !ValidTime(input.DayStart) || !ValidTime(input.DayEnd) || input.DayStart == input.DayEnd)
            return BadRequest(new { message = "سال، روزهای کاری و ساعت شروع و پایان معتبر الزامی است." });
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync<IActionResult>(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            if (!await ValidBranch(branchId, ct)) return BadRequest(new { message = "شعبه یا شرکت فعال نیست." });
            var rule = await _db.HrmBranchCalendarRules.FirstOrDefaultAsync(x => x.BranchId == branchId && x.Year == year, ct);
            if (rule == null) { rule = new HrmBranchCalendarRule { BranchId = branchId, Year = year }; _db.HrmBranchCalendarRules.Add(rule); }
            rule.WorkingDaysMask = input.WorkingDaysMask!.Value; rule.DayStart = input.DayStart!; rule.DayEnd = input.DayEnd!;
            await _db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return Ok(rule);
        });
    }

    public sealed record ExceptionInput(string? Date, bool? IsWorkday, string? Note);
    [HttpPut("{branchId:int}/{year:int}/exception")]
    public async Task<IActionResult> SaveException(int branchId, short year, [FromBody] ExceptionInput input, CancellationToken ct)
    {
        if (!await IsCentralAsync(ct)) return Forbid();
        var dt = HrBranchCalendarService.ParseStrict(input?.Date);
        var date = dt == null ? null : HrmPersianCalendar.Format(dt.Value);
        if (!ValidYear(year) || date == null || date[..4] != $"{year:0000}" || input?.IsWorkday == null || input.Note?.Length > 120)
            return BadRequest(new { message = "تاریخ یا توضیح معتبر نیست." });
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync<IActionResult>(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            if (!await ValidBranch(branchId, ct)) return BadRequest(new { message = "شعبه یا شرکت فعال نیست." });
            if (!await _db.HrmBranchCalendarRules.AnyAsync(x => x.BranchId == branchId && x.Year == year, ct))
                return Conflict(new { message = "ابتدا تنظیم همین شعبه و سال را ثبت کنید." });
            var exception = await _db.HrmBranchCalendarExceptions.FirstOrDefaultAsync(x => x.BranchId == branchId && x.Date == date, ct);
            if (exception == null) { exception = new HrmBranchCalendarException { BranchId = branchId, Date = date }; _db.HrmBranchCalendarExceptions.Add(exception); }
            exception.IsWorkday = input!.IsWorkday!.Value; exception.Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
            await _db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return Ok(exception);
        });
    }

    [HttpDelete("{branchId:int}/{year:int}/exception")]
    public async Task<IActionResult> DeleteException(int branchId, short year, [FromQuery] string? date, CancellationToken ct)
    {
        if (!await IsCentralAsync(ct)) return Forbid();
        var dt = HrBranchCalendarService.ParseStrict(date);
        var normalized = dt == null ? null : HrmPersianCalendar.Format(dt.Value);
        if (!ValidYear(year) || normalized == null || normalized[..4] != $"{year:0000}") return BadRequest(new { message = "تاریخ معتبر نیست." });
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync<IActionResult>(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            if (!await ValidBranch(branchId, ct)) return BadRequest(new { message = "شعبه یا شرکت فعال نیست." });
            var existing = await _db.HrmBranchCalendarExceptions.FirstOrDefaultAsync(x => x.BranchId == branchId && x.Date == normalized, ct);
            if (existing == null) return NotFound();
            _db.HrmBranchCalendarExceptions.Remove(existing);
            await _db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return Ok(new { deleted = normalized });
        });
    }

    [HttpGet("{branchId:int}/range")]
    public async Task<IActionResult> Range(int branchId, [FromQuery] string? from, [FromQuery] string? to, CancellationToken ct)
    {
        if (!await IsCentralAsync(ct)) return Forbid();
        try { return Ok(await HrBranchCalendarService.CalculateAsync(_db, branchId, from ?? "", to ?? "", ct)); }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { message = ex.Message }); }
    }
}
