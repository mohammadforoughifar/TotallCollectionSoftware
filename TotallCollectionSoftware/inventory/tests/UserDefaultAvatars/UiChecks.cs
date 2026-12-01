using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Inventory.Client.Pages;
using Inventory.Client.Services;
using Inventory.Client.Shared;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using UserCompanyPickerTests;

namespace UserDefaultAvatarTests;

public static class UiChecks
{
    public static async Task Run(string output, byte[] png, Action<bool, string> check)
    {
        var fixture = new TestFixture();
        var capture = new Capture();
        var options = new ApiOptions { BaseUrl = "https://api.test.invalid/" };
        var services = new ServiceCollection();
        fixture.Register(services);
        services.RemoveAll<ApiOptions>(); services.AddSingleton(options);
        services.RemoveAll<HttpClient>();
        services.AddSingleton(new HttpClient(new FormHttp(fixture.Http)) { BaseAddress = new Uri("https://fixture.invalid/") });
        services.AddSingleton<IComponentActivator>(capture);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        Task<HtmlRootComponent> Render<T>(Dictionary<string, object?>? args = null) where T : IComponent => renderer.Dispatcher.InvokeAsync(
            () => renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(args ?? new())));
        Task<string> Raw(HtmlRootComponent root) => renderer.Dispatcher.InvokeAsync(root.ToHtmlString);
        async Task<string> Html(HtmlRootComponent root) => WebUtility.HtmlDecode(await Raw(root));
        Task Act(ComponentBase c, string method, params object?[] args) => renderer.Dispatcher.InvokeAsync(async () =>
        {
            if (Probe.Call(c, method, args) is Task t) await t;
            Probe.Call(c, "StateHasChanged");
        });
        Task Set(ComponentBase c, string name, object? value) => renderer.Dispatcher.InvokeAsync(() =>
        {
            Probe.Set(c, name, value); Probe.Call(c, "StateHasChanged");
        });
        var fragments = new Dictionary<string, string>();
        async Task Save(string name, HtmlRootComponent root)
        {
            var raw = await Raw(root); fragments[name] = raw;
            File.WriteAllText(Path.Combine(output, name + ".html"), raw);
        }
        string Tile(string html) => Regex.Match(html, "<div class=\"pp-preview\">(.*?)</div>", RegexOptions.Singleline).Groups[1].Value;
        bool Default(string html) => html.Contains("src=\"" + UserPhotoDefaults.DataUrl + "\"");
        string api = "https://api.test.invalid";
        foreach (var id in new[] { 11, 12, 13, 71, 72, 73, 401, 404, 500, 999 })
        {
            var avatar = await Render<UserAvatar>(new() { ["LoginUserId"] = id, ["CacheBust"] = 123L, ["Size"] = 36 });
            var html = await Html(avatar);
            check(html.Contains($"{api}/api/auth/users/photo/{id}?t=123") && !html.Contains("/api/SystemUsers/"), $"login avatar keeps correct endpoint/cache key for identity {id}");
            check(html.Contains("data-default-avatar=\"" + UserPhotoDefaults.DataUrl) && html.Contains(UserPhotoDefaults.ErrorHandler) && html.Contains(UserPhotoDefaults.LoadHandler), $"identity {id} has shared fallback for broken and legacy 1px photos");
            await Save("login-" + id, avatar);
        }
        foreach (var id in new[] { 11, 12, 13 })
        {
            var avatar = await Render<UserAvatar>(new() { ["SystemUserId"] = id, ["LoginUserId"] = 91, ["CacheBust"] = 27L });
            var html = await Html(avatar);
            check(html.Contains($"{api}/api/SystemUsers/photo/{id}?t=27") && !html.Contains("/api/auth/users/photo/91"), $"system identity {id} keeps existing precedence over login parameter");
            await Save("system-" + id, avatar);
        }
        foreach (var id in new[] { 0, -5 })
        {
            var avatar = await Render<UserAvatar>(new() { ["LoginUserId"] = id });
            var html = await Html(avatar);
            check(Default(html) && html.Contains("user-avatar-default") && !html.Contains("/photo/"), $"unknown/nonpositive identity {id} uses inline portrait without a guessed identity request");
            await Save("no-id-" + id, avatar);
        }
        options.BaseUrl = "https://api.test.invalid/erp///";
        var pathBase = await Render<UserAvatar>(new() { ["LoginUserId"] = 11 });
        check((await Html(pathBase)).Contains("https://api.test.invalid/erp/api/auth/users/photo/11?t=0"), "virtual-directory/API-base composition remains intact");
        var pathAvatar = capture.Last<UserAvatar>();
        await renderer.Dispatcher.InvokeAsync(() => pathAvatar.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { ["CacheBust"] = 987L })));
        check((await Html(pathBase)).Contains("photo/11?t=987"), "upload refresh updates the same avatar component URL");
        options.BaseUrl = "";
        var sameOrigin = await Render<UserAvatar>(new() { ["LoginUserId"] = 11 });
        check((await Html(sameOrigin)).Contains("src=\"/api/auth/users/photo/11?t=0\""), "empty API base preserves same-origin photo routing");
        options.BaseUrl = api + "/";

        var items = new List<LookupItem>
        {
            new() { Id = 1, Name = "کاربر هم‌نام", AvatarUrl = api + "/api/auth/users/photo/11" },
            new() { Id = 2, Name = "کاربر هم‌نام", AvatarUrl = api + "/api/auth/users/photo/12" },
            new() { Id = 3, Name = "واحد اداری" }
        };
        var selected = 0;
        var search = await Render<SearchSelect>(new() { ["Items"] = items,
            ["ValueChanged"] = EventCallback.Factory.Create<int>(new object(), v => selected = v) });
        var searchComponent = capture.Last<SearchSelect>(); await Act(searchComponent, "OnFocus");
        var searchHtml = await Html(search);
        check(Regex.Matches(searchHtml, "<img ").Count == 2 && !searchHtml.Contains("/photo/3"), "search picker adds no user photo or identity to a generic non-user lookup");
        check(Regex.Matches(searchHtml, "data-default-avatar=").Count == 2, "search options use the same common fallback for avatar-bearing items");
        await Save("search-options", search);
        await Act(searchComponent, "Select", items[1]);
        check(selected == 2, "default-avatar change leaves searchable selection/callback identity intact");
        var values = new List<int> { 1 };
        List<int>? changed = null;
        var multi = await Render<MultiSearchSelect>(new() { ["Items"] = items, ["Values"] = values,
            ["ValuesChanged"] = EventCallback.Factory.Create<List<int>>(new object(), v => changed = v.ToList()) });
        var multiComponent = capture.Last<MultiSearchSelect>(); await Act(multiComponent, "OnFocus");
        var multiHtml = await Html(multi);
        check(Regex.Matches(multiHtml, "<img ").Count == 2 && Regex.Matches(multiHtml, "data-default-avatar=").Count == 2, "multi-picker options and selected chips share the fallback without generic avatars");
        await Save("multi-options", multi);
        await Act(multiComponent, "Add", items[1]);
        check(changed!.SequenceEqual(new[] { 1, 2 }), "multi-selection still retains both distinct IDs with identical names");
        await Save("multi-selected", multi);
        await Act(multiComponent, "Remove", 1);
        check(changed!.SequenceEqual(new[] { 2 }), "multi-picker removal affects only the chosen identity");

        var users = await Render<Users>(); var usersPage = capture.Last<Users>();
        check(!(bool)Probe.Get(usersPage, "loading")!, "real login-user page loads with existing company/role fixture");
        await Save("login-list", users);
        await Act(usersPage, "OpenNew");
        check(Default(Tile(await Html(users))) && !Tile(await Html(users)).Contains("bi-person"), "new login-user form shows the common portrait instead of a person icon");
        await Save("login-new", users);
        await Act(usersPage, "OnLoginUserPhotoPicked", new InputFileChangeEventArgs(new IBrowserFile[] { new BrowserFile(png) }));
        check(Tile(await Html(users)).Contains("data:image/png;base64,") && !Default(Tile(await Html(users))), "pending login-photo upload takes priority over the default");
        await Act(usersPage, "ClearLoginUserPhoto");
        check(Default(Tile(await Html(users))), "clearing a new login-photo selection restores the common default");
        await Act(usersPage, "OpenEdit", fixture.ApiState.Users.First(u => u.Id == 11));
        check(Tile(await Html(users)).Contains("/api/auth/users/photo/11?t=0"), "editing login user shows their current saved portrait using login ID");
        await Save("login-edit", users);
        await Act(usersPage, "OnLoginUserPhotoPicked", new InputFileChangeEventArgs(new IBrowserFile[] { new BrowserFile(png) }));
        await Save("login-pending", users);
        await Act(usersPage, "ClearLoginUserPhoto");
        check(Tile(await Html(users)).Contains("/api/auth/users/photo/11?t=0"), "canceling replacement restores saved login photo, not a generic placeholder");
        await Set(usersPage, "photoBust", 9L);
        check(Tile(await Html(users)).Contains("/api/auth/users/photo/11?t=9"), "login edit preview participates in the existing upload cache refresh");
        await Act(usersPage, "OpenEdit", fixture.ApiState.Users.First(u => u.Id == 12));
        check(Tile(await Html(users)).Contains("/api/auth/users/photo/12?t=9") && !Tile(await Html(users)).Contains("/photo/11"), "switching edit target never carries the previous user's portrait ID");
        await Save("login-edit-missing", users);
        await Act(usersPage, "OpenNew");
        check(Default(Tile(await Html(users))) && !Tile(await Html(users)).Contains("/photo/12"), "new form after editing resets identity to default without reusing the previous photo");

        var systems = await Render<SystemUsers>(); var systemsPage = capture.Last<SystemUsers>();
        check(!(bool)Probe.Get(systemsPage, "isLoading")!, "real system-user page loads independently of login users");
        await Save("system-list", systems);
        await Act(systemsPage, "OpenForm");
        check(Default(Tile(await Html(systems))), "new system-user form shows the identical common portrait");
        await Save("system-new", systems);
        var sysUser = new SystemUsers.SystemUserItem { Id = 11, FirstName = "مهدی", LastName = "رضایی", IsActive = true };
        await Act(systemsPage, "EditUser", sysUser);
        check(Tile(await Html(systems)).Contains("/api/SystemUsers/photo/11?t=0") && !Tile(await Html(systems)).Contains("/api/auth/"), "system-user edit preview does not confuse a same-number login identity");
        await Save("system-edit", systems);
        await Act(systemsPage, "OnPhotoPicked", new InputFileChangeEventArgs(new IBrowserFile[] { new BrowserFile(png) }));
        check(Tile(await Html(systems)).Contains("data:image/png;base64,"), "system-user pending upload remains the displayed preview");
        await Act(systemsPage, "ClearPhoto");
        check(Tile(await Html(systems)).Contains("/api/SystemUsers/photo/11?t=0"), "clearing pending system photo restores its current saved photo");
        await Set(systemsPage, "photoBust", 17L);
        check(Tile(await Html(systems)).Contains("/api/SystemUsers/photo/11?t=17"), "system-user edit preview respects the existing upload refresh key");
        // Existing markup nests this dialog inside ShowForm. Exercise its avatar
        // with that parent open; do not claim/fix the separate list-button flow.
        await Act(systemsPage, "OpenChangePhoto", sysUser);
        check((await Html(systems)).Contains("/api/SystemUsers/photo/11?t=17") && (await Html(systems)).Contains("pp-preview-lg"), "existing change-photo preview retains the system image when its parent form is open");
        await Save("system-change-photo", systems);
        await Act(systemsPage, "CloseChangePhoto"); await Act(systemsPage, "OpenForm");
        check(Default(Tile(await Html(systems))), "new system form resets the previous edit identity");

        // Id=0 avoids unrelated live SignalR/hardware endpoints; the real quick-user
        // form is rendered from the full production SystemId component.
        var quick = await Render<SystemId>(); var quickPage = capture.Last<SystemId>();
        await Set(quickPage, "ShowQuickUserForm", true);
        check(Default(Tile(await Html(quick))) && !Tile(await Html(quick)).Contains("/photo/"), "hardware quick-user creation displays common default without inventing an ID");
        await Save("quick-user-new", quick);
        await Act(quickPage, "OnQuickUserPhotoPicked", new InputFileChangeEventArgs(new IBrowserFile[] { new BrowserFile(png) }));
        check(Tile(await Html(quick)).Contains("data:image/png;base64,"), "quick-user upload preview is preserved");
        await Act(quickPage, "ClearQuickUserPhoto");
        check(Default(Tile(await Html(quick))), "clearing quick-user selection restores shared default");
        check(fragments.Values.All(s => !s.Contains("uploads/users/default.jpg")), "all rendered user-photo consumers are independent of a missing deployment default.jpg");
        File.WriteAllText(Path.Combine(output, "fragments.json"), JsonSerializer.Serialize(fragments, new JsonSerializerOptions { WriteIndented = true }));
    }
}

internal sealed class Capture : IComponentActivator
{
    private readonly List<IComponent> components = new();
    public IComponent CreateInstance(Type type) { var c = (IComponent)Activator.CreateInstance(type)!; components.Add(c); return c; }
    public T Last<T>() where T : IComponent => components.OfType<T>().Last();
}
internal static class Probe
{
    private static MemberInfo Member(object obj, string name)
    {
        for (var t = obj.GetType(); t != null; t = t.BaseType)
            if (t.GetMember(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly).FirstOrDefault() is { } m) return m;
        throw new InvalidOperationException("Missing member: " + name);
    }
    public static object? Get(object obj, string name) => Member(obj, name) switch { FieldInfo f => f.GetValue(obj), PropertyInfo p => p.GetValue(obj), _ => throw new InvalidOperationException() };
    public static void Set(object obj, string name, object? value)
    {
        switch (Member(obj, name)) { case FieldInfo f: f.SetValue(obj, value); break; case PropertyInfo p: p.SetValue(obj, value); break; }
    }
    public static object? Call(object obj, string name, params object?[] args) => ((MethodInfo)Member(obj, name)).Invoke(obj, args);
}
internal sealed class FormHttp(TestHttp existing) : HttpMessageHandler
{
    private readonly HttpMessageInvoker fallback = new(existing, disposeHandler: false);
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri!.AbsolutePath == "/api/SystemUsers") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new[] {
            new SystemUsers.SystemUserItem { Id = 11, FirstName = "مهدی", LastName = "رضایی", StaffNumber = "101", CompanyId = 1001 },
            new SystemUsers.SystemUserItem { Id = 12, FirstName = "نگار", LastName = "نوری", StaffNumber = "102", CompanyId = 1001 }
        }) });
        if (request.RequestUri.AbsolutePath == "/api/SystemDepartments") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Array.Empty<object>()) });
        return fallback.SendAsync(request, ct);
    }
}
internal sealed class BrowserFile(byte[] bytes) : IBrowserFile
{
    public string Name => "portrait.png";
    public DateTimeOffset LastModified => new(2026, 11, 21, 0, 0, 0, TimeSpan.Zero);
    public long Size => bytes.Length;
    public string ContentType => "image/png";
    public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) => new MemoryStream(bytes);
}
