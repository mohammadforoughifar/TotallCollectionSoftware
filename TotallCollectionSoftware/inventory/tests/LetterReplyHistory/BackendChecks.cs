using System.Text.Json;
using Inventory.Api.Data;
using Inventory.Api.Services;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LetterReplyTests;

public static class BackendChecks
{
    private static Action<bool, string> check = null!;
    private static string J(object value) => JsonSerializer.Serialize(value);
    private static async Task Reject<T>(Func<Task> work, string label) where T : Exception
    {
        try { await work(); check(false, label); }
        catch (T) { check(true, label); }
    }
    private static AddLetterReplyDto Follow(long parent, string text, bool publicReply = true, Guid? key = null)
        => new() { ParentReplyId = parent, Text = text, ShowForAll = publicReply, RequestId = key ?? Guid.NewGuid() };
    public static async Task Run(Action<bool, string> verify, string artifacts)
    {
        check = verify;
        await Schema();
        foreach (var (kind, source, type) in new[] { ("inner", 101, 1), ("outgoing", 201, 2), ("incoming", 301, 3) })
            await Conversation(kind, source, type, artifacts);
        await PagingAndScope(artifacts);
        await Controllers(artifacts);
        await Atomicity();
        await Concurrency(artifacts);
    }
    private static async Task Schema()
    {
        await using var h = new Harness(); await h.SeedAsync();
        // Simulate an existing pre-feature database; all legacy source tables survive.
        await h.Db.Database.ExecuteSqlRawAsync("DROP TABLE LetterReplies;");
        await LetterReplySchemaV1.EnsureAsync(h.Db);
        var legacy = await h.Db.LetterReplies.AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        check(legacy.Count == 6 && legacy.All(x => x.IsLegacy), "SQLite old-database upgrade preserves one available answer per referral");
        check(legacy.All(x => x.AuthorUserId == 3 && x.AddresseeUserId == 2 && !x.ShowForAll), "Backfill private audience is responder and direct referrer, not letter creator");
        check(legacy.Count(x => x.CreatedAt == null) == 3, "Backfill preserves unknown timestamps as null");
        check(legacy.Where(x => x.CreatedAt != null).All(x => x.CreatedAt == new DateTime(2025, 2, 3, 12, 13, 14)), "Backfill retains real legacy timestamps exactly");
        var snapshot = J(legacy);
        await LetterReplySchemaV1.EnsureAsync(h.Db); await LetterReplySchemaV1.EnsureAsync(h.Db);
        check(J(await h.Db.LetterReplies.AsNoTracking().OrderBy(x => x.Id).ToListAsync()) == snapshot, "Repeated SQLite upgrade neither duplicates nor rewrites history");
        var sourceCount = await h.Db.LetterSources.CountAsync();
        check(sourceCount == 6 && await h.Db.Erjas.CountAsync() == 30, "Upgrade does not remove legacy sources or referrals");
        var e = await h.Db.Erjas.SingleAsync(x => x.ErjaId == 1013);
        e.Answer = "  " + new string('ژ', 4100) + "  "; e.DateAnswer = null;
        await h.Db.SaveChangesAsync(); await LetterReplySchemaV1.EnsureAsync(h.Db);
        var longLegacy = await h.Db.LetterReplies.SingleAsync(x => x.ErjaId == 1013);
        check(longLegacy.Text == e.Answer && longLegacy.CreatedAt == null, "Legacy import does not trim, truncate or invent dates");
        var key = Guid.NewGuid();
        await h.Erja.AnswerAsync(1013, new() { Answer = "پاسخ بعدی", RequestId = key, ShowForAll = true }, 4, "", 1);
        await LetterReplySchemaV1.EnsureAsync(h.Db);
        check(await h.Db.LetterReplies.CountAsync(x => x.ErjaId == 1013) == 2, "Post-answer startup does not import the compatibility snapshot twice");
        var model = h.Db.Model.FindEntityType(typeof(LetterReply))!;
        check(model.GetIndexes().Any(i => i.IsUnique && i.Properties.Select(p => p.Name).SequenceEqual(new[] { "AuthorUserId", "RequestKey" })), "Model has per-author unique idempotency key");
        check(model.GetForeignKeys().All(f => f.DeleteBehavior == DeleteBehavior.Restrict), "History has no cascading source/referral/parent deletion");
        check(model.GetIndexes().Any(i => i.Properties.Select(p => p.Name).SequenceEqual(new[] { "SourceId", "CreatedAt", "Id" })), "Chronological seek pagination has a matching source/date/id index");
    }
    private static async Task Conversation(string kind, int source, int type, string artifacts)
    {
        await using var h = new Harness(); await h.SeedAsync(); await LetterReplySchemaV1.EnsureAsync(h.Db);
        var legacy = (await h.Service.GetPageAsync(kind, source, 3)).Items.Single();
        var historyBefore = J(await h.Db.LetterReplies.AsNoTracking().Where(x => x.SourceId == source).ToListAsync());
        foreach (int viewer in new[] { 1, 4, 5, 7, 8 })
        {
            var page = await h.Service.GetPageAsync(kind, source, viewer, privilegedLetterRead: true, canWriteModule: true);
            check(page.Items.Count == 0 && !page.HasOlder && page.BeforeId == null, $"{kind}: private legacy response/metadata absent for viewer {viewer}, even with letter override");
        }
        check((await h.Service.GetPageAsync(kind, source, 2)).Items.Single().Id == legacy.Id, $"{kind}: direct referrer sees private legacy response");
        var own = await h.Service.GetPageAsync(kind, source, 3, canWriteModule: true);
        check(own.CanReply && own.AnswerErjaId == source * 10 + 4, $"{kind}: answered recipients can submit another root response");
        await Reject<UnauthorizedAccessException>(() => h.Erja.AnswerAsync(Harness.ErjaId(source), new() { Answer = "forged" }, 1, "", type), $"{kind}: creator cannot impersonate referral recipient");
        await Reject<UnauthorizedAccessException>(() => h.Erja.AnswerAsync(Harness.ErjaId(source), new() { Answer = "wrong module" }, 3, "", type == 1 ? 2 : 1), $"{kind}: root answer rejects wrong module/source type");
        await Reject<InvalidOperationException>(() => h.Erja.AnswerAsync(Harness.ErjaId(source), new() { Answer = "  " }, 3, "", type), $"{kind}: blank root rejected");
        await Reject<InvalidOperationException>(() => h.Erja.AnswerAsync(Harness.ErjaId(source), new() { Answer = new string('a', 4001) }, 3, "", type), $"{kind}: root length bound enforced");
        await Reject<InvalidOperationException>(() => h.Erja.AnswerAsync(Harness.ErjaId(source), new() { Answer = "bad approval", TypeTaeed = 99 }, 3, "", type), $"{kind}: invalid workflow action rejected");
        var follow = Follow(legacy.Id, "ادامهٔ خصوصی از فرستنده", publicReply: true);
        var senderReply = await h.Service.AddFollowUpAsync(kind, source, follow, 2, "");
        check(!senderReply.ShowForAll && senderReply.AuthorUserId == 2 && senderReply.AddresseeUserId == 3 && senderReply.ParentReplyId == legacy.Id, $"{kind}: sender can continue; public flag cannot widen private parent");
        check(senderReply.ParentExcerpt == legacy.Text && senderReply.ParentAuthorName == legacy.AuthorName, $"{kind}: authorized parent quote included");
        var duplicate = await h.Service.AddFollowUpAsync(kind, source, follow, 2, "");
        check(duplicate.Id == senderReply.Id && h.Notify.Sent.Count == 1, $"{kind}: retried thread request returns same row without duplicate notification");
        var next = await h.Service.AddFollowUpAsync(kind, source, Follow(senderReply.Id, "ادامهٔ پاسخ", true), 3, "");
        check(!next.ShowForAll && next.AddresseeUserId == 2, $"{kind}: private audience inherited at deeper levels");
        var workflow = await h.Db.Erjas.AsNoTracking().SingleAsync(x => x.ErjaId == Harness.ErjaId(source));
        check(workflow.Answer == legacy.Text && workflow.TypeTaeed == 1 && workflow.DateAnswer == legacy.CreatedAt, $"{kind}: follow-up does not mutate workflow answer/approval/time");
        await Reject<UnauthorizedAccessException>(() => h.Service.AddFollowUpAsync(kind, source, Follow(legacy.Id, "intrusion"), 4, ""), $"{kind}: another participant cannot guess private parent");
        await Reject<UnauthorizedAccessException>(() => h.Service.AddFollowUpAsync(kind, source, Follow(legacy.Id, "admin intrusion"), 5, ""), $"{kind}: unrelated admin has no private reply or write override");
        await Reject<UnauthorizedAccessException>(() => h.Service.AddFollowUpAsync(kind, source + 1, Follow(legacy.Id, "foreign"), 3, ""), $"{kind}: cross-letter parent rejected");
        await Reject<InvalidOperationException>(() => h.Service.AddFollowUpAsync(kind, source, Follow(legacy.Id, "invalid key", key: Guid.Empty), 3, ""), $"{kind}: thread requires an idempotency key");
        await Reject<InvalidOperationException>(() => h.Service.AddFollowUpAsync(kind, source, Follow(legacy.Id, "modified retry", key: follow.RequestId), 2, ""), $"{kind}: conflicting request-key reuse rejected");
        var request = new AnswerErjaDto { Answer = "  پاسخ عمومی تازه  ", ShowForAll = true, TypeTaeed = 2, RequestId = Guid.NewGuid() };
        await h.Erja.AnswerAsync(Harness.ErjaId(source), request, 3, "", type);
        var sentCount = h.Notify.Sent.Count;
        await h.Erja.AnswerAsync(Harness.ErjaId(source), request, 3, "", type);
        var all = await h.Service.GetPageAsync(kind, source, 3);
        check(all.Items.Count == 4 && all.Items.Last().Text == "پاسخ عمومی تازه", $"{kind}: new root appends and trims without replacing earlier messages");
        check(h.Notify.Sent.Count == sentCount && h.Notify.Sent.Last().UserId == 2, $"{kind}: root retry deduplicated and private notifications only address direct referrer");
        var publicPage = await h.Service.GetPageAsync(kind, source, 1);
        check(publicPage.Items.Count == 1 && publicPage.Items[0].ShowForAll && !J(publicPage).Contains("پیشین"), $"{kind}: later public root does not expose earlier private history");
        var publicId = publicPage.Items[0].Id;
        var narrowed = await h.Service.AddFollowUpAsync(kind, source, Follow(publicId, "پرسش خصوصی نویسنده", false), 1, "");
        check(!narrowed.ShowForAll && narrowed.AddresseeUserId == 3 && narrowed.ParentReplyId == publicId, $"{kind}: public parent can narrow to author plus respondent");
        check(!(await h.Service.GetPageAsync(kind, source, 2)).Items.Any(x => x.Id == narrowed.Id), $"{kind}: direct referrer of another branch cannot read narrowed conversation");
        await h.Erja.AnswerAsync(source * 10 + 4, new() { Answer = "پیام به ارجاع‌دهندهٔ مستقیم", RequestId = Guid.NewGuid() }, 3, "", type);
        var directOnly = (await h.Service.GetPageAsync(kind, source, 10, canWriteModule: true)).Items.Last();
        var directResponse = await h.Service.AddFollowUpAsync(kind, source, Follow(directOnly.Id, "ادامه توسط ارجاع‌دهنده", true), 10, "");
        check(!directResponse.ShowForAll && directResponse.AddresseeUserId == 3, $"{kind}: sender-only participant (not creator/recipient/admin) can continue own private branch");
        var preserved = await h.Db.LetterReplies.AsNoTracking().SingleAsync(x => x.Id == legacy.Id);
        check(preserved.Text == legacy.Text && preserved.CreatedAt == legacy.CreatedAt && !preserved.ShowForAll && preserved.TypeTaeed == 1, $"{kind}: original history text/date/privacy/approval are immutable across new writes");
        var renamed = await h.Db.Users.SingleAsync(u => u.Id == 3); renamed.FirstName = "نام جدید"; await h.Db.SaveChangesAsync();
        check((await h.Service.GetPageAsync(kind, source, 2)).Items.Single(x => x.Id == legacy.Id).AuthorName == legacy.AuthorName, $"{kind}: history keeps author name snapshot after rename");
        h.Sql.Commands.Clear(); await h.Service.GetPageAsync(kind, source, 3, canWriteModule: true);
        check(h.Sql.Commands.Count <= 3 && h.Sql.Commands.All(sql => !sql.Contains("Signature") && !sql.Contains("Description") && !sql.Contains("AppAttachments")), $"{kind}: independent bounded history avoids bodies/attachments/signature bytes");
        await File.WriteAllTextAsync(Path.Combine(artifacts, kind + "-history.sql"), string.Join("\n\n-- NEXT COMMAND\n", h.Sql.Commands));
        check(h.Notify.Broadcasts.All(x => x == (kind == "inner" ? "letters" : kind + "-letters")), $"{kind}: change notifications contain only module scope");
        check(h.Notify.Sent.All(x => x.Link == (kind == "incoming" ? $"incoming-letters?open={source}" : $"{(kind == "inner" ? "letters" : "outgoing-letters")}/view/{source}")), $"{kind}: notification deep links retain module routes");
        // Latest legacy projection is now public; switch it private, then verify all aliases.
        await h.Erja.AnswerAsync(Harness.ErjaId(source), new() { Answer = "LATEST-PRIVATE-SECRET", TypeTaeed = 2, RequestId = Guid.NewGuid() }, 3, "", type);
        var tree = await h.Erja.GetGardeshTreeAsync(source, 5, true);
        static IEnumerable<ErjaTreeNodeDto> Flatten(IEnumerable<ErjaTreeNodeDto> nodes) => nodes.SelectMany(n => new[] { n }.Concat(Flatten(n.Children)));
        var node = Flatten(tree).Single(x => x.ErjaId == Harness.ErjaId(source));
        check(node.Answer == "" && node.DateAnswer == null && node.TypeTaeed == 0 && !J(tree).Contains("LATEST-PRIVATE-SECRET"), $"{kind}: circulation admin response masks text plus reply metadata before serialization");
        if (kind == "incoming")
        {
            var detail = (await h.Incoming.GetDetailAsync(source, 5, true, true, true))!;
            var hidden = detail.Erjas.Single(x => x.ErjaId == Harness.ErjaId(source));
            check(hidden.Answer == "" && hidden.MatnPasokh == "" && hidden.DateAnswer == null && hidden.DatePasokh == null && hidden.TypeTaeed == 0 && !J(detail).Contains("LATEST-PRIVATE-SECRET"), "Incoming detail and aliased ErjaHistory cannot leak private replies to admin/secretariat");
            var ownDetail = (await h.Incoming.GetDetailAsync(source, 3, false))!;
            check(ownDetail.ActiveErjaId.HasValue && ownDetail.Erjas.Single(x => x.ErjaId == Harness.ErjaId(source)).Answer == "LATEST-PRIVATE-SECRET", "Incoming answered referral stays answerable and actual respondent sees latest private text");
        }
    }
    private static async Task PagingAndScope(string artifacts)
    {
        await using var h = new Harness(); await h.SeedAsync(false);
        var date = new DateTime(2024, 1, 1);
        var seeds = Enumerable.Range(0, 96).Select(i => new LetterReply
        {
            SourceId = 101, ErjaId = 1012, AuthorUserId = 3, AddresseeUserId = 2, AuthorName = "نویسنده", AddresseeName = "مخاطب",
            Text = "message-" + i, ShowForAll = i % 3 == 0, RequestKey = "seed:" + i,
            CreatedAt = i % 11 == 0 ? null : date.AddMinutes((95 - i) / 2)
        }).ToList();
        h.Db.LetterReplies.AddRange(seeds); await h.Db.SaveChangesAsync();
        var expected = seeds.Where(x => x.ShowForAll).OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Select(x => x.Id).ToArray();
        var seen = new List<long>(); long? cursor = null;
        do
        {
            var page = await h.Service.GetPageAsync("inner", 101, 1, beforeId: cursor, pageSize: 7);
            check(page.Items.All(x => x.ShowForAll) && page.Items.Count <= 7, "Paging filters private rows before each bounded page");
            seen.AddRange(page.Items.AsEnumerable().Reverse().Select(x => x.Id)); cursor = page.HasOlder ? page.BeforeId : null;
        } while (cursor.HasValue);
        check(seen.SequenceEqual(expected) && seen.Distinct().Count() == expected.Length, "Seek paging covers all visible rows exactly once, including null/equal/imported timestamps");
        check((await h.Service.GetPageAsync("inner", 101, 3, pageSize: 9999)).Items.Count == 50, "Page size cannot exceed fifty");
        check((await h.Service.GetPageAsync("inner", 101, 3, pageSize: -10)).Items.Count == 1, "Negative page size clamped safely");
        await Reject<UnauthorizedAccessException>(() => h.Service.GetPageAsync("inner", 101, 1, beforeId: seeds.First(x => !x.ShowForAll).Id), "Guessed private cursor rejected without exposing metadata");
        await Reject<UnauthorizedAccessException>(() => h.Service.GetPageAsync("inner", 102, 1, beforeId: seeds[0].Id), "Cross-letter cursor rejected");
        await Reject<UnauthorizedAccessException>(() => h.Service.GetPageAsync("inner", 101, 6), "Read permission alone does not grant unrelated source access");
        await Reject<UnauthorizedAccessException>(() => h.Service.GetPageAsync("incoming", 101, 3, true), "Wrong source-kind history rejected even for privileged viewers");
        var hidden = seeds.First(x => !x.ShowForAll);
        h.Db.LetterReplies.Add(new() { SourceId = 101, ErjaId = 1012, AuthorUserId = 4, AddresseeUserId = 1, Text = "VISIBLE-CORRUPT-LINK", ShowForAll = true, ParentReplyId = hidden.Id, CreatedAt = DateTime.Now, RequestKey = "bad-parent-link" });
        await h.Db.SaveChangesAsync();
        var protectedQuote = (await h.Service.GetPageAsync("inner", 101, 1)).Items.Single(x => x.Text == "VISIBLE-CORRUPT-LINK");
        check(protectedQuote.ParentReplyId == null && protectedQuote.ParentExcerpt == null && protectedQuote.ParentAuthorName == null, "Defensive parent projection hides private parent ID, author and text even for malformed imported links");
        h.Db.HiddenSourceId = 101;
        await Reject<UnauthorizedAccessException>(() => h.Service.GetPageAsync("inner", 101, 3, true), "History respects source query filters; no IgnoreQueryFilters bypass");
        h.Db.HiddenSourceId = 0;
        var source = await h.Db.LetterSources.SingleAsync(x => x.Id == 101); source.IsDelete = true; await h.Db.SaveChangesAsync();
        await Reject<UnauthorizedAccessException>(() => h.Service.GetPageAsync("inner", 101, 3, true), "Deleted source denies even private participants");
        source.IsDelete = false; var inner = await h.Db.InnerLetters.SingleAsync(x => x.Id == 101); inner.IsDelete = true; await h.Db.SaveChangesAsync();
        await Reject<UnauthorizedAccessException>(() => h.Service.GetPageAsync("inner", 101, 3, true), "Deleted letter denies even privileged history read");
        inner.IsDelete = false; await h.Db.SaveChangesAsync();
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Reject<OperationCanceledException>(() => h.Service.GetPageAsync("inner", 101, 3, ct: cancellation.Token), "History query honors cancellation");
        await File.WriteAllTextAsync(Path.Combine(artifacts, "visible-pagination.json"), J(new { expected, actual = seen }));
    }
    private static async Task Controllers(string artifacts)
    {
        await using var h = new Harness(); await h.SeedAsync(); await LetterReplySchemaV1.EnsureAsync(h.Db);
        var privateParent = await h.Db.LetterReplies.AsNoTracking().SingleAsync(x => x.SourceId == 301);
        var admin = h.Controller(5, "Admin");
        var adminRead = (OkObjectResult)await admin.Read("incoming", 301, null, default);
        check(((LetterReplyPageDto)adminRead.Value!).Items.Count == 0 && !((LetterReplyPageDto)adminRead.Value!).CanReply, "Controller admin may view letter but not private history or compose without participation");
        check(await admin.Reply("incoming", 301, Follow(privateParent.Id, "admin")) is NotFoundObjectResult, "Controller denies unrelated admin write");
        var secretariat = h.Controller(8);
        var secretRead = (OkObjectResult)await secretariat.Read("incoming", 301, null, default);
        check(((LetterReplyPageDto)secretRead.Value!).Items.Count == 0 && !((LetterReplyPageDto)secretRead.Value!).CanReply, "Outgoing-secretariat permission can open incoming history without private bypass");
        check(await secretariat.Reply("incoming", 301, Follow(privateParent.Id, "secretary")) is ObjectResult { StatusCode: 403 }, "Secretariat-only read does not grant module write permission");
        check(await h.Controller(9).Read("incoming", 301, null, default) is ObjectResult { StatusCode: 403 }, "Incoming participant lacking incoming Read cannot use another module permission");
        var outgoingRead = await h.Controller(9).Read("outgoing", 201, null, default);
        check(outgoingRead is OkObjectResult { Value: LetterReplyPageDto { CanReply: false } }, "Outgoing participant preserves existing detail read exception, but cannot write without module Read");
        check(await h.Controller(9).Reply("outgoing", 201, Follow(privateParent.Id, "x")) is ObjectResult { StatusCode: 403 }, "Outgoing source participant needs module Read to reply");
        check(await h.Controller(6).Read("inner", 101, null, default) is NotFoundObjectResult, "Unrelated module reader cannot enumerate a letter's history");
        check(await h.Controller(0).Read("inner", 101, null, default) is NotFoundResult, "No positive authenticated identity yields no history");
        check(await h.Controller(3).Read("invalid", 101, null, default) is NotFoundResult, "Unsupported kind rejected");
        var senderResult = (OkObjectResult)await h.Controller(2).Reply("incoming", 301, Follow(privateParent.Id, "پاسخ فرستنده"));
        check(senderResult.Value is LetterReplyDto { ShowForAll: false, AddresseeUserId: 3 }, "Authorized controller reply is server-resolved private DTO");
        var recipientResult = (OkObjectResult)await h.Controller(3).Read("incoming", 301, null, default);
        var output = J(recipientResult.Value!); await File.WriteAllTextAsync(Path.Combine(artifacts, "controller-visible.json"), output);
        check(!output.Contains("RequestKey") && !output.Contains("Password") && !output.Contains("Signature"), "History serialization omits internal request keys and unrelated user data");
        var type = typeof(Inventory.Api.Controllers.Office.LetterRepliesController);
        check(type.GetCustomAttributes(typeof(ResponseCacheAttribute), true).Cast<ResponseCacheAttribute>().Single().NoStore, "History endpoint explicitly disables response caching");
        check(type.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true).Any(), "Shared controller inherits authentication requirement");
    }
    private static async Task Atomicity()
    {
        await using var h = new Harness(); await h.SeedAsync(); await LetterReplySchemaV1.EnsureAsync(h.Db);
        await h.Db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_reply BEFORE INSERT ON LetterReplies WHEN NEW.Text='FAIL-INSERT' BEGIN SELECT RAISE(ABORT,'synthetic failure'); END;");
        var before = J(await h.Db.Erjas.AsNoTracking().SingleAsync(x => x.ErjaId == 1012));
        await Reject<DbUpdateException>(() => h.Erja.AnswerAsync(1012, new() { Answer = "FAIL-INSERT", ShowForAll = true, TypeTaeed = 2, RequestId = Guid.NewGuid() }, 3, "", 1), "Storage failure rejects root answer");
        h.Db.ChangeTracker.Clear();
        check(J(await h.Db.Erjas.AsNoTracking().SingleAsync(x => x.ErjaId == 1012)) == before, "History failure atomically rolls back workflow snapshot");
        var key = Guid.NewGuid(); var request = new AnswerErjaDto { Answer = "COMMITTED-BEFORE-NETWORK-FAILURE", RequestId = key };
        h.Notify.FailSend = true;
        await Reject<InvalidOperationException>(() => h.Erja.AnswerAsync(1012, request, 3, "", 1), "Synthetic notification failure occurs after durable commit");
        h.Notify.FailSend = false; await h.Erja.AnswerAsync(1012, request, 3, "", 1);
        check(await h.Db.LetterReplies.CountAsync(x => x.RequestKey == "request:" + key.ToString("N")) == 1, "Ambiguous response retry does not append twice");
        var old = await h.Db.Erjas.SingleAsync(x => x.ErjaId == 1013); old.Answer = "LATE-IMPORTED-ANSWER"; old.DateAnswer = null; old.ShowForAll = false;
        await h.Db.SaveChangesAsync();
        await h.Erja.AnswerAsync(1013, new() { Answer = "AFTER-LATE-IMPORT", RequestId = Guid.NewGuid() }, 4, "", 1);
        var late = await h.Db.LetterReplies.AsNoTracking().Where(x => x.ErjaId == 1013).ToListAsync();
        check(late.Count == 2 && late.Single(x => x.IsLegacy).CreatedAt == null && late.Any(x => x.Text == "LATE-IMPORTED-ANSWER"), "Write path also preserves a late imported legacy snapshot before append");
        await h.Db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=OFF; DELETE FROM Users WHERE Id=3; PRAGMA foreign_keys=ON;");
        check((await h.Service.GetPageAsync("inner", 101, 2)).Items.Any(x => x.Text == "COMMITTED-BEFORE-NETWORK-FAILURE" && x.AuthorName.Length > 0), "Direct referrer can still read stored author snapshot when the historical author row is absent");
    }
    private static async Task Concurrency(string artifacts)
    {
        var path = Path.Combine(artifacts, "concurrency.sqlite"); File.Delete(path);
        var cs = "Data Source=" + path;
        await using (var seed = new Harness(cs)) { await seed.SeedAsync(false); await LetterReplySchemaV1.EnsureAsync(seed.Db); }
        var gate = new SaveBarrier();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(cs).AddInterceptors(gate).Options;
        await using var a = new AppDbContext(options); await using var b = new AppDbContext(options);
        var dto = new AnswerErjaDto { Answer = "SAME-CONCURRENT-ROOT", RequestId = Guid.NewGuid(), ShowForAll = true };
        await Task.WhenAll(new LetterReplyService(a, new Notifications()).AddAnswerAsync(1012, dto, 3, "", 1),
            new LetterReplyService(b, new Notifications()).AddAnswerAsync(1012, dto, 3, "", 1));
        await using var verify = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(cs).Options);
        check(await verify.LetterReplies.CountAsync(x => x.Text == dto.Answer) == 1, "Concurrent identical root submissions converge to exactly one history row");
        check((await verify.Erjas.SingleAsync(x => x.ErjaId == 1012)).Answer == dto.Answer, "Concurrent retry leaves workflow snapshot consistent");
        var parent = await verify.LetterReplies.SingleAsync();
        gate = new SaveBarrier(); options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(cs).AddInterceptors(gate).Options;
        await using var c = new AppDbContext(options); await using var d = new AppDbContext(options);
        var follow = Follow(parent.Id, "SAME-CONCURRENT-FOLLOW");
        var results = await Task.WhenAll(new LetterReplyService(c, new Notifications()).AddFollowUpAsync("inner", 101, follow, 2, ""),
            new LetterReplyService(d, new Notifications()).AddFollowUpAsync("inner", 101, follow, 2, ""));
        check(results[0].Id == results[1].Id && await verify.LetterReplies.CountAsync(x => x.Text == follow.Text) == 1, "Concurrent identical threaded submissions return the same committed ID");
        var legacy = await verify.Erjas.SingleAsync(x => x.ErjaId == 1013);
        legacy.Answer = "LEGACY-AT-CONCURRENT-IMPORT"; legacy.DateAnswer = null;
        await verify.SaveChangesAsync();
        gate = new SaveBarrier(); options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(cs).AddInterceptors(gate).Options;
        await using var e = new AppDbContext(options); await using var f = new AppDbContext(options);
        await Task.WhenAll(
            new LetterReplyService(e, new Notifications()).AddAnswerAsync(1013, new() { Answer = "CONCURRENT-DISTINCT-A", RequestId = Guid.NewGuid() }, 4, "", 1),
            new LetterReplyService(f, new Notifications()).AddAnswerAsync(1013, new() { Answer = "CONCURRENT-DISTINCT-B", RequestId = Guid.NewGuid() }, 4, "", 1));
        var raceRows = await verify.LetterReplies.AsNoTracking().Where(x => x.ErjaId == 1013).ToListAsync();
        check(raceRows.Count == 3 && raceRows.Any(x => x.Text == "CONCURRENT-DISTINCT-A") && raceRows.Any(x => x.Text == "CONCURRENT-DISTINCT-B"), "Concurrent different responses both survive instead of overwriting one another");
        check(raceRows.Count(x => x.IsLegacy) == 1 && raceRows.Single(x => x.IsLegacy).CreatedAt == null, "Concurrent late-legacy preservation inserts exactly one original snapshot with unknown date intact");
    }
    private sealed class SaveBarrier : SaveChangesInterceptor
    {
        private int arrivals;
        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken ct = default)
        { if (Interlocked.Increment(ref arrivals) == 2) released.TrySetResult(); await released.Task.WaitAsync(TimeSpan.FromSeconds(10), ct); return result; }
    }
}
