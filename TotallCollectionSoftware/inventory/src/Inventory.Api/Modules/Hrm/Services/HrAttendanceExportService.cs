using System.Text;
using ClosedXML.Excel;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// خروجی‌های چندگانهٔ «کارکرد ماهانه» (فاز ۳) — همان داده‌ای که در جدول کارکرد دیده می‌شود،
/// اما در پنج قالب کاربردی و مطابق رویهٔ واقعی کارگزینی/حقوق:
/// <list type="bullet">
/// <item><b>کارکرد کامل</b> — همهٔ ستون‌ها برای بایگانی و بازبینی.</item>
/// <item><b>کارکرد حقوق</b> — فقط ستون‌های مؤثر بر پرداخت (قابل الصاق به فاز ۴).</item>
/// <item><b>کارانهٔ ارزیابی</b> — ورودی محاسبهٔ کارانه بر پایهٔ کارکرد.</item>
/// <item><b>خلاصهٔ مدیریتی</b> — تجمیع در سطح سازمان/واحد برای مدیریت.</item>
/// <item><b>فایل بانک</b> — لیست پرداخت (کد پرسنلی، نام، مبلغ) برای ارسال به بانک.</item>
/// </list>
/// همهٔ خروجی‌ها راست‌به‌چپ، فارسی و با `ClosedXML` ساخته می‌شوند.
/// </summary>
public static class HrAttendanceExportService
{
    /// <summary>یک قالب خروجی قابل انتخاب در UI.</summary>
    public sealed record Format(string Code, string Title, string Description);

    /// <summary>فهرست قالب‌های خروجی کارکرد — مرجع واحد برای کلاینت و سرور.</summary>
    public static readonly Format[] Formats =
    [
        new("full",      "کارکرد کامل (بایگانی)",   "همهٔ ستون‌های کارکرد: روزها، تأخیر، اضافه‌کار و کارکرد قابل پرداخت"),
        new("payroll",   "کارکرد حقوق (فاز ۴)",     "فقط ستون‌های مؤثر بر پرداخت؛ مناسب الصاق به حقوق و دستمزد"),
        new("bonus",     "کارانهٔ ارزیابی",          "کارکرد قابل پرداخت، اضافه‌کار و غیبت برای محاسبهٔ کارانه"),
        new("summary",   "خلاصهٔ مدیریتی واحدها",    "تجمیع کارکرد در سطح واحد سازمانی برای گزارش مدیریت"),
        new("bank",      "فایل بانک (پرداخت)",      "کد پرسنلی، نام و مبلغ قابل پرداخت برای ارسال به بانک"),
    ];

    /// <summary>ردیف کارکرد ماهانه — مدل مشترک بین API و تولید خروجی.</summary>
    public sealed record Row(
        int PersonId, string? PersonnelCode, string FirstName, string LastName, string? UnitName,
        int WorkDays, int PresentDays, int AbsentDays, int LeaveDays, int MissionDays,
        int LateMinutes, int EarlyLeaveMinutes, int OvertimeMinutes, double PayableHours,
        string? Status, decimal? BaseSalary);

    /// <summary>
    /// ساخت خروجی. خروجی اکسل (.xlsx) یا CSV بر اساس پسوند درخواستی.
    /// </summary>
    /// <param name="format">کد قالب از <see cref="Formats"/></param>
    /// <param name="rows">ردیف‌های کارکرد</param>
    /// <param name="year">سال شمسی</param>
    /// <param name="month">ماه شمسی</param>
    /// <param name="asCsv">اگر true باشد CSV تولید شود، وگرنه xlsx</param>
    public static byte[] Build(string format, IReadOnlyList<Row> rows, short year, byte month, bool asCsv)
    {
        var report = BuildResult(format, rows, year, month);
        return asCsv
            ? HrReportEnterpriseEngine.BuildCsvBytes(report)
            : HrReportEnterpriseEngine.BuildExcelBytes(report);
    }

    /// <summary>نام فایل پیشنهادی خروجی.</summary>
    public static string FileName(string format, short year, byte month, bool asCsv)
    {
        var title = Formats.FirstOrDefault(f => f.Code == format)?.Title ?? "کارکرد کامل";
        // اگر عنوان خودش با «کارکرد» شروع شود، پیشوند تکرار نمی‌شود
        var prefix = title.StartsWith("کارکرد", StringComparison.Ordinal) ? "" : "کارکرد-";
        var safe = title.Replace(" ", "-").Replace("(", "").Replace(")", "")
                        .Replace("\u0654", "").Replace("/", "-").Replace("—", "-")
                        .Replace("--", "-").Trim('-');
        return $"{prefix}{safe}-{year}-{month:00}.{(asCsv ? "csv" : "xlsx")}";
    }

    private static readonly string[] PersianMonths =
        ["فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور",
         "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند"];

    private static string MonthName(byte month)
        => PersianMonths[Math.Clamp((int)month, 1, 12) - 1];

    // ---------------------------------------------------------------- ساخت ساختار گزارش

    private static HrReportEnterpriseEngine.DynamicReportResult BuildResult(
        string format, IReadOnlyList<Row> rows, short year, byte month)
    {
        var (title, columns, pick) = Schema(format);
        var monthName = MonthName(month);
        var generated = HrmPersianCalendar.Today();

        var data = new List<Dictionary<string, object?>>();
        var totals = new Dictionary<string, decimal>();

        if (format == "summary")
        {
            // تجمیع در سطح واحد سازمانی
            foreach (var g in rows.GroupBy(r => string.IsNullOrWhiteSpace(r.UnitName) ? "بدون واحد" : r.UnitName!)
                                  .OrderByDescending(g => g.Count()))
            {
                var list = g.ToList();
                data.Add(pick(null, list));
            }
        }
        else
        {
            var seq = 0;
            foreach (var r in rows.OrderBy(x => x.PersonnelCode))
            {
                var d = pick(r, null);
                if (d.ContainsKey("rowNo")) d["rowNo"] = ++seq;
                data.Add(d);
            }
        }

        // جمع ستون‌های عددی/مالی — به‌جز ستون‌های «میانگین» و «تعداد نفر» و «ردیف»
        // که جمع‌شان معنادار نیست و در ردیف جمع کل گمراه‌کننده می‌شد.
        foreach (var c in columns.Where(x => x.IsNumber || x.IsMoney))
        {
            if (c.Key.StartsWith("avg", StringComparison.Ordinal) ||
                c.Key is "rowNo" or "headCount") continue;
            decimal sum = 0;
            foreach (var d in data)
                if (d.TryGetValue(c.Key, out var v) && v != null && decimal.TryParse(v.ToString(), out var n))
                    sum += n;
            if (sum != 0) totals[c.Key] = Math.Round(sum, 1);
        }

        return new HrReportEnterpriseEngine.DynamicReportResult(
            Source: "Hrm_ATT_Monthly",
            Title: $"{title} — {monthName} {year}",
            Category: "حضور و غیاب",
            GeneratedAt: generated,
            FilterSummary: $"سال {year} · ماه {monthName} · {rows.Count} نفر",
            Columns: columns,
            Rows: data,
            Totals: totals);
    }

    private static readonly HrReportEnterpriseEngine.DynamicReportColumn CCode =
        new("personnelCode", "کد پرسنلی");
    private static readonly HrReportEnterpriseEngine.DynamicReportColumn CName =
        new("fullName", "نام و نام خانوادگی");
    private static readonly HrReportEnterpriseEngine.DynamicReportColumn CUnit =
        new("unitName", "واحد سازمانی");

    /// <summary>تعریف ستون‌ها و شیوهٔ ساخت هر ردیف برای هر قالب.</summary>
    private static (string Title,
        List<HrReportEnterpriseEngine.DynamicReportColumn> Columns,
        Func<Row?, List<Row>?, Dictionary<string, object?>> Pick) Schema(string format) => format switch
    {
        // ---------------------------------------------------------- کارکرد کامل
        "full" => ("کارکرد کامل",
            [
                CCode, CName, CUnit,
                new("workDays", "روز کاری", IsNumber: true),
                new("presentDays", "حاضر", IsNumber: true),
                new("absentDays", "غایب", IsNumber: true),
                new("leaveDays", "مرخصی", IsNumber: true),
                new("missionDays", "مأموریت", IsNumber: true),
                new("lateMinutes", "تأخیر (دقیقه)", IsNumber: true),
                new("earlyLeaveMinutes", "تعجیل (دقیقه)", IsNumber: true),
                new("overtimeHours", "اضافه‌کار (ساعت)", IsNumber: true),
                new("payableHours", "کارکرد قابل پرداخت (ساعت)", IsNumber: true),
                new("status", "وضعیت"),
            ],
            (r, _) => new()
            {
                ["personnelCode"] = r!.PersonnelCode,
                ["fullName"] = $"{r.FirstName} {r.LastName}",
                ["unitName"] = r.UnitName,
                ["workDays"] = r.WorkDays,
                ["presentDays"] = r.PresentDays,
                ["absentDays"] = r.AbsentDays,
                ["leaveDays"] = r.LeaveDays,
                ["missionDays"] = r.MissionDays,
                ["lateMinutes"] = r.LateMinutes,
                ["earlyLeaveMinutes"] = r.EarlyLeaveMinutes,
                ["overtimeHours"] = Math.Round(r.OvertimeMinutes / 60.0, 1),
                ["payableHours"] = r.PayableHours,
                ["status"] = r.Status,
            }),

        // ---------------------------------------------------------- کارکرد حقوق
        "payroll" => ("کارکرد حقوق",
            [
                CCode, CName, CUnit,
                new("workDays", "روز کاری", IsNumber: true),
                new("presentDays", "روز پرداخت‌شده", IsNumber: true),
                new("absentDays", "روز کسرشده", IsNumber: true),
                new("overtimeHours", "اضافه‌کار (ساعت)", IsNumber: true),
                new("payableHours", "ساعت قابل پرداخت", IsNumber: true),
                new("baseSalary", "حقوق پایه (ریال)", IsMoney: true),
            ],
            (r, _) => new()
            {
                ["personnelCode"] = r!.PersonnelCode,
                ["fullName"] = $"{r.FirstName} {r.LastName}",
                ["unitName"] = r.UnitName,
                ["workDays"] = r.WorkDays,
                ["presentDays"] = r.PresentDays,
                ["absentDays"] = r.AbsentDays,
                ["overtimeHours"] = Math.Round(r.OvertimeMinutes / 60.0, 1),
                ["payableHours"] = r.PayableHours,
                ["baseSalary"] = r.BaseSalary,
            }),

        // ---------------------------------------------------------- کارانه
        "bonus" => ("کارانهٔ ارزیابی",
            [
                CCode, CName, CUnit,
                new("payableHours", "کارکرد قابل پرداخت (ساعت)", IsNumber: true),
                new("overtimeHours", "اضافه‌کار (ساعت)", IsNumber: true),
                new("absentDays", "غیبت (روز)", IsNumber: true),
                new("lateMinutes", "تأخیر (دقیقه)", IsNumber: true),
                new("baseSalary", "مبنای محاسبه (ریال)", IsMoney: true),
            ],
            (r, _) => new()
            {
                ["personnelCode"] = r!.PersonnelCode,
                ["fullName"] = $"{r.FirstName} {r.LastName}",
                ["unitName"] = r.UnitName,
                ["payableHours"] = r.PayableHours,
                ["overtimeHours"] = Math.Round(r.OvertimeMinutes / 60.0, 1),
                ["absentDays"] = r.AbsentDays,
                ["lateMinutes"] = r.LateMinutes,
                ["baseSalary"] = r.BaseSalary,
            }),

        // ---------------------------------------------------------- خلاصهٔ مدیریتی
        "summary" => ("خلاصهٔ مدیریتی کارکرد",
            [
                new("unitName", "واحد سازمانی"),
                new("headCount", "تعداد نفر", IsNumber: true),
                new("avgWorkDays", "میانگین روز کاری", IsNumber: true),
                new("avgPresent", "میانگین حضور", IsNumber: true),
                new("totalAbsent", "جمع غیبت (روز)", IsNumber: true),
                new("totalLeave", "جمع مرخصی (روز)", IsNumber: true),
                new("totalOvertime", "جمع اضافه‌کار (ساعت)", IsNumber: true),
                new("totalLate", "جمع تأخیر (دقیقه)", IsNumber: true),
                new("avgPayable", "میانگین کارکرد (ساعت)", IsNumber: true),
            ],
            (_, list) =>
            {
                var l = list!;
                return new()
                {
                    ["unitName"] = string.IsNullOrWhiteSpace(l[0].UnitName) ? "بدون واحد" : l[0].UnitName,
                    ["headCount"] = l.Count,
                    ["avgWorkDays"] = Math.Round(l.Average(x => (double)x.WorkDays), 1),
                    ["avgPresent"] = Math.Round(l.Average(x => (double)x.PresentDays), 1),
                    ["totalAbsent"] = l.Sum(x => x.AbsentDays),
                    ["totalLeave"] = l.Sum(x => x.LeaveDays),
                    ["totalOvertime"] = Math.Round(l.Sum(x => x.OvertimeMinutes) / 60.0, 1),
                    ["totalLate"] = l.Sum(x => x.LateMinutes),
                    ["avgPayable"] = Math.Round(l.Average(x => x.PayableHours), 1),
                };
            }),

        // ---------------------------------------------------------- فایل بانک
        "bank" => ("فایل بانک — لیست پرداخت",
            [
                new("rowNo", "ردیف", IsNumber: true),
                CCode, CName,
                new("amount", "مبلغ قابل پرداخت (ریال)", IsMoney: true),
                new("note", "شرح"),
            ],
            (r, _) => new()
            {
                ["rowNo"] = null,
                ["personnelCode"] = r!.PersonnelCode,
                ["fullName"] = $"{r.FirstName} {r.LastName}",
                // مبلغ تقریبی: کارکرد قابل پرداخت × نرخ ساعتی حقوق پایه ÷ ۲۲۰ ساعت استاندارد ماه
                ["amount"] = r.BaseSalary is > 0
                    ? Math.Round(r.BaseSalary.Value / 220m * (decimal)r.PayableHours, 0)
                    : 0m,
                ["note"] = $"کارکرد {r.PayableHours} ساعت",
            }),

        _ => ("کارکرد کامل",
            [CCode, CName, CUnit, new("payableHours", "کارکرد قابل پرداخت (ساعت)", IsNumber: true)],
            (r, _) => new()
            {
                ["personnelCode"] = r!.PersonnelCode,
                ["fullName"] = $"{r.FirstName} {r.LastName}",
                ["unitName"] = r.UnitName,
                ["payableHours"] = r.PayableHours,
            }),
    };
}
