using Inventory.Shared.Dtos.Moadian;

namespace Inventory.Client.Services;

/// <summary>پل فروشگاهی ← مؤدیان: تنظیمات شرکت فعال و خلاصهٔ وضعیت صف (فاز ۱).</summary>
public interface IMoadianShopService
{
    Task<MoadianShopSettingsDto?> GetSettingsAsync();
    Task<(bool Ok, string? Message, MoadianShopSettingsDto? Data)> SaveSettingsAsync(MoadianShopSettingsDto dto);
    Task<MoadianShopQueueSummaryDto?> GetQueueAsync();
}

public class MoadianShopService(IApiClient api) : IMoadianShopService
{
    private const string Base = "api/moadian/shop";

    public async Task<MoadianShopSettingsDto?> GetSettingsAsync()
        => (await api.GetAsync<MoadianShopResult<MoadianShopSettingsDto>>($"{Base}/settings"))?.Data;

    public async Task<(bool Ok, string? Message, MoadianShopSettingsDto? Data)> SaveSettingsAsync(MoadianShopSettingsDto dto)
    {
        var res = await api.PutAsync<MoadianShopResult<MoadianShopSettingsDto>>($"{Base}/settings", dto);
        return (res?.Success == true, res?.Message, res?.Data);
    }

    public async Task<MoadianShopQueueSummaryDto?> GetQueueAsync()
        => (await api.GetAsync<MoadianShopResult<MoadianShopQueueSummaryDto>>($"{Base}/queue"))?.Data;
}
