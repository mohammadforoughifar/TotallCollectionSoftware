using System.Text.Json;
using System.Text.RegularExpressions;
using Inventory.Api.Data;
using Inventory.Api.Services.Office.Outgoing;
using Inventory.Client.Pages.Office.Letters.Outgoing;
using Inventory.Client.Shared;
using Inventory.Shared.Dtos;
using LetterDetailTests;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OutgoingSentRecipientTests;
using Probe = LetterDetailTests.Probe;

var checks = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + message);
    checks++; Console.WriteLine("PASS: " + message);
}
LetterRecipientAvatarDto Person(int id, string? name = null) => new() { UserId = id, FullName = name ?? $"گیرنده {id}" };
static string ListHtml(string html) => html[html.IndexOf("<div class=\"list\">", StringComparison.Ordinal)..html.IndexOf("<main", StringComparison.Ordinal)];
static int PhotoCount(string html) => Regex.Matches(html, "/api/auth/users/photo/").Count;

// Execute the real complete GetSentAsync and batch query, not an extracted copy.
await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
var sql = new SqlRecorder();
await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).AddInterceptors(sql).Options);
await db.Database.EnsureCreatedAsync();
foreach (var id in new[] { -1, 0, 11, 12, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 41 })
    db.Users.Add(new User
    {
        Id = id, Username = "login-" + id,
        FirstName = id is 25 or 26 ? "نام" : id == 27 ? null : id == 30 ? " " : "کاربر",
        LastName = id is 25 or 26 ? "مشترک" : id == 27 ? null : id == 30 ? " " : id.ToString(),
        PasswordHash = "NOT-FOR-LIST-OUTPUT", PhotoPath = "NOT-FOR-LIST-OUTPUT.jpg", IsActive = id != 24
    });
for (var id = 1001; id <= 1011; id++)
{
    db.LetterSources.Add(new LetterSource { Id = id, SourceType = 2, IsDelete = id == 1005 });
    db.OutgoingLetters.Add(new OutgoingLetter
    {
        Id = id, CreatorUserId = id == 1003 ? 12 : 11, CreatorId = id == 1003 ? 12 : 11,
        Title = id == 1011 ? "salam" : "نامه صادره " + id, LetterNumber = "OUT-" + id,
        DateSabt = new DateTime(2026, 11, 1).AddDays(Math.Min(id - 1000, 10)),
        IsDelete = id == 1004, IsNeshan = id == 1001, IsArchived = id == 1006,
        ReceiverOrganization = id == 1011 ? "Test Aria" : "سازمان بیرونی " + id, ReceiverName = "شخص مقصد", Status = id == 1011 ? 3 : 1,
        SadereNumber = id == 1002 ? "ISSUED-1002" : id == 1011 ? "ISSUED-1011" : null,
        Text = new string('X', id == 1001 ? 2 * 1024 * 1024 : 10)
    });
}
var erjaId = 0;
void Recipient(int letter, int user, string type = "گیرنده", int? parent = null, bool deleted = false, bool read = true, bool archived = false, string note = "") =>
    db.Erjas.Add(new Erja { ErjaId = ++erjaId, SourceId = letter, SenderUserId = 11, ReciverUserId = user, Type = type, ParentErjaId = parent, IsDelete = deleted, IsRead = read, IsBayegani = archived, MatnErja = note });
foreach (var id in new[] { 21, 22, 23, 24, 21 }) Recipient(1001, id);
Recipient(1001, 31, "ارجاع"); Recipient(1001, 32, "هامش", read: false);
Recipient(1001, 28, deleted: true); Recipient(1001, 29, parent: 1);
Recipient(1001, 33, "ارجاع", note: "دسترسی به نامه از طریق دستورکار آزمایشی");
Recipient(1002, 25); Recipient(1002, 26); Recipient(1002, 0); Recipient(1002, -1);
Recipient(1003, 29); Recipient(1004, 29); Recipient(1005, 29); Recipient(1006, 21);
Recipient(1007, 22, archived: true); Recipient(1008, 32, "هامش"); Recipient(1009, 27); Recipient(1010, 30);
db.OutgoingLetterSigners.AddRange(
    new OutgoingLetterSigner { Id = 1, SourceId = 1001, UserId = 41, Order = 1 },
    new OutgoingLetterSigner { Id = 2, SourceId = 1001, UserId = 21, Order = 2, IsSigned = true },
    new OutgoingLetterSigner { Id = 3, SourceId = 1001, UserId = 28, Order = 3, IsDelete = true },
    new OutgoingLetterSigner { Id = 4, SourceId = 1008, UserId = 41 },
    new OutgoingLetterSigner { Id = 5, SourceId = 1011, UserId = 11, IsSigned = true },
    new OutgoingLetterSigner { Id = 6, SourceId = 1002, UserId = 26, Order = 2 },
    new OutgoingLetterSigner { Id = 7, SourceId = 1002, UserId = 27, Order = 1, IsSigned = true },
    new OutgoingLetterSigner { Id = 8, SourceId = 1002, UserId = 25, Order = 2 },
    new OutgoingLetterSigner { Id = 9, SourceId = 1002, UserId = 27, Order = 3 },
    new OutgoingLetterSigner { Id = 10, SourceId = 1002, UserId = 24, Order = 3 },
    new OutgoingLetterSigner { Id = 11, SourceId = 1002, UserId = 0, Order = 4 },
    new OutgoingLetterSigner { Id = 12, SourceId = 1002, UserId = -1, Order = 4 },
    new OutgoingLetterSigner { Id = 13, SourceId = 1002, UserId = 29, Order = 0, IsDelete = true },
    new OutgoingLetterSigner { Id = 14, SourceId = 1002, UserId = 30, Order = 5 },
    new OutgoingLetterSigner { Id = 15, SourceId = 1003, UserId = 33 },
    new OutgoingLetterSigner { Id = 16, SourceId = 1004, UserId = 29 },
    new OutgoingLetterSigner { Id = 17, SourceId = 1005, UserId = 29 },
    new OutgoingLetterSigner { Id = 18, SourceId = 1006, UserId = 24 },
    new OutgoingLetterSigner { Id = 19, SourceId = 1008, UserId = 32, Order = 2 });
db.OutgoingLetterCopyToes.Add(new OutgoingLetterCopyTo { Id = 1, OutgoingLetterId = 1001, Name = "کاربر 33", RefNo = "33" });
db.AppAttachments.Add(new AppAttachment { Id = 1, Module = "OutgoingLetters", RefId = 1002, FileName = "fixture.pdf" });
await db.SaveChangesAsync(); db.ChangeTracker.Clear(); sql.Clear();
var service = new OutgoingLetterService(db, null!, null!, null!, null!);
var result = await service.GetSentAsync(11, null, 1, 50);
Check(result.TotalCount == 8 && result.Items.Select(item => item.LetterId).SequenceEqual(new[] { 1011, 1010, 1009, 1008, 1007, 1006, 1002, 1001 }),
    "real sent query preserves owner/deletion boundaries, date order and stable ID tie-breaker");
Check(sql.Commands.Count == 3 && sql.Commands.Last().Contains("UNION ALL"),
    "a populated page uses count + list + one combined identity query, not per-row reads");
var one = result.Items.Single(item => item.LetterId == 1001);
Check(one.PrimaryRecipients.Select(person => person.UserId).SequenceEqual(new[] { 21, 22, 23, 24 }), "initial primary login IDs are unique and retain original send order");
Check(!one.PrimaryRecipients.Any(person => person.UserId is 31 or 32 or 28 or 29 or 33), "action/CC/deleted/later-circulation/work-order access recipients are excluded from primaries");
Check(!one.PrimaryRecipients.Any(person => person.UserId == 41) && one.PrimaryRecipients.Any(person => person.UserId == 21),
    "signer membership never rewrites the primary-recipient set");
Check(one.SignerAvatars.Select(person => person.UserId).SequenceEqual(new[] { 41, 21 }),
    "both pending and signed nondeleted signers are hydrated in signature order independently of recipients");
Check(one.PrimaryRecipients.Any(person => person.UserId == 24), "an inactive historical primary recipient is not replaced or silently removed");
Check(one.ReciverCount == 8 && !one.IsRead && one.SignersTotal == 2 && one.SignersSigned == 1 && one.Status == 1,
    "legacy recipient/read/signature/status fields keep their original meanings");
Check(one.ReceiverOrganization == "سازمان بیرونی 1001" && one.ReceiverName == "شخص مقصد" && one.SenderUserId == 11,
    "external destination and original author metadata are preserved independently");
var two = result.Items.Single(item => item.LetterId == 1002);
Check(two.PrimaryRecipients.Select(person => person.UserId).SequenceEqual(new[] { 25, 26 }),
    "same-name primary users retain separate identities; zero/negative login IDs are excluded");
Check(two.SignerAvatars.Select(person => person.UserId).SequenceEqual(new[] { 27, 26, 25, 24, 30 }),
    "signers use order then row ID, deduplicate login IDs and exclude deleted/zero/negative identities");
Check(two.SignerAvatars.Count(person => person.FullName == "نام مشترک") == 2 && two.SignerAvatars.Any(person => person.UserId == 24),
    "same-name signers stay distinct and inactive historical signers keep their identities");
Check(result.Items.Single(item => item.LetterId == 1009).PrimaryRecipients.Single().FullName == "login-27"
    && result.Items.Single(item => item.LetterId == 1010).PrimaryRecipients.Single().FullName == "login-30",
    "null or whitespace-only primary names use the username fallback");
Check(two.SignerAvatars.Single(person => person.UserId == 27).FullName == "login-27" && two.SignerAvatars.Single(person => person.UserId == 30).FullName == "login-30",
    "null and whitespace-only signer names also use the username fallback");
Check(result.Items.Where(item => item.LetterId is 1008 or 1011).All(item => item.PrimaryRecipients.Count == 0),
    "CC-only and signer-only letters do not invent primary recipients");
Check(result.Items.Single(item => item.LetterId == 1008).SignerAvatars.Select(person => person.UserId).SequenceEqual(new[] { 41, 32 }),
    "a CC recipient independently assigned to sign qualifies only through their signer role");
var direct = result.Items.Single(item => item.LetterId == 1011);
Check(direct.SignerAvatars.Single().UserId == 11 && direct.SignersSigned == 1 && direct.SignersTotal == 1 && direct.Status == 3 && direct.ReciverCount == 0,
    "directly issued Test Aria/salam shape includes its signer even when that user is also the sender and there is no internal circulation");
Check(result.Items.SelectMany(item => item.SignerAvatars).All(person => person.UserId is not 28 and not 29 and not 33)
    && !one.SignerAvatars.Any(person => person.UserId is 11 or 31 or 32),
    "deleted/foreign-letter signers, free-text copies and arbitrary authors/referrals do not leak into signer identities");
Check(result.Items.Where(item => item.LetterId is 1006 or 1007).All(item => item.PrimaryRecipients.Count == 1)
    && result.Items.Single(item => item.LetterId == 1006).SignerAvatars.Single().UserId == 24,
    "existing sent visibility and both identity roles survive secretariat or recipient-side archiving");
Check(sql.Commands.All(command => new[] { "\"Text\"", "\"PasswordHash\"", "\"PhotoPath\"", "\"SignaturePath\"", "\"Email\"" }.All(column => !command.Contains(column))),
    "list reads never select the 2 MiB letter body, passwords, photo paths, signatures or email fields");
Check(db.ChangeTracker.Entries().Count() == 0 && sql.Commands.All(command => command.StartsWith("SELECT")),
    "both identity roles load without tracked entities or workflow writes");
sql.Clear(); var small = await service.GetSentAsync(11, null, 1, 1);
Check(small.Items.Single().LetterId == 1011 && small.TotalCount == 8 && small.Items[0].SignerAvatars.Single().UserId == 11 && sql.Commands.Count == 3,
    "page size one and page size fifty use the same bounded number of reads");
Check(sql.Parameters.Last().Values.Contains("[1011]") && Regex.Matches(sql.Commands.Last(), "json_each").Count == 2,
    "both halves of the identity query are limited to the authorized page IDs");
sql.Clear(); var pageTwo = await service.GetSentAsync(11, null, 2, 1);
Check(pageTwo.Items.Single().LetterId == 1010 && pageTwo.Items[0].PrimaryRecipients.Single().UserId == 30 && pageTwo.Items[0].SignerAvatars.Count == 0 && sql.Parameters.Last().Values.Contains("[1010]"),
    "changing pages hydrates only the new page's identities without retaining old signers");
var starred = await service.GetSentAsync(11, null, 1, 20, starredOnly: true);
Check(starred.Items.Single().LetterId == 1001 && starred.Items[0].PrimaryRecipients.Count == 4 && starred.Items[0].SignerAvatars.Count == 2,
    "starred sent requests retain both recipient and signer metadata");
var attached = await service.GetSentAsync(11, null, 1, 20, attachOnly: true);
Check(attached.Items.Single().LetterId == 1002 && attached.Items[0].PrimaryRecipients.Count == 2 && attached.Items[0].SignerAvatars.Count == 5,
    "attachment filters still apply to the whole sent query and both identity sets");
var searched = await service.GetSentAsync(11, "ISSUED-1002");
Check(searched.Items.Single().LetterId == 1002, "search by issued number keeps existing semantics");
searched = await service.GetSentAsync(11, "سازمان بیرونی 1007");
Check(searched.Items.Single().LetterId == 1007 && searched.Items[0].PrimaryRecipients.Single().UserId == 22, "destination search and primary metadata remain independent");
var otherOwner = await service.GetSentAsync(12, null);
Check(otherOwner.Items.Single().LetterId == 1003 && otherOwner.Items[0].PrimaryRecipients.Single().UserId == 29 && otherOwner.Items[0].SignerAvatars.Single().UserId == 33,
    "another sender receives only their own letters and corresponding identities of each role");
sql.Clear(); var empty = await service.GetSentAsync(11, "no-matching-letter");
Check(empty.Items.Count == 0 && empty.TotalCount == 0 && sql.Commands.Count == 2, "empty search results add no metadata query");
sql.Clear(); var pastEnd = await service.GetSentAsync(11, null, 99, 20);
Check(pastEnd.Items.Count == 0 && pastEnd.TotalCount == 8 && sql.Commands.Count == 2, "an out-of-range page neither fetches all identities nor changes the total");
sql.Clear(); await OutgoingSentRecipientReader.PopulateAsync(db.Erjas, db.OutgoingLetterSigners, Array.Empty<OutgoingLetterListItemDto>());
Check(sql.Commands.Count == 0, "the batch helper is a no-op for an empty page");
var clamped = await service.GetSentAsync(11, null, 0, 0);
Check(clamped.Page == 1 && clamped.PageSize == 20 && clamped.TotalCount == 8, "existing page/page-size normalization is preserved");
var roundtrip = JsonSerializer.Deserialize<OutgoingLetterListItemDto>(JsonSerializer.Serialize(one))!;
var legacy = JsonSerializer.Deserialize<OutgoingLetterListItemDto>("{\"LetterId\":9}")!;
Check(roundtrip.PrimaryRecipients.Select(person => person.UserId).SequenceEqual(new[] { 21, 22, 23, 24 })
    && roundtrip.SignerAvatars.Select(person => person.UserId).SequenceEqual(new[] { 41, 21 }) && legacy.PrimaryRecipients.Count == 0 && legacy.SignerAvatars.Count == 0,
    "the list DTO round-trips both roles and initializes missing fields from older responses");

// Actual production Razor, shared avatar and API DTOs, with fail-fast synthetic transport.
await using var h = new Harness("outgoing-letters/sent");
var listRoot = await h.Render<OutgoingLetterCartable>(new() { ["Tab"] = "sent" });
var page = h.Capture.Last<OutgoingLetterCartable>();
await h.Change(page, () => Probe.Set(page, "items", new List<OutgoingLetterListItemDto> { roundtrip }));
var html = ListHtml(await h.Html(listRoot));
Check(PhotoCount(html) == 3 && new[] { 21, 41, 22 }.All(id => html.Contains($"/photo/{id}?")) && !html.Contains("/photo/11?"),
    "real sent row visibly includes both roles within three slots, never an arbitrary author");
Check(html.Contains("+۲") && html.Contains("گیرندگان و امضاکنندگان: کاربر 21 +۴") && !html.Contains("+۷"),
    "caption and overflow count use the five distinct people, not recipient/signature totals or summed role counts");
Check(html.Contains("کاربر 21 — گیرندهٔ اصلی و امضاکننده") && html.Contains("کاربر 41 — امضاکننده")
    && html.Contains("کاربر 22 — گیرندهٔ اصلی") && html.Contains("گیرندگان اصلی و امضاکنندگان: ۵ نفر"),
    "individual tooltips and accessible group labels identify both roles honestly");
Check(html.Contains("مقصد بیرونی: سازمان بیرونی 1001 (شخص مقصد)") && html.Contains("outgoing-external-recipient"),
    "external organization/person remain visible in their own explicitly labelled line");
Check(html.Contains("mail-sent-recipients") && html.Contains("role=\"group\"") && html.Contains("dir=\"ltr\""),
    "sent rows reuse the scoped responsive stack and accessible RTL overflow counter");
Check(!h.Control.Calls.Any(call => call.Method is "GetDetailAsync" or "GetSignersAsync"), "listing avatars never fetches per-row details, signers or letter bodies");
roundtrip.PrimaryRecipients = new() { Person(21, "گیرنده اول"), Person(21), Person(0), Person(-1), Person(22, "گیرنده دوم"), null! };
roundtrip.SignerAvatars = new() { Person(21), Person(41, "امضاکننده"), Person(41), Person(0), Person(-1), null! };
await h.Change(page, () => { }); html = ListHtml(await h.Html(listRoot));
Check(PhotoCount(html) == 3 && html.Contains("گیرندگان و امضاکنندگان: گیرنده اول +۲") && !html.Contains("/photo/0?") && !html.Contains("/photo/-1?"),
    "both arrays are defensively filtered/deduplicated, with no double photo for a dual-role person");
roundtrip.PrimaryRecipients = new() { Person(21, "") }; roundtrip.SignerAvatars = new();
await h.Change(page, () => { }); html = ListHtml(await h.Html(listRoot));
Check(PhotoCount(html) == 1 && html.Contains("is-single") && html.Contains("گیرندهٔ داخلی: کاربر نامشخص") && !html.Contains("recipient-avatar-more"),
    "a single primary-only recipient keeps the large avatar and an honest missing-name fallback");
Check(html.Contains("https://api.test.invalid/api/auth/users/photo/21?t=0") && html.Contains("onerror=") && System.Net.WebUtility.HtmlDecode(html).Contains(Inventory.Shared.UserPhotoDefaults.DataUrl),
    "existing API-base, login-photo endpoint and broken-photo fallback are reused unchanged");
roundtrip.SignerAvatars = new() { Person(21, "نام موجود در امضا") };
await h.Change(page, () => { }); html = ListHtml(await h.Html(listRoot));
Check(PhotoCount(html) == 1 && html.Contains("گیرنده و امضاکننده: نام موجود در امضا") && html.Contains("نام موجود در امضا — گیرندهٔ اصلی و امضاکننده"),
    "one dual-role person gets one large photo, both roles and an available nonblank name");
Check(roundtrip.PrimaryRecipients[0].FullName == "" && roundtrip.SignerAvatars[0].FullName == "نام موجود در امضا",
    "display merging does not mutate either transport identity array");
roundtrip.PrimaryRecipients = new(); roundtrip.SignerAvatars = new() { Person(41, "امضاکننده تنها") };
await h.Change(page, () => { }); html = ListHtml(await h.Html(listRoot));
Check(PhotoCount(html) == 1 && html.Contains("/photo/41?") && html.Contains("امضاکننده: امضاکننده تنها") && html.Contains("مقصد بیرونی:") && !html.Contains("گیرندهٔ داخلی:"),
    "signer-only letters show a correctly labelled signer photo plus separate external destination");
roundtrip.SignerAvatars = new() { Person(11, "فرستندهٔ امضاکننده") };
await h.Change(page, () => { }); html = ListHtml(await h.Html(listRoot));
Check(PhotoCount(html) == 1 && html.Contains("/photo/11?") && html.Contains("امضاکننده: فرستندهٔ امضاکننده"),
    "a sender who independently is a signer now appears through their approved signer role");
roundtrip.SignerAvatars = new() { Person(25, "نام مشترک"), Person(26, "نام مشترک") };
await h.Change(page, () => { }); html = ListHtml(await h.Html(listRoot));
Check(PhotoCount(html) == 2 && html.Contains("/photo/25?") && html.Contains("/photo/26?") && html.Contains("امضاکنندگان: نام مشترک +۱"),
    "distinct same-name signer identities do not collapse in the UI");
roundtrip.PrimaryRecipients = null!; roundtrip.SignerAvatars = new() { Person(41) };
await h.Change(page, () => { }); html = ListHtml(await h.Html(listRoot));
Check(PhotoCount(html) == 1 && html.Contains("/photo/41?"), "null primary metadata does not hide independently supplied signers");
roundtrip.PrimaryRecipients = new() { Person(21) }; roundtrip.SignerAvatars = null!;
await h.Change(page, () => { }); html = ListHtml(await h.Html(listRoot));
Check(PhotoCount(html) == 1 && html.Contains("/photo/21?") && html.Contains("گیرندهٔ داخلی:"), "null signer metadata preserves existing primary photos");
roundtrip.PrimaryRecipients = new(); roundtrip.SignerAvatars = new();
await h.Change(page, () => { }); html = ListHtml(await h.Html(listRoot));
Check(PhotoCount(html) == 0 && html.Contains("به: سازمان بیرونی 1001 (شخص مقصد)") && !html.Contains("letter-recipient-avatars"),
    "only absence of both roles uses external initials, never an inferred sender photo");
roundtrip.PrimaryRecipients = null!; roundtrip.SignerAvatars = null!;
await h.Change(page, () => { }); html = ListHtml(await h.Html(listRoot));
Check(PhotoCount(html) == 0 && html.Contains("به: سازمان بیرونی"), "legacy/null metadata remains safe without inferring identity from names or signature counts");
roundtrip.ReceiverName = " ";
await h.Change(page, () => { }); html = ListHtml(await h.Html(listRoot));
Check(!html.Contains("( )") && html.Contains("به: سازمان بیرونی 1001"), "blank external-person names do not leave empty parentheses");
roundtrip.ReceiverOrganization = ""; roundtrip.ReceiverName = "";
await h.Change(page, () => { }); html = ListHtml(await h.Html(listRoot));
Check(html.Contains("مقصد بیرونی نامشخص") && PhotoCount(html) == 0, "missing external metadata uses an explicit unknown destination");
roundtrip.PrimaryRecipients = new() { Person(21, "<script>primary</script>") };
roundtrip.SignerAvatars = new() { Person(41, "<script>signer</script>") };
roundtrip.ReceiverOrganization = "<script>external</script>"; roundtrip.ReceiverName = "\" onmouseover=\"bad";
await h.Change(page, () => { });
var raw = await h.Renderer.Dispatcher.InvokeAsync(listRoot.ToHtmlString);
Check(!raw.Contains("<script>") && raw.Contains("&lt;script&gt;primary") && raw.Contains("&lt;script&gt;signer") && raw.Contains("&lt;script&gt;external") && !raw.Contains(" onmouseover=\"bad"),
    "primary/signer names and external destination text are HTML-encoded, not injected as markup");
roundtrip.PrimaryRecipients = new() { Person(21), Person(22) }; roundtrip.SignerAvatars = new() { Person(41), Person(21) };
roundtrip.ReceiverOrganization = "سازمان مقصد"; roundtrip.ReceiverName = "شخص مقصد";
var received = new OutgoingLetterListItemDto { LetterId = 2001, ErjaId = 3001, SenderUserId = 31, Sender = "ارجاع‌دهنده مستقیم", IsNeshan = true, PrimaryRecipients = new() { Person(24) }, SignerAvatars = new() { Person(42) } };
var signing = new OutgoingLetterListItemDto { LetterId = 2002, IsSigner = true, SenderUserId = 11, Sender = "نویسنده اصلی", IsNeshan = true, PrimaryRecipients = new() { Person(24) }, SignerAvatars = new() { Person(42) } };
await h.Change(page, () => { Probe.Set(page, "folder", "starred"); Probe.Set(page, "items", new List<OutgoingLetterListItemDto> { roundtrip, received, signing }); });
html = ListHtml(await h.Html(listRoot));
Check(Regex.Matches(html, "letter-recipient-avatars").Count == 1 && PhotoCount(html) == 5 && new[] { 21, 22, 41, 31, 11 }.All(id => html.Contains($"/photo/{id}?"))
    && !html.Contains("/photo/24?") && !html.Contains("/photo/42?"),
    "mixed starred rows show combined sent roles while preserving direct referrer and signer-inbox author identities");
received.ErjaId = null;
await h.Change(page, () => { }); html = ListHtml(await h.Html(listRoot));
Check(Regex.Matches(html, "letter-recipient-avatars").Count == 1 && html.Contains("/photo/31?") && !html.Contains("/photo/42?"),
    "a missing ErjaId alone does not reclassify a named received row as sent");
foreach (var folder in new[] { "inbox", "archive", "signing" })
{
    await h.Change(page, () => { Probe.Set(page, "folder", folder); Probe.Set(page, "items", new List<OutgoingLetterListItemDto> { folder == "signing" ? signing : received }); });
    html = ListHtml(await h.Html(listRoot));
    if (folder == "signing")
        Check(html.Contains("/photo/11?") && html.Contains("/photo/42?") && PhotoCount(html) == 2 && html.Contains("فرستنده و امضاکنندگان"),
            "signing: newly approved author-plus-signers row includes co-signers without importing primary recipients");
    else
        Check(html.Contains("/photo/31?") && !html.Contains("letter-recipient-avatars") && !html.Contains("outgoing-external-recipient") && !html.Contains("/photo/42?"),
            $"{folder}: existing direct-referrer identity remains unchanged even if role metadata is present");
}
await h.Change(page, () => Probe.Set(page, "selected", new OutgoingLetterDetailDto { LetterId = 1001, SenderUserId = 12, SenderName = "نویسنده اصلی جزئیات" }));
html = await h.Html(listRoot);
var header = html[html.IndexOf("class=\"paper-h\"", StringComparison.Ordinal)..html.IndexOf("class=\"paper-body", StringComparison.Ordinal)];
Check(header.Contains("/photo/12?") && header.Contains("نویسنده اصلی جزئیات"), "the detail reader still identifies the original author");

await TransportChecks.Run(result, Check);
var sqlServerQuery = await SqlServerTranslationChecks.Run(Check);
var sqlServerSigning = await SqlServerTranslationChecks.RunSigning(Check);

// Layout fixtures cover primary-only, signer-only, dual-role and mixed sets.
var shapes = new[] { (1, 0, false), (0, 1, false), (1, 1, true), (1, 1, false), (2, 2, true),
    (6, 1, false), (1, 14, false), (999, 1, false), (1004, 1, false), (0, 0, false), (0, 2, false), (3, 0, false) };
var previewRows = new List<OutgoingLetterListItemDto>();
foreach (var (primaryCount, signerCount, shared) in shapes)
{
    var index = previewRows.Count;
    var row = new OutgoingLetterListItemDto
    {
        LetterId = 3000 + index, Date = new DateTime(2026, 11, 21, 10, 30, 0), LetterNumber = "۱۴۰۵/ص-" + (3000 + index),
        Title = index == 1 ? "salam — صدور مستقیم بدون گردش داخلی" : index == 6 ? "موضوع طولانی نامهٔ صادره برای حفظ چیدمان و نمایش درست اطلاعات در نمایشگر کوچک" : "پیگیری برنامهٔ اجرایی و تأیید مکاتبه",
        ReceiverOrganization = index == 1 ? "Test Aria" : index == 6 ? "سازمان بیرونی با نام طولانی جهت بررسی عدم بیرون‌زدگی از محدودهٔ ردیف در کارتابل صادره" : "شرکت توسعهٔ پارس",
        ReceiverName = index == 1 ? null : "مدیر مکاتبات", Status = index == 1 ? 3 : 1, SignersTotal = signerCount, SignersSigned = Math.Min(1, signerCount), IsNeshan = index == 5,
        SadereNumber = index == 1 ? "۱۴۰۵/ص-۳۰۰۱" : null,
        PrimaryRecipients = Enumerable.Range(21, primaryCount).Select(id => Person(id, id == 21 ? "سارا احمدی" : id == 22 ? "امیر رضایی" : "گیرنده " + id)).ToList(),
        SignerAvatars = Enumerable.Range(0, signerCount).Select(i => Person(shared && i == 0 ? 21 : index == 1 ? 11 : 2001 + i,
            shared && i == 0 ? "سارا احمدی" : index == 1 ? "فرستندهٔ امضاکننده" : index == 10 ? "نام مشترک" : "امضاکننده " + (i + 1))).ToList()
    };
    previewRows.Add(row);
}
await h.Change(page, () => { Probe.Set(page, "folder", "sent"); Probe.Set(page, "selected", null); Probe.Set(page, "items", previewRows); });
html = ListHtml(await h.Html(listRoot));
Check(Regex.Matches(html, "letter-recipient-avatars").Count == 11 && PhotoCount(html) == 25 && html.Contains("۹۹۹+") && html.Contains("۱۰۰۲ نفر دیگر"),
    "twelve primary/signer/dual/mixed/empty fixtures retain at most three photos and exact accessible overflow counts up to 1005 distinct people");
raw = await h.Renderer.Dispatcher.InvokeAsync(listRoot.ToHtmlString);
var output = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "artifacts"); Directory.CreateDirectory(output);
await File.WriteAllTextAsync(Path.Combine(output, "outgoing-cartable-rendered.html"), raw);
await File.WriteAllTextAsync(Path.Combine(output, "sqlserver-identity-query.sql"), sqlServerQuery);
await File.WriteAllTextAsync(Path.Combine(output, "sqlserver-signing-query.sql"), sqlServerSigning);
await SelfVisibilityChecks.Run(db, service, sql, Check, output);
Console.WriteLine($"ALL {checks} OUTGOING SENT RECIPIENT AND SIGNER CHECKS PASSED (real service/query + SQLite, SQL Server translation only, real client + synthetic HTTP, real Razor; no production SQL/HTTP).");
