using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// فاز ۱۲ منابع انسانی — تحلیل استعداد و هوش مصنوعی (جدول‌های Hrm_AIT_*).
/// مدل، ویژگی، پیش‌بینی ترک خدمت و عوامل مؤثر، جانشین‌پروری، مسیر شغلی،
/// شکاف مهارتی، توصیهٔ اقدام، اجرای مدل و سناریوی شبیه‌سازی.
/// منطق امتیازدهی در <see cref="HrTalentAiEngine"/> و گردآوری داده در
/// <see cref="HrTalentAiScorer"/> است — هیچ سرویس بیرونی فراخوانی نمی‌شود.
/// </summary>
[ApiController]
[Route("api/hrm/[controller]")]
public class HrTalentAiController : HrmControllerBase
{
    public HrTalentAiController(HrmDbContext db, AppDbContext rbacDb) : base(db, rbacDb) { }

    private Task<IActionResult?> DenyWriteAsync(string action) => DenyHrmWriteAsync("TalentAi", action);

    // ------------------------------------------------------------------ خلاصه
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var models = await _db.HrmAitModels.AsNoTracking().ToListAsync(ct);
        if (models.Count == 0) return Ok(new { hasData = false });

        var predictions = await _db.HrmAitPredictions.AsNoTracking().ToListAsync(ct);
        var features = await _db.HrmAitFeatures.AsNoTracking().ToListAsync(ct);
        var successions = await _db.HrmAitSuccessions.AsNoTracking().ToListAsync(ct);
        var careerPaths = await _db.HrmAitCareerPaths.AsNoTracking().ToListAsync(ct);
        var gaps = await _db.HrmAitSkillGaps.AsNoTracking().ToListAsync(ct);
        var recs = await _db.HrmAitRecommendations.AsNoTracking().ToListAsync(ct);
        var runs = await _db.HrmAitRuns.AsNoTracking().ToListAsync(ct);
        var scenarios = await _db.HrmAitScenarios.AsNoTracking().ToListAsync(ct);

        var churn = predictions.Where(p => p.ModelCode == "AIT-CHURN").ToList();
        var avgRisk = churn.Count > 0 ? (int)Math.Round(churn.Average(x => (double)x.RiskScore), MidpointRounding.AwayFromZero) : 0;
        var bands = churn.GroupBy(x => x.RiskBand)
            .Select(g => new
            {
                band = g.Key, count = g.Count(),
                cls = HrTalentAiEngine.BandClass(g.Key), icon = HrTalentAiEngine.BandIcon(g.Key)
            })
            .OrderByDescending(x => x.count).ToList();

        var readyNow = successions.Count(x => x.ReadinessBand == HrTalentAiEngine.ReadyNow);
        var critical = churn.Count(x => x.RiskBand == HrTalentAiEngine.BandCritical);

        return Ok(new
        {
            hasData = true,
            models = new
            {
                total = models.Count,
                active = models.Count(x => x.Status == "فعال"),
                trial = models.Count(x => x.Status == "آزمایشی"),
                retired = models.Count(x => x.Status == "بازنشسته"),
                bestAccuracy = models.Where(x => x.Status != "بازنشسته").Select(x => x.Accuracy).DefaultIfEmpty(0).Max(),
                items = models.OrderBy(x => x.Code).Select(x => new
                {
                    x.Id, x.Code, x.Title, x.Kind, x.Version, x.Algorithm, x.Status, x.TrainedAt,
                    x.SampleSize, x.Accuracy, x.Mae, x.HorizonMonths, x.Note,
                    statusClass = x.Status == "فعال" ? "ait-ok" : x.Status == "آزمایشی" ? "ait-good" : "ait-wait"
                })
            },
            churn = new
            {
                scored = churn.Count, avgRisk, critical,
                high = churn.Count(x => x.RiskBand == HrTalentAiEngine.BandHigh),
                medium = churn.Count(x => x.RiskBand == HrTalentAiEngine.BandMedium),
                low = churn.Count(x => x.RiskBand == HrTalentAiEngine.BandLow),
                rising = churn.Count(x => x.Trend == "صعودی"),
                avgConfidence = churn.Count > 0
                    ? (int)Math.Round(churn.Average(x => (double)x.Confidence), MidpointRounding.AwayFromZero) : 0,
                bands
            },
            features = new
            {
                total = features.Count,
                active = features.Count(x => x.IsActive),
                topCode = features.Where(x => x.IsActive).OrderByDescending(x => x.Weight).Select(x => x.Code).FirstOrDefault() ?? "",
                topTitle = features.Where(x => x.IsActive).OrderByDescending(x => x.Weight).Select(x => x.Title).FirstOrDefault() ?? "",
                weightSum = features.Where(x => x.IsActive).Sum(x => x.Weight)
            },
            succession = new
            {
                total = successions.Count,
                positions = successions.Select(x => x.PositionId).Distinct().Count(),
                readyNow,
                approved = successions.Count(x => x.Status == "تأییدشده"),
                criticalPositions = successions.Where(x => x.Criticality == "بحرانی").Select(x => x.PositionId).Distinct().Count()
            },
            career = new
            {
                total = careerPaths.Count,
                accepted = careerPaths.Count(x => x.Status == "پذیرفته"),
                avgFit = careerPaths.Count > 0
                    ? (int)Math.Round(careerPaths.Average(x => (double)x.FitScore), MidpointRounding.AwayFromZero) : 0
            },
            skills = new
            {
                total = gaps.Count,
                high = gaps.Count(x => x.Priority == "بالا"),
                persons = gaps.Select(x => x.PersonId).Distinct().Count(),
                avgGap = gaps.Count > 0 ? Math.Round(gaps.Average(x => (double)x.Gap), 1) : 0
            },
            recommends = new
            {
                total = recs.Count,
                open = recs.Count(x => x.Status == "پیشنهادی"),
                accepted = recs.Count(x => x.Status == "پذیرفته"),
                running = recs.Count(x => x.Status == "در حال اجرا"),
                rejected = recs.Count(x => x.Status == "ردشده")
            },
            runs = new
            {
                total = runs.Count,
                success = runs.Count(x => x.Status == "موفق"),
                failed = runs.Count(x => x.Status == "ناموفق"),
                lastAt = runs.OrderByDescending(x => x.RunAt).Select(x => x.RunAt).FirstOrDefault()
            },
            scenarios = new
            {
                total = scenarios.Count,
                selected = scenarios.Count(x => x.Status == "منتخب"),
                best = scenarios.OrderByDescending(x => x.RetentionGain).Select(x => x.Title).FirstOrDefault(),
                bestGain = scenarios.Select(x => x.RetentionGain).DefaultIfEmpty(0).Max()
            }
        });
    }

    // ------------------------------------------------------------------ مدل‌ها و ویژگی‌ها
    [HttpGet("models")]
    public async Task<IActionResult> Models(CancellationToken ct)
    {
        var rows = await _db.HrmAitModels.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct);
        return Ok(rows.Select(x => new
        {
            x.Id, x.Code, x.Title, x.Kind, x.Version, x.Algorithm, x.Status, x.TrainedAt,
            x.SampleSize, x.Accuracy, x.Mae, x.HorizonMonths, x.Note,
            statusClass = x.Status == "فعال" ? "ait-ok" : x.Status == "آزمایشی" ? "ait-good" : "ait-wait",
            kindIcon = x.Kind switch
            {
                "ترک خدمت" => "📉",
                "جانشین‌پروری" => "🧬",
                "مسیر شغلی" => "🪜",
                _ => "🎯"
            }
        }));
    }

    [HttpGet("features")]
    public async Task<IActionResult> Features(CancellationToken ct)
    {
        var rows = await _db.HrmAitFeatures.AsNoTracking().OrderByDescending(x => x.Weight).ToListAsync(ct);
        var maxWeight = rows.Count > 0 ? rows.Max(x => x.Weight) : 1m;
        return Ok(rows.Select(x => new
        {
            x.Id, x.Code, x.Title, x.Category, x.Source, x.Weight, x.Importance, x.Direction, x.IsActive, x.Note,
            percent = maxWeight > 0 ? (int)Math.Round(x.Weight * 100m / maxWeight, MidpointRounding.AwayFromZero) : 0
        }));
    }

    // ------------------------------------------------------------------ پیش‌بینی ترک خدمت
    [HttpGet("predictions")]
    public async Task<IActionResult> Predictions(CancellationToken ct)
    {
        var rows = await _db.HrmAitPredictions.AsNoTracking()
            .Where(x => x.ModelCode == "AIT-CHURN").OrderByDescending(x => x.RiskScore).ToListAsync(ct);
        if (rows.Count == 0) return Ok(Array.Empty<object>());

        var names = await PersonMapAsync(ct);
        var factors = await _db.HrmAitScoreFactors.AsNoTracking().ToListAsync(ct);
        var featureTitles = await _db.HrmAitFeatures.AsNoTracking().ToDictionaryAsync(f => f.Code, f => f.Title, ct);

        return Ok(rows.Select(x =>
        {
            var n = names.TryGetValue(x.PersonId, out var ni) ? ni : new PersonInfo("—", "—", "—", "—");
            return new
            {
                x.Id, x.PersonId, x.ModelCode, x.RiskScore, x.RiskBand, x.Confidence, x.HorizonMonths,
                x.TopFactorCode,
                topFactorTitle = featureTitles.GetValueOrDefault(x.TopFactorCode, x.TopFactorCode),
                x.Trend, x.PreviousScore, x.PredictedAt, x.ActionKind, x.Note,
                personName = n.Name, personnelCode = n.Code, positionTitle = n.Position, unitName = n.Unit,
                bandClass = HrTalentAiEngine.BandClass(x.RiskBand),
                bandIcon = HrTalentAiEngine.BandIcon(x.RiskBand),
                trendIcon = HrTalentAiEngine.TrendIcon(x.Trend),
                delta = x.RiskScore - x.PreviousScore,
                factors = factors.Where(f => f.PredictionId == x.Id)
                    .OrderByDescending(f => Math.Abs(f.Contribution))
                    .Select(f => new
                    {
                        f.FactorCode, f.Title, f.ObservedValue, f.Contribution, f.Effect, f.Explanation
                    }).ToList()
            };
        }));
    }

    [HttpGet("person/{personId:int}")]
    public async Task<IActionResult> Person(int personId, CancellationToken ct)
    {
        var prediction = await _db.HrmAitPredictions.AsNoTracking()
            .Where(x => x.PersonId == personId && x.ModelCode == "AIT-CHURN")
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (prediction == null) return NotFound(new { message = "برای این پرسنل پیش‌بینی ثبت نشده است" });

        var names = await PersonMapAsync(ct);
        var n = names.TryGetValue(personId, out var pi) ? pi : new PersonInfo("—", "—", "—", "—");
        var factors = await _db.HrmAitScoreFactors.AsNoTracking()
            .Where(f => f.PredictionId == prediction.Id).OrderByDescending(f => Math.Abs(f.Contribution)).ToListAsync(ct);
        var gaps = await _db.HrmAitSkillGaps.AsNoTracking().Where(g => g.PersonId == personId).ToListAsync(ct);
        var recs = await _db.HrmAitRecommendations.AsNoTracking().Where(r => r.PersonId == personId).ToListAsync(ct);
        var path = await _db.HrmAitCareerPaths.AsNoTracking().Where(p => p.PersonId == personId).ToListAsync(ct);
        var succ = await _db.HrmAitSuccessions.AsNoTracking().Where(s => s.CandidatePersonId == personId).ToListAsync(ct);

        return Ok(new
        {
            personId, personName = n.Name, personnelCode = n.Code, positionTitle = n.Position, unitName = n.Unit,
            prediction = new
            {
                prediction.Id, prediction.RiskScore, prediction.RiskBand, prediction.Confidence,
                prediction.HorizonMonths, prediction.Trend, prediction.PreviousScore, prediction.PredictedAt,
                prediction.ActionKind, prediction.Note,
                bandClass = HrTalentAiEngine.BandClass(prediction.RiskBand),
                bandIcon = HrTalentAiEngine.BandIcon(prediction.RiskBand),
                trendIcon = HrTalentAiEngine.TrendIcon(prediction.Trend)
            },
            factors = factors.Select(f => new { f.FactorCode, f.Title, f.ObservedValue, f.Contribution, f.Effect, f.Explanation }),
            skillGaps = gaps.Select(g => new { g.SkillCode, g.Title, g.CurrentLevel, g.RequiredLevel, g.Gap, g.Priority, g.Source, g.Suggestion }),
            recommendations = recs.Select(r => new { r.Id, r.Kind, r.Title, r.Detail, r.Priority, r.ImpactScore, r.EffortScore, r.Status, r.DueDate, r.Owner }),
            careerPaths = path.Select(p => new { p.Id, p.FromPosition, p.TargetPosition, p.Step, p.FitScore, p.MonthsToReady, p.RequiredSkills, p.Rationale, p.Status }),
            successions = succ.Select(s => new { s.Id, s.PositionTitle, s.Rank, s.ReadinessScore, s.ReadinessBand, s.Criticality, s.Status })
        });
    }

    // ------------------------------------------------------------------ جانشین‌پروری
    [HttpGet("successions")]
    public async Task<IActionResult> Successions(CancellationToken ct)
    {
        var rows = await _db.HrmAitSuccessions.AsNoTracking()
            .OrderBy(x => x.PositionId).ThenBy(x => x.Rank).ToListAsync(ct);
        if (rows.Count == 0) return Ok(Array.Empty<object>());

        var names = await PersonMapAsync(ct);
        return Ok(rows.Select(x =>
        {
            var c = names.TryGetValue(x.CandidatePersonId, out var ci) ? ci : new PersonInfo("—", "—", "—", "—");
            var holder = x.CurrentHolderPersonId.HasValue && names.TryGetValue(x.CurrentHolderPersonId.Value, out var hi)
                ? hi : null;
            return new
            {
                x.Id, x.PositionId, x.PositionTitle, x.CandidatePersonId, x.Rank, x.ReadinessScore, x.ReadinessBand,
                x.Criticality, x.GapSummary, x.Status,
                candidateName = c.Name, candidateCode = c.Code,
                holderName = holder?.Name ?? "—",
                bandClass = HrTalentAiEngine.BandClass(x.ReadinessBand),
                bandIcon = HrTalentAiEngine.BandIcon(x.ReadinessBand),
                criticalityClass = x.Criticality == "بحرانی" ? "ait-bad" : x.Criticality == "بالا" ? "ait-warn" : "ait-mid"
            };
        }));
    }

    // ------------------------------------------------------------------ مسیر شغلی
    [HttpGet("careerpaths")]
    public async Task<IActionResult> CareerPaths(CancellationToken ct)
    {
        var rows = await _db.HrmAitCareerPaths.AsNoTracking().OrderByDescending(x => x.FitScore).ToListAsync(ct);
        if (rows.Count == 0) return Ok(Array.Empty<object>());
        var names = await PersonMapAsync(ct);
        return Ok(rows.Select(x =>
        {
            var n = names.TryGetValue(x.PersonId, out var ni) ? ni : new PersonInfo("—", "—", "—", "—");
            return new
            {
                x.Id, x.PersonId, x.FromPosition, x.TargetPosition, x.Step, x.FitScore, x.MonthsToReady,
                x.RequiredSkills, x.Rationale, x.Status,
                personName = n.Name, personnelCode = n.Code,
                fitClass = x.FitScore >= 75 ? "ait-ok" : x.FitScore >= 55 ? "ait-mid" : "ait-warn"
            };
        }));
    }

    // ------------------------------------------------------------------ شکاف مهارتی
    [HttpGet("skillgaps")]
    public async Task<IActionResult> SkillGaps(CancellationToken ct)
    {
        var rows = await _db.HrmAitSkillGaps.AsNoTracking()
            .OrderByDescending(x => x.Gap).ThenBy(x => x.PersonId).ToListAsync(ct);
        if (rows.Count == 0) return Ok(Array.Empty<object>());
        var names = await PersonMapAsync(ct);
        return Ok(rows.Select(x =>
        {
            var n = names.TryGetValue(x.PersonId, out var ni) ? ni : new PersonInfo("—", "—", "—", "—");
            return new
            {
                x.Id, x.PersonId, x.SkillCode, x.Title, x.CurrentLevel, x.RequiredLevel, x.Gap, x.Priority, x.Source, x.Suggestion,
                personName = n.Name, personnelCode = n.Code,
                priorityClass = x.Priority == "بالا" ? "ait-bad" : x.Priority == "متوسط" ? "ait-warn" : "ait-mid",
                coverage = x.RequiredLevel > 0
                    ? Math.Min(100, (int)Math.Round(Math.Min(x.CurrentLevel, x.RequiredLevel) * 100m / x.RequiredLevel, MidpointRounding.AwayFromZero))
                    : 0
            };
        }));
    }

    // ------------------------------------------------------------------ توصیه‌ها
    [HttpGet("recommendations")]
    public async Task<IActionResult> Recommendations(CancellationToken ct)
    {
        var rows = await _db.HrmAitRecommendations.AsNoTracking()
            .OrderBy(x => x.Status).ThenByDescending(x => x.ImpactScore).ToListAsync(ct);
        if (rows.Count == 0) return Ok(Array.Empty<object>());
        var names = await PersonMapAsync(ct);
        return Ok(rows.Select(x =>
        {
            var n = names.TryGetValue(x.PersonId, out var ni) ? ni : new PersonInfo("—", "—", "—", "—");
            return new
            {
                x.Id, x.PersonId, x.Kind, x.Title, x.Detail, x.Priority, x.ImpactScore, x.EffortScore,
                x.Status, x.CreatedAt, x.DueDate, x.Owner,
                personName = n.Name, personnelCode = n.Code,
                priorityClass = x.Priority == "بحرانی" ? "ait-bad" : x.Priority == "بالا" ? "ait-warn" : "ait-mid",
                statusClass = x.Status == "پذیرفته" ? "ait-ok" : x.Status == "در حال اجرا" ? "ait-good"
                            : x.Status == "ردشده" ? "ait-wait" : "ait-mid",
                kindIcon = x.Kind switch
                {
                    "ماندگاری" => "🤝",
                    "توسعه" => "🌱",
                    "آموزش" => "🎓",
                    "جانشینی" => "🧬",
                    _ => "🪜"
                }
            };
        }));
    }

    // ------------------------------------------------------------------ اجراها و سناریوها
    [HttpGet("runs")]
    public async Task<IActionResult> Runs(CancellationToken ct)
    {
        var rows = await _db.HrmAitRuns.AsNoTracking().OrderByDescending(x => x.RunAt).ToListAsync(ct);
        var models = await _db.HrmAitModels.AsNoTracking().ToDictionaryAsync(m => m.Code, m => m.Title, ct);
        return Ok(rows.Select(x => new
        {
            x.Id, x.ModelCode, modelTitle = models.GetValueOrDefault(x.ModelCode, x.ModelCode),
            x.RunAt, x.DurationSeconds, x.RecordsScored, x.DriftPercent, x.Status, x.Trigger, x.RunBy, x.Note,
            statusClass = x.Status == "موفق" ? "ait-ok" : x.Status == "متوقف" ? "ait-warn" : "ait-bad",
            driftClass = x.DriftPercent >= 10 ? "ait-warn" : "ait-mid"
        }));
    }

    [HttpGet("scenarios")]
    public async Task<IActionResult> Scenarios(CancellationToken ct)
    {
        var rows = await _db.HrmAitScenarios.AsNoTracking().OrderByDescending(x => x.RetentionGain).ToListAsync(ct);
        return Ok(rows.Select(x => new
        {
            x.Id, x.Title, x.Kind, x.SalaryRaisePercent, x.OvertimeCutPercent, x.TrainingHours,
            x.BaseAvgRisk, x.SimulatedAvgRisk, x.AffectedCount, x.CostEstimate, x.RetentionGain,
            x.Status, x.CreatedAt, x.CreatedBy, x.Note,
            drop = x.BaseAvgRisk - x.SimulatedAvgRisk,
            statusClass = x.Status == "منتخب" ? "ait-ok" : x.Status == "بایگانی" ? "ait-wait" : "ait-mid"
        }));
    }

    // ------------------------------------------------------------------ نقشهٔ راه

    // ------------------------------------------------------------------ اجرای دوبارهٔ مدل
    [HttpPost("predictions/recalc")]
    public async Task<IActionResult> Recalc([FromBody] RecalcRequest? req, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var scores = await HrTalentAiScorer.ScoreAsync(_db, ct);
        if (scores.Count == 0) return BadRequest(new { message = "دادهٔ پرسنلی برای امتیازدهی وجود ندارد" });

        var predictions = await _db.HrmAitPredictions.Where(x => x.ModelCode == "AIT-CHURN").ToListAsync(ct);
        var byPerson = predictions.GroupBy(x => x.PersonId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First());
        var stamp = HrmPersianCalendar.TodayTime();

        foreach (var s in scores)
        {
            if (!byPerson.TryGetValue(s.PersonId, out var row)) continue;
            row.RiskScore = s.RiskScore;
            row.RiskBand = s.RiskBand;
            row.Confidence = s.Confidence;
            row.TopFactorCode = s.TopFactorCode;
            row.Trend = s.Trend;
            row.PreviousScore = s.PreviousScore;
            row.ActionKind = s.ActionKind;
            row.PredictedAt = stamp;
        }

        var ids = predictions.Select(x => x.Id).ToList();
        var oldFactors = await _db.HrmAitScoreFactors.Where(f => ids.Contains(f.PredictionId)).ToListAsync(ct);
        _db.HrmAitScoreFactors.RemoveRange(oldFactors);

        var newFactors = new List<HrmAitScoreFactor>();
        foreach (var s in scores)
        {
            if (!byPerson.TryGetValue(s.PersonId, out var row)) continue;
            foreach (var f in s.Factors.Take(4))
            {
                newFactors.Add(new HrmAitScoreFactor
                {
                    PredictionId = row.Id, FactorCode = f.Code, Title = f.Title, ObservedValue = f.ObservedValue,
                    Contribution = f.Contribution, Effect = f.Increases ? "افزایش‌دهنده" : "کاهش‌دهنده",
                    Explanation = f.Explanation
                });
            }
        }
        _db.HrmAitScoreFactors.AddRange(newFactors);

        var avg = (int)Math.Round(scores.Average(x => (double)x.RiskScore), MidpointRounding.AwayFromZero);
        var run = new HrmAitRun
        {
            ModelCode = "AIT-CHURN", RunAt = stamp, DurationSeconds = 12, RecordsScored = scores.Count,
            DriftPercent = 1, Status = "موفق", Trigger = "دستی",
            RunBy = string.IsNullOrWhiteSpace(req?.RunBy) ? "کاربر جاری" : req!.RunBy,
            Note = $"بازاجرا از صفحهٔ تحلیل استعداد — میانگین خطر {avg}"
        };
        _db.HrmAitRuns.Add(run);
        await _db.SaveChangesAsync(ct);

        return Ok(new
        {
            runId = run.Id, runAt = run.RunAt, recordsScored = run.RecordsScored, avgRisk = avg,
            critical = scores.Count(x => x.RiskBand == HrTalentAiEngine.BandCritical),
            high = scores.Count(x => x.RiskBand == HrTalentAiEngine.BandHigh),
            status = run.Status
        });
    }

    // ------------------------------------------------------------------ تصمیم‌ها
    [HttpPost("recommendations/{id:int}/decide")]
    public async Task<IActionResult> DecideRecommendation(int id, [FromBody] DecisionRequest req, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAitRecommendations.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "توصیه یافت نشد" });
        var allowed = new[] { "پذیرفته", "ردشده", "در حال اجرا", "پیشنهادی" };
        if (!allowed.Contains(req.Decision)) return BadRequest(new { message = "وضعیت نامعتبر است" });
        row.Status = req.Decision;
        if (!string.IsNullOrWhiteSpace(req.Owner)) row.Owner = req.Owner;
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Status, row.Owner });
    }

    [HttpPost("successions/{id:int}/decide")]
    public async Task<IActionResult> DecideSuccession(int id, [FromBody] DecisionRequest req, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAitSuccessions.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "ردیف جانشین‌پروری یافت نشد" });
        var allowed = new[] { "تأییدشده", "ردشده", "در حال توسعه", "پیشنهادی" };
        if (!allowed.Contains(req.Decision)) return BadRequest(new { message = "وضعیت نامعتبر است" });
        row.Status = req.Decision;
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Status });
    }

    [HttpPost("careerpaths/{id:int}/decide")]
    public async Task<IActionResult> DecideCareerPath(int id, [FromBody] DecisionRequest req, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAitCareerPaths.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "مسیر شغلی یافت نشد" });
        var allowed = new[] { "پذیرفته", "ردشده", "پیشنهادی" };
        if (!allowed.Contains(req.Decision)) return BadRequest(new { message = "وضعیت نامعتبر است" });
        row.Status = req.Decision;
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Status });
    }

    // ------------------------------------------------------------------ سناریو
    [HttpPost("scenarios")]
    public async Task<IActionResult> CreateScenario([FromBody] ScenarioRequest req, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(req.Title)) return BadRequest(new { message = "عنوان سناریو الزامی است" });
        if (req.SalaryRaisePercent < 0 || req.SalaryRaisePercent > 40) return BadRequest(new { message = "درصد افزایش حقوق باید بین ۰ تا ۴۰ باشد" });
        if (req.OvertimeCutPercent < 0 || req.OvertimeCutPercent > 100) return BadRequest(new { message = "درصد کاهش اضافه‌کاری نامعتبر است" });
        if (req.TrainingHours < 0 || req.TrainingHours > 120) return BadRequest(new { message = "ساعت آموزش باید بین ۰ تا ۱۲۰ باشد" });

        var predictions = await _db.HrmAitPredictions.AsNoTracking()
            .Where(x => x.ModelCode == "AIT-CHURN").ToListAsync(ct);
        if (predictions.Count == 0) return BadRequest(new { message = "پیش‌بینی موجود نیست؛ ابتدا مدل را اجرا کنید" });

        var employments = await _db.HrmEmpEmployments.AsNoTracking().Where(e => e.BaseSalary > 0).ToListAsync(ct);
        var salaries = employments.Select(e => (double)e.BaseSalary!.Value).OrderBy(v => v).ToList();
        var avgSalary = salaries.Count > 0 ? (decimal)salaries[salaries.Count / 2] : 250_000_000m;

        var avgRisk = (int)Math.Round(predictions.Average(x => (double)x.RiskScore), MidpointRounding.AwayFromZero);
        var affected = predictions.Count(x => x.RiskScore >= 30);
        var simulated = HrTalentAiEngine.ScenarioRisk(avgRisk, req.SalaryRaisePercent, req.OvertimeCutPercent, req.TrainingHours);

        var row = new HrmAitScenario
        {
            Title = req.Title.Trim(),
            Kind = string.IsNullOrWhiteSpace(req.Kind) ? "ترکیبی" : req.Kind!.Trim(),
            SalaryRaisePercent = req.SalaryRaisePercent,
            OvertimeCutPercent = req.OvertimeCutPercent,
            TrainingHours = req.TrainingHours,
            BaseAvgRisk = avgRisk,
            SimulatedAvgRisk = simulated,
            AffectedCount = affected,
            CostEstimate = HrTalentAiEngine.ScenarioCost(affected, req.SalaryRaisePercent, req.TrainingHours, avgSalary),
            RetentionGain = HrTalentAiEngine.RetentionGain(avgRisk, simulated),
            Status = "محاسبه‌شده",
            CreatedAt = HrmPersianCalendar.TodayTime(),
            CreatedBy = string.IsNullOrWhiteSpace(req.CreatedBy) ? "کاربر جاری" : req.CreatedBy,
            Note = req.Note
        };
        _db.HrmAitScenarios.Add(row);
        await _db.SaveChangesAsync(ct);

        return StatusCode(201, new
        {
            row.Id, row.Title, row.Kind, row.BaseAvgRisk, row.SimulatedAvgRisk,
            row.RetentionGain, row.AffectedCount, row.CostEstimate, row.Status
        });
    }

    [HttpPost("scenarios/{id:int}/select")]
    public async Task<IActionResult> SelectScenario(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAitScenarios.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "سناریو یافت نشد" });
        row.Status = "منتخب";
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Status });
    }

    [HttpPost("models/{id:int}/activate")]
    public async Task<IActionResult> ActivateModel(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmAitModels.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "مدل یافت نشد" });
        if (row.Status == "بازنشسته") return BadRequest(new { message = "مدل بازنشسته قابل فعال‌سازی نیست" });

        // در هر نوع، فقط یک مدل فعال می‌ماند
        var siblings = await _db.HrmAitModels.Where(x => x.Kind == row.Kind && x.Id != row.Id && x.Status == "فعال").ToListAsync(ct);
        foreach (var s in siblings) s.Status = "آزمایشی";
        row.Status = "فعال";
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Status, demoted = siblings.Select(s => s.Code).ToList() });
    }

    // ------------------------------------------------------------------ کمکی
    private sealed record PersonInfo(string Name, string Code, string Position, string Unit);

    private async Task<Dictionary<int, PersonInfo>> PersonMapAsync(CancellationToken ct)
    {
        var persons = await _db.HrmEmpPersons.AsNoTracking()
            .Select(p => new { p.Id, p.FirstName, p.LastName, p.PersonnelCode }).ToListAsync(ct);
        var employments = await _db.HrmEmpEmployments.AsNoTracking()
            .OrderByDescending(e => e.Id).ToListAsync(ct);
        var positions = await _db.HrmBasePositions.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Title, ct);
        var units = await _db.HrmBaseOrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var map = new Dictionary<int, PersonInfo>();
        foreach (var p in persons)
        {
            var emp = employments.FirstOrDefault(e => e.PersonId == p.Id);
            var posTitle = emp?.PositionId != null && positions.TryGetValue(emp.PositionId.Value, out var pt) ? pt : "—";
            var unitName = emp?.OrgUnitId != null && units.TryGetValue(emp.OrgUnitId.Value, out var un) ? un : "—";
            map[p.Id] = new PersonInfo($"{p.FirstName} {p.LastName}".Trim(), p.PersonnelCode, posTitle, unitName);
        }
        return map;
    }

    // ------------------------------------------------------------------ قراردادهای ورودی
    public sealed record DecisionRequest(string Decision, string? Owner, string? Note);
    public sealed record RecalcRequest(string? RunBy);
    public sealed record ScenarioRequest(
        string Title, string? Kind, decimal SalaryRaisePercent, decimal OvertimeCutPercent,
        int TrainingHours, string? CreatedBy, string? Note);
}
