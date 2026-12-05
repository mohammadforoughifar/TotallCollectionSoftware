using Inventory.Api.Data;
using Inventory.Api.Services;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers.Office;

/// <summary>Shared, viewer-filtered conversation for the three letter modules.</summary>
[Route("api/letter-replies/{kind}/{sourceId:int}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LetterRepliesController(AppDbContext db, LetterReplyService replies) : RbacControllerBase(db)
{
    [HttpGet]
    public async Task<IActionResult> Read(string kind, int sourceId, [FromQuery] long? beforeId, CancellationToken cancellationToken)
    {
        var module = LetterReplyService.Module(kind);
        if (module == null || MyUserId <= 0) return NotFound();
        var moduleRead = await HasAsync(module, "Read");
        var manager = await HasAsync(module, "Delete");
        var secretariat = kind != "inner" && (manager || await HasAsync(module, "Dabirkhane"));
        if (kind == "incoming") secretariat |= await HasAsync("OutgoingLetters", "Dabirkhane");
        var access = await replies.GetAccessAsync(kind, sourceId, MyUserId, manager || secretariat, cancellationToken);
        // Match existing detail gates: inner requires Read; incoming also allows
        // unified secretariat; outgoing additionally permits its actual participants.
        var moduleAllowed = moduleRead || (kind == "incoming" && secretariat)
            || (kind == "outgoing" && (secretariat || manager || access.IsParticipant));
        if (!moduleAllowed) return StatusCode(403, new { message = "شما به این بخش دسترسی ندارید." });
        if (!access.CanView) return NotFound(new { message = "نامه پیدا نشد یا اجازهٔ مشاهدهٔ آن را ندارید." });
        try
        {
            // The broad letter flag is not part of the message-visibility predicate.
            return Ok(await replies.GetPageAsync(kind, sourceId, MyUserId, manager || secretariat, moduleRead, beforeId, ct: cancellationToken));
        }
        catch (UnauthorizedAccessException) { return NotFound(new { message = "نامه یا موقعیت پاسخ‌ها در دسترس نیست." }); }
    }

    [HttpPost]
    public async Task<IActionResult> Reply(string kind, int sourceId, [FromBody] AddLetterReplyDto dto)
    {
        var module = LetterReplyService.Module(kind);
        if (module == null || MyUserId <= 0) return NotFound();
        // Same module permission as existing answer actions; broad manager or
        // secretariat letter visibility alone never grants conversation write access.
        if (await ForbiddenUnlessAsync(module, "Read") is { } forbid) return forbid;
        var name = await Db.Users.AsNoTracking().Where(u => u.Id == MyUserId)
            .Select(u => ((u.FirstName ?? "") + " " + (u.LastName ?? "")).Trim() == ""
                ? u.Username : ((u.FirstName ?? "") + " " + (u.LastName ?? "")).Trim()).FirstOrDefaultAsync();
        try { return Ok(await replies.AddFollowUpAsync(kind, sourceId, dto, MyUserId, name ?? MyUsername)); }
        catch (UnauthorizedAccessException) { return NotFound(new { message = "نامه یا پاسخ موردنظر در دسترس نیست." }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
