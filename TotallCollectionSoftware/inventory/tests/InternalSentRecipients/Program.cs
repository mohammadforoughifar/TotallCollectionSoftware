using System.Net;
using System.Text.RegularExpressions;
using Inventory.Api.Data;
using Inventory.Api.Services;
using Inventory.Api.Services.Office;
using Inventory.Client.Pages.Office.Letters;
using Inventory.Client.Shared;
using Inventory.Shared.Dtos;
using LetterDetailTests;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SentRecipientTests;
using Probe = LetterDetailTests.Probe;

var checks = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + message);
    checks++; Console.WriteLine("PASS: " + message);
}
LetterRecipientAvatarDto Person(int id, string? name = null) => new() { UserId = id, FullName = name ?? $"گیرنده {id}" };

// Execute the complete real GetSentAsync and new batch reader using relational SQLite.
await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
var sql = new SqlRecorder();
await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).AddInterceptors(sql).Options);
await db.Database.EnsureCreatedAsync();
foreach (var id in new[] { 11, 12, 21, 22, 23, 24, 25, 26, 27, 28, 29, 31, 32 })
    db.Users.Add(new User { Id = id, Username = "login-" + id, FirstName = id is 25 or 26 ? "نام" : id == 27 ? null : "کاربر", LastName = id is 25 or 26 ? "مشترک" : id == 27 ? null : id.ToString(), PasswordHash = "NOT-FOR-LIST-OUTPUT" });
for (var id = 1001; id <= 1009; id++)
{
    db.LetterSources.Add(new LetterSource { Id = id, SourceType = 1, IsDelete = id == 1005 });
    db.InnerLetters.Add(new InnerLetter { Id = id, CreatorUserId = id == 1003 ? 12 : 11, Title = "نامه " + id, LetterNumber = id.ToString(), DateSabt = new DateTime(2026, 11, 1).AddDays(id-1000), IsDelete = id == 1004, IsNeshan = id == 1001, Text = new string('X', id == 1001 ? 2*1024*1024 : 10) });
}
var erjaId = 0;
void Recipient(int letter, int user, string type = "گیرنده", int? parent = null, bool deleted = false, bool read = true) =>
    db.Erjas.Add(new Erja { ErjaId = ++erjaId, SourceId = letter, SenderUserId = 11, ReciverUserId = user, Type = type, ParentErjaId = parent, IsDelete = deleted, IsRead = read });
foreach (var id in new[] { 21, 22, 23, 24, 21 }) Recipient(1001, id);
Recipient(1001, 31, "ارجاع"); Recipient(1001, 32, "هامش", read:false);
Recipient(1001, 28, deleted:true); Recipient(1001, 29, parent:1);
Recipient(1002, 25); Recipient(1002, 26);
Recipient(1003, 29); Recipient(1004, 29); Recipient(1005, 29); Recipient(1006, 29);
Recipient(1007, 21); Recipient(1008, 32, "هامش"); Recipient(1009, 27);
db.LetterBayeganis.AddRange(new LetterBayegani { BayeganiId = 1, LetterId = 1006, UserId = 11 }, new LetterBayegani { BayeganiId = 2, LetterId = 1007, UserId = 12 });
db.AppAttachments.Add(new AppAttachment { Id = 1, Module = "InnerLetters", RefId = 1002, FileName = "fixture.pdf" });
await db.SaveChangesAsync(); db.ChangeTracker.Clear(); sql.Commands.Clear();
var service = new InnerLetterService(db, null!, null!, null!, new FileStore());
var result = await service.GetSentAsync(11, null, 1, 50);
Check(result.TotalCount == 5 && result.Items.Select(item => item.LetterId).Order().SequenceEqual(new[] { 1001, 1002, 1007, 1008, 1009 }), "real sent query retains creator/deleted/source-deleted/personal-archive access boundaries");
Check(sql.Commands.Count == 3, "an entire populated page uses count + list + one recipient query, never one detail query per row");
var one = result.Items.Single(item => item.LetterId == 1001);
Check(one.PrimaryRecipients.Select(person => person.UserId).SequenceEqual(new[] { 21, 22, 23, 24 }), "only initial primary recipients are returned, distinct and in original send order");
Check(!one.PrimaryRecipients.Any(person => person.UserId is 31 or 32 or 28 or 29), "action/CC/deleted/later-circulation recipients are excluded");
Check(one.ReciverCount == 7 && !one.IsRead, "legacy total-recipient/read-state semantics remain unchanged");
Check(result.Items.Single(item => item.LetterId == 1002).PrimaryRecipients.Select(person => person.UserId).SequenceEqual(new[] { 25, 26 }), "same display name does not merge different users");
Check(result.Items.Single(item => item.LetterId == 1009).PrimaryRecipients.Single().FullName == "login-27", "missing first/last names use the existing username fallback");
Check(result.Items.Single(item => item.LetterId == 1008).PrimaryRecipients.Count == 0, "CC-only legacy letters do not pretend their sender or CC is a primary recipient");
Check(sql.Commands.All(command => !command.Contains("\"Text\"") && !command.Contains("\"PasswordHash\"") && !command.Contains("\"PhotoPath\"")), "list/recipient reads never select heavy letter bodies, passwords or stored photo paths");
Check(db.ChangeTracker.Entries().Count() == 0 && sql.Commands.All(command => command.StartsWith("SELECT")), "loading recipient photos is read-only and does not track or mutate workflow entities");
sql.Commands.Clear(); var small = await service.GetSentAsync(11, null, 1, 1);
Check(small.Items.Single().LetterId == 1009 && small.TotalCount == 5 && sql.Commands.Count == 3, "pagination occurs before recipient hydration; query count is independent of page size");
sql.Commands.Clear(); var pageTwo = await service.GetSentAsync(11, null, 2, 1);
Check(pageTwo.Items.Single().LetterId == 1008 && pageTwo.Items[0].PrimaryRecipients.Count == 0, "recipient identities are scoped to the requested page only");
var starred = await service.GetSentAsync(11, null, 1, 20, starredOnly:true);
Check(starred.Items.Single().LetterId == 1001 && starred.Items[0].PrimaryRecipients.Count == 4, "starred sent letters receive the same primary-recipient metadata");
var attached = await service.GetSentAsync(11, null, 1, 20, attachOnly:true);
Check(attached.Items.Single().LetterId == 1002 && attached.Items[0].PrimaryRecipients.Count == 2, "attachment filtering retains its original server semantics");
var searched = await service.GetSentAsync(11, "1007", 1, 20);
Check(searched.Items.Single().LetterId == 1007 && searched.Items[0].PrimaryRecipients.Single().UserId == 21, "search and a different user's archive do not hide or misattribute sent recipients");
sql.Commands.Clear(); await InternalSentRecipientReader.PopulateAsync(db.Erjas, Array.Empty<InnerLetterListItemDto>());
Check(sql.Commands.Count == 0, "an empty page does not perform an unbounded recipient lookup");

await using var h = new Harness();
var singleRoot = await h.Render<LetterRecipientAvatars>(new() { ["Recipients"] = new List<LetterRecipientAvatarDto> { Person(21) } });
var html = await h.Html(singleRoot);
Check(html.Contains("/api/auth/users/photo/21?t=0") && html.Contains("is-single") && !html.Contains("recipient-avatar-more"), "one recipient uses their real login photo at the original single-avatar size");
Check(html.Contains("https://api.test.invalid/") && html.Contains("onerror=") && System.Net.WebUtility.HtmlDecode(html).Contains(Inventory.Shared.UserPhotoDefaults.DataUrl), "recipient photos reuse API-base handling and the shared built-in missing-photo fallback");
var twoRoot = await h.Render<LetterRecipientAvatars>(new() { ["Recipients"] = new[] { Person(21,"نام مشترک"), Person(22,"نام مشترک") } });
html = await h.Html(twoRoot);
Check(Regex.Matches(html,"/api/auth/users/photo/").Count == 2 && html.Contains("is-multiple"), "two recipients remain separate photos even with identical names");
var manyRoot = await h.Render<LetterRecipientAvatars>(new() { ["Recipients"] = Enumerable.Range(21,7).Select(id => Person(id)).ToArray() });
html = await h.Html(manyRoot);
Check(Regex.Matches(html,"/api/auth/users/photo/").Count == 3 && html.Contains("+۴"), "seven recipients show exactly three photos plus the four-person remainder");
Check(html.Contains("گیرنده 27") && html.Contains("۴ گیرندهٔ اصلی دیگر"), "overflow retains real names in the tooltip and an accessible count");
Check(html.Contains("role=\"group\"") && html.Contains("aria-label=") && html.Contains("dir=\"ltr\""), "avatar groups have accessible labels and a stable RTL plus-counter");
var duplicates = await h.Render<LetterRecipientAvatars>(new() { ["Recipients"] = new[] { Person(21), Person(21), Person(0), Person(-1), Person(22) } });
html = await h.Html(duplicates);
Check(Regex.Matches(html,"/api/auth/users/photo/").Count == 2 && !html.Contains("/photo/0?") && !html.Contains("/photo/-"), "defensive rendering deduplicates user IDs and never requests invalid photo IDs");
var missing = await h.Render<LetterRecipientAvatars>(new() { ["FallbackName"] = "نام گیرندهٔ قدیمی" });
html = await h.Html(missing);
Check(html.Contains("user-avatar-default") && html.Contains("نام گیرندهٔ قدیمی") && !html.Contains("/api/auth/users/photo/"), "legacy/missing metadata falls back to a named default, never guesses the sender's photo");
var unsafeName = await h.Render<LetterRecipientAvatars>(new() { ["Recipients"] = new[] { Person(21,"<script>alert(1)</script>") } });
var raw = await h.Renderer.Dispatcher.InvokeAsync(unsafeName.ToHtmlString);
Check(!raw.Contains("<script>") && raw.Contains("&lt;script&gt;"), "recipient names are HTML-encoded in tooltips and accessibility labels");
var large = await h.Render<LetterRecipientAvatars>(new() { ["Recipients"] = Enumerable.Range(1,1000).Select(id => Person(id)).ToArray() });
html = await h.Html(large);
Check(Regex.Matches(html,"/api/auth/users/photo/").Count == 3 && html.Contains("+۹۹۷"), "even a thousand recipients never cause a thousand image elements/downloads");
Check(!html.Contains("گیرنده 1000") && html.Contains("۹۸۸ نفر دیگر"), "large recipient sets keep tooltips bounded while preserving the exact hidden-person count");
var huge = await h.Render<LetterRecipientAvatars>(new() { ["Recipients"] = Enumerable.Range(1,1005).Select(id => Person(id)).ToArray() });
html = await h.Html(huge);
Check(html.Contains("۹۹۹+") && html.Contains("۱۰۰۲ گیرندهٔ اصلی دیگر"), "very large distribution lists use a bounded badge while retaining the exact count for accessibility/tooltips");

var listRoot = await h.Render<LetterCartable>(new() { ["Tab"] = "sent" }); var page = h.Capture.Last<LetterCartable>();
var row = new InnerLetterListItemDto { LetterId = 1001, Date = new DateTime(2026,11,21), LetterNumber = "1001", Title = "آزمون گیرندگان اصلی", SenderUserId = 999, Reciver = "گیرنده اصلی", ReciverCount = 50, PrimaryRecipients = new() { Person(21,"گیرنده اصلی"), Person(22) } };
await h.Change(page, () => Probe.Set(page,"items",new List<InnerLetterListItemDto>{row}));
html = await h.Html(listRoot); var start = html.IndexOf("class=\"mail ",StringComparison.Ordinal); var end = html.IndexOf("<main",StringComparison.Ordinal); var rowHtml = html[start..end];
Check(rowHtml.Contains("/photo/21?") && rowHtml.Contains("/photo/22?") && !rowHtml.Contains("/photo/999?"), "actual sent cartable renders recipients, not the original/current sender");
Check(rowHtml.Contains("به: گیرنده اصلی +۱") && !rowHtml.Contains("+۴۹"), "sent row caption counts only the approved primary recipients, not CC/action totals");
Check(rowHtml.Contains("mail-sent-recipients") && rowHtml.Contains("who-val"), "compact sent rows use scoped wrapping/ellipsis without changing other row layouts");
Check(!h.Control.Calls.Any(call => call.Method == "GetDetailAsync"), "rendering photos never opens each letter or downloads its body");
row.IsNeshan = true; await h.Change(page, () => Probe.Set(page,"folder","starred"));
Check((await h.Html(listRoot)).Contains("/photo/22?"), "sent rows in the mixed starred list retain recipient photos");
row.ErjaId = 2001; row.Sender = "ارجاع‌دهنده مستقیم"; row.SenderUserId = 31;
await h.Change(page, () => Probe.Set(page,"folder","inbox")); html = await h.Html(listRoot);
start = html.IndexOf("class=\"mail ",StringComparison.Ordinal); end = html.IndexOf("<main",StringComparison.Ordinal); rowHtml = html[start..end];
Check(rowHtml.Contains("/photo/31?") && !rowHtml.Contains("letter-recipient-avatars"), "received cartable keeps the direct sender/referrer photo and its existing layout");
await h.Change(page, () => Probe.Set(page,"selected",new InnerLetterDetailDto { LetterId = 1001, SenderUserId = 11, SenderName = "نویسنده اصلی" }));
Check((await h.Html(listRoot)).Contains("/photo/11?"), "detail reader continues to identify the original author");

// Export actual rendered Razor for offline responsive/browser checks, not hand-copied markup.
var previewRows = new List<InnerLetterListItemDto>();
foreach (var count in new[] { 1,2,3,7,15,1000,1005,0 })
    previewRows.Add(new() { LetterId = 2000+count, Date = new DateTime(2026,11,21,10,30,0), LetterNumber = "۱۴۰۵/"+(2000+count), Title = count == 15 ? "موضوع طولانی نامه برای بررسی حفظ چیدمان در نمایشگرهای کوچک و جلوگیری از بیرون‌زدگی" : "پیگیری برنامهٔ اجرایی واحد مالی", Reciver = count == 0 ? "گیرنده بدون اطلاعات عکس" : "سارا احمدی", PrimaryRecipients = Enumerable.Range(21,count).Select(id => Person(id, id == 21 ? "سارا احمدی" : id == 22 ? "امیر رضایی" : "گیرنده "+id)).ToList() });
await h.Change(page, () => { Probe.Set(page,"folder","sent"); Probe.Set(page,"selected",null); Probe.Set(page,"items",previewRows); });
raw = await h.Renderer.Dispatcher.InvokeAsync(listRoot.ToHtmlString);
var output = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory,"artifacts"); Directory.CreateDirectory(output);
await File.WriteAllTextAsync(Path.Combine(output,"sent-cartable-rendered.html"),raw);
Console.WriteLine($"ALL {checks} INTERNAL SENT RECIPIENT CHECKS PASSED (real service/entities/query with SQLite + real Razor; no production SQL/HTTP).");
