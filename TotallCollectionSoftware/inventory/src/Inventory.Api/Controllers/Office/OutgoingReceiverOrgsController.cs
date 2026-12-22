using Inventory.Api.Data;
using Inventory.Api.Services;
using Inventory.Api.Services.Office.Outgoing;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace Inventory.Api.Controllers.Office;

/// <summary>
/// فهرست شخصی «سازمان‌های مقصد» در فرم نامه صادره.
/// همهٔ عملیات فقط روی فهرست کاربر جاری است؛ مجوزها همان مجوزهای پیش‌نویس نامه صادره‌اند.
/// </summary>
[Route("api/outgoing-letters/receiver-orgs")]
public class OutgoingReceiverOrgsController : RbacControllerBase
{
    private const string Module = "OutgoingLetters";
    private readonly IOutgoingReceiverOrgService _orgs;

    public OutgoingReceiverOrgsController(AppDbContext db, IOutgoingReceiverOrgService orgs) : base(db) => _orgs = orgs;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int skip = 0, [FromQuery] int? take = null)
    {
        if (await ForbiddenUnlessAsync(Module, "Read") is { } forbid) return forbid;
        return Ok(await Paging.ResultAsync(request => _orgs.GetMineAsync(MyUserId, request), skip, take));
    }

    [HttpPost]
    public async Task<IActionResult> Add([FromBody] AddOutgoingReceiverOrgDto dto)
    {
        if (await ForbiddenUnlessAsync(Module, "Create") is { } forbid) return forbid;
        return Ok(await _orgs.AddAsync(dto.Title, MyUserId));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (await ForbiddenUnlessAsync(Module, "Create") is { } forbid) return forbid;
        await _orgs.DeleteAsync(id, MyUserId);
        return Ok(new { message = "سازمان از فهرست شما حذف شد." });
    }
}
