using Inventory.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Finance;

/// <summary>
/// ثبت خودکار نرخ دلار بازار آزاد از tgju در تاریخچه، تا نمودار نوسان و «قیمت پیشنهادی
/// دلار» همیشه داده داشته باشند.
/// <para>
/// منطق: هر ۱۵ دقیقه یک بررسی سبک انجام می‌شود و فقط وقتی نرخ تازه لازم است درخواست
/// بیرونی زده می‌شود — یعنی وقتی از آخرین نرخ خودکار بیشتر از <c>DollarAutoRefreshHours</c>
/// ساعت گذشته باشد، یا هنوز برای امروز نرخی ثبت نشده باشد (تضمین یک نقطه در هر روز).
/// اگر بخش «دلار» در تنظیمات هیچ شرکتی روشن نباشد، هیچ درخواستی به اینترنت زده نمی‌شود.
/// </para>
/// </summary>
public class DollarRateSyncService : BackgroundService
{
    // سرور تازه بالا آمده؛ اول کارهای راه‌اندازی تمام شود.
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(15);
    private static readonly DateTime SaneFrom = new(2000, 1, 1);

    private const int MinHours = 1;
    private const int MaxHours = 24;
    private const int DefaultHours = 12;

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<DollarRateSyncService> _logger;

    public DollarRateSyncService(IServiceScopeFactory scopes, ILogger<DollarRateSyncService> logger)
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
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                // بخش دلار برای هیچ شرکتی روشن نیست → درخواست بیرونی لازم نیست.
                var anyEnabled = await db.ShopPrintSettings.AsNoTracking()
                    .AnyAsync(s => s.DollarEnabled, stoppingToken);
                if (anyEnabled && await ShouldFetchAsync(db, stoppingToken))
                {
                    var rates = scope.ServiceProvider.GetRequiredService<IDollarRateService>();
                    var saved = await rates.RefreshFromApiAsync(null, "به‌روزرسانی خودکار", stoppingToken);
                    _logger.LogInformation("نرخ دلار به‌صورت خودکار ثبت شد: {Rate} ریال", saved.Rate);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                // خطای شبکه/API نباید ورکر را بخواباند؛ نوبت بعد دوباره تلاش می‌شود.
                _logger.LogWarning(ex, "ثبت خودکار نرخ دلار ناموفق بود؛ تلاش بعدی تا ۱۵ دقیقهٔ دیگر.");
            }

            try { await Task.Delay(Tick, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private static async Task<bool> ShouldFetchAsync(AppDbContext db, CancellationToken ct)
    {
        var hours = await db.AppSettings.AsNoTracking()
            .Select(s => (int?)s.DollarAutoRefreshHours)
            .FirstOrDefaultAsync(ct) ?? DefaultHours;
        hours = Math.Clamp(hours, MinHours, MaxHours);

        var lastAuto = await db.DollarRates.AsNoTracking()
            .Where(r => r.Source == "auto" && r.CreatedAt > SaneFrom)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .Select(r => (DateTime?)r.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (lastAuto is null) return true;                                  // هیچ نرخ خودکاری نداریم
        if (lastAuto.Value.Date < DateTime.Today) return true;              // نرخ امروز ثبت نشده
        return DateTime.Now - lastAuto.Value >= TimeSpan.FromHours(hours);  // فاصلهٔ مجاز گذشته
    }
}
