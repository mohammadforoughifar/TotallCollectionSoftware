using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Inventory.Client.Pages.Office.Letters.Outgoing;
using Inventory.Client.Services;
using Inventory.Shared.Dtos;
using LetterDetailTests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using ClientOutgoing = Inventory.Client.Services.OutgoingLetterService;
using Probe = LetterDetailTests.Probe;

namespace OutgoingSentRecipientTests;

public static class TransportChecks
{
    public static async Task Run(PagedResult<OutgoingLetterListItemDto> data, Action<bool, string> check)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        var webJson = JsonSerializer.Serialize(data, options);
        await using var h = new Harness("outgoing-letters/sent");
        using var handler = new FixtureTransport { Payload = webJson };
        using var http = new HttpClient(handler);
        var auth = h.Services.GetRequiredService<IAuthState>();
        var api = new ApiClient(http, new ApiOptions { BaseUrl = "https://api.test.invalid" }, auth, h.Services.GetRequiredService<IJSRuntime>());
        var client = new ClientOutgoing(api, http, auth);
        var root = await h.Render<OutgoingLetterCartable>(new() { ["Tab"] = "sent" });
        var page = h.Capture.Last<OutgoingLetterCartable>();
        async Task<string> Row(PagedResult<OutgoingLetterListItemDto> response, int id)
        {
            await h.Change(page, () => Probe.Set(page, "items", response.Items.Where(item => item.LetterId == id).ToList()));
            var html = await h.Html(root);
            return html[html.IndexOf("<div class=\"list\">", StringComparison.Ordinal)..html.IndexOf("<main", StringComparison.Ordinal)];
        }
        string Without(params string[] fields)
        {
            var json = JsonNode.Parse(webJson)!;
            foreach (var item in json["items"]!.AsArray())
                foreach (var field in fields) item!.AsObject().Remove(field);
            return json.ToJsonString();
        }

        var received = await client.GetSentAsync();
        var mixed = received.Items.Single(item => item.LetterId == 1001);
        check(mixed.PrimaryRecipients.Select(person => person.UserId).SequenceEqual(new[] { 21, 22, 23, 24 })
            && mixed.SignerAvatars.Select(person => person.UserId).SequenceEqual(new[] { 41, 21 }),
            "actual ApiClient/ListOrPaged/outgoing service preserves both nested camelCase identity lists");
        var html = await Row(received, 1001);
        check(html.Contains("/photo/21?") && html.Contains("/photo/41?") && html.Contains("گیرندهٔ اصلی و امضاکننده") && !html.Contains("/photo/11?"),
            "server result transported through the actual client renders simultaneous recipient and signer photos");
        html = await Row(received, 1011);
        check(html.Contains("/photo/11?") && html.Contains("امضاکننده: کاربر 11") && html.Contains("مقصد بیرونی: Test Aria") && !html.Contains(">T</div>"),
            "directly issued Test Aria/salam with 1/1 signature renders its signer/sender photo instead of the old external T initial");

        handler.Payload = JsonSerializer.Serialize(data);
        received = await client.GetSentAsync();
        mixed = received.Items.Single(item => item.LetterId == 1001);
        check(mixed.PrimaryRecipients.Count == 4 && mixed.SignerAvatars.Select(person => person.UserId).SequenceEqual(new[] { 41, 21 }),
            "legacy PascalCase response casing preserves both recipient and signer identities");

        handler.Payload = Without("signerAvatars");
        received = await client.GetSentAsync();
        html = await Row(received, 1001);
        check(received.Items.Single(item => item.LetterId == 1001).SignerAvatars.Count == 0 && html.Contains("/photo/21?") && !html.Contains("/photo/41?"),
            "a pre-expansion API response safely retains primary photos without inventing signer IDs");
        html = await Row(received, 1011);
        check(html.Contains(">T</div>") && !html.Contains("/api/auth/users/photo/"),
            "signature totals or sender ID cannot substitute for missing signer identity metadata");

        handler.Payload = Without("primaryRecipients");
        received = await client.GetSentAsync();
        html = await Row(received, 1001);
        check(received.Items.Single(item => item.LetterId == 1001).PrimaryRecipients.Count == 0 && html.Contains("/photo/41?") && html.Contains("/photo/21?") && html.Contains("امضاکنندگان:"),
            "independent signer metadata still renders when the primary field is absent");

        handler.Payload = Without("primaryRecipients", "signerAvatars");
        received = await client.GetSentAsync();
        html = await Row(received, 1001);
        check(html.Contains("به: سازمان بیرونی 1001") && !html.Contains("/api/auth/users/photo/"),
            "responses missing both fields retain a safe external destination fallback");

        var nulls = JsonNode.Parse(webJson)!;
        foreach (var item in nulls["items"]!.AsArray()) { item!["primaryRecipients"] = null; item["signerAvatars"] = null; }
        handler.Payload = nulls.ToJsonString();
        received = await client.GetSentAsync();
        html = await Row(received, 1001);
        check(html.Contains("به: سازمان بیرونی 1001") && !html.Contains("/api/auth/users/photo/"),
            "explicit JSON nulls in both role fields remain safe through actual client and Razor");

        handler.Payload = JsonSerializer.Serialize(data.Items, options);
        received = await client.GetSentAsync();
        mixed = received.Items.Single(item => item.LetterId == 1001);
        check(mixed.PrimaryRecipients.Count == 4 && mixed.SignerAvatars.Count == 2,
            "legacy array envelopes also preserve both role fields through ListOrPaged normalization");
        check(handler.Requests.Count == 7 && handler.Requests.All(uri => uri.AbsolutePath == "/api/outgoing-letters/sent")
            && !h.Control.Calls.Any(call => call.Method is "GetDetailAsync" or "GetSignersAsync"),
            "all transport requests are synthetic list GETs; there are no per-row detail/signer reads or network writes");
    }

    private sealed class FixtureTransport : HttpMessageHandler
    {
        public string Payload { get; set; } = "";
        public List<Uri> Requests { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method != HttpMethod.Get || request.RequestUri?.Host != "api.test.invalid")
                throw new InvalidOperationException("Unexpected network or mutation request");
            Requests.Add(request.RequestUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Payload, Encoding.UTF8, "application/json") });
        }
    }
}
