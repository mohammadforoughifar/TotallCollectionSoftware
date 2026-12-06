namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// محاسبهٔ «پایهٔ سنوات» ماهانه — منطق خالص و بدون وابستگی به دیتابیس (قابل تست واحد).
///
/// تعریف: پایهٔ سنوات هر ماه = نرخ سالانهٔ تنظیمات × (روزهای خدمت در همان ماه ÷ ۳۶۵).
/// روزهای خدمت «درون‌ماهی» است (از دیرترینِ تاریخ شروع خدمت و اول ماه، تا پایان همان ماه)
/// تا سابقهٔ ماه‌های قبل دوباره‌شماری نشود.
/// </summary>
public static class HrSeniorityCalculator
{
    /// <summary>مبنای سالانهٔ محاسبه (روز) — مطابق فرمول مستندشدهٔ محصول.</summary>
    public const int DaysPerYear = 365;

    /// <summary>
    /// روزهای خدمت مؤثر برای پایهٔ سنوات در ماه شمسی داده‌شده (تا پایان همان ماه).
    /// <list type="bullet">
    /// <item>منبع اصلی: تاریخ شروع خدمت (HireDate) در پروندهٔ اشتغال؛ شمارش از دیرترینِ
    /// «تاریخ استخدام» و «اول ماه» تا پایان ماه، با احتساب هر دو سر بازه.</item>
    /// <item>پشتیبان: اگر تاریخ شروع قابل اتکا نباشد (خالی، نامعتبر یا بعد از پایان ماه)،
    /// از سابقهٔ ماهانهٔ ذخیره‌شده (روزهای کارکرد HrmAttMonthly.WorkDays) استفاده می‌شود
    /// و به تعداد روزهای همان ماه محدود می‌گردد.</item>
    /// </list>
    /// خروجی همیشه بین ۰ و تعداد روزهای همان ماه است.
    /// </summary>
    public static int ServiceDaysInMonth(string? hireDate, int year, int monthNo, int storedWorkDays)
    {
        var daysInMonth = HrmPersianCalendar.DaysInMonth(year, monthNo);
        var monthStart = $"{year:0000}/{monthNo:00}/01";
        var monthEnd = HrmPersianCalendar.MonthEndDate(year, monthNo);

        if (HrmPersianCalendar.Parse(hireDate) != null
            && HrmPersianCalendar.DaysBetween(hireDate, monthEnd) >= 0)
        {
            // DaysBetween(a, b) = b − a؛ منفی یعنی استخدام بعد از اول ماه است
            var from = HrmPersianCalendar.DaysBetween(hireDate, monthStart) < 0 ? hireDate! : monthStart;
            return Math.Clamp(HrmPersianCalendar.DaysBetween(from, monthEnd) + 1, 0, daysInMonth);
        }

        return Math.Clamp(storedWorkDays, 0, daysInMonth);
    }

    /// <summary>پایهٔ سنوات دوره = نرخ سالانه × (روزهای خدمت در ماه ÷ ۳۶۵)، گرد‌شده به ریال.</summary>
    public static decimal MonthlyBase(decimal seniorityAnnualRate, int serviceDays)
    {
        if (seniorityAnnualRate <= 0 || serviceDays <= 0) return 0m;
        return Math.Round(seniorityAnnualRate * serviceDays / DaysPerYear, 0);
    }
}
