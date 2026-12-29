using Inventory.Shared.Dtos.Moadian;

namespace Inventory.Client.Services;

/// <summary>پل فروشگاهی ← مؤدیان: تنظیمات شرکت فعال و خلاصهٔ وضعیت صف (فاز ۱).</summary>
public interface IMoadianShopService
{
    Task<MoadianShopSettingsDto?> GetSettingsAsync();
    Task<(bool Ok, string? Message, MoadianShopSettingsDto? Data)> SaveSettingsAsync(MoadianShopSettingsDto dto);
    Task<MoadianShopQueueSummaryDto?> GetQueueAsync();

    // ---------- فاز ۲: فهرست صف، پیش‌نمایش و اعتبارسنجی ----------
    Task<List<MoadianQueueRowDto>> GetQueueListAsync(string? status = null, string? search = null, int take = 200);
    Task<MoadianDraftInvoice?> PreviewAsync(long id, string? mode = null);
    Task<(bool Ok, string? Message, MoadianDraftInvoice? Data)> ValidateAsync(long id);
    Task<(bool Ok, string? Message, MoadianDraftInvoice? Data)> SetModeAsync(long id, string mode);
    Task<(bool Ok, string? Message, MoadianShopQueueSummaryDto? Data)> ValidateAllAsync();
    Task<(bool Ok, string? Message, MoadianQueueRowDto? Data)> SendNowAsync(long id);

    // ---------- فاز ۴: بستهٔ تجمیعی ----------
    Task<List<MoadianBatchRowDto>> GetBatchesAsync(string? status = null, int take = 60);
    Task<MoadianBatchDetailDto?> GetBatchAsync(int id);
    Task<(bool Ok, string? Message, MoadianBatchRowDto? Data)> CloseTodayBatchAsync();
    Task<(bool Ok, string? Message, MoadianBatchRowDto? Data)> CloseBatchAsync(int id);
    Task<(bool Ok, string? Message, MoadianBatchRowDto? Data)> SendBatchAsync(int id);
    Task<(bool Ok, string? Message, MoadianBatchRowDto? Data)> InquireBatchAsync(int id);

    // ---------- فاز ۶: ارسال با دکمه از روی فاکتور ----------
    Task<(bool Ok, string? Message, MoadianQueueRowDto? Data)> SendSaleAsync(int transactionId);

    // ---------- فاز ۵: استعلام، تطبیق و سلامت ----------
    Task<(bool Ok, string? Message, MoadianQueueRowDto? Data)> InquireAsync(long id);
    Task<(bool Ok, string? Message, MoadianShopQueueSummaryDto? Data)> InquireAllAsync();
    Task<MoadianReconciliationReportDto?> GetReconciliationAsync(DateTime? from = null, DateTime? to = null);
    Task<MoadianShopHealthDto?> GetHealthAsync();
    Task<MoadianShopLinkStatusDto?> GetLinkStatusAsync();

    // ---------- فاز ۲: نگاشت ----------
    Task<MoadianShopLookupsDto?> GetLookupsAsync();
    Task<List<MoadianGoodsMapRowDto>> GetGoodsMapsAsync(string? search = null, bool onlyNotReady = false, int take = 300);
    Task<(bool Ok, string? Message)> SaveGoodsMapAsync(MoadianGoodsMapInput input);
    Task<List<MoadianPartyMapRowDto>> GetPartyMapsAsync(string? search = null, bool onlyNotReady = false, int take = 300);
    Task<(bool Ok, string? Message)> SavePartyMapAsync(MoadianPartyMapInput input);
    Task<(bool Ok, string? Message, MoadianAutoLinkResultDto? Data)> AutoLinkAsync();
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

    public async Task<List<MoadianQueueRowDto>> GetQueueListAsync(string? status = null, string? search = null, int take = 200)
    {
        var query = $"{Base}/queue/list?take={take}";
        if (!string.IsNullOrWhiteSpace(status)) query += $"&status={Uri.EscapeDataString(status)}";
        if (!string.IsNullOrWhiteSpace(search)) query += $"&search={Uri.EscapeDataString(search)}";
        return (await api.GetAsync<MoadianShopResult<List<MoadianQueueRowDto>>>(query))?.Data ?? new();
    }

    public async Task<MoadianDraftInvoice?> PreviewAsync(long id, string? mode = null)
    {
        var path = $"{Base}/queue/{id}/preview";
        if (!string.IsNullOrWhiteSpace(mode)) path += $"?mode={Uri.EscapeDataString(mode)}";
        return (await api.GetAsync<MoadianShopResult<MoadianDraftInvoice>>(path))?.Data;
    }

    public async Task<(bool Ok, string? Message, MoadianDraftInvoice? Data)> ValidateAsync(long id)
    {
        var res = await api.PostAsync<MoadianShopResult<MoadianDraftInvoice>>($"{Base}/queue/{id}/validate");
        return (res?.Success == true, res?.Message, res?.Data);
    }

    public async Task<(bool Ok, string? Message, MoadianDraftInvoice? Data)> SetModeAsync(long id, string mode)
    {
        var res = await api.PostAsync<MoadianShopResult<MoadianDraftInvoice>>(
            $"{Base}/queue/{id}/mode?mode={Uri.EscapeDataString(mode)}");
        return (res?.Success == true, res?.Message, res?.Data);
    }

    public async Task<(bool Ok, string? Message, MoadianShopQueueSummaryDto? Data)> ValidateAllAsync()
    {
        var res = await api.PostAsync<MoadianShopResult<MoadianShopQueueSummaryDto>>($"{Base}/queue/validate-all");
        return (res?.Success == true, res?.Message, res?.Data);
    }

    public async Task<(bool Ok, string? Message, MoadianQueueRowDto? Data)> SendNowAsync(long id)
    {
        var res = await api.PostAsync<MoadianShopResult<MoadianQueueRowDto>>($"{Base}/queue/{id}/send");
        return (res?.Success == true, res?.Message, res?.Data);
    }

    public async Task<List<MoadianBatchRowDto>> GetBatchesAsync(string? status = null, int take = 60)
    {
        var query = $"{Base}/batches?take={take}";
        if (!string.IsNullOrWhiteSpace(status)) query += $"&status={Uri.EscapeDataString(status)}";
        return (await api.GetAsync<MoadianShopResult<List<MoadianBatchRowDto>>>(query))?.Data ?? new();
    }

    public async Task<MoadianBatchDetailDto?> GetBatchAsync(int id)
        => (await api.GetAsync<MoadianShopResult<MoadianBatchDetailDto>>($"{Base}/batches/{id}"))?.Data;

    public async Task<(bool Ok, string? Message, MoadianBatchRowDto? Data)> CloseTodayBatchAsync()
    {
        var res = await api.PostAsync<MoadianShopResult<MoadianBatchRowDto>>($"{Base}/batches/close-now");
        return (res?.Success == true, res?.Message, res?.Data);
    }

    public async Task<(bool Ok, string? Message, MoadianBatchRowDto? Data)> CloseBatchAsync(int id)
    {
        var res = await api.PostAsync<MoadianShopResult<MoadianBatchRowDto>>($"{Base}/batches/{id}/close");
        return (res?.Success == true, res?.Message, res?.Data);
    }

    public async Task<(bool Ok, string? Message, MoadianBatchRowDto? Data)> SendBatchAsync(int id)
    {
        var res = await api.PostAsync<MoadianShopResult<MoadianBatchRowDto>>($"{Base}/batches/{id}/send");
        return (res?.Success == true, res?.Message, res?.Data);
    }

    public async Task<(bool Ok, string? Message, MoadianBatchRowDto? Data)> InquireBatchAsync(int id)
    {
        var res = await api.PostAsync<MoadianShopResult<MoadianBatchRowDto>>($"{Base}/batches/{id}/inquire");
        return (res?.Success == true, res?.Message, res?.Data);
    }

    public async Task<(bool Ok, string? Message, MoadianQueueRowDto? Data)> SendSaleAsync(int transactionId)
    {
        var res = await api.PostAsync<MoadianShopResult<MoadianQueueRowDto>>($"{Base}/sales/{transactionId}/send");
        return (res?.Success == true, res?.Message, res?.Data);
    }

    public async Task<(bool Ok, string? Message, MoadianQueueRowDto? Data)> InquireAsync(long id)
    {
        var res = await api.PostAsync<MoadianShopResult<MoadianQueueRowDto>>($"{Base}/queue/{id}/inquire");
        return (res?.Success == true, res?.Message, res?.Data);
    }

    public async Task<(bool Ok, string? Message, MoadianShopQueueSummaryDto? Data)> InquireAllAsync()
    {
        var res = await api.PostAsync<MoadianShopResult<MoadianShopQueueSummaryDto>>($"{Base}/queue/inquire-all");
        return (res?.Success == true, res?.Message, res?.Data);
    }

    public async Task<MoadianReconciliationReportDto?> GetReconciliationAsync(DateTime? from = null, DateTime? to = null)
    {
        var query = $"{Base}/reports/reconciliation";
        if (from.HasValue) query += $"?from={from.Value:yyyy-MM-dd}";
        if (to.HasValue) query += (from.HasValue ? "&" : "?") + $"to={to.Value:yyyy-MM-dd}";
        return (await api.GetAsync<MoadianShopResult<MoadianReconciliationReportDto>>(query))?.Data;
    }

    public async Task<MoadianShopLinkStatusDto?> GetLinkStatusAsync()
        => (await api.GetAsync<MoadianShopResult<MoadianShopLinkStatusDto>>($"{Base}/link-status"))?.Data;

    public async Task<MoadianShopHealthDto?> GetHealthAsync()
        => (await api.GetAsync<MoadianShopResult<MoadianShopHealthDto>>($"{Base}/health"))?.Data;

    public async Task<MoadianShopLookupsDto?> GetLookupsAsync()
        => (await api.GetAsync<MoadianShopResult<MoadianShopLookupsDto>>($"{Base}/lookups"))?.Data;

    public async Task<List<MoadianGoodsMapRowDto>> GetGoodsMapsAsync(string? search = null, bool onlyNotReady = false, int take = 300)
    {
        var query = $"{Base}/maps/goods?take={take}&onlyNotReady={onlyNotReady.ToString().ToLowerInvariant()}";
        if (!string.IsNullOrWhiteSpace(search)) query += $"&search={Uri.EscapeDataString(search)}";
        return (await api.GetAsync<MoadianShopResult<List<MoadianGoodsMapRowDto>>>(query))?.Data ?? new();
    }

    public async Task<(bool Ok, string? Message)> SaveGoodsMapAsync(MoadianGoodsMapInput input)
    {
        var res = await api.PutAsync<MoadianShopResult<MoadianGoodsMapRowDto>>($"{Base}/maps/goods", input);
        return (res?.Success == true, res?.Message);
    }

    public async Task<List<MoadianPartyMapRowDto>> GetPartyMapsAsync(string? search = null, bool onlyNotReady = false, int take = 300)
    {
        var query = $"{Base}/maps/parties?take={take}&onlyNotReady={onlyNotReady.ToString().ToLowerInvariant()}";
        if (!string.IsNullOrWhiteSpace(search)) query += $"&search={Uri.EscapeDataString(search)}";
        return (await api.GetAsync<MoadianShopResult<List<MoadianPartyMapRowDto>>>(query))?.Data ?? new();
    }

    public async Task<(bool Ok, string? Message)> SavePartyMapAsync(MoadianPartyMapInput input)
    {
        var res = await api.PutAsync<MoadianShopResult<MoadianPartyMapRowDto>>($"{Base}/maps/parties", input);
        return (res?.Success == true, res?.Message);
    }

    public async Task<(bool Ok, string? Message, MoadianAutoLinkResultDto? Data)> AutoLinkAsync()
    {
        var res = await api.PostAsync<MoadianShopResult<MoadianAutoLinkResultDto>>($"{Base}/maps/auto-link");
        return (res?.Success == true, res?.Message, res?.Data);
    }
}
