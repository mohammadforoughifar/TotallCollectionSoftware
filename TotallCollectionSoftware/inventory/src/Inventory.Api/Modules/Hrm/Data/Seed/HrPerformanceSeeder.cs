using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// بذر فاز ۵ — دوره‌های ارزیابی، قالب و معیارها، فرهنگ شایستگی، اهداف فردی،
/// ارزیابی چندمنبعی با نمرهٔ معیارها، جلسات بازخورد و برنامه‌های توسعه.
/// در پایان موتور، امتیاز نهایی و رتبه را می‌سازد و کارانه را به تعدیلات فاز ۴ می‌نویسد؛
/// سپس حقوق آذر دوباره محاسبه می‌شود تا کارانه در فیش‌ها دیده شود.
/// </summary>
public static class HrPerformanceSeeder
{
    private const short Year = 1405;
    private static readonly Random Rnd = new(1405);

    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (await db.HrmPrfCycles.AnyAsync(ct)) return;
        if (!await db.HrmEmpPersons.AnyAsync(ct)) return;

        var cycle = await SeedCyclesAsync(db, ct);
        var templates = await SeedTemplatesAsync(db, ct);
        var criteria = await SeedCriteriaAsync(db, templates, ct);
        await SeedCompetenciesAsync(db, ct);
        await SeedPersonCompetenciesAsync(db, ct);
        await SeedGoalsAsync(db, cycle.Id, ct);
        await SeedEvaluationsAsync(db, cycle.Id, criteria, ct);
        await SeedReviewsAsync(db, cycle.Id, ct);
        await SeedPlansAsync(db, cycle.Id, ct);

        var result = await HrPerformanceEngine.FinalizeAsync(db, cycle.Id, "مدیر منابع انسانی", ct);
        if (result.Bonuses > 0)
        {
            // زنجیرهٔ واقعی: کارانهٔ ارزیابی → تعدیلات → فیش حقوقی آذر
            await HrPayrollEngine.CalculateAsync(db, Year, 9, ct);
        }
    }

    private static async Task<HrmPrfCycle> SeedCyclesAsync(HrmDbContext db, CancellationToken ct)
    {
        var cycle = new HrmPrfCycle
        {
            Year = Year, Code = "PRF-1405-Q3", Title = "ارزیابی فصل سوم ۱۴۰۵", Kind = "فصلی",
            StartDate = "1405/07/01", EndDate = "1405/09/30", Status = "در جریان",
            GoalWeight = 0.6m, CompetencyWeight = 0.4m, ScaleMax = 100
        };
        db.HrmPrfCycles.Add(cycle);
        db.HrmPrfCycles.Add(new HrmPrfCycle
        {
            Year = Year, Code = "PRF-1405-ANNUAL", Title = "ارزیابی سالانه ۱۴۰۵", Kind = "سالانه",
            StartDate = "1405/01/01", EndDate = "1405/12/29", Status = "پیش‌نویس",
            GoalWeight = 0.5m, CompetencyWeight = 0.5m, ScaleMax = 100
        });
        await db.SaveChangesAsync(ct);
        return cycle;
    }

    private static async Task<Dictionary<string, int>> SeedTemplatesAsync(HrmDbContext db, CancellationToken ct)
    {
        var manager = new HrmPrfTemplate
        {
            Code = "TEMP-MGR", Title = "قالب مدیران و سرپرستان", Kind = "مدیری",
            Description = "تمرکز بر رهبری تیم، تصمیم‌گیری و تحقق اهداف واحد", IsActive = true
        };
        var expert = new HrmPrfTemplate
        {
            Code = "TEMP-EXP", Title = "قالب کارشناسان", Kind = "کارشناسی",
            Description = "تمرکز بر تخصص فنی، کیفیت کار و همکاری", IsActive = true
        };
        db.HrmPrfTemplates.AddRange(manager, expert);
        await db.SaveChangesAsync(ct);
        return new Dictionary<string, int> { [manager.Code] = manager.Id, [expert.Code] = expert.Id };
    }

    private static async Task<Dictionary<string, List<HrmPrfCriterion>>> SeedCriteriaAsync(HrmDbContext db,
        Dictionary<string, int> templates, CancellationToken ct)
    {
        var mgr = new (string Code, string Title, string Cat, decimal W, int Max)[]
        {
            ("M-G1", "تحقق اهداف کمی واحد", "هدف", 0.30m, 100),
            ("M-G2", "کیفیت خروجی و کاهش دوباره‌کاری", "هدف", 0.15m, 100),
            ("M-C1", "رهبری و توسعهٔ تیم", "شایستگی", 0.25m, 100),
            ("M-C2", "تصمیم‌گیری و حل مسئله", "شایستگی", 0.20m, 100),
            ("M-B1", "تعهد و حضور مؤثر", "رفتار", 0.10m, 100),
        };
        var exp = new (string Code, string Title, string Cat, decimal W, int Max)[]
        {
            ("E-G1", "تحقق اهداف پروژه‌ای", "هدف", 0.35m, 100),
            ("E-G2", "کیفیت و دقت کار", "هدف", 0.15m, 100),
            ("E-C1", "دانش فنی و به‌روز بودن", "شایستگی", 0.25m, 100),
            ("E-C2", "کار تیمی و ارتباطات", "شایستگی", 0.15m, 100),
            ("E-B1", "نظم و مسئولیت‌پذیری", "رفتار", 0.10m, 100),
        };
        var result = new Dictionary<string, List<HrmPrfCriterion>>();
        foreach (var (templateCode, rows) in new[] { ("TEMP-MGR", mgr), ("TEMP-EXP", exp) })
        {
            var list = new List<HrmPrfCriterion>();
            var sort = 10;
            foreach (var r in rows)
            {
                var c = new HrmPrfCriterion
                {
                    TemplateId = templates[templateCode], Code = r.Code, Title = r.Title,
                    Category = r.Cat, Weight = r.W, MeasureKind = "کمی", MaxScore = r.Max,
                    SortNo = sort, IsActive = true
                };
                list.Add(c);
                db.HrmPrfCriteria.Add(c);
                sort += 10;
            }
            result[templateCode] = list;
        }
        await db.SaveChangesAsync(ct);
        return result;
    }

    private static async Task SeedCompetenciesAsync(HrmDbContext db, CancellationToken ct)
    {
        var rows = new (string Code, string Title, string Cat, int Required, bool Core)[]
        {
            ("C-LEAD", "رهبری و هدایت تیم", "رهبری", 4, true),
            ("C-PROB", "حل مسئله", "تحلیلی", 3, true),
            ("C-TEAM", "کار تیمی", "ارتباطی", 3, true),
            ("C-COMM", "ارتباطات مؤثر", "ارتباطی", 3, false),
            ("C-TECH", "دانش فنی تخصصی", "تخصصی", 4, true),
            ("C-INNO", "نوآوری و بهبود", "تحلیلی", 2, false),
            ("C-CUST", "مشتری‌مداری", "رفتاری", 3, false),
            ("C-COMMIT", "تعهد سازمانی", "رفتاری", 4, false),
        };
        foreach (var r in rows)
            db.HrmPrfCompetencies.Add(new HrmPrfCompetency
            {
                Code = r.Code, Title = r.Title, Category = r.Cat, RequiredLevel = r.Required,
                IsCore = r.Core, Description = $"سطح مورد انتظار: {r.Required} از ۵"
            });
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedPersonCompetenciesAsync(HrmDbContext db, CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        var codes = new[] { "C-LEAD", "C-PROB", "C-TEAM", "C-TECH" };
        var i = 0;
        foreach (var pid in persons)
        {
            foreach (var code in codes)
            {
                var target = code == "C-LEAD" ? 4 : 3;
                var current = Math.Max(1, Math.Min(5, target - (i % 3 == 0 ? 1 : 0) + (i % 5 == 0 ? 1 : 0)));
                db.HrmPrfPersonCompetencies.Add(new HrmPrfPersonCompetency
                {
                    PersonId = pid, CompetencyCode = code, CurrentLevel = current, TargetLevel = target,
                    AssessedAt = "1405/09/15", Source = "ارزیابی فصل سوم"
                });
            }
            i++;
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedGoalsAsync(HrmDbContext db, int cycleId, CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PersonnelCode }).ToListAsync(ct);
        var templates = new[]
        {
            ("افزایش رضایت مشتری داخلی", "امتیاز", 90m, 0.4m),
            ("کاهش زمان انجام فرایند اصلی", "درصد", 100m, 0.3m),
            ("تکمیل آموزش‌های تخصصی", "دوره", 100m, 0.3m),
        };
        var i = 0;
        foreach (var p in persons)
        {
            foreach (var t in templates)
            {
                var target = t.Item3;
                var ratio = 0.62m + (i % 9) * 0.045m;            // ۶۲٪ تا ۹۸٪ تحقق
                var actual = Math.Round(target * ratio, 0);
                db.HrmPrfGoals.Add(new HrmPrfGoal
                {
                    CycleId = cycleId, PersonId = p.Id, Title = t.Item1, Weight = t.Item4,
                    TargetValue = target, ActualValue = actual, Unit = t.Item2,
                    AchievementPercent = HrPerformanceEngine.AchievementOf(target, actual),
                    Status = "بسته‌شده", DueDate = "1405/09/25",
                    MeasureNote = "سنجش با دادهٔ سیستم و تأیید مدیر واحد"
                });
                i++;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedEvaluationsAsync(HrmDbContext db, int cycleId,
        Dictionary<string, List<HrmPrfCriterion>> criteria, CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.FirstName, x.LastName }).ToListAsync(ct);

        var kinds = new (string Kind, string Name, int Count)[]
        {
            ("مدیر", "مدیر واحد", 1), ("خود", "خودارزیابی", 1), ("همتا", "همکار هم‌رده", 2)
        };

        foreach (var (person, idx) in persons.Select((p, i) => (p, i)))
        {
            var list = idx % 3 == 0 ? criteria["TEMP-MGR"] : criteria["TEMP-EXP"];
            foreach (var k in kinds)
            {
                var evaluation = new HrmPrfEvaluation
                {
                    CycleId = cycleId, PersonId = person.Id, EvaluatorKind = k.Kind,
                    EvaluatorName = k.Kind == "خود" ? $"{person.FirstName} {person.LastName}" : k.Name,
                    Status = "ثبت‌شده", SubmittedAt = DateTime.UtcNow.AddDays(-6)
                };
                db.HrmPrfEvaluations.Add(evaluation);
                await db.SaveChangesAsync(ct);

                decimal weighted = 0, weightSum = 0;
                foreach (var c in list)
                {
                    // خودارزیابی کمی سخاوتمندانه‌تر، مدیر واقع‌بینانه‌تر
                    var bias = k.Kind == "خود" ? 6 : (k.Kind == "همتا" ? 3 : 0);
                    var score = Math.Clamp(60 + (idx * 7 + (int)(c.Weight * 100)) % 38 + bias, 40, 100);
                    db.HrmPrfScores.Add(new HrmPrfScore
                    {
                        EvaluationId = evaluation.Id, CriterionId = c.Id, Score = score,
                        Weight = c.Weight, Note = score < 60 ? "نیازمند بهبود" : null
                    });
                    weighted += score * c.Weight;
                    weightSum += c.Weight;
                }
                evaluation.TotalScore = Math.Round(weightSum == 0 ? 0 : weighted / weightSum, 1);
                evaluation.Grade = HrPerformanceEngine.GradeOf(evaluation.TotalScore);
                await db.SaveChangesAsync(ct);
            }
        }
    }

    private static async Task SeedReviewsAsync(HrmDbContext db, int cycleId, CancellationToken ct)
    {
        var managerEvals = await db.HrmPrfEvaluations
            .Where(e => e.CycleId == cycleId && e.EvaluatorKind == "مدیر")
            .OrderBy(e => e.PersonId).Take(12).ToListAsync(ct);
        foreach (var e in managerEvals)
            db.HrmPrfReviews.Add(new HrmPrfReview
            {
                EvaluationId = e.Id, Kind = "جلسهٔ بازخورد", MeetingDate = "1405/09/28",
                Summary = "نقاط قوت: تعهد و کیفیت کار. موارد بهبود: مدیریت زمان و مستندسازی.",
                EvaluatorName = "مدیر واحد", Status = "برگزارشده"
            });
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedPlansAsync(HrmDbContext db, int cycleId, CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        var titles = new[]
        {
            ("دورهٔ مدیریت زمان و اولویت‌بندی", "شکاف شایستگی"),
            ("منتورینگ با مدیر ارشد", "شکاف شایستگی"),
            ("پروژهٔ بهبود فرایند", "نتیجهٔ ارزیابی"),
            ("دورهٔ ارتباطات سازمانی", "شکاف شایستگی"),
            ("مستندسازی فرایندهای واحد", "نتیجهٔ ارزیابی"),
        };
        for (var i = 0; i < persons.Count; i++)
        {
            var t = titles[i % titles.Length];
            db.HrmPrfPlans.Add(new HrmPrfPlan
            {
                PersonId = persons[i], CycleId = cycleId, Source = t.Item2, Title = t.Item1,
                StartDate = "1405/10/01", EndDate = "1405/12/15",
                Progress = (i * 13) % 100, Status = (i * 13) % 100 >= 80 ? "تکمیل‌شده" : "در جریان",
                Owner = "واحد آموزش"
            });
        }
        await db.SaveChangesAsync(ct);
    }
}
