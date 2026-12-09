using System.Text;
using Inventory.Api.Modules.Hrm.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور هوشمند هشدارها و رادار عملیاتی منابع انسانی (فاز ۹ + یکپارچه با فازهای ۲، ۳ و ۴):
/// به‌صورت زنده و بدون نیاز به دادهٔ ایستا ۶ حوزهٔ حیاتی را پایش می‌کند:
/// ۱) انقضای قرارداد و پایان همکاری (`HrmEmpEmployment.EndDate`)
/// ۲) پایان دورهٔ آزمایشی پرسنل (`HrmEmpEmployment.ProbationEnd`)
/// ۳) انقضای مدارک پرسنلی (`HrmEmpDocument.ExpireDate`)
/// ۴) درخواست‌های مرخصی و اصلاح تردد منتظر تأیید (`HrmAttLeaveRequest` / `HrmAttException`)
/// ۵) نواقص انطباق قانونی پرونده‌ها (کد ملی، شماره بیمه، شبا MOD-97)
/// ۶) تولدهای پیش‌رو در ۱۴ روز آینده (`HrmEmpPerson.BirthDate`)
/// </summary>
public static class HrSmartAlertsService
{
    public sealed record SmartAlertItem(
        string Id,
        string Category,       // contract | probation | document | approval | compliance | birthday
        string CategoryTitle,
        string Severity,       // Critical | Warning | Action | Info
        int? PersonId,
        string PersonnelCode,
        string FullName,
        string UnitName,
        string Title,
        string Detail,
        string? DueDate,
        int? DaysRemaining,
        string ActionUrl,
        string ActionLabel);

    public sealed record SmartAlertsSummary(
        string AsOfDate,
        int WindowDays,
        int TotalCount,
        int CriticalCount,
        int WarningCount,
        int ActionCount,
        int InfoCount,
        Dictionary<string, int> ByCategory,
        List<SmartAlertItem> Items);

    /// <summary>محاسبهٔ تعداد روز باقی‌مانده تا تولد بعدی در تقویم شمسی (۰ = امروز، منفی = نامعتبر).</summary>
    public static int DaysUntilNextJalaliBirthday(string? birthDateJalali, string todayJalali)
    {
        if (string.IsNullOrWhiteSpace(birthDateJalali) || string.IsNullOrWhiteSpace(todayJalali)) return -1;
        var bParts = HrmPersianCalendar.NormalizeDigits(birthDateJalali).Trim().Split('/');
        var tParts = HrmPersianCalendar.NormalizeDigits(todayJalali).Trim().Split('/');
        if (bParts.Length < 3 || tParts.Length < 3) return -1;
        if (!int.TryParse(bParts[1], out var bm) || !int.TryParse(bParts[2], out var bd)) return -1;
        if (!int.TryParse(tParts[0], out var ty)) return -1;
        if (bm < 1 || bm > 12 || bd < 1 || bd > 31) return -1;

        var clampedDayThisYear = Math.Min(bd, HrmPersianCalendar.DaysInMonth(ty, bm));
        var candidateThisYear = $"{ty:0000}/{bm:00}/{clampedDayThisYear:00}";
        var diff = HrmPersianCalendar.DaysBetween(todayJalali, candidateThisYear);
        if (diff >= 0) return diff;

        var nextYear = ty + 1;
        var clampedDayNextYear = Math.Min(bd, HrmPersianCalendar.DaysInMonth(nextYear, bm));
        var candidateNextYear = $"{nextYear:0000}/{bm:00}/{clampedDayNextYear:00}";
        return HrmPersianCalendar.DaysBetween(todayJalali, candidateNextYear);
    }

    public static async Task<SmartAlertsSummary> BuildAlertsAsync(
        HrmDbContext db, int windowDays = 30, CancellationToken ct = default)
    {
        windowDays = Math.Clamp(windowDays, 7, 180);
        var today = HrmPersianCalendar.Today();
        var items = new List<SmartAlertItem>();

        var persons = await db.HrmEmpPersons.AsNoTracking()
            .Where(p => p.IsActive)
            .ToDictionaryAsync(p => p.Id, ct);
        var units = await db.HrmBaseOrgUnits.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var employments = (await db.HrmEmpEmployments.AsNoTracking().ToListAsync(ct))
            .GroupBy(e => e.PersonId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First());

        string UnitOf(int pid) =>
            employments.TryGetValue(pid, out var e) && e.OrgUnitId.HasValue && units.TryGetValue(e.OrgUnitId.Value, out var u)
                ? u : "—";

        // ۱) انقضای قرارداد / پایان حکم استخدامی و ۲) پایان دورهٔ آزمایشی
        foreach (var (pid, p) in persons)
        {
            if (!employments.TryGetValue(pid, out var emp)) continue;
            var fullName = $"{p.FirstName} {p.LastName}".Trim();
            var unit = UnitOf(pid);

            if (!string.IsNullOrWhiteSpace(emp.EndDate))
            {
                var diff = HrmPersianCalendar.DaysBetween(today, emp.EndDate);
                if (diff <= windowDays && diff >= -60)
                {
                    var sev = diff <= 7 ? "Critical" : "Warning";
                    var detail = diff < 0
                        ? $"تاریخ پایان قرارداد ({emp.EndDate}) {Math.Abs(diff)} روز پیش گذشته است."
                        : diff == 0
                            ? $"امروز ({emp.EndDate}) آخرین روز قرارداد این پرسنل است."
                            : $"{diff} روز تا تاریخ پایان قرارداد ({emp.EndDate}) باقی مانده است.";
                    items.Add(new SmartAlertItem(
                        $"contract-{pid}", "contract", "انقضای قرارداد", sev,
                        pid, p.PersonnelCode, fullName, unit,
                        diff < 0 ? "قرارداد منقضی شده" : "نزدیک به پایان قرارداد",
                        detail, emp.EndDate, diff, "/hrm/personnel", "بررسی پرونده"));
                }
            }

            if (!string.IsNullOrWhiteSpace(emp.ProbationEnd))
            {
                var diff = HrmPersianCalendar.DaysBetween(today, emp.ProbationEnd);
                if (diff <= windowDays && diff >= -14)
                {
                    var sev = diff <= 5 ? "Critical" : "Warning";
                    var detail = diff < 0
                        ? $"دورهٔ آزمایشی {Math.Abs(diff)} روز پیش ({emp.ProbationEnd}) به پایان رسیده؛ وضعیت حکم را نهایی کنید."
                        : $"{diff} روز تا پایان دورهٔ آزمایشی ({emp.ProbationEnd}) باقی مانده است.";
                    items.Add(new SmartAlertItem(
                        $"probation-{pid}", "probation", "دورهٔ آزمایشی", sev,
                        pid, p.PersonnelCode, fullName, unit,
                        "پایان دورهٔ آزمایشی", detail, emp.ProbationEnd, diff,
                        "/hrm/personnel", "تعیین تکلیف"));
                }
            }
        }

        // ۳) انقضای مدارک پرسنلی
        var docs = await db.HrmEmpDocuments.AsNoTracking()
            .Where(d => d.ExpireDate != null && d.ExpireDate != "")
            .ToListAsync(ct);
        foreach (var d in docs)
        {
            if (!persons.TryGetValue(d.PersonId, out var p)) continue;
            var diff = HrmPersianCalendar.DaysBetween(today, d.ExpireDate);
            if (diff <= windowDays && diff >= -90)
            {
                var sev = diff <= 7 ? "Critical" : "Warning";
                var fullName = $"{p.FirstName} {p.LastName}".Trim();
                var detail = diff < 0
                    ? $"مدرک «{d.Title}» {Math.Abs(diff)} روز پیش منقضی شده است."
                    : $"{diff} روز تا انقضای مدرک «{d.Title}» ({d.ExpireDate}) باقی مانده است.";
                items.Add(new SmartAlertItem(
                    $"doc-{d.Id}", "document", "انقضای مدارک", sev,
                    p.Id, p.PersonnelCode, fullName, UnitOf(p.Id),
                    $"اعتبار مدرک: {d.Title}", detail, d.ExpireDate, diff,
                    "/hrm/personnel", "به‌روزرسانی مدرک"));
            }
        }

        // ۴) درخواست‌های مرخصی و اصلاح تردد منتظر تأیید
        var pendingLeaves = await db.HrmAttLeaveRequests.AsNoTracking()
            .Where(r => r.Status == "در انتظار" || r.Status == "ثبت‌شده")
            .OrderBy(r => r.FromDate).Take(30).ToListAsync(ct);
        foreach (var lr in pendingLeaves)
        {
            persons.TryGetValue(lr.PersonId, out var p);
            items.Add(new SmartAlertItem(
                $"leave-{lr.Id}", "approval", "منتظر تأیید", "Action",
                lr.PersonId, p?.PersonnelCode ?? lr.PersonId.ToString(),
                p == null ? $"پرسنل #{lr.PersonId}" : $"{p.FirstName} {p.LastName}".Trim(),
                UnitOf(lr.PersonId),
                "درخواست مرخصی منتظر بررسی",
                $"مرخصی از {lr.FromDate} تا {lr.ToDate} ({lr.Days:0.##} روز) در انتظار تأیید مدیر است.",
                lr.FromDate, null, "/hrm/attendance", "تأیید / رد"));
        }

        var pendingEx = await db.HrmAttExceptions.AsNoTracking()
            .Where(x => x.Status == "در انتظار" || x.Status == "باز")
            .OrderBy(x => x.WorkDate).Take(30).ToListAsync(ct);
        foreach (var ex in pendingEx)
        {
            persons.TryGetValue(ex.PersonId, out var p);
            items.Add(new SmartAlertItem(
                $"ex-{ex.Id}", "approval", "منتظر تأیید", "Action",
                ex.PersonId, p?.PersonnelCode ?? ex.PersonId.ToString(),
                p == null ? $"پرسنل #{ex.PersonId}" : $"{p.FirstName} {p.LastName}".Trim(),
                UnitOf(ex.PersonId),
                "درخواست اصلاح تردد منتظر تأیید",
                $"اصلاح تردد تاریخ {ex.WorkDate} ({ex.Kind}) نیاز به بررسی سرپرست دارد.",
                ex.WorkDate, null, "/hrm/attendance", "رسیدگی"));
        }

        // ۵) نواقص انطباق پرونده‌ها برای ارسال دیسکت بیمه/مالیات/بانک
        var banks = (await db.HrmEmpBanks.AsNoTracking().ToListAsync(ct))
            .GroupBy(b => b.PersonId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.IsPrimary).First());
        var insurances = (await db.HrmEmpInsurances.AsNoTracking().ToListAsync(ct))
            .GroupBy(i => i.PersonId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First());

        foreach (var (pid, p) in persons)
        {
            var missing = new List<string>();
            if (!HrStatutoryExportService.IsValidNationalId(p.NationalId)) missing.Add("کد ملی نامعتبر");
            insurances.TryGetValue(pid, out var ins);
            if (ins?.IsExempt != true && (string.IsNullOrWhiteSpace(ins?.InsuranceNo) || HrmPersianCalendar.NormalizeDigits(ins.InsuranceNo).Length < 8))
                missing.Add("شماره بیمه ناقص");
            banks.TryGetValue(pid, out var bk);
            if (!HrStatutoryExportService.IsValidSheba(bk?.Sheba)) missing.Add("شبا نامعتبر");

            if (missing.Count > 0)
            {
                items.Add(new SmartAlertItem(
                    $"comp-{pid}", "compliance", "انطباق پرونده", missing.Count >= 2 ? "Warning" : "Action",
                    pid, p.PersonnelCode, $"{p.FirstName} {p.LastName}".Trim(), UnitOf(pid),
                    "نقص اطلاعات قانونی حقوق و بیمه",
                    string.Join(" · ", missing),
                    null, null, "/hrm/payroll", "کنترل انطباق"));
            }
        }

        // ۶) تولدهای پیش‌رو در ۱۴ روز آینده
        var bdayWindow = Math.Min(windowDays, 14);
        foreach (var (pid, p) in persons)
        {
            var dUntil = DaysUntilNextJalaliBirthday(p.BirthDate, today);
            if (dUntil >= 0 && dUntil <= bdayWindow)
            {
                var detail = dUntil == 0
                    ? "امروز سالروز تولد این همکار است!"
                    : $"{dUntil} روز تا سالروز تولد ({p.BirthDate}) باقی مانده است.";
                items.Add(new SmartAlertItem(
                    $"bday-{pid}", "birthday", "تولد همکاران", "Info",
                    pid, p.PersonnelCode, $"{p.FirstName} {p.LastName}".Trim(), UnitOf(pid),
                    dUntil == 0 ? "تولد امروز همکار 🎉" : "تولد پیش‌رو همکار",
                    detail, p.BirthDate, dUntil, "/hrm/personnel", "مشاهده پروفایل"));
            }
        }

        // ==============================================================
        //  ۷) آمادگی بازنشستگی (فاز بعدی — جدید)
        // ==============================================================
        var retirement = await HrRetirementService.BuildRetirementAsync(db, null, ct);
        foreach (var r in retirement.Items.Where(x => x.Status is "واجد شرایط" or "نزدیک بازنشستگی"))
        {
            var sev = r.Status == "واجد شرایط" ? "Critical" : "Warning";
            items.Add(new SmartAlertItem(
                $"retirement-{r.PersonId}", "retirement", "بازنشستگی", sev,
                r.PersonId, r.PersonnelCode, r.FullName, r.UnitName ?? "",
                r.Status, r.Detail, null, r.MonthsToRetirement,
                "/hrm/personnel", "بررسی پرونده"));
        }

        // ==============================================================
        //  ۸) وضعیت نظام وظیفه (فاز بعدی — جدید)
        // ==============================================================
        var military = await HrRetirementService.BuildMilitaryAsync(db, null, ct);
        foreach (var m in military.Items.Where(x => x.RequiresFollowUp))
        {
            var sev = m.Normalized == "مشمول" ? "Critical" : "Warning";
            items.Add(new SmartAlertItem(
                $"military-{m.PersonId}", "military", "نظام وظیفه", sev,
                m.PersonId, m.PersonnelCode, m.FullName, m.UnitName ?? "",
                m.Normalized, m.Detail, null, null,
                "/hrm/personnel", "تکمیل پرونده"));
        }

        int SevRank(string s) => s switch { "Critical" => 0, "Warning" => 1, "Action" => 2, _ => 3 };
        var ordered = items
            .OrderBy(i => SevRank(i.Severity))
            .ThenBy(i => i.DaysRemaining ?? 9999)
            .ThenBy(i => i.FullName)
            .ToList();

        var byCat = ordered.GroupBy(x => x.Category).ToDictionary(g => g.Key, g => g.Count());

        return new SmartAlertsSummary(
            today, windowDays, ordered.Count,
            ordered.Count(x => x.Severity == "Critical"),
            ordered.Count(x => x.Severity == "Warning"),
            ordered.Count(x => x.Severity == "Action"),
            ordered.Count(x => x.Severity == "Info"),
            byCat, ordered);
    }

    public static byte[] BuildCsvBytes(SmartAlertsSummary summary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ردیف,شدت,دسته,کد پرسنلی,نام و نام خانوادگی,واحد,عنوان هشدار,جزئیات,تاریخ سررسید,روز باقیمانده");
        var i = 1;
        foreach (var a in summary.Items)
        {
            sb.AppendLine(string.Join(",",
                i++, Csv(a.Severity), Csv(a.CategoryTitle), Csv(a.PersonnelCode),
                Csv(a.FullName), Csv(a.UnitName), Csv(a.Title), Csv(a.Detail),
                Csv(a.DueDate ?? ""), a.DaysRemaining?.ToString() ?? ""));
        }
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static string Csv(string? s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
}
