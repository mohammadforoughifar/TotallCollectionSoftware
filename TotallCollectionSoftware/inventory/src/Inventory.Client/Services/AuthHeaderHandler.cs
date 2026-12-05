using System.Net.Http.Headers;

namespace Inventory.Client.Services;

/// <summary>
/// تزریق خودکار هدر احراز هویت (Bearer JWT) برای تمام درخواست‌های HttpClient.
/// باعث می‌شود صفحات Blazor (از جمله تمام ماژول‌های HRM) پس از رفرش یا ورود مستقیم
/// بدون نیاز به ست‌کردن دستی DefaultRequestHeaders همیشه احراز هویت معتبر ارسال کنند.
/// </summary>
public sealed class AuthHeaderHandler : DelegatingHandler
{
    private readonly IAuthState _auth;

    public AuthHeaderHandler(IAuthState auth)
    {
        _auth = auth;
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (request.Headers.Authorization is null && !string.IsNullOrWhiteSpace(_auth.Token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _auth.Token);
        }
        return base.SendAsync(request, cancellationToken);
    }
}
