using Inventory.Api.Data;

namespace Inventory.Api.Services.Backup;

/// <summary>
/// محاسبهٔ زمان اجرای بعدی برنامهٔ بک‌آپ — بدون وابستگی به Cron.
///
/// تصمیم‌ها:
///   • همهٔ محاسبات به **وقت محلی سرور** است، همان وقتِ خروجی SQL Server.
///   • اگر NextRunAt در گذشته باشد (سرویس خاموش بوده)، Worker در اولین تیک اجرا می‌کند.
///   • Weekly: WeekDay ∈ 0..6 به‌صورت «شنبه=0 … جمعه=6» (قرارداد ایرانی).
///     DayOfWeek دات‌نت: Sunday=0 … Saturday=6. تبدیل انجام می‌شود.
/// </summary>
public static class BackupSchedule
{
    /// <summary>تبدیل WeekDay ایرانی (شنبه=0) به DayOfWeek دات‌نت.</summary>
    public static DayOfWeek ToDotNetDay(int persianWeekDay) => persianWeekDay switch
    {
        0 => DayOfWeek.Saturday,
        1 => DayOfWeek.Sunday,
        2 => DayOfWeek.Monday,
        3 => DayOfWeek.Tuesday,
        4 => DayOfWeek.Wednesday,
        5 => DayOfWeek.Thursday,
        6 => DayOfWeek.Friday,
        _ => DayOfWeek.Saturday
    };

    /// <summary>نام فارسی روز هفته برای نمایش در UI و لاگ.</summary>
    public static string DayName(int persianWeekDay) => persianWeekDay switch
    {
        0 => "شنبه",
        1 => "یکشنبه",
        2 => "دوشنبه",
        3 => "سه‌شنبه",
        4 => "چهارشنبه",
        5 => "پنجشنبه",
        6 => "جمعه",
        _ => "شنبه"
    };

    /// <summary>
    /// زمان اجرای بعدی را نسبت به <paramref name="now"/> حساب می‌کند.
    /// همیشه زمانی در آینده (حداقل یک دقیقه جلوتر) برمی‌گرداند.
    /// </summary>
    public static DateTime ComputeNext(BackupPlan plan, DateTime now)
    {
        if (!TimeSpan.TryParse(plan.RunTime, out var timeOfDay) ||
            timeOfDay < TimeSpan.Zero || timeOfDay >= TimeSpan.FromDays(1))
            timeOfDay = TimeSpan.FromHours(2);

        var today = now.Date;
        var candidate = today + timeOfDay;

        switch ((plan.Frequency ?? "Daily").ToUpperInvariant())
        {
            case "WEEKLY":
            {
                var target = ToDotNetDay(plan.WeekDay);
                var delta = ((int)target - (int)today.DayOfWeek + 7) % 7;
                candidate = today.AddDays(delta) + timeOfDay;
                if (candidate <= now.AddMinutes(1)) candidate = candidate.AddDays(7);
                break;
            }
            case "MONTHLY":
            {
                var day = Math.Clamp(plan.MonthDay, 1, 28); // ۲۸ تا در همهٔ ماه‌ها معتبر بماند
                candidate = new DateTime(today.Year, today.Month, day) + timeOfDay;
                if (candidate <= now.AddMinutes(1))
                    candidate = new DateTime(today.Year, today.Month, 1).AddMonths(1)
                        .AddDays(day - 1) + timeOfDay;
                break;
            }
            default: // DAILY
            {
                if (candidate <= now.AddMinutes(1)) candidate = candidate.AddDays(1);
                break;
            }
        }
        return candidate;
    }

    /// <summary>توضیح فارسی زمان‌بندی — برای نمایش در لیست برنامه‌ها.</summary>
    public static string Describe(BackupPlan plan)
    {
        var t = TimeSpan.TryParse(plan.RunTime, out var ts) ? $"{ts.Hours:00}:{ts.Minutes:00}" : plan.RunTime;
        return (plan.Frequency ?? "Daily").ToUpperInvariant() switch
        {
            "WEEKLY"  => $"هفتگی — {DayName(plan.WeekDay)} ساعت {t}",
            "MONTHLY" => $"ماهانه — روز {plan.MonthDay} ساعت {t}",
            _         => $"روزانه — ساعت {t}"
        };
    }
}
