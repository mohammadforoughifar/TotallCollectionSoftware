namespace Inventory.Client.Services;

/// <summary>
/// فهرست مسیرها و منوی کاملاً مستقل ماژول «منابع انسانی پیشرفته (HRM)» — ۱۶ فاز، ۱۶۰ جدول Hrm_*.
/// به‌طور کامل از «منابع انسانی اصلی» (HrNavigation)، «فروغ آریا» (ForoughAryaHrNavigation) و
/// «بن‌سازه» (BonHrNav) تفکیک شده است.
///
/// از نسخهٔ ۱۴۰۵/۰۹: هر بخش هر صفحه مسیر مستقل خود را دارد (مثلاً hrm/payroll/slips) و ناوبری
/// بخش‌ها فقط از زیرمنوی اصلی HRM انجام می‌شود؛ نوار تب داخلی صفحه‌ها حذف شده است.
/// مسیر بدون بخش (ریشهٔ ماژول) بخش پیش‌فرض همان ماژول را نشان می‌دهد و مسیر نامعتبر به ریشه برمی‌گردد.
/// </summary>
public static class HrmNavigation
{
    public record Entry(string Href, string Title, string Icon, int Phase, string TablePrefix, params string[] Permissions)
    {
        public bool Allowed(Func<string, bool> has, bool admin) => admin || Permissions.Any(has);
    }

    /// <summary>یک بخش از یک صفحهٔ HRM؛ هر بخش یک مسیر مستقل در زیرمنوی اصلی دارد.</summary>
    public record Section(string Id, string Title)
    {
        /// <summary>مسیر مستقل بخش؛ در HrmNavigation.Link محاسبه و پر می‌شود.</summary>
        public string Href { get; init; } = "";
    }

    /// <summary>گروه زیرمنو: یک صفحهٔ HRM و بخش‌های آن.</summary>
    public record Group(string Id, string Title, string Icon, string DefaultSection, Section[] Sections)
    {
        public Section? Find(string key) => Sections.FirstOrDefault(s => string.Equals(s.Id, key, StringComparison.OrdinalIgnoreCase));
        public Section First => Sections[0];
        /// <summary>بخش پیش‌فرض گروه (مسیر ریشهٔ ماژول)؛ اگر کلید پیش‌فرض نامعتبر باشد، اولین بخش.</summary>
        public Section Default => Find(DefaultSection) ?? Sections[0];
    }

    private static Entry E(string href, string title, string icon, int phase, string prefix, string sectionPerm)
        => new(href, title, icon, phase, prefix, "Hrm.Access", "Hrm.Read", "Hrm.Manage", $"Hrm.{sectionPerm}");

    private static Section S(string id, string title) => new(id, title);

    public static readonly Entry[] Items =
    [
        E("hrm/my-attendance",    "ورود، خروج و مرخصی من",       "bi-geo-alt-fill",         0,  "Hrm_ATT_*", "SelfService"),
        E("hrm/base",             "پایه و سازمان",                "bi-diagram-3",            1,  "Hrm_BAS_*", "Base"),
        E("hrm/personnel",        "پرسنل و پرونده",               "bi-person-vcard",         2,  "Hrm_EMP_*", "Personnel"),
        E("hrm/attendance",       "حضور و کارکرد",                "bi-fingerprint",          3,  "Hrm_ATT_*", "Attendance"),
        E("hrm/payroll",          "حقوق و دستمزد",                "bi-cash-coin",            4,  "Hrm_PAY_*", "Payroll"),
        E("hrm/performance",      "ارزیابی عملکرد",               "bi-graph-up-arrow",       5,  "Hrm_PRF_*", "Performance"),
        E("hrm/training",         "آموزش و توسعه",                "bi-mortarboard",          6,  "Hrm_LMS_*", "Training"),
        E("hrm/welfare",          "رفاه و خدمات",                 "bi-gift",                 7,  "Hrm_WEL_*", "Welfare"),
        E("hrm/labor",            "روابط کار و انضباط",           "bi-shield-shaded",        8,  "Hrm_IRC_*", "Labor"),
        E("hrm/reports",          "گزارش‌ها و داشبورد",           "bi-file-earmark-bar-graph", 9, "Hrm_RPT_*", "Reports"),
        E("hrm/self-service",     "میز کار پرسنلی من",            "bi-person-badge",        10,  "Hrm_SSP_*", "SelfService"),
        E("hrm/migration",        "مهاجرت داده",                  "bi-arrow-left-right",    11,  "Hrm_MIG_*", "Migration"),
        E("hrm/talent-ai",        "تحلیل استعداد و هوش مصنوعی",   "bi-stars",               12,  "Hrm_AIT_*", "TalentAi"),
        E("hrm/recruitment",      "کارگزینی و جذب استعداد",       "bi-person-plus",         13,  "Hrm_REC_*", "Recruitment"),
        E("hrm/succession",       "توسعه و جانشین‌پروری",         "bi-diagram-2",           14,  "Hrm_SUC_*", "Succession"),
        E("hrm/analytics",        "داشبورد تحلیلی منابع انسانی",  "bi-bar-chart-line",      15,  "Hrm_ANL_*", "Analytics"),
        E("hrm/dashboard-studio", "استودیوی داشبورد بصری",        "bi-grid-1x2",            16,  "Hrm_DBV_*", "DashboardStudio"),
    ];

    /// <summary>گروه‌های زیرمنوی اصلی HRM؛ هر گروه به بخش‌های مستقل یک صفحه اشاره می‌کند.</summary>
    public static readonly Group[] Groups =
    [
        new("base", "پایه و سازمان", "bi-diagram-3", "co", [
            S("co", "پروفایل شرکت"),
            S("br", "شعب و دفاتر"),
            S("org", "واحدهای سازمانی"),
            S("pos", "پست‌ها و رتبه‌ها"),
            S("cal", "تقویم و تعطیلات"),
        ]),
        new("personnel", "پرسنل و پرونده", "bi-person-vcard", "directory", [
            S("directory", "بانک پرسنل و پرونده"),
            S("decrees", "احکام کارگزینی و افزایش گروهی"),
            S("contracts", "قراردادها و هشدار انقضا"),
            S("certificates", "گواهی‌ها و کسر از حقوق"),
            S("compliance", "تضامین (سفته) و طب کار"),
            S("completeness", "تکمیل‌سنجی پرونده و نواقص"),
            S("import", "ورود گروهی از اکسل"),
            S("retirement", "بازنشستگی و نظام وظیفه"),
            S("search", "جست‌وجوی پیشرفتهٔ پرونده"),
            S("insurance", "سابقهٔ بیمهٔ ماه‌به‌ماه"),
        ]),
        new("attendance", "حضور و کارکرد", "bi-fingerprint", "board", [
            S("board", "تابلوی امروز"),
            S("heat", "نقشهٔ حرارتی ماه"),
            S("monthly", "کارکرد ماهانه"),
            S("req", "مرخصی و اصلاح تردد"),
            S("shift", "شیفت‌ها"),
            S("devices", "دستگاه و ورود گروهی"),
            S("geo", "محدوده‌های مکانی و تردد موبایل"),
        ]),
        new("payroll", "حقوق و دستمزد", "bi-cash-coin", "slips", [
            S("slips", "فیش‌های دوره"),
            S("comp", "اجزای حقوق و تعدیلات"),
            S("loans", "وام‌ها"),
            S("param", "پارامترها و مالیات"),
            S("statutory", "خروجی‌های قانونی و بانکی"),
            S("benefits", "عیدی، سنوات و تسویه‌حساب"),
            S("accounting", "سند حسابداری"),
        ]),
        new("performance", "ارزیابی عملکرد", "bi-graph-up-arrow", "res", [
            S("res", "نتایج دوره"),
            S("nine", "ماتریس ۹ خانه‌ای"),
            S("comp", "شایستگی‌ها"),
            S("plan", "برنامه‌های توسعه"),
            S("goal", "اهداف دوره"),
            S("cyc", "دوره‌ها و قالب‌ها"),
        ]),
        new("training", "آموزش و توسعه", "bi-mortarboard", "matrix", [
            S("matrix", "ماتریس آموزشی و استانداردها"),
            S("reqtna", "درخواست واحدها و نیازسنجی"),
            S("budget", "برآورد هزینه و بودجه"),
            S("schedule", "تقویم ۱۲ ماهه و گانت"),
            S("attendance", "حضور و غیاب کلاسی"),
            S("effectiveness", "اثربخشی کرک‌پاتریک"),
            S("certificates", "گواهینامه‌های رسمی"),
            S("courses", "دوره‌ها"),
            S("sessions", "جلسات"),
            S("enroll", "ثبت‌نام و پیشرفت"),
            S("exams", "آزمون‌ها"),
            S("skills", "مهارت‌ها"),
            S("gaps", "شکاف و برنامهٔ توسعه"),
            S("admin", "دسته و مدرس"),
        ]),
        new("welfare", "رفاه و خدمات", "bi-gift", "items", [
            S("items", "سبد و اقلام"),
            S("ent", "سهمیه‌ها"),
            S("req", "درخواست‌ها"),
            S("pay", "پرداخت‌ها"),
            S("trn", "ایاب‌وذهاب"),
            S("rul", "قواعد استحقاق"),
            S("fac", "امکانات"),
            S("loans", "وام و تسهیلات"),
            S("ins", "بیمه تکمیلی"),
            S("vb", "بن کارت و رزرواسیون"),
        ]),
        new("labor", "روابط کار و انضباط", "bi-shield-shaded", "cases", [
            S("cases", "پرونده‌ها"),
            S("viol", "تخلف و اخطار"),
            S("comm", "کمیته و جلسات"),
            S("dec", "آرا و جریمه‌ها"),
            S("griev", "شکایت‌ها"),
            S("term", "پایان خدمت"),
            S("settle", "تسویه‌حساب و مفاصاحساب"),
            S("analytics", "داشبورد تحلیل ریسک"),
        ]),
        new("reports", "گزارش‌ها و داشبورد", "bi-file-earmark-bar-graph", "dash", [
            S("dash", "داشبورد"),
            S("kpi", "شاخص‌ها"),
            S("rep", "گزارش‌ها"),
            S("sch", "زمان‌بندی و اجرا"),
            S("alr", "هشدارها"),
            S("scr", "کارت امتیاز"),
            S("builder", "گزارش‌ساز پویا و اکسل"),
            S("bi", "هوش تجاری و هیئت‌مدیره"),
        ]),
        new("self-service", "میز کار پرسنلی من", "bi-person-badge", "punch", [
            S("punch", "ورود، خروج و مرخصی من"),
            S("profile", "پرونده و اعلان‌های من"),
            S("payslips", "فیش حقوقی و مدارک من"),
            S("requests", "درخواست‌ها و ویرایش اطلاعات"),
            S("training", "آموزش‌های من"),
            S("welfare", "رفاه من"),
            S("labor", "روابط کار و شکایات من"),
        ]),
        new("migration", "مهاجرت داده", "bi-arrow-left-right", "src", [
            S("src", "منابع"),
            S("bat", "دسته‌ها"),
            S("map", "نگاشت فیلدها"),
            S("err", "خطاها"),
            S("run", "اجرا و توقف"),
            S("lnk", "پیوند و همگام‌سازی"),
        ]),
        new("recruitment", "کارگزینی و جذب استعداد", "bi-person-plus", "funnel", [
            S("funnel", "قیف جذب"),
            S("req", "درخواست نیرو"),
            S("vac", "آگهی‌ها"),
            S("cand", "کاندیدها"),
            S("app", "درخواست‌های شغلی"),
            S("ivw", "مصاحبه و آزمون"),
            S("off", "پیشنهادها"),
            S("hire", "استخدام‌ها"),
            S("chan", "کانال‌ها"),
        ]),
        new("succession", "توسعه و جانشین‌پروری", "bi-diagram-2", "overview", [
            S("overview", "نمای کلی"),
            S("tracks", "مسیرهای شغلی"),
            S("pools", "استخر استعداد"),
            S("positions", "پست‌های کلیدی"),
            S("assess", "ارزیابی شایستگی"),
            S("plans", "برنامهٔ توسعه"),
            S("reviews", "کالیبراسیون"),
        ]),
        new("talent-ai", "تحلیل استعداد و هوش مصنوعی", "bi-stars", "ov", [
            S("ov", "نمای کلی"),
            S("pred", "ترک خدمت"),
            S("succ", "جانشین‌پروری"),
            S("path", "مسیر و مهارت"),
            S("rec", "توصیه‌ها"),
            S("sim", "سناریو و اجرا"),
        ]),
        new("analytics", "داشبورد تحلیلی منابع انسانی", "bi-bar-chart-line", "live", [
            S("live", "شاخص‌های زنده"),
            S("dash", "داشبوردها"),
            S("metrics", "شاخص‌ها"),
            S("snap", "عکس وضعیت"),
            S("target", "هدف‌ها"),
            S("alerts", "هشدارها"),
            S("fc", "پیش‌بینی نیرو"),
            S("ins", "بینش‌ها"),
        ]),
        new("dashboard-studio", "استودیوی داشبورد بصری", "bi-grid-1x2", "boards", [
            S("boards", "تخته‌ها"),
            S("cards", "کارت‌ها"),
            S("charts", "نمودارها"),
            S("series", "سری‌ها و نقطه‌ها"),
            S("themes", "تم‌ها"),
            S("filters", "فیلترها"),
            S("notes", "یادداشت‌ها"),
            S("publish", "انتشار"),
            S("renders", "لاگ رندر"),
        ]),
    ];

    static HrmNavigation()
    {
        for (var i = 0; i < Groups.Length; i++)
        {
            var g = Groups[i];
            Groups[i] = g with
            {
                Sections = g.Sections.Select(sec => sec with { Href = $"hrm/{g.Id}/{sec.Id}" }).ToArray()
            };
        }
    }

    /// <summary>آدرس کامل یک بخش: /hrm/{module}/{section}</summary>
    public static string Href(string module, string section) => $"hrm/{module}/{section}";
    public static string Href(Group g, Section s) => Href(g.Id, s.Id);

    public static Entry[] Visible(Func<string, bool> has, bool admin)
        => Items.Where(i => i.Allowed(has, admin)).ToArray();

    public static Group[] VisibleGroups(Func<string, bool> has, bool admin)
    {
        var allowed = Visible(has, admin).Select(i => i.Href).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Groups.Where(g => allowed.Contains("hrm/" + g.Id)).ToArray();
    }

    public static bool CanEnter(Func<string, bool> has, bool admin) => Visible(has, admin).Length > 0;

    public static string Path(string path) => (path ?? "").Split('?', '#')[0].Trim('/').ToLowerInvariant();

    private static bool At(string path, string root)
        => path == root || path.StartsWith(root + "/", StringComparison.Ordinal);

    public static bool IsWorkspace(string path)
    {
        path = Path(path);
        return At(path, "hrm");
    }

    public static Entry? Find(string path)
    {
        path = Path(path);
        return Items.Where(i => At(path, i.Href))
            .OrderByDescending(i => i.Href.Length).FirstOrDefault();
    }

    /// <summary>
    /// گروه و بخش فعال بر اساس مسیر جاری (مثلاً hrm/payroll/slips).
    /// در ریشهٔ ماژول (بدون بخش) بخش پیش‌فرض همان ماژول برگردانده می‌شود تا زیرمنو آن را فعال نشان دهد.
    /// </summary>
    public static (Group? Group, Section? Section) Locate(string path)
    {
        path = Path(path);
        foreach (var g in Groups)
        {
            if (!At(path, "hrm/" + g.Id)) continue;
            var rest = path.Length > ("hrm/" + g.Id).Length
                ? path[("hrm/" + g.Id).Length..].Trim('/')
                : "";
            if (rest.Length == 0) return (g, g.Default);
            return (g, g.Find(rest));
        }
        return (null, null);
    }

    /// <summary>
    /// کلید بخش معتبر را از پارامتر مسیر یا پرس‌وجوی قدیمی <c>?section=</c> برمی‌گرداند
    /// (بدون حساسیت به حروف بزرگ/کوچک). خروجی null یعنی «بخشی درخواست نشده» یا «کلید نامعتبر است»؛
    /// تصمیم fallback (بخش پیش‌فرض یا بازگشت به ریشهٔ ماژول) با صفحه است.
    /// </summary>
    public static string? ResolveSection(string? routeSection, string? relativeUri, IEnumerable<string> validKeys)
    {
        var key = routeSection;
        if (string.IsNullOrWhiteSpace(key)) key = QueryValue(relativeUri, "section");
        if (string.IsNullOrWhiteSpace(key)) return null;
        key = key.Trim();
        return validKeys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>مقدار یک پارامتر از پرس‌وجوی آدرس نسبی (نام پارامتر بدون حساسیت به حروف بزرگ/کوچک).</summary>
    public static string? QueryValue(string? relativeUri, string name)
    {
        if (string.IsNullOrEmpty(relativeUri)) return null;
        var qi = relativeUri.IndexOf('?');
        if (qi < 0) return null;
        foreach (var part in relativeUri[(qi + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2 && kv[0].Equals(name, StringComparison.OrdinalIgnoreCase))
                return Uri.UnescapeDataString(kv[1]);
        }
        return null;
    }

    public static bool IsSectionActive(string path, string module, string section)
    {
        var (g, s) = Locate(path);
        return g != null && s != null
               && string.Equals(g.Id, module, StringComparison.OrdinalIgnoreCase)
               && string.Equals(s.Id, section, StringComparison.OrdinalIgnoreCase);
    }

    public static string Title(string path) => Find(path)?.Title ?? "منابع انسانی پیشرفته (HRM)";
}
