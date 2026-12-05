using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Inventory.Api.Data;
using Inventory.Client.Pages.Office.Letters.Outgoing;
using Inventory.Client.Services;
using Inventory.Client.Shared;
using Inventory.Shared.Dtos;
using LetterDetailTests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ApiOutgoing = Inventory.Api.Services.Office.Outgoing.OutgoingLetterService;
using Probe = LetterDetailTests.Probe;

namespace OutgoingSentRecipientTests;

public static class SelfVisibilityChecks
{
    private static LetterRecipientAvatarDto Person(int id, string? name = null) => new() { UserId = id, FullName = name ?? "کاربر " + id };
    private static string Rows(string html) => html[html.IndexOf("<div class=\"list\">", StringComparison.Ordinal)..html.IndexOf("<main", StringComparison.Ordinal)];
    private static int[] Photos(string html) => Regex.Matches(html, @"/api/auth/users/photo/(\d+)\?").Select(match => int.Parse(match.Groups[1].Value)).ToArray();
    private static string Roster(string html)
    {
        var start = html.IndexOf("<section class=\"scard outgoing-circulation-people\"", StringComparison.Ordinal);
        return start < 0 ? "" : html[start..(html.IndexOf("</section>", start, StringComparison.Ordinal) + 10)];
    }

    public static async Task Run(AppDbContext db, ApiOutgoing service, SqlRecorder sql, Action<bool, string> check, string output)
    {
        // Signing list uses its existing authorization/filter/order/page projection,
        // followed by one lightweight, page-bounded signer-identity read.
        sql.Clear();
        var signing = await service.GetSigningInboxAsync(41, null, null, 1, 50);
        check(signing.TotalCount == 2 && signing.Items.Select(item => item.LetterId).SequenceEqual(new[] { 1008, 1001 })
            && sql.Commands.Count == 3, "signing API preserves authorized pending/date order and adds one batch identity read, not per-row requests");
        check(signing.Items.All(item => item.PrimaryRecipients.Count == 0) && signing.Items[0].SignerAvatars.Select(person => person.UserId).SequenceEqual(new[] { 41, 32 })
            && signing.Items[1].SignerAvatars.Select(person => person.UserId).SequenceEqual(new[] { 41, 21 }),
            "signing API supplies all assigned co-signers while keeping unrelated primary-recipient identities out");
        check(sql.Commands.All(command => new[] { "\"Text\"", "\"PasswordHash\"", "\"PhotoPath\"", "\"SignaturePath\"", "\"Email\"" }.All(column => !command.Contains(column)))
            && db.ChangeTracker.Entries().Count() == 0, "signing metadata has no body/sensitive columns or tracked workflow changes");
        sql.Clear(); var firstPage = await service.GetSigningInboxAsync(41, null, null, 1, 1);
        check(firstPage.Items.Single().LetterId == 1008 && sql.Commands.Count == 3 && sql.Parameters.Last().Values.Contains("[1008]"),
            "signing page size one keeps constant reads and bounds identities to that page");
        sql.Clear(); var secondPage = await service.GetSigningInboxAsync(41, null, null, 2, 1);
        check(secondPage.Items.Single().LetterId == 1001 && sql.Parameters.Last().Values.Contains("[1001]") && sql.Commands.Count == 3,
            "signing page changes do not retain another page's co-signers");
        sql.Clear(); var empty = await service.GetSigningInboxAsync(41, null, null, 99, 20);
        check(empty.Items.Count == 0 && empty.TotalCount == 2 && sql.Commands.Count == 2, "empty signing pages skip the identity query");
        sql.Clear(); empty = await service.GetSigningInboxAsync(21, null, true);
        check(empty.Items.Count == 0 && sql.Commands.Count == 2, "unsigned-only filtering excludes already signed letters before identity hydration");
        var signed = await service.GetSigningInboxAsync(21, null, false);
        check(signed.Items.Single().IsSigned && signed.Items[0].SignerAvatars.Count == 2 && !signed.Items[0].CanSign,
            "signed status and permissions are unchanged; signed co-signers remain in metadata");
        var searched = await service.GetSigningInboxAsync(41, "1008", null);
        check(searched.Items.Single().LetterId == 1008 && searched.Items[0].SignerAvatars.Count == 2,
            "signing search keeps its existing number/title/destination boundary");
        sql.Clear(); var missingUser = await service.GetSigningInboxAsync(12, null, null);
        check(missingUser.Items.Count == 0 && sql.Commands.Count == 2, "a user with no assignment cannot obtain another user's signing metadata");
        var deleted = await service.GetSigningInboxAsync(29, null, null);
        check(deleted.Items.Count == 0, "deleted assignment, letter and source boundaries are preserved in signing lists");
        var clamped = await service.GetSigningInboxAsync(41, null, null, 0, 0);
        check(clamped.Page == 1 && clamped.PageSize == 20 && clamped.TotalCount == 2, "signing page normalization remains unchanged");
        var selfApi = await service.GetSigningInboxAsync(11, null, null);
        check(selfApi.Items.Single().SignerAvatars.Single().UserId == 11 && selfApi.Items[0].SenderUserId == 11,
            "sole-self signer identity stays in the API; hiding is local presentation, not lost data or authorization");
        await SigningTransportChecks.Run(signing, selfApi, check);
        sql.Clear(); await Inventory.Api.Services.Office.Outgoing.OutgoingSentRecipientReader.PopulateSignersAsync(db.OutgoingLetterSigners, Array.Empty<OutgoingLetterListItemDto>());
        check(sql.Commands.Count == 0, "signing batch helper is a no-op for an empty authorized page");

        var row = new OutgoingLetterListItemDto { SenderUserId = 31, Sender = "خود کاربر", SignersTotal = 99,
            PrimaryRecipients = new() { Person(31), Person(21) }, SignerAvatars = new() { Person(31), Person(31), Person(0), Person(-1), null! } };
        var before = JsonSerializer.Serialize(row);
        var sentGroup = OutgoingListAvatarPolicy.Create(row, true, 31);
        var signingGroup = OutgoingListAvatarPolicy.Create(row, false, 31);
        check(sentGroup.SuppressedSelf && sentGroup.People.Single().UserId == 21 && signingGroup.SuppressedSelf && signingGroup.People.Length == 0,
            "one distinct self-signer is removed across primary/author roles even with duplicates and misleading signature totals");
        check(JsonSerializer.Serialize(row) == before, "list-only policy never mutates the transport arrays or signature/status fields");
        row.SignerAvatars = Enumerable.Range(100, 20).Select(id => Person(id)).Append(Person(31)).ToList();
        row.PrimaryRecipients = Enumerable.Range(21, 20).Select(id => Person(id)).ToList();
        foreach (var sent in new[] { true, false })
        {
            var group = OutgoingListAvatarPolicy.Create(row, sent, 31);
            check(group.People.Take(3).Any(person => person.UserId == 31) && group.People.Count(person => person.UserId == 31) == 1
                && group.People.Take(3).Any(person => person.UserId == 100),
                $"{(sent ? "sent" : "signing")}: current signer at the end of a large list is visible with a co-signer, exactly once");
        }
        row.SignerAvatars = new() { Person(41) }; row.PrimaryRecipients = new() { Person(31) };
        check(OutgoingListAvatarPolicy.Create(row, true, 31).People.Select(person => person.UserId).SequenceEqual(new[] { 31, 41 }),
            "a current user who is only a primary recipient is not hidden because somebody else is the sole signer");
        row.SignerAvatars = new() { Person(41), Person(42) }; row.SenderUserId = 11;
        check(!OutgoingListAvatarPolicy.Create(row, false, 31).People.Any(person => person.UserId == 31),
            "multiple signatures do not invent current-user membership when that user is not assigned");
        row.SignerAvatars = null!;
        check(OutgoingListAvatarPolicy.Create(row, true, 31).People.Single().UserId == 31 && OutgoingListAvatarPolicy.Create(row, false, 31).People.Single().UserId == 11,
            "missing signer metadata never guesses self-hiding from counts or the sender ID");
        row.SignerAvatars = new() { Person(31) };
        check(!OutgoingListAvatarPolicy.Create(row, true, 0).SuppressedSelf, "unknown current login identity cannot hide a real participant");
        row.PrimaryRecipients = new() { Person(21, "نام مشترک"), Person(31, "نام مشترک") };
        check(OutgoingListAvatarPolicy.Create(row, true, 31).People.Single().UserId == 21, "self exclusion uses login ID, never shared names");

        await using var h = new Harness("outgoing-letters/sent");
        var root = await h.Render<OutgoingLetterCartable>(new() { ["Tab"] = "sent" });
        var page = h.Capture.Last<OutgoingLetterCartable>();
        var auth = DispatchProxy.Create<IAuthState, ViewerAuth>();
        var viewer = (ViewerAuth)(object)auth; viewer.Forward = h.Services.GetRequiredService<IAuthState>(); viewer.CurrentId = 31;
        await h.Change(page, () => Probe.Set(page, "Auth", auth));
        async Task<string> RenderRow(OutgoingLetterListItemDto item, string folder)
        {
            await h.Change(page, () => { Probe.Set(page, "folder", folder); Probe.Set(page, "items", new List<OutgoingLetterListItemDto> { item }); Probe.Set(page, "selected", null); });
            return Rows(await h.Html(root));
        }
        var sole = new OutgoingLetterListItemDto { LetterId = 6101, SenderUserId = 31, Sender = "کاربر جاری", ReceiverOrganization = "Test Aria",
            SignerAvatars = new() { Person(31) }, PrimaryRecipients = new() { Person(31) }, SignersTotal = 1, IsSigner = true };
        foreach (var folder in new[] { "sent", "signing" })
        {
            var html = await RenderRow(sole, folder);
            check(Photos(html).Length == 0 && !html.Contains("letter-recipient-avatars") && !html.Contains("class=\"avt") && !html.Contains("user-avatar-default") && html.Contains("mail-outgoing-no-avatar"),
                $"{folder}: sole self-signer leaves no photo, default image, white avatar frame or reserved avatar slot");
        }
        sole.SenderUserId = 11; sole.Sender = "فرستنده دیگر";
        var markup = await RenderRow(sole, "signing");
        check(Photos(markup).SequenceEqual(new[] { 11 }) && markup.Contains("فرستنده: فرستنده دیگر") && !markup.Contains("/photo/31?"),
            "signing keeps another author's photo when the current sole-signer photo is suppressed");
        sole.PrimaryRecipients = new() { Person(31), Person(21) };
        markup = await RenderRow(sole, "sent");
        check(Photos(markup).SequenceEqual(new[] { 21 }) && markup.Contains("گیرندهٔ داخلی:") && markup.Contains("مقصد بیرونی: Test Aria"),
            "sent keeps other primary recipients and the separate external destination after hiding self");
        sole.SignerAvatars = new() { Person(41), Person(42), Person(43), Person(31) };
        foreach (var folder in new[] { "sent", "signing" })
        {
            markup = await RenderRow(sole, folder);
            check(Photos(markup).Length == 3 && Photos(markup).Contains(31) && Photos(markup).Contains(41) && Photos(markup).Distinct().Count() == 3,
                $"{folder}: actual Razor shows the current user within three photos even when last in signature order");
        }
        viewer.CurrentId = 41; markup = await RenderRow(sole, "signing");
        check(Photos(markup)[0] == 41, "a changed current login is evaluated locally without stale cached self identity");
        viewer.CurrentId = 31;
        sole.IsSigned = true; sole.SignersSigned = 4; markup = await RenderRow(sole, "signing");
        check(Photos(markup).Contains(31) && markup.Contains("4/1 امضا"), "photo membership does not depend on completed/pending count and never rewrites status fields");
        // Synthetic inconsistent totals above are deliberate: only identities count for avatars.
        sole.SenderUserId = 31; sole.Sender = "ارجاع‌دهنده مستقیم"; sole.ErjaId = 4401;
        foreach (var folder in new[] { "inbox", "archive", "starred" })
        {
            sole.IsNeshan = true;
            markup = await RenderRow(sole, folder);
            check(Photos(markup).SequenceEqual(new[] { 31 }) && !markup.Contains("letter-recipient-avatars"),
                $"{folder}: received/referral identity remains unchanged; the sent/signing self policy cannot leak into it");
        }
        sole.ErjaId = null; sole.IsSigner = false; sole.Sender = ""; sole.SignerAvatars = new() { Person(31) };
        markup = await RenderRow(sole, "starred");
        check(!Photos(markup).Contains(31) && Photos(markup).Contains(21), "mixed-starred sent appearances retain the same sole-self rule as sent rows");
        sole.PrimaryRecipients = new() { Person(21, "<script>primary</script>") }; sole.SignerAvatars = new() { Person(31), Person(41, "\" onmouseover=\"bad") };
        await RenderRow(sole, "sent");
        var raw = await h.Renderer.Dispatcher.InvokeAsync(root.ToHtmlString);
        check(!raw.Contains("<script>primary") && raw.Contains("&lt;script&gt;primary") && !raw.Contains(" onmouseover=\"bad"),
            "new priority/role labels preserve Razor encoding of malicious participant names");
        check(!h.Control.Calls.Any(call => call.Method is "GetDetailAsync" or "GetSignersAsync"), "list photo rules require no per-row body/detail/signature fetch");

        var detail = await DetailRoster(db, service, sql, check);
        await h.Change(page, () => Probe.Set(page, "selected", detail));
        markup = Roster(await h.Html(root));
        var allIds = new[] { 11, 41, 21, 22, 23, 24, 31, 32 };
        check(Photos(markup).Order().SequenceEqual(allIds.Order()) && !markup.Contains("recipient-avatar-more"),
            "cartable details show every actual circulation participant, including later stations, sender-only users and the sole self-signer, without a three-photo cap");
        h.Control.Outgoing = (_, _) => Task.FromResult(detail);
        var full = await h.Render<OutgoingLetterView>(new() { ["LetterId"] = detail.LetterId });
        markup = await h.Html(full);
        check(Photos(Roster(markup)).Order().SequenceEqual(allIds.Order()) && markup.Contains("signature-preview-card") && Photos(markup).Count(id => id == 11) >= 3,
            "standalone/unified-secretariat detail reader shows the complete roster and signer profile photo without removing the signature preview");
        var single = new OutgoingLetterDetailDto { LetterId = 6202, SenderUserId = 31, SenderName = "خود کاربر", Signers = new() { new() { UserId = 31, DisplayName = "خود کاربر", Order = 1 } } };
        await h.Change(page, () => Probe.Set(page, "selected", single));
        check(Photos(Roster(await h.Html(root))).SequenceEqual(new[] { 31 }), "sole self-signer is still visible in detail even when hidden from both list views");
        var component = await h.Render<OutgoingLetterParticipants>(new() { ["Letter"] = new OutgoingLetterDetailDto
        {
            SenderUserId = 11, SenderName = "<script>author</script>", CirculationParticipants = null!,
            ReciversGirande = new() { new() { UserId = 999, AvatarLoginUserId = 21, FullName = "گیرنده" } },
            Signers = new() { new() { UserId = 31, DisplayName = "امضاکننده" } }
        } });
        var fallback = await h.Html(component);
        check(Photos(fallback).SequenceEqual(new[] { 11, 21, 31 }) && !fallback.Contains("/photo/999?"),
            "old detail responses use known author/recipient/signer identities and the correct login-ID override without inventing later people");
        raw = await h.Renderer.Dispatcher.InvokeAsync(component.ToHtmlString);
        check(!raw.Contains("<script>author") && raw.Contains("&lt;script&gt;author"), "complete detail roster encodes participant names");
        await CheckCirculation(h, check);
        Directory.CreateDirectory(output);
        await File.WriteAllTextAsync(Path.Combine(output, "outgoing-complete-detail-rendered.html"), await h.Renderer.Dispatcher.InvokeAsync(full.ToHtmlString));
        await ExportLists(h, root, page, viewer, output, check);
    }

    private static async Task<OutgoingLetterDetailDto> DetailRoster(AppDbContext db, ApiOutgoing service, SqlRecorder sql, Action<bool, string> check)
    {
        db.LetterSources.Add(new LetterSource { Id = 6201, SourceType = 2 });
        db.OutgoingLetters.Add(new OutgoingLetter { Id = 6201, CreatorId = 11, CreatorUserId = 11, Title = "گردش کامل", DateSabt = new DateTime(2026, 11, 21, 10, 30, 0), ReceiverOrganization = "مقصد مستقل", Text = "<p>بدنهٔ اصلی</p>" });
        db.Erjas.AddRange(
            new Erja { ErjaId = 6201, SourceId = 6201, SenderUserId = 41, ReciverUserId = 21, Type = "گیرنده" },
            new Erja { ErjaId = 6202, SourceId = 6201, SenderUserId = 21, ReciverUserId = 22, ParentErjaId = 6201, Type = "ارجاع" },
            new Erja { ErjaId = 6203, SourceId = 6201, SenderUserId = 23, ReciverUserId = 24, ParentErjaId = 6202, Type = "گیرنده" },
            new Erja { ErjaId = 6204, SourceId = 6201, SenderUserId = 41, ReciverUserId = 31, Type = "هامش" },
            new Erja { ErjaId = 6205, SourceId = 6201, SenderUserId = 41, ReciverUserId = 32, Type = "ارجاع" },
            new Erja { ErjaId = 6206, SourceId = 6201, SenderUserId = 11, ReciverUserId = 28, Type = "گیرنده", IsDelete = true });
        db.OutgoingLetterSigners.Add(new OutgoingLetterSigner { Id = 6201, SourceId = 6201, UserId = 11, Order = 1 });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear(); sql.Clear();
        var detail = (await service.GetDetailAsync(6201, 11, false))!;
        var ids = new[] { 11, 41, 21, 22, 23, 24, 31, 32 };
        check(detail.CirculationParticipants.Select(person => person.UserId).Order().SequenceEqual(ids.Order()),
            "actual authorized detail API includes original author, every nondeleted sender/recipient at every depth, and all signers");
        check(detail.CirculationParticipants.Single(person => person.UserId == 11).Roles.Contains("امضاکننده")
            && detail.CirculationParticipants.Single(person => person.UserId == 11).Roles.Contains("فرستندهٔ اصلی")
            && detail.CirculationParticipants.Single(person => person.UserId == 23).FullName == "کاربر 23",
            "detail API retains sole-self dual roles and resolves sender-only names without guessing identities");
        check(detail.ReciversGirande.Select(person => person.UserId).SequenceEqual(new[] { 21 }) && detail.Signers.Single().UserId == 11
            && detail.Text == "<p>بدنهٔ اصلی</p>", "complete roster does not redefine initial recipients, change signatures or rewrite the original letter body");
        check(db.ChangeTracker.Entries().Count() == 0 && sql.Commands.All(command => command.StartsWith("SELECT")) && sql.Commands.Count == 6,
            "complete detail roster uses one lightweight authorized sender-name batch, not per-person requests or workflow writes");
        var denied = await service.GetDetailAsync(6201, 12, false);
        check(denied is null, "detail participant identities are not returned to an unauthorized user");
        var recipient = await service.GetDetailAsync(6201, 21, false);
        check(recipient!.CirculationParticipants.Count == ids.Length && recipient.MyErja?.ReciverUserId == 21,
            "authorized recipient detail retains the same complete identities and its own referral metadata");
        var serialized = JsonSerializer.Deserialize<OutgoingLetterDetailDto>(JsonSerializer.Serialize(detail, new JsonSerializerOptions(JsonSerializerDefaults.Web)), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        check(serialized.CirculationParticipants.Count == ids.Length && JsonSerializer.Deserialize<OutgoingLetterDetailDto>("{}")!.CirculationParticipants.Count == 0,
            "detail roster round-trips safely and older DTO responses default to an empty roster");
        // Legacy station with an orphan sender must not disappear from the
        // original receiver-based access test because of a new required-user join.
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=OFF");
        db.LetterSources.Add(new LetterSource { Id = 6202, SourceType = 2 });
        db.OutgoingLetters.Add(new OutgoingLetter { Id = 6202, CreatorId = 11, CreatorUserId = 11, Title = "فرستندهٔ قدیمی نامشخص" });
        db.Erjas.Add(new Erja { ErjaId = 6207, SourceId = 6202, SenderUserId = 9999, ReciverUserId = 21, Type = "گیرنده" });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=ON");
        var legacySender = await service.GetDetailAsync(6202, 21, false);
        check(legacySender is not null && legacySender.MyErja?.ErjaId == 6207 && legacySender.ReciversGirande.Single().UserId == 21,
            "missing historical sender records do not drop circulation stations or alter receiver access");
        return detail;
    }

    private static async Task CheckCirculation(Harness h, Action<bool, string> check)
    {
        var tree = new List<ErjaTreeNodeDto> { new() { ErjaId = 1, SenderUserId = 41, Sender = "ارجاع‌دهنده", ReciverUserId = 21, Reciver = "گیرندهٔ اول",
            Children = new() { new() { ErjaId = 2, SenderUserId = 23, Sender = "فرستندهٔ مرحله بعد", ReciverUserId = 31, Reciver = "خود کاربر", Children = new() { new() { ErjaId = 3, SenderUserId = 31, Sender = "خود کاربر", ReciverUserId = 24, Reciver = "گیرندهٔ بعدی" } } } } } };
        var service = DispatchProxy.Create<IOutgoingLetterService, CirculationTransport>();
        var transport = (CirculationTransport)(object)service; transport.Tree = tree;
        var root = await h.Render<OutgoingGardeshModal>(); var modal = h.Capture.Last<OutgoingGardeshModal>();
        await h.Change(modal, () => Probe.Set(modal, "OutgoingSvc", service));
        await h.Renderer.Dispatcher.InvokeAsync(() => modal.Open(6301, "گردش کامل", "6301"));
        foreach (var view in new[] { 0, 1, 2 })
        {
            await h.Change(modal, () => Probe.Set(modal, "view", view));
            var photos = Photos(await h.Html(root));
            check(new[] { 11, 21, 23, 24, 31, 41, 42 }.All(photos.Contains),
                $"circulation view {view}: author, all-depth recipients/referrers and signed/pending signers including self retain their photos");
        }
        transport.Tree = new(); transport.SoleSelf = true;
        await h.Renderer.Dispatcher.InvokeAsync(() => modal.Open(6302, "صدور مستقیم", "6302"));
        foreach (var view in new[] { 0, 1, 2 })
        {
            await h.Change(modal, () => Probe.Set(modal, "view", view));
            check(Photos(await h.Html(root)).Contains(31), $"circulation view {view}: no internal stations and sole signer=self still shows that user's photo");
        }
        check(transport.Calls.Count == 6 && transport.Calls.All(method => method is "GetDetailAsync" or "GetGardeshAsync" or "GetSignersAsync"),
            "circulation identity checks use only the existing detail/tree/signers reads and never mark, sign or refer a letter");
    }

    private static async Task ExportLists(Harness h, Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent root,
        OutgoingLetterCartable page, ViewerAuth viewer, string output, Action<bool, string> check)
    {
        viewer.CurrentId = 31;
        var data = new List<object>();
        foreach (var folder in new[] { "sent", "signing" })
        {
            var sent = folder == "sent";
            var cases = new List<(OutgoingLetterListItemDto Row, int[] Visible, int Total, bool NoAvatar)>();
            void Add(string title, int author, int[] primary, int[] signers, int[] visible, int total, bool noAvatar = false)
            {
                var index = cases.Count;
                cases.Add((new OutgoingLetterListItemDto { LetterId = 7000 + index, Title = title, SenderUserId = author, Sender = author == 31 ? "کاربر جاری" : "فرستندهٔ نامه",
                    Date = new DateTime(2026, 11, 21, 10, 30, 0), LetterNumber = "۱۴۰۵/ص-" + index, ReceiverOrganization = "شرکت مقصد بیرونی", ReceiverName = "مدیر مکاتبات",
                    PrimaryRecipients = primary.Select(id => Person(id, id == 31 ? "کاربر جاری" : "گیرنده " + id)).ToList(),
                    SignerAvatars = signers.Select(id => Person(id, id == 31 ? "کاربر جاری" : "امضاکننده " + id)).ToList(),
                    IsSigner = !sent, SignersTotal = signers.Length, SignersSigned = Math.Min(1, signers.Length), Status = 1 }, visible, total, noAvatar));
            }
            Add("ارسال گزارش ماهانه", 31, Array.Empty<int>(), new[] { 31 }, Array.Empty<int>(), 0, true);
            Add("پیگیری قرارداد خدمات", 11, new[] { 21 }, new[] { 31 }, new[] { sent ? 21 : 11 }, 1);
            Add("درخواست تأیید صورت‌وضعیت", 31, new[] { 31 }, new[] { 31 }, Array.Empty<int>(), 0, true);
            Add("هماهنگی جلسهٔ بررسی پروژه", 11, new[] { 21, 22, 23 }, new[] { 41, 42, 43, 44, 31 }, new[] { 31, sent ? 21 : 11, 41 }, sent ? 8 : 6);
            Add("ارسال برنامهٔ اجرایی", 31, Array.Empty<int>(), new[] { 41, 31 }, new[] { 31, 41 }, 2);
            Add("پاسخ به استعلام", 11, Array.Empty<int>(), new[] { 41 }, sent ? new[] { 41 } : new[] { 11, 41 }, sent ? 1 : 2);
            Add("ابلاغ مصوبات جلسه", 11, new[] { 31 }, Array.Empty<int>(), new[] { sent ? 31 : 11 }, 1);
            Add("ارسال گزارش پیشرفت پروژه", 11, Enumerable.Range(100, 1003).ToArray(), new[] { 41, 31 }, new[] { 31, sent ? 100 : 11, 41 }, sent ? 1005 : 3);
            Add("درخواست تکمیل مدارک", 0, Array.Empty<int>(), Array.Empty<int>(), Array.Empty<int>(), 0, !sent);
            Add("پیگیری ارسال مدارک تکمیلی و تأیید برنامهٔ زمان‌بندی اجرای پروژه", 11, new[] { 21, 22 }, new[] { 41, 31 }, new[] { 31, sent ? 21 : 11, 41 }, sent ? 4 : 3);
            await h.Change(page, () => { Probe.Set(page, "folder", folder); Probe.Set(page, "selected", null); Probe.Set(page, "items", cases.Select(item => item.Row).ToList()); });
            var raw = await h.Renderer.Dispatcher.InvokeAsync(root.ToHtmlString);
            var filename = $"self-{folder}-rendered.html";
            await File.WriteAllTextAsync(Path.Combine(output, filename), raw);
            data.Add(new { folder, filename, cases = cases.Select(item => new { title = item.Row.Title, visible = item.Visible, total = item.Total, noAvatar = item.NoAvatar }).ToArray() });
        }
        await File.WriteAllTextAsync(Path.Combine(output, "self-browser-cases.json"), JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
        check(data.Count == 2, "exported actual sent/signing Razor for twenty explicit self-visibility/responsive browser cases");
    }

    public class ViewerAuth : DispatchProxy
    {
        public IAuthState Forward { get; set; } = default!;
        public int CurrentId { get; set; }
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name == "get_UserId" ? CurrentId : method.Invoke(Forward, args);
    }
    public class CirculationTransport : DispatchProxy
    {
        public List<ErjaTreeNodeDto> Tree { get; set; } = new();
        public bool SoleSelf { get; set; }
        public List<string> Calls { get; } = new();
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            Calls.Add(method!.Name);
            var signers = new List<OutgoingSignerDto> { new() { UserId = 31, DisplayName = "خود کاربر", Order = 1, IsSigned = true } };
            if (!SoleSelf) signers.Add(new() { UserId = 42, DisplayName = "امضاکنندهٔ دوم", Order = 2 });
            return method.Name switch
            {
                "GetDetailAsync" => Task.FromResult(new OutgoingLetterDetailDto { LetterId = 6301, SenderUserId = SoleSelf ? 31 : 11, SenderName = "فرستنده", Signers = signers }),
                "GetGardeshAsync" => Task.FromResult(Tree),
                "GetSignersAsync" => Task.FromResult(signers),
                _ => throw new InvalidOperationException("Unexpected circulation call " + method.Name)
            };
        }
    }
}
