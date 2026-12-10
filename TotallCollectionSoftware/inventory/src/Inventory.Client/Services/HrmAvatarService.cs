using System.Net.Http.Json;

namespace Inventory.Client.Services;

/// <summary>Per-session authenticated thumbnail cache. Invalidated on photo or authentication changes.</summary>
public sealed class HrmAvatarService : IDisposable
{
    private readonly HttpClient _http;
    private readonly IAuthState _auth;
    private readonly Dictionary<int, (DateTimeOffset Expires, Task<string?> Value)> _cache = new();
    public event Action<int>? Changed;

    public HrmAvatarService(HttpClient http, IAuthState auth)
    {
        _http = http;
        _auth = auth;
        _auth.Changed += Clear;
    }

    public Task<string?> GetAsync(int id)
    {
        if (id <= 0 || !_auth.IsLoggedIn) return Task.FromResult<string?>(null);
        if (!_cache.TryGetValue(id, out var entry) || entry.Expires <= DateTimeOffset.UtcNow)
        {
            entry = (DateTimeOffset.UtcNow.AddMinutes(2), FetchAsync(id, _auth.Token));
            _cache[id] = entry;
        }
        return entry.Value;
    }

    public void Invalidate(int id)
    {
        _cache.Remove(id);
        Changed?.Invoke(id);
    }

    private void Clear()
    {
        _cache.Clear();
        Changed?.Invoke(0);
    }

    private async Task<string?> FetchAsync(int id, string? token)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<AvatarResponse>($"/api/hrm/HrPersonnel/{id}/avatar");
            return _auth.IsLoggedIn && token == _auth.Token ? response?.PhotoDataUrl : null;
        }
        catch (HttpRequestException) { return null; }
        catch (System.Text.Json.JsonException) { return null; }
        catch (TaskCanceledException) { return null; }
    }

    public void Dispose() => _auth.Changed -= Clear;
    private sealed record AvatarResponse(string? PhotoDataUrl);
}
