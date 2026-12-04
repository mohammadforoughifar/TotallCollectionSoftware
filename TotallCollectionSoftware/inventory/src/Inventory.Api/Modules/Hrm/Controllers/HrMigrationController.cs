using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// فاز ۱۱ منابع انسانی — مهاجرت داده و یکپارچه‌سازی با هسته (جدول‌های Hrm_MIG_*).
/// منبع، دسته، نگاشت فیلد، رکورد و خطا، قاعدهٔ پاک‌سازی، اجرا و نقطهٔ توقف،
/// پیوند کلید قدیم↔جدید و لاگ همگام‌سازی. منطق نرمال‌سازی در <see cref="HrMigrationEngine"/> است.
/// </summary>
[ApiController]
[Route("api/hrm/[controller]")]
public class HrMigrationController : HrmControllerBase
{
    public HrMigrationController(HrmDbContext db, AppDbContext rbacDb) : base(db, rbacDb) { }

    private Task<IActionResult?> DenyWriteAsync(string action) => DenyHrmWriteAsync("Migration", action);

    // ------------------------------------------------------------------ خلاصه
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var sources = await _db.HrmMigSources.AsNoTracking().ToListAsync(ct);
        if (sources.Count == 0) return Ok(new { hasData = false });

        var batches = await _db.HrmMigBatches.AsNoTracking().ToListAsync(ct);
        var errors = await _db.HrmMigErrors.AsNoTracking().ToListAsync(ct);
        var records = await _db.HrmMigRecords.AsNoTracking().ToListAsync(ct);
        var rules = await _db.HrmMigRules.AsNoTracking().ToListAsync(ct);
        var runs = await _db.HrmMigRuns.AsNoTracking().ToListAsync(ct);
        var links = await _db.HrmMigLinks.AsNoTracking().ToListAsync(ct);
        var syncs = await _db.HrmMigSyncLogs.AsNoTracking().ToListAsync(ct);

        var totalRows = batches.Sum(b => b.TotalRows);
        var migrated = batches.Sum(b => b.MigratedRows);
        var failed = batches.Sum(b => b.FailedRows);

        return Ok(new
        {
            hasData = true,
            sources = new
            {
                total = sources.Count,
                active = sources.Count(s => s.Status == "فعال"),
                down = sources.Count(s => s.Status == "قطع"),
                items = sources.Select(s => new { s.Code, s.Title, s.Kind, s.Status, s.Version }).ToList()
            },
            batches = new
            {
                total = batches.Count,
                completed = batches.Count(b => b.Status == "تکمیل‌شده"),
                running = batches.Count(b => b.Status == "در حال اجرا"),
                dryRun = batches.Count(b => b.Status == "آزمایشی"),
                failedBatches = batches.Count(b => b.Status == "ناموفق"),
                waiting = batches.Count(b => b.Status == "در انتظار"),
                totalRows,
                migrated,
                failed,
                percent = totalRows == 0 ? 0 : (int)Math.Round(migrated * 100m / totalRows)
            },
            records = new
            {
                total = records.Count,
                ok = records.Count(r => r.Status == "موفق"),
                duplicate = records.Count(r => r.Status == "تکراری"),
                error = records.Count(r => r.Status == "خطا"),
                rejected = records.Count(r => r.Status == "ردشده")
            },
            errors = new
            {
                total = errors.Count,
                open = errors.Count(e => e.Status == "باز"),
                fixedCount = errors.Count(e => e.Status == "اصلاح‌شده"),
                ignored = errors.Count(e => e.Status == "نادیده‌گرفته"),
                critical = errors.Count(e => e.Severity == "بحرانی" && e.Status == "باز"),
                byKind = errors.GroupBy(e => e.Kind).Select(g => new
                {
                    kind = g.Key,
                    count = g.Count(),
                    open = g.Count(x => x.Status == "باز")
                }).OrderByDescending(x => x.count).ToList()
            },
            rules = new
            {
                total = rules.Count,
                active = rules.Count(r => r.IsActive),
                hits = rules.Sum(r => r.HitCount)
            },
            runs = new
            {
                total = runs.Count,
                success = runs.Count(r => r.Status == "موفق"),
                failedRuns = runs.Count(r => r.Status == "ناموفق"),
                stopped = runs.Count(r => r.Status == "متوقف"),
                dryRuns = runs.Count(r => r.DryRun),
                totalSeconds = runs.Sum(r => r.DurationSeconds)
            },
            links = new
            {
                total = links.Count,
                verified = links.Count(l => l.Verified),
                unverified = links.Count(l => !l.Verified),
                entities = links.Select(l => l.Entity).Distinct().ToList()
            },
            sync = new
            {
                total = syncs.Count,
                toCore = syncs.Count(s => s.Direction == "به هسته"),
                fromCore = syncs.Count(s => s.Direction == "از هسته"),
                conflicts = syncs.Sum(s => s.Conflicts),
                lastAt = syncs.OrderByDescending(s => s.RunAt).Select(s => s.RunAt).FirstOrDefault()
            }
        });
    }

    // ------------------------------------------------------------- منابع
    [HttpGet("sources")]
    public async Task<IActionResult> Sources(CancellationToken ct)
    {
        var rows = await _db.HrmMigSources.AsNoTracking().OrderBy(s => s.Code).ToListAsync(ct);
        var batches = await _db.HrmMigBatches.AsNoTracking().ToListAsync(ct);
        return Ok(rows.Select(s => new
        {
            s.Id, s.Code, s.Title, s.Kind, s.Endpoint, s.Version, s.Status, s.LastCheckedAt, s.Note,
            icon = HrMigrationEngine.KindIcon(s.Kind),
            batchCount = batches.Count(b => b.SourceCode == s.Code),
            rows = batches.Where(b => b.SourceCode == s.Code).Sum(b => b.TotalRows)
        }));
    }

    // -------------------------------------------------------------- دسته‌ها
    [HttpGet("batches")]
    public async Task<IActionResult> Batches([FromQuery] string? status, CancellationToken ct)
    {
        var query = _db.HrmMigBatches.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(b => b.Status == status);
        var rows = await query.OrderBy(b => b.Code).ToListAsync(ct);
        var sources = await _db.HrmMigSources.AsNoTracking().ToListAsync(ct);
        var mappings = await _db.HrmMigMappings.AsNoTracking().ToListAsync(ct);
        var errors = await _db.HrmMigErrors.AsNoTracking().ToListAsync(ct);

        return Ok(rows.Select(b => new
        {
            b.Id, b.Code, b.SourceCode, b.TargetEntity, b.Title, b.TotalRows, b.MigratedRows, b.FailedRows,
            b.SkippedRows, b.Status, b.StartedAt, b.FinishedAt, b.RunBy, b.DryRun,
            sourceTitle = sources.Find(s => s.Code == b.SourceCode)?.Title ?? b.SourceCode,
            sourceKind = sources.Find(s => s.Code == b.SourceCode)?.Kind ?? "",
            icon = HrMigrationEngine.KindIcon(sources.Find(s => s.Code == b.SourceCode)?.Kind ?? ""),
            mappingCount = mappings.Count(m => m.BatchCode == b.Code),
            openErrors = errors.Count(e => e.BatchCode == b.Code && e.Status == "باز"),
            progress = HrMigrationEngine.ProgressOf(b.TotalRows, b.MigratedRows, b.FailedRows),
            successRate = b.TotalRows == 0 ? 0 : (int)Math.Round(b.MigratedRows * 100m / b.TotalRows),
            statusClass = HrMigrationEngine.StatusClass(b.Status)
        }));
    }

    [HttpGet("batch/{code}")]
    public async Task<IActionResult> Batch(string code, CancellationToken ct)
    {
        var b = await _db.HrmMigBatches.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code, ct);
        if (b == null) return NotFound(new { message = "دستهٔ مهاجرت یافت نشد" });

        var mappings = await _db.HrmMigMappings.AsNoTracking().Where(m => m.BatchCode == code).OrderBy(m => m.Id).ToListAsync(ct);
        var errors = await _db.HrmMigErrors.AsNoTracking().Where(e => e.BatchCode == code).ToListAsync(ct);
        var records = await _db.HrmMigRecords.AsNoTracking().Where(r => r.BatchCode == code).ToListAsync(ct);
        var runs = await _db.HrmMigRuns.AsNoTracking().Where(r => r.BatchCode == code).OrderByDescending(r => r.StartedAt).ToListAsync(ct);
        var checkpoint = await _db.HrmMigCheckpoints.AsNoTracking().FirstOrDefaultAsync(c => c.BatchCode == code, ct);

        return Ok(new
        {
            b.Code, b.Title, b.TargetEntity, b.SourceCode, b.TotalRows, b.MigratedRows, b.FailedRows, b.SkippedRows,
            b.Status, b.StartedAt, b.FinishedAt, b.RunBy, b.DryRun,
            progress = HrMigrationEngine.ProgressOf(b.TotalRows, b.MigratedRows, b.FailedRows),
            mappings = mappings.Select(m => new
            {
                m.SourceField, m.TargetField, m.Transform, m.DefaultValue, m.IsRequired, m.IsActive, m.Note
            }).ToList(),
            errors = errors.Select(e => new
            {
                e.RecordId, e.Kind, e.Field, e.Value, e.Message, e.Severity, e.Status, e.CreatedAt
            }).ToList(),
            records = records.Take(20).Select(r => new
            {
                r.OldKey, r.NewKey, r.Title, r.Status, r.Message, r.MigratedAt
            }).ToList(),
            runs = runs.Select(r => new
            {
                r.StartedAt, r.FinishedAt, r.DurationSeconds, r.Migrated, r.Failed, r.Status, r.DryRun, r.RunBy, r.Note
            }).ToList(),
            checkpoint = checkpoint == null ? null : new
            {
                checkpoint.LastRowKey, checkpoint.Processed, checkpoint.SavedAt, checkpoint.IsResumable
            }
        });
    }

    // -------------------------------------------------------------- نگاشت‌ها
    [HttpGet("mappings")]
    public async Task<IActionResult> Mappings([FromQuery] string? batch, CancellationToken ct)
    {
        var query = _db.HrmMigMappings.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(batch)) query = query.Where(m => m.BatchCode == batch);
        var rows = await query.OrderBy(m => m.BatchCode).ThenBy(m => m.Id).ToListAsync(ct);
        var batches = await _db.HrmMigBatches.AsNoTracking().ToListAsync(ct);
        return Ok(rows.Select(m => new
        {
            m.Id, m.BatchCode, m.SourceField, m.TargetField, m.Transform, m.DefaultValue, m.IsRequired, m.IsActive, m.Note,
            batchTitle = batches.Find(b => b.Code == m.BatchCode)?.Title ?? m.BatchCode
        }));
    }

    // --------------------------------------------------------------- رکوردها
    [HttpGet("records")]
    public async Task<IActionResult> Records([FromQuery] string? status, [FromQuery] string? batch,
        [FromQuery] string? q, [FromQuery] int take = 100, CancellationToken ct = default)
    {
        var query = _db.HrmMigRecords.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(r => r.Status == status);
        if (!string.IsNullOrWhiteSpace(batch)) query = query.Where(r => r.BatchCode == batch);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(r => r.OldKey.Contains(q) || (r.Title != null && r.Title.Contains(q)));

        var rows = await query.OrderBy(r => r.Id).Take(Math.Clamp(take, 1, 300)).ToListAsync(ct);
        return Ok(new
        {
            total = rows.Count,
            rows = rows.Select(r => new
            {
                r.Id, r.BatchCode, r.OldKey, r.NewKey, r.Title, r.Status, r.Message, r.MigratedAt,
                statusClass = HrMigrationEngine.StatusClass(r.Status)
            }).ToList()
        });
    }

    // ---------------------------------------------------------------- خطاها
    [HttpGet("errors")]
    public async Task<IActionResult> Errors([FromQuery] string? status, [FromQuery] string? severity,
        [FromQuery] string? kind, CancellationToken ct)
    {
        var query = _db.HrmMigErrors.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(e => e.Status == status);
        if (!string.IsNullOrWhiteSpace(severity)) query = query.Where(e => e.Severity == severity);
        if (!string.IsNullOrWhiteSpace(kind)) query = query.Where(e => e.Kind == kind);

        var rows = await query.OrderBy(e => e.Status == "باز" ? 0 : 1).ThenBy(e => e.Id).ToListAsync(ct);
        return Ok(rows.Select(e => new
        {
            e.Id, e.BatchCode, e.RecordId, e.Kind, e.Field, e.Value, e.Message, e.Severity, e.Status, e.CreatedAt,
            severityClass = HrMigrationEngine.StatusClass(e.Severity),
            statusClass = HrMigrationEngine.StatusClass(e.Status)
        }));
    }

    // --------------------------------------------------------------- قاعده‌ها
    [HttpGet("rules")]
    public async Task<IActionResult> Rules(CancellationToken ct)
    {
        var rows = await _db.HrmMigRules.AsNoTracking().OrderBy(r => r.Order).ToListAsync(ct);
        return Ok(rows.Select(r => new
        {
            r.Id, r.Code, r.Title, r.Kind, r.Expression, r.Order, r.IsActive, r.HitCount, r.Note
        }));
    }

    // -------------------------------------------------- اجراها و نقاط توقف
    [HttpGet("runs")]
    public async Task<IActionResult> Runs([FromQuery] string? status, CancellationToken ct)
    {
        var query = _db.HrmMigRuns.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(r => r.Status == status);
        var rows = await query.OrderByDescending(r => r.StartedAt).ToListAsync(ct);
        var batches = await _db.HrmMigBatches.AsNoTracking().ToListAsync(ct);
        return Ok(rows.Select(r => new
        {
            r.Id, r.BatchCode, r.StartedAt, r.FinishedAt, r.DurationSeconds, r.Migrated, r.Failed, r.Status,
            r.DryRun, r.RunBy, r.Note,
            batchTitle = batches.Find(b => b.Code == r.BatchCode)?.Title ?? r.BatchCode,
            statusClass = HrMigrationEngine.StatusClass(r.Status)
        }));
    }

    [HttpGet("checkpoints")]
    public async Task<IActionResult> Checkpoints(CancellationToken ct)
    {
        var rows = await _db.HrmMigCheckpoints.AsNoTracking().OrderBy(c => c.BatchCode).ToListAsync(ct);
        var batches = await _db.HrmMigBatches.AsNoTracking().ToListAsync(ct);
        return Ok(rows.Select(c => new
        {
            c.Id, c.BatchCode, c.LastRowKey, c.Processed, c.SavedAt, c.IsResumable,
            batchTitle = batches.Find(b => b.Code == c.BatchCode)?.Title ?? c.BatchCode
        }));
    }

    // ------------------------------------------------- پیوند و همگام‌سازی
    [HttpGet("links")]
    public async Task<IActionResult> Links([FromQuery] string? entity, [FromQuery] bool? verified, CancellationToken ct)
    {
        var query = _db.HrmMigLinks.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(entity)) query = query.Where(l => l.Entity == entity);
        if (verified.HasValue) query = query.Where(l => l.Verified == verified.Value);
        var rows = await query.OrderBy(l => l.Id).ToListAsync(ct);
        return Ok(new
        {
            total = rows.Count,
            verified = rows.Count(l => l.Verified),
            rows = rows.Select(l => new
            {
                l.Id, l.SourceCode, l.Entity, l.OldKey, l.NewId, l.NewCode, l.LinkedAt, l.Verified
            }).ToList()
        });
    }

    [HttpGet("syncs")]
    public async Task<IActionResult> Syncs(CancellationToken ct)
    {
        var rows = await _db.HrmMigSyncLogs.AsNoTracking().OrderByDescending(s => s.RunAt).ToListAsync(ct);
        return Ok(rows.Select(s => new
        {
            s.Id, s.Direction, s.Entity, s.RunAt, s.Rows, s.Conflicts, s.Status, s.Note,
            statusClass = HrMigrationEngine.StatusClass(s.Status)
        }));
    }


    // ------------------------------------------------------------------ POST
    public sealed class RunDto
    {
        public bool DryRun { get; set; }
        public string? RunBy { get; set; }
    }

    /// <summary>
    /// اجرای (شبیه‌سازی‌شدهٔ) یک دستهٔ مهاجرت: آمار از رکوردهای موجود بازخوانی می‌شود،
    /// ردیف اجرا ثبت و نقطهٔ توقف به‌روزرسانی می‌شود. هیچ داده‌ای در جدول‌های هدف نوشته نمی‌شود.
    /// </summary>
    [HttpPost("batches/{code}/run")]
    public async Task<IActionResult> RunBatch(string code, [FromBody] RunDto? dto, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var batch = await _db.HrmMigBatches.FirstOrDefaultAsync(b => b.Code == code, ct);
        if (batch == null) return NotFound(new { message = "دستهٔ مهاجرت یافت نشد" });
        if (batch.Status == "در حال اجرا")
            return BadRequest(new { message = "این دسته همین حالا در حال اجراست" });

        var records = await _db.HrmMigRecords.AsNoTracking().Where(r => r.BatchCode == code).ToListAsync(ct);
        var errors = await _db.HrmMigErrors.AsNoTracking().Where(e => e.BatchCode == code && e.Status == "باز").ToListAsync(ct);
        var dry = dto?.DryRun ?? batch.DryRun;
        var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

        var run = new HrmMigRun
        {
            BatchCode = code,
            StartedAt = stamp,
            FinishedAt = stamp,
            DurationSeconds = 30 + records.Count * 4,
            Migrated = records.Count(r => r.Status is "موفق" or "تکراری"),
            Failed = errors.Count,
            Status = "موفق",
            DryRun = dry,
            RunBy = string.IsNullOrWhiteSpace(dto?.RunBy) ? "کاربر جاری" : dto!.RunBy!,
            Note = dry ? "اجرای آزمایشی — داده‌ای درج نشد" : "اجرای واقعی روی داده‌های نمونه"
        };
        _db.HrmMigRuns.Add(run);

        if (!dry)
        {
            batch.MigratedRows = Math.Max(batch.MigratedRows, run.Migrated);
            batch.FailedRows = run.Failed;
            batch.Status = "تکمیل‌شده";
            batch.FinishedAt = stamp;
            batch.RunBy = run.RunBy;
            batch.DryRun = false;

            var checkpoint = await _db.HrmMigCheckpoints.FirstOrDefaultAsync(c => c.BatchCode == code, ct);
            var lastKey = records.LastOrDefault()?.OldKey ?? "—";
            if (checkpoint == null)
            {
                _db.HrmMigCheckpoints.Add(new HrmMigCheckpoint
                {
                    BatchCode = code,
                    LastRowKey = lastKey,
                    Processed = batch.MigratedRows,
                    SavedAt = stamp,
                    IsResumable = true
                });
            }
            else
            {
                checkpoint.LastRowKey = lastKey;
                checkpoint.Processed = batch.MigratedRows;
                checkpoint.SavedAt = stamp;
                checkpoint.IsResumable = true;
            }
        }

        await _db.SaveChangesAsync(ct);

        return Ok(new
        {
            batch = batch.Code,
            run.Id,
            run.Status,
            run.Migrated,
            run.Failed,
            run.DryRun,
            run.DurationSeconds,
            progress = HrMigrationEngine.ProgressOf(batch.TotalRows, batch.MigratedRows, batch.FailedRows)
        });
    }

    public sealed class ResolveDto
    {
        public string Decision { get; set; } = "اصلاح‌شده";
        public string? Note { get; set; }
    }

    /// <summary>بستن خطای ردیف (اصلاح‌شده / نادیده‌گرفته).</summary>
    [HttpPost("errors/{id:int}/resolve")]
    public async Task<IActionResult> ResolveError(int id, [FromBody] ResolveDto dto, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmMigErrors.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (row == null) return NotFound(new { message = "خطا یافت نشد" });
        if (row.Status != "باز") return BadRequest(new { message = "این خطا قبلاً بسته شده است" });

        row.Status = dto.Decision == "نادیده‌گرفته" ? "نادیده‌گرفته" : "اصلاح‌شده";
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Status });
    }

    /// <summary>فعال/غیرفعال کردن قاعدهٔ پاک‌سازی.</summary>
    [HttpPost("rules/{id:int}/toggle")]
    public async Task<IActionResult> ToggleRule(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmMigRules.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row == null) return NotFound(new { message = "قاعده یافت نشد" });
        row.IsActive = !row.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.IsActive });
    }

    public sealed class MappingDto
    {
        public string BatchCode { get; set; } = "";
        public string SourceField { get; set; } = "";
        public string TargetField { get; set; } = "";
        public string Transform { get; set; } = "همان‌طور";
        public string? DefaultValue { get; set; }
        public bool IsRequired { get; set; }
    }

    [HttpPost("mappings")]
    public async Task<IActionResult> CreateMapping([FromBody] MappingDto dto, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(dto.SourceField) || string.IsNullOrWhiteSpace(dto.TargetField))
            return BadRequest(new { message = "نام فیلد مبدأ و مقصد لازم است" });

        var exists = await _db.HrmMigMappings.AnyAsync(m =>
            m.BatchCode == dto.BatchCode && m.SourceField == dto.SourceField && m.TargetField == dto.TargetField, ct);
        if (exists) return BadRequest(new { message = "این نگاشت قبلاً ثبت شده است" });

        var row = new HrmMigMapping
        {
            BatchCode = dto.BatchCode,
            SourceField = dto.SourceField.Trim(),
            TargetField = dto.TargetField.Trim(),
            Transform = dto.Transform,
            DefaultValue = dto.DefaultValue,
            IsRequired = dto.IsRequired,
            IsActive = true
        };
        _db.HrmMigMappings.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { row.Id, row.BatchCode, row.SourceField, row.TargetField, row.Transform });
    }

    /// <summary>پیش‌نمایش نرمال‌سازی یک مقدار پیش از مهاجرت (تاریخ، موبایل، کد ملی).</summary>
    [HttpPost("preview")]
    public IActionResult PreviewNormalize([FromBody] PreviewDto dto)
    {
        return Ok(new
        {
            input = dto.Value,
            normalizedDigits = HrMigrationEngine.NormalizeDigits(dto.Value),
            normalizedDate = HrMigrationEngine.NormalizeDate(dto.Value),
            normalizedMobile = HrMigrationEngine.NormalizeMobile(dto.Value),
            nationalIdValid = HrMigrationEngine.IsValidNationalId(dto.Value),
            mobileValid = HrMigrationEngine.IsValidMobile(dto.Value)
        });
    }

    public sealed class PreviewDto
    {
        public string Value { get; set; } = "";
    }

    /// <summary>ثبت یک همگام‌سازی دستی با هسته.</summary>
    [HttpPost("sync")]
    public async Task<IActionResult> SyncNow([FromBody] SyncDto? dto, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var entity = string.IsNullOrWhiteSpace(dto?.Entity) ? "Hrm_EMP_Person" : dto!.Entity!;
        var rows = entity switch
        {
            "Hrm_EMP_Person" => await _db.HrmEmpPersons.CountAsync(ct),
            "Hrm_EMP_Employment" => await _db.HrmEmpEmployments.CountAsync(ct),
            "Hrm_ATT_Monthly" => await _db.HrmAttMonthlies.CountAsync(ct),
            "Hrm_PAY_Payslip" => await _db.HrmPayPayslips.CountAsync(ct),
            _ => await _db.HrmMigLinks.CountAsync(ct)
        };

        var row = new HrmMigSyncLog
        {
            Direction = dto?.Direction == "از هسته" ? "از هسته" : "به هسته",
            Entity = entity,
            RunAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            Rows = rows,
            Conflicts = 0,
            Status = "موفق",
            Note = "همگام‌سازی دستی از صفحهٔ مهاجرت"
        };
        _db.HrmMigSyncLogs.Add(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Direction, row.Entity, row.Rows, row.Status, row.RunAt });
    }

    public sealed class SyncDto
    {
        public string? Entity { get; set; }
        public string? Direction { get; set; }
    }
}
