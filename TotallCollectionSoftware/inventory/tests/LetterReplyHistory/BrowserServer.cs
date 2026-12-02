using Inventory.Client.Services;
using Inventory.Shared;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace LetterReplyTests;

public static class BrowserServer
{
    public static async Task Run(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.WebHost.UseUrls("http://0.0.0.0:5187");
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddScoped<UiSession>();
        builder.Services.AddScoped<IAuthState>(sp => sp.GetRequiredService<UiSession>());
        builder.Services.AddScoped<UiState>();
        builder.Services.AddScoped<IApiClient>(sp => UiApi.Create(sp.GetRequiredService<UiState>()));
        builder.Services.AddScoped<RealtimeService>();
        builder.Services.AddSingleton(new ApiOptions { BaseUrl = "" });
        var app = builder.Build();
        var root = FindInventory();
        app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(Path.Combine(root, "src/Inventory.Client/wwwroot")) });
        app.UseAntiforgery();
        app.MapGet("/reply.css", () => Results.Text(File.ReadAllText(Path.Combine(root, "src/Inventory.Client/Shared/LetterConversation.razor.css")).Replace("::deep ", ""), "text/css"));
        app.MapGet("/api/auth/users/photo/{id:int}", () => Results.File(UserPhotoDefaults.GetBytes(), "image/svg+xml"));
        app.MapRazorComponents<BrowserFixtureApp>().AddInteractiveServerRenderMode();
        await app.RunAsync();
    }
    private static string FindInventory()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null) { if (Directory.Exists(Path.Combine(dir.FullName, "src/Inventory.Client"))) return dir.FullName; dir = dir.Parent; }
        throw new DirectoryNotFoundException("Start fixture from the inventory directory");
    }
}
