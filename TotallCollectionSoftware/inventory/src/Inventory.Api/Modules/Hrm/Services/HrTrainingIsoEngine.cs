using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور آموزش سازمانی منطبق با استاندارد ISO 10015 (مرحله ۱):
/// • محاسبهٔ ماتریس آموزشی حرارتی (پرسنل × استاندارد دوره‌های پست/واحد) و درصد پوشش (Compliance)
/// • استخراج هوشمند نیازسنجی آموزشی (Auto-TNA) از ماتریس، ارزیابی عملکرد فاز ۵ و درخواست واحدها
/// • تحلیل ریزبرآورد هزینه و کنترل بودجهٔ واحدهای سازمانی (مصوب vs برآورد vs واقعی)
/// </summary>
public static class HrTrainingIsoEngine
{
    public sealed record MatrixCourseCol(int CourseId, string Code, string Title, string Kind, decimal Hours, int MandatoryCount);
    public sealed record MatrixCell(int CourseId, string Status, string Label, bool IsMandatory, string? RequirementKind, string? Detail, int RefresherMonths);
    public sealed record MatrixPersonRow(
        int PersonId, string PersonnelCode, string FullName, int? OrgUnitId, string UnitName,
        int? PositionId, string PositionTitle, int RequiredCount, int CompletedCount, int GapCount,
        int ExpiringCount, int InProgressCount, int CompliancePercent, List<MatrixCell> Cells);

    public sealed record MatrixResult(
        int TotalRequiredCells, int CompletedCells, int InProgressCells, int ExpiringCells, int GapCells,
        int OverallCompliancePercent,
        List<MatrixCourseCol> Courses,
        List<MatrixPersonRow> Rows);

    /// <summary>محاسبهٔ ماتریس آموزشی (پرسنل × دوره‌های مورد نیاز پست/واحد).</summary>
    public static async Task<MatrixResult> BuildMatrixAsync(
        HrmDbContext db, int? orgUnitId, int? categoryId, CancellationToken ct = default)
    {
        var reqs = await db.HrmLmsJobRequirements.AsNoTracking()
            .Where(r => r.IsActive)
            .ToListAsync(ct);

        var coursesQuery = db.HrmLmsCourses.AsNoTracking().Where(c => c.IsActive);
        if (categoryId is > 0) coursesQuery = coursesQuery.Where(c => c.CategoryId == categoryId.Value);
        var allCourses = await coursesQuery.OrderBy(c => c.Code).ToListAsync(ct);

        // ستون‌های ماتریس: دوره‌هایی که در استاندارد مشاغل آمده‌اند (اگر هیچ استانداری نبود، تا ۱۰ دورهٔ فعال)
        var reqCourseIds = reqs.Select(r => r.CourseId).Distinct().ToHashSet();
        var matrixCourses = reqCourseIds.Count > 0
            ? allCourses.Where(c => reqCourseIds.Contains(c.Id)).ToList()
            : allCourses.Take(10).ToList();

        var persons = await db.HrmEmpPersons.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.LastName).ThenBy(p => p.FirstName)
            .ToListAsync(ct);

        var emps = (await db.HrmEmpEmployments.AsNoTracking().ToListAsync(ct))
            .GroupBy(e => e.PersonId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First());

        var units = await db.HrmBaseOrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var positions = await db.HrmBasePositions.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Title, ct);
        var enrollments = await db.HrmLmsEnrollments.AsNoTracking().ToListAsync(ct);
        var skills = await db.HrmLmsSkills.AsNoTracking().ToListAsync(ct);

        var enrollLookup = enrollments
            .GroupBy(e => (e.PersonId, e.CourseId))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Progress).First());

        var today = HrmPersianCalendar.Today();
        var soonThreshold = AddJalaliDaysApprox(today, 60);

        var rows = new List<MatrixPersonRow>();
        int totReq = 0, totDone = 0, totProg = 0, totExp = 0, totGap = 0;

        foreach (var p in persons)
        {
            emps.TryGetValue(p.Id, out var emp);
            var uId = emp?.OrgUnitId;
            var posId = emp?.PositionId;
            if (orgUnitId is > 0 && uId != orgUnitId.Value) continue;

            var uName = uId.HasValue && units.TryGetValue(uId.Value, out var un) ? un : "سازمان";
            var posTitle = posId.HasValue && positions.TryGetValue(posId.Value, out var pt) ? pt : "کارشناس";

            var cells = new List<MatrixCell>();
            int rCnt = 0, cCnt = 0, gCnt = 0, eCnt = 0, ipCnt = 0;

            foreach (var c in matrixCourses)
            {
                // یافتن الزام منطبق با پست یا واحد (یا عمومی سازمانی که هر دو null باشند)
                var req = reqs.FirstOrDefault(r => r.CourseId == c.Id && r.PositionId.HasValue && r.PositionId == posId)
                       ?? reqs.FirstOrDefault(r => r.CourseId == c.Id && r.PositionId == null && r.OrgUnitId.HasValue && r.OrgUnitId == uId)
                       ?? reqs.FirstOrDefault(r => r.CourseId == c.Id && r.PositionId == null && r.OrgUnitId == null);

                enrollLookup.TryGetValue((p.Id, c.Id), out var enr);
                var matchedSkill = skills.FirstOrDefault(s =>
                    s.PersonId == p.Id && (s.SkillCode == c.Code || s.SkillCode == c.CompetencyCode || s.Title == c.Title));

                if (req == null)
                {
                    if (enr != null && (enr.Status == "تکمیل‌شده" || enr.Progress >= 100))
                        cells.Add(new MatrixCell(c.Id, "completed", "گذرانده (اختیاری)", false, null, $"پیشرفت {enr.Progress}%", 0));
                    else if (enr != null && enr.Status != "انصراف")
                        cells.Add(new MatrixCell(c.Id, "in_progress", $"در جریان ({enr.Progress}%)", false, null, enr.Status, 0));
                    else
                        cells.Add(new MatrixCell(c.Id, "na", "—", false, null, null, 0));
                    continue;
                }

                rCnt++; totReq++;
                var isDone = (enr != null && (enr.Status == "تکمیل‌شده" || enr.Progress >= 100)) || matchedSkill != null;
                if (isDone)
                {
                    var expiry = matchedSkill?.ExpiryDate;
                    if (string.IsNullOrWhiteSpace(expiry) && req.RefresherMonths > 0 && enr != null && !string.IsNullOrWhiteSpace(enr.EnrolledDate))
                    {
                        expiry = AddJalaliMonthsApprox(enr.EnrolledDate, req.RefresherMonths);
                    }

                    if (!string.IsNullOrWhiteSpace(expiry) && string.CompareOrdinal(expiry, today) < 0)
                    {
                        gCnt++; totGap++;
                        cells.Add(new MatrixCell(c.Id, "gap", "منقضی (بازآموزی)", req.IsMandatory, req.RequirementKind, $"انقضا: {expiry}", req.RefresherMonths));
                    }
                    else if (!string.IsNullOrWhiteSpace(expiry) && string.CompareOrdinal(expiry, soonThreshold) <= 0)
                    {
                        eCnt++; totExp++; cCnt++; totDone++;
                        cells.Add(new MatrixCell(c.Id, "expiring", "نزدیک به انقضا", req.IsMandatory, req.RequirementKind, $"انقضا: {expiry}", req.RefresherMonths));
                    }
                    else
                    {
                        cCnt++; totDone++;
                        cells.Add(new MatrixCell(c.Id, "completed", "معتبر", req.IsMandatory, req.RequirementKind,
                            !string.IsNullOrWhiteSpace(expiry) ? $"معتبر تا {expiry}" : "تکمیل‌شده", req.RefresherMonths));
                    }
                }
                else if (enr != null && enr.Status != "انصراف")
                {
                    ipCnt++; totProg++;
                    cells.Add(new MatrixCell(c.Id, "in_progress", $"در جریان ({enr.Progress}%)", req.IsMandatory, req.RequirementKind, enr.Status, req.RefresherMonths));
                }
                else
                {
                    gCnt++; totGap++;
                    cells.Add(new MatrixCell(c.Id, "gap", req.IsMandatory ? "شکاف الزامی" : "نیاز شغلی", req.IsMandatory, req.RequirementKind, req.RequirementKind, req.RefresherMonths));
                }
            }

            var compPct = rCnt > 0 ? (int)Math.Round(cCnt * 100.0 / rCnt) : 100;
            rows.Add(new MatrixPersonRow(
                p.Id, p.PersonnelCode, $"{p.FirstName} {p.LastName}".Trim(),
                uId, uName, posId, posTitle, rCnt, cCnt, gCnt, eCnt, ipCnt, compPct, cells));
        }

        var cols = matrixCourses.Select(c => new MatrixCourseCol(
            c.Id, c.Code, c.Title, c.Kind, c.Hours,
            rows.Count(r => r.Cells.Any(cell => cell.CourseId == c.Id && cell.Status != "na")))).ToList();

        var overall = totReq > 0 ? (int)Math.Round(totDone * 100.0 / totReq) : 100;
        return new MatrixResult(totReq, totDone, totProg, totExp, totGap, overall, cols, rows);
    }

    /// <summary>استخراج خودکار نیازسنجی آموزشی (Auto-TNA) از ۳ منبع: ماتریس شغلی، فاز ۵ عملکرد، و درخواست‌های مصوب واحدها.</summary>
    public static async Task<(int Added, int Updated)> SyncTnaNeedsAsync(
        HrmDbContext db, short year, CancellationToken ct = default)
    {
        int added = 0, updated = 0;
        var existing = await db.HrmLmsNeeds.Where(n => n.Year == year).ToListAsync(ct);
        var courses = await db.HrmLmsCourses.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);

        // ۱. از شکاف‌های ماتریس آموزشی
        var matrix = await BuildMatrixAsync(db, null, null, ct);
        var matrixGaps = new Dictionary<(int CourseId, int? OrgUnitId), int>();
        foreach (var row in matrix.Rows)
        {
            foreach (var cell in row.Cells.Where(c => c.Status == "gap" || c.Status == "expiring"))
            {
                var key = (cell.CourseId, row.OrgUnitId);
                matrixGaps[key] = matrixGaps.TryGetValue(key, out var cnt) ? cnt + 1 : 1;
            }
        }
        foreach (var kv in matrixGaps)
        {
            if (!courses.TryGetValue(kv.Key.CourseId, out var c)) continue;
            var cur = existing.FirstOrDefault(n => n.Source == "ماتریس شغلی" && n.CourseId == c.Id && n.OrgUnitId == kv.Key.OrgUnitId);
            var score = Math.Clamp(55 + kv.Value * 8, 40, 100);
            var estCost = c.Cost * kv.Value;
            if (cur == null)
            {
                cur = new HrmLmsNeed
                {
                    Year = year, Source = "ماتریس شغلی", OrgUnitId = kv.Key.OrgUnitId,
                    CourseId = c.Id, Title = c.Title, CompetencyCode = c.CompetencyCode,
                    TargetCount = kv.Value, PriorityScore = score,
                    EstimatedHours = c.Hours * kv.Value, EstimatedCost = estCost,
                    Status = "شناسایی‌شده", Note = "استخراج خودکار از شکاف ماتریس استاندارد مشاغل",
                    CreatedAt = DateTime.UtcNow
                };
                db.HrmLmsNeeds.Add(cur);
                existing.Add(cur);
                added++;
            }
            else if (cur.Status is "شناسایی‌شده" or "اولویت‌بندی‌شده")
            {
                cur.TargetCount = kv.Value;
                cur.PriorityScore = score;
                cur.EstimatedHours = c.Hours * kv.Value;
                cur.EstimatedCost = estCost;
                updated++;
            }
        }

        // ۲. از شکاف‌های ارزیابی عملکرد فاز ۵ (Hrm_PRF_PersonCompetency)
        var comps = await db.HrmPrfCompetencies.AsNoTracking().ToDictionaryAsync(c => c.Code, ct);
        var perfGaps = await db.HrmPrfPersonCompetencies.AsNoTracking()
            .Where(pc => pc.TargetLevel > pc.CurrentLevel).ToListAsync(ct);
        foreach (var grp in perfGaps.GroupBy(g => g.CompetencyCode))
        {
            var matchedCourse = courses.Values.FirstOrDefault(c => c.CompetencyCode == grp.Key);
            var compTitle = comps.TryGetValue(grp.Key, out var cm) ? cm.Title : grp.Key;
            var cnt = grp.Select(x => x.PersonId).Distinct().Count();
            var cur = existing.FirstOrDefault(n => n.Source == "ارزیابی عملکرد" && n.CompetencyCode == grp.Key);
            var title = matchedCourse != null ? matchedCourse.Title : $"توسعه شایستگی: {compTitle}";
            var avgGap = grp.Average(x => x.TargetLevel - x.CurrentLevel);
            var score = Math.Clamp((int)Math.Round(50 + cnt * 6 + avgGap * 12), 45, 98);
            var hours = (matchedCourse?.Hours ?? 16m) * cnt;
            var cost = (matchedCourse?.Cost ?? 8_000_000m) * cnt;

            if (cur == null)
            {
                cur = new HrmLmsNeed
                {
                    Year = year, Source = "ارزیابی عملکرد", CourseId = matchedCourse?.Id,
                    Title = title, CompetencyCode = grp.Key, TargetCount = cnt,
                    PriorityScore = score, EstimatedHours = hours, EstimatedCost = cost,
                    Status = "شناسایی‌شده", Note = $"استخراج خودکار از شکاف شایستگی فاز ۵ ({cnt} پرسنل)",
                    CreatedAt = DateTime.UtcNow
                };
                db.HrmLmsNeeds.Add(cur);
                existing.Add(cur);
                added++;
            }
            else if (cur.Status is "شناسایی‌شده" or "اولویت‌بندی‌شده")
            {
                cur.TargetCount = cnt;
                cur.PriorityScore = score;
                cur.EstimatedHours = hours;
                cur.EstimatedCost = cost;
                updated++;
            }
        }

        // ۳. از درخواست‌های واحدها که به تأیید نهایی (مرحله ۴) رسیده‌اند
        var approvedReqs = await db.HrmLmsUnitRequests.AsNoTracking()
            .Where(r => r.Year == year && r.WorkflowStep == 4).ToListAsync(ct);
        foreach (var r in approvedReqs)
        {
            if (existing.Any(n => n.UnitRequestId == r.Id)) continue;
            var courseHours = r.CourseId.HasValue && courses.TryGetValue(r.CourseId.Value, out var c) ? c.Hours : 16m;
            var score = r.Priority == "فوری" ? 95 : r.Priority == "بالا" ? 80 : 65;
            var need = new HrmLmsNeed
            {
                Year = year, Source = "درخواست واحد", OrgUnitId = r.OrgUnitId,
                CourseId = r.CourseId, Title = r.ProposedTitle, TargetCount = Math.Max(1, r.TargetCount),
                PriorityScore = score, EstimatedHours = courseHours * Math.Max(1, r.TargetCount),
                EstimatedCost = r.EstimatedCost, Status = "اولویت‌بندی‌شده",
                UnitRequestId = r.Id, Note = $"ایجادشده از درخواست مصوب {r.Code}",
                CreatedAt = DateTime.UtcNow
            };
            db.HrmLmsNeeds.Add(need);
            existing.Add(need);
            added++;
        }

        await db.SaveChangesAsync(ct);
        return (added, updated);
    }

    /// <summary>محاسبهٔ جمع ریزبرآورد هزینه (مستقیم + غیرمستقیم).</summary>
    public static void ComputeEstimateTotals(HrmLmsCostEstimate e)
    {
        e.TotalDirect = e.InstructorFee + e.VenueFee + e.CateringFee + e.MaterialsFee + e.ExamCertFee + e.TravelMiscFee;
        e.TotalEstimated = e.TotalDirect + e.IndirectCost;
    }

    private static string AddJalaliMonthsApprox(string jalali, int months)
    {
        var p = jalali.Split('/');
        if (p.Length != 3 || !int.TryParse(p[0], out var y) || !int.TryParse(p[1], out var m) || !int.TryParse(p[2], out var d))
            return jalali;
        var total = (y * 12 + (m - 1)) + months;
        var ny = total / 12;
        var nm = (total % 12) + 1;
        var nd = Math.Min(d, nm <= 6 ? 31 : nm <= 11 ? 30 : 29);
        return $"{ny:0000}/{nm:00}/{nd:00}";
    }

    private static string AddJalaliDaysApprox(string jalali, int days)
        => AddJalaliMonthsApprox(jalali, Math.Max(1, days / 30));
}
