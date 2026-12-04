namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>ورودی‌های محاسبهٔ خطر ترک خدمت برای یک پرسنل (همه از دادهٔ واقعی فازهای قبل).</summary>
public sealed record AttritionInput(
    int TenureMonths,              // سابقهٔ کل خدمت
    decimal SalaryRatio,           // نسبت حقوق پایه به میانهٔ بازار (۱ = برابر)
    decimal OvertimeHoursPerMonth, // میانگین اضافه‌کاری ماهانه
    decimal AbsenceRatePct,        // درصد غیبت نسبت به روزهای کاری
    decimal LateRatePct,           // درصد تأخیر
    decimal LastScore,             // آخرین امتیاز ارزیابی عملکرد (۰..۱۰۰)
    decimal PrevScore,             // امتیاز ارزیابی قبلی
    int MonthsSincePromotion,      // ماه از آخرین ارتقا/جابه‌جایی
    int EngagementScore,           // امتیاز مشارکت (۰..۱۰۰)
    int CommuteMinutes,            // زمان رفت‌وآمد روزانه
    int WarningsCount,             // تعداد اخطار انضباطی مؤثر
    int TrainingsCompleted);       // دوره‌های آموزشی تکمیل‌شده

/// <summary>یک عامل مؤثر بر امتیاز خطر ترک خدمت.</summary>
public sealed record RiskFactor(
    string Code, string Title, string ObservedValue, decimal Contribution, bool Increases, string Explanation);

/// <summary>
/// موتور فاز ۱۲ — تحلیل استعداد و هوش مصنوعی.
/// همهٔ تابع‌ها خالص و قطعی‌اند: با ورودی یکسان همیشه خروجی یکسان می‌دهند،
/// پس نتیجهٔ صفحه همان نتیجهٔ محاسبهٔ سرور است و قابل بازتولید است.
/// هیچ فراخوانی شبکه‌ای یا سرویس بیرونی وجود ندارد؛ «هوش مصنوعی» اینجا
/// یک مدل امتیازدهی وزن‌دار و شفاف است، نه جعبهٔ سیاه.
/// </summary>
public static class HrTalentAiEngine
{
    public const string BandLow = "کم";
    public const string BandMedium = "متوسط";
    public const string BandHigh = "زیاد";
    public const string BandCritical = "بحرانی";

    public const string ReadyNow = "آمادهٔ اکنون";
    public const string Ready6 = "۶ ماه";
    public const string Ready12 = "۱۲ ماه";
    public const string ReadyLong = "بیش از یک سال";

    private static decimal Clamp(decimal v, decimal lo, decimal hi) => v < lo ? lo : (v > hi ? hi : v);
    private static int ClampInt(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

    // ------------------------------------------------------------ ترک خدمت
    /// <summary>
    /// تفکیک امتیاز خطر به نُه مؤلفهٔ وزن‌دار (جمع وزن‌ها = ۱۰۰).
    /// خروجی برای نمایش «عوامل مؤثر» و برای جمع‌زدن امتیاز نهایی استفاده می‌شود.
    /// </summary>
    public static List<RiskFactor> Explain(AttritionInput i)
    {
        // ۱) شکاف حقوقی با بازار — وزن ۲۲
        var salaryGap = i.SalaryRatio >= 1.10m ? 0.00m
                      : i.SalaryRatio >= 1.00m ? 0.15m
                      : i.SalaryRatio >= 0.90m ? 0.45m
                      : i.SalaryRatio >= 0.80m ? 0.70m
                      : i.SalaryRatio >= 0.70m ? 0.85m : 0.95m;

        // ۲) مشارکت و رضایت — وزن ۱۸
        var engagement = Clamp((100m - ClampInt(i.EngagementScore, 0, 100)) / 100m, 0m, 1m);

        // ۳) رکود در پست — وزن ۱۲
        var plateau = i.MonthsSincePromotion >= 48 ? 0.90m
                    : i.MonthsSincePromotion >= 36 ? 0.75m
                    : i.MonthsSincePromotion >= 24 ? 0.55m
                    : i.MonthsSincePromotion >= 12 ? 0.30m : 0.12m;

        // ۴) روند عملکرد — وزن ۱۲
        var drop = i.PrevScore - i.LastScore;
        var trend = drop >= 12m ? 0.85m
                  : drop >= 7m ? 0.65m
                  : drop >= 3m ? 0.40m
                  : drop > -3m ? 0.22m : 0.06m;

        // ۵) بار کاری — وزن ۱۰
        var workload = i.OvertimeHoursPerMonth >= 60m ? 0.85m
                     : i.OvertimeHoursPerMonth >= 40m ? 0.62m
                     : i.OvertimeHoursPerMonth >= 25m ? 0.35m : 0.10m;

        // ۶) غیبت — وزن ۸
        var absence = i.AbsenceRatePct >= 8m ? 0.80m
                    : i.AbsenceRatePct >= 5m ? 0.55m
                    : i.AbsenceRatePct >= 2.5m ? 0.30m : 0.10m;

        // ۷) تأخیر — وزن ۶
        var late = i.LateRatePct >= 15m ? 0.70m
                 : i.LateRatePct >= 8m ? 0.45m
                 : i.LateRatePct >= 4m ? 0.25m : 0.08m;

        // ۸) اخطار انضباطی — وزن ۶
        var warnings = i.WarningsCount <= 0 ? 0.00m
                     : i.WarningsCount == 1 ? 0.35m
                     : i.WarningsCount == 2 ? 0.60m : 0.85m;

        // ۹) رفت‌وآمد — وزن ۶
        var commute = i.CommuteMinutes >= 70 ? 0.55m
                    : i.CommuteMinutes >= 50 ? 0.32m
                    : i.CommuteMinutes >= 30 ? 0.18m : 0.08m;

        return new List<RiskFactor>
        {
            new("FEAT-SALARY", "شکاف حقوق با بازار", $"{i.SalaryRatio:0.00}×", Math.Round(22m * salaryGap, 2), salaryGap >= 0.3m,
                salaryGap >= 0.45m ? "حقوق پایه پایین‌تر از میانهٔ بازارِ همان پست" : "حقوق پایه نزدیک یا بالاتر از میانهٔ بازار"),
            new("FEAT-ENGAGE", "مشارکت و رضایت شغلی", $"{ClampInt(i.EngagementScore, 0, 100)} از ۱۰۰", Math.Round(18m * engagement, 2), engagement >= 0.3m,
                engagement >= 0.3m ? "امتیاز مشارکت پایین‌تر از حد مطلوب واحد" : "امتیاز مشارکت در محدودهٔ سالم"),
            new("FEAT-PLATEAU", "رکود در پست", $"{i.MonthsSincePromotion} ماه", Math.Round(12m * plateau, 2), plateau >= 0.3m,
                plateau >= 0.45m ? "مدت طولانی بدون ارتقا یا جابه‌جایی شغلی" : "تغییر نقش در بازهٔ دو سال گذشته"),
            new("FEAT-TREND", "روند عملکرد", $"{i.PrevScore:0.#} → {i.LastScore:0.#}", Math.Round(12m * trend, 2), trend >= 0.3m,
                drop >= 3m ? "افت امتیاز ارزیابی نسبت به دورهٔ قبل" : "عملکرد ثابت یا صعودی"),
            new("FEAT-WORKLOAD", "بار کاری و اضافه‌کاری", $"{i.OvertimeHoursPerMonth:0.#} ساعت/ماه", Math.Round(10m * workload, 2), workload >= 0.35m,
                workload >= 0.35m ? "اضافه‌کاری بالاتر از آستانهٔ فرسودگی" : "بار کاری در محدودهٔ متعارف"),
            new("FEAT-ABSENCE", "نرخ غیبت", $"{i.AbsenceRatePct:0.#}%", Math.Round(8m * absence, 2), absence >= 0.3m,
                absence >= 0.3m ? "غیبت بیش از حد معمول واحد" : "حضور منظم"),
            new("FEAT-LATE", "نرخ تأخیر", $"{i.LateRatePct:0.#}%", Math.Round(6m * late, 2), late >= 0.25m,
                late >= 0.25m ? "تأخیر مکرر در ورود" : "تأخیر ناچیز"),
            new("FEAT-WARN", "اخطار انضباطی مؤثر", $"{i.WarningsCount} مورد", Math.Round(6m * warnings, 2), warnings >= 0.3m,
                warnings >= 0.3m ? "اخطار انضباطی در دورهٔ جاری" : "بدون اخطار مؤثر"),
            new("FEAT-COMMUTE", "زمان رفت‌وآمد روزانه", $"{i.CommuteMinutes} دقیقه", Math.Round(6m * commute, 2), commute >= 0.25m,
                commute >= 0.25m ? "فاصلهٔ محل سکونت تا محل کار زیاد است" : "دسترسی محل کار مناسب")
        };
    }

    /// <summary>امتیاز خطر ترک خدمت ۰..۱۰۰ از جمع سهم مؤلفه‌ها + تعدیل سابقه.</summary>
    public static int AttritionRisk(AttritionInput i)
    {
        var raw = Explain(i).Sum(f => f.Contribution);
        // سابقهٔ کوتاه، خطر خروج زودهنگام را کمی بالا می‌برد؛ سابقهٔ بسیار طولانی نشانهٔ رکود است
        if (i.TenureMonths < 12) raw += 4m;
        else if (i.TenureMonths > 120) raw += 1.5m;
        return ClampInt((int)Math.Round(raw, MidpointRounding.AwayFromZero), 0, 100);
    }

    /// <summary>دستهٔ خطر از روی امتیاز.</summary>
    public static string RiskBand(int score) =>
        score >= 75 ? BandCritical : score >= 55 ? BandHigh : score >= 30 ? BandMedium : BandLow;

    /// <summary>
    /// دسته‌بندی نسبیِ جمعیت: بالاترین ۱۰٪ «بحرانی»، ۱۰ تا ۳۰٪ «زیاد»، ۳۰ تا ۶۵٪ «متوسط» و بقیه «کم».
    /// چون مقیاس امتیاز به دادهٔ هر سازمان بستگی دارد، آستانه‌های مطلق همیشه توزیع معناداری نمی‌دهند؛
    /// این روش تضمین می‌کند گروه پرخطر همیشه مشخص و قابل پیگیری باشد.
    /// </summary>
    public static Dictionary<int, string> AssignBands(IReadOnlyList<(int PersonId, int Score)> rows)
    {
        var ordered = rows.OrderByDescending(r => r.Score).ThenBy(r => r.PersonId).ToList();
        var n = ordered.Count;
        var map = new Dictionary<int, string>(n);
        for (var i = 0; i < n; i++)
        {
            var percentile = n == 0 ? 100m : (i + 1) * 100m / n;   // رتبهٔ درصدی از بالای فهرست
            map[ordered[i].PersonId] =
                percentile <= 10m ? BandCritical :
                percentile <= 30m ? BandHigh :
                percentile <= 65m ? BandMedium : BandLow;
        }
        return map;
    }

    /// <summary>روند نسبت به پیش‌بینی قبلی.</summary>
    public static string Trend(int current, int previous)
    {
        var d = current - previous;
        return d >= 5 ? "صعودی" : d <= -5 ? "نزولی" : "ثابت";
    }

    /// <summary>اقدام پیشنهادی متناسب با دستهٔ خطر.</summary>
    public static string ActionOf(string band) => band switch
    {
        BandCritical => "مذاکرهٔ ماندگاری",
        BandHigh => "برنامهٔ توسعه",
        BandMedium => "پایش",
        _ => "پایش"
    };

    /// <summary>اطمینان پیش‌بینی بر پایهٔ حجم نمونه و پوشش ویژگی‌ها.</summary>
    public static int Confidence(int sampleSize, decimal coveragePct)
    {
        var bySample = Clamp(sampleSize / 6m, 0m, 28m);
        var byCoverage = Clamp(coveragePct * 0.25m, 0m, 28m);
        return ClampInt((int)Math.Round(40m + bySample + byCoverage, MidpointRounding.AwayFromZero), 40, 96);
    }

    // ------------------------------------------------------------ جانشین‌پروری
    /// <summary>آمادگی کاندید برای تصدی یک پست (۰..۱۰۰).</summary>
    public static int Readiness(decimal performance, decimal competencyPct, int tenureInRoleMonths,
        int trainingsCompleted, bool hasManagerialExperience)
    {
        var perf = Clamp(performance, 0m, 100m) * 0.45m;
        var comp = Clamp(competencyPct, 0m, 100m) * 0.30m;
        var tenure = Clamp(tenureInRoleMonths * 100m / 36m, 0m, 100m) * 0.15m;
        var train = Clamp(trainingsCompleted * 20m, 0m, 100m) * 0.10m;
        var bonus = hasManagerialExperience ? 4m : 0m;
        return ClampInt((int)Math.Round(perf + comp + tenure + train + bonus, MidpointRounding.AwayFromZero), 0, 100);
    }

    /// <summary>دستهٔ آمادگی.</summary>
    public static string ReadinessBand(int score) =>
        score >= 80 ? ReadyNow : score >= 65 ? Ready6 : score >= 50 ? Ready12 : ReadyLong;

    public static int CriticalityRank(string criticality) => criticality switch
    {
        "بحرانی" => 3,
        "بالا" => 2,
        _ => 1
    };

    // ------------------------------------------------------------ مسیر شغلی و شکاف
    /// <summary>درصد تناسب با پست هدف از روی سطح مهارت‌های فعلی و نیاز (۰..۱۰۰).</summary>
    public static int FitScore(IReadOnlyList<int> current, IReadOnlyList<int> required)
    {
        if (required.Count == 0) return 0;
        var sum = 0m;
        for (var k = 0; k < required.Count; k++)
        {
            var need = required[k] <= 0 ? 1 : required[k];
            var have = k < current.Count ? current[k] : 0;
            sum += Clamp(have * 1m / need, 0m, 1m);
        }
        return ClampInt((int)Math.Round(sum * 100m / required.Count, MidpointRounding.AwayFromZero), 0, 100);
    }

    /// <summary>درصد شکاف مهارتی کل.</summary>
    public static int SkillGapPercent(int totalRequired, int totalCurrent) =>
        totalRequired <= 0 ? 0 : ClampInt((int)Math.Round((totalRequired - totalCurrent) * 100m / totalRequired), 0, 100);

    public static string GapPriority(int gap) => gap >= 2 ? "بالا" : gap == 1 ? "متوسط" : "کم";

    /// <summary>زمان تقریبی آماده‌شدن (ماه) از روی شکاف و آمادگی فعلی.</summary>
    public static int MonthsToReady(int gapPercent, int readinessScore) =>
        ClampInt(4 + gapPercent / 12 - readinessScore / 25, 3, 30);

    /// <summary>جایگاه در ماتریس ۹ جعبه‌ای.</summary>
    public static string NineBox(decimal performance, decimal potential)
    {
        if (performance >= 80m) return potential >= 80m ? "ستاره" : potential >= 55m ? "نیروی کلیدی" : "متخصص ثابت";
        if (performance >= 55m) return potential >= 80m ? "استعداد رشد" : potential >= 55m ? "هستهٔ سازمان" : "نیازمند انگیزش";
        return potential >= 80m ? "استعداد خام" : potential >= 55m ? "در حال یادگیری" : "نیازمند بهبود";
    }

    // ------------------------------------------------------------ سناریو
    /// <summary>اثر ترکیبی افزایش حقوق، کاهش اضافه‌کاری و ساعت آموزش بر میانگین خطر.</summary>
    public static int ScenarioRisk(int baseAvgRisk, decimal salaryRaisePercent, decimal overtimeCutPercent, int trainingHours)
    {
        var gain = salaryRaisePercent * 0.55m + overtimeCutPercent * 0.18m + trainingHours * 0.35m;
        return ClampInt((int)Math.Round(baseAvgRisk - gain, MidpointRounding.AwayFromZero), 6, Math.Max(6, baseAvgRisk));
    }

    /// <summary>برآورد درصد بهبود ماندگاری: هر ۱۰ واحد کاهش میانگین خطر ≈ ۳ واحد ماندگاری.</summary>
    public static int RetentionGain(int baseAvgRisk, int simulatedAvgRisk)
    {
        var drop = Math.Max(0, baseAvgRisk - simulatedAvgRisk);
        return ClampInt((int)Math.Round(drop * 0.3m, MidpointRounding.AwayFromZero), 0, 30);
    }

    /// <summary>برآورد هزینهٔ ماهانهٔ سناریو (میلیون ریال) بر پایهٔ تعداد متأثر و درصد افزایش.</summary>
    public static decimal ScenarioCost(int affectedCount, decimal salaryRaisePercent, int trainingHours, decimal avgBaseSalary)
    {
        var raise = affectedCount * avgBaseSalary * salaryRaisePercent / 100m;
        var training = affectedCount * trainingHours * 1_800_000m / 1_000_000m;
        return Math.Round((raise + training) / 1_000_000m, 1);
    }

    // ------------------------------------------------------------ نمایش
    public static string BandClass(string? band) => band switch
    {
        BandCritical => "ait-bad",
        BandHigh => "ait-warn",
        BandMedium => "ait-mid",
        BandLow => "ait-ok",
        ReadyNow => "ait-ok",
        Ready6 => "ait-good",
        Ready12 => "ait-mid",
        _ => "ait-wait"
    };

    public static string BandIcon(string? band) => band switch
    {
        BandCritical => "🔴",
        BandHigh => "🟠",
        BandMedium => "🟡",
        BandLow => "🟢",
        ReadyNow => "✅",
        Ready6 => "🟩",
        Ready12 => "🟨",
        _ => "⏳"
    };

    public static string TrendIcon(string? trend) => trend switch
    {
        "صعودی" => "▲",
        "نزولی" => "▼",
        _ => "■"
    };

    /// <summary>خلاصهٔ شکاف برای نمایش در جدول جانشین‌پروری.</summary>
    public static string GapSummary(int readinessScore, string positionTitle) =>
        readinessScore >= 80
            ? $"هم‌اکنون توان تصدی «{positionTitle}» را دارد"
            : $"نیازمند تکمیل شایستگی‌های کلیدی «{positionTitle}»";
}
