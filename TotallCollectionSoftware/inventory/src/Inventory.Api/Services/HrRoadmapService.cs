using Inventory.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services;

/// <summary>کار انجام‌شده در نقشهٔ راه (فازهای تکمیل‌شده).</summary>
public sealed record HrRoadmapDone(int Phase, string Title, int Tables, string Prefix, string Page, string Api, string Metric);

/// <summary>کار باقی‌مانده — در UI خاکستری و غیرفعال نمایش داده می‌شود.</summary>
public sealed record HrRoadmapPending(int Phase, string Title, string Prefix, string Note, string Reason);

/// <summary>جمع‌بندی نقشهٔ راه.</summary>
public sealed record HrRoadmapTotals(int Phases, int Tables, int Pages, int Engines, int Apis, int Remaining, int ProgressPercent);

/// <summary>پاسخ کامل نقشهٔ راه.</summary>
public sealed record HrRoadmap(List<HrRoadmapDone> Done, List<HrRoadmapPending> Pending, HrRoadmapTotals Totals);

/// <summary>
/// نقشهٔ راه ماژول منابع انسانی — یک منبع واحد برای همهٔ صفحه‌ها.
/// فازهای انجام‌شده از روی دادهٔ واقعیِ دیتابیس شمارش می‌شوند؛ فازهای باقی‌مانده
/// ثابت‌اند و در رابط کاربری با حالت خاکستری/غیرفعال نمایش داده می‌شوند.
/// </summary>
public static class HrRoadmapService
{
    public const int TotalPhases = 16;

    public static async Task<HrRoadmap> BuildAsync(AppDbContext db, CancellationToken ct = default)
    {
        var persons = await db.HrmEmpPersons.CountAsync(ct);
        var orgUnits = await db.HrmBaseOrgUnits.CountAsync(ct);
        var monthlies = await db.HrmAttMonthlies.CountAsync(ct);
        var payslips = await db.HrmPayPayslips.CountAsync(ct);
        var evaluations = await db.HrmPrfEvaluations.CountAsync(ct);
        var courses = await db.HrmLmsCourses.CountAsync(ct);
        var enrollments = await db.HrmLmsEnrollments.CountAsync(ct);
        var welItems = await db.HrmWelItems.CountAsync(ct);
        var welRequests = await db.HrmWelRequests.CountAsync(ct);
        var welPaid = await db.HrmWelPayments.CountAsync(ct);
        var ircCases = await db.HrmIrcCases.CountAsync(ct);
        var ircWarnings = await db.HrmIrcWarnings.CountAsync(ct);
        var ircPenalties = await db.HrmIrcPenalties.CountAsync(ct);
        var rptReports = await db.HrmRptDefinitions.CountAsync(ct);
        var rptKpis = await db.HrmRptKpis.CountAsync(ct);
        var rptAlerts = await db.HrmRptAlerts.CountAsync(x => x.IsActive, ct);
        var sspAccounts = await db.HrmSspAccounts.CountAsync(ct);
        var sspRequests = await db.HrmSspRequests.CountAsync(ct);
        var sspUnread = await db.HrmSspNotifications.CountAsync(x => !x.IsRead, ct);
        var migBatches = await db.HrmMigBatches.CountAsync(ct);
        var migRows = await db.HrmMigRecords.CountAsync(ct);
        var migLinks = await db.HrmMigLinks.CountAsync(ct);
        var aitModels = await db.HrmAitModels.CountAsync(x => x.Status == "فعال", ct);
        var aitPredictions = await db.HrmAitPredictions.CountAsync(ct);
        var aitRecs = await db.HrmAitRecommendations.CountAsync(ct);
        var recReqs = await db.HrmRecRequisitions.CountAsync(ct);
        var recVacancies = await db.HrmRecVacancies.CountAsync(ct);
        var recCandidates = await db.HrmRecCandidates.CountAsync(ct);
        var recApplications = await db.HrmRecApplications.CountAsync(ct);
        var recHires = await db.HrmRecHires.CountAsync(ct);
        var sucTracks = await db.HrmSucTracks.CountAsync(ct);
        var sucMembers = await db.HrmSucMembers.CountAsync(ct);
        var sucPositions = await db.HrmSucKeyPositions.CountAsync(x => x.Status == "فعال", ct);
        var sucSuccessors = await db.HrmSucSuccessors.CountAsync(x => x.Status == "فعال", ct);
        var sucPlans = await db.HrmSucDevPlans.CountAsync(ct);
        var anlDashboards = await db.HrmAnlDashboards.CountAsync(x => x.Status == "فعال", ct);
        var anlMetrics = await db.HrmAnlMetrics.CountAsync(x => x.IsActive, ct);
        var anlSnapshots = await db.HrmAnlSnapshots.CountAsync(ct);
        var anlAlerts = await db.HrmAnlAlerts.CountAsync(x => x.Status == "باز", ct);
        var anlInsights = await db.HrmAnlInsights.CountAsync(x => x.Status == "منتشرشده", ct);
        var dbvThemes = await db.HrmDbvThemes.CountAsync(ct);
        var dbvBoards = await db.HrmDbvBoards.CountAsync(x => x.Status == "فعال", ct);
        var dbvCards = await db.HrmDbvCards.CountAsync(ct);
        var dbvCharts = await db.HrmDbvCharts.CountAsync(ct);
        var dbvSeries = await db.HrmDbvSeries.CountAsync(ct);
        var dbvPublished = await db.HrmDbvPublishes.CountAsync(x => x.Status == "منتشرشده", ct);

        var done = new List<HrRoadmapDone>
        {
            new(1, "پایه و سازمان", 10, "Hrm_BAS_*", "/hr-main/base", "api/HrBase",
                $"{orgUnits} واحد سازمانی · شرکت، شعبه، پست، رتبه، تقویم"),
            new(2, "پرسنل و پرونده", 10, "Hrm_EMP_*", "/hr-main/personnel", "api/HrPersonnel",
                $"{persons} پروندهٔ پرسنلی · هویت، اشتغال، تحصیلات، بانک"),
            new(3, "حضور و کارکرد", 10, "Hrm_ATT_*", "/hr-main/attendance", "api/HrAttendance",
                $"{monthlies} کارکرد ماهانه · شیفت، تردد، مرخصی"),
            new(4, "حقوق و دستمزد", 10, "Hrm_PAY_*", "/hr-main/payroll", "api/HrPayroll",
                $"{payslips} فیش حقوقی · اجزا، وام، تعدیلات، مالیات"),
            new(5, "ارزیابی عملکرد و شایستگی", 10, "Hrm_PRF_*", "/hr-main/performance", "api/HrPerformance",
                $"{evaluations} ارزیابی · ۹ جعبه، رتبه، کارانه"),
            new(6, "آموزش و توسعه", 10, "Hrm_LMS_*", "/hr-main/training", "api/HrTraining",
                $"{courses} دوره · {enrollments} ثبت‌نام"),
            new(7, "رفاه، خدمات و امکانات", 10, "Hrm_WEL_*", "/hr-main/welfare", "api/HrWelfare",
                $"{welItems} قلم رفاهی · {welRequests} درخواست · {welPaid} پرداخت"),
            new(8, "روابط کار و انضباط", 10, "Hrm_IRC_*", "/hr-main/labor", "api/HrLabor",
                $"{ircCases} پرونده · {ircWarnings} اخطار · {ircPenalties} جریمه"),
            new(9, "گزارش‌ها و داشبورد مدیریتی", 10, "Hrm_RPT_*", "/hr-main/reports", "api/HrReport",
                $"{rptKpis} شاخص · {rptReports} گزارش · {rptAlerts} هشدار فعال"),
            new(10, "خودخدمتی کارکنان", 10, "Hrm_SSP_*", "/hr-main/self-service", "api/HrSelfService",
                $"{sspAccounts} حساب · {sspRequests} درخواست · {sspUnread} اعلان نخوانده"),
            new(11, "مهاجرت داده و یکپارچه‌سازی", 10, "Hrm_MIG_*", "/hr-main/migration", "api/HrMigration",
                $"{migBatches} دسته · {migRows} رکورد · {migLinks} پیوند کلید"),
            new(12, "تحلیل استعداد و هوش مصنوعی", 10, "Hrm_AIT_*", "/hr-main/talent-ai", "api/HrTalentAi",
                $"{aitModels} مدل فعال · {aitPredictions} پیش‌بینی · {aitRecs} توصیه"),
            new(13, "کارگزینی و جذب استعداد", 10, "Hrm_REC_*", "/hr-main/recruitment", "api/HrRecruitment",
                $"{recReqs} درخواست نیرو · {recVacancies} آگهی · {recApplications} درخواست شغلی · {recHires} استخدام"),
            new(14, "توسعه و جانشین‌پروری", 10, "Hrm_SUC_*", "/hr-main/succession", "api/HrSuccession",
                $"{sucTracks} مسیر شغلی · {sucMembers} عضو استخر · {sucPositions} پست کلیدی · {sucSuccessors} جانشین فعال · {sucPlans} برنامهٔ توسعه"),
            new(15, "داشبورد تحلیلی منابع انسانی", 10, "Hrm_ANL_*", "/hr-main/analytics", "api/HrAnalytics",
                $"{anlDashboards} داشبورد فعال · {anlMetrics} شاخص · {anlSnapshots} عکس وضعیت · {anlAlerts} هشدار باز · {anlInsights} بینش منتشرشده"),
            new(16, "استودیوی داشبورد بصری", 10, "Hrm_DBV_*", "/hr-main/dashboard-studio", "api/HrDashboardVisual",
                $"{dbvBoards} تختهٔ فعال · {dbvCards} کارت · {dbvCharts} نمودار · {dbvSeries} سری · {dbvPublished} نسخهٔ منتشرشده"),
        };

        // همهٔ ۱۶ فاز ساخته و سیم‌کشی شده‌اند؛ فهرست باقی‌مانده خالی است.
        var pending = new List<HrRoadmapPending>();

        var phases = done.Count;
        var totals = new HrRoadmapTotals(
            Phases: phases,
            Tables: phases * 10,
            Pages: phases,
            Engines: Math.Min(phases, 14),
            Apis: phases,
            Remaining: pending.Count,
            ProgressPercent: (int)Math.Round(phases * 100m / TotalPhases, MidpointRounding.AwayFromZero));

        return new HrRoadmap(done, pending, totals);
    }
}
