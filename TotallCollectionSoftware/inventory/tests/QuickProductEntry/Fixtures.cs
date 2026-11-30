using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Inventory.Client.Services;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace QuickProductEntryTests;

public sealed class Fixture
{
    public TestAuth Auth { get; } = new();
    public ConcurrentQueue<string> Calls { get; } = new();
    public List<Product> Saves { get; } = new();
    public List<Product> Products { get; } = new()
    {
        new() { Id = 1, Code = "EXISTING", Name = "کالای قبلی", Unit = "عدد", WarehouseId = 7, PurchasePrice = 100, SalePrice = 200, IsActive = true, AllowsFractionalQuantity = false },
        new() { Id = 2, Code = "SERVICE", Name = "خدمت قبلی", Unit = "خدمت", IsService = true, SalePrice = 300, IsActive = true, AllowsFractionalQuantity = true }
    };
    public List<MeasureUnit> Units { get; } = new()
    {
        new() { Id = 1, Name = "عدد", IsActive = true, AllowsFractionalQuantity = false },
        new() { Id = 2, Name = "متر", IsActive = true, AllowsFractionalQuantity = true }
    };
    public List<ProductCategory> Categories { get; } = new()
    {
        new() { Id = 10, Name = "والد", IsActive = true }, new() { Id = 11, Name = "برگ", ParentId = 10, IsActive = true }
    };
    public Func<Product, Task<Product>>? SaveOverride { get; set; }
    public Func<Task<List<MeasureUnit>>>? UnitsOverride { get; set; }
    public int NextId { get; set; } = 100;

    public object? Invoke(Type service, MethodInfo method, object?[] args)
    {
        Calls.Enqueue(service.Name + "." + method.Name);
        var name = method.Name;
        if (service == typeof(IProductService) && name == nameof(IProductService.SaveAsync))
        {
            var request = JsonSerializer.Deserialize<Product>(JsonSerializer.Serialize((Product)args[0]!))!;
            Saves.Add(request);
            return SaveOverride?.Invoke(request) ?? Task.FromResult(Saved(request));
        }
        if (service == typeof(IUnitService) && name == nameof(IUnitService.GetAllAsync))
            return UnitsOverride?.Invoke() ?? Task.FromResult(Units.ToList());
        if (service == typeof(ICategoryService) && name == nameof(ICategoryService.GetAllAsync)) return Task.FromResult(Categories.ToList());
        if (service == typeof(IOrderService))
        {
            return name switch
            {
                nameof(IOrderService.CanManagePricingAsync) => Task.FromResult(Auth.Has("Shop.Pricing.Manage")),
                nameof(IOrderService.CanViewProfitAsync) => Task.FromResult(false),
                nameof(IOrderService.GetInvoiceProductsAsync) => Task.FromResult(new PagedResult<Product> { Items = Products.ToList(), TotalCount = Products.Count, Page = 1, PageSize = 10000 }),
                nameof(IOrderService.GetInvoiceWarehousesAsync) => Task.FromResult(new List<LookupItem> { new() { Id = 7, Name = "انبار آزمایشی" }, new() { Id = 8, Name = "انبار دوم" } }),
                nameof(IOrderService.GetInvoicePartiesAsync) => Task.FromResult(new List<Party> { new() { Id = 20, Name = "طرف حساب آزمایشی", Type = (TransactionType)args[0]! == TransactionType.Sale ? PartyType.Customer : PartyType.Supplier, IsActive = true } }),
                nameof(IOrderService.GetActiveTreasuryAccountsAsync) => Task.FromResult(new List<TrsAccount>()),
                nameof(IOrderService.GetWarehouseStockAsync) => Task.FromResult(new PagedResult<InvoiceStockItem> { Items = new() { new() { WarehouseId = (int)args[0]!, ProductId = 1, Quantity = 10, SellableQuantity = 10 } }, TotalCount = 1, Page = 1, PageSize = 500 }),
                nameof(IOrderService.GetDatedSalePriceAsync) => Task.FromResult(new DatedSalePriceDto { Price = Products.FirstOrDefault(p => p.Id == (int)args[0]!)?.SalePrice }),
                _ => throw new InvalidOperationException("Unexpected invoice API call: " + name)
            };
        }
        if (service == typeof(IRepairService))
            return name switch
            {
                nameof(IRepairService.GetTechniciansAsync) => Task.FromResult(new List<Technician>()),
                nameof(IRepairService.GetRepairsAsync) => Task.FromResult(new PagedResult<RepairOrderDto> { Items = new(), Page = 1, PageSize = 15 }),
                _ => throw new InvalidOperationException("Unexpected repair API call: " + name)
            };
        if (service == typeof(IReferrerService) && name == nameof(IReferrerService.GetAllAsync)) return Task.FromResult(new List<Referrer>());
        if (service == typeof(IPartyService) && name is "GetLookupsAsync" or "GetShopCustomerLookupsAsync")
            return Task.FromResult(new List<LookupItem> { new() { Id = 20, Name = "مشتری آزمایشی" } });
        if (service == typeof(ICompanyProfileService) && name == "GetAsync") return Task.FromResult(new CompanyProfileDto { Name = "فروشگاه آزمایشی" });
        if (service == typeof(ISettingsService) && name == "GetAsync") return Task.FromResult(new AppSettings { AllowNegativeStock = false });
        if (service == typeof(IApiClient) && name == "GetAsync")
        {
            var url = (string)args[0]!;
            Calls.Enqueue("GET " + url);
            object value = url switch
            {
                "api/repairs/warehouses" => new List<Warehouse> { new() { Id = 7, Name = "انبار آزمایشی", IsActive = true } },
                "api/repairs/accounts" => new List<TrsAccount>(),
                _ when url.StartsWith("api/repairs/products?") => new PagedResult<Product> { Items = Products.ToList(), TotalCount = Products.Count, Page = 1, PageSize = 20 },
                _ => throw new InvalidOperationException("Unexpected fixture HTTP read: " + url)
            };
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(method.GetGenericArguments()[0]).Invoke(null, new[] { value });
        }
        throw new InvalidOperationException("Unexpected fixture service call: " + service.Name + "." + name);
    }

    public Product Saved(Product request)
    {
        var product = JsonSerializer.Deserialize<Product>(JsonSerializer.Serialize(request))!;
        product.Id = NextId++;
        if (string.IsNullOrWhiteSpace(product.Code)) product.Code = (product.IsService ? "S-" : "P-") + product.Id;
        product.AllowsFractionalQuantity = product.IsService || product.Unit == "متر";
        Products.Add(product);
        return product;
    }

    public void Register(IServiceCollection services)
    {
        services.AddLogging();
        foreach (var type in typeof(IProductService).Assembly.GetTypes().Where(t => t.IsInterface && t.Namespace == typeof(IProductService).Namespace && !t.ContainsGenericParameters))
        {
            if (type == typeof(IAuthState) || type == typeof(IToastService)) continue;
            var proxy = DispatchProxy.Create(type, typeof(ServiceDouble));
            ((ServiceDouble)proxy).Fixture = this;
            ((ServiceDouble)proxy).Service = type;
            services.AddSingleton(type, proxy);
        }
        services.AddSingleton<IAuthState>(Auth);
        services.AddSingleton<IToastService, ToastService>();
        services.AddSingleton<LayoutState>();
        services.AddSingleton<IJSRuntime, SilentJs>();
        services.AddSingleton<NavigationManager, TestNavigation>();
        services.AddSingleton(new ApiOptions { BaseUrl = "https://fixture.invalid/" });
        services.AddSingleton(new HttpClient(new NoHttp()));
    }
}

public class ServiceDouble : DispatchProxy
{
    public Fixture Fixture { get; set; } = default!;
    public Type Service { get; set; } = default!;
    protected override object? Invoke(MethodInfo? method, object?[]? args) => Fixture.Invoke(Service, method!, args ?? Array.Empty<object?>());
}
public sealed class TestAuth : IAuthState
{
    public HashSet<string> Permissions { get; } = new(StringComparer.OrdinalIgnoreCase) { "Products.Create", "Products.Read", "Shop.Pricing.Manage", "Shop.Sale.Manage", "Shop.Purchase.Manage", "Shop.Repairs.Manage" };
    public bool IsLoggedIn => true;
    public bool IsAdmin { get; set; }
    public bool IsOperator => true;
    public bool IsReferrer => false;
    public bool CanOperate => true;
    public string? Token => null;
    public int UserId => 1;
    public string DisplayName => "کاربر آزمایشی";
    public string Role => IsAdmin ? "Admin" : "Operator";
    public int? ReferrerId => null;
    public bool Has(string permission) => HasDirect(permission) || Permissions.Any(granted => ShopSections.AliasAllows(permission, granted));
    public bool HasDirect(string permission) => Permissions.Contains(permission);
    public bool HasModule(string module) => HasModuleDirect(module);
    public bool HasModuleDirect(string module) => Permissions.Any(p => p.StartsWith(module + "."));
    public bool CanSee(string module) => Has(module + ".Read");
    public event Action? Changed { add { } remove { } }
    public Task InitializeAsync() => Task.CompletedTask;
    public Task SignInAsync(LoginResponse response) => Task.CompletedTask;
    public Task SignOutAsync() => Task.CompletedTask;
}
public sealed class SilentJs : IJSRuntime
{
    public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult(default(T)!);
    public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken ct, object?[]? args) => ValueTask.FromResult(default(T)!);
}
public sealed class TestNavigation : NavigationManager
{
    public TestNavigation() => Initialize("https://fixture.invalid/", "https://fixture.invalid/");
    protected override void NavigateToCore(string uri, bool forceLoad) => throw new InvalidOperationException("Quick entry must not navigate away: " + uri);
}
public sealed class NoHttp : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => throw new InvalidOperationException("No production HTTP calls in fixtures.");
}
public sealed class Capture : IComponentActivator
{
    private readonly List<IComponent> components = new();
    public IComponent CreateInstance(Type type) { var c = (IComponent)Activator.CreateInstance(type)!; components.Add(c); return c; }
    public T Last<T>() where T : IComponent => components.OfType<T>().Last();
}
public static class Probe
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    public static T Get<T>(object target, string name) => (T)(target.GetType().GetField(name, Flags)?.GetValue(target) ?? target.GetType().GetProperty(name, Flags)?.GetValue(target))!;
    public static void Set(object target, string name, object? value)
    {
        if (target.GetType().GetField(name, Flags) is { } f) f.SetValue(target, value);
        else target.GetType().GetProperty(name, Flags)!.SetValue(target, value);
    }
    public static object? Call(object target, string name, params object?[] args) => target.GetType().GetMethod(name, Flags)!.Invoke(target, args);
    public static void Refresh(ComponentBase target) => typeof(ComponentBase).GetMethod("StateHasChanged", Flags)!.Invoke(target, null);
}
