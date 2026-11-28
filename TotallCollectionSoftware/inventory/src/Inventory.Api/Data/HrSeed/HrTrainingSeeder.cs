using Inventory.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// بذر فاز ۶ — دسته‌های آموزشی، مدرسان، دوره‌ها، جلسات، ثبت‌نام‌ها، حضور جلسات،
/// آزمون‌ها و نتایج، مهارت‌های کسب‌شده و برنامهٔ توسعهٔ فردی (IDP).
/// برنامه‌های توسعه از **شکاف شایستگی فاز ۵** ساخته می‌شوند تا زنجیرهٔ
/// «ارزیابی → شکاف → آموزش → مهارت» واقعی باشد.
/// ایدمپوتنت: اگر دوره‌ای وجود داشته باشد کاری نمی‌کند.
/// </summary>
public static class HrTrainingSeeder
{
    private const short Year = 1405;
    private static readonly Random Rnd = new(1406);

    public static async Task SeedAsync(AppDbContext db, CancellationToken ct = default)
    {
        if (await db.HrmLmsCourses.AnyAsync(ct)) return;
        if (!await db.HrmEmpPersons.AnyAsync(ct)) return;

        var categories = await SeedCategoriesAsync(db, ct);
        var instructors = await SeedInstructorsAsync(db, ct);
        var courses = await SeedCoursesAsync(db, categories, instructors, ct);
        await SeedSessionsAsync(db, courses, ct);
        var enrollments = await SeedEnrollmentsAsync(db, courses, ct);
        await SeedAttendancesAsync(db, enrollments, ct);
        var exams = await SeedExamsAsync(db, courses, ct);
        await SeedExamResultsAsync(db, exams, ct);
        await RecalculateAsync(db, ct);
        await SeedSkillsAsync(db, courses, ct);
        await SeedPlansAsync(db, courses, ct);
    }

    // ------------------------------------------------------------ دسته‌ها
    private static async Task<Dictionary<string, HrmLmsCategory>> SeedCategoriesAsync(AppDbContext db, CancellationToken ct)
    {
        var rows = new (string Code, string Title, string Kind)[]
        {
            ("CAT-GEN", "آموزش‌های عمومی", "عمومی"),
            ("CAT-TEC", "مهارت‌های تخصصی", "تخصصی"),
            ("CAT-MNG", "مدیریت و رهبری", "مدیریتی"),
            ("CAT-HSE", "ایمنی و بهداشت کار", "ایمنی"),
            ("CAT-IT", "نرم‌افزار و مهارت دیجیتال", "تخصصی"),
            ("CAT-BEH", "رفتار سازمانی و ارتباطات", "عمومی"),
        };
        var list = new List<HrmLmsCategory>();
        var i = 1;
        foreach (var r in rows)
            list.Add(new HrmLmsCategory { Code = r.Code, Title = r.Title, Kind = r.Kind, SortNo = i++, IsActive = true });
        db.HrmLmsCategories.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list.ToDictionary(x => x.Code, x => x);
    }

    // ------------------------------------------------------------ مدرسان
    private static async Task<List<HrmLmsInstructor>> SeedInstructorsAsync(AppDbContext db, CancellationToken ct)
    {
        var rows = new (string Name, string Kind, string Expertise, int Rating)[]
        {
            ("دکتر مهدی رستگار", "خارجی", "رهبری و رفتار سازمانی", 92),
            ("مهندس سعید کیانی", "داخلی", "دانش فنی و نگهداری", 88),
            ("دکتر لیلا فراهانی", "خارجی", "مدیریت منابع انسانی", 95),
            ("مهندس حسین دادگر", "داخلی", "ایمنی و بهداشت کار (HSE)", 90),
            ("استاد مریم سلطانی", "خارجی", "ارتباطات و فن بیان", 87),
            ("مهندس امیر نجفی", "داخلی", "اکسل پیشرفته و تحلیل داده", 84),
            ("دکتر بابک شریفی", "خارجی", "قوانین کار و تأمین اجتماعی", 89),
            ("مهندس زهرا امینی", "داخلی", "بهبود مستمر و کایزن", 86),
        };
        var list = new List<HrmLmsInstructor>();
        var i = 1;
        foreach (var r in rows)
            list.Add(new HrmLmsInstructor
            {
                Code = "INS-" + i.ToString("00"), FullName = r.Name, Kind = r.Kind,
                Expertise = r.Expertise, Phone = "021-8800" + (1000 + i * 7), Rating = r.Rating, IsActive = true
            });
        db.HrmLmsInstructors.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ دوره‌ها
    private sealed record CourseSeed(string Code, string Title, string Cat, int Ins, string Kind, string Level,
        decimal Hours, decimal Cost, int Capacity, string? Prereq, string? Comp);

    private static readonly CourseSeed[] CourseData =
    [
        new("LMS-101", "رهبری تیمی برای سرپرستان", "CAT-MNG", 1, "حضوری", "متوسط", 24m, 120000000m, 20, null, "C-LEAD"),
        new("LMS-102", "مهارت‌های حل مسئله و تصمیم‌گیری", "CAT-MNG", 1, "ترکیبی", "متوسط", 16m, 85000000m, 24, null, "C-PROB"),
        new("LMS-103", "کار تیمی و هم‌افزایی سازمانی", "CAT-GEN", 5, "حضوری", "مقدماتی", 12m, 60000000m, 30, null, "C-TEAM"),
        new("LMS-104", "ارتباطات مؤثر و نامه‌نگاری اداری", "CAT-BEH", 5, "حضوری", "مقدماتی", 12m, 55000000m, 28, null, "C-COMM"),
        new("LMS-105", "دانش فنی تخصصی — سطح پیشرفته", "CAT-TEC", 2, "ترکیبی", "پیشرفته", 40m, 220000000m, 16, "LMS-102", "C-TECH"),
        new("LMS-106", "نوآوری، کایزن و بهبود مستمر", "CAT-TEC", 8, "آنلاین", "متوسط", 16m, 90000000m, 25, null, "C-INNO"),
        new("LMS-107", "مشتری‌مداری و تجربهٔ ارباب‌رجوع", "CAT-BEH", 5, "حضوری", "مقدماتی", 12m, 65000000m, 26, null, "C-CUST"),
        new("LMS-108", "تعهد سازمانی و فرهنگ کار", "CAT-GEN", 3, "آنلاین", "مقدماتی", 8m, 40000000m, 40, null, "C-COMMIT"),
        new("LMS-109", "ایمنی و بهداشت کار (HSE) — مقدماتی", "CAT-HSE", 4, "حضوری", "مقدماتی", 16m, 75000000m, 35, null, null),
        new("LMS-110", "اکسل پیشرفته و تحلیل داده", "CAT-IT", 6, "آنلاین", "متوسط", 24m, 110000000m, 22, null, "C-PROB"),
        new("LMS-111", "قوانین کار و تأمین اجتماعی", "CAT-GEN", 7, "حضوری", "متوسط", 12m, 68000000m, 30, null, "C-COMMIT"),
        new("LMS-112", "مدیریت زمان و اولویت‌بندی", "CAT-MNG", 3, "ترکیبی", "مقدماتی", 8m, 45000000m, 32, null, "C-LEAD"),
    ];

    private static async Task<List<HrmLmsCourse>> SeedCoursesAsync(AppDbContext db,
        Dictionary<string, HrmLmsCategory> categories, List<HrmLmsInstructor> instructors, CancellationToken ct)
    {
        var list = new List<HrmLmsCourse>();
        foreach (var c in CourseData)
            list.Add(new HrmLmsCourse
            {
                Code = c.Code, Title = c.Title,
                CategoryId = categories[c.Cat].Id,
                InstructorId = instructors[(c.Ins - 1) % instructors.Count].Id,
                Kind = c.Kind, Level = c.Level, Hours = c.Hours, Cost = c.Cost,
                Capacity = c.Capacity, PrereqCode = c.Prereq, CompetencyCode = c.Comp, IsActive = true
            });
        db.HrmLmsCourses.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ جلسات
    private static async Task SeedSessionsAsync(AppDbContext db, List<HrmLmsCourse> courses, CancellationToken ct)
    {
        string[] rooms = ["سالن آموزش ۱", "سالن آموزش ۲", "کلاس ۱۰۳", "اتاق جلسات", "بستر آنلاین (اسکای‌روم)"];
        var rows = new List<HrmLmsSession>();
        foreach (var c in courses)
        {
            var held = c.Code is "LMS-101" or "LMS-103" or "LMS-104" ? 3 : (c.Code is "LMS-109" or "LMS-112" ? 2 : 1);
            for (var n = 1; n <= 3; n++)
            {
                var month = n == 1 ? 9 : (n == 2 ? 10 : 11);
                rows.Add(new HrmLmsSession
                {
                    CourseId = c.Id, No = n,
                    SessionDate = $"1405/{month:00}/{10 + n * 3:00}",
                    StartTime = n == 2 ? "10:00" : "08:30",
                    EndTime = n == 2 ? "12:00" : "11:00",
                    Room = c.Kind == "آنلاین" ? rooms[4] : rooms[(c.Id + n) % 4],
                    Capacity = c.Capacity,
                    Status = n <= held ? "برگزارشده" : "در انتظار"
                });
            }
        }
        db.HrmLmsSessions.AddRange(rows);
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ ثبت‌نام
    private static async Task<List<HrmLmsEnrollment>> SeedEnrollmentsAsync(AppDbContext db,
        List<HrmLmsCourse> courses, CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        if (persons.Count == 0) return new List<HrmLmsEnrollment>();

        var rows = new List<HrmLmsEnrollment>();
        foreach (var c in courses)
        {
            var take = Math.Min(persons.Count, 4 + (c.Id % 5));
            var picks = persons.OrderBy(_ => Rnd.Next()).Take(take).ToList();
            foreach (var pid in picks)
            {
                var quit = Rnd.Next(100) < 8;                       // ~۸٪ انصراف
                rows.Add(new HrmLmsEnrollment
                {
                    CourseId = c.Id, PersonId = pid,
                    EnrolledDate = $"1405/08/{Rnd.Next(5, 28):00}",
                    Status = quit ? "انصراف" : "در حال گذراندن",
                    Progress = 0, AttendancePercent = 0m,
                    Cost = quit ? 0m : c.Cost,
                    Note = quit ? "انصراف به درخواست کارمند" : null
                });
            }
        }
        db.HrmLmsEnrollments.AddRange(rows);
        await db.SaveChangesAsync(ct);
        return rows;
    }

    // ------------------------------------------------------------ حضور جلسات
    private static async Task SeedAttendancesAsync(AppDbContext db, List<HrmLmsEnrollment> enrollments, CancellationToken ct)
    {
        var sessions = await db.HrmLmsSessions.AsNoTracking().ToListAsync(ct);
        var heldByCourse = sessions.Where(s => s.Status == "برگزارشده")
            .GroupBy(s => s.CourseId)
            .ToDictionary(g => g.Key, g => g.Select(s => s.Id).ToList());

        var rows = new List<HrmLmsAttendance>();
        foreach (var e in enrollments)
        {
            if (e.Status == "انصراف") continue;
            if (!heldByCourse.TryGetValue(e.CourseId, out var sessionIds)) continue;
            foreach (var sid in sessionIds)
            {
                var roll = Rnd.Next(100);
                var status = roll < 84 ? "حاضر" : roll < 92 ? "تاخیر" : roll < 97 ? "غایب" : "مرخصی";
                rows.Add(new HrmLmsAttendance
                {
                    EnrollmentId = e.Id, SessionId = sid, Status = status,
                    MinutesLate = status == "تاخیر" ? Rnd.Next(5, 35) : 0
                });
            }
        }
        db.HrmLmsAttendances.AddRange(rows);
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ آزمون‌ها
    private static async Task<List<HrmLmsExam>> SeedExamsAsync(AppDbContext db, List<HrmLmsCourse> courses, CancellationToken ct)
    {
        var rows = new List<HrmLmsExam>();
        var i = 1;
        foreach (var c in courses)
        {
            rows.Add(new HrmLmsExam
            {
                CourseId = c.Id, Code = "EXM-" + (400 + i),
                Kind = c.Level == "پیشرفته" ? "پروژه" : (i % 3 == 0 ? "عملی" : "کتبی"),
                ExamDate = "1405/09/25", PassScore = 60m, MaxScore = 100m, Weight = 1m
            });
            i++;
        }
        db.HrmLmsExams.AddRange(rows);
        await db.SaveChangesAsync(ct);
        return rows;
    }

    // ------------------------------------------------------------ نتایج آزمون
    private static async Task SeedExamResultsAsync(AppDbContext db, List<HrmLmsExam> exams, CancellationToken ct)
    {
        var enrollments = await db.HrmLmsEnrollments.AsNoTracking()
            .Where(e => e.Status != "انصراف").ToListAsync(ct);
        var examByCourse = exams.ToDictionary(x => x.CourseId, x => x);

        var rows = new List<HrmLmsExamResult>();
        foreach (var e in enrollments)
        {
            if (!examByCourse.TryGetValue(e.CourseId, out var exam)) continue;
            var score = Rnd.Next(100) < 78 ? Rnd.Next(62, 99) : Rnd.Next(35, 61);
            rows.Add(new HrmLmsExamResult
            {
                ExamId = exam.Id, PersonId = e.PersonId, Score = score,
                IsPassed = HrTrainingEngine.IsPassed(score, exam.PassScore), Attempt = 1,
                Note = score < exam.PassScore ? "نیازمند آزمون جبرانی" : null
            });
        }
        db.HrmLmsExamResults.AddRange(rows);
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ بازمحاسبه (موتور)
    private static async Task RecalculateAsync(AppDbContext db, CancellationToken ct)
    {
        var sessions = await db.HrmLmsSessions.AsNoTracking().ToListAsync(ct);
        var attendances = await db.HrmLmsAttendances.AsNoTracking().ToListAsync(ct);
        var exams = await db.HrmLmsExams.AsNoTracking().ToListAsync(ct);
        var results = await db.HrmLmsExamResults.AsNoTracking().ToListAsync(ct);
        var enrollments = await db.HrmLmsEnrollments.ToListAsync(ct);

        var heldByCourse = sessions.Where(s => s.Status == "برگزارشده")
            .GroupBy(s => s.CourseId).ToDictionary(g => g.Key, g => g.Count());
        var examByCourse = exams.GroupBy(x => x.CourseId).ToDictionary(g => g.Key, g => g.First());

        foreach (var e in enrollments)
        {
            if (e.Status == "انصراف") continue;

            var mine = attendances.Where(a => a.EnrollmentId == e.Id).ToList();
            var present = mine.Count(a => a.Status is "حاضر" or "تاخیر");
            var heldCount = heldByCourse.TryGetValue(e.CourseId, out var hc) ? hc : mine.Count;
            e.AttendancePercent = HrTrainingEngine.AttendancePercentOf(present, heldCount);

            var score = 0m;
            if (examByCourse.TryGetValue(e.CourseId, out var exam))
                score = results.Where(r => r.ExamId == exam.Id && r.PersonId == e.PersonId)
                    .Select(r => r.Score).DefaultIfEmpty(0m).Max();

            e.Progress = HrTrainingEngine.ProgressOf(e.AttendancePercent, score, 100m);
            var passed = examByCourse.ContainsKey(e.CourseId) && HrTrainingEngine.IsPassed(score, 60m);
            e.Status = passed && e.AttendancePercent >= 70m ? "تکمیل‌شده" : "در حال گذراندن";
        }
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ مهارت‌ها
    private static async Task SeedSkillsAsync(AppDbContext db, List<HrmLmsCourse> courses, CancellationToken ct)
    {
        var courseById = courses.ToDictionary(c => c.Id, c => c);
        var enrollments = await db.HrmLmsEnrollments.AsNoTracking().ToListAsync(ct);
        var persons = await db.HrmEmpPersons.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);

        var titles = new Dictionary<string, string>
        {
            ["C-LEAD"] = "رهبری و هدایت تیم", ["C-PROB"] = "حل مسئله", ["C-TEAM"] = "کار تیمی",
            ["C-COMM"] = "ارتباطات مؤثر", ["C-TECH"] = "دانش فنی تخصصی", ["C-INNO"] = "نوآوری و بهبود",
            ["C-CUST"] = "مشتری‌مداری", ["C-COMMIT"] = "تعهد سازمانی",
        };

        var rows = new List<HrmLmsSkill>();
        var seen = new HashSet<(int Person, string Code)>();
        foreach (var e in enrollments.Where(e => e.Status == "تکمیل‌شده"))
        {
            if (!courseById.TryGetValue(e.CourseId, out var course)) continue;
            if (string.IsNullOrEmpty(course.CompetencyCode)) continue;
            if (!seen.Add((e.PersonId, course.CompetencyCode))) continue;

            rows.Add(new HrmLmsSkill
            {
                PersonId = e.PersonId, SkillCode = course.CompetencyCode,
                Title = titles.TryGetValue(course.CompetencyCode, out var t) ? t : course.Title,
                Level = HrTrainingEngine.SkillLevelOf(e.Progress),
                Source = "آموزش", CertifiedDate = "1405/09/30",
                ExpiryDate = "1408/09/30"
            });
        }

        // پایهٔ مهارت برای کسانی که هنوز دورهٔ تکمیل‌شده ندارند (ارزیابی فاز ۵)
        var assessed = await db.HrmPrfPersonCompetencies.AsNoTracking().ToListAsync(ct);
        foreach (var pid in persons)
        {
            if (rows.Any(r => r.PersonId == pid)) continue;
            foreach (var pc in assessed.Where(a => a.PersonId == pid).Take(2))
            {
                if (!seen.Add((pid, pc.CompetencyCode))) continue;
                rows.Add(new HrmLmsSkill
                {
                    PersonId = pid, SkillCode = pc.CompetencyCode,
                    Title = titles.TryGetValue(pc.CompetencyCode, out var t2) ? t2 : pc.CompetencyCode,
                    Level = Math.Max(1, pc.CurrentLevel), Source = "ارزیابی",
                    CertifiedDate = pc.AssessedAt, ExpiryDate = null
                });
            }
        }

        if (rows.Count == 0) return;
        db.HrmLmsSkills.AddRange(rows);
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ برنامهٔ توسعه فردی
    private static async Task SeedPlansAsync(AppDbContext db, List<HrmLmsCourse> courses, CancellationToken ct)
    {
        var gaps = await db.HrmPrfPersonCompetencies.AsNoTracking()
            .Where(x => x.CurrentLevel < x.TargetLevel)
            .OrderBy(x => x.PersonId).ThenBy(x => x.CompetencyCode)
            .ToListAsync(ct);
        if (gaps.Count == 0) return;

        var titles = new Dictionary<string, string>
        {
            ["C-LEAD"] = "رهبری و هدایت تیم", ["C-PROB"] = "حل مسئله", ["C-TEAM"] = "کار تیمی",
            ["C-COMM"] = "ارتباطات مؤثر", ["C-TECH"] = "دانش فنی تخصصی", ["C-INNO"] = "نوآوری و بهبود",
            ["C-CUST"] = "مشتری‌مداری", ["C-COMMIT"] = "تعهد سازمانی",
        };
        var courseByComp = courses.Where(c => !string.IsNullOrEmpty(c.CompetencyCode))
            .GroupBy(c => c.CompetencyCode!).ToDictionary(g => g.Key, g => g.First());

        var rows = new List<HrmLmsPlan>();
        foreach (var g in gaps.GroupBy(x => x.PersonId))
        {
            foreach (var pc in g.Take(3))
            {
                var gap = HrTrainingEngine.GapOf(pc.CurrentLevel, pc.TargetLevel);
                var compTitle = titles.TryGetValue(pc.CompetencyCode, out var ct2) ? ct2 : pc.CompetencyCode;
                courseByComp.TryGetValue(pc.CompetencyCode, out var course);
                var done = Rnd.Next(100) < 35;
                rows.Add(new HrmLmsPlan
                {
                    PersonId = pc.PersonId, CompetencyCode = pc.CompetencyCode,
                    CourseId = course?.Id, NeedGap = gap,
                    Title = $"ارتقای «{compTitle}» از سطح {pc.CurrentLevel} به {pc.TargetLevel}",
                    TargetDate = done ? "1405/09/30" : "1406/03/29",
                    Status = done ? "تکمیل‌شده" : (Rnd.Next(100) < 12 ? "متوقف" : "در جریان"),
                    Owner = course?.Kind == "آنلاین" ? "واحد آموزش" : "مدیر منابع انسانی",
                    Progress = done ? 100 : Rnd.Next(15, 85)
                });
            }
        }
        if (rows.Count == 0) return;
        db.HrmLmsPlans.AddRange(rows);
        await db.SaveChangesAsync(ct);
    }
}
