using System.Reflection;
using Inventory.Client.Pages.Office.Letters;
using Inventory.Client.Pages.Office.Letters.Outgoing;
using Inventory.Client.Services;
using Inventory.Shared.Dtos;
using Inventory.Shared.Security;
using LetterDetailTests;
using Microsoft.AspNetCore.Components;

await Suite.Run();

static class Suite
{
    private static int checks;
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + label);
        Console.WriteLine("PASS: " + label); checks++;
    }
    private static TaskCompletionSource<object> Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static object Letter(int id, bool inner) => inner ? Controls.InnerLetter(id) : Controls.OutgoingLetter(id);
    private static void Pending(Harness h, bool inner, Dictionary<int, TaskCompletionSource<object>> gates)
    {
        if (inner) h.Control.Inner = async (id, _) => (InnerLetterDetailDto)await gates[id].Task;
        else h.Control.Outgoing = async (id, _) => (OutgoingLetterDetailDto)await gates[id].Task;
    }
    private static int Selected(ComponentBase page, bool inner) => inner
        ? Probe.Get<InnerLetterDetailDto?>(page, "selected")?.LetterId ?? 0
        : Probe.Get<OutgoingLetterDetailDto?>(page, "selected")?.LetterId ?? 0;
    public static async Task Run()
    {
        CacheAndSafety();
        await Lifetimes();
        await Cartable<LetterCartable>(true);
        await Cartable<OutgoingLetterCartable>(false);
        await DirectLink<LetterCartable>(true, "letters?open=41");
        await DirectLink<OutgoingLetterCartable>(false, "outgoing-letters?open=41");
        await Standalone();
        await ServiceCancellation();
        Console.WriteLine($"ALL {checks} LETTER DETAIL CHECKS PASSED (real Razor/services, synthetic transport; no production HTTP/SQL).");
    }
    private static void CacheAndSafety()
    {
        var source = "<p dir=\"rtl\">متن نامه</p><img src=\"data:image/png;base64," + new string('A', 4 * 1024 * 1024) + "\" onerror=\"alert(1)\"/><script>alert(2)</script>";
        var cache = new SanitizedLetterBody(deferImages: true);
        var first = cache.Get(source).Value;
        Check(first.Contains(new string('A', 4 * 1024 * 1024)), "four-megabyte inline image bytes are preserved, not truncated or recompressed");
        Check(first.Contains("loading=\"lazy\" decoding=\"async\""), "detail-only native image hints defer offscreen loading and synchronous decoding");
        Check(!first.Contains("onerror") && !first.Contains("<script"), "cached display HTML is sanitized before it reaches markup");
        Check(Enumerable.Range(0, 100).All(_ => ReferenceEquals(first, cache.Get(source).Value)), "100 renders reuse the exact safe string without repeated sanitization");
        var equalSource = new string(source.ToCharArray());
        Check(!ReferenceEquals(source, equalSource) && ReferenceEquals(first, cache.Get(equalSource).Value), "identical text deserialized during a metadata refresh reuses the safe result");
        var updated = cache.Get("<p>ویرایش تازه</p>").Value;
        Check(!ReferenceEquals(updated, first) && updated.Contains("ویرایش"), "a genuinely edited body invalidates the one-entry cache");
        cache.Reset();
        Check(cache.Get(null).Value is null, "closing a reader releases its cached source and output");
        var standard = new SanitizedLetterBody().Get("<img src=\"data:image/png;base64,AAAA\"/>").Value;
        Check(!standard.Contains("loading="), "default/incoming callers retain their existing image-render policy");
        var attack = RichLetterHtml.Sanitize("<svg><script>alert(1)</script></svg><img src=\"javascript:alert(1)\" onload=\"bad()\"><a href=\"javascript:bad()\">x</a><p style=\"color:red;background-image:url(evil)\">safe</p>");
        Check(!attack.Contains("javascript:") && !attack.Contains("onload") && !attack.Contains("<svg") && !attack.Contains("<script") && !attack.Contains("url("), "allow-list and executable-content protections remain active");
        Check(RichLetterHtml.Sanitize("<P dir='rtl'><b>A</b><br/><img src='https://example.invalid/a.png' /></P>") == "<p dir=\"rtl\"><b>A</b><br /><img src=\"https://example.invalid/a.png\" /></p>", "tag prefix optimization preserves normal rich HTML exactly");
        Check(RichLetterHtml.Sanitize("<table><tr><td colspan='2'>A</td></tr></table>").Contains("colspan=\"2\""), "tables and approved attributes remain intact");
        Check(!RichLetterHtml.Sanitize("<img src=\"data:image/svg+xml;base64,AAAA\"/>").Contains("src="), "SVG data URLs remain prohibited");
        Check(RichLetterHtml.Sanitize("<img src=\"data:image/png;base64,AA-A\"/>") == "<img />", "invalid base64 characters are still rejected");
        Check(RichLetterHtml.Sanitize("< p >A< / p >") == "<p>A</p>", "unusual permitted whitespace is preserved by the faster prefix parser");
        Check(RichLetterHtml.Sanitize("<p_bad>x</p_bad>") == "x", "tag word-boundary validation is not weakened");
        Check(!RichLetterHtml.Sanitize("&lt;img src='javascript:bad()' onerror='bad()'&gt;").Contains("onerror"), "escaped markup is decoded and then sanitized, never trusted directly");
    }
    private static async Task Lifetimes()
    {
        var notifications = 0;
        using var progress = new LoadProgress(() => { notifications++; return Task.CompletedTask; });
        progress.Start();
        Check(progress.Value == 7, "progress is visible immediately at request start");
        await Task.Delay(150);
        Check(progress.Value > 7 && progress.Value <= 92, "estimated progress advances without claiming completion");
        var finishing = progress.FinishAsync();
        Check(progress.Value == 100, "only explicit completion reaches 100");
        progress.Start(); await finishing;
        Check(progress.Value > 0 && progress.Value < 100, "an old completion cannot clear the next request's progress");
        progress.Reset(); await Task.Delay(130);
        Check(progress.Value == 0, "cancel/reset stops later timer updates");
        progress.Dispose(); var before = notifications; progress.Start(); await Task.Delay(130);
        Check(progress.Value == 0 && notifications == before, "disposed progress cannot notify or restart");
        using var load = new LetterDetailLoad(() => Task.CompletedTask);
        var old = load.Begin(1); var current = load.Begin(2);
        Check(old.IsCancellationRequested && load.IsCurrent(current) && !load.IsCurrent(old), "a newer letter cancels and supersedes its predecessor");
        await load.CompleteAsync(old);
        Check(load.IsLoading && load.LetterId == 2, "stale completion cannot finish a newer load");
        load.Fail(old);
        Check(load.IsLoading, "stale failure cannot clear a newer load");
        load.Cancel();
        Check(current.IsCancellationRequested && !load.IsLoading && load.Progress.Value == 0, "closing cancels the request and progress together");
        var fallback = await LetterDetailLoad.OptionalAsync(() => Task.FromException<string>(new Exception("fixture")), "fallback", CancellationToken.None);
        Check(fallback == "fallback", "optional metadata failure does not hide the letter");
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        var didCancel = false;
        try { await LetterDetailLoad.OptionalAsync(() => Task.FromResult("x"), "fallback", cancelled.Token); }
        catch (OperationCanceledException) { didCancel = true; }
        Check(didCancel, "optional metadata cancellation is not swallowed as a success");
    }
    private static async Task Cartable<T>(bool inner) where T : ComponentBase
    {
        var label = inner ? "internal" : "outgoing";
        await using var h = new Harness();
        var root = await h.Render<T>(new() { ["Tab"] = "inbox" }); var page = h.Capture.Last<T>();
        var gates = Enumerable.Range(1, 7).ToDictionary(i => i, _ => Gate()); Pending(h, inner, gates);
        var first = h.Act(page, "OpenById", 1); await h.Flush();
        var load = Probe.Get<LetterDetailLoad>(page, "detailLoad");
        var pendingHtml = await h.Html(root);
        Check(load.IsLoading && Probe.Get<bool>(page, "readerOpen") && pendingHtml.Contains("data-letter-detail-progress") && pendingHtml.Contains("aria-busy=\"true\""), label + ": reader, accessible busy state and progress appear before the detail request returns");
        await h.Act(page, "OpenById", 1);
        Check(h.Control.Calls.Count(c => c.Method == "GetDetailAsync" && c.Id == 1) == 1, label + ": repeated click on a pending letter does not duplicate the body download");
        var oldToken = h.Control.Calls.First(c => c.Method == "GetDetailAsync").Token;
        Check(oldToken.CanBeCanceled, label + ": the UI passes a real cancellation token to the detail service");
        var second = h.Act(page, "OpenById", 2); await h.Flush();
        Check(oldToken.IsCancellationRequested, label + ": choosing another row cancels the old detail request");
        gates[2].SetResult(Letter(2, inner)); await second;
        Check(Selected(page, inner) == 2 && load.Progress.Value == 0, label + ": completed selection belongs to the latest row");
        var html = await h.Html(root);
        Check(html.Contains("loading=\"lazy\" decoding=\"async\"") && !html.Contains("onerror=\"alert"), label + ": the real reader renders safe, deferred inline images");
        gates[1].SetResult(Letter(1, inner)); await first;
        Check(Selected(page, inner) == 2, label + ": late response cannot replace the selected letter");
        Check(!h.Control.Calls.Any(c => c.Method.StartsWith("Mark") && c.Id is 1 or 1001 or 2001), label + ": superseded letters are not marked read by stale completion");
        await h.Change(page, () => { });
        Check((await h.Html(root)).Contains("loading=\"lazy\""), label + ": unrelated rerender preserves the cached image body");
        var closing = h.Act(page, "OpenById", 3); await h.Flush(); await h.Act(page, "CloseReader");
        gates[3].SetResult(Letter(3, inner)); await closing;
        Check(Selected(page, inner) == 0 && !Probe.Get<bool>(page, "readerOpen") && load.Progress.Value == 0, label + ": closing during load never reopens a late response");
        var leaving = h.Act(page, "OpenById", 4); await h.Flush(); await h.Act(page, "SetFolder", "sent");
        gates[4].SetResult(Letter(4, inner)); await leaving;
        Check(Selected(page, inner) == 0 && Probe.Get<string>(page, "folder") == "sent" && load.Progress.Value == 0, label + ": folder changes reject late detail results");
        var failed = h.Act(page, "OpenById", 5); await h.Flush(); gates[5].SetException(new InvalidOperationException("synthetic access failure")); await failed;
        Check(Selected(page, inner) == 0 && load.Progress.Value == 0 && (await h.Html(root)).Contains("تلاش دوباره"), label + ": failure ends progress, hides old data and offers retry");
        if (inner) h.Control.Inner = (id, _) => Task.FromResult(Controls.InnerLetter(id));
        else h.Control.Outgoing = (id, _) => Task.FromResult(Controls.OutgoingLetter(id));
        await h.Act(page, "LoadDetailAsync", 5);
        Check(Selected(page, inner) == 5 && Probe.Get<string?>(page, "detailError") is null, label + ": retry succeeds without leaving the reader");
        h.Control.FailAttachments = true; await h.Act(page, "OpenById", 6);
        Check(Selected(page, inner) == 6 && !load.IsLoading, label + ": an optional attachment-list failure does not hide readable text");
        h.Control.FailAttachments = false;
        var files = new TaskCompletionSource<List<LetterAttachmentDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Control.Attachments = id => id == 31 ? files.Task : Task.FromResult(new List<LetterAttachmentDto>());
        var metadata = h.Act(page, "OpenById", 31); await h.Flush();
        Check(load.IsLoading && (await h.Html(root)).Contains("data-letter-detail-progress"), label + ": progress remains active while optional metadata is pending");
        await h.Act(page, "OpenById", 32);
        files.SetResult(new List<LetterAttachmentDto> { new() }); await metadata;
        Check(Selected(page, inner) == 32 && Probe.Get<List<LetterAttachmentDto>>(page, "attachments").Count == 0, label + ": late noncancellable attachment results cannot contaminate another letter");
        Check(!h.Control.Calls.Any(c => c.Method.StartsWith("Mark") && c.Id is 31 or 1031 or 2031), label + ": cancellation during metadata preparation prevents subsequent read-status writes");
        h.Control.Attachments = null;
        var read = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Control.MarkRead = (_, id) => id == (inner ? 1033 : 33) ? read.Task : Task.CompletedTask;
        var reading = h.Act(page, "OpenById", 33); await h.Flush();
        await h.Act(page, "OpenById", 34);
        var statsCount = h.Control.Calls.Count(c => c.Method == "GetStatsAsync");
        read.SetResult(true); await reading;
        Check(Selected(page, inner) == 34 && h.Control.Calls.Count(c => c.Method == "GetStatsAsync") == statsCount, label + ": a late read-status response does not replace or refresh the wrong reader");
        h.Control.MarkRead = null;
        gates[8] = Gate(); gates[9] = Gate(); Pending(h, inner, gates);
        object menuRow = inner ? new InnerLetterListItemDto { LetterId = 8 } : new OutgoingLetterListItemDto { LetterId = 8 };
        var menu = h.Act(page, "MenuReply", menuRow); await h.Flush();
        var newer = h.Act(page, "OpenById", 9); await h.Flush(); gates[9].SetResult(Letter(9, inner)); await newer;
        gates[8].SetResult(Letter(8, inner)); await menu;
        Check(!Probe.Get<bool>(page, "replyOpen") && Selected(page, inner) == 9, label + ": a stale row-menu continuation cannot open reply on a different letter");
        Pending(h, inner, gates);
        var disposed = h.Act(page, "OpenById", 7); await h.Flush(); await h.Act(page, "Dispose");
        gates[7].SetResult(Letter(7, inner)); await disposed;
        Check(load.IsDisposed && Selected(page, inner) == 0 && load.Progress.Value == 0, label + ": disposal cancels pending work and suppresses late rendering");
        Check(!h.Control.Calls.Any(c => c.Method is "SignAsync" or "SendAsync" or "EditAsync" or "AddErjaAsync"), label + ": loading does not sign, send, edit or refer a letter");
    }
    private static async Task DirectLink<T>(bool inner, string uri) where T : ComponentBase
    {
        await using var h = new Harness(uri);
        var gate = Gate(); Pending(h, inner, new() { [41] = gate });
        var root = await h.Begin<T>(); await h.Flush(); var page = h.Capture.Last<T>();
        Check((await h.Html(root)).Contains("data-letter-detail-progress") && !h.Control.Calls.Any(c => c.Method is "GetInboxAsync" or "GetSentAsync"), (inner ? "internal" : "outgoing") + ": direct links show detail progress before unrelated list loading");
        gate.SetResult(Letter(41, inner)); await root.QuiescenceTask;
        Check(Selected(page, inner) == 41 && !Probe.Get<LetterDetailLoad>(page, "detailLoad").IsLoading, "direct link: requested letter remains selected after the cartable loads");
        var navigation = (Navigation)h.Services.GetService(typeof(NavigationManager))!;
        var changes = new Dictionary<int, TaskCompletionSource<object>> { [42] = Gate(), [43] = Gate() };
        Pending(h, inner, changes);
        await h.Change(page, () => { if (inner) Probe.Set(page, "folder", "guide"); else Probe.Set(page, "showGuide", true); });
        navigation.SetUri(uri.Replace("41", "42"));
        var change = h.Act(page, "OnParametersSetAsync"); await h.Flush();
        Check((await h.Html(root)).Contains("data-letter-detail-progress"), "direct link: a new notification query on the same component leaves the guide and shows progress");
        await h.Act(page, "OnParametersSetAsync");
        Check(h.Control.Calls.Count(c => c.Method == "GetDetailAsync" && c.Id == 42) == 1, "direct link: unchanged query parameters never duplicate a pending body request");
        var token = h.Control.Calls.Single(c => c.Method == "GetDetailAsync" && c.Id == 42).Token;
        navigation.SetUri(uri.Replace("41", "43"));
        var latest = h.Act(page, "OnParametersSetAsync"); await h.Flush();
        changes[43].SetResult(Letter(43, inner)); await latest;
        changes[42].SetResult(Letter(42, inner)); await change;
        Check(token.IsCancellationRequested && Selected(page, inner) == 43, "direct link: rapid same-component query navigation cancels and ignores the previous letter");
    }
    private static async Task Standalone()
    {
        await using var h = new Harness("outgoing-letters/view/51");
        var gates = new Dictionary<int, TaskCompletionSource<object>> { [51] = Gate(), [52] = Gate(), [54] = Gate() };
        Pending(h, false, gates);
        var root = await h.Begin<OutgoingLetterView>(new() { ["LetterId"] = 51 }); await h.Flush();
        var page = h.Capture.Last<OutgoingLetterView>(); var load = Probe.Get<LetterDetailLoad>(page, "detailLoad");
        Check(load.IsLoading && (await h.Html(root)).Contains("data-letter-detail-progress"), "full outgoing page / secretariat route: loading bar appears before body arrival");
        var old = h.Control.Calls.First(c => c.Method == "GetDetailAsync").Token;
        var change = h.Renderer.Dispatcher.InvokeAsync(() => page.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { ["LetterId"] = 52 })));
        await h.Flush(); Check(old.IsCancellationRequested, "full page: changing route ID cancels the previous body request");
        gates[52].SetResult(Controls.OutgoingLetter(52)); await change;
        gates[51].SetResult(Controls.OutgoingLetter(51)); await root.QuiescenceTask;
        Check(Probe.Get<OutgoingLetterDetailDto>(page, "letter").LetterId == 52, "full page: old route completion cannot overwrite the current letter");
        Check(h.Control.Calls.Any(c => c.Method == "MarkLetterReadAsync" && c.Id == 52) && !h.Control.Calls.Any(c => c.Method == "MarkLetterReadAsync" && c.Id == 51), "full page: read-status writes use the captured, current letter ID");
        var count = h.Control.Calls.Count(c => c.Method == "GetDetailAsync");
        await h.Renderer.Dispatcher.InvokeAsync(() => page.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { ["LetterId"] = 52 })));
        Check(h.Control.Calls.Count(c => c.Method == "GetDetailAsync") == count, "full page: unchanged parameters do not download the same body again");
        Check((await h.Html(root)).Contains("loading=\"lazy\" decoding=\"async\""), "full page: heavy inline images use the same safe display cache");
        h.Control.Outgoing = (_, _) => Task.FromException<OutgoingLetterDetailDto>(new InvalidOperationException("fixture forbidden"));
        await h.Renderer.Dispatcher.InvokeAsync(() => page.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { ["LetterId"] = 53 })));
        Check(Probe.Get<OutgoingLetterDetailDto?>(page, "letter") is null && load.Progress.Value == 0 && (await h.Html(root)).Contains("تلاش دوباره"), "full page: errors clear progress and offer retry without showing the previous body");
        h.Control.Outgoing = (id, _) => Task.FromResult(Controls.OutgoingLetter(id)); await h.Act(page, "LoadAsync");
        Check(Probe.Get<OutgoingLetterDetailDto>(page, "letter").LetterId == 53, "full page: retry reloads the requested route");
        var signature = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Control.Signature = _ => signature.Task;
        h.Control.Outgoing = (id, _) =>
        {
            var detail = Controls.OutgoingLetter(id);
            if (id == 55) detail.Signers.Add(new OutgoingSignerDto { UserId = 15, IsSigned = true });
            return Task.FromResult(detail);
        };
        var signing = h.Renderer.Dispatcher.InvokeAsync(() => page.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { ["LetterId"] = 55 })));
        await h.Flush();
        Check(load.IsLoading && (await h.Html(root)).Contains("data-letter-detail-progress"), "full page: progress covers delayed signature preview preparation too");
        await h.Renderer.Dispatcher.InvokeAsync(() => page.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { ["LetterId"] = 56 })));
        signature.SetResult("data:image/png;base64,AAAA"); await signing;
        Check(Probe.Get<OutgoingLetterDetailDto>(page, "letter").LetterId == 56 && Probe.Get<Dictionary<int, string>>(page, "signaturePreviewUrls").Count == 0, "full page: a late noncancellable signature response never leaks into another letter");
        Check(!h.Control.Calls.Any(c => c.Method == "MarkLetterReadAsync" && c.Id == 55), "full page: cancelled signature preparation does not mark the old route read");
        h.Control.Signature = null;
        Pending(h, false, gates);
        var pending = h.Renderer.Dispatcher.InvokeAsync(() => page.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { ["LetterId"] = 54 })));
        await h.Flush(); await h.Act(page, "GoCartable"); gates[54].SetResult(Controls.OutgoingLetter(54)); await pending;
        Check(Probe.Get<OutgoingLetterDetailDto?>(page, "letter") is null && load.Progress.Value == 0, "full page: navigating back rejects late data");
        await h.Act(page, "Dispose"); Check(load.IsDisposed, "full page: request and progress timers are disposed");
    }
    private static async Task ServiceCancellation()
    {
        var api = DispatchProxy.Create<IApiClient, RecordingApi>(); var recording = (RecordingApi)(object)api;
        using var http = new HttpClient(new OutgoingLetterAvatarTests.NoHttp());
        var auth = new OutgoingLetterAvatarTests.TestAuth();
        using var cts = new CancellationTokenSource();
        var inner = new LetterService(api, http, auth); var outer = new OutgoingLetterService(api, http, auth);
        await inner.GetDetailAsync(81, cts.Token);
        Check(recording.Path == "api/letters/81" && recording.Token == cts.Token, "real internal service forwards cancellation to the existing authorized detail endpoint");
        await outer.GetDetailAsync(82, cts.Token);
        Check(recording.Path == "api/outgoing-letters/82" && recording.Token == cts.Token, "real outgoing service forwards cancellation without changing the endpoint");
        await inner.GetDetailAsync(81); Check(!recording.Token.CanBeCanceled, "legacy one-argument internal callers remain compatible");
        await outer.GetDetailAsync(82); Check(!recording.Token.CanBeCanceled, "legacy one-argument outgoing callers remain compatible");
    }
}
public class RecordingApi : DispatchProxy
{
    public string? Path { get; private set; }
    public CancellationToken Token { get; private set; }
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name != "GetAsync") throw new InvalidOperationException("Unexpected transport write");
        Path = (string)args![0]!; Token = args.OfType<CancellationToken>().FirstOrDefault();
        var type = method.GetGenericArguments()[0];
        return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(type).Invoke(null, new[] { Activator.CreateInstance(type) });
    }
}
