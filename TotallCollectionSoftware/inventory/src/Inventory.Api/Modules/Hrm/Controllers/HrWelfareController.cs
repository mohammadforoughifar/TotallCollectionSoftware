using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// فاز ۷ منابع انسانی — رفاه، خدمات و امکانات (جدول‌های Hrm_WEL_*).
/// سبد و اقلام → سهمیهٔ هر نفر (قاعدهٔ استحقاق) → درخواست و گردش تأیید → پرداخت
/// که به تعدیلات فاز ۴ نوشته می‌شود؛ به‌همراه ایاب‌وذهاب و امکانات.
/// همهٔ محاسبات از <see cref="HrWelfareEngine"/> می‌آید.
/// </summary>
[ApiController]
[Route("api/hrm/[controller]")]
public class HrWelfareController : HrmControllerBase
{
    public HrWelfareController(HrmDbContext db, AppDbContext rbacDb) : base(db, rbacDb) { }

    /// <summary>نوشتن در رفاه: مجوز «منابع انسانی اصلی» یا هستهٔ HR قدیمی.</summary>
    private Task<IActionResult?> DenyWriteAsync(string action) => DenyHrmWriteAsync("Welfare", action);

    // ------------------------------------------------------------------ خلاصه
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var package = await _db.HrmWelPackages.AsNoTracking()
            .OrderByDescending(p => p.IsActive).ThenByDescending(p => p.Id).FirstOrDefaultAsync(ct);
        if (package == null) return Ok(new { hasData = false });

        var entitlements = await _db.HrmWelEntitlements.AsNoTracking().ToListAsync(ct);
        var items = await _db.HrmWelItems.AsNoTracking().ToListAsync(ct);
        var requests = await _db.HrmWelRequests.AsNoTracking().ToListAsync(ct);
        var payments = await _db.HrmWelPayments.AsNoTracking().ToListAsync(ct);
        var transports = await _db.HrmWelTransports.AsNoTracking().ToListAsync(ct);
        var facilities = await _db.HrmWelFacilities.AsNoTracking().ToListAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().CountAsync(ct);

        var totalCredit = entitlements.Sum(e => e.TotalCredit);
        var usedCredit = entitlements.Sum(e => e.UsedCredit);
        var paidTotal = payments.Where(p => p.Status == "پرداخت‌شده").Sum(p => p.Amount);
        var monthPayments = payments.Where(p => p.PayYear == package.Year && p.PayMonth == 9 && p.Status == "پرداخت‌شده").ToList();

        var companyShare = transports.Sum(t => HrWelfareEngine.CompanyShareOf(t.MonthlyFee, t.CompanySharePercent));
        var personShare = transports.Sum(t => HrWelfareEngine.PersonShareOf(t.MonthlyFee, t.CompanySharePercent));

        return Ok(new
        {
            hasData = true,
            package,
            kpi = new
            {
                persons,
                eligible = entitlements.Count(e => e.Status == "فعال"),
                budget = package.Budget,
                committed = totalCredit,
                budgetUsage = HrWelfareEngine.BudgetUsagePercent(package.Budget, totalCredit),
                credit = totalCredit,
                used = usedCredit,
                remaining = HrWelfareEngine.Remaining(totalCredit, usedCredit),
                burn = HrWelfareEngine.BurnPercent(totalCredit, usedCredit),
                paid = paidTotal
            },
            requests = new
            {
                total = requests.Count,
                pending = requests.Count(r => r.Status == "در انتظار"),
                approved = requests.Count(r => r.Status == "تأییدشده"),
                rejected = requests.Count(r => r.Status == "ردشده"),
                paid = requests.Count(r => r.Status == "پرداخت‌شده"),
                amount = requests.Sum(r => r.Amount)
            },
            payments = new
            {
                total = payments.Count,
                paid = payments.Count(p => p.Status == "پرداخت‌شده"),
                amount = paidTotal,
                thisMonth = monthPayments.Count,
                thisMonthAmount = monthPayments.Sum(p => p.Amount)
            },
            transport = new
            {
                routes = await _db.HrmWelRoutes.AsNoTracking().CountAsync(ct),
                assigned = transports.Count(t => t.Status == "فعال"),
                monthly = transports.Sum(t => t.MonthlyFee),
                companyShare,
                personShare
            },
            facilities = new
            {
                total = facilities.Count,
                active = facilities.Count(f => f.Status == "فعال"),
                monthlyCost = facilities.Sum(f => f.MonthlyCost),
                avgUsage = facilities.Count == 0 ? 0 : (int)Math.Round(facilities.Average(f => f.UsagePercent))
            },
            byCategory = requests
                .GroupBy(r => items.FirstOrDefault(i => i.Id == r.ItemId)?.Category ?? "—")
                .Select(g => new { category = g.Key, count = g.Count(), amount = g.Sum(x => x.Amount) })
                .OrderByDescending(x => x.amount).ToList()
        });
    }

    // ------------------------------------------------------------------ سبدها
    [HttpGet("packages")]
    public async Task<IActionResult> Packages(CancellationToken ct)
    {
        var packages = await _db.HrmWelPackages.AsNoTracking().OrderByDescending(p => p.Year).ToListAsync(ct);
        var rows = packages.Select(p => new
        {
            p.Id, p.Year, p.Code, p.Title, p.Kind, p.PerCapita, p.Budget,
            p.StartDate, p.EndDate, p.Status, p.IsActive
        }).ToList();
        return Ok(new { count = rows.Count, rows });
    }

    // ------------------------------------------------------------------ اقلام
    [HttpGet("items")]
    public async Task<IActionResult> Items([FromQuery] string? category, CancellationToken ct)
    {
        var query = _db.HrmWelItems.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(category)) query = query.Where(i => i.Category == category);
        var items = await query.OrderBy(i => i.Code).ToListAsync(ct);
        var requests = await _db.HrmWelRequests.AsNoTracking().ToListAsync(ct);

        var rows = items.Select(i =>
        {
            var mine = requests.Where(r => r.ItemId == i.Id).ToList();
            return new
            {
                i.Id, i.PackageId, i.Code, i.Title, i.Category, i.Kind, i.Unit, i.UnitPrice, i.Ceiling,
                i.PerPersonLimit, i.Vendor, i.IsActive,
                requests = mine.Count,
                paid = mine.Count(r => r.Status == "پرداخت‌شده"),
                amount = mine.Sum(r => r.Amount)
            };
        }).ToList();

        return Ok(new
        {
            count = rows.Count,
            rows,
            categories = rows.GroupBy(r => r.Category)
                .Select(g => new { category = g.Key, items = g.Count(), amount = g.Sum(x => x.amount) })
                .OrderByDescending(x => x.amount).ToList()
        });
    }

    // ------------------------------------------------------------------ قواعد استحقاق
    [HttpGet("rules")]
    public async Task<IActionResult> Rules(CancellationToken ct)
    {
        var rules = await _db.HrmWelRules.AsNoTracking().OrderByDescending(r => r.Priority).ToListAsync(ct);
        var entitlements = await _db.HrmWelEntitlements.AsNoTracking().ToListAsync(ct);
        var rows = rules.Select(r => new
        {
            r.Id, r.PackageId, r.Code, r.Title, r.EmploymentType, r.MinTenureMonths, r.GradeBand, r.Amount,
            r.Priority, r.IsActive,
            persons = entitlements.Count(e => e.Note != null && e.Note.Contains(r.Code))
        }).ToList();
        return Ok(new { count = rows.Count, rows });
    }

    // ------------------------------------------------------------------ سهمیه‌ها
    [HttpGet("entitlements")]
    public async Task<IActionResult> Entitlements([FromQuery] string? status, [FromQuery] string? q, CancellationToken ct)
    {
        var query = from e in _db.HrmWelEntitlements.AsNoTracking()
                    join p in _db.HrmEmpPersons.AsNoTracking() on e.PersonId equals p.Id
                    select new
                    {
                        e.Id, e.PersonId, e.PackageId, e.Year, e.TotalCredit, e.UsedCredit, e.Status, e.Note,
                        p.PersonnelCode, p.FirstName, p.LastName
                    };
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var needle = q.Trim();
            query = query.Where(x => x.LastName.Contains(needle) || x.PersonnelCode.Contains(needle));
        }
        var rows = await query.OrderByDescending(x => (double)x.TotalCredit).Take(400).ToListAsync(ct);

        var shaped = rows.Select(x => new
        {
            x.Id, x.PersonId, x.PackageId, x.Year, x.TotalCredit, x.UsedCredit, x.Status, x.Note,
            x.PersonnelCode, x.FirstName, x.LastName,
            remaining = HrWelfareEngine.Remaining(x.TotalCredit, x.UsedCredit),
            burn = HrWelfareEngine.BurnPercent(x.TotalCredit, x.UsedCredit)
        }).ToList();

        return Ok(new
        {
            count = shaped.Count,
            totalCredit = shaped.Sum(x => x.TotalCredit),
            usedCredit = shaped.Sum(x => x.UsedCredit),
            rows = shaped
        });
    }

    // ------------------------------------------------------------------ درخواست‌ها
    [HttpGet("requests")]
    public async Task<IActionResult> Requests([FromQuery] string? status, [FromQuery] int? itemId,
        [FromQuery] string? q, CancellationToken ct = default)
    {
        var query = from r in _db.HrmWelRequests.AsNoTracking()
                    join p in _db.HrmEmpPersons.AsNoTracking() on r.PersonId equals p.Id
                    join i in _db.HrmWelItems.AsNoTracking() on r.ItemId equals i.Id
                    select new
                    {
                        r.Id, r.PersonId, r.ItemId, r.RequestDate, r.Qty, r.Amount, r.Status, r.Description,
                        r.DecidedBy, p.PersonnelCode, p.FirstName, p.LastName,
                        itemCode = i.Code, itemTitle = i.Title, category = i.Category, itemKind = i.Kind
                    };
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        if (itemId is > 0) query = query.Where(x => x.ItemId == itemId);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var needle = q.Trim();
            query = query.Where(x => x.LastName.Contains(needle) || x.PersonnelCode.Contains(needle)
                || x.itemTitle.Contains(needle));
        }

        var rows = await query.OrderByDescending(x => x.RequestDate).ThenByDescending(x => x.Id).Take(400).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var approvals = await _db.HrmWelApprovals.AsNoTracking().Where(a => ids.Contains(a.RequestId)).ToListAsync(ct);

        var shaped = rows.Select(r => new
        {
            r.Id, r.PersonId, r.ItemId, r.RequestDate, r.Qty, r.Amount, r.Status, r.Description, r.DecidedBy,
            r.PersonnelCode, r.FirstName, r.LastName, r.itemCode, r.itemTitle, r.category, r.itemKind,
            steps = HrWelfareEngine.ApprovalStepsOf(r.Amount),
            approvals = approvals.Where(a => a.RequestId == r.Id).OrderBy(a => a.Step)
                .Select(a => new { a.Step, a.RoleName, a.ApproverName, a.Action, a.ActionDate, a.Comment }).ToList()
        }).ToList();

        return Ok(new
        {
            count = shaped.Count,
            pending = shaped.Count(x => x.Status == "در انتظار"),
            amount = shaped.Sum(x => x.Amount),
            rows = shaped
        });
    }

    // ------------------------------------------------------------------ پرداخت‌ها
    [HttpGet("payments")]
    public async Task<IActionResult> Payments([FromQuery] int? month, CancellationToken ct)
    {
        var query = from p in _db.HrmWelPayments.AsNoTracking()
                    join r in _db.HrmWelRequests.AsNoTracking() on p.RequestId equals r.Id
                    join e in _db.HrmEmpPersons.AsNoTracking() on r.PersonId equals e.Id
                    join i in _db.HrmWelItems.AsNoTracking() on r.ItemId equals i.Id
                    select new
                    {
                        p.Id, p.RequestId, p.PayYear, p.PayMonth, p.Amount, p.Kind, p.RefNo, p.Status, p.PaidAt,
                        e.PersonnelCode, e.FirstName, e.LastName, itemTitle = i.Title, category = i.Category
                    };
        if (month is > 0) query = query.Where(x => x.PayMonth == month);
        var rows = await query.OrderByDescending(x => x.PayYear).ThenByDescending(x => x.PayMonth)
            .ThenByDescending(x => x.Id).Take(400).ToListAsync(ct);

        var byMonth = rows.GroupBy(x => new { x.PayYear, x.PayMonth })
            .Select(g => new
            {
                payYear = g.Key.PayYear, payMonth = g.Key.PayMonth,
                count = g.Count(), amount = g.Sum(x => x.Amount),
                cash = g.Where(x => x.Kind == "نقدی").Sum(x => x.Amount),
                credit = g.Where(x => x.Kind == "اعتبار").Sum(x => x.Amount)
            }).OrderByDescending(x => x.payYear).ThenByDescending(x => x.payMonth).ToList();

        return Ok(new
        {
            count = rows.Count,
            amount = rows.Sum(x => x.Amount),
            cash = rows.Where(x => x.Kind == "نقدی").Sum(x => x.Amount),
            rows,
            byMonth
        });
    }

    // ------------------------------------------------------------------ مسیرها و ایاب‌وذهاب
    [HttpGet("routes")]
    public async Task<IActionResult> Routes(CancellationToken ct)
    {
        var routes = await _db.HrmWelRoutes.AsNoTracking().OrderBy(r => r.Code).ToListAsync(ct);
        var transports = await _db.HrmWelTransports.AsNoTracking().ToListAsync(ct);
        var rows = routes.Select(r =>
        {
            var mine = transports.Where(t => t.RouteId == r.Id && t.Status == "فعال").ToList();
            return new
            {
                r.Id, r.Code, r.Title, r.Driver, r.Vehicle, r.Capacity, r.Stops, r.MonthlyFee, r.IsActive,
                assigned = mine.Count,
                fill = r.Capacity == 0 ? 0 : (int)Math.Round(mine.Count * 100m / r.Capacity),
                monthly = mine.Sum(t => t.MonthlyFee)
            };
        }).ToList();
        return Ok(new { count = rows.Count, rows });
    }

    [HttpGet("transports")]
    public async Task<IActionResult> Transports(CancellationToken ct)
    {
        var rows = await (
            from t in _db.HrmWelTransports.AsNoTracking()
            join p in _db.HrmEmpPersons.AsNoTracking() on t.PersonId equals p.Id
            join r in _db.HrmWelRoutes.AsNoTracking() on t.RouteId equals r.Id into gr
            from r in gr.DefaultIfEmpty()
            select new
            {
                t.Id, t.PersonId, t.RouteId, t.Kind, t.MonthlyFee, t.CompanySharePercent, t.Status, t.StartDate,
                p.PersonnelCode, p.FirstName, p.LastName,
                routeTitle = r == null ? null : r.Title,
                routeCode = r == null ? null : r.Code
            }).OrderByDescending(x => (double)x.MonthlyFee).Take(300).ToListAsync(ct);

        var shaped = rows.Select(x => new
        {
            x.Id, x.PersonId, x.RouteId, x.Kind, x.MonthlyFee, x.CompanySharePercent, x.Status, x.StartDate,
            x.PersonnelCode, x.FirstName, x.LastName, x.routeTitle, x.routeCode,
            companyShare = HrWelfareEngine.CompanyShareOf(x.MonthlyFee, x.CompanySharePercent),
            personShare = HrWelfareEngine.PersonShareOf(x.MonthlyFee, x.CompanySharePercent)
        }).ToList();

        return Ok(new
        {
            count = shaped.Count,
            monthly = shaped.Sum(x => x.MonthlyFee),
            companyShare = shaped.Sum(x => x.companyShare),
            personShare = shaped.Sum(x => x.personShare),
            rows = shaped
        });
    }

    // ------------------------------------------------------------------ امکانات
    [HttpGet("facilities")]
    public async Task<IActionResult> Facilities(CancellationToken ct)
    {
        var rows = await _db.HrmWelFacilities.AsNoTracking().OrderBy(f => f.Code).ToListAsync(ct);
        return Ok(new
        {
            count = rows.Count,
            monthlyCost = rows.Sum(r => r.MonthlyCost),
            avgUsage = rows.Count == 0 ? 0 : (int)Math.Round(rows.Average(r => r.UsagePercent)),
            rows
        });
    }

    // ------------------------------------------------------------------ پروندهٔ رفاهی یک نفر
    [HttpGet("person/{id:int}")]
    public async Task<IActionResult> Person(int id, CancellationToken ct)
    {
        var person = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (person == null) return NotFound(new { message = "پرسنل یافت نشد." });

        var entitlement = await _db.HrmWelEntitlements.AsNoTracking()
            .Where(e => e.PersonId == id).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);
        var requests = await (
            from r in _db.HrmWelRequests.AsNoTracking()
            where r.PersonId == id
            join i in _db.HrmWelItems.AsNoTracking() on r.ItemId equals i.Id
            select new { r.Id, i.Code, itemTitle = i.Title, category = i.Category, r.Qty, r.Amount, r.Status, r.RequestDate })
            .OrderByDescending(x => x.RequestDate).ToListAsync(ct);
        var payments = await (
            from p in _db.HrmWelPayments.AsNoTracking()
            join r in _db.HrmWelRequests.AsNoTracking() on p.RequestId equals r.Id
            where r.PersonId == id
            join i in _db.HrmWelItems.AsNoTracking() on r.ItemId equals i.Id
            select new { p.Id, p.PayYear, p.PayMonth, p.Amount, p.Kind, p.RefNo, p.Status, itemTitle = i.Title })
            .OrderByDescending(x => x.PayYear).ThenByDescending(x => x.PayMonth).ToListAsync(ct);
        var transport = await _db.HrmWelTransports.AsNoTracking()
            .Where(t => t.PersonId == id).OrderByDescending(t => t.Id).FirstOrDefaultAsync(ct);
        var route = transport?.RouteId is int rid
            ? await _db.HrmWelRoutes.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rid, ct)
            : null;

        var total = entitlement?.TotalCredit ?? 0m;
        var used = entitlement?.UsedCredit ?? 0m;
        return Ok(new
        {
            person = new { person.Id, person.PersonnelCode, person.FirstName, person.LastName },
            entitlement,
            summary = new
            {
                total, used,
                remaining = HrWelfareEngine.Remaining(total, used),
                burn = HrWelfareEngine.BurnPercent(total, used),
                requests = requests.Count,
                pending = requests.Count(r => r.Status == "در انتظار"),
                paid = payments.Where(p => p.Status == "پرداخت‌شده").Sum(p => p.Amount)
            },
            requests,
            payments,
            transport = transport == null ? null : new
            {
                transport.Id, transport.Kind, transport.MonthlyFee, transport.CompanySharePercent, transport.Status,
                routeTitle = route?.Title, routeCode = route?.Code,
                companyShare = HrWelfareEngine.CompanyShareOf(transport.MonthlyFee, transport.CompanySharePercent),
                personShare = HrWelfareEngine.PersonShareOf(transport.MonthlyFee, transport.CompanySharePercent)
            }
        });
    }

    // ------------------------------------------------------------------ نقشهٔ راه (مشترک با فاز ۶)

    // ------------------------------------------------------------------ درخواست جدید
    [HttpPost("requests")]
    public async Task<IActionResult> AddRequest([FromBody] RequestInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var item = await _db.HrmWelItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == input.ItemId, ct);
        if (item == null) return NotFound(new { message = "قلم رفاهی یافت نشد." });
        if (!await _db.HrmEmpPersons.AnyAsync(p => p.Id == input.PersonId, ct))
            return NotFound(new { message = "پرسنل یافت نشد." });

        var ent = await _db.HrmWelEntitlements.AsNoTracking()
            .Where(e => e.PersonId == input.PersonId).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);
        if (ent == null) return BadRequest(new { message = "برای این پرسنل سهمیهٔ رفاهی ثبت نشده است." });
        if (ent.Status != "فعال") return BadRequest(new { message = "سهمیهٔ این پرسنل فعال نیست (" + ent.Status + ")." });

        var qty = Math.Max(1, Math.Min(item.PerPersonLimit, input.Qty));
        var amount = HrWelfareEngine.RequestAmount(item.UnitPrice, qty, item.Ceiling);
        var remaining = HrWelfareEngine.Remaining(ent.TotalCredit, ent.UsedCredit);
        if (amount > remaining)
            return BadRequest(new { message = "مبلغ درخواست از اعتبار باقی‌مانده (" + remaining.ToString("N0") + ") بیشتر است." });

        var row = new HrmWelRequest
        {
            PersonId = input.PersonId, ItemId = item.Id, EntitlementId = ent.Id,
            RequestDate = string.IsNullOrWhiteSpace(input.Date) ? HrmPersianCalendar.Today() : input.Date!,
            Qty = qty, Amount = amount, Status = "در انتظار", Description = input.Description
        };
        _db.HrmWelRequests.Add(row);
        await _db.SaveChangesAsync(ct);

        return StatusCode(StatusCodes.Status201Created, new
        {
            id = row.Id, amount, steps = HrWelfareEngine.ApprovalStepsOf(amount),
            message = "درخواست ثبت شد و در گردش تأیید قرار گرفت."
        });
    }

    // ------------------------------------------------------------------ تصمیم تأیید
    [HttpPost("requests/{id:int}/decide")]
    public async Task<IActionResult> Decide(int id, [FromBody] DecideInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmWelRequests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row == null) return NotFound(new { message = "درخواست یافت نشد." });
        if (!HrWelfareEngine.IsDecidable(row.Status))
            return BadRequest(new { message = "این درخواست قبلاً تصمیم‌گیری شده است (" + row.Status + ")." });

        var steps = HrWelfareEngine.ApprovalStepsOf(row.Amount);
        var done = await _db.HrmWelApprovals.CountAsync(a => a.RequestId == id, ct);
        var step = Math.Min(steps.Length, done + 1);

        _db.HrmWelApprovals.Add(new HrmWelApproval
        {
            RequestId = id, Step = step, RoleName = steps[step - 1],
            ApproverName = input.ApproverName, Action = input.Decision,
            ActionDate = HrmPersianCalendar.Today(), Comment = input.Comment
        });

        var finished = input.Decision == "رد" || step >= steps.Length;
        if (finished)
        {
            row.Status = HrWelfareEngine.StatusAfter(input.Decision);
            row.DecidedBy = input.ApproverName;
            row.DecidedAt = DateTime.Now;
        }
        await _db.SaveChangesAsync(ct);

        return Ok(new
        {
            message = finished ? "درخواست " + row.Status + "." : "مرحلهٔ " + step + " تأیید شد؛ در انتظار مرحلهٔ بعد.",
            row.Status, step, totalSteps = steps.Length
        });
    }

    // ------------------------------------------------------------------ تسویه و پرداخت
    [HttpPost("requests/{id:int}/pay")]
    public async Task<IActionResult> Pay(int id, [FromBody] PayInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmWelRequests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row == null) return NotFound(new { message = "درخواست یافت نشد." });
        if (row.Status != "تأییدشده")
            return BadRequest(new { message = "فقط درخواست تأییدشده قابل پرداخت است (وضعیت فعلی: " + row.Status + ")." });

        var item = await _db.HrmWelItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == row.ItemId, ct);
        var kind = item?.Kind == "اعتبار" ? "اعتبار" : "نقدی";
        var seq = await _db.HrmWelPayments.CountAsync(ct) + 1;

        var payment = new HrmWelPayment
        {
            RequestId = row.Id, PayYear = input.Year, PayMonth = input.MonthNo, Amount = row.Amount,
            Kind = kind, RefNo = $"WEL-{input.Year}-{input.MonthNo:00}-{seq:0000}",
            Status = "پرداخت‌شده", PaidAt = DateTime.Now
        };
        _db.HrmWelPayments.Add(payment);
        row.Status = "پرداخت‌شده";

        if (kind == "نقدی")
        {
            _db.HrmPayAdjustments.Add(new HrmPayAdjustment
            {
                PersonId = row.PersonId, Year = input.Year, MonthNo = input.MonthNo,
                ComponentCode = "WELFARE", Kind = "مزایا", Amount = row.Amount,
                Reason = $"مزایای رفاهی {item?.Title ?? "قلم رفاهی"} — {payment.RefNo}",
                Status = "تأیید", CreatedAt = DateTime.Now
            });
        }

        var ent = await _db.HrmWelEntitlements.FirstOrDefaultAsync(e => e.PersonId == row.PersonId, ct);
        if (ent != null)
        {
            ent.UsedCredit += row.Amount;
            if (ent.TotalCredit > 0 && ent.UsedCredit >= ent.TotalCredit) ent.Status = "پایان‌یافته";
        }
        await _db.SaveChangesAsync(ct);

        if (kind == "نقدی")
            try { await HrPayrollEngine.CalculateAsync(_db, input.Year, input.MonthNo, ct); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = "تغییرات ثبت شد، اما محاسبهٔ حقوق انجام نشد: " + ex.Message }); }
        catch (HrBranchCalendarService.BranchCalendarNotConfiguredException ex) { return Conflict(new { message = "تغییرات ثبت شد، اما محاسبهٔ حقوق انجام نشد: " + ex.Message, problems = ex.Problems }); }

        return Ok(new
        {
            message = "پرداخت ثبت شد" + (kind == "نقدی" ? " و به مزایای فیش حقوقی اضافه شد." : "."),
            payment.Id, payment.RefNo, kind, amount = row.Amount
        });
    }

    // ------------------------------------------------------------------ تخصیص ایاب‌وذهاب
    [HttpPost("transports")]
    public async Task<IActionResult> AddTransport([FromBody] TransportInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (!await _db.HrmEmpPersons.AnyAsync(p => p.Id == input.PersonId, ct))
            return NotFound(new { message = "پرسنل یافت نشد." });

        var route = input.RouteId is int rid
            ? await _db.HrmWelRoutes.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rid, ct)
            : null;
        var fee = input.MonthlyFee > 0 ? input.MonthlyFee : (route?.MonthlyFee ?? 0m);

        var row = new HrmWelTransport
        {
            PersonId = input.PersonId, RouteId = route?.Id,
            Kind = route != null ? "سرویس" : "خودرو شخصی",
            MonthlyFee = fee, CompanySharePercent = Math.Clamp(input.CompanySharePercent, 0m, 100m),
            Status = "فعال", StartDate = string.IsNullOrWhiteSpace(input.StartDate) ? HrmPersianCalendar.Today() : input.StartDate!
        };
        _db.HrmWelTransports.Add(row);
        await _db.SaveChangesAsync(ct);

        return StatusCode(StatusCodes.Status201Created, new
        {
            id = row.Id,
            companyShare = HrWelfareEngine.CompanyShareOf(row.MonthlyFee, row.CompanySharePercent),
            personShare = HrWelfareEngine.PersonShareOf(row.MonthlyFee, row.CompanySharePercent),
            message = "ایاب‌وذهاب ثبت شد."
        });
    }

    // ==================================================================
    // فاز ۷ (فرم‌های ورود داده) — سبد، قلم، قاعده، سهمیه، درخواست،
    // مسیر، ایاب‌وذهاب، امکانات و پرداخت: ایجاد/ویرایش/حذف + فهرست‌های کمکی
    // ==================================================================
    private static readonly string[] PkgKinds = { "نقدی", "غیرنقدی", "ترکیبی" };
    private static readonly string[] PkgStatuses = { "فعال", "بسته", "پیش‌نویس" };
    private static readonly string[] ItemKinds = { "اعتبار", "کالا", "خدمت" };
    private static readonly string[] EmpTypes = { "رسمی", "پیمانی", "قراردادی", "ساعتی" };
    private static readonly string[] GradeBands = { "A", "B", "C" };
    private static readonly string[] FacKinds = { "ورزشی", "غذاخوری", "درمانی", "فرهنگی" };
    private static readonly string[] FacStatuses = { "فعال", "در حال تعمیر" };
    private static readonly string[] EntStatuses = { "فعال", "مسدود", "پایان‌یافته" };

    private static bool IsJalaliDate(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return false;
        var parts = v.Trim().Split('/');
        return parts.Length == 3
               && parts[0].Length == 4 && int.TryParse(parts[0], out var y) && y is >= 1300 and <= 1500
               && int.TryParse(parts[1], out var m) && m is >= 1 and <= 12
               && int.TryParse(parts[2], out var d) && d is >= 1 and <= 31;
    }

    private static string? Cl(string? v, int max)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var t = v.Trim();
        return t.Length <= max ? t : t[..max];
    }

    /// <summary>فهرست‌های کمکی همهٔ فرم‌ها در یک درخواست.</summary>
    [HttpGet("lookups")]
    public async Task<IActionResult> Lookups(CancellationToken ct)
    {
        var packages = await _db.HrmWelPackages.AsNoTracking().OrderByDescending(x => x.Year)
            .Select(x => new
            {
                x.Id, x.Year, x.Code, x.Title, x.Kind, x.PerCapita, x.Budget, x.StartDate, x.EndDate, x.Status, x.IsActive
            }).ToListAsync(ct);
        var items = await _db.HrmWelItems.AsNoTracking().OrderBy(x => x.Code)
            .Select(x => new { x.Id, x.Code, x.Title, x.Category, x.Kind, x.Unit, x.UnitPrice, x.Ceiling, x.PerPersonLimit, x.IsActive }).ToListAsync(ct);
        var routes = await _db.HrmWelRoutes.AsNoTracking().OrderBy(x => x.Code)
            .Select(x => new { x.Id, x.Code, x.Title, x.Capacity, x.MonthlyFee, x.IsActive }).ToListAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().OrderBy(x => x.PersonnelCode).Take(500)
            .Select(x => new { x.Id, x.PersonnelCode, x.FirstName, x.LastName }).ToListAsync(ct);
        return Ok(new
        {
            packages, items, routes, persons,
            pkgKinds = PkgKinds, pkgStatuses = PkgStatuses, itemKinds = ItemKinds,
            empTypes = EmpTypes, gradeBands = GradeBands, facKinds = FacKinds,
            facStatuses = FacStatuses, entStatuses = EntStatuses
        });
    }

    // ------------------------------------------------------------------ سبد رفاهی
    public sealed record PackageInput(short Year, string? Code, string? Title, string? Kind,
        decimal PerCapita, decimal Budget, string? StartDate, string? EndDate, string? Status, bool IsActive);

    private static string? PackageError(PackageInput i)
    {
        if (i.Year is < 1390 or > 1450) return "سال سبد باید بین ۱۳۹۰ و ۱۴۵۰ باشد.";
        if (string.IsNullOrWhiteSpace(i.Code) || string.IsNullOrWhiteSpace(i.Title))
            return "کد و عنوان سبد الزامی است.";
        if (!string.IsNullOrWhiteSpace(i.Kind) && !PkgKinds.Contains(i.Kind.Trim()))
            return "نوع سبد باید «نقدی»، «غیرنقدی» یا «ترکیبی» باشد.";
        if (!string.IsNullOrWhiteSpace(i.Status) && !PkgStatuses.Contains(i.Status.Trim()))
            return "وضعیت سبد باید «فعال»، «بسته» یا «پیش‌نویس» باشد.";
        if (i.PerCapita < 0) return "سرانهٔ سبد نمی‌تواند منفی باشد.";
        if (i.Budget < 0) return "بودجهٔ سبد نمی‌تواند منفی باشد.";
        if (i.Budget > 0 && i.PerCapita > i.Budget) return "سرانهٔ سبد از بودجهٔ کل بیشتر است.";
        if (!string.IsNullOrWhiteSpace(i.StartDate) && !IsJalaliDate(i.StartDate))
            return "تاریخ شروع باید به شکل ۱۴۰۵/۰۹/۰۱ باشد.";
        if (!string.IsNullOrWhiteSpace(i.EndDate) && !IsJalaliDate(i.EndDate))
            return "تاریخ پایان باید به شکل ۱۴۰۵/۰۹/۰۱ باشد.";
        if (!string.IsNullOrWhiteSpace(i.StartDate) && !string.IsNullOrWhiteSpace(i.EndDate)
            && string.CompareOrdinal(i.EndDate!.Trim(), i.StartDate!.Trim()) < 0)
            return "تاریخ پایان نباید پیش از تاریخ شروع باشد.";
        return null;
    }

    [HttpPost("packages")]
    public async Task<IActionResult> AddPackage([FromBody] PackageInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (PackageError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmWelPackages.AnyAsync(x => x.Year == input.Year && x.Code == code, ct))
            return Conflict(new { message = "سبدی با این کد در همین سال ثبت شده است." });

        var row = new HrmWelPackage
        {
            Year = input.Year, Code = code, Title = input.Title!.Trim(),
            Kind = Cl(input.Kind, 20) ?? "ترکیبی", PerCapita = input.PerCapita, Budget = input.Budget,
            StartDate = Cl(input.StartDate, 10) ?? "", EndDate = Cl(input.EndDate, 10) ?? "",
            Status = Cl(input.Status, 20) ?? "پیش‌نویس", IsActive = input.IsActive
        };
        _db.HrmWelPackages.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { id = row.Id, message = "سبد رفاهی ثبت شد." });
    }

    [HttpPut("packages/{id:int}")]
    public async Task<IActionResult> UpdatePackage(int id, [FromBody] PackageInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmWelPackages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "سبد رفاهی یافت نشد." });
        if (PackageError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmWelPackages.AnyAsync(x => x.Id != id && x.Year == input.Year && x.Code == code, ct))
            return Conflict(new { message = "سبدی با این کد در همین سال ثبت شده است." });

        row.Year = input.Year; row.Code = code; row.Title = input.Title!.Trim();
        row.Kind = Cl(input.Kind, 20) ?? row.Kind; row.PerCapita = input.PerCapita; row.Budget = input.Budget;
        row.StartDate = Cl(input.StartDate, 10) ?? ""; row.EndDate = Cl(input.EndDate, 10) ?? "";
        row.Status = Cl(input.Status, 20) ?? row.Status; row.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "سبد رفاهی ذخیره شد.", id });
    }

    [HttpDelete("packages/{id:int}")]
    public async Task<IActionResult> DeletePackage(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmWelPackages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "سبد رفاهی یافت نشد." });
        var items = await _db.HrmWelItems.CountAsync(x => x.PackageId == id, ct);
        if (items > 0) return Conflict(new { message = $"این سبد {items} قلم رفاهی دارد؛ ابتدا اقلام را جابه‌جا یا حذف کنید." });
        var rules = await _db.HrmWelRules.CountAsync(x => x.PackageId == id, ct);
        if (rules > 0) return Conflict(new { message = $"این سبد {rules} قاعدهٔ استحقاق دارد؛ ابتدا قواعد را حذف کنید." });
        var ents = await _db.HrmWelEntitlements.CountAsync(x => x.PackageId == id, ct);
        if (ents > 0) return Conflict(new { message = $"برای این سبد {ents} سهمیهٔ پرسنلی صادر شده است؛ حذف مجاز نیست." });
        _db.HrmWelPackages.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ قلم رفاهی
    public sealed record ItemInput(int PackageId, string? Code, string? Title, string? Category, string? Kind,
        string? Unit, decimal UnitPrice, decimal Ceiling, int PerPersonLimit, string? Vendor, bool IsActive);

    private static string? ItemError(ItemInput i)
    {
        if (i.PackageId <= 0) return "انتخاب سبد الزامی است.";
        if (string.IsNullOrWhiteSpace(i.Code) || string.IsNullOrWhiteSpace(i.Title))
            return "کد و عنوان قلم الزامی است.";
        if (string.IsNullOrWhiteSpace(i.Category)) return "دستهٔ قلم رفاهی الزامی است.";
        if (!string.IsNullOrWhiteSpace(i.Kind) && !ItemKinds.Contains(i.Kind.Trim()))
            return "نوع قلم باید «اعتبار»، «کالا» یا «خدمت» باشد.";
        if (i.UnitPrice < 0) return "قیمت واحد نمی‌تواند منفی باشد.";
        if (i.Ceiling < 0) return "سقف قلم نمی‌تواند منفی باشد.";
        if (i.Ceiling > 0 && i.Ceiling < i.UnitPrice) return "سقف قلم از قیمت واحد کمتر است.";
        if (i.PerPersonLimit is < 1 or > 100) return "سهمیهٔ هر نفر باید بین ۱ تا ۱۰۰ باشد.";
        return null;
    }

    [HttpPost("items")]
    public async Task<IActionResult> AddItem([FromBody] ItemInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (ItemError(input) is { } err) return BadRequest(new { message = err });
        if (!await _db.HrmWelPackages.AnyAsync(x => x.Id == input.PackageId, ct))
            return BadRequest(new { message = "سبد انتخابی معتبر نیست." });
        var code = input.Code!.Trim();
        if (await _db.HrmWelItems.AnyAsync(x => x.PackageId == input.PackageId && x.Code == code, ct))
            return Conflict(new { message = "قلمی با این کد در همین سبد ثبت شده است." });

        var row = new HrmWelItem
        {
            PackageId = input.PackageId, Code = code, Title = input.Title!.Trim(),
            Category = Cl(input.Category, 30) ?? "عمومی", Kind = Cl(input.Kind, 20) ?? "کالا",
            Unit = Cl(input.Unit, 20) ?? "عدد", UnitPrice = input.UnitPrice, Ceiling = input.Ceiling,
            PerPersonLimit = input.PerPersonLimit, Vendor = Cl(input.Vendor, 80), IsActive = input.IsActive
        };
        _db.HrmWelItems.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { id = row.Id, message = "قلم رفاهی ثبت شد." });
    }

    [HttpPut("items/{id:int}")]
    public async Task<IActionResult> UpdateItem(int id, [FromBody] ItemInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmWelItems.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "قلم رفاهی یافت نشد." });
        if (ItemError(input) is { } err) return BadRequest(new { message = err });
        if (!await _db.HrmWelPackages.AnyAsync(x => x.Id == input.PackageId, ct))
            return BadRequest(new { message = "سبد انتخابی معتبر نیست." });
        var code = input.Code!.Trim();
        if (await _db.HrmWelItems.AnyAsync(x => x.Id != id && x.PackageId == input.PackageId && x.Code == code, ct))
            return Conflict(new { message = "قلمی با این کد در همین سبد ثبت شده است." });

        row.PackageId = input.PackageId; row.Code = code; row.Title = input.Title!.Trim();
        row.Category = Cl(input.Category, 30) ?? row.Category; row.Kind = Cl(input.Kind, 20) ?? row.Kind;
        row.Unit = Cl(input.Unit, 20) ?? row.Unit; row.UnitPrice = input.UnitPrice; row.Ceiling = input.Ceiling;
        row.PerPersonLimit = input.PerPersonLimit; row.Vendor = Cl(input.Vendor, 80); row.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "قلم رفاهی ذخیره شد.", id });
    }

    [HttpDelete("items/{id:int}")]
    public async Task<IActionResult> DeleteItem(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmWelItems.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "قلم رفاهی یافت نشد." });
        var reqs = await _db.HrmWelRequests.CountAsync(x => x.ItemId == id, ct);
        if (reqs > 0) return Conflict(new { message = $"برای این قلم {reqs} درخواست ثبت شده است؛ حذف مجاز نیست." });
        _db.HrmWelItems.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ قاعدهٔ استحقاق
    public sealed record RuleInput(int PackageId, string? Code, string? Title, string? EmploymentType,
        int MinTenureMonths, string? GradeBand, decimal Amount, int Priority, bool IsActive);

    private static string? RuleError(RuleInput i)
    {
        if (i.PackageId <= 0) return "انتخاب سبد الزامی است.";
        if (string.IsNullOrWhiteSpace(i.Code) || string.IsNullOrWhiteSpace(i.Title))
            return "کد و عنوان قاعده الزامی است.";
        if (!string.IsNullOrWhiteSpace(i.EmploymentType) && !EmpTypes.Contains(i.EmploymentType.Trim()))
            return "نوع استخدام باید «رسمی»، «پیمانی»، «قراردادی» یا «ساعتی» باشد.";
        if (!string.IsNullOrWhiteSpace(i.GradeBand) && !GradeBands.Contains(i.GradeBand.Trim().ToUpperInvariant()))
            return "گروه شغلی باید A، B یا C باشد.";
        if (i.MinTenureMonths is < 0 or > 600) return "حداقل سابقه باید بین ۰ تا ۶۰۰ ماه باشد.";
        if (i.Amount < 0) return "مبلغ قاعده نمی‌تواند منفی باشد.";
        if (i.Priority is < 0 or > 100) return "اولویت باید بین ۰ تا ۱۰۰ باشد.";
        return null;
    }

    [HttpPost("rules")]
    public async Task<IActionResult> AddRule([FromBody] RuleInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (RuleError(input) is { } err) return BadRequest(new { message = err });
        if (!await _db.HrmWelPackages.AnyAsync(x => x.Id == input.PackageId, ct))
            return BadRequest(new { message = "سبد انتخابی معتبر نیست." });
        var code = input.Code!.Trim();
        if (await _db.HrmWelRules.AnyAsync(x => x.PackageId == input.PackageId && x.Code == code, ct))
            return Conflict(new { message = "قاعده‌ای با این کد در همین سبد ثبت شده است." });

        var row = new HrmWelRule
        {
            PackageId = input.PackageId, Code = code, Title = input.Title!.Trim(),
            EmploymentType = Cl(input.EmploymentType, 30), MinTenureMonths = input.MinTenureMonths,
            GradeBand = Cl(input.GradeBand?.ToUpperInvariant(), 20), Amount = input.Amount,
            Priority = input.Priority, IsActive = input.IsActive
        };
        _db.HrmWelRules.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { id = row.Id, message = "قاعدهٔ استحقاق ثبت شد." });
    }

    [HttpPut("rules/{id:int}")]
    public async Task<IActionResult> UpdateRule(int id, [FromBody] RuleInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmWelRules.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "قاعدهٔ استحقاق یافت نشد." });
        if (RuleError(input) is { } err) return BadRequest(new { message = err });
        if (!await _db.HrmWelPackages.AnyAsync(x => x.Id == input.PackageId, ct))
            return BadRequest(new { message = "سبد انتخابی معتبر نیست." });
        var code = input.Code!.Trim();
        if (await _db.HrmWelRules.AnyAsync(x => x.Id != id && x.PackageId == input.PackageId && x.Code == code, ct))
            return Conflict(new { message = "قاعده‌ای با این کد در همین سبد ثبت شده است." });

        row.PackageId = input.PackageId; row.Code = code; row.Title = input.Title!.Trim();
        row.EmploymentType = Cl(input.EmploymentType, 30); row.MinTenureMonths = input.MinTenureMonths;
        row.GradeBand = Cl(input.GradeBand?.ToUpperInvariant(), 20); row.Amount = input.Amount;
        row.Priority = input.Priority; row.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "قاعدهٔ استحقاق ذخیره شد.", id });
    }

    [HttpDelete("rules/{id:int}")]
    public async Task<IActionResult> DeleteRule(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmWelRules.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "قاعدهٔ استحقاق یافت نشد." });
        _db.HrmWelRules.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ سهمیهٔ پرسنلی
    public sealed record EntitlementInput(int PersonId, int PackageId, short Year, decimal TotalCredit,
        decimal UsedCredit, string? Status, string? Note);

    private static string? EntitlementError(EntitlementInput i)
    {
        if (i.PersonId <= 0) return "انتخاب پرسنل الزامی است.";
        if (i.PackageId <= 0) return "انتخاب سبد الزامی است.";
        if (i.Year is < 1390 or > 1450) return "سال سهمیه باید بین ۱۳۹۰ و ۱۴۵۰ باشد.";
        if (i.TotalCredit < 0) return "اعتبار کل نمی‌تواند منفی باشد.";
        if (i.UsedCredit < 0) return "اعتبار مصرف‌شده نمی‌تواند منفی باشد.";
        if (i.UsedCredit > i.TotalCredit) return "اعتبار مصرف‌شده از اعتبار کل بیشتر است.";
        if (!string.IsNullOrWhiteSpace(i.Status) && !EntStatuses.Contains(i.Status.Trim()))
            return "وضعیت سهمیه باید «فعال»، «مسدود» یا «پایان‌یافته» باشد.";
        return null;
    }

    [HttpPost("entitlements")]
    public async Task<IActionResult> AddEntitlement([FromBody] EntitlementInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (EntitlementError(input) is { } err) return BadRequest(new { message = err });
        if (!await _db.HrmEmpPersons.AnyAsync(p => p.Id == input.PersonId, ct))
            return NotFound(new { message = "پرسنل یافت نشد." });
        if (!await _db.HrmWelPackages.AnyAsync(p => p.Id == input.PackageId, ct))
            return BadRequest(new { message = "سبد انتخابی معتبر نیست." });
        if (await _db.HrmWelEntitlements.AnyAsync(e => e.PersonId == input.PersonId && e.Year == input.Year, ct))
            return Conflict(new { message = "برای این پرسنل در همین سال سهمیه ثبت شده است." });

        var row = new HrmWelEntitlement
        {
            PersonId = input.PersonId, PackageId = input.PackageId, Year = input.Year,
            TotalCredit = input.TotalCredit, UsedCredit = input.UsedCredit,
            Status = Cl(input.Status, 20) ?? "فعال", Note = Cl(input.Note, 200), ComputedAt = DateTime.Now
        };
        _db.HrmWelEntitlements.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new
        {
            id = row.Id, remaining = HrWelfareEngine.Remaining(row.TotalCredit, row.UsedCredit),
            message = "سهمیهٔ رفاهی صادر شد."
        });
    }

    [HttpPut("entitlements/{id:int}")]
    public async Task<IActionResult> UpdateEntitlement(int id, [FromBody] EntitlementInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmWelEntitlements.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "سهمیه یافت نشد." });
        if (EntitlementError(input) is { } err) return BadRequest(new { message = err });
        if (await _db.HrmWelEntitlements.AnyAsync(e => e.Id != id && e.PersonId == input.PersonId && e.Year == input.Year, ct))
            return Conflict(new { message = "برای این پرسنل در همین سال سهمیه ثبت شده است." });

        row.PersonId = input.PersonId; row.PackageId = input.PackageId; row.Year = input.Year;
        row.TotalCredit = input.TotalCredit; row.UsedCredit = input.UsedCredit;
        row.Status = Cl(input.Status, 20) ?? row.Status;
        if (row.Status != "مسدود" && row.TotalCredit > 0 && row.UsedCredit >= row.TotalCredit) row.Status = "پایان‌یافته";
        row.Note = Cl(input.Note, 200); row.ComputedAt = DateTime.Now;
        await _db.SaveChangesAsync(ct);
        return Ok(new
        {
            message = "سهمیه ذخیره شد.", id, row.Status,
            remaining = HrWelfareEngine.Remaining(row.TotalCredit, row.UsedCredit),
            burn = HrWelfareEngine.BurnPercent(row.TotalCredit, row.UsedCredit)
        });
    }

    [HttpDelete("entitlements/{id:int}")]
    public async Task<IActionResult> DeleteEntitlement(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmWelEntitlements.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "سهمیه یافت نشد." });
        var reqs = await _db.HrmWelRequests.CountAsync(r => r.EntitlementId == id, ct);
        if (reqs > 0) return Conflict(new { message = $"برای این سهمیه {reqs} درخواست ثبت شده است؛ حذف مجاز نیست." });
        _db.HrmWelEntitlements.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ ویرایش/حذف درخواست
    public sealed record RequestEditInput(int Qty, string? Date, string? Description);

    [HttpPut("requests/{id:int}")]
    public async Task<IActionResult> UpdateRequest(int id, [FromBody] RequestEditInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmWelRequests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row == null) return NotFound(new { message = "درخواست یافت نشد." });
        if (row.Status != "در انتظار")
            return BadRequest(new { message = "فقط درخواست «در انتظار» قابل ویرایش است (وضعیت فعلی: " + row.Status + ")." });
        if (input.Qty is < 1 or > 100) return BadRequest(new { message = "تعداد باید بین ۱ تا ۱۰۰ باشد." });
        if (!string.IsNullOrWhiteSpace(input.Date) && !IsJalaliDate(input.Date))
            return BadRequest(new { message = "تاریخ درخواست باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });

        var item = await _db.HrmWelItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == row.ItemId, ct);
        if (item == null) return BadRequest(new { message = "قلم رفاهی این درخواست یافت نشد." });
        if (input.Qty > item.PerPersonLimit)
            return BadRequest(new { message = $"سهمیهٔ هر نفر برای این قلم {item.PerPersonLimit} عدد است." });

        var qty = input.Qty;
        var amount = HrWelfareEngine.RequestAmount(item.UnitPrice, qty, item.Ceiling);
        var ent = row.EntitlementId is int eid
            ? await _db.HrmWelEntitlements.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eid, ct)
            : await _db.HrmWelEntitlements.AsNoTracking().Where(e => e.PersonId == row.PersonId)
                .OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);
        if (ent != null)
        {
            var remaining = HrWelfareEngine.Remaining(ent.TotalCredit, ent.UsedCredit);
            if (amount > remaining)
                return BadRequest(new { message = "مبلغ درخواست از اعتبار باقی‌مانده (" + remaining.ToString("N0") + ") بیشتر است." });
        }

        row.Qty = qty; row.Amount = amount;
        if (!string.IsNullOrWhiteSpace(input.Date)) row.RequestDate = input.Date!.Trim();
        row.Description = Cl(input.Description, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "درخواست ویرایش شد.", id, amount, steps = HrWelfareEngine.ApprovalStepsOf(amount) });
    }

    [HttpDelete("requests/{id:int}")]
    public async Task<IActionResult> DeleteRequest(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmWelRequests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row == null) return NotFound(new { message = "درخواست یافت نشد." });
        if (row.Status == "پرداخت‌شده")
            return Conflict(new { message = "این درخواست پرداخت شده است؛ ابتدا پرداخت را برگشت بزنید." });
        var approvals = await _db.HrmWelApprovals.Where(a => a.RequestId == id).ToListAsync(ct);
        _db.HrmWelApprovals.RemoveRange(approvals);
        _db.HrmWelRequests.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id, approvals = approvals.Count });
    }

    // ------------------------------------------------------------------ مسیر ایاب‌وذهاب
    public sealed record RouteInput(string? Code, string? Title, string? Driver, string? Vehicle,
        int Capacity, string? Stops, decimal MonthlyFee, bool IsActive);

    private static string? RouteError(RouteInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Code) || string.IsNullOrWhiteSpace(i.Title))
            return "کد و عنوان مسیر الزامی است.";
        if (i.Capacity is < 1 or > 200) return "ظرفیت مسیر باید بین ۱ تا ۲۰۰ نفر باشد.";
        if (i.MonthlyFee < 0) return "هزینهٔ ماهانه نمی‌تواند منفی باشد.";
        return null;
    }

    [HttpPost("routes")]
    public async Task<IActionResult> AddRoute([FromBody] RouteInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (RouteError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmWelRoutes.AnyAsync(x => x.Code == code, ct))
            return Conflict(new { message = "مسیری با این کد ثبت شده است." });

        var row = new HrmWelRoute
        {
            Code = code, Title = input.Title!.Trim(), Driver = Cl(input.Driver, 80),
            Vehicle = Cl(input.Vehicle, 60), Capacity = input.Capacity, Stops = Cl(input.Stops, 200),
            MonthlyFee = input.MonthlyFee, IsActive = input.IsActive
        };
        _db.HrmWelRoutes.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { id = row.Id, message = "مسیر ایاب‌وذهاب ثبت شد." });
    }

    [HttpPut("routes/{id:int}")]
    public async Task<IActionResult> UpdateRoute(int id, [FromBody] RouteInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmWelRoutes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "مسیر یافت نشد." });
        if (RouteError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmWelRoutes.AnyAsync(x => x.Id != id && x.Code == code, ct))
            return Conflict(new { message = "مسیری با این کد ثبت شده است." });
        var assigned = await _db.HrmWelTransports.CountAsync(t => t.RouteId == id && t.Status == "فعال", ct);
        if (input.Capacity > 0 && assigned > input.Capacity)
            return BadRequest(new { message = $"ظرفیت جدید از {assigned} نفر تخصیص‌یافتهٔ فعلی کمتر است." });

        row.Code = code; row.Title = input.Title!.Trim(); row.Driver = Cl(input.Driver, 80);
        row.Vehicle = Cl(input.Vehicle, 60); row.Capacity = input.Capacity; row.Stops = Cl(input.Stops, 200);
        row.MonthlyFee = input.MonthlyFee; row.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "مسیر ذخیره شد.", id });
    }

    [HttpDelete("routes/{id:int}")]
    public async Task<IActionResult> DeleteRoute(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmWelRoutes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "مسیر یافت نشد." });
        var used = await _db.HrmWelTransports.CountAsync(t => t.RouteId == id, ct);
        if (used > 0) return Conflict(new { message = $"این مسیر به {used} پرسنل تخصیص یافته است؛ ابتدا تخصیص‌ها را تغییر دهید." });
        _db.HrmWelRoutes.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ تخصیص ایاب‌وذهاب
    public sealed record TransportEditInput(int? RouteId, decimal MonthlyFee, decimal CompanySharePercent,
        string? Status, string? StartDate);

    [HttpPut("transports/{id:int}")]
    public async Task<IActionResult> UpdateTransport(int id, [FromBody] TransportEditInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmWelTransports.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "تخصیص ایاب‌وذهاب یافت نشد." });
        if (input.CompanySharePercent is < 0 or > 100)
            return BadRequest(new { message = "درصد سهم شرکت باید بین ۰ تا ۱۰۰ باشد." });
        if (input.MonthlyFee < 0) return BadRequest(new { message = "هزینهٔ ماهانه نمی‌تواند منفی باشد." });
        if (!string.IsNullOrWhiteSpace(input.Status) && input.Status != "فعال" && input.Status != "غیرفعال")
            return BadRequest(new { message = "وضعیت تخصیص باید «فعال» یا «غیرفعال» باشد." });
        if (!string.IsNullOrWhiteSpace(input.StartDate) && !IsJalaliDate(input.StartDate))
            return BadRequest(new { message = "تاریخ شروع باید به شکل ۱۴۰۵/۰۹/۰۱ باشد." });

        HrmWelRoute? route = null;
        if (input.RouteId is int rid && rid > 0)
        {
            route = await _db.HrmWelRoutes.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rid, ct);
            if (route == null) return BadRequest(new { message = "مسیر انتخابی معتبر نیست." });
            var assigned = await _db.HrmWelTransports.CountAsync(t => t.RouteId == rid && t.Id != id && t.Status == "فعال", ct);
            if (route.Capacity > 0 && assigned >= route.Capacity)
                return Conflict(new { message = "ظرفیت این مسیر تکمیل است." });
        }

        row.RouteId = route?.Id; row.Kind = route != null ? "سرویس" : "خودرو شخصی";
        row.MonthlyFee = input.MonthlyFee > 0 ? input.MonthlyFee : (route?.MonthlyFee ?? row.MonthlyFee);
        row.CompanySharePercent = input.CompanySharePercent;
        row.Status = Cl(input.Status, 20) ?? row.Status;
        if (!string.IsNullOrWhiteSpace(input.StartDate)) row.StartDate = input.StartDate!.Trim();
        await _db.SaveChangesAsync(ct);
        return Ok(new
        {
            message = "تخصیص ایاب‌وذهاب ذخیره شد.", id, row.Kind, row.Status,
            companyShare = HrWelfareEngine.CompanyShareOf(row.MonthlyFee, row.CompanySharePercent),
            personShare = HrWelfareEngine.PersonShareOf(row.MonthlyFee, row.CompanySharePercent)
        });
    }

    [HttpDelete("transports/{id:int}")]
    public async Task<IActionResult> DeleteTransport(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmWelTransports.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "تخصیص ایاب‌وذهاب یافت نشد." });
        _db.HrmWelTransports.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ امکانات رفاهی
    public sealed record FacilityInput(string? Code, string? Title, string? Kind, int Capacity,
        decimal MonthlyCost, string? Vendor, string? Status, int UsagePercent);

    private static string? FacilityError(FacilityInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Code) || string.IsNullOrWhiteSpace(i.Title))
            return "کد و عنوان امکانات الزامی است.";
        if (!string.IsNullOrWhiteSpace(i.Kind) && !FacKinds.Contains(i.Kind.Trim()))
            return "نوع امکانات باید «ورزشی»، «غذاخوری»، «درمانی» یا «فرهنگی» باشد.";
        if (i.Capacity is < 0 or > 10000) return "ظرفیت امکانات باید بین ۰ تا ۱۰۰۰۰ باشد.";
        if (i.MonthlyCost < 0) return "هزینهٔ ماهانه نمی‌تواند منفی باشد.";
        if (i.UsagePercent is < 0 or > 100) return "درصد بهره‌برداری باید بین ۰ تا ۱۰۰ باشد.";
        if (!string.IsNullOrWhiteSpace(i.Status) && !FacStatuses.Contains(i.Status.Trim()))
            return "وضعیت امکانات باید «فعال» یا «در حال تعمیر» باشد.";
        return null;
    }

    [HttpPost("facilities")]
    public async Task<IActionResult> AddFacility([FromBody] FacilityInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (FacilityError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmWelFacilities.AnyAsync(x => x.Code == code, ct))
            return Conflict(new { message = "امکاناتی با این کد ثبت شده است." });

        var row = new HrmWelFacility
        {
            Code = code, Title = input.Title!.Trim(), Kind = Cl(input.Kind, 30) ?? "فرهنگی",
            Capacity = input.Capacity, MonthlyCost = input.MonthlyCost, Vendor = Cl(input.Vendor, 80),
            Status = Cl(input.Status, 20) ?? "فعال", UsagePercent = input.UsagePercent
        };
        _db.HrmWelFacilities.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { id = row.Id, message = "امکانات رفاهی ثبت شد." });
    }

    [HttpPut("facilities/{id:int}")]
    public async Task<IActionResult> UpdateFacility(int id, [FromBody] FacilityInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmWelFacilities.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "امکانات یافت نشد." });
        if (FacilityError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim();
        if (await _db.HrmWelFacilities.AnyAsync(x => x.Id != id && x.Code == code, ct))
            return Conflict(new { message = "امکاناتی با این کد ثبت شده است." });

        row.Code = code; row.Title = input.Title!.Trim(); row.Kind = Cl(input.Kind, 30) ?? row.Kind;
        row.Capacity = input.Capacity; row.MonthlyCost = input.MonthlyCost; row.Vendor = Cl(input.Vendor, 80);
        row.Status = Cl(input.Status, 20) ?? row.Status; row.UsagePercent = input.UsagePercent;
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "امکانات ذخیره شد.", id });
    }

    [HttpDelete("facilities/{id:int}")]
    public async Task<IActionResult> DeleteFacility(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmWelFacilities.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound(new { message = "امکانات یافت نشد." });
        _db.HrmWelFacilities.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ برگشت پرداخت
    [HttpDelete("payments/{id:int}")]
    public async Task<IActionResult> DeletePayment(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var pay = await _db.HrmWelPayments.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (pay == null) return NotFound(new { message = "پرداخت یافت نشد." });
        if (pay.Status != "پرداخت‌شده")
            return BadRequest(new { message = "فقط پرداخت «پرداخت‌شده» قابل برگشت است." });

        var req = await _db.HrmWelRequests.FirstOrDefaultAsync(r => r.Id == pay.RequestId, ct);
        var adj = pay.RefNo == null
            ? null
            : await _db.HrmPayAdjustments.FirstOrDefaultAsync(a => a.Reason != null && a.Reason.Contains(pay.RefNo!), ct);
        if (adj != null) _db.HrmPayAdjustments.Remove(adj);

        var ent = req == null
            ? null
            : await _db.HrmWelEntitlements.FirstOrDefaultAsync(e => e.PersonId == req.PersonId, ct);
        if (ent != null)
        {
            ent.UsedCredit = Math.Max(0m, ent.UsedCredit - pay.Amount);
            if (ent.Status == "پایان‌یافته" && (ent.TotalCredit == 0 || ent.UsedCredit < ent.TotalCredit))
                ent.Status = "فعال";
        }
        if (req != null) { req.Status = "تأییدشده"; req.DecidedAt = null; }

        _db.HrmWelPayments.Remove(pay);
        await _db.SaveChangesAsync(ct);
        return Ok(new
        {
            deleted = id, refunded = pay.Amount,
            adjustmentRemoved = adj != null,
            message = "پرداخت برگشت زده شد و اعتبار سهمیه آزاد شد."
        });
    }

    public sealed record RequestInput(int PersonId, int ItemId, int Qty, string? Date, string? Description);
    public sealed record DecideInput(string Decision, string? ApproverName, string? Comment);
    public sealed record PayInput(short Year, byte MonthNo);
    public sealed record TransportInput(int PersonId, int? RouteId, decimal MonthlyFee, decimal CompanySharePercent, string? StartDate);

    // =========================================================================
    //  توسعهٔ سازمانی فاز ۷: وام، بیمه تکمیلی و خسارت، بن مناسبتی و رزرواسیون
    // =========================================================================

    [HttpGet("loans")]
    public async Task<IActionResult> GetLoans([FromQuery] string? status, CancellationToken ct = default)
    {
        var persons = await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.LastName).ThenBy(p => p.FirstName).ToListAsync(ct);
        var personMap = persons.ToDictionary(p => p.Id);
        var loans = await _db.HrmWelLoans.AsNoTracking().OrderByDescending(l => l.Id).ToListAsync(ct);
        var installments = await _db.HrmWelLoanInstallments.AsNoTracking().ToListAsync(ct);
        var instByLoan = installments.GroupBy(i => i.LoanId).ToDictionary(g => g.Key, g => g.ToList());

        var filtered = string.IsNullOrWhiteSpace(status)
            ? loans
            : loans.Where(l => l.Status.Contains(status.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

        var activeLoans = loans.Where(l => l.WorkflowStep == 3).ToList();
        var totalPrincipal = activeLoans.Sum(l => l.PrincipalAmount);
        var totalRepayable = activeLoans.Sum(l => l.TotalRepayable);
        var totalPaid = activeLoans.Sum(l => l.PaidAmount);
        var totalRemaining = Math.Max(0m, totalRepayable - totalPaid);

        var byType = loans.Where(l => l.WorkflowStep >= 1)
            .GroupBy(l => l.LoanType)
            .Select(g => new { type = g.Key, count = g.Count(), amount = g.Sum(x => x.PrincipalAmount) })
            .OrderByDescending(x => x.amount).ToList();

        return Ok(new
        {
            year = HrmPersianCalendar.CurrentYear(),
            kpis = new
            {
                totalLoans = loans.Count, activeCount = activeLoans.Count,
                pendingCount = loans.Count(l => l.WorkflowStep is 1 or 2),
                settledCount = loans.Count(l => l.WorkflowStep == 4),
                totalPrincipal, totalPaid, totalRemaining,
                monthlyPayrollDeduction = activeLoans.Sum(l => l.MonthlyInstallment)
            },
            byType,
            rows = filtered.Select(l =>
            {
                personMap.TryGetValue(l.PersonId, out var p);
                var insList = instByLoan.TryGetValue(l.Id, out var il) ? il : new List<HrmWelLoanInstallment>();
                return new
                {
                    l.Id, l.Code, l.PersonId,
                    personnelCode = p?.PersonnelCode ?? "—", personName = p?.FullName ?? $"#{l.PersonId}",
                    l.LoanType, l.PrincipalAmount, l.AnnualFeePercent, l.InstallmentsCount,
                    l.TotalFeeAmount, l.TotalRepayable, l.MonthlyInstallment, l.PaidAmount,
                    remainingAmount = Math.Max(0m, l.TotalRepayable - l.PaidAmount),
                    paidInstallments = insList.Count(x => x.Status != "سررسید نشده"),
                    l.StartYear, l.StartMonth, l.RequestDate, l.GuarantorName,
                    l.WorkflowStep, l.Status, l.WelfareApprover, l.FinanceApprover, l.RejectReason, l.Note
                };
            }).ToList(),
            persons = persons.Select(p => new { p.Id, p.PersonnelCode, p.FullName }).ToList()
        });
    }

    [HttpGet("loans/{id:int}/installments")]
    public async Task<IActionResult> GetLoanInstallments(int id, CancellationToken ct)
    {
        var loan = await _db.HrmWelLoans.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, ct);
        if (loan == null) return NotFound();
        var person = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(p => p.Id == loan.PersonId, ct);
        var emp = await _db.HrmEmpEmployments.AsNoTracking().Where(e => e.PersonId == loan.PersonId).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);
        var unitName = emp?.OrgUnitId != null
            ? (await _db.HrmBaseOrgUnits.AsNoTracking().FirstOrDefaultAsync(u => u.Id == emp.OrgUnitId.Value, ct))?.Name ?? "—"
            : "—";
        var rows = await _db.HrmWelLoanInstallments.AsNoTracking().Where(i => i.LoanId == id).OrderBy(i => i.InstallmentNo).ToListAsync(ct);

        return Ok(new
        {
            loan = new
            {
                loan.Id, loan.Code, loan.LoanType, loan.PrincipalAmount, loan.AnnualFeePercent,
                loan.InstallmentsCount, loan.TotalFeeAmount, loan.TotalRepayable, loan.MonthlyInstallment,
                loan.PaidAmount, remainingAmount = Math.Max(0m, loan.TotalRepayable - loan.PaidAmount),
                loan.StartYear, loan.StartMonth, loan.RequestDate, loan.GuarantorName, loan.Status,
                personName = person?.FullName ?? "—", personnelCode = person?.PersonnelCode ?? "—",
                nationalId = person?.NationalId ?? "—", orgUnit = unitName
            },
            installments = rows
        });
    }

    public sealed record LoanInput(int PersonId, string? LoanType, decimal PrincipalAmount, decimal AnnualFeePercent, int InstallmentsCount, short? StartYear, byte? StartMonth, string? GuarantorName, string? Note);

    [HttpPost("loans")]
    public async Task<IActionResult> CreateLoan([FromBody] LoanInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.PersonId <= 0 || input.PrincipalAmount <= 0) return BadRequest(new { message = "پرسنل و مبلغ وام (ریال) الزامی است." });

        var y = input.StartYear is > 1300 ? input.StartYear.Value : HrmPersianCalendar.CurrentYear();
        var m = input.StartMonth is >= 1 and <= 12 ? input.StartMonth.Value : (byte)9;
        var count = await _db.HrmWelLoans.CountAsync(ct);
        var loan = new HrmWelLoan
        {
            Code = $"LN-{y}-{count + 1:000}", PersonId = input.PersonId,
            LoanType = Cl(input.LoanType, 36) ?? "وام ضروری", PrincipalAmount = input.PrincipalAmount,
            AnnualFeePercent = Math.Clamp(input.AnnualFeePercent, 0m, 40m),
            InstallmentsCount = Math.Clamp(input.InstallmentsCount, 1, 60),
            StartYear = y, StartMonth = m, RequestDate = HrmPersianCalendar.Today(),
            GuarantorName = Cl(input.GuarantorName, 80), WorkflowStep = 1,
            Status = "در انتظار رفاه", Note = Cl(input.Note, 240), CreatedAt = DateTime.UtcNow
        };
        HrWelfareEnterpriseEngine.BuildLoanSchedule(loan);
        _db.HrmWelLoans.Add(loan);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, loan);
    }

    [HttpPost("loans/{id:int}/advance")]
    public async Task<IActionResult> AdvanceLoan(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var loan = await _db.HrmWelLoans.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (loan == null) return NotFound();
        var actor = string.IsNullOrWhiteSpace(MyUsername) ? "مدیر رفاه" : MyUsername;
        if (loan.WorkflowStep == 1) { loan.WorkflowStep = 2; loan.WelfareApprover = actor; loan.Status = "تأیید رفاه — در انتظار مالی"; }
        else if (loan.WorkflowStep == 2)
        {
            loan.WorkflowStep = 3; loan.FinanceApprover = actor; loan.Status = "فعال و در حال بازپرداخت";
            if (!await _db.HrmWelLoanInstallments.AnyAsync(i => i.LoanId == loan.Id, ct))
            {
                var schedule = HrWelfareEnterpriseEngine.BuildLoanSchedule(loan);
                foreach (var inst in schedule) inst.LoanId = loan.Id;
                _db.HrmWelLoanInstallments.AddRange(schedule);
            }
        }
        else return BadRequest(new { message = "این وام در وضعیت قابل ارتقا نیست." });
        await _db.SaveChangesAsync(ct);
        return Ok(loan);
    }

    public sealed record RejectLoanInput(string? Reason);

    [HttpPost("loans/{id:int}/reject")]
    public async Task<IActionResult> RejectLoan(int id, [FromBody] RejectLoanInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var loan = await _db.HrmWelLoans.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (loan == null) return NotFound();
        loan.WorkflowStep = -1; loan.Status = "ردشده";
        loan.RejectReason = Cl(input.Reason, 200) ?? "عدم تطابق با ضوابط تسهیلات";
        await _db.SaveChangesAsync(ct);
        return Ok(loan);
    }

    [HttpPost("loans/post-payroll")]
    public async Task<IActionResult> PostLoansToPayroll([FromBody] PayInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (input.Year < 1300 || input.MonthNo is < 1 or > 12) return BadRequest(new { message = "سال و ماه شمسی معتبر نیست." });

        var activeLoans = await _db.HrmWelLoans.Where(l => l.WorkflowStep == 3).ToDictionaryAsync(l => l.Id, ct);
        var activeLoanIds = activeLoans.Keys.ToList();
        var due = await _db.HrmWelLoanInstallments
            .Where(i => activeLoanIds.Contains(i.LoanId) && i.DueYear == input.Year && i.DueMonth == input.MonthNo && i.Status == "سررسید نشده")
            .ToListAsync(ct);
        if (due.Count == 0) return Ok(new { posted = 0, totalAmount = 0m, message = $"هیچ قسط پرداخت‌نشده‌ای برای ماه {input.MonthNo} سال {input.Year} وجود ندارد." });

        var payRef = $"LOAN-{input.Year}-{input.MonthNo:00}";
        var existingReasons = (await _db.HrmPayAdjustments.AsNoTracking()
            .Where(a => a.Year == input.Year && a.MonthNo == input.MonthNo && a.ComponentCode == "LOAN")
            .Select(a => a.Reason ?? "").ToListAsync(ct)).ToHashSet();

        var posted = 0; decimal total = 0m;
        foreach (var inst in due)
        {
            var loan = activeLoans[inst.LoanId];
            var reason = $"قسط {inst.InstallmentNo}/{loan.InstallmentsCount} {loan.LoanType} ({loan.Code}) — {payRef}";
            if (!existingReasons.Contains(reason))
            {
                _db.HrmPayAdjustments.Add(new HrmPayAdjustment
                {
                    PersonId = loan.PersonId, Year = input.Year, MonthNo = input.MonthNo,
                    ComponentCode = "LOAN", Kind = "کسور", Amount = inst.Amount,
                    Reason = reason.Length > 200 ? reason[..200] : reason, Status = "تأیید", CreatedAt = DateTime.UtcNow
                });
            }
            inst.Status = "کسرشده در حقوق"; inst.PayrollRef = payRef; inst.PaidAt = DateTime.UtcNow;
            loan.PaidAmount += inst.Amount;
            if (loan.PaidAmount >= loan.TotalRepayable) { loan.WorkflowStep = 4; loan.Status = "تسویه‌شده"; }
            posted++; total += inst.Amount;
        }
        await _db.SaveChangesAsync(ct);
        try { await HrPayrollEngine.CalculateAsync(_db, input.Year, input.MonthNo, ct); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = "تغییرات ثبت شد، اما محاسبهٔ حقوق انجام نشد: " + ex.Message }); }
        catch (HrBranchCalendarService.BranchCalendarNotConfiguredException ex) { return Conflict(new { message = "تغییرات ثبت شد، اما محاسبهٔ حقوق انجام نشد: " + ex.Message, problems = ex.Problems }); }
        return Ok(new { posted, totalAmount = total, message = $"تعداد {posted} قسط به مجموع {total:N0} ریال به کسور حقوق ماه {input.MonthNo}/{input.Year} منتقل شد." });
    }

    [HttpGet("insurance")]
    public async Task<IActionResult> GetInsurance([FromQuery] short? year, CancellationToken ct = default)
    {
        var y = year is > 1300 ? year.Value : HrmPersianCalendar.CurrentYear();
        var persons = await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.LastName).ThenBy(p => p.FirstName).ToListAsync(ct);
        var personMap = persons.ToDictionary(p => p.Id);
        var policies = await _db.HrmWelInsurances.AsNoTracking().Where(x => x.Year == y).OrderByDescending(x => x.Id).ToListAsync(ct);
        var claims = await _db.HrmWelInsuranceClaims.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct);

        var byCategory = claims.GroupBy(c => c.ClaimCategory)
            .Select(g => new { category = g.Key, count = g.Count(), claimed = g.Sum(x => x.ClaimedAmount), approved = g.Sum(x => x.ApprovedAmount) })
            .OrderByDescending(x => x.approved).ToList();

        return Ok(new
        {
            year = y,
            kpis = new
            {
                insuredEmployees = policies.Count(p => p.Status == "فعال"),
                totalCoveredLives = policies.Where(p => p.Status == "فعال").Sum(p => 1 + p.DependentsCount),
                monthlyCompanyCost = policies.Where(p => p.Status == "فعال").Sum(p => p.CompanyMonthlyShare),
                monthlyEmployeeDeduction = policies.Where(p => p.Status == "فعال").Sum(p => p.EmployeeMonthlyShare),
                totalClaimsCount = claims.Count,
                totalClaimsApproved = claims.Where(c => c.Status == "تأیید و پرداخت‌شده").Sum(c => c.ApprovedAmount),
                pendingClaimsCount = claims.Count(c => c.Status is "ثبت‌شده" or "در بررسی بیمه‌گر")
            },
            byCategory,
            policies = policies.Select(x =>
            {
                personMap.TryGetValue(x.PersonId, out var p);
                return new
                {
                    x.Id, x.Year, x.PersonId, personnelCode = p?.PersonnelCode ?? "—", personName = p?.FullName ?? $"#{x.PersonId}",
                    x.InsurerName, x.PlanName, x.PolicyNo, x.DependentsCount, x.DependentsText,
                    x.MonthlyPerPerson, x.TotalMonthlyPremium, x.CompanySharePercent,
                    x.CompanyMonthlyShare, x.EmployeeMonthlyShare,
                    x.HospitalCeiling, x.DentalCeiling, x.OpticalCeiling, x.Status, x.StartDate, x.EndDate
                };
            }).ToList(),
            claims = claims.Select(c =>
            {
                personMap.TryGetValue(c.PersonId, out var p);
                return new
                {
                    c.Id, c.Code, c.InsuranceId, c.PersonId, personnelCode = p?.PersonnelCode ?? "—", personName = p?.FullName ?? $"#{c.PersonId}",
                    c.PatientName, c.Relation, c.ClaimCategory, c.ExpenseDate,
                    c.ClaimedAmount, c.DeductiblePercent, c.ApprovedAmount, c.Status, c.Note
                };
            }).ToList(),
            persons = persons.Select(p => new { p.Id, p.PersonnelCode, p.FullName }).ToList()
        });
    }

    public sealed record InsuranceInput(short? Year, int PersonId, string? InsurerName, string? PlanName, string? PolicyNo, int DependentsCount, string? DependentsText, decimal MonthlyPerPerson, decimal CompanySharePercent, decimal HospitalCeiling, decimal DentalCeiling, decimal OpticalCeiling);

    [HttpPost("insurance")]
    public async Task<IActionResult> UpsertInsurance([FromBody] InsuranceInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.PersonId <= 0) return BadRequest(new { message = "پرسنل انتخاب نشده است." });
        var y = input.Year is > 1300 ? input.Year.Value : HrmPersianCalendar.CurrentYear();
        var row = await _db.HrmWelInsurances.FirstOrDefaultAsync(x => x.Year == y && x.PersonId == input.PersonId, ct);
        if (row == null)
        {
            var cnt = await _db.HrmWelInsurances.CountAsync(ct);
            row = new HrmWelInsurance { Year = y, PersonId = input.PersonId, PolicyNo = Cl(input.PolicyNo, 40) ?? $"SUP-{y}-{1001 + cnt}", StartDate = $"{y}/01/01", EndDate = $"{y}/12/29", Status = "فعال", CreatedAt = DateTime.UtcNow };
            _db.HrmWelInsurances.Add(row);
        }
        row.InsurerName = Cl(input.InsurerName, 60) ?? "بیمهٔ ایران";
        row.PlanName = Cl(input.PlanName, 30) ?? "طرح ویژه";
        if (!string.IsNullOrWhiteSpace(input.PolicyNo)) row.PolicyNo = Cl(input.PolicyNo, 40)!;
        row.DependentsCount = Math.Max(0, input.DependentsCount);
        row.DependentsText = Cl(input.DependentsText, 300);
        row.MonthlyPerPerson = Math.Max(0, input.MonthlyPerPerson);
        row.CompanySharePercent = Math.Clamp(input.CompanySharePercent, 0m, 100m);
        row.HospitalCeiling = input.HospitalCeiling > 0 ? input.HospitalCeiling : 800_000_000m;
        row.DentalCeiling = input.DentalCeiling > 0 ? input.DentalCeiling : 60_000_000m;
        row.OpticalCeiling = input.OpticalCeiling > 0 ? input.OpticalCeiling : 25_000_000m;
        HrWelfareEnterpriseEngine.ComputeInsuranceSplit(row);
        await _db.SaveChangesAsync(ct);
        return Ok(row);
    }

    [HttpPost("insurance/post-payroll")]
    public async Task<IActionResult> PostInsuranceToPayroll([FromBody] PayInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var active = await _db.HrmWelInsurances.AsNoTracking().Where(x => x.Year == input.Year && x.Status == "فعال" && x.EmployeeMonthlyShare > 0).ToListAsync(ct);
        var alreadyPersonIds = (await _db.HrmPayAdjustments.AsNoTracking().Where(a => a.Year == input.Year && a.MonthNo == input.MonthNo && a.ComponentCode == "SUP_INS").Select(a => a.PersonId).ToListAsync(ct)).ToHashSet();
        var posted = 0; decimal total = 0m;
        foreach (var ins in active)
        {
            if (alreadyPersonIds.Contains(ins.PersonId)) continue;
            _db.HrmPayAdjustments.Add(new HrmPayAdjustment
            {
                PersonId = ins.PersonId, Year = input.Year, MonthNo = input.MonthNo,
                ComponentCode = "SUP_INS", Kind = "کسور", Amount = ins.EmployeeMonthlyShare,
                Reason = $"سهم کارمند بیمه تکمیلی {ins.PlanName} ({1 + ins.DependentsCount} نفر) — {ins.PolicyNo}",
                Status = "تأیید", CreatedAt = DateTime.UtcNow
            });
            posted++; total += ins.EmployeeMonthlyShare;
        }
        await _db.SaveChangesAsync(ct);
        if (posted > 0) try { await HrPayrollEngine.CalculateAsync(_db, input.Year, input.MonthNo, ct); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = "تغییرات ثبت شد، اما محاسبهٔ حقوق انجام نشد: " + ex.Message }); }
        catch (HrBranchCalendarService.BranchCalendarNotConfiguredException ex) { return Conflict(new { message = "تغییرات ثبت شد، اما محاسبهٔ حقوق انجام نشد: " + ex.Message, problems = ex.Problems }); }
        return Ok(new { posted, totalAmount = total, message = posted == 0 ? "قبلاً منتقل شده است." : $"حق‌بیمه سهم کارمند برای {posted} نفر (جمع {total:N0} ریال) منتقل شد." });
    }

    public sealed record ClaimInput(int InsuranceId, int PersonId, string? PatientName, string? Relation, string? ClaimCategory, string? ExpenseDate, decimal ClaimedAmount, decimal DeductiblePercent, string? Note);

    [HttpPost("insurance/claims")]
    public async Task<IActionResult> CreateInsuranceClaim([FromBody] ClaimInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.PersonId <= 0 || input.ClaimedAmount <= 0) return BadRequest(new { message = "پرسنل و مبلغ خسارت (ریال) الزامی است." });
        var y = HrmPersianCalendar.CurrentYear();
        var ins = input.InsuranceId > 0
            ? await _db.HrmWelInsurances.AsNoTracking().FirstOrDefaultAsync(x => x.Id == input.InsuranceId, ct)
            : await _db.HrmWelInsurances.AsNoTracking().FirstOrDefaultAsync(x => x.PersonId == input.PersonId && x.Year == y, ct);
        if (ins == null) return BadRequest(new { message = "بیمه‌نامه تکمیلی فعالی یافت نشد." });

        var cnt = await _db.HrmWelInsuranceClaims.CountAsync(ct);
        var cat = Cl(input.ClaimCategory, 36) ?? "دندانپزشکی";
        var ceiling = cat.Contains("دندان") ? ins.DentalCeiling : cat.Contains("عینک") ? ins.OpticalCeiling : ins.HospitalCeiling;
        var row = new HrmWelInsuranceClaim
        {
            Code = $"CLM-{y}-{cnt + 1:000}", InsuranceId = ins.Id, PersonId = input.PersonId,
            PatientName = Cl(input.PatientName, 80) ?? "بیمه‌شده اصلی", Relation = Cl(input.Relation, 24) ?? "خود کارمند",
            ClaimCategory = cat, ExpenseDate = Cl(input.ExpenseDate, 10) ?? HrmPersianCalendar.Today(),
            ClaimedAmount = input.ClaimedAmount, DeductiblePercent = Math.Clamp(input.DeductiblePercent, 0m, 100m),
            ApprovedAmount = HrWelfareEnterpriseEngine.ComputeClaimApprovedAmount(input.ClaimedAmount, input.DeductiblePercent, ceiling),
            Status = "ثبت‌شده", Note = Cl(input.Note, 240), CreatedAt = DateTime.UtcNow
        };
        _db.HrmWelInsuranceClaims.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, row);
    }

    public sealed record StatusUpdateInput(string Status, decimal? ApprovedAmount, string? Note);

    [HttpPut("insurance/claims/{id:int}/status")]
    public async Task<IActionResult> UpdateClaimStatus(int id, [FromBody] StatusUpdateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmWelInsuranceClaims.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        row.Status = Cl(input.Status, 28) ?? row.Status;
        if (input.ApprovedAmount.HasValue) row.ApprovedAmount = Math.Max(0m, input.ApprovedAmount.Value);
        await _db.SaveChangesAsync(ct);
        return Ok(row);
    }

    [HttpGet("vouchers-bookings")]
    public async Task<IActionResult> GetVouchersAndBookings([FromQuery] short? year, CancellationToken ct = default)
    {
        var y = year is > 1300 ? year.Value : HrmPersianCalendar.CurrentYear();
        var persons = await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.LastName).ThenBy(p => p.FirstName).ToListAsync(ct);
        var personMap = persons.ToDictionary(p => p.Id);
        var facilities = await _db.HrmWelFacilities.AsNoTracking().OrderBy(f => f.Title).ToListAsync(ct);
        var facMap = facilities.ToDictionary(f => f.Id);
        var vouchers = await _db.HrmWelVouchers.AsNoTracking().Where(v => v.Year == y).OrderByDescending(v => v.Id).ToListAsync(ct);
        var bookings = await _db.HrmWelFacilityBookings.AsNoTracking().OrderByDescending(b => b.Id).ToListAsync(ct);

        return Ok(new
        {
            year = y,
            kpis = new
            {
                voucherCount = vouchers.Count, voucherTotalAmount = vouchers.Sum(v => v.Amount),
                voucherDelivered = vouchers.Count(v => v.Status != "تخصیص‌یافته"),
                bookingCount = bookings.Count, bookingApproved = bookings.Count(b => b.Status == "تأییدشده"),
                bookingPending = bookings.Count(b => b.Status == "در انتظار")
            },
            vouchers = vouchers.Select(v =>
            {
                personMap.TryGetValue(v.PersonId, out var p);
                return new { v.Id, v.Year, v.CampaignCode, v.OccasionTitle, v.PersonId, personnelCode = p?.PersonnelCode ?? "—", personName = p?.FullName ?? $"#{v.PersonId}", v.Amount, v.DeliveryKind, v.VoucherCode, v.Status, v.IssueDate, v.Note };
            }).ToList(),
            bookings = bookings.Select(b =>
            {
                personMap.TryGetValue(b.PersonId, out var p);
                facMap.TryGetValue(b.FacilityId, out var f);
                return new { b.Id, b.FacilityId, facilityTitle = f?.Title ?? "—", facilityKind = f?.Kind ?? "—", facilityCapacity = f?.Capacity ?? 0, b.PersonId, personnelCode = p?.PersonnelCode ?? "—", personName = p?.FullName ?? $"#{b.PersonId}", b.FromDate, b.ToDate, b.TimeSlot, b.GuestsCount, b.Status, b.Note };
            }).ToList(),
            facilities = facilities.Select(f => new { f.Id, f.Code, f.Title, f.Kind, f.Capacity, f.Status }).ToList(),
            persons = persons.Select(p => new { p.Id, p.PersonnelCode, p.FullName }).ToList()
        });
    }

    public sealed record VoucherCampaignInput(short? Year, string OccasionTitle, decimal Amount, string? DeliveryKind, int? PersonId, string? Note);

    [HttpPost("vouchers/campaign")]
    public async Task<IActionResult> CreateVoucherCampaign([FromBody] VoucherCampaignInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(input.OccasionTitle) || input.Amount <= 0) return BadRequest(new { message = "عنوان مناسبت و مبلغ (ریال) الزامی است." });
        var y = input.Year is > 1300 ? input.Year.Value : HrmPersianCalendar.CurrentYear();
        var today = HrmPersianCalendar.Today();
        var code = $"VCH-{y}-{DateTime.UtcNow:MMddHHmm}";
        var delivery = Cl(input.DeliveryKind, 24) ?? "کارت رفاهی";
        var targetIds = input.PersonId is > 0 ? new List<int> { input.PersonId.Value } : await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive).Select(p => p.Id).ToListAsync(ct);
        var seq = 1;
        foreach (var pid in targetIds)
        {
            _db.HrmWelVouchers.Add(new HrmWelVoucher
            {
                Year = y, CampaignCode = code, OccasionTitle = Cl(input.OccasionTitle, 80)!, PersonId = pid,
                Amount = input.Amount, DeliveryKind = delivery, VoucherCode = $"{code}-{seq:000}",
                Status = "تخصیص‌یافته", IssueDate = today, Note = Cl(input.Note, 160), CreatedAt = DateTime.UtcNow
            });
            seq++;
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { created = targetIds.Count, campaignCode = code });
    }

    [HttpPut("vouchers/{id:int}/deliver")]
    public async Task<IActionResult> MarkVoucherDelivered(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmWelVouchers.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        row.Status = "تحویل‌شده";
        await _db.SaveChangesAsync(ct);
        return Ok(row);
    }

    [HttpPost("vouchers/post-payroll")]
    public async Task<IActionResult> PostVouchersToPayroll([FromBody] PayInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var pending = await _db.HrmWelVouchers.Where(v => v.Year == input.Year && v.DeliveryKind == "واریز در حقوق" && v.Status == "تخصیص‌یافته").ToListAsync(ct);
        if (pending.Count == 0) return Ok(new { posted = 0, totalAmount = 0m, message = "بنِ آمادهٔ واریز در حقوق وجود ندارد." });
        decimal total = 0m;
        foreach (var v in pending)
        {
            _db.HrmPayAdjustments.Add(new HrmPayAdjustment
            {
                PersonId = v.PersonId, Year = input.Year, MonthNo = input.MonthNo,
                ComponentCode = "WEL_BONUS", Kind = "مزایا", Amount = v.Amount,
                Reason = $"کمک مناسبتی {v.OccasionTitle} ({v.VoucherCode})", Status = "تأیید", CreatedAt = DateTime.UtcNow
            });
            v.Status = "انتقال به حقوق"; total += v.Amount;
        }
        await _db.SaveChangesAsync(ct);
        try { await HrPayrollEngine.CalculateAsync(_db, input.Year, input.MonthNo, ct); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = "تغییرات ثبت شد، اما محاسبهٔ حقوق انجام نشد: " + ex.Message }); }
        catch (HrBranchCalendarService.BranchCalendarNotConfiguredException ex) { return Conflict(new { message = "تغییرات ثبت شد، اما محاسبهٔ حقوق انجام نشد: " + ex.Message, problems = ex.Problems }); }
        return Ok(new { posted = pending.Count, totalAmount = total, message = $"تعداد {pending.Count} فقره کمک مناسبتی ({total:N0} ریال) به مزایای حقوق منتقل شد." });
    }

    public sealed record BookingInput(int FacilityId, int PersonId, string FromDate, string? ToDate, string? TimeSlot, int GuestsCount, string? Note);

    [HttpPost("bookings")]
    public async Task<IActionResult> CreateFacilityBooking([FromBody] BookingInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        var fac = await _db.HrmWelFacilities.AsNoTracking().FirstOrDefaultAsync(f => f.Id == input.FacilityId, ct);
        if (fac == null || fac.Status != "فعال") return BadRequest(new { message = "امکانات انتخاب‌شده فعال نیست." });
        var from = Cl(input.FromDate, 10) ?? HrmPersianCalendar.Today();
        var to = Cl(input.ToDate, 10) ?? from;
        var guests = Math.Max(1, input.GuestsCount);
        var booked = await _db.HrmWelFacilityBookings.AsNoTracking().Where(b => b.FacilityId == input.FacilityId && b.Status != "لغوشده" && b.Status != "ردشده" && b.FromDate == from).SumAsync(b => b.GuestsCount, ct);
        if (fac.Capacity > 0 && booked + guests > fac.Capacity) return Conflict(new { message = $"ظرفیت «{fac.Title}» در تاریخ {from} تکمیل است." });
        var row = new HrmWelFacilityBooking { FacilityId = input.FacilityId, PersonId = input.PersonId, FromDate = from, ToDate = to, TimeSlot = Cl(input.TimeSlot, 30) ?? "تمام روز", GuestsCount = guests, Status = "در انتظار", Note = Cl(input.Note, 200), CreatedAt = DateTime.UtcNow };
        _db.HrmWelFacilityBookings.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, row);
    }

    [HttpPut("bookings/{id:int}/status")]
    public async Task<IActionResult> UpdateBookingStatus(int id, [FromBody] StatusUpdateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var row = await _db.HrmWelFacilityBookings.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        row.Status = Cl(input.Status, 20) ?? row.Status;
        await _db.SaveChangesAsync(ct);
        return Ok(row);
    }
}
