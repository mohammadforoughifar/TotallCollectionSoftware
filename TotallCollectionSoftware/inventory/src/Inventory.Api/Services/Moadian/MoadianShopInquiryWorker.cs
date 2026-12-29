using Inventory.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Moadian;

/// <summary>
/// استعلام دوره‌ای وضعیت اسناد ارسال‌شده از کارپوشه (فاز ۵).
/// <para>
/// فقط خواندن است: نه ارسالی می‌کند و نه مبلغی را تغییر می‌دهد. سوئیچ هر شرکت
/// (<c>InquiryEnabled</c>) و فاصلهٔ استعلام (<c>InquiryIntervalMinutes</c>) از تنظیمات می‌آید.
/// </para>
/// </summary>
public class MoadianShopInquiryWorker : BackgroundService
{
    private const int BatchSize = 20;
    private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxInterval = TimeSpan.FromHours(12);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<MoadianShopInquiryWorker> _logger;

    public MoadianShopInquiryWorker(IServiceScopeFactory scopes, ILogger<MoadianShopInquiryWorker> logger)
    {
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(StartupDelay, stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            var interval = TimeSpan.FromMinutes(60);
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                interval = await RunCycleAsync(db, stoppingToken);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Moadian] چرخهٔ استعلام وضعیت شکست خورد");
            }

            try { await Task.Delay(interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task<TimeSpan> RunCycleAsync(AppDbContext db, CancellationToken token)
    {
        var companies = await db.MoadianSettings.AsNoTracking()
            .Where(s => s.InquiryEnabled).ToListAsync(token);

        if (companies.Count == 0) return MaxInterval;

        var any = false;
        foreach (var settings in companies)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var (checkedCount, failed) = await MoadianShopInquiryService.InquirePendingAsync(db, settings.CompanyId, BatchSize);
                if (checkedCount > 0)
                {
                    any = true;
                    _logger.LogInformation("[Moadian] استعلام {Count} سند (ناموفق: {Failed}) — شرکت {Company}",
                        checkedCount, failed, settings.CompanyId);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Moadian] استعلام شرکت {Company} شکست خورد", settings.CompanyId);
            }
        }

        var minutes = companies.Where(c => c.InquiryIntervalMinutes > 0)
            .Select(c => c.InquiryIntervalMinutes).DefaultIfEmpty(60).Min();
        var interval = TimeSpan.FromMinutes(minutes);
        if (interval < MinInterval) interval = MinInterval;
        if (interval > MaxInterval) interval = MaxInterval;

        // اگر سندی برای استعلام نبود، کمتر مزاحم سامانه شویم.
        return any ? interval : (interval < TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : interval);
    }
}
