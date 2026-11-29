using Inventory.Api.Data;
using Inventory.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers;

/// <summary>
/// فاز ۱۳ — کارگزینی و جذب استعداد (Hrm_REC_*).
/// زنجیره: درخواست نیرو → آگهی → کاندید → درخواست شغلی → مصاحبه/آزمون → پیشنهاد → استخدام.
/// همهٔ محاسبات از <see cref="HrRecruitmentEngine"/> می‌آید؛ نوشتن پشت مجوز RBAC است.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class HrRecruitmentController : RbacControllerBase
{
    private readonly AppDbContext _db;
    public HrRecruitmentController(AppDbContext db) : base(db) => _db = db;

    private async Task<IActionResult?> DenyWriteAsync(string action)
    {
        if (await ForbiddenUnlessAnyAsync("HrMain", action, "Manage") is null) return null;
        return await ForbiddenUnlessAnyAsync("HrCore", action, "Manage");
    }

    // ------------------------------------------------------------------ مقادیر مجاز
    private static readonly string[] EmploymentTypes = { "رسمی", "پیمانی", "قراردادی", "ساعتی" };
    private static readonly string[] Priorities = { "فوری", "عادی", "کم‌اهمیت" };
    private static readonly string[] RequisitionStatuses = { "پیش‌نویس", "در انتظار تأیید", "تأییدشده", "ردشده", "بسته" };
    private static readonly string[] ChannelKinds = { "سایت آگهی", "شبکهٔ اجتماعی", "معرفی همکار", "دانشگاه", "آژانس" };
    private static readonly string[] VacancyStatuses = { "پیش‌نویس", "منتشرشده", "بسته", "لغوشده" };
    private static readonly string[] Educations = { "دیپلم", "کاردانی", "کارشناسی", "کارشناسی ارشد", "دکتری" };
    private static readonly string[] CandidateStatuses = { "فعال", "استخدام‌شده", "رد‌شده", "انصراف" };
    private static readonly string[] InterviewKinds = { "فنی", "رفتاری", "مدیریتی", "پنل" };
    private static readonly string[] InterviewModes = { "حضوری", "آنلاین", "تلفنی" };
    private static readonly string[] InterviewResults = { "در انتظار", "قبول", "رد", "مشروط" };
    private static readonly string[] AssessmentKinds = { "آزمون فنی", "شخصیت", "زبان", "سنجش تخصصی" };
    private static readonly string[] OfferStatuses = { "پیش‌نویس", "ارسال‌شده", "پذیرش", "رد", "منقضی" };
    private static readonly string[] OnboardingStatuses = { "شروع نشده", "در جریان", "تکمیل‌شده" };

    private static string? Cl(string? v, int max)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var t = v.Trim();
        return t.Length <= max ? t : t[..max];
    }

    private static bool IsTime(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return false;
        var parts = v.Trim().Split(':');
        return parts.Length == 2 && int.TryParse(parts[0], out var h) && h is >= 0 and <= 23
               && int.TryParse(parts[1], out var m) && m is >= 0 and <= 59;
    }

    // ------------------------------------------------------------------ خلاصه و قیف
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var reqs = await _db.HrmRecRequisitions.AsNoTracking().ToListAsync(ct);
        var vacs = await _db.HrmRecVacancies.AsNoTracking().ToListAsync(ct);
        var cands = await _db.HrmRecCandidates.AsNoTracking().ToListAsync(ct);
        var apps = await _db.HrmRecApplications.AsNoTracking().ToListAsync(ct);
        var interviews = await _db.HrmRecInterviews.AsNoTracking().ToListAsync(ct);
        var offers = await _db.HrmRecOffers.AsNoTracking().ToListAsync(ct);
        var hires = await _db.HrmRecHires.AsNoTracking().ToListAsync(ct);
        var channels = await _db.HrmRecChannels.AsNoTracking().ToListAsync(ct);

        var sentOffers = offers.Count(o => o.Status != "پیش‌نویس");
        var accepted = offers.Count(o => o.Status == "پذیرش");
        var totalChannelCost = channels.Sum(c => c.Cost);
        var ttf = hires
            .Select(h => HrRecruitmentEngine.TimeToFillDays(
                reqs.FirstOrDefault(r => r.Id == vacs.FirstOrDefault(v => v.Id ==
                    apps.FirstOrDefault(a => a.Id == h.ApplicationId)?.VacancyId)?.RequisitionId)?.RequestDate,
                h.HireDate))
            .Where(d => d != null).Select(d => d!.Value).ToList();

        return Ok(new
        {
            hasData = reqs.Count > 0,
            requisitions = new
            {
                total = reqs.Count,
                pending = reqs.Count(r => r.Status == "در انتظار تأیید"),
                approved = reqs.Count(r => r.Status == "تأییدشده"),
                rejected = reqs.Count(r => r.Status == "ردشده"),
                headCount = reqs.Where(r => r.Status != "ردشده").Sum(r => r.HeadCount)
            },
            vacancies = new
            {
                total = vacs.Count,
                open = vacs.Count(v => v.Status == "منتشرشده"),
                headCount = vacs.Where(v => v.Status == "منتشرشده").Sum(v => v.HeadCount)
            },
            candidates = new
            {
                total = cands.Count,
                active = cands.Count(c => c.Status == "فعال"),
                hired = cands.Count(c => c.Status == "استخدام‌شده")
            },
            applications = new
            {
                total = apps.Count,
                pipeline = apps.Count(a => a.Stage != "رد" && a.Stage != "استخدام"),
                rejected = apps.Count(a => a.Stage == "رد"),
                hired = apps.Count(a => a.Stage == "استخدام"),
                avgScore = apps.Count == 0 ? 0 : (int)Math.Round(apps.Average(a => (decimal)a.Score))
            },
            interviews = new
            {
                total = interviews.Count,
                today = interviews.Count(i => i.ScheduledDate == "1405/09/01"),
                passed = interviews.Count(i => i.Result == "قبول"),
                failed = interviews.Count(i => i.Result == "رد")
            },
            offers = new
            {
                total = offers.Count,
                sent = sentOffers,
                accepted,
                pending = offers.Count(o => o.Status == "ارسال‌شده"),
                amount = offers.Where(o => o.Status == "پذیرش").Sum(o => o.GrossSalary + o.Benefits),
                acceptanceRate = HrRecruitmentEngine.AcceptanceRate(accepted, sentOffers)
            },
            hires = new
            {
                total = hires.Count,
                onboarding = hires.Count(h => h.OnboardingStatus == "در جریان"),
                done = hires.Count(h => h.OnboardingStatus == "تکمیل‌شده")
            },
            metrics = new
            {
                timeToFill = ttf.Count == 0 ? 0 : (int)Math.Round(ttf.Average()),
                costPerHire = HrRecruitmentEngine.CostPerHire(totalChannelCost, hires.Count),
                channelCost = totalChannelCost,
                coverage = HrRecruitmentEngine.HeadCountCoverage(hires.Count, reqs.Where(r => r.Status != "ردشده").Sum(r => r.HeadCount))
            }
        });
    }

    [HttpGet("funnel")]
    public async Task<IActionResult> Funnel(CancellationToken ct)
    {
        var apps = await _db.HrmRecApplications.AsNoTracking().ToListAsync(ct);
        var total = apps.Count;
        var stages = HrRecruitmentEngine.Stages.Select((s, i) =>
        {
            var order = i + 1;
            var reached = apps.Count(a => HrRecruitmentEngine.StageOrder(a.Stage) >= order
                                          || (a.Stage == HrRecruitmentEngine.Rejected && order <= 2));
            return new
            {
                stage = s,
                order,
                reached,
                percent = HrRecruitmentEngine.FunnelPercent(reached, total),
                current = apps.Count(a => a.Stage == s)
            };
        }).ToList();

        var rejected = apps.Count(a => a.Stage == HrRecruitmentEngine.Rejected);
        return Ok(new
        {
            total,
            rejected,
            hired = apps.Count(a => a.Stage == "استخدام"),
            stages,
            dropOff = total == 0 ? 0 : HrRecruitmentEngine.FunnelPercent(total - apps.Count(a => a.Stage == "استخدام"), total)
        });
    }

    // ------------------------------------------------------------------ درخواست نیرو
    [HttpGet("requisitions")]
    public async Task<IActionResult> Requisitions([FromQuery] string? status, [FromQuery] string? q, CancellationToken ct)
    {
        var query = _db.HrmRecRequisitions.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(r => r.Status == status);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var needle = q.Trim();
            query = query.Where(r => r.Code.Contains(needle) || r.Title.Contains(needle)
                                     || r.RequesterName.Contains(needle));
        }
        var rows = await query.OrderByDescending(r => r.RequestDate).ThenByDescending(r => r.Id).Take(300).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var approvals = await _db.HrmRecApprovals.AsNoTracking().Where(a => ids.Contains(a.RequisitionId)).ToListAsync(ct);
        var vacancies = await _db.HrmRecVacancies.AsNoTracking().Where(v => ids.Contains(v.RequisitionId)).ToListAsync(ct);
        var orgUnits = await _db.HrmBaseOrgUnits.AsNoTracking().Select(u => new { u.Id, Title = u.Name }).ToListAsync(ct);
        var appsForReq = await _db.HrmRecApplications.AsNoTracking().ToListAsync(ct);
        var hiresForReq = await _db.HrmRecHires.AsNoTracking().ToListAsync(ct);

        var shaped = rows.Select(r =>
        {
            var steps = HrRecruitmentEngine.ApprovalStepsOf(r.HeadCount, r.Priority);
            return new
            {
                r.Id, r.Code, r.Title, r.OrgUnitId,
                orgUnit = orgUnits.FirstOrDefault(u => u.Id == r.OrgUnitId)?.Title,
                r.PositionTitle, r.HeadCount, r.EmploymentType, r.Priority, r.RequestDate, r.NeededBy,
                r.MonthlyBudget, r.RequesterName, r.Status, r.ApprovedBy, r.ApprovedAt, r.Reason,
                steps,
                approvals = approvals.Where(a => a.RequisitionId == r.Id).OrderBy(a => a.Step)
                    .Select(a => new { a.Step, a.RoleName, a.ApproverName, a.Action, a.ActionDate, a.Comment }).ToList(),
                vacancies = vacancies.Count(v => v.RequisitionId == r.Id),
                hiredHeadCount = hiresForReq.Count(h =>
                    appsForReq.Any(a => a.Id == h.ApplicationId
                        && vacancies.Any(v => v.Id == a.VacancyId && v.RequisitionId == r.Id)))
            };
        }).ToList();

        return Ok(new
        {
            count = shaped.Count,
            pending = shaped.Count(r => r.Status == "در انتظار تأیید"),
            headCount = shaped.Where(r => r.Status != "ردشده").Sum(r => r.HeadCount),
            rows = shaped
        });
    }

    public sealed record RequisitionInput(string? Code, string? Title, int? OrgUnitId, string? PositionTitle,
        int HeadCount, string? EmploymentType, string? Priority, string? RequestDate, string? NeededBy,
        decimal MonthlyBudget, string? RequesterName, string? Status, string? Reason);

    private static string? RequisitionError(RequisitionInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Code) || string.IsNullOrWhiteSpace(i.Title))
            return "کد و عنوان درخواست نیرو الزامی است.";
        if (string.IsNullOrWhiteSpace(i.RequesterName)) return "نام درخواست‌کننده الزامی است.";
        if (i.HeadCount is < 1 or > 50) return "تعداد نفرات باید بین ۱ تا ۵۰ باشد.";
        if (!string.IsNullOrWhiteSpace(i.EmploymentType) && !EmploymentTypes.Contains(i.EmploymentType.Trim()))
            return "نوع استخدام باید «رسمی»، «پیمانی»، «قراردادی» یا «ساعتی» باشد.";
        if (!string.IsNullOrWhiteSpace(i.Priority) && !Priorities.Contains(i.Priority.Trim()))
            return "اولویت باید «فوری»، «عادی» یا «کم‌اهمیت» باشد.";
        if (!string.IsNullOrWhiteSpace(i.Status) && !RequisitionStatuses.Contains(i.Status.Trim()))
            return "وضعیت درخواست معتبر نیست.";
        if (!HrRecruitmentEngine.IsJalali(i.RequestDate))
            return "تاریخ درخواست باید به شکل ۱۴۰۵/۰۹/۰۱ باشد.";
        if (!string.IsNullOrWhiteSpace(i.NeededBy) && !HrRecruitmentEngine.IsJalali(i.NeededBy))
            return "تاریخ نیاز باید به شکل ۱۴۰۵/۰۹/۰۱ باشد.";
        if (!string.IsNullOrWhiteSpace(i.NeededBy)
            && HrRecruitmentEngine.DaysBetween(i.RequestDate, i.NeededBy) is int d && d < 0)
            return "تاریخ نیاز نباید پیش از تاریخ درخواست باشد.";
        if (i.MonthlyBudget < 0) return "سقف حقوق ماهانه نمی‌تواند منفی باشد.";
        return null;
    }

    [HttpPost("requisitions")]
    public async Task<IActionResult> AddRequisition([FromBody] RequisitionInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (RequisitionError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmRecRequisitions.AnyAsync(r => r.Code == code, ct))
            return Conflict(new { message = "درخواست نیرویی با این کد ثبت شده است." });
        if (input.OrgUnitId is int uid && !await _db.HrmBaseOrgUnits.AnyAsync(u => u.Id == uid, ct))
            return BadRequest(new { message = "واحد سازمانی انتخابی معتبر نیست." });

        var row = new HrmRecRequisition
        {
            Code = code, Title = input.Title!.Trim(), OrgUnitId = input.OrgUnitId,
            PositionTitle = Cl(input.PositionTitle, 80), HeadCount = input.HeadCount,
            EmploymentType = Cl(input.EmploymentType, 30) ?? "قراردادی",
            Priority = Cl(input.Priority, 20) ?? "عادی",
            RequestDate = input.RequestDate!.Trim(), NeededBy = Cl(input.NeededBy, 10) ?? "",
            MonthlyBudget = input.MonthlyBudget, RequesterName = input.RequesterName!.Trim(),
            Status = Cl(input.Status, 20) ?? "پیش‌نویس", Reason = Cl(input.Reason, 200)
        };
        _db.HrmRecRequisitions.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new
        {
            id = row.Id, steps = HrRecruitmentEngine.ApprovalStepsOf(row.HeadCount, row.Priority),
            message = "درخواست نیرو ثبت شد."
        });
    }

    [HttpPut("requisitions/{id:int}")]
    public async Task<IActionResult> UpdateRequisition(int id, [FromBody] RequisitionInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmRecRequisitions.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row == null) return NotFound(new { message = "درخواست نیرو یافت نشد." });
        if (row.Status is "تأییدشده" or "بسته")
            return Conflict(new { message = "درخواست " + row.Status + " قابل ویرایش نیست." });
        if (RequisitionError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmRecRequisitions.AnyAsync(r => r.Id != id && r.Code == code, ct))
            return Conflict(new { message = "درخواست نیرویی با این کد ثبت شده است." });

        row.Code = code; row.Title = input.Title!.Trim(); row.OrgUnitId = input.OrgUnitId;
        row.PositionTitle = Cl(input.PositionTitle, 80); row.HeadCount = input.HeadCount;
        row.EmploymentType = Cl(input.EmploymentType, 30) ?? row.EmploymentType;
        row.Priority = Cl(input.Priority, 20) ?? row.Priority;
        row.RequestDate = input.RequestDate!.Trim(); row.NeededBy = Cl(input.NeededBy, 10) ?? "";
        row.MonthlyBudget = input.MonthlyBudget; row.RequesterName = input.RequesterName!.Trim();
        row.Status = Cl(input.Status, 20) ?? row.Status; row.Reason = Cl(input.Reason, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "درخواست نیرو ذخیره شد.", id, row.Status });
    }

    public sealed record DecideInput(string Decision, string? ApproverName, string? Date, string? Comment);

    [HttpPost("requisitions/{id:int}/decide")]
    public async Task<IActionResult> DecideRequisition(int id, [FromBody] DecideInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmRecRequisitions.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row == null) return NotFound(new { message = "درخواست نیرو یافت نشد." });
        if (row.Status is not ("در انتظار تأیید" or "پیش‌نویس"))
            return BadRequest(new { message = "این درخواست قبلاً تعیین تکلیف شده است (" + row.Status + ")." });
        if (input.Decision is not ("تأیید" or "رد"))
            return BadRequest(new { message = "اقدام باید «تأیید» یا «رد» باشد." });
        if (string.IsNullOrWhiteSpace(input.ApproverName))
            return BadRequest(new { message = "نام تأییدکننده الزامی است." });
        var date = string.IsNullOrWhiteSpace(input.Date) ? "1405/09/01" : input.Date!.Trim();
        if (!HrRecruitmentEngine.IsJalali(date))
            return BadRequest(new { message = "تاریخ اقدام باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });

        var steps = HrRecruitmentEngine.ApprovalStepsOf(row.HeadCount, row.Priority);
        var done = await _db.HrmRecApprovals.CountAsync(a => a.RequisitionId == id, ct);
        var step = Math.Min(steps.Length, done + 1);

        _db.HrmRecApprovals.Add(new HrmRecApproval
        {
            RequisitionId = id, Step = step, RoleName = steps[step - 1],
            ApproverName = input.ApproverName.Trim(), Action = input.Decision, ActionDate = date,
            Comment = Cl(input.Comment, 200)
        });

        var finished = input.Decision == "رد" || step >= steps.Length;
        row.Status = HrRecruitmentEngine.RequisitionStatusAfter(input.Decision, step, steps.Length);
        if (finished)
        {
            row.ApprovedBy = input.ApproverName.Trim();
            row.ApprovedAt = DateTime.Now;
        }
        await _db.SaveChangesAsync(ct);

        return Ok(new
        {
            message = finished ? "درخواست " + row.Status + "." : "مرحلهٔ " + step + " تأیید شد؛ در انتظار مرحلهٔ بعد.",
            row.Status, step, totalSteps = steps.Length
        });
    }

    [HttpDelete("requisitions/{id:int}")]
    public async Task<IActionResult> DeleteRequisition(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmRecRequisitions.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row == null) return NotFound(new { message = "درخواست نیرو یافت نشد." });
        var vacs = await _db.HrmRecVacancies.CountAsync(v => v.RequisitionId == id, ct);
        if (vacs > 0) return Conflict(new { message = $"برای این درخواست {vacs} آگهی ساخته شده است؛ ابتدا آگهی‌ها را حذف کنید." });
        var approvals = await _db.HrmRecApprovals.Where(a => a.RequisitionId == id).ToListAsync(ct);
        _db.HrmRecApprovals.RemoveRange(approvals);
        _db.HrmRecRequisitions.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ کانال جذب
    [HttpGet("channels")]
    public async Task<IActionResult> Channels(CancellationToken ct)
    {
        var rows = await _db.HrmRecChannels.AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct);
        var cands = await _db.HrmRecCandidates.AsNoTracking().ToListAsync(ct);
        var vacs = await _db.HrmRecVacancies.AsNoTracking().ToListAsync(ct);
        var hires = await _db.HrmRecHires.AsNoTracking().ToListAsync(ct);
        var apps = await _db.HrmRecApplications.AsNoTracking().ToListAsync(ct);
        var candById = cands.ToDictionary(c => c.Id);
        var appById = apps.ToDictionary(a => a.Id);
        return Ok(new
        {
            count = rows.Count,
            rows = rows.Select(c => new
            {
                c.Id, c.Code, c.Title, c.Kind, c.Cost, c.Note, c.IsActive,
                candidates = cands.Count(x => x.ChannelId == c.Id),
                vacancies = vacs.Count(v => v.ChannelId == c.Id),
                hires = hires.Count(h => appById.TryGetValue(h.ApplicationId, out var a)
                                         && candById.TryGetValue(a.CandidateId, out var cc) && cc.ChannelId == c.Id),
                costPerHire = HrRecruitmentEngine.CostPerHire(c.Cost,
                    hires.Count(h => appById.TryGetValue(h.ApplicationId, out var a2)
                                     && candById.TryGetValue(a2.CandidateId, out var cc2) && cc2.ChannelId == c.Id))
            })
        });
    }

    public sealed record ChannelInput(string? Code, string? Title, string? Kind, decimal Cost, string? Note, bool IsActive);

    private static string? ChannelError(ChannelInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Code) || string.IsNullOrWhiteSpace(i.Title))
            return "کد و عنوان کانال الزامی است.";
        if (!string.IsNullOrWhiteSpace(i.Kind) && !ChannelKinds.Contains(i.Kind.Trim()))
            return "نوع کانال باید «سایت آگهی»، «شبکهٔ اجتماعی»، «معرفی همکار»، «دانشگاه» یا «آژانس» باشد.";
        if (i.Cost < 0) return "هزینهٔ کانال نمی‌تواند منفی باشد.";
        return null;
    }

    [HttpPost("channels")]
    public async Task<IActionResult> AddChannel([FromBody] ChannelInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (ChannelError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmRecChannels.AnyAsync(c => c.Code == code, ct))
            return Conflict(new { message = "کانالی با این کد ثبت شده است." });
        var row = new HrmRecChannel
        {
            Code = code, Title = input.Title!.Trim(), Kind = Cl(input.Kind, 30) ?? "سایت آگهی",
            Cost = input.Cost, Note = Cl(input.Note, 200), IsActive = input.IsActive
        };
        _db.HrmRecChannels.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { id = row.Id, message = "کانال جذب ثبت شد." });
    }

    [HttpPut("channels/{id:int}")]
    public async Task<IActionResult> UpdateChannel(int id, [FromBody] ChannelInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmRecChannels.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (row == null) return NotFound(new { message = "کانال جذب یافت نشد." });
        if (ChannelError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmRecChannels.AnyAsync(c => c.Id != id && c.Code == code, ct))
            return Conflict(new { message = "کانالی با این کد ثبت شده است." });
        row.Code = code; row.Title = input.Title!.Trim(); row.Kind = Cl(input.Kind, 30) ?? row.Kind;
        row.Cost = input.Cost; row.Note = Cl(input.Note, 200); row.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "کانال جذب ذخیره شد.", id });
    }

    [HttpDelete("channels/{id:int}")]
    public async Task<IActionResult> DeleteChannel(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmRecChannels.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (row == null) return NotFound(new { message = "کانال جذب یافت نشد." });
        var cands = await _db.HrmRecCandidates.CountAsync(c => c.ChannelId == id, ct);
        if (cands > 0) return Conflict(new { message = $"این کانال برای {cands} کاندید ثبت شده است؛ حذف مجاز نیست." });
        var vacs = await _db.HrmRecVacancies.CountAsync(v => v.ChannelId == id, ct);
        if (vacs > 0) return Conflict(new { message = $"این کانال در {vacs} آگهی استفاده شده است؛ حذف مجاز نیست." });
        _db.HrmRecChannels.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ آگهی شغلی
    [HttpGet("vacancies")]
    public async Task<IActionResult> Vacancies([FromQuery] string? status, [FromQuery] int? requisitionId,
        [FromQuery] string? q, CancellationToken ct)
    {
        var query = _db.HrmRecVacancies.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(v => v.Status == status);
        if (requisitionId is > 0) query = query.Where(v => v.RequisitionId == requisitionId);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var needle = q.Trim();
            query = query.Where(v => v.Code.Contains(needle) || v.Title.Contains(needle));
        }
        var rows = await query.OrderByDescending(v => v.PublishDate).ThenByDescending(v => v.Id).Take(300).ToListAsync(ct);
        var ids = rows.Select(v => v.Id).ToList();
        var apps = await _db.HrmRecApplications.AsNoTracking().Where(a => ids.Contains(a.VacancyId)).ToListAsync(ct);
        var reqs = await _db.HrmRecRequisitions.AsNoTracking()
            .Where(r => rows.Select(x => x.RequisitionId).Contains(r.Id)).ToListAsync(ct);
        var channels = await _db.HrmRecChannels.AsNoTracking().ToListAsync(ct);

        return Ok(new
        {
            count = rows.Count,
            open = rows.Count(v => v.Status == "منتشرشده"),
            rows = rows.Select(v =>
            {
                var mine = apps.Where(a => a.VacancyId == v.Id).ToList();
                return new
                {
                    v.Id, v.RequisitionId, v.ChannelId, v.Code, v.Title, v.PublishDate, v.CloseDate, v.HeadCount,
                    v.MinEducation, v.MinExperienceYears, v.SalaryFrom, v.SalaryTo, v.HiringManager, v.Status,
                    v.Description,
                    channel = channels.FirstOrDefault(c => c.Id == v.ChannelId)?.Title,
                    requisitionCode = reqs.FirstOrDefault(r => r.Id == v.RequisitionId)?.Code,
                    requisitionTitle = reqs.FirstOrDefault(r => r.Id == v.RequisitionId)?.Title,
                    applications = mine.Count,
                    inPipeline = mine.Count(a => a.Stage != "رد" && a.Stage != "استخدام"),
                    hired = mine.Count(a => a.Stage == "استخدام"),
                    fillPercent = HrRecruitmentEngine.HeadCountCoverage(
                        mine.Count(a => a.Stage == "استخدام"), Math.Max(1, v.HeadCount))
                };
            }).ToList()
        });
    }

    public sealed record VacancyInput(int RequisitionId, int? ChannelId, string? Code, string? Title,
        string? PublishDate, string? CloseDate, int HeadCount, string? MinEducation, int MinExperienceYears,
        decimal SalaryFrom, decimal SalaryTo, string? HiringManager, string? Status, string? Description);

    private static string? VacancyError(VacancyInput i)
    {
        if (i.RequisitionId <= 0) return "انتخاب درخواست نیرو الزامی است.";
        if (string.IsNullOrWhiteSpace(i.Code) || string.IsNullOrWhiteSpace(i.Title))
            return "کد و عنوان آگهی الزامی است.";
        if (i.HeadCount is < 1 or > 50) return "تعداد نفرات آگهی باید بین ۱ تا ۵۰ باشد.";
        if (!string.IsNullOrWhiteSpace(i.MinEducation) && !Educations.Contains(i.MinEducation.Trim()))
            return "حداقل مدرک باید «دیپلم»، «کاردانی»، «کارشناسی»، «کارشناسی ارشد» یا «دکتری» باشد.";
        if (i.MinExperienceYears is < 0 or > 40) return "حداقل سابقه باید بین ۰ تا ۴۰ سال باشد.";
        if (i.SalaryFrom < 0 || i.SalaryTo < 0) return "بازهٔ حقوق نمی‌تواند منفی باشد.";
        if (i.SalaryTo > 0 && i.SalaryTo < i.SalaryFrom) return "سقف حقوق از کف آن کمتر است.";
        if (!HrRecruitmentEngine.IsJalali(i.PublishDate))
            return "تاریخ انتشار باید به شکل ۱۴۰۵/۰۹/۰۱ باشد.";
        if (!string.IsNullOrWhiteSpace(i.CloseDate) && !HrRecruitmentEngine.IsJalali(i.CloseDate))
            return "تاریخ بستن باید به شکل ۱۴۰۵/۰۹/۰۱ باشد.";
        if (!string.IsNullOrWhiteSpace(i.CloseDate)
            && HrRecruitmentEngine.DaysBetween(i.PublishDate, i.CloseDate) is int d && d < 0)
            return "تاریخ بستن نباید پیش از انتشار باشد.";
        if (!string.IsNullOrWhiteSpace(i.Status) && !VacancyStatuses.Contains(i.Status.Trim()))
            return "وضعیت آگهی معتبر نیست.";
        return null;
    }

    [HttpPost("vacancies")]
    public async Task<IActionResult> AddVacancy([FromBody] VacancyInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (VacancyError(input) is { } err) return BadRequest(new { message = err });
        var req = await _db.HrmRecRequisitions.AsNoTracking().FirstOrDefaultAsync(r => r.Id == input.RequisitionId, ct);
        if (req == null) return BadRequest(new { message = "درخواست نیروی انتخابی معتبر نیست." });
        if (req.Status != "تأییدشده")
            return Conflict(new { message = "فقط برای درخواست «تأییدشده» می‌توان آگهی ساخت (وضعیت فعلی: " + req.Status + ")." });
        var code = input.Code!.Trim();
        if (await _db.HrmRecVacancies.AnyAsync(v => v.Code == code, ct))
            return Conflict(new { message = "آگهی‌ای با این کد ثبت شده است." });
        if (input.ChannelId is int cid && !await _db.HrmRecChannels.AnyAsync(c => c.Id == cid, ct))
            return BadRequest(new { message = "کانال انتخابی معتبر نیست." });

        var row = new HrmRecVacancy
        {
            RequisitionId = input.RequisitionId, ChannelId = input.ChannelId, Code = code,
            Title = input.Title!.Trim(), PublishDate = input.PublishDate!.Trim(),
            CloseDate = Cl(input.CloseDate, 10) ?? "", HeadCount = input.HeadCount,
            MinEducation = Cl(input.MinEducation, 30) ?? "کارشناسی",
            MinExperienceYears = input.MinExperienceYears, SalaryFrom = input.SalaryFrom,
            SalaryTo = input.SalaryTo, HiringManager = Cl(input.HiringManager, 80),
            Status = Cl(input.Status, 20) ?? "پیش‌نویس", Description = Cl(input.Description, 300)
        };
        _db.HrmRecVacancies.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { id = row.Id, message = "آگهی شغلی ثبت شد." });
    }

    [HttpPut("vacancies/{id:int}")]
    public async Task<IActionResult> UpdateVacancy(int id, [FromBody] VacancyInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmRecVacancies.FirstOrDefaultAsync(v => v.Id == id, ct);
        if (row == null) return NotFound(new { message = "آگهی شغلی یافت نشد." });
        if (VacancyError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmRecVacancies.AnyAsync(v => v.Id != id && v.Code == code, ct))
            return Conflict(new { message = "آگهی‌ای با این کد ثبت شده است." });
        var hired = await _db.HrmRecApplications.CountAsync(a => a.VacancyId == id && a.Stage == "استخدام", ct);
        if (input.HeadCount < hired)
            return BadRequest(new { message = $"تعداد جدید از {hired} استخدام‌شدهٔ فعلی کمتر است." });

        row.RequisitionId = input.RequisitionId; row.ChannelId = input.ChannelId; row.Code = code;
        row.Title = input.Title!.Trim(); row.PublishDate = input.PublishDate!.Trim();
        row.CloseDate = Cl(input.CloseDate, 10) ?? ""; row.HeadCount = input.HeadCount;
        row.MinEducation = Cl(input.MinEducation, 30) ?? row.MinEducation;
        row.MinExperienceYears = input.MinExperienceYears; row.SalaryFrom = input.SalaryFrom;
        row.SalaryTo = input.SalaryTo; row.HiringManager = Cl(input.HiringManager, 80);
        row.Status = Cl(input.Status, 20) ?? row.Status; row.Description = Cl(input.Description, 300);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "آگهی شغلی ذخیره شد.", id });
    }

    [HttpDelete("vacancies/{id:int}")]
    public async Task<IActionResult> DeleteVacancy(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmRecVacancies.FirstOrDefaultAsync(v => v.Id == id, ct);
        if (row == null) return NotFound(new { message = "آگهی شغلی یافت نشد." });
        var apps = await _db.HrmRecApplications.CountAsync(a => a.VacancyId == id, ct);
        if (apps > 0) return Conflict(new { message = $"این آگهی {apps} درخواست شغلی دارد؛ حذف مجاز نیست." });
        _db.HrmRecVacancies.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ کاندید
    [HttpGet("candidates")]
    public async Task<IActionResult> Candidates([FromQuery] string? status, [FromQuery] int? channelId,
        [FromQuery] string? q, CancellationToken ct)
    {
        var query = _db.HrmRecCandidates.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(c => c.Status == status);
        if (channelId is > 0) query = query.Where(c => c.ChannelId == channelId);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var needle = q.Trim();
            query = query.Where(c => c.Code.Contains(needle) || c.FirstName.Contains(needle)
                                     || c.LastName.Contains(needle) || (c.Mobile ?? "").Contains(needle));
        }
        var rows = await query.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).Take(400).ToListAsync(ct);
        var ids = rows.Select(c => c.Id).ToList();
        var apps = await _db.HrmRecApplications.AsNoTracking().Where(a => ids.Contains(a.CandidateId)).ToListAsync(ct);
        var channels = await _db.HrmRecChannels.AsNoTracking().ToListAsync(ct);

        return Ok(new
        {
            count = rows.Count,
            active = rows.Count(c => c.Status == "فعال"),
            rows = rows.Select(c =>
            {
                var mine = apps.Where(a => a.CandidateId == c.Id).ToList();
                return new
                {
                    c.Id, c.Code, c.FirstName, c.LastName, c.NationalCode, c.Mobile, c.Email, c.Education,
                    c.University, c.Major, c.YearsExperience, c.CurrentEmployer, c.ExpectedSalary,
                    c.ChannelId, c.ResumePath, c.Status, c.CreatedAt,
                    fullName = c.FirstName + " " + c.LastName,
                    channel = channels.FirstOrDefault(x => x.Id == c.ChannelId)?.Title,
                    applications = mine.Count,
                    bestStage = mine.Count == 0 ? null
                        : mine.OrderByDescending(a => HrRecruitmentEngine.StageOrder(a.Stage)).First().Stage,
                    bestScore = mine.Count == 0 ? 0 : mine.Max(a => a.Score)
                };
            }).ToList()
        });
    }

    [HttpGet("candidates/{id:int}")]
    public async Task<IActionResult> Candidate(int id, CancellationToken ct)
    {
        var c = await _db.HrmRecCandidates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound(new { message = "کاندید یافت نشد." });
        var apps = await _db.HrmRecApplications.AsNoTracking().Where(a => a.CandidateId == id).ToListAsync(ct);
        var appIds = apps.Select(a => a.Id).ToList();
        var interviews = await _db.HrmRecInterviews.AsNoTracking().Where(i => appIds.Contains(i.ApplicationId)).ToListAsync(ct);
        var assessments = await _db.HrmRecAssessments.AsNoTracking().Where(a => appIds.Contains(a.ApplicationId)).ToListAsync(ct);
        var offers = await _db.HrmRecOffers.AsNoTracking().Where(o => appIds.Contains(o.ApplicationId)).ToListAsync(ct);
        var hires = await _db.HrmRecHires.AsNoTracking().Where(h => appIds.Contains(h.ApplicationId)).ToListAsync(ct);
        var vacs = await _db.HrmRecVacancies.AsNoTracking().ToListAsync(ct);

        var blended = HrRecruitmentEngine.BlendedScore(
            interviews.Select(i => (decimal)HrRecruitmentEngine.ScorePercent(i.Score, i.MaxScore)),
            assessments.Select(a => (decimal)HrRecruitmentEngine.ScorePercent(a.Score, a.MaxScore)));
        return Ok(new
        {
            candidate = new { c.Id, c.Code, c.FirstName, c.LastName, c.NationalCode, c.Mobile, c.Email, c.Education,
                c.University, c.Major, c.YearsExperience, c.CurrentEmployer, c.ExpectedSalary, c.Status, c.CreatedAt },
            summary = new
            {
                applications = apps.Count,
                interviews = interviews.Count,
                assessments = assessments.Count,
                offers = offers.Count,
                hires = hires.Count,
                blendedScore = blended,
                bestStage = apps.Count == 0 ? null
                    : apps.OrderByDescending(a => HrRecruitmentEngine.StageOrder(a.Stage)).First().Stage
            },
            applications = apps.Select(a => new
            {
                a.Id, a.VacancyId, a.AppliedDate, a.Stage, a.Score, a.OwnerName, a.RejectionReason, a.Note,
                stagePercent = HrRecruitmentEngine.StagePercent(a.Stage),
                vacancyCode = vacs.FirstOrDefault(v => v.Id == a.VacancyId)?.Code,
                vacancyTitle = vacs.FirstOrDefault(v => v.Id == a.VacancyId)?.Title
            }).ToList(),
            interviews = interviews.Select(i => new
            {
                i.Id, i.ApplicationId, i.Round, i.Kind, i.ScheduledDate, i.ScheduledTime, i.InterviewerName,
                i.Mode, i.Score, i.MaxScore, i.Result, i.Note,
                percent = HrRecruitmentEngine.ScorePercent(i.Score, i.MaxScore)
            }).ToList(),
            assessments = assessments.Select(a => new
            {
                a.Id, a.ApplicationId, a.Code, a.Kind, a.TestDate, a.Score, a.MaxScore, a.PassScore, a.Result, a.Note,
                percent = HrRecruitmentEngine.ScorePercent(a.Score, a.MaxScore)
            }).ToList(),
            offers = offers.Select(o => new
            {
                o.Id, o.ApplicationId, o.OfferNo, o.OfferDate, o.PositionTitle, o.GrossSalary, o.Benefits,
                o.StartDate, o.ExpiryDate, o.Status, o.RecruiterName
            }).ToList(),
            hires = hires.Select(h => new
            {
                h.Id, h.ApplicationId, h.HireDate, h.PersonnelCode, h.ContractType, h.OnboardingStatus
            }).ToList()
        });
    }

    public sealed record CandidateInput(string? Code, string? FirstName, string? LastName, string? NationalCode,
        string? Mobile, string? Email, string? Education, string? University, string? Major, int YearsExperience,
        string? CurrentEmployer, decimal ExpectedSalary, int? ChannelId, string? ResumePath, string? Status);

    private static string? CandidateError(CandidateInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Code) || string.IsNullOrWhiteSpace(i.FirstName)
            || string.IsNullOrWhiteSpace(i.LastName))
            return "کد، نام و نام خانوادگی کاندید الزامی است.";
        if (!string.IsNullOrWhiteSpace(i.NationalCode))
        {
            var n = i.NationalCode.Trim();
            if (n.Length != 10 || !n.All(char.IsDigit)) return "کد ملی باید ۱۰ رقم باشد.";
        }
        if (!string.IsNullOrWhiteSpace(i.Mobile))
        {
            var m = i.Mobile.Trim();
            if (m.Length != 11 || !m.StartsWith("09") || !m.All(char.IsDigit))
                return "شمارهٔ همراه باید ۱۱ رقم و با ۰۹ شروع شود.";
        }
        if (!string.IsNullOrWhiteSpace(i.Email) && !i.Email.Contains('@'))
            return "ایمیل معتبر نیست.";
        if (!string.IsNullOrWhiteSpace(i.Education) && !Educations.Contains(i.Education.Trim()))
            return "مدرک باید «دیپلم»، «کاردانی»، «کارشناسی»، «کارشناسی ارشد» یا «دکتری» باشد.";
        if (i.YearsExperience is < 0 or > 60) return "سابقهٔ کاری باید بین ۰ تا ۶۰ سال باشد.";
        if (i.ExpectedSalary < 0) return "حقوق درخواستی نمی‌تواند منفی باشد.";
        if (!string.IsNullOrWhiteSpace(i.Status) && !CandidateStatuses.Contains(i.Status.Trim()))
            return "وضعیت کاندید معتبر نیست.";
        return null;
    }

    [HttpPost("candidates")]
    public async Task<IActionResult> AddCandidate([FromBody] CandidateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (CandidateError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmRecCandidates.AnyAsync(c => c.Code == code, ct))
            return Conflict(new { message = "کاندیدی با این کد ثبت شده است." });
        if (input.ChannelId is int cid && !await _db.HrmRecChannels.AnyAsync(c => c.Id == cid, ct))
            return BadRequest(new { message = "کانال انتخابی معتبر نیست." });

        var row = new HrmRecCandidate
        {
            Code = code, FirstName = input.FirstName!.Trim(), LastName = input.LastName!.Trim(),
            NationalCode = Cl(input.NationalCode, 10), Mobile = Cl(input.Mobile, 20), Email = Cl(input.Email, 120),
            Education = Cl(input.Education, 30) ?? "کارشناسی", University = Cl(input.University, 80),
            Major = Cl(input.Major, 80), YearsExperience = input.YearsExperience,
            CurrentEmployer = Cl(input.CurrentEmployer, 80), ExpectedSalary = input.ExpectedSalary,
            ChannelId = input.ChannelId, ResumePath = Cl(input.ResumePath, 200),
            Status = Cl(input.Status, 20) ?? "فعال", CreatedAt = DateTime.Now
        };
        _db.HrmRecCandidates.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { id = row.Id, message = "کاندید ثبت شد." });
    }

    [HttpPut("candidates/{id:int}")]
    public async Task<IActionResult> UpdateCandidate(int id, [FromBody] CandidateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmRecCandidates.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (row == null) return NotFound(new { message = "کاندید یافت نشد." });
        if (CandidateError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmRecCandidates.AnyAsync(c => c.Id != id && c.Code == code, ct))
            return Conflict(new { message = "کاندیدی با این کد ثبت شده است." });

        row.Code = code; row.FirstName = input.FirstName!.Trim(); row.LastName = input.LastName!.Trim();
        row.NationalCode = Cl(input.NationalCode, 10); row.Mobile = Cl(input.Mobile, 20);
        row.Email = Cl(input.Email, 120); row.Education = Cl(input.Education, 30) ?? row.Education;
        row.University = Cl(input.University, 80); row.Major = Cl(input.Major, 80);
        row.YearsExperience = input.YearsExperience; row.CurrentEmployer = Cl(input.CurrentEmployer, 80);
        row.ExpectedSalary = input.ExpectedSalary; row.ChannelId = input.ChannelId;
        row.ResumePath = Cl(input.ResumePath, 200); row.Status = Cl(input.Status, 20) ?? row.Status;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "کاندید ذخیره شد.", id });
    }

    [HttpDelete("candidates/{id:int}")]
    public async Task<IActionResult> DeleteCandidate(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmRecCandidates.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (row == null) return NotFound(new { message = "کاندید یافت نشد." });
        var apps = await _db.HrmRecApplications.CountAsync(a => a.CandidateId == id, ct);
        if (apps > 0) return Conflict(new { message = $"برای این کاندید {apps} درخواست شغلی ثبت شده است؛ حذف مجاز نیست." });
        _db.HrmRecCandidates.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ درخواست شغلی
    [HttpGet("applications")]
    public async Task<IActionResult> Applications([FromQuery] string? stage, [FromQuery] int? vacancyId,
        [FromQuery] int? candidateId, [FromQuery] string? q, CancellationToken ct)
    {
        var query = from a in _db.HrmRecApplications.AsNoTracking()
                    join c in _db.HrmRecCandidates.AsNoTracking() on a.CandidateId equals c.Id
                    join v in _db.HrmRecVacancies.AsNoTracking() on a.VacancyId equals v.Id
                    select new
                    {
                        a.Id, a.CandidateId, a.VacancyId, a.AppliedDate, a.Stage, a.Score, a.OwnerName,
                        a.RejectionReason, a.Note, a.UpdatedAt,
                        c.Code, c.FirstName, c.LastName, c.Mobile, c.Education, c.YearsExperience,
                        v.Title, vacancyCode = v.Code, v.RequisitionId
                    };
        if (!string.IsNullOrWhiteSpace(stage)) query = query.Where(x => x.Stage == stage);
        if (vacancyId is > 0) query = query.Where(x => x.VacancyId == vacancyId);
        if (candidateId is > 0) query = query.Where(x => x.CandidateId == candidateId);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var needle = q.Trim();
            query = query.Where(x => x.Code.Contains(needle) || x.LastName.Contains(needle)
                                     || x.Title.Contains(needle) || (x.Mobile ?? "").Contains(needle));
        }

        var rows = await query.OrderByDescending(x => x.AppliedDate).ThenByDescending(x => x.Id).Take(400).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var interviews = await _db.HrmRecInterviews.AsNoTracking().Where(i => ids.Contains(i.ApplicationId)).ToListAsync(ct);
        var assessments = await _db.HrmRecAssessments.AsNoTracking().Where(x => ids.Contains(x.ApplicationId)).ToListAsync(ct);
        var offers = await _db.HrmRecOffers.AsNoTracking().Where(o => ids.Contains(o.ApplicationId)).ToListAsync(ct);

        var shaped = rows.Select(r => new
        {
            r.Id, r.CandidateId, r.VacancyId, r.AppliedDate, r.Stage, r.Score, r.OwnerName, r.RejectionReason,
            r.Note, r.UpdatedAt, r.Code, r.FirstName, r.LastName, r.Mobile, r.Education, r.YearsExperience,
            r.Title, r.vacancyCode, r.RequisitionId,
            candidateName = r.FirstName + " " + r.LastName,
            stagePercent = HrRecruitmentEngine.StagePercent(r.Stage),
            nextStage = HrRecruitmentEngine.NextStage(r.Stage),
            closed = HrRecruitmentEngine.IsClosed(r.Stage),
            interviews = interviews.Count(i => i.ApplicationId == r.Id),
            assessments = assessments.Count(a => a.ApplicationId == r.Id),
            offerStatus = offers.Where(o => o.ApplicationId == r.Id).OrderByDescending(o => o.Id)
                .Select(o => o.Status).FirstOrDefault()
        }).ToList();

        return Ok(new
        {
            count = shaped.Count,
            pipeline = shaped.Count(x => !x.closed),
            hired = shaped.Count(x => x.Stage == "استخدام"),
            avgScore = shaped.Count == 0 ? 0 : (int)Math.Round(shaped.Average(x => (decimal)x.Score)),
            rows = shaped
        });
    }

    public sealed record ApplicationInput(int CandidateId, int VacancyId, string? AppliedDate, string? Stage,
        int Score, string? OwnerName, string? Note);

    [HttpPost("applications")]
    public async Task<IActionResult> AddApplication([FromBody] ApplicationInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.CandidateId <= 0) return BadRequest(new { message = "انتخاب کاندید الزامی است." });
        if (input.VacancyId <= 0) return BadRequest(new { message = "انتخاب آگهی الزامی است." });
        if (!await _db.HrmRecCandidates.AnyAsync(c => c.Id == input.CandidateId, ct))
            return BadRequest(new { message = "کاندید انتخابی معتبر نیست." });
        var vac = await _db.HrmRecVacancies.AsNoTracking().FirstOrDefaultAsync(v => v.Id == input.VacancyId, ct);
        if (vac == null) return BadRequest(new { message = "آگهی انتخابی معتبر نیست." });
        if (vac.Status != "منتشرشده")
            return Conflict(new { message = "فقط روی آگهی «منتشرشده» می‌توان درخواست شغلی ثبت کرد (وضعیت فعلی: " + vac.Status + ")." });
        if (await _db.HrmRecApplications.AnyAsync(a => a.CandidateId == input.CandidateId && a.VacancyId == input.VacancyId, ct))
            return Conflict(new { message = "این کاندید قبلاً برای همین آگهی درخواست داده است." });
        if (input.Score is < 0 or > 100) return BadRequest(new { message = "امتیاز باید بین ۰ تا ۱۰۰ باشد." });
        var date = string.IsNullOrWhiteSpace(input.AppliedDate) ? "1405/09/01" : input.AppliedDate!.Trim();
        if (!HrRecruitmentEngine.IsJalali(date))
            return BadRequest(new { message = "تاریخ درخواست باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        var stage = Cl(input.Stage, 20) ?? "دریافت";
        if (!HrRecruitmentEngine.IsValidStage(stage))
            return BadRequest(new { message = "مرحلهٔ قیف معتبر نیست." });

        var row = new HrmRecApplication
        {
            CandidateId = input.CandidateId, VacancyId = input.VacancyId, AppliedDate = date,
            Stage = stage, Score = input.Score, OwnerName = Cl(input.OwnerName, 80),
            Note = Cl(input.Note, 200), UpdatedAt = DateTime.Now
        };
        _db.HrmRecApplications.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new
        {
            id = row.Id, stage = row.Stage, nextStage = HrRecruitmentEngine.NextStage(row.Stage),
            message = "درخواست شغلی ثبت شد."
        });
    }

    [HttpPut("applications/{id:int}")]
    public async Task<IActionResult> UpdateApplication(int id, [FromBody] ApplicationInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmRecApplications.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (row == null) return NotFound(new { message = "درخواست شغلی یافت نشد." });
        if (input.Score is < 0 or > 100) return BadRequest(new { message = "امتیاز باید بین ۰ تا ۱۰۰ باشد." });
        if (!string.IsNullOrWhiteSpace(input.AppliedDate) && !HrRecruitmentEngine.IsJalali(input.AppliedDate))
            return BadRequest(new { message = "تاریخ درخواست باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });
        if (!string.IsNullOrWhiteSpace(input.Stage) && !HrRecruitmentEngine.IsValidStage(input.Stage))
            return BadRequest(new { message = "مرحلهٔ قیف معتبر نیست." });

        row.Score = input.Score; row.OwnerName = Cl(input.OwnerName, 80); row.Note = Cl(input.Note, 200);
        if (!string.IsNullOrWhiteSpace(input.AppliedDate)) row.AppliedDate = input.AppliedDate!.Trim();
        if (!string.IsNullOrWhiteSpace(input.Stage)) row.Stage = input.Stage!.Trim();
        row.UpdatedAt = DateTime.Now;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "درخواست شغلی ذخیره شد.", id, row.Stage });
    }

    public sealed record StageInput(string? Stage, string? RejectionReason, int? Score, string? OwnerName);

    [HttpPost("applications/{id:int}/stage")]
    public async Task<IActionResult> MoveStage(int id, [FromBody] StageInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmRecApplications.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (row == null) return NotFound(new { message = "درخواست شغلی یافت نشد." });
        if (HrRecruitmentEngine.IsClosed(row.Stage))
            return Conflict(new { message = "این درخواست در مرحلهٔ پایانی است (" + row.Stage + ") و جابه‌جا نمی‌شود." });
        var stage = Cl(input.Stage, 20);
        if (stage == null || !HrRecruitmentEngine.IsValidStage(stage))
            return BadRequest(new { message = "مرحلهٔ مقصد معتبر نیست." });
        if (stage == HrRecruitmentEngine.Rejected && string.IsNullOrWhiteSpace(input.RejectionReason))
            return BadRequest(new { message = "برای رد کاندید، دلیل رد الزامی است." });
        var current = HrRecruitmentEngine.StageOrder(row.Stage);
        var target = HrRecruitmentEngine.StageOrder(stage);
        if (stage != HrRecruitmentEngine.Rejected && target <= current)
            return BadRequest(new { message = "جابه‌جایی فقط به مرحلهٔ جلوتر یا «رد» مجاز است." });
        if (stage == "استخدام")
            return BadRequest(new { message = "مرحلهٔ «استخدام» فقط از طریق ثبت استخدام انجام می‌شود." });

        row.Stage = stage;
        if (input.RejectionReason != null) row.RejectionReason = Cl(input.RejectionReason, 200);
        if (input.Score is int s)
        {
            if (s is < 0 or > 100) return BadRequest(new { message = "امتیاز باید بین ۰ تا ۱۰۰ باشد." });
            row.Score = s;
        }
        if (!string.IsNullOrWhiteSpace(input.OwnerName)) row.OwnerName = Cl(input.OwnerName, 80);
        row.UpdatedAt = DateTime.Now;
        await _db.SaveChangesAsync(ct);
        return Ok(new
        {
            message = "درخواست به مرحلهٔ «" + stage + "» منتقل شد.", id, row.Stage,
            percent = HrRecruitmentEngine.StagePercent(row.Stage),
            nextStage = HrRecruitmentEngine.NextStage(row.Stage)
        });
    }

    [HttpDelete("applications/{id:int}")]
    public async Task<IActionResult> DeleteApplication(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmRecApplications.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (row == null) return NotFound(new { message = "درخواست شغلی یافت نشد." });
        var interviews = await _db.HrmRecInterviews.CountAsync(i => i.ApplicationId == id, ct);
        var assessments = await _db.HrmRecAssessments.CountAsync(a => a.ApplicationId == id, ct);
        var offers = await _db.HrmRecOffers.CountAsync(o => o.ApplicationId == id, ct);
        var hires = await _db.HrmRecHires.CountAsync(h => h.ApplicationId == id, ct);
        if (interviews + assessments + offers + hires > 0)
            return Conflict(new { message = "برای این درخواست مصاحبه/آزمون/پیشنهاد/استخدام ثبت شده است؛ حذف مجاز نیست." });
        _db.HrmRecApplications.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ مصاحبه
    [HttpGet("interviews")]
    public async Task<IActionResult> Interviews([FromQuery] int? applicationId, [FromQuery] string? result,
        CancellationToken ct)
    {
        var query = from i in _db.HrmRecInterviews.AsNoTracking()
                    join a in _db.HrmRecApplications.AsNoTracking() on i.ApplicationId equals a.Id
                    join c in _db.HrmRecCandidates.AsNoTracking() on a.CandidateId equals c.Id
                    join v in _db.HrmRecVacancies.AsNoTracking() on a.VacancyId equals v.Id
                    select new
                    {
                        i.Id, i.ApplicationId, i.Round, i.Kind, i.ScheduledDate, i.ScheduledTime,
                        i.InterviewerName, i.Mode, i.Score, i.MaxScore, i.Result, i.Note,
                        c.FirstName, c.LastName, c.Code, v.Title
                    };
        if (applicationId is > 0) query = query.Where(x => x.ApplicationId == applicationId);
        if (!string.IsNullOrWhiteSpace(result)) query = query.Where(x => x.Result == result);
        var rows = await query.OrderByDescending(x => x.ScheduledDate).ThenByDescending(x => x.Id).Take(300).ToListAsync(ct);
        return Ok(new
        {
            count = rows.Count,
            rows = rows.Select(x => new
            {
                x.Id, x.ApplicationId, x.Round, x.Kind, x.ScheduledDate, x.ScheduledTime, x.InterviewerName,
                x.Mode, x.Score, x.MaxScore, x.Result, x.Note, x.FirstName, x.LastName, x.Code, x.Title,
                candidateName = x.FirstName + " " + x.LastName,
                percent = HrRecruitmentEngine.ScorePercent(x.Score, x.MaxScore)
            }).ToList()
        });
    }

    public sealed record InterviewInput(int ApplicationId, int Round, string? Kind, string? ScheduledDate,
        string? ScheduledTime, string? InterviewerName, string? Mode, decimal Score, decimal MaxScore,
        string? Result, string? Note);

    private static string? InterviewError(InterviewInput i)
    {
        if (i.ApplicationId <= 0) return "انتخاب درخواست شغلی الزامی است.";
        if (i.Round is < 1 or > 10) return "شمارهٔ دور مصاحبه باید بین ۱ تا ۱۰ باشد.";
        if (!string.IsNullOrWhiteSpace(i.Kind) && !InterviewKinds.Contains(i.Kind.Trim()))
            return "نوع مصاحبه باید «فنی»، «رفتاری»، «مدیریتی» یا «پنل» باشد.";
        if (!HrRecruitmentEngine.IsJalali(i.ScheduledDate))
            return "تاریخ مصاحبه باید به شکل ۱۴۰۵/۰۹/۰۱ باشد.";
        if (!string.IsNullOrWhiteSpace(i.ScheduledTime) && !IsTime(i.ScheduledTime))
            return "ساعت مصاحبه باید به شکل ۱۴:۳۰ باشد.";
        if (string.IsNullOrWhiteSpace(i.InterviewerName)) return "نام مصاحبه‌گر الزامی است.";
        if (!string.IsNullOrWhiteSpace(i.Mode) && !InterviewModes.Contains(i.Mode.Trim()))
            return "نوع برگزاری باید «حضوری»، «آنلاین» یا «تلفنی» باشد.";
        if (i.MaxScore <= 0) return "حداکثر نمرهٔ مصاحبه باید بزرگ‌تر از صفر باشد.";
        if (i.Score < 0 || i.Score > i.MaxScore) return "نمرهٔ مصاحبه باید بین ۰ و حداکثر نمره باشد.";
        if (!string.IsNullOrWhiteSpace(i.Result) && !InterviewResults.Contains(i.Result.Trim()))
            return "نتیجهٔ مصاحبه باید «در انتظار»، «قبول»، «رد» یا «مشروط» باشد.";
        return null;
    }

    [HttpPost("interviews")]
    public async Task<IActionResult> AddInterview([FromBody] InterviewInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (InterviewError(input) is { } err) return BadRequest(new { message = err });
        var app = await _db.HrmRecApplications.AsNoTracking().FirstOrDefaultAsync(a => a.Id == input.ApplicationId, ct);
        if (app == null) return BadRequest(new { message = "درخواست شغلی انتخابی معتبر نیست." });
        if (app.Stage == HrRecruitmentEngine.Rejected)
            return Conflict(new { message = "برای درخواست ردشده نمی‌توان مصاحبه ثبت کرد." });
        if (await _db.HrmRecInterviews.AnyAsync(i => i.ApplicationId == input.ApplicationId && i.Round == input.Round, ct))
            return Conflict(new { message = "مصاحبهٔ این دور قبلاً ثبت شده است." });

        var row = new HrmRecInterview
        {
            ApplicationId = input.ApplicationId, Round = input.Round, Kind = Cl(input.Kind, 30) ?? "فنی",
            ScheduledDate = input.ScheduledDate!.Trim(), ScheduledTime = Cl(input.ScheduledTime, 5),
            InterviewerName = input.InterviewerName!.Trim(), Mode = Cl(input.Mode, 20) ?? "حضوری",
            Score = input.Score, MaxScore = input.MaxScore,
            Result = Cl(input.Result, 20) ?? "در انتظار", Note = Cl(input.Note, 200)
        };
        _db.HrmRecInterviews.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new
        {
            id = row.Id, percent = HrRecruitmentEngine.ScorePercent(row.Score, row.MaxScore),
            message = "مصاحبه ثبت شد."
        });
    }

    [HttpPut("interviews/{id:int}")]
    public async Task<IActionResult> UpdateInterview(int id, [FromBody] InterviewInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmRecInterviews.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (row == null) return NotFound(new { message = "مصاحبه یافت نشد." });
        if (InterviewError(input) is { } err) return BadRequest(new { message = err });
        if (await _db.HrmRecInterviews.AnyAsync(i => i.Id != id && i.ApplicationId == input.ApplicationId
                                                     && i.Round == input.Round, ct))
            return Conflict(new { message = "مصاحبهٔ این دور قبلاً ثبت شده است." });

        row.ApplicationId = input.ApplicationId; row.Round = input.Round; row.Kind = Cl(input.Kind, 30) ?? row.Kind;
        row.ScheduledDate = input.ScheduledDate!.Trim(); row.ScheduledTime = Cl(input.ScheduledTime, 5);
        row.InterviewerName = input.InterviewerName!.Trim(); row.Mode = Cl(input.Mode, 20) ?? row.Mode;
        row.Score = input.Score; row.MaxScore = input.MaxScore;
        row.Result = Cl(input.Result, 20) ?? row.Result; row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "مصاحبه ذخیره شد.", id });
    }

    [HttpDelete("interviews/{id:int}")]
    public async Task<IActionResult> DeleteInterview(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmRecInterviews.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (row == null) return NotFound(new { message = "مصاحبه یافت نشد." });
        _db.HrmRecInterviews.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ آزمون و ارزیابی
    [HttpGet("assessments")]
    public async Task<IActionResult> Assessments([FromQuery] int? applicationId, CancellationToken ct)
    {
        var query = from a in _db.HrmRecAssessments.AsNoTracking()
                    join ap in _db.HrmRecApplications.AsNoTracking() on a.ApplicationId equals ap.Id
                    join c in _db.HrmRecCandidates.AsNoTracking() on ap.CandidateId equals c.Id
                    select new
                    {
                        a.Id, a.ApplicationId, a.Code, a.Kind, a.TestDate, a.Score, a.MaxScore, a.PassScore,
                        a.Result, a.Note, c.FirstName, c.LastName, candidateCode = c.Code, ap.Stage
                    };
        if (applicationId is > 0) query = query.Where(x => x.ApplicationId == applicationId);
        var rows = await query.OrderByDescending(x => x.TestDate).ThenByDescending(x => x.Id).Take(300).ToListAsync(ct);
        return Ok(new
        {
            count = rows.Count,
            rows = rows.Select(x => new
            {
                x.Id, x.ApplicationId, x.Code, x.Kind, x.TestDate, x.Score, x.MaxScore, x.PassScore, x.Result,
                x.Note, x.FirstName, x.LastName, x.Stage,
                candidateCode = x.candidateCode,
                candidateName = x.FirstName + " " + x.LastName,
                percent = HrRecruitmentEngine.ScorePercent(x.Score, x.MaxScore)
            }).ToList()
        });
    }

    public sealed record AssessmentInput(int ApplicationId, string? Code, string? Kind, string? TestDate,
        decimal Score, decimal MaxScore, decimal PassScore, string? Note);

    private static string? AssessmentError(AssessmentInput i)
    {
        if (i.ApplicationId <= 0) return "انتخاب درخواست شغلی الزامی است.";
        if (string.IsNullOrWhiteSpace(i.Code)) return "کد آزمون الزامی است.";
        if (!string.IsNullOrWhiteSpace(i.Kind) && !AssessmentKinds.Contains(i.Kind.Trim()))
            return "نوع آزمون باید «آزمون فنی»، «شخصیت»، «زبان» یا «سنجش تخصصی» باشد.";
        if (!HrRecruitmentEngine.IsJalali(i.TestDate))
            return "تاریخ آزمون باید به شکل ۱۴۰۵/۰۹/۰۱ باشد.";
        if (i.MaxScore <= 0) return "حداکثر نمره باید بزرگ‌تر از صفر باشد.";
        if (i.Score < 0 || i.Score > i.MaxScore) return "نمره باید بین ۰ و حداکثر نمره باشد.";
        if (i.PassScore < 0 || i.PassScore > i.MaxScore) return "نمرهٔ قبولی باید بین ۰ و حداکثر نمره باشد.";
        return null;
    }

    [HttpPost("assessments")]
    public async Task<IActionResult> AddAssessment([FromBody] AssessmentInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (AssessmentError(input) is { } err) return BadRequest(new { message = err });
        if (!await _db.HrmRecApplications.AnyAsync(a => a.Id == input.ApplicationId, ct))
            return BadRequest(new { message = "درخواست شغلی انتخابی معتبر نیست." });
        if (await _db.HrmRecAssessments.AnyAsync(a => a.ApplicationId == input.ApplicationId && a.Code == input.Code!.Trim(), ct))
            return Conflict(new { message = "این آزمون برای همین درخواست ثبت شده است." });

        var row = new HrmRecAssessment
        {
            ApplicationId = input.ApplicationId, Code = input.Code!.Trim(), Kind = Cl(input.Kind, 30) ?? "آزمون فنی",
            TestDate = input.TestDate!.Trim(), Score = input.Score, MaxScore = input.MaxScore,
            PassScore = input.PassScore,
            Result = HrRecruitmentEngine.IsPassed(input.Score, input.PassScore) ? "قبول" : "رد",
            Note = Cl(input.Note, 200)
        };
        _db.HrmRecAssessments.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new
        {
            id = row.Id, row.Result, percent = HrRecruitmentEngine.ScorePercent(row.Score, row.MaxScore),
            message = "نتیجهٔ آزمون ثبت شد."
        });
    }

    [HttpPut("assessments/{id:int}")]
    public async Task<IActionResult> UpdateAssessment(int id, [FromBody] AssessmentInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmRecAssessments.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (row == null) return NotFound(new { message = "آزمون یافت نشد." });
        if (AssessmentError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmRecAssessments.AnyAsync(a => a.Id != id && a.ApplicationId == input.ApplicationId && a.Code == code, ct))
            return Conflict(new { message = "این آزمون برای همین درخواست ثبت شده است." });

        row.ApplicationId = input.ApplicationId; row.Code = code; row.Kind = Cl(input.Kind, 30) ?? row.Kind;
        row.TestDate = input.TestDate!.Trim(); row.Score = input.Score; row.MaxScore = input.MaxScore;
        row.PassScore = input.PassScore;
        row.Result = HrRecruitmentEngine.IsPassed(row.Score, row.PassScore) ? "قبول" : "رد";
        row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "آزمون ذخیره شد.", id, row.Result });
    }

    [HttpDelete("assessments/{id:int}")]
    public async Task<IActionResult> DeleteAssessment(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmRecAssessments.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (row == null) return NotFound(new { message = "آزمون یافت نشد." });
        _db.HrmRecAssessments.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ پیشنهاد شغلی
    [HttpGet("offers")]
    public async Task<IActionResult> Offers([FromQuery] string? status, CancellationToken ct)
    {
        var query = from o in _db.HrmRecOffers.AsNoTracking()
                    join a in _db.HrmRecApplications.AsNoTracking() on o.ApplicationId equals a.Id
                    join c in _db.HrmRecCandidates.AsNoTracking() on a.CandidateId equals c.Id
                    join v in _db.HrmRecVacancies.AsNoTracking() on a.VacancyId equals v.Id
                    select new
                    {
                        o.Id, o.ApplicationId, o.OfferNo, o.OfferDate, o.PositionTitle, o.GrossSalary, o.Benefits,
                        o.StartDate, o.ExpiryDate, o.Status, o.DecidedDate, o.RecruiterName, o.Note,
                        c.FirstName, c.LastName, c.Code, v.Title, c.ExpectedSalary
                    };
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        var rows = await query.OrderByDescending(x => x.OfferDate).ThenByDescending(x => x.Id).Take(300).ToListAsync(ct);
        return Ok(new
        {
            count = rows.Count,
            accepted = rows.Count(x => x.Status == "پذیرش"),
            amount = rows.Where(x => x.Status == "پذیرش").Sum(x => x.GrossSalary + x.Benefits),
            rows = rows.Select(x => new
            {
                x.Id, x.ApplicationId, x.OfferNo, x.OfferDate, x.PositionTitle, x.GrossSalary, x.Benefits,
                x.StartDate, x.ExpiryDate, x.Status, x.DecidedDate, x.RecruiterName, x.Note, x.FirstName,
                x.LastName, x.Code, x.Title, x.ExpectedSalary,
                candidateName = x.FirstName + " " + x.LastName,
                total = x.GrossSalary + x.Benefits,
                expired = HrRecruitmentEngine.IsExpired(x.ExpiryDate, "1405/09/01"),
                gapPercent = x.ExpectedSalary <= 0 ? 0
                    : (int)Math.Round(Math.Abs(x.GrossSalary - x.ExpectedSalary) * 100m / x.ExpectedSalary)
            }).ToList()
        });
    }

    public sealed record OfferInput(int ApplicationId, string? OfferNo, string? OfferDate, string? PositionTitle,
        decimal GrossSalary, decimal Benefits, string? StartDate, string? ExpiryDate, string? Status,
        string? RecruiterName, string? Note);

    private static string? OfferError(OfferInput i)
    {
        if (i.ApplicationId <= 0) return "انتخاب درخواست شغلی الزامی است.";
        if (string.IsNullOrWhiteSpace(i.OfferNo)) return "شمارهٔ پیشنهاد الزامی است.";
        if (string.IsNullOrWhiteSpace(i.PositionTitle)) return "عنوان شغل پیشنهادی الزامی است.";
        if (!HrRecruitmentEngine.IsJalali(i.OfferDate))
            return "تاریخ پیشنهاد باید به شکل ۱۴۰۵/۰۹/۰۱ باشد.";
        if (!HrRecruitmentEngine.IsJalali(i.StartDate))
            return "تاریخ شروع همکاری باید به شکل ۱۴۰۵/۰۹/۰۱ باشد.";
        if (!HrRecruitmentEngine.IsJalali(i.ExpiryDate))
            return "مهلت پاسخ باید به شکل ۱۴۰۵/۰۹/۰۱ باشد.";
        if (HrRecruitmentEngine.DaysBetween(i.OfferDate, i.ExpiryDate) is int e && e < 0)
            return "مهلت پاسخ نباید پیش از تاریخ پیشنهاد باشد.";
        if (HrRecruitmentEngine.DaysBetween(i.OfferDate, i.StartDate) is int s && s < 0)
            return "تاریخ شروع همکاری نباید پیش از تاریخ پیشنهاد باشد.";
        if (i.GrossSalary < 0 || i.Benefits < 0) return "مبلغ پیشنهاد نمی‌تواند منفی باشد.";
        if (!string.IsNullOrWhiteSpace(i.Status) && !OfferStatuses.Contains(i.Status.Trim()))
            return "وضعیت پیشنهاد معتبر نیست.";
        return null;
    }

    [HttpPost("offers")]
    public async Task<IActionResult> AddOffer([FromBody] OfferInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (OfferError(input) is { } err) return BadRequest(new { message = err });
        var app = await _db.HrmRecApplications.AsNoTracking().FirstOrDefaultAsync(a => a.Id == input.ApplicationId, ct);
        if (app == null) return BadRequest(new { message = "درخواست شغلی انتخابی معتبر نیست." });
        if (app.Stage is "رد")
            return Conflict(new { message = "برای درخواست ردشده نمی‌توان پیشنهاد صادر کرد." });
        if (await _db.HrmRecOffers.AnyAsync(o => o.ApplicationId == input.ApplicationId && o.Status != "رد", ct))
            return Conflict(new { message = "برای این درخواست پیشنهاد فعال وجود دارد." });
        var no = input.OfferNo!.Trim();
        if (await _db.HrmRecOffers.AnyAsync(o => o.OfferNo == no, ct))
            return Conflict(new { message = "پیشنهادی با این شماره ثبت شده است." });

        var row = new HrmRecOffer
        {
            ApplicationId = input.ApplicationId, OfferNo = no, OfferDate = input.OfferDate!.Trim(),
            PositionTitle = input.PositionTitle!.Trim(), GrossSalary = input.GrossSalary,
            Benefits = input.Benefits, StartDate = input.StartDate!.Trim(), ExpiryDate = input.ExpiryDate!.Trim(),
            Status = Cl(input.Status, 20) ?? "پیش‌نویس", RecruiterName = Cl(input.RecruiterName, 80),
            Note = Cl(input.Note, 200)
        };
        _db.HrmRecOffers.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new
        {
            id = row.Id, total = row.GrossSalary + row.Benefits, message = "پیشنهاد شغلی ثبت شد."
        });
    }

    [HttpPut("offers/{id:int}")]
    public async Task<IActionResult> UpdateOffer(int id, [FromBody] OfferInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmRecOffers.FirstOrDefaultAsync(o => o.Id == id, ct);
        if (row == null) return NotFound(new { message = "پیشنهاد شغلی یافت نشد." });
        if (row.Status is "پذیرش" or "رد")
            return Conflict(new { message = "پیشنهاد تعیین‌تکلیف‌شده (" + row.Status + ") قابل ویرایش نیست." });
        if (OfferError(input) is { } err) return BadRequest(new { message = err });
        var no = input.OfferNo!.Trim();
        if (await _db.HrmRecOffers.AnyAsync(o => o.Id != id && o.OfferNo == no, ct))
            return Conflict(new { message = "پیشنهادی با این شماره ثبت شده است." });

        row.ApplicationId = input.ApplicationId; row.OfferNo = no; row.OfferDate = input.OfferDate!.Trim();
        row.PositionTitle = input.PositionTitle!.Trim(); row.GrossSalary = input.GrossSalary;
        row.Benefits = input.Benefits; row.StartDate = input.StartDate!.Trim();
        row.ExpiryDate = input.ExpiryDate!.Trim(); row.Status = Cl(input.Status, 20) ?? row.Status;
        row.RecruiterName = Cl(input.RecruiterName, 80); row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "پیشنهاد شغلی ذخیره شد.", id });
    }

    [HttpPost("offers/{id:int}/decide")]
    public async Task<IActionResult> DecideOffer(int id, [FromBody] OfferSimpleDecision input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmRecOffers.FirstOrDefaultAsync(o => o.Id == id, ct);
        if (row == null) return NotFound(new { message = "پیشنهاد شغلی یافت نشد." });
        var action = input.Decision?.Trim();
        if (action is not ("ارسال" or "پذیرش" or "رد"))
            return BadRequest(new { message = "اقدام باید «ارسال»، «پذیرش» یا «رد» باشد." });
        var date = string.IsNullOrWhiteSpace(input.Date) ? "1405/09/01" : input.Date!.Trim();
        if (!HrRecruitmentEngine.IsJalali(date))
            return BadRequest(new { message = "تاریخ اقدام باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });

        switch (action)
        {
            case "ارسال":
                if (row.Status != "پیش‌نویس")
                    return BadRequest(new { message = "فقط پیشنهاد «پیش‌نویس» قابل ارسال است (وضعیت فعلی: " + row.Status + ")." });
                row.Status = "ارسال‌شده";
                break;
            case "پذیرش":
                if (row.Status != "ارسال‌شده")
                    return BadRequest(new { message = "فقط پیشنهاد «ارسال‌شده» قابل پذیرش است (وضعیت فعلی: " + row.Status + ")." });
                row.Status = "پذیرش";
                row.DecidedDate = date;
                break;
            default:
                if (row.Status != "ارسال‌شده")
                    return BadRequest(new { message = "فقط پیشنهاد «ارسال‌شده» قابل رد است (وضعیت فعلی: " + row.Status + ")." });
                row.Status = "رد";
                row.DecidedDate = date;
                var app = await _db.HrmRecApplications.FirstOrDefaultAsync(a => a.Id == row.ApplicationId, ct);
                if (app != null)
                {
                    app.Stage = HrRecruitmentEngine.Rejected;
                    app.RejectionReason = "رد پیشنهاد شغلی";
                    app.UpdatedAt = DateTime.Now;
                }
                break;
        }
        if (!string.IsNullOrWhiteSpace(input.Note)) row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "پیشنهاد " + row.Status + ".", id, row.Status });
    }

    public sealed record OfferSimpleDecision(string? Decision, string? Date, string? Note);

    [HttpDelete("offers/{id:int}")]
    public async Task<IActionResult> DeleteOffer(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmRecOffers.FirstOrDefaultAsync(o => o.Id == id, ct);
        if (row == null) return NotFound(new { message = "پیشنهاد شغلی یافت نشد." });
        if (await _db.HrmRecHires.AnyAsync(h => h.OfferId == id, ct))
            return Conflict(new { message = "برای این پیشنهاد استخدام ثبت شده است؛ حذف مجاز نیست." });
        if (row.Status == "پذیرش")
            return Conflict(new { message = "پیشنهاد پذیرفته‌شده حذف نمی‌شود؛ ابتدا استخدام مرتبط را حذف کنید." });
        _db.HrmRecOffers.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ استخدام
    [HttpGet("hires")]
    public async Task<IActionResult> Hires(CancellationToken ct)
    {
        var rows = await (from h in _db.HrmRecHires.AsNoTracking()
                          join a in _db.HrmRecApplications.AsNoTracking() on h.ApplicationId equals a.Id
                          join c in _db.HrmRecCandidates.AsNoTracking() on a.CandidateId equals c.Id
                          join v in _db.HrmRecVacancies.AsNoTracking() on a.VacancyId equals v.Id
                          join r in _db.HrmRecRequisitions.AsNoTracking() on v.RequisitionId equals r.Id
                          select new
                          {
                              h.Id, h.ApplicationId, h.OfferId, h.PersonId, h.HireDate, h.PersonnelCode,
                              h.ContractType, h.OnboardingStatus, h.BuddyName, h.Note,
                              c.FirstName, c.LastName, c.Code, v.Title, r.RequestDate, requisitionCode = r.Code
                          }).OrderByDescending(x => x.HireDate).ThenByDescending(x => x.Id).Take(300).ToListAsync(ct);

        return Ok(new
        {
            count = rows.Count,
            onboarding = rows.Count(x => x.OnboardingStatus == "در جریان"),
            rows = rows.Select(x => new
            {
                x.Id, x.ApplicationId, x.OfferId, x.PersonId, x.HireDate, x.PersonnelCode, x.ContractType,
                x.OnboardingStatus, x.BuddyName, x.Note, x.FirstName, x.LastName, x.Title, x.RequestDate,
                requisitionCode = x.requisitionCode,
                candidateCode = x.Code,
                candidateName = x.FirstName + " " + x.LastName,
                timeToFill = HrRecruitmentEngine.TimeToFillDays(x.RequestDate, x.HireDate)
            }).ToList()
        });
    }

    public sealed record HireInput(int ApplicationId, int? OfferId, int? PersonId, string? HireDate,
        string? PersonnelCode, string? ContractType, string? OnboardingStatus, string? BuddyName, string? Note);

    private static string? HireError(HireInput i)
    {
        if (i.ApplicationId <= 0) return "انتخاب درخواست شغلی الزامی است.";
        if (string.IsNullOrWhiteSpace(i.PersonnelCode)) return "کد پرسنلی الزامی است.";
        if (!HrRecruitmentEngine.IsJalali(i.HireDate)) return "تاریخ استخدام باید به شکل ۱۴۰۵/۰۹/۰۱ باشد.";
        if (!string.IsNullOrWhiteSpace(i.ContractType) && !EmploymentTypes.Contains(i.ContractType.Trim()))
            return "نوع قرارداد باید «رسمی»، «پیمانی»، «قراردادی» یا «ساعتی» باشد.";
        if (!string.IsNullOrWhiteSpace(i.OnboardingStatus) && !OnboardingStatuses.Contains(i.OnboardingStatus.Trim()))
            return "وضعیت شروع همکاری باید «شروع نشده»، «در جریان» یا «تکمیل‌شده» باشد.";
        return null;
    }

    [HttpPost("hires")]
    public async Task<IActionResult> AddHire([FromBody] HireInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (HireError(input) is { } err) return BadRequest(new { message = err });
        var app = await _db.HrmRecApplications.FirstOrDefaultAsync(a => a.Id == input.ApplicationId, ct);
        if (app == null) return BadRequest(new { message = "درخواست شغلی انتخابی معتبر نیست." });
        if (app.Stage == HrRecruitmentEngine.Rejected)
            return Conflict(new { message = "برای درخواست ردشده نمی‌توان استخدام ثبت کرد." });
        if (await _db.HrmRecHires.AnyAsync(h => h.ApplicationId == input.ApplicationId, ct))
            return Conflict(new { message = "برای این درخواست قبلاً استخدام ثبت شده است." });

        var code = input.PersonnelCode!.Trim();
        if (await _db.HrmRecHires.AnyAsync(h => h.PersonnelCode == code, ct))
            return Conflict(new { message = "این کد پرسنلی قبلاً در استخدام‌ها ثبت شده است." });
        if (input.PersonId is int pid && !await _db.HrmEmpPersons.AnyAsync(p => p.Id == pid, ct))
            return BadRequest(new { message = "پروندهٔ پرسنلی انتخابی معتبر نیست." });

        HrmRecOffer? offer = null;
        if (input.OfferId is int oid)
        {
            offer = await _db.HrmRecOffers.AsNoTracking().FirstOrDefaultAsync(o => o.Id == oid, ct);
            if (offer == null || offer.ApplicationId != input.ApplicationId)
                return BadRequest(new { message = "پیشنهاد انتخابی به همین درخواست تعلق ندارد." });
        }
        else
        {
            offer = await _db.HrmRecOffers.AsNoTracking()
                .Where(o => o.ApplicationId == input.ApplicationId && o.Status == "پذیرش")
                .OrderByDescending(o => o.Id).FirstOrDefaultAsync(ct);
        }
        if (offer == null || offer.Status != "پذیرش")
            return Conflict(new { message = "بدون پیشنهاد «پذیرش»‌شده نمی‌توان استخدام ثبت کرد." });

        var row = new HrmRecHire
        {
            ApplicationId = input.ApplicationId, OfferId = offer.Id, PersonId = input.PersonId,
            HireDate = input.HireDate!.Trim(), PersonnelCode = code,
            ContractType = Cl(input.ContractType, 30) ?? "قراردادی",
            OnboardingStatus = Cl(input.OnboardingStatus, 20) ?? "شروع نشده",
            BuddyName = Cl(input.BuddyName, 80), Note = Cl(input.Note, 200)
        };
        _db.HrmRecHires.Add(row);

        app.Stage = "استخدام";
        app.UpdatedAt = DateTime.Now;
        var cand = await _db.HrmRecCandidates.FirstOrDefaultAsync(c => c.Id == app.CandidateId, ct);
        if (cand != null) cand.Status = "استخدام‌شده";
        await _db.SaveChangesAsync(ct);

        return StatusCode(StatusCodes.Status201Created, new
        {
            id = row.Id, message = "استخدام ثبت و کاندید به مرحلهٔ «استخدام» منتقل شد."
        });
    }

    [HttpPut("hires/{id:int}")]
    public async Task<IActionResult> UpdateHire(int id, [FromBody] HireInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmRecHires.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (row == null) return NotFound(new { message = "استخدام یافت نشد." });
        if (HireError(input) is { } err) return BadRequest(new { message = err });
        var code = input.PersonnelCode!.Trim();
        if (await _db.HrmRecHires.AnyAsync(h => h.Id != id && h.PersonnelCode == code, ct))
            return Conflict(new { message = "این کد پرسنلی قبلاً در استخدام‌ها ثبت شده است." });

        row.HireDate = input.HireDate!.Trim(); row.PersonnelCode = code;
        row.ContractType = Cl(input.ContractType, 30) ?? row.ContractType;
        row.OnboardingStatus = Cl(input.OnboardingStatus, 20) ?? row.OnboardingStatus;
        row.BuddyName = Cl(input.BuddyName, 80); row.Note = Cl(input.Note, 200);
        row.PersonId = input.PersonId;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "استخدام ذخیره شد.", id, row.OnboardingStatus });
    }

    [HttpDelete("hires/{id:int}")]
    public async Task<IActionResult> DeleteHire(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmRecHires.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (row == null) return NotFound(new { message = "استخدام یافت نشد." });
        var app = await _db.HrmRecApplications.FirstOrDefaultAsync(a => a.Id == row.ApplicationId, ct);
        if (app != null)
        {
            app.Stage = "پیشنهاد";
            app.UpdatedAt = DateTime.Now;
        }
        var cand = app == null
            ? null
            : await _db.HrmRecCandidates.FirstOrDefaultAsync(c => c.Id == app.CandidateId, ct);
        if (cand != null && cand.Status == "استخدام‌شده") cand.Status = "فعال";
        // پیشنهاد پذیرفته‌شده هم باید به «ارسال‌شده» برگردد؛ وگرنه درخواست شغلی برای همیشه قفل می‌ماند.
        var offer = await _db.HrmRecOffers.FirstOrDefaultAsync(o => o.ApplicationId == row.ApplicationId, ct);
        if (offer != null && offer.Status == "پذیرش")
        {
            offer.Status = "ارسال‌شده";
            offer.DecidedDate = null;
        }
        _db.HrmRecHires.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, message = "استخدام برگشت زده شد؛ درخواست به مرحلهٔ «پیشنهاد» و پیشنهاد به «ارسال‌شده» بازگشت." });
    }

    // ------------------------------------------------------------------ فهرست‌های کمکی
    [HttpGet("lookups")]
    public async Task<IActionResult> Lookups(CancellationToken ct)
    {
        var requisitions = await _db.HrmRecRequisitions.AsNoTracking()
            .Where(r => r.Status == "تأییدشده").OrderByDescending(r => r.Id).Take(200)
            .Select(r => new { r.Id, r.Code, r.Title, r.HeadCount }).ToListAsync(ct);
        var vacancies = await _db.HrmRecVacancies.AsNoTracking()
            .OrderByDescending(v => v.Id).Take(200)
            .Select(v => new { v.Id, v.Code, v.Title, v.Status, v.RequisitionId }).ToListAsync(ct);
        var candidates = await _db.HrmRecCandidates.AsNoTracking()
            .Where(c => c.Status == "فعال").OrderBy(c => c.LastName).Take(400)
            .Select(c => new { c.Id, c.Code, c.FirstName, c.LastName, c.Education, c.YearsExperience }).ToListAsync(ct);
        var channels = await _db.HrmRecChannels.AsNoTracking()
            .Select(c => new { c.Id, c.Code, c.Title, c.Kind, c.Cost }).ToListAsync(ct);
        var applications = await _db.HrmRecApplications.AsNoTracking()
            .OrderByDescending(a => a.Id).Take(300)
            .Select(a => new { a.Id, a.CandidateId, a.VacancyId, a.Stage, a.Score }).ToListAsync(ct);
        var orgUnits = await _db.HrmBaseOrgUnits.AsNoTracking()
            .Select(u => new { u.Id, Title = u.Name }).ToListAsync(ct);

        return Ok(new
        {
            requisitions, vacancies, candidates, channels, applications, orgUnits,
            stages = HrRecruitmentEngine.Stages,
            employmentTypes = EmploymentTypes, priorities = Priorities, requisitionStatuses = RequisitionStatuses,
            channelKinds = ChannelKinds, vacancyStatuses = VacancyStatuses, educations = Educations,
            candidateStatuses = CandidateStatuses, interviewKinds = InterviewKinds, interviewModes = InterviewModes,
            interviewResults = InterviewResults, assessmentKinds = AssessmentKinds, offerStatuses = OfferStatuses,
            onboardingStatuses = OnboardingStatuses
        });
    }

    [HttpGet("roadmap")]
    public async Task<IActionResult> Roadmap(CancellationToken ct) => Ok(await HrRoadmapService.BuildAsync(_db, ct));
}
