using Inventory.Api.Controllers;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>Shared HRM authorization. Branch membership is descriptive, never an access boundary.</summary>
[Authorize(Policy = "HrmAccess")]
public abstract class HrmControllerBase : RbacControllerBase, IAsyncActionFilter
{
    protected const string HrmModule = "Hrm";
    protected readonly HrmDbContext _db;
    protected readonly AppDbContext _rbacDb;
    protected HrmControllerBase(HrmDbContext hrmDb, AppDbContext rbacDb) : base(rbacDb)
    {
        _db = hrmDb;
        _rbacDb = rbacDb;
    }

    /// <summary>All HRM endpoints retain authentication, HrmAccess/RBAC and active-user validation.</summary>
    [NonAction]
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true || MyUserId <= 0 ||
            !await _rbacDb.Users.AsNoTracking().AnyAsync(u => u.Id == MyUserId && u.IsActive, context.HttpContext.RequestAborted))
        {
            context.Result = new ObjectResult(new { message = "کاربر معتبر یا فعال نیست." }) { StatusCode = 403 };
            return;
        }
        await next();
    }

    protected Task<IActionResult?> DenyHrmWriteAsync(string section, string action)
        => ForbiddenUnlessAnyAsync(HrmModule, "Access", "Manage", action, section);

    /// <summary>Fail-closed gate for shared calendar completeness. Returns 409 when problems exist.</summary>
    protected async Task<ConflictObjectResult?> CalendarNotReadyAsync(IEnumerable<int> personIds, string? fromDate, string? toDate, CancellationToken ct)
    {
        var problems = await HrWorkCalendarService.GetAttendanceRangeProblemsAsync(_db, personIds, fromDate, toDate, ct);
        return problems == null
            ? null
            : new ConflictObjectResult(new { message = "تقویم عمومی منابع انسانی برای این بازه کامل نیست.", problems });
    }

    /// <summary>Race-safe backstop: engine threw because a calendar problem appeared after preflight.</summary>
    protected static IActionResult CalendarConflict(Exception ex)
        => new ConflictObjectResult(new { message = ex.Message, problems = (ex as HrWorkCalendarService.WorkCalendarNotConfiguredException)?.Problems });
}
