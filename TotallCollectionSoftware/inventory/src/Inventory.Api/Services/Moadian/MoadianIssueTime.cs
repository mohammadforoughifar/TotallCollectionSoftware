using System;
using System.Globalization;

namespace Inventory.Api.Services.Moadian;

/// <summary>
/// محاسبهٔ تاریخ صدور صورتحساب (<c>indatim</c>) برای ارسال به سامانهٔ مودیان.
///
/// ── چرا این کلاس؟
/// پیش‌تر کد در ۶ نقطهٔ مختلف این کار را می‌کرد:
/// <code>
/// DateTimeOffset now = SafeIssueTime();          // = UtcNow − 60s
/// long indatim = now.ToUnixTimeMilliseconds();   // ← لحظهٔ ارسال!
/// </code>
/// یعنی «تاریخ صدور» با «لحظهٔ ارسال» یکی گرفته می‌شد. عواقب:
///   • فاکتوری که هفتهٔ پیش صادر شده، امروز صادر ثبت می‌شد؛
///   • مالیات به دورهٔ مالیاتی اشتباه می‌رفت؛
///   • صورتحساب «ماده ۹» بی‌معنا می‌شد، چون فاصلهٔ صدور تا ثبت همیشه صفر بود.
///
/// اکنون تاریخ واقعی فاکتور (<c>Invoice.DateOrder</c> — میلادی) مبنا است و
/// فقط ساعت از لحظهٔ ثبت گرفته می‌شود، چون کاربر در فرم تنها تاریخ انتخاب می‌کند.
///
/// ── قواعد سامانهٔ مودیان که اینجا تضمین می‌شوند
///   • <c>indatim ≤ now</c> — تاریخِ آینده خطای 0200201 می‌دهد؛
///   • فاصلهٔ ساعت سرور/کلاینت جبران می‌شود با <see cref="ClockSkewTolerance"/>؛
///   • تاریخ بر مبنای **ساعت رسمی ایران** محاسبه می‌شود، نه UTC.
/// </summary>
public static class MoadianIssueTime
{
    /// <summary>
    /// نخستین لحظهٔ مجاز برای صورتحساب موضوع ماده ۹: **۱۴۰۴/۰۱/۰۱ ساعت ۰۰:۰۰ به‌وقت تهران**
    /// معادل <c>1742502600000</c> میلی‌ثانیه. سامانه با خطای **0200205** تاریخ‌های قبل را رد می‌کند.
    /// </summary>
    public const long Article9MinEpochMs = 1742502600000L;

    /// <summary>
    /// مهلت مجاز ارسال صورتحساب (روز). فراتر از این، صورتحساب «موضوع ماده ۹» محسوب می‌شود.
    /// قاعدهٔ عمومی سازمان ۱۲ روز است؛ مسیر شرکت معتمد تا ۱۵ روز عملی است.
    /// </summary>
    public const int Article9DeadlineDays = 12;

    /// <summary>تلورانس جابه‌جایی ساعت (ثانیه) — سرور مودیان زمانِ کمی جلوتر را رد می‌کند.</summary>
    private const int ClockSkewTolerance = 30;

    /// <summary>منطقهٔ زمانی رسمی ایران. در ویندوز «Iran Standard Time» و در لینوکس «Asia/Tehran» است.</summary>
    private static readonly TimeZoneInfo IranZone = ResolveIranZone();

    private static TimeZoneInfo ResolveIranZone()
    {
        foreach (var id in new[] { "Iran Standard Time", "Asia/Tehran", "Iran" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        // آخرین چاره: UTC+3:30 ثابت. ایران از ۱۴۰۱ پس از حذف ساعت تابستانی تغییر نکرده است.
        return TimeZoneInfo.CreateCustomTimeZone("IranFallback", TimeSpan.FromMinutes(210), "Iran Fallback", "Iran Fallback");
    }

    /// <summary>
    /// <c>indatim</c> = **تاریخ صورتحسابی که کاربر انتخاب کرده**، به‌صورت epoch-ms.
    ///
    /// ── اصل حاکم
    /// تاریخی که کاربر در فرم ثبت انتخاب می‌کند، همان «تاریخ صورتحساب» برای سامانهٔ
    /// مودیان است و **نباید** با تاریخی که رکورد در نرم‌افزار ثبت می‌شود یکی گرفته شود.
    /// تاریخِ ثبت در فیلد جداگانهٔ <c>indati2m</c> می‌رود (نگاه کنید به
    /// <see cref="NowRegistrationEpochMs"/>).
    ///
    /// ── انتخاب ساعت
    /// کاربر فقط **تاریخ** را انتخاب می‌کند، پس ساعت باید طوری انتخاب شود که
    /// «روز» تقویمی هرگز جابه‌جا نشود:
    /// <list type="bullet">
    /// <item>فاکتور <b>امروز</b>: ساعت واقعیِ همین لحظه — طبیعی‌ترین مقدار و آینده نیست.</item>
    /// <item>فاکتور <b>روزهای گذشته</b>: ساعت ثابت <b>۱۲:۰۰ تهران</b>.</item>
    /// </list>
    /// چرا ۱۲:۰۰ و نه ساعتِ لحظهٔ ارسال؟ چون تهران UTC+3:30 است؛ ساعت‌های
    /// ۰۰:۰۰ تا ۰۳:۳۰ بامداد به‌وقت تهران، در UTC به **روز قبل** می‌افتند و
    /// پنج کاراکتر تاریخ در <c>taxid</c> (که از روزِ UTC ساخته می‌شود) یک روز
    /// عقب‌تر از تاریخی می‌شد که کاربر انتخاب کرده بود. ۱۲:۰۰ تهران = ۰۸:۳۰ UTC
    /// است و در هر دو تقویم همان روز می‌ماند.
    /// </summary>
    /// <param name="invoiceDate">
    /// تاریخ فاکتور از <c>Invoice.DateOrder</c> (میلادی). اگر null باشد (فاکتورهای قدیمی
    /// که پیش از افزودن این فیلد ثبت شده‌اند) به <paramref name="utcNow"/> برمی‌گردیم.
    /// </param>
    /// <param name="utcNow">لحظهٔ جاری به UTC — برای تست قابل تزریق است.</param>
    public static long Build(DateOnly? invoiceDate, DateTimeOffset utcNow)
    {
        var nowLocal = TimeZoneInfo.ConvertTime(utcNow, IranZone);
        var safeNow = ClampToNow(nowLocal, utcNow);

        if (invoiceDate is null)
            return safeNow.ToUnixTimeMilliseconds();   // فاکتور قدیمی بدون تاریخ ثبت‌شده

        var today = DateOnly.FromDateTime(nowLocal.DateTime);

        // تاریخِ آینده: سامانه با 0200201 رد می‌کند → به امروز محدود می‌شود
        var date = invoiceDate.Value > today ? today : invoiceDate.Value;

        // امروز → ساعت واقعی ثبت؛ گذشته → ۱۲:۰۰ تهران تا روزِ UTC جابه‌جا نشود
        var time = date == today
            ? TimeOnly.FromTimeSpan(safeNow.TimeOfDay)
            : new TimeOnly(12, 0);

        var dt = date.ToDateTime(time);
        var offset = IranZone.GetUtcOffset(dt);
        return new DateTimeOffset(dt, offset).ToUnixTimeMilliseconds();
    }

    /// <summary>
    /// پاسخ به این پرسش: «آیا این تاریخ صدور، خارج از مهلت مجاز است و صورتحساب باید
    /// با قاعدهٔ ارسال ماده ۹ ثبت شود؟»
    ///
    /// مقایسه بر مبنای **تاریخ** انجام می‌شود نه ساعت، چون کاربر فقط تاریخ انتخاب می‌کند.
    /// فاکتور امروز و دیروز هرگز ماده ۹ نیستند، حتی اگر ساعت ثبت بعد از نیمه‌شب باشد.
    /// </summary>
    public static bool IsArticle9(DateOnly? invoiceDate, DateTimeOffset utcNow)
    {
        if (invoiceDate is null) return false;              // تاریخ نامشخص → نمی‌توان تشخیص داد
        var nowOnIran = TimeZoneInfo.ConvertTime(utcNow, IranZone);
        var today = DateOnly.FromDateTime(nowOnIran.DateTime);
        var gap = today.DayNumber - invoiceDate.Value.DayNumber;
        return gap > Article9DeadlineDays;
    }

    /// <summary>
    /// همان لحظهٔ <paramref name="epochMs"/> به‌صورت <see cref="DateTime"/> با Kind=Utc.
    ///
    /// ── چرا لازم است؟
    /// شمارهٔ مالیاتی یکتا (taxid) ۲۲ کاراکتری است:
    /// <code>
    ///   [۶] شناسهٔ حافظهٔ مالیاتی
    ///   [۵] تاریخ صورتحساب — تعداد روز از ۱۹۷۰/۰۱/۰۱ به HEX
    ///   [۱۰] سریال داخلی به HEX
    ///   [۱] رقم کنترلی Verhoeff
    /// </code>
    /// اگر تاریخِ داخل taxid با <c>indatim</c> یکی نباشد، سامانه خطای
    /// **0300101** می‌دهد: «مقدار فیلد شماره مالیاتی صورتحساب با اطلاعات سامانه منطبق نیست».
    /// پیش‌تر taxid از لحظهٔ ارسال ساخته می‌شد و indatim از تاریخ فاکتور؛ برای فاکتور
    /// با تاریخ گذشته، این دو روزِ متفاوت داشتند و ارسال شکست می‌خورد.
    /// </summary>
    public static DateTime ToUtcDateTime(long epochMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(epochMs).UtcDateTime;

    /// <summary>
    /// <c>indati2m</c> = تاریخ و زمان ثبت صورتحساب در سامانه.
    /// همیشه «همین حالا» است (با تلورانس منفی برای جلوگیری از رد شدن).
    /// </summary>
    public static long NowRegistrationEpochMs(DateTimeOffset utcNow) =>
        ClampToNow(TimeZoneInfo.ConvertTime(utcNow, IranZone), utcNow).ToUnixTimeMilliseconds();

    /// <summary>
    /// بررسی سازگاری زوج (indatim، indati2m) پیش از ارسال — تا خطاهای سامانه را
    /// زودتر و با پیام فارسی روشن‌تر به کاربر نشان دهیم.
    /// خروجی null یعنی معتبر است.
    /// </summary>
    public static string? Validate(long indatim, long indati2m, DateTimeOffset utcNow)
    {
        var nowMs = utcNow.ToUnixTimeMilliseconds();

        if (indatim > nowMs + ClockSkewTolerance * 1000L)
            return "تاریخ صدور صورتحساب در آینده است؛ سامانهٔ مودیان آن را نمی‌پذیرد.";

        if (indati2m > nowMs + ClockSkewTolerance * 1000L)
            return "تاریخ ثبت صورتحساب در آینده است.";

        if (indati2m < indatim)
            return "تاریخ ثبت صورتحساب نمی‌تواند پیش از تاریخ صدور باشد.";

        return null;
    }

    /// <summary>
    /// اگر ساعت محلی کمی از UTC جلو زده باشد، به «اکنون منهای تلورانس» محدودش می‌کنیم.
    /// </summary>
    private static DateTimeOffset ClampToNow(DateTimeOffset localNow, DateTimeOffset utcNow)
    {
        var limit = utcNow.AddSeconds(-ClockSkewTolerance).ToUnixTimeMilliseconds();
        return localNow.ToUnixTimeMilliseconds() > limit
            ? DateTimeOffset.FromUnixTimeMilliseconds(limit).ToOffset(localNow.Offset)
            : localNow;
    }

    /// <summary>فقط برای پیام‌های خطا: نمایش شمسیِ یک epoch-ms.</summary>
    public static string ToPersianString(long epochMs)
    {
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(epochMs), IranZone);
        var pc = new PersianCalendar();
        var d = local.DateTime;
        return $"{pc.GetYear(d):0000}/{pc.GetMonth(d):00}/{pc.GetDayOfMonth(d):00} " +
               $"{d.Hour:00}:{d.Minute:00}";
    }
}
