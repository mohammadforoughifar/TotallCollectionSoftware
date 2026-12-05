using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور ارزیابی عملکرد — قلب فاز ۵.
/// ورودی: اهداف دوره (Hrm_PRF_Goal) + ارزیابی چندمنبعی (خود/مدیر/همتا/زیردست) با نمرهٔ معیارها
///        + وزن اهداف/شایستگی دوره.
/// خروجی: ردیف نهاییِ تجمیعی در همان جدول ارزیابی (EvaluatorKind = «نهایی») با امتیاز و رتبه،
///        و **کارانهٔ ارزیابی** که مستقیم به تعدیلات فاز ۴ نوشته می‌شود.
/// ایدمپوتنت: بازمحاسبه، ردیف نهایی و تعدیل همان دوره را به‌روز می‌کند.
/// </summary>
public static class HrPerformanceEngine
{
    /// <summary>سهم هر منبع ارزیابی در امتیاز تجمیعی.</summary>
    public static readonly Dictionary<string, decimal> SourceWeights = new()
    {
        ["مدیر"] = 0.60m,
        ["خود"] = 0.10m,
        ["همتا"] = 0.20m,
        ["زیردست"] = 0.10m
    };

    public sealed record FinalizeResult(int CycleId, int Persons, decimal AverageScore, int Bonuses,
        decimal BonusTotal);

    public static string GradeOf(decimal score) => score switch
    {
        >= 90 => "A+",
        >= 80 => "A",
        >= 70 => "B",
        >= 60 => "C",
        _ => "D"
    };

    public static decimal BonusCoefficient(string grade) => grade switch
    {
        "A+" => 1.5m,
        "A" => 1.2m,
        "B" => 1.0m,
        "C" => 0.5m,
        _ => 0m
    };

    public static async Task<FinalizeResult> FinalizeAsync(HrmDbContext db, int cycleId, string actor,
        CancellationToken ct = default)
    {
        var cycle = await db.HrmPrfCycles.FirstOrDefaultAsync(x => x.Id == cycleId, ct);
        if (cycle == null) return new FinalizeResult(cycleId, 0, 0, 0, 0);

        var goals = await db.HrmPrfGoals.AsNoTracking().Where(g => g.CycleId == cycleId).ToListAsync(ct);
        var evaluations = await db.HrmPrfEvaluations.AsNoTracking()
            .Where(e => e.CycleId == cycleId && e.EvaluatorKind != "نهایی" && e.Status == "ثبت‌شده")
            .ToListAsync(ct);
        if (evaluations.Count == 0) return new FinalizeResult(cycleId, 0, 0, 0, 0);

        var employments = await db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(x => x.PersonId).Select(g => g.OrderByDescending(x => x.Id).First())
            .ToDictionaryAsync(x => x.PersonId, ct);

        // ماه پرداخت کارانه از تاریخ پایان دوره گرفته می‌شود
        var payYear = (short)int.Parse(cycle.EndDate.Substring(0, 4));
        var payMonth = (byte)int.Parse(cycle.EndDate.Substring(5, 2));

        var finals = await db.HrmPrfEvaluations
            .Where(e => e.CycleId == cycleId && e.EvaluatorKind == "نهایی").ToListAsync(ct);
        var existingAdjustments = await db.HrmPayAdjustments
            .Where(a => a.Year == payYear && a.MonthNo == payMonth && a.Reason != null &&
                        a.Reason.Contains(cycle.Code)).ToListAsync(ct);

        decimal scoreSum = 0;
        var persons = 0;
        var bonusCount = 0;
        decimal bonusTotal = 0;

        foreach (var group in evaluations.GroupBy(e => e.PersonId))
        {
            var rows = group.ToList();
            var weightSum = rows.Sum(r => SourceWeights.TryGetValue(r.EvaluatorKind, out var w) ? w : 0m);
            if (weightSum <= 0) weightSum = 1m;
            var weightedScore = rows.Sum(r =>
                r.TotalScore * (SourceWeights.TryGetValue(r.EvaluatorKind, out var w) ? w : 0m)) / weightSum;

            var myGoals = goals.Where(g => g.PersonId == group.Key).ToList();
            var goalWeightSum = myGoals.Sum(g => g.Weight);
            var achievement = goalWeightSum <= 0 ? weightedScore
                : myGoals.Sum(g => g.AchievementPercent * g.Weight) / goalWeightSum;
            achievement = Math.Max(0, Math.Min(120, achievement));

            var goalPart = cycle.GoalWeight <= 0 ? 0.6m : cycle.GoalWeight;
            var compPart = cycle.CompetencyWeight <= 0 ? 0.4m : cycle.CompetencyWeight;
            var final = Math.Round(achievement * goalPart + weightedScore * compPart, 1);
            var grade = GradeOf(final);

            var finalRow = finals.FirstOrDefault(f => f.PersonId == group.Key);
            if (finalRow == null)
            {
                finalRow = new HrmPrfEvaluation
                {
                    CycleId = cycleId, PersonId = group.Key, EvaluatorKind = "نهایی"
                };
                db.HrmPrfEvaluations.Add(finalRow);
            }
            finalRow.EvaluatorName = "سیستم ارزیابی";
            finalRow.Status = "نهایی";
            finalRow.TotalScore = final;
            finalRow.Grade = grade;
            finalRow.SubmittedAt = DateTime.UtcNow;
            finalRow.Note = $"تحقق اهداف {Math.Round(achievement, 1)}% × {goalPart:0.##} + " +
                            $"امتیاز شایستگی {Math.Round(weightedScore, 1)} × {compPart:0.##}";

            // کارانهٔ ارزیابی → تعدیلات فاز ۴ (کد BONUS)
            var baseSalary = employments.TryGetValue(group.Key, out var emp) ? (emp.BaseSalary ?? 0m) : 0m;
            var coefficient = BonusCoefficient(grade);
            var bonus = Math.Round(baseSalary * 0.10m * coefficient, 0);
            var adjustment = existingAdjustments.FirstOrDefault(a => a.PersonId == group.Key);
            if (coefficient > 0 && bonus > 0)
            {
                if (adjustment == null)
                {
                    adjustment = new HrmPayAdjustment
                    {
                        PersonId = group.Key, Year = payYear, MonthNo = payMonth,
                        ComponentCode = "BONUS", Kind = "مزایا", Status = "تأیید",
                        CreatedAt = DateTime.UtcNow
                    };
                    db.HrmPayAdjustments.Add(adjustment);
                }
                adjustment.Amount = bonus;
                adjustment.Reason = $"کارانهٔ ارزیابی {cycle.Code} — رتبهٔ {grade}";
                bonusCount++;
                bonusTotal += bonus;
            }

            scoreSum += final;
            persons++;
        }

        cycle.Status = "نهایی‌شده";
        cycle.FinalizedAt = DateTime.UtcNow;
        cycle.FinalizedBy = actor;

        await db.SaveChangesAsync(ct);
        return new FinalizeResult(cycleId, persons, persons == 0 ? 0 : Math.Round(scoreSum / persons, 1),
            bonusCount, bonusTotal);
    }

    /// <summary>درصد تحقق هدف: نسبت نتیجه به هدف، سقف ۱۲۰٪ (برای هدفانگشتی منفی، برعکس).</summary>
    public static decimal AchievementOf(decimal target, decimal actual)
    {
        if (target == 0) return actual > 0 ? 120m : 0m;
        var pct = actual / target * 100m;
        return Math.Max(0, Math.Min(120, Math.Round(pct, 1)));
    }
}
