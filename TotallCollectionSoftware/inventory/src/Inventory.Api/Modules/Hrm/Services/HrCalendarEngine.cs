using System.Globalization;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور تقویم کاری — تنها مرجع ساخت و بازمحاسبهٔ روزهای تقویم HRM.
/// <para>
/// مسئولیت‌ها:
/// </para>
/// <list type="bullet">
/// <item>ساخت ۳۶۵/۳۶۶ روز یک سال شمسی در صورت نبود (رفع باگ «سال جدید تقویم نداشت»).</item>
/// <item>بازپخش تعطیلات تکرارشونده (<c>IsRecurring</c>) در همهٔ سال‌ها — قبلاً هیچ‌جا استفاده نمی‌شد.</item>
/// <item>بازمحاسبهٔ پرچم‌های هر روز با احترام به ثبت دستی (<c>IsManual</c>).</item>
/// <item>اعتبارسنجی طول ماه شمسی (اسفند ۲۹/۳۰ روز).</item>
/// </list>
/// </summary>
public static class HrCalendarEngine
{
    /// <summary>طول ماه‌های شمسی برای سال غیرکبیسه.</summary>
    private static readonly byte[] MonthLengths = [31, 31, 31, 31, 31, 31, 30, 30, 30, 30, 30, 29];

    /// <summary>نام روزهای هفته — ۰=شنبه … ۶=جمعه</summary>
    public static readonly string[] WeekDayNames = ["شنبه", "یکشنبه", "دوشنبه", "سه‌شنبه", "چهارشنبه", "پنجشنبه", "جمعه"];

    /// <summary>طول ماه شمسی با احتساب کبیسه.</summary>
    public static byte MonthLength(int year, int month)
        => month == 12 && IsLeapYear(year) ? (byte)30 : MonthLengths[month - 1];

    /// <summary>سال شمسی کبیسه است؟ — با تقویم رسمی .NET (PersianCalendar) بررسی می‌شود.</summary>
    public static bool IsLeapYear(int year)
    {
        var pc = new PersianCalendar();
        if (year < 1 || year > 9377) return false;   // بازهٔ مجاز PersianCalendar
        return pc.IsLeapYear(year);
    }

    /// <summary>تعداد روزهای سال شمسی.</summary>
    public static int DaysInYear(int year) => IsLeapYear(year) ? 366 : 365;

    /// <summary>
    /// روز هفتهٔ آغاز سال شمسی — با تبدیل به میلادی و گرفتن DayOfWeek.
    /// خروجی: ۰=شنبه … ۶=جمعه
    /// </summary>
    public static byte FirstWeekDay(int year)
    {
        var pc = new PersianCalendar();
        var d = pc.ToDateTime(year, 1, 1, 0, 0, 0, 0);
        // DayOfWeek در .NET: 0=Sunday .. 6=Saturday ⇒ نگاشت به ۰=شنبه
        return (byte)(((int)d.DayOfWeek + 1) % 7);
    }

    /// <summary>
    /// همهٔ روزهای سال را برمی‌گرداند: (month, day, weekDay).
    /// </summary>
    public static IEnumerable<(byte Month, byte Day, byte WeekDay)> DaysOfYear(int year)
    {
        var wd = FirstWeekDay(year);
        for (byte m = 1; m <= 12; m++)
        {
            var len = MonthLength(year, m);
            for (byte d = 1; d <= len; d++)
            {
                yield return (m, d, wd);
                wd = (byte)((wd + 1) % 7);
            }
        }
    }

    /// <summary>مجموعهٔ روزهای کاری هفته از تنظیمات (پیش‌فرض شنبه..چهارشنبه).</summary>
    public static HashSet<byte> WorkDaySet(string? workDays)
    {
        var raw = string.IsNullOrWhiteSpace(workDays) ? "0,1,2,3,4" : workDays;
        var set = new HashSet<byte>();
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (byte.TryParse(part, out var b) && b <= 6) set.Add(b);
        return set.Count > 0 ? set : [0, 1, 2, 3, 4];
    }

    /// <summary>
    /// مطمئن می‌شود هر روز سال در جدول تقویم وجود دارد.
    /// اگر سال تازه باشد، همهٔ روزها ساخته می‌شوند. ردیف‌های موجود دست نمی‌خورند.
    /// خروجی: تعداد ردیف‌های افزوده‌شده.
    /// </summary>
    public static async Task<int> EnsureYearAsync(HrmDbContext db, int year, CancellationToken ct = default)
    {
        var existing = await db.HrmBaseCalendarDays
            .Where(x => x.Year == year)
            .Select(x => new { x.MonthNo, x.DayNo })
            .ToListAsync(ct);

        if (existing.Count >= DaysInYear(year)) return 0;

        var have = existing.Select(x => ((int)x.MonthNo, (int)x.DayNo)).ToHashSet();
        var added = new List<HrmBaseCalendarDay>();

        foreach (var (m, d, wd) in DaysOfYear(year))
        {
            if (have.Contains((m, d))) continue;
            added.Add(new HrmBaseCalendarDay
            {
                Year = (short)year, MonthNo = m, DayNo = d, WeekDay = wd,
                IsHoliday = false, IsWorkday = false, IsManual = false
            });
        }

        if (added.Count == 0) return 0;
        db.HrmBaseCalendarDays.AddRange(added);
        await db.SaveChangesAsync(ct);
        return added.Count;
    }

    /// <summary>
    /// تعطیلی‌های تکرارشوندهٔ سال‌های قبل را در سال مقصد بازتولید می‌کند.
    /// رفع باگ: قبلاً <c>IsRecurring</c> ذخیره می‌شد ولی هیچ‌وقت در سال بعد ظاهر نمی‌شد.
    /// خروجی: تعداد تعطیلی افزوده‌شده.
    /// </summary>
    public static async Task<int> ReplayRecurringAsync(HrmDbContext db, int year, CancellationToken ct = default)
    {
        // تعطیلات تکرارشونده از هر سالی جز خودِ مقصد
        var recurring = await db.HrmBaseHolidays.AsNoTracking()
            .Where(x => x.IsRecurring && x.Year != year)
            .Select(x => new { x.MonthNo, x.DayNo, x.Title, x.Kind })
            .ToListAsync(ct);

        if (recurring.Count == 0) return 0;

        // آنچه همین حالا برای سال مقصد ثبت شده (هر چیزی، تکرارشونده یا نه)
        var already = (await db.HrmBaseHolidays.AsNoTracking()
                .Where(x => x.Year == year)
                .Select(x => new { x.MonthNo, x.DayNo, x.Title })
                .ToListAsync(ct))
            .Select(x => ($"{(int)x.MonthNo}-{(int)x.DayNo}-{x.Title}".ToLowerInvariant()))
            .ToHashSet();

        var added = 0;
        foreach (var r in recurring)
        {
            var len = MonthLength(year, r.MonthNo);
            if (r.DayNo > len) continue;           // روز ۳۰ اسفند در سال غیرکبیسه رد شود
            var key = $"{(int)r.MonthNo}-{(int)r.DayNo}-{r.Title}".ToLowerInvariant();
            if (already.Contains(key)) continue;

            db.HrmBaseHolidays.Add(new HrmBaseHoliday
            {
                Year = (short)year, MonthNo = r.MonthNo, DayNo = r.DayNo,
                Title = r.Title, Kind = r.Kind, IsRecurring = true
            });
            already.Add(key);
            added++;
        }

        if (added > 0) await db.SaveChangesAsync(ct);
        return added;
    }

    /// <summary>
    /// پرچم‌های همهٔ روزهای یک سال را از نو محاسبه می‌کند.
    /// <para>قاعده: روز کاری = (روز مجاز هفته و نه تعطیل) یا «ثبت دستی به‌عنوان کاری».</para>
    /// ردیف‌های <c>IsManual</c> دست‌نخورده می‌مانند.
    /// </summary>
    public static async Task<int> RecalcYearAsync(HrmDbContext db, int year, CancellationToken ct = default)
    {
        var setting = await db.HrmBaseCalendarSettings.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Year == year, ct);
        var workSet = WorkDaySet(setting?.WorkDays);

        var days = await db.HrmBaseCalendarDays.Where(x => x.Year == year).ToListAsync(ct);
        if (days.Count == 0) return 0;

        // تعطیلات ثبت‌شدهٔ سال، کلید = ماه-روز
        var hol = await db.HrmBaseHolidays.AsNoTracking()
            .Where(x => x.Year == year)
            .Select(x => new { x.MonthNo, x.DayNo, x.Title, x.Kind })
            .ToListAsync(ct);
        var holByDay = hol
            .GroupBy(x => ((int)x.MonthNo, (int)x.DayNo))
            .ToDictionary(g => g.Key, g => g.First());

        var changed = 0;
        foreach (var d in days)
        {
            if (d.IsManual) continue;    // ثبت دستی حاکم است

            var key = ((int)d.MonthNo, (int)d.DayNo);
            var hasHol = holByDay.TryGetValue(key, out var h);
            var weekdayAllowed = workSet.Contains(d.WeekDay);

            var isHoliday = hasHol || d.WeekDay == 6;   // جمعه همیشه تعطیل
            var isWorkday = weekdayAllowed && !isHoliday;

            var kind = hasHol ? KindToCode(h!.Kind) : (d.WeekDay == 6 ? "FRIDAY" : null);
            var note = hasHol ? h!.Title : null;

            if (d.IsHoliday != isHoliday || d.IsWorkday != isWorkday
                || d.DayKind != kind || d.Note != note)
            {
                d.IsHoliday = isHoliday;
                d.IsWorkday = isWorkday;
                d.DayKind = kind;
                d.Note = note is { Length: > 120 } ? note[..120] : note;
                changed++;
            }
        }

        if (changed > 0) await db.SaveChangesAsync(ct);
        return changed;
    }

    /// <summary>کد داخلی نوع روز از عنوان فارسی نوع تعطیلی.</summary>
    public static string KindToCode(string? kind) => (kind ?? "").Trim() switch
    {
        "ملی" => "OFFICIAL",
        "مذهبی" => "RELIGIOUS",
        "سازمانی" or "شرکتی" => "COMPANY",
        "جمعی" or "مرخصی جمعی" => "COLLECTIVE",
        "کاری" or "کاری استثنایی" => "EXTRAWORK",
        _ => "OFFICIAL"
    };

    /// <summary>عنوان فارسی نوع روز از کد داخلی.</summary>
    public static string CodeToKind(string? code) => (code ?? "").ToUpperInvariant() switch
    {
        "OFFICIAL" => "ملی",
        "RELIGIOUS" => "مذهبی",
        "COMPANY" => "سازمانی",
        "COLLECTIVE" => "جمعی",
        "EXTRAWORK" => "کاری",
        _ => "ملی"
    };

    /// <summary>
    /// تقویم رسمی ایران — فهرست پیش‌فرض برای پرکردن یک‌کلیکی سال.
    /// تاریخ‌های قمری تقریبی‌اند و باید هر سال بازبینی شوند.
    /// </summary>
    public static (byte Month, byte Day, string Title, string Kind, bool Recurring)[] IranOfficialHolidays() =>
    [
        (1, 1,  "نوروز", "ملی", true),
        (1, 2,  "نوروز", "ملی", true),
        (1, 3,  "نوروز", "ملی", true),
        (1, 4,  "نوروز", "ملی", true),
        (1, 12, "روز جمهوری اسلامی", "ملی", true),
        (1, 13, "سیزده‌بدر", "ملی", true),
        (2, 10, "عید فطر (تقریبی)", "مذهبی", false),
        (2, 11, "تعطیل عید فطر (تقریبی)", "مذهبی", false),
        (3, 14, "رحلت امام خمینی", "ملی", true),
        (3, 15, "قیام ۱۵ خرداد", "ملی", true),
        (3, 17, "عید قربان (تقریبی)", "مذهبی", false),
        (3, 25, "عید غدیر (تقریبی)", "مذهبی", false),
        (4, 6,  "عاشورا (تقریبی)", "مذهبی", false),
        (4, 25, "اربعین (تقریبی)", "مذهبی", false),
        (5, 3,  "رحلت پیامبر و شهادت امام حسن (تقریبی)", "مذهبی", false),
        (5, 5,  "شهادت امام رضا (تقریبی)", "مذهبی", false),
        (5, 12, "شهادت امام حسن عسکری (تقریبی)", "مذهبی", false),
        (6, 3,  "شهادت حضرت فاطمه (تقریبی)", "مذهبی", false),
        (7, 16, "میلاد پیامبر (تقریبی)", "مذهبی", false),
        (8, 2,  "شهادت حضرت علی (تقریبی)", "مذهبی", false),
        (8, 22, "شهادت امام جعفر صادق (تقریبی)", "مذهبی", false),
        (9, 19, "شهادت حضرت فاطمه (تقریبی)", "مذهبی", false),
        (10, 22, "پیروزی انقلاب اسلامی", "ملی", true),
        (11, 22, "میلاد امام مهدی (تقریبی)", "مذهبی", false),
        (12, 29, "روز ملی شدن صنعت نفت", "ملی", true),
    ];
}
