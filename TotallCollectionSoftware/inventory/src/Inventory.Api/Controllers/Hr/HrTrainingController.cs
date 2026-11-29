using Inventory.Api.Data;
using Inventory.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers;

/// <summary>
/// فاز ۶ منابع انسانی — آموزش و توسعه (جدول‌های Hrm_LMS_*).
/// ورودی از فاز ۵ (شکاف شایستگی) و فاز ۲ (پرسنل)؛ همهٔ محاسبات پیشرفت/قبولی از
/// <see cref="HrTrainingEngine"/> می‌آید. در پایان، نقشهٔ راه پروژه (انجام‌شده/باقی‌مانده)
/// هم از همین کنترلر سرو می‌شود تا صفحه و پیش‌نمایش یک منبع داده داشته باشند.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class HrTrainingController : RbacControllerBase
{
    private readonly AppDbContext _db;
    public HrTrainingController(AppDbContext db) : base(db) => _db = db;

    /// <summary>نوشتن در آموزش: مجوز «منابع انسانی اصلی» یا هستهٔ HR قدیمی.</summary>
    private async Task<IActionResult?> DenyWriteAsync(string action)
    {
        if (await ForbiddenUnlessAnyAsync("HrMain", action, "Manage") is null) return null;
        return await ForbiddenUnlessAnyAsync("HrCore", action, "Manage");
    }

    private static string? Cl(string? v, int max)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var t = v.Trim();
        return t.Length <= max ? t : t[..max];
    }

    private static bool IsJalaliDate(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return false;
        var parts = v.Trim().Split('/');
        return parts.Length == 3
               && parts[0].Length == 4 && int.TryParse(parts[0], out var y) && y is >= 1300 and <= 1500
               && int.TryParse(parts[1], out var m) && m is >= 1 and <= 12
               && int.TryParse(parts[2], out var d) && d is >= 1 and <= 31;
    }

    private static bool IsClock(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return false;
        var parts = v.Trim().Split(':');
        return parts.Length == 2 && int.TryParse(parts[0], out var h) && h is >= 0 and <= 23
               && int.TryParse(parts[1], out var mi) && mi is >= 0 and <= 59;
    }

    private static string Clock(string v)
    {
        var p = v.Trim().Split(':');
        return $"{int.Parse(p[0]):00}:{int.Parse(p[1]):00}";
    }

    private Task<bool> PersonExistsAsync(int personId, CancellationToken ct)
        => _db.HrmEmpPersons.AnyAsync(x => x.Id == personId, ct);

    // ------------------------------------------------------------------ خلاصه
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var courses = await _db.HrmLmsCourses.AsNoTracking().ToListAsync(ct);
        var enrollments = await _db.HrmLmsEnrollments.AsNoTracking().ToListAsync(ct);
        var sessions = await _db.HrmLmsSessions.AsNoTracking().ToListAsync(ct);
        var results = await _db.HrmLmsExamResults.AsNoTracking().ToListAsync(ct);
        var plans = await _db.HrmLmsPlans.AsNoTracking().ToListAsync(ct);
        var gaps = await _db.HrmPrfPersonCompetencies.AsNoTracking()
            .Where(x => x.CurrentLevel < x.TargetLevel).ToListAsync(ct);
        var skills = await _db.HrmLmsSkills.AsNoTracking().ToListAsync(ct);
        var categories = await _db.HrmLmsCategories.AsNoTracking().ToListAsync(ct);

        if (courses.Count == 0) return Ok(new { hasData = false });

        var active = enrollments.Where(e => e.Status != "انصراف").ToList();
        var finished = active.Where(e => e.Status == "تکمیل‌شده").ToList();
        var passed = results.Count(r => r.IsPassed);

        var coveredGaps = plans.Count(p => p.Status == "تکمیل‌شده");
        var hoursByCourse = courses.ToDictionary(c => c.Id, c => c.Hours);

        return Ok(new
        {
            hasData = true,
            year = 1405,
            courses = new { total = courses.Count, active = courses.Count(c => c.IsActive) },
            sessions = new { total = sessions.Count, held = sessions.Count(s => s.Status == "برگزارشده") },
            enrollments = new
            {
                total = enrollments.Count,
                active = active.Count,
                completed = finished.Count,
                canceled = enrollments.Count(e => e.Status == "انصراف"),
                avgProgress = active.Count == 0 ? 0 : Math.Round(active.Average(e => e.Progress), 1),
                avgAttendance = active.Count == 0 ? 0 : Math.Round(active.Average(e => e.AttendancePercent), 1)
            },
            exams = new
            {
                total = results.Count,
                passed,
                failed = results.Count - passed,
                passRate = results.Count == 0 ? 0 : Math.Round((decimal)passed * 100m / results.Count, 1),
                avgScore = results.Count == 0 ? 0 : Math.Round(results.Average(r => r.Score), 1)
            },
            competency = new
            {
                gaps = gaps.Count,
                covered = coveredGaps,
                coverage = HrTrainingEngine.CoveragePercent(coveredGaps, gaps.Count),
                skills = skills.Count,
                avgLevel = skills.Count == 0 ? 0 : Math.Round(skills.Average(s => (double)s.Level), 2)
            },
            plans = new
            {
                total = plans.Count,
                inProgress = plans.Count(p => p.Status == "در جریان"),
                completed = plans.Count(p => p.Status == "تکمیل‌شده"),
                stopped = plans.Count(p => p.Status == "متوقف")
            },
            cost = new
            {
                total = HrTrainingEngine.TotalCost(enrollments),
                hoursPerPerson = HrTrainingEngine.HoursPerPerson(enrollments, hoursByCourse)
            },
            categories = categories.OrderBy(c => c.SortNo)
                .Select(c => new
                {
                    c.Code, c.Title, c.Kind,
                    courses = courses.Count(x => x.CategoryId == c.Id),
                    enrollments = active.Count(e => courses.Any(x => x.Id == e.CourseId && x.CategoryId == c.Id))
                }).ToList()
        });
    }

    // ------------------------------------------------------------------ دوره‌ها
    [HttpGet("courses")]
    public async Task<IActionResult> Courses([FromQuery] int? categoryId, [FromQuery] string? q,
        [FromQuery] string? kind, CancellationToken ct = default)
    {
        var query = _db.HrmLmsCourses.AsNoTracking().AsQueryable();
        if (categoryId is > 0) query = query.Where(c => c.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(kind)) query = query.Where(c => c.Kind == kind);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var needle = q.Trim();
            query = query.Where(c => c.Title.Contains(needle) || c.Code.Contains(needle));
        }

        var courses = await query.OrderBy(c => c.Code).ToListAsync(ct);
        var categories = await _db.HrmLmsCategories.AsNoTracking().ToListAsync(ct);
        var instructors = await _db.HrmLmsInstructors.AsNoTracking().ToListAsync(ct);
        var sessions = await _db.HrmLmsSessions.AsNoTracking().ToListAsync(ct);
        var enrollments = await _db.HrmLmsEnrollments.AsNoTracking().ToListAsync(ct);

        var rows = courses.Select(c =>
        {
            var enr = enrollments.Where(e => e.CourseId == c.Id && e.Status != "انصراف").ToList();
            return new
            {
                c.Id, c.Code, c.Title, c.Kind, c.Level, c.Hours, c.Cost, c.Capacity,
                c.CompetencyCode, c.PrereqCode,
                category = categories.FirstOrDefault(x => x.Id == c.CategoryId)?.Title,
                instructor = instructors.FirstOrDefault(x => x.Id == c.InstructorId)?.FullName,
                sessions = sessions.Count(s => s.CourseId == c.Id),
                held = sessions.Count(s => s.CourseId == c.Id && s.Status == "برگزارشده"),
                enrolled = enr.Count,
                completed = enr.Count(e => e.Status == "تکمیل‌شده"),
                avgProgress = enr.Count == 0 ? 0 : Math.Round(enr.Average(e => e.Progress), 1),
                fillPercent = c.Capacity == 0 ? 0 : (int)Math.Round(enr.Count * 100m / c.Capacity)
            };
        }).ToList();

        return Ok(new { count = rows.Count, rows });
    }

    // ------------------------------------------------------------------ جلسات
    [HttpGet("sessions")]
    public async Task<IActionResult> Sessions([FromQuery] int? courseId, CancellationToken ct)
    {
        var courses = await _db.HrmLmsCourses.AsNoTracking().ToListAsync(ct);
        var query = _db.HrmLmsSessions.AsNoTracking().AsQueryable();
        if (courseId is > 0) query = query.Where(s => s.CourseId == courseId);
        var sessions = await query.OrderBy(s => s.SessionDate).ThenBy(s => s.No).ToListAsync(ct);
        var attendances = await _db.HrmLmsAttendances.AsNoTracking().ToListAsync(ct);
        var enrollments = await _db.HrmLmsEnrollments.AsNoTracking().ToListAsync(ct);

        var rows = sessions.Select(s =>
        {
            var course = courses.FirstOrDefault(c => c.Id == s.CourseId);
            var enrolled = enrollments.Count(e => e.CourseId == s.CourseId && e.Status != "انصراف");
            var present = attendances.Count(a => a.SessionId == s.Id && a.Status is "حاضر" or "تاخیر");
            var recorded = attendances.Count(a => a.SessionId == s.Id);
            return new
            {
                s.Id, s.No, s.SessionDate, s.StartTime, s.EndTime, s.Room, s.Status, courseId = s.CourseId,
                courseCode = course?.Code, courseTitle = course?.Title,
                enrolled, present,
                presentRate = recorded == 0 ? 0 : Math.Round((decimal)present * 100m / recorded, 1)
            };
        }).ToList();

        return Ok(new { count = rows.Count, rows });
    }

    // ------------------------------------------------------------------ ثبت‌نام‌ها
    [HttpGet("enrollments")]
    public async Task<IActionResult> Enrollments([FromQuery] int? courseId, [FromQuery] string? status,
        [FromQuery] string? q, CancellationToken ct = default)
    {
        var query = from e in _db.HrmLmsEnrollments.AsNoTracking()
                    join p in _db.HrmEmpPersons.AsNoTracking() on e.PersonId equals p.Id
                    join c in _db.HrmLmsCourses.AsNoTracking() on e.CourseId equals c.Id
                    select new
                    {
                        e.Id, e.PersonId, e.CourseId, e.EnrolledDate, e.Status, e.Progress,
                        e.AttendancePercent, e.Cost, p.PersonnelCode, p.FirstName, p.LastName,
                        courseCode = c.Code, courseTitle = c.Title, courseHours = c.Hours,
                        c.CompetencyCode
                    };

        if (courseId is > 0) query = query.Where(x => x.CourseId == courseId);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var needle = q.Trim();
            query = query.Where(x => x.FirstName.Contains(needle) || x.LastName.Contains(needle)
                || x.PersonnelCode.Contains(needle) || x.courseTitle.Contains(needle));
        }

        var rows = await query.OrderByDescending(x => x.Progress).ThenBy(x => x.LastName).Take(400).ToListAsync(ct);
        return Ok(new
        {
            count = rows.Count,
            avgProgress = rows.Count == 0 ? 0 : Math.Round(rows.Average(x => x.Progress), 1),
            totalCost = rows.Sum(x => x.Cost),
            rows
        });
    }

    // ------------------------------------------------------------------ آزمون‌ها
    [HttpGet("exams")]
    public async Task<IActionResult> Exams(CancellationToken ct)
    {
        var exams = await _db.HrmLmsExams.AsNoTracking().ToListAsync(ct);
        var results = await _db.HrmLmsExamResults.AsNoTracking().ToListAsync(ct);
        var courses = await _db.HrmLmsCourses.AsNoTracking().ToListAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking()
            .Select(p => new { p.Id, p.PersonnelCode, p.FirstName, p.LastName }).ToListAsync(ct);

        var rows = exams.Select(x =>
        {
            var mine = results.Where(r => r.ExamId == x.Id).ToList();
            var pass = mine.Count(r => r.IsPassed);
            var detail = mine.OrderBy(r => r.Attempt).Select(r =>
            {
                var p = persons.FirstOrDefault(z => z.Id == r.PersonId);
                return new
                {
                    r.Id, r.PersonId, r.Attempt, r.Score, r.IsPassed,
                    personnelCode = p?.PersonnelCode,
                    personName = p == null ? "—" : ((p.FirstName ?? "") + " " + (p.LastName ?? "")).Trim()
                };
            }).ToList();
            return new
            {
                results = detail,
                x.Id, x.Code, x.Kind, x.ExamDate, x.PassScore, x.MaxScore,
                courseCode = courses.FirstOrDefault(c => c.Id == x.CourseId)?.Code,
                courseTitle = courses.FirstOrDefault(c => c.Id == x.CourseId)?.Title,
                participants = mine.Count,
                passed = pass,
                failed = mine.Count - pass,
                passRate = mine.Count == 0 ? 0 : Math.Round((decimal)pass * 100m / mine.Count, 1),
                avgScore = mine.Count == 0 ? 0 : Math.Round(mine.Average(r => r.Score), 1)
            };
        }).OrderByDescending(x => x.participants).ToList();

        return Ok(new { count = rows.Count, rows });
    }

    // ------------------------------------------------------------------ حذف یک نمرهٔ آزمون
    [HttpDelete("exams/{id:int}/results/{resultId:int}")]
    public async Task<IActionResult> DeleteResult(int id, int resultId, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmLmsExamResults.FirstOrDefaultAsync(r => r.Id == resultId && r.ExamId == id, ct);
        if (row == null) return NotFound(new { message = "نمرهٔ آزمون یافت نشد." });
        var exam = await _db.HrmLmsExams.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        var personId = row.PersonId;
        _db.HrmLmsExamResults.Remove(row);
        await _db.SaveChangesAsync(ct);

        var enrollment = exam == null ? null : await _db.HrmLmsEnrollments
            .FirstOrDefaultAsync(e => e.CourseId == exam.CourseId && e.PersonId == personId, ct);
        if (enrollment != null) await RecalcEnrollmentAsync(enrollment.Id, ct);

        return Ok(new { deleted = resultId, message = "نمرهٔ آزمون حذف شد." });
    }

    // ------------------------------------------------------------------ مهارت‌ها
    [HttpGet("skills")]
    public async Task<IActionResult> Skills([FromQuery] string? q, CancellationToken ct)
    {
        var query = from s in _db.HrmLmsSkills.AsNoTracking()
                    join p in _db.HrmEmpPersons.AsNoTracking() on s.PersonId equals p.Id
                    select new
                    {
                        s.Id, s.PersonId, s.SkillCode, s.Title, s.Level, s.Source, s.CertifiedDate, s.ExpiryDate,
                        p.PersonnelCode, p.FirstName, p.LastName
                    };
        if (!string.IsNullOrWhiteSpace(q))
        {
            var needle = q.Trim();
            query = query.Where(x => x.Title.Contains(needle) || x.LastName.Contains(needle));
        }
        var rows = await query.OrderByDescending(x => x.Level).ThenBy(x => x.LastName).Take(400).ToListAsync(ct);
        var byCode = rows.GroupBy(r => new { r.SkillCode, r.Title })
            .Select(g => new
            {
                g.Key.SkillCode, g.Key.Title,
                persons = g.Count(),
                avgLevel = Math.Round(g.Average(x => (double)x.Level), 2),
                level5 = g.Count(x => x.Level >= 5)
            }).OrderByDescending(x => x.persons).ToList();

        return Ok(new { count = rows.Count, rows, byCode });
    }

    // ------------------------------------------------------------------ شکاف شایستگی
    [HttpGet("gaps")]
    public async Task<IActionResult> Gaps(CancellationToken ct)
    {
        var gaps = await _db.HrmPrfPersonCompetencies.AsNoTracking()
            .Where(x => x.CurrentLevel < x.TargetLevel).ToListAsync(ct);
        var competencies = await _db.HrmPrfCompetencies.AsNoTracking().ToListAsync(ct);
        var courses = await _db.HrmLmsCourses.AsNoTracking().ToListAsync(ct);
        var plans = await _db.HrmLmsPlans.AsNoTracking().ToListAsync(ct);

        var rows = gaps.GroupBy(g => g.CompetencyCode).Select(g =>
        {
            var comp = competencies.FirstOrDefault(c => c.Code == g.Key);
            var course = courses.FirstOrDefault(c => c.CompetencyCode == g.Key);
            var covered = plans.Count(p => p.CompetencyCode == g.Key && p.Status == "تکمیل‌شده");
            return new
            {
                code = g.Key,
                title = comp?.Title ?? g.Key,
                category = comp?.Category,
                requiredLevel = comp?.RequiredLevel ?? 0,
                persons = g.Select(x => x.PersonId).Distinct().Count(),
                avgGap = Math.Round(g.Average(x => (double)(x.TargetLevel - x.CurrentLevel)), 2),
                courseCode = course?.Code,
                courseTitle = course?.Title,
                covered,
                coverage = HrTrainingEngine.CoveragePercent(covered, g.Select(x => x.PersonId).Distinct().Count())
            };
        }).OrderByDescending(x => x.persons).ToList();

        return Ok(new { count = rows.Count, rows });
    }

    // ------------------------------------------------------------------ برنامه‌های توسعه
    [HttpGet("plans")]
    public async Task<IActionResult> Plans([FromQuery] string? status, CancellationToken ct)
    {
        var query = from p in _db.HrmLmsPlans.AsNoTracking()
                    join e in _db.HrmEmpPersons.AsNoTracking() on p.PersonId equals e.Id
                    join c in _db.HrmLmsCourses.AsNoTracking() on p.CourseId equals c.Id into gc
                    from c in gc.DefaultIfEmpty()
                    select new
                    {
                        p.Id, p.PersonId, p.CompetencyCode, p.NeedGap, p.Title, p.TargetDate, p.Status,
                        p.Owner, p.Progress, e.PersonnelCode, e.FirstName, e.LastName,
                        courseCode = c == null ? null : c.Code,
                        courseTitle = c == null ? null : c.Title
                    };
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        var rows = await query.OrderByDescending(x => x.Progress).Take(400).ToListAsync(ct);
        return Ok(new
        {
            count = rows.Count,
            inProgress = rows.Count(x => x.Status == "در جریان"),
            completed = rows.Count(x => x.Status == "تکمیل‌شده"),
            rows
        });
    }

    // ------------------------------------------------------------------ پروندهٔ آموزش یک نفر
    [HttpGet("person/{id:int}")]
    public async Task<IActionResult> Person(int id, CancellationToken ct)
    {
        var person = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (person == null) return NotFound(new { message = "پرسنل یافت نشد." });

        var enrollments = await (
            from e in _db.HrmLmsEnrollments.AsNoTracking()
            where e.PersonId == id
            join c in _db.HrmLmsCourses.AsNoTracking() on e.CourseId equals c.Id
            join ins in _db.HrmLmsInstructors.AsNoTracking() on (int?)c.InstructorId equals ins.Id into gi
            from ins in gi.DefaultIfEmpty()
            select new
            {
                e.Id, c.Code, courseTitle = c.Title, c.Hours, c.Level, e.Status, e.Progress,
                e.AttendancePercent, e.EnrolledDate,
                instructor = ins == null ? null : ins.FullName
            }).OrderByDescending(x => x.Progress).ToListAsync(ct);

        var results = await (
            from r in _db.HrmLmsExamResults.AsNoTracking()
            where r.PersonId == id
            join x in _db.HrmLmsExams.AsNoTracking() on r.ExamId equals x.Id
            join c in _db.HrmLmsCourses.AsNoTracking() on x.CourseId equals c.Id
            select new { x.Code, courseTitle = c.Title, x.Kind, r.Score, r.IsPassed, x.PassScore, x.MaxScore })
            .ToListAsync(ct);

        var skills = await _db.HrmLmsSkills.AsNoTracking().Where(x => x.PersonId == id)
            .OrderByDescending(x => x.Level).ToListAsync(ct);
        var plans = await _db.HrmLmsPlans.AsNoTracking().Where(x => x.PersonId == id)
            .OrderBy(x => x.TargetDate).ToListAsync(ct);

        return Ok(new
        {
            person = new { person.Id, person.PersonnelCode, person.FirstName, person.LastName },
            enrollments,
            results,
            skills,
            plans,
            summary = new
            {
                courses = enrollments.Count(e => e.Status != "انصراف"),
                hours = enrollments.Where(e => e.Status != "انصراف").Sum(e => e.Hours),
                completed = enrollments.Count(e => e.Status == "تکمیل‌شده"),
                avgProgress = enrollments.Count == 0 ? 0 : Math.Round(enrollments.Average(e => e.Progress), 1),
                passed = results.Count(r => r.IsPassed),
                skills = skills.Count,
                openPlans = plans.Count(p => p.Status != "تکمیل‌شده")
            }
        });
    }

    // ------------------------------------------------------------------ نقشهٔ راه (مشترک با فاز ۷)
    [HttpGet("roadmap")]
    public async Task<IActionResult> Roadmap(CancellationToken ct) => Ok(await HrRoadmapService.BuildAsync(_db, ct));

    // ------------------------------------------------------------------ ثبت‌نام جدید
    [HttpPost("enrollments")]
    public async Task<IActionResult> Enroll([FromBody] EnrollInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.Date != null && !string.IsNullOrWhiteSpace(input.Date) && !IsJalaliDate(input.Date))
            return BadRequest(new { message = "تاریخ ثبت‌نام باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        var course = await _db.HrmLmsCourses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CourseId, ct);
        if (course == null) return NotFound(new { message = "دوره یافت نشد." });
        if (!await _db.HrmEmpPersons.AnyAsync(p => p.Id == input.PersonId, ct))
            return NotFound(new { message = "پرسنل یافت نشد." });

        var exists = await _db.HrmLmsEnrollments.AnyAsync(e => e.CourseId == input.CourseId
            && e.PersonId == input.PersonId && e.Status != "انصراف", ct);
        if (exists) return BadRequest(new { message = "این پرسنل قبلاً در دوره ثبت‌نام شده است." });

        var taken = await _db.HrmLmsEnrollments.CountAsync(e => e.CourseId == input.CourseId && e.Status != "انصراف", ct);
        if (course.Capacity > 0 && taken >= course.Capacity)
            return BadRequest(new { message = "ظرفیت دوره تکمیل است." });

        var row = new HrmLmsEnrollment
        {
            CourseId = course.Id, PersonId = input.PersonId,
            EnrolledDate = string.IsNullOrWhiteSpace(input.Date) ? "1405/09/01" : input.Date!,
            Status = "در حال گذراندن", Progress = 0, AttendancePercent = 0m, Cost = course.Cost,
            Note = input.Note
        };
        _db.HrmLmsEnrollments.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { id = row.Id, message = "ثبت‌نام انجام شد." });
    }

    // ------------------------------------------------------------------ ثبت حضور جلسه
    [HttpPost("attendance")]
    public async Task<IActionResult> Attendance([FromBody] AttendanceInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (!AttStatuses.Contains(input.Status))
            return BadRequest(new { message = "وضعیت حضور باید «حاضر»، «غایب»، «تاخیر» یا «مرخصی» باشد." });
        if (input.MinutesLate is < 0 or > 600)
            return BadRequest(new { message = "دقیقهٔ تاخیر باید بین ۰ تا ۶۰۰ باشد." });
        var row = await _db.HrmLmsAttendances.FirstOrDefaultAsync(a => a.EnrollmentId == input.EnrollmentId
            && a.SessionId == input.SessionId, ct);
        if (row == null)
        {
            row = new HrmLmsAttendance { EnrollmentId = input.EnrollmentId, SessionId = input.SessionId };
            _db.HrmLmsAttendances.Add(row);
        }
        row.Status = input.Status;
        row.MinutesLate = input.Status == "تاخیر" ? Math.Max(0, input.MinutesLate) : 0;
        await _db.SaveChangesAsync(ct);
        await RecalcEnrollmentAsync(input.EnrollmentId, ct);
        return Ok(new { message = "حضور ثبت شد." });
    }

    // ------------------------------------------------------------------ ثبت نتیجهٔ آزمون
    [HttpPost("exams/{id:int}/results")]
    public async Task<IActionResult> AddResult(int id, [FromBody] ResultInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.Attempt is < 1 or > 10)
            return BadRequest(new { message = "نوبت آزمون باید بین ۱ تا ۱۰ باشد." });
        var exam = await _db.HrmLmsExams.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (exam == null) return NotFound(new { message = "آزمون یافت نشد." });
        if (input.Score < 0 || input.Score > exam.MaxScore)
            return BadRequest(new { message = "نمره باید بین ۰ و " + exam.MaxScore + " باشد." });

        var row = await _db.HrmLmsExamResults.FirstOrDefaultAsync(r => r.ExamId == id
            && r.PersonId == input.PersonId && r.Attempt == input.Attempt, ct);
        if (row == null)
        {
            row = new HrmLmsExamResult { ExamId = id, PersonId = input.PersonId, Attempt = input.Attempt };
            _db.HrmLmsExamResults.Add(row);
        }
        row.Score = input.Score;
        row.IsPassed = HrTrainingEngine.IsPassed(input.Score, exam.PassScore);
        row.Note = input.Note;
        await _db.SaveChangesAsync(ct);

        var enrollment = await _db.HrmLmsEnrollments.FirstOrDefaultAsync(e => e.CourseId == exam.CourseId
            && e.PersonId == input.PersonId, ct);
        if (enrollment != null) await RecalcEnrollmentAsync(enrollment.Id, ct);

        return Ok(new
        {
            message = row.IsPassed ? "نتیجه ثبت شد — قبول." : "نتیجه ثبت شد — نیازمند آزمون جبرانی.",
            scorePercent = HrTrainingEngine.ScorePercentOf(input.Score, exam.MaxScore),
            grade = HrTrainingEngine.GradeOfExam(HrTrainingEngine.ScorePercentOf(input.Score, exam.MaxScore))
        });
    }

    // ------------------------------------------------------------------ برنامهٔ توسعه
    [HttpPost("plans")]
    public async Task<IActionResult> AddPlan([FromBody] PlanInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (!await _db.HrmEmpPersons.AnyAsync(p => p.Id == input.PersonId, ct))
            return NotFound(new { message = "پرسنل یافت نشد." });
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title!.Trim().Length < 3)
            return BadRequest(new { message = "عنوان برنامهٔ توسعه الزامی است (حداقل ۳ نویسه)." });
        if (input.NeedGap < 0 || input.NeedGap > 100)
            return BadRequest(new { message = "شکاف نیاز باید بین ۰ تا ۱۰۰ باشد." });
        if (!string.IsNullOrWhiteSpace(input.TargetDate) && !IsJalaliDate(input.TargetDate))
            return BadRequest(new { message = "تاریخ هدف باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        if (!string.IsNullOrWhiteSpace(input.CompetencyCode)
            && !await _db.HrmPrfCompetencies.AnyAsync(c => c.Code == input.CompetencyCode!.Trim(), ct))
            return BadRequest(new { message = "کد شایستگی هدف در فرهنگ شایستگی (فاز ۵) وجود ندارد." });
        if (input.CourseId is > 0 && !await _db.HrmLmsCourses.AnyAsync(c => c.Id == input.CourseId, ct))
            return BadRequest(new { message = "دورهٔ انتخابی معتبر نیست." });

        var row = new HrmLmsPlan
        {
            PersonId = input.PersonId, CompetencyCode = input.CompetencyCode, CourseId = input.CourseId,
            NeedGap = input.NeedGap, Title = input.Title,
            TargetDate = string.IsNullOrWhiteSpace(input.TargetDate) ? "1406/03/29" : input.TargetDate!,
            Status = "در جریان", Owner = input.Owner, Progress = 0
        };
        _db.HrmLmsPlans.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { id = row.Id, message = "برنامهٔ توسعه ثبت شد." });
    }

    // ------------------------------------------------------------------ به‌روزرسانی پیشرفت برنامه
    [HttpPost("plans/{id:int}/progress")]
    public async Task<IActionResult> PlanProgress(int id, [FromBody] ProgressInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmLmsPlans.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (row == null) return NotFound(new { message = "برنامه یافت نشد." });
        row.Progress = Math.Clamp(input.Percent, 0, 100);
        row.Status = row.Progress >= 100 ? "تکمیل‌شده" : "در جریان";
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "پیشرفت برنامه به‌روزرسانی شد.", row.Progress, row.Status });
    }

    // ------------------------------------------------------------------ کمکی
    private static readonly string[] EnrollStatuses = { "در حال گذراندن", "تکمیل‌شده", "انصراف" };
    private static readonly string[] AttStatuses = { "حاضر", "غایب", "تاخیر", "مرخصی" };
    private static readonly string[] CourseKinds = { "حضوری", "آنلاین", "ترکیبی" };
    private static readonly string[] CourseLevels = { "مقدماتی", "متوسط", "پیشرفته" };
    private static readonly string[] SessionStatuses = { "در انتظار", "برگزارشده", "لغو" };
    private static readonly string[] ExamKinds = { "کتبی", "عملی", "پروژه" };
    private static readonly string[] SkillSources = { "آموزش", "آزمون", "سابقه", "گواهی" };
    private static readonly string[] PlanStatuses2 = { "در جریان", "تکمیل‌شده", "متوقف" };
    private static readonly string[] InstructorKinds = { "داخلی", "خارجی" };

    /// <summary>فهرست‌های کمکی فرم‌ها (دسته، مدرس، دوره، شایستگی و پرسنل) — یک درخواست به‌جای پنج تا.</summary>
    [HttpGet("lookups")]
    public async Task<IActionResult> Lookups(CancellationToken ct)
    {
        var categories = await _db.HrmLmsCategories.AsNoTracking().OrderBy(x => x.SortNo)
            .Select(x => new { x.Id, x.Code, x.Title, x.Kind, x.IsActive }).ToListAsync(ct);
        var instructors = await _db.HrmLmsInstructors.AsNoTracking().OrderBy(x => x.FullName)
            .Select(x => new { x.Id, x.Code, x.FullName, x.Kind, x.Expertise, x.Rating, x.IsActive }).ToListAsync(ct);
        var courses = await _db.HrmLmsCourses.AsNoTracking().OrderBy(x => x.Code)
            .Select(x => new { x.Id, x.Code, x.Title, x.Capacity, x.Hours }).ToListAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.PersonnelCode)
            .Select(p => new { p.Id, p.PersonnelCode, p.FirstName, p.LastName }).ToListAsync(ct);
        var competencies = await _db.HrmPrfCompetencies.AsNoTracking().OrderBy(x => x.Code)
            .Select(x => new { x.Code, x.Title, x.RequiredLevel }).ToListAsync(ct);
        return Ok(new { categories, instructors, courses, persons, competencies,
            courseKinds = CourseKinds, courseLevels = CourseLevels, sessionStatuses = SessionStatuses,
            examKinds = ExamKinds, skillSources = SkillSources, instructorKinds = InstructorKinds,
            enrollStatuses = EnrollStatuses, attendanceStatuses = AttStatuses, planStatuses = PlanStatuses2 });
    }

    private async Task RecalcEnrollmentAsync(int enrollmentId, CancellationToken ct)
    {
        var e = await _db.HrmLmsEnrollments.FirstOrDefaultAsync(x => x.Id == enrollmentId, ct);
        if (e == null) return;

        var heldIds = await _db.HrmLmsSessions.AsNoTracking()
            .Where(s => s.CourseId == e.CourseId && s.Status == "برگزارشده")
            .Select(s => s.Id).ToListAsync(ct);
        var mine = await _db.HrmLmsAttendances.AsNoTracking()
            .Where(a => a.EnrollmentId == e.Id).ToListAsync(ct);

        var present = mine.Count(a => a.Status is "حاضر" or "تاخیر");
        var heldCount = heldIds.Count == 0 ? mine.Count : heldIds.Count;
        e.AttendancePercent = HrTrainingEngine.AttendancePercentOf(present, heldCount);

        var exam = await _db.HrmLmsExams.AsNoTracking().FirstOrDefaultAsync(x => x.CourseId == e.CourseId, ct);
        // ⚠️ `Select(...).DefaultIfEmpty(0m).MaxAsync()` روی SQLite ترجمه نمی‌شد و باعث ۴۰۰ می‌شد
        // («The LINQ expression ... could not be translated»). حداکثر نمره در حافظه گرفته می‌شود.
        var score = 0m;
        if (exam != null)
        {
            var scores = await _db.HrmLmsExamResults.AsNoTracking()
                .Where(r => r.ExamId == exam.Id && r.PersonId == e.PersonId)
                .Select(r => r.Score).ToListAsync(ct);
            score = scores.Count == 0 ? 0m : scores.Max();
        }

        e.Progress = HrTrainingEngine.ProgressOf(e.AttendancePercent, score, 100m);
        var passed = exam != null && HrTrainingEngine.IsPassed(score, exam.PassScore);
        e.Status = passed && e.AttendancePercent >= 70m ? "تکمیل‌شده" : "در حال گذراندن";
        await _db.SaveChangesAsync(ct);
    }

    public sealed record EnrollInput(int CourseId, int PersonId, string? Date, string? Note);
    public sealed record AttendanceInput(int EnrollmentId, int SessionId, string Status, int MinutesLate);
    public sealed record ResultInput(int PersonId, decimal Score, int Attempt, string? Note);
    public sealed record PlanInput(int PersonId, string? CompetencyCode, int? CourseId, int NeedGap,
        string Title, string? TargetDate, string? Owner);
    public sealed record ProgressInput(int Percent);
    // ==================================================================
    // فاز ۶ (فرم‌های ورود داده) — دسته، مدرس، دوره، جلسه، آزمون،
    // مهارت، ثبت‌نام و برنامهٔ توسعهٔ فردی: ایجاد/ویرایش/حذف
    // ==================================================================

    // ------------------------------------------------------------------ دستهٔ آموزشی
    public sealed record CategoryInput(string? Code, string? Title, string? Kind, int SortNo, bool IsActive);

    [HttpPost("categories")]
    public async Task<IActionResult> AddCategory([FromBody] CategoryInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.Title))
            return BadRequest(new { message = "کد و عنوان دسته الزامی است." });
        var code = input.Code!.Trim();
        if (await _db.HrmLmsCategories.AnyAsync(x => x.Code == code, ct))
            return Conflict(new { message = "دسته‌ای با این کد قبلاً ثبت شده است." });

        var row = new HrmLmsCategory
        {
            Code = code, Title = input.Title!.Trim(), Kind = Cl(input.Kind, 30) ?? "عمومی",
            SortNo = input.SortNo, IsActive = input.IsActive
        };
        _db.HrmLmsCategories.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { row.Id, row.Code });
    }

    [HttpPut("categories/{id:int}")]
    public async Task<IActionResult> UpdateCategory(int id, [FromBody] CategoryInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmLmsCategories.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "دسته یافت نشد." });
        if (string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.Title))
            return BadRequest(new { message = "کد و عنوان دسته الزامی است." });
        var code = input.Code!.Trim();
        if (await _db.HrmLmsCategories.AnyAsync(x => x.Code == code && x.Id != id, ct))
            return Conflict(new { message = "دستهٔ دیگری با این کد وجود دارد." });

        row.Code = code; row.Title = input.Title!.Trim();
        row.Kind = Cl(input.Kind, 30) ?? row.Kind; row.SortNo = input.SortNo; row.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Code });
    }

    [HttpDelete("categories/{id:int}")]
    public async Task<IActionResult> DeleteCategory(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmLmsCategories.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "دسته یافت نشد." });
        var used = await _db.HrmLmsCourses.CountAsync(c => c.CategoryId == id, ct);
        if (used > 0)
            return Conflict(new { message = $"این دسته برای {used} دوره استفاده شده است؛ ابتدا دوره‌ها را جابه‌جا یا حذف کنید." });
        _db.HrmLmsCategories.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ مدرس
    public sealed record InstructorInput(string? Code, string? FullName, string? Kind, string? Expertise,
        string? Phone, int Rating, bool IsActive);

    private static string? InstructorError(InstructorInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Code)) return "کد مدرس الزامی است.";
        if (string.IsNullOrWhiteSpace(i.FullName)) return "نام مدرس الزامی است.";
        if (!string.IsNullOrWhiteSpace(i.Kind) && !InstructorKinds.Contains(i.Kind.Trim()))
            return "نوع مدرس باید «داخلی» یا «خارجی» باشد.";
        if (i.Rating is < 0 or > 100) return "امتیاز رضایت مدرس باید بین ۰ تا ۱۰۰ باشد.";
        if (!string.IsNullOrWhiteSpace(i.Phone) && i.Phone!.Trim().Length < 8)
            return "شمارهٔ تماس معتبر نیست.";
        return null;
    }

    [HttpPost("instructors")]
    public async Task<IActionResult> AddInstructor([FromBody] InstructorInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (InstructorError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmLmsInstructors.AnyAsync(x => x.Code == code, ct))
            return Conflict(new { message = "مدرسی با این کد قبلاً ثبت شده است." });

        var row = new HrmLmsInstructor
        {
            Code = code, FullName = input.FullName!.Trim(), Kind = Cl(input.Kind, 20) ?? "داخلی",
            Expertise = Cl(input.Expertise, 120), Phone = Cl(input.Phone, 30),
            Rating = input.Rating, IsActive = input.IsActive
        };
        _db.HrmLmsInstructors.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { row.Id, row.Code });
    }

    [HttpPut("instructors/{id:int}")]
    public async Task<IActionResult> UpdateInstructor(int id, [FromBody] InstructorInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmLmsInstructors.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "مدرس یافت نشد." });
        if (InstructorError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmLmsInstructors.AnyAsync(x => x.Code == code && x.Id != id, ct))
            return Conflict(new { message = "مدرس دیگری با این کد وجود دارد." });

        row.Code = code; row.FullName = input.FullName!.Trim();
        row.Kind = Cl(input.Kind, 20) ?? row.Kind; row.Expertise = Cl(input.Expertise, 120);
        row.Phone = Cl(input.Phone, 30); row.Rating = input.Rating; row.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Code });
    }

    [HttpDelete("instructors/{id:int}")]
    public async Task<IActionResult> DeleteInstructor(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmLmsInstructors.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "مدرس یافت نشد." });
        var used = await _db.HrmLmsCourses.CountAsync(c => c.InstructorId == id, ct);
        if (used > 0)
            return Conflict(new { message = $"این مدرس به {used} دوره اختصاص یافته است؛ ابتدا آن دوره‌ها را تغییر دهید." });
        _db.HrmLmsInstructors.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ دوره
    public sealed record CourseInput(string? Code, string? Title, int CategoryId, int? InstructorId,
        string? Kind, string? Level, decimal Hours, decimal Cost, int Capacity,
        string? PrereqCode, string? CompetencyCode, bool IsActive);

    private async Task<string?> CourseErrorAsync(CourseInput i, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(i.Code)) return "کد دوره الزامی است.";
        if (string.IsNullOrWhiteSpace(i.Title)) return "عنوان دوره الزامی است.";
        if (i.CategoryId <= 0 || !await _db.HrmLmsCategories.AnyAsync(x => x.Id == i.CategoryId, ct))
            return "دستهٔ انتخابی معتبر نیست.";
        if (i.InstructorId is > 0 && !await _db.HrmLmsInstructors.AnyAsync(x => x.Id == i.InstructorId, ct))
            return "مدرس انتخابی معتبر نیست.";
        if (!string.IsNullOrWhiteSpace(i.Kind) && !CourseKinds.Contains(i.Kind.Trim()))
            return "نوع دوره باید «حضوری»، «آنلاین» یا «ترکیبی» باشد.";
        if (!string.IsNullOrWhiteSpace(i.Level) && !CourseLevels.Contains(i.Level.Trim()))
            return "سطح دوره باید «مقدماتی»، «متوسط» یا «پیشرفته» باشد.";
        if (i.Hours is <= 0 or > 500) return "مدت دوره باید بین ۱ تا ۵۰۰ ساعت باشد.";
        if (i.Cost < 0) return "هزینهٔ دوره نمی‌تواند منفی باشد.";
        if (i.Capacity is < 0 or > 1000) return "ظرفیت دوره باید بین ۰ (بی‌نهایت) تا ۱۰۰۰ باشد.";
        if (!string.IsNullOrWhiteSpace(i.CompetencyCode)
            && !await _db.HrmPrfCompetencies.AnyAsync(c => c.Code == i.CompetencyCode!.Trim(), ct))
            return "کد شایستگی هدف در فرهنگ شایستگی (فاز ۵) وجود ندارد.";
        if (!string.IsNullOrWhiteSpace(i.PrereqCode)
            && !await _db.HrmLmsCourses.AnyAsync(c => c.Code == i.PrereqCode!.Trim(), ct))
            return "کد دورهٔ پیش‌نیاز وجود ندارد.";
        if (!string.IsNullOrWhiteSpace(i.PrereqCode) && string.Equals(i.PrereqCode!.Trim(), i.Code!.Trim(),
                StringComparison.OrdinalIgnoreCase))
            return "دوره نمی‌تواند پیش‌نیاز خودش باشد.";
        return null;
    }

    [HttpPost("courses")]
    public async Task<IActionResult> AddCourse([FromBody] CourseInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (await CourseErrorAsync(input, ct) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmLmsCourses.AnyAsync(x => x.Code == code, ct))
            return Conflict(new { message = "دوره‌ای با این کد قبلاً ثبت شده است." });

        var row = new HrmLmsCourse
        {
            Code = code, Title = input.Title!.Trim(), CategoryId = input.CategoryId,
            InstructorId = input.InstructorId is > 0 ? input.InstructorId : null,
            Kind = Cl(input.Kind, 20) ?? "حضوری", Level = Cl(input.Level, 20) ?? "مقدماتی",
            Hours = input.Hours, Cost = input.Cost, Capacity = input.Capacity,
            PrereqCode = Cl(input.PrereqCode, 20), CompetencyCode = Cl(input.CompetencyCode, 20),
            IsActive = input.IsActive
        };
        _db.HrmLmsCourses.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { row.Id, row.Code });
    }

    [HttpPut("courses/{id:int}")]
    public async Task<IActionResult> UpdateCourse(int id, [FromBody] CourseInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmLmsCourses.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "دوره یافت نشد." });
        if (await CourseErrorAsync(input, ct) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmLmsCourses.AnyAsync(x => x.Code == code && x.Id != id, ct))
            return Conflict(new { message = "دورهٔ دیگری با این کد وجود دارد." });

        var taken = await _db.HrmLmsEnrollments.CountAsync(e => e.CourseId == id && e.Status != "انصراف", ct);
        if (input.Capacity > 0 && taken > input.Capacity)
            return Conflict(new { message = $"این دوره {taken} ثبت‌نام فعال دارد؛ ظرفیت جدید نمی‌تواند کمتر باشد." });

        row.Code = code; row.Title = input.Title!.Trim(); row.CategoryId = input.CategoryId;
        row.InstructorId = input.InstructorId is > 0 ? input.InstructorId : null;
        row.Kind = Cl(input.Kind, 20) ?? row.Kind; row.Level = Cl(input.Level, 20) ?? row.Level;
        row.Hours = input.Hours; row.Cost = input.Cost; row.Capacity = input.Capacity;
        row.PrereqCode = Cl(input.PrereqCode, 20); row.CompetencyCode = Cl(input.CompetencyCode, 20);
        row.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Code });
    }

    [HttpDelete("courses/{id:int}")]
    public async Task<IActionResult> DeleteCourse(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmLmsCourses.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "دوره یافت نشد." });
        var enrollments = await _db.HrmLmsEnrollments.CountAsync(e => e.CourseId == id, ct);
        if (enrollments > 0)
            return Conflict(new { message = $"برای این دوره {enrollments} ثبت‌نام وجود دارد؛ حذف مجاز نیست." });
        if (await _db.HrmLmsSessions.AnyAsync(x => x.CourseId == id, ct))
            return Conflict(new { message = "برای این دوره جلسه ثبت شده است؛ ابتدا جلسات را حذف کنید." });
        if (await _db.HrmLmsExams.AnyAsync(x => x.CourseId == id, ct))
            return Conflict(new { message = "برای این دوره آزمون ثبت شده است؛ ابتدا آزمون‌ها را حذف کنید." });
        if (await _db.HrmLmsCourses.AnyAsync(c => c.PrereqCode == row.Code, ct))
            return Conflict(new { message = "این دوره پیش‌نیاز دورهٔ دیگری است؛ ابتدا آن را اصلاح کنید." });
        _db.HrmLmsCourses.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ جلسه
    public sealed record SessionInput(int CourseId, int No, string? SessionDate, string? StartTime,
        string? EndTime, string? Room, int Capacity, string? Status);

    private static string? SessionError(SessionInput i)
    {
        if (i.CourseId <= 0) return "انتخاب دوره الزامی است.";
        if (i.No is < 1 or > 200) return "شمارهٔ جلسه باید بین ۱ تا ۲۰۰ باشد.";
        if (!IsJalaliDate(i.SessionDate)) return "تاریخ جلسه باید به شکل ۱۴۰۵/۰۹/۰۱ باشد.";
        if (!IsClock(i.StartTime)) return "ساعت شروع باید به شکل 08:30 باشد.";
        if (!IsClock(i.EndTime)) return "ساعت پایان باید به شکل 10:00 باشد.";
        if (string.CompareOrdinal(Clock(i.StartTime!), Clock(i.EndTime!)) >= 0)
            return "ساعت پایان باید بعد از ساعت شروع باشد.";
        if (i.Capacity is < 0 or > 1000) return "ظرفیت جلسه باید بین ۰ (بی‌نهایت) تا ۱۰۰۰ باشد.";
        if (!string.IsNullOrWhiteSpace(i.Status) && !SessionStatuses.Contains(i.Status.Trim()))
            return "وضعیت جلسه باید «در انتظار»، «برگزارشده» یا «لغو» باشد.";
        return null;
    }

    [HttpPost("sessions")]
    public async Task<IActionResult> AddSession([FromBody] SessionInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (SessionError(input) is { } err) return BadRequest(new { message = err });
        if (!await _db.HrmLmsCourses.AnyAsync(c => c.Id == input.CourseId, ct))
            return NotFound(new { message = "دوره یافت نشد." });
        if (await _db.HrmLmsSessions.AnyAsync(x => x.CourseId == input.CourseId && x.No == input.No, ct))
            return Conflict(new { message = "جلسه‌ای با این شماره در این دوره وجود دارد." });

        var row = new HrmLmsSession
        {
            CourseId = input.CourseId, No = input.No, SessionDate = input.SessionDate!.Trim(),
            StartTime = Clock(input.StartTime!), EndTime = Clock(input.EndTime!),
            Room = Cl(input.Room, 60), Capacity = input.Capacity,
            Status = Cl(input.Status, 20) ?? "در انتظار"
        };
        _db.HrmLmsSessions.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { row.Id, row.No });
    }

    [HttpPut("sessions/{id:int}")]
    public async Task<IActionResult> UpdateSession(int id, [FromBody] SessionInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmLmsSessions.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "جلسه یافت نشد." });
        if (SessionError(input) is { } err) return BadRequest(new { message = err });
        if (await _db.HrmLmsSessions.AnyAsync(x => x.CourseId == input.CourseId && x.No == input.No && x.Id != id, ct))
            return Conflict(new { message = "جلسهٔ دیگری با این شماره در این دوره وجود دارد." });

        row.CourseId = input.CourseId; row.No = input.No; row.SessionDate = input.SessionDate!.Trim();
        row.StartTime = Clock(input.StartTime!); row.EndTime = Clock(input.EndTime!);
        row.Room = Cl(input.Room, 60); row.Capacity = input.Capacity;
        row.Status = Cl(input.Status, 20) ?? row.Status;
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.No, row.Status });
    }

    [HttpDelete("sessions/{id:int}")]
    public async Task<IActionResult> DeleteSession(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmLmsSessions.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "جلسه یافت نشد." });
        var attendance = await _db.HrmLmsAttendances.CountAsync(a => a.SessionId == id, ct);
        if (attendance > 0)
            return Conflict(new { message = $"برای این جلسه {attendance} رکورد حضور ثبت شده است؛ حذف مجاز نیست." });
        _db.HrmLmsSessions.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ آزمون
    public sealed record ExamInput(int CourseId, string? Code, string? Kind, string? ExamDate,
        decimal PassScore, decimal MaxScore, decimal Weight);

    private static string? ExamError(ExamInput i)
    {
        if (i.CourseId <= 0) return "انتخاب دوره الزامی است.";
        if (string.IsNullOrWhiteSpace(i.Code)) return "کد آزمون الزامی است.";
        if (!string.IsNullOrWhiteSpace(i.Kind) && !ExamKinds.Contains(i.Kind.Trim()))
            return "نوع آزمون باید «کتبی»، «عملی» یا «پروژه» باشد.";
        if (!IsJalaliDate(i.ExamDate)) return "تاریخ آزمون باید به شکل ۱۴۰۵/۰۹/۱۵ باشد.";
        if (i.MaxScore is <= 0 or > 100) return "حداکثر نمره باید بین ۱ تا ۱۰۰ باشد.";
        if (i.PassScore < 0 || i.PassScore > i.MaxScore) return "نمرهٔ قبولی باید بین ۰ و حداکثر نمره باشد.";
        if (i.Weight is <= 0 or > 1) return "بارم آزمون باید بین ۰ (غیرشامل) و ۱ باشد.";
        return null;
    }

    [HttpPost("exams")]
    public async Task<IActionResult> AddExam([FromBody] ExamInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (ExamError(input) is { } err) return BadRequest(new { message = err });
        if (!await _db.HrmLmsCourses.AnyAsync(c => c.Id == input.CourseId, ct))
            return NotFound(new { message = "دوره یافت نشد." });
        var code = input.Code!.Trim();
        if (await _db.HrmLmsExams.AnyAsync(x => x.CourseId == input.CourseId && x.Code == code, ct))
            return Conflict(new { message = "آزمونی با این کد برای این دوره ثبت شده است." });

        var row = new HrmLmsExam
        {
            CourseId = input.CourseId, Code = code, Kind = Cl(input.Kind, 20) ?? "کتبی",
            ExamDate = input.ExamDate!.Trim(), PassScore = input.PassScore,
            MaxScore = input.MaxScore, Weight = input.Weight
        };
        _db.HrmLmsExams.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { row.Id, row.Code });
    }

    [HttpPut("exams/{id:int}")]
    public async Task<IActionResult> UpdateExam(int id, [FromBody] ExamInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmLmsExams.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "آزمون یافت نشد." });
        if (ExamError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmLmsExams.AnyAsync(x => x.CourseId == input.CourseId && x.Code == code && x.Id != id, ct))
            return Conflict(new { message = "آزمون دیگری با این کد در همین دوره وجود دارد." });
        var scored = await _db.HrmLmsExamResults.CountAsync(r => r.ExamId == id, ct);
        if (scored > 0 && input.MaxScore < row.MaxScore)
            return Conflict(new { message = $"برای این آزمون {scored} نمره ثبت شده است؛ حداکثر نمره نمی‌تواند کمتر شود." });

        row.CourseId = input.CourseId; row.Code = code; row.Kind = Cl(input.Kind, 20) ?? row.Kind;
        row.ExamDate = input.ExamDate!.Trim(); row.PassScore = input.PassScore;
        row.MaxScore = input.MaxScore; row.Weight = input.Weight;
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Code });
    }

    [HttpDelete("exams/{id:int}")]
    public async Task<IActionResult> DeleteExam(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmLmsExams.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "آزمون یافت نشد." });
        var results = await _db.HrmLmsExamResults.CountAsync(r => r.ExamId == id, ct);
        if (results > 0)
            return Conflict(new { message = $"برای این آزمون {results} نمره ثبت شده است؛ حذف مجاز نیست." });
        _db.HrmLmsExams.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ مهارت / گواهی
    public sealed record SkillInput(int PersonId, string? SkillCode, string? Title, int Level, string? Source,
        string? CertifiedDate, string? ExpiryDate);

    private static string? SkillError(SkillInput i)
    {
        if (i.PersonId <= 0) return "انتخاب پرسنل الزامی است.";
        if (string.IsNullOrWhiteSpace(i.SkillCode)) return "کد مهارت الزامی است.";
        if (string.IsNullOrWhiteSpace(i.Title)) return "عنوان مهارت الزامی است.";
        if (i.Level is < 1 or > 5) return "سطح مهارت باید بین ۱ تا ۵ باشد.";
        if (!string.IsNullOrWhiteSpace(i.Source) && !SkillSources.Contains(i.Source.Trim()))
            return "منبع کسب مهارت باید «آموزش»، «آزمون»، «سابقه» یا «گواهی» باشد.";
        if (!string.IsNullOrWhiteSpace(i.CertifiedDate) && !IsJalaliDate(i.CertifiedDate))
            return "تاریخ کسب مهارت معتبر نیست (نمونه: ۱۴۰۵/۰۹/۰۱).";
        if (!string.IsNullOrWhiteSpace(i.ExpiryDate) && !IsJalaliDate(i.ExpiryDate))
            return "تاریخ انقضا معتبر نیست (نمونه: ۱۴۰۷/۰۹/۰۱).";
        if (!string.IsNullOrWhiteSpace(i.CertifiedDate) && !string.IsNullOrWhiteSpace(i.ExpiryDate)
            && string.CompareOrdinal(i.ExpiryDate!.Trim(), i.CertifiedDate!.Trim()) < 0)
            return "تاریخ انقضا نمی‌تواند پیش از تاریخ کسب باشد.";
        return null;
    }

    [HttpPost("skills")]
    public async Task<IActionResult> AddSkill([FromBody] SkillInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (SkillError(input) is { } err) return BadRequest(new { message = err });
        if (!await PersonExistsAsync(input.PersonId, ct)) return NotFound(new { message = "پرسنل یافت نشد." });

        var code = input.SkillCode!.Trim();
        var exists = await _db.HrmLmsSkills.AnyAsync(x => x.PersonId == input.PersonId && x.SkillCode == code, ct);
        if (exists) return Conflict(new { message = "این مهارت برای این پرسنل قبلاً ثبت شده است؛ آن را ویرایش کنید." });

        var row = new HrmLmsSkill
        {
            PersonId = input.PersonId, SkillCode = code, Title = input.Title!.Trim(), Level = input.Level,
            Source = Cl(input.Source, 20) ?? "آموزش", CertifiedDate = Cl(input.CertifiedDate, 10),
            ExpiryDate = Cl(input.ExpiryDate, 10)
        };
        _db.HrmLmsSkills.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { row.Id, row.SkillCode });
    }

    [HttpPut("skills/{id:int}")]
    public async Task<IActionResult> UpdateSkill(int id, [FromBody] SkillInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmLmsSkills.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "مهارت یافت نشد." });
        if (SkillError(input) is { } err) return BadRequest(new { message = err });
        var code = input.SkillCode!.Trim();
        if (await _db.HrmLmsSkills.AnyAsync(x => x.PersonId == input.PersonId && x.SkillCode == code && x.Id != id, ct))
            return Conflict(new { message = "مهارت دیگری با این کد برای همین پرسنل ثبت شده است." });

        row.PersonId = input.PersonId; row.SkillCode = code; row.Title = input.Title!.Trim();
        row.Level = input.Level; row.Source = Cl(input.Source, 20) ?? row.Source;
        row.CertifiedDate = Cl(input.CertifiedDate, 10); row.ExpiryDate = Cl(input.ExpiryDate, 10);
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.SkillCode, row.Level });
    }

    [HttpDelete("skills/{id:int}")]
    public async Task<IActionResult> DeleteSkill(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmLmsSkills.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "مهارت یافت نشد." });
        _db.HrmLmsSkills.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ ثبت‌نام: ویرایش / انصراف / حذف
    public sealed record EnrollmentUpdateInput(int Progress, string? Status, decimal? Cost, string? Note);

    [HttpPut("enrollments/{id:int}")]
    public async Task<IActionResult> UpdateEnrollment(int id, [FromBody] EnrollmentUpdateInput input,
        CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmLmsEnrollments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "ثبت‌نام یافت نشد." });
        if (input.Progress is < 0 or > 100) return BadRequest(new { message = "درصد پیشرفت باید بین ۰ تا ۱۰۰ باشد." });
        var status = string.IsNullOrWhiteSpace(input.Status) ? row.Status : input.Status!.Trim();
        if (!EnrollStatuses.Contains(status))
            return BadRequest(new { message = "وضعیت ثبت‌نام باید «در حال گذراندن»، «تکمیل‌شده» یا «انصراف» باشد." });
        if (input.Cost is < 0) return BadRequest(new { message = "هزینه نمی‌تواند منفی باشد." });

        row.Progress = input.Progress;
        row.Status = input.Progress >= 100 && status != "انصراف" ? "تکمیل‌شده" : status;
        if (row.Status == "تکمیل‌شده") row.Progress = 100;
        if (input.Cost != null) row.Cost = input.Cost.Value;
        row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Progress, row.Status });
    }

    [HttpPost("enrollments/{id:int}/cancel")]
    public async Task<IActionResult> CancelEnrollment(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmLmsEnrollments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "ثبت‌نام یافت نشد." });
        if (row.Status == "انصراف")
            return Conflict(new { message = "این ثبت‌نام قبلاً لغو شده است." });
        row.Status = "انصراف";
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Status });
    }

    [HttpDelete("enrollments/{id:int}")]
    public async Task<IActionResult> DeleteEnrollment(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmLmsEnrollments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "ثبت‌نام یافت نشد." });
        var attendance = await _db.HrmLmsAttendances.Where(a => a.EnrollmentId == id).ToListAsync(ct);
        if (attendance.Count > 0) _db.HrmLmsAttendances.RemoveRange(attendance);
        _db.HrmLmsEnrollments.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, attendances = attendance.Count });
    }

    // ------------------------------------------------------------------ برنامهٔ توسعه: ویرایش / حذف
    public sealed record PlanUpdateInput(string? Title, string? TargetDate, int Progress, string? Status, string? Owner);

    [HttpPut("plans/{id:int}")]
    public async Task<IActionResult> UpdatePlan(int id, [FromBody] PlanUpdateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmLmsPlans.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "برنامه یافت نشد." });
        if (input.Progress is < 0 or > 100) return BadRequest(new { message = "درصد پیشرفت باید بین ۰ تا ۱۰۰ باشد." });
        var status = string.IsNullOrWhiteSpace(input.Status) ? row.Status : input.Status!.Trim();
        if (!PlanStatuses2.Contains(status))
            return BadRequest(new { message = "وضعیت برنامه باید «در جریان»، «تکمیل‌شده» یا «متوقف» باشد." });
        if (!string.IsNullOrWhiteSpace(input.TargetDate) && !IsJalaliDate(input.TargetDate))
            return BadRequest(new { message = "تاریخ هدف باید به شکل ۱۴۰۶/۰۳/۲۹ باشد." });

        if (!string.IsNullOrWhiteSpace(input.Title)) row.Title = Cl(input.Title, 160)!;
        if (!string.IsNullOrWhiteSpace(input.TargetDate)) row.TargetDate = input.TargetDate!.Trim();
        row.Progress = input.Progress;
        row.Status = row.Progress >= 100 ? "تکمیل‌شده" : status;
        if (row.Status == "تکمیل‌شده") row.Progress = 100;
        row.Owner = Cl(input.Owner, 80) ?? row.Owner;
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Progress, row.Status });
    }

    [HttpDelete("plans/{id:int}")]
    public async Task<IActionResult> DeletePlan(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmLmsPlans.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "برنامه یافت نشد." });
        _db.HrmLmsPlans.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }
}
