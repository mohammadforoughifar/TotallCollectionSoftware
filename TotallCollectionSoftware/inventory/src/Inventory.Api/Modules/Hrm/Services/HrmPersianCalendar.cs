using System.Globalization;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// سرویس مرکزی تقویم رسمی هجری شمسی برای تمام ۱۶ فاز ماژول «منابع انسانی پیشرفته (HRM)».
/// بر پایهٔ <see cref="PersianCalendar"/> استاندارد .NET و منطقهٔ زمانی ایران (تهران) —
/// جایگزین تاریخ‌های ثابت و تقویم‌های تقریبی ۳۰ روزه در سراسر ماژول.
/// </summary>
public static class HrmPersianCalendar
{
    private static readonly PersianCalendar Pc = new();
    private static readonly TimeZoneInfo IranTz = ResolveIranTimeZone();

    private static TimeZoneInfo ResolveIranTimeZone()
    {
        foreach (var id in new[] { "Asia/Tehran", "Iran Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("IranFallback", TimeSpan.FromMinutes(210), "Iran Standard Time", "Iran Standard Time");
    }

    /// <summary>تاریخ و ساعت جاری به وقت رسمی ایران.</summary>
    public static DateTime NowIran() => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, IranTz);

    /// <summary>سال شمسی جاری (مثلاً ۱۴۰۵).</summary>
    public static short CurrentYear() => (short)Pc.GetYear(NowIran());

    /// <summary>ماه شمسی جاری (۱ تا ۱۲).</summary>
    public static byte CurrentMonth() => (byte)Pc.GetMonth(NowIran());

    /// <summary>تاریخ امروز شمسی با قالب «yyyy/MM/dd».</summary>
    public static string Today() => Format(NowIran());

    /// <summary>تاریخ و ساعت جاری شمسی با قالب «yyyy/MM/dd HH:mm».</summary>
    public static string TodayTime()
    {
        var now = NowIran();
        return $"{Format(now)} {now:HH:mm}";
    }

    /// <summary>دورهٔ ماهانهٔ جاری شمسی با قالب «yyyy/MM».</summary>
    public static string CurrentPeriod()
    {
        var now = NowIran();
        return $"{Pc.GetYear(now):0000}/{Pc.GetMonth(now):00}";
    }

    /// <summary>آیا سال شمسی کبیسه است؟</summary>
    public static bool IsLeapYear(int year)
        => year >= 1200 && year <= 1600 && Pc.IsLeapYear(year);

    /// <summary>تعداد روز واقعی سال شمسی (۳۶۵ یا ۳۶۶ در سال کبیسه).</summary>
    public static int DaysInYear(int year) => IsLeapYear(year) ? 366 : 365;

    /// <summary>تعداد روز واقعی ماه شمسی (۳۱، ۳۰، ۲۹ یا ۳۰ در اسفند کبیسه).</summary>
    public static int DaysInMonth(int year, int month)
    {
        if (year < 1200 || year > 1600 || month < 1 || month > 12) return 30;
        return Pc.GetDaysInMonth(year, month);
    }

    /// <summary>تاریخ واقعی آخرین روز ماه شمسی (مثلاً ۱۴۰۵/۰۱/۳۱ یا ۱۴۰۵/۱۲/۲۹).</summary>
    public static string MonthEndDate(int year, int month)
        => $"{year:0000}/{month:00}/{DaysInMonth(year, month):00}";

    /// <summary>تبدیل تاریخ میلادی به رشتهٔ شمسی «yyyy/MM/dd».</summary>
    public static string Format(DateTime dt)
        => $"{Pc.GetYear(dt):0000}/{Pc.GetMonth(dt):00}/{Pc.GetDayOfMonth(dt):00}";

    /// <summary>تبدیل ارقام فارسی و عربی به ارقام لاتین.</summary>
    public static string NormalizeDigits(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            if (c >= '۰' && c <= '۹') chars[i] = (char)('0' + (c - '۰'));
            else if (c >= '٠' && c <= '٩') chars[i] = (char)('0' + (c - '٠'));
        }
        return new string(chars);
    }

    /// <summary>تبدیل رشتهٔ شمسی «yyyy/MM/dd» به <see cref="DateTime"/> میلادی (نامعتبر ← null).</summary>
    public static DateTime? Parse(string? jalali)
    {
        if (string.IsNullOrWhiteSpace(jalali)) return null;
        var norm = NormalizeDigits(jalali.Trim());
        var spaceIdx = norm.IndexOf(' ');
        if (spaceIdx > 0) norm = norm[..spaceIdx];
        var parts = norm.Split(new[] { '/', '-', '.' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return null;
        if (!int.TryParse(parts[0], out var y) || !int.TryParse(parts[1], out var m) || !int.TryParse(parts[2], out var d))
            return null;
        if (y < 100) y += 1400;
        if (y < 1200 || y > 1600 || m < 1 || m > 12) return null;
        var maxDay = Pc.GetDaysInMonth(y, m);
        if (d < 1) return null;
        // سازگاری با داده‌های قدیمی که پایان اسفند یا ماه ۳۰ روزه را با ۳۰/۳۱ ثبت کرده‌اند
        if (d > maxDay) d = maxDay;
        try { return Pc.ToDateTime(y, m, d, 0, 0, 0, 0); }
        catch { return null; }
    }

    /// <summary>فاصلهٔ دقیق روزانه بین دو تاریخ شمسی (to − from).</summary>
    public static int DaysBetween(string? from, string? to)
    {
        var a = Parse(from);
        var b = Parse(to);
        if (a == null || b == null) return 0;
        return (int)(b.Value.Date - a.Value.Date).TotalDays;
    }

    /// <summary>افزودن یا کاستن دقیق روز از یک تاریخ شمسی با تقویم واقعی.</summary>
    public static string AddDays(string? jalali, int days)
    {
        var dt = Parse(jalali);
        if (dt == null) return jalali ?? "";
        return Format(dt.Value.AddDays(days));
    }

    /// <summary>تبدیل تاریخ شمسی به شمارهٔ روز یکتا (DayNumber میلادی) برای مقایسه و تفریق دقیق.</summary>
    public static int DaySerial(string? jalali)
    {
        var dt = Parse(jalali);
        return dt == null ? 0 : DateOnly.FromDateTime(dt.Value).DayNumber;
    }

    /// <summary>تعداد ماه‌های واقعی سپری‌شده بین دو شمارهٔ روز (از <see cref="DaySerial"/>).</summary>
    public static int MonthsBetweenSerials(int fromSerial, int toSerial)
    {
        if (fromSerial <= 0 || toSerial <= 0 || toSerial <= fromSerial) return 0;
        var a = DateOnly.FromDayNumber(fromSerial).ToDateTime(TimeOnly.MinValue);
        var b = DateOnly.FromDayNumber(toSerial).ToDateTime(TimeOnly.MinValue);
        var months = (Pc.GetYear(b) - Pc.GetYear(a)) * 12 + (Pc.GetMonth(b) - Pc.GetMonth(a));
        if (Pc.GetDayOfMonth(b) < Pc.GetDayOfMonth(a)) months--;
        return Math.Max(0, months);
    }
}
