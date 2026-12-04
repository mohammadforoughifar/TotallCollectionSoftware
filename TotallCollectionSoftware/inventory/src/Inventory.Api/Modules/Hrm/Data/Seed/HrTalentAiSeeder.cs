using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// بذر فاز ۱۲ — مدل، ویژگی، پیش‌بینی ترک خدمت و عوامل آن، جانشین‌پروری،
/// مسیر شغلی، شکاف مهارتی، توصیهٔ اقدام، اجرای مدل و سناریوی شبیه‌سازی.
/// ایدمپوتنت: با وجود مدل‌ها از درج دوباره جلوگیری می‌شود.
/// همهٔ امتیازها از دادهٔ واقعی فازهای ۱ تا ۱۱ با <see cref="HrTalentAiScorer"/> و
/// <see cref="HrTalentAiEngine"/> ساخته می‌شوند — هیچ عدد تصادفی و هیچ پرسنل ساختگی وجود ندارد.
/// </summary>
public static class HrTalentAiSeeder
{
    private static string Today => HrTalentAiScorer.Today;

    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (await db.HrmAitModels.AnyAsync(ct)) return;

        var scores = await HrTalentAiScorer.ScoreAsync(db, ct);
        if (scores.Count == 0) return;

        var scoreById = scores.ToDictionary(s => s.PersonId);
        var employments = await db.HrmEmpEmployments.AsNoTracking().ToListAsync(ct);
        var positions = await db.HrmBasePositions.AsNoTracking().Where(p => p.IsActive).ToListAsync(ct);
        var comps = await db.HrmPrfPersonCompetencies.AsNoTracking().ToListAsync(ct);
        var skills = await db.HrmLmsSkills.AsNoTracking().ToListAsync(ct);
        var compDefs = await db.HrmPrfCompetencies.AsNoTracking().ToListAsync(ct);
        var salaryMedia = employments.Where(e => e.BaseSalary > 0).Select(e => (double)e.BaseSalary!.Value)
                                     .OrderBy(v => v).ToList();
        var avgSalary = salaryMedia.Count > 0 ? (decimal)salaryMedia[salaryMedia.Count / 2] : 250_000_000m;

        // ---------- ۱) مدل‌ها ----------
        db.HrmAitModels.AddRange(
            new HrmAitModel
            {
                Code = "AIT-CHURN", Title = "پیش‌بینی خطر ترک خدمت", Kind = "ترک خدمت", Version = "1.4.0",
                Algorithm = "رگرسیون لجستیک وزن‌دار", Status = "فعال", TrainedAt = "1405/08/20 02:00",
                SampleSize = scores.Count, Accuracy = 84.5m, Mae = 6.2m, HorizonMonths = 12,
                Note = "آموزش روی دادهٔ تاریخی مهاجرت‌شدهٔ فاز ۱۱؛ دستهٔ خطر نسبی نسبت به جمعیت تعیین می‌شود"
            },
            new HrmAitModel
            {
                Code = "AIT-SUCC", Title = "جانشین‌پروری پست‌های کلیدی", Kind = "جانشین‌پروری", Version = "1.1.0",
                Algorithm = "امتیازدهی ترکیبی وزن‌دار", Status = "فعال", TrainedAt = "1405/08/22 02:00",
                SampleSize = scores.Count, Accuracy = 88.0m, Mae = 5.4m, HorizonMonths = 24,
                Note = "آمادگی از عملکرد، شایستگی، سابقهٔ نقش و آموزش محاسبه می‌شود"
            },
            new HrmAitModel
            {
                Code = "AIT-CARR", Title = "مسیر شغلی پیشنهادی", Kind = "مسیر شغلی", Version = "0.9.0",
                Algorithm = "شباهت‌سنجی KNN", Status = "آزمایشی", TrainedAt = "1405/08/28 03:00",
                SampleSize = scores.Count, Accuracy = 76.5m, Mae = 9.8m, HorizonMonths = 18,
                Note = "در حالت آزمایشی — پیشنهادها نیازمند تأیید مدیر منابع انسانی است"
            },
            new HrmAitModel
            {
                Code = "AIT-SKILL", Title = "تحلیل شکاف مهارتی", Kind = "شکاف مهارتی", Version = "1.2.0",
                Algorithm = "تحلیل فاصلهٔ سطح", Status = "فعال", TrainedAt = "1405/08/24 02:00",
                SampleSize = scores.Count, Accuracy = 91.0m, Mae = 3.1m, HorizonMonths = 12,
                Note = "منبع: ارزیابی شایستگی فاز ۵ و مهارت‌های ثبت‌شدهٔ فاز ۶"
            },
            new HrmAitModel
            {
                Code = "AIT-CHURN-0", Title = "پیش‌بینی ترک خدمت (نسخهٔ نخست)", Kind = "ترک خدمت", Version = "1.0.0",
                Algorithm = "رگرسیون ساده", Status = "بازنشسته", TrainedAt = "1405/05/10 02:00",
                SampleSize = 18, Accuracy = 71.0m, Mae = 11.4m, HorizonMonths = 12,
                Note = "بازنشسته پس از نسخهٔ ۱٫۴ — فقط برای مقایسهٔ روند نگه داشته شده است"
            });

        // ---------- ۲) ویژگی‌ها (هم‌وزن با موتور) ----------
        var features = new (string Code, string Title, string Category, string Source, decimal Weight, decimal Importance,
            string Direction, bool Active, string? Note)[]
        {
            ("FEAT-SALARY", "نسبت حقوق پایه به میانهٔ بازار", "جبران خدمت", "Hrm_PAY_Payslip", 22m, 26.4m, "افزایش‌دهنده خطر", true,
                "قوی‌ترین پیش‌بین در مدل آموزش‌دیده"),
            ("FEAT-ENGAGE", "امتیاز مشارکت و رضایت شغلی", "رفتار", "Hrm_SSP_Request", 18m, 19.1m, "کاهش‌دهنده خطر", true,
                "از درخواست‌ها و نظرسنجی خودخدمتی استخراج می‌شود"),
            ("FEAT-PLATEAU", "ماه از آخرین ارتقا یا جابه‌جایی", "توسعه", "Hrm_EMP_StatusLog", 12m, 13.8m, "افزایش‌دهنده خطر", true, null),
            ("FEAT-TREND", "روند امتیاز ارزیابی عملکرد", "عملکرد", "Hrm_PRF_Evaluation", 12m, 12.6m, "افزایش‌دهنده خطر", true,
                "افت نسبت به دورهٔ قبل، سیگنال زودهنگام است"),
            ("FEAT-WORKLOAD", "اضافه‌کاری ماهانه", "رفتار", "Hrm_ATT_Monthly", 10m, 9.7m, "افزایش‌دهنده خطر", true, null),
            ("FEAT-ABSENCE", "نرخ غیبت", "رفتار", "Hrm_ATT_Monthly", 8m, 7.2m, "افزایش‌دهنده خطر", true, null),
            ("FEAT-LATE", "نرخ تأخیر", "رفتار", "Hrm_ATT_Monthly", 6m, 4.8m, "افزایش‌دهنده خطر", true, null),
            ("FEAT-WARN", "اخطار انضباطی مؤثر", "زمینه", "Hrm_IRC_Warning", 6m, 3.9m, "افزایش‌دهنده خطر", true, null),
            ("FEAT-COMMUTE", "زمان رفت‌وآمد روزانه", "زمینه", "Hrm_EMP_Employment", 6m, 2.5m, "افزایش‌دهنده خطر", true,
                "تخمین از محل کار؛ دادهٔ دقیق مسافت در فاز ۲ ثبت نشده"),
            ("FEAT-REFERRAL", "پیشنهاد همکاران برای ماندن", "زمینه", "Hrm_SSP_Help", 0m, 0m, "کاهش‌دهنده خطر", false,
                "غیرفعال — دادهٔ کافی برای آموزش وجود ندارد")
        };
        foreach (var f in features)
        {
            db.HrmAitFeatures.Add(new HrmAitFeature
            {
                Code = f.Code, Title = f.Title, Category = f.Category, Source = f.Source,
                Weight = f.Weight, Importance = f.Importance, Direction = f.Direction, IsActive = f.Active, Note = f.Note
            });
        }

        // ---------- ۳) پیش‌بینی ترک خدمت ----------
        var predictions = scores.Select(s => new HrmAitPrediction
        {
            ModelCode = "AIT-CHURN", PersonId = s.PersonId, RiskScore = s.RiskScore, RiskBand = s.RiskBand,
            Confidence = s.Confidence, HorizonMonths = 12, TopFactorCode = s.TopFactorCode,
            Trend = s.Trend, PreviousScore = s.PreviousScore, PredictedAt = $"{Today} 02:15",
            ActionKind = s.ActionKind,
            Note = s.RiskBand == HrTalentAiEngine.BandCritical
                ? "در فهرست گفت‌وگوی ماندگاری این ماه قرار گرفت" : null
        }).ToList();

        db.HrmAitPredictions.AddRange(predictions);
        await db.SaveChangesAsync(ct);

        // ---------- ۴) عوامل مؤثر: چهار عامل برتر هر پرسنل ----------
        var predictionIdByPerson = predictions.ToDictionary(x => x.PersonId, x => x.Id);
        var factors = new List<HrmAitScoreFactor>();
        foreach (var s in scores)
        {
            foreach (var f in s.Factors.Take(4))
            {
                factors.Add(new HrmAitScoreFactor
                {
                    PredictionId = predictionIdByPerson[s.PersonId],
                    FactorCode = f.Code, Title = f.Title, ObservedValue = f.ObservedValue,
                    Contribution = f.Contribution,
                    Effect = f.Increases ? "افزایش‌دهنده" : "کاهش‌دهنده",
                    Explanation = f.Explanation
                });
            }
        }
        db.HrmAitScoreFactors.AddRange(factors);

        // ---------- ۵) جانشین‌پروری ----------
        var keyPositions = positions.Where(x => x.IsManagerial).OrderBy(x => x.LevelNo).ThenBy(x => x.Code).Take(6).ToList();
        if (keyPositions.Count == 0) keyPositions = positions.OrderBy(x => x.LevelNo).Take(4).ToList();

        var successions = new List<HrmAitSuccession>();
        var statuses = new[] { "تأییدشده", "پیشنهادی", "در حال توسعه", "پیشنهادی", "ردشده", "تأییدشده" };
        var sIdx = 0;

        foreach (var pos in keyPositions)
        {
            var holder = employments.FirstOrDefault(e => e.PositionId == pos.Id);
            var candidates = scores
                .Where(s => s.PersonId != holder?.PersonId)
                .Select(s => new
                {
                    Score = s,
                    Readiness = HrTalentAiEngine.Readiness(s.LastScore, s.CompetencyPercent,
                        Math.Min(s.RoleMonths, 36), s.TrainingsCompleted, s.IsManagerial)
                })
                .Where(x => x.Readiness >= 45)
                .OrderByDescending(x => x.Readiness).ThenBy(x => x.Score.PersonId)
                .Take(3).ToList();

            var criticality = pos.LevelNo <= 2 ? "بحرانی" : pos.LevelNo <= 3 ? "بالا" : "متوسط";
            var rank = 0;
            foreach (var c in candidates)
            {
                rank++;
                successions.Add(new HrmAitSuccession
                {
                    PositionId = pos.Id, PositionTitle = pos.Title, CurrentHolderPersonId = holder?.PersonId,
                    CandidatePersonId = c.Score.PersonId, Rank = rank, ReadinessScore = c.Readiness,
                    ReadinessBand = HrTalentAiEngine.ReadinessBand(c.Readiness), Criticality = criticality,
                    GapSummary = HrTalentAiEngine.GapSummary(c.Readiness, pos.Title),
                    Status = rank == 1 ? statuses[sIdx % statuses.Length] : "پیشنهادی"
                });
            }
            sIdx++;
        }
        db.HrmAitSuccessions.AddRange(successions);

        // ---------- ۶) مسیر شغلی ----------
        var pathTargets = positions.Where(x => x.IsManagerial || x.LevelNo <= 3)
                                   .OrderBy(x => x.LevelNo).ThenBy(x => x.Code).ToList();
        if (pathTargets.Count == 0) pathTargets = positions.ToList();

        var careerPaths = new List<HrmAitCareerPath>();
        var pathStatuses = new[] { "پیشنهادی", "پذیرفته", "پیشنهادی", "ردشده" };

        for (var k = 0; k < 14 && pathTargets.Count > 0; k++)
        {
            var s = scores[(k * 7) % scores.Count];
            var target = pathTargets[k % pathTargets.Count];
            var need = 2 + Math.Min(3, (int)target.LevelNo);
            var required = new List<int> { need, need, Math.Max(1, need - 1) };
            var fit = HrTalentAiEngine.FitScore(s.SkillLevels, required);
            var gapPct = HrTalentAiEngine.SkillGapPercent(required.Sum(), s.SkillLevels.Take(required.Count).Sum());

            careerPaths.Add(new HrmAitCareerPath
            {
                PersonId = s.PersonId, FromPosition = s.PositionTitle, TargetPosition = target.Title,
                Step = 1 + (k % 2), FitScore = fit,
                MonthsToReady = HrTalentAiEngine.MonthsToReady(gapPct, fit),
                RequiredSkills = s.SkillTitles.Count > 0 ? string.Join("، ", s.SkillTitles) : "مدیریت عملکرد",
                Rationale = fit >= 70 ? "تناسب بالا با نیازمندی‌های پست هدف" : "نیازمند تکمیل مهارت‌های کلیدی پیش از انتصاب",
                Status = pathStatuses[k % pathStatuses.Length]
            });
        }
        db.HrmAitCareerPaths.AddRange(careerPaths);

        // ---------- ۷) شکاف مهارتی ----------
        var byComp = compDefs.ToDictionary(c => c.Code, c => c.Title);
        var scorePersonIds = scoreById.Keys.ToHashSet();
        var skillGaps = new List<HrmAitSkillGap>();

        foreach (var pc in comps.Where(c => c.CurrentLevel < c.TargetLevel && scorePersonIds.Contains(c.PersonId))
                                .OrderByDescending(c => c.TargetLevel - c.CurrentLevel).ThenBy(c => c.PersonId))
        {
            if (skillGaps.Count >= 40) break;
            var gap = pc.TargetLevel - pc.CurrentLevel;
            var title = byComp.TryGetValue(pc.CompetencyCode, out var t) ? t : pc.CompetencyCode;
            skillGaps.Add(new HrmAitSkillGap
            {
                PersonId = pc.PersonId, SkillCode = pc.CompetencyCode, Title = title,
                CurrentLevel = pc.CurrentLevel, RequiredLevel = pc.TargetLevel, Gap = gap,
                Priority = HrTalentAiEngine.GapPriority(gap), Source = pc.Source ?? "ارزیابی شایستگی",
                Suggestion = gap >= 2
                    ? $"دورهٔ تخصصی «{title}» و همراهی مربی برای دو دورهٔ ارزیابی"
                    : $"کارگاه کوتاه «{title}» در دورهٔ آموزشی بعدی"
            });
        }
        if (skillGaps.Count < 12)
        {
            foreach (var sk in skills.Where(x => x.Level < 4 && scorePersonIds.Contains(x.PersonId)).Take(24))
            {
                skillGaps.Add(new HrmAitSkillGap
                {
                    PersonId = sk.PersonId, SkillCode = sk.SkillCode, Title = sk.Title,
                    CurrentLevel = sk.Level, RequiredLevel = 4, Gap = 4 - sk.Level,
                    Priority = HrTalentAiEngine.GapPriority(4 - sk.Level), Source = sk.Source,
                    Suggestion = $"ارتقای «{sk.Title}» از سطح {sk.Level} به ۴ با دورهٔ پیشرفته"
                });
            }
        }
        db.HrmAitSkillGaps.AddRange(skillGaps);

        // ---------- ۸) توصیهٔ اقدام ----------
        var recs = new List<HrmAitRecommendation>();
        var recStatuses = new[] { "پیشنهادی", "پذیرفته", "پیشنهادی", "در حال اجرا", "پیشنهادی", "ردشده" };

        foreach (var s in scores.Where(x => x.RiskBand == HrTalentAiEngine.BandCritical || x.RiskBand == HrTalentAiEngine.BandHigh)
                                .OrderByDescending(x => x.RiskScore).Take(8))
        {
            var critical = s.RiskBand == HrTalentAiEngine.BandCritical;
            recs.Add(new HrmAitRecommendation
            {
                PersonId = s.PersonId,
                Kind = critical ? "ماندگاری" : "توسعه",
                Title = critical
                    ? $"گفت‌وگوی ماندگاری و بازبینی جبران خدمت (خطر {s.RiskScore})"
                    : $"برنامهٔ توسعهٔ فردی برای کاهش خطر {s.RiskScore}",
                Detail = critical
                    ? "بازبینی حقوق پایه نسبت به میانهٔ بازار، تعیین مسیر ارتقای شش‌ماهه و تثبیت اضافه‌کاری در سقف مجاز"
                    : "تعیین دو شایستگی کلیدی، ثبت‌نام در دورهٔ مرتبط و بازبینی امتیاز در پایان فصل",
                Priority = critical ? "بحرانی" : "بالا",
                ImpactScore = critical ? 5 : 4, EffortScore = critical ? 4 : 2,
                Status = recStatuses[recs.Count % recStatuses.Length], CreatedAt = $"{Today} 02:20",
                DueDate = critical ? "1405/09/15" : "1405/10/01", Owner = "مدیر منابع انسانی"
            });
        }

        foreach (var su in successions.Where(x => x.Rank == 1 && x.ReadinessScore >= 60).Take(5))
        {
            recs.Add(new HrmAitRecommendation
            {
                PersonId = su.CandidatePersonId, Kind = "جانشینی",
                Title = $"آماده‌سازی جانشین «{su.PositionTitle}»",
                Detail = $"کاندید رتبهٔ یک با آمادگی {su.ReadinessScore} ({su.ReadinessBand}) — برنامهٔ چرخش شغلی و مربیگری مدیر فعلی",
                Priority = su.Criticality == "بحرانی" ? "بحرانی" : "بالا",
                ImpactScore = 3, EffortScore = 3,
                Status = recStatuses[recs.Count % recStatuses.Length], CreatedAt = $"{Today} 02:25",
                DueDate = "1405/11/01", Owner = "مدیر توسعهٔ استعداد"
            });
        }

        foreach (var g in skillGaps.Where(x => x.Priority == "بالا").Take(6))
        {
            recs.Add(new HrmAitRecommendation
            {
                PersonId = g.PersonId, Kind = "آموزش",
                Title = $"رفع شکاف «{g.Title}» (سطح {g.CurrentLevel} از {g.RequiredLevel})",
                Detail = g.Suggestion ?? "ثبت‌نام در دورهٔ مرتبط و ارزیابی مجدد در پایان دوره",
                Priority = "متوسط", ImpactScore = 3, EffortScore = 2,
                Status = recStatuses[recs.Count % recStatuses.Length], CreatedAt = $"{Today} 02:30",
                DueDate = "1405/11/15", Owner = "کارشناس آموزش"
            });
        }

        foreach (var c in careerPaths.Where(x => x.Status == "پذیرفته").Take(4))
        {
            recs.Add(new HrmAitRecommendation
            {
                PersonId = c.PersonId, Kind = "ارتقا",
                Title = $"مسیر ارتقا به «{c.TargetPosition}»",
                Detail = $"تناسب {c.FitScore}٪ — آماده‌سازی حدود {c.MonthsToReady} ماه با تکمیل مهارت‌های اعلام‌شده",
                Priority = "متوسط", ImpactScore = 4, EffortScore = 4,
                Status = "در حال اجرا", CreatedAt = $"{Today} 02:35", DueDate = "1406/01/01",
                Owner = "مدیر منابع انسانی"
            });
        }
        db.HrmAitRecommendations.AddRange(recs);

        // ---------- ۹) اجراهای مدل ----------
        var runs = new (string Code, string At, int Sec, string Status, string Trigger, string By, int Drift, string? Note)[]
        {
            ("AIT-CHURN-0", "1405/05/12 02:00", 42, "موفق", "دستی", "کارشناس تحلیل داده", 0, "نخستین آموزش مدل"),
            ("AIT-CHURN", "1405/07/01 02:00", 58, "موفق", "زمان‌بند", "سامانه", 6, null),
            ("AIT-CHURN", "1405/08/01 02:00", 61, "موفق", "زمان‌بند", "سامانه", 4, null),
            ("AIT-CHURN", "1405/08/20 02:00", 74, "موفق", "بازآموزی", "کارشناس تحلیل داده", 11,
                "بازآموزی پس از افزودن ویژگی بار کاری"),
            ("AIT-CHURN", "1405/09/01 02:15", 63, "موفق", "زمان‌بند", "سامانه", 3, null),
            ("AIT-SUCC", "1405/08/22 02:00", 39, "موفق", "دستی", "مدیر توسعهٔ استعداد", 2, null),
            ("AIT-CARR", "1405/08/28 03:00", 47, "موفق", "دستی", "کارشناس تحلیل داده", 9, "اجرای آزمایشی مدل مسیر شغلی"),
            ("AIT-SKILL", "1405/08/24 02:00", 21, "ناموفق", "زمان‌بند", "سامانه", 0,
                "قطعی موقت در خواندن شایستگی‌ها — اجرا تکرار شد")
        };
        foreach (var r in runs)
        {
            db.HrmAitRuns.Add(new HrmAitRun
            {
                ModelCode = r.Code, RunAt = r.At, DurationSeconds = r.Sec,
                RecordsScored = r.Status == "موفق" ? scores.Count : 0, DriftPercent = r.Drift,
                Status = r.Status, Trigger = r.Trigger, RunBy = r.By, Note = r.Note
            });
        }

        // ---------- ۱۰) سناریوها ----------
        var avgRisk = (int)Math.Round(scores.Average(x => (double)x.RiskScore), MidpointRounding.AwayFromZero);
        var affected = scores.Count(x => x.RiskScore >= 30);

        var scenarios = new (string Title, string Kind, decimal Raise, decimal OtCut, int Hours, string Status, string? Note)[]
        {
            ("افزایش ۱۰٪ حقوق پایهٔ گروه‌های پرخطر", "جبران خدمت", 10m, 0m, 0, "منتخب",
                "کم‌هزینه‌ترین گزینه با بیشترین اثر بر گروه بحرانی"),
            ("افزایش ۱۵٪ حقوق پایهٔ همهٔ پرسنل", "جبران خدمت", 15m, 0m, 0, "محاسبه‌شده", null),
            ("کاهش ۳۰٪ اضافه‌کاری اجباری", "بار کاری", 0m, 30m, 0, "محاسبه‌شده",
                "نیازمند بازتوزیع شیفت در واحد عملیات"),
            ("۲۴ ساعت آموزش توسعهٔ مهارت در سال", "توسعه", 0m, 0m, 24, "محاسبه‌شده", null),
            ("ترکیبی: ۱۰٪ حقوق + ۱۶ ساعت آموزش", "ترکیبی", 10m, 0m, 16, "منتخب",
                "بالاترین بهبود ماندگاری با هزینهٔ قابل قبول"),
            ("بستهٔ کامل: ۱۵٪ حقوق + کاهش ۳۰٪ اضافه‌کاری + ۲۴ ساعت آموزش", "ترکیبی", 15m, 30m, 24, "بایگانی",
                "هزینهٔ بالا — برای سال بعد نگه داشته شد")
        };
        foreach (var sc in scenarios)
        {
            var simulated = HrTalentAiEngine.ScenarioRisk(avgRisk, sc.Raise, sc.OtCut, sc.Hours);
            db.HrmAitScenarios.Add(new HrmAitScenario
            {
                Title = sc.Title, Kind = sc.Kind, SalaryRaisePercent = sc.Raise, OvertimeCutPercent = sc.OtCut,
                TrainingHours = sc.Hours, BaseAvgRisk = avgRisk, SimulatedAvgRisk = simulated,
                AffectedCount = affected,
                CostEstimate = HrTalentAiEngine.ScenarioCost(affected, sc.Raise, sc.Hours, avgSalary),
                RetentionGain = HrTalentAiEngine.RetentionGain(avgRisk, simulated),
                Status = sc.Status, CreatedAt = $"{Today} 02:40", CreatedBy = "مدیر منابع انسانی", Note = sc.Note
            });
        }

        await db.SaveChangesAsync(ct);
    }
}
