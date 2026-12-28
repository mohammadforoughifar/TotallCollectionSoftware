using Inventory.Shared.Dtos;

namespace Inventory.Client.Services;

/// <summary>دسترسی کلاینت به نرخ دلار (تنظیمات + نرخ جاری برای فاکتور).</summary>
public interface IDollarRateApi
{
    Task<DollarRateDto?> GetCurrentAsync();
    /// <summary>نوسان نرخ دلار در بازه (قیمت پیشنهادی + نمودار).</summary>
    Task<DollarRangeDto> GetRangeAsync(DateTime from, DateTime to);
    /// <summary>نرخ مؤثر در تاریخ سند (پیشنهاد نرخ فاکتور).</summary>
    Task<DollarRateAtDateDto> GetRateAtAsync(DateTime date);
    /// <summary>تاریخ مبنای نوسان دلار برای یک کالا (آخرین خرید ← اولین گردش ← ایجاد).</summary>
    Task<ProductPriceBaseDto> GetBaseDateAsync(int productId);
    /// <summary>نرخ «همین لحظه» از API بیرونی (هنگام باز شدن فرم فاکتور).</summary>
    Task<DollarRateDto> GetLiveAsync();
    /// <summary>وضعیت سوئیچ «قیمت‌گذاری دلاری» شرکت فعال.</summary>
    Task<ShopPrintDollarSwitchDto> GetEnabledAsync();
    /// <summary>روشن/خاموش کردن سوئیچ شرکت فعال (فوری ذخیره می‌شود).</summary>
    Task<ShopPrintDollarSwitchDto> SetEnabledAsync(bool enabled);
    Task<List<DollarRateDto>> GetHistoryAsync(int take = 30);
    Task<DollarRateDto> SetManualAsync(decimal rate, string? note);
    Task<DollarRateDto> RefreshAsync();
    Task<DollarSettingsDto> GetSettingsAsync();
    Task<DollarSettingsDto> SaveSettingsAsync(DollarSettingsDto dto);
}

public class DollarRateApi : IDollarRateApi
{
    private readonly IApiClient _api;
    public DollarRateApi(IApiClient api) => _api = api;

    public Task<DollarRateDto?> GetCurrentAsync() =>
        _api.GetAsync<DollarRateDto?>("api/dollar/current");

    public Task<DollarRateAtDateDto> GetRateAtAsync(DateTime date) =>
        _api.GetAsync<DollarRateAtDateDto>($"api/dollar/rate-at?date={date:yyyy-MM-dd}");

    public Task<DollarRangeDto> GetRangeAsync(DateTime from, DateTime to) =>
        _api.GetAsync<DollarRangeDto>($"api/dollar/range?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");

    /// <summary>تاریخ مبنای نوسان دلار برای یک کالا (آخرین خرید ← اولین گردش ← ایجاد).</summary>
    public Task<ProductPriceBaseDto> GetBaseDateAsync(int productId) =>
        _api.GetAsync<ProductPriceBaseDto>($"api/dollar/base-date?productId={productId}");

    /// <summary>نرخ همین لحظه از API بیرونی — اگر سرور به اینترنت نرسد خطا می‌دهد.</summary>
    public Task<DollarRateDto> GetLiveAsync() => _api.GetAsync<DollarRateDto>("api/dollar/live");

    public Task<ShopPrintDollarSwitchDto> GetEnabledAsync() =>
        _api.GetAsync<ShopPrintDollarSwitchDto>("api/dollar/enabled");

    public Task<ShopPrintDollarSwitchDto> SetEnabledAsync(bool enabled) =>
        _api.PutAsync<ShopPrintDollarSwitchDto>("api/dollar/enabled", new ShopPrintDollarSwitchDto { Enabled = enabled });

    public Task<List<DollarRateDto>> GetHistoryAsync(int take = 30) =>
        _api.GetAsync<List<DollarRateDto>>($"api/dollar/history?take={take}");

    public Task<DollarRateDto> SetManualAsync(decimal rate, string? note) =>
        _api.PostAsync<DollarRateDto>("api/dollar/manual", new SetDollarRateDto { Rate = rate, Note = note });

    // دریافت از API بیرونی می‌تواند چند ثانیه طول بکشد؛ از سقف زمانی بلند استفاده می‌شود.
    public Task<DollarRateDto> RefreshAsync() =>
        _api.PostLongAsync<DollarRateDto>("api/dollar/refresh");

    public Task<DollarSettingsDto> GetSettingsAsync() =>
        _api.GetAsync<DollarSettingsDto>("api/dollar/settings");

    public Task<DollarSettingsDto> SaveSettingsAsync(DollarSettingsDto dto) =>
        _api.PutAsync<DollarSettingsDto>("api/dollar/settings", dto);
}
