using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using Inventory.Api.Services.ItAssets;
using Kavenegar;
using Kavenegar.Exceptions;
using Kavenegar.Models;
using Kavenegar.Models.Enums;
using Microsoft.Extensions.Options;

namespace Inventory.Api.Services;

/// <summary>The result of one SMS request, not an automatic retry instruction.</summary>
public enum KavenegarSmsSendState
{
    Disabled,
    NotConfigured,
    InvalidRequest,
    Accepted,
    Delivered,
    Failed,
    Unknown
}

/// <summary>
/// Accepted means the request was accepted by Kavenegar, not that the SMS reached the recipient.
/// Unknown means the caller must check the provider before considering another send.
/// </summary>
public sealed record KavenegarSmsSendResult(
    KavenegarSmsSendState State,
    long? MessageId = null,
    int? MessageStatus = null,
    int? ProviderCode = null);

/// <summary>Server-side SDK gateway; integrated modules use it through durable queues.</summary>
public interface IKavenegarSmsGateway
{
    bool IsEnabled { get; }
    bool IsConfigured { get; }
    bool IsLookupConfigured { get; }
    Task<KavenegarSmsSendResult> SendAsync(string recipient, string message);
    Task<KavenegarSmsSendResult> SendLookupAsync(string recipient, string token, string companyName, string template);
    Task<KavenegarSmsSendResult> SendLookupWithToken20Async(string recipient, string token, string companyName, string token20, string template);
    Task<KavenegarSmsSendResult> SendWorkOrderLookupAsync(string recipient, string year, string serial,
        string companyName, string title, string? deadline, string template);
}

public sealed class KavenegarSmsGateway : IKavenegarSmsGateway
{
    private readonly KavenegarSmsOptions _file;
    private readonly Func<KavenegarSmsOptions?>? _stored;
    private readonly Func<HttpMessageHandler> _handlerFactory;
    private KavenegarSmsOptions? _resolved;

    public KavenegarSmsGateway(IOptions<KavenegarSmsOptions> options)
        : this(options, () => SharedTransport.Handler)
    {
    }

    /// <summary>
    /// درگاهی که تنظیماتش را از دیتابیس می‌گیرد و در نبود آن به فایل برمی‌گردد.
    /// </summary>
    public KavenegarSmsGateway(IOptions<KavenegarSmsOptions> options, Func<KavenegarSmsOptions?> stored)
        : this(options, () => SharedTransport.Handler, stored)
    {
    }

    // Tests supply an in-memory handler, so they never contact the SMS provider.
    internal KavenegarSmsGateway(IOptions<KavenegarSmsOptions> options, Func<HttpMessageHandler> handlerFactory,
        Func<KavenegarSmsOptions?>? stored = null)
    {
        _file = options.Value;
        _handlerFactory = handlerFactory;
        _stored = stored;
    }

    // Settings are read once per scope and then reused, so a queue batch cannot see the
    // key change halfway through. A caller that saves new settings gets them on its next
    // request, which is the same freshness the other database-backed integrations give.
    private KavenegarSmsOptions Options => _resolved ??= _stored?.Invoke() ?? _file;

    public bool IsEnabled => Options.SdkSendEnabled;
    // Presence only; this does not verify the key, sender ownership or network connectivity.
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Options.ApiKey)
                                && !string.IsNullOrWhiteSpace(Options.Sender);
    // verify/lookup uses the account's approved template, not the ordinary sender line.
    public bool IsLookupConfigured => !string.IsNullOrWhiteSpace(Options.ApiKey);

    /// <summary>نام قالب تأییدشدهٔ اطلاع پرداخت پورسانت (فاز ۴).</summary>
    public string CommissionTemplate => Options.CommissionPaymentTemplate;

    public async Task<KavenegarSmsSendResult> SendAsync(string recipient, string message)
    {
        if (!IsEnabled)
            return new(KavenegarSmsSendState.Disabled);
        if (!IsConfigured)
            return new(KavenegarSmsSendState.NotConfigured);
        if (string.IsNullOrWhiteSpace(recipient) || string.IsNullOrWhiteSpace(message)
            || recipient.IndexOfAny(new[] { ',', ';', '\r', '\n' }) >= 0)
            return new(KavenegarSmsSendState.InvalidRequest);

        return await SendCoreAsync(api => api.SendAsync(Options.Sender.Trim(), recipient.Trim(), message));
    }

    public Task<KavenegarSmsSendResult> SendLookupAsync(string recipient, string token, string companyName, string template) =>
        SendLookupCoreAsync(recipient, token, companyName, template, token20: null, requireToken20: false);

    public Task<KavenegarSmsSendResult> SendLookupWithToken20Async(string recipient, string token, string companyName, string token20, string template) =>
        SendLookupCoreAsync(recipient, token, companyName, template, token20, requireToken20: true);

    public Task<KavenegarSmsSendResult> SendWorkOrderLookupAsync(string recipient, string year, string serial,
        string companyName, string title, string? deadline, string template)
    {
        if (!IsEnabled) return Task.FromResult(new KavenegarSmsSendResult(KavenegarSmsSendState.Disabled));
        if (!IsLookupConfigured) return Task.FromResult(new KavenegarSmsSendResult(KavenegarSmsSendState.NotConfigured));
        if (!KavenegarSmsValidation.Recipient(recipient) || !KavenegarSmsValidation.NumericToken(year) ||
            !KavenegarSmsValidation.NumericToken(serial) || !KavenegarSmsValidation.CompanyToken(companyName) ||
            !KavenegarSmsValidation.Token20(title) || !KavenegarSmsValidation.TemplateName(template) ||
            (deadline is not null && !KavenegarSmsValidation.WorkOrderDeadlineToken(deadline)))
            return Task.FromResult(new KavenegarSmsSendResult(KavenegarSmsSendState.InvalidRequest));

        // The template supplies fixed WO/ and slash; number components stay numeric.
        // token3 carries the no-space deadline, token10 the company, token20 the title.
        // Each value is escaped exactly once, as in the repair lookup path.
        return SendCoreAsync(api => api.VerifyLookupAsync(
            Uri.EscapeDataString(recipient), Uri.EscapeDataString(year), Uri.EscapeDataString(serial),
            deadline is null ? null! : Uri.EscapeDataString(deadline), Uri.EscapeDataString(companyName),
            Uri.EscapeDataString(title), Uri.EscapeDataString(template), VerifyLookupType.Sms));
    }

    private async Task<KavenegarSmsSendResult> SendLookupCoreAsync(string recipient, string token, string companyName,
        string template, string? token20, bool requireToken20)
    {
        if (!IsEnabled) return new(KavenegarSmsSendState.Disabled);
        if (!IsLookupConfigured) return new(KavenegarSmsSendState.NotConfigured);
        if (!KavenegarSmsValidation.Recipient(recipient) || !KavenegarSmsValidation.NumericToken(token)
            || !KavenegarSmsValidation.CompanyToken(companyName) || !KavenegarSmsValidation.TemplateName(template)
            || (requireToken20 && !KavenegarSmsValidation.Token20(token20)))
            return new(KavenegarSmsSendState.InvalidRequest);

        // The SDK source examined concatenates form fields without encoding. Encode each value
        // exactly once before calling it: Persian, &, +, = and % must survive as one value and
        // must not inject additional form fields. Do not use this for the separate SendAsync path.
        if (requireToken20)
            return await SendCoreAsync(api => api.VerifyLookupAsync(
                Uri.EscapeDataString(recipient), Uri.EscapeDataString(token), null!, null!,
                Uri.EscapeDataString(companyName), Uri.EscapeDataString(token20!),
                Uri.EscapeDataString(template), VerifyLookupType.Sms));
        return await SendCoreAsync(api => api.VerifyLookupAsync(
            Uri.EscapeDataString(recipient), Uri.EscapeDataString(token), null!, null!,
            Uri.EscapeDataString(companyName), Uri.EscapeDataString(template)));
    }

    private async Task<KavenegarSmsSendResult> SendCoreAsync(Func<KavenegarApi, Task<SendResult>> send)
    {
        // Kavenegar requires the key in the URL path. Do not use IHttpClientFactory's default
        // request-URI logging, allow redirects, log exceptions or return their raw messages.
        using var capture = new ReturnStatusHandler(_handlerFactory());
        using var http = new HttpClient(capture, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(Math.Clamp(Options.TimeoutSeconds, 5, 120))
        };

        try
        {
            var key = Uri.EscapeDataString(Options.ApiKey.Trim());
            var api = new KavenegarApi(key, http);
            var sent = await send(api).ConfigureAwait(false);

            // Require both a successful provider return and an identifiable message result.
            if (capture.ProviderCode != 200)
                return FromProviderCode(capture.ProviderCode);
            if (sent is null || sent.Messageid <= 0)
                return new(KavenegarSmsSendState.Unknown, ProviderCode: 200);

            var state = sent.Status switch
            {
                1 or 2 or 4 or 5 => KavenegarSmsSendState.Accepted,
                10 => KavenegarSmsSendState.Delivered,
                6 or 11 or 13 or 14 => KavenegarSmsSendState.Failed,
                _ => KavenegarSmsSendState.Unknown
            };
            return new(state, sent.Messageid, sent.Status, 200);
        }
        catch (ApiException ex)
        {
            return FromProviderCode(capture.ProviderCode ?? (int)ex.Code);
        }
        catch (Exception)
        {
            // A timeout or malformed response may happen after the provider received the request.
            // Never retry automatically or leak exception text.
            return FromProviderCode(capture.ProviderCode);
        }
    }

    private static KavenegarSmsSendResult FromProviderCode(int? code)
    {
        // 408/409 can indicate an unresolved server/timeout outcome. Kavenegar's 501 is a
        // documented restriction to the account owner's test number, not an accepted request.
        var rejected = code is >= 400 and < 500 and not (408 or 409) or 501;
        return new(rejected ? KavenegarSmsSendState.Failed : KavenegarSmsSendState.Unknown,
            ProviderCode: code);
    }

    // A process-wide connection pool, with redirects disabled so a key-bearing URL cannot be
    // forwarded to another host. This nested class is lazy, allowing fully offline handler tests.
    private static class SharedTransport
    {
        internal static readonly SocketsHttpHandler Handler = new()
        {
            AllowAutoRedirect = false,
            // On .NET 8 this also prevents the per-request diagnostics handler from
            // publishing the key-bearing request URI to Activity/DiagnosticSource listeners.
            ActivityHeadersPropagator = null,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            UseCookies = false
        };
    }

    /// <summary>
    /// Captures only return.status while leaving the response content for the official SDK.
    /// The inner pooled handler is not owned by this per-request wrapper.
    /// </summary>
    private sealed class ReturnStatusHandler : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _inner;
        private HttpRequestMessage? _request;
        private HttpResponseMessage? _response;
        public int? ProviderCode { get; private set; }

        public ReturnStatusHandler(HttpMessageHandler inner)
        {
            _inner = new HttpMessageInvoker(inner, disposeHandler: false);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _request = request;
            var response = await _inner.SendAsync(request, cancellationToken).ConfigureAwait(false);
            _response = response;
            if (response.Content is not null)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                ProviderCode = ReadProviderCode(body);
            }
            return response;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // SDK 2.0.1 does not dispose these messages itself.
                _response?.Dispose();
                _request?.Dispose();
                _inner.Dispose();
            }
            base.Dispose(disposing);
        }

        private static int? ReadProviderCode(string body)
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (!TryGetProperty(doc.RootElement, "return", out var returned)
                    || !TryGetProperty(returned, "status", out var status))
                    return null;
                if (status.ValueKind == JsonValueKind.Number && status.TryGetInt32(out var number))
                    return number;
                if (status.ValueKind == JsonValueKind.String
                    && int.TryParse(status.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
                    return number;
            }
            catch (JsonException)
            {
                // Unknown provider response; no raw content is retained or logged.
            }
            return null;
        }

        private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
        {
            if (element.ValueKind == JsonValueKind.Object)
                foreach (var property in element.EnumerateObject())
                    if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = property.Value;
                        return true;
                    }
            value = default;
            return false;
        }
    }
}
