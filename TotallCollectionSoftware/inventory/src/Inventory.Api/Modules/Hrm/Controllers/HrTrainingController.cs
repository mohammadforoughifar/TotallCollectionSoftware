using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// فاز ۶ منابع انسانی — آموزش و توسعه (جدول‌های Hrm_LMS_*).
/// ورودی از فاز ۵ (شکاف شایستگی) و فاز ۲ (پرسنل)؛ همهٔ محاسبات پیشرفت/قبولی از
/// <see cref="HrTrainingEngine"/> می‌آید. در پایان، نقشهٔ راه پروژه (انجام‌شده/باقی‌مانده)
/// هم از همین کنترلر سرو می‌شود تا صفحه و پیش‌نمایش یک منبع داده داشته باشند.
/// </summary>
[ApiController]
[Route("api/hrm/[controller]")]
public class HrTrainingController : HrmControllerBase
{
    public HrTrainingController(HrmDbContext db, AppDbContext rbacDb) : base(db, rbacDb) { }

    /// <summary>نوشتن در آموزش: مجوز «منابع انسانی اصلی» یا هستهٔ HR قدیمی.</summary>
    private Task<IActionResult?> DenyWriteAsync(string action) => DenyHrmWriteAsync("Training", action);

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
            EnrolledDate = string.IsNullOrWhiteSpace(input.Date) ? HrmPersianCalendar.Today() : input.Date!,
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

    // =========================================================================
    // توسعهٔ ISO 10015 (مرحله ۱): ماتریس آموزشی، استاندارد مشاغل، درخواست واحدها، TNA، بودجه و برآورد هزینه
    // =========================================================================

    [HttpGet("matrix")]
    public async Task<IActionResult> GetMatrix([FromQuery] int? orgUnitId, [FromQuery] int? categoryId, CancellationToken ct)
    {
        var matrix = await HrTrainingIsoEngine.BuildMatrixAsync(_db, orgUnitId, categoryId, ct);
        var units = await _db.HrmBaseOrgUnits.AsNoTracking().OrderBy(u => u.Name)
            .Select(u => new { u.Id, u.Name }).ToListAsync(ct);
        var positions = await _db.HrmBasePositions.AsNoTracking().OrderBy(p => p.Title)
            .Select(p => new { p.Id, p.Title, p.OrgUnitId }).ToListAsync(ct);
        var categories = await _db.HrmLmsCategories.AsNoTracking().OrderBy(c => c.SortNo)
            .Select(c => new { c.Id, c.Title }).ToListAsync(ct);
        var courses = await _db.HrmLmsCourses.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Title)
            .Select(c => new { c.Id, c.Code, c.Title, c.Hours, c.Cost }).ToListAsync(ct);

        var reqs = await _db.HrmLmsJobRequirements.AsNoTracking().OrderByDescending(r => r.Priority).ThenBy(r => r.Id).ToListAsync(ct);
        var unitMap = units.ToDictionary(x => x.Id, x => x.Name);
        var posMap = positions.ToDictionary(x => x.Id, x => x.Title);
        var courseMap = courses.ToDictionary(x => x.Id, x => x.Title);

        var requirements = reqs.Select(r => new
        {
            r.Id, r.PositionId, r.OrgUnitId, r.CourseId,
            PositionTitle = r.PositionId.HasValue && posMap.TryGetValue(r.PositionId.Value, out var pt) ? pt : null,
            OrgUnitName = r.OrgUnitId.HasValue && unitMap.TryGetValue(r.OrgUnitId.Value, out var un) ? un : null,
            ScopeLabel = r.PositionId.HasValue && posMap.TryGetValue(r.PositionId.Value, out var p2) ? $"پست: {p2}"
                       : r.OrgUnitId.HasValue && unitMap.TryGetValue(r.OrgUnitId.Value, out var u2) ? $"واحد: {u2}"
                       : "کل سازمان (عمومی)",
            CourseTitle = courseMap.TryGetValue(r.CourseId, out var ct2) ? ct2 : $"دوره #{r.CourseId}",
            r.RequirementKind, r.Priority, r.RefresherMonths, r.IsMandatory, r.IsActive, r.Note
        }).ToList();

        return Ok(new { matrix, requirements, units, positions, categories, courses });
    }

    public sealed record JobReqInput(int? PositionId, int? OrgUnitId, int CourseId, string? RequirementKind,
        int Priority = 2, int RefresherMonths = 0, bool IsMandatory = true, string? Note = null);

    [HttpPost("job-requirements")]
    public async Task<IActionResult> CreateJobRequirement([FromBody] JobReqInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.CourseId <= 0) return BadRequest(new { message = "انتخاب دوره الزامی است." });
        var posId = input.PositionId is > 0 ? input.PositionId : null;
        var unitId = posId != null ? null : (input.OrgUnitId is > 0 ? input.OrgUnitId : null);

        var dup = await _db.HrmLmsJobRequirements.AnyAsync(r =>
            r.CourseId == input.CourseId && r.PositionId == posId && r.OrgUnitId == unitId && r.IsActive, ct);
        if (dup) return Conflict(new { message = "این دوره قبلاً برای این دامنه (پست/واحد/سازمان) ثبت شده است." });

        var row = new HrmLmsJobRequirement
        {
            PositionId = posId,
            OrgUnitId = unitId,
            CourseId = input.CourseId,
            RequirementKind = Cl(input.RequirementKind, 36) ?? "تخصصی شغلی",
            Priority = Math.Clamp(input.Priority, 1, 3),
            RefresherMonths = Math.Clamp(input.RefresherMonths, 0, 120),
            IsMandatory = input.IsMandatory,
            IsActive = true,
            Note = Cl(input.Note, 200)
        };
        _db.HrmLmsJobRequirements.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, row);
    }

    [HttpDelete("job-requirements/{id:int}")]
    public async Task<IActionResult> DeleteJobRequirement(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmLmsJobRequirements.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        _db.HrmLmsJobRequirements.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    public sealed record QuickEnrollInput(int PersonId, int CourseId);

    [HttpPost("matrix/quick-enroll")]
    public async Task<IActionResult> QuickEnrollFromMatrix([FromBody] QuickEnrollInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var course = await _db.HrmLmsCourses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CourseId, ct);
        if (course == null) return NotFound(new { message = "دوره یافت نشد." });

        var exists = await _db.HrmLmsEnrollments.AnyAsync(e =>
            e.PersonId == input.PersonId && e.CourseId == input.CourseId && e.Status != "انصراف", ct);
        if (exists) return Conflict(new { message = "این پرسنل قبلاً در این دوره ثبت‌نام شده است." });

        var enr = new HrmLmsEnrollment
        {
            CourseId = course.Id,
            PersonId = input.PersonId,
            EnrolledDate = HrmPersianCalendar.Today(),
            Status = "در حال گذراندن",
            Progress = 0,
            AttendancePercent = 0,
            Cost = course.Cost,
            Note = "ثبت‌نام سریع از شکاف ماتریس آموزشی"
        };
        _db.HrmLmsEnrollments.Add(enr);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { enr.Id, message = "ثبت‌نام از روی ماتریس آموزشی با موفقیت انجام شد." });
    }

    // ------------------------------------------------------------------ درخواست دوره توسط واحدها (گردش ۳ مرحله‌ای)
    [HttpGet("unit-requests")]
    public async Task<IActionResult> GetUnitRequests([FromQuery] short? year, [FromQuery] int? step, CancellationToken ct)
    {
        var y = year is > 1300 ? year.Value : HrmPersianCalendar.CurrentYear();
        var units = await _db.HrmBaseOrgUnits.AsNoTracking().OrderBy(u => u.Name).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var courses = await _db.HrmLmsCourses.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Title)
            .Select(c => new { c.Id, c.Code, c.Title, c.Hours, c.Cost }).ToListAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.LastName)
            .Select(p => new { p.Id, p.PersonnelCode, FullName = p.FirstName + " " + p.LastName }).ToListAsync(ct);
        var personMap = persons.ToDictionary(p => p.Id, p => p.FullName);

        var q = _db.HrmLmsUnitRequests.AsNoTracking().Where(r => r.Year == y);
        if (step.HasValue && step.Value != 0) q = q.Where(r => r.WorkflowStep == step.Value);
        var list = await q.OrderByDescending(r => r.Id).ToListAsync(ct);

        var items = list.Select(r =>
        {
            var pIds = (r.TargetPersonIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s.Trim(), out var v) ? v : 0).Where(v => v > 0).ToList();
            var pNames = pIds.Where(id => personMap.ContainsKey(id)).Select(id => personMap[id]).ToList();
            return new
            {
                r.Id, r.Code, r.Year, r.OrgUnitId,
                OrgUnitName = units.TryGetValue(r.OrgUnitId, out var un) ? un : "سازمان",
                r.RequestedByName, r.CourseId, r.ProposedTitle,
                TargetPersonIds = pIds, TargetPersonNames = pNames, r.TargetCount,
                r.Priority, r.PreferredQuarter, r.EstimatedCost, r.Justification,
                r.WorkflowStep, r.Status,
                r.UnitManagerApprover, r.TrainingApprover, r.FinanceApprover, r.RejectReason,
                r.CreatedAt
            };
        }).ToList();

        return Ok(new
        {
            year = y,
            items,
            counts = new
            {
                total = items.Count,
                step1 = items.Count(x => x.WorkflowStep == 1),
                step2 = items.Count(x => x.WorkflowStep == 2),
                step3 = items.Count(x => x.WorkflowStep == 3),
                approved = items.Count(x => x.WorkflowStep == 4),
                rejected = items.Count(x => x.WorkflowStep == -1)
            },
            units = units.Select(kv => new { id = kv.Key, name = kv.Value }),
            courses,
            persons
        });
    }

    public sealed record UnitRequestInput(
        short? Year, int OrgUnitId, int? CourseId, string? ProposedTitle,
        List<int>? TargetPersonIds, string? Priority, string? PreferredQuarter,
        decimal EstimatedCost, string? Justification);

    [HttpPost("unit-requests")]
    public async Task<IActionResult> CreateUnitRequest([FromBody] UnitRequestInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.OrgUnitId <= 0) return BadRequest(new { message = "انتخاب واحد سازمانی الزامی است." });

        string title = (input.ProposedTitle ?? "").Trim();
        decimal estCost = input.EstimatedCost;
        if (input.CourseId is > 0)
        {
            var c = await _db.HrmLmsCourses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == input.CourseId.Value, ct);
            if (c != null)
            {
                if (string.IsNullOrWhiteSpace(title)) title = c.Title;
                if (estCost <= 0) estCost = c.Cost * Math.Max(1, input.TargetPersonIds?.Count ?? 1);
            }
        }
        if (string.IsNullOrWhiteSpace(title)) return BadRequest(new { message = "عنوان دورهٔ درخواستی الزامی است." });

        var y = input.Year is > 1300 ? input.Year.Value : HrmPersianCalendar.CurrentYear();
        var pids = (input.TargetPersonIds ?? new()).Where(x => x > 0).Distinct().ToList();
        var cnt = await _db.HrmLmsUnitRequests.CountAsync(r => r.Year == y, ct);

        var row = new HrmLmsUnitRequest
        {
            Code = $"TRQ-{y}-{cnt + 1:000}",
            Year = y,
            OrgUnitId = input.OrgUnitId,
            RequestedByName = Cl(User?.Identity?.Name, 80) ?? "کاربر سیستم",
            RequestedByUserId = MyUserId > 0 ? MyUserId : null,
            CourseId = input.CourseId is > 0 ? input.CourseId : null,
            ProposedTitle = title.Length > 140 ? title[..140] : title,
            TargetPersonIds = string.Join(",", pids),
            TargetCount = Math.Max(1, pids.Count),
            Priority = input.Priority is "فوری" or "بالا" or "عادی" ? input.Priority : "بالا",
            PreferredQuarter = Cl(input.PreferredQuarter, 20) ?? "پاییز",
            EstimatedCost = Math.Max(0, estCost),
            Justification = Cl(input.Justification, 300),
            WorkflowStep = 1,
            Status = "در انتظار مدیر واحد",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.HrmLmsUnitRequests.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, row);
    }

    public sealed record RequestDecisionInput(string? Note, decimal? AdjustedCost);

    /// <summary>تأیید مرحلهٔ جاری درخواست (۱: مدیر واحد ← ۲: آموزش ← ۳: مالی/مدیرعامل ← ۴: تأیید نهایی + ثبت خودکار در TNA).</summary>
    [HttpPost("unit-requests/{id:int}/advance")]
    public async Task<IActionResult> AdvanceUnitRequest(int id, [FromBody] RequestDecisionInput? input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmLmsUnitRequests.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        if (row.WorkflowStep is 4 or -1) return Conflict(new { message = "این درخواست قبلاً تعیین تکلیف شده است." });

        var actor = Cl(User?.Identity?.Name, 80) ?? "تأییدکننده";
        if (input?.AdjustedCost is > 0) row.EstimatedCost = input.AdjustedCost.Value;

        if (row.WorkflowStep == 1)
        {
            row.UnitManagerApprover = actor;
            row.WorkflowStep = 2;
            row.Status = "بررسی آموزش";
        }
        else if (row.WorkflowStep == 2)
        {
            row.TrainingApprover = actor;
            row.WorkflowStep = 3;
            row.Status = "تأیید مالی/مدیرعامل";
        }
        else if (row.WorkflowStep == 3)
        {
            row.FinanceApprover = actor;
            row.WorkflowStep = 4;
            row.Status = "تأیید نهایی";
        }
        row.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        if (row.WorkflowStep == 4)
        {
            await HrTrainingIsoEngine.SyncTnaNeedsAsync(_db, row.Year, ct);
        }
        return Ok(new { row.Id, row.WorkflowStep, row.Status });
    }

    [HttpPost("unit-requests/{id:int}/reject")]
    public async Task<IActionResult> RejectUnitRequest(int id, [FromBody] RequestDecisionInput? input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmLmsUnitRequests.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        row.WorkflowStep = -1;
        row.Status = "ردشده";
        row.RejectReason = Cl(input?.Note, 200) ?? "رد توسط تأییدکننده";
        row.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.WorkflowStep, row.Status });
    }

    [HttpDelete("unit-requests/{id:int}")]
    public async Task<IActionResult> DeleteUnitRequest(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmLmsUnitRequests.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        _db.HrmLmsUnitRequests.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ نیازسنجی آموزشی (TNA)
    [HttpGet("tna")]
    public async Task<IActionResult> GetTnaNeeds([FromQuery] short? year, [FromQuery] string? source, CancellationToken ct)
    {
        var y = year is > 1300 ? year.Value : HrmPersianCalendar.CurrentYear();
        var units = await _db.HrmBaseOrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var q = _db.HrmLmsNeeds.AsNoTracking().Where(n => n.Year == y);
        if (!string.IsNullOrWhiteSpace(source)) q = q.Where(n => n.Source == source);
        var list = await q.OrderByDescending(n => n.PriorityScore).ThenByDescending(n => n.TargetCount).ToListAsync(ct);

        var items = list.Select(n => new
        {
            n.Id, n.Year, n.Source, n.OrgUnitId,
            OrgUnitName = n.OrgUnitId.HasValue && units.TryGetValue(n.OrgUnitId.Value, out var un) ? un : "سازمانی",
            n.CourseId, n.Title, n.CompetencyCode, n.TargetCount, n.PriorityScore,
            n.EstimatedHours, n.EstimatedCost, n.Status, n.UnitRequestId, n.Note
        }).ToList();

        return Ok(new
        {
            year = y,
            items,
            totalNeeds = items.Count,
            totalHeadcount = items.Sum(x => x.TargetCount),
            totalHours = items.Sum(x => x.EstimatedHours),
            totalCost = items.Sum(x => x.EstimatedCost),
            bySource = items.GroupBy(x => x.Source).Select(g => new { source = g.Key, count = g.Count(), cost = g.Sum(x => x.EstimatedCost) })
        });
    }

    [HttpPost("tna/sync")]
    public async Task<IActionResult> SyncTnaNeeds([FromQuery] short? year, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var y = year is > 1300 ? year.Value : HrmPersianCalendar.CurrentYear();
        var (added, updated) = await HrTrainingIsoEngine.SyncTnaNeedsAsync(_db, y, ct);
        return Ok(new { year = y, added, updated, message = $"همگام‌سازی نیازسنجی انجام شد: {added} نیاز جدید و {updated} مورد به‌روزرسانی شد." });
    }

    public sealed record TnaCreateInput(short? Year, int? OrgUnitId, int? CourseId, string? Title, int TargetCount,
        int PriorityScore, decimal EstimatedHours, decimal EstimatedCost, string? Note);

    [HttpPost("tna")]
    public async Task<IActionResult> CreateTnaNeed([FromBody] TnaCreateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(input.Title)) return BadRequest(new { message = "عنوان نیاز آموزشی الزامی است." });
        var y = input.Year is > 1300 ? input.Year.Value : HrmPersianCalendar.CurrentYear();
        var row = new HrmLmsNeed
        {
            Year = y, Source = "استراتژیک",
            OrgUnitId = input.OrgUnitId is > 0 ? input.OrgUnitId : null,
            CourseId = input.CourseId is > 0 ? input.CourseId : null,
            Title = Cl(input.Title, 140)!,
            TargetCount = Math.Max(1, input.TargetCount),
            PriorityScore = Math.Clamp(input.PriorityScore, 1, 100),
            EstimatedHours = Math.Max(0, input.EstimatedHours),
            EstimatedCost = Math.Max(0, input.EstimatedCost),
            Status = "شناسایی‌شده",
            Note = Cl(input.Note, 220),
            CreatedAt = DateTime.UtcNow
        };
        _db.HrmLmsNeeds.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, row);
    }

    public sealed record TnaStatusInput(string Status, int? PriorityScore);

    [HttpPut("tna/{id:int}/status")]
    public async Task<IActionResult> UpdateTnaStatus(int id, [FromBody] TnaStatusInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmLmsNeeds.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        if (!string.IsNullOrWhiteSpace(input.Status)) row.Status = Cl(input.Status, 24)!;
        if (input.PriorityScore.HasValue) row.PriorityScore = Math.Clamp(input.PriorityScore.Value, 1, 100);
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Status, row.PriorityScore });
    }

    [HttpDelete("tna/{id:int}")]
    public async Task<IActionResult> DeleteTnaNeed(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmLmsNeeds.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        _db.HrmLmsNeeds.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ برآورد هزینه و کنترل بودجهٔ واحدها
    [HttpGet("budget-overview")]
    public async Task<IActionResult> GetBudgetOverview([FromQuery] short? year, CancellationToken ct)
    {
        var y = year is > 1300 ? year.Value : HrmPersianCalendar.CurrentYear();
        var units = await _db.HrmBaseOrgUnits.AsNoTracking().OrderBy(u => u.Name).ToListAsync(ct);
        var courses = await _db.HrmLmsCourses.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Title)
            .Select(c => new { c.Id, c.Code, c.Title, c.Hours, c.Cost }).ToListAsync(ct);
        var budgets = await _db.HrmLmsBudgets.AsNoTracking().Where(b => b.Year == y).ToListAsync(ct);
        var estimates = await _db.HrmLmsCostEstimates.AsNoTracking().Where(e => e.Year == y)
            .OrderByDescending(e => e.Id).ToListAsync(ct);

        var unitMap = units.ToDictionary(u => u.Id, u => u.Name);
        var budgetByUnit = budgets.ToDictionary(b => b.OrgUnitId, b => b);

        var unitRows = units.Select(u =>
        {
            budgetByUnit.TryGetValue(u.Id, out var b);
            var approved = b?.ApprovedAmount ?? 0m;
            var uEsts = estimates.Where(e => e.OrgUnitId == u.Id).ToList();
            var estimated = uEsts.Sum(e => e.TotalEstimated);
            var actual = uEsts.Sum(e => e.ActualCost);
            var remaining = approved - Math.Max(actual, estimated);
            var utilPct = approved > 0 ? Math.Round(Math.Max(actual, estimated) * 100m / approved, 1) : 0m;
            var alert = approved > 0 && Math.Max(actual, estimated) > approved ? "عبور از بودجه"
                      : utilPct >= 80 ? "نزدیک سقف" : "عادی";
            return new
            {
                orgUnitId = u.Id, orgUnitName = u.Name,
                approved, estimated, actual, remaining, utilPct, alert, note = b?.Note
            };
        }).ToList();

        var estRows = estimates.Select(e => new
        {
            e.Id, e.Year, e.CourseId, e.Title, e.OrgUnitId,
            OrgUnitName = e.OrgUnitId.HasValue && unitMap.TryGetValue(e.OrgUnitId.Value, out var un) ? un : "سازمانی",
            e.Headcount, e.Hours,
            e.InstructorFee, e.VenueFee, e.CateringFee, e.MaterialsFee, e.ExamCertFee, e.TravelMiscFee, e.IndirectCost,
            e.TotalDirect, e.TotalEstimated, e.ActualCost,
            CostPerPerson = e.Headcount > 0 ? Math.Round(e.TotalEstimated / e.Headcount, 0) : 0m,
            CostPerPersonHour = (e.Headcount > 0 && e.Hours > 0) ? Math.Round(e.TotalEstimated / (e.Headcount * e.Hours), 0) : 0m,
            e.Status, e.Note
        }).ToList();

        var totApproved = unitRows.Sum(x => x.approved);
        var totEstimated = estRows.Sum(x => x.TotalEstimated);
        var totActual = estRows.Sum(x => x.ActualCost);
        var totPersonHours = estRows.Sum(x => x.Headcount * x.Hours);

        return Ok(new
        {
            year = y,
            kpis = new
            {
                totalApproved = totApproved,
                totalEstimated = totEstimated,
                totalActual = totActual,
                utilizationPct = totApproved > 0 ? Math.Round(Math.Max(totActual, totEstimated) * 100m / totApproved, 1) : 0m,
                costPerPersonHour = totPersonHours > 0 ? Math.Round(totEstimated / totPersonHours, 0) : 0m,
                overBudgetUnits = unitRows.Count(x => x.alert == "عبور از بودجه")
            },
            unitBudgets = unitRows,
            estimates = estRows,
            units = units.Select(u => new { u.Id, u.Name }),
            courses
        });
    }

    public sealed record BudgetInput(short? Year, int OrgUnitId, decimal ApprovedAmount, string? Note);

    [HttpPost("budgets")]
    public async Task<IActionResult> UpsertBudget([FromBody] BudgetInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (input.OrgUnitId <= 0) return BadRequest(new { message = "انتخاب واحد الزامی است." });
        var y = input.Year is > 1300 ? input.Year.Value : HrmPersianCalendar.CurrentYear();
        var row = await _db.HrmLmsBudgets.FirstOrDefaultAsync(b => b.Year == y && b.OrgUnitId == input.OrgUnitId, ct);
        if (row == null)
        {
            row = new HrmLmsBudget { Year = y, OrgUnitId = input.OrgUnitId };
            _db.HrmLmsBudgets.Add(row);
        }
        row.ApprovedAmount = Math.Max(0, input.ApprovedAmount);
        row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(row);
    }

    public sealed record CostEstimateInput(
        short? Year, int? CourseId, string? Title, int? OrgUnitId,
        int Headcount, decimal Hours,
        decimal InstructorFee, decimal VenueFee, decimal CateringFee,
        decimal MaterialsFee, decimal ExamCertFee, decimal TravelMiscFee,
        decimal IndirectCost, decimal ActualCost, string? Status, string? Note);

    [HttpPost("cost-estimates")]
    public async Task<IActionResult> CreateCostEstimate([FromBody] CostEstimateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(input.Title)) return BadRequest(new { message = "عنوان دوره/برآورد الزامی است." });
        var y = input.Year is > 1300 ? input.Year.Value : HrmPersianCalendar.CurrentYear();
        var row = new HrmLmsCostEstimate
        {
            Year = y,
            CourseId = input.CourseId is > 0 ? input.CourseId : null,
            Title = Cl(input.Title, 140)!,
            OrgUnitId = input.OrgUnitId is > 0 ? input.OrgUnitId : null,
            Headcount = Math.Max(1, input.Headcount),
            Hours = Math.Max(1, input.Hours),
            InstructorFee = Math.Max(0, input.InstructorFee),
            VenueFee = Math.Max(0, input.VenueFee),
            CateringFee = Math.Max(0, input.CateringFee),
            MaterialsFee = Math.Max(0, input.MaterialsFee),
            ExamCertFee = Math.Max(0, input.ExamCertFee),
            TravelMiscFee = Math.Max(0, input.TravelMiscFee),
            IndirectCost = Math.Max(0, input.IndirectCost),
            ActualCost = Math.Max(0, input.ActualCost),
            Status = Cl(input.Status, 24) ?? "برآورد اولیه",
            Note = Cl(input.Note, 220),
            CreatedAt = DateTime.UtcNow
        };
        HrTrainingIsoEngine.ComputeEstimateTotals(row);
        _db.HrmLmsCostEstimates.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, row);
    }

    [HttpPut("cost-estimates/{id:int}")]
    public async Task<IActionResult> UpdateCostEstimate(int id, [FromBody] CostEstimateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmLmsCostEstimates.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        if (!string.IsNullOrWhiteSpace(input.Title)) row.Title = Cl(input.Title, 140)!;
        row.CourseId = input.CourseId is > 0 ? input.CourseId : null;
        row.OrgUnitId = input.OrgUnitId is > 0 ? input.OrgUnitId : null;
        row.Headcount = Math.Max(1, input.Headcount);
        row.Hours = Math.Max(1, input.Hours);
        row.InstructorFee = Math.Max(0, input.InstructorFee);
        row.VenueFee = Math.Max(0, input.VenueFee);
        row.CateringFee = Math.Max(0, input.CateringFee);
        row.MaterialsFee = Math.Max(0, input.MaterialsFee);
        row.ExamCertFee = Math.Max(0, input.ExamCertFee);
        row.TravelMiscFee = Math.Max(0, input.TravelMiscFee);
        row.IndirectCost = Math.Max(0, input.IndirectCost);
        row.ActualCost = Math.Max(0, input.ActualCost);
        if (!string.IsNullOrWhiteSpace(input.Status)) row.Status = Cl(input.Status, 24)!;
        row.Note = Cl(input.Note, 220);
        HrTrainingIsoEngine.ComputeEstimateTotals(row);
        await _db.SaveChangesAsync(ct);
        return Ok(row);
    }

    [HttpDelete("cost-estimates/{id:int}")]
    public async Task<IActionResult> DeleteCostEstimate(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmLmsCostEstimates.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        _db.HrmLmsCostEstimates.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // =========================================================================
    //  ISO 10015 — مرحله ۲:
    //  ۱) تقویم ۱۲ ماهه / گانت + تشخیص تداخل مدرس، مکان و فراگیران
    //  ۲) حضور و غیاب کلاسی ماتریسی + «حاضر کردن همه» + خروجی چاپی A4
    //  ۳) ارزیابی اثربخشی ۴ سطحی کرک‌پاتریک (L1–L4 + ROI)
    //  ۴) صدور، ابطال و استعلام اصالت گواهینامه‌های رسمی
    // =========================================================================

    [HttpGet("schedule")]
    public async Task<IActionResult> GetSchedule(
        [FromQuery] int? year,
        [FromQuery] int? month,
        [FromQuery] int? instructorId,
        [FromQuery] int? categoryId,
        CancellationToken ct = default)
    {
        var y = year is > 1300 ? year.Value : HrmPersianCalendar.CurrentYear();
        var courses = await _db.HrmLmsCourses.AsNoTracking().OrderBy(c => c.Title).ToListAsync(ct);
        var categories = await _db.HrmLmsCategories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Title, ct);
        var instructors = await _db.HrmLmsInstructors.AsNoTracking().ToDictionaryAsync(i => i.Id, i => i.FullName, ct);
        var sessions = await _db.HrmLmsSessions.AsNoTracking().OrderBy(s => s.SessionDate).ThenBy(s => s.StartTime).ToListAsync(ct);
        var enrollments = await _db.HrmLmsEnrollments.AsNoTracking().Where(e => e.Status != "انصراف").ToListAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().ToDictionaryAsync(p => p.Id, p => (p.FirstName + " " + p.LastName).Trim(), ct);

        var courseMap = courses.ToDictionary(c => c.Id);
        var activePersonsByCourse = enrollments
            .GroupBy(e => e.CourseId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.PersonId).ToHashSet());

        // تشخیص تداخل روی کل جلسات فعال سال انتخابی (یا همهٔ جلسات)
        var yearSessions = sessions.Where(s =>
        {
            var (sy, _) = HrTrainingStage2Engine.ExtractJalaliYearMonth(s.SessionDate);
            return sy == y || sy == 0;
        }).ToList();

        var conflicts = HrTrainingStage2Engine.DetectScheduleConflicts(
            yearSessions, courseMap, instructors, activePersonsByCourse, persons);

        // اعمال فیلترهای کاربر روی لیست نمایشی
        var filteredSessions = yearSessions.Where(s =>
        {
            if (!courseMap.TryGetValue(s.CourseId, out var c)) return false;
            if (instructorId is > 0 && c.InstructorId != instructorId) return false;
            if (categoryId is > 0 && c.CategoryId != categoryId) return false;
            if (month is >= 1 and <= 12)
            {
                var (_, sm) = HrTrainingStage2Engine.ExtractJalaliYearMonth(s.SessionDate);
                if (sm != month) return false;
            }
            return true;
        }).ToList();

        var conflictSessionIds = conflicts.SelectMany(x => new[] { x.SessionAId, x.SessionBId }).ToHashSet();

        // خلاصهٔ ۱۲ ماهه برای نمودار و گانت
        var months = Enumerable.Range(1, 12).Select(m =>
        {
            var ms = filteredSessions.Where(s => HrTrainingStage2Engine.ExtractJalaliYearMonth(s.SessionDate).Month == m && s.Status != "لغو").ToList();
            decimal hrs = 0m;
            foreach (var s in ms)
            {
                var mins = HrTrainingStage2Engine.ParseMinutes(s.EndTime) - HrTrainingStage2Engine.ParseMinutes(s.StartTime);
                hrs += mins > 0 ? Math.Round(mins / 60m, 1) : 2m;
            }
            return new
            {
                month = m,
                name = HrTrainingStage2Engine.JalaliMonths[m - 1],
                sessionCount = ms.Count,
                courseCount = ms.Select(x => x.CourseId).Distinct().Count(),
                hours = Math.Round(hrs, 1),
                conflictCount = ms.Count(x => conflictSessionIds.Contains(x.Id))
            };
        }).ToList();

        // ردیف‌های گانت به تفکیک دوره
        var ganttCourses = courses
            .Where(c => (!instructorId.HasValue || instructorId <= 0 || c.InstructorId == instructorId)
                     && (!categoryId.HasValue || categoryId <= 0 || c.CategoryId == categoryId))
            .Select(c =>
            {
                var cs = filteredSessions.Where(s => s.CourseId == c.Id).OrderBy(s => s.SessionDate).ToList();
                var enrolledCnt = activePersonsByCourse.TryGetValue(c.Id, out var set) ? set.Count : 0;
                var monthFlags = Enumerable.Range(1, 12).Select(m =>
                {
                    var cnt = cs.Count(s => HrTrainingStage2Engine.ExtractJalaliYearMonth(s.SessionDate).Month == m && s.Status != "لغو");
                    var hasConf = cs.Any(s => HrTrainingStage2Engine.ExtractJalaliYearMonth(s.SessionDate).Month == m && conflictSessionIds.Contains(s.Id));
                    return new { month = m, count = cnt, hasConflict = hasConf };
                }).ToList();

                return new
                {
                    courseId = c.Id,
                    code = c.Code,
                    title = c.Title,
                    category = categories.TryGetValue(c.CategoryId, out var ctTitle) ? ctTitle : "—",
                    instructor = c.InstructorId.HasValue && instructors.TryGetValue(c.InstructorId.Value, out var inNm) ? inNm : "تعیین‌نشده",
                    kind = c.Kind,
                    hours = c.Hours,
                    capacity = c.Capacity,
                    enrolled = enrolledCnt,
                    sessionCount = cs.Count,
                    heldCount = cs.Count(s => s.Status == "برگزارشده"),
                    firstDate = cs.FirstOrDefault()?.SessionDate ?? "—",
                    lastDate = cs.LastOrDefault()?.SessionDate ?? "—",
                    hasConflict = cs.Any(s => conflictSessionIds.Contains(s.Id)),
                    months = monthFlags
                };
            })
            .OrderByDescending(x => x.sessionCount)
            .ThenBy(x => x.title)
            .ToList();

        var sessionRows = filteredSessions.Select(s =>
        {
            var c = courseMap[s.CourseId];
            var (_, sm) = HrTrainingStage2Engine.ExtractJalaliYearMonth(s.SessionDate);
            return new
            {
                s.Id,
                s.CourseId,
                courseCode = c.Code,
                courseTitle = c.Title,
                instructor = c.InstructorId.HasValue && instructors.TryGetValue(c.InstructorId.Value, out var inNm) ? inNm : "—",
                s.No,
                s.SessionDate,
                month = sm,
                s.StartTime,
                s.EndTime,
                room = string.IsNullOrWhiteSpace(s.Room) ? "—" : s.Room,
                s.Capacity,
                enrolled = activePersonsByCourse.TryGetValue(s.CourseId, out var set) ? set.Count : 0,
                s.Status,
                hasConflict = conflictSessionIds.Contains(s.Id)
            };
        }).ToList();

        return Ok(new
        {
            year = y,
            kpis = new
            {
                totalSessions = filteredSessions.Count(s => s.Status != "لغو"),
                heldSessions = filteredSessions.Count(s => s.Status == "برگزارشده"),
                upcomingSessions = filteredSessions.Count(s => s.Status == "در انتظار"),
                totalHours = Math.Round(months.Sum(m => m.hours), 1),
                conflictCount = conflicts.Count,
                criticalConflicts = conflicts.Count(x => x.Severity == "بحرانی")
            },
            months,
            ganttCourses,
            sessions = sessionRows,
            conflicts,
            courses = courses.Select(c => new { c.Id, c.Code, c.Title, c.Capacity }).ToList(),
            instructors = instructors.Select(kv => new { id = kv.Key, name = kv.Value }).OrderBy(x => x.name).ToList(),
            categories = categories.Select(kv => new { id = kv.Key, title = kv.Value }).OrderBy(x => x.title).ToList()
        });
    }

    public sealed record CheckConflictInput(int CourseId, string SessionDate, string StartTime, string EndTime, string? Room, int? IgnoreSessionId);

    [HttpPost("schedule/check-conflict")]
    public async Task<IActionResult> CheckScheduleConflict([FromBody] CheckConflictInput input, CancellationToken ct)
    {
        if (input.CourseId <= 0 || string.IsNullOrWhiteSpace(input.SessionDate))
            return Ok(new { hasConflict = false, conflicts = Array.Empty<object>() });

        var courses = await _db.HrmLmsCourses.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        if (!courses.ContainsKey(input.CourseId))
            return BadRequest(new { message = "دوره یافت نشد." });

        var instructors = await _db.HrmLmsInstructors.AsNoTracking().ToDictionaryAsync(i => i.Id, i => i.FullName, ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().ToDictionaryAsync(p => p.Id, p => (p.FirstName + " " + p.LastName).Trim(), ct);
        var enrollments = await _db.HrmLmsEnrollments.AsNoTracking().Where(e => e.Status != "انصراف").ToListAsync(ct);
        var activePersonsByCourse = enrollments
            .GroupBy(e => e.CourseId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.PersonId).ToHashSet());

        var sameDay = await _db.HrmLmsSessions.AsNoTracking()
            .Where(s => s.SessionDate == input.SessionDate.Trim() && s.Status != "لغو")
            .ToListAsync(ct);
        if (input.IgnoreSessionId is > 0)
            sameDay = sameDay.Where(s => s.Id != input.IgnoreSessionId.Value).ToList();

        var probe = new HrmLmsSession
        {
            Id = -999,
            CourseId = input.CourseId,
            SessionDate = input.SessionDate.Trim(),
            StartTime = input.StartTime.Trim(),
            EndTime = input.EndTime.Trim(),
            Room = input.Room?.Trim(),
            Status = "در انتظار"
        };
        sameDay.Add(probe);

        var all = HrTrainingStage2Engine.DetectScheduleConflicts(sameDay, courses, instructors, activePersonsByCourse, persons)
            .Where(c => c.SessionAId == -999 || c.SessionBId == -999)
            .ToList();

        return Ok(new { hasConflict = all.Count > 0, conflicts = all });
    }

    // =========================================================================
    //  ۲) حضور و غیاب کلاسی ماتریسی + آستانهٔ حضور + خروجی چاپی A4
    // =========================================================================

    [HttpGet("attendance-matrix/{courseId:int}")]
    public async Task<IActionResult> GetAttendanceMatrix(int courseId, [FromQuery] decimal minThreshold = 75m, CancellationToken ct = default)
    {
        var course = await _db.HrmLmsCourses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == courseId, ct);
        if (course == null) return NotFound(new { message = "دوره یافت نشد." });

        var instructor = course.InstructorId.HasValue
            ? await _db.HrmLmsInstructors.AsNoTracking().FirstOrDefaultAsync(i => i.Id == course.InstructorId.Value, ct)
            : null;
        var category = await _db.HrmLmsCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == course.CategoryId, ct);

        var sessions = await _db.HrmLmsSessions.AsNoTracking()
            .Where(s => s.CourseId == courseId)
            .OrderBy(s => s.No).ThenBy(s => s.SessionDate)
            .ToListAsync(ct);

        var enrollments = await _db.HrmLmsEnrollments.AsNoTracking()
            .Where(e => e.CourseId == courseId && e.Status != "انصراف")
            .OrderBy(e => e.Id)
            .ToListAsync(ct);

        var personIds = enrollments.Select(e => e.PersonId).Distinct().ToList();
        var persons = await _db.HrmEmpPersons.AsNoTracking()
            .Where(p => personIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);
        var empUnits = await _db.HrmEmpEmployments.AsNoTracking()
            .Where(e => personIds.Contains(e.PersonId))
            .GroupBy(e => e.PersonId)
            .ToDictionaryAsync(g => g.Key, g => g.OrderByDescending(x => x.Id).First().OrgUnitId, ct);
        var units = await _db.HrmBaseOrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var enrollIds = enrollments.Select(e => e.Id).ToList();
        var attRows = await _db.HrmLmsAttendances.AsNoTracking()
            .Where(a => enrollIds.Contains(a.EnrollmentId))
            .ToListAsync(ct);
        var attMap = attRows.ToDictionary(a => (a.EnrollmentId, a.SessionId));

        var heldCount = sessions.Count(s => s.Status == "برگزارشده");
        var totalActiveSessions = sessions.Count(s => s.Status != "لغو");
        var denomSessions = heldCount > 0 ? heldCount : totalActiveSessions;

        var rows = enrollments.Select(en =>
        {
            persons.TryGetValue(en.PersonId, out var p);
            var unitName = empUnits.TryGetValue(en.PersonId, out var uid) && uid.HasValue && units.TryGetValue(uid.Value, out var un) ? un : "—";
            var cells = sessions.Select(s =>
            {
                attMap.TryGetValue((en.Id, s.Id), out var a);
                return new
                {
                    sessionId = s.Id,
                    status = a?.Status ?? "ثبت‌نشده",
                    minutesLate = a?.MinutesLate ?? 0
                };
            }).ToList();

            var presentOrLate = cells.Count(c => c.status is "حاضر" or "تأخیر" or "تاخیر");
            var absentCount = cells.Count(c => c.status == "غایب");
            var leaveCount = cells.Count(c => c.status == "مرخصی");
            var pct = denomSessions > 0
                ? HrTrainingEngine.AttendancePercentOf(presentOrLate, denomSessions)
                : en.AttendancePercent;

            return new
            {
                enrollmentId = en.Id,
                personId = en.PersonId,
                personnelCode = p?.PersonnelCode ?? "—",
                personName = p?.FullName ?? $"#{en.PersonId}",
                orgUnit = unitName,
                enrollmentStatus = en.Status,
                progress = en.Progress,
                attendancePercent = pct,
                presentCount = presentOrLate,
                absentCount,
                leaveCount,
                meetsThreshold = pct >= minThreshold,
                cells
            };
        }).OrderBy(r => r.personName).ToList();

        return Ok(new
        {
            course = new
            {
                course.Id,
                course.Code,
                course.Title,
                course.Hours,
                course.Kind,
                course.Level,
                category = category?.Title ?? "—",
                instructor = instructor?.FullName ?? "—",
                room = sessions.FirstOrDefault()?.Room ?? "—"
            },
            minThreshold,
            heldCount,
            totalSessions = sessions.Count,
            eligibleCount = rows.Count(r => r.meetsThreshold),
            belowThresholdCount = rows.Count(r => !r.meetsThreshold),
            avgAttendance = rows.Count == 0 ? 0m : Math.Round(rows.Average(r => r.attendancePercent), 1),
            sessions = sessions.Select(s => new
            {
                s.Id, s.No, s.SessionDate, s.StartTime, s.EndTime, room = s.Room ?? "—", s.Status
            }).ToList(),
            rows
        });
    }

    public sealed record BulkAttendanceCell(int EnrollmentId, int SessionId, string Status, int MinutesLate);
    public sealed record BulkAttendanceInput(int CourseId, int? MarkAllPresentSessionId, List<BulkAttendanceCell>? Cells);

    [HttpPost("attendance-matrix/bulk")]
    public async Task<IActionResult> SaveAttendanceMatrixBulk([FromBody] BulkAttendanceInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (input.CourseId <= 0) return BadRequest(new { message = "دوره انتخاب نشده است." });

        var enrollments = await _db.HrmLmsEnrollments
            .Where(e => e.CourseId == input.CourseId && e.Status != "انصراف")
            .ToListAsync(ct);
        var sessions = await _db.HrmLmsSessions
            .Where(s => s.CourseId == input.CourseId)
            .ToListAsync(ct);

        if (enrollments.Count == 0 || sessions.Count == 0)
            return BadRequest(new { message = "ثبت‌نام یا جلسه‌ای برای این دوره یافت نشد." });

        var enrollIds = enrollments.Select(e => e.Id).ToHashSet();
        var sessionIds = sessions.Select(s => s.Id).ToHashSet();
        var existing = await _db.HrmLmsAttendances
            .Where(a => enrollIds.Contains(a.EnrollmentId) && sessionIds.Contains(a.SessionId))
            .ToListAsync(ct);
        var map = existing.ToDictionary(a => (a.EnrollmentId, a.SessionId));

        var updated = 0;

        if (input.MarkAllPresentSessionId is > 0 && sessionIds.Contains(input.MarkAllPresentSessionId.Value))
        {
            var sid = input.MarkAllPresentSessionId.Value;
            foreach (var en in enrollments)
            {
                if (map.TryGetValue((en.Id, sid), out var row))
                {
                    row.Status = "حاضر";
                    row.MinutesLate = 0;
                }
                else
                {
                    var nr = new HrmLmsAttendance { EnrollmentId = en.Id, SessionId = sid, Status = "حاضر", MinutesLate = 0 };
                    _db.HrmLmsAttendances.Add(nr);
                    map[(en.Id, sid)] = nr;
                }
                updated++;
            }
            var sess = sessions.First(s => s.Id == sid);
            if (sess.Status == "در انتظار") sess.Status = "برگزارشده";
        }

        if (input.Cells != null)
        {
            foreach (var c in input.Cells)
            {
                if (!enrollIds.Contains(c.EnrollmentId) || !sessionIds.Contains(c.SessionId)) continue;
                var st = Cl(c.Status, 20) ?? "حاضر";
                if (st == "ثبت‌نشده") continue;
                var late = st is "تأخیر" or "تاخیر" ? Math.Max(0, c.MinutesLate) : 0;

                if (map.TryGetValue((c.EnrollmentId, c.SessionId), out var row))
                {
                    row.Status = st;
                    row.MinutesLate = late;
                }
                else
                {
                    var nr = new HrmLmsAttendance { EnrollmentId = c.EnrollmentId, SessionId = c.SessionId, Status = st, MinutesLate = late };
                    _db.HrmLmsAttendances.Add(nr);
                    map[(c.EnrollmentId, c.SessionId)] = nr;
                }
                updated++;
            }
        }

        await _db.SaveChangesAsync(ct);

        // بازمحاسبهٔ درصد حضور و پیشرفت کلی همهٔ فراگیران دوره
        var heldCount = sessions.Count(s => s.Status == "برگزارشده");
        var denom = heldCount > 0 ? heldCount : sessions.Count(s => s.Status != "لغو");
        var exams = await _db.HrmLmsExams.AsNoTracking().Where(x => x.CourseId == input.CourseId).ToListAsync(ct);
        var examIds = exams.Select(x => x.Id).ToList();
        var examResults = examIds.Count == 0
            ? new List<HrmLmsExamResult>()
            : await _db.HrmLmsExamResults.AsNoTracking().Where(r => examIds.Contains(r.ExamId)).ToListAsync(ct);

        foreach (var en in enrollments)
        {
            var presentCount = map.Values.Count(a => a.EnrollmentId == en.Id && a.Status is "حاضر" or "تأخیر" or "تاخیر");
            en.AttendancePercent = denom > 0 ? HrTrainingEngine.AttendancePercentOf(presentCount, denom) : 0m;

            var bestResult = examResults.Where(r => r.PersonId == en.PersonId).OrderByDescending(r => r.Score).FirstOrDefault();
            if (bestResult != null)
            {
                var ex = exams.FirstOrDefault(x => x.Id == bestResult.ExamId);
                en.Progress = HrTrainingEngine.ProgressOf(en.AttendancePercent, bestResult.Score, ex?.MaxScore ?? 100m);
            }
            else
            {
                en.Progress = Math.Max(en.Progress, (int)Math.Round(en.AttendancePercent * HrTrainingEngine.AttendanceWeight / 100m));
            }
        }

        await _db.SaveChangesAsync(ct);
        return Ok(new { updated, enrollmentsRecalculated = enrollments.Count });
    }

    // =========================================================================
    //  ۳) ارزیابی اثربخشی ۴ سطحی کرک‌پاتریک (L1–L4 + Phillips ROI)
    // =========================================================================

    [HttpGet("evaluations")]
    public async Task<IActionResult> GetEvaluations([FromQuery] int? courseId, [FromQuery] int? level, CancellationToken ct = default)
    {
        var q = _db.HrmLmsEvaluations.AsNoTracking().AsQueryable();
        if (courseId is > 0) q = q.Where(x => x.CourseId == courseId.Value);
        if (level is >= 1 and <= 4) q = q.Where(x => x.Level == level.Value);

        var rows = await q.OrderByDescending(x => x.Id).ToListAsync(ct);
        var allForStats = courseId is > 0
            ? await _db.HrmLmsEvaluations.AsNoTracking().Where(x => x.CourseId == courseId.Value).ToListAsync(ct)
            : await _db.HrmLmsEvaluations.AsNoTracking().ToListAsync(ct);

        var courses = await _db.HrmLmsCourses.AsNoTracking().OrderBy(c => c.Title).ToListAsync(ct);
        var courseMap = courses.ToDictionary(c => c.Id, c => c.Title);
        var persons = await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.LastName).ThenBy(p => p.FirstName).ToListAsync(ct);
        var personMap = persons.ToDictionary(p => p.Id, p => p.FullName);

        decimal AvgLevel(int lv)
        {
            var list = allForStats.Where(x => x.Level == lv).ToList();
            return list.Count == 0 ? 0m : Math.Round(list.Average(x => x.OverallScore), 1);
        }

        var l2List = allForStats.Where(x => x.Level == 2 && x.LearningGain.HasValue).ToList();
        var avgGain = l2List.Count == 0 ? 0m : Math.Round(l2List.Average(x => x.LearningGain!.Value), 1);
        var l4List = allForStats.Where(x => x.Level == 4 && x.RoiPercent.HasValue).ToList();
        var avgRoi = l4List.Count == 0 ? 0m : Math.Round(l4List.Average(x => x.RoiPercent!.Value), 1);

        // فراگیران تکمیل‌شده که هنوز ارزیابی رفتار سرپرست (L3) برایشان ثبت نشده است
        var l3DoneSet = allForStats.Where(x => x.Level == 3 && x.PersonId.HasValue)
            .Select(x => (x.CourseId, x.PersonId!.Value)).ToHashSet();
        var pendingL3 = (await _db.HrmLmsEnrollments.AsNoTracking()
            .Where(e => e.Status == "تکمیل‌شده" || e.Progress >= 75)
            .OrderByDescending(e => e.Id)
            .Take(40)
            .ToListAsync(ct))
            .Where(e => (!courseId.HasValue || courseId <= 0 || e.CourseId == courseId.Value)
                     && !l3DoneSet.Contains((e.CourseId, e.PersonId)))
            .Take(12)
            .Select(e => new
            {
                enrollmentId = e.Id,
                e.CourseId,
                courseTitle = courseMap.TryGetValue(e.CourseId, out var ctTitle) ? ctTitle : "—",
                e.PersonId,
                personName = personMap.TryGetValue(e.PersonId, out var pn) ? pn : $"#{e.PersonId}",
                e.EnrolledDate,
                dueDate = HrTrainingStage2Engine.AddJalaliMonths(e.EnrolledDate, 2) ?? HrmPersianCalendar.Today()
            }).ToList();

        return Ok(new
        {
            summary = new
            {
                total = allForStats.Count,
                l1Count = allForStats.Count(x => x.Level == 1),
                l2Count = allForStats.Count(x => x.Level == 2),
                l3Count = allForStats.Count(x => x.Level == 3),
                l4Count = allForStats.Count(x => x.Level == 4),
                l1Avg = AvgLevel(1),
                l2Avg = AvgLevel(2),
                l2AvgGain = avgGain,
                l3Avg = AvgLevel(3),
                l4Avg = AvgLevel(4),
                l4AvgRoi = avgRoi
            },
            rows = rows.Select(x => new
            {
                x.Id,
                x.CourseId,
                courseTitle = courseMap.TryGetValue(x.CourseId, out var ctTitle) ? ctTitle : "—",
                x.PersonId,
                personName = x.PersonId.HasValue && personMap.TryGetValue(x.PersonId.Value, out var pn) ? pn : "کل دوره",
                x.EnrollmentId,
                x.Level,
                x.EvalDate,
                x.EvaluatorName,
                x.Metric1, x.Metric2, x.Metric3, x.Metric4,
                x.OverallScore,
                x.PreTestScore, x.PostTestScore, x.LearningGain,
                normalizedGain = (x.Level == 2 && x.PreTestScore.HasValue && x.PostTestScore.HasValue)
                    ? HrTrainingStage2Engine.ComputeNormalizedGain(x.PreTestScore.Value, x.PostTestScore.Value)
                    : (decimal?)null,
                x.FollowUpDueDate,
                x.KpiTitle, x.KpiBefore, x.KpiAfter,
                x.EstimatedBenefit, x.BaseCost, x.RoiPercent,
                x.Comment
            }).ToList(),
            pendingL3,
            courses = courses.Select(c => new { c.Id, c.Code, c.Title, c.Cost }).ToList(),
            persons = persons.Select(p => new { p.Id, p.PersonnelCode, p.FullName }).ToList()
        });
    }

    public sealed record EvaluationInput(
        int CourseId, int? PersonId, int? EnrollmentId, int Level,
        string? EvalDate, string? EvaluatorName,
        int Metric1, int Metric2, int Metric3, int Metric4,
        decimal? PreTestScore, decimal? PostTestScore,
        string? FollowUpDueDate,
        string? KpiTitle, decimal? KpiBefore, decimal? KpiAfter,
        decimal? EstimatedBenefit, decimal? BaseCost,
        string? Comment);

    [HttpPost("evaluations")]
    public async Task<IActionResult> CreateEvaluation([FromBody] EvaluationInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.CourseId <= 0) return BadRequest(new { message = "دوره انتخاب نشده است." });
        if (input.Level is < 1 or > 4) return BadRequest(new { message = "سطح کرک‌پاتریک باید بین ۱ تا ۴ باشد." });

        var row = new HrmLmsEvaluation
        {
            CourseId = input.CourseId,
            PersonId = input.PersonId is > 0 ? input.PersonId : null,
            EnrollmentId = input.EnrollmentId is > 0 ? input.EnrollmentId : null,
            Level = input.Level,
            EvalDate = Cl(input.EvalDate, 10) ?? HrmPersianCalendar.Today(),
            EvaluatorName = Cl(input.EvaluatorName, 80) ?? (string.IsNullOrWhiteSpace(MyUsername) ? "واحد آموزش" : MyUsername),
            Metric1 = input.Metric1,
            Metric2 = input.Metric2,
            Metric3 = input.Metric3,
            Metric4 = input.Metric4,
            PreTestScore = input.PreTestScore,
            PostTestScore = input.PostTestScore,
            FollowUpDueDate = Cl(input.FollowUpDueDate, 10),
            KpiTitle = Cl(input.KpiTitle, 120),
            KpiBefore = input.KpiBefore,
            KpiAfter = input.KpiAfter,
            EstimatedBenefit = input.EstimatedBenefit,
            BaseCost = input.BaseCost,
            Comment = Cl(input.Comment, 400),
            CreatedAt = DateTime.UtcNow
        };
        HrTrainingStage2Engine.ComputeEvaluationScores(row);
        _db.HrmLmsEvaluations.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, row);
    }

    [HttpDelete("evaluations/{id:int}")]
    public async Task<IActionResult> DeleteEvaluation(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmLmsEvaluations.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        _db.HrmLmsEvaluations.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // =========================================================================
    //  ۴) صدور، مدیریت و استعلام اصالت گواهینامه‌های رسمی آموزشی
    // =========================================================================

    [HttpGet("certificates")]
    public async Task<IActionResult> GetCertificates([FromQuery] int? courseId, [FromQuery] int? personId, CancellationToken ct = default)
    {
        var courses = await _db.HrmLmsCourses.AsNoTracking().OrderBy(c => c.Title).ToListAsync(ct);
        var courseMap = courses.ToDictionary(c => c.Id);
        var instructors = await _db.HrmLmsInstructors.AsNoTracking().ToDictionaryAsync(i => i.Id, i => i.FullName, ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var empUnits = await _db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(e => e.PersonId)
            .ToDictionaryAsync(g => g.Key, g => g.OrderByDescending(x => x.Id).First().OrgUnitId, ct);
        var units = await _db.HrmBaseOrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var certQ = _db.HrmLmsCertificates.AsNoTracking().AsQueryable();
        if (courseId is > 0) certQ = certQ.Where(c => c.CourseId == courseId.Value);
        if (personId is > 0) certQ = certQ.Where(c => c.PersonId == personId.Value);
        var certs = await certQ.OrderByDescending(c => c.Id).ToListAsync(ct);

        var issuedEnrollIds = (await _db.HrmLmsCertificates.AsNoTracking()
            .Where(c => c.Status == "صادرشده")
            .Select(c => c.EnrollmentId)
            .ToListAsync(ct)).ToHashSet();

        var enrollments = await _db.HrmLmsEnrollments.AsNoTracking()
            .Where(e => e.Status != "انصراف")
            .ToListAsync(ct);
        var exams = await _db.HrmLmsExams.AsNoTracking().ToListAsync(ct);
        var examCourseMap = exams.ToDictionary(x => x.Id, x => x.CourseId);
        var examResults = await _db.HrmLmsExamResults.AsNoTracking().ToListAsync(ct);

        var eligiblePending = enrollments
            .Where(e => !issuedEnrollIds.Contains(e.Id)
                     && (!courseId.HasValue || courseId <= 0 || e.CourseId == courseId.Value)
                     && (!personId.HasValue || personId <= 0 || e.PersonId == personId.Value))
            .Select(e =>
            {
                var pResults = examResults.Where(r => r.PersonId == e.PersonId && examCourseMap.TryGetValue(r.ExamId, out var cid) && cid == e.CourseId).ToList();
                bool? passed = pResults.Count == 0 ? null : pResults.Any(r => r.IsPassed);
                var ok = HrTrainingStage2Engine.IsEligibleForCertificate(e.AttendancePercent, e.Progress, passed);
                return new { e, ok, passed };
            })
            .Where(x => x.ok)
            .Select(x =>
            {
                courseMap.TryGetValue(x.e.CourseId, out var c);
                persons.TryGetValue(x.e.PersonId, out var p);
                return new
                {
                    enrollmentId = x.e.Id,
                    x.e.CourseId,
                    courseCode = c?.Code ?? "—",
                    courseTitle = c?.Title ?? "—",
                    courseHours = c?.Hours ?? 0m,
                    x.e.PersonId,
                    personnelCode = p?.PersonnelCode ?? "—",
                    personName = p?.FullName ?? $"#{x.e.PersonId}",
                    x.e.AttendancePercent,
                    x.e.Progress,
                    examPassed = x.passed
                };
            }).ToList();

        return Ok(new
        {
            kpis = new
            {
                issuedCount = certs.Count(c => c.Status == "صادرشده"),
                revokedCount = certs.Count(c => c.Status == "ابطال‌شده"),
                eligiblePendingCount = eligiblePending.Count,
                totalCertifiedHours = Math.Round(certs.Where(c => c.Status == "صادرشده").Sum(c => c.CourseHours), 1)
            },
            certificates = certs.Select(c =>
            {
                courseMap.TryGetValue(c.CourseId, out var cr);
                persons.TryGetValue(c.PersonId, out var p);
                var unitName = empUnits.TryGetValue(c.PersonId, out var uid) && uid.HasValue && units.TryGetValue(uid.Value, out var un) ? un : "—";
                return new
                {
                    c.Id,
                    c.CertificateNo,
                    c.VerifyCode,
                    c.EnrollmentId,
                    c.CourseId,
                    courseCode = cr?.Code ?? "—",
                    courseTitle = cr?.Title ?? "—",
                    c.PersonId,
                    personnelCode = p?.PersonnelCode ?? "—",
                    personName = p?.FullName ?? $"#{c.PersonId}",
                    nationalCode = p?.NationalId ?? "—",
                    orgUnit = unitName,
                    c.IssueDate,
                    c.ExpiryDate,
                    c.FinalScore,
                    c.AttendancePercent,
                    c.CourseHours,
                    instructorName = c.InstructorName ?? (cr?.InstructorId != null && instructors.TryGetValue(cr.InstructorId.Value, out var inNm) ? inNm : "—"),
                    c.SignerTitle,
                    c.SignerName,
                    c.Status,
                    c.RevokeReason
                };
            }).ToList(),
            eligiblePending,
            courses = courses.Select(c => new { c.Id, c.Code, c.Title }).ToList()
        });
    }

    public sealed record IssueCertificateInput(int? EnrollmentId, int? CourseId, string? SignerTitle, string? SignerName);

    [HttpPost("certificates/issue")]
    public async Task<IActionResult> IssueCertificates([FromBody] IssueCertificateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;

        var courses = await _db.HrmLmsCourses.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        var instructors = await _db.HrmLmsInstructors.AsNoTracking().ToDictionaryAsync(i => i.Id, i => i.FullName, ct);
        var refresherByCourse = await _db.HrmLmsJobRequirements.AsNoTracking()
            .Where(r => r.IsActive && r.RefresherMonths > 0)
            .GroupBy(r => r.CourseId)
            .ToDictionaryAsync(g => g.Key, g => g.Max(x => x.RefresherMonths), ct);

        var issuedEnrollIds = (await _db.HrmLmsCertificates.AsNoTracking()
            .Where(c => c.Status == "صادرشده")
            .Select(c => c.EnrollmentId)
            .ToListAsync(ct)).ToHashSet();

        var q = _db.HrmLmsEnrollments.Where(e => e.Status != "انصراف");
        if (input.EnrollmentId is > 0) q = q.Where(e => e.Id == input.EnrollmentId.Value);
        else if (input.CourseId is > 0) q = q.Where(e => e.CourseId == input.CourseId.Value);

        var candidates = await q.ToListAsync(ct);
        var exams = await _db.HrmLmsExams.AsNoTracking().ToListAsync(ct);
        var examCourseMap = exams.ToDictionary(x => x.Id, x => x.CourseId);
        var examResults = await _db.HrmLmsExamResults.AsNoTracking().ToListAsync(ct);

        var existingCount = await _db.HrmLmsCertificates.CountAsync(ct);
        var today = HrmPersianCalendar.Today();
        var curYear = HrmPersianCalendar.CurrentYear();
        var signerTitle = Cl(input.SignerTitle, 80) ?? "مدیر آموزش و توسعه سرمایه انسانی";
        var signerName = Cl(input.SignerName, 80) ?? "مدیریت منابع انسانی";

        var created = new List<HrmLmsCertificate>();
        foreach (var en in candidates)
        {
            if (issuedEnrollIds.Contains(en.Id)) continue;
            if (!courses.TryGetValue(en.CourseId, out var c)) continue;

            var pResults = examResults.Where(r => r.PersonId == en.PersonId && examCourseMap.TryGetValue(r.ExamId, out var cid) && cid == en.CourseId).ToList();
            bool? passed = pResults.Count == 0 ? null : pResults.Any(r => r.IsPassed);

            // برای صدور گروهی حتماً شرط واجدشرایط بودن را چک کن
            if (input.EnrollmentId is null or <= 0 && !HrTrainingStage2Engine.IsEligibleForCertificate(en.AttendancePercent, en.Progress, passed))
                continue;

            var seq = existingCount + created.Count + 1;
            var insName = c.InstructorId.HasValue && instructors.TryGetValue(c.InstructorId.Value, out var inNm) ? inNm : "مدرس رسمی دوره";
            var refMonths = refresherByCourse.TryGetValue(c.Id, out var rm) ? rm : 0;
            var cert = new HrmLmsCertificate
            {
                CertificateNo = HrTrainingStage2Engine.GenerateCertificateNo(curYear, c.Code, seq),
                VerifyCode = HrTrainingStage2Engine.GenerateVerifyCode(c.Id, en.PersonId, seq),
                EnrollmentId = en.Id,
                CourseId = c.Id,
                PersonId = en.PersonId,
                IssueDate = today,
                ExpiryDate = refMonths > 0 ? HrTrainingStage2Engine.AddJalaliMonths(today, refMonths) : null,
                FinalScore = pResults.Count > 0 ? Math.Round(pResults.Max(r => r.Score), 1) : en.Progress,
                AttendancePercent = en.AttendancePercent,
                CourseHours = c.Hours,
                InstructorName = insName,
                SignerTitle = signerTitle,
                SignerName = signerName,
                Status = "صادرشده",
                CreatedAt = DateTime.UtcNow
            };
            _db.HrmLmsCertificates.Add(cert);
            created.Add(cert);

            if (en.Status != "تکمیل‌شده")
            {
                en.Status = "تکمیل‌شده";
                if (en.Progress < 100) en.Progress = 100;
            }
        }

        await _db.SaveChangesAsync(ct);
        return Ok(new { issued = created.Count, certificates = created });
    }

    public sealed record RevokeCertInput(string? Reason);

    [HttpPost("certificates/{id:int}/revoke")]
    public async Task<IActionResult> RevokeCertificate(int id, [FromBody] RevokeCertInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var cert = await _db.HrmLmsCertificates.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (cert == null) return NotFound();
        cert.Status = "ابطال‌شده";
        cert.RevokeReason = Cl(input.Reason, 200) ?? "ابطال توسط واحد آموزش";
        await _db.SaveChangesAsync(ct);
        return Ok(cert);
    }

    [HttpGet("certificates/verify/{code}")]
    public async Task<IActionResult> VerifyCertificate(string code, CancellationToken ct)
    {
        var key = (code ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(key)) return BadRequest(new { valid = false, message = "کد استعلام وارد نشده است." });

        var cert = await _db.HrmLmsCertificates.AsNoTracking()
            .FirstOrDefaultAsync(c => c.VerifyCode.ToUpper() == key || c.CertificateNo.ToUpper() == key, ct);
        if (cert == null)
            return Ok(new { valid = false, message = "گواهینامه‌ای با این کد رهگیری یا شماره یافت نشد." });

        var person = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(p => p.Id == cert.PersonId, ct);
        var course = await _db.HrmLmsCourses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cert.CourseId, ct);

        return Ok(new
        {
            valid = cert.Status == "صادرشده",
            message = cert.Status == "صادرشده" ? "اصالت گواهینامه مورد تأیید است." : $"این گواهینامه ابطال شده است ({cert.RevokeReason}).",
            certificateNo = cert.CertificateNo,
            verifyCode = cert.VerifyCode,
            personName = person?.FullName ?? "—",
            personnelCode = person?.PersonnelCode ?? "—",
            courseTitle = course?.Title ?? "—",
            courseHours = cert.CourseHours,
            finalScore = cert.FinalScore,
            attendancePercent = cert.AttendancePercent,
            issueDate = cert.IssueDate,
            expiryDate = cert.ExpiryDate,
            status = cert.Status
        });
    }
}
