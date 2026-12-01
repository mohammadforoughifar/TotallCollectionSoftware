using System.Net;
using System.Reflection;
using Inventory.Client.Services;
using Inventory.Client.Shared;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;

namespace LetterReplyTests;

public sealed class UiSession : IAuthState
{
    public int UserId { get; private set; } = 3;
    public bool IsLoggedIn => UserId > 0;
    public bool IsAdmin => false; public bool IsOperator => true; public bool IsReferrer => false; public bool CanOperate => true;
    public string? Token => UserId > 0 ? "synthetic-session-" + UserId : null;
    public string DisplayName => "نرگس رضایی"; public string Role => "Operator"; public int? ReferrerId => null;
    public bool Has(string permission) => true; public bool HasDirect(string permission) => true;
    public bool HasModule(string module) => true; public bool HasModuleDirect(string module) => true; public bool CanSee(string module) => true;
    private Action? changed;
    public int Subscribers => changed?.GetInvocationList().Length ?? 0;
    public event Action? Changed { add => changed += value; remove => changed -= value; }
    public void SetUser(int id) { UserId = id; changed?.Invoke(); }
    public Task InitializeAsync() => Task.CompletedTask;
    public Task SignInAsync(LoginResponse login) { SetUser(login.UserId); return Task.CompletedTask; }
    public Task SignOutAsync() { SetUser(0); return Task.CompletedTask; }
}
public sealed record UiGet(string Path, CancellationToken Token);
public sealed record UiPost(string Path, object Body);
public sealed class UiState(UiSession session)
{
    public List<LetterReplyDto> Rows { get; } = new();
    public List<UiGet> Gets { get; } = new();
    public List<UiPost> Posts { get; } = new();
    public Dictionary<Guid, LetterReplyDto> Committed { get; } = new();
    public int PageSize { get; set; } = 3;
    public bool FailNextLoad { get; set; }
    public bool LoseNextAck { get; set; }
    public Func<string, CancellationToken, Task<LetterReplyPageDto>>? LoadOverride { get; set; }
    public Func<UiPost, Task<LetterReplyDto>>? SendOverride { get; set; }
    public bool MayWrite { get; set; } = true;
    public int? RootErjaId { get; set; } = 1012;
    public void Reset()
    {
        Rows.Clear(); Committed.Clear(); Gets.Clear(); Posts.Clear();
        FailNextLoad = LoseNextAck = false; LoadOverride = null; SendOverride = null; MayWrite = true; RootErjaId = 1012; PageSize = 3;
        Rows.Add(new() { Id = 1, ErjaId = 1012, AuthorUserId = 3, AuthorName = "نرگس رضایی", AddresseeUserId = 2, AddresseeName = "مهدی احمدی", Text = "فایل‌های اولیه بررسی شد. موارد مالی پس از تأیید نهایی ارسال خواهد شد.", CreatedAt = null, IsLegacy = true, ShowForAll = false });
        Rows.Add(new() { Id = 2, ErjaId = 1012, AuthorUserId = 3, AuthorName = "نرگس رضایی", AddresseeUserId = 2, AddresseeName = "مهدی احمدی", Text = "نسخهٔ تکمیل‌شدهٔ گزارش آماده است. لطفاً بازهٔ زمانی اجرای پیشنهاد را بررسی کنید.\nمستندات تکمیلی نیز به پیوست نامه اضافه شد.", CreatedAt = new(2026, 11, 18, 10, 20, 0), ShowForAll = true, TypeTaeed = 1 });
        Rows.Add(new() { Id = 3, ErjaId = 1012, AuthorUserId = 2, AuthorName = "مهدی احمدی", AddresseeUserId = 3, AddresseeName = "نرگس رضایی", Text = "سپاسگزارم. دربارهٔ جزئیات مالی، پیش از انتشار نسخهٔ نهایی با هم هماهنگ کنیم.", CreatedAt = new(2026, 11, 18, 11, 5, 0), ShowForAll = false, ParentReplyId = 1, ParentAuthorName = "نرگس رضایی", ParentExcerpt = Rows[0].Text });
        Rows.Add(new() { Id = 4, ErjaId = 1012, AuthorUserId = 3, AuthorName = "نرگس رضایی", AddresseeUserId = 2, AddresseeName = "مهدی احمدی", Text = "حتماً؛ جمع‌بندی جزئیات را در همین گفتگو می‌فرستم.", CreatedAt = new(2026, 11, 18, 11, 15, 0), ShowForAll = false, ParentReplyId = 3, ParentAuthorName = "مهدی احمدی", ParentExcerpt = Rows[2].Text });
    }
    public async Task<LetterReplyPageDto> Load(string path, CancellationToken token)
    {
        Gets.Add(new(path, token));
        if (LoadOverride != null) return await LoadOverride(path, token);
        await Task.Delay(10, token);
        if (FailNextLoad) { FailNextLoad = false; throw new HttpRequestException("Synthetic offline response"); }
        var rows = Rows.Where(x => x.ShowForAll || x.AuthorUserId == session.UserId || x.AddresseeUserId == session.UserId);
        if (path.Contains("beforeId=") && long.TryParse(path.Split("beforeId=")[1], out var id)) rows = rows.Where(x => x.Id < id);
        var all = rows.OrderByDescending(x => x.Id).ToList(); var page = all.Take(PageSize).Reverse().ToList();
        return new() { Items = page, HasOlder = all.Count > PageSize, BeforeId = page.FirstOrDefault()?.Id, CanReply = MayWrite, AnswerErjaId = RootErjaId };
    }
    public async Task<LetterReplyDto> Send(string path, object body)
    {
        var post = new UiPost(path, body); Posts.Add(post);
        if (SendOverride != null) return await SendOverride(post);
        await Task.Delay(10);
        var key = body is AddLetterReplyDto d ? d.RequestId : ((AnswerErjaDto)body).RequestId!.Value;
        if (!Committed.TryGetValue(key, out var row))
        {
            var follow = body as AddLetterReplyDto; var root = body as AnswerErjaDto;
            var parent = follow == null ? null : Rows.Single(x => x.Id == follow.ParentReplyId);
            row = new()
            {
                Id = Rows.Count == 0 ? 1 : Rows.Max(x => x.Id) + 1, ErjaId = 1012, AuthorUserId = session.UserId,
                AuthorName = "نرگس رضایی", AddresseeUserId = parent?.AuthorUserId == session.UserId ? parent.AddresseeUserId : parent?.AuthorUserId ?? 2,
                AddresseeName = "مهدی احمدی", Text = follow?.Text ?? root!.Answer, CreatedAt = new DateTime(2026, 11, 19, 9, 0, 0).AddMinutes(Rows.Count),
                ShowForAll = follow == null ? root!.ShowForAll : parent!.ShowForAll && follow.ShowForAll,
                ParentReplyId = parent?.Id, ParentAuthorName = parent?.AuthorName, ParentExcerpt = parent?.Text
            };
            Rows.Add(row); Committed[key] = row;
        }
        if (LoseNextAck) { LoseNextAck = false; throw new HttpRequestException("Synthetic acknowledgement lost after commit"); }
        return row;
    }
}
public class UiApi : DispatchProxy
{
    public UiState State { get; set; } = null!;
    protected override object? Invoke(MethodInfo? m, object?[]? a)
    {
        a ??= Array.Empty<object?>(); var path = a.FirstOrDefault() as string ?? "";
        if (m!.Name == "GetAsync" && m.GetGenericArguments()[0] == typeof(LetterReplyPageDto))
            return State.Load(path, a.OfType<CancellationToken>().FirstOrDefault());
        if (m.Name == "PostAsync" && m.GetGenericArguments()[0] == typeof(LetterReplyDto)) return State.Send(path, a[1]!);
        if (m.Name == "PostAsync" && m.GetGenericArguments()[0] == typeof(object)) return Root(path, a[1]!);
        throw new InvalidOperationException("Unexpected UI API request: " + m.Name + " " + path);
    }
    private async Task<object> Root(string path, object body) { await State.Send(path, body); return new { message = "ثبت شد" }; }
    public static IApiClient Create(UiState state)
    { var api = DispatchProxy.Create<IApiClient, UiApi>(); ((UiApi)(object)api).State = state; return api; }
}
public sealed class UiHarness : IAsyncDisposable
{
    public UiSession Session { get; } = new();
    public UiState State { get; }
    public LetterDetailTests.Capture Capture { get; } = new();
    public ServiceProvider Services { get; }
    public HtmlRenderer Renderer { get; }
    public UiHarness(IIncomingLetterService? incoming = null)
    {
        State = new(Session); State.Reset();
        var services = new ServiceCollection(); new OutgoingLetterAvatarTests.Fixture().Register(services, true);
        if (incoming != null) services.AddSingleton(incoming);
        services.AddSingleton<IAuthState>(Session); services.AddSingleton(State); services.AddSingleton(UiApi.Create(State));
        services.AddSingleton<IComponentActivator>(Capture);
        Services = services.BuildServiceProvider(); Renderer = new(Services, Services.GetRequiredService<ILoggerFactory>());
    }
    public Task<HtmlRootComponent> Render<T>(Dictionary<string, object?>? parameters = null) where T : IComponent => Renderer.Dispatcher.InvokeAsync(() => Renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(parameters ?? new())));
    public Task<HtmlRootComponent> Begin<T>(Dictionary<string, object?> parameters) where T : IComponent => Renderer.Dispatcher.InvokeAsync(() => Renderer.BeginRenderingComponent<T>(ParameterView.FromDictionary(parameters)));
    public Task<string> Html(HtmlRootComponent component) => Renderer.Dispatcher.InvokeAsync(component.ToHtmlString);
    public Task Act(ComponentBase component, string method, params object?[] args) => Renderer.Dispatcher.InvokeAsync(async () =>
    { if (LetterDetailTests.Probe.Call(component, method, args) is Task pending) await pending; LetterDetailTests.Probe.Refresh(component); });
    public Task Change(ComponentBase component, Action work) => Renderer.Dispatcher.InvokeAsync(() => { work(); LetterDetailTests.Probe.Refresh(component); });
    public Task Flush() => Renderer.Dispatcher.InvokeAsync(() => { });
    public async ValueTask DisposeAsync() { await Renderer.DisposeAsync(); await Services.DisposeAsync(); }
}
public sealed class TestIncomingCartable : Inventory.Client.Pages.Office.Letters.Incoming.IncomingLetterCartable
{ protected override Task OnInitializedAsync() => Task.CompletedTask; }
public sealed class TestInnerCartable : Inventory.Client.Pages.Office.Letters.LetterCartable
{
    protected override Task OnInitializedAsync() => Task.CompletedTask;
    protected override Task OnParametersSetAsync() => Task.CompletedTask;
}
public sealed class TestOutgoingCartable : Inventory.Client.Pages.Office.Letters.Outgoing.OutgoingLetterCartable
{
    protected override Task OnInitializedAsync() => Task.CompletedTask;
    protected override Task OnParametersSetAsync() => Task.CompletedTask;
}
