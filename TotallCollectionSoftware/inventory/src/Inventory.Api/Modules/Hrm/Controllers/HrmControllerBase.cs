using Inventory.Api.Controllers;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>HRM authorization plus temporary fail-closed gate for routes not yet branch-scoped.</summary>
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

    /// <summary>During migration, branch users may access only explicitly reviewed read endpoints.</summary>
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
        if (user.IsInRole("Admin")) { await next(); return; }
        var descriptor = context.ActionDescriptor as ControllerActionDescriptor;
        var reviewed = descriptor != null && context.HttpContext.Request.Method == "GET" &&
            ((descriptor.ControllerTypeInfo.AsType() == typeof(HrBaseController) && descriptor.MethodInfo.Name == nameof(HrBaseController.Branches)) ||
             (descriptor.ControllerTypeInfo.AsType() == typeof(HrPersonnelController) && descriptor.MethodInfo.Name == nameof(HrPersonnelController.List)));
        if (!reviewed)
        {
            context.Result = new ObjectResult(new { message = "این بخش تا تکمیل کنترل دسترسی شعب برای کاربران شعب موقتاً بسته است." }) { StatusCode = 403 };
            return;
        }
        await next();
    }

    /// <summary>Apply as part of the data query, not a cached UI filter. Empty grants deny all branch rows.</summary>
    protected IQueryable<int> AllowedBranchIds =>
        from grant in _db.HrmUserBranchGrants.AsNoTracking()
        join branch in _db.HrmBaseBranches.AsNoTracking() on grant.BranchId equals branch.Id
        where grant.UserId == MyUserId && branch.IsActive
        select branch.Id;

    protected Task<IActionResult?> DenyHrmWriteAsync(string section, string action)
        => ForbiddenUnlessAnyAsync(HrmModule, "Access", "Manage", action, section);

    /// <summary>Fail-closed gate for branch calendar completeness. Returns 409 when problems exist.</summary>
    protected async Task<ConflictObjectResult?> CalendarNotReadyAsync(IEnumerable<int> personIds, string? fromDate, string? toDate, CancellationToken ct)
    {
        var problems = await HrBranchCalendarService.GetAttendanceRangeProblemsAsync(_db, personIds, fromDate, toDate, ct);
        return problems == null
            ? null
            : new ConflictObjectResult(new { message = "تقویم مستقل شعب برای این بازه کامل نیست.", problems });
    }

    /// <summary>Race-safe backstop: engine threw because a calendar problem appeared after preflight.</summary>
    protected static IActionResult CalendarConflict(Exception ex)
        => new ConflictObjectResult(new { message = ex.Message, problems = (ex as HrBranchCalendarService.BranchCalendarNotConfiguredException)?.Problems });
}
