using Inventory.Api.Data;
using Inventory.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers;

/// <summary>
/// فاز ۸ منابع انسانی — روابط کار و انضباط (جدول‌های Hrm_IRC_*).
/// پرونده و گردش رسیدگی، تخلف و اخطار، کمیته و جلسه، رأی و جریمه
/// (که به تعدیلات فاز ۴ می‌رود)، شکایت کارکنان و پایان خدمت با تسویه.
/// همهٔ محاسبات (مهلت، انقضا، جریمه، سنوات، ریسک) از <see cref="HrLaborEngine"/> است.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class HrLaborController : ControllerBase
{
    private readonly AppDbContext _db;
    public HrLaborController(AppDbContext db) => _db = db;

    // ------------------------------------------------------------------ خلاصه
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var cases = await _db.HrmIrcCases.AsNoTracking().ToListAsync(ct);
        var warnings = await _db.HrmIrcWarnings.AsNoTracking().ToListAsync(ct);
        var violations = await _db.HrmIrcViolations.AsNoTracking().ToListAsync(ct);
        var decisions = await _db.HrmIrcDecisions.AsNoTracking().ToListAsync(ct);
        var penalties = await _db.HrmIrcPenalties.AsNoTracking().ToListAsync(ct);
        var grievances = await _db.HrmIrcGrievances.AsNoTracking().ToListAsync(ct);
        var terminations = await _db.HrmIrcTerminations.AsNoTracking().ToListAsync(ct);
        var hearings = await _db.HrmIrcHearings.AsNoTracking().ToListAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().CountAsync(ct);

        if (cases.Count == 0 && warnings.Count == 0) return Ok(new { hasData = false });

        var open = cases.Where(c => c.Status != "مختومه").ToList();
        var overdue = open.Count(c => HrLaborEngine.IsOverdue(c.OpenDate, c.CloseDate, c.SlaDays));

        var activeWarnings = warnings.Where(w => HrLaborEngine.WarningStatusOf(w.Status, w.IssueDate, w.EffectiveMonths) == "فعال").ToList();
        var expiredWarnings = warnings.Count(w => HrLaborEngine.WarningStatusOf(w.Status, w.IssueDate, w.EffectiveMonths) == "منقضی");
        var answeredGrievances = grievances.Count(g => g.Status is "پاسخ‌داده" or "بسته");

        return Ok(new
        {
            hasData = true,
            persons,
            cases = new
            {
                total = cases.Count,
                open = open.Count,
                closed = cases.Count - open.Count,
                overdue,
                avgAge = cases.Count == 0 ? 0 : (int)Math.Round(cases.Average(c => (double)HrLaborEngine.CaseAgeDays(c.OpenDate, c.CloseDate))),
                byKind = cases.GroupBy(c => c.Kind)
                    .Select(g => new { kind = g.Key, count = g.Count() }).OrderByDescending(x => x.count).ToList()
            },
            warnings = new
            {
                total = warnings.Count,
                active = activeWarnings.Count,
                expired = expiredWarnings,
                canceled = warnings.Count(w => w.Status == "لغو"),
                written = warnings.Count(w => w.Kind == "کتبی")
            },
            violations = new
            {
                total = violations.Count,
                severe = violations.Count(v => v.Severity == "شدید"),
                medium = violations.Count(v => v.Severity == "متوسط"),
                light = violations.Count(v => v.Severity == "کم"),
                byCategory = violations.GroupBy(v => v.Category)
                    .Select(g => new { category = g.Key, count = g.Count() }).OrderByDescending(x => x.count).ToList()
            },
            hearings = new
            {
                total = hearings.Count,
                held = hearings.Count(h => h.Status == "برگزارشده"),
                scheduled = hearings.Count(h => h.Status == "در انتظار")
            },
            decisions = new
            {
                total = decisions.Count,
                executed = decisions.Count(d => d.Status == "اجراشده"),
                pending = decisions.Count(d => d.Status == "در انتظار اجرا"),
                amount = decisions.Sum(d => d.Amount),
                byKind = decisions.GroupBy(d => d.Kind)
                    .Select(g => new { kind = g.Key, count = g.Count() }).OrderByDescending(x => x.count).ToList()
            },
            penalties = new
            {
                total = penalties.Count,
                amount = penalties.Where(p => p.Status == "اعمال‌شده").Sum(p => p.Amount),
                thisMonth = penalties.Where(p => p.Year == 1405 && p.MonthNo == 9 && p.Status == "اعمال‌شده").Sum(p => p.Amount),
                persons = penalties.Where(p => p.Status == "اعمال‌شده").Select(p => p.PersonId).Distinct().Count()
            },
            grievances = new
            {
                total = grievances.Count,
                answered = answeredGrievances,
                open = grievances.Count - answeredGrievances,
                confidential = grievances.Count(g => g.Confidentiality == "محرمانه"),
                rate = HrLaborEngine.ResponseRateOf(answeredGrievances, grievances.Count)
            },
            terminations = new
            {
                total = terminations.Count,
                executed = terminations.Count(t => t.Status == "اجراشده"),
                inProgress = terminations.Count(t => t.Status != "اجراشده"),
                severance = terminations.Sum(t => t.SeverancePay),
                settled = terminations.Sum(t => t.SeverancePay + t.LeavePay)
            }
        });
    }

    // ------------------------------------------------------------------ پرونده‌ها
    [HttpGet("cases")]
    public async Task<IActionResult> Cases([FromQuery] string? status, [FromQuery] string? kind,
        [FromQuery] string? q, [FromQuery] bool overdueOnly = false, CancellationToken ct = default)
    {
        var query = from c in _db.HrmIrcCases.AsNoTracking()
                    join p in _db.HrmEmpPersons.AsNoTracking() on c.PersonId equals p.Id into gp
                    from p in gp.DefaultIfEmpty()
                    select new
                    {
                        c.Id, c.Code, c.PersonId, c.Kind, c.Subject, c.OpenDate, c.CloseDate, c.SlaDays,
                        c.Status, c.Owner, c.Note,
                        personName = p == null ? null : p.FirstName + " " + p.LastName,
                        personnelCode = p == null ? null : p.PersonnelCode
                    };
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(kind)) query = query.Where(x => x.Kind == kind);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var needle = q.Trim();
            query = query.Where(x => x.Subject.Contains(needle) || x.Code.Contains(needle)
                || (x.personName != null && x.personName.Contains(needle)));
        }

        var rows = await query.OrderBy(x => x.OpenDate).Take(400).ToListAsync(ct);
        var actions = await _db.HrmIrcCaseActions.AsNoTracking().ToListAsync(ct);

        var shaped = rows.Select(c =>
        {
            var age = HrLaborEngine.CaseAgeDays(c.OpenDate, c.CloseDate);
            var isOverdue = HrLaborEngine.IsOverdue(c.OpenDate, c.CloseDate, c.SlaDays);
            return new
            {
                c.Id, c.Code, c.PersonId, c.Kind, c.Subject, c.OpenDate, c.CloseDate, c.SlaDays, c.Status, c.Owner, c.Note,
                c.personName, c.personnelCode, age, overdue = isOverdue,
                displayStatus = HrLaborEngine.DisplayStatusOf(c.Status, isOverdue),
                remainingDays = c.CloseDate == null ? Math.Max(0, c.SlaDays - age) : 0,
                actions = actions.Count(a => a.CaseId == c.Id)
            };
        }).Where(x => !overdueOnly || x.overdue).ToList();

        return Ok(new
        {
            count = shaped.Count,
            overdue = shaped.Count(x => x.overdue),
            open = shaped.Count(x => x.Status != "مختومه"),
            rows = shaped
        });
    }

    [HttpGet("case/{id:int}")]
    public async Task<IActionResult> CaseDetail(int id, CancellationToken ct)
    {
        var c = await _db.HrmIrcCases.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound(new { message = "پرونده یافت نشد." });

        var actions = await _db.HrmIrcCaseActions.AsNoTracking().Where(a => a.CaseId == id)
            .OrderBy(a => a.Step).ToListAsync(ct);
        var hearings = await _db.HrmIrcHearings.AsNoTracking().Where(h => h.CaseId == id)
            .OrderBy(h => h.HearingDate).ToListAsync(ct);
        var decisions = await _db.HrmIrcDecisions.AsNoTracking().Where(d => d.CaseId == id)
            .OrderByDescending(d => d.Id).ToListAsync(ct);
        var age = HrLaborEngine.CaseAgeDays(c.OpenDate, c.CloseDate);

        return Ok(new
        {
            item = c,
            age,
            overdue = HrLaborEngine.IsOverdue(c.OpenDate, c.CloseDate, c.SlaDays),
            displayStatus = HrLaborEngine.DisplayStatusOf(c.Status, HrLaborEngine.IsOverdue(c.OpenDate, c.CloseDate, c.SlaDays)),
            actions, hearings, decisions
        });
    }

    // ------------------------------------------------------------------ اخطارها
    [HttpGet("warnings")]
    public async Task<IActionResult> Warnings([FromQuery] string? status, CancellationToken ct)
    {
        var rows = await (
            from w in _db.HrmIrcWarnings.AsNoTracking()
            join p in _db.HrmEmpPersons.AsNoTracking() on w.PersonId equals p.Id
            select new
            {
                w.Id, w.PersonId, w.Code, w.Kind, w.Title, w.Reason, w.IssueDate, w.EffectiveMonths,
                w.Issuer, w.Status, w.RelatedCaseId, p.PersonnelCode, p.FirstName, p.LastName
            }).OrderByDescending(x => x.IssueDate).Take(400).ToListAsync(ct);

        var shaped = rows.Select(w =>
        {
            var computed = HrLaborEngine.WarningStatusOf(w.Status, w.IssueDate, w.EffectiveMonths);
            return new
            {
                w.Id, w.PersonId, w.Code, w.Kind, w.Title, w.Reason, w.IssueDate, w.EffectiveMonths,
                w.Issuer, w.RelatedCaseId, w.PersonnelCode, w.FirstName, w.LastName,
                computedStatus = computed,
                passedMonths = HrLaborEngine.MonthsSince(w.IssueDate),
                expiresIn = Math.Max(0, w.EffectiveMonths - HrLaborEngine.MonthsSince(w.IssueDate))
            };
        }).Where(x => string.IsNullOrWhiteSpace(status) || x.computedStatus == status).ToList();

        return Ok(new
        {
            count = shaped.Count,
            active = shaped.Count(x => x.computedStatus == "فعال"),
            rows = shaped
        });
    }

    // ------------------------------------------------------------------ تخلف‌ها
    [HttpGet("violations")]
    public async Task<IActionResult> Violations([FromQuery] string? category, [FromQuery] string? severity,
        CancellationToken ct)
    {
        var query = from v in _db.HrmIrcViolations.AsNoTracking()
                    join p in _db.HrmEmpPersons.AsNoTracking() on v.PersonId equals p.Id
                    select new
                    {
                        v.Id, v.PersonId, v.Code, v.Category, v.OccurredDate, v.Description, v.Severity,
                        v.Source, v.Status, p.PersonnelCode, p.FirstName, p.LastName
                    };
        if (!string.IsNullOrWhiteSpace(category)) query = query.Where(x => x.Category == category);
        if (!string.IsNullOrWhiteSpace(severity)) query = query.Where(x => x.Severity == severity);

        var rows = await query.OrderByDescending(x => x.OccurredDate).Take(400).ToListAsync(ct);
        return Ok(new
        {
            count = rows.Count,
            severe = rows.Count(x => x.Severity == "شدید"),
            rows,
            byCategory = rows.GroupBy(x => x.Category)
                .Select(g => new { category = g.Key, count = g.Count() }).OrderByDescending(x => x.count).ToList()
        });
    }

    // ------------------------------------------------------------------ کمیته و جلسات
    [HttpGet("committees")]
    public async Task<IActionResult> Committees(CancellationToken ct)
    {
        var committees = await _db.HrmIrcCommittees.AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct);
        var hearings = await _db.HrmIrcHearings.AsNoTracking().ToListAsync(ct);
        var rows = committees.Select(c => new
        {
            c.Id, c.Code, c.Title, c.Kind, c.Members, c.Chair, c.EstablishedDate, c.Status,
            hearings = hearings.Count(h => h.CommitteeId == c.Id),
            held = hearings.Count(h => h.CommitteeId == c.Id && h.Status == "برگزارشده")
        }).ToList();
        return Ok(new { count = rows.Count, rows });
    }

    [HttpGet("hearings")]
    public async Task<IActionResult> Hearings([FromQuery] int? committeeId, [FromQuery] string? status,
        CancellationToken ct)
    {
        var committees = await _db.HrmIrcCommittees.AsNoTracking().ToListAsync(ct);
        var cases = await _db.HrmIrcCases.AsNoTracking().ToListAsync(ct);
        var query = from h in _db.HrmIrcHearings.AsNoTracking()
                    join p in _db.HrmEmpPersons.AsNoTracking() on h.PersonId equals p.Id
                    select new
                    {
                        h.Id, h.CommitteeId, h.CaseId, h.PersonId, h.HearingDate, h.StartTime, h.Room,
                        h.Status, h.Decision, h.Minutes, p.PersonnelCode, p.FirstName, p.LastName
                    };
        if (committeeId is > 0) query = query.Where(x => x.CommitteeId == committeeId);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);

        var rows = await query.OrderByDescending(x => x.HearingDate).Take(300).ToListAsync(ct);
        var shaped = rows.Select(h => new
        {
            h.Id, h.CommitteeId, h.CaseId, h.PersonId, h.HearingDate, h.StartTime, h.Room, h.Status,
            h.Decision, h.Minutes, h.PersonnelCode, h.FirstName, h.LastName,
            committee = committees.FirstOrDefault(c => c.Id == h.CommitteeId)?.Title,
            caseCode = cases.FirstOrDefault(c => c.Id == h.CaseId)?.Code
        }).ToList();

        return Ok(new
        {
            count = shaped.Count,
            held = shaped.Count(x => x.Status == "برگزارشده"),
            rows = shaped
        });
    }

    // ------------------------------------------------------------------ آرا و جریمه‌ها
    [HttpGet("decisions")]
    public async Task<IActionResult> Decisions([FromQuery] string? status, CancellationToken ct)
    {
        var query = from d in _db.HrmIrcDecisions.AsNoTracking()
                    join p in _db.HrmEmpPersons.AsNoTracking() on d.PersonId equals p.Id
                    select new
                    {
                        d.Id, d.CaseId, d.HearingId, d.PersonId, d.Code, d.Kind, d.Reason, d.Amount,
                        d.EffectiveDate, d.Status, d.ApprovedBy, p.PersonnelCode, p.FirstName, p.LastName
                    };
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        var rows = await query.OrderByDescending(x => x.EffectiveDate).Take(400).ToListAsync(ct);
        return Ok(new
        {
            count = rows.Count,
            amount = rows.Sum(x => x.Amount),
            pending = rows.Count(x => x.Status == "در انتظار اجرا"),
            rows
        });
    }

    [HttpGet("penalties")]
    public async Task<IActionResult> Penalties([FromQuery] int? month, CancellationToken ct)
    {
        var query = from pn in _db.HrmIrcPenalties.AsNoTracking()
                    join p in _db.HrmEmpPersons.AsNoTracking() on pn.PersonId equals p.Id
                    select new
                    {
                        pn.Id, pn.DecisionId, pn.PersonId, pn.Year, pn.MonthNo, pn.Amount, pn.Kind,
                        pn.Reason, pn.Status, p.PersonnelCode, p.FirstName, p.LastName
                    };
        if (month is > 0) query = query.Where(x => x.MonthNo == month);
        var rows = await query.OrderByDescending(x => x.Year).ThenByDescending(x => x.MonthNo).Take(300).ToListAsync(ct);
        return Ok(new
        {
            count = rows.Count,
            amount = rows.Where(x => x.Status == "اعمال‌شده").Sum(x => x.Amount),
            rows
        });
    }

    // ------------------------------------------------------------------ شکایت‌ها
    [HttpGet("grievances")]
    public async Task<IActionResult> Grievances([FromQuery] string? status, CancellationToken ct)
    {
        var query = from g in _db.HrmIrcGrievances.AsNoTracking()
                    join p in _db.HrmEmpPersons.AsNoTracking() on g.PersonId equals p.Id
                    select new
                    {
                        g.Id, g.PersonId, g.Code, g.Kind, g.Subject, g.SubmitDate, g.Confidentiality,
                        g.Handler, g.Status, g.ResponseDays, p.PersonnelCode, p.FirstName, p.LastName
                    };
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        var rows = await query.OrderByDescending(x => x.SubmitDate).Take(300).ToListAsync(ct);
        var answered = rows.Count(x => x.Status is "پاسخ‌داده" or "بسته");
        return Ok(new
        {
            count = rows.Count,
            answered,
            rate = HrLaborEngine.ResponseRateOf(answered, rows.Count),
            open = rows.Count - answered,
            rows
        });
    }

    // ------------------------------------------------------------------ پایان خدمت
    [HttpGet("terminations")]
    public async Task<IActionResult> Terminations(CancellationToken ct)
    {
        var rows = await (
            from t in _db.HrmIrcTerminations.AsNoTracking()
            join p in _db.HrmEmpPersons.AsNoTracking() on t.PersonId equals p.Id
            select new
            {
                t.Id, t.PersonId, t.Code, t.Kind, t.RequestDate, t.EffectiveDate, t.NoticeDays,
                t.LastSalary, t.SeverancePay, t.LeavePay, t.Status, t.Reason,
                p.PersonnelCode, p.FirstName, p.LastName
            }).OrderByDescending(x => x.EffectiveDate).ToListAsync(ct);

        var shaped = rows.Select(t => new
        {
            t.Id, t.PersonId, t.Code, t.Kind, t.RequestDate, t.EffectiveDate, t.NoticeDays,
            t.LastSalary, t.SeverancePay, t.LeavePay, t.Status, t.Reason,
            t.PersonnelCode, t.FirstName, t.LastName,
            total = t.SeverancePay + t.LeavePay
        }).ToList();

        return Ok(new
        {
            count = shaped.Count,
            severance = shaped.Sum(x => x.SeverancePay),
            settled = shaped.Sum(x => x.total),
            executed = shaped.Count(x => x.Status == "اجراشده"),
            rows = shaped
        });
    }

    // ------------------------------------------------------------------ ریسک انضباطی
    [HttpGet("risk")]
    public async Task<IActionResult> Risk(CancellationToken ct)
    {
        var persons = await _db.HrmEmpPersons.AsNoTracking().OrderBy(p => p.Id).ToListAsync(ct);
        var violations = await _db.HrmIrcViolations.AsNoTracking().ToListAsync(ct);
        var warnings = await _db.HrmIrcWarnings.AsNoTracking().ToListAsync(ct);
        var decisions = await _db.HrmIrcDecisions.AsNoTracking().ToListAsync(ct);

        var rows = persons.Select(p =>
        {
            var mine = violations;
            var myViolations = mine.Where(v => v.PersonId == p.Id).ToList();
            var myWarnings = warnings.Where(w => w.PersonId == p.Id
                && HrLaborEngine.WarningStatusOf(w.Status, w.IssueDate, w.EffectiveMonths) == "فعال").ToList();
            var myDecisions = decisions.Where(d => d.PersonId == p.Id).ToList();
            return new
            {
                personId = p.Id, p.PersonnelCode, p.FirstName, p.LastName,
                violations = myViolations.Count,
                severe = myViolations.Count(v => v.Severity == "شدید"),
                warnings = myWarnings.Count,
                decisions = myDecisions.Count,
                deductions = myDecisions.Sum(d => d.Amount),
                risk = HrLaborEngine.RiskScoreOf(myViolations, myWarnings)
            };
        }).OrderByDescending(x => x.risk).ThenByDescending(x => x.violations).Take(30).ToList();

        return Ok(new
        {
            count = rows.Count,
            high = rows.Count(x => x.risk >= 60),
            rows
        });
    }

    // ------------------------------------------------------------------ پروندهٔ یک نفر
    [HttpGet("person/{id:int}")]
    public async Task<IActionResult> Person(int id, CancellationToken ct)
    {
        var person = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (person == null) return NotFound(new { message = "پرسنل یافت نشد." });

        var violations = await _db.HrmIrcViolations.AsNoTracking().Where(v => v.PersonId == id)
            .OrderByDescending(v => v.OccurredDate).ToListAsync(ct);
        var warnings = await _db.HrmIrcWarnings.AsNoTracking().Where(w => w.PersonId == id)
            .OrderByDescending(w => w.IssueDate).ToListAsync(ct);
        var cases = await _db.HrmIrcCases.AsNoTracking().Where(c => c.PersonId == id)
            .OrderByDescending(c => c.OpenDate).ToListAsync(ct);
        var decisions = await _db.HrmIrcDecisions.AsNoTracking().Where(d => d.PersonId == id)
            .OrderByDescending(d => d.EffectiveDate).ToListAsync(ct);
        var grievances = await _db.HrmIrcGrievances.AsNoTracking().Where(g => g.PersonId == id)
            .OrderByDescending(g => g.SubmitDate).ToListAsync(ct);
        var termination = await _db.HrmIrcTerminations.AsNoTracking().Where(t => t.PersonId == id)
            .OrderByDescending(t => t.Id).FirstOrDefaultAsync(ct);

        var activeWarnings = warnings.Where(w =>
            HrLaborEngine.WarningStatusOf(w.Status, w.IssueDate, w.EffectiveMonths) == "فعال").ToList();

        return Ok(new
        {
            person = new { person.Id, person.PersonnelCode, person.FirstName, person.LastName },
            summary = new
            {
                violations = violations.Count,
                severe = violations.Count(v => v.Severity == "شدید"),
                warnings = warnings.Count,
                activeWarnings = activeWarnings.Count,
                cases = cases.Count,
                openCases = cases.Count(c => c.Status != "مختومه"),
                decisions = decisions.Count,
                deductions = decisions.Where(d => d.Status == "اجراشده").Sum(d => d.Amount),
                grievances = grievances.Count,
                risk = HrLaborEngine.RiskScoreOf(violations, activeWarnings)
            },
            violations, warnings, cases, decisions, grievances, termination
        });
    }

    // ------------------------------------------------------------------ نقشهٔ راه (مشترک)
    [HttpGet("roadmap")]
    public async Task<IActionResult> Roadmap(CancellationToken ct) => Ok(await HrRoadmapService.BuildAsync(_db, ct));

    // ------------------------------------------------------------------ ثبت پرونده
    [HttpPost("cases")]
    public async Task<IActionResult> AddCase([FromBody] CaseInput input, CancellationToken ct)
    {
        if (input.PersonId is int pid && !await _db.HrmEmpPersons.AnyAsync(p => p.Id == pid, ct))
            return NotFound(new { message = "پرسنل یافت نشد." });
        if (string.IsNullOrWhiteSpace(input.Subject))
            return BadRequest(new { message = "موضوع پرونده الزامی است." });

        var count = await _db.HrmIrcCases.CountAsync(ct) + 1;
        var sla = HrLaborEngine.SlaOf(input.Kind);
        var row = new HrmIrcCase
        {
            Code = $"IRC-CS-1405-{count:000}",
            PersonId = input.PersonId,
            Kind = string.IsNullOrWhiteSpace(input.Kind) ? "اختلاف" : input.Kind,
            Subject = input.Subject,
            OpenDate = string.IsNullOrWhiteSpace(input.Date) ? "1405/09/01" : input.Date!,
            CloseDate = null, SlaDays = sla, Status = "باز",
            Owner = input.Owner ?? "کارشناس روابط کار", Note = input.Note
        };
        _db.HrmIrcCases.Add(row);
        await _db.SaveChangesAsync(ct);

        _db.HrmIrcCaseActions.Add(new HrmIrcCaseAction
        {
            CaseId = row.Id, Step = 1, ActionDate = row.OpenDate, Kind = "ثبت پرونده",
            Actor = row.Owner, Summary = "پرونده از طریق سامانه تشکیل شد"
        });
        await _db.SaveChangesAsync(ct);

        return StatusCode(StatusCodes.Status201Created, new
        {
            id = row.Id, code = row.Code, slaDays = sla,
            message = $"پرونده ثبت شد؛ مهلت رسیدگی {sla} روز."
        });
    }

    // ------------------------------------------------------------------ اقدام پرونده
    [HttpPost("cases/{id:int}/actions")]
    public async Task<IActionResult> AddAction(int id, [FromBody] ActionInput input, CancellationToken ct)
    {
        var c = await _db.HrmIrcCases.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound(new { message = "پرونده یافت نشد." });
        if (c.Status == "مختومه") return BadRequest(new { message = "پروندهٔ مختومه قابل تغییر نیست." });

        var step = await _db.HrmIrcCaseActions.CountAsync(a => a.CaseId == id, ct) + 1;
        _db.HrmIrcCaseActions.Add(new HrmIrcCaseAction
        {
            CaseId = id, Step = step,
            ActionDate = string.IsNullOrWhiteSpace(input.Date) ? "1405/09/01" : input.Date!,
            Kind = string.IsNullOrWhiteSpace(input.Kind) ? "مکاتبه" : input.Kind,
            Actor = input.Actor, Summary = input.Summary
        });
        if (input.Close) { c.Status = "مختومه"; c.CloseDate = "1405/09/01"; }
        else if (c.Status == "باز") c.Status = "در بررسی";
        await dbSave(_db, ct);

        return StatusCode(StatusCodes.Status201Created, new
        {
            step, status = c.Status, message = input.Close ? "پرونده مختومه شد." : "اقدام ثبت شد."
        });
    }

    // ------------------------------------------------------------------ صدور رأی
    [HttpPost("decisions")]
    public async Task<IActionResult> AddDecision([FromBody] DecisionInput input, CancellationToken ct)
    {
        if (!await _db.HrmEmpPersons.AnyAsync(p => p.Id == input.PersonId, ct))
            return NotFound(new { message = "پرسنل یافت نشد." });

        var baseSalary = await _db.HrmEmpEmployments.AsNoTracking()
            .Where(e => e.PersonId == input.PersonId).OrderByDescending(e => e.Id)
            .Select(e => e.BaseSalary ?? 0m).FirstOrDefaultAsync(ct);

        var amount = HrLaborEngine.PenaltyAmountOf(baseSalary, input.Kind, input.Severity);
        var count = await _db.HrmIrcDecisions.CountAsync(ct) + 1;
        var row = new HrmIrcDecision
        {
            CaseId = input.CaseId, PersonId = input.PersonId,
            Code = $"IRC-D-1405-{count:000}",
            Kind = string.IsNullOrWhiteSpace(input.Kind) ? "تذکر" : input.Kind,
            Reason = input.Reason, Amount = amount,
            EffectiveDate = string.IsNullOrWhiteSpace(input.Date) ? "1405/09/01" : input.Date!,
            Status = amount > 0 ? "در انتظار اجرا" : "اجراشده",
            ApprovedBy = input.ApprovedBy ?? "کمیتهٔ انضباطی بدوی"
        };
        _db.HrmIrcDecisions.Add(row);
        await dbSave(_db, ct);

        return StatusCode(StatusCodes.Status201Created, new
        {
            id = row.Id, code = row.Code, amount, status = row.Status,
            message = amount > 0
                ? "رأی صادر شد؛ برای اجرا در انتظار تأیید نهایی است."
                : "رأی صادر و اجرا شد."
        });
    }

    // ------------------------------------------------------------------ اجرای رأی و جریمه
    [HttpPost("decisions/{id:int}/execute")]
    public async Task<IActionResult> ExecuteDecision(int id, [FromBody] ExecuteInput input, CancellationToken ct)
    {
        var d = await _db.HrmIrcDecisions.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d == null) return NotFound(new { message = "رأی یافت نشد." });
        if (d.Status == "اجراشده") return BadRequest(new { message = "این رأی قبلاً اجرا شده است." });

        d.Status = "اجراشده";
        decimal penalty = 0m;
        if (d.Amount > 0)
        {
            _db.HrmIrcPenalties.Add(new HrmIrcPenalty
            {
                DecisionId = d.Id, PersonId = d.PersonId, Year = input.Year, MonthNo = input.MonthNo,
                Amount = d.Amount, Kind = d.Kind == "تعلیق" ? "تعلیق" : "کسر حقوق",
                Reason = $"اجرای رأی {d.Code} — {d.Kind}", Status = "اعمال‌شده"
            });
            _db.HrmPayAdjustments.Add(new HrmPayAdjustment
            {
                PersonId = d.PersonId, Year = input.Year, MonthNo = input.MonthNo,
                ComponentCode = "PENALTY", Kind = "کسور", Amount = d.Amount,
                Reason = $"اجرای رأی {d.Code} — {d.Kind}", Status = "تأیید", CreatedAt = DateTime.Now
            });
            penalty = d.Amount;
        }
        await dbSave(_db, ct);

        if (penalty > 0) await HrPayrollEngine.CalculateAsync(_db, input.Year, input.MonthNo, ct);

        return Ok(new
        {
            message = penalty > 0
                ? "رأی اجرا شد و جریمه به کسور فیش حقوقی اضافه شد."
                : "رأی اجرا شد.",
            penalty
        });
    }

    // ------------------------------------------------------------------ ثبت شکایت
    [HttpPost("grievances")]
    public async Task<IActionResult> AddGrievance([FromBody] GrievanceInput input, CancellationToken ct)
    {
        if (!await _db.HrmEmpPersons.AnyAsync(p => p.Id == input.PersonId, ct))
            return NotFound(new { message = "پرسنل یافت نشد." });

        var count = await _db.HrmIrcGrievances.CountAsync(ct) + 1;
        var row = new HrmIrcGrievance
        {
            PersonId = input.PersonId, Code = $"IRC-G-1405-{count:000}",
            Kind = string.IsNullOrWhiteSpace(input.Kind) ? "شرایط کار" : input.Kind,
            Subject = input.Subject,
            SubmitDate = string.IsNullOrWhiteSpace(input.Date) ? "1405/09/01" : input.Date!,
            Confidentiality = string.IsNullOrWhiteSpace(input.Confidentiality) ? "عادی" : input.Confidentiality,
            Handler = "کارشناس روابط کار", Status = "ثبت‌شده", ResponseDays = 0
        };
        _db.HrmIrcGrievances.Add(row);
        await dbSave(_db, ct);

        return StatusCode(StatusCodes.Status201Created, new
        {
            id = row.Id, code = row.Code, message = "شکایت ثبت شد و به کارشناس ارجاع داده شد."
        });
    }

    private static Task<int> dbSave(AppDbContext db, CancellationToken ct) => db.SaveChangesAsync(ct);

    public sealed record CaseInput(int? PersonId, string Kind, string Subject, string? Date, string? Owner, string? Note);
    public sealed record ActionInput(string Kind, string? Date, string? Actor, string? Summary, bool Close);
    public sealed record DecisionInput(int PersonId, int? CaseId, string Kind, string Severity, string? Reason,
        string? Date, string? ApprovedBy);
    public sealed record ExecuteInput(short Year, byte MonthNo);
    public sealed record GrievanceInput(int PersonId, string Kind, string Subject, string? Date, string? Confidentiality);
}
