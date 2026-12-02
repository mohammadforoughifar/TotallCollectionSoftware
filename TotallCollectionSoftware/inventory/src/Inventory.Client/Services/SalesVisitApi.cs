using Inventory.Shared;
using Inventory.Shared.Dtos;

namespace Inventory.Client.Services;

/// <summary>ارتباط کلاینت با API ماژول ویزیتوری.</summary>
public interface ISalesVisitApi
{
    Task<VisActorInfo> MeAsync();
    Task<List<VisOrderDto>> ListAsync(VisOrderStatus? status = null, string? search = null,
        DateTime? from = null, DateTime? to = null, bool mine = false);
    Task<VisOrderDto?> GetAsync(int id);
    Task<List<VisApprovalItem>> ApprovalsAsync();
    Task<List<VisOrderDto>> FinanceQueueAsync();

    /// <summary>گزارش تجمیع درخواست‌ها بر اساس کالا در بازهٔ زمانی (یک سطر برای هر کالا).</summary>
    Task<VisRequestsReportDto> RequestsReportAsync(DateTime from, DateTime to, bool includeCanceled = false);
    Task<VisQueueStats> StatsAsync(bool mine = false);

    Task<VisOrderDto> SaveAsync(VisOrderCommand cmd);
    Task<VisOrderDto> SubmitAsync(int id);
    /// <summary>تأیید سفارش با تاریخ نهایی تحویل (null = پذیرش تاریخ ویزیتور).</summary>
    Task<VisOrderDto> ApproveAsync(int id, string? comment, DateTime? finalDeliveryDate = null);
    Task<VisOrderDto> ReturnAsync(int id, string comment);
    Task<VisOrderDto> RejectAsync(int id, string comment);
    Task<VisOrderDto> CancelAsync(int id, string? comment);

    /// <summary>
    /// تأیید مالی: ثبت فروش فروشگاه از سفارش تأییدشده (نقد/چک/اقساط + سند خودکار).
    /// جایگزین «ساخت پیش‌نویس فاکتور» و «همگام‌سازی» شده است.
    /// </summary>
    Task<VisOrderDto> FinanceApproveAsync(int id, VisFinanceCommand cmd);

    /// <summary>تصمیم مالی روی پیوست‌ها (عکس چک): تأیید یا رد با دلیل.</summary>
    Task<VisOrderDto> FinanceDecideAsync(int id, VisFinanceDecision decision);

    Task<VisOrderDto> InvoiceDraftAsync(int id);
    Task<VisOrderDto> SyncInvoiceAsync(int id);

    Task<List<VisCustomerLite>> CustomersAsync(string? search);
    Task<VisCustomerLite> CreateCustomerAsync(VisCustomerLite input);
    Task<VisProductPage> ProductsAsync(int? warehouseId, string? search, int page, int take,
        string? category = null, bool onlyInStock = false, string? sort = null, bool includeCategories = false);
    Task<List<VisProductLite>> ProductPricesAsync(List<int> productIds, int? warehouseId);
    Task<List<VisWarehouseLite>> WarehousesAsync();
}

public class SalesVisitApi : ISalesVisitApi
{
    private readonly IApiClient _api;
    public SalesVisitApi(IApiClient api) => _api = api;

    public Task<VisActorInfo> MeAsync() => _api.GetAsync<VisActorInfo>("api/sales-visit/me");

    public Task<List<VisOrderDto>> ListAsync(VisOrderStatus? status = null, string? search = null,
        DateTime? from = null, DateTime? to = null, bool mine = false)
    {
        var url = $"api/sales-visit?mine={mine.ToString().ToLowerInvariant()}&";
        if (status is not null) url += $"status={(int)status}&";
        if (from.HasValue) url += $"from={from:yyyy-MM-dd}&";
        if (to.HasValue) url += $"to={to:yyyy-MM-dd}&";
        url += $"search={Uri.EscapeDataString(search ?? "")}";
        return _api.GetAsync<List<VisOrderDto>>(url);
    }

    public Task<VisOrderDto?> GetAsync(int id) => _api.GetAsync<VisOrderDto?>($"api/sales-visit/{id}");

    public Task<List<VisApprovalItem>> ApprovalsAsync() =>
        _api.GetAsync<List<VisApprovalItem>>("api/sales-visit/approvals");

    public Task<List<VisOrderDto>> FinanceQueueAsync() =>
        _api.GetAsync<List<VisOrderDto>>("api/sales-visit/finance-queue");

    public Task<VisRequestsReportDto> RequestsReportAsync(DateTime from, DateTime to, bool includeCanceled = false) =>
        _api.GetAsync<VisRequestsReportDto>(
            $"api/sales-visit/requests-report?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}&includeCanceled={(includeCanceled ? "true" : "false")}");

    public Task<VisQueueStats> StatsAsync(bool mine = false) => _api.GetAsync<VisQueueStats>($"api/sales-visit/stats?mine={mine.ToString().ToLowerInvariant()}");

    public Task<VisOrderDto> SaveAsync(VisOrderCommand cmd) =>
        _api.PostAsync<VisOrderDto>("api/sales-visit", cmd);

    public Task<VisOrderDto> SubmitAsync(int id) =>
        _api.PostAsync<VisOrderDto>($"api/sales-visit/{id}/submit");

    public Task<VisOrderDto> ApproveAsync(int id, string? comment, DateTime? finalDeliveryDate = null) =>
        _api.PostAsync<VisOrderDto>($"api/sales-visit/{id}/approve", new VisOrderDecision
        {
            Id = id,
            Comment = comment,
            FinalDeliveryDate = finalDeliveryDate?.Date
        });

    public Task<VisOrderDto> ReturnAsync(int id, string comment) =>
        _api.PostAsync<VisOrderDto>($"api/sales-visit/{id}/return", new VisOrderDecision { Id = id, Comment = comment });

    public Task<VisOrderDto> RejectAsync(int id, string comment) =>
        _api.PostAsync<VisOrderDto>($"api/sales-visit/{id}/reject", new VisOrderDecision { Id = id, Comment = comment });

    public Task<VisOrderDto> CancelAsync(int id, string? comment) =>
        _api.PostAsync<VisOrderDto>($"api/sales-visit/{id}/cancel", new VisOrderDecision { Id = id, Comment = comment });

    public Task<VisOrderDto> FinanceApproveAsync(int id, VisFinanceCommand cmd) =>
        _api.PostAsync<VisOrderDto>($"api/sales-visit/{id}/finance-approve", cmd);

    public Task<VisOrderDto> FinanceDecideAsync(int id, VisFinanceDecision decision) =>
        _api.PostAsync<VisOrderDto>($"api/sales-visit/{id}/finance-decide", decision);

    public Task<VisOrderDto> InvoiceDraftAsync(int id) =>
        _api.PostAsync<VisOrderDto>($"api/sales-visit/{id}/invoice-draft");

    public Task<VisOrderDto> SyncInvoiceAsync(int id) =>
        _api.PostAsync<VisOrderDto>($"api/sales-visit/{id}/sync-invoice");

    public Task<List<VisCustomerLite>> CustomersAsync(string? search) =>
        _api.GetAsync<List<VisCustomerLite>>($"api/sales-visit/customers?search={Uri.EscapeDataString(search ?? "")}");

    public Task<VisCustomerLite> CreateCustomerAsync(VisCustomerLite input) =>
        _api.PostAsync<VisCustomerLite>("api/sales-visit/customers", input);

    public Task<List<VisProductLite>> ProductPricesAsync(List<int> productIds, int? warehouseId) =>
        _api.PostAsync<List<VisProductLite>>($"api/sales-visit/product-prices?warehouseId={warehouseId ?? 0}", productIds);

    public Task<VisProductPage> ProductsAsync(int? warehouseId, string? search, int page, int take,
        string? category = null, bool onlyInStock = false, string? sort = null, bool includeCategories = false) =>
        _api.GetAsync<VisProductPage>(
            $"api/sales-visit/products?warehouseId={warehouseId ?? 0}&search={Uri.EscapeDataString(search ?? "")}" +
            $"&page={page}&take={take}&category={Uri.EscapeDataString(category ?? "")}" +
            $"&onlyInStock={onlyInStock.ToString().ToLowerInvariant()}&sort={Uri.EscapeDataString(sort ?? "name")}" +
            $"&includeCategories={includeCategories.ToString().ToLowerInvariant()}");

    public Task<List<VisWarehouseLite>> WarehousesAsync() =>
        _api.GetAsync<List<VisWarehouseLite>>("api/sales-visit/warehouses");
}

/// <summary>کارتابل یکپارچه (سمت کلاینت).</summary>
public interface ICartableApi
{
    Task<CartableResponseDto> MineAsync();
    Task<int> CountAsync();
}

public class CartableApi : ICartableApi
{
    private readonly IApiClient _api;
    public CartableApi(IApiClient api) => _api = api;

    public Task<CartableResponseDto> MineAsync() => _api.GetAsync<CartableResponseDto>("api/cartable/me");

    public async Task<int> CountAsync()
    {
        var res = await _api.GetAsync<CartableCount>("api/cartable/me/count");
        return res?.Actionable ?? 0;
    }

    private class CartableCount { public int Actionable { get; set; } }
}

/// <summary>متن/رنگ‌های نمایشی مشترک ماژول ویزیتوری (یک منبع، تا در چند صفحه تکرار نشود).</summary>
public static class VisUi
{
    public static string StatusText(VisOrderStatus s) => s switch
    {
        VisOrderStatus.Draft => "پیش‌نویس",
        VisOrderStatus.Submitted => "در انتظار تأیید",
        VisOrderStatus.Approved => "تأییدشده",
        VisOrderStatus.Returned => "برگشتی برای اصلاح",
        VisOrderStatus.Rejected => "ردشده",
        VisOrderStatus.Invoiced => "فروش‌شده",
        VisOrderStatus.Closed => "بسته‌شده",
        VisOrderStatus.Canceled => "ابطال‌شده",
        _ => s.ToString()
    };

    public static string StatusColor(VisOrderStatus s) => s switch
    {
        VisOrderStatus.Draft => "secondary",
        VisOrderStatus.Submitted => "warning",
        VisOrderStatus.Approved => "primary",
        VisOrderStatus.Returned => "orange",
        VisOrderStatus.Rejected => "danger",
        VisOrderStatus.Invoiced => "success",
        VisOrderStatus.Closed => "dark",
        VisOrderStatus.Canceled => "secondary",
        _ => "secondary"
    };

    public static string PaymentText(PaymentMethod m) => m.ToString() switch
    {
        "Cash" => "نقدی",
        "Credit" => "نسیه",
        "Cheque" => "چک",
        "Installment" => "اقساطی",
        "Mixed" => "ترکیبی",
        _ => m.ToString()
    };

    /// <summary>کلاس نشان وضعیت — رنگ‌ها با CSS داخل صفحه‌ها تعریف می‌شوند.</summary>
    public static string BadgeCss(VisOrderStatus s) => $"vis-badge vis-{StatusColor(s)}";
}
