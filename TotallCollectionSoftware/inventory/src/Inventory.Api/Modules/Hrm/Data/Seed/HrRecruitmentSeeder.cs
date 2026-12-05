using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// بذر فاز ۱۳ — کانال‌های جذب، درخواست‌های نیرو با گردش تأیید، آگهی‌ها، کاندیدها،
/// درخواست‌های شغلی در مراحل مختلف قیف، مصاحبه، آزمون، پیشنهاد و استخدام.
/// ایدمپوتنت: اگر کوچک‌ترین داده‌ای موجود باشد، کاری نمی‌کند.
/// </summary>
public static class HrRecruitmentSeeder
{
    private static readonly Random Rnd = new(1413);

    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (await db.HrmRecRequisitions.AnyAsync(ct)) return;

        var channels = await SeedChannelsAsync(db, ct);
        var requisitions = await SeedRequisitionsAsync(db, ct);
        await SeedApprovalsAsync(db, requisitions, ct);
        var vacancies = await SeedVacanciesAsync(db, requisitions, channels, ct);
        var candidates = await SeedCandidatesAsync(db, channels, ct);
        var applications = await SeedApplicationsAsync(db, candidates, vacancies, ct);
        await SeedInterviewsAsync(db, applications, ct);
        await SeedAssessmentsAsync(db, applications, ct);
        var offers = await SeedOffersAsync(db, applications, ct);
        await SeedHiresAsync(db, applications, offers, ct);
    }

    // ------------------------------------------------------------ کانال‌ها
    private static async Task<List<HrmRecChannel>> SeedChannelsAsync(HrmDbContext db, CancellationToken ct)
    {
        var rows = new (string Code, string Title, string Kind, decimal Cost, string Note)[]
        {
            ("CH-JOB", "سایت آگهی تخصصی", "سایت آگهی", 45_000_000m, "انتشار آگهی با اعتبار ۳۰ روز"),
            ("CH-LINK", "شبکهٔ اجتماعی حرفه‌ای", "شبکهٔ اجتماعی", 30_000_000m, "تبلیغ هدفمند ۱۴ روزه"),
            ("CH-REF", "معرفی همکاران", "معرفی همکار", 20_000_000m, "پاداش معرفی پس از گذراندن دورهٔ آزمایشی"),
            ("CH-UNI", "دفتر ارتباط با صنعت دانشگاه", "دانشگاه", 0m, "بدون هزینهٔ ثابت — رویداد مشترک"),
            ("CH-AGN", "آژانس جذب", "آژانس", 120_000_000m, "کارمزد ۱۰٪ حقوق سالانه"),
        };
        var list = rows.Select(r => new HrmRecChannel
        {
            Code = r.Code, Title = r.Title, Kind = r.Kind, Cost = r.Cost, Note = r.Note, IsActive = true
        }).ToList();
        db.HrmRecChannels.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ درخواست نیرو
    private static async Task<List<HrmRecRequisition>> SeedRequisitionsAsync(HrmDbContext db, CancellationToken ct)
    {
        var units = await db.HrmBaseOrgUnits.AsNoTracking().OrderBy(u => u.Id).Take(4).ToListAsync(ct);
        int Unit(int i) => units.Count > i ? units[i].Id : (units.Count > 0 ? units[0].Id : 0);

        var rows = new (string Code, string Title, int UnitIdx, string Position, int Head, string Type,
            string Priority, string Req, string Need, decimal Budget, string Requester, string Status, string? Reason)[]
        {
            ("REQ-1405-001", "کارشناس ارشد حسابداری", 0, "کارشناس ارشد حسابداری", 2, "پیمانی", "عادی",
                "1405/05/05", "1405/07/01", 320_000_000m, "مدیر مالی", "تأییدشده", "توسعهٔ تیم مالی و انبار"),
            ("REQ-1405-002", "کارشناس شبکه و زیرساخت", 1, "کارشناس شبکه", 1, "قراردادی", "فوری",
                "1405/06/12", "1405/08/01", 280_000_000m, "مدیر فناوری اطلاعات", "در انتظار تأیید",
                "پروژهٔ مرکز دادهٔ جدید"),
            ("REQ-1405-003", "کارشناس فروش مراکز استان", 2, "کارشناس فروش", 4, "قراردادی", "فوری",
                "1405/07/03", "1405/09/01", 260_000_000m, "مدیر فروش", "تأییدشده", "پوشش استان‌های شمالی"),
            ("REQ-1405-004", "دستیار منابع انسانی", 3, "هماهنگ‌کنندهٔ جذب", 1, "قراردادی", "عادی",
                "1405/04/20", "1405/06/01", 180_000_000m, "مدیر منابع انسانی", "ردشده",
                "درگیر نشدن سقف ساختار سازمانی"),
        };

        var list = rows.Select(r => new HrmRecRequisition
        {
            Code = r.Code, Title = r.Title, OrgUnitId = Unit(r.UnitIdx), PositionTitle = r.Position,
            HeadCount = r.Head, EmploymentType = r.Type, Priority = r.Priority, RequestDate = r.Req,
            NeededBy = r.Need, MonthlyBudget = r.Budget, RequesterName = r.Requester, Status = r.Status,
            Reason = r.Reason,
            ApprovedBy = r.Status == "تأییدشده" ? "مدیر منابع انسانی" : null,
            ApprovedAt = r.Status == "تأییدشده" ? DateTime.Now.AddDays(-40) : null
        }).ToList();
        db.HrmRecRequisitions.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    private static async Task SeedApprovalsAsync(HrmDbContext db, List<HrmRecRequisition> reqs, CancellationToken ct)
    {
        var rows = new List<HrmRecApproval>();
        foreach (var r in reqs)
        {
            var steps = HrRecruitmentEngine.ApprovalStepsOf(r.HeadCount, r.Priority);
            if (r.Status == "تأییدشده")
            {
                for (var i = 0; i < steps.Length; i++)
                    rows.Add(new HrmRecApproval
                    {
                        RequisitionId = r.Id, Step = i + 1, RoleName = steps[i],
                        ApproverName = i == 0 ? "سرپرست واحد" : "مدیر منابع انسانی",
                        Action = "تأیید", ActionDate = $"1405/{5 + i:00}/{10 + i:00}",
                        Comment = i == steps.Length - 1 ? "با رعایت سقف حقوق مصوب" : null
                    });
            }
            else if (r.Status == "در انتظار تأیید")
            {
                rows.Add(new HrmRecApproval
                {
                    RequisitionId = r.Id, Step = 1, RoleName = steps[0], ApproverName = "سرپرست واحد",
                    Action = "تأیید", ActionDate = "1405/06/13", Comment = "نیاز فوری تأیید می‌شود"
                });
            }
            else if (r.Status == "ردشده")
            {
                rows.Add(new HrmRecApproval
                {
                    RequisitionId = r.Id, Step = 1, RoleName = steps[0], ApproverName = "معاونت اداری‌مالی",
                    Action = "رد", ActionDate = "1405/04/25", Comment = "ابتدا ساختار سازمانی اصلاح شود"
                });
            }
        }
        db.HrmRecApprovals.AddRange(rows);
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ آگهی‌ها
    private static async Task<List<HrmRecVacancy>> SeedVacanciesAsync(HrmDbContext db,
        List<HrmRecRequisition> reqs, List<HrmRecChannel> channels, CancellationToken ct)
    {
        var approved = reqs.Where(r => r.Status == "تأییدشده").ToList();
        var r1 = approved[0];
        var r2 = approved.Count > 1 ? approved[1] : approved[0];
        HrmRecChannel Ch(int i) => channels[i % channels.Count];

        var rows = new (HrmRecRequisition Req, HrmRecChannel Ch, string Code, string Title, string Pub,
            string Close, int Head, string Edu, int Exp, decimal From, decimal To, string Status)[]
        {
            (r1, Ch(0), "VAC-1405-001", "کارشناس ارشد حسابداری", "1405/05/12", "1405/06/20", 2,
                "کارشناسی", 4, 300_000_000m, 360_000_000m, "بسته"),
            (r1, Ch(1), "VAC-1405-002", "کارشناس حسابداری صنعتی", "1405/06/01", "1405/07/15", 1,
                "کارشناسی", 3, 280_000_000m, 330_000_000m, "منتشرشده"),
            (r2, Ch(0), "VAC-1405-003", "کارشناس فروش مراکز استان", "1405/07/10", "1405/09/10", 4,
                "کارشناسی", 2, 240_000_000m, 300_000_000m, "منتشرشده"),
            (r2, Ch(4), "VAC-1405-004", "کارشناس فروش تلفنی", "1405/08/01", "1405/09/01", 2,
                "کاردانی", 1, 180_000_000m, 220_000_000m, "پیش‌نویس"),
        };

        var list = rows.Select(r => new HrmRecVacancy
        {
            RequisitionId = r.Req.Id, ChannelId = r.Ch.Id, Code = r.Code, Title = r.Title,
            PublishDate = r.Pub, CloseDate = r.Close, HeadCount = r.Head, MinEducation = r.Edu,
            MinExperienceYears = r.Exp, SalaryFrom = r.From, SalaryTo = r.To,
            HiringManager = r.Req.RequesterName, Status = r.Status,
            Description = $"{r.Title} — {r.Head} نفر، حداقل {r.Exp} سال سابقهٔ مرتبط."
        }).ToList();
        db.HrmRecVacancies.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ کاندیدها
    private static async Task<List<HrmRecCandidate>> SeedCandidatesAsync(HrmDbContext db,
        List<HrmRecChannel> channels, CancellationToken ct)
    {
        var names = new (string First, string Last, string Edu, string Uni, string Major, int Exp,
            string Employer, decimal Expected, int ChIdx)[]
        {
            ("سارا", "محمدی", "کارشناسی ارشد", "دانشگاه تهران", "حسابداری", 7, "شرکت بازرگانی پارس", 350_000_000m, 0),
            ("مهدی", "رضایی", "کارشناسی", "دانشگاه علامه طباطبایی", "حسابداری", 5, "موسسهٔ حسابرسی رایان", 320_000_000m, 1),
            ("نگار", "کاظمی", "کارشناسی ارشد", "دانشگاه شهید بهشتی", "مدیریت مالی", 8, "هلدینگ آریا", 380_000_000m, 2),
            ("امیر", "حسینی", "کارشناسی", "دانشگاه علم و صنعت", "مهندسی کامپیوتر", 4, "شرکت داده‌پرداز", 300_000_000m, 0),
            ("الهام", "صفری", "کارشناسی", "دانشگاه فردوسی", "بازاریابی", 3, "پخش سراسری", 250_000_000m, 2),
            ("رضا", "نوری", "کاردانی", "دانشگاه فنی شریف", "حسابداری", 2, "فروشگاه زنجیره‌ای", 200_000_000m, 3),
            ("فاطمه", "امینی", "کارشناسی ارشد", "دانشگاه تربیت مدرس", "مدیریت بازرگانی", 6, "استارتاپ تجارت‌نو", 330_000_000m, 1),
            ("حسین", "طاهری", "کارشناسی", "دانشگاه صنعتی اصفهان", "مهندسی صنایع", 5, "شرکت تولیدی البرز", 310_000_000m, 0),
            ("مریم", "شریفی", "کارشناسی", "دانشگاه الزهرا", "حسابداری", 3, "شرکت خدماتی مهر", 270_000_000m, 4),
            ("علی", "کریمی", "کارشناسی", "دانشگاه شیراز", "فروش و بازاریابی", 4, "نمایندگی خودرو", 265_000_000m, 3),
            ("زهرا", "باقری", "کارشناسی ارشد", "دانشگاه تهران", "مدیریت منابع انسانی", 6, "گروه صنعتی کیان", 340_000_000m, 1),
            ("سعید", "جعفری", "کارشناسی", "دانشگاه صنعتی شریف", "مهندسی برق", 7, "شرکت نیروگاه", 360_000_000m, 4),
        };

        var list = new List<HrmRecCandidate>();
        var i = 1;
        foreach (var n in names)
        {
            list.Add(new HrmRecCandidate
            {
                Code = $"CND-1405-{i:000}", FirstName = n.First, LastName = n.Last,
                NationalCode = $"00{Rnd.Next(10000000, 99999999)}",
                Mobile = $"0912{Rnd.Next(1000000, 9999999)}",
                Email = $"candidate{i}@example.com", Education = n.Edu, University = n.Uni, Major = n.Major,
                YearsExperience = n.Exp, CurrentEmployer = n.Employer, ExpectedSalary = n.Expected,
                ChannelId = channels[n.ChIdx % channels.Count].Id, Status = "فعال",
                CreatedAt = DateTime.Now.AddDays(-60 + i * 3)
            });
            i++;
        }
        db.HrmRecCandidates.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ درخواست‌های شغلی
    private static async Task<List<HrmRecApplication>> SeedApplicationsAsync(HrmDbContext db,
        List<HrmRecCandidate> candidates, List<HrmRecVacancy> vacancies, CancellationToken ct)
    {
        var v1 = vacancies[0];
        var v2 = vacancies[1];
        var v3 = vacancies[2];
        var rows = new (int CandIdx, HrmRecVacancy Vac, string Stage, int Score, string Owner, string Date,
            string? Reject)[]
        {
            (0, v1, "استخدام", 92, "کارشناس جذب", "1405/05/15", null),
            (1, v1, "رد", 48, "کارشناس جذب", "1405/05/16", "عدم تطابق سابقهٔ صنعتی"),
            (2, v1, "پیشنهاد", 88, "کارشناس جذب", "1405/05/18", null),
            (3, v2, "مصاحبه", 74, "کارشناس جذب", "1405/06/05", null),
            (4, v3, "غربالگری", 61, "کارشناس جذب", "1405/07/12", null),
            (5, v3, "دریافت", 40, "کارشناس جذب", "1405/07/14", null),
            (6, v3, "آزمون", 80, "کارشناس جذب", "1405/07/16", null),
            (7, v2, "استخدام", 90, "کارشناس جذب", "1405/06/08", null),
            (8, v1, "رد", 35, "کارشناس جذب", "1405/05/20", "نبود سابقهٔ حسابداری صنعتی"),
            (9, v3, "مصاحبه", 76, "کارشناس جذب", "1405/07/20", null),
            (10, v3, "رد", 52, "کارشناس جذب", "1405/07/22", "عدم تمایل به سفرهای استانی"),
            (11, v2, "غربالگری", 58, "کارشناس جذب", "1405/06/11", null),
        };

        var list = rows.Select(r => new HrmRecApplication
        {
            CandidateId = candidates[r.CandIdx].Id, VacancyId = r.Vac.Id, AppliedDate = r.Date,
            Stage = r.Stage, Score = r.Score, OwnerName = r.Owner, RejectionReason = r.Reject,
            UpdatedAt = DateTime.Now.AddDays(-20)
        }).ToList();
        db.HrmRecApplications.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ مصاحبه‌ها
    private static async Task SeedInterviewsAsync(HrmDbContext db, List<HrmRecApplication> apps, CancellationToken ct)
    {
        var rows = new List<HrmRecInterview>();
        var rounds = new (int AppIdx, int Round, string Kind, string Date, string Time, string Mode,
            decimal Score, decimal Max, string Result)[]
        {
            (0, 1, "فنی", "1405/05/25", "10:00", "حضوری", 17m, 20m, "قبول"),
            (0, 2, "رفتاری", "1405/06/01", "11:30", "آنلاین", 18m, 20m, "قبول"),
            (1, 1, "فنی", "1405/05/27", "09:00", "حضوری", 9m, 20m, "رد"),
            (2, 1, "فنی", "1405/05/28", "14:00", "حضوری", 16m, 20m, "قبول"),
            (2, 2, "مدیریتی", "1405/06/04", "10:30", "آنلاین", 18m, 20m, "قبول"),
            (3, 1, "فنی", "1405/06/15", "13:00", "حضوری", 15m, 20m, "مشروط"),
            (7, 1, "فنی", "1405/06/18", "09:30", "حضوری", 19m, 20m, "قبول"),
            (7, 2, "پنل", "1405/06/25", "16:00", "آنلاین", 17m, 20m, "قبول"),
            (9, 1, "رفتاری", "1405/07/28", "11:00", "تلفنی", 14m, 20m, "در انتظار"),
        };
        foreach (var r in rounds)
        {
            if (r.AppIdx >= apps.Count) continue;
            rows.Add(new HrmRecInterview
            {
                ApplicationId = apps[r.AppIdx].Id, Round = r.Round, Kind = r.Kind, ScheduledDate = r.Date,
                ScheduledTime = r.Time, InterviewerName = r.Round == 1 ? "مدیر فنی" : "مدیر منابع انسانی",
                Mode = r.Mode, Score = r.Score, MaxScore = r.Max, Result = r.Result,
                Note = r.Result == "مشروط" ? "نیاز به ارزیابی مجدد فنی" : null
            });
        }
        db.HrmRecInterviews.AddRange(rows);
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ آزمون‌ها
    private static async Task SeedAssessmentsAsync(HrmDbContext db, List<HrmRecApplication> apps, CancellationToken ct)
    {
        var rows = new List<HrmRecAssessment>();
        var items = new (int AppIdx, string Code, string Kind, string Date, decimal Score, decimal Max,
            decimal Pass)[]
        {
            (0, "TST-ACC", "آزمون فنی", "1405/05/22", 82m, 100m, 60m),
            (2, "TST-ACC", "آزمون فنی", "1405/05/23", 76m, 100m, 60m),
            (3, "TST-NET", "آزمون فنی", "1405/06/12", 68m, 100m, 60m),
            (5, "TST-PER", "شخصیت", "1405/07/15", 55m, 100m, 50m),
            (6, "TST-SAL", "سنجش تخصصی", "1405/07/18", 84m, 100m, 60m),
            (7, "TST-NET", "آزمون فنی", "1405/06/16", 91m, 100m, 60m),
            (9, "TST-SAL", "سنجش تخصصی", "1405/07/24", 47m, 100m, 60m),
        };
        foreach (var x in items)
        {
            if (x.AppIdx >= apps.Count) continue;
            rows.Add(new HrmRecAssessment
            {
                ApplicationId = apps[x.AppIdx].Id, Code = x.Code, Kind = x.Kind, TestDate = x.Date,
                Score = x.Score, MaxScore = x.Max, PassScore = x.Pass,
                Result = HrRecruitmentEngine.IsPassed(x.Score, x.Pass) ? "قبول" : "رد"
            });
        }
        db.HrmRecAssessments.AddRange(rows);
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ پیشنهادها
    private static async Task<List<HrmRecOffer>> SeedOffersAsync(HrmDbContext db, List<HrmRecApplication> apps,
        CancellationToken ct)
    {
        var rows = new (int AppIdx, string No, string Date, string Title, decimal Gross, decimal Benefits,
            string Start, string Expiry, string Status, string Recruiter)[]
        {
            (0, "OFR-1405-001", "1405/06/10", "کارشناس ارشد حسابداری", 340_000_000m, 60_000_000m,
                "1405/07/01", "1405/06/20", "پذیرش", "کارشناس جذب"),
            (2, "OFR-1405-002", "1405/06/12", "کارشناس ارشد حسابداری", 360_000_000m, 55_000_000m,
                "1405/07/05", "1405/06/22", "ارسال‌شده", "کارشناس جذب"),
            (7, "OFR-1405-003", "1405/07/01", "کارشناس حسابداری صنعتی", 300_000_000m, 45_000_000m,
                "1405/07/20", "1405/07/10", "پذیرش", "کارشناس جذب"),
            (3, "OFR-1405-004", "1405/08/05", "کارشناس شبکه", 290_000_000m, 40_000_000m,
                "1405/09/01", "1405/08/20", "پیش‌نویس", "کارشناس جذب"),
            (9, "OFR-1405-005", "1405/08/10", "کارشناس فروش", 250_000_000m, 35_000_000m,
                "1405/09/05", "1405/08/25", "رد", "کارشناس جذب"),
        };
        var list = rows.Where(r => r.AppIdx < apps.Count).Select(r => new HrmRecOffer
        {
            ApplicationId = apps[r.AppIdx].Id, OfferNo = r.No, OfferDate = r.Date, PositionTitle = r.Title,
            GrossSalary = r.Gross, Benefits = r.Benefits, StartDate = r.Start, ExpiryDate = r.Expiry,
            Status = r.Status, RecruiterName = r.Recruiter,
            DecidedDate = r.Status is "پذیرش" or "رد" ? "1405/06/18" : null
        }).ToList();
        db.HrmRecOffers.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ استخدام‌ها
    private static async Task SeedHiresAsync(HrmDbContext db, List<HrmRecApplication> apps,
        List<HrmRecOffer> offers, CancellationToken ct)
    {
        var accepted = offers.Where(o => o.Status == "پذیرش").ToList();
        if (accepted.Count == 0) return;
        var personId = await db.HrmEmpPersons.AsNoTracking().OrderBy(p => p.Id)
            .Select(p => (int?)p.Id).FirstOrDefaultAsync(ct);

        var rows = new List<HrmRecHire>();
        var i = 0;
        foreach (var o in accepted)
        {
            rows.Add(new HrmRecHire
            {
                ApplicationId = o.ApplicationId, OfferId = o.Id,
                PersonId = i == 0 ? personId : null,
                HireDate = o.StartDate, PersonnelCode = $"RC-{1405}-{i + 1:000}",
                ContractType = "پیمانی", OnboardingStatus = i == 0 ? "در جریان" : "شروع نشده",
                BuddyName = i == 0 ? "سرپرست حسابداری" : null,
                Note = i == 0 ? "مدارک شناسایی و بانکی دریافت شد" : null
            });
            i++;
        }
        db.HrmRecHires.AddRange(rows);
        await db.SaveChangesAsync(ct);

        // هم‌ارزی با مسیر API: استخدام باید کاندید را «استخدام‌شده» و درخواست شغلی را «استخدام» کند.
        foreach (var o in accepted)
        {
            var app = apps.FirstOrDefault(a => a.Id == o.ApplicationId);
            if (app == null) continue;
            app.Stage = "استخدام";
            var cand = await db.HrmRecCandidates.FirstOrDefaultAsync(c => c.Id == app.CandidateId, ct);
            if (cand != null) cand.Status = "استخدام‌شده";
        }
        await db.SaveChangesAsync(ct);
    }
}
