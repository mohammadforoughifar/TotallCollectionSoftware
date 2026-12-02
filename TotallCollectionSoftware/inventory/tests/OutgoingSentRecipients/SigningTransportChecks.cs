using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Inventory.Client.Pages.Office.Letters.Outgoing;
using Inventory.Client.Services;
using Inventory.Shared.Dtos;
using LetterDetailTests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using ClientOutgoing = Inventory.Client.Services.OutgoingLetterService;
using Probe = LetterDetailTests.Probe;

namespace OutgoingSentRecipientTests;

public static class SigningTransportChecks
{
    public static async Task Run(PagedResult<OutgoingLetterListItemDto> multi, PagedResult<OutgoingLetterListItemDto> single, Action<bool, string> check)
    {
        await using var h = new Harness("outgoing-letters/signing");
        var auth = DispatchProxy.Create<IAuthState, SelfVisibilityChecks.ViewerAuth>();
        var viewer = (SelfVisibilityChecks.ViewerAuth)(object)auth;
        viewer.Forward = h.Services.GetRequiredService<IAuthState>(); viewer.CurrentId = 41;
        using var transport = new Transport(); using var http = new HttpClient(transport);
        var api = new ApiClient(http, new ApiOptions { BaseUrl = "https://api.test.invalid" }, auth, h.Services.GetRequiredService<IJSRuntime>());
        var client = new ClientOutgoing(api, http, auth);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        transport.Payload = JsonSerializer.Serialize(multi, options);
        var received = await client.GetSigningInboxAsync();
        check(received.Items[0].SignerAvatars.Select(person => person.UserId).SequenceEqual(new[] { 41, 32 }),
            "actual signing ApiClient/ListOrPaged transport retains all nested camelCase co-signer IDs");
        var root = await h.Render<OutgoingLetterCartable>(new() { ["Tab"] = "signing" });
        var page = h.Capture.Last<OutgoingLetterCartable>();
        async Task<string> Row(PagedResult<OutgoingLetterListItemDto> data)
        {
            await h.Change(page, () => { Probe.Set(page, "Auth", auth); Probe.Set(page, "items", data.Items.Take(1).ToList()); });
            var html = await h.Html(root);
            return html[html.IndexOf("<div class=\"list\">", StringComparison.Ordinal)..html.IndexOf("<main", StringComparison.Ordinal)];
        }
        var html = await Row(received);
        check(new[] { 11, 41, 32 }.All(id => html.Contains($"/photo/{id}?")),
            "actual server-to-client-to-Razor signing path shows current signer plus author and another signer");
        transport.Payload = JsonSerializer.Serialize(multi);
        received = await client.GetSigningInboxAsync();
        check(received.Items[0].SignerAvatars.Count == 2, "PascalCase signing response also preserves role identities");
        transport.Payload = JsonSerializer.Serialize(single, options); viewer.CurrentId = 11;
        received = await client.GetSigningInboxAsync(); html = await Row(received);
        check(received.Items.Single().SignerAvatars.Single().UserId == 11 && !html.Contains("/api/auth/users/photo/")
            && !html.Contains("class=\"avt") && html.Contains("mail-outgoing-no-avatar"),
            "actual directly-issued sole-self signing response keeps metadata but renders no photo or empty frame");
        transport.Payload = "{\"items\":[{\"letterId\":1011,\"senderUserId\":11,\"sender\":\"فرستنده\",\"isSigner\":true,\"signersTotal\":1}],\"totalCount\":1}";
        received = await client.GetSigningInboxAsync(); html = await Row(received);
        check(html.Contains("/photo/11?") && !html.Contains("mail-outgoing-no-avatar"),
            "old signing API without identity metadata retains its known author instead of guessing self membership");
        transport.Payload = JsonSerializer.Serialize(single.Items, options);
        received = await client.GetSigningInboxAsync(); html = await Row(received);
        check(!html.Contains("/api/auth/users/photo/") && received.Items[0].SignerAvatars.Count == 1,
            "legacy array-envelope signing responses obey the same sole-self rule");
        check(transport.Requests.Count == 5 && transport.Requests.All(uri => uri.AbsolutePath == "/api/outgoing-letters/signing-inbox")
            && !h.Control.Calls.Any(call => call.Method is "GetDetailAsync" or "GetSignersAsync"),
            "signing transport uses only five synthetic paged-list GETs, no per-row detail/signature requests");
    }

    private sealed class Transport : HttpMessageHandler
    {
        public string Payload { get; set; } = "";
        public List<Uri> Requests { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method != HttpMethod.Get || request.RequestUri?.Host != "api.test.invalid") throw new InvalidOperationException("Unexpected real network or write request");
            Requests.Add(request.RequestUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Payload, Encoding.UTF8, "application/json") });
        }
    }
}
