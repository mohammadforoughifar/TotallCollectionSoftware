using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// فاز ۱۴ — بذر دادهٔ نمونهٔ توسعه و جانشین‌پروری (Hrm_SUC_*).
/// idempotent: اگر مسیر شغلی وجود داشته باشد، هیچ کاری انجام نمی‌شود.
/// </summary>
public static class HrSuccessionSeeder
{
    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (await db.HrmSucTracks.AnyAsync(ct)) return;

        // ------------------------------------------------------------ مسیرهای شغلی
        var tracks = new List<HrmSucTrack>
        {
            new() { Code = "TR-FIN", Title = "مسیر مالی و حسابداری", Family = "مالی",
                    Description = "از کارشناس مالی تا مدیر مالی", OwnerName = "مدیر منابع انسانی", Status = "فعال" },
            new() { Code = "TR-TECH", Title = "مسیر فنی و مهندسی", Family = "فنی",
                    Description = "از کارشناس فنی تا مدیر فنی", OwnerName = "معاونت فنی", Status = "فعال" },
            new() { Code = "TR-SALES", Title = "مسیر فروش و بازاریابی", Family = "فروش",
                    Description = "از کارشناس فروش تا سرپرست فروش", OwnerName = "مدیر فروش", Status = "فعال" },
            new() { Code = "TR-ADM", Title = "مسیر اداری و منابع انسانی", Family = "اداری",
                    Description = "از کارشناس اداری تا مدیر منابع انسانی", OwnerName = "معاونت اداری‌مالی", Status = "فعال" },
        };
        db.HrmSucTracks.AddRange(tracks);
        await db.SaveChangesAsync(ct);

        var levels = new List<HrmSucTrackLevel>();
        void AddLevels(string trackCode, params (string Title, int Years, string Edu)[] items)
        {
            var track = tracks.First(t => t.Code == trackCode);
            var no = 1;
            foreach (var (title, years, edu) in items)
                levels.Add(new HrmSucTrackLevel
                {
                    TrackId = track.Id, LevelNo = no++, Title = title, MinYears = years,
                    RequiredEducation = edu, RequiredSkills = "شایستگی‌های کلیدی سطح در پروفایل شغلی",
                    Note = no == 2 ? "نقطهٔ ورود مسیر" : null
                });
        }
        AddLevels("TR-FIN", ("کارشناس مالی", 2, "کارشناسی"), ("کارشناس ارشد مالی", 4, "کارشناسی ارشد"),
                  ("سرپرست حسابداری", 6, "کارشناسی ارشد"), ("مدیر مالی", 8, "کارشناسی ارشد"));
        AddLevels("TR-TECH", ("کارشناس فنی", 2, "کارشناسی"), ("کارشناس ارشد فنی", 4, "کارشناسی"),
                  ("سرپرست فنی", 6, "کارشناسی ارشد"), ("مدیر فنی", 9, "کارشناسی ارشد"));
        AddLevels("TR-SALES", ("کارشناس فروش", 1, "کارشناسی"), ("کارشناس ارشد فروش", 3, "کارشناسی"),
                  ("سرپرست فروش", 5, "کارشناسی"));
        AddLevels("TR-ADM", ("کارشناس اداری", 2, "کارشناسی"), ("کارشناس ارشد منابع انسانی", 4, "کارشناسی ارشد"),
                  ("مدیر منابع انسانی", 7, "کارشناسی ارشد"));
        db.HrmSucTrackLevels.AddRange(levels);
        await db.SaveChangesAsync(ct);

        // ------------------------------------------------------------ استخرهای استعداد
        var pools = new List<HrmSucPool>
        {
            new() { Code = "TAL-1405-FIN", Title = "استخر استعداد مالی", Scope = "سازمانی",
                    OwnerName = "مدیر مالی", TargetYear = "1405", Status = "فعال",
                    Note = "منبع تأمین سرپرست حسابداری و مدیر مالی" },
            new() { Code = "TAL-1405-TECH", Title = "استخر استعداد فنی", Scope = "واحد",
                    OwnerName = "معاونت فنی", TargetYear = "1405", Status = "فعال",
                    Note = "پوشش پست‌های کلیدی فنی" },
            new() { Code = "TAL-1404-MGT", Title = "استخر رهبری (بسته)", Scope = "گروه",
                    OwnerName = "مدیرعامل", TargetYear = "1404", Status = "بسته",
                    Note = "دورهٔ قبل؛ گزارش نهایی ارائه شده است" },
        };
        db.HrmSucPools.AddRange(pools);
        await db.SaveChangesAsync(ct);

        // ------------------------------------------------------------ اعضای استخر
        var members = new List<HrmSucMember>();
        void AddMember(string poolCode, string name, string position, int perf, int pot, string joined, string status)
        {
            var pool = pools.First(p => p.Code == poolCode);
            members.Add(new HrmSucMember
            {
                PoolId = pool.Id, FullName = name, PositionTitle = position,
                Performance = perf, Potential = pot,
                Box = HrSuccessionEngine.NineBox(perf, pot), Tier = HrSuccessionEngine.Tier(perf, pot),
                JoinedDate = joined, Status = status
            });
        }
        AddMember("TAL-1405-FIN", "مریم رضایی", "کارشناس ارشد حسابداری", 5, 5, "1405/05/12", "فعال");
        AddMember("TAL-1405-FIN", "سعید کریمی", "کارشناس حسابداری", 4, 4, "1405/05/12", "فعال");
        AddMember("TAL-1405-FIN", "نگار موسوی", "سرپرست حسابداری", 5, 4, "1405/06/01", "فعال");
        AddMember("TAL-1405-FIN", "حمید صادقی", "کارشناس مالی", 3, 3, "1405/06/01", "فعال");
        AddMember("TAL-1405-FIN", "الهام نوری", "کارشناس حقوق و دستمزد", 4, 2, "1405/06/15", "فعال");
        AddMember("TAL-1405-TECH", "علی محمدی", "کارشناس ارشد فنی", 5, 5, "1405/04/20", "فعال");
        AddMember("TAL-1405-TECH", "زهرا کاظمی", "کارشناس کنترل کیفیت", 4, 3, "1405/04/20", "فعال");
        AddMember("TAL-1405-TECH", "رضا امینی", "سرپرست خط تولید", 4, 4, "1405/05/02", "فعال");
        AddMember("TAL-1405-TECH", "سارا جعفری", "کارشناس ایمنی", 3, 2, "1405/05/02", "فعال");
        AddMember("TAL-1404-MGT", "بابک شریفی", "مدیر فروش", 5, 5, "1404/03/10", "خارج‌شده");
        AddMember("TAL-1404-MGT", "مینا عبدی", "کارشناس ارشد منابع انسانی", 4, 4, "1404/03/10", "فعال");
        AddMember("TAL-1404-MGT", "کامران یوسفی", "کارشناس اداری", 3, 4, "1404/04/01", "فعال");
        db.HrmSucMembers.AddRange(members);
        await db.SaveChangesAsync(ct);

        // اتصال اولین عضو به پروندهٔ پرسنلی موجود (در صورت وجود)
        var personId = await db.HrmEmpPersons.AsNoTracking().OrderBy(p => p.Id)
            .Select(p => (int?)p.Id).FirstOrDefaultAsync(ct);
        if (personId.HasValue) members[0].PersonId = personId;

        // ------------------------------------------------------------ پست‌های کلیدی
        var positions = new List<HrmSucKeyPosition>
        {
            new() { Code = "KP-001", Title = "مدیر مالی", IncumbentName = "حسین طاهری", Criticality = "بحرانی",
                    VacancyRisk = "بالا", ImpactScore = 95, Status = "فعال", Note = "مسئولیت امضای صورت‌های مالی" },
            new() { Code = "KP-002", Title = "سرپرست حسابداری", IncumbentName = "نگار موسوی", Criticality = "مهم",
                    VacancyRisk = "متوسط", ImpactScore = 70, Status = "فعال" },
            new() { Code = "KP-003", Title = "مدیر فنی و تولید", IncumbentName = "محسن راد", Criticality = "بحرانی",
                    VacancyRisk = "بالا", ImpactScore = 92, Status = "فعال", Note = "کلید تداوم تولید" },
            new() { Code = "KP-004", Title = "سرپرست فروش", IncumbentName = "بابک شریفی", Criticality = "مهم",
                    VacancyRisk = "بالا", ImpactScore = 78, Status = "فعال" },
            new() { Code = "KP-005", Title = "مدیر منابع انسانی", IncumbentName = "شیرین اکبری", Criticality = "بحرانی",
                    VacancyRisk = "متوسط", ImpactScore = 88, Status = "فعال" },
            new() { Code = "KP-006", Title = "کارشناس ارشد مالی", IncumbentName = "مریم رضایی", Criticality = "عادی",
                    VacancyRisk = "کم", ImpactScore = 45, Status = "غیرفعال", Note = "پست در حال بازنگری ساختار" },
        };
        db.HrmSucKeyPositions.AddRange(positions);
        await db.SaveChangesAsync(ct);

        // ------------------------------------------------------------ جانشین‌ها
        var successors = new List<HrmSucSuccessor>();
        void AddSuccessor(string posCode, string? memberName, string name, string band, string status)
        {
            var pos = positions.First(p => p.Code == posCode);
            var member = memberName == null ? null : members.FirstOrDefault(m => m.FullName == memberName);
            successors.Add(new HrmSucSuccessor
            {
                KeyPositionId = pos.Id, MemberId = member?.Id, FullName = name,
                Readiness = band, ReadinessPercent = HrSuccessionEngine.ReadinessPercent(band),
                Status = status
            });
        }
        AddSuccessor("KP-001", "نگار موسوی", "نگار موسوی", "آمادهٔ انتصاب", "فعال");
        AddSuccessor("KP-001", "مریم رضایی", "مریم رضایی", "۶ تا ۱۲ ماه", "فعال");
        AddSuccessor("KP-001", "سعید کریمی", "سعید کریمی", "۱ تا ۲ سال", "فعال");
        AddSuccessor("KP-002", "سعید کریمی", "سعید کریمی", "آمادهٔ انتصاب", "فعال");
        AddSuccessor("KP-002", "حمید صادقی", "حمید صادقی", "۱ تا ۲ سال", "فعال");
        AddSuccessor("KP-003", "علی محمدی", "علی محمدی", "۶ تا ۱۲ ماه", "فعال");
        AddSuccessor("KP-003", "رضا امینی", "رضا امینی", "آمادهٔ انتصاب", "فعال");
        AddSuccessor("KP-003", "زهرا کاظمی", "زهرا کاظمی", "بیش از ۲ سال", "فعال");
        AddSuccessor("KP-004", "بابک شریفی", "بابک شریفی", "بیش از ۲ سال", "خارج‌شده");
        AddSuccessor("KP-005", "مینا عبدی", "مینا عبدی", "۶ تا ۱۲ ماه", "فعال");
        db.HrmSucSuccessors.AddRange(successors);
        await db.SaveChangesAsync(ct);

        // رتبهٔ خودکار در هر پست
        foreach (var group in successors.GroupBy(s => s.KeyPositionId))
        {
            var rank = 0;
            foreach (var row in group.OrderByDescending(s => s.Status == "فعال")
                                     .ThenByDescending(s => s.ReadinessPercent).ThenBy(s => s.Id))
            {
                rank++;
                row.Rank = row.Status == "فعال" ? rank : 0;
            }
        }
        await db.SaveChangesAsync(ct);

        // ------------------------------------------------------------ ارزیابی شایستگی
        var assessments = new List<HrmSucAssessment>();
        void AddAssessment(string memberName, string code, string date, string competency,
                           decimal score, decimal max, decimal pass, string evaluator)
        {
            var member = members.First(m => m.FullName == memberName);
            assessments.Add(new HrmSucAssessment
            {
                MemberId = member.Id, Code = code, AssessDate = date, Competency = competency,
                Score = score, MaxScore = max, PassScore = pass,
                Percent = HrSuccessionEngine.ScorePercent(score, max),
                Result = HrSuccessionEngine.AssessmentResult(score, pass, max),
                EvaluatorName = evaluator
            });
        }
        AddAssessment("نگار موسوی", "ASC-1405-001", "1405/06/20", "رهبری تیم", 88, 100, 70, "مدیر مالی");
        AddAssessment("مریم رضایی", "ASC-1405-002", "1405/06/20", "تحلیل مالی", 92, 100, 70, "مدیر مالی");
        AddAssessment("سعید کریمی", "ASC-1405-003", "1405/06/22", "استانداردهای حسابداری", 74, 100, 70, "سرپرست حسابداری");
        AddAssessment("حمید صادقی", "ASC-1405-004", "1405/06/22", "نرم‌افزارهای مالی", 58, 100, 70, "سرپرست حسابداری");
        AddAssessment("علی محمدی", "ASC-1405-005", "1405/07/02", "حل مسئلهٔ فنی", 85, 100, 65, "مدیر فنی");
        AddAssessment("رضا امینی", "ASC-1405-006", "1405/07/02", "مدیریت تولید", 79, 100, 65, "مدیر فنی");
        AddAssessment("زهرا کاظمی", "ASC-1405-007", "1405/07/05", "کنترل کیفیت", 41, 100, 65, "مدیر فنی");
        AddAssessment("مینا عبدی", "ASC-1405-008", "1405/07/10", "مشاورهٔ منابع انسانی", 81, 100, 70, "مدیر منابع انسانی");
        db.HrmSucAssessments.AddRange(assessments);
        await db.SaveChangesAsync(ct);

        // ------------------------------------------------------------ برنامه‌های توسعه
        var plans = new List<HrmSucDevPlan>
        {
            new() { MemberId = members.First(m => m.FullName == "نگار موسوی").Id, Code = "DVP-1405-001",
                    Title = "برنامهٔ آماده‌سازی مدیر مالی", StartDate = "1405/06/01", EndDate = "1405/12/29",
                    Status = "در جریان", OwnerName = "مدیر مالی", Note = "مسیر جانشینی KP-001" },
            new() { MemberId = members.First(m => m.FullName == "مریم رضایی").Id, Code = "DVP-1405-002",
                    Title = "توسعهٔ مهارت تحلیل مالی پیشرفته", StartDate = "1405/07/01", EndDate = "1406/02/29",
                    Status = "در جریان", OwnerName = "سرپرست حسابداری" },
            new() { MemberId = members.First(m => m.FullName == "سعید کریمی").Id, Code = "DVP-1405-003",
                    Title = "آماده‌سازی سرپرست حسابداری", StartDate = "1405/05/15", EndDate = "1405/11/30",
                    Status = "تکمیل‌شده", OwnerName = "مدیر مالی" },
            new() { MemberId = members.First(m => m.FullName == "علی محمدی").Id, Code = "DVP-1405-004",
                    Title = "مسیر مدیر فنی", StartDate = "1405/06/10", EndDate = "1406/01/29",
                    Status = "در جریان", OwnerName = "مدیر فنی" },
            new() { MemberId = members.First(m => m.FullName == "رضا امینی").Id, Code = "DVP-1405-005",
                    Title = "رهبری خط تولید", StartDate = "1405/08/01", EndDate = "1406/03/29",
                    Status = "پیش‌نویس", OwnerName = "مدیر فنی" },
            new() { MemberId = members.First(m => m.FullName == "مینا عبدی").Id, Code = "DVP-1405-006",
                    Title = "آماده‌سازی مدیر منابع انسانی", StartDate = "1405/07/15", EndDate = "1406/04/31",
                    Status = "در جریان", OwnerName = "مدیر منابع انسانی" },
        };
        db.HrmSucDevPlans.AddRange(plans);
        await db.SaveChangesAsync(ct);

        var items = new List<HrmSucPlanItem>();
        void AddItem(string planCode, string title, string kind, string due, string status, int progress, decimal cost)
        {
            var plan = plans.First(p => p.Code == planCode);
            items.Add(new HrmSucPlanItem
            {
                PlanId = plan.Id, Title = title, Kind = kind, DueDate = due, Status = status,
                ProgressPercent = status == "انجام‌شده" ? 100 : progress, Cost = cost
            });
        }
        AddItem("DVP-1405-001", "دورهٔ مدیریت مالی پیشرفته", "آموزش", "1405/08/30", "انجام‌شده", 100, 45_000_000m);
        AddItem("DVP-1405-001", "چرخش شغلی در واحد خزانه", "چرخش شغلی", "1405/10/30", "در جریان", 60, 0m);
        AddItem("DVP-1405-001", "منتورینگ با مدیر مالی", "منتورینگ", "1405/12/01", "در جریان", 40, 0m);
        AddItem("DVP-1405-002", "گواهی تحلیل‌گر مالی (CFA سطح ۱)", "خودآموزی", "1406/01/31", "در جریان", 35, 120_000_000m);
        AddItem("DVP-1405-002", "پروژهٔ بازطراحی گزارش‌های مدیریتی", "پروژهٔ ویژه", "1406/02/31", "شروع نشده", 0, 0m);
        AddItem("DVP-1405-003", "دورهٔ استانداردهای گزارشگری", "آموزش", "1405/08/15", "انجام‌شده", 100, 30_000_000m);
        AddItem("DVP-1405-003", "مربیگری تیم حسابداری", "مربیگری", "1405/11/20", "انجام‌شده", 100, 0m);
        AddItem("DVP-1405-004", "دورهٔ مدیریت تولید ناب", "آموزش", "1405/09/30", "انجام‌شده", 100, 55_000_000m);
        AddItem("DVP-1405-004", "پروژهٔ کاهش ضایعات خط ۲", "پروژهٔ ویژه", "1405/12/29", "در جریان", 55, 0m);
        AddItem("DVP-1405-004", "منتورینگ با مدیر فنی", "منتورینگ", "1406/01/29", "در جریان", 30, 0m);
        AddItem("DVP-1405-005", "کارگاه رهبری عملیاتی", "آموزش", "1406/01/31", "شروع نشده", 0, 25_000_000m);
        AddItem("DVP-1405-006", "دورهٔ مشاورهٔ سازمانی", "آموزش", "1405/10/30", "در جریان", 45, 38_000_000m);
        AddItem("DVP-1405-006", "چرخش شغلی در واحد آموزش", "چرخش شغلی", "1406/02/31", "شروع نشده", 0, 0m);
        AddItem("DVP-1405-006", "منتورینگ با مدیر منابع انسانی", "منتورینگ", "1406/03/31", "در جریان", 25, 0m);
        db.HrmSucPlanItems.AddRange(items);
        await db.SaveChangesAsync(ct);

        // محاسبهٔ پیشرفت و وضعیت خودکار هر برنامه
        foreach (var plan in plans)
        {
            var mine = items.Where(i => i.PlanId == plan.Id).ToList();
            plan.ProgressPercent = HrSuccessionEngine.PlanProgress(mine.Select(i => (i.Status, i.ProgressPercent)));
            plan.Status = HrSuccessionEngine.AutoPlanStatus(plan.Status, plan.ProgressPercent,
                mine.Count, mine.Count(i => i.Status == "انجام‌شده")) ?? plan.Status;
        }
        await db.SaveChangesAsync(ct);

        // ------------------------------------------------------------ جلسات کالیبراسیون
        var reviews = new List<HrmSucReview>
        {
            new() { Code = "REV-1405-001", ReviewDate = "1405/06/25", Kind = "کالیبراسیون استخر",
                    ChairName = "مدیرعامل", PoolId = pools.First(p => p.Code == "TAL-1405-FIN").Id,
                    Participants = 7, Decisions = 5, Status = "برگزارشده", Note = "تثبیت سه جانشین مدیر مالی" },
            new() { Code = "REV-1405-002", ReviewDate = "1405/07/08", Kind = "بازبینی جانشینی",
                    ChairName = "معاونت فنی", PoolId = pools.First(p => p.Code == "TAL-1405-TECH").Id,
                    Participants = 6, Decisions = 4, Status = "برگزارشده", Note = "افزودن جانشین سوم برای مدیر فنی" },
            new() { Code = "REV-1405-003", ReviewDate = "1405/10/15", Kind = "بازبینی سالانه",
                    ChairName = "مدیر منابع انسانی", PoolId = null,
                    Participants = 9, Decisions = 0, Status = "برنامه‌ریزی‌شده", Note = "بازبینی همهٔ پست‌های بحرانی" },
            new() { Code = "REV-1405-004", ReviewDate = "1405/05/20", Kind = "کالیبراسیون استخر",
                    ChairName = "مدیرعامل", PoolId = pools.First(p => p.Code == "TAL-1404-MGT").Id,
                    Participants = 4, Decisions = 2, Status = "لغوشده", Note = "به دلیل تداخل با جلسهٔ هیئت مدیره" },
        };
        db.HrmSucReviews.AddRange(reviews);
        await db.SaveChangesAsync(ct);
    }
}
