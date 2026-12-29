using Inventory.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Moadian;

/// <summary>
/// ارسال‌کنندهٔ پس‌زمینهٔ صف فروشگاهی به مؤدیان (فاز ۳).
/// <para>
/// قواعد ایمنی:
/// <list type="number">
/// <item>اگر <c>SenderEnabled</c> هیچ شرکتی روشن نباشد، هیچ کاری نمی‌کند (نه حتی خواندن سنگین).</item>
/// <item>هر رکورد فقط وقتی برداشته می‌شود که <c>NextAttemptAt</c> رسیده باشد و در وضعیت <c>Pending</c> باشد.</item>
/// <item>ارسال‌ها سریال‌اند (قفل سراسری SDK)؛ دو شرکت هرگز هم‌زمان با کلید هم‌صحبت نمی‌کنند.</item>
/// <item>جدا از ارسال دستی، هیچ مسیر دیگری وضعیت <c>Sent</c> نمی‌سازد.</item>
/// </list>
/// </para>
/// </summary>
public class MoadianShopSendWorker : BackgroundService
{
    private const int BatchSize = 15;
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxInterval = TimeSpan.FromMinutes(30);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<MoadianShopSendWorker> _logger;

    public MoadianShopSendWorker(IServiceScopeFactory scopes, ILogger<MoadianShopSendWorker> logger)
    {
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // سرور تازه بالا آمده؛ اول کارهای راه‌اندازی/اسکیمای خودتعمیر تمام شود.
        try { await Task.Delay(StartupDelay, stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            var interval = TimeSpan.FromMinutes(2);
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                interval = await RunCycleAsync(db, stoppingToken);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Moadian] چرخهٔ ارسال صف فروشگاهی شکست خورد");
            }

            try { await Task.Delay(interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>یک چرخه: پیدا کردن شرکت‌های فعال، برداشتن رکوردهای آماده و ارسال سریال.</summary>
    private async Task<TimeSpan> RunCycleAsync(AppDbContext db, CancellationToken token)
    {
        var activeSettings = await db.MoadianSettings.AsNoTracking()
            .Where(s => s.SenderEnabled).ToListAsync(token);

        if (activeSettings.Count == 0) return MaxInterval;   // چیزی روشن نیست → کم‌کردن بار

        var activeCompanies = activeSettings
            .Select(s => new { s.CompanyId, s.SendIntervalSeconds })
            .ToList();

        var companyIds = activeSettings
            .Select(s => s.CompanyId ?? db.ActiveCompanyId ?? 0)
            .Where(id => id > 0)
            .Distinct()
            .ToList();
        if (companyIds.Count == 0) return MaxInterval;

        var now = DateTime.Now;
        // بازیابی رکوردهایی که وسط ارسال (کرش/ری‌استارت) در وضعیت «در حال ارسال» گیر کرده‌اند.
        var staleBefore = now.AddMinutes(-15);
        var stale = await db.MoadianOutbox
            .Where(o => companyIds.Contains(o.CompanyId ?? 0)
                     && o.Status == MoadianShopOutbox.StatusSending
                     && (o.LastAttemptAt == null || o.LastAttemptAt < staleBefore))
            .Take(20).ToListAsync(token);
        foreach (var stuck in stale)
        {
            stuck.Status = MoadianShopOutbox.StatusPending;
            stuck.LastError = "ارسال نیمه‌کاره ماند (ری‌استارت سرور)؛ دوباره در صف قرار گرفت.";
            stuck.NextAttemptAt = null;
            _logger.LogWarning("[Moadian] رکورد {Id} از وضعیت «در حال ارسال» آزاد شد", stuck.Id);
        }
        if (stale.Count > 0) await db.SaveChangesAsync(token);

        // ---------- فاز ۴: بستن بسته‌های سررسیده، وصل‌کردن اعضا و ارسال بسته‌ها ----------
        try
        {
            await MoadianAggregateService.CloseDueBatchesAsync(db, now);

            foreach (var settings in activeSettings)
            {
                await MoadianAggregateService.AssignAwaitingRowsAsync(db, settings, settings.CompanyId);

                // فاز ۶: در حالت «با دکمه» بسته‌های بسته‌شده هم خودکار نمی‌روند.
                if (settings.SendMode == MoadianShopSettingsStore.SendManual) continue;

                var closedBatches = await db.MoadianAggregateBatches
                    .Where(b => (settings.CompanyId == null || b.CompanyId == settings.CompanyId)
                             && b.Status == MoadianBatchStatus.Closed)
                    .OrderBy(b => b.Id).Take(2).ToListAsync(token);

                foreach (var batch in closedBatches)
                {
                    token.ThrowIfCancellationRequested();
                    var batchResult = await MoadianAggregateService.SendBatchAsync(db, batch);
                    if (batchResult.Success)
                        _logger.LogInformation("[Moadian] بستهٔ تجمیعی {BatchId} ارسال شد: {Ref}", batch.Id, batchResult.ReferenceId);
                    else if (!batchResult.Skipped)
                        _logger.LogWarning("[Moadian] ارسال بستهٔ {BatchId} ناموفق: {Msg}", batch.Id, batchResult.Message);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Moadian] چرخهٔ بستهٔ تجمیعی شکست خورد");
        }

        var rows = await db.MoadianOutbox
            .Where(o => companyIds.Contains(o.CompanyId ?? 0)
                     && o.Status == MoadianShopOutbox.StatusPending
                     && o.Operation == MoadianShopOutbox.OpIssue
                     // فاز ۶: اسناد «منتظر ارسال دستی» را برندار؛ فقط با دکمهٔ کاربر می‌روند.
                     && !o.ManualSend
                     && (o.NextAttemptAt == null || o.NextAttemptAt <= now))
            .OrderBy(o => o.Id)
            .Take(BatchSize)
            .ToListAsync(token);

        if (rows.Count == 0) return IntervalOf(activeCompanies.Select(s => s.SendIntervalSeconds));

        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            if (row.NextAttemptAt is { } next && next > DateTime.Now) continue;

            var result = await MoadianShopSender.SendAsync(db, row);
            if (result.Success)
                _logger.LogInformation("[Moadian] سند {SourceId} ارسال شد: {Ref}", row.SourceId, result.ReferenceId);
            else if (result.Skipped)
                _logger.LogWarning("[Moadian] سند {SourceId} ارسال نشد: {Msg}", row.SourceId, result.Message);
            else
                _logger.LogWarning("[Moadian] ارسال سند {SourceId} ناموفق بود: {Msg}", row.SourceId, result.Message);
        }

        return IntervalOf(activeCompanies.Select(s => s.SendIntervalSeconds));
    }

    /// <summary>کوتاه‌ترین فاصلهٔ تنظیم‌شده بین شرکت‌ها (محدودشده به ۳۰ ثانیه تا ۳۰ دقیقه).</summary>
    private static TimeSpan IntervalOf(IEnumerable<int> seconds)
    {
        var min = seconds.Where(s => s > 0).DefaultIfEmpty(120).Min();
        var value = TimeSpan.FromSeconds(min);
        if (value < MinInterval) return MinInterval;
        if (value > MaxInterval) return MaxInterval;
        return value;
    }
}
