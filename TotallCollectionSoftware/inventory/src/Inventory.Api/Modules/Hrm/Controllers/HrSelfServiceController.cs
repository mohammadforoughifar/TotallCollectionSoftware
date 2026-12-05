using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Inventory.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// فاز ۱۰ منابع انسانی — خودخدمتی کارکنان (جدول‌های Hrm_SSP_*).
/// حساب و ورود دومرحله‌ای، درخواست و گردش تأیید، اعلان، مدرک پیوست،
/// بازدید فیش حقوقی (از فاز ۴)، تغییر اطلاعات پرسنلی (اعمال در فاز ۲) و راهنما.
/// منطق مشترک در <see cref="HrSelfServiceEngine"/> است.
/// </summary>
[ApiController]
[Route("api/hrm/[controller]")]
public class HrSelfServiceController : HrmControllerBase
{
    public HrSelfServiceController(HrmDbContext db, AppDbContext rbacDb) : base(db, rbacDb) { }

    private Task<IActionResult?> DenyWriteAsync(string action) => DenyHrmWriteAsync("SelfService", action);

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

        var code = HrSelfServiceEngine.IssueOtp(account.LoginName);
        var isDev = HttpContext.RequestServices.GetService<IWebHostEnvironment>()?.IsDevelopment() == true;
        return Ok(new
        {
            sent = true,
            loginName = account.LoginName,
            mobileMasked = account.MobileMasked,
            authMethod = account.AuthMethod,
            expiresInSeconds = HrSelfServiceEngine.OtpTtlSeconds,
            // کد آزمایشی فقط در محیط توسعه (Development) برگردانده می‌شود و در محیط عملیاتی افشا نمی‌شود
            demoCode = isDev ? code : (string?)null,
            message = "کد یک‌بارمصرف امن تولید و به موبایل ثبت‌شده ارسال شد."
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
        if (account.Status == "قفل‌شده")
            return BadRequest(new { message = "حساب شما قفل شده است؛ با مدیر سامانه تماس بگیرید.", locked = true });
        if (account.Status == "غیرفعال")
            return BadRequest(new { message = "حساب خودخدمتی شما غیرفعال است." });

        var valid = HrSelfServiceEngine.VerifyAndConsumeOtp(account.LoginName, dto.Code);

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
        account.LastLoginAt = HrmPersianCalendar.TodayTime();
        if (account.Status == "فعال") account.Status = "فعال";
        await _db.SaveChangesAsync(ct);

        return Ok(new
        {
            sessionId = session.Id,
            token = session.Token,
            minutes = session.Minutes,
            personId = account.PersonId,
            personnelCode = account.PersonnelCode,
            redirect = "/hrm/self-service"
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
        if (await DenyWriteAsync("Create") is { } deny) return deny;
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
            Link = "/hrm/self-service"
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
        if (await DenyWriteAsync("Update") is { } deny) return deny;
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
            Link = "/hrm/self-service"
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
        if (await DenyWriteAsync("Update") is { } deny) return deny;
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
            Link = "/hrm/self-service"
        });

        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id, row.Status, row.AppliedAt, applied = row.Status == "تأییدشده" });
    }

    [HttpPost("notifications/{id:int}/read")]
    public async Task<IActionResult> ReadNotification(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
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
        if (await DenyWriteAsync("Update") is { } deny) return deny;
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

    // =========================================================================
    // پنل حضور و غیاب مکانی (Geofence + سلفی موبایل/وب‌کم) و مرخصی ساعتی/روزانهٔ کارمند جاری
    // هر کارمند با همان نام کاربری سیستم وارد می‌شود و فقط برای خودش ثبت می‌کند.
    // =========================================================================

    private string ResolveUploadsRoot()
    {
        var fs = HttpContext.RequestServices.GetService<FileStore>();
        if (fs != null && !string.IsNullOrWhiteSpace(fs.RootPath)) return fs.RootPath;
        var env = HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>();
        return Path.Combine(env.ContentRootPath, "wwwroot", "uploads");
    }

    private string ResolveClientIp()
    {
        var fwd = Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(fwd)) return fwd.Split(',')[0].Trim();
        return HttpContext.Connection.RemoteIpAddress?.ToString() ?? "";
    }

    private async Task<bool> IsHrmManagerAsync()
        => User.IsInRole("Admin")
        || await HasAsync(HrmModule, "Manage")
        || await HasAsync(HrmModule, "Attendance");

    /// <summary>بارگذاری کامل پنل تردد و مرخصی کارمند لاگین‌شده.</summary>
    [HttpGet("my-portal")]
    public async Task<IActionResult> MyPortal(CancellationToken ct)
    {
        var isManager = await IsHrmManagerAsync();
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        var nowIran = HrmPersianCalendar.NowIran();
        var today = HrmPersianCalendar.Format(nowIran);
        var curYear = HrmPersianCalendar.CurrentYear();

        if (me == null)
        {
            var personsForLink = isManager
                ? await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive)
                    .OrderBy(p => p.LastName).ThenBy(p => p.FirstName)
                    .Select(p => new { p.Id, p.PersonnelCode, FullName = p.FirstName + " " + p.LastName })
                    .ToListAsync(ct)
                : null;
            return Ok(new
            {
                linked = false,
                username = MyUsername,
                isManager,
                serverDate = today,
                serverTime = nowIran.ToString("HH:mm"),
                personsForLink
            });
        }

        var emp = await _db.HrmEmpEmployments.AsNoTracking()
            .Where(e => e.PersonId == me.Id)
            .OrderByDescending(e => e.Id)
            .FirstOrDefaultAsync(ct);

        string? unitName = null;
        if (emp?.OrgUnitId is > 0)
        {
            unitName = await _db.HrmBaseOrgUnits.AsNoTracking()
                .Where(u => u.Id == emp.OrgUnitId.Value)
                .Select(u => u.Name).FirstOrDefaultAsync(ct);
        }

        var empOrgUnitId = emp?.OrgUnitId;
        var zones = await _db.HrmAttGeofences.AsNoTracking()
            .Where(z => z.IsActive && (z.OrgUnitId == null || z.OrgUnitId == 0 || (empOrgUnitId != null && z.OrgUnitId == empOrgUnitId)))
            .OrderBy(z => z.Title)
            .Select(z => new
            {
                z.Id, z.Code, z.Title, z.Address, z.Latitude, z.Longitude,
                z.RadiusMeters, z.RequireSelfie, z.OutsidePolicy
            })
            .ToListAsync(ct);

        var myPunches = await _db.HrmAttPunches.AsNoTracking()
            .Where(p => p.PersonId == me.Id)
            .OrderByDescending(p => p.WorkDate).ThenByDescending(p => p.PunchTime).ThenByDescending(p => p.Id)
            .Take(35)
            .Select(p => new
            {
                p.Id, p.WorkDate, p.PunchTime, p.Kind, p.Source,
                p.Latitude, p.Longitude, p.AccuracyMeters,
                p.GeofenceTitle, p.DistanceMeters, p.IsOutsideGeofence,
                ApprovalStatus = p.ApprovalStatus ?? "تأیید",
                p.RiskFlag, p.Note,
                HasSelfie = !string.IsNullOrWhiteSpace(p.SelfiePath)
            })
            .ToListAsync(ct);

        var todayPunches = myPunches.Where(p => p.WorkDate == today).OrderBy(p => p.PunchTime).ToList();
        var lastToday = todayPunches.LastOrDefault();
        var suggestedKind = lastToday?.Kind == "ورود" ? "خروج" : "ورود";

        var leaveTypes = await _db.HrmAttLeaveTypes.AsNoTracking()
            .OrderBy(t => t.Id)
            .Select(t => new { t.Code, t.Title, t.IsPaid, t.AnnualQuotaDays, t.MaxPerRequestDays, t.ColorHex })
            .ToListAsync(ct);

        var balances = await _db.HrmAttLeaveBalances.AsNoTracking()
            .Where(b => b.PersonId == me.Id && b.Year == curYear)
            .ToListAsync(ct);

        var myLeaves = await _db.HrmAttLeaveRequests.AsNoTracking()
            .Where(l => l.PersonId == me.Id)
            .OrderByDescending(l => l.CreatedAt).ThenByDescending(l => l.Id)
            .Take(30)
            .Select(l => new
            {
                l.Id, l.LeaveTypeCode, l.FromDate, l.ToDate, l.Days,
                l.IsHourly, l.FromTime, l.ToTime, l.DurationMinutes,
                l.Reason, l.Status, l.ApproverName
            })
            .ToListAsync(ct);

        var personsForLinkOpt = isManager
            ? await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive)
                .OrderBy(p => p.LastName).ThenBy(p => p.FirstName)
                .Select(p => new { p.Id, p.PersonnelCode, FullName = p.FirstName + " " + p.LastName })
                .ToListAsync(ct)
            : null;

        return Ok(new
        {
            linked = true,
            username = MyUsername,
            isManager,
            serverDate = today,
            serverTime = nowIran.ToString("HH:mm"),
            person = new
            {
                me.Id, me.PersonnelCode, me.FirstName, me.LastName,
                FullName = $"{me.FirstName} {me.LastName}".Trim(),
                UnitName = unitName ?? "سازمان",
                OrgUnitId = emp?.OrgUnitId
            },
            suggestedKind,
            todayPunches,
            zones,
            myPunches,
            leaveTypes,
            balances,
            myLeaves,
            personsForLink = personsForLinkOpt
        });
    }

    public sealed record LinkUserInput(int PersonId, string? Username);

    /// <summary>اتصال نام کاربری سیستم به یک پرسنل HRM (فقط مدیران HRM/Admin).</summary>
    [HttpPost("link-user")]
    public async Task<IActionResult> LinkCurrentUser([FromBody] LinkUserInput input, CancellationToken ct)
    {
        if (!await IsHrmManagerAsync())
            return Forbid();
        var person = await _db.HrmEmpPersons.FirstOrDefaultAsync(p => p.Id == input.PersonId, ct);
        if (person == null) return NotFound(new { message = "پرسنل یافت نشد." });

        var targetUser = string.IsNullOrWhiteSpace(input.Username) ? MyUsername : input.Username.Trim();
        if (string.IsNullOrWhiteSpace(targetUser))
            return BadRequest(new { message = "نام کاربری معتبر نیست." });

        var existing = await _db.HrmSspAccounts.FirstOrDefaultAsync(a => a.PersonId == person.Id, ct);
        if (existing == null)
        {
            var count = await _db.HrmSspAccounts.CountAsync(ct);
            existing = new HrmSspAccount
            {
                Code = $"SSP-{1001 + count}",
                PersonId = person.Id,
                PersonnelCode = person.PersonnelCode,
                LoginName = targetUser,
                AuthMethod = "نام کاربری سیستم",
                MobileMasked = "—",
                Status = "فعال",
                CreatedAt = HrmPersianCalendar.TodayTime()
            };
            _db.HrmSspAccounts.Add(existing);
        }
        else
        {
            existing.LoginName = targetUser;
            existing.Status = "فعال";
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { linked = true, personId = person.Id, loginName = targetUser });
    }

    public sealed record MyPunchInput(
        string? Kind,
        double? Latitude,
        double? Longitude,
        double? AccuracyMeters,
        string? SelfieBase64,
        string? DeviceInfo,
        string? Note,
        bool HasCamera = true);

    private bool IsMobileRequest(string? deviceInfo)
    {
        var ua = Request.Headers.UserAgent.ToString();
        var combined = $"{ua} {deviceInfo}";
        return combined.Contains("Android", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("iPhone", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("iPad", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Mobile", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("موبایل", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// ثبت ورود یا خروج توسط خود کارمند لاگین‌شده همراه با بررسی محدودهٔ جغرافیایی روی نقشه (Geofence)
    /// و ذخیرهٔ عکس سلفی زنده (موبایل و وب‌کم دسکتاپ).
    /// اگر خارج از محدوده باشد (در سیاست AllowWithFlag)، با برچسب «خارج از محدوده / نیازمند تأیید مدیر» ثبت می‌شود.
    /// </summary>
    [HttpPost("my-punch")]
    public async Task<IActionResult> SubmitMyPunch([FromBody] MyPunchInput input, CancellationToken ct)
    {
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null)
            return BadRequest(new { message = $"حساب کاربری «{MyUsername}» هنوز به پروندهٔ پرسنلی HRM متصل نشده است. از مدیر منابع انسانی بخواهید اتصال را انجام دهد." });

        var kind = input.Kind?.Trim() == "خروج" ? "خروج" : "ورود";
        var emp = await _db.HrmEmpEmployments.AsNoTracking()
            .Where(e => e.PersonId == me.Id).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);

        var zones = await _db.HrmAttGeofences.AsNoTracking().Where(z => z.IsActive).ToListAsync(ct);
        var clientIp = ResolveClientIp();
        var eval = HrGeofenceService.EvaluateLocation(zones, emp?.OrgUnitId, input.Latitude, input.Longitude, input.AccuracyMeters, clientIp);

        if (eval.HasZones && !eval.IsInside && eval.Policy == "Block")
        {
            return BadRequest(new
            {
                message = $"شما خارج از محدودهٔ مجاز «{eval.NearestZone?.Title}» هستید (فاصله: {Math.Round(eval.DistanceMeters ?? 0)} متر). ثبت تردد فقط داخل محدوده مجاز است."
            });
        }

        var isMobile = IsMobileRequest(input.DeviceInfo);
        // روی موبایل یا هر دستگاهی که به دوربین/وب‌کم متصل باشد، تصویر سلفی کاملاً الزامی است.
        // تنها زمانی که دستگاه دسکتاپ/PC فاقد هرگونه وب‌کم باشد (HasCamera == false && !isMobile)، ثبت بدون عکس مجاز است.
        var selfieRequiredNow = eval.RequireSelfie && (isMobile || input.HasCamera);
        if (selfieRequiredNow && string.IsNullOrWhiteSpace(input.SelfieBase64))
        {
            return BadRequest(new
            {
                message = isMobile
                    ? "در گوشی موبایل، ثبت عکس سلفی زنده برای ورود و خروج الزامی است."
                    : "این دستگاه به دوربین/وب‌کم متصل است؛ بنابراین ثبت عکس سلفی زنده الزامی است."
            });
        }

        var (selfieRelPath, selfieErr) = await HrGeofenceService.SaveSelfieAsync(ResolveUploadsRoot(), me.Id, input.SelfieBase64, ct);
        if (selfieErr != null)
            return BadRequest(new { message = selfieErr });

        var nowIran = HrmPersianCalendar.NowIran();
        var workDate = HrmPersianCalendar.Format(nowIran);
        var punchTime = nowIran.ToString("HH:mm");

        var isOutside = eval.HasZones && !eval.IsInside;
        var approvalStatus = isOutside ? "در انتظار تأیید" : "تأیید";
        var risk = eval.RiskFlag;
        if (string.IsNullOrWhiteSpace(selfieRelPath))
        {
            var camTag = (!isMobile && !input.HasCamera) ? "سیستم دسکتاپ بدون وب‌کم" : "بدون تصویر سلفی";
            risk = string.IsNullOrWhiteSpace(risk) ? camTag : $"{risk} · {camTag}";
        }

        var noteText = (input.Note ?? "").Trim();
        if (isOutside && string.IsNullOrWhiteSpace(noteText))
            noteText = "ثبت خارج از محدوده — نیازمند تأیید مدیر";
        if (noteText.Length > 200) noteText = noteText[..200];

        var punch = new HrmAttPunch
        {
            PersonId = me.Id,
            WorkDate = workDate,
            PunchTime = punchTime,
            Kind = kind,
            Source = "موبایل/وب",
            DeviceName = string.IsNullOrWhiteSpace(input.DeviceInfo) ? "مرورگر کارمند" : (input.DeviceInfo.Trim().Length > 60 ? input.DeviceInfo.Trim()[..60] : input.DeviceInfo.Trim()),
            IsManual = false,
            Note = string.IsNullOrWhiteSpace(noteText) ? null : noteText,
            Latitude = input.Latitude,
            Longitude = input.Longitude,
            AccuracyMeters = input.AccuracyMeters,
            GeofenceId = eval.NearestZone?.Id,
            GeofenceTitle = eval.NearestZone?.Title,
            DistanceMeters = eval.DistanceMeters,
            IsOutsideGeofence = isOutside,
            ApprovalStatus = approvalStatus,
            SelfiePath = selfieRelPath,
            ClientIp = clientIp.Length > 45 ? clientIp[..45] : clientIp,
            DeviceInfo = string.IsNullOrWhiteSpace(input.DeviceInfo) ? null : (input.DeviceInfo.Trim().Length > 120 ? input.DeviceInfo.Trim()[..120] : input.DeviceInfo.Trim()),
            RiskFlag = risk?.Length > 160 ? risk[..160] : risk,
            CreatedByUserId = MyUserId
        };

        _db.HrmAttPunches.Add(punch);
        await _db.SaveChangesAsync(ct);

        // به‌روزرسانی آنی کارکرد روزانه (فقط اگر تقویم آن روز موجود باشد)
        try { await HrmAttendanceEngine.RebuildDailyAsync(_db, workDate, workDate, ct); }
        catch { /* در صورت نبود تقویم آن سال، تردد خام ثبت شده است */ }

        return StatusCode(StatusCodes.Status201Created, new
        {
            punch.Id, punch.WorkDate, punch.PunchTime, punch.Kind,
            punch.GeofenceTitle, punch.DistanceMeters,
            punch.IsOutsideGeofence, punch.ApprovalStatus, punch.RiskFlag,
            hasSelfie = !string.IsNullOrWhiteSpace(punch.SelfiePath),
            message = isOutside
                ? $"{kind} ساعت {punchTime} با برچسب «خارج از محدوده / نیازمند تأیید مدیر» ثبت شد."
                : $"{kind} ساعت {punchTime} با موفقیت در محدودهٔ «{eval.NearestZone?.Title ?? "مجاز"}» ثبت شد."
        });
    }

    public sealed record MyLeaveInput(
        string? LeaveTypeCode,
        bool IsHourly,
        string? FromDate,
        string? ToDate,
        string? FromTime,
        string? ToTime,
        string? Reason);

    /// <summary>ثبت مستقیم درخواست مرخصی ساعتی یا روزانه توسط خود کارمند لاگین‌شده.</summary>
    [HttpPost("my-leave")]
    public async Task<IActionResult> SubmitMyLeave([FromBody] MyLeaveInput input, CancellationToken ct)
    {
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null)
            return BadRequest(new { message = $"حساب کاربری «{MyUsername}» هنوز به پروندهٔ پرسنلی HRM متصل نشده است." });

        if (string.IsNullOrWhiteSpace(input.LeaveTypeCode))
            return BadRequest(new { message = "انتخاب نوع مرخصی الزامی است." });

        var type = await _db.HrmAttLeaveTypes.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Code == input.LeaveTypeCode.Trim(), ct);
        if (type == null) return BadRequest(new { message = "نوع مرخصی معتبر نیست." });

        var from = (input.FromDate ?? "").Trim();
        var to = input.IsHourly ? from : (input.ToDate ?? "").Trim();
        if (from.Length != 10 || to.Length != 10)
            return BadRequest(new { message = "تاریخ را به قالب صحیح وارد کنید (مثلاً ۱۴۰۵/۰۹/۱۵)." });
        if (string.CompareOrdinal(from, to) > 0)
            return BadRequest(new { message = "تاریخ پایان نمی‌تواند قبل از تاریخ شروع باشد." });

        decimal days;
        var durationMinutes = 0;
        string? fromTime = null;
        string? toTime = null;

        if (input.IsHourly)
        {
            fromTime = (input.FromTime ?? "").Trim();
            toTime = (input.ToTime ?? "").Trim();
            if (!TimeOnly.TryParseExact(fromTime, "HH:mm", out _) || !TimeOnly.TryParseExact(toTime, "HH:mm", out _))
                return BadRequest(new { message = "ساعت شروع و پایان مرخصی ساعتی را به قالب HH:MM وارد کنید." });
            var m1 = HrmAttendanceEngine.ToMinutes(fromTime);
            var m2 = HrmAttendanceEngine.ToMinutes(toTime);
            if (m2 <= m1)
                return BadRequest(new { message = "ساعت پایان باید بعد از ساعت شروع باشد." });
            durationMinutes = m2 - m1;
            if (durationMinutes > 480)
                return BadRequest(new { message = "مرخصی ساعتی حداکثر ۸ ساعت در روز است؛ برای بیشتر از آن مرخصی روزانه ثبت کنید." });
            days = Math.Round(durationMinutes / 480m, 4);
        }
        else
        {
            var yearFrom = short.TryParse(from[..4], out var yf) ? yf : HrmPersianCalendar.CurrentYear();
            var yearTo = short.TryParse(to[..4], out var yt) ? yt : yearFrom;
            var calDays = await _db.HrmBaseCalendarDays.AsNoTracking()
                .Where(d => d.Year >= yearFrom && d.Year <= yearTo).ToListAsync(ct);
            var holidays = (await _db.HrmBaseHolidays.AsNoTracking().ToListAsync(ct))
                .Select(h => (h.Year, h.MonthNo, h.DayNo)).ToHashSet();

            var work = 0;
            var found = 0;
            foreach (var d in calDays)
            {
                var s = $"{d.Year}/{d.MonthNo:00}/{d.DayNo:00}";
                if (string.CompareOrdinal(s, from) < 0 || string.CompareOrdinal(s, to) > 0) continue;
                found++;
                if (!d.IsHoliday && !holidays.Contains((d.Year, d.MonthNo, d.DayNo))) work++;
            }
            if (found > 0)
            {
                if (work <= 0) return BadRequest(new { message = "بازهٔ انتخاب‌شده روز کاری ندارد." });
                days = work;
            }
            else
            {
                // اگر تقویم آن سال هنوز تولید نشده، اختلاف تقویمی ساده محاسبه شود
                days = from == to ? 1m : Math.Max(1m, (decimal)(string.CompareOrdinal(to, from) > 0 ? 1 : 1));
                if (int.TryParse(from[8..10], out var d1) && int.TryParse(to[8..10], out var d2) && from[..7] == to[..7])
                    days = Math.Max(1, d2 - d1 + 1);
            }
            if (type.MaxPerRequestDays > 0 && days > type.MaxPerRequestDays)
                return BadRequest(new { message = $"حداکثر مدت مجاز برای «{type.Title}» برابر {type.MaxPerRequestDays} روز است." });
        }

        var existing = await _db.HrmAttLeaveRequests.AsNoTracking()
            .Where(l => l.PersonId == me.Id && l.Status != "رد").ToListAsync(ct);
        var overlap = input.IsHourly
            ? existing.Any(l => !l.IsHourly && string.CompareOrdinal(l.FromDate, from) <= 0 && string.CompareOrdinal(l.ToDate, from) >= 0)
            : existing.Any(l => string.CompareOrdinal(l.FromDate, to) <= 0 && string.CompareOrdinal(l.ToDate, from) >= 0);
        if (overlap)
            return Conflict(new { message = "در این بازه قبلاً درخواست مرخصی فعال دارید." });

        var reason = (input.Reason ?? "").Trim();
        if (reason.Length > 200) reason = reason[..200];

        var req = new HrmAttLeaveRequest
        {
            PersonId = me.Id,
            LeaveTypeCode = type.Code,
            FromDate = from,
            ToDate = to,
            Days = days,
            IsHourly = input.IsHourly,
            FromTime = fromTime,
            ToTime = toTime,
            DurationMinutes = durationMinutes,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason,
            Status = "در انتظار",
            CreatedAt = DateTime.UtcNow
        };
        _db.HrmAttLeaveRequests.Add(req);
        await _db.SaveChangesAsync(ct);

        return StatusCode(StatusCodes.Status201Created, new
        {
            req.Id, req.IsHourly, req.FromDate, req.ToDate, req.FromTime, req.ToTime,
            req.DurationMinutes, req.Days, req.Status,
            message = input.IsHourly
                ? $"درخواست مرخصی ساعتی ({fromTime} تا {toTime} — {durationMinutes} دقیقه) ثبت و به کارتابل مدیر ارسال شد."
                : $"درخواست مرخصی روزانه ({days:0.##} روز) ثبت و به کارتابل مدیر ارسال شد."
        });
    }

    /// <summary>مشاهدهٔ عکس سلفی تردد خود کارمند (با کنترل مالکیت دقیق).</summary>
    [HttpGet("my-punches/{id:int}/selfie")]
    public async Task<IActionResult> GetMyPunchSelfie(int id, CancellationToken ct)
    {
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null) return NotFound();
        var pu = await _db.HrmAttPunches.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id && x.PersonId == me.Id, ct);
        if (pu == null || string.IsNullOrWhiteSpace(pu.SelfiePath))
            return NotFound(new { message = "تصویر سلفی موجود نیست." });
        var dataUrl = await HrGeofenceService.ReadSelfieDataUrlAsync(ResolveUploadsRoot(), pu.SelfiePath, ct);
        if (dataUrl == null) return NotFound();
        return Ok(new { dataUrl });
    }

    // =========================================================================
    //  آموزش‌های من (خودخدمتی کارکنان — متصل به فاز ۶ ISO 10015)
    // =========================================================================

    [HttpGet("my-training")]
    public async Task<IActionResult> GetMyTraining(CancellationToken ct)
    {
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null)
            return Ok(new { linked = false, username = MyUsername, message = $"حساب کاربری «{MyUsername}» هنوز به پروندهٔ پرسنلی HRM متصل نشده است." });

        var emp = await _db.HrmEmpEmployments.AsNoTracking()
            .Where(e => e.PersonId == me.Id).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);
        var unitName = emp?.OrgUnitId != null
            ? (await _db.HrmBaseOrgUnits.AsNoTracking().FirstOrDefaultAsync(u => u.Id == emp.OrgUnitId.Value, ct))?.Name ?? "—"
            : "—";

        var courses = await _db.HrmLmsCourses.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Title).ToListAsync(ct);
        var courseMap = courses.ToDictionary(c => c.Id);
        var instructors = await _db.HrmLmsInstructors.AsNoTracking().ToDictionaryAsync(i => i.Id, i => i.FullName, ct);

        var enrollments = await _db.HrmLmsEnrollments.AsNoTracking()
            .Where(e => e.PersonId == me.Id && e.Status != "انصراف")
            .OrderByDescending(e => e.Id)
            .ToListAsync(ct);
        var myCourseIds = enrollments.Select(e => e.CourseId).ToHashSet();

        var sessions = myCourseIds.Count == 0
            ? new List<HrmLmsSession>()
            : await _db.HrmLmsSessions.AsNoTracking()
                .Where(s => myCourseIds.Contains(s.CourseId) && s.Status != "لغو")
                .OrderBy(s => s.SessionDate).ThenBy(s => s.StartTime)
                .ToListAsync(ct);

        var myEvals = await _db.HrmLmsEvaluations.AsNoTracking()
            .Where(e => e.PersonId == me.Id && e.Level == 1)
            .ToListAsync(ct);
        var surveyedCourseIds = myEvals.Select(e => e.CourseId).ToHashSet();

        var certs = await _db.HrmLmsCertificates.AsNoTracking()
            .Where(c => c.PersonId == me.Id && c.Status == "صادرشده")
            .OrderByDescending(c => c.Id)
            .ToListAsync(ct);

        // الزامات شغلی و واحد که هنوز این کارمند نگذرانده
        var jobReqs = await _db.HrmLmsJobRequirements.AsNoTracking()
            .Where(r => r.IsActive)
            .ToListAsync(ct);
        var completedCourseIds = enrollments.Where(e => e.Status == "تکمیل‌شده" || e.Progress >= 80).Select(e => e.CourseId).ToHashSet();
        var missingMandatory = jobReqs
            .Where(r =>
                (r.PositionId == null && r.OrgUnitId == null)
                || (emp?.OrgUnitId != null && r.OrgUnitId == emp.OrgUnitId && r.PositionId == null)
                || (emp?.PositionId != null && r.PositionId == emp.PositionId))
            .Where(r => !completedCourseIds.Contains(r.CourseId))
            .GroupBy(r => r.CourseId)
            .Select(g =>
            {
                var r = g.OrderByDescending(x => x.Priority).First();
                courseMap.TryGetValue(r.CourseId, out var c);
                return new
                {
                    courseId = r.CourseId,
                    courseCode = c?.Code ?? "—",
                    courseTitle = c?.Title ?? "—",
                    hours = c?.Hours ?? 0m,
                    r.RequirementKind,
                    r.Priority,
                    r.IsMandatory,
                    isEnrolled = myCourseIds.Contains(r.CourseId)
                };
            })
            .OrderByDescending(x => x.Priority)
            .ToList();

        var myRequests = await _db.HrmLmsUnitRequests.AsNoTracking()
            .Where(r => r.RequestedByUserId == MyUserId || (r.TargetPersonIds != null && r.TargetPersonIds.Contains(me.Id.ToString())))
            .OrderByDescending(r => r.Id)
            .Take(10)
            .Select(r => new
            {
                r.Id, r.Code, r.ProposedTitle, r.Priority, r.PreferredQuarter,
                r.WorkflowStep, r.Status, r.RejectReason
            })
            .ToListAsync(ct);

        var totalHours = enrollments.Sum(e => courseMap.TryGetValue(e.CourseId, out var c) ? c.Hours : 0m);

        return Ok(new
        {
            linked = true,
            person = new
            {
                me.Id, me.FullName, me.PersonnelCode, nationalCode = me.NationalId, orgUnit = unitName
            },
            kpis = new
            {
                activeCourses = enrollments.Count(e => e.Status != "تکمیل‌شده"),
                completedCourses = enrollments.Count(e => e.Status == "تکمیل‌شده"),
                totalHours = Math.Round(totalHours, 1),
                certificatesCount = certs.Count,
                missingMandatoryCount = missingMandatory.Count,
                pendingSurveysCount = enrollments.Count(e => !surveyedCourseIds.Contains(e.CourseId))
            },
            enrollments = enrollments.Select(e =>
            {
                courseMap.TryGetValue(e.CourseId, out var c);
                var insName = c?.InstructorId != null && instructors.TryGetValue(c.InstructorId.Value, out var nm) ? nm : "—";
                var nextSess = sessions.FirstOrDefault(s => s.CourseId == e.CourseId && s.Status == "در انتظار");
                return new
                {
                    enrollmentId = e.Id,
                    e.CourseId,
                    courseCode = c?.Code ?? "—",
                    courseTitle = c?.Title ?? "—",
                    hours = c?.Hours ?? 0m,
                    kind = c?.Kind ?? "—",
                    instructor = insName,
                    e.EnrolledDate,
                    e.Status,
                    e.Progress,
                    e.AttendancePercent,
                    hasSurvey = surveyedCourseIds.Contains(e.CourseId),
                    nextSession = nextSess == null ? null : new { nextSess.SessionDate, nextSess.StartTime, nextSess.EndTime, room = nextSess.Room ?? "—" }
                };
            }).ToList(),
            upcomingSessions = sessions.Where(s => s.Status == "در انتظار").Take(10).Select(s =>
            {
                courseMap.TryGetValue(s.CourseId, out var c);
                return new
                {
                    s.Id, s.CourseId,
                    courseTitle = c?.Title ?? "—",
                    s.No, s.SessionDate, s.StartTime, s.EndTime,
                    room = s.Room ?? "—"
                };
            }).ToList(),
            certificates = certs.Select(c =>
            {
                courseMap.TryGetValue(c.CourseId, out var cr);
                return new
                {
                    c.Id, c.CertificateNo, c.VerifyCode, c.CourseId,
                    courseCode = cr?.Code ?? "—",
                    courseTitle = cr?.Title ?? "—",
                    personName = me.FullName,
                    personnelCode = me.PersonnelCode,
                    nationalCode = me.NationalId,
                    orgUnit = unitName,
                    c.IssueDate, c.ExpiryDate, c.FinalScore, c.AttendancePercent,
                    c.CourseHours, instructorName = c.InstructorName ?? "—",
                    c.SignerTitle, c.SignerName, c.Status
                };
            }).ToList(),
            missingMandatory,
            myRequests,
            availableCourses = courses.Select(c => new { c.Id, c.Code, c.Title, c.Hours, c.Cost }).ToList()
        });
    }

    public sealed record MyTrainingSurveyInput(int CourseId, int? EnrollmentId, int Metric1, int Metric2, int Metric3, int Metric4, string? Comment);

    [HttpPost("my-training/survey")]
    public async Task<IActionResult> SubmitMyTrainingSurvey([FromBody] MyTrainingSurveyInput input, CancellationToken ct)
    {
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null)
            return BadRequest(new { message = "حساب کاربری به پروندهٔ پرسنلی متصل نیست." });
        if (input.CourseId <= 0) return BadRequest(new { message = "دوره انتخاب نشده است." });

        var existing = await _db.HrmLmsEvaluations
            .FirstOrDefaultAsync(x => x.CourseId == input.CourseId && x.PersonId == me.Id && x.Level == 1, ct);
        if (existing != null)
        {
            existing.Metric1 = input.Metric1;
            existing.Metric2 = input.Metric2;
            existing.Metric3 = input.Metric3;
            existing.Metric4 = input.Metric4;
            existing.Comment = string.IsNullOrWhiteSpace(input.Comment) ? null : input.Comment.Trim()[..Math.Min(400, input.Comment.Trim().Length)];
            existing.EvalDate = HrmPersianCalendar.Today();
            HrTrainingStage2Engine.ComputeEvaluationScores(existing);
            await _db.SaveChangesAsync(ct);
            return Ok(existing);
        }

        var ev = new HrmLmsEvaluation
        {
            CourseId = input.CourseId,
            PersonId = me.Id,
            EnrollmentId = input.EnrollmentId,
            Level = 1,
            EvalDate = HrmPersianCalendar.Today(),
            EvaluatorName = me.FullName,
            Metric1 = input.Metric1,
            Metric2 = input.Metric2,
            Metric3 = input.Metric3,
            Metric4 = input.Metric4,
            Comment = string.IsNullOrWhiteSpace(input.Comment) ? null : input.Comment.Trim()[..Math.Min(400, input.Comment.Trim().Length)],
            CreatedAt = DateTime.UtcNow
        };
        HrTrainingStage2Engine.ComputeEvaluationScores(ev);
        _db.HrmLmsEvaluations.Add(ev);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, ev);
    }

    public sealed record MyTrainingRequestInput(int? CourseId, string? ProposedTitle, string? PreferredQuarter, string? Priority, string? Justification);

    [HttpPost("my-training/request")]
    public async Task<IActionResult> SubmitMyTrainingRequest([FromBody] MyTrainingRequestInput input, CancellationToken ct)
    {
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null)
            return BadRequest(new { message = "حساب کاربری به پروندهٔ پرسنلی متصل نیست." });

        var emp = await _db.HrmEmpEmployments.AsNoTracking()
            .Where(e => e.PersonId == me.Id).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);
        var orgUnitId = emp?.OrgUnitId ?? (await _db.HrmBaseOrgUnits.AsNoTracking().OrderBy(u => u.Id).Select(u => u.Id).FirstOrDefaultAsync(ct));

        string title = (input.ProposedTitle ?? "").Trim();
        decimal estCost = 0m;
        if (input.CourseId is > 0)
        {
            var cr = await _db.HrmLmsCourses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CourseId.Value, ct);
            if (cr != null)
            {
                if (string.IsNullOrEmpty(title)) title = cr.Title;
                estCost = cr.Cost;
            }
        }
        if (string.IsNullOrWhiteSpace(title))
            return BadRequest(new { message = "عنوان دورهٔ پیشنهادی الزامی است." });
        if (title.Length > 140) title = title[..140];

        var curYear = HrmPersianCalendar.CurrentYear();
        var count = await _db.HrmLmsUnitRequests.CountAsync(ct);
        var req = new HrmLmsUnitRequest
        {
            Code = $"TRQ-{curYear}-{count + 1:000}",
            Year = curYear,
            OrgUnitId = orgUnitId,
            RequestedByName = me.FullName,
            RequestedByUserId = MyUserId,
            CourseId = input.CourseId is > 0 ? input.CourseId : null,
            ProposedTitle = title,
            TargetPersonIds = me.Id.ToString(),
            TargetCount = 1,
            Priority = string.IsNullOrWhiteSpace(input.Priority) ? "عادی" : input.Priority.Trim(),
            PreferredQuarter = string.IsNullOrWhiteSpace(input.PreferredQuarter) ? "پاییز" : input.PreferredQuarter.Trim(),
            EstimatedCost = estCost,
            Justification = string.IsNullOrWhiteSpace(input.Justification) ? "درخواست توسعه فردی از پورتال خودخدمتی" : input.Justification.Trim()[..Math.Min(300, input.Justification.Trim().Length)],
            WorkflowStep = 1,
            Status = "در انتظار مدیر واحد",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.HrmLmsUnitRequests.Add(req);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, req);
    }

    // =========================================================================
    //  خودخدمتی رفاه من — فاز ۷ (وام، بیمه تکمیلی، بن کارت، رزرواسیون)
    // =========================================================================

    [HttpGet("my-welfare")]
    public async Task<IActionResult> GetMyWelfare(CancellationToken ct)
    {
        await HrmModuleExtensions.EnsurePhase7And8TablesAsync(_db, ct);
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null)
            return Ok(new { linked = false, message = "نام کاربری شما هنوز به پروندهٔ پرسنلی متصل نشده است." });

        var y = HrmPersianCalendar.CurrentYear();
        var loans = await _db.HrmWelLoans.AsNoTracking().Where(l => l.PersonId == me.Id).OrderByDescending(l => l.Id).ToListAsync(ct);
        var loanIds = loans.Select(l => l.Id).ToList();
        var insts = await _db.HrmWelLoanInstallments.AsNoTracking().Where(i => loanIds.Contains(i.LoanId)).OrderBy(i => i.InstallmentNo).ToListAsync(ct);
        var insurance = await _db.HrmWelInsurances.AsNoTracking().Where(x => x.PersonId == me.Id && x.Year == y).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var claims = await _db.HrmWelInsuranceClaims.AsNoTracking().Where(c => c.PersonId == me.Id).OrderByDescending(c => c.Id).ToListAsync(ct);
        var vouchers = await _db.HrmWelVouchers.AsNoTracking().Where(v => v.PersonId == me.Id && v.Year == y).OrderByDescending(v => v.Id).ToListAsync(ct);
        var bookings = await _db.HrmWelFacilityBookings.AsNoTracking().Where(b => b.PersonId == me.Id).OrderByDescending(b => b.Id).ToListAsync(ct);
        var facilities = await _db.HrmWelFacilities.AsNoTracking().Where(f => f.Status == "فعال").OrderBy(f => f.Title).ToListAsync(ct);
        var facMap = facilities.ToDictionary(f => f.Id, f => f.Title);

        return Ok(new
        {
            linked = true, year = y,
            person = new { me.Id, me.FullName, me.PersonnelCode },
            summary = new
            {
                activeLoans = loans.Count(l => l.WorkflowStep == 3),
                remainingLoanDebt = loans.Where(l => l.WorkflowStep == 3).Sum(l => Math.Max(0m, l.TotalRepayable - l.PaidAmount)),
                monthlyLoanInstallment = loans.Where(l => l.WorkflowStep == 3).Sum(l => l.MonthlyInstallment),
                voucherTotal = vouchers.Sum(v => v.Amount),
                claimsApproved = claims.Where(c => c.Status == "تأیید و پرداخت‌شده").Sum(c => c.ApprovedAmount)
            },
            loans = loans.Select(l => new
            {
                l.Id, l.Code, l.LoanType, l.PrincipalAmount, l.AnnualFeePercent, l.InstallmentsCount,
                l.TotalRepayable, l.MonthlyInstallment, l.PaidAmount,
                remainingAmount = Math.Max(0m, l.TotalRepayable - l.PaidAmount),
                l.WorkflowStep, l.Status, l.RequestDate, l.GuarantorName,
                installments = insts.Where(i => i.LoanId == l.Id).Select(i => new { i.InstallmentNo, i.DueYear, i.DueMonth, i.Amount, i.Status, i.PayrollRef }).ToList()
            }).ToList(),
            insurance = insurance == null ? null : new
            {
                insurance.Id, insurance.InsurerName, insurance.PlanName, insurance.PolicyNo,
                insurance.DependentsCount, insurance.DependentsText, insurance.TotalMonthlyPremium,
                insurance.CompanyMonthlyShare, insurance.EmployeeMonthlyShare,
                insurance.HospitalCeiling, insurance.DentalCeiling, insurance.OpticalCeiling,
                insurance.StartDate, insurance.EndDate, insurance.Status
            },
            claims = claims.Select(c => new { c.Id, c.Code, c.PatientName, c.Relation, c.ClaimCategory, c.ExpenseDate, c.ClaimedAmount, c.ApprovedAmount, c.Status, c.Note }).ToList(),
            vouchers = vouchers.Select(v => new { v.Id, v.OccasionTitle, v.Amount, v.DeliveryKind, v.VoucherCode, v.Status, v.IssueDate }).ToList(),
            bookings = bookings.Select(b => new { b.Id, b.FacilityId, facilityTitle = facMap.TryGetValue(b.FacilityId, out var fn) ? fn : "—", b.FromDate, b.ToDate, b.TimeSlot, b.GuestsCount, b.Status, b.Note }).ToList(),
            facilities = facilities.Select(f => new { f.Id, f.Title, f.Kind, f.Capacity }).ToList()
        });
    }

    public sealed record MyLoanRequestInput(string? LoanType, decimal PrincipalAmount, int InstallmentsCount, string? GuarantorName, string? Note);

    [HttpPost("my-welfare/loans")]
    public async Task<IActionResult> RequestMyLoan([FromBody] MyLoanRequestInput input, CancellationToken ct)
    {
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null) return BadRequest(new { message = "حساب کاربری به پرسنل متصل نیست." });
        if (input.PrincipalAmount <= 0) return BadRequest(new { message = "مبلغ وام (ریال) معتبر نیست." });

        var y = HrmPersianCalendar.CurrentYear();
        var count = await _db.HrmWelLoans.CountAsync(ct);
        var loan = new HrmWelLoan
        {
            Code = $"LN-{y}-{count + 1:000}", PersonId = me.Id,
            LoanType = string.IsNullOrWhiteSpace(input.LoanType) ? "وام ضروری" : input.LoanType.Trim(),
            PrincipalAmount = input.PrincipalAmount, AnnualFeePercent = 4m,
            InstallmentsCount = Math.Clamp(input.InstallmentsCount, 1, 36),
            StartYear = y, StartMonth = 10, RequestDate = HrmPersianCalendar.Today(),
            GuarantorName = string.IsNullOrWhiteSpace(input.GuarantorName) ? null : input.GuarantorName.Trim(),
            WorkflowStep = 1, Status = "در انتظار رفاه",
            Note = string.IsNullOrWhiteSpace(input.Note) ? "درخواست از پورتال خودخدمتی" : input.Note.Trim(),
            CreatedAt = DateTime.UtcNow
        };
        HrWelfareEnterpriseEngine.BuildLoanSchedule(loan);
        _db.HrmWelLoans.Add(loan);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, loan);
    }

    public sealed record MyClaimInput(string? PatientName, string? Relation, string? ClaimCategory, string? ExpenseDate, decimal ClaimedAmount, string? Note);

    [HttpPost("my-welfare/claims")]
    public async Task<IActionResult> SubmitMyInsuranceClaim([FromBody] MyClaimInput input, CancellationToken ct)
    {
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null) return BadRequest(new { message = "حساب کاربری به پرسنل متصل نیست." });
        var y = HrmPersianCalendar.CurrentYear();
        var ins = await _db.HrmWelInsurances.AsNoTracking().FirstOrDefaultAsync(x => x.PersonId == me.Id && x.Year == y, ct);
        if (ins == null) return BadRequest(new { message = "بیمه‌نامه تکمیلی فعالی برای شما ثبت نشده است." });
        if (input.ClaimedAmount <= 0) return BadRequest(new { message = "مبلغ هزینه (ریال) الزامی است." });

        var cnt = await _db.HrmWelInsuranceClaims.CountAsync(ct);
        var cat = string.IsNullOrWhiteSpace(input.ClaimCategory) ? "دندانپزشکی" : input.ClaimCategory.Trim();
        var ceiling = cat.Contains("دندان") ? ins.DentalCeiling : cat.Contains("عینک") ? ins.OpticalCeiling : ins.HospitalCeiling;
        var row = new HrmWelInsuranceClaim
        {
            Code = $"CLM-{y}-{cnt + 1:000}", InsuranceId = ins.Id, PersonId = me.Id,
            PatientName = string.IsNullOrWhiteSpace(input.PatientName) ? me.FullName : input.PatientName.Trim(),
            Relation = string.IsNullOrWhiteSpace(input.Relation) ? "خود کارمند" : input.Relation.Trim(),
            ClaimCategory = cat, ExpenseDate = string.IsNullOrWhiteSpace(input.ExpenseDate) ? HrmPersianCalendar.Today() : input.ExpenseDate.Trim(),
            ClaimedAmount = input.ClaimedAmount, DeductiblePercent = 10m,
            ApprovedAmount = HrWelfareEnterpriseEngine.ComputeClaimApprovedAmount(input.ClaimedAmount, 10m, ceiling),
            Status = "ثبت‌شده", Note = input.Note, CreatedAt = DateTime.UtcNow
        };
        _db.HrmWelInsuranceClaims.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, row);
    }

    public sealed record MyBookingInput(int FacilityId, string? FromDate, string? ToDate, string? TimeSlot, int GuestsCount, string? Note);

    [HttpPost("my-welfare/bookings")]
    public async Task<IActionResult> CreateMyBooking([FromBody] MyBookingInput input, CancellationToken ct)
    {
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null) return BadRequest(new { message = "حساب کاربری به پرسنل متصل نیست." });
        var fac = await _db.HrmWelFacilities.AsNoTracking().FirstOrDefaultAsync(f => f.Id == input.FacilityId && f.Status == "فعال", ct);
        if (fac == null) return BadRequest(new { message = "امکانات انتخاب‌شده معتبر نیست." });
        var from = string.IsNullOrWhiteSpace(input.FromDate) ? HrmPersianCalendar.Today() : input.FromDate.Trim();
        var to = string.IsNullOrWhiteSpace(input.ToDate) ? from : input.ToDate.Trim();
        var guests = Math.Max(1, input.GuestsCount);
        var booked = await _db.HrmWelFacilityBookings.AsNoTracking().Where(b => b.FacilityId == input.FacilityId && b.Status != "لغوشده" && b.Status != "ردشده" && b.FromDate == from).SumAsync(b => b.GuestsCount, ct);
        if (fac.Capacity > 0 && booked + guests > fac.Capacity)
            return Conflict(new { message = $"ظرفیت «{fac.Title}» در تاریخ {from} تکمیل است." });

        var row = new HrmWelFacilityBooking
        {
            FacilityId = input.FacilityId, PersonId = me.Id, FromDate = from, ToDate = to,
            TimeSlot = string.IsNullOrWhiteSpace(input.TimeSlot) ? "تمام روز" : input.TimeSlot.Trim(),
            GuestsCount = guests, Status = "در انتظار", Note = input.Note, CreatedAt = DateTime.UtcNow
        };
        _db.HrmWelFacilityBookings.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, row);
    }

    // =========================================================================
    //  خودخدمتی روابط کار و شکایات محرمانه — فاز ۸
    // =========================================================================

    [HttpGet("my-labor")]
    public async Task<IActionResult> GetMyLabor(CancellationToken ct)
    {
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null)
            return Ok(new { linked = false, message = "نام کاربری شما هنوز به پروندهٔ پرسنلی متصل نشده است." });

        var today = HrmPersianCalendar.Today();
        var warnings = await _db.HrmIrcWarnings.AsNoTracking()
            .Where(w => w.PersonId == me.Id).OrderByDescending(w => w.Id).ToListAsync(ct);
        var grievances = await _db.HrmIrcGrievances.AsNoTracking()
            .Where(g => g.PersonId == me.Id).OrderByDescending(g => g.Id).ToListAsync(ct);
        var cases = await _db.HrmIrcCases.AsNoTracking()
            .Where(c => c.PersonId == me.Id).OrderByDescending(c => c.Id).ToListAsync(ct);

        return Ok(new
        {
            linked = true,
            today,
            person = new { me.Id, me.FullName, me.PersonnelCode },
            summary = new
            {
                activeWarnings = warnings.Count(w => HrLaborEngine.WarningStatusOf(w.Status, w.IssueDate, w.EffectiveMonths) == "فعال"),
                totalWarnings = warnings.Count,
                openGrievances = grievances.Count(g => g.Status != "پاسخ‌داده" && g.Status != "بسته"),
                totalGrievances = grievances.Count
            },
            warnings = warnings.Select(w => new
            {
                w.Id, w.Code, w.Kind, w.Title, w.IssueDate, w.EffectiveMonths, w.Reason, w.Issuer,
                status = HrLaborEngine.WarningStatusOf(w.Status, w.IssueDate, w.EffectiveMonths)
            }).ToList(),
            grievances = grievances.Select(g => new
            {
                g.Id, g.Code, g.Kind, g.Subject, g.SubmitDate, g.Confidentiality, g.Handler, g.Status, g.ResponseDays
            }).ToList(),
            cases = cases.Select(c =>
            {
                var overdue = HrLaborEngine.IsOverdue(c.OpenDate, c.CloseDate, c.SlaDays);
                return new
                {
                    c.Id, c.Code, c.Kind, c.Subject, c.OpenDate, c.CloseDate, c.SlaDays,
                    status = HrLaborEngine.DisplayStatusOf(c.Status, overdue)
                };
            }).ToList()
        });
    }

    public sealed record MyGrievanceInput(string? Kind, string Subject, bool Confidential);

    [HttpPost("my-labor/grievance")]
    public async Task<IActionResult> SubmitMyGrievance([FromBody] MyGrievanceInput input, CancellationToken ct)
    {
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null) return BadRequest(new { message = "حساب کاربری به پرسنل متصل نیست." });
        if (string.IsNullOrWhiteSpace(input.Subject)) return BadRequest(new { message = "موضوع شکایت یا گزارش الزامی است." });

        var y = HrmPersianCalendar.CurrentYear();
        var cnt = await _db.HrmIrcGrievances.CountAsync(ct);
        var row = new HrmIrcGrievance
        {
            PersonId = me.Id,
            Code = $"IRC-G-{y}-{cnt + 1:000}",
            Kind = string.IsNullOrWhiteSpace(input.Kind) ? "شرایط کار" : input.Kind.Trim(),
            Subject = input.Subject.Trim()[..Math.Min(160, input.Subject.Trim().Length)],
            SubmitDate = HrmPersianCalendar.Today(),
            Confidentiality = input.Confidential ? "محرمانه" : "عادی",
            Handler = input.Confidential ? "کمیتهٔ رسیدگی محرمانه" : "کارشناس روابط کار",
            Status = "ثبت‌شده",
            ResponseDays = 0
        };
        _db.HrmIrcGrievances.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, row);
    }

    // =========================================================================
    //  میز کار پرسنلی من (اختصاصیِ کاربر لاگین‌شده — بدون لیست سایر پرسنل و بدون OTP)
    // =========================================================================

    [HttpGet("my-workspace")]
    public async Task<IActionResult> GetMyWorkspace(CancellationToken ct)
    {
        var isManager = await IsHrmManagerAsync();
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        var today = HrmPersianCalendar.Today();

        if (me == null)
        {
            var personsForLink = isManager
                ? await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive)
                    .OrderBy(p => p.LastName).ThenBy(p => p.FirstName)
                    .Select(p => new { p.Id, p.PersonnelCode, FullName = (p.FirstName ?? "") + " " + (p.LastName ?? "") })
                    .ToListAsync(ct)
                : null;
            return Ok(new
            {
                linked = false,
                username = MyUsername,
                isManager,
                today,
                personsForLink
            });
        }

        var emp = await _db.HrmEmpEmployments.AsNoTracking()
            .Where(e => e.PersonId == me.Id)
            .OrderByDescending(e => e.Id)
            .FirstOrDefaultAsync(ct);

        string unitName = "—";
        if (emp?.OrgUnitId is > 0)
        {
            unitName = await _db.HrmBaseOrgUnits.AsNoTracking()
                .Where(u => u.Id == emp.OrgUnitId.Value)
                .Select(u => u.Name).FirstOrDefaultAsync(ct) ?? "—";
        }

        string jobTitle = "—";
        if (emp?.PositionId is > 0)
        {
            jobTitle = await _db.HrmBasePositions.AsNoTracking()
                .Where(p => p.Id == emp.PositionId.Value)
                .Select(p => p.Title).FirstOrDefaultAsync(ct) ?? "—";
        }

        var contact = await _db.HrmEmpContacts.AsNoTracking()
            .Where(c => c.PersonId == me.Id)
            .OrderByDescending(c => c.Id)
            .FirstOrDefaultAsync(ct);

        var types = await _db.HrmSspRequestTypes.AsNoTracking()
            .Where(t => t.IsActive)
            .OrderBy(t => t.Category).ThenBy(t => t.Code)
            .Select(t => new { t.Id, t.Code, t.Title, t.Category, t.SlaDays, t.ApprovalChain })
            .ToListAsync(ct);
        var typeMap = types.ToDictionary(t => t.Code);

        var myRequests = await _db.HrmSspRequests.AsNoTracking()
            .Where(r => r.PersonId == me.Id)
            .OrderByDescending(r => r.Id)
            .Take(50)
            .ToListAsync(ct);

        var myNotifications = await _db.HrmSspNotifications.AsNoTracking()
            .Where(n => n.PersonId == me.Id)
            .OrderByDescending(n => n.Id)
            .Take(40)
            .ToListAsync(ct);

        var myDocs = await _db.HrmSspDocuments.AsNoTracking()
            .Where(d => d.PersonId == me.Id)
            .OrderByDescending(d => d.Id)
            .Take(40)
            .ToListAsync(ct);

        var myProfileChanges = await _db.HrmSspProfileChanges.AsNoTracking()
            .Where(c => c.PersonId == me.Id)
            .OrderByDescending(c => c.Id)
            .Take(30)
            .ToListAsync(ct);

        // فیش‌های حقوقی فقط خود همین فرد از فاز ۴
        var myPayslipsRaw = await _db.HrmPayPayslips.AsNoTracking()
            .Where(i => i.PersonId == me.Id)
            .OrderByDescending(i => i.Year).ThenByDescending(i => i.MonthNo).ThenByDescending(i => i.Id)
            .Take(24)
            .ToListAsync(ct);

        var payslips = myPayslipsRaw
            .Select(i => new
            {
                id = i.Id,
                year = i.Year,
                month = i.MonthNo,
                status = i.Status,
                baseSalary = i.BaseSalary,
                gross = i.GrossAmount,
                deductions = i.InsuranceEmployee + i.TaxAmount + i.OtherDeduction + i.LoanDeduction,
                tax = i.TaxAmount,
                insurance = i.InsuranceEmployee,
                loanDeduction = i.LoanDeduction,
                net = i.NetAmount,
                workDays = i.WorkDays,
                presentDays = i.PresentDays,
                overtimeHours = i.OvertimeHours
            })
            .ToList();

        var latestPay = payslips.FirstOrDefault();

        return Ok(new
        {
            linked = true,
            username = MyUsername,
            isManager,
            today,
            person = new
            {
                me.Id,
                me.PersonnelCode,
                me.FirstName,
                me.LastName,
                FullName = $"{me.FirstName} {me.LastName}".Trim(),
                me.NationalId,
                Mobile = contact?.Mobile ?? "—",
                Email = contact?.Email ?? me.Email ?? "—",
                Address = contact?.Address ?? "—",
                UnitName = unitName,
                JobTitle = jobTitle,
                HireDate = emp?.HireDate ?? "—",
                BaseSalary = emp?.BaseSalary ?? 0m,
                EmploymentStatus = emp?.Status ?? "فعال"
            },
            kpis = new
            {
                openRequests = myRequests.Count(r => r.Status == "در انتظار" || r.Status == "در حال تأیید"),
                approvedRequests = myRequests.Count(r => r.Status == "تأییدشده"),
                unreadNotifications = myNotifications.Count(n => !n.IsRead),
                documentsCount = myDocs.Count,
                payslipsCount = payslips.Count,
                latestNetPay = latestPay?.net ?? 0m,
                latestPayLabel = latestPay != null ? $"{latestPay.year}/{latestPay.month:00}" : "—"
            },
            requestTypes = types,
            requests = myRequests.Select(r =>
            {
                typeMap.TryGetValue(r.TypeCode, out var tp);
                return new
                {
                    r.Id, r.Code,
                    typeCode = r.TypeCode,
                    typeTitle = tp?.Title ?? "درخواست اداری",
                    category = tp?.Category ?? "عمومی",
                    r.Subject, r.Detail, r.SubmitDate, r.DueDate, r.Status,
                    r.CurrentStep, r.TotalSteps, r.DecisionNote
                };
            }).ToList(),
            notifications = myNotifications.Select(n => new
            {
                n.Id, n.Title, n.Body, n.Kind, n.CreatedAt, n.IsRead, n.Link
            }).ToList(),
            documents = myDocs.Select(d => new
            {
                d.Id, d.Kind, d.FileName, d.Extension, d.SizeKb, d.UploadedAt, d.Status, d.Note
            }).ToList(),
            profileChanges = myProfileChanges.Select(c => new
            {
                c.Id, c.Code, c.FieldTitle, c.OldValue, c.NewValue, c.SubmitDate, c.Status, c.Note
            }).ToList(),
            payslips
        });
    }

    public sealed record MyRequestInput(string? TypeCode, string Subject, string? Detail);

    [HttpPost("my-requests")]
    public async Task<IActionResult> SubmitMyRequest([FromBody] MyRequestInput input, CancellationToken ct)
    {
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null) return BadRequest(new { message = "حساب کاربری شما به پروندهٔ پرسنلی متصل نیست." });
        if (string.IsNullOrWhiteSpace(input.Subject))
            return BadRequest(new { message = "موضوع درخواست الزامی است." });

        var rType = !string.IsNullOrWhiteSpace(input.TypeCode)
            ? await _db.HrmSspRequestTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Code == input.TypeCode, ct)
            : null;
        rType ??= await _db.HrmSspRequestTypes.AsNoTracking().FirstOrDefaultAsync(t => t.IsActive, ct);

        var cnt = await _db.HrmSspRequests.CountAsync(ct) + 1;
        var y = HrmPersianCalendar.CurrentYear();
        var today = HrmPersianCalendar.Today();
        var totalSteps = !string.IsNullOrWhiteSpace(rType?.ApprovalChain)
            ? rType!.ApprovalChain.Split(new[] { '→', '>', ',', '-' }, StringSplitOptions.RemoveEmptyEntries).Length
            : 2;

        var row = new HrmSspRequest
        {
            PersonId = me.Id,
            TypeCode = rType?.Code ?? "SSP-GN-01",
            Code = $"SSP-{y}-{cnt:0000}",
            Subject = input.Subject.Trim()[..Math.Min(160, input.Subject.Trim().Length)],
            Detail = string.IsNullOrWhiteSpace(input.Detail) ? null : input.Detail.Trim(),
            SubmitDate = today,
            DueDate = today,
            Status = "در انتظار",
            CurrentStep = 1,
            TotalSteps = Math.Max(1, totalSteps)
        };
        _db.HrmSspRequests.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { row.Id, row.Code, message = $"درخواست با شماره {row.Code} ثبت شد." });
    }

    public sealed record MyProfileChangeInput(string FieldTitle, string NewValue, string? Reason);

    [HttpPost("my-profile-change")]
    public async Task<IActionResult> SubmitMyProfileChange([FromBody] MyProfileChangeInput input, CancellationToken ct)
    {
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null) return BadRequest(new { message = "حساب کاربری شما به پروندهٔ پرسنلی متصل نیست." });
        if (string.IsNullOrWhiteSpace(input.FieldTitle) || string.IsNullOrWhiteSpace(input.NewValue))
            return BadRequest(new { message = "نام فیلد و مقدار جدید الزامی است." });

        var contact = await _db.HrmEmpContacts.AsNoTracking()
            .Where(c => c.PersonId == me.Id).OrderByDescending(c => c.Id).FirstOrDefaultAsync(ct);

        var (fieldKey, oldVal) = input.FieldTitle switch
        {
            "شماره موبایل" => ("Mobile", contact?.Mobile ?? "—"),
            "ایمیل سازمانی/شخصی" => ("Email", contact?.Email ?? me.Email ?? "—"),
            "نشانی محل سکونت" => ("Address", contact?.Address ?? "—"),
            _ => ("Other", "ثبت‌شده در پرونده")
        };

        var cnt = await _db.HrmSspProfileChanges.CountAsync(ct) + 1;
        var row = new HrmSspProfileChange
        {
            Code = $"CHG-{HrmPersianCalendar.CurrentYear()}-{cnt:000}",
            PersonId = me.Id,
            Field = fieldKey,
            FieldTitle = input.FieldTitle.Trim(),
            OldValue = oldVal,
            NewValue = input.NewValue.Trim(),
            SubmitDate = HrmPersianCalendar.Today(),
            Status = "در انتظار",
            Note = string.IsNullOrWhiteSpace(input.Reason) ? null : input.Reason.Trim()
        };
        _db.HrmSspProfileChanges.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { row.Id, row.Code, message = "درخواست ویرایش پرونده ثبت شد و برای کارگزینی ارسال گردید." });
    }

    [HttpPost("my-notifications/{id:int}/read")]
    public async Task<IActionResult> MarkMyNotificationRead(int id, CancellationToken ct)
    {
        var me = await HrGeofenceService.ResolveCurrentPersonAsync(_db, _rbacDb, MyUserId, MyUsername, ct);
        if (me == null) return BadRequest(new { message = "حساب کاربری شما به پروندهٔ پرسنلی متصل نیست." });

        var n = await _db.HrmSspNotifications.FirstOrDefaultAsync(x => x.Id == id && x.PersonId == me.Id, ct);
        if (n == null) return NotFound();
        n.IsRead = true;
        await _db.SaveChangesAsync(ct);
        return Ok(new { ok = true });
    }
}
