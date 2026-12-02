using System.Net;
using Inventory.Client.Services;
using Inventory.Client.Shared;
using Inventory.Shared.Dtos;
using LetterDetailTests;

namespace LetterReplyTests;

public static class UiChecks
{
    public static async Task Run(Action<bool, string> check, string artifacts)
    {
        var draft = new LetterReplyRequest();
        var first = draft.For("inner", 101, 1012, " text ", false);
        check(first != Guid.Empty && first == draft.For("inner", 101, 1012, "text", false), "Client keeps the same key for a trimmed unchanged retry");
        check(first != draft.For("inner", 101, 1012, "text changed", false), "Client generates a new key for changed content");
        var previous = draft.For("inner", 101, 1012, "text", false); draft.Reset();
        check(previous != draft.For("inner", 101, 1012, "text", false), "A deliberately new response gets a fresh key even with identical text");
        foreach (var kind in new[] { "inner", "outgoing", "incoming" })
        {
            await using var h = new UiHarness();
            var root = await h.Render<LetterConversation>(new() { ["Kind"] = kind, ["SourceId"] = 101 });
            var component = h.Capture.Last<LetterConversation>();
            var html = WebUtility.HtmlDecode(await h.Html(root));
            check(h.State.Gets.Single().Path == $"api/letter-replies/{kind}/101" && h.State.Gets[0].Token.CanBeCanceled, $"{kind}: shared footer uses one independent cancellable history GET");
            check(html.Contains("پاسخ‌ها و گفت‌وگو") && html.Contains("data-reply-id=\"4\"") && html.Contains("data-reply-composer"), $"{kind}: rendered professional conversation includes messages and root composer");
            check(html.Contains("/api/auth/users/photo/2?") && html.Contains("/api/auth/users/photo/3?") && html.Contains("data-default-avatar"), $"{kind}: authors use real login photo namespace and shared default fallback");
            await h.Act(component, "LoadOlderAsync");
            html = WebUtility.HtmlDecode(await h.Html(root));
            check(html.Contains("زمان پاسخ قبلی ثبت نشده") && Probe.Get<List<LetterReplyDto>>(component, "items").Count == 4, $"{kind}: older page prepends without duplicates and unknown legacy date is explicit");
            var privateParent = h.State.Rows.Single(x => x.Id == 3);
            await h.Act(component, "ReplyTo", privateParent);
            html = WebUtility.HtmlDecode(await h.Html(root));
            check(html.Contains("همان دو نفر") && html.Contains("lc-target"), $"{kind}: private parent produces locked audience guidance and quoted reply target");
            await h.Change(component, () => Probe.Set(component, "text", "پاسخ آزمایشی جدید"));
            await h.Act(component, "SendAsync");
            var post = (AddLetterReplyDto)h.State.Posts.Single().Body;
            check(post.ParentReplyId == 3 && !post.ShowForAll && post.RequestId != Guid.Empty, $"{kind}: threaded UI sends explicit parent and locked private flag");
            check(h.State.Gets.Count == 2 && Probe.Get<List<LetterReplyDto>>(component, "items").Count == 5, $"{kind}: reply is merged without refetching letter body or entire history");
            check(Probe.Get<string>(component, "text") == "" && !Probe.Get<bool>(component, "sending"), $"{kind}: successful submission clears draft and unlocks composer");
            await h.Change(component, () => Probe.Set(component, "text", "پاسخ مستقل"));
            await h.Act(component, "SendAsync");
            var channel = kind == "inner" ? "letters" : kind + "-letters";
            check(h.State.Posts.Last().Path == $"api/{channel}/erja/1012/answer" && h.State.Posts.Last().Body is AnswerErjaDto { RequestId: not null }, $"{kind}: new root targets existing module-gated answer endpoint with retry ID");
            check(h.State.Gets.Last().Path == $"api/letter-replies/{kind}/101", $"{kind}: root success refreshes only the lightweight history");
            await File.WriteAllTextAsync(Path.Combine(artifacts, kind + "-conversation.html"), await h.Html(root));
        }
        await RetryAndEncoding(check, artifacts);
        await StaleRequests(check);
        await EntrySurfaces(check, artifacts);
    }
    private static async Task RetryAndEncoding(Action<bool, string> check, string artifacts)
    {
        await using var h = new UiHarness();
        h.State.FailNextLoad = true;
        var root = await h.Render<LetterConversation>(new() { ["Kind"] = "inner", ["SourceId"] = 101 });
        var c = h.Capture.Last<LetterConversation>();
        check(WebUtility.HtmlDecode(await h.Html(root)).Contains("تلاش دوباره") && !Probe.Get<bool>(c, "canReply"), "History failure exposes retry but not an unauthorized composer");
        await h.Act(c, "RetryAsync");
        check(Probe.Get<List<LetterReplyDto>>(c, "items").Count == 3 && Probe.Get<bool>(c, "canReply"), "Retry loads history and restores server-approved compose permission");
        await h.Act(c, "ReplyTo", h.State.Rows.Single(x => x.Id == 2));
        await h.Change(c, () => Probe.Set(c, "text", "متن حفظ‌شده برای تلاش مجدد"));
        h.State.LoseNextAck = true;
        await h.Act(c, "SendAsync");
        check(Probe.Get<string>(c, "text") == "متن حفظ‌شده برای تلاش مجدد" && WebUtility.HtmlDecode(await h.Html(root)).Contains("بدون ثبت تکراری"), "Lost acknowledgement retains draft and explains safe retry");
        await h.Act(c, "SendAsync");
        var attempts = h.State.Posts.Select(x => ((AddLetterReplyDto)x.Body).RequestId).ToArray();
        check(attempts.Length == 2 && attempts[0] == attempts[1] && h.State.Rows.Count(x => x.Text == "متن حفظ‌شده برای تلاش مجدد") == 1, "UI retry reuses logical request ID after committed-but-unacknowledged submission");
        var raw = "<img src=x onerror=alert(1)><script>alert(2)</script>";
        h.State.Rows.Add(new() { Id = 90, AuthorUserId = 3, AuthorName = raw, AddresseeUserId = 2, AddresseeName = raw, Text = raw, ParentReplyId = 2, ParentAuthorName = raw, ParentExcerpt = raw, ShowForAll = true, TypeTaeed = 99 });
        await h.Act(c, "RefreshAsync");
        var html = await h.Html(root);
        check(!html.Contains("<script>") && !html.Contains("<img src=x") && html.Contains("&lt;script&gt;"), "Message, author and quote fields are Razor-encoded rather than injected markup");
        check(!html.Contains("lc-rejected"), "Unknown legacy approval codes are not mislabeled as rejection");
        await File.WriteAllTextAsync(Path.Combine(artifacts, "encoded-conversation.html"), html);
        h.State.FailNextLoad = true;
        await h.Act(c, "RefreshAsync");
        check(Probe.Get<List<LetterReplyDto>>(c, "items").Count == 0 && !Probe.Get<bool>(c, "canReply"), "Failed permission/session refresh clears previously displayed private content");
        h.State.Rows.Clear(); await h.Act(c, "RetryAsync");
        check(WebUtility.HtmlDecode(await h.Html(root)).Contains("هنوز پاسخی برای نمایش ندارید"), "No-visible-messages state does not reveal hidden message counts");
    }
    private static async Task StaleRequests(Action<bool, string> check)
    {
        await using var h = new UiHarness();
        var pending = new TaskCompletionSource<LetterReplyPageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        h.State.LoadOverride = (path, token) => pending.Task; // deliberately ignores cancellation
        var root = await h.Begin<LetterConversation>(new() { ["Kind"] = "inner", ["SourceId"] = 101 });
        var c = h.Capture.Last<LetterConversation>();
        check(WebUtility.HtmlDecode(await h.Html(root)).Contains("در حال دریافت پاسخ‌ها"), "Loading state is rendered while the independent history request is pending");
        var oldToken = h.State.Gets.Single().Token;
        h.State.LoadOverride = (_, _) => Task.FromResult(new LetterReplyPageDto { Items = new() { new() { Id = 50, Text = "NEW-LETTER" } } });
        await h.Change(c, () => c.SourceId = 102);
        await h.Act(c, "OnParametersSetAsync");
        pending.SetResult(new() { Items = new() { new() { Id = 51, Text = "OLD-PRIVATE-LETTER" } } });
        await root.QuiescenceTask; await h.Flush();
        check(oldToken.IsCancellationRequested && !WebUtility.HtmlDecode(await h.Html(root)).Contains("OLD-PRIVATE-LETTER") && Probe.Get<List<LetterReplyDto>>(c, "items").Single().Text == "NEW-LETTER", "Switching letters cancels stale GET and ignores late response even if transport ignores cancellation");
        h.State.LoadOverride = (_, _) => Task.FromResult(new LetterReplyPageDto());
        await h.Renderer.Dispatcher.InvokeAsync(() => h.Session.SetUser(1)); await h.Flush();
        check(Probe.Get<List<LetterReplyDto>>(c, "items").Count == 0 && Probe.Get<string>(c, "text") == "", "Authentication change clears former account's history and draft");
        var subscribers = h.Session.Subscribers;
        await h.Renderer.Dispatcher.InvokeAsync(c.Dispose);
        check(subscribers > 0 && h.Session.Subscribers == 0, "Conversation releases authentication and realtime subscriptions on disposal");
        await using var second = new UiHarness();
        var r2 = await second.Render<LetterConversation>(new() { ["Kind"] = "inner", ["SourceId"] = 101 });
        var c2 = second.Capture.Last<LetterConversation>();
        var ack = new TaskCompletionSource<LetterReplyDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        second.State.SendOverride = _ => ack.Task;
        await second.Act(c2, "ReplyTo", second.State.Rows[1]); await second.Change(c2, () => Probe.Set(c2, "text", "PENDING"));
        var send = second.Act(c2, "SendAsync"); await second.Flush();
        await second.Change(c2, () => c2.SourceId = 102); await second.Act(c2, "OnParametersSetAsync");
        ack.SetResult(new() { Id = 99, Text = "OLD-SEND-RESULT" }); await send;
        check(!WebUtility.HtmlDecode(await second.Html(r2)).Contains("OLD-SEND-RESULT"), "Late POST acknowledgement cannot insert former letter's message into new letter");
    }
    private static async Task EntrySurfaces(Action<bool, string> check, string artifacts)
    {
        await using var h = new UiHarness();
        var innerRoot = await h.Render<TestInnerCartable>(); var inner = h.Capture.Last<TestInnerCartable>();
        await h.Change(inner, () => { Probe.Set(inner, "selected", new InnerLetterDetailDto { LetterId = 101, Title = "بررسی پیشنهاد همکاری", MyErja = new() { ErjaId = 1012, Answer = "OLD-ANSWER" } }); Probe.Set(inner, "readerOpen", true); });
        await h.Act(inner, "OpenReply");
        check(Probe.Get<string>(inner, "replyText") == "" && WebUtility.HtmlDecode(await h.Html(innerRoot)).Contains("data-letter-conversation=\"inner\""), "Internal cartable (and redirect route) footer is wired; root form is blank, not edit-prefilled");
        await h.Change(inner, () => Probe.Set(inner, "replyText", "متن حفظ‌شده پس از خطا"));
        await h.Act(inner, "SubmitReply", 0); // fail-fast legacy service simulates failed request
        check(Probe.Get<bool>(inner, "replyOpen") && Probe.Get<string>(inner, "replyText") == "متن حفظ‌شده پس از خطا", "Internal legacy root modal remains open with draft after failed submission");
        var outgoingRoot = await h.Render<TestOutgoingCartable>(); var outgoing = h.Capture.Last<TestOutgoingCartable>();
        await h.Change(outgoing, () => { Probe.Set(outgoing, "selected", new OutgoingLetterDetailDto { LetterId = 201, Title = "ارسال گزارش ماهانه", MyErja = new() { ErjaId = 2012, Answer = "OLD-ANSWER" } }); Probe.Set(outgoing, "readerOpen", true); });
        await h.Act(outgoing, "OpenReply");
        check(Probe.Get<string>(outgoing, "replyText") == "" && WebUtility.HtmlDecode(await h.Html(outgoingRoot)).Contains("data-letter-conversation=\"outgoing\""), "Outgoing cartable footer is wired and root form starts blank");
        await h.Change(outgoing, () => Probe.Set(outgoing, "replyText", "متن حفظ‌شده پس از خطا"));
        await h.Act(outgoing, "SubmitReply", 0);
        check(Probe.Get<bool>(outgoing, "replyOpen") && Probe.Get<string>(outgoing, "replyText") == "متن حفظ‌شده پس از خطا", "Outgoing legacy root modal remains open with draft after failed submission");
        var viewRoot = await h.Render<OutgoingLetterAvatarTests.TestLetterView>(); var view = h.Capture.Last<OutgoingLetterAvatarTests.TestLetterView>();
        await h.Change(view, () => { Probe.Set(view, "letter", new OutgoingLetterDetailDto { LetterId = 201, Title = "ارسال گزارش ماهانه" }); });
        check(WebUtility.HtmlDecode(await h.Html(viewRoot)).Contains("data-letter-conversation=\"outgoing\""), "Standalone outgoing view includes the same conversation footer");
        var incomingRoot = await h.Render<TestIncomingCartable>(); var incoming = h.Capture.Last<TestIncomingCartable>();
        await h.Change(incoming, () => { Probe.Set(incoming, "activeDetail", new IncomingLetterDetailDto { LetterId = 301, Title = "درخواست اطلاعات تکمیلی" }); Probe.Set(incoming, "loading", false); Probe.Set(incoming, "readerOpen", true); });
        check(WebUtility.HtmlDecode(await h.Html(incomingRoot)).Contains("data-letter-conversation=\"incoming\""), "Incoming cartable reader includes conversation footer");
        var modalRoot = await h.Render<Inventory.Client.Pages.Office.Letters.Incoming.IncomingLetterViewModal>();
        var modal = h.Capture.Last<Inventory.Client.Pages.Office.Letters.Incoming.IncomingLetterViewModal>();
        await h.Change(modal, () => { Probe.Set(modal, "letter", new IncomingLetterDetailDto { LetterId = 301, Title = "درخواست اطلاعات تکمیلی" }); Probe.Set(modal, "visible", true); });
        check(WebUtility.HtmlDecode(await h.Html(modalRoot)).Contains("data-letter-conversation=\"incoming\""), "Incoming modal reused by unified secretariat includes conversation footer");
        var sheetRoot = await h.Render<Inventory.Client.Pages.Office.Letters.Incoming.IncomingErjaSheet>();
        var sheet = h.Capture.Last<Inventory.Client.Pages.Office.Letters.Incoming.IncomingErjaSheet>();
        await h.Act(sheet, "OpenAnswer", 3012, 128);
        await h.Change(sheet, () => Probe.Set(sheet, "matn", "متن حفظ‌شده پس از خطا"));
        await h.Act(sheet, "SubmitAsync");
        check(Probe.Get<bool>(sheet, "visible") && Probe.Get<bool>(sheet, "answerPrivate") && Probe.Get<string>(sheet, "matn") == "متن حفظ‌شده پس از خطا", "Incoming root sheet defaults private and keeps its draft visible on failed submission");
        await File.WriteAllTextAsync(Path.Combine(artifacts, "internal-detail-footer.html"), await h.Html(innerRoot));
        await File.WriteAllTextAsync(Path.Combine(artifacts, "incoming-detail-footer.html"), await h.Html(incomingRoot));
    }
}
