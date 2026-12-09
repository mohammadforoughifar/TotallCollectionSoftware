using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور سازمانی فاز ۹ — گزارش‌ساز پویا بر پایهٔ داده‌های زندهٔ فازهای ۱ تا ۸،
/// خروجی واقعی Excel (.xlsx راست‌به‌چپ فارسی با ClosedXML) و CSV (UTF-8 BOM)،
/// و تحلیل هوش تجاری و بستهٔ مدیریتی هیئت‌مدیره (کلیه مبالغ به ریال و تاریخ‌ها شمسی).
/// </summary>
public static class HrReportEnterpriseEngine
{
    public sealed record ReportSourceMeta(string Code, string Title, string Category, string Description, bool HasMoney);
    public sealed record DynamicReportColumn(string Key, string Header, bool IsMoney = false, bool IsNumber = false);
    public sealed record DynamicReportFilter(
        string Source,
        int? OrgUnitId = null,
        string? FromDate = null,
        string? ToDate = null,
        short? Year = null,
        byte? MonthNo = null,
        string? Query = null);

    public sealed record DynamicReportResult(
        string Source,
        string Title,
        string Category,
        string GeneratedAt,
        string FilterSummary,
        List<DynamicReportColumn> Columns,
        List<Dictionary<string, object?>> Rows,
        Dictionary<string, decimal> Totals);

    public static readonly IReadOnlyList<ReportSourceMeta> Sources = new[]
    {
        new ReportSourceMeta("Hrm_EMP_Person", "فهرست جامع پرسنل و حقوق پایه", "پرسنلی", "اطلاعات هویتی، واحد سازمانی، تاریخ استخدام شمسی و حقوق پایه (ریال)", true),
        new ReportSourceMeta("Hrm_PAY_Payslip", "فیش‌ها و هزینه‌های حقوق و دستمزد", "حقوق و دستمزد", "ناخالص، بیمه، مالیات، کسور وام و خالص پرداختی ماهانه (ریال)", true),
        new ReportSourceMeta("Hrm_ATT_Monthly", "کارکرد، اضافه‌کار و تأخیر ماهانه", "حضور و غیاب", "روزهای حضور، غیبت، مرخصی، تأخیر و اضافه‌کار پرسنل", false),
        new ReportSourceMeta("Hrm_ATT_LeaveRequest", "گزارش درخواست‌های مرخصی", "حضور و غیاب", "مرخصی‌های روزانه و ساعتی با تاریخ شمسی و وضعیت تأیید", false),
        new ReportSourceMeta("Hrm_LMS_Enrollment", "آموزش و توسعه کارکنان (فاز ۶)", "آموزش", "دوره‌ها، ساعت آموزش، پیشرفت، نمره و وضعیت گواهینامه", false),
        new ReportSourceMeta("Hrm_WEL_Loan", "وام و تسهیلات پرسنلی (فاز ۷)", "رفاه و تسهیلات", "اصل وام، کل بازپرداخت، اقساط پرداخت‌شده و مانده بدهی (ریال)", true),
        new ReportSourceMeta("Hrm_WEL_Insurance", "بیمه تکمیلی درمان (فاز ۷)", "رفاه و تسهیلات", "طرح بیمه، افراد تحت تکفل، سهم ماهانه شرکت و سهم کارمند (ریال)", true),
        new ReportSourceMeta("Hrm_IRC_Case", "پرونده‌های روابط کار و مهلت SLA (فاز ۸)", "روابط کار", "وضعیت رسیدگی پرونده‌ها، تاریخ گشایش شمسی و انطباق با مهلت قانونی", false),
        new ReportSourceMeta("Hrm_IRC_Termination", "پایان خدمت و تسویه‌حساب قانون کار (فاز ۸)", "روابط کار", "سنوات خدمت، بازخرید مرخصی، کسر مانده وام فاز ۷ و وضعیت مفاصاحساب (ریال)", true),
    };

    /// <summary>بررسی قرار گرفتن تاریخ شمسی YYYY/MM/DD در بازهٔ انتخابی.</summary>
    public static bool InShamsiRange(string? date, string? fromDate, string? toDate)
    {
        if (string.IsNullOrWhiteSpace(fromDate) && string.IsNullOrWhiteSpace(toDate)) return true;
        if (string.IsNullOrWhiteSpace(date)) return false;
        var d = date.Trim();
        if (!string.IsNullOrWhiteSpace(fromDate) && string.CompareOrdinal(d, fromDate.Trim()) < 0) return false;
        if (!string.IsNullOrWhiteSpace(toDate) && string.CompareOrdinal(d, toDate.Trim()) > 0) return false;
        return true;
    }

    /// <summary>محاسبهٔ امتیاز ترکیبی کارت امتیاز واحد سازمانی (۰ تا ۱۰۰).</summary>
    public static (decimal Score, string Grade) ComputeUnitScore(
        decimal attendanceRate,
        decimal performanceScore,
        decimal trainingCompletionRate,
        decimal disciplinaryRiskPenalty)
    {
        var att = Math.Clamp(attendanceRate, 0m, 100m);
        var prf = Math.Clamp(performanceScore, 0m, 100m);
        var trn = Math.Clamp(trainingCompletionRate, 0m, 100m);
        var risk = Math.Clamp(disciplinaryRiskPenalty, 0m, 40m);
        var raw = att * 0.35m + prf * 0.35m + trn * 0.30m - risk * 0.5m;
        var score = Math.Round(Math.Clamp(raw, 0m, 100m), 1);
        return (score, HrReportEngine.Grade(score));
    }

    /// <summary>اجرای زندهٔ گزارش پویا از جداول واقعی دیتابیس.</summary>
    public static async Task<DynamicReportResult> BuildDynamicReportAsync(
        HrmDbContext db, DynamicReportFilter filter, CancellationToken ct = default)
    {
        var meta = Sources.FirstOrDefault(s => s.Code.Equals(filter.Source, StringComparison.OrdinalIgnoreCase))
                   ?? Sources[0];

        var persons = await db.HrmEmpPersons.AsNoTracking()
            .OrderBy(p => p.LastName).ThenBy(p => p.FirstName).ToListAsync(ct);
        var personMap = persons.ToDictionary(p => p.Id);

        var employments = await db.HrmEmpEmployments.AsNoTracking()
            .OrderByDescending(e => e.Id).ToListAsync(ct);
        var latestEmp = employments.GroupBy(e => e.PersonId).ToDictionary(g => g.Key, g => g.First());

        var units = await db.HrmBaseOrgUnits.AsNoTracking().ToListAsync(ct);
        var unitMap = units.ToDictionary(u => u.Id, u => u.Name);

        var positions = await db.HrmBasePositions.AsNoTracking().ToListAsync(ct);
        var posMap = positions.ToDictionary(p => p.Id, p => p.Title);

        string UnitOf(int pid) => latestEmp.TryGetValue(pid, out var e) && e.OrgUnitId != null && unitMap.TryGetValue(e.OrgUnitId.Value, out var un) ? un : "—";
        int? UnitIdOf(int pid) => latestEmp.TryGetValue(pid, out var e) ? e.OrgUnitId : null;
        string PosOf(int pid) => latestEmp.TryGetValue(pid, out var e) && e.PositionId != null && posMap.TryGetValue(e.PositionId.Value, out var pn) ? pn : "—";
        bool MatchUnit(int pid) => !filter.OrgUnitId.HasValue || filter.OrgUnitId.Value <= 0 || UnitIdOf(pid) == filter.OrgUnitId.Value;

        var cols = new List<DynamicReportColumn>();
        var rows = new List<Dictionary<string, object?>>();
        var year = filter.Year is > 1300 ? filter.Year.Value : HrmPersianCalendar.CurrentYear();
        var month = filter.MonthNo is >= 1 and <= 12 ? filter.MonthNo.Value : (byte)9;

        switch (meta.Code)
        {
            case "Hrm_EMP_Person":
                cols.AddRange(new[]
                {
                    new DynamicReportColumn("personnelCode", "کد پرسنلی"),
                    new DynamicReportColumn("fullName", "نام و نام خانوادگی"),
                    new DynamicReportColumn("nationalId", "کد ملی"),
                    new DynamicReportColumn("orgUnit", "واحد سازمانی"),
                    new DynamicReportColumn("position", "سمت شغلی"),
                    new DynamicReportColumn("hireDate", "تاریخ استخدام (شمسی)"),
                    new DynamicReportColumn("baseSalary", "حقوق پایه (ریال)", IsMoney: true, IsNumber: true),
                    new DynamicReportColumn("status", "وضعیت")
                });
                foreach (var p in persons)
                {
                    if (!MatchUnit(p.Id)) continue;
                    latestEmp.TryGetValue(p.Id, out var emp);
                    if (!InShamsiRange(emp?.HireDate, filter.FromDate, filter.ToDate)) continue;
                    rows.Add(new()
                    {
                        ["personnelCode"] = p.PersonnelCode, ["fullName"] = p.FullName, ["nationalId"] = p.NationalId,
                        ["orgUnit"] = UnitOf(p.Id), ["position"] = PosOf(p.Id), ["hireDate"] = emp?.HireDate ?? "—",
                        ["baseSalary"] = emp?.BaseSalary ?? 0m, ["status"] = p.IsActive ? "فعال" : "غیرفعال"
                    });
                }
                break;

            case "Hrm_PAY_Payslip":
                cols.AddRange(new[]
                {
                    new DynamicReportColumn("period", "دوره (شمسی)"),
                    new DynamicReportColumn("personnelCode", "کد پرسنلی"),
                    new DynamicReportColumn("fullName", "نام پرسنل"),
                    new DynamicReportColumn("orgUnit", "واحد سازمانی"),
                    new DynamicReportColumn("gross", "حقوق ناخالص (ریال)", true, true),
                    new DynamicReportColumn("insEmp", "بیمه سهم کارمند (ریال)", true, true),
                    new DynamicReportColumn("tax", "مالیات (ریال)", true, true),
                    new DynamicReportColumn("loan", "کسر وام (ریال)", true, true),
                    new DynamicReportColumn("net", "خالص پرداختی (ریال)", true, true),
                });
                var slips = await db.HrmPayPayslips.AsNoTracking()
                    .Where(s => (!filter.Year.HasValue || s.Year == year) && (!filter.MonthNo.HasValue || s.MonthNo == month))
                    .OrderByDescending(s => s.Year).ThenByDescending(s => s.MonthNo).Take(500).ToListAsync(ct);
                foreach (var s in slips)
                {
                    if (!MatchUnit(s.PersonId)) continue;
                    personMap.TryGetValue(s.PersonId, out var p);
                    rows.Add(new()
                    {
                        ["period"] = $"{s.Year}/{s.MonthNo:00}",
                        ["personnelCode"] = p?.PersonnelCode ?? "—", ["fullName"] = p?.FullName ?? $"#{s.PersonId}",
                        ["orgUnit"] = UnitOf(s.PersonId),
                        ["gross"] = s.GrossAmount, ["insEmp"] = s.InsuranceEmployee,
                        ["tax"] = s.TaxAmount, ["loan"] = s.LoanDeduction, ["net"] = s.NetAmount
                    });
                }
                break;

            case "Hrm_ATT_Monthly":
                cols.AddRange(new[]
                {
                    new DynamicReportColumn("period", "دوره (شمسی)"),
                    new DynamicReportColumn("personnelCode", "کد پرسنلی"),
                    new DynamicReportColumn("fullName", "نام پرسنل"),
                    new DynamicReportColumn("orgUnit", "واحد سازمانی"),
                    new DynamicReportColumn("present", "روز حضور", false, true),
                    new DynamicReportColumn("absent", "روز غیبت", false, true),
                    new DynamicReportColumn("leave", "روز مرخصی", false, true),
                    new DynamicReportColumn("lateMin", "تأخیر (دقیقه)", false, true),
                    new DynamicReportColumn("otHours", "اضافه‌کار (ساعت)", false, true),
                });
                var atts = await db.HrmAttMonthlies.AsNoTracking()
                    .Where(a => (!filter.Year.HasValue || a.Year == year) && (!filter.MonthNo.HasValue || a.MonthNo == month))
                    .OrderByDescending(a => a.Year).ThenByDescending(a => a.MonthNo).Take(500).ToListAsync(ct);
                foreach (var a in atts)
                {
                    if (!MatchUnit(a.PersonId)) continue;
                    personMap.TryGetValue(a.PersonId, out var p);
                    rows.Add(new()
                    {
                        ["period"] = $"{a.Year}/{a.MonthNo:00}",
                        ["personnelCode"] = p?.PersonnelCode ?? "—", ["fullName"] = p?.FullName ?? $"#{a.PersonId}",
                        ["orgUnit"] = UnitOf(a.PersonId),
                        ["present"] = (decimal)a.PresentDays, ["absent"] = (decimal)a.AbsentDays, ["leave"] = (decimal)a.LeaveDays,
                        ["lateMin"] = (decimal)a.LateMinutes, ["otHours"] = Math.Round(a.OvertimeMinutes / 60m, 1)
                    });
                }
                break;

            case "Hrm_ATT_LeaveRequest":
                cols.AddRange(new[]
                {
                    new DynamicReportColumn("personnelCode", "کد پرسنلی"),
                    new DynamicReportColumn("fullName", "نام پرسنل"),
                    new DynamicReportColumn("orgUnit", "واحد سازمانی"),
                    new DynamicReportColumn("leaveType", "نوع مرخصی"),
                    new DynamicReportColumn("fromDate", "از تاریخ (شمسی)"),
                    new DynamicReportColumn("toDate", "تا تاریخ (شمسی)"),
                    new DynamicReportColumn("days", "مدت (روز)", false, true),
                    new DynamicReportColumn("status", "وضعیت")
                });
                var leaves = await db.HrmAttLeaveRequests.AsNoTracking().OrderByDescending(l => l.Id).Take(500).ToListAsync(ct);
                foreach (var l in leaves)
                {
                    if (!MatchUnit(l.PersonId) || !InShamsiRange(l.FromDate, filter.FromDate, filter.ToDate)) continue;
                    personMap.TryGetValue(l.PersonId, out var p);
                    rows.Add(new()
                    {
                        ["personnelCode"] = p?.PersonnelCode ?? "—", ["fullName"] = p?.FullName ?? $"#{l.PersonId}",
                        ["orgUnit"] = UnitOf(l.PersonId), ["leaveType"] = l.LeaveTypeCode,
                        ["fromDate"] = l.FromDate, ["toDate"] = l.ToDate, ["days"] = l.Days, ["status"] = l.Status
                    });
                }
                break;

            case "Hrm_LMS_Enrollment":
                cols.AddRange(new[]
                {
                    new DynamicReportColumn("personnelCode", "کد پرسنلی"),
                    new DynamicReportColumn("fullName", "فراگیر"),
                    new DynamicReportColumn("orgUnit", "واحد سازمانی"),
                    new DynamicReportColumn("course", "عنوان دوره"),
                    new DynamicReportColumn("hours", "ساعت دوره", false, true),
                    new DynamicReportColumn("progress", "پیشرفت (%)", false, true),
                    new DynamicReportColumn("attendance", "درصد حضور (%)", false, true),
                    new DynamicReportColumn("cost", "هزینه آموزش (ریال)", true, true),
                    new DynamicReportColumn("status", "وضعیت")
                });
                var courses = await db.HrmLmsCourses.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
                var enrolls = await db.HrmLmsEnrollments.AsNoTracking().OrderByDescending(e => e.Id).Take(500).ToListAsync(ct);
                foreach (var e in enrolls)
                {
                    if (!MatchUnit(e.PersonId)) continue;
                    personMap.TryGetValue(e.PersonId, out var p);
                    courses.TryGetValue(e.CourseId, out var c);
                    rows.Add(new()
                    {
                        ["personnelCode"] = p?.PersonnelCode ?? "—", ["fullName"] = p?.FullName ?? $"#{e.PersonId}",
                        ["orgUnit"] = UnitOf(e.PersonId), ["course"] = c?.Title ?? $"#{e.CourseId}",
                        ["hours"] = (decimal)(c?.Hours ?? 0), ["progress"] = (decimal)e.Progress,
                        ["attendance"] = e.AttendancePercent, ["cost"] = e.Cost, ["status"] = e.Status
                    });
                }
                break;

            case "Hrm_WEL_Loan":
                cols.AddRange(new[]
                {
                    new DynamicReportColumn("code", "کد وام"),
                    new DynamicReportColumn("fullName", "پرسنل"),
                    new DynamicReportColumn("orgUnit", "واحد سازمانی"),
                    new DynamicReportColumn("loanType", "نوع وام"),
                    new DynamicReportColumn("reqDate", "تاریخ درخواست (شمسی)"),
                    new DynamicReportColumn("principal", "اصل وام (ریال)", true, true),
                    new DynamicReportColumn("repayable", "جمع بازپرداخت (ریال)", true, true),
                    new DynamicReportColumn("paid", "پرداخت‌شده (ریال)", true, true),
                    new DynamicReportColumn("remaining", "مانده بدهی (ریال)", true, true),
                    new DynamicReportColumn("status", "وضعیت")
                });
                var loans = await db.HrmWelLoans.AsNoTracking().OrderByDescending(l => l.Id).ToListAsync(ct);
                foreach (var l in loans)
                {
                    if (!MatchUnit(l.PersonId) || !InShamsiRange(l.RequestDate, filter.FromDate, filter.ToDate)) continue;
                    personMap.TryGetValue(l.PersonId, out var p);
                    rows.Add(new()
                    {
                        ["code"] = l.Code, ["fullName"] = p?.FullName ?? $"#{l.PersonId}", ["orgUnit"] = UnitOf(l.PersonId),
                        ["loanType"] = l.LoanType, ["reqDate"] = l.RequestDate,
                        ["principal"] = l.PrincipalAmount, ["repayable"] = l.TotalRepayable,
                        ["paid"] = l.PaidAmount, ["remaining"] = Math.Max(0m, l.TotalRepayable - l.PaidAmount),
                        ["status"] = l.Status
                    });
                }
                break;

            case "Hrm_WEL_Insurance":
                cols.AddRange(new[]
                {
                    new DynamicReportColumn("policyNo", "شماره بیمه‌نامه"),
                    new DynamicReportColumn("fullName", "پرسنل"),
                    new DynamicReportColumn("orgUnit", "واحد سازمانی"),
                    new DynamicReportColumn("plan", "طرح بیمه"),
                    new DynamicReportColumn("lives", "تعداد افراد", false, true),
                    new DynamicReportColumn("total", "حق‌بیمه کل ماهانه (ریال)", true, true),
                    new DynamicReportColumn("compShare", "سهم شرکت (ریال)", true, true),
                    new DynamicReportColumn("empShare", "سهم کارمند (ریال)", true, true),
                    new DynamicReportColumn("status", "وضعیت")
                });
                var insList = await db.HrmWelInsurances.AsNoTracking().OrderByDescending(i => i.Id).ToListAsync(ct);
                foreach (var ins in insList)
                {
                    if (!MatchUnit(ins.PersonId)) continue;
                    personMap.TryGetValue(ins.PersonId, out var p);
                    rows.Add(new()
                    {
                        ["policyNo"] = ins.PolicyNo, ["fullName"] = p?.FullName ?? $"#{ins.PersonId}",
                        ["orgUnit"] = UnitOf(ins.PersonId), ["plan"] = ins.PlanName,
                        ["lives"] = (decimal)(1 + ins.DependentsCount),
                        ["total"] = ins.TotalMonthlyPremium, ["compShare"] = ins.CompanyMonthlyShare,
                        ["empShare"] = ins.EmployeeMonthlyShare, ["status"] = ins.Status
                    });
                }
                break;

            case "Hrm_IRC_Case":
                cols.AddRange(new[]
                {
                    new DynamicReportColumn("code", "کد پرونده"),
                    new DynamicReportColumn("fullName", "پرسنل"),
                    new DynamicReportColumn("kind", "نوع پرونده"),
                    new DynamicReportColumn("subject", "موضوع"),
                    new DynamicReportColumn("openDate", "تاریخ گشایش (شمسی)"),
                    new DynamicReportColumn("sla", "مهلت SLA (روز)", false, true),
                    new DynamicReportColumn("owner", "مسئول رسیدگی"),
                    new DynamicReportColumn("status", "وضعیت")
                });
                var cases = await db.HrmIrcCases.AsNoTracking().OrderByDescending(c => c.Id).ToListAsync(ct);
                foreach (var c in cases)
                {
                    if (c.PersonId.HasValue && !MatchUnit(c.PersonId.Value)) continue;
                    if (!InShamsiRange(c.OpenDate, filter.FromDate, filter.ToDate)) continue;
                    HrmEmpPerson? p = null;
                    if (c.PersonId.HasValue) personMap.TryGetValue(c.PersonId.Value, out p);
                    rows.Add(new()
                    {
                        ["code"] = c.Code, ["fullName"] = p?.FullName ?? "عمومی", ["kind"] = c.Kind,
                        ["subject"] = c.Subject, ["openDate"] = c.OpenDate, ["sla"] = (decimal)c.SlaDays,
                        ["owner"] = c.Owner ?? "—", ["status"] = c.Status
                    });
                }
                break;

            case "Hrm_IRC_Termination":
                cols.AddRange(new[]
                {
                    new DynamicReportColumn("code", "کد پرونده"),
                    new DynamicReportColumn("fullName", "پرسنل"),
                    new DynamicReportColumn("orgUnit", "واحد سازمانی"),
                    new DynamicReportColumn("kind", "نوع خروج"),
                    new DynamicReportColumn("effDate", "تاریخ قطع همکاری (شمسی)"),
                    new DynamicReportColumn("salary", "آخرین مزد (ریال)", true, true),
                    new DynamicReportColumn("severance", "سنوات خدمت (ریال)", true, true),
                    new DynamicReportColumn("leavePay", "بازخرید مرخصی (ریال)", true, true),
                    new DynamicReportColumn("loanDebt", "مانده وام فاز ۷ (ریال)", true, true),
                    new DynamicReportColumn("status", "وضعیت")
                });
                var terms = await db.HrmIrcTerminations.AsNoTracking().OrderByDescending(t => t.Id).ToListAsync(ct);
                var activeLoans = await db.HrmWelLoans.AsNoTracking().Where(l => l.WorkflowStep == 3).ToListAsync(ct);
                foreach (var t in terms)
                {
                    if (!MatchUnit(t.PersonId) || !InShamsiRange(t.EffectiveDate, filter.FromDate, filter.ToDate)) continue;
                    personMap.TryGetValue(t.PersonId, out var p);
                    var ld = activeLoans.Where(l => l.PersonId == t.PersonId).Sum(l => Math.Max(0m, l.TotalRepayable - l.PaidAmount));
                    rows.Add(new()
                    {
                        ["code"] = t.Code, ["fullName"] = p?.FullName ?? $"#{t.PersonId}", ["orgUnit"] = UnitOf(t.PersonId),
                        ["kind"] = t.Kind, ["effDate"] = t.EffectiveDate, ["salary"] = t.LastSalary,
                        ["severance"] = t.SeverancePay, ["leavePay"] = t.LeavePay, ["loanDebt"] = ld, ["status"] = t.Status
                    });
                }
                break;
        }

        // فیلتر جستجوی متنی آزاد
        if (!string.IsNullOrWhiteSpace(filter.Query))
        {
            var q = filter.Query.Trim();
            rows = rows.Where(r => r.Values.Any(v => v != null && v.ToString()!.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
        }

        // محاسبه جمع کل ستون‌های عددی/ریالی
        var totals = new Dictionary<string, decimal>();
        foreach (var col in cols.Where(c => c.IsNumber))
        {
            decimal sum = 0m;
            foreach (var r in rows)
                if (r.TryGetValue(col.Key, out var val) && val != null && decimal.TryParse(val.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
                    sum += d;
            totals[col.Key] = Math.Round(sum, 2);
        }

        var parts = new List<string>();
        if (filter.OrgUnitId is > 0 && unitMap.TryGetValue(filter.OrgUnitId.Value, out var uName)) parts.Add($"واحد: {uName}");
        if (!string.IsNullOrWhiteSpace(filter.FromDate)) parts.Add($"از {filter.FromDate}");
        if (!string.IsNullOrWhiteSpace(filter.ToDate)) parts.Add($"تا {filter.ToDate}");
        if (!string.IsNullOrWhiteSpace(filter.Query)) parts.Add($"جستجو: «{filter.Query}»");
        var filterText = parts.Count == 0 ? "همهٔ داده‌ها (بدون محدودیت)" : string.Join(" · ", parts);

        return new DynamicReportResult(meta.Code, meta.Title, meta.Category, HrmPersianCalendar.TodayTime(), filterText, cols, rows, totals);
    }

    /// <summary>تولید خروجی CSV با UTF-8 BOM (سازگار با اکسل فارسی).</summary>
    public static byte[] BuildCsvBytes(DynamicReportResult report)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", report.Columns.Select(c => CsvCell(c.Header))));
        foreach (var row in report.Rows)
        {
            sb.AppendLine(string.Join(",", report.Columns.Select(c =>
            {
                row.TryGetValue(c.Key, out var v);
                if (v is decimal dec && c.IsMoney) return CsvCell(dec.ToString("0"));
                return CsvCell(v?.ToString() ?? "");
            })));
        }
        if (report.Totals.Count > 0)
        {
            sb.AppendLine(string.Join(",", report.Columns.Select((c, idx) =>
            {
                if (idx == 0) return CsvCell("جمع کل");
                return report.Totals.TryGetValue(c.Key, out var t) ? CsvCell(c.IsMoney ? t.ToString("0") : t.ToString("0.##")) : "";
            })));
        }
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    /// <summary>تولید فایل واقعی Excel (.xlsx) راست‌به‌چپ فارسی با ClosedXML.</summary>
    public static byte[] BuildExcelBytes(DynamicReportResult report)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("گزارش منابع انسانی");
        ws.RightToLeft = true;
        ws.Style.Font.FontName = "Tahoma";
        ws.Style.Font.FontSize = 10;

        // سربرگ سند
        var colCount = Math.Max(1, report.Columns.Count);
        ws.Range(1, 1, 1, colCount).Merge().Value = report.Title + " — سامانه جامع منابع انسانی (HRM)";
        ws.Range(1, 1, 1, colCount).Style.Font.Bold = true;
        ws.Range(1, 1, 1, colCount).Style.Font.FontSize = 13;
        ws.Range(1, 1, 1, colCount).Style.Fill.BackgroundColor = XLColor.FromHtml("#0f766e");
        ws.Range(1, 1, 1, colCount).Style.Font.FontColor = XLColor.White;
        ws.Range(1, 1, 1, colCount).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        ws.Range(2, 1, 2, colCount).Merge().Value = $"تاریخ استخراج (شمسی): {report.GeneratedAt}  |  فیلترها: {report.FilterSummary}  |  تعداد ردیف: {report.Rows.Count}";
        ws.Range(2, 1, 2, colCount).Style.Fill.BackgroundColor = XLColor.FromHtml("#f1f5f9");
        ws.Range(2, 1, 2, colCount).Style.Font.FontSize = 9;

        // سرستون‌ها
        var headerRow = 4;
        for (var c = 0; c < report.Columns.Count; c++)
        {
            var cell = ws.Cell(headerRow, c + 1);
            cell.Value = report.Columns[c].Header;
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1e3a8a");
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        }

        // داده‌ها
        for (var r = 0; r < report.Rows.Count; r++)
        {
            var rowNum = headerRow + 1 + r;
            var dict = report.Rows[r];
            for (var c = 0; c < report.Columns.Count; c++)
            {
                var col = report.Columns[c];
                var cell = ws.Cell(rowNum, c + 1);
                dict.TryGetValue(col.Key, out var val);
                if (col.IsNumber && val != null && decimal.TryParse(val.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var num))
                {
                    cell.Value = (double)num;
                    cell.Style.NumberFormat.Format = col.IsMoney ? "#,##0" : "#,##0.##";
                }
                else
                {
                    cell.Value = val?.ToString() ?? "";
                }
                if (r % 2 == 1) cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#f8fafc");
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Hair;
            }
        }

        // ردیف جمع کل
        if (report.Totals.Count > 0)
        {
            var totRow = headerRow + 1 + report.Rows.Count;
            ws.Cell(totRow, 1).Value = "جمع کل";
            for (var c = 0; c < report.Columns.Count; c++)
            {
                var col = report.Columns[c];
                var cell = ws.Cell(totRow, c + 1);
                if (c > 0 && report.Totals.TryGetValue(col.Key, out var tot))
                {
                    cell.Value = (double)tot;
                    cell.Style.NumberFormat.Format = col.IsMoney ? "#,##0" : "#,##0.##";
                }
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#ecfdf5");
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            }
        }

        ws.Columns().AdjustToContents(12, 42);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>تجمیع زندهٔ هوش تجاری و بستهٔ مدیریتی هیئت‌مدیره (ریال و شمسی).</summary>
    public static async Task<object> BuildExecutiveBoardPackAsync(HrmDbContext db, short? year, byte? monthNo, CancellationToken ct = default)
    {
        var y = year is > 1300 ? year.Value : HrmPersianCalendar.CurrentYear();
        var m = monthNo is >= 1 and <= 12 ? monthNo.Value : (byte)9;

        var persons = await db.HrmEmpPersons.AsNoTracking().ToListAsync(ct);
        var activePersons = persons.Where(p => p.IsActive).ToList();
        var employments = await db.HrmEmpEmployments.AsNoTracking().OrderByDescending(e => e.Id).ToListAsync(ct);
        var latestEmp = employments.GroupBy(e => e.PersonId).ToDictionary(g => g.Key, g => g.First());
        var units = await db.HrmBaseOrgUnits.AsNoTracking().OrderBy(u => u.Name).ToListAsync(ct);

        var payslips = await db.HrmPayPayslips.AsNoTracking().Where(p => p.Year == y && p.MonthNo == m).ToListAsync(ct);
        var att = await db.HrmAttMonthlies.AsNoTracking().Where(a => a.Year == y && a.MonthNo == m).ToListAsync(ct);
        var evals = await db.HrmPrfEvaluations.AsNoTracking().ToListAsync(ct);
        var enrolls = await db.HrmLmsEnrollments.AsNoTracking().ToListAsync(ct);
        var courses = await db.HrmLmsCourses.AsNoTracking().ToListAsync(ct);
        var loans = await db.HrmWelLoans.AsNoTracking().Where(l => l.WorkflowStep == 3).ToListAsync(ct);
        var insurances = await db.HrmWelInsurances.AsNoTracking().Where(i => i.Year == y && i.Status == "فعال").ToListAsync(ct);
        var vouchers = await db.HrmWelVouchers.AsNoTracking().Where(v => v.Year == y).ToListAsync(ct);
        var warnings = await db.HrmIrcWarnings.AsNoTracking().Where(w => w.Status == "فعال").ToListAsync(ct);
        var terms = await db.HrmIrcTerminations.AsNoTracking().ToListAsync(ct);

        var payrollCost = payslips.Sum(p => p.GrossAmount + p.InsuranceEmployer);
        var insuranceCost = insurances.Sum(i => i.CompanyMonthlyShare);
        var welfareVoucherCost = Math.Round(vouchers.Sum(v => v.Amount) / 12m, 0);
        var trainingCost = Math.Round(courses.Where(c => c.IsActive).Sum(c => c.Cost) / 12m, 0);
        var totalMonthlyHrCost = payrollCost + insuranceCost + welfareVoucherCost + trainingCost;
        var activeLoanPortfolio = loans.Sum(l => Math.Max(0m, l.TotalRepayable - l.PaidAmount));
        var severanceProvision = terms.Sum(t => t.SeverancePay);

        var unitRows = units.Select(u =>
        {
            var memberIds = activePersons.Where(p => latestEmp.TryGetValue(p.Id, out var e) && e.OrgUnitId == u.Id).Select(p => p.Id).ToHashSet();
            if (memberIds.Count == 0) return null;

            var uSlips = payslips.Where(s => memberIds.Contains(s.PersonId)).ToList();
            var uCost = uSlips.Sum(s => s.GrossAmount + s.InsuranceEmployer);
            if (uCost == 0m) uCost = memberIds.Sum(id => latestEmp.TryGetValue(id, out var e) ? (e.BaseSalary ?? 0m) : 0m);

            var uAtt = att.Where(a => memberIds.Contains(a.PersonId)).ToList();
            var workD = uAtt.Sum(a => a.WorkDays);
            var attRate = workD > 0 ? Math.Round(uAtt.Sum(a => a.PresentDays) * 100m / workD, 1) : 94m;

            var uEvals = evals.Where(e => memberIds.Contains(e.PersonId)).ToList();
            var prfScore = uEvals.Count > 0 ? Math.Round(uEvals.Average(e => e.TotalScore), 1) : 82m;

            var uEnrolls = enrolls.Where(e => memberIds.Contains(e.PersonId)).ToList();
            var trnRate = uEnrolls.Count > 0 ? Math.Round(uEnrolls.Count(e => e.Status is "تکمیل‌شده" or "اتمام") * 100m / uEnrolls.Count, 1) : 78m;

            var uWarns = warnings.Count(w => memberIds.Contains(w.PersonId));
            var riskPen = Math.Min(40m, uWarns * 12m);
            var (score, grade) = ComputeUnitScore(attRate, prfScore, trnRate, riskPen);

            return new
            {
                unitId = u.Id,
                unitName = u.Name,
                headcount = memberIds.Count,
                monthlyCost = uCost,
                costPerHead = memberIds.Count > 0 ? Math.Round(uCost / memberIds.Count, 0) : 0m,
                attendanceRate = attRate,
                performanceScore = prfScore,
                trainingRate = trnRate,
                activeWarnings = uWarns,
                score,
                grade
            };
        }).Where(x => x != null).OrderByDescending(x => x!.score).ToList();

        var costMix = new[]
        {
            new { label = "حقوق و بیمه کارفرما (فاز ۴)", amount = payrollCost },
            new { label = "بیمه تکمیلی سهم شرکت (فاز ۷)", amount = insuranceCost },
            new { label = "بن و هدایای رفاهی ماهانه (فاز ۷)", amount = welfareVoucherCost },
            new { label = "آموزش و توسعه ماهانه (فاز ۶)", amount = trainingCost }
        };

        return new
        {
            year = y,
            monthNo = m,
            periodLabel = HrReportEngine.MonthLabel($"{y}/{m:00}"),
            generatedAt = HrmPersianCalendar.TodayTime(),
            headline = new
            {
                totalHeadcount = persons.Count,
                activeHeadcount = activePersons.Count,
                totalMonthlyHrCost,
                costPerActiveHead = activePersons.Count > 0 ? Math.Round(totalMonthlyHrCost / activePersons.Count, 0) : 0m,
                activeLoanPortfolio,
                activeWarnings = warnings.Count,
                severanceProvision
            },
            costMix,
            unitScorecards = unitRows
        };
    }

    private static string CsvCell(string value)
    {
        var s = (value ?? "").Replace("\r", " ").Replace("\n", " ");
        return s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
