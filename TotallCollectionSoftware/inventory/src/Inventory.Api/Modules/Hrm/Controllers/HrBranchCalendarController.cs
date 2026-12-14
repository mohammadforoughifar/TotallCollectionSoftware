using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>Compatibility endpoint: retired feature. Existing database history is never modified.</summary>
[ApiController]
[Route("api/hrm/branch-calendar")]
public sealed class HrBranchCalendarController(HrmDbContext db, AppDbContext app) : HrmControllerBase(db, app)
{
    [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE")]
    [Route("{**path}")]
    public IActionResult Retired() => StatusCode(StatusCodes.Status410Gone, new
    {
        code = "HRM_BRANCH_FEATURE_RETIRED",
        message = "چندشعبه‌ای غیرفعال شده است؛ دسترسی‌ها با مجوزهای عادی HRM و محاسبات با تقویم عمومی انجام می‌شوند. اطلاعات قبلی حذف نشده‌اند.",
        calendarUrl = "/hrm/base?tab=cal"
    });
}
