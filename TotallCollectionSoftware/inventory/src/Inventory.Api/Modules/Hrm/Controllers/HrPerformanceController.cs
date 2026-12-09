using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// فاز ۵ منابع انسانی — ارزیابی عملکرد و شایستگی (جدول‌های Hrm_PRF_*).
/// امتیاز نهایی و کارانه فقط از <see cref="HrPerformanceEngine"/> می‌آید و کارانه به فاز ۴ می‌رود.
/// </summary>
[ApiController]
[Route("api/hrm/[controller]")]
public class HrPerformanceController : HrmControllerBase
{
    public HrPerformanceController(HrmDbContext db, AppDbContext rbacDb) : base(db, rbacDb) { }

    /// <summary>نوشتن در ارزیابی عملکرد: مجوز «منابع انسانی اصلی» یا هستهٔ HR قدیمی.</summary>
    private Task<IActionResult?> DenyWriteAsync(string action) => DenyHrmWriteAsync("Performance", action);

    private static string? Cl(string? v, int max)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var t = v.Trim();
        return t.Length <= max ? t : t[..max];
    }

    private static bool IsJalaliDate(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return false;
        var parts = v.Trim().Split('/');
        return parts.Length == 3
               && parts[0].Length == 4 && int.TryParse(parts[0], out var y) && y is >= 1300 and <= 1500
               && int.TryParse(parts[1], out var m) && m is >= 1 and <= 12
               && int.TryParse(parts[2], out var d) && d is >= 1 and <= 31;
    }

    private Task<bool> PersonExistsAsync(int personId, CancellationToken ct)
        => _db.HrmEmpPersons.AnyAsync(x => x.Id == personId, ct);

    /// <summary>دورهٔ نهایی‌شده قفل است؛ تغییر داده در آن مجاز نیست.</summary>
    private async Task<IActionResult?> CycleLockedAsync(int cycleId, CancellationToken ct)
    {
        var status = await _db.HrmPrfCycles.AsNoTracking().Where(x => x.Id == cycleId)
            .Select(x => x.Status).FirstOrDefaultAsync(ct);
        return status == "نهایی‌شده"
            ? Conflict(new { message = "این دوره نهایی شده و قفل است؛ ابتدا آن را باز کنید." })
            : null;
    }

    /// <summary>شناسهٔ آخرین استخدام هر پرسنل — جایگزین الگوی Take(1) که روی SQLite خطای APPLY می‌داد.</summary>
    /// <summary>
    /// انتخاب دورهٔ پیش‌فرض: آخرین دوره‌ای که ارزیابی «نهایی» (یا هر ارزیابی) دارد.
    /// <para>
    /// رفع باگ: قبلاً <c>OrderByDescending(Id)</c> استفاده می‌شد و چون دورهٔ «سالانه»
    /// بعد از «فصلی» ساخته می‌شود و خالی است، ماتریس ۹ خانه و جدول نتایج بدون داده می‌ماندند.
    /// </para>
    /// </summary>
    private async Task<int> DefaultCycleIdAsync(CancellationToken ct)
    {
        // ۱) آخرین دوره‌ای که نتیجهٔ نهایی دارد
        var withFinal = await _db.HrmPrfEvaluations.AsNoTracking()
            .Where(e => e.EvaluatorKind == "نهایی")
            .OrderByDescending(e => e.CycleId)
            .Select(e => e.CycleId)
            .FirstOrDefaultAsync(ct);
        if (withFinal > 0) return withFinal;

        // ۲) آخرین دوره‌ای که ارزیابی خام دارد
        var withAny = await _db.HrmPrfEvaluations.AsNoTracking()
            .OrderByDescending(e => e.CycleId)
            .Select(e => e.CycleId)
            .FirstOrDefaultAsync(ct);
        if (withAny > 0) return withAny;

        // ۳) وگرنه آخرین دوره
        return await _db.HrmPrfCycles.AsNoTracking()
            .OrderByDescending(x => x.Id).Select(x => x.Id).FirstOrDefaultAsync(ct);
    }

    private async Task<HashSet<int>> LatestEmploymentIdsAsync(CancellationToken ct)
        => (await _db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(x => x.PersonId).Select(g => g.Max(x => x.Id)).ToListAsync(ct)).ToHashSet();

    // ------------------------------------------------------------------ خلاصه
    [HttpGet("summary")]
    public async Task<IActionResult> Summary([FromQuery] int cycleId, CancellationToken ct)
    {
        var resolvedId = cycleId > 0 ? cycleId : await DefaultCycleIdAsync(ct);
        var cycle = resolvedId > 0
            ? await _db.HrmPrfCycles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == resolvedId, ct)
            : await _db.HrmPrfCycles.AsNoTracking().OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (cycle == null) return Ok(new { hasData = false });

        var latestEmpIds = await LatestEmploymentIdsAsync(ct);
        var finals = await (
            from e in _db.HrmPrfEvaluations.AsNoTracking()
            where e.CycleId == cycle.Id && e.EvaluatorKind == "نهایی"
            join p in _db.HrmEmpPersons.AsNoTracking() on e.PersonId equals p.Id
            join emp in _db.HrmEmpEmployments.AsNoTracking().Where(x => latestEmpIds.Contains(x.Id))
                on p.Id equals emp.PersonId into ge
            from emp in ge.DefaultIfEmpty()
            join u in _db.HrmBaseOrgUnits.AsNoTracking() on emp.OrgUnitId equals u.Id into gu
            from u in gu.DefaultIfEmpty()
            select new
            {
                e.PersonId, e.TotalScore, e.Grade, e.Note,
                p.PersonnelCode, p.FirstName, p.LastName,
                unitName = u == null ? null : u.Name
            }).ToListAsync(ct);

        var goals = await _db.HrmPrfGoals.AsNoTracking().Where(g => g.CycleId == cycle.Id).ToListAsync(ct);
        var competencyGaps = await _db.HrmPrfPersonCompetencies.AsNoTracking().ToListAsync(ct);
        var plans = await _db.HrmPrfPlans.AsNoTracking().ToListAsync(ct);

        var gradeDistribution = finals.GroupBy(x => x.Grade ?? "—")
            .Select(g => new { grade = g.Key, count = g.Count() })
            .OrderBy(x => x.grade).ToList();

        return Ok(new
        {
            hasData = finals.Count > 0,
            cycle,
            persons = finals.Count,
            averageScore = finals.Count == 0 ? 0 : Math.Round(finals.Average(x => x.TotalScore), 1),
            averageAchievement = goals.Count == 0 ? 0 : Math.Round(goals.Average(g => g.AchievementPercent), 1),
            goalCount = goals.Count,
            gradeDistribution,
            top = finals.OrderByDescending(x => x.TotalScore).Take(5)
                .Select(x => new { x.FirstName, x.LastName, x.unitName, x.TotalScore, x.Grade }).ToList(),
            competency = new
            {
                assessed = competencyGaps.Select(c => c.PersonId).Distinct().Count(),
                gaps = competencyGaps.Count(c => c.CurrentLevel < c.TargetLevel),
                avgCurrent = competencyGaps.Count == 0 ? 0 : Math.Round(competencyGaps.Average(c => (double)c.CurrentLevel), 2),
                avgTarget = competencyGaps.Count == 0 ? 0 : Math.Round(competencyGaps.Average(c => (double)c.TargetLevel), 2)
            },
            plans = new
            {
                total = plans.Count,
                inProgress = plans.Count(p => p.Status == "در جریان"),
                completed = plans.Count(p => p.Status == "تکمیل‌شده"),
                avgProgress = plans.Count == 0 ? 0 : Math.Round(plans.Average(p => (double)p.Progress), 1)
            }
        });
    }

    // ------------------------------------------------------------------ دوره‌ها و قالب‌ها
    [HttpGet("cycles")]
    public async Task<IActionResult> Cycles(CancellationToken ct) =>
        Ok(await _db.HrmPrfCycles.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct));

    [HttpGet("templates")]
    public async Task<IActionResult> Templates(CancellationToken ct)
    {
        var templates = await _db.HrmPrfTemplates.AsNoTracking().ToListAsync(ct);
        var criteria = await _db.HrmPrfCriteria.AsNoTracking().OrderBy(x => x.SortNo).ToListAsync(ct);
        return Ok(templates.Select(t => new
        {
            t.Id, t.Code, t.Title, t.Kind, t.Description,
            weightSum = criteria.Where(c => c.TemplateId == t.Id).Sum(c => c.Weight),
            criteria = criteria.Where(c => c.TemplateId == t.Id).Select(c => new
            {
                c.Id, c.Code, c.Title, c.Category, c.Weight, c.MaxScore, c.MeasureKind,
                c.SortNo, c.IsActive
            }).ToList()
        }));
    }

    // ------------------------------------------------------------------ نتایج دوره
    [HttpGet("results")]
    public async Task<IActionResult> Results([FromQuery] int cycleId, [FromQuery] int? unitId,
        CancellationToken ct)
    {
        if (cycleId <= 0)
            cycleId = await DefaultCycleIdAsync(ct);
        if (cycleId == 0) return Ok(new { cycleId, count = 0, rows = Array.Empty<object>() });

        var latestEmpIds2 = await LatestEmploymentIdsAsync(ct);
        var rows = await (
            from e in _db.HrmPrfEvaluations.AsNoTracking()
            where e.CycleId == cycleId && e.EvaluatorKind == "نهایی"
            join p in _db.HrmEmpPersons.AsNoTracking() on e.PersonId equals p.Id
            join emp in _db.HrmEmpEmployments.AsNoTracking().Where(x => latestEmpIds2.Contains(x.Id))
                on p.Id equals emp.PersonId into ge
            from emp in ge.DefaultIfEmpty()
            join u in _db.HrmBaseOrgUnits.AsNoTracking() on emp.OrgUnitId equals u.Id into gu
            from u in gu.DefaultIfEmpty()
            join pos in _db.HrmBasePositions.AsNoTracking() on emp.PositionId equals pos.Id into gp
            from pos in gp.DefaultIfEmpty()
            select new
            {
                e.PersonId, e.TotalScore, e.Grade, e.Note,
                p.PersonnelCode, p.FirstName, p.LastName,
                unitName = u == null ? null : u.Name,
                unitId = emp == null ? (int?)null : emp.OrgUnitId,
                positionTitle = pos == null ? null : pos.Title,
                baseSalary = emp == null ? (decimal?)null : emp.BaseSalary
            }).ToListAsync(ct);

        if (unitId is > 0) rows = rows.Where(x => x.unitId == unitId).ToList();

        var goals = await _db.HrmPrfGoals.AsNoTracking().Where(g => g.CycleId == cycleId).ToListAsync(ct);
        var evaluatorCounts = await _db.HrmPrfEvaluations.AsNoTracking()
            .Where(e => e.CycleId == cycleId && e.EvaluatorKind != "نهایی")
            .GroupBy(e => e.PersonId).Select(g => new { personId = g.Key, count = g.Count() })
            .ToDictionaryAsync(x => x.personId, x => x.count, ct);
        var bonusByPerson = await _db.HrmPayAdjustments.AsNoTracking()
            .Where(a => a.ComponentCode == "BONUS" && a.Reason != null && a.Reason.Contains("کارانهٔ ارزیابی"))
            .ToListAsync(ct);
        var achievementByPerson = goals.GroupBy(g => g.PersonId)
            .ToDictionary(g => g.Key, g => Math.Round(g.Average(x => x.AchievementPercent), 1));

        return Ok(new
        {
            cycleId,
            count = rows.Count,
            average = rows.Count == 0 ? 0 : Math.Round(rows.Average(x => x.TotalScore), 1),
            rows = rows.OrderByDescending(x => x.TotalScore).Select(x => new
            {
                x.PersonId, x.PersonnelCode, x.FirstName, x.LastName, x.unitName, x.positionTitle,
                x.TotalScore, x.Grade,
                achievement = achievementByPerson.TryGetValue(x.PersonId, out var ach) ? ach : 0m,
                evaluators = evaluatorCounts.TryGetValue(x.PersonId, out var c) ? c : 0,
                bonus = bonusByPerson.Where(b => b.PersonId == x.PersonId).Sum(b => b.Amount),
                coefficient = HrPerformanceEngine.BonusCoefficient(x.Grade ?? "D")
            })
        });
    }

    // ------------------------------------------------------------------ پروندهٔ ارزیابی یک نفر
    [HttpGet("person/{id:int}")]
    public async Task<IActionResult> Person(int id, [FromQuery] int cycleId, CancellationToken ct)
    {
        if (cycleId <= 0)
            cycleId = await _db.HrmPrfCycles.AsNoTracking().OrderByDescending(x => x.Id)
                .Select(x => x.Id).FirstOrDefaultAsync(ct);

        var person = await _db.HrmEmpPersons.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.Id, x.PersonnelCode, x.FirstName, x.LastName }).FirstOrDefaultAsync(ct);
        if (person == null) return NotFound();

        var evaluations = await _db.HrmPrfEvaluations.AsNoTracking()
            .Where(e => e.PersonId == id && e.CycleId == cycleId).OrderByDescending(e => e.TotalScore)
            .ToListAsync(ct);
        var scores = await (
            from s in _db.HrmPrfScores.AsNoTracking()
            join c in _db.HrmPrfCriteria.AsNoTracking() on s.CriterionId equals c.Id
            join e in _db.HrmPrfEvaluations.AsNoTracking() on s.EvaluationId equals e.Id
            where e.PersonId == id && e.CycleId == cycleId && e.EvaluatorKind == "مدیر"
            select new { c.Title, c.Category, c.Weight, s.Score, s.Note }).ToListAsync(ct);

        var competencies = await (
            from pc in _db.HrmPrfPersonCompetencies.AsNoTracking()
            join c in _db.HrmPrfCompetencies.AsNoTracking() on pc.CompetencyCode equals c.Code
            where pc.PersonId == id
            select new
            {
                c.Code, c.Title, c.Category, pc.CurrentLevel, pc.TargetLevel, pc.AssessedAt,
                gap = pc.TargetLevel - pc.CurrentLevel
            }).ToListAsync(ct);

        var reviewIds = evaluations.Select(e => e.Id).ToList();
        return Ok(new
        {
            person,
            cycleId,
            final = evaluations.FirstOrDefault(e => e.EvaluatorKind == "نهایی"),
            evaluations = evaluations.Where(e => e.EvaluatorKind != "نهایی").Select(e => new
            {
                e.EvaluatorKind, e.EvaluatorName, e.TotalScore, e.Grade, e.Status
            }),
            goals = await _db.HrmPrfGoals.AsNoTracking().Where(g => g.PersonId == id && g.CycleId == cycleId)
                .OrderByDescending(g => g.Weight).ToListAsync(ct),
            criterionScores = scores,
            competencies,
            reviews = await _db.HrmPrfReviews.AsNoTracking()
                .Where(r => reviewIds.Contains(r.EvaluationId)).ToListAsync(ct),
            plans = await _db.HrmPrfPlans.AsNoTracking().Where(p => p.PersonId == id).ToListAsync(ct)
        });
    }

    // ------------------------------------------------------------------ شایستگی‌ها
    [HttpGet("competencies")]
    public async Task<IActionResult> Competencies(CancellationToken ct)
    {
        var culture = await _db.HrmPrfCompetencies.AsNoTracking().OrderBy(x => x.Category).ToListAsync(ct);
        var personRows = await _db.HrmPrfPersonCompetencies.AsNoTracking().ToListAsync(ct);
        return Ok(new
        {
            total = culture.Count,
            core = culture.Count(c => c.IsCore),
            rows = culture.Select(c => new
            {
                c.Id, c.Code, c.Title, c.Category, c.RequiredLevel, c.IsCore, c.Description,
                avgCurrent = personRows.Where(p => p.CompetencyCode == c.Code).Select(p => (double)p.CurrentLevel)
                    .DefaultIfEmpty(0).Average(),
                assessed = personRows.Count(p => p.CompetencyCode == c.Code),
                withGap = personRows.Count(p => p.CompetencyCode == c.Code && p.CurrentLevel < p.TargetLevel)
            })
        });
    }

    // ------------------------------------------------------------------ برنامه‌های توسعه
    [HttpGet("plans")]
    public async Task<IActionResult> Plans([FromQuery] string? status, CancellationToken ct)
    {
        var q = from p in _db.HrmPrfPlans.AsNoTracking()
                join e in _db.HrmEmpPersons.AsNoTracking() on p.PersonId equals e.Id
                select new
                {
                    p.Id, p.PersonId, p.Source, p.Title, p.StartDate, p.EndDate, p.Progress,
                    p.Status, p.Owner, e.PersonnelCode, e.FirstName, e.LastName
                };
        var rows = await q.ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(status)) rows = rows.Where(x => x.Status == status).ToList();
        return Ok(rows.OrderBy(x => x.Progress));
    }

    // ------------------------------------------------------------------ نوشتاری
    public sealed record GoalInput(int CycleId, int PersonId, string Title, decimal Weight,
        decimal TargetValue, decimal ActualValue, string? Unit, string? measureNote);

    [HttpPost("goals")]
    public async Task<IActionResult> AddGoal([FromBody] GoalInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (input.CycleId > 0 && await CycleLockedAsync(input.CycleId, ct) is { } locked) return locked;
        if (input.CycleId <= 0 || input.PersonId <= 0 || string.IsNullOrWhiteSpace(input.Title))
            return BadRequest(new { message = "دوره، پرسنل و عنوان هدف الزامی است." });
        if (!await _db.HrmPrfCycles.AnyAsync(x => x.Id == input.CycleId, ct))
            return BadRequest(new { message = "دورهٔ انتخابی معتبر نیست." });
        if (!await PersonExistsAsync(input.PersonId, ct))
            return BadRequest(new { message = "پرسنل انتخابی معتبر نیست." });
        if (input.TargetValue <= 0)
            return BadRequest(new { message = "مقدار هدف باید بزرگ‌تر از صفر باشد." });
        if (input.Weight is < 0 or > 1)
            return BadRequest(new { message = "وزن هدف باید بین ۰ تا ۱ باشد." });

        var goal = new HrmPrfGoal
        {
            CycleId = input.CycleId, PersonId = input.PersonId, Title = input.Title.Trim(),
            Weight = input.Weight <= 0 ? 0.3m : input.Weight, TargetValue = input.TargetValue,
            ActualValue = input.ActualValue, Unit = input.Unit,
            AchievementPercent = HrPerformanceEngine.AchievementOf(input.TargetValue, input.ActualValue),
            Status = "بسته‌شده", MeasureNote = input.measureNote
        };
        _db.HrmPrfGoals.Add(goal);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { goal.Id, goal.AchievementPercent });
    }

    public sealed record ScoreInput(int CriterionId, decimal Score, string? Note);
    public sealed record EvaluateInput(int CycleId, int PersonId, string EvaluatorKind,
        string? EvaluatorName, List<ScoreInput> Scores, string? Note);

    /// <summary>ثبت ارزیابی یک منبع — امتیاز کل از نمرهٔ وزن‌دار معیارها ساخته می‌شود.</summary>
    [HttpPost("evaluate")]
    public async Task<IActionResult> Evaluate([FromBody] EvaluateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (input.CycleId > 0 && await CycleLockedAsync(input.CycleId, ct) is { } locked) return locked;
        if (input.CycleId <= 0 || input.PersonId <= 0 || string.IsNullOrWhiteSpace(input.EvaluatorKind))
            return BadRequest(new { message = "دوره، پرسنل و نوع ارزیاب الزامی است." });
        if (input.Scores == null || input.Scores.Count == 0)
            return BadRequest(new { message = "حداقل یک نمرهٔ معیار لازم است." });

        var kind = input.EvaluatorKind.Trim();
        var existing = await _db.HrmPrfEvaluations
            .FirstOrDefaultAsync(e => e.CycleId == input.CycleId && e.PersonId == input.PersonId
                                      && e.EvaluatorKind == kind, ct);

        var criteria = await _db.HrmPrfCriteria.AsNoTracking()
            .Where(c => input.Scores.Select(s => s.CriterionId).Contains(c.Id)).ToListAsync(ct);

        decimal weighted = 0, weightSum = 0;
        foreach (var s in input.Scores)
        {
            var c = criteria.FirstOrDefault(x => x.Id == s.CriterionId);
            if (c == null) continue;
            var score = Math.Clamp(s.Score, 0, c.MaxScore <= 0 ? 100 : c.MaxScore);
            weighted += score * c.Weight;
            weightSum += c.Weight;
        }
        var total = Math.Round(weightSum == 0 ? 0 : weighted / weightSum, 1);

        var evaluation = existing;
        if (evaluation == null)
        {
            evaluation = new HrmPrfEvaluation
            {
                CycleId = input.CycleId, PersonId = input.PersonId, EvaluatorKind = kind
            };
            _db.HrmPrfEvaluations.Add(evaluation);
            await _db.SaveChangesAsync(ct);
        }
        evaluation.EvaluatorName = input.EvaluatorName;
        evaluation.Status = "ثبت‌شده";
        evaluation.TotalScore = total;
        evaluation.Grade = HrPerformanceEngine.GradeOf(total);
        evaluation.SubmittedAt = DateTime.UtcNow;
        evaluation.Note = input.Note;

        var oldScores = await _db.HrmPrfScores.Where(x => x.EvaluationId == evaluation.Id).ToListAsync(ct);
        if (oldScores.Count > 0) _db.HrmPrfScores.RemoveRange(oldScores);
        foreach (var s in input.Scores)
        {
            var c = criteria.FirstOrDefault(x => x.Id == s.CriterionId);
            if (c == null) continue;
            _db.HrmPrfScores.Add(new HrmPrfScore
            {
                EvaluationId = evaluation.Id, CriterionId = c.Id,
                Score = Math.Clamp(s.Score, 0, c.MaxScore <= 0 ? 100 : c.MaxScore),
                Weight = c.Weight, Note = s.Note
            });
        }

        await _db.SaveChangesAsync(ct);
        return Ok(new { evaluation.Id, total, grade = evaluation.Grade, kind });
    }

    /// <summary>نهایی‌سازی دوره: امتیاز تجمیعی، رتبه و کارانه به فاز ۴.</summary>
    [HttpPost("cycles/{id:int}/finalize")]
    public async Task<IActionResult> Finalize(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (await CycleLockedAsync(id, ct) is { } locked) return locked;
        var result = await HrPerformanceEngine.FinalizeAsync(_db, id,
            User?.Identity?.Name ?? "مدیر منابع انسانی", ct);
        if (result.Persons == 0) return BadRequest(new { message = "برای این دوره ارزیابی ثبت‌شده‌ای وجود ندارد." });
        return Ok(new
        {
            cycleId = result.CycleId, persons = result.Persons, averageScore = result.AverageScore,
            bonuses = result.Bonuses, bonusTotal = result.BonusTotal
        });
    }

    public sealed record PlanInput(int PersonId, int? CycleId, string Source, string Title,
        string StartDate, string EndDate, string? Owner);

    [HttpPost("plans")]
    public async Task<IActionResult> AddPlan([FromBody] PlanInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (input.PersonId <= 0 || string.IsNullOrWhiteSpace(input.Title))
            return BadRequest(new { message = "پرسنل و عنوان برنامه الزامی است." });
        var plan = new HrmPrfPlan
        {
            PersonId = input.PersonId, CycleId = input.CycleId, Source = input.Source,
            Title = input.Title.Trim(), StartDate = input.StartDate, EndDate = input.EndDate,
            Progress = 0, Status = "در جریان", Owner = input.Owner
        };
        _db.HrmPrfPlans.Add(plan);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { plan.Id });
    }
    // ==================================================================
    // فاز ۵ (فرم‌های ورود داده) — دوره‌ها، قالب‌ها، معیارها، اهداف،
    // برنامه‌ها، شایستگی‌ها، جلسات بازخورد و باز کردن دورهٔ نهایی‌شده
    // ==================================================================

    // ------------------------------------------------------------------ پرسنل و اهداف برای فرم‌ها
    [HttpGet("persons")]
    public async Task<IActionResult> Persons(CancellationToken ct)
    {
        var rows = await _db.HrmEmpPersons.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.PersonnelCode)
            .Select(p => new { p.Id, p.PersonnelCode, p.FirstName, p.LastName })
            .ToListAsync(ct);
        return Ok(rows);
    }

    [HttpGet("goals")]
    public async Task<IActionResult> GoalRows([FromQuery] int cycleId, CancellationToken ct)
    {
        var q = from g in _db.HrmPrfGoals.AsNoTracking()
                join p in _db.HrmEmpPersons.AsNoTracking() on g.PersonId equals p.Id
                select new
                {
                    g.Id, g.CycleId, g.PersonId, g.Title, g.Weight, g.TargetValue, g.ActualValue,
                    g.Unit, g.MeasureNote, g.AchievementPercent, g.Status, g.DueDate,
                    p.PersonnelCode, p.FirstName, p.LastName
                };
        var rows = await q.ToListAsync(ct);
        if (cycleId > 0) rows = rows.Where(x => x.CycleId == cycleId).ToList();
        return Ok(rows.OrderByDescending(x => x.AchievementPercent));
    }

    // ------------------------------------------------------------------ دوره‌های ارزیابی (CRUD)
    public sealed record CycleInput(short Year, string? Code, string? Title, string? Kind,
        string? StartDate, string? EndDate, decimal GoalWeight, decimal CompetencyWeight, int ScaleMax);

    private static readonly string[] CycleKinds = { "سالانه", "شش‌ماهه", "فصلی", "ماهانه", "پروژه‌ای" };

    private static string? CycleError(CycleInput i)
    {
        if (i.Year is < 1390 or > 1450) return "سال دوره باید بین ۱۳۹۰ تا ۱۴۵۰ باشد.";
        if (string.IsNullOrWhiteSpace(i.Code)) return "کد دوره الزامی است.";
        if (string.IsNullOrWhiteSpace(i.Title)) return "عنوان دوره الزامی است.";
        if (!string.IsNullOrWhiteSpace(i.Kind) && !CycleKinds.Contains(i.Kind.Trim()))
            return "نوع دوره باید یکی از: " + string.Join("، ", CycleKinds) + " باشد.";
        if (!IsJalaliDate(i.StartDate)) return "تاریخ شروع باید به شکل ۱۴۰۵/۰۹/۰۱ باشد.";
        if (!IsJalaliDate(i.EndDate)) return "تاریخ پایان باید به شکل ۱۴۰۵/۱۲/۲۹ باشد.";
        if (string.CompareOrdinal(i.StartDate!.Trim(), i.EndDate!.Trim()) > 0)
            return "تاریخ پایان نمی‌تواند پیش از تاریخ شروع باشد.";
        if (i.GoalWeight is < 0 or > 1) return "وزن اهداف باید بین ۰ تا ۱ باشد.";
        if (i.CompetencyWeight is < 0 or > 1) return "وزن شایستگی باید بین ۰ تا ۱ باشد.";
        var sum = i.GoalWeight + i.CompetencyWeight;
        if (sum <= 0) return "جمع وزن اهداف و شایستگی باید بزرگ‌تر از صفر باشد.";
        if (sum > 1.05m) return "جمع وزن اهداف و شایستگی نباید از ۱ بیشتر شود.";
        if (i.ScaleMax is < 1 or > 1000) return "حداکثر مقیاس امتیاز باید بین ۱ تا ۱۰۰۰ باشد.";
        return null;
    }

    [HttpPost("cycles")]
    public async Task<IActionResult> AddCycle([FromBody] CycleInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (CycleError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmPrfCycles.AnyAsync(x => x.Code == code, ct))
            return Conflict(new { message = "دوره‌ای با این کد قبلاً ثبت شده است." });

        var cycle = new HrmPrfCycle
        {
            Year = input.Year, Code = code, Title = input.Title!.Trim(),
            Kind = (input.Kind ?? "سالانه").Trim(), StartDate = input.StartDate!.Trim(),
            EndDate = input.EndDate!.Trim(), Status = "در جریان",
            GoalWeight = input.GoalWeight, CompetencyWeight = input.CompetencyWeight,
            ScaleMax = input.ScaleMax
        };
        _db.HrmPrfCycles.Add(cycle);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { cycle.Id, cycle.Code, cycle.Status });
    }

    [HttpPut("cycles/{id:int}")]
    public async Task<IActionResult> UpdateCycle(int id, [FromBody] CycleInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var cycle = await _db.HrmPrfCycles.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (cycle == null) return NotFound(new { message = "دوره یافت نشد." });
        if (cycle.Status == "نهایی‌شده")
            return Conflict(new { message = "دورهٔ نهایی‌شده قابل ویرایش نیست؛ ابتدا آن را باز کنید." });
        if (CycleError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmPrfCycles.AnyAsync(x => x.Code == code && x.Id != id, ct))
            return Conflict(new { message = "دورهٔ دیگری با این کد وجود دارد." });

        cycle.Year = input.Year; cycle.Code = code; cycle.Title = input.Title!.Trim();
        cycle.Kind = (input.Kind ?? cycle.Kind).Trim(); cycle.StartDate = input.StartDate!.Trim();
        cycle.EndDate = input.EndDate!.Trim(); cycle.GoalWeight = input.GoalWeight;
        cycle.CompetencyWeight = input.CompetencyWeight; cycle.ScaleMax = input.ScaleMax;
        await _db.SaveChangesAsync(ct);
        return Ok(new { cycle.Id, cycle.Code, cycle.Status });
    }

    /// <summary>باز کردن دورهٔ نهایی‌شده — ردیف‌های «نهایی» پاک می‌شوند تا نهایی‌سازی بعدی از نو حساب شود.</summary>
    [HttpPost("cycles/{id:int}/reopen")]
    public async Task<IActionResult> Reopen(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var cycle = await _db.HrmPrfCycles.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (cycle == null) return NotFound(new { message = "دوره یافت نشد." });
        if (cycle.Status != "نهایی‌شده")
            return Conflict(new { message = "این دوره نهایی نشده است و نیازی به باز کردن ندارد." });

        var finals = await _db.HrmPrfEvaluations
            .Where(e => e.CycleId == id && e.EvaluatorKind == "نهایی").ToListAsync(ct);
        if (finals.Count > 0)
        {
            var ids = finals.Select(x => x.Id).ToList();
            var scores = await _db.HrmPrfScores.Where(x => ids.Contains(x.EvaluationId)).ToListAsync(ct);
            if (scores.Count > 0) _db.HrmPrfScores.RemoveRange(scores);
            _db.HrmPrfEvaluations.RemoveRange(finals);
        }
        cycle.Status = "در جریان";
        cycle.FinalizedAt = null;
        cycle.FinalizedBy = null;
        await _db.SaveChangesAsync(ct);
        return Ok(new { cycle.Id, cycle.Status, cleared = finals.Count });
    }

    [HttpDelete("cycles/{id:int}")]
    public async Task<IActionResult> DeleteCycle(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var cycle = await _db.HrmPrfCycles.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (cycle == null) return NotFound(new { message = "دوره یافت نشد." });
        if (await _db.HrmPrfEvaluations.AnyAsync(e => e.CycleId == id, ct))
            return Conflict(new { message = "این دوره ارزیابی ثبت‌شده دارد؛ ابتدا ارزیابی‌ها را حذف یا دوره را باز کنید." });
        if (await _db.HrmPrfGoals.AnyAsync(g => g.CycleId == id, ct))
            return Conflict(new { message = "این دوره هدف ثبت‌شده دارد؛ ابتدا اهداف دوره را حذف کنید." });
        _db.HrmPrfCycles.Remove(cycle);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    /// <summary>پاک‌کردن همهٔ ارزیابی‌های یک دوره (و نمره‌هایشان) تا حذف/آغاز دوبارهٔ دوره ممکن شود.</summary>
    [HttpDelete("cycles/{id:int}/evaluations")]
    public async Task<IActionResult> ClearEvaluations(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        if (!await _db.HrmPrfCycles.AnyAsync(x => x.Id == id, ct))
            return NotFound(new { message = "دوره یافت نشد." });
        if (await CycleLockedAsync(id, ct) is { } locked) return locked;

        var evs = await _db.HrmPrfEvaluations.Where(e => e.CycleId == id).ToListAsync(ct);
        if (evs.Count == 0) return Ok(new { cycleId = id, deleted = 0 });
        var ids = evs.Select(x => x.Id).ToList();
        var scores = await _db.HrmPrfScores.Where(x => ids.Contains(x.EvaluationId)).ToListAsync(ct);
        var reviews = await _db.HrmPrfReviews.Where(x => ids.Contains(x.EvaluationId)).ToListAsync(ct);
        if (scores.Count > 0) _db.HrmPrfScores.RemoveRange(scores);
        if (reviews.Count > 0) _db.HrmPrfReviews.RemoveRange(reviews);
        _db.HrmPrfEvaluations.RemoveRange(evs);
        await _db.SaveChangesAsync(ct);
        return Ok(new { cycleId = id, deleted = evs.Count, scores = scores.Count });
    }

    // ------------------------------------------------------------------ قالب‌ها و معیارها
    public sealed record TemplateInput(string? Code, string? Title, string? Kind, string? Description, bool IsActive);
    private static readonly string[] TemplateKinds = { "مدیری", "کارشناسی", "عمومی", "شایستگی" };

    [HttpPost("templates")]
    public async Task<IActionResult> AddTemplate([FromBody] TemplateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.Title))
            return BadRequest(new { message = "کد و عنوان قالب الزامی است." });
        if (!string.IsNullOrWhiteSpace(input.Kind) && !TemplateKinds.Contains(input.Kind.Trim()))
            return BadRequest(new { message = "نوع قالب باید یکی از: " + string.Join("، ", TemplateKinds) + " باشد." });
        var code = input.Code!.Trim();
        if (await _db.HrmPrfTemplates.AnyAsync(x => x.Code == code, ct))
            return Conflict(new { message = "قالبی با این کد قبلاً ثبت شده است." });

        var t = new HrmPrfTemplate
        {
            Code = code, Title = input.Title!.Trim(), Kind = (input.Kind ?? "عمومی").Trim(),
            Description = Cl(input.Description, 300), IsActive = input.IsActive
        };
        _db.HrmPrfTemplates.Add(t);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { t.Id, t.Code });
    }

    [HttpPut("templates/{id:int}")]
    public async Task<IActionResult> UpdateTemplate(int id, [FromBody] TemplateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var t = await _db.HrmPrfTemplates.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t == null) return NotFound(new { message = "قالب یافت نشد." });
        if (string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.Title))
            return BadRequest(new { message = "کد و عنوان قالب الزامی است." });
        var code = input.Code!.Trim();
        if (await _db.HrmPrfTemplates.AnyAsync(x => x.Code == code && x.Id != id, ct))
            return Conflict(new { message = "قالب دیگری با این کد وجود دارد." });
        t.Code = code; t.Title = input.Title!.Trim();
        t.Kind = (input.Kind ?? t.Kind).Trim(); t.Description = Cl(input.Description, 300);
        t.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { t.Id, t.Code });
    }

    [HttpDelete("templates/{id:int}")]
    public async Task<IActionResult> DeleteTemplate(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var t = await _db.HrmPrfTemplates.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t == null) return NotFound(new { message = "قالب یافت نشد." });
        var critIds = await _db.HrmPrfCriteria.Where(c => c.TemplateId == id).Select(c => c.Id).ToListAsync(ct);
        if (critIds.Count > 0 && await _db.HrmPrfScores.AnyAsync(s => critIds.Contains(s.CriterionId), ct))
            return Conflict(new { message = "برای معیارهای این قالب نمره ثبت شده است؛ حذف مجاز نیست." });
        if (critIds.Count > 0)
            _db.HrmPrfCriteria.RemoveRange(await _db.HrmPrfCriteria.Where(c => c.TemplateId == id).ToListAsync(ct));
        _db.HrmPrfTemplates.Remove(t);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    public sealed record CriterionInput(string? Code, string? Title, string? Category, decimal Weight,
        int MaxScore, int SortNo, string? MeasureKind, bool IsActive);
    private static readonly string[] CriterionCategories = { "هدف", "شایستگی", "رفتار", "دانش" };

    private static string? CriterionError(CriterionInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Code)) return "کد معیار الزامی است.";
        if (string.IsNullOrWhiteSpace(i.Title)) return "عنوان معیار الزامی است.";
        if (!CriterionCategories.Contains((i.Category ?? "").Trim()))
            return "دستهٔ معیار باید یکی از: " + string.Join("، ", CriterionCategories) + " باشد.";
        if (i.Weight is <= 0 or > 1) return "وزن معیار باید بین ۰ (غیرشامل) و ۱ باشد.";
        if (i.MaxScore is < 1 or > 1000) return "حداکثر امتیاز معیار باید بین ۱ تا ۱۰۰۰ باشد.";
        return null;
    }

    [HttpPost("templates/{id:int}/criteria")]
    public async Task<IActionResult> AddCriterion(int id, [FromBody] CriterionInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (!await _db.HrmPrfTemplates.AnyAsync(x => x.Id == id, ct))
            return NotFound(new { message = "قالب یافت نشد." });
        if (CriterionError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmPrfCriteria.AnyAsync(c => c.TemplateId == id && c.Code == code, ct))
            return Conflict(new { message = "معیاری با این کد در همین قالب وجود دارد." });

        var c = new HrmPrfCriterion
        {
            TemplateId = id, Code = code, Title = input.Title!.Trim(), Category = input.Category!.Trim(),
            Weight = input.Weight, MaxScore = input.MaxScore, SortNo = input.SortNo,
            MeasureKind = Cl(input.MeasureKind, 20) ?? "امتیازی", IsActive = input.IsActive
        };
        _db.HrmPrfCriteria.Add(c);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { c.Id, c.Code });
    }

    [HttpPut("criteria/{id:int}")]
    public async Task<IActionResult> UpdateCriterion(int id, [FromBody] CriterionInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var c = await _db.HrmPrfCriteria.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound(new { message = "معیار یافت نشد." });
        if (CriterionError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmPrfCriteria.AnyAsync(x => x.TemplateId == c.TemplateId && x.Code == code && x.Id != id, ct))
            return Conflict(new { message = "معیار دیگری با این کد در همین قالب وجود دارد." });
        c.Code = code; c.Title = input.Title!.Trim(); c.Category = input.Category!.Trim();
        c.Weight = input.Weight; c.MaxScore = input.MaxScore; c.SortNo = input.SortNo;
        c.MeasureKind = Cl(input.MeasureKind, 20) ?? c.MeasureKind; c.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { c.Id, c.Code });
    }

    [HttpDelete("criteria/{id:int}")]
    public async Task<IActionResult> DeleteCriterion(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var c = await _db.HrmPrfCriteria.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound(new { message = "معیار یافت نشد." });
        if (await _db.HrmPrfScores.AnyAsync(s => s.CriterionId == id, ct))
            return Conflict(new { message = "برای این معیار نمره ثبت شده است؛ حذف مجاز نیست." });
        _db.HrmPrfCriteria.Remove(c);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ ویرایش و حذف هدف
    public sealed record GoalUpdateInput(string? Title, decimal Weight, decimal TargetValue,
        decimal ActualValue, string? Unit, string? DueDate, string? MeasureNote);

    [HttpPut("goals/{id:int}")]
    public async Task<IActionResult> UpdateGoal(int id, [FromBody] GoalUpdateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var g = await _db.HrmPrfGoals.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (g == null) return NotFound(new { message = "هدف یافت نشد." });
        if (await CycleLockedAsync(g.CycleId, ct) is { } locked) return locked;
        if (string.IsNullOrWhiteSpace(input.Title)) return BadRequest(new { message = "عنوان هدف الزامی است." });
        if (input.TargetValue <= 0) return BadRequest(new { message = "مقدار هدف باید بزرگ‌تر از صفر باشد." });
        if (input.Weight is < 0 or > 1) return BadRequest(new { message = "وزن هدف باید بین ۰ تا ۱ باشد." });
        if (!string.IsNullOrWhiteSpace(input.DueDate) && !IsJalaliDate(input.DueDate))
            return BadRequest(new { message = "مهلت هدف باید به شکل ۱۴۰۵/۰۹/۳۰ باشد." });

        g.Title = input.Title!.Trim(); g.Weight = input.Weight;
        g.TargetValue = input.TargetValue; g.ActualValue = input.ActualValue;
        g.Unit = Cl(input.Unit, 20); g.DueDate = Cl(input.DueDate, 10);
        g.MeasureNote = Cl(input.MeasureNote, 200);
        g.AchievementPercent = HrPerformanceEngine.AchievementOf(g.TargetValue, g.ActualValue);
        g.Status = "بسته‌شده";
        await _db.SaveChangesAsync(ct);
        return Ok(new { g.Id, g.AchievementPercent });
    }

    [HttpDelete("goals/{id:int}")]
    public async Task<IActionResult> DeleteGoal(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var g = await _db.HrmPrfGoals.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (g == null) return NotFound(new { message = "هدف یافت نشد." });
        if (await CycleLockedAsync(g.CycleId, ct) is { } locked) return locked;
        _db.HrmPrfGoals.Remove(g);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ برنامه‌های توسعه
    public sealed record PlanUpdateInput(int Progress, string? Status, string? Owner,
        string? StartDate, string? EndDate, string? Title);

    private static readonly string[] PlanStatuses = { "در جریان", "تکمیل‌شده", "متوقف", "لغو‌شده" };

    [HttpPut("plans/{id:int}")]
    public async Task<IActionResult> UpdatePlan(int id, [FromBody] PlanUpdateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var p = await _db.HrmPrfPlans.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p == null) return NotFound(new { message = "برنامه یافت نشد." });
        if (input.Progress is < 0 or > 100) return BadRequest(new { message = "درصد پیشرفت باید بین ۰ تا ۱۰۰ باشد." });
        var status = string.IsNullOrWhiteSpace(input.Status) ? p.Status : input.Status!.Trim();
        if (!PlanStatuses.Contains(status))
            return BadRequest(new { message = "وضعیت برنامه باید یکی از: " + string.Join("، ", PlanStatuses) + " باشد." });
        if (!string.IsNullOrWhiteSpace(input.StartDate) && !IsJalaliDate(input.StartDate))
            return BadRequest(new { message = "تاریخ شروع برنامه معتبر نیست (نمونه: ۱۴۰۵/۰۹/۰۱)." });
        if (!string.IsNullOrWhiteSpace(input.EndDate) && !IsJalaliDate(input.EndDate))
            return BadRequest(new { message = "تاریخ پایان برنامه معتبر نیست (نمونه: ۱۴۰۵/۱۲/۰۱)." });

        if (!string.IsNullOrWhiteSpace(input.Title)) p.Title = Cl(input.Title, 160)!;
        p.Progress = input.Progress;
        p.Status = input.Progress >= 100 ? "تکمیل‌شده" : status;
        if (p.Status == "تکمیل‌شده") p.Progress = 100;
        p.Owner = Cl(input.Owner, 80) ?? p.Owner;
        if (!string.IsNullOrWhiteSpace(input.StartDate)) p.StartDate = input.StartDate!.Trim();
        if (!string.IsNullOrWhiteSpace(input.EndDate)) p.EndDate = input.EndDate!.Trim();
        await _db.SaveChangesAsync(ct);
        return Ok(new { p.Id, p.Progress, p.Status });
    }

    [HttpDelete("plans/{id:int}")]
    public async Task<IActionResult> DeletePlan(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var p = await _db.HrmPrfPlans.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p == null) return NotFound(new { message = "برنامه یافت نشد." });
        _db.HrmPrfPlans.Remove(p);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ فرهنگ شایستگی
    public sealed record CompetencyInput(string? Code, string? Title, string? Category,
        int RequiredLevel, bool IsCore, string? Description);

    [HttpPost("competencies")]
    public async Task<IActionResult> AddCompetency([FromBody] CompetencyInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.Title))
            return BadRequest(new { message = "کد و عنوان شایستگی الزامی است." });
        if (input.RequiredLevel is < 1 or > 5) return BadRequest(new { message = "سطح مورد انتظار باید بین ۱ تا ۵ باشد." });
        var code = input.Code!.Trim();
        if (await _db.HrmPrfCompetencies.AnyAsync(x => x.Code == code, ct))
            return Conflict(new { message = "شایستگی‌ای با این کد قبلاً ثبت شده است." });

        var c = new HrmPrfCompetency
        {
            Code = code, Title = input.Title!.Trim(), Category = Cl(input.Category, 30) ?? "عمومی",
            RequiredLevel = input.RequiredLevel, IsCore = input.IsCore, Description = Cl(input.Description, 300)
        };
        _db.HrmPrfCompetencies.Add(c);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { c.Id, c.Code });
    }

    [HttpPut("competencies/{id:int}")]
    public async Task<IActionResult> UpdateCompetency(int id, [FromBody] CompetencyInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var c = await _db.HrmPrfCompetencies.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound(new { message = "شایستگی یافت نشد." });
        if (string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.Title))
            return BadRequest(new { message = "کد و عنوان شایستگی الزامی است." });
        if (input.RequiredLevel is < 1 or > 5) return BadRequest(new { message = "سطح مورد انتظار باید بین ۱ تا ۵ باشد." });
        var code = input.Code!.Trim();
        if (await _db.HrmPrfCompetencies.AnyAsync(x => x.Code == code && x.Id != id, ct))
            return Conflict(new { message = "شایستگی دیگری با این کد وجود دارد." });

        if (!string.Equals(c.Code, code, StringComparison.Ordinal))
        {
            // تغییر کد باید به سنجش‌های ثبت‌شده آبشار شود تا داده یتیم نماند
            var assessments = await _db.HrmPrfPersonCompetencies.Where(x => x.CompetencyCode == c.Code).ToListAsync(ct);
            foreach (var a in assessments) a.CompetencyCode = code;
        }
        c.Code = code; c.Title = input.Title!.Trim();
        c.Category = Cl(input.Category, 30) ?? c.Category;
        c.RequiredLevel = input.RequiredLevel; c.IsCore = input.IsCore;
        c.Description = Cl(input.Description, 300);
        await _db.SaveChangesAsync(ct);
        return Ok(new { c.Id, c.Code });
    }

    [HttpDelete("competencies/{id:int}")]
    public async Task<IActionResult> DeleteCompetency(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var c = await _db.HrmPrfCompetencies.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound(new { message = "شایستگی یافت نشد." });
        if (await _db.HrmPrfPersonCompetencies.AnyAsync(x => x.CompetencyCode == c.Code, ct))
            return Conflict(new { message = "برای این شایستگی سنجش پرسنل ثبت شده است؛ حذف مجاز نیست." });
        _db.HrmPrfCompetencies.Remove(c);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ سنجش سطح شایستگی پرسنل
    public sealed record PersonCompInput(string? CompetencyCode, int CurrentLevel, int TargetLevel,
        string? AssessedAt, string? Source);

    [HttpPut("person/{personId:int}/competencies")]
    public async Task<IActionResult> SavePersonCompetencies(int personId, [FromBody] List<PersonCompInput> input,
        CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (!await PersonExistsAsync(personId, ct)) return NotFound(new { message = "پرسنل یافت نشد." });
        if (input == null || input.Count == 0) return BadRequest(new { message = "حداقل یک شایستگی لازم است." });

        var codes = await _db.HrmPrfCompetencies.AsNoTracking().Select(x => x.Code).ToListAsync(ct);
        foreach (var i in input)
        {
            if (string.IsNullOrWhiteSpace(i.CompetencyCode) || !codes.Contains(i.CompetencyCode.Trim()))
                return BadRequest(new { message = $"کد شایستگی «{i.CompetencyCode}» معتبر نیست." });
            if (i.CurrentLevel is < 1 or > 5) return BadRequest(new { message = "سطح فعلی باید بین ۱ تا ۵ باشد." });
            if (i.TargetLevel is < 1 or > 5) return BadRequest(new { message = "سطح هدف باید بین ۱ تا ۵ باشد." });
            if (!string.IsNullOrWhiteSpace(i.AssessedAt) && !IsJalaliDate(i.AssessedAt))
                return BadRequest(new { message = "تاریخ سنجش باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        }

        var existing = await _db.HrmPrfPersonCompetencies.Where(x => x.PersonId == personId).ToListAsync(ct);
        var created = 0; var updated = 0;
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        foreach (var i in input)
        {
            var code = i.CompetencyCode!.Trim();
            var row = existing.FirstOrDefault(x => x.CompetencyCode == code);
            if (row == null)
            {
                row = new HrmPrfPersonCompetency { PersonId = personId, CompetencyCode = code };
                _db.HrmPrfPersonCompetencies.Add(row);
                created++;
            }
            else updated++;
            row.CurrentLevel = i.CurrentLevel;
            row.TargetLevel = i.TargetLevel;
            row.AssessedAt = string.IsNullOrWhiteSpace(i.AssessedAt) ? today : i.AssessedAt!.Trim();
            row.Source = Cl(i.Source, 40) ?? "ثبت دستی";
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { personId, created, updated, total = created + updated });
    }

    // ------------------------------------------------------------------ جلسهٔ بازخورد
    public sealed record ReviewInput(int EvaluationId, string? Kind, string? MeetingDate, string? Summary,
        string? EvaluatorName);

    [HttpPost("reviews")]
    public async Task<IActionResult> AddReview([FromBody] ReviewInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var ev = await _db.HrmPrfEvaluations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == input.EvaluationId, ct);
        if (ev == null) return NotFound(new { message = "ارزیابی یافت نشد." });
        if (!IsJalaliDate(input.MeetingDate))
            return BadRequest(new { message = "تاریخ جلسه باید به شکل ۱۴۰۵/۰۹/۱۵ باشد." });
        if (string.IsNullOrWhiteSpace(input.Summary))
            return BadRequest(new { message = "خلاصهٔ جلسه الزامی است." });

        var r = new HrmPrfReview
        {
            EvaluationId = input.EvaluationId, Kind = Cl(input.Kind, 30) ?? "بازخورد",
            MeetingDate = input.MeetingDate!.Trim(), Summary = Cl(input.Summary, 400),
            EvaluatorName = Cl(input.EvaluatorName, 80), Status = "ثبت‌شده"
        };
        _db.HrmPrfReviews.Add(r);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { r.Id });
    }

    [HttpPut("reviews/{id:int}")]
    public async Task<IActionResult> UpdateReview(int id, [FromBody] ReviewInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var r = await _db.HrmPrfReviews.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r == null) return NotFound(new { message = "جلسه یافت نشد." });
        if (!IsJalaliDate(input.MeetingDate))
            return BadRequest(new { message = "تاریخ جلسه باید به شکل ۱۴۰۵/۰۹/۱۵ باشد." });
        if (string.IsNullOrWhiteSpace(input.Summary))
            return BadRequest(new { message = "خلاصهٔ جلسه الزامی است." });
        r.Kind = Cl(input.Kind, 30) ?? r.Kind; r.MeetingDate = input.MeetingDate!.Trim();
        r.Summary = Cl(input.Summary, 400); r.EvaluatorName = Cl(input.EvaluatorName, 80);
        await _db.SaveChangesAsync(ct);
        return Ok(new { r.Id });
    }
}
