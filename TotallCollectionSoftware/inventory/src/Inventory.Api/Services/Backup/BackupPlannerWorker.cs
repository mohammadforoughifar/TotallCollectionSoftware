using System.Diagnostics;
using Inventory.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Backup;

/// <summary>
/// Worker بک‌آپ زمان‌بندی‌شدهٔ ماژولی.
///
/// هر ۳۰ ثانیه:
///   ۱) برنامه‌های فعالی که NextRunAt آن‌ها گذشته را پیدا می‌کند؛
///   ۲) به‌صورت ترتیبی (یکی‌یکی) اجرا می‌کند تا سرور SQL زیر بار نرود؛
///   ۳) تاریخچه را ثبت می‌کند و NextRunAt بعدی را می‌چیند؛
///   ۴) فایل‌های قدیمی‌تر از KeepCount را پاک می‌کند.
///
/// نکته: این Worker مستقل از BackupWorker قدیمی (ارسال به سرور مرکزی) کار می‌کند.
/// اگر هر دو فعال باشند، هر کدام کار خودشان را می‌کنند و تداخل ندارند،
/// مگر اینکه همزمان BACKUP بگیرند — پس یک قفل مشترک روی ISqlServerBackupService
/// اعمال نمی‌شود؛ ولی چون با WITH COPY_ONLY کار می‌کنیم، منطقاً بی‌خطر است.
/// </summary>
public sealed class BackupPlannerWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<BackupPlannerWorker> _log;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public BackupPlannerWorker(IServiceScopeFactory scopes, ILogger<BackupPlannerWorker> log)
    {
        _scopes = scopes; _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // تأخیر اولیه — تا برنامه کامل بالا بیاید و از رقابت با DbInitializer دور بمانیم
        try { await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken); }
        catch (OperationCanceledException) { return; }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await TickAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { _log.LogError(ex, "خطا در چرخهٔ بک‌آپ زمان‌بندی‌شده"); }

            try { await timer.WaitForNextTickAsync(stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        // اگر اجرای قبلی تمام نشده، این تیک را رد کن
        if (!await _gate.WaitAsync(0, ct)) return;
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var runner = scope.ServiceProvider.GetRequiredService<IBackupRunner>();

            var now = DateTime.Now;
            var due = await db.BackupPlans
                .Where(p => p.IsEnabled && p.NextRunAt != null && p.NextRunAt <= now)
                .OrderBy(p => p.NextRunAt)
                .ToListAsync(ct);

            foreach (var plan in due)
            {
                if (ct.IsCancellationRequested) break;
                await RunOneAsync(db, runner, plan, ct);
            }

            // هر چند تیک، برنامه‌های بدون NextRunAt را هم مقداردهی کن
            await BackfillNextRunAsync(db, ct);
        }
        finally { _gate.Release(); }
    }

    private async Task RunOneAsync(AppDbContext db, IBackupRunner runner, BackupPlan plan, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var logRow = new BackupRunLog
        {
            PlanId = plan.Id,
            PlanName = plan.Name,
            ModuleKey = plan.ModuleKey,
            ModuleName = plan.ModuleName,
            Trigger = "Scheduled",
            Status = "Running",
            StartedAt = DateTime.Now,
            CreatedAt = DateTime.Now
        };
        await runner.LogHistoryAsync(logRow, ct);

        plan.LastRunAt = DateTime.Now;
        plan.LastRunDate = DateTime.Now.Date;
        plan.LastStatus = "Running";
        await db.SaveChangesAsync(ct);

        try
        {
            var result = await runner.RunAsync(plan, plan.ModuleKey, plan.ModuleName, null, null, null, ct);

            logRow.Status = "Success";
            logRow.FileName = result.FileName;
            logRow.FilePath = result.FilePath;
            logRow.SizeBytes = result.SizeBytes;
            logRow.Compression = result.Compression;
            logRow.LogicalName = result.LogicalName;
            logRow.SqlVersion = result.SqlVersion;
            logRow.SqlEdition = result.SqlEdition;
            logRow.VerifyPassed = result.VerifyPassed;
            logRow.DatabaseName = (await runner.DetectAsync()).DatabaseName;
            logRow.CompletedAt = DateTime.Now;
            logRow.DurationMs = sw.ElapsedMilliseconds;

            plan.LastStatus = "Success";
            plan.LastError = null;
            plan.LastFileMb = result.SizeBytes;

            // زمان اجرای بعدی
            plan.NextRunAt = BackupSchedule.ComputeNext(plan, DateTime.Now);
            await db.SaveChangesAsync(ct);
            await runner.UpdateHistoryAsync(logRow, ct);

            // پاک‌سازی فایل‌های قدیمی — خطا نباید اجرای اصلی را خراب کند
            try { await runner.PruneAsync(plan, ct); }
            catch (Exception ex) { _log.LogWarning(ex, "پاک‌سازی فایل‌های قدیمی بک‌آپ ناموفق: {Plan}", plan.Name); }

            _log.LogInformation(
                "بک‌آپ موفق: {Plan} | {Module} | {File} | {Mb:N1} MB | {Ms} ms",
                plan.Name, plan.ModuleName, result.FileName, result.SizeBytes / 1024.0 / 1024.0, sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            logRow.Status = "Failed";
            logRow.ErrorText = Truncate(ex.Message, 2000);
            logRow.CompletedAt = DateTime.Now;
            logRow.DurationMs = sw.ElapsedMilliseconds;

            plan.LastStatus = "Failed";
            plan.LastError = Truncate(ex.Message, 2000);
            // در صورت خطا، بازهٔ بعدی را از حالا حساب کن تا در حلقهٔ بی‌پایان نیفتیم
            plan.NextRunAt = BackupSchedule.ComputeNext(plan, DateTime.Now);
            await db.SaveChangesAsync(ct);
            try { await runner.UpdateHistoryAsync(logRow, ct); } catch { }

            _log.LogError(ex, "بک‌آپ ناموفق: {Plan} | {Module}", plan.Name, plan.ModuleName);
        }
    }

    /// <summary>برنامه‌هایی که NextRunAt ندارند را مقداردهی می‌کند (بعد از ارتقاء یا ساخت دستی).</summary>
    private static async Task BackfillNextRunAsync(AppDbContext db, CancellationToken ct)
    {
        var now = DateTime.Now;
        var missing = await db.BackupPlans
            .Where(p => p.IsEnabled && p.NextRunAt == null)
            .ToListAsync(ct);
        if (missing.Count == 0) return;
        foreach (var p in missing)
            p.NextRunAt = BackupSchedule.ComputeNext(p, now);
        await db.SaveChangesAsync(ct);
    }

    private static string Truncate(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Length <= max ? s : s[..max];
    }
}
