using Inventory.Shared.Dtos;
namespace Inventory.Client.Services;
public interface IShopPrintSettingsClient
{
    Task<ShopPrintSettingsDto> GetAsync();
    Task<ShopPrintSettingsDto> SaveAsync(ShopPrintSettingsDto settings);
    /// <summary>وضعیت سوئیچ «بخش دلار» — برای همهٔ کاربران وارد‌شده قابل خواندن است.</summary>
    Task<bool> GetDollarEnabledAsync();
    /// <summary>ذخیرهٔ فوری سوئیچ «بخش دلار» شرکت فعال (بدون درگیر شدن با اعتبارسنجی کارت/شبا).</summary>
    Task<ShopPrintSettingsDto> SetDollarEnabledAsync(bool enabled);
}
public class ShopPrintSettingsClient : IShopPrintSettingsClient
{
    private readonly IApiClient _api;
    public ShopPrintSettingsClient(IApiClient api) => _api = api;
    public Task<ShopPrintSettingsDto> GetAsync() => _api.GetAsync<ShopPrintSettingsDto>("api/shop-print-settings");
    public Task<ShopPrintSettingsDto> SaveAsync(ShopPrintSettingsDto settings) => _api.PutAsync<ShopPrintSettingsDto>("api/shop-print-settings", settings);
    public async Task<bool> GetDollarEnabledAsync()
        => (await _api.GetAsync<ShopPrintDollarSwitchDto>("api/shop-print-settings/dollar")).Enabled;
    public Task<ShopPrintSettingsDto> SetDollarEnabledAsync(bool enabled) =>
        _api.PutAsync<ShopPrintSettingsDto>("api/shop-print-settings/dollar", new ShopPrintDollarSwitchDto { Enabled = enabled });
}
