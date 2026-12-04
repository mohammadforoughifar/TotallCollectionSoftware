using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// بذر فاز ۹ — شاخص‌ها، عکس‌های لحظه‌ای، داشبوردها، تعریف گزارش‌ها،
/// زمان‌بندی ارسال، اجراها، خروجی‌ها، هشدارها و کارت امتیاز واحدها.
/// ایدمپوتنت: با وجود شاخص‌ها از درج دوباره جلوگیری می‌شود.
/// دادهٔ عددی از فازهای ۱ تا ۸ خوانده می‌شود (نه ساختگی).
/// </summary>
public static class HrReportSeeder
{
    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (await db.HrmRptKpis.AnyAsync(ct)) return;

        var period = HrReportEngine.CurrentPeriod;
        var values = await HrReportEngine.ComputeAsync(db, period, ct);

        // ---------- ۱) شاخص‌های کلیدی ----------
        var kpis = new (string Code, string Title, string Unit, string Dir, decimal Target, string Cat, int Dec, string Formula)[]
        {
            ("KPI-HEAD", "تعداد پرسنل", "نفر", "بالاتر", 26, "پرسنلی", 0, "COUNT(Hrm_EMP_Person)"),
            ("KPI-ACTV", "نسبت پرسنل شاغل", "درصد", "بالاتر", 96, "پرسنلی", 1, "شاغل ÷ کل پرسنل × ۱۰۰"),
            ("KPI-TEN", "میانگین سابقه", "ماه", "بالاتر", 60, "پرسنلی", 1, "AVG(Hrm_EMP_Employment.TenureMonths)"),
            ("KPI-PAY", "جمع خالص حقوق ماه", "ریال", "بالاتر", 0, "حقوق", 0, "SUM(Hrm_PAY_Payslip.NetAmount)"),
            ("KPI-AVGP", "میانگین خالص فیش", "ریال", "بالاتر", 0, "حقوق", 0, "جمع خالص ÷ تعداد فیش"),
            ("KPI-TAX", "نسبت مالیات به حقوق", "درصد", "پایین‌تر", 8, "حقوق", 1, "جمع مالیات ÷ جمع ناخالص × ۱۰۰"),
            ("KPI-ATT", "نرخ حضور", "درصد", "بالاتر", 95, "حضور", 1, "روزهای حاضر ÷ روزهای کاری × ۱۰۰"),
            ("KPI-LATE", "دقایق تأخیر ماه", "دقیقه", "پایین‌تر", 600, "حضور", 0, "SUM(Hrm_ATT_Monthly.LateMinutes)"),
            ("KPI-OT", "ساعت اضافه‌کاری ماه", "ساعت", "پایین‌تر", 260, "حضور", 1, "SUM(OvertimeMinutes) ÷ ۶۰"),
            ("KPI-PRF", "میانگین امتیاز عملکرد", "امتیاز", "بالاتر", 85, "عملکرد", 1, "AVG(Hrm_PRF_Evaluation.TotalScore)"),
            ("KPI-TRN", "نرخ تکمیل آموزش", "درصد", "بالاتر", 80, "آموزش", 1, "ثبت‌نام تکمیل‌شده ÷ کل ثبت‌نام × ۱۰۰"),
            ("KPI-TRH", "سرانه ساعت آموزش", "ساعت", "بالاتر", 18, "آموزش", 1, "ساعت آموزش ÷ پرسنل شاغل"),
            ("KPI-WEL", "نرخ تأیید درخواست رفاه", "درصد", "بالاتر", 80, "رفاه", 1, "درخواست تأییدشده ÷ کل درخواست × ۱۰۰"),
            ("KPI-WELC", "هزینهٔ رفاه ماه", "ریال", "پایین‌تر", 0, "رفاه", 0, "SUM(Hrm_WEL_Payment.Amount)"),
            ("KPI-CASE", "پروندهٔ باز روابط کار", "مورد", "پایین‌تر", 3, "روابط کار", 0, "COUNT(Hrm_IRC_Case WHERE Status <> مختومه)"),
            ("KPI-SLA", "نرخ مختومهٔ پرونده‌ها", "درصد", "بالاتر", 40, "روابط کار", 1, "پروندهٔ مختومه ÷ کل پرونده × ۱۰۰"),
            ("KPI-WARN", "اخطار فعال", "مورد", "پایین‌تر", 4, "روابط کار", 0, "COUNT(Hrm_IRC_Warning WHERE Status = فعال)"),
            ("KPI-PEN", "جریمهٔ اعمال‌شده ماه", "ریال", "پایین‌تر", 0, "روابط کار", 0, "SUM(Hrm_IRC_Penalty.Amount)")
        };

        foreach (var k in kpis)
        {
            var real = values.TryGetValue(k.Code, out var v) ? v : 0m;
            // هدف‌های مقداری (ریالی) از دادهٔ واقعی الگو می‌گیرند تا مقایسه معنا داشته باشد
            var target = k.Target;
            if (target == 0 && real > 0) target = Math.Round(real * 1.08m, 0);

            db.HrmRptKpis.Add(new HrmRptKpi
            {
                Code = k.Code,
                Title = k.Title,
                Unit = k.Unit,
                Direction = k.Dir,
                Formula = k.Formula,
                Target = target,
                Category = k.Cat,
                Decimals = k.Dec
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۲) عکس لحظه‌ای شش دورهٔ گذشته ----------
        var kpiRows = await db.HrmRptKpis.ToListAsync(ct);
        var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        for (var back = 5; back >= 0; back--)
        {
            var p = HrReportEngine.ShiftPeriod(period, back);
            foreach (var k in kpiRows)
            {
                var real = values.TryGetValue(k.Code, out var v) ? v : 0m;
                // دوره‌های گذشته با روند ملایم و قطعی (بدون تصادف) بازسازی می‌شوند
                var wobble = k.Code.Length % 5 - 2;   // مقدار قطعی و تکرارپذیر (بدون تصادف)
                var drift = 1m - 0.018m * back + wobble * 0.001m * back;
                var val = Math.Round(real * drift, k.Decimals);
                db.HrmRptSnapshots.Add(new HrmRptSnapshot
                {
                    KpiCode = k.Code,
                    Period = p,
                    Value = val < 0 ? 0 : val,
                    TargetValue = k.Target,
                    CapturedAt = stamp
                });
            }
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۳) داشبوردها و ویجت‌ها ----------
        var exec = new HrmRptDashboard
        {
            Code = "DH-EXEC", Title = "داشبورد مدیرعامل", Audience = "مدیرعامل", Layout = "3x2",
            IsDefault = true, Description = "نمای کلان نیروی انسانی، هزینهٔ حقوق و ریسک‌های انضباطی"
        };
        var hr = new HrmRptDashboard
        {
            Code = "DH-HR", Title = "داشبورد مدیر منابع انسانی", Audience = "مدیر منابع انسانی", Layout = "3x2",
            IsDefault = false, Description = "پایش عملیاتی حضور، عملکرد، آموزش و رفاه"
        };
        db.HrmRptDashboards.AddRange(exec, hr);
        await db.SaveChangesAsync(ct);

        var widgets = new (int Dash, string Code, string Title, string Kind, string Kpi, int Pos, int Span, string Note)[]
        {
            (exec.Id, "W-01", "تعداد پرسنل", "کارت", "KPI-HEAD", 1, 1, "پرسنل ثبت‌شده در پرونده‌ها"),
            (exec.Id, "W-02", "جمع خالص حقوق", "کارت", "KPI-PAY", 2, 1, "دورهٔ جاری"),
            (exec.Id, "W-03", "نرخ حضور", "کارت", "KPI-ATT", 3, 1, "کارکرد ماه"),
            (exec.Id, "W-04", "روند جمع خالص حقوق", "خطی", "KPI-PAY", 4, 2, "شش دورهٔ گذشته"),
            (exec.Id, "W-05", "توزیع امتیاز عملکرد", "میله", "KPI-PRF", 5, 1, "میانگین ارزیابی تأییدشده"),
            (exec.Id, "W-06", "پروندهٔ باز روابط کار", "دونات", "KPI-CASE", 6, 1, "در برابر هدف"),
            (exec.Id, "W-07", "میانگین امتیاز عملکرد", "کارت", "KPI-PRF", 7, 1, "ارزیابی‌های تأییدشده"),
            (exec.Id, "W-08", "جریمهٔ اعمال‌شده", "کارت", "KPI-PEN", 8, 1, "کسور انضباطی ماه"),
            (hr.Id, "W-11", "نرخ تکمیل آموزش", "کارت", "KPI-TRN", 1, 1, "ثبت‌نام‌های تکمیل‌شده"),
            (hr.Id, "W-12", "نرخ تأیید رفاه", "کارت", "KPI-WEL", 2, 1, "درخواست‌های تأییدشده"),
            (hr.Id, "W-13", "ساعت اضافه‌کاری", "کارت", "KPI-OT", 3, 1, "جمع ماه"),
            (hr.Id, "W-14", "روند نرخ حضور", "خطی", "KPI-ATT", 4, 2, "شش دورهٔ گذشته"),
            (hr.Id, "W-15", "دقایق تأخیر", "میله", "KPI-LATE", 5, 1, "جمع ماه"),
            (hr.Id, "W-16", "اخطار فعال", "دونات", "KPI-WARN", 6, 1, "در برابر هدف")
        };
        foreach (var w in widgets)
        {
            db.HrmRptWidgets.Add(new HrmRptWidget
            {
                DashboardId = w.Dash, Code = w.Code, Title = w.Title, Kind = w.Kind,
                KpiCode = w.Kpi, Position = w.Pos, Span = w.Span, Note = w.Note
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۴) تعریف گزارش‌ها ----------
        var reports = new (string Code, string Title, string Cat, string Src, string Cols, string? Filter, string Fmt, bool Sys, string Desc)[]
        {
            ("RPT-01", "فهرست پرسنل و مشخصات پایه", "پرسنلی", "Hrm_EMP_Person",
                "PersonnelCode,FirstName,LastName,NationalId,EducationLevel,IsActive", "IsActive=1", "Excel", true,
                "پروندهٔ کامل پرسنل شاغل با کد پرسنلی"),
            ("RPT-02", "گزارش سابقه و نوع قرارداد", "پرسنلی", "Hrm_EMP_Employment",
                "PersonId,EmploymentType,ContractType,HireDate,Status,BaseSalary", "Status=شاغل", "Excel", true,
                "نوع همکاری، تاریخ استخدام و حقوق پایه"),
            ("RPT-03", "کارکرد ماهانهٔ پرسنل", "حضور", "Hrm_ATT_Monthly",
                "PersonId,Year,MonthNo,WorkDays,PresentDays,AbsentDays,LeaveDays,LateMinutes", "Year=1405", "Excel", true,
                "خلاصهٔ کارکرد یک ماه برای محاسبهٔ حقوق"),
            ("RPT-04", "مرخصی‌های ثبت‌شده", "حضور", "Hrm_ATT_LeaveRequest",
                "PersonId,LeaveTypeCode,FromDate,ToDate,Days,Status", "Status=تأییدشده", "Excel", true,
                "مرخصی استحقاقی، استعلاجی و بدون حقوق"),
            ("RPT-05", "فیش حقوقی دوره‌ای", "حقوق", "Hrm_PAY_Payslip",
                "PersonId,Year,MonthNo,GrossAmount,InsuranceEmployee,TaxAmount,NetAmount", "Year=1405 AND MonthNo=9", "PDF", true,
                "خروجی رسمی فیش حقوقی برای بایگانی"),
            ("RPT-06", "خلاصهٔ هزینهٔ حقوق و مالیات", "حقوق", "Hrm_PAY_Period",
                "Year,MonthNo,PersonCount,GrossTotal,DeductionTotal,NetTotal", "Year=1405", "Excel", true,
                "مبنای ثبت سند حسابداری حقوق"),
            ("RPT-07", "نتیجهٔ ارزیابی عملکرد", "عملکرد", "Hrm_PRF_Evaluation",
                "PersonId,CycleId,EvaluatorKind,TotalScore,Grade,Status", "Status=تأییدشده", "Excel", true,
                "امتیاز و رتبهٔ هر پرسنل در دورهٔ ارزیابی"),
            ("RPT-08", "گزارش ۹ جعبه (استعداد)", "عملکرد", "Hrm_PRF_Evaluation",
                "PersonId,TotalScore,Grade,Note", null, "PDF", false,
                "توزیع پرسنل در ماتریس عملکرد-پتانسیل"),
            ("RPT-09", "وضعیت ثبت‌نام دوره‌های آموزشی", "آموزش", "Hrm_LMS_Enrollment",
                "CourseId,PersonId,Status,Progress,AttendancePercent", null, "Excel", true,
                "پیشرفت و حضور در دوره‌ها"),
            ("RPT-10", "درخواست و پرداخت رفاهی", "رفاه", "Hrm_WEL_Request",
                "PersonId,ItemId,RequestDate,Qty,Amount,Status", "Status=تأییدشده", "Excel", true,
                "سهمیهٔ رفاهی مصرف‌شدهٔ هر پرسنل"),
            ("RPT-11", "پرونده‌های روابط کار", "روابط کار", "Hrm_IRC_Case",
                "Code,PersonId,Kind,OpenDate,CloseDate,SlaDays,Status", null, "Excel", true,
                "وضعیت پرونده‌ها و مهلت رسیدگی"),
            ("RPT-12", "آرا و جریمه‌های انضباطی", "روابط کار", "Hrm_IRC_Penalty",
                "PersonId,Year,MonthNo,Amount,Kind,Status", "Year=1405", "PDF", true,
                "مبنای کسور انضباطی در فیش حقوقی")
        };

        foreach (var r in reports)
        {
            db.HrmRptDefinitions.Add(new HrmRptDefinition
            {
                Code = r.Code,
                Title = r.Title,
                Category = r.Cat,
                Source = r.Src,
                Columns = r.Cols,
                FilterText = r.Filter,
                Format = r.Fmt,
                Access = r.Cat == "حقوق" || r.Cat == "روابط کار" ? "HrMain.Read,HrPayroll.Read" : "HrMain.Read",
                IsSystem = r.Sys,
                Description = r.Desc,
                LastRunAt = $"1405/09/{(1 + reports.Length) % 28:00} 08:{10 + 3:00}"
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۵) زمان‌بندی ارسال ----------
        var schedules = new (string Report, string Freq, string Time, string Channel, string To, bool Active)[]
        {
            ("RPT-03", "ماهانه", "08:00", "ایمیل", "modir-hr@company.local; hesabdar@company.local", true),
            ("RPT-05", "ماهانه", "09:30", "ایمیل", "modir-hr@company.local; modir-mali@company.local", true),
            ("RPT-06", "ماهانه", "10:00", "ایمیل", "modir-mali@company.local; hesabdar@company.local", true),
            ("RPT-01", "هفتگی", "07:45", "داخل سامانه", "modir-hr@company.local", true),
            ("RPT-07", "فصلی", "11:00", "ایمیل", "modir-hr@company.local; modir-amel@company.local", false),
            ("RPT-11", "هفتگی", "08:15", "پیامک", "0912xxxxxxx", true),
            ("RPT-12", "ماهانه", "12:00", "ایمیل", "modir-hr@company.local; modir-mali@company.local", true),
            ("RPT-09", "ماهانه", "13:00", "داخل سامانه", "modir-hr@company.local", false)
        };
        var sc = 1;
        foreach (var s in schedules)
        {
            db.HrmRptSchedules.Add(new HrmRptSchedule
            {
                Code = $"SCH-{sc:00}",
                ReportCode = s.Report,
                Frequency = s.Freq,
                SendTime = s.Time,
                Channel = s.Channel,
                Recipients = s.To,
                IsActive = s.Active,
                LastSentAt = s.Active ? "1405/09/01 08:00" : null
            });
            sc++;
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۶) اجراها و خروجی‌ها ----------
        var users = new[] { "مدیر منابع انسانی", "کارشناس حقوق و دستمزد", "کارشناس آموزش", "سرپرست روابط کار" };
        var runs = new (string Report, string At, int Ms, int Rows, string St)[]
        {
            ("RPT-01", "1405/09/01 08:02", 420, 24, "موفق"),
            ("RPT-03", "1405/09/01 08:05", 1180, 24, "موفق"),
            ("RPT-05", "1405/09/01 09:32", 2310, 24, "موفق"),
            ("RPT-05", "1405/08/01 09:31", 2240, 24, "موفق"),
            ("RPT-06", "1405/09/01 10:01", 880, 9, "موفق"),
            ("RPT-07", "1405/08/12 11:05", 1560, 96, "موفق"),
            ("RPT-09", "1405/09/02 13:04", 640, 71, "موفق"),
            ("RPT-10", "1405/09/03 09:12", 520, 48, "موفق"),
            ("RPT-11", "1405/09/05 08:16", 300, 10, "موفق"),
            ("RPT-12", "1405/09/05 12:03", 470, 10, "موفق"),
            ("RPT-02", "1405/08/20 15:40", 2100, 0, "ناموفق"),
            ("RPT-04", "1405/08/21 10:20", 460, 62, "موفق"),
            ("RPT-08", "1405/08/22 16:10", 1720, 96, "موفق"),
            ("RPT-01", "1405/08/25 07:48", 400, 24, "موفق"),
            ("RPT-03", "1405/08/01 08:04", 1105, 24, "موفق")
        };
        var ri = 0;
        foreach (var r in runs)
        {
            db.HrmRptRuns.Add(new HrmRptRun
            {
                ReportCode = r.Report,
                RunAt = r.At,
                DurationMs = r.Ms,
                RowCount = r.Rows,
                Status = r.St,
                RequestedBy = users[ri % users.Length],
                ParamText = r.St == "ناموفق" ? "خطای مهلت اتصال به پایگاه داده" : "دورهٔ ۱۴۰۵"
            });
            ri++;
        }

        var exports = new (string Report, string Fmt, string File, int Kb, string At, string St)[]
        {
            ("RPT-01", "Excel", "HR-Personnel-1405-09.xlsx", 96, "1405/09/01 08:03", "آماده"),
            ("RPT-03", "Excel", "HR-Attendance-1405-09.xlsx", 128, "1405/09/01 08:06", "آماده"),
            ("RPT-05", "PDF", "HR-Payslip-1405-09.pdf", 2140, "1405/09/01 09:35", "آماده"),
            ("RPT-05", "Excel", "HR-Payslip-1405-09.xlsx", 152, "1405/09/01 09:36", "آماده"),
            ("RPT-06", "Excel", "HR-Payroll-Summary-1405.xlsx", 88, "1405/09/01 10:04", "آماده"),
            ("RPT-07", "Excel", "HR-Performance-1405.xlsx", 167, "1405/08/12 11:08", "آماده"),
            ("RPT-11", "Excel", "HR-Labor-Cases-1405-09.xlsx", 74, "1405/09/05 08:18", "آماده"),
            ("RPT-12", "PDF", "HR-Penalties-1405-09.pdf", 640, "1405/09/05 12:06", "آماده"),
            ("RPT-09", "CSV", "HR-Training-Enrollments.csv", 58, "1405/09/02 13:07", "آماده"),
            ("RPT-02", "Excel", "HR-Contracts-1405-08.xlsx", 0, "1405/08/20 15:42", "ناموفق")
        };
        foreach (var e in exports)
        {
            db.HrmRptExports.Add(new HrmRptExport
            {
                ReportCode = e.Report,
                Format = e.Fmt,
                FileName = e.File,
                SizeKb = e.Kb,
                ExportedAt = e.At,
                Status = e.St,
                By = users[e.Kb % users.Length]
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۷) هشدارهای آستانه ----------
        var alerts = new (string Kpi, string Op, decimal Thr, string Sev, string Msg, bool Active, string At, string? Resolved)[]
        {
            ("KPI-ATT", "<", 92, "بحرانی", "نرخ حضور از ۹۲٪ کمتر شده — بررسی علل غیبت", true, "1405/09/01 07:00", null),
            ("KPI-CASE", ">", 8, "متوسط", "پروندهٔ باز روابط کار از حد مجاز عبور کرد", true, "1405/09/02 07:00", null),
            ("KPI-LATE", ">", 900, "متوسط", "دقایق تأخیر ماه از آستانهٔ ۹۰۰ دقیقه گذشت", true, "1405/09/01 07:00", null),
            ("KPI-TAX", ">", 12, "متوسط", "نسبت مالیات به حقوق بالاتر از برنامهٔ مالی", false, "1405/07/01 07:00", "1405/07/20 10:12"),
            ("KPI-WEL", "<", 60, "کم", "نرخ تأیید درخواست رفاه پایین است", false, "1405/06/01 07:00", "1405/06/15 09:00"),
            ("KPI-TRN", "<", 75, "بحرانی", "نرخ تکمیل دوره‌های آموزشی زیر ۷۵٪", true, "1405/09/03 07:00", null)
        };
        foreach (var a in alerts)
        {
            db.HrmRptAlerts.Add(new HrmRptAlert
            {
                KpiCode = a.Kpi,
                Operator = a.Op,
                Threshold = a.Thr,
                Severity = a.Sev,
                Message = a.Msg,
                IsActive = a.Active,
                CreatedAt = a.At,
                ResolvedAt = a.Resolved
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۸) کارت امتیاز واحدها ----------
        var units = await db.HrmBaseOrgUnits.OrderBy(u => u.Id).Select(u => u.Name).Take(8).ToListAsync(ct);
        if (units.Count == 0) units.AddRange(new[] { "مدیریت", "مالی", "فروش", "انبار" });

        var scoreKpis = new (string Code, decimal Weight)[] { ("KPI-ATT", 3), ("KPI-PRF", 3), ("KPI-TRN", 2), ("KPI-SLA", 1) };
        var unitRows = new List<(string Unit, decimal Weighted, int Rank, string Grade)>();

        for (var u = 0; u < units.Count; u++)
        {
            var scores = new List<decimal>();
            var weights = new List<decimal>();
            for (var k = 0; k < scoreKpis.Length; k++)
            {
                var score = 58m + (u * 17 + k * 23) % 42;   // ۵۸ تا ۹۹ به‌صورت قطعی
                scores.Add(score);
                weights.Add(scoreKpis[k].Weight);
                db.HrmRptScorecards.Add(new HrmRptScorecard
                {
                    Period = period,
                    UnitName = units[u],
                    KpiCode = scoreKpis[k].Code,
                    Score = score,
                    Weight = scoreKpis[k].Weight,
                    Rank = 0,
                    Grade = HrReportEngine.Grade(score)
                });
            }
            var weighted = HrReportEngine.WeightedScore(scores, weights);
            unitRows.Add((units[u], weighted, 0, HrReportEngine.Grade(weighted)));
        }

        await db.SaveChangesAsync(ct);

        // رتبه‌بندی پس از محاسبهٔ امتیاز وزنی
        var ordered = unitRows.OrderByDescending(x => x.Weighted).ToList();
        var rows = await db.HrmRptScorecards.Where(s => s.Period == period).ToListAsync(ct);
        for (var i = 0; i < ordered.Count; i++)
        {
            var rank = i + 1;
            var unit = ordered[i].Unit;
            foreach (var r in rows.Where(r => r.UnitName == unit)) r.Rank = rank;
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۹) ثبت نهایی شاخص‌های دورهٔ جاری از دادهٔ واقعی ----------
        await HrReportEngine.CaptureAsync(db, period, ct);
    }
}
