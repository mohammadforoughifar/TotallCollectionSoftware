using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// فاز ۸ منابع انسانی — روابط کار و انضباط (جدول‌های Hrm_IRC_*).
/// پرونده و گردش رسیدگی، تخلف و اخطار، کمیته و جلسه، رأی و جریمه
/// (که به تعدیلات فاز ۴ می‌رود)، شکایت کارکنان و پایان خدمت با تسویه.
/// همهٔ محاسبات (مهلت، انقضا، جریمه، سنوات، ریسک) از <see cref="HrLaborEngine"/> است.
/// </summary>
[ApiController]
[Route("api/hrm/[controller]")]
public class HrLaborController : HrmControllerBase
{
    public HrLaborController(HrmDbContext db, AppDbContext rbacDb) : base(db, rbacDb) { }

    private Task<IActionResult?> DenyWriteAsync(string action) => DenyHrmWriteAsync("Labor", action);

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

    // ------------------------------------------------------------------ ثبت پرونده
    [HttpPost("cases")]
    public async Task<IActionResult> AddCase([FromBody] CaseInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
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
            OpenDate = string.IsNullOrWhiteSpace(input.Date) ? HrmPersianCalendar.Today() : input.Date!,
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
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var c = await _db.HrmIrcCases.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound(new { message = "پرونده یافت نشد." });
        if (c.Status == "مختومه") return BadRequest(new { message = "پروندهٔ مختومه قابل تغییر نیست." });

        var step = await _db.HrmIrcCaseActions.CountAsync(a => a.CaseId == id, ct) + 1;
        _db.HrmIrcCaseActions.Add(new HrmIrcCaseAction
        {
            CaseId = id, Step = step,
            ActionDate = string.IsNullOrWhiteSpace(input.Date) ? HrmPersianCalendar.Today() : input.Date!,
            Kind = string.IsNullOrWhiteSpace(input.Kind) ? "مکاتبه" : input.Kind,
            Actor = input.Actor, Summary = input.Summary
        });
        if (input.Close) { c.Status = "مختومه"; c.CloseDate = HrmPersianCalendar.Today(); }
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
        if (await DenyWriteAsync("Create") is { } deny) return deny;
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
            EffectiveDate = string.IsNullOrWhiteSpace(input.Date) ? HrmPersianCalendar.Today() : input.Date!,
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
        if (await DenyWriteAsync("Update") is { } deny) return deny;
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

        if (penalty > 0) try { await HrPayrollEngine.CalculateAsync(_db, input.Year, input.MonthNo, ct); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = "تغییرات ثبت شد، اما محاسبهٔ حقوق انجام نشد: " + ex.Message }); }
        catch (HrBranchCalendarService.BranchCalendarNotConfiguredException ex) { return Conflict(new { message = "تغییرات ثبت شد، اما محاسبهٔ حقوق انجام نشد: " + ex.Message, problems = ex.Problems }); }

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
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (!await _db.HrmEmpPersons.AnyAsync(p => p.Id == input.PersonId, ct))
            return NotFound(new { message = "پرسنل یافت نشد." });

        var count = await _db.HrmIrcGrievances.CountAsync(ct) + 1;
        var row = new HrmIrcGrievance
        {
            PersonId = input.PersonId, Code = $"IRC-G-1405-{count:000}",
            Kind = string.IsNullOrWhiteSpace(input.Kind) ? "شرایط کار" : input.Kind,
            Subject = input.Subject,
            SubmitDate = string.IsNullOrWhiteSpace(input.Date) ? HrmPersianCalendar.Today() : input.Date!,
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

    private static Task<int> dbSave(HrmDbContext db, CancellationToken ct) => db.SaveChangesAsync(ct);

    public sealed record CaseInput(int? PersonId, string Kind, string Subject, string? Date, string? Owner, string? Note);
    public sealed record ActionInput(string Kind, string? Date, string? Actor, string? Summary, bool Close);
    public sealed record DecisionInput(int PersonId, int? CaseId, string Kind, string Severity, string? Reason,
        string? Date, string? ApprovedBy);
    public sealed record ExecuteInput(short Year, byte MonthNo);
    public sealed record GrievanceInput(int PersonId, string Kind, string Subject, string? Date, string? Confidentiality);

    // =========================================================================
    //  توسعهٔ سازمانی فاز ۸: داشبورد ریسک، ثبت سریع، تسویه‌حساب قانون کار و مفاصاحساب
    // =========================================================================

    [HttpGet("analytics")]
    public async Task<IActionResult> Analytics(CancellationToken ct)
    {
        var persons = await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.LastName).ThenBy(p => p.FirstName).ToListAsync(ct);
        var personMap = persons.ToDictionary(p => p.Id);
        var violations = await _db.HrmIrcViolations.AsNoTracking().ToListAsync(ct);
        var warnings = await _db.HrmIrcWarnings.AsNoTracking().ToListAsync(ct);
        var decisions = await _db.HrmIrcDecisions.AsNoTracking().ToListAsync(ct);
        var committees = await _db.HrmIrcCommittees.AsNoTracking().OrderBy(c => c.Id).ToListAsync(ct);
        var cases = await _db.HrmIrcCases.AsNoTracking().OrderByDescending(c => c.Id).ToListAsync(ct);

        var byCategory = violations.GroupBy(v => v.Category)
            .Select(g => new { category = g.Key, count = g.Count(), severe = g.Count(x => x.Severity == "شدید") })
            .OrderByDescending(x => x.count).ToList();

        var byDecisionKind = decisions.GroupBy(d => d.Kind)
            .Select(g => new { kind = g.Key, count = g.Count(), amount = g.Sum(x => x.Amount) })
            .OrderByDescending(x => x.count).ToList();

        var riskScores = persons.Select(p =>
        {
            var pViols = violations.Where(v => v.PersonId == p.Id).ToList();
            var pActiveWarns = warnings.Where(w => w.PersonId == p.Id && HrLaborEngine.WarningStatusOf(w.Status, w.IssueDate, w.EffectiveMonths) == "فعال").ToList();
            var pSevere = pViols.Count(v => v.Severity == "شدید");
            var score = HrLaborEngine.RiskScoreOf(pViols, pActiveWarns);
            return new
            {
                personId = p.Id, p.PersonnelCode, personName = p.FullName,
                violations = pViols.Count, activeWarnings = pActiveWarns.Count, severeViolations = pSevere,
                riskScore = score,
                riskLevel = score >= 60 ? "بحرانی" : score >= 30 ? "متوسط" : "ایمن"
            };
        }).Where(x => x.riskScore > 0).OrderByDescending(x => x.riskScore).Take(12).ToList();

        return Ok(new
        {
            today = HrmPersianCalendar.Today(),
            byCategory,
            byDecisionKind,
            riskScores,
            warnings = warnings.OrderByDescending(w => w.Id).Take(30).Select(w =>
            {
                personMap.TryGetValue(w.PersonId, out var p);
                return new
                {
                    w.Id, w.Code, w.PersonId, personName = p?.FullName ?? $"#{w.PersonId}", personnelCode = p?.PersonnelCode ?? "—",
                    w.Kind, w.Title, w.Reason, w.IssueDate, w.EffectiveMonths, w.Issuer,
                    status = HrLaborEngine.WarningStatusOf(w.Status, w.IssueDate, w.EffectiveMonths)
                };
            }).ToList(),
            persons = persons.Select(p => new { p.Id, p.PersonnelCode, p.FullName }).ToList(),
            committees = committees.Select(c => new { c.Id, c.Code, c.Title, c.Kind }).ToList(),
            cases = cases.Take(30).Select(c => new { c.Id, c.Code, c.Subject }).ToList()
        });
    }

    public sealed record WarningCreateInput(int PersonId, string? Kind, string Title, string? Reason, string? IssueDate, int EffectiveMonths, string? Issuer);

    [HttpPost("warnings")]
    public async Task<IActionResult> CreateWarning([FromBody] WarningCreateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.PersonId <= 0 || string.IsNullOrWhiteSpace(input.Title))
            return BadRequest(new { message = "پرسنل و عنوان اخطار الزامی است." });

        var y = HrmPersianCalendar.CurrentYear();
        var cnt = await _db.HrmIrcWarnings.CountAsync(ct) + 1;
        var row = new HrmIrcWarning
        {
            PersonId = input.PersonId,
            Code = $"IRC-W-{y}-{cnt:000}",
            Kind = string.IsNullOrWhiteSpace(input.Kind) ? "کتبی" : input.Kind.Trim(),
            Title = input.Title.Trim()[..Math.Min(60, input.Title.Trim().Length)],
            Reason = string.IsNullOrWhiteSpace(input.Reason) ? null : input.Reason.Trim()[..Math.Min(300, input.Reason.Trim().Length)],
            IssueDate = string.IsNullOrWhiteSpace(input.IssueDate) ? HrmPersianCalendar.Today() : input.IssueDate.Trim(),
            EffectiveMonths = Math.Clamp(input.EffectiveMonths, 1, 36),
            Issuer = string.IsNullOrWhiteSpace(input.Issuer) ? (string.IsNullOrWhiteSpace(MyUsername) ? "مدیر منابع انسانی" : MyUsername) : input.Issuer.Trim(),
            Status = "فعال"
        };
        _db.HrmIrcWarnings.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, row);
    }

    [HttpGet("warnings/{id:int}/print")]
    public async Task<IActionResult> GetWarningPrintData(int id, CancellationToken ct)
    {
        var w = await _db.HrmIrcWarnings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (w == null) return NotFound();
        var p = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == w.PersonId, ct);
        var emp = await _db.HrmEmpEmployments.AsNoTracking().Where(e => e.PersonId == w.PersonId).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);
        var unitName = emp?.OrgUnitId != null
            ? (await _db.HrmBaseOrgUnits.AsNoTracking().FirstOrDefaultAsync(u => u.Id == emp.OrgUnitId.Value, ct))?.Name ?? "—"
            : "—";

        return Ok(new
        {
            w.Code, w.Kind, w.Title, w.Reason, w.IssueDate, w.EffectiveMonths, w.Issuer,
            status = HrLaborEngine.WarningStatusOf(w.Status, w.IssueDate, w.EffectiveMonths),
            personName = p?.FullName ?? "—",
            personnelCode = p?.PersonnelCode ?? "—",
            nationalId = p?.NationalId ?? "—",
            orgUnit = unitName,
            printedAt = HrmPersianCalendar.Today()
        });
    }

    public sealed record ViolationCreateInput(int PersonId, string? Category, string? OccurredDate, string? Severity, string? Source, string? Description);

    [HttpPost("violations")]
    public async Task<IActionResult> CreateViolation([FromBody] ViolationCreateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.PersonId <= 0) return BadRequest(new { message = "پرسنل انتخاب نشده است." });

        var y = HrmPersianCalendar.CurrentYear();
        var cnt = await _db.HrmIrcViolations.CountAsync(ct) + 1;
        var row = new HrmIrcViolation
        {
            PersonId = input.PersonId,
            Code = $"IRC-V-{y}-{cnt:000}",
            Category = string.IsNullOrWhiteSpace(input.Category) ? "تأخیر" : input.Category.Trim(),
            OccurredDate = string.IsNullOrWhiteSpace(input.OccurredDate) ? HrmPersianCalendar.Today() : input.OccurredDate.Trim(),
            Severity = string.IsNullOrWhiteSpace(input.Severity) ? "متوسط" : input.Severity.Trim(),
            Source = string.IsNullOrWhiteSpace(input.Source) ? "سرپرست واحد" : input.Source.Trim(),
            Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim()[..Math.Min(300, input.Description.Trim().Length)],
            Status = "ثبت‌شده"
        };
        _db.HrmIrcViolations.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, row);
    }

    public sealed record HearingCreateInput(int CommitteeId, int? CaseId, int PersonId, string? HearingDate, string? StartTime, string? Room);

    [HttpPost("hearings")]
    public async Task<IActionResult> CreateHearing([FromBody] HearingCreateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.CommitteeId <= 0 || input.PersonId <= 0) return BadRequest(new { message = "کمیته و پرسنل الزامی است." });
        var row = new HrmIrcHearing
        {
            CommitteeId = input.CommitteeId,
            CaseId = input.CaseId is > 0 ? input.CaseId : null,
            PersonId = input.PersonId,
            HearingDate = string.IsNullOrWhiteSpace(input.HearingDate) ? HrmPersianCalendar.Today() : input.HearingDate.Trim(),
            StartTime = string.IsNullOrWhiteSpace(input.StartTime) ? "10:00" : input.StartTime.Trim(),
            Room = string.IsNullOrWhiteSpace(input.Room) ? "اتاق جلسات منابع انسانی" : input.Room.Trim(),
            Status = "در انتظار"
        };
        _db.HrmIrcHearings.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, row);
    }

    public sealed record GrievanceRespondInput(string Status, string? Handler);

    [HttpPut("grievances/{id:int}/respond")]
    public async Task<IActionResult> RespondGrievance(int id, [FromBody] GrievanceRespondInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var g = await _db.HrmIrcGrievances.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (g == null) return NotFound();
        g.Status = string.IsNullOrWhiteSpace(input.Status) ? "پاسخ‌داده" : input.Status.Trim();
        if (!string.IsNullOrWhiteSpace(input.Handler)) g.Handler = input.Handler.Trim();
        g.ResponseDays = Math.Max(1, HrLaborEngine.DaysBetween(g.SubmitDate, HrmPersianCalendar.Today()));
        await _db.SaveChangesAsync(ct);
        return Ok(g);
    }

    // ------------------------------------------------------------------ فهرست‌های کمکی برای فرم‌های ثبت روابط کار
    [HttpGet("lookups")]
    public async Task<IActionResult> GetLookups(CancellationToken ct)
    {
        var persons = await _db.HrmEmpPersons.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.LastName).ThenBy(p => p.FirstName)
            .Select(p => new { p.Id, p.PersonnelCode, FullName = (p.FirstName ?? "") + " " + (p.LastName ?? "") })
            .ToListAsync(ct);
        var committees = await _db.HrmIrcCommittees.AsNoTracking()
            .OrderBy(c => c.Id)
            .Select(c => new { c.Id, c.Code, c.Title })
            .ToListAsync(ct);
        var openCases = await _db.HrmIrcCases.AsNoTracking()
            .Where(c => c.Status != "مختومه")
            .OrderByDescending(c => c.Id)
            .Take(50)
            .Select(c => new { c.Id, c.Code, c.Subject, c.PersonId })
            .ToListAsync(ct);
        return Ok(new { today = HrmPersianCalendar.Today(), year = HrmPersianCalendar.CurrentYear(), persons, committees, openCases });
    }

    // ------------------------------------------------------------------ تسویه‌حساب و مفاصاحساب پایان خدمت
    [HttpGet("settlements")]
    public async Task<IActionResult> GetSettlements(CancellationToken ct)
    {
        await HrmModuleExtensions.EnsurePhase7And8TablesAsync(_db, ct);

        var persons = await _db.HrmEmpPersons.AsNoTracking().OrderBy(p => p.LastName).ThenBy(p => p.FirstName).ToListAsync(ct);
        var personMap = persons.ToDictionary(p => p.Id);
        var terms = await _db.HrmIrcTerminations.AsNoTracking().OrderByDescending(t => t.Id).ToListAsync(ct);

        List<HrmIrcClearance> clearances;
        try
        {
            clearances = await _db.HrmIrcClearances.AsNoTracking().OrderBy(c => c.SortOrder).ToListAsync(ct);
        }
        catch
        {
            clearances = new List<HrmIrcClearance>();
        }
        var clrMap = clearances.GroupBy(c => c.TerminationId).ToDictionary(g => g.Key, g => g.ToList());

        List<HrmWelLoan> activeLoans;
        try
        {
            activeLoans = await _db.HrmWelLoans.AsNoTracking().Where(l => l.WorkflowStep == 3).ToListAsync(ct);
        }
        catch
        {
            activeLoans = new List<HrmWelLoan>();
        }

        var rows = terms.Select(t =>
        {
            personMap.TryGetValue(t.PersonId, out var p);
            var clrs = clrMap.TryGetValue(t.Id, out var list) ? list : new List<HrmIrcClearance>();
            var loanDebt = activeLoans.Where(l => l.PersonId == t.PersonId).Sum(l => Math.Max(0m, l.TotalRepayable - l.PaidAmount));
            var clearDebt = clrs.Sum(c => c.DebtAmount);
            var gross = t.SeverancePay + t.LeavePay;
            return new
            {
                t.Id, t.Code, t.PersonId,
                personName = p?.FullName ?? $"#{t.PersonId}",
                personnelCode = p?.PersonnelCode ?? "—",
                t.Kind, t.RequestDate, t.EffectiveDate, t.NoticeDays,
                t.LastSalary, t.SeverancePay, t.LeavePay,
                loanRemainingDebt = loanDebt,
                clearanceDebt = clearDebt,
                estimatedNet = Math.Max(0m, gross - loanDebt - clearDebt),
                clearanceTotal = clrs.Count,
                clearanceDone = clrs.Count(c => c.Status == "تأییدشده"),
                t.Status, t.Reason
            };
        }).ToList();

        return Ok(new
        {
            today = HrmPersianCalendar.Today(),
            kpis = new
            {
                total = rows.Count,
                inProgress = rows.Count(r => r.Status != "اجراشده"),
                executed = rows.Count(r => r.Status == "اجراشده"),
                totalSeverance = rows.Sum(r => r.SeverancePay),
                totalLoanOffsets = rows.Sum(r => r.loanRemainingDebt)
            },
            rows,
            persons = persons.Where(p => p.IsActive).Select(p => new { p.Id, p.PersonnelCode, p.FullName }).ToList()
        });
    }

    [HttpGet("terminations/{id:int}/settlement")]
    public async Task<IActionResult> GetTerminationSettlement(
        int id,
        [FromQuery] int? unusedLeaveDays,
        [FromQuery] int? currentYearWorkedDays,
        [FromQuery] decimal? unpaidSalary,
        [FromQuery] decimal? otherDeductions,
        CancellationToken ct = default)
    {
        await HrmModuleExtensions.EnsurePhase7And8TablesAsync(_db, ct);

        var t = await _db.HrmIrcTerminations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t == null) return NotFound(new { message = "پرونده پایان خدمت یافت نشد." });

        var p = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == t.PersonId, ct);
        var emp = await _db.HrmEmpEmployments.AsNoTracking().Where(e => e.PersonId == t.PersonId).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);
        var unitName = emp?.OrgUnitId != null
            ? (await _db.HrmBaseOrgUnits.AsNoTracking().FirstOrDefaultAsync(u => u.Id == emp.OrgUnitId.Value, ct))?.Name ?? "—"
            : "—";

        var effDate = string.IsNullOrWhiteSpace(t.EffectiveDate) ? HrmPersianCalendar.Today() : t.EffectiveDate.Trim();
        List<HrmIrcClearance> clearances;
        try
        {
            clearances = await _db.HrmIrcClearances.AsNoTracking()
                .Where(c => c.TerminationId == id).OrderBy(c => c.SortOrder).ToListAsync(ct);
            if (clearances.Count == 0)
            {
                var generated = HrLaborEnterpriseEngine.BuildDefaultClearanceChecklist(id, t.Status == "اجراشده", effDate);
                _db.HrmIrcClearances.AddRange(generated);
                await _db.SaveChangesAsync(ct);
                clearances = generated;
            }
        }
        catch
        {
            clearances = HrLaborEnterpriseEngine.BuildDefaultClearanceChecklist(id, t.Status == "اجراشده", effDate);
        }

        // خواندن خودکار مانده وام‌های فعال فاز ۷
        List<HrmWelLoan> loans;
        try
        {
            loans = await _db.HrmWelLoans.AsNoTracking()
                .Where(l => l.PersonId == t.PersonId && l.WorkflowStep == 3).ToListAsync(ct);
        }
        catch
        {
            loans = new List<HrmWelLoan>();
        }
        var activeLoanDebt = loans.Sum(l => Math.Max(0m, l.TotalRepayable - l.PaidAmount));

        var salary = t.LastSalary > 0 ? t.LastSalary : (emp?.BaseSalary ?? 180_000_000m);
        var hireDate = !string.IsNullOrWhiteSpace(emp?.HireDate) ? emp.HireDate! : "1401/01/15";
        var serviceDays = Math.Max(30, HrLaborEngine.DaysBetween(hireDate, effDate));
        var daily = Math.Round(salary / 30m, 0);
        var defaultLeaveDays = daily > 0 ? (int)Math.Round(t.LeavePay / daily) : 12;
        var leaveDays = unusedLeaveDays ?? Math.Max(0, defaultLeaveDays);
        var curYear = effDate.Length >= 4 ? effDate[..4] : HrmPersianCalendar.CurrentYear().ToString();
        var cyWorked = currentYearWorkedDays ?? Math.Clamp(HrLaborEngine.DaysBetween($"{curYear}/01/01", effDate), 1, 365);

        var calc = HrLaborEnterpriseEngine.ComputeExitSettlement(
            salary,
            serviceDays,
            leaveDays,
            cyWorked,
            unpaidSalary ?? 0m,
            activeLoanDebt,
            clearances.Sum(c => c.DebtAmount),
            otherDeductions ?? 0m);

        return Ok(new
        {
            termination = new
            {
                t.Id, t.Code, t.PersonId, t.Kind, t.RequestDate, t.EffectiveDate, t.NoticeDays, t.Status, t.Reason,
                personName = p?.FullName ?? "—",
                personnelCode = p?.PersonnelCode ?? "—",
                nationalId = p?.NationalId ?? "—",
                orgUnit = unitName,
                hireDate
            },
            breakdown = calc,
            activeLoans = loans.Select(l => new
            {
                l.Id, l.Code, l.LoanType, l.TotalRepayable, l.PaidAmount,
                remaining = Math.Max(0m, l.TotalRepayable - l.PaidAmount)
            }).ToList(),
            clearances,
            isClearanceComplete = HrLaborEnterpriseEngine.IsClearanceComplete(clearances),
            printedAt = HrmPersianCalendar.Today()
        });
    }

    public sealed record TerminationCreateInput(int PersonId, string? Kind, string? RequestDate, string? EffectiveDate, int UnusedLeaveDays, string? Reason);

    [HttpPost("terminations")]
    public async Task<IActionResult> CreateTermination([FromBody] TerminationCreateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.PersonId <= 0) return BadRequest(new { message = "پرسنل انتخاب نشده است." });

        var emp = await _db.HrmEmpEmployments.AsNoTracking()
            .Where(e => e.PersonId == input.PersonId).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);
        var salary = emp?.BaseSalary ?? 180_000_000m;
        var reqDate = string.IsNullOrWhiteSpace(input.RequestDate) ? HrmPersianCalendar.Today() : input.RequestDate.Trim();
        var effDate = string.IsNullOrWhiteSpace(input.EffectiveDate) ? reqDate : input.EffectiveDate.Trim();
        var hireDate = !string.IsNullOrWhiteSpace(emp?.HireDate) ? emp.HireDate! : "1401/01/15";
        var serviceDays = Math.Max(30, HrLaborEngine.DaysBetween(hireDate, effDate));
        var kind = string.IsNullOrWhiteSpace(input.Kind) ? "استعفا" : input.Kind.Trim();

        var breakdown = HrLaborEnterpriseEngine.ComputeExitSettlement(salary, serviceDays, Math.Max(0, input.UnusedLeaveDays), 240, 0m, 0m, 0m, 0m);
        var y = HrmPersianCalendar.CurrentYear();
        var cnt = await _db.HrmIrcTerminations.CountAsync(ct) + 1;

        var row = new HrmIrcTermination
        {
            PersonId = input.PersonId,
            Code = $"IRC-T-{y}-{cnt:000}",
            Kind = kind,
            RequestDate = reqDate,
            EffectiveDate = effDate,
            NoticeDays = HrLaborEngine.NoticeDaysOf(kind),
            LastSalary = salary,
            SeverancePay = breakdown.SeverancePay,
            LeavePay = breakdown.LeaveEncashmentPay,
            Status = "در جریان",
            Reason = string.IsNullOrWhiteSpace(input.Reason) ? null : input.Reason.Trim()[..Math.Min(200, input.Reason.Trim().Length)]
        };
        _db.HrmIrcTerminations.Add(row);
        await _db.SaveChangesAsync(ct);

        var checklist = HrLaborEnterpriseEngine.BuildDefaultClearanceChecklist(row.Id, false, null);
        foreach (var item in checklist) { item.Status = "در انتظار"; item.SignerName = null; item.SignedDate = null; }
        _db.HrmIrcClearances.AddRange(checklist);
        await _db.SaveChangesAsync(ct);

        return StatusCode(StatusCodes.Status201Created, row);
    }

    public sealed record ClearanceUpdateInput(string Status, decimal DebtAmount, string? SignerName, string? Note);

    [HttpPut("terminations/{id:int}/clearance/{cid:int}")]
    public async Task<IActionResult> UpdateClearance(int id, int cid, [FromBody] ClearanceUpdateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmIrcClearances.FirstOrDefaultAsync(x => x.Id == cid && x.TerminationId == id, ct);
        if (row == null) return NotFound();
        row.Status = string.IsNullOrWhiteSpace(input.Status) ? "تأییدشده" : input.Status.Trim();
        row.DebtAmount = Math.Max(0m, input.DebtAmount);
        row.SignerName = string.IsNullOrWhiteSpace(input.SignerName)
            ? (string.IsNullOrWhiteSpace(MyUsername) ? "مسئول واحد" : MyUsername)
            : input.SignerName.Trim();
        row.SignedDate = HrmPersianCalendar.Today();
        row.Note = string.IsNullOrWhiteSpace(input.Note) ? row.Note : input.Note.Trim()[..Math.Min(200, input.Note.Trim().Length)];
        await _db.SaveChangesAsync(ct);
        return Ok(row);
    }

    public sealed record FinalizeSettlementInput(bool SettleActiveLoans);

    [HttpPost("terminations/{id:int}/finalize")]
    public async Task<IActionResult> FinalizeTermination(int id, [FromBody] FinalizeSettlementInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var t = await _db.HrmIrcTerminations.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t == null) return NotFound();
        var clearances = await _db.HrmIrcClearances.Where(c => c.TerminationId == id).ToListAsync(ct);
        if (!HrLaborEnterpriseEngine.IsClearanceComplete(clearances))
            return BadRequest(new { message = "ابتدا باید هر ۵ واحد چک‌لیست مفاصاحساب به وضعیت «تأییدشده» برسند." });

        t.Status = "اجراشده";
        if (input.SettleActiveLoans)
        {
            var loans = await _db.HrmWelLoans.Where(l => l.PersonId == t.PersonId && l.WorkflowStep == 3).ToListAsync(ct);
            foreach (var l in loans)
            {
                l.PaidAmount = l.TotalRepayable;
                l.WorkflowStep = 4;
                l.Status = "تسویه‌شده (از محل تسویه خروج)";
            }
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "تسویه‌حساب پایان خدمت نهایی و اجرا شد.", status = t.Status });
    }
}
