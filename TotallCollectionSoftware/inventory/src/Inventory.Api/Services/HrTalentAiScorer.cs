using Inventory.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services;

/// <summary>امتیاز یک پرسنل به‌همراه ورودی‌ها و عوامل مؤثر — خروجی مشترک بذر و کنترلر.</summary>
public sealed record PersonScore(
    int PersonId,
    string PersonnelCode,
    string FullName,
    string PositionTitle,
    string UnitName,
    bool IsManagerial,
    int TenureMonths,
    int RoleMonths,
    decimal LastScore,
    decimal PrevScore,
    decimal CompetencyPercent,
    int TrainingsCompleted,
    List<int> SkillLevels,
    List<string> SkillTitles,
    AttritionInput Input,
    int RiskScore,
    string RiskBand,
    int Confidence,
    int PreviousScore,
    string Trend,
    string TopFactorCode,
    string ActionKind,
    List<RiskFactor> Factors);

/// <summary>
/// گردآورندهٔ داده و امتیازدهندهٔ فاز ۱۲.
/// ورودی‌ها را از جدول‌های فازهای ۱ تا ۸ می‌خواند و با <see cref="HrTalentAiEngine"/>
/// امتیاز خطر ترک خدمت را می‌سازد. هم بذر اولیه و هم «اجرای دوبارهٔ مدل» از همین مسیر
/// استفاده می‌کنند تا نتیجه همیشه یکسان و قابل بازتولید باشد.
/// </summary>
public static class HrTalentAiScorer
{
    public const string Today = "1405/09/01";

    public static async Task<List<PersonScore>> ScoreAsync(AppDbContext db, CancellationToken ct = default)
    {
        var persons = await db.HrmEmpPersons.AsNoTracking()
            .Where(p => p.IsActive).OrderBy(p => p.Id).Take(24).ToListAsync(ct);
        if (persons.Count == 0) return new List<PersonScore>();

        var ids = persons.Select(p => p.Id).ToList();
        var employments = await db.HrmEmpEmployments.AsNoTracking().Where(x => ids.Contains(x.PersonId)).ToListAsync(ct);
        var monthlies = await db.HrmAttMonthlies.AsNoTracking().Where(x => ids.Contains(x.PersonId)).ToListAsync(ct);
        var evaluations = await db.HrmPrfEvaluations.AsNoTracking().Where(x => ids.Contains(x.PersonId)).ToListAsync(ct);
        var comps = await db.HrmPrfPersonCompetencies.AsNoTracking().Where(x => ids.Contains(x.PersonId)).ToListAsync(ct);
        var skills = await db.HrmLmsSkills.AsNoTracking().Where(x => ids.Contains(x.PersonId)).ToListAsync(ct);
        var enrollments = await db.HrmLmsEnrollments.AsNoTracking().Where(x => ids.Contains(x.PersonId)).ToListAsync(ct);
        var warnings = await db.HrmIrcWarnings.AsNoTracking().Where(x => ids.Contains(x.PersonId)).ToListAsync(ct);
        var statusLogs = await db.HrmEmpStatusLogs.AsNoTracking().Where(x => ids.Contains(x.PersonId)).ToListAsync(ct);
        var positions = await db.HrmBasePositions.AsNoTracking().ToListAsync(ct);
        var units = await db.HrmBaseOrgUnits.AsNoTracking().ToListAsync(ct);

        var positionById = positions.ToDictionary(p => p.Id);
        var unitNameById = units.ToDictionary(u => u.Id, u => u.Name);

        var salaries = persons
            .Select(p => employments.Where(e => e.PersonId == p.Id && e.BaseSalary > 0)
                                    .OrderByDescending(e => e.Id).Select(e => (double)e.BaseSalary!).FirstOrDefault())
            .Where(v => v > 0).OrderBy(v => v).ToList();
        var medianSalary = salaries.Count > 0 ? salaries[salaries.Count / 2] : 250_000_000d;

        var todaySerial = ToSerial(Today);
        var result = new List<PersonScore>(persons.Count);

        foreach (var p in persons)
        {
            var emp = employments.Where(e => e.PersonId == p.Id).OrderByDescending(e => e.Id).FirstOrDefault();
            var tenure = emp?.TenureMonths ?? 24;
            var baseSalary = emp?.BaseSalary ?? 0m;

            HrmBasePosition? pos = null;
            if (emp?.PositionId != null && positionById.TryGetValue(emp.PositionId.Value, out var found)) pos = found;

            var marketMid = pos != null && pos.MinSalary > 0 && pos.MaxSalary > 0
                ? (double)((pos.MinSalary.Value + pos.MaxSalary.Value) / 2m)
                : medianSalary;
            var ratio = baseSalary > 0 && marketMid > 0
                ? Math.Round((decimal)((double)baseSalary / marketMid), 2) : 1.00m;
            if (ratio < 0.6m) ratio = 0.6m;
            if (ratio > 1.4m) ratio = 1.4m;

            var ms = monthlies.Where(m => m.PersonId == p.Id).ToList();
            var workDays = ms.Sum(m => (decimal)m.WorkDays);
            var absentDays = ms.Sum(m => (decimal)m.AbsentDays);
            var presentDays = ms.Sum(m => (decimal)m.PresentDays);
            var lateMinutes = ms.Sum(m => (decimal)m.LateMinutes);
            var overtime = ms.Count > 0 ? Math.Round(ms.Sum(m => (decimal)m.OvertimeMinutes) / 60m / ms.Count, 1) : 0m;
            var absencePct = workDays > 0 ? Math.Round(absentDays * 100m / workDays, 1) : 0m;
            var latePct = presentDays > 0 ? Math.Min(40m, Math.Round(lateMinutes * 100m / (presentDays * 480m), 1)) : 0m;

            var evs = evaluations.Where(e => e.PersonId == p.Id).OrderByDescending(e => e.CycleId).ToList();
            var lastScore = evs.Count > 0 && evs[0].TotalScore > 0 ? evs[0].TotalScore : 68m;
            var prevScore = evs.Count > 1 && evs[1].TotalScore > 0 ? evs[1].TotalScore : lastScore + 2m;

            var myComps = comps.Where(c => c.PersonId == p.Id).ToList();
            var compPct = myComps.Count > 0 && myComps.Sum(c => c.TargetLevel) > 0
                ? Math.Round(myComps.Sum(c => (decimal)Math.Min(c.CurrentLevel, c.TargetLevel)) * 100m
                             / myComps.Sum(c => c.TargetLevel), 1)
                : 60m;

            var trained = enrollments.Count(e => e.PersonId == p.Id && e.Status.Contains("تکمیل"));
            var warnCount = warnings.Count(w => w.PersonId == p.Id && w.Status != "لغو‌شده");

            var moves = statusLogs
                .Where(l => l.PersonId == p.Id && (l.ActionKind.Contains("ارتقا") || l.ActionKind.Contains("جابه")))
                .Select(l => ToSerial(l.ActionDate)).Where(s => s > 0).OrderByDescending(s => s).ToList();
            var roleMonths = moves.Count > 0 && todaySerial > moves[0]
                ? MonthsBetween(moves[0], todaySerial)
                : (tenure % 30) + 6;

            // امتیاز مشارکت — ترکیب قطعی از دادهٔ واقعی (عملکرد، حضور، آموزش، انضباط)
            var engagement = (int)Math.Round(
                (double)lastScore * 0.55
                + (double)(100m - Math.Min(100m, absencePct * 5m)) * 0.20
                + Math.Min(100, trained * 20) * 0.15
                + (warnCount == 0 ? 100d : 60d) * 0.10, MidpointRounding.AwayFromZero);
            if (engagement < 25) engagement = 25;
            if (engagement > 99) engagement = 99;

            // زمان رفت‌وآمد: تخمین قطعی از شناسهٔ پرسنل (فیلد مسافت در فاز ۲ وجود ندارد)
            var commute = new[] { 25, 40, 55, 65, 35 }[p.Id % 5];

            var input = new AttritionInput(
                TenureMonths: tenure, SalaryRatio: ratio, OvertimeHoursPerMonth: overtime,
                AbsenceRatePct: absencePct, LateRatePct: latePct, LastScore: lastScore, PrevScore: prevScore,
                MonthsSincePromotion: roleMonths, EngagementScore: engagement, CommuteMinutes: commute,
                WarningsCount: warnCount, TrainingsCompleted: trained);

            var factors = HrTalentAiEngine.Explain(input)
                .OrderByDescending(f => Math.Abs(f.Contribution)).ToList();
            var risk = HrTalentAiEngine.AttritionRisk(input);
            var band = HrTalentAiEngine.RiskBand(risk);

            var prevInput = input with
            {
                EngagementScore = Math.Min(99, input.EngagementScore + 6),
                OvertimeHoursPerMonth = Math.Max(0m, input.OvertimeHoursPerMonth - 4m),
                MonthsSincePromotion = Math.Max(0, input.MonthsSincePromotion - 3),
                LastScore = input.PrevScore,
                PrevScore = input.PrevScore + 2m
            };
            var previous = HrTalentAiEngine.AttritionRisk(prevInput);

            var mySkills = skills.Where(s => s.PersonId == p.Id).OrderByDescending(s => s.Level).ToList();

            result.Add(new PersonScore(
                PersonId: p.Id,
                PersonnelCode: p.PersonnelCode,
                FullName: $"{p.FirstName} {p.LastName}".Trim(),
                PositionTitle: pos?.Title ?? "کارشناس",
                UnitName: emp?.OrgUnitId != null && unitNameById.TryGetValue(emp.OrgUnitId.Value, out var un) ? un : "—",
                IsManagerial: pos?.IsManagerial ?? false,
                TenureMonths: tenure,
                RoleMonths: roleMonths,
                LastScore: lastScore,
                PrevScore: prevScore,
                CompetencyPercent: compPct,
                TrainingsCompleted: trained,
                SkillLevels: mySkills.Select(s => s.Level).Take(6).ToList(),
                SkillTitles: mySkills.Select(s => s.Title).Take(3).ToList(),
                Input: input,
                RiskScore: risk,
                RiskBand: band,
                Confidence: HrTalentAiEngine.Confidence(persons.Count, 88m),
                PreviousScore: previous,
                Trend: HrTalentAiEngine.Trend(risk, previous),
                TopFactorCode: factors.FirstOrDefault()?.Code ?? "FEAT-SALARY",
                ActionKind: HrTalentAiEngine.ActionOf(band),
                Factors: factors));
        }

        // دستهٔ خطر به‌صورت نسبی نسبت به همین جمعیت تعیین می‌شود (نه آستانهٔ مطلق)
        var relativeBands = HrTalentAiEngine.AssignBands(
            result.Select(r => (r.PersonId, r.RiskScore)).ToList());
        return result
            .Select(r => r with
            {
                RiskBand = relativeBands.TryGetValue(r.PersonId, out var band) ? band : r.RiskBand,
                ActionKind = HrTalentAiEngine.ActionOf(
                    relativeBands.TryGetValue(r.PersonId, out var b2) ? b2 : r.RiskBand)
            })
            .ToList();
    }

    /// <summary>تبدیل تاریخ «۱۴۰۵/۰۹/۰۱» (فارسی یا لاتین) به عدد سریال برای مقایسه.</summary>
    public static int ToSerial(string? date)
    {
        if (string.IsNullOrWhiteSpace(date)) return 0;
        var chars = new char[date.Length];
        for (var i = 0; i < date.Length; i++)
        {
            var c = date[i];
            chars[i] = c >= '۰' && c <= '۹' ? (char)('0' + (c - '۰'))
                     : c >= '٠' && c <= '٩' ? (char)('0' + (c - '٠'))
                     : c;
        }
        var parts = new string(chars).Split(new[] { '/', '-', '.' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3) return 0;
        if (!int.TryParse(parts[0], out var y) || !int.TryParse(parts[1], out var m) || !int.TryParse(parts[2], out var d)) return 0;
        if (y < 100) y += 1400;
        if (m < 1 || m > 12 || d < 1 || d > 31) return 0;
        return y * 360 + (m - 1) * 30 + d;
    }

    public static int MonthsBetween(int from, int to)
    {
        var months = (to / 360) * 12 + ((to % 360) / 30) - ((from / 360) * 12 + ((from % 360) / 30));
        return months < 0 ? 0 : months;
    }
}
