namespace Inventory.Client.Services;

/// <summary>
/// فهرست مسیرها و منوی کاملاً مستقل ماژول «منابع انسانی پیشرفته (HRM)» — ۱۶ فاز، ۱۶۰ جدول Hrm_*.
/// به‌طور کامل از «منابع انسانی اصلی» (HrNavigation)، «فروغ آریا» (ForoughAryaHrNavigation) و
/// «بن‌سازه» (BonHrNav) تفکیک شده است.
/// </summary>
public static class HrmNavigation
{
    public record Entry(string Href, string Title, string Icon, int Phase, string TablePrefix, params string[] Permissions)
    {
        public bool Allowed(Func<string, bool> has, bool admin) => admin || Permissions.Any(has);
    }

    private static Entry E(string href, string title, string icon, int phase, string prefix, string sectionPerm)
        => new(href, title, icon, phase, prefix, "Hrm.Access", "Hrm.Read", "Hrm.Manage", $"Hrm.{sectionPerm}");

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

    public static Entry[] Visible(Func<string, bool> has, bool admin)
        => Items.Where(i => i.Allowed(has, admin)).ToArray();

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

    public static string Title(string path) => Find(path)?.Title ?? "منابع انسانی پیشرفته (HRM)";
}
