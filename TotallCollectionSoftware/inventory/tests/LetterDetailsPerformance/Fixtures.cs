using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using Inventory.Client.Services;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LetterDetailTests;

public sealed record Call(string Service, string Method, int Id, CancellationToken Token);
public sealed class Controls
{
    public ConcurrentQueue<Call> Calls { get; } = new();
    public Func<int, CancellationToken, Task<InnerLetterDetailDto>> Inner { get; set; } = (id, _) => Task.FromResult(InnerLetter(id));
    public Func<int, CancellationToken, Task<OutgoingLetterDetailDto>> Outgoing { get; set; } = (id, _) => Task.FromResult(OutgoingLetter(id));
    public bool FailAttachments { get; set; }
    public Func<int, Task<List<LetterAttachmentDto>>>? Attachments { get; set; }
    public Func<string, int, Task>? MarkRead { get; set; }
    public Func<int, Task<string?>>? Signature { get; set; }
    public static string Body(int id) => $"<p>نامه {id}</p><img src=\"data:image/png;base64,AAAA\" onerror=\"alert(1)\"/><script>alert(2)</script>";
    public static InnerLetterDetailDto InnerLetter(int id) => new()
    {
        LetterId = id, LetterNumber = id.ToString(), Title = "نامه داخلی " + id, Text = Body(id), SenderName = "فرستنده آزمایشی", SenderUserId = 11,
        MyErja = new() { ErjaId = id + 1000, SourceId = id, IsRead = false }
    };
    public static OutgoingLetterDetailDto OutgoingLetter(int id) => new()
    {
        LetterId = id, LetterNumber = id.ToString(), Title = "نامه صادره " + id, Text = Body(id), SenderName = "فرستنده آزمایشی", SenderUserId = 11,
        MyErja = new() { ErjaId = id + 2000, SourceId = id, IsRead = false }
    };
}

public class LetterProxy : DispatchProxy
{
    public Controls Control { get; set; } = default!;
    public IOutgoingLetterService? Forward { get; set; }
    protected override object? Invoke(MethodInfo? method, object?[]? arguments)
    {
        var args = arguments ?? Array.Empty<object?>();
        var id = args.FirstOrDefault() is int i ? i : 0;
        var token = args.OfType<CancellationToken>().FirstOrDefault();
        var name = method!.Name;
        Control.Calls.Enqueue(new(Forward is null ? "inner" : "outgoing", name, id, token));
        if (name == "GetDetailAsync") return Forward is null ? Control.Inner(id, token) : Control.Outgoing(id, token);
        if (name == "GetAttachmentsAsync" && Control.FailAttachments)
            return Task.FromException<List<LetterAttachmentDto>>(new InvalidOperationException("Synthetic attachment failure"));
        if (name == "GetAttachmentsAsync" && Control.Attachments is not null) return Control.Attachments(id);
        if ((name is "MarkReadAsync" or "MarkLetterReadAsync") && Control.MarkRead is not null) return Control.MarkRead(name, id);
        if (name == "GetUserSignatureDataUrlAsync" && Control.Signature is not null) return Control.Signature(id);
        if (Forward is not null) return method.Invoke(Forward, args);
        return name switch
        {
            "GetInboxAsync" or "GetSentAsync" or "GetArchiveAsync" => Task.FromResult(new PagedResult<InnerLetterListItemDto>
            {
                Items = new() { new() { LetterId = 1, LetterNumber = "1", Title = "ردیف آزمایشی", SenderUserId = 11, Sender = "فرستنده" } },
                TotalCount = 1, Page = 1, PageSize = 15
            }),
            "GetStatsAsync" => Task.FromResult(new LetterCartableStatsDto { InboxTotal = 1, InboxUnread = 1 }),
            "GetAttachmentsAsync" => Task.FromResult(new List<LetterAttachmentDto>()),
            "GetBayeganiTreeAsync" => Task.FromResult(new List<BayeganiNodeDto>()),
            "MarkReadAsync" => Task.CompletedTask,
            _ => throw new InvalidOperationException("Unexpected inner service call: " + name)
        };
    }
}

public sealed class Navigation : NavigationManager
{
    public Navigation(string uri) => Initialize("https://fixture.invalid/", "https://fixture.invalid/" + uri);
    protected override void NavigateToCore(string uri, bool forceLoad) { Last = uri; }
    public void SetUri(string relative) => Uri = ToAbsoluteUri(relative).ToString();
    public string? Last { get; private set; }
}
public sealed class Capture : IComponentActivator
{
    private readonly List<IComponent> items = new();
    public IComponent CreateInstance(Type type) { var value = (IComponent)Activator.CreateInstance(type)!; items.Add(value); return value; }
    public T Last<T>() where T : IComponent => items.OfType<T>().Last();
}
public sealed class Harness : IAsyncDisposable
{
    public Controls Control { get; } = new();
    public Capture Capture { get; } = new();
    public ServiceProvider Services { get; }
    public HtmlRenderer Renderer { get; }
    public Harness(string uri = "letters/inbox")
    {
        var services = new ServiceCollection();
        var outgoing = new OutgoingLetterAvatarTests.Fixture();
        outgoing.Register(services, staticRenderer: true);
        var inner = DispatchProxy.Create<ILetterService, LetterProxy>();
        ((LetterProxy)(object)inner).Control = Control;
        var outer = DispatchProxy.Create<IOutgoingLetterService, LetterProxy>();
        var proxy = (LetterProxy)(object)outer; proxy.Control = Control; proxy.Forward = outgoing.Service;
        services.AddSingleton(inner); services.AddSingleton(outer);
        services.AddSingleton<NavigationManager>(new Navigation(uri));
        services.AddSingleton<IComponentActivator>(Capture);
        Services = services.BuildServiceProvider();
        Renderer = new HtmlRenderer(Services, Services.GetRequiredService<ILoggerFactory>());
    }
    public Task<HtmlRootComponent> Render<T>(Dictionary<string, object?>? p = null) where T : IComponent =>
        Renderer.Dispatcher.InvokeAsync(() => Renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(p ?? new())));
    public Task<HtmlRootComponent> Begin<T>(Dictionary<string, object?>? p = null) where T : IComponent =>
        Renderer.Dispatcher.InvokeAsync(() => Renderer.BeginRenderingComponent<T>(ParameterView.FromDictionary(p ?? new())));
    public Task<string> Html(HtmlRootComponent root) => Renderer.Dispatcher.InvokeAsync(() => WebUtility.HtmlDecode(root.ToHtmlString()));
    public Task Flush() => Renderer.Dispatcher.InvokeAsync(() => { });
    public Task Act(ComponentBase component, string method, params object?[] args) => Renderer.Dispatcher.InvokeAsync(async () =>
    {
        if (Probe.Call(component, method, args) is Task pending) await pending;
        if (!Probe.Get<LetterDetailLoad>(component, "detailLoad").IsDisposed) Probe.Refresh(component);
    });
    public Task Change(ComponentBase component, Action action) => Renderer.Dispatcher.InvokeAsync(() => { action(); Probe.Refresh(component); });
    public async ValueTask DisposeAsync() { await Renderer.DisposeAsync(); await Services.DisposeAsync(); }
}
public static class Probe
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
    private static MemberInfo Member(object target, string name)
    {
        for (var type = target.GetType(); type is not null; type = type.BaseType)
            if (type.GetMember(name, Flags).FirstOrDefault() is { } member) return member;
        throw new InvalidOperationException("Missing member: " + name);
    }
    public static T Get<T>(object target, string name) => (T)(Member(target, name) switch
    {
        FieldInfo f => f.GetValue(target), PropertyInfo p => p.GetValue(target), _ => null
    })!;
    public static void Set(object target, string name, object? value)
    {
        switch (Member(target, name)) { case FieldInfo f: f.SetValue(target, value); break; case PropertyInfo p: p.SetValue(target, value); break; }
    }
    public static object? Call(object target, string name, params object?[] args) => ((MethodInfo)Member(target, name)).Invoke(target, args);
    public static void Refresh(ComponentBase component) => typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(component, null);
}
