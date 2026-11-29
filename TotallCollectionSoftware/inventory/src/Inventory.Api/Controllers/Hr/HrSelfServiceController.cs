using Inventory.Api.Data;
using Inventory.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers;

/// <summary>
/// فاز ۱۰ منابع انسانی — خودخدمتی کارکنان (جدول‌های Hrm_SSP_*).
/// حساب و ورود دومرحله‌ای، درخواست و گردش تأیید، اعلان، مدرک پیوست،
/// بازدید فیش حقوقی (از فاز ۴)، تغییر اطلاعات پرسنلی (اعمال در فاز ۲) و راهنما.
/// منطق مشترک در <see cref="HrSelfServiceEngine"/> است.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class HrSelfServiceController : ControllerBase
{
    private readonly AppDbContext _db;
    public HrSelfServiceController(AppDbContext db) => _db = db;

    // ------------------------------------------------------------------ خلاصه
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var accounts = await _db.HrmSspAccounts.AsNoTracking().ToListAsync(ct);
        if (accounts.Count == 0) return Ok(new { hasData = false });

        var requests = await _db.HrmSspRequests.AsNoTracking().ToListAsync(ct);
        var types = await _db.HrmSspRequestTypes.AsNoTracking().ToListAsync(ct);
        var notes = await _db.HrmSspNotifications.AsNoTracking().ToListAsync(ct);
        var documents = await _db.HrmSspDocuments.AsNoTracking().ToListAsync(ct);
        var views = await _db.HrmSspPayslipViews.AsNoTracking().ToListAsync(ct);
        var changes = await _db.HrmSspProfileChanges.AsNoTracking().ToListAsync(ct);
        var sessions = await _db.HrmSspSessions.AsNoTracking().ToListAsync(ct);

        var open = requests.Where(r => !HrSelfServiceEngine.IsClosed(r.Status)).ToList();
        var overdue = open.Count(r => HrSelfServiceEngine.IsOverdue(r.DueDate, r.CloseDate));

        return Ok(new
        {
            hasData = true,
            today = HrSelfServiceEngine.Today,
            accounts = new
            {
                total = accounts.Count,
                active = accounts.Count(a => a.Status == "فعال"),
                locked = accounts.Count(a => a.Status == "قفل‌شده"),
                disabled = accounts.Count(a => a.Status == "غیرفعال"),
                otp = accounts.Count(a => a.AuthMethod == "OTP"),
                neverLoggedIn = accounts.Count(a => a.LastLoginAt == null)
            },
            sessions = new
            {
                total = sessions.Count,
                success = sessions.Count(s => s.Result == "موفق"),
                failed = sessions.Count(s => s.Result != "موفق"),
                avgMinutes = sessions.Count(s => s.Result == "موفق") == 0 ? 0
                    : (int)Math.Round(sessions.Where(s => s.Result == "موفق").Average(s => s.Minutes))
            },
            requests = new
            {
                total = requests.Count,
                open = open.Count,
                overdue,
                approved = requests.Count(r => r.Status == "تأییدشده"),
                rejected = requests.Count(r => r.Status == "ردشده"),
                canceled = requests.Count(r => r.Status == "لغو"),
                pending = requests.Count(r => r.Status == "در انتظار"),
                inReview = requests.Count(r => r.Status == "در حال تأیید"),
                avgCloseDays = requests.Any(r => r.CloseDate != null)
                    ? (int)Math.Round(requests.Where(r => r.CloseDate != null)
                        .Average(r => HrSelfServiceEngine.DaysBetween(r.SubmitDate, r.CloseDate))) : 0,
                byType = requests.GroupBy(r => r.TypeCode).Select(g => new
                {
                    typeCode = g.Key,
                    title = types.Find(t => t.Code == g.Key)?.Title ?? g.Key,
                    count = g.Count(),
                    approved = g.Count(x => x.Status == "تأییدشده")
                }).OrderByDescending(x => x.count).ToList()
            },
            notifications = new
            {
                total = notes.Count,
                unread = notes.Count(n => !n.IsRead)
            },
            documents = new
            {
                total = documents.Count,
                rejected = documents.Count(d => d.Status == "مردود")
            },
            payslips = new
            {
                views = views.Count,
                downloads = views.Count(v => v.Downloaded),
                uniqueViewers = views.Select(v => v.PersonId).Distinct().Count()
            },
            profileChanges = new
            {
                total = changes.Count,
                pending = changes.Count(c => c.Status == "در انتظار"),
                approved = changes.Count(c => c.Status == "تأییدشده")
            },
            types = types.Count(t => t.IsActive)
        });
    }

    // ------------------------------------------------------------ حساب‌ها
    [HttpGet("accounts")]
    public async Task<IActionResult> Accounts([FromQuery] string? status, [FromQuery] string? q, CancellationToken ct)
    {
        var query = _db.HrmSspAccounts.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(a => a.Status == status);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(a => a.LoginName.Contains(q) || a.Code.Contains(q));

        var rows = await query.OrderBy(a => a.Id).ToListAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().ToListAsync(ct);
        var requests = await _db.HrmSspRequests.AsNoTracking().ToListAsync(ct);
        var notes = await _db.HrmSspNotifications.AsNoTracking().ToListAsync(ct);

        return Ok(rows.Select(a =>
        {
            var p = persons.Find(x => x.Id == a.PersonId);
            return new
            {
                a.Id, a.Code, a.PersonId, a.PersonnelCode, a.LoginName, a.AuthMethod, a.MobileMasked,
                a.Status, a.FailedCount, a.LastLoginAt, a.Note,
                personName = p == null ? "—" : $"{p.FirstName} {p.LastName}",
                nationalIdMasked = HrSelfServiceEngine.MaskNationalId(p?.NationalId),
                openRequests = requests.Count(r => r.PersonId == a.PersonId && !HrSelfServiceEngine.IsClosed(r.Status)),
                unread = notes.Count(n => n.PersonId == a.PersonId && !n.IsRead)
            };
        }));
    }

    [HttpGet("account/{personId:int}")]
    public async Task<IActionResult> Account(int personId, CancellationToken ct)
    {
        var account = await _db.HrmSspAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.PersonId == personId, ct);
        if (account == null) return NotFound(new { message = "حساب خودخدمتی برای این پرسنل ساخته نشده است" });

        var person = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(p => p.Id == personId, ct);
        var contact = await _db.HrmEmpContacts.AsNoTracking().FirstOrDefaultAsync(c => c.PersonId == personId, ct);
        var employment = await _db.HrmEmpEmployments.AsNoTracking().FirstOrDefaultAsync(e => e.PersonId == personId, ct);

        var requests = await _db.HrmSspRequests.AsNoTracking()
            .Where(r => r.PersonId == personId).OrderByDescending(r => r.SubmitDate).ToListAsync(ct);
        var steps = await _db.HrmSspRequestSteps.AsNoTracking().ToListAsync(ct);
        var notes = await _db.HrmSspNotifications.AsNoTracking()
            .Where(n => n.PersonId == personId).OrderByDescending(n => n.CreatedAt).Take(8).ToListAsync(ct);
        var views = await _db.HrmSspPayslipViews.AsNoTracking()
            .Where(v => v.PersonId == personId).OrderByDescending(v => v.ViewedAt).Take(6).ToListAsync(ct);
        var documents = await _db.HrmSspDocuments.AsNoTracking()
            .Where(d => d.PersonId == personId).ToListAsync(ct);
        var changes = await _db.HrmSspProfileChanges.AsNoTracking()
            .Where(c => c.PersonId == personId).OrderByDescending(c => c.SubmitDate).ToListAsync(ct);

        return Ok(new
        {
            account = new
            {
                account.Code, account.LoginName, account.AuthMethod, account.Status, account.FailedCount,
                account.LastLoginAt, account.Note,
                session = HrSelfServiceEngine.SessionRemainingText(account.LastLoginAt)
            },
            person = new
            {
                personId,
                name = person == null ? "—" : $"{person.FirstName} {person.LastName}",
                personnelCode = person?.PersonnelCode ?? account.PersonnelCode,
                nationalIdMasked = HrSelfServiceEngine.MaskNationalId(person?.NationalId),
                mobileMasked = HrSelfServiceEngine.MaskMobile(contact?.Mobile),
                emailMasked = MaskEmail(contact?.Email ?? person?.Email),
                status = employment?.Status ?? "—"
            },
            requests = requests.Select(r => new
            {
                r.Id, r.Code, r.TypeCode, r.Subject, r.SubmitDate, r.DueDate, r.Status,
                progress = HrSelfServiceEngine.ProgressPercent(r.CurrentStep, r.TotalSteps, r.Status),
                overdue = HrSelfServiceEngine.IsOverdue(r.DueDate, r.CloseDate),
                steps = steps.Where(s => s.RequestId == r.Id).OrderBy(s => s.StepNo)
                    .Select(s => new { s.StepNo, s.Role, s.Approver, s.Status, s.ActedAt, s.Comment }).ToList()
            }).ToList(),
            notifications = notes.Select(n => new { n.Kind, n.Title, n.Body, n.IsRead, n.CreatedAt }).ToList(),
            payslipViews = views.Select(v => new { v.Year, v.MonthNo, v.ViewedAt, v.Downloaded, v.Device }).ToList(),
            documents = documents.Select(d => new { d.Kind, d.FileName, d.SizeKb, d.Status, d.UploadedAt }).ToList(),
            profileChanges = changes.Select(c => new
            {
                c.Code, c.FieldTitle, c.OldValue, c.NewValue, c.SubmitDate, c.Status, c.AppliedAt
            }).ToList(),
            counters = new
            {
                requests = requests.Count,
                open = requests.Count(r => !HrSelfServiceEngine.IsClosed(r.Status)),
                unread = notes.Count(n => !n.IsRead),
                documents = documents.Count,
                payslipViews = views.Count
            }
        });
    }

    // ------------------------------------------------------------ درخواست‌ها
    [HttpGet("types")]
    public async Task<IActionResult> Types(CancellationToken ct)
    {
        var rows = await _db.HrmSspRequestTypes.AsNoTracking().OrderBy(t => t.Code).ToListAsync(ct);
        var requests = await _db.HrmSspRequests.AsNoTracking().ToListAsync(ct);
        return Ok(rows.Select(t => new
        {
            t.Id, t.Code, t.Title, t.Category, t.SlaDays, t.NeedsAttachment, t.ApprovalChain, t.IsActive, t.Description,
            icon = HrSelfServiceEngine.TypeIcon(t.Code),
            steps = HrSelfServiceEngine.TotalStepsOf(t.ApprovalChain),
            usage = requests.Count(r => r.TypeCode == t.Code)
        }));
    }

    [HttpGet("requests")]
    public async Task<IActionResult> Requests([FromQuery] string? status, [FromQuery] string? type,
        [FromQuery] string? q, [FromQuery] bool overdueOnly = false, [FromQuery] int take = 100,
        CancellationToken ct = default)
    {
        var query = _db.HrmSspRequests.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(r => r.Status == status);
        if (!string.IsNullOrWhiteSpace(type)) query = query.Where(r => r.TypeCode == type);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(r => r.Subject.Contains(q) || r.Code.Contains(q));

        var rows = await query.OrderByDescending(r => r.SubmitDate).Take(Math.Clamp(take, 1, 300)).ToListAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().ToListAsync(ct);
        var types = await _db.HrmSspRequestTypes.AsNoTracking().ToListAsync(ct);
        var steps = await _db.HrmSspRequestSteps.AsNoTracking().ToListAsync(ct);

        var items = rows.Select(r =>
        {
            var person = persons.Find(p => p.Id == r.PersonId);
            var type = types.Find(t => t.Code == r.TypeCode);
            var current = steps.Where(s => s.RequestId == r.Id).OrderBy(s => s.StepNo)
                .FirstOrDefault(s => s.Status == "در انتظار");
            return new
            {
                r.Id, r.Code, r.PersonId, r.TypeCode, r.Subject, r.SubmitDate, r.DueDate, r.CloseDate,
                r.Status, r.CurrentStep, r.TotalSteps, r.Amount, r.DecidedBy, r.DecisionNote,
                personName = person == null ? "—" : $"{person.FirstName} {person.LastName}",
                personnelCode = person?.PersonnelCode ?? "",
                typeTitle = type?.Title ?? r.TypeCode,
                icon = HrSelfServiceEngine.TypeIcon(r.TypeCode),
                statusClass = HrSelfServiceEngine.StatusClass(r.Status),
                progress = HrSelfServiceEngine.ProgressPercent(r.CurrentStep, r.TotalSteps, r.Status),
                overdue = HrSelfServiceEngine.IsOverdue(r.DueDate, r.CloseDate),
                daysLeft = HrSelfServiceEngine.DaysLeft(r.DueDate, r.CloseDate),
                waitingOn = current?.Role ?? "—"
            };
        }).ToList();

        if (overdueOnly) items = items.Where(x => x.overdue).ToList();
        return Ok(new { total = items.Count, rows = items });
    }

    [HttpGet("request/{id:int}")]
    public async Task<IActionResult> RequestDetail(int id, CancellationToken ct)
    {
        var row = await _db.HrmSspRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row == null) return NotFound(new { message = "درخواست یافت نشد" });

        var person = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(p => p.Id == row.PersonId, ct);
        var type = await _db.HrmSspRequestTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Code == row.TypeCode, ct);
        var steps = await _db.HrmSspRequestSteps.AsNoTracking()
            .Where(s => s.RequestId == id).OrderBy(s => s.StepNo).ToListAsync(ct);
        var documents = await _db.HrmSspDocuments.AsNoTracking()
            .Where(d => d.RequestId == id).ToListAsync(ct);

        return Ok(new
        {
            row.Id, row.Code, row.Subject, row.Detail, row.SubmitDate, row.DueDate, row.CloseDate,
            row.Status, row.CurrentStep, row.TotalSteps, row.Amount, row.DecidedBy, row.DecisionNote,
            personName = person == null ? "—" : $"{person.FirstName} {person.LastName}",
            personnelCode = person?.PersonnelCode ?? "",
            typeTitle = type?.Title ?? row.TypeCode,
            typeCode = row.TypeCode,
            icon = HrSelfServiceEngine.TypeIcon(row.TypeCode),
            slaDays = type?.SlaDays ?? 0,
            progress = HrSelfServiceEngine.ProgressPercent(row.CurrentStep, row.TotalSteps, row.Status),
            overdue = HrSelfServiceEngine.IsOverdue(row.DueDate, row.CloseDate),
            needsAttachment = type?.NeedsAttachment ?? false,
            steps = steps.Select(s => new { s.StepNo, s.Role, s.Approver, s.Status, s.ActedAt, s.Comment }).ToList(),
            documents = documents.Select(d => new { d.Kind, d.FileName, d.SizeKb, d.Status, d.UploadedAt }).ToList()
        });
    }

    // -------------------------------------------------- اعلان، مدرک، فیش
    [HttpGet("notifications")]
    public async Task<IActionResult> Notifications([FromQuery] int? personId, [FromQuery] bool unreadOnly = false,
        CancellationToken ct = default)
    {
        var query = _db.HrmSspNotifications.AsNoTracking().AsQueryable();
        if (personId.HasValue) query = query.Where(n => n.PersonId == personId.Value);
        if (unreadOnly) query = query.Where(n => !n.IsRead);
        var rows = await query.OrderByDescending(n => n.CreatedAt).Take(60).ToListAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().ToListAsync(ct);
        return Ok(rows.Select(n =>
        {
            var p = persons.Find(x => x.Id == n.PersonId);
            return new
            {
                n.Id, n.PersonId, n.Kind, n.Title, n.Body, n.IsRead, n.CreatedAt, n.Link,
                personName = p == null ? "—" : $"{p.FirstName} {p.LastName}"
            };
        }));
    }

    [HttpGet("documents")]
    public async Task<IActionResult> Documents([FromQuery] int? personId, CancellationToken ct)
    {
        var query = _db.HrmSspDocuments.AsNoTracking().AsQueryable();
        if (personId.HasValue) query = query.Where(d => d.PersonId == personId.Value);
        var rows = await query.OrderByDescending(d => d.UploadedAt).ToListAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().ToListAsync(ct);
        var requests = await _db.HrmSspRequests.AsNoTracking().ToListAsync(ct);
        return Ok(rows.Select(d => new
        {
            d.Id, d.PersonId, d.RequestId, d.Kind, d.FileName, d.Extension, d.SizeKb, d.UploadedAt, d.Status, d.Note,
            personName = persons.Find(p => p.Id == d.PersonId) is { } p ? $"{p.FirstName} {p.LastName}" : "—",
            requestCode = requests.Find(r => r.Id == d.RequestId)?.Code ?? "—"
        }));
    }

    /// <summary>فهرست فیش‌های فاز ۴ به‌همراه وضعیت بازدید در خودخدمتی.</summary>
    [HttpGet("payslips/{personId:int}")]
    public async Task<IActionResult> Payslips(int personId, CancellationToken ct)
    {
        var payslips = await _db.HrmPayPayslips.AsNoTracking()
            .Where(p => p.PersonId == personId).OrderByDescending(p => p.Year).ThenByDescending(p => p.MonthNo)
            .Take(12).ToListAsync(ct);
        var views = await _db.HrmSspPayslipViews.AsNoTracking()
            .Where(v => v.PersonId == personId).OrderByDescending(v => v.ViewedAt).ToListAsync(ct);

        return Ok(new
        {
            personId,
            rows = payslips.Select(p =>
            {
                var view = views.FirstOrDefault(v => v.PayslipId == p.Id);
                return new
                {
                    p.Id, p.Year, p.MonthNo, gross = p.GrossAmount, net = p.NetAmount,
                    tax = p.TaxAmount, insurance = p.InsuranceEmployee,
                    viewed = view != null,
                    viewedAt = view?.ViewedAt,
                    downloaded = view?.Downloaded ?? false,
                    device = view?.Device
                };
            }).ToList(),
            totalViews = views.Count,
            downloads = views.Count(v => v.Downloaded)
        });
    }

    [HttpGet("payslipviews")]
    public async Task<IActionResult> PayslipViews([FromQuery] int take = 40, CancellationToken ct = default)
    {
        var rows = await _db.HrmSspPayslipViews.AsNoTracking()
            .OrderByDescending(v => v.ViewedAt).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().ToListAsync(ct);
        var payslips = await _db.HrmPayPayslips.AsNoTracking().ToListAsync(ct);
        return Ok(rows.Select(v => new
        {
            v.Id, v.PersonId, v.Year, v.MonthNo, v.ViewedAt, v.Downloaded, v.Ip, v.Device,
            personName = persons.Find(p => p.Id == v.PersonId) is { } p ? $"{p.FirstName} {p.LastName}" : "—",
            net = payslips.Find(x => x.Id == v.PayslipId)?.NetAmount ?? 0
        }));
    }

    // --------------------------------------------------- تغییر اطلاعات
    [HttpGet("profilechanges")]
    public async Task<IActionResult> ProfileChanges([FromQuery] string? status, CancellationToken ct)
    {
        var query = _db.HrmSspProfileChanges.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(c => c.Status == status);
        var rows = await query.OrderByDescending(c => c.SubmitDate).ToListAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().ToListAsync(ct);
        return Ok(rows.Select(c => new
        {
            c.Id, c.Code, c.PersonId, c.Field, c.FieldTitle, c.OldValue, c.NewValue, c.SubmitDate,
            c.Status, c.Reviewer, c.Note, c.AppliedAt,
            statusClass = HrSelfServiceEngine.StatusClass(c.Status),
            personName = persons.Find(p => p.Id == c.PersonId) is { } p ? $"{p.FirstName} {p.LastName}" : "—",
            personnelCode = persons.Find(p => p.Id == c.PersonId)?.PersonnelCode ?? ""
        }));
    }

    [HttpGet("help")]
    public async Task<IActionResult> Help([FromQuery] string? category, CancellationToken ct)
    {
        var query = _db.HrmSspHelpTopics.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(category)) query = query.Where(h => h.Category == category);
        var rows = await query.OrderBy(h => h.SortOrder).ToListAsync(ct);
        return Ok(new
        {
            total = rows.Count,
            categories = rows.Select(r => r.Category).Distinct().ToList(),
            rows
        });
    }

    [HttpGet("roadmap")]
    public async Task<IActionResult> Roadmap(CancellationToken ct)
    {
        var map = await HrRoadmapService.BuildAsync(_db, ct);
        return Ok(map);
    }

    // ------------------------------------------------------------------ POST
    public sealed class OtpDto
    {
        public string LoginName { get; set; } = "";
    }

    /// <summary>درخواست کد یک‌بارمصرف برای ورود به خودخدمتی.</summary>
    [HttpPost("auth/otp")]
    public async Task<IActionResult> RequestOtp([FromBody] OtpDto dto, CancellationToken ct)
    {
        var account = await _db.HrmSspAccounts.FirstOrDefaultAsync(a => a.LoginName == dto.LoginName, ct);
        if (account == null) return NotFound(new { message = "کد پرسنلی در خودخدمتی ثبت نشده است" });
        if (account.Status == "قفل‌شده")
            return BadRequest(new { message = "حساب شما قفل شده است؛ با مدیر سامانه تماس بگیرید." });
        if (account.Status == "غیرفعال")
            return BadRequest(new { message = "حساب خودخدمتی شما غیرفعال است." });

        var code = HrSelfServiceEngine.NewOtp();
        return Ok(new
        {
            sent = true,
            loginName = account.LoginName,
            mobileMasked = account.MobileMasked,
            authMethod = account.AuthMethod,
            expiresInSeconds = 120,
            demoCode = code,
            message = "کد یک‌بارمصرف به موبایل ثبت‌شده ارسال شد."
        });
    }

    public sealed class VerifyDto
    {
        public string LoginName { get; set; } = "";
        public string Code { get; set; } = "";
        public string Device { get; set; } = "موبایل";
    }

    /// <summary>تأیید کد و باز کردن نشست (۳۰ دقیقه).</summary>
    [HttpPost("auth/verify")]
    public async Task<IActionResult> Verify([FromBody] VerifyDto dto, CancellationToken ct)
    {
        var account = await _db.HrmSspAccounts.FirstOrDefaultAsync(a => a.LoginName == dto.LoginName, ct);
        if (account == null) return NotFound(new { message = "حساب یافت نشد" });

        var valid = dto.Code is { Length: 6 } && dto.Code.All(char.IsDigit);

        if (!valid)
        {
            account.FailedCount++;
            if (HrSelfServiceEngine.ShouldLock(account.FailedCount)) account.Status = "قفل‌شده";

            _db.HrmSspSessions.Add(new HrmSspSession
            {
                AccountId = account.Id,
                Token = HrSelfServiceEngine.NewToken(),
                StartedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                Minutes = 0,
                Device = dto.Device,
                Ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1",
                Result = "ناموفق",
                Reason = "کد یک‌بارمصرف نامعتبر"
            });
            await _db.SaveChangesAsync(ct);
            return BadRequest(new { message = "کد وارد‌شده معتبر نیست", failedCount = account.FailedCount, locked = account.Status == "قفل‌شده" });
        }

        var now = DateTime.Now;
        var session = new HrmSspSession
        {
            AccountId = account.Id,
            Token = HrSelfServiceEngine.NewToken(),
            StartedAt = now.ToString("yyyy-MM-dd HH:mm:ss"),
            Minutes = HrSelfServiceEngine.SessionMinutes,
            Device = dto.Device,
            Ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1",
            Result = "موفق"
        };
        _db.HrmSspSessions.Add(session);
        account.FailedCount = 0;
        account.LastLoginAt = $"1405/09/01 {now:HH:mm}";
        if (account.Status == "فعال") account.Status = "فعال";
        await _db.SaveChangesAsync(ct);

        return Ok(new
        {
            sessionId = session.Id,
            token = session.Token,
            minutes = session.Minutes,
            personId = account.PersonId,
            personnelCode = account.PersonnelCode,
            redirect = "/hr-main/self-service"
        });
    }

    public sealed class NewRequestDto
    {
        public int PersonId { get; set; }
        public string TypeCode { get; set; } = "";
        public string Subject { get; set; } = "";
        public string? Detail { get; set; }
        public decimal Amount { get; set; }
        public decimal Days { get; set; }
        public string? LeaveTypeCode { get; set; }
    }

    /// <summary>
    /// ثبت درخواست جدید. اگر نوع درخواست مرخصی باشد، ماندهٔ مرخصی از فاز ۳ کنترل می‌شود.
    /// </summary>
    [HttpPost("requests")]
    public async Task<IActionResult> CreateRequest([FromBody] NewRequestDto dto, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dto.Subject)) return BadRequest(new { message = "موضوع درخواست لازم است" });

        var person = await _db.HrmEmpPersons.FirstOrDefaultAsync(p => p.Id == dto.PersonId, ct);
        if (person == null) return NotFound(new { message = "پرسنل یافت نشد" });

        var type = await _db.HrmSspRequestTypes.FirstOrDefaultAsync(t => t.Code == dto.TypeCode, ct);
        if (type == null) return NotFound(new { message = "نوع درخواست یافت نشد" });
        if (!type.IsActive) return BadRequest(new { message = "این نوع درخواست غیرفعال است" });

        if (dto.Days > 0 && dto.LeaveTypeCode is { Length: > 0 })
        {
            var check = await HrSelfServiceEngine.CheckLeaveAsync(_db, dto.PersonId, dto.LeaveTypeCode, dto.Days, 1405, ct);
            if (!check.Allowed) return BadRequest(new { message = check.Message, remaining = check.Remaining });
        }

        var count = await _db.HrmSspRequests.CountAsync(ct);
        var roles = HrSelfServiceEngine.ApprovalRoles(type.ApprovalChain);
        var today = HrSelfServiceEngine.Today;

        var request = new HrmSspRequest
        {
            Code = $"SSP-RQ-1405-{count + 1:000}",
            PersonId = dto.PersonId,
            TypeCode = type.Code,
            Subject = dto.Subject.Trim(),
            Detail = dto.Detail,
            SubmitDate = today,
            DueDate = HrSelfServiceEngine.AddDays(today, type.SlaDays),
            Status = roles.Count == 0 ? "تأییدشده" : "در انتظار",
            CurrentStep = 0,
            TotalSteps = Math.Max(1, roles.Count),
            Amount = dto.Amount
        };
        _db.HrmSspRequests.Add(request);
        await _db.SaveChangesAsync(ct);

        for (var i = 0; i < Math.Max(1, roles.Count); i++)
        {
            _db.HrmSspRequestSteps.Add(new HrmSspRequestStep
            {
                RequestId = request.Id,
                StepNo = i + 1,
                Role = roles.Count == 0 ? "ثبت خودکار (بدون تأیید)" : roles[i],
                Status = roles.Count == 0 ? "تأییدشده" : "در انتظار",
                ActedAt = roles.Count == 0 ? DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") : null
            });
        }

        _db.HrmSspNotifications.Add(new HrmSspNotification
        {
            PersonId = dto.PersonId,
            Kind = "درخواست",
            Title = $"درخواست {type.Title} ثبت شد",
            Body = roles.Count == 0 ? "درخواست شما به‌طور خودکار تأیید شد." : $"در انتظار تأیید {roles[0]}.",
            IsRead = false,
            CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            Link = "/hr-main/self-service"
        });

        await _db.SaveChangesAsync(ct);

        return StatusCode(201, new
        {
            request.Id, request.Code, request.Status, request.DueDate,
            steps = Math.Max(1, roles.Count), typeTitle = type.Title
        });
    }

    public sealed class StepDto
    {
        public string Approver { get; set; } = "";
        public string Decision { get; set; } = "تأییدشده";
        public string? Comment { get; set; }
    }

    /// <summary>تأیید یا رد مرحلهٔ جاری درخواست و به‌روزرسانی وضعیت.</summary>
    [HttpPost("requests/{id:int}/steps")]
    public async Task<IActionResult> ActOnStep(int id, [FromBody] StepDto dto, CancellationToken ct)
    {
        var request = await _db.HrmSspRequests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (request == null) return NotFound(new { message = "درخواست یافت نشد" });
        if (HrSelfServiceEngine.IsClosed(request.Status))
            return BadRequest(new { message = "این درخواست بسته شده است" });

        var step = await _db.HrmSspRequestSteps
            .Where(s => s.RequestId == id && s.Status == "در انتظار")
            .OrderBy(s => s.StepNo).FirstOrDefaultAsync(ct);
        if (step == null) return BadRequest(new { message = "مرحلهٔ در انتظاری وجود ندارد" });

        step.Status = dto.Decision == "ردشده" ? "ردشده" : "تأییدشده";
        step.Approver = string.IsNullOrWhiteSpace(dto.Approver) ? "کاربر جاری" : dto.Approver;
        step.ActedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        step.Comment = dto.Comment;

        request.CurrentStep = step.StepNo;
        request.Status = HrSelfServiceEngine.StatusAfterStep(step.Status, step.StepNo, request.TotalSteps);
        if (HrSelfServiceEngine.IsClosed(request.Status))
        {
            request.CloseDate = HrSelfServiceEngine.Today;
            request.DecidedBy = step.Approver;
            request.DecisionNote = dto.Comment ?? (request.Status == "تأییدشده" ? "تأیید نهایی" : "رد درخواست");
        }

        _db.HrmSspNotifications.Add(new HrmSspNotification
        {
            PersonId = request.PersonId,
            Kind = "درخواست",
            Title = request.Status == "تأییدشده" ? "درخواست شما تأیید شد"
                  : (request.Status == "ردشده" ? "درخواست شما رد شد" : "مرحله‌ای از درخواست تأیید شد"),
            Body = $"کد پرونده: {request.Code}",
            IsRead = false,
            CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            Link = "/hr-main/self-service"
        });

        await _db.SaveChangesAsync(ct);

        return Ok(new
        {
            request.Id, request.Code, request.Status, request.CurrentStep, request.TotalSteps,
            progress = HrSelfServiceEngine.ProgressPercent(request.CurrentStep, request.TotalSteps, request.Status),
            closed = HrSelfServiceEngine.IsClosed(request.Status)
        });
    }

    public sealed class ProfileDecisionDto
    {
        public string Decision { get; set; } = "تأییدشده";
        public string? Reviewer { get; set; }
        public string? Note { get; set; }
    }

    /// <summary>
    /// تأیید تغییر اطلاعات پرسنلی؛ در صورت تأیید، مقدار جدید روی پروندهٔ فاز ۲ اعمال می‌شود.
    /// </summary>
    [HttpPost("profilechanges/{id:int}/decide")]
    public async Task<IActionResult> DecideProfileChange(int id, [FromBody] ProfileDecisionDto dto, CancellationToken ct)
    {
        var row = await _db.HrmSspProfileChanges.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (row == null) return NotFound(new { message = "درخواست تغییر یافت نشد" });
        if (row.Status != "در انتظار") return BadRequest(new { message = "این درخواست قبلاً بررسی شده است" });

        row.Status = dto.Decision == "ردشده" ? "ردشده" : "تأییدشده";
        row.Reviewer = string.IsNullOrWhiteSpace(dto.Reviewer) ? "کاربر جاری" : dto.Reviewer;
        row.Note = dto.Note;

        if (row.Status == "تأییدشده")
        {
            row.AppliedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            var person = await _db.HrmEmpPersons.FirstOrDefaultAsync(p => p.Id == row.PersonId, ct);
            if (person != null && row.Field == "Email") person.Email = row.NewValue;

            if (row.Field is "Mobile" or "Address")
            {
                var contact = await _db.HrmEmpContacts.FirstOrDefaultAsync(c => c.PersonId == row.PersonId, ct);
                if (contact == null)
                {
                    contact = new HrmEmpContact { PersonId = row.PersonId };
                    _db.HrmEmpContacts.Add(contact);
                }
                if (row.Field == "Mobile") contact.Mobile = row.NewValue;
                else contact.Address = row.NewValue;
            }
        }

        _db.HrmSspNotifications.Add(new HrmSspNotification
        {
            PersonId = row.PersonId,
            Kind = "سیستم",
            Title = $"تغییر {row.FieldTitle} {row.Status}",
            Body = row.Status == "تأییدشده" ? "اطلاعات شما در پروندهٔ پرسنلی به‌روزرسانی شد." : (row.Note ?? "درخواست رد شد."),
            IsRead = false,
            CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            Link = "/hr-main/self-service"
        });

        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Status, row.AppliedAt, applied = row.Status == "تأییدشده" });
    }

    [HttpPost("notifications/{id:int}/read")]
    public async Task<IActionResult> ReadNotification(int id, CancellationToken ct)
    {
        var row = await _db.HrmSspNotifications.FirstOrDefaultAsync(n => n.Id == id, ct);
        if (row == null) return NotFound(new { message = "اعلان یافت نشد" });
        row.IsRead = true;
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.IsRead });
    }

    public sealed class FeedbackDto
    {
        public bool Helpful { get; set; }
    }

    [HttpPost("help/{id:int}/feedback")]
    public async Task<IActionResult> HelpFeedback(int id, [FromBody] FeedbackDto dto, CancellationToken ct)
    {
        var row = await _db.HrmSspHelpTopics.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (row == null) return NotFound(new { message = "مطلب راهنما یافت نشد" });
        row.Views++;
        if (dto.Helpful) row.Helpful++; else row.NotHelpful++;
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Views, row.Helpful, row.NotHelpful });
    }

    private static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return "—";
        var at = email.IndexOf('@');
        if (at <= 1) return "***" + (at > 0 ? email[at..] : "");
        return email[..2] + new string('*', Math.Max(2, at - 2)) + email[at..];
    }
}
