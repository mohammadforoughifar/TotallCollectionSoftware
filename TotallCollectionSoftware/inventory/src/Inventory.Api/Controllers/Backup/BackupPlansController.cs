using System.Security.Claims;
using Inventory.Api.Data;
using Inventory.Api.Services.Backup;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers.Backup;

/// <summary>
/// بک‌آپ زمان‌بندی‌شدهٔ ماژولی — برنامه‌ریزی، اجرای دستی و تاریخچه.
///
/// فقط مدیر (Admin) دسترسی دارد؛ تنظیم مسیر خروجی، زمان‌بندی و اجرای
/// بک‌آپ عملیات حساس است.
///
/// مسیرها:
///   GET    api/backup/plans               — لیست برنامه‌ها
///   GET    api/backup/plans/modules       — کاتالوگ ماژول‌ها
///   GET    api/backup/plans/environment   — اطلاعات SQL (نام DB، نسخه، مسیر پیش‌فرض)
///   POST   api/backup/plans               — افزودن برنامه
///   PUT    api/backup/plans/{id}          — ویرایش برنامه
///   DELETE api/backup/plans/{id}          — حذف برنامه
///   POST   api/backup/plans/{id}/toggle   — روشن/خاموش کردن
///   POST   api/backup/run-now             — بک‌آپ دستی (از برنامه یا آزاد)
///   GET    api/backup/history             — تاریخچهٔ صفحه‌بندی‌شده
///   POST   api/backup/test-path           — اعتبارسنجی مسیر خروجی
/// </summary>
[ApiController]
[Route("api/backup/plans")]
[Authorize(Roles = "Admin")]
public sealed class BackupPlansController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IBackupRunner _runner;
    private readonly ILogger<BackupPlansController> _log;

    public BackupPlansController(AppDbContext db, IBackupRunner runner, ILogger<BackupPlansController> log)
    {
        _db = db; _runner = runner; _log = log;
    }

    private int MyUserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var v) ? v : 0;
    private string MyUserName => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "";

    // ─────────────────────────── کاتالوگ و محیط ───────────────────────────

    [HttpGet("modules")]
    public ActionResult<List<BackupModuleDto>> Modules() =>
        Ok(ModuleCatalog.Modules.Select(m => new BackupModuleDto
        {
            Key = m.Key, Name = m.Name, Description = m.Description,
            IsAll = m.Key == ModuleCatalog.AllKey
        }).ToList());

    [HttpGet("environment")]
    public async Task<ActionResult<BackupEnvironmentDto>> Environment()
    {
        SqlServerInfo info;
        try { info = await _runner.DetectAsync(); }
        catch (Exception ex)
        {
            return Ok(new BackupEnvironmentDto
            {
                Provider = "Unavailable",
                SuggestedPath = "",
                PathWritable = false
            });
        }

        var suggested = "";
        var writable = false;
        try
        {
            suggested = await GetSuggestedPathAsync();
            writable = !string.IsNullOrWhiteSpace(suggested) && Directory.Exists(suggested);
        }
        catch { /* مسیر پیشنهادی نباید مانع نمایش صفحه شود */ }

        return Ok(new BackupEnvironmentDto
        {
            Provider = info.Provider,
            DatabaseName = info.DatabaseName,
            Version = info.Version,
            Edition = info.Edition,
            NativeCompressionSupported = info.NativeCompressionSupported,
            SuggestedPath = suggested,
            PathWritable = writable
        });
    }

    private async Task<string> GetSuggestedPathAsync()
    {
        // اول از SQL بپرس
        try
        {
            var connStr = HttpContext.RequestServices
                .GetRequiredService<IConfiguration>().GetConnectionString("Default");
            if (!string.IsNullOrWhiteSpace(connStr))
            {
                await using var conn = new Microsoft.Data.SqlClient.SqlConnection(connStr);
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(400))";
                if (await cmd.ExecuteScalarAsync() is string p && !string.IsNullOrWhiteSpace(p))
                    return p;
            }
        }
        catch { /* بعدی */ }

        // وگرنه مسیر پیش‌فرض برنامه
        var env = HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>();
        return Path.Combine(env.ContentRootPath, "App_Data", "Backups");
    }

    // ─────────────────────────── CRUD برنامه‌ها ───────────────────────────

    [HttpGet]
    public async Task<ActionResult<List<BackupPlanDto>>> List()
    {
        var plans = await _db.BackupPlans.OrderBy(p => p.ModuleKey).ThenBy(p => p.Name).ToListAsync();
        return Ok(plans.Select(ToDto).ToList());
    }

    [HttpPost]
    public async Task<ActionResult<BackupPlanDto>> Create([FromBody] BackupPlanDto dto)
    {
        var err = ValidatePlan(dto);
        if (err != null) return BadRequest(new { message = err });

        var plan = new BackupPlan();
        Apply(dto, plan);
        plan.CreatedAt = DateTime.Now;
        plan.UpdatedAt = DateTime.Now;
        plan.NextRunAt = plan.IsEnabled ? BackupSchedule.ComputeNext(plan, DateTime.Now) : null;

        _db.BackupPlans.Add(plan);
        await _db.SaveChangesAsync();
        return Ok(ToDto(plan));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<BackupPlanDto>> Update(int id, [FromBody] BackupPlanDto dto)
    {
        var plan = await _db.BackupPlans.FirstOrDefaultAsync(p => p.Id == id);
        if (plan == null) return NotFound(new { message = "برنامه پیدا نشد." });

        var err = ValidatePlan(dto);
        if (err != null) return BadRequest(new { message = err });

        Apply(dto, plan);
        plan.UpdatedAt = DateTime.Now;
        // هر تغییر در زمان‌بندی یا فعال بودن → NextRunAt دوباره حساب شود
        plan.NextRunAt = plan.IsEnabled ? BackupSchedule.ComputeNext(plan, DateTime.Now) : null;

        await _db.SaveChangesAsync();
        return Ok(ToDto(plan));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var plan = await _db.BackupPlans.FirstOrDefaultAsync(p => p.Id == id);
        if (plan == null) return NotFound(new { message = "برنامه پیدا نشد." });
        // تاریخچهٔ اجراها را حفظ می‌کنیم — فقط PlanId را null می‌کنیم تا ارجاع نشکند.
        // (به‌جای ExecuteUpdateAsync تا روی SQLite هم کار کند.)
        var logs = await _db.BackupRunLogs.Where(x => x.PlanId == id).ToListAsync();
        foreach (var l in logs) l.PlanId = null;
        _db.BackupPlans.Remove(plan);
        await _db.SaveChangesAsync();
        return Ok(new BackupOpResultDto { Ok = true, Message = "برنامه حذف شد." });
    }

    [HttpPost("{id:int}/toggle")]
    public async Task<ActionResult<BackupPlanDto>> Toggle(int id)
    {
        var plan = await _db.BackupPlans.FirstOrDefaultAsync(p => p.Id == id);
        if (plan == null) return NotFound(new { message = "برنامه پیدا نشد." });

        plan.IsEnabled = !plan.IsEnabled;
        plan.UpdatedAt = DateTime.Now;
        plan.NextRunAt = plan.IsEnabled ? BackupSchedule.ComputeNext(plan, DateTime.Now) : null;
        await _db.SaveChangesAsync();
        return Ok(ToDto(plan));
    }

    // ─────────────────────────── اجرای دستی ───────────────────────────

    [HttpPost("/api/backup/run-now")]
    public async Task<ActionResult<BackupOpResultDto>> RunNow([FromBody] BackupRunNowDto req)
    {
        BackupPlan? plan = null;
        string moduleKey, moduleName, outputPath;
        string? compression;
        bool? verify;

        if (req.PlanId is > 0)
        {
            plan = await _db.BackupPlans.FirstOrDefaultAsync(p => p.Id == req.PlanId.Value);
            if (plan == null) return NotFound(new { message = "برنامه پیدا نشد." });
            moduleKey = plan.ModuleKey;
            moduleName = plan.ModuleName;
            outputPath = req.OutputPath?.Trim().Length > 0 ? req.OutputPath!.Trim() : plan.OutputPath;
            compression = req.CompressionMode ?? plan.CompressionMode;
            verify = req.VerifyAfter ?? plan.VerifyAfter;
        }
        else
        {
            moduleKey = ModuleCatalog.Find(req.ModuleKey)?.Key ?? ModuleCatalog.AllKey;
            moduleName = ModuleCatalog.NameOf(moduleKey);
            outputPath = req.OutputPath?.Trim() ?? "";
            compression = req.CompressionMode ?? "Server";
            verify = req.VerifyAfter ?? true;
            if (string.IsNullOrWhiteSpace(outputPath))
                outputPath = await GetSuggestedPathAsync();
        }

        var logRow = new BackupRunLog
        {
            PlanId = plan?.Id,
            PlanName = plan?.Name ?? "بک‌آپ دستی",
            ModuleKey = moduleKey,
            ModuleName = moduleName,
            Trigger = "Manual",
            TriggeredByUserId = MyUserId,
            TriggeredByName = MyUserName,
            Status = "Running",
            StartedAt = DateTime.Now,
            CreatedAt = DateTime.Now
        };

        try { await _runner.LogHistoryAsync(logRow, CancellationToken.None); }
        catch (Exception ex)
        {
            _log.LogError(ex, "ثبت ردیف تاریخچهٔ بک‌آپ دستی ناموفق");
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var result = await _runner.RunAsync(
                plan, moduleKey, moduleName, outputPath, compression, verify, CancellationToken.None);

            logRow.Status = "Success";
            logRow.FileName = result.FileName;
            logRow.FilePath = result.FilePath;
            logRow.SizeBytes = result.SizeBytes;
            logRow.Compression = result.Compression;
            logRow.LogicalName = result.LogicalName;
            logRow.SqlVersion = result.SqlVersion;
            logRow.SqlEdition = result.SqlEdition;
            logRow.VerifyPassed = result.VerifyPassed;
            logRow.CompletedAt = DateTime.Now;
            logRow.DurationMs = sw.ElapsedMilliseconds;
            try { logRow.DatabaseName = (await _runner.DetectAsync()).DatabaseName; } catch { }

            await _runner.UpdateHistoryAsync(logRow, CancellationToken.None);

            if (plan != null)
            {
                plan.LastRunAt = DateTime.Now;
                plan.LastRunDate = DateTime.Now.Date;
                plan.LastStatus = "Success";
                plan.LastError = null;
                plan.LastFileMb = result.SizeBytes;
                await _db.SaveChangesAsync();
                try { await _runner.PruneAsync(plan, CancellationToken.None); } catch { }
            }

            return Ok(new BackupOpResultDto
            {
                Ok = true,
                LogId = logRow.Id,
                Message = $"بک‌آپ گرفته شد: {result.FileName} ({FormatSize(result.SizeBytes)})"
            });
        }
        catch (Exception ex)
        {
            logRow.Status = "Failed";
            logRow.ErrorText = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message;
            logRow.CompletedAt = DateTime.Now;
            logRow.DurationMs = sw.ElapsedMilliseconds;
            try { await _runner.UpdateHistoryAsync(logRow, CancellationToken.None); } catch { }

            if (plan != null)
            {
                plan.LastRunAt = DateTime.Now;
                plan.LastStatus = "Failed";
                plan.LastError = logRow.ErrorText;
                try { await _db.SaveChangesAsync(); } catch { }
            }

            _log.LogError(ex, "بک‌آپ دستی ناموفق: {Module}", moduleName);
            return BadRequest(new { message = ex.Message, logId = logRow.Id });
        }
    }

    // ─────────────────────────── تاریخچه ───────────────────────────

    [HttpGet("/api/backup/history")]
    public async Task<ActionResult<BackupHistoryPageDto>> History(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] string? moduleKey = null,
        [FromQuery] string? status = null,
        [FromQuery] string? trigger = null,
        [FromQuery] string? search = null)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 5, 200);

        var q = _db.BackupRunLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(moduleKey) && !moduleKey.Equals("ALL_MODULES", StringComparison.OrdinalIgnoreCase))
            q = q.Where(x => x.ModuleKey == moduleKey);
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
            q = q.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(trigger) && !trigger.Equals("all", StringComparison.OrdinalIgnoreCase))
            q = q.Where(x => x.Trigger == trigger);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(x => x.FileName!.Contains(s) || x.PlanName.Contains(s) || x.ModuleName.Contains(s));
        }

        var total = await q.CountAsync();
        var successCount = await q.CountAsync(x => x.Status == "Success");
        var failedCount = await q.CountAsync(x => x.Status == "Failed");
        var totalBytes = await q.Where(x => x.Status == "Success").SumAsync(x => (long?)x.SizeBytes) ?? 0;

        var items = await q.OrderByDescending(x => x.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new BackupRunLogDto
            {
                Id = x.Id, PlanId = x.PlanId, PlanName = x.PlanName,
                ModuleKey = x.ModuleKey, ModuleName = x.ModuleName,
                Trigger = x.Trigger, TriggeredByName = x.TriggeredByName,
                Status = x.Status, DatabaseName = x.DatabaseName,
                FileName = x.FileName, FilePath = x.FilePath, SizeBytes = x.SizeBytes,
                Compression = x.Compression, DurationMs = x.DurationMs,
                LogicalName = x.LogicalName, SqlVersion = x.SqlVersion, SqlEdition = x.SqlEdition,
                VerifyPassed = x.VerifyPassed, ErrorText = x.ErrorText,
                StartedAt = x.StartedAt, CompletedAt = x.CompletedAt, CreatedAt = x.CreatedAt
            })
            .ToListAsync();

        return Ok(new BackupHistoryPageDto
        {
            Items = items, Total = total, Page = page, PageSize = pageSize,
            SuccessCount = successCount, FailedCount = failedCount, TotalBytes = totalBytes
        });
    }

    // ─────────────────────── مرور پوشه‌های سرور SQL ───────────────────────

    /// <summary>
    /// مرور پوشه‌های روی ماشین SQL Server — برای دکمهٔ «انتخاب مسیر».
    /// path خالی → لیست درایوها. path مشخص → لیست زیرپوشه‌ها.
    /// </summary>
    [HttpGet("/api/backup/browse")]
    public async Task<ActionResult<BackupFolderListDto>> Browse([FromQuery] string? path)
    {
        try
        {
            return Ok(await _runner.BrowseFoldersAsync(path, CancellationToken.None));
        }
        catch (Exception ex)
        {
            // مرور پوشه «الزامی» نیست — UI باید بتواند مسیر را دستی وارد کند
            return Ok(new BackupFolderListDto
            {
                Path = path ?? "",
                Error = ex.Message
            });
        }
    }

    /// <summary>ساخت پوشه روی سرور SQL — از داخل مرورگر مسیر.</summary>
    [HttpPost("/api/backup/mkdir")]
    public async Task<IActionResult> MakeDirectory([FromBody] BackupRunNowDto req)
    {
        var path = req.OutputPath?.Trim();
        if (string.IsNullOrWhiteSpace(path))
            return BadRequest(new { message = "مسیر خالی است." });

        var (ok, message) = await _runner.TestPathAsync(path, CancellationToken.None);
        if (ok) return Ok(new { ok = true, message = "پوشه از قبل وجود دارد." });

        // ساخت پوشه فقط اگر سرویس برنامه مسیر را ببیند (همان ماشین یا share)
        try
        {
            Directory.CreateDirectory(path);
            var (ok2, msg2) = await _runner.TestPathAsync(path, CancellationToken.None);
            return Ok(new { ok = ok2, message = ok2 ? "پوشه ساخته شد." : msg2 });
        }
        catch (Exception ex)
        {
            return Ok(new
            {
                ok = false,
                message = "ساخت پوشه از سمت برنامه ممکن نشد: " + ex.Message +
                          " — پوشه را دستی روی سرور SQL بسازید."
            });
        }
    }

    // ─────────────────────────── اعتبارسنجی مسیر ───────────────────────────

    [HttpPost("/api/backup/test-path")]
    public async Task<IActionResult> TestPath([FromBody] BackupRunNowDto req)
    {
        var path = req.OutputPath?.Trim() ?? "";
        var (ok, message) = await _runner.TestPathAsync(path, CancellationToken.None);
        return Ok(new { ok, message });
    }

    // ─────────────────────────── کمکی ───────────────────────────

    private static string? ValidatePlan(BackupPlanDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            return "نام برنامه لازم است.";
        if (ModuleCatalog.Find(dto.ModuleKey) == null)
            return "ماژول انتخاب‌شده معتبر نیست.";
        if (string.IsNullOrWhiteSpace(dto.OutputPath))
            return "مسیر خروجی لازم است.";
        if (!TimeSpan.TryParse(dto.RunTime, out var ts) || ts < TimeSpan.Zero || ts >= TimeSpan.FromDays(1))
            return "ساعت اجرا معتبر نیست (نمونهٔ درست: 02:30).";
        var freq = (dto.Frequency ?? "").ToUpperInvariant();
        if (freq is not ("DAILY" or "WEEKLY" or "MONTHLY"))
            return "بازهٔ زمانی باید Daily، Weekly یا Monthly باشد.";
        if (freq == "WEEKLY" && (dto.WeekDay < 0 || dto.WeekDay > 6))
            return "روز هفته باید بین ۰ (شنبه) و ۶ (جمعه) باشد.";
        if (freq == "MONTHLY" && (dto.MonthDay < 1 || dto.MonthDay > 28))
            return "روز ماه باید بین ۱ و ۲۸ باشد (برای معتبر ماندن در همهٔ ماه‌ها).";
        if (dto.KeepCount < 1 || dto.KeepCount > 500)
            return "تعداد نسخهٔ نگه‌داری باید بین ۱ و ۵۰۰ باشد.";
        return null;
    }

    private static void Apply(BackupPlanDto dto, BackupPlan plan)
    {
        var mod = ModuleCatalog.Find(dto.ModuleKey)!;
        plan.Name = dto.Name.Trim();
        plan.ModuleKey = mod.Key;
        plan.ModuleName = mod.Name;
        plan.IsEnabled = dto.IsEnabled;
        plan.Frequency = (dto.Frequency ?? "Daily").ToUpperInvariant() switch
        {
            "WEEKLY" => "Weekly",
            "MONTHLY" => "Monthly",
            _ => "Daily"
        };
        plan.RunTime = TimeSpan.TryParse(dto.RunTime, out var ts)
            ? $"{ts.Hours:00}:{ts.Minutes:00}" : "02:00";
        plan.WeekDay = Math.Clamp(dto.WeekDay, 0, 6);
        plan.MonthDay = Math.Clamp(dto.MonthDay, 1, 28);
        plan.OutputPath = dto.OutputPath.Trim();
        plan.CompressionMode = (dto.CompressionMode ?? "Server").Equals("Zip", StringComparison.OrdinalIgnoreCase)
            ? "Zip" : "Server";
        plan.KeepCount = Math.Clamp(dto.KeepCount, 1, 500);
        plan.VerifyAfter = dto.VerifyAfter;
    }

    private static BackupPlanDto ToDto(BackupPlan p) => new()
    {
        Id = p.Id, Name = p.Name, ModuleKey = p.ModuleKey, ModuleName = p.ModuleName,
        IsEnabled = p.IsEnabled, Frequency = p.Frequency, RunTime = p.RunTime,
        WeekDay = p.WeekDay, MonthDay = p.MonthDay, OutputPath = p.OutputPath,
        CompressionMode = p.CompressionMode, KeepCount = p.KeepCount, VerifyAfter = p.VerifyAfter,
        LastRunAt = p.LastRunAt, NextRunAt = p.NextRunAt,
        LastStatus = p.LastStatus, LastError = p.LastError, LastFileMb = p.LastFileMb,
        CreatedAt = p.CreatedAt, UpdatedAt = p.UpdatedAt
    };

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / 1024.0 / 1024 / 1024:N2} GB",
        >= 1L << 20 => $"{bytes / 1024.0 / 1024:N1} MB",
        >= 1L << 10 => $"{bytes / 1024.0:N0} KB",
        _ => $"{bytes} B"
    };
}
