using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// فاز ۱۴ — توسعه و جانشین‌پروری (Hrm_SUC_*).
/// زنجیره: مسیر شغلی → استخر استعداد → پست کلیدی → جانشین → ارزیابی شایستگی → برنامهٔ توسعه.
/// همهٔ محاسبات از <see cref="HrSuccessionEngine"/> می‌آید؛ نوشتن پشت مجوز RBAC است.
/// </summary>
[ApiController]
[Route("api/hrm/[controller]")]
public class HrSuccessionController : HrmControllerBase
{
    public HrSuccessionController(HrmDbContext db, AppDbContext rbacDb) : base(db, rbacDb) { }

    private Task<IActionResult?> DenyWriteAsync(string action) => DenyHrmWriteAsync("Succession", action);

    private static readonly string[] TrackFamilies = HrSuccessionEngine.TrackFamilies;
    private static readonly string[] TrackStatuses = HrSuccessionEngine.TrackStatuses;
    private static readonly string[] Educations = HrSuccessionEngine.Educations;
    private static readonly string[] PoolScopes = HrSuccessionEngine.PoolScopes;
    private static readonly string[] PoolStatuses = HrSuccessionEngine.PoolStatuses;
    private static readonly string[] MemberStatuses = HrSuccessionEngine.MemberStatuses;
    private static readonly string[] Criticalities = HrSuccessionEngine.Criticalities;
    private static readonly string[] RiskLevels = HrSuccessionEngine.RiskLevels;
    private static readonly string[] PositionStatuses = HrSuccessionEngine.PositionStatuses;
    private static readonly string[] ReadinessBands = HrSuccessionEngine.Readiness;
    private static readonly string[] SuccessorStatuses = HrSuccessionEngine.SuccessorStatuses;
    private static readonly string[] PlanStatuses = HrSuccessionEngine.PlanStatuses;
    private static readonly string[] ItemKinds = HrSuccessionEngine.ItemKinds;
    private static readonly string[] ItemStatuses = HrSuccessionEngine.ItemStatuses;
    private static readonly string[] ReviewKinds = HrSuccessionEngine.ReviewKinds;
    private static readonly string[] ReviewStatuses = HrSuccessionEngine.ReviewStatuses;

    private static string? Cl(string? v, int max)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var t = v.Trim();
        return t.Length <= max ? t : t[..max];
    }

    private static bool Valid(string? value, string[] allowed) => !string.IsNullOrWhiteSpace(value) && allowed.Contains(value.Trim());

    /// <summary>بازمحاسبهٔ رتبهٔ جانشین‌های یک پست: بیشترین آمادگی، سپس نام.</summary>
    private async Task RankSuccessorsAsync(int keyPositionId, CancellationToken ct)
    {
        var rows = await _db.HrmSucSuccessors.Where(s => s.KeyPositionId == keyPositionId).ToListAsync(ct);
        var ordered = rows.OrderByDescending(s => s.Status == "فعال")
                          .ThenByDescending(s => s.ReadinessPercent)
                          .ThenBy(s => s.Id)
                          .ToList();
        var rank = 0;
        foreach (var r in ordered)
        {
            rank++;
            r.Rank = r.Status == "فعال" ? rank : 0;
        }
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>بازمحاسبهٔ پیشرفت و وضعیت برنامهٔ توسعه از روی اقدام‌ها.</summary>
    private async Task RecalcPlanAsync(int planId, CancellationToken ct)
    {
        var plan = await _db.HrmSucDevPlans.FirstOrDefaultAsync(p => p.Id == planId, ct);
        if (plan == null) return;
        var items = await _db.HrmSucPlanItems.Where(i => i.PlanId == planId).ToListAsync(ct);
        var progress = HrSuccessionEngine.PlanProgress(items.Select(i => (i.Status, i.ProgressPercent)));
        var done = items.Count(i => i.Status == "انجام‌شده");
        plan.ProgressPercent = progress;
        var auto = HrSuccessionEngine.AutoPlanStatus(plan.Status, progress, items.Count, done);
        if (auto != null) plan.Status = auto;
        await _db.SaveChangesAsync(ct);
    }

    // ================================================================== خلاصه
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var tracks = await _db.HrmSucTracks.AsNoTracking().ToListAsync(ct);
        var levels = await _db.HrmSucTrackLevels.AsNoTracking().CountAsync(ct);
        var pools = await _db.HrmSucPools.AsNoTracking().ToListAsync(ct);
        var members = await _db.HrmSucMembers.AsNoTracking().ToListAsync(ct);
        var positions = await _db.HrmSucKeyPositions.AsNoTracking().ToListAsync(ct);
        var successors = await _db.HrmSucSuccessors.AsNoTracking().ToListAsync(ct);
        var assessments = await _db.HrmSucAssessments.AsNoTracking().ToListAsync(ct);
        var plans = await _db.HrmSucDevPlans.AsNoTracking().ToListAsync(ct);
        var items = await _db.HrmSucPlanItems.AsNoTracking().ToListAsync(ct);
        var reviews = await _db.HrmSucReviews.AsNoTracking().ToListAsync(ct);

        var activePositions = positions.Where(p => p.Status == "فعال").ToList();
        var covered = activePositions.Count(p => successors.Any(s => s.KeyPositionId == p.Id && s.Status == "فعال"));
        var readyNow = successors.Count(s => s.Status == "فعال" && s.Readiness == "آمادهٔ انتصاب");
        var activeSuccessors = successors.Count(s => s.Status == "فعال");

        var summary = new
        {
            hasData = tracks.Count > 0,
            tracks = new
            {
                total = tracks.Count,
                active = tracks.Count(t => t.Status == "فعال"),
                levels,
                families = TrackFamilies.Length
            },
            pools = new
            {
                total = pools.Count,
                active = pools.Count(p => p.Status == "فعال"),
                members = members.Count,
                activeMembers = members.Count(m => m.Status == "فعال")
            },
            talent = new
            {
                tierA = members.Count(m => m.Tier == "A"),
                tierB = members.Count(m => m.Tier == "B"),
                tierC = members.Count(m => m.Tier == "C"),
                stars = members.Count(m => m.Box == "ستارهٔ سازمان"),
                avgPerformance = members.Count == 0 ? 0 : Math.Round(members.Average(m => (double)m.Performance), 1),
                avgPotential = members.Count == 0 ? 0 : Math.Round(members.Average(m => (double)m.Potential), 1)
            },
            positions = new
            {
                total = positions.Count,
                active = activePositions.Count,
                critical = positions.Count(p => p.Criticality == "بحرانی"),
                highRisk = positions.Count(p => p.VacancyRisk == "بالا"),
                covered,
                uncovered = activePositions.Count - covered
            },
            successors = new
            {
                total = successors.Count,
                active = activeSuccessors,
                readyNow,
                avgReadiness = activeSuccessors == 0
                    ? 0
                    : (int)Math.Round(successors.Where(s => s.Status == "فعال").Average(s => (double)s.ReadinessPercent)),
                avgPerPosition = activePositions.Count == 0
                    ? 0
                    : Math.Round((double)activeSuccessors / activePositions.Count, 1)
            },
            assessments = new
            {
                total = assessments.Count,
                passed = assessments.Count(a => a.Result == "قبول"),
                needsWork = assessments.Count(a => a.Result == "نیاز به توسعه"),
                failed = assessments.Count(a => a.Result == "رد"),
                avgPercent = assessments.Count == 0 ? 0 : (int)Math.Round(assessments.Average(a => (double)a.Percent))
            },
            development = new
            {
                plans = plans.Count,
                activePlans = plans.Count(p => p.Status == "در جریان"),
                completedPlans = plans.Count(p => p.Status == "تکمیل‌شده"),
                avgProgress = plans.Count == 0 ? 0 : (int)Math.Round(plans.Average(p => (double)p.ProgressPercent)),
                items = items.Count,
                doneItems = items.Count(i => i.Status == "انجام‌شده"),
                investment = items.Where(i => i.Status != "لغوشده").Sum(i => i.Cost)
            },
            reviews = new
            {
                total = reviews.Count,
                held = reviews.Count(r => r.Status == "برگزارشده"),
                planned = reviews.Count(r => r.Status == "برنامه‌ریزی‌شده"),
                decisions = reviews.Sum(r => r.Decisions)
            },
            metrics = new
            {
                coverage = activePositions.Count == 0 ? 0 : (int)Math.Round(covered * 100.0 / activePositions.Count),
                readyNowRate = activeSuccessors == 0 ? 0 : (int)Math.Round(readyNow * 100.0 / activeSuccessors),
                successionDepth = activePositions.Count == 0
                    ? 0
                    : Math.Round((double)activeSuccessors / activePositions.Count, 1),
                planCompletion = items.Count == 0
                    ? 0
                    : (int)Math.Round(items.Count(i => i.Status == "انجام‌شده") * 100.0 / items.Count)
            }
        };
        return Ok(summary);
    }

    /// <summary>ماتریس ۹ جعبه: توزیع اعضای استخر بر اساس عملکرد و پتانسیل.</summary>
    [HttpGet("matrix")]
    public async Task<IActionResult> Matrix(CancellationToken ct)
    {
        var members = await _db.HrmSucMembers.AsNoTracking().Where(m => m.Status == "فعال").ToListAsync(ct);
        var cells = new List<object>();
        for (var potential = 3; potential >= 1; potential--)
        {
            for (var performance = 1; performance <= 3; performance++)
            {
                // رفع باگ «خانه‌های خالی»: قبلاً نمرهٔ ۲/۴/۶ به NineBox داده می‌شد و چون
                // Band() مقدار ۴ را به باند ۳ نگاشت می‌کرد، سه خانه هرگز پر نمی‌شدند.
                // حالا برای هر باند یک نمایندهٔ صحیح (۲، ۳، ۴) فرستاده می‌شود تا با
                // نگاشت واقعی NineBox و اعداد ذخیره‌شده در HrmSucMember.Box هم‌خوان باشد.
                var box = HrSuccessionEngine.NineBox(
                    performance == 1 ? 2 : performance == 2 ? 3 : 4,
                    potential == 1 ? 2 : potential == 2 ? 3 : 4);
                var inCell = members.Where(m => m.Box == box).ToList();
                cells.Add(new
                {
                    box,
                    performance = performance * 2,
                    potential = potential * 2,
                    count = inCell.Count,
                    top = inCell.OrderByDescending(m => m.Performance + m.Potential)
                                .ThenBy(m => m.FullName).Take(3).Select(m => m.FullName).ToList()
                });
            }
        }
        return Ok(new
        {
            total = members.Count,
            cells,
            tiers = new[]
            {
                new { tier = "A", count = members.Count(m => m.Tier == "A"), label = "ستاره‌های سازمان" },
                new { tier = "B", count = members.Count(m => m.Tier == "B"), label = "آمادهٔ رشد" },
                new { tier = "C", count = members.Count(m => m.Tier == "C"), label = "نیازمند توسعه" }
            }
        });
    }

    // ================================================================== مسیر شغلی
    [HttpGet("tracks")]
    public async Task<IActionResult> GetTracks([FromQuery] string? status, CancellationToken ct)
    {
        var q = _db.HrmSucTracks.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(t => t.Status == status);
        var rows = await q.OrderBy(t => t.Family).ThenBy(t => t.Code).ToListAsync(ct);
        var levelCounts = await _db.HrmSucTrackLevels.AsNoTracking()
            .GroupBy(l => l.TrackId).Select(g => new { TrackId = g.Key, Count = g.Count() }).ToListAsync(ct);
        var list = rows.Select(t => new
        {
            t.Id, t.Code, t.Title, t.Family, t.Description, t.OwnerName, t.Status,
            levelCount = levelCounts.FirstOrDefault(x => x.TrackId == t.Id)?.Count ?? 0,
            createdAt = t.CreatedAt.ToString("yyyy/MM/dd")
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record TrackInput(string? Code, string? Title, string? Family, string? Description,
                                    string? OwnerName, string? Status);

    [HttpPost("tracks")]
    public async Task<IActionResult> CreateTrack([FromBody] TrackInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 100);
        if (code == null || title == null)
            return BadRequest(new { message = "کد و عنوان مسیر شغلی الزامی است." });
        if (!Valid(input.Family, TrackFamilies))
            return BadRequest(new { message = "خانوادهٔ شغلی باید «فنی»، «مالی»، «فروش»، «اداری» یا «عمومی» باشد." });
        var status = Cl(input.Status, 20) ?? "فعال";
        if (!Valid(status, TrackStatuses))
            return BadRequest(new { message = "وضعیت مسیر شغلی باید «فعال» یا «غیرفعال» باشد." });
        if (await _db.HrmSucTracks.AnyAsync(t => t.Code == code, ct))
            return Conflict(new { message = "مسیر شغلی‌ای با این کد ثبت شده است." });
        var row = new HrmSucTrack
        {
            Code = code, Title = title, Family = input.Family!.Trim(),
            Description = Cl(input.Description, 200), OwnerName = Cl(input.OwnerName, 80),
            Status = status, CreatedAt = DateTime.Now
        };
        _db.HrmSucTracks.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "مسیر شغلی ثبت شد." });
    }

    [HttpPut("tracks/{id:int}")]
    public async Task<IActionResult> UpdateTrack(int id, [FromBody] TrackInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmSucTracks.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (row == null) return NotFound(new { message = "مسیر شغلی یافت نشد." });
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 100);
        if (code == null || title == null)
            return BadRequest(new { message = "کد و عنوان مسیر شغلی الزامی است." });
        if (!Valid(input.Family, TrackFamilies))
            return BadRequest(new { message = "خانوادهٔ شغلی باید «فنی»، «مالی»، «فروش»، «اداری» یا «عمومی» باشد." });
        if (await _db.HrmSucTracks.AnyAsync(t => t.Code == code && t.Id != id, ct))
            return Conflict(new { message = "مسیر شغلی دیگری با این کد وجود دارد." });
        row.Code = code; row.Title = title; row.Family = input.Family!.Trim();
        row.Description = Cl(input.Description, 200); row.OwnerName = Cl(input.OwnerName, 80);
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, TrackStatuses))
                return BadRequest(new { message = "وضعیت مسیر شغلی باید «فعال» یا «غیرفعال» باشد." });
            row.Status = input.Status.Trim();
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "مسیر شغلی ذخیره شد.", id });
    }

    [HttpDelete("tracks/{id:int}")]
    public async Task<IActionResult> DeleteTrack(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmSucTracks.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (row == null) return NotFound(new { message = "مسیر شغلی یافت نشد." });
        var levels = await _db.HrmSucTrackLevels.CountAsync(l => l.TrackId == id, ct);
        if (levels > 0)
            return Conflict(new { message = $"این مسیر شغلی {levels} سطح دارد؛ ابتدا سطوح را حذف کنید." });
        _db.HrmSucTracks.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "مسیر شغلی حذف شد." });
    }

    // ================================================================== سطوح مسیر
    [HttpGet("tracks/{trackId:int}/levels")]
    public async Task<IActionResult> GetLevels(int trackId, CancellationToken ct)
    {
        if (!await _db.HrmSucTracks.AnyAsync(t => t.Id == trackId, ct))
            return NotFound(new { message = "مسیر شغلی یافت نشد." });
        var rows = await _db.HrmSucTrackLevels.AsNoTracking().Where(l => l.TrackId == trackId)
            .OrderBy(l => l.LevelNo).ToListAsync(ct);
        return Ok(new { count = rows.Count, rows });
    }

    public sealed record LevelInput(int? TrackId, int? LevelNo, string? Title, int? MinYears,
                                    string? RequiredEducation, string? RequiredSkills, string? Note);

    [HttpPost("levels")]
    public async Task<IActionResult> CreateLevel([FromBody] LevelInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.TrackId is not > 0) return BadRequest(new { message = "انتخاب مسیر شغلی الزامی است." });
        if (!await _db.HrmSucTracks.AnyAsync(t => t.Id == input.TrackId, ct))
            return NotFound(new { message = "مسیر شغلی یافت نشد." });
        var title = Cl(input.Title, 100);
        if (title == null) return BadRequest(new { message = "عنوان سطح الزامی است." });
        if (input.LevelNo is not (>= 1 and <= 20))
            return BadRequest(new { message = "شمارهٔ سطح باید بین ۱ تا ۲۰ باشد." });
        if (!Valid(input.RequiredEducation, Educations))
            return BadRequest(new { message = "مدرک لازم باید «دیپلم»، «کاردانی»، «کارشناسی»، «کارشناسی ارشد» یا «دکتری» باشد." });
        if (input.MinYears is < 0 or > 40)
            return BadRequest(new { message = "حداقل سابقه باید بین ۰ تا ۴۰ سال باشد." });
        if (await _db.HrmSucTrackLevels.AnyAsync(l => l.TrackId == input.TrackId && l.LevelNo == input.LevelNo, ct))
            return Conflict(new { message = "این شمارهٔ سطح در همین مسیر قبلاً ثبت شده است." });
        var row = new HrmSucTrackLevel
        {
            TrackId = input.TrackId!.Value, LevelNo = input.LevelNo!.Value, Title = title,
            MinYears = input.MinYears ?? 0, RequiredEducation = input.RequiredEducation!.Trim(),
            RequiredSkills = Cl(input.RequiredSkills, 200), Note = Cl(input.Note, 200)
        };
        _db.HrmSucTrackLevels.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "سطح مسیر شغلی ثبت شد." });
    }

    [HttpPut("levels/{id:int}")]
    public async Task<IActionResult> UpdateLevel(int id, [FromBody] LevelInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmSucTrackLevels.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (row == null) return NotFound(new { message = "سطح مسیر شغلی یافت نشد." });
        var title = Cl(input.Title, 100);
        if (title == null) return BadRequest(new { message = "عنوان سطح الزامی است." });
        if (!Valid(input.RequiredEducation, Educations))
            return BadRequest(new { message = "مدرک لازم باید «دیپلم»، «کاردانی»، «کارشناسی»، «کارشناسی ارشد» یا «دکتری» باشد." });
        if (input.MinYears is < 0 or > 40)
            return BadRequest(new { message = "حداقل سابقه باید بین ۰ تا ۴۰ سال باشد." });
        var levelNo = input.LevelNo ?? row.LevelNo;
        if (levelNo is < 1 or > 20)
            return BadRequest(new { message = "شمارهٔ سطح باید بین ۱ تا ۲۰ باشد." });
        if (await _db.HrmSucTrackLevels.AnyAsync(l => l.TrackId == row.TrackId && l.LevelNo == levelNo && l.Id != id, ct))
            return Conflict(new { message = "این شمارهٔ سطح در همین مسیر قبلاً ثبت شده است." });
        row.LevelNo = levelNo; row.Title = title; row.MinYears = input.MinYears ?? row.MinYears;
        row.RequiredEducation = input.RequiredEducation!.Trim();
        row.RequiredSkills = Cl(input.RequiredSkills, 200); row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "سطح مسیر شغلی ذخیره شد.", id });
    }

    [HttpDelete("levels/{id:int}")]
    public async Task<IActionResult> DeleteLevel(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmSucTrackLevels.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (row == null) return NotFound(new { message = "سطح مسیر شغلی یافت نشد." });
        _db.HrmSucTrackLevels.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "سطح مسیر شغلی حذف شد." });
    }

    // ================================================================== استخر استعداد
    [HttpGet("pools")]
    public async Task<IActionResult> GetPools([FromQuery] string? status, CancellationToken ct)
    {
        var q = _db.HrmSucPools.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(p => p.Status == status);
        var rows = await q.OrderByDescending(p => p.TargetYear).ThenBy(p => p.Code).ToListAsync(ct);
        var members = await _db.HrmSucMembers.AsNoTracking()
            .Select(m => new { m.PoolId, m.Tier, m.Status }).ToListAsync(ct);
        var list = rows.Select(p => new
        {
            p.Id, p.Code, p.Title, p.Scope, p.OwnerName, p.TargetYear, p.Status, p.Note,
            memberCount = members.Count(m => m.PoolId == p.Id),
            tierA = members.Count(m => m.PoolId == p.Id && m.Tier == "A"),
            activeMembers = members.Count(m => m.PoolId == p.Id && m.Status == "فعال")
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record PoolInput(string? Code, string? Title, string? Scope, string? OwnerName,
                                   string? TargetYear, string? Status, string? Note);

    [HttpPost("pools")]
    public async Task<IActionResult> CreatePool([FromBody] PoolInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 80);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان استخر استعداد الزامی است." });
        if (!Valid(input.Scope, PoolScopes))
            return BadRequest(new { message = "دامنهٔ استخر باید «سازمانی»، «واحد» یا «گروه» باشد." });
        var status = Cl(input.Status, 20) ?? "فعال";
        if (!Valid(status, PoolStatuses))
            return BadRequest(new { message = "وضعیت استخر باید «فعال» یا «بسته» باشد." });
        var year = Cl(input.TargetYear, 4) ?? "1405";
        if (!int.TryParse(year, out var y) || y is < 1400 or > 1420)
            return BadRequest(new { message = "سال هدف باید عددی چهاررقمی بین ۱۴۰۰ و ۱۴۲۰ باشد." });
        if (await _db.HrmSucPools.AnyAsync(p => p.Code == code, ct))
            return Conflict(new { message = "استخری با این کد ثبت شده است." });
        var row = new HrmSucPool
        {
            Code = code, Title = title, Scope = input.Scope!.Trim(), OwnerName = Cl(input.OwnerName, 80),
            TargetYear = year, Status = status, Note = Cl(input.Note, 200)
        };
        _db.HrmSucPools.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "استخر استعداد ثبت شد." });
    }

    [HttpPut("pools/{id:int}")]
    public async Task<IActionResult> UpdatePool(int id, [FromBody] PoolInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmSucPools.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (row == null) return NotFound(new { message = "استخر استعداد یافت نشد." });
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 80);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان استخر استعداد الزامی است." });
        if (!Valid(input.Scope, PoolScopes))
            return BadRequest(new { message = "دامنهٔ استخر باید «سازمانی»، «واحد» یا «گروه» باشد." });
        if (await _db.HrmSucPools.AnyAsync(p => p.Code == code && p.Id != id, ct))
            return Conflict(new { message = "استخر دیگری با این کد وجود دارد." });
        row.Code = code; row.Title = title; row.Scope = input.Scope!.Trim();
        row.OwnerName = Cl(input.OwnerName, 80); row.Note = Cl(input.Note, 200);
        var year = Cl(input.TargetYear, 4);
        if (year != null)
        {
            if (!int.TryParse(year, out var y) || y is < 1400 or > 1420)
                return BadRequest(new { message = "سال هدف باید عددی چهاررقمی بین ۱۴۰۰ و ۱۴۲۰ باشد." });
            row.TargetYear = year;
        }
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, PoolStatuses))
                return BadRequest(new { message = "وضعیت استخر باید «فعال» یا «بسته» باشد." });
            row.Status = input.Status.Trim();
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "استخر استعداد ذخیره شد.", id });
    }

    [HttpDelete("pools/{id:int}")]
    public async Task<IActionResult> DeletePool(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmSucPools.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (row == null) return NotFound(new { message = "استخر استعداد یافت نشد." });
        var members = await _db.HrmSucMembers.CountAsync(m => m.PoolId == id, ct);
        if (members > 0)
            return Conflict(new { message = $"این استخر {members} عضو دارد؛ حذف مجاز نیست." });
        _db.HrmSucPools.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "استخر استعداد حذف شد." });
    }

    // ================================================================== اعضای استخر
    [HttpGet("members")]
    public async Task<IActionResult> GetMembers([FromQuery] int? poolId, [FromQuery] string? tier,
                                               [FromQuery] string? q, CancellationToken ct)
    {
        var query = _db.HrmSucMembers.AsNoTracking();
        if (poolId is > 0) query = query.Where(m => m.PoolId == poolId);
        if (!string.IsNullOrWhiteSpace(tier)) query = query.Where(m => m.Tier == tier);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(m => m.FullName.Contains(term) ||
                                     (m.PositionTitle != null && m.PositionTitle.Contains(term)));
        }
        var rows = await query.OrderBy(m => m.FullName).Take(500).ToListAsync(ct);
        var poolTitles = await _db.HrmSucPools.AsNoTracking().Select(p => new { p.Id, p.Title }).ToListAsync(ct);
        var orgUnits = await _db.HrmBaseOrgUnits.AsNoTracking().Select(u => new { u.Id, Title = u.Name }).ToListAsync(ct);
        var successorCounts = await _db.HrmSucSuccessors.AsNoTracking()
            .GroupBy(s => s.MemberId).Select(g => new { MemberId = g.Key, Count = g.Count() }).ToListAsync(ct);
        var planCounts = await _db.HrmSucDevPlans.AsNoTracking()
            .GroupBy(p => p.MemberId).Select(g => new { MemberId = g.Key, Count = g.Count() }).ToListAsync(ct);
        var list = rows.Select(m => new
        {
            m.Id, m.PoolId, poolTitle = poolTitles.FirstOrDefault(p => p.Id == m.PoolId)?.Title,
            m.PersonId, m.FullName, m.PositionTitle, m.OrgUnitId,
            orgUnitTitle = orgUnits.FirstOrDefault(u => u.Id == m.OrgUnitId)?.Title,
            m.Performance, m.Potential, m.Box, m.Tier, m.JoinedDate, m.Status, m.Note,
            successorCount = successorCounts.FirstOrDefault(x => x.MemberId == m.Id)?.Count ?? 0,
            planCount = planCounts.FirstOrDefault(x => x.MemberId == m.Id)?.Count ?? 0
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record MemberInput(int? PoolId, int? PersonId, string? FullName, string? PositionTitle,
                                     int? OrgUnitId, int? Performance, int? Potential, string? JoinedDate,
                                     string? Status, string? Note);

    [HttpPost("members")]
    public async Task<IActionResult> CreateMember([FromBody] MemberInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.PoolId is not > 0) return BadRequest(new { message = "انتخاب استخر استعداد الزامی است." });
        var pool = await _db.HrmSucPools.FirstOrDefaultAsync(p => p.Id == input.PoolId, ct);
        if (pool == null) return NotFound(new { message = "استخر استعداد یافت نشد." });
        if (pool.Status == "بسته") return Conflict(new { message = "این استخر بسته شده است؛ ثبت عضو جدید مجاز نیست." });
        var name = Cl(input.FullName, 120);
        if (name == null) return BadRequest(new { message = "نام و نام خانوادگی عضو الزامی است." });
        if (input.Performance is not (>= 1 and <= 5))
            return BadRequest(new { message = "نمرهٔ عملکرد باید بین ۱ تا ۵ باشد." });
        if (input.Potential is not (>= 1 and <= 5))
            return BadRequest(new { message = "نمرهٔ پتانسیل باید بین ۱ تا ۵ باشد." });
        if (!HrSuccessionEngine.IsJalali(input.JoinedDate))
            return BadRequest(new { message = "تاریخ ورود به استخر باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        var status = Cl(input.Status, 20) ?? "فعال";
        if (!Valid(status, MemberStatuses))
            return BadRequest(new { message = "وضعیت عضو باید «فعال» یا «خارج‌شده» باشد." });
        if (await _db.HrmSucMembers.AnyAsync(m => m.PoolId == input.PoolId && m.FullName == name, ct))
            return Conflict(new { message = "این فرد قبلاً در همین استخر ثبت شده است." });
        var perf = input.Performance!.Value; var pot = input.Potential!.Value;
        var row = new HrmSucMember
        {
            PoolId = input.PoolId!.Value, PersonId = input.PersonId, FullName = name,
            PositionTitle = Cl(input.PositionTitle, 80), OrgUnitId = input.OrgUnitId,
            Performance = perf, Potential = pot,
            Box = HrSuccessionEngine.NineBox(perf, pot), Tier = HrSuccessionEngine.Tier(perf, pot),
            JoinedDate = input.JoinedDate!.Trim(), Status = status, Note = Cl(input.Note, 200)
        };
        _db.HrmSucMembers.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "عضو استخر استعداد ثبت شد.", row.Box, row.Tier });
    }

    [HttpPut("members/{id:int}")]
    public async Task<IActionResult> UpdateMember(int id, [FromBody] MemberInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmSucMembers.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (row == null) return NotFound(new { message = "عضو استخر یافت نشد." });
        var name = Cl(input.FullName, 120);
        if (name == null) return BadRequest(new { message = "نام و نام خانوادگی عضو الزامی است." });
        if (input.Performance is not (>= 1 and <= 5))
            return BadRequest(new { message = "نمرهٔ عملکرد باید بین ۱ تا ۵ باشد." });
        if (input.Potential is not (>= 1 and <= 5))
            return BadRequest(new { message = "نمرهٔ پتانسیل باید بین ۱ تا ۵ باشد." });
        if (await _db.HrmSucMembers.AnyAsync(m => m.PoolId == row.PoolId && m.FullName == name && m.Id != id, ct))
            return Conflict(new { message = "فرد دیگری با همین نام در این استخر ثبت شده است." });
        var perf = input.Performance!.Value; var pot = input.Potential!.Value;
        row.FullName = name; row.PersonId = input.PersonId;
        row.PositionTitle = Cl(input.PositionTitle, 80); row.OrgUnitId = input.OrgUnitId;
        row.Performance = perf; row.Potential = pot;
        row.Box = HrSuccessionEngine.NineBox(perf, pot); row.Tier = HrSuccessionEngine.Tier(perf, pot);
        if (HrSuccessionEngine.IsJalali(input.JoinedDate)) row.JoinedDate = input.JoinedDate!.Trim();
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, MemberStatuses))
                return BadRequest(new { message = "وضعیت عضو باید «فعال» یا «خارج‌شده» باشد." });
            row.Status = input.Status.Trim();
        }
        row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "عضو استخر ذخیره شد.", id, row.Box, row.Tier });
    }

    [HttpDelete("members/{id:int}")]
    public async Task<IActionResult> DeleteMember(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmSucMembers.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (row == null) return NotFound(new { message = "عضو استخر یافت نشد." });
        var successors = await _db.HrmSucSuccessors.CountAsync(s => s.MemberId == id, ct);
        if (successors > 0)
            return Conflict(new { message = $"این عضو {successors} رکورد جانشینی دارد؛ حذف مجاز نیست." });
        var plans = await _db.HrmSucDevPlans.CountAsync(p => p.MemberId == id, ct);
        if (plans > 0)
            return Conflict(new { message = $"این عضو {plans} برنامهٔ توسعه دارد؛ ابتدا برنامه‌ها را حذف کنید." });
        var assessments = await _db.HrmSucAssessments.CountAsync(a => a.MemberId == id, ct);
        if (assessments > 0)
            return Conflict(new { message = $"برای این عضو {assessments} ارزیابی شایستگی ثبت شده است." });
        _db.HrmSucMembers.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "عضو استخر حذف شد." });
    }

    // ================================================================== پست کلیدی
    [HttpGet("positions")]
    public async Task<IActionResult> GetPositions([FromQuery] string? status, [FromQuery] string? criticality,
                                                 CancellationToken ct)
    {
        var q = _db.HrmSucKeyPositions.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(p => p.Status == status);
        if (!string.IsNullOrWhiteSpace(criticality)) q = q.Where(p => p.Criticality == criticality);
        var rows = await q.OrderByDescending(p => p.ImpactScore).ThenBy(p => p.Code).ToListAsync(ct);
        var orgUnits = await _db.HrmBaseOrgUnits.AsNoTracking().Select(u => new { u.Id, Title = u.Name }).ToListAsync(ct);
        var successors = await _db.HrmSucSuccessors.AsNoTracking()
            .Select(s => new { s.KeyPositionId, s.Status, s.Readiness }).ToListAsync(ct);
        var list = rows.Select(p =>
        {
            var mine = successors.Where(s => s.KeyPositionId == p.Id && s.Status == "فعال").ToList();
            return new
            {
                p.Id, p.Code, p.Title, p.OrgUnitId,
                orgUnitTitle = orgUnits.FirstOrDefault(u => u.Id == p.OrgUnitId)?.Title,
                p.IncumbentName, p.Criticality, p.VacancyRisk,
                riskBadge = HrSuccessionEngine.RiskBadge(p.Criticality, p.VacancyRisk),
                p.ImpactScore, p.Status, p.Note,
                successorCount = mine.Count,
                readyNow = mine.Count(s => s.Readiness == "آمادهٔ انتصاب"),
                hasCoverage = mine.Count > 0
            };
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record PositionInput(string? Code, string? Title, int? OrgUnitId, string? IncumbentName,
                                       string? Criticality, string? VacancyRisk, int? ImpactScore,
                                       string? Status, string? Note);

    [HttpPost("positions")]
    public async Task<IActionResult> CreatePosition([FromBody] PositionInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 100);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان پست کلیدی الزامی است." });
        if (!Valid(input.Criticality, Criticalities))
            return BadRequest(new { message = "درجهٔ حیاتی باید «بحرانی»، «مهم» یا «عادی» باشد." });
        if (!Valid(input.VacancyRisk, RiskLevels))
            return BadRequest(new { message = "ریسک خالی‌ماندن باید «بالا»، «متوسط» یا «کم» باشد." });
        if (input.ImpactScore is not (>= 1 and <= 100))
            return BadRequest(new { message = "امتیاز اثرگذاری باید بین ۱ تا ۱۰۰ باشد." });
        var status = Cl(input.Status, 20) ?? "فعال";
        if (!Valid(status, PositionStatuses))
            return BadRequest(new { message = "وضعیت پست باید «فعال» یا «غیرفعال» باشد." });
        if (await _db.HrmSucKeyPositions.AnyAsync(p => p.Code == code, ct))
            return Conflict(new { message = "پستی با این کد ثبت شده است." });
        var row = new HrmSucKeyPosition
        {
            Code = code, Title = title, OrgUnitId = input.OrgUnitId,
            IncumbentName = Cl(input.IncumbentName, 120), Criticality = input.Criticality!.Trim(),
            VacancyRisk = input.VacancyRisk!.Trim(), ImpactScore = input.ImpactScore!.Value,
            Status = status, Note = Cl(input.Note, 200)
        };
        _db.HrmSucKeyPositions.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "پست کلیدی ثبت شد." });
    }

    [HttpPut("positions/{id:int}")]
    public async Task<IActionResult> UpdatePosition(int id, [FromBody] PositionInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmSucKeyPositions.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (row == null) return NotFound(new { message = "پست کلیدی یافت نشد." });
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 100);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان پست کلیدی الزامی است." });
        if (!Valid(input.Criticality, Criticalities))
            return BadRequest(new { message = "درجهٔ حیاتی باید «بحرانی»، «مهم» یا «عادی» باشد." });
        if (!Valid(input.VacancyRisk, RiskLevels))
            return BadRequest(new { message = "ریسک خالی‌ماندن باید «بالا»، «متوسط» یا «کم» باشد." });
        if (input.ImpactScore is not (>= 1 and <= 100))
            return BadRequest(new { message = "امتیاز اثرگذاری باید بین ۱ تا ۱۰۰ باشد." });
        if (await _db.HrmSucKeyPositions.AnyAsync(p => p.Code == code && p.Id != id, ct))
            return Conflict(new { message = "پست دیگری با این کد وجود دارد." });
        row.Code = code; row.Title = title; row.OrgUnitId = input.OrgUnitId;
        row.IncumbentName = Cl(input.IncumbentName, 120);
        row.Criticality = input.Criticality!.Trim(); row.VacancyRisk = input.VacancyRisk!.Trim();
        row.ImpactScore = input.ImpactScore!.Value; row.Note = Cl(input.Note, 200);
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, PositionStatuses))
                return BadRequest(new { message = "وضعیت پست باید «فعال» یا «غیرفعال» باشد." });
            row.Status = input.Status.Trim();
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "پست کلیدی ذخیره شد.", id });
    }

    [HttpDelete("positions/{id:int}")]
    public async Task<IActionResult> DeletePosition(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmSucKeyPositions.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (row == null) return NotFound(new { message = "پست کلیدی یافت نشد." });
        var successors = await _db.HrmSucSuccessors.CountAsync(s => s.KeyPositionId == id, ct);
        if (successors > 0)
            return Conflict(new { message = $"این پست {successors} جانشین دارد؛ ابتدا جانشین‌ها را حذف کنید." });
        _db.HrmSucKeyPositions.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "پست کلیدی حذف شد." });
    }

    // ================================================================== جانشین‌ها
    [HttpGet("successors")]
    public async Task<IActionResult> GetSuccessors([FromQuery] int? keyPositionId, CancellationToken ct)
    {
        var q = _db.HrmSucSuccessors.AsNoTracking();
        if (keyPositionId is > 0) q = q.Where(s => s.KeyPositionId == keyPositionId);
        var rows = await q.OrderBy(s => s.KeyPositionId).ThenBy(s => s.Rank).ToListAsync(ct);
        var positions = await _db.HrmSucKeyPositions.AsNoTracking()
            .Select(p => new { p.Id, p.Code, p.Title, p.Criticality }).ToListAsync(ct);
        var members = await _db.HrmSucMembers.AsNoTracking()
            .Select(m => new { m.Id, m.FullName, m.Tier, m.Box }).ToListAsync(ct);
        var list = rows.Select(s =>
        {
            var pos = positions.FirstOrDefault(p => p.Id == s.KeyPositionId);
            var mem = members.FirstOrDefault(m => m.Id == s.MemberId);
            return new
            {
                s.Id, s.KeyPositionId, positionCode = pos?.Code, positionTitle = pos?.Title,
                criticality = pos?.Criticality, s.MemberId, memberName = mem?.FullName,
                memberTier = mem?.Tier, memberBox = mem?.Box,
                s.FullName, s.Readiness, s.ReadinessPercent, s.Rank, s.Status, s.Note
            };
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record SuccessorInput(int? KeyPositionId, int? MemberId, string? FullName,
                                        string? Readiness, string? Status, string? Note);

    [HttpPost("successors")]
    public async Task<IActionResult> CreateSuccessor([FromBody] SuccessorInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.KeyPositionId is not > 0) return BadRequest(new { message = "انتخاب پست کلیدی الزامی است." });
        var pos = await _db.HrmSucKeyPositions.FirstOrDefaultAsync(p => p.Id == input.KeyPositionId, ct);
        if (pos == null) return NotFound(new { message = "پست کلیدی یافت نشد." });
        if (pos.Status != "فعال")
            return Conflict(new { message = "برای پست غیرفعال نمی‌توان جانشین ثبت کرد." });
        var name = Cl(input.FullName, 120);
        HrmSucMember? member = null;
        if (input.MemberId is > 0)
        {
            member = await _db.HrmSucMembers.FirstOrDefaultAsync(m => m.Id == input.MemberId, ct);
            if (member == null) return NotFound(new { message = "عضو استخر استعداد یافت نشد." });
            name ??= member.FullName;
        }
        if (name == null) return BadRequest(new { message = "نام جانشین الزامی است." });
        if (!Valid(input.Readiness, ReadinessBands))
            return BadRequest(new { message = "باند آمادگی باید «آمادهٔ انتصاب»، «۶ تا ۱۲ ماه»، «۱ تا ۲ سال» یا «بیش از ۲ سال» باشد." });
        var status = Cl(input.Status, 20) ?? "فعال";
        if (!Valid(status, SuccessorStatuses))
            return BadRequest(new { message = "وضعیت جانشین باید «فعال» یا «خارج‌شده» باشد." });
        if (await _db.HrmSucSuccessors.AnyAsync(s => s.KeyPositionId == input.KeyPositionId && s.FullName == name, ct))
            return Conflict(new { message = "این فرد قبلاً برای همین پست به‌عنوان جانشین ثبت شده است." });
        var row = new HrmSucSuccessor
        {
            KeyPositionId = input.KeyPositionId!.Value, MemberId = member?.Id, FullName = name,
            Readiness = input.Readiness!.Trim(),
            ReadinessPercent = HrSuccessionEngine.ReadinessPercent(input.Readiness),
            Status = status, Note = Cl(input.Note, 200)
        };
        _db.HrmSucSuccessors.Add(row);
        await _db.SaveChangesAsync(ct);
        await RankSuccessorsAsync(row.KeyPositionId, ct);
        var rank = (await _db.HrmSucSuccessors.AsNoTracking().FirstAsync(s => s.Id == row.Id, ct)).Rank;
        return StatusCode(201, new { id = row.Id, message = "جانشین ثبت شد.", rank, readinessPercent = row.ReadinessPercent });
    }

    [HttpPut("successors/{id:int}")]
    public async Task<IActionResult> UpdateSuccessor(int id, [FromBody] SuccessorInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmSucSuccessors.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (row == null) return NotFound(new { message = "جانشین یافت نشد." });
        if (!Valid(input.Readiness, ReadinessBands))
            return BadRequest(new { message = "باند آمادگی باید «آمادهٔ انتصاب»، «۶ تا ۱۲ ماه»، «۱ تا ۲ سال» یا «بیش از ۲ سال» باشد." });
        var name = Cl(input.FullName, 120) ?? row.FullName;
        if (await _db.HrmSucSuccessors.AnyAsync(s => s.KeyPositionId == row.KeyPositionId && s.FullName == name && s.Id != id, ct))
            return Conflict(new { message = "جانشین دیگری با همین نام برای این پست ثبت شده است." });
        row.FullName = name;
        row.Readiness = input.Readiness!.Trim();
        row.ReadinessPercent = HrSuccessionEngine.ReadinessPercent(input.Readiness);
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, SuccessorStatuses))
                return BadRequest(new { message = "وضعیت جانشین باید «فعال» یا «خارج‌شده» باشد." });
            row.Status = input.Status.Trim();
        }
        row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        await RankSuccessorsAsync(row.KeyPositionId, ct);
        return Ok(new { message = "جانشین ذخیره شد.", id, readinessPercent = row.ReadinessPercent });
    }

    [HttpDelete("successors/{id:int}")]
    public async Task<IActionResult> DeleteSuccessor(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmSucSuccessors.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (row == null) return NotFound(new { message = "جانشین یافت نشد." });
        var positionId = row.KeyPositionId;
        _db.HrmSucSuccessors.Remove(row);
        await _db.SaveChangesAsync(ct);
        await RankSuccessorsAsync(positionId, ct);
        return Ok(new { deleted = id, message = "جانشین حذف شد و رتبه‌ها بازمحاسبه شد." });
    }

    // ================================================================== ارزیابی شایستگی
    [HttpGet("assessments")]
    public async Task<IActionResult> GetAssessments([FromQuery] int? memberId, [FromQuery] string? result,
                                                    CancellationToken ct)
    {
        var q = _db.HrmSucAssessments.AsNoTracking();
        if (memberId is > 0) q = q.Where(a => a.MemberId == memberId);
        if (!string.IsNullOrWhiteSpace(result)) q = q.Where(a => a.Result == result);
        var rows = await q.OrderByDescending(a => a.AssessDate).ThenByDescending(a => a.Id).ToListAsync(ct);
        var members = await _db.HrmSucMembers.AsNoTracking()
            .Select(m => new { m.Id, m.FullName, m.Tier, m.PoolId }).ToListAsync(ct);
        var list = rows.Select(a => new
        {
            a.Id, a.MemberId, memberName = members.FirstOrDefault(m => m.Id == a.MemberId)?.FullName,
            memberTier = members.FirstOrDefault(m => m.Id == a.MemberId)?.Tier,
            a.Code, a.AssessDate, a.Competency, a.Score, a.MaxScore, a.PassScore, a.Percent, a.Result,
            a.EvaluatorName, a.Note
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record AssessmentInput(int? MemberId, string? Code, string? AssessDate, string? Competency,
                                         decimal? Score, decimal? MaxScore, decimal? PassScore,
                                         string? EvaluatorName, string? Note);

    [HttpPost("assessments")]
    public async Task<IActionResult> CreateAssessment([FromBody] AssessmentInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.MemberId is not > 0) return BadRequest(new { message = "انتخاب عضو استخر الزامی است." });
        if (!await _db.HrmSucMembers.AnyAsync(m => m.Id == input.MemberId, ct))
            return NotFound(new { message = "عضو استخر یافت نشد." });
        var code = Cl(input.Code, 20);
        if (code == null) return BadRequest(new { message = "کد ارزیابی الزامی است." });
        var competency = Cl(input.Competency, 60);
        if (competency == null) return BadRequest(new { message = "نام شایستگی الزامی است." });
        if (!HrSuccessionEngine.IsJalali(input.AssessDate))
            return BadRequest(new { message = "تاریخ ارزیابی باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        if (input.MaxScore is not > 0)
            return BadRequest(new { message = "سقف نمرهٔ ارزیابی باید بزرگ‌تر از صفر باشد." });
        if (input.Score is < 0 || input.Score > input.MaxScore)
            return BadRequest(new { message = "نمرهٔ ارزیابی باید بین ۰ تا سقف نمره باشد." });
        if (input.PassScore is < 0 || input.PassScore > input.MaxScore)
            return BadRequest(new { message = "حد قبولی نمی‌تواند از سقف نمره بیشتر باشد." });
        if (await _db.HrmSucAssessments.AnyAsync(a => a.Code == code, ct))
            return Conflict(new { message = "ارزیابی‌ای با این کد ثبت شده است." });
        var max = input.MaxScore!.Value; var score = input.Score ?? 0; var pass = input.PassScore ?? max * 0.6m;
        var row = new HrmSucAssessment
        {
            MemberId = input.MemberId!.Value, Code = code, AssessDate = input.AssessDate!.Trim(),
            Competency = competency, Score = score, MaxScore = max, PassScore = pass,
            Percent = HrSuccessionEngine.ScorePercent(score, max),
            Result = HrSuccessionEngine.AssessmentResult(score, pass, max),
            EvaluatorName = Cl(input.EvaluatorName, 80), Note = Cl(input.Note, 200)
        };
        _db.HrmSucAssessments.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "ارزیابی شایستگی ثبت شد.", row.Percent, row.Result });
    }

    [HttpPut("assessments/{id:int}")]
    public async Task<IActionResult> UpdateAssessment(int id, [FromBody] AssessmentInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmSucAssessments.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (row == null) return NotFound(new { message = "ارزیابی یافت نشد." });
        var competency = Cl(input.Competency, 60);
        if (competency == null) return BadRequest(new { message = "نام شایستگی الزامی است." });
        if (!HrSuccessionEngine.IsJalali(input.AssessDate))
            return BadRequest(new { message = "تاریخ ارزیابی باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        if (input.MaxScore is not > 0)
            return BadRequest(new { message = "سقف نمرهٔ ارزیابی باید بزرگ‌تر از صفر باشد." });
        if (input.Score is < 0 || input.Score > input.MaxScore)
            return BadRequest(new { message = "نمرهٔ ارزیابی باید بین ۰ تا سقف نمره باشد." });
        if (input.PassScore is < 0 || input.PassScore > input.MaxScore)
            return BadRequest(new { message = "حد قبولی نمی‌تواند از سقف نمره بیشتر باشد." });
        var code = Cl(input.Code, 20) ?? row.Code;
        if (await _db.HrmSucAssessments.AnyAsync(a => a.Code == code && a.Id != id, ct))
            return Conflict(new { message = "ارزیابی دیگری با این کد وجود دارد." });
        var max = input.MaxScore!.Value; var score = input.Score ?? row.Score; var pass = input.PassScore ?? row.PassScore;
        row.Code = code; row.Competency = competency; row.AssessDate = input.AssessDate!.Trim();
        row.Score = score; row.MaxScore = max; row.PassScore = pass;
        row.Percent = HrSuccessionEngine.ScorePercent(score, max);
        row.Result = HrSuccessionEngine.AssessmentResult(score, pass, max);
        row.EvaluatorName = Cl(input.EvaluatorName, 80); row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "ارزیابی ذخیره شد.", id, row.Percent, row.Result });
    }

    [HttpDelete("assessments/{id:int}")]
    public async Task<IActionResult> DeleteAssessment(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmSucAssessments.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (row == null) return NotFound(new { message = "ارزیابی یافت نشد." });
        _db.HrmSucAssessments.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "ارزیابی شایستگی حذف شد." });
    }

    // ================================================================== برنامهٔ توسعه
    [HttpGet("plans")]
    public async Task<IActionResult> GetPlans([FromQuery] int? memberId, [FromQuery] string? status,
                                              CancellationToken ct)
    {
        var q = _db.HrmSucDevPlans.AsNoTracking();
        if (memberId is > 0) q = q.Where(p => p.MemberId == memberId);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(p => p.Status == status);
        var rows = await q.OrderByDescending(p => p.StartDate).ThenBy(p => p.Code).ToListAsync(ct);
        var members = await _db.HrmSucMembers.AsNoTracking()
            .Select(m => new { m.Id, m.FullName, m.Tier }).ToListAsync(ct);
        var items = await _db.HrmSucPlanItems.AsNoTracking()
            .Select(i => new { i.PlanId, i.Status, i.Cost }).ToListAsync(ct);
        var list = rows.Select(p =>
        {
            var mine = items.Where(i => i.PlanId == p.Id).ToList();
            return new
            {
                p.Id, p.MemberId, memberName = members.FirstOrDefault(m => m.Id == p.MemberId)?.FullName,
                memberTier = members.FirstOrDefault(m => m.Id == p.MemberId)?.Tier,
                p.Code, p.Title, p.StartDate, p.EndDate, p.Status, p.ProgressPercent, p.OwnerName, p.Note,
                itemCount = mine.Count,
                doneItems = mine.Count(i => i.Status == "انجام‌شده"),
                cost = mine.Where(i => i.Status != "لغوشده").Sum(i => i.Cost)
            };
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record PlanInput(int? MemberId, string? Code, string? Title, string? StartDate,
                                   string? EndDate, string? Status, string? OwnerName, string? Note);

    [HttpPost("plans")]
    public async Task<IActionResult> CreatePlan([FromBody] PlanInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.MemberId is not > 0) return BadRequest(new { message = "انتخاب عضو استخر الزامی است." });
        if (!await _db.HrmSucMembers.AnyAsync(m => m.Id == input.MemberId, ct))
            return NotFound(new { message = "عضو استخر یافت نشد." });
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 120);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان برنامهٔ توسعه الزامی است." });
        if (!HrSuccessionEngine.IsJalali(input.StartDate) || !HrSuccessionEngine.IsJalali(input.EndDate))
            return BadRequest(new { message = "تاریخ شروع و پایان برنامه باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        if (HrSuccessionEngine.ToKey(input.EndDate) < HrSuccessionEngine.ToKey(input.StartDate))
            return BadRequest(new { message = "تاریخ پایان برنامه نباید پیش از شروع باشد." });
        var status = Cl(input.Status, 20) ?? "پیش‌نویس";
        if (!Valid(status, PlanStatuses))
            return BadRequest(new { message = "وضعیت برنامه باید «پیش‌نویس»، «در جریان»، «تکمیل‌شده» یا «متوقف» باشد." });
        if (await _db.HrmSucDevPlans.AnyAsync(p => p.Code == code, ct))
            return Conflict(new { message = "برنامه‌ای با این کد ثبت شده است." });
        var row = new HrmSucDevPlan
        {
            MemberId = input.MemberId!.Value, Code = code, Title = title,
            StartDate = input.StartDate!.Trim(), EndDate = input.EndDate!.Trim(),
            Status = status, ProgressPercent = 0, OwnerName = Cl(input.OwnerName, 80), Note = Cl(input.Note, 200)
        };
        _db.HrmSucDevPlans.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "برنامهٔ توسعه ثبت شد." });
    }

    [HttpPut("plans/{id:int}")]
    public async Task<IActionResult> UpdatePlan(int id, [FromBody] PlanInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmSucDevPlans.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (row == null) return NotFound(new { message = "برنامهٔ توسعه یافت نشد." });
        var code = Cl(input.Code, 20); var title = Cl(input.Title, 120);
        if (code == null || title == null) return BadRequest(new { message = "کد و عنوان برنامهٔ توسعه الزامی است." });
        if (!HrSuccessionEngine.IsJalali(input.StartDate) || !HrSuccessionEngine.IsJalali(input.EndDate))
            return BadRequest(new { message = "تاریخ شروع و پایان برنامه باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        if (HrSuccessionEngine.ToKey(input.EndDate) < HrSuccessionEngine.ToKey(input.StartDate))
            return BadRequest(new { message = "تاریخ پایان برنامه نباید پیش از شروع باشد." });
        if (await _db.HrmSucDevPlans.AnyAsync(p => p.Code == code && p.Id != id, ct))
            return Conflict(new { message = "برنامهٔ دیگری با این کد وجود دارد." });
        row.Code = code; row.Title = title;
        row.StartDate = input.StartDate!.Trim(); row.EndDate = input.EndDate!.Trim();
        row.OwnerName = Cl(input.OwnerName, 80); row.Note = Cl(input.Note, 200);
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, PlanStatuses))
                return BadRequest(new { message = "وضعیت برنامه باید «پیش‌نویس»، «در جریان»، «تکمیل‌شده» یا «متوقف» باشد." });
            row.Status = input.Status.Trim();
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "برنامهٔ توسعه ذخیره شد.", id });
    }

    [HttpDelete("plans/{id:int}")]
    public async Task<IActionResult> DeletePlan(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmSucDevPlans.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (row == null) return NotFound(new { message = "برنامهٔ توسعه یافت نشد." });
        var items = await _db.HrmSucPlanItems.CountAsync(i => i.PlanId == id, ct);
        if (items > 0)
            return Conflict(new { message = $"این برنامه {items} اقدام توسعه‌ای دارد؛ ابتدا اقدام‌ها را حذف کنید." });
        _db.HrmSucDevPlans.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "برنامهٔ توسعه حذف شد." });
    }

    // ================================================================== اقدام‌های توسعه
    [HttpGet("items")]
    public async Task<IActionResult> GetItems([FromQuery] int? planId, CancellationToken ct)
    {
        var q = _db.HrmSucPlanItems.AsNoTracking();
        if (planId is > 0) q = q.Where(i => i.PlanId == planId);
        var rows = await q.OrderBy(i => i.DueDate).ThenBy(i => i.Id).ToListAsync(ct);
        var plans = await _db.HrmSucDevPlans.AsNoTracking().Select(p => new { p.Id, p.Code, p.Title }).ToListAsync(ct);
        var list = rows.Select(i => new
        {
            i.Id, i.PlanId, planCode = plans.FirstOrDefault(p => p.Id == i.PlanId)?.Code,
            planTitle = plans.FirstOrDefault(p => p.Id == i.PlanId)?.Title,
            i.Title, i.Kind, i.DueDate, i.Status, i.ProgressPercent, i.Cost, i.Note
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record ItemInput(int? PlanId, string? Title, string? Kind, string? DueDate,
                                   string? Status, int? ProgressPercent, decimal? Cost, string? Note);

    [HttpPost("items")]
    public async Task<IActionResult> CreateItem([FromBody] ItemInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.PlanId is not > 0) return BadRequest(new { message = "انتخاب برنامهٔ توسعه الزامی است." });
        var plan = await _db.HrmSucDevPlans.FirstOrDefaultAsync(p => p.Id == input.PlanId, ct);
        if (plan == null) return NotFound(new { message = "برنامهٔ توسعه یافت نشد." });
        if (plan.Status == "متوقف")
            return Conflict(new { message = "برنامهٔ متوقف‌شده قابل تکمیل نیست؛ ابتدا وضعیت برنامه را تغییر دهید." });
        var title = Cl(input.Title, 120);
        if (title == null) return BadRequest(new { message = "عنوان اقدام توسعه‌ای الزامی است." });
        if (!Valid(input.Kind, ItemKinds))
            return BadRequest(new { message = "نوع اقدام باید یکی از «آموزش»، «چرخش شغلی»، «منتورینگ»، «پروژهٔ ویژه»، «مربیگری» یا «خودآموزی» باشد." });
        if (!HrSuccessionEngine.IsJalali(input.DueDate))
            return BadRequest(new { message = "مهلت اقدام باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        var status = Cl(input.Status, 20) ?? "شروع نشده";
        if (!Valid(status, ItemStatuses))
            return BadRequest(new { message = "وضعیت اقدام باید «شروع نشده»، «در جریان»، «انجام‌شده» یا «لغوشده» باشد." });
        if (input.ProgressPercent is < 0 or > 100)
            return BadRequest(new { message = "درصد پیشرفت اقدام باید بین ۰ تا ۱۰۰ باشد." });
        if (input.Cost is < 0)
            return BadRequest(new { message = "هزینهٔ اقدام نمی‌تواند منفی باشد." });
        var row = new HrmSucPlanItem
        {
            PlanId = input.PlanId!.Value, Title = title, Kind = input.Kind!.Trim(),
            DueDate = input.DueDate!.Trim(), Status = status,
            ProgressPercent = status == "انجام‌شده" ? 100 : input.ProgressPercent ?? 0,
            Cost = input.Cost ?? 0, Note = Cl(input.Note, 200)
        };
        _db.HrmSucPlanItems.Add(row);
        await _db.SaveChangesAsync(ct);
        await RecalcPlanAsync(row.PlanId, ct);
        var plan2 = await _db.HrmSucDevPlans.AsNoTracking().FirstAsync(p => p.Id == row.PlanId, ct);
        return StatusCode(201, new { id = row.Id, message = "اقدام توسعه‌ای ثبت شد.",
                                     planProgress = plan2.ProgressPercent, planStatus = plan2.Status });
    }

    [HttpPut("items/{id:int}")]
    public async Task<IActionResult> UpdateItem(int id, [FromBody] ItemInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmSucPlanItems.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (row == null) return NotFound(new { message = "اقدام توسعه‌ای یافت نشد." });
        var title = Cl(input.Title, 120);
        if (title == null) return BadRequest(new { message = "عنوان اقدام توسعه‌ای الزامی است." });
        if (!Valid(input.Kind, ItemKinds))
            return BadRequest(new { message = "نوع اقدام باید یکی از «آموزش»، «چرخش شغلی»، «منتورینگ»، «پروژهٔ ویژه»، «مربیگری» یا «خودآموزی» باشد." });
        if (!HrSuccessionEngine.IsJalali(input.DueDate))
            return BadRequest(new { message = "مهلت اقدام باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        if (input.ProgressPercent is < 0 or > 100)
            return BadRequest(new { message = "درصد پیشرفت اقدام باید بین ۰ تا ۱۰۰ باشد." });
        if (input.Cost is < 0)
            return BadRequest(new { message = "هزینهٔ اقدام نمی‌تواند منفی باشد." });
        row.Title = title; row.Kind = input.Kind!.Trim(); row.DueDate = input.DueDate!.Trim();
        row.Cost = input.Cost ?? row.Cost; row.Note = Cl(input.Note, 200);
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, ItemStatuses))
                return BadRequest(new { message = "وضعیت اقدام باید «شروع نشده»، «در جریان»، «انجام‌شده» یا «لغوشده» باشد." });
            row.Status = input.Status.Trim();
        }
        row.ProgressPercent = row.Status == "انجام‌شده" ? 100 : input.ProgressPercent ?? row.ProgressPercent;
        await _db.SaveChangesAsync(ct);
        await RecalcPlanAsync(row.PlanId, ct);
        var plan2 = await _db.HrmSucDevPlans.AsNoTracking().FirstAsync(p => p.Id == row.PlanId, ct);
        return Ok(new { message = "اقدام توسعه‌ای ذخیره شد.", id,
                        planProgress = plan2.ProgressPercent, planStatus = plan2.Status });
    }

    [HttpDelete("items/{id:int}")]
    public async Task<IActionResult> DeleteItem(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmSucPlanItems.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (row == null) return NotFound(new { message = "اقدام توسعه‌ای یافت نشد." });
        var planId = row.PlanId;
        _db.HrmSucPlanItems.Remove(row);
        await _db.SaveChangesAsync(ct);
        await RecalcPlanAsync(planId, ct);
        return Ok(new { deleted = id, message = "اقدام توسعه‌ای حذف شد و پیشرفت برنامه بازمحاسبه شد." });
    }

    // ================================================================== کالیبراسیون
    [HttpGet("reviews")]
    public async Task<IActionResult> GetReviews([FromQuery] string? status, CancellationToken ct)
    {
        var q = _db.HrmSucReviews.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(r => r.Status == status);
        var rows = await q.OrderByDescending(r => r.ReviewDate).ThenByDescending(r => r.Id).ToListAsync(ct);
        var pools = await _db.HrmSucPools.AsNoTracking().Select(p => new { p.Id, p.Title }).ToListAsync(ct);
        var list = rows.Select(r => new
        {
            r.Id, r.Code, r.ReviewDate, r.Kind, r.ChairName, r.PoolId,
            poolTitle = pools.FirstOrDefault(p => p.Id == r.PoolId)?.Title,
            r.Participants, r.Decisions, r.Status, r.Note
        }).ToList();
        return Ok(new { count = list.Count, rows = list });
    }

    public sealed record ReviewInput(string? Code, string? ReviewDate, string? Kind, string? ChairName,
                                     int? PoolId, int? Participants, int? Decisions, string? Status, string? Note);

    [HttpPost("reviews")]
    public async Task<IActionResult> CreateReview([FromBody] ReviewInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var code = Cl(input.Code, 20);
        if (code == null) return BadRequest(new { message = "کد جلسه الزامی است." });
        if (!HrSuccessionEngine.IsJalali(input.ReviewDate))
            return BadRequest(new { message = "تاریخ جلسه باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        if (!Valid(input.Kind, ReviewKinds))
            return BadRequest(new { message = "نوع جلسه باید «کالیبراسیون استخر»، «بازبینی جانشینی» یا «بازبینی سالانه» باشد." });
        var chair = Cl(input.ChairName, 80);
        if (chair == null) return BadRequest(new { message = "نام رئیس جلسه الزامی است." });
        if (input.Participants is < 0 or > 200)
            return BadRequest(new { message = "تعداد شرکت‌کنندگان باید بین ۰ تا ۲۰۰ باشد." });
        if (input.Decisions is < 0 or > 500)
            return BadRequest(new { message = "تعداد مصوبات باید بین ۰ تا ۵۰۰ باشد." });
        var status = Cl(input.Status, 20) ?? "برنامه‌ریزی‌شده";
        if (!Valid(status, ReviewStatuses))
            return BadRequest(new { message = "وضعیت جلسه باید «برنامه‌ریزی‌شده»، «برگزارشده» یا «لغوشده» باشد." });
        if (input.PoolId is > 0 && !await _db.HrmSucPools.AnyAsync(p => p.Id == input.PoolId, ct))
            return NotFound(new { message = "استخر استعداد یافت نشد." });
        if (await _db.HrmSucReviews.AnyAsync(r => r.Code == code, ct))
            return Conflict(new { message = "جلسه‌ای با این کد ثبت شده است." });
        var row = new HrmSucReview
        {
            Code = code, ReviewDate = input.ReviewDate!.Trim(), Kind = input.Kind!.Trim(), ChairName = chair,
            PoolId = input.PoolId, Participants = input.Participants ?? 0, Decisions = input.Decisions ?? 0,
            Status = status, Note = Cl(input.Note, 200)
        };
        _db.HrmSucReviews.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(201, new { id = row.Id, message = "جلسهٔ کالیبراسیون ثبت شد." });
    }

    [HttpPut("reviews/{id:int}")]
    public async Task<IActionResult> UpdateReview(int id, [FromBody] ReviewInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmSucReviews.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row == null) return NotFound(new { message = "جلسه یافت نشد." });
        if (row.Status == "برگزارشده")
            return Conflict(new { message = "جلسهٔ برگزارشده قابل ویرایش نیست." });
        var code = Cl(input.Code, 20);
        if (code == null) return BadRequest(new { message = "کد جلسه الزامی است." });
        if (!HrSuccessionEngine.IsJalali(input.ReviewDate))
            return BadRequest(new { message = "تاریخ جلسه باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        if (!Valid(input.Kind, ReviewKinds))
            return BadRequest(new { message = "نوع جلسه باید «کالیبراسیون استخر»، «بازبینی جانشینی» یا «بازبینی سالانه» باشد." });
        var chair = Cl(input.ChairName, 80);
        if (chair == null) return BadRequest(new { message = "نام رئیس جلسه الزامی است." });
        if (await _db.HrmSucReviews.AnyAsync(r => r.Code == code && r.Id != id, ct))
            return Conflict(new { message = "جلسهٔ دیگری با این کد وجود دارد." });
        row.Code = code; row.ReviewDate = input.ReviewDate!.Trim(); row.Kind = input.Kind!.Trim();
        row.ChairName = chair; row.PoolId = input.PoolId ?? row.PoolId;
        row.Participants = input.Participants ?? row.Participants;
        row.Decisions = input.Decisions ?? row.Decisions;
        row.Note = Cl(input.Note, 200);
        if (!string.IsNullOrWhiteSpace(input.Status))
        {
            if (!Valid(input.Status, ReviewStatuses))
                return BadRequest(new { message = "وضعیت جلسه باید «برنامه‌ریزی‌شده»، «برگزارشده» یا «لغوشده» باشد." });
            row.Status = input.Status.Trim();
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "جلسه ذخیره شد.", id, row.Status });
    }

    [HttpDelete("reviews/{id:int}")]
    public async Task<IActionResult> DeleteReview(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmSucReviews.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row == null) return NotFound(new { message = "جلسه یافت نشد." });
        if (row.Status == "برگزارشده")
            return Conflict(new { message = "جلسهٔ برگزارشده حذف نمی‌شود؛ برای اصلاح، جلسهٔ جدید ثبت کنید." });
        _db.HrmSucReviews.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "جلسه حذف شد." });
    }

    // ================================================================== فهرست‌های کمکی
    [HttpGet("lookups")]
    public async Task<IActionResult> Lookups(CancellationToken ct)
    {
        var tracks = await _db.HrmSucTracks.AsNoTracking().Where(t => t.Status == "فعال")
            .OrderBy(t => t.Code).Select(t => new { t.Id, t.Code, t.Title, t.Family }).ToListAsync(ct);
        var levels = await _db.HrmSucTrackLevels.AsNoTracking()
            .OrderBy(l => l.TrackId).ThenBy(l => l.LevelNo)
            .Select(l => new { l.Id, l.TrackId, l.LevelNo, l.Title }).ToListAsync(ct);
        var pools = await _db.HrmSucPools.AsNoTracking().Where(p => p.Status == "فعال")
            .OrderBy(p => p.Code).Select(p => new { p.Id, p.Code, p.Title, p.TargetYear }).ToListAsync(ct);
        var members = await _db.HrmSucMembers.AsNoTracking().Where(m => m.Status == "فعال")
            .OrderBy(m => m.FullName)
            .Select(m => new { m.Id, m.PoolId, m.FullName, m.PositionTitle, m.Tier, m.Box }).ToListAsync(ct);
        var positions = await _db.HrmSucKeyPositions.AsNoTracking().Where(p => p.Status == "فعال")
            .OrderBy(p => p.Code).Select(p => new { p.Id, p.Code, p.Title, p.Criticality }).ToListAsync(ct);
        var orgUnits = await _db.HrmBaseOrgUnits.AsNoTracking().Select(u => new { u.Id, Title = u.Name }).ToListAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().OrderBy(p => p.LastName).Take(400)
            .Select(p => new { Id = p.Id, Name = p.FirstName + " " + p.LastName }).ToListAsync(ct);

        return Ok(new
        {
            tracks, levels, pools, members, positions, orgUnits, persons,
            readinessBands = HrSuccessionEngine.ReadinessBands.Select(b => new { name = b.Name, percent = b.Percent }),
            trackFamilies = TrackFamilies, trackStatuses = TrackStatuses, educations = Educations,
            poolScopes = PoolScopes, poolStatuses = PoolStatuses, memberStatuses = MemberStatuses,
            criticalities = Criticalities, riskLevels = RiskLevels, positionStatuses = PositionStatuses,
            successorStatuses = SuccessorStatuses, planStatuses = PlanStatuses, itemKinds = ItemKinds,
            itemStatuses = ItemStatuses, reviewKinds = ReviewKinds, reviewStatuses = ReviewStatuses
        });
    }

}
