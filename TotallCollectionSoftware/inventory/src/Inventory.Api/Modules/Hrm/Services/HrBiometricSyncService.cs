using System.Globalization;
using System.Text;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// سرویس همگام‌سازی دستگاه‌های حضوروغیاب بیومتریک و ورود گروهی تردد (فاز ۳ HRM):
/// • پشتیبانی بومی از فایل خروجی دستگاه‌های ZKTeco / ZKTime (<c>attlog.dat</c> با تبدیل خودکار میلادی به شمسی)
/// • پشتیبانی از فایل‌های CSV/اکسل دستگاه‌های ایرانی (پویش، علم و صنعت، فرازمان، پالیز و عمومی)
/// • پیش‌نمایش آزمایشی (Dry-Run) با تشخیص تکراری‌ها، کدهای پرسنلی نامعتبر و خطاهای فرمت پیش از ثبت
/// • ثبت دسته‌ای اتمی و بازمحاسبهٔ خودکار کارکرد روزانه و ماهانهٔ دوره‌های متأثر
/// </summary>
public static class HrBiometricSyncService
{
    public sealed record RawParsedPunch(
        int LineNumber,
        string BadgeCode,
        string WorkDate,
        string PunchTime,
        string Kind,
        string? Error);

    public sealed record PreviewRow(
        int LineNumber,
        string BadgeCode,
        int? PersonId,
        string? FullName,
        string WorkDate,
        string PunchTime,
        string Kind,
        string Status,      // Ready | Duplicate | Unmatched | Invalid
        string? Message);

    public sealed record SyncPreviewResult(
        string FormatDetected,
        string DeviceName,
        int TotalLines,
        int ReadyCount,
        int DuplicateCount,
        int UnmatchedCount,
        int InvalidCount,
        List<string> AffectedPeriods,
        List<PreviewRow> Rows);

    public sealed record SyncCommitResult(
        int InsertedCount,
        int SkippedCount,
        List<string> RebuiltPeriods,
        string Message,
        string[]? Problems = null);

    /// <summary>تجزیهٔ متن خام فایل دستگاه (ZKTeco attlog.dat یا CSV/TSV) بدون نیاز به دیتابیس.</summary>
    public static (string FormatDetected, List<RawParsedPunch> Punches) ParseRawContent(string? rawText, string? formatHint = null)
    {
        var result = new List<RawParsedPunch>();
        if (string.IsNullOrWhiteSpace(rawText)) return ("خالی", result);

        var lines = rawText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var zkCount = 0;
        var csvCount = 0;

        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i].Trim();
            if (string.IsNullOrEmpty(raw) || raw.StartsWith('#')) continue;

            // رد کردن سطر سرستون CSV فارسی/انگلیسی
            if (i == 0 && (raw.Contains("کد") || raw.Contains("پرسنل") || raw.Contains("Personnel", StringComparison.OrdinalIgnoreCase) || raw.Contains("Badge", StringComparison.OrdinalIgnoreCase)))
                continue;

            var norm = HrmPersianCalendar.NormalizeDigits(raw);

            // حالت ۱: فرمت ZKTeco attlog.dat (تب یا فاصله: Badge \t YYYY-MM-DD HH:mm:ss \t state \t inOut)
            var tabCols = norm.Split('\t', StringSplitOptions.TrimEntries);
            if (tabCols.Length >= 2 && TryParseDateTimeStamp(tabCols[1], out var zkDate, out var zkTime))
            {
                zkCount++;
                var kind = tabCols.Length >= 4 ? MapZkInOut(tabCols[3]) : "تردد";
                result.Add(new RawParsedPunch(i + 1, tabCols[0], zkDate, zkTime, kind, null));
                continue;
            }

            // حالت ۲: فرمت CSV یا نقطه‌ویرگول (PersonnelCode, Date, Time [, Kind])
            var sep = norm.Contains(';') ? ';' : norm.Contains(',') ? ',' : '\t';
            var cols = norm.Split(sep, StringSplitOptions.TrimEntries)
                .Select(c => c.Trim('"')).ToArray();

            if (cols.Length >= 2 && TryParseDateTimeStamp(cols[1], out var dtDate, out var dtTime))
            {
                csvCount++;
                var kind = cols.Length >= 3 ? NormalizeKind(cols[2]) : "تردد";
                result.Add(new RawParsedPunch(i + 1, cols[0], dtDate, dtTime, kind, null));
                continue;
            }

            if (cols.Length >= 3)
            {
                csvCount++;
                var badge = cols[0];
                var okDate = TryNormalizeDate(cols[1], out var jDate);
                var okTime = TryNormalizeTime(cols[2], out var hm);
                var kind = cols.Length >= 4 ? NormalizeKind(cols[3]) : "تردد";

                if (string.IsNullOrWhiteSpace(badge))
                    result.Add(new RawParsedPunch(i + 1, "", jDate, hm, kind, "کد پرسنلی خالی است"));
                else if (!okDate)
                    result.Add(new RawParsedPunch(i + 1, badge, cols[1], cols[2], kind, "فرمت تاریخ نامعتبر است"));
                else if (!okTime)
                    result.Add(new RawParsedPunch(i + 1, badge, jDate, cols[2], kind, "فرمت ساعت نامعتبر است"));
                else
                    result.Add(new RawParsedPunch(i + 1, badge, jDate, hm, kind, null));
                continue;
            }

            result.Add(new RawParsedPunch(i + 1, raw, "", "", "تردد", "تعداد ستون‌های سطر کافی نیست"));
        }

        var detected = !string.IsNullOrWhiteSpace(formatHint) && formatHint != "auto"
            ? formatHint
            : zkCount > csvCount ? "ZKTeco (attlog.dat)" : "CSV / اکسل دستگاه";
        return (detected, result);
    }

    public static async Task<SyncPreviewResult> PreviewAsync(
        HrmDbContext db, string? rawText, string? deviceName, string? formatHint = null, CancellationToken ct = default)
    {
        var dev = string.IsNullOrWhiteSpace(deviceName) ? "دستگاه مرکزی" : deviceName.Trim();
        var (detected, parsed) = ParseRawContent(rawText, formatHint);

        var persons = await db.HrmEmpPersons.AsNoTracking().ToListAsync(ct);
        var byCode = new Dictionary<string, HrmEmpPerson>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in persons)
        {
            var code = HrmPersianCalendar.NormalizeDigits(p.PersonnelCode).Trim();
            if (!string.IsNullOrEmpty(code)) byCode[code] = p;
            // تطابق شماره کارت عددی (مثلاً 1001 با EMP-1001)
            var digitsOnly = new string(code.Where(char.IsDigit).ToArray()).TrimStart('0');
            if (!string.IsNullOrEmpty(digitsOnly) && !byCode.ContainsKey(digitsOnly))
                byCode[digitsOnly] = p;
            if (!byCode.ContainsKey(p.Id.ToString()))
                byCode[p.Id.ToString()] = p;
        }

        var dates = parsed.Where(x => x.Error == null && !string.IsNullOrEmpty(x.WorkDate))
            .Select(x => x.WorkDate).Distinct().ToList();

        var existingSet = new HashSet<string>(StringComparer.Ordinal);
        if (dates.Count > 0)
        {
            var existing = await db.HrmAttPunches.AsNoTracking()
                .Where(p => dates.Contains(p.WorkDate))
                .Select(p => new { p.PersonId, p.WorkDate, p.PunchTime })
                .ToListAsync(ct);
            foreach (var e in existing)
                existingSet.Add($"{e.PersonId}|{e.WorkDate}|{e.PunchTime}");
        }

        var seenInBatch = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<PreviewRow>(parsed.Count);
        var periods = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in parsed)
        {
            if (item.Error != null)
            {
                rows.Add(new PreviewRow(item.LineNumber, item.BadgeCode, null, null, item.WorkDate, item.PunchTime, item.Kind, "Invalid", item.Error));
                continue;
            }

            var lookupKey = item.BadgeCode.Trim();
            var digitsKey = new string(lookupKey.Where(char.IsDigit).ToArray()).TrimStart('0');
            if (!byCode.TryGetValue(lookupKey, out var person) && (string.IsNullOrEmpty(digitsKey) || !byCode.TryGetValue(digitsKey, out person)))
            {
                rows.Add(new PreviewRow(item.LineNumber, item.BadgeCode, null, null, item.WorkDate, item.PunchTime, item.Kind, "Unmatched", "کد پرسنلی/کارت در پرونده پرسنل یافت نشد"));
                continue;
            }

            var dedupKey = $"{person.Id}|{item.WorkDate}|{item.PunchTime}";
            if (existingSet.Contains(dedupKey) || !seenInBatch.Add(dedupKey))
            {
                rows.Add(new PreviewRow(item.LineNumber, item.BadgeCode, person.Id, $"{person.FirstName} {person.LastName}".Trim(),
                    item.WorkDate, item.PunchTime, item.Kind, "Duplicate", "تردد تکراری (قبلاً ثبت شده)"));
                continue;
            }

            if (item.WorkDate.Length >= 7) periods.Add(item.WorkDate[..7]);
            rows.Add(new PreviewRow(item.LineNumber, item.BadgeCode, person.Id, $"{person.FirstName} {person.LastName}".Trim(),
                item.WorkDate, item.PunchTime, item.Kind, "Ready", null));
        }

        return new SyncPreviewResult(
            detected, dev, rows.Count,
            rows.Count(r => r.Status == "Ready"),
            rows.Count(r => r.Status == "Duplicate"),
            rows.Count(r => r.Status == "Unmatched"),
            rows.Count(r => r.Status == "Invalid"),
            periods.OrderBy(x => x).ToList(),
            rows);
    }

    public static async Task<SyncCommitResult> CommitAsync(
        HrmDbContext db, string? rawText, string? deviceName, string? formatHint, bool autoRebuild,
        CancellationToken ct = default)
    {
        var preview = await PreviewAsync(db, rawText, deviceName, formatHint, ct);
        var ready = preview.Rows.Where(r => r.Status == "Ready" && r.PersonId.HasValue).ToList();
        if (ready.Count == 0)
            return new SyncCommitResult(0, preview.TotalLines, new List<string>(), "رکورد جدید و معتبری برای ثبت یافت نشد.");

        var dev = preview.DeviceName.Length > 60 ? preview.DeviceName[..60] : preview.DeviceName;
        var entities = ready.Select(r => new HrmAttPunch
        {
            PersonId = r.PersonId!.Value,
            WorkDate = r.WorkDate,
            PunchTime = r.PunchTime,
            Kind = r.Kind,
            Source = "دستگاه",
            DeviceName = dev,
            IsManual = false,
            Note = $"ورود گروهی ({preview.FormatDetected})"
        }).ToList();

        // fail-closed: اگر بازمحاسبهٔ خودکار روشن است، پیش از ثبت هر تردد، تقویم عمومی منابع انسانی برای کل بازهٔ متأثر بررسی می‌شود.
        if (autoRebuild)
        {
            var affected = new List<(short Year, byte Month)>();
            foreach (var ym in preview.AffectedPeriods)
            {
                var parts = ym.Split('/');
                if (parts.Length == 2 && short.TryParse(parts[0], out var y) && byte.TryParse(parts[1], out var m))
                    affected.Add((y, m));
            }
            if (affected.Count > 0)
            {
                var earliest = affected.OrderBy(x => x.Year).ThenBy(x => x.Month).First();
                var minDate = $"{earliest.Year:0000}/{earliest.Month:00}/01";
                var maxYear = affected.Max(x => x.Year);
                var maxMonth = affected.Where(x => x.Year == maxYear).Max(x => x.Month);
                var maxDate = HrmPersianCalendar.MonthEndDate(maxYear, maxMonth) ?? $"{maxYear:0000}/{maxMonth:00}/30";
                var activeIds = await db.HrmEmpPersons.AsNoTracking().Where(x => x.IsActive).Select(x => x.Id).ToListAsync(ct);
                var problems = await HrWorkCalendarService.GetAttendanceRangeProblemsAsync(db, activeIds, minDate, maxDate, ct);
                if (problems != null)
                    return new SyncCommitResult(0, preview.TotalLines, new List<string>(),
                        "هیچ تردد دستگاهی ثبت نشد؛ تقویم عمومی منابع انسانی کامل نیست. " + string.Join("؛ ", problems), problems.ToArray());
            }
        }

        db.HrmAttPunches.AddRange(entities);
        await db.SaveChangesAsync(ct);

        var rebuilt = new List<string>();
        if (autoRebuild)
        {
            foreach (var ym in preview.AffectedPeriods)
            {
                var parts = ym.Split('/');
                if (parts.Length == 2 && short.TryParse(parts[0], out var y) && byte.TryParse(parts[1], out var m))
                {
                    var fromDate = $"{y:0000}/{m:00}/01";
                    var toDate = HrmPersianCalendar.MonthEndDate(y, m);
                    await HrmAttendanceEngine.RebuildDailyAsync(db, fromDate, toDate, ct);
                    await HrmAttendanceEngine.RebuildMonthlyAsync(db, y, m, ct);
                    rebuilt.Add(ym);
                }
            }
        }

        var skipped = preview.TotalLines - ready.Count;
        var msg = rebuilt.Count > 0
            ? $"{ready.Count} تردد جدید ثبت و کارکرد {rebuilt.Count} دوره ({string.Join("، ", rebuilt)}) بازمحاسبه شد."
            : $"{ready.Count} تردد جدید از «{dev}» با موفقیت ثبت شد.";
        return new SyncCommitResult(ready.Count, skipped, rebuilt, msg);
    }

    public static string BuildSampleCsv(IEnumerable<string> sampleCodes, short year, byte month)
    {
        var sb = new StringBuilder();
        sb.AppendLine("کد پرسنلی,تاریخ شمسی,ساعت,نوع تردد");
        var codes = sampleCodes.Take(3).ToList();
        if (codes.Count == 0) codes.AddRange(new[] { "EMP-1001", "EMP-1002" });
        foreach (var c in codes)
        {
            sb.AppendLine($"{c},{year:0000}/{month:00}/01,08:05,ورود");
            sb.AppendLine($"{c},{year:0000}/{month:00}/01,16:45,خروج");
        }
        return sb.ToString();
    }

    private static bool TryParseDateTimeStamp(string s, out string jalaliDate, out string hhmm)
    {
        jalaliDate = ""; hhmm = "";
        var parts = s.Trim().Split(new[] { ' ', 'T' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        return TryNormalizeDate(parts[0], out jalaliDate) && TryNormalizeTime(parts[1], out hhmm);
    }

    private static bool TryNormalizeDate(string s, out string jalaliDate)
    {
        jalaliDate = "";
        var t = HrmPersianCalendar.NormalizeDigits(s).Trim().Replace('-', '/');
        var p = t.Split('/');
        if (p.Length != 3) return false;
        if (!int.TryParse(p[0], out var y) || !int.TryParse(p[1], out var m) || !int.TryParse(p[2], out var d))
            return false;

        // تاریخ شمسی (۱۳۰۰..۱۵۰۰)
        if (y >= 1300 && y <= 1500)
        {
            if (m < 1 || m > 12 || d < 1 || d > 31) return false;
            jalaliDate = $"{y:0000}/{m:00}/{d:00}";
            return true;
        }
        // تاریخ میلادی (۱۹۹۰..۲۱۰۰) ← تبدیل خودکار به شمسی
        if (y >= 1990 && y <= 2100)
        {
            try
            {
                var dt = new DateTime(y, m, d);
                jalaliDate = HrmPersianCalendar.Format(dt);
                return true;
            }
            catch { return false; }
        }
        return false;
    }

    private static bool TryNormalizeTime(string s, out string hhmm)
    {
        hhmm = "";
        var t = HrmPersianCalendar.NormalizeDigits(s).Trim();
        var p = t.Split(':');
        if (p.Length < 2) return false;
        if (!int.TryParse(p[0], out var h) || !int.TryParse(p[1], out var m)) return false;
        if (h < 0 || h > 23 || m < 0 || m > 59) return false;
        hhmm = $"{h:00}:{m:00}";
        return true;
    }

    private static string MapZkInOut(string raw) => raw.Trim() switch
    {
        "0" or "4" => "ورود",
        "1" or "5" => "خروج",
        _ => "تردد"
    };

    private static string NormalizeKind(string? raw)
    {
        var t = (raw ?? "").Trim().ToLowerInvariant();
        if (t is "ورود" or "in" or "0" or "checkin" or "entry") return "ورود";
        if (t is "خروج" or "out" or "1" or "checkout" or "exit") return "خروج";
        return "تردد";
    }
}
