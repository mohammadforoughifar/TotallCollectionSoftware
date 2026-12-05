using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Inventory.Client.Services;
using Inventory.Shared.Dtos;
using Microsoft.JSInterop;

namespace QuickProductEntryTests;

public static class TransportTests
{
    public static async Task<int> Run()
    {
        var count = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new Exception("FAIL: " + name);
            Console.WriteLine("PASS transport " + ++count + ": " + name);
        }
        var transport = new RecordingTransport();
        using var http = new HttpClient(transport);
        var api = new ApiClient(http, new ApiOptions { BaseUrl = "https://fixture.invalid" }, new TestAuth(), new CompanyJs());
        var products = new ProductService(api);
        var created = await products.SaveAsync(new Product { Name = "کالای آزمایشی", Unit = "عدد", WarehouseId = 7 });
        Check(transport.Requests.Count == 1 && transport.Requests[0].Method == "POST" && transport.Requests[0].Path == "/api/products", "real ProductService uses the existing product-write endpoint only");
        Check(transport.Requests[0].Company == "19", "real ApiClient retains the active-company header for quick creation");
        Check(transport.Requests[0].Product.Id == 0 && transport.Requests[0].Product.WarehouseId == 7 && transport.Requests[0].Product.Name == "کالای آزمایشی", "HTTP serialization preserves the new definition and selected warehouse");
        Check(created.Id == 501 && created.Code == "P-501" && created.AllowsFractionalQuantity == false, "real response deserialization preserves authoritative ID, code and unit rule");
        transport.Fail = true;
        try { await products.SaveAsync(new Product { Name = "duplicate" }); throw new Exception("Expected rejection"); }
        catch (ApiException ex)
        {
            Check(ex.StatusCode == 400 && ex.Message.Contains("کد کالا تکراری"), "real ApiClient passes the Persian validation error back to the quick dialog");
        }
        Check(transport.Requests.Count == 2 && transport.Requests.All(r => r.Path == "/api/products"), "product transport never writes an invoice, repair or initial stock record");
        return count;
    }
}
public sealed class RecordingTransport : HttpMessageHandler
{
    public List<(string Method, string Path, string? Company, Product Product)> Requests { get; } = new();
    public bool Fail { get; set; }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = await request.Content!.ReadFromJsonAsync<Product>(cancellationToken: ct) ?? throw new InvalidOperationException();
        Requests.Add((request.Method.Method, request.RequestUri!.AbsolutePath,
            request.Headers.TryGetValues("X-Company-Id", out var company) ? company.Single() : null, body));
        if (Fail) return new(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { message = "کد کالا تکراری است." }) };
        return new(HttpStatusCode.OK) { Content = JsonContent.Create(new Product { Id = 501, Code = "P-501", Name = body.Name, Unit = body.Unit, WarehouseId = body.WarehouseId, AllowsFractionalQuantity = false }) };
    }
}
public sealed class CompanyJs : IJSRuntime
{
    public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => InvokeAsync<T>(identifier, CancellationToken.None, args);
    public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken ct, object?[]? args)
        => ValueTask.FromResult(identifier == "localStorage.getItem" && args?.FirstOrDefault()?.ToString() == "activeCompanyId" ? (T)(object)"19" : default!);
}
