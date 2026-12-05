using System.Reflection;
using Inventory.Client.Pages.Office.Letters.Incoming;
using Inventory.Client.Services;
using Inventory.Client.Shared;
using Inventory.Shared.Dtos;
using LetterDetailTests;
using Microsoft.AspNetCore.Components;

namespace LetterReplyTests;

public class IncomingCallbackProxy : DispatchProxy
{
    public List<string> Calls { get; } = new();
    public List<AnswerErjaDto> Answers { get; } = new();
    public bool FailAnswer { get; set; }
    public Task? PendingAnswer { get; set; }
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        var name = method!.Name; Calls.Add(name);
        switch (name)
        {
            case "AnswerAsync":
                Answers.Add((AnswerErjaDto)args![1]!);
                return FailAnswer ? Task.FromException(new HttpRequestException("Synthetic root response failure")) : PendingAnswer ?? Task.CompletedTask;
            case "GetStatsAsync": return Task.FromResult(new IncomingLetterCartableStatsDto { TotalInbox = 1 });
            case "GetInboxAsync":
            case "GetSentAsync":
            case "GetArchiveAsync":
            case "GetSecretariatAsync": return Task.FromResult(new PagedResult<IncomingLetterListItemDto>
            { Items = new() { new() { LetterId = 301, ErjaId = 3012, Title = "درخواست اطلاعات تکمیلی" } }, TotalCount = 1, Page = 1, PageSize = 12 });
            case "GetDetailAsync": return Task.FromResult(new IncomingLetterDetailDto { LetterId = (int)args![0]!, Title = "جزئیات تازه‌شده" });
            default: throw new InvalidOperationException("Unexpected incoming callback dependency: " + name);
        }
    }
    public static (IIncomingLetterService Service, IncomingCallbackProxy Control) Create()
    {
        var service = DispatchProxy.Create<IIncomingLetterService, IncomingCallbackProxy>();
        return (service, (IncomingCallbackProxy)(object)service);
    }
}
public sealed class TestIntegratedIncoming : IntegratedIncomingPanel
{ protected override Task OnInitializedAsync() => Task.CompletedTask; }

public static class IncomingCallbackChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        var (service, control) = IncomingCallbackProxy.Create();
        await using var h = new UiHarness(service);
        int answered = 0, submitted = 0;
        var sheetRoot = await h.Render<IncomingErjaSheet>(new()
        {
            ["OnAnswered"] = EventCallback.Factory.Create(new object(), (Action)(() => answered++)),
            ["OnSubmitted"] = EventCallback.Factory.Create(new object(), (Action)(() => submitted++))
        });
        var sheet = h.Capture.Last<IncomingErjaSheet>();
        await h.Act(sheet, "OpenAnswer", 3012, 128);
        await h.Change(sheet, () => Probe.Set(sheet, "matn", " پاسخ جدید "));
        control.FailAnswer = true; await h.Act(sheet, "SubmitAsync");
        check(Probe.Get<bool>(sheet, "visible") && answered == 0 && submitted == 0, "Failed incoming root does not invoke either parent refresh callback");
        control.FailAnswer = false; await h.Act(sheet, "SubmitAsync");
        check(control.Answers.Count == 2 && control.Answers[0].RequestId == control.Answers[1].RequestId && control.Answers[1].RequestId.HasValue
            && control.Answers[1].Answer == "پاسخ جدید" && !control.Answers[1].ShowForAll, "Incoming root retry keeps its key, trims text and preserves private audience");
        check(answered == 1 && submitted == 0 && !Probe.Get<bool>(sheet, "visible"), "Successful incoming response invokes OnAnswered only, not the full-detail OnSubmitted fallback");
        await h.Act(sheet, "OpenAnswer", 3012, 128);
        await h.Change(sheet, () => { sheet.OnAnswered = default; Probe.Set(sheet, "matn", "پاسخ مستقل دوم"); });
        await h.Act(sheet, "SubmitAsync");
        check(answered == 1 && submitted == 1 && control.Answers.Last().RequestId != control.Answers[0].RequestId,
            "Incoming sheet preserves OnSubmitted compatibility when OnAnswered is absent and allocates a fresh root key");
        await h.Act(sheet, "OpenAnswer", 3012, 128);
        await h.Change(sheet, () => Probe.Set(sheet, "matn", "پاسخ در حال ارسال"));
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); control.PendingAnswer = pending.Task;
        var firstSend = h.Act(sheet, "SubmitAsync"); await h.Flush();
        var n = control.Answers.Count; await h.Act(sheet, "SubmitAsync");
        check(control.Answers.Count == n && Probe.Get<bool>(sheet, "saving"), "Incoming root busy guard suppresses double-click submission");
        pending.SetResult(); await firstSend; control.PendingAnswer = null;

        var root = await h.Render<TestIncomingCartable>(); var cartable = h.Capture.Last<TestIncomingCartable>();
        var detail = new IncomingLetterDetailDto { LetterId = 301, Title = "درخواست اطلاعات تکمیلی", Description = "BODY-NOT-TO-BE-REFETCHED" };
        await h.Change(cartable, () => { Probe.Set(cartable, "activeDetail", detail); Probe.Set(cartable, "readerOpen", true); });
        var conversation = Probe.Get<LetterConversation>(cartable, "conversation");
        await h.Act(conversation, "RefreshAsync"); control.Calls.Clear(); h.State.Gets.Clear();
        await h.Act(cartable, "RefreshRepliesAsync");
        check(h.State.Gets.Count == 1 && h.State.Gets.Single().Path == "api/letter-replies/incoming/301"
            && !control.Calls.Contains("GetDetailAsync") && ReferenceEquals(detail, Probe.Get<IncomingLetterDetailDto>(cartable, "activeDetail")),
            "Incoming cartable response callback refreshes history without replacing/refetching the image-heavy detail");
        check(control.Calls.SequenceEqual(new[] { "GetStatsAsync", "GetInboxAsync" }), "Incoming response callback still refreshes list and counters once");
        var archive = Probe.Get<IncomingLetterViewModal>(cartable, "archiveViewModal");
        await h.Change(archive, () => { Probe.Set(archive, "visible", true); Probe.Set(archive, "letter", detail); });
        await h.Act(Probe.Get<LetterConversation>(archive, "conversation"), "RefreshAsync");
        h.State.Gets.Clear(); control.Calls.Clear(); await h.Act(cartable, "RefreshRepliesAsync");
        check(h.State.Gets.Count == 2 && !control.Calls.Contains("GetDetailAsync"), "Incoming archive detail modal participates in the same lightweight answer refresh");
        await h.Change(archive, () => Probe.Set(archive, "visible", false));
        h.State.Gets.Clear(); control.Calls.Clear();
        await h.Renderer.Dispatcher.InvokeAsync(async () =>
        {
            var normal = typeof(IncomingLetterCartable).GetMethod("ReloadDataAsync", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null)!;
            await (Task)normal.Invoke(cartable, null)!;
        });
        check(control.Calls.Count(c => c == "GetDetailAsync") == 1 && !ReferenceEquals(detail, Probe.Get<IncomingLetterDetailDto>(cartable, "activeDetail")),
            "Normal incoming reload still refreshes edited letter detail; optimization is answer-only");

        var panelRoot = await h.Render<TestIntegratedIncoming>(); var panel = h.Capture.Last<TestIntegratedIncoming>();
        var modal = Probe.Get<IncomingLetterViewModal>(panel, "viewModal");
        await h.Change(modal, () => { Probe.Set(modal, "visible", true); Probe.Set(modal, "letter", detail); });
        await h.Act(Probe.Get<LetterConversation>(modal, "conversation"), "RefreshAsync");
        h.State.Gets.Clear(); control.Calls.Clear(); await h.Act(panel, "RefreshRepliesAsync");
        check(h.State.Gets.Count == 1 && !control.Calls.Contains("GetDetailAsync") && ReferenceEquals(detail, Probe.Get<IncomingLetterDetailDto>(modal, "letter")),
            "Unified secretariat response callback refreshes modal history without refetching full detail");
        check(control.Calls.SequenceEqual(new[] { "GetSecretariatAsync", "GetSecretariatAsync" }), "Unified secretariat response refresh preserves registered/archive list counters");
        await h.Change(modal, () => Probe.Set(modal, "visible", false));
        h.State.Gets.Clear(); await h.Act(modal, "RefreshRepliesAsync");
        check(h.State.Gets.Count == 0, "Closed incoming modal does not issue an unnecessary history request");
    }
}
