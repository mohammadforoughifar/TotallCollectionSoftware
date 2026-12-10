using Inventory.Api.Services.Accounting;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// فاز ۴ منابع انسانی — حقوق و دستمزد (جدول‌های Hrm_PAY_*).
/// محاسبه فقط از طریق <see cref="HrPayrollEngine"/> انجام می‌شود: کارکرد فاز ۳ → فیش با ردیف‌های شفاف.
/// </summary>
[ApiController]
[Route("api/hrm/[controller]")]
public class HrPayrollController : HrmControllerBase
{
    private static short DefaultYear => HrmPersianCalendar.CurrentYear();
    private static byte DefaultMonth => HrmPersianCalendar.CurrentMonth();
    private readonly IAccountingService _accounting;
    public HrPayrollController(HrmDbContext db, AppDbContext rbacDb, IAccountingService accounting)
        : base(db, rbacDb)
    {
        _accounting = accounting;
    }

    /// <summary>نوشتن در حقوق و دستمزد: مجوز «منابع انسانی اصلی» یا ماژول قدیمی حقوق (FaPay)</summary>
    private Task<IActionResult?> DenyWriteAsync(string action) => DenyHrmWriteAsync("Payroll", action);

    private static string? Cl(string? v, int max)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var t = v.Trim();
        return t.Length <= max ? t : t[..max];
    }

    private static string Req(string? v, string label)
        => string.IsNullOrWhiteSpace(v) ? throw new ArgumentException($"{label} الزامی است.") : v.Trim();

    private Task<bool> PersonExistsAsync(int personId, CancellationToken ct)
        => _db.HrmEmpPersons.AnyAsync(x => x.Id == personId, ct);

    // ------------------------------------------------------------------ خلاصه
    [HttpGet("summary")]
    public async Task<IActionResult> Summary([FromQuery] short year, [FromQuery] byte month, CancellationToken ct)
    {
        if (year == 0) year = DefaultYear;
        if (month == 0) month = DefaultMonth;

        var slips = await (from s in _db.HrmPayPayslips.AsNoTracking()
                           where s.Year == year && s.MonthNo == month
                           join p in _db.HrmEmpPersons.AsNoTracking() on s.PersonId equals p.Id
                           select new { s, p.FirstName, p.LastName, p.PersonnelCode }).ToListAsync(ct);
        if (slips.Count == 0) return Ok(new { hasData = false, year, month });

        var lines = await _db.HrmPayPayslipLines.AsNoTracking()
            .Where(l => slips.Select(s => s.s.Id).Contains(l.PayslipId)).ToListAsync(ct);

        var byComponent = lines.GroupBy(l => new { l.Kind, l.ComponentCode, l.Title })
            .Select(g => new { kind = g.Key.Kind, code = g.Key.ComponentCode, title = g.Key.Title, total = g.Sum(x => x.Amount) })
            .OrderBy(x => x.code).ToList();

        return Ok(new
        {
            hasData = true, year, month,
            persons = slips.Count,
            gross = slips.Sum(x => x.s.GrossAmount),
            deduction = slips.Sum(x => x.s.InsuranceEmployee + x.s.TaxAmount + x.s.OtherDeduction + x.s.LoanDeduction),
            net = slips.Sum(x => x.s.NetAmount),
            insuranceEmployee = slips.Sum(x => x.s.InsuranceEmployee),
            insuranceEmployer = slips.Sum(x => x.s.InsuranceEmployer),
            tax = slips.Sum(x => x.s.TaxAmount),
            loans = slips.Sum(x => x.s.LoanDeduction),
            overtimeHours = Math.Round(slips.Sum(x => x.s.OvertimeHours), 1),
            averageNet = Math.Round(slips.Average(x => x.s.NetAmount), 0),
            minNet = slips.Min(x => x.s.NetAmount),
            maxNet = slips.Max(x => x.s.NetAmount),
            byComponent,
            period = await _db.HrmPayPeriods.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Year == year && x.MonthNo == month, ct)
        });
    }

    // ------------------------------------------------------------------ دوره‌ها
    [HttpGet("periods")]
    public async Task<IActionResult> Periods(CancellationToken ct) => Ok(await _db.HrmPayPeriods.AsNoTracking()
        .OrderByDescending(x => x.Year).ThenByDescending(x => x.MonthNo).ToListAsync(ct));

    /// <summary>فهرست فیش‌های یک دوره با همهٔ ستون‌های مؤثر در خالص.</summary>
    [HttpGet("period")]
    public async Task<IActionResult> Period([FromQuery] short year, [FromQuery] byte month,
        [FromQuery] int? unitId, CancellationToken ct)
    {
        if (year == 0) year = DefaultYear;
        if (month == 0) month = DefaultMonth;

        // آخرین اشتغال با GroupBy/Max (بدون CROSS APPLY تا روی SQLite هم اجرا شود)
        var latestEmployment = _db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(e => e.PersonId)
            .Select(g => new { PersonId = g.Key, MaxId = g.Max(x => x.Id) });

        var rows = await (
            from s in _db.HrmPayPayslips.AsNoTracking()
            where s.Year == year && s.MonthNo == month
            join p in _db.HrmEmpPersons.AsNoTracking() on s.PersonId equals p.Id
            join l in latestEmployment on p.Id equals l.PersonId into gl
            from l in gl.DefaultIfEmpty()
            join e0 in _db.HrmEmpEmployments.AsNoTracking() on l.MaxId equals e0.Id into ge
            from e in ge.DefaultIfEmpty()
            join u in _db.HrmBaseOrgUnits.AsNoTracking() on e.OrgUnitId equals u.Id into gu
            from u in gu.DefaultIfEmpty()
            select new
            {
                s.Id, s.PersonId, p.PersonnelCode, p.FirstName, p.LastName,
                unitName = u == null ? null : u.Name, unitId = e == null ? (int?)null : e.OrgUnitId,
                s.WorkDays, s.PresentDays, s.LeaveDays, s.AbsentDays, s.OvertimeHours,
                s.BaseSalary, s.GrossAmount, s.InsuranceEmployee, s.InsuranceEmployer,
                s.TaxAmount, s.OtherDeduction, s.LoanDeduction, s.NetAmount, s.Status, s.CalcAt
            }).ToListAsync(ct);

        if (unitId is > 0) rows = rows.Where(x => x.unitId == unitId).ToList();
        var maxNet = rows.Count == 0 ? 1m : rows.Max(x => x.NetAmount);

        return Ok(new
        {
            year, month, count = rows.Count,
            totals = new
            {
                gross = rows.Sum(x => x.GrossAmount),
                deduction = rows.Sum(x => x.NetAmount) == 0 ? 0 : rows.Sum(x => x.GrossAmount - x.NetAmount),
                net = rows.Sum(x => x.NetAmount)
            },
            rows = rows.OrderBy(x => x.PersonnelCode).Select(x => new
            {
                x.Id, x.PersonId, x.PersonnelCode, x.FirstName, x.LastName, x.unitName,
                x.WorkDays, x.PresentDays, x.LeaveDays, x.AbsentDays, x.OvertimeHours,
                x.BaseSalary, x.GrossAmount, x.InsuranceEmployee, x.TaxAmount,
                x.OtherDeduction, x.LoanDeduction, x.NetAmount, x.Status,
                netRatio = maxNet == 0 ? 0 : Math.Round(x.NetAmount * 100m / maxNet, 1)
            })
        });
    }

    // ------------------------------------------------------------------ فیش کامل
    [HttpGet("payslip/{id:int}")]
    public async Task<IActionResult> Payslip(int id, CancellationToken ct)
    {
        var slip = await _db.HrmPayPayslips.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (slip == null) return NotFound();

        var person = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == slip.PersonId, ct);
        var employment = await _db.HrmEmpEmployments.AsNoTracking()
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(x => x.PersonId == slip.PersonId, ct);
        var unit = employment?.OrgUnitId == null ? null
            : await _db.HrmBaseOrgUnits.AsNoTracking()
                .Where(x => x.Id == employment.OrgUnitId).Select(x => x.Name).FirstOrDefaultAsync(ct);
        var position = employment?.PositionId == null ? null
            : await _db.HrmBasePositions.AsNoTracking()
                .Where(x => x.Id == employment.PositionId).Select(x => x.Title).FirstOrDefaultAsync(ct);
        var bank = await _db.HrmEmpBanks.AsNoTracking()
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(x => x.PersonId == slip.PersonId, ct);
        var lines = await _db.HrmPayPayslipLines.AsNoTracking()
            .Where(x => x.PayslipId == id).OrderBy(x => x.SortNo).ToListAsync(ct);

        return Ok(new
        {
            slip,
            person,
            employment = new { unitName = unit, positionTitle = position, employmentType = employment?.EmploymentType },
            bank = bank == null ? null : new { bank.BankName, bank.Sheba, bank.AccountNo },
            earnings = lines.Where(x => x.Kind == "مزایا").Select(x => new { x.Title, x.Basis, x.Amount }),
            deductions = lines.Where(x => x.Kind == "کسور").Select(x => new { x.Title, x.Basis, x.Amount })
        });
    }

    // ------------------------------------------------------------------ پارامترها
    [HttpGet("settings")]
    public async Task<IActionResult> Settings([FromQuery] short year, CancellationToken ct)
    {
        if (year == 0) year = DefaultYear;
        return Ok(new
        {
            setting = await _db.HrmPaySettings.AsNoTracking().FirstOrDefaultAsync(x => x.Year == year, ct),
            brackets = await _db.HrmPayTaxBrackets.AsNoTracking()
                .Where(x => x.Year == year).OrderBy(x => x.OrderNo).ToListAsync(ct)
        });
    }

    [HttpGet("components")]
    public async Task<IActionResult> Components(CancellationToken ct) => Ok(new
    {
        components = await _db.HrmPayComponents.AsNoTracking().OrderBy(x => x.SortNo).ToListAsync(ct),
        assignments = await _db.HrmPayEmployeeComponents.AsNoTracking().CountAsync(ct),
        adjustments = await _db.HrmPayAdjustments.AsNoTracking()
            .Where(x => x.Year == DefaultYear && x.MonthNo == DefaultMonth)
            .Join(_db.HrmEmpPersons, a => a.PersonId, p => p.Id, (a, p) => new
            {
                a.Id, a.ComponentCode, a.Kind, a.Amount, a.Reason, a.Status,
                p.PersonnelCode, p.FirstName, p.LastName
            }).ToListAsync(ct)
    });

    [HttpGet("loans")]
    public async Task<IActionResult> Loans(CancellationToken ct)
    {
        var loans = await (from l in _db.HrmPayLoans.AsNoTracking()
                           join p in _db.HrmEmpPersons.AsNoTracking() on l.PersonId equals p.Id
                           select new
                           {
                               l.Id, l.PersonId, l.Title, l.Principal, l.InstallmentCount,
                               l.InstallmentAmount, l.PaidCount, l.Remaining, l.StartDate, l.Status,
                               p.PersonnelCode, p.FirstName, p.LastName
                           }).ToListAsync(ct);
        return Ok(new
        {
            total = loans.Sum(x => x.Remaining),
            count = loans.Count,
            monthly = loans.Sum(x => x.InstallmentAmount),
            rows = loans.OrderBy(x => x.PersonnelCode).Select(x => new
            {
                x.Id, x.Title, x.PersonnelCode, x.FirstName, x.LastName, x.Principal,
                x.InstallmentCount, x.InstallmentAmount, x.PaidCount, x.Remaining, x.StartDate, x.Status,
                progress = x.Principal == 0 ? 0 : Math.Round(x.Remaining * 100m / x.Principal, 0)
            })
        });
    }


    // ==================================================================
    // ورود دادهٔ فاز ۴: پارامترهای سال، پله‌های مالیات، اجزای حقوق،
    // تخصیص جزء به پرسنل، تعدیل‌های دوره و وام‌ها
    // ==================================================================

    // ------------------------------------------------------------------ پارامترهای سال
    // نرخ سنوات اختیاری است تا کلاینت‌های قدیمی بدون این فیلد هم بتوانند تنظیمات را ارسال کنند.
    public sealed record SettingInput(short Year, decimal MinWage, decimal InsuranceEmployeeRate,
        decimal InsuranceEmployerRate, decimal InsuranceCeiling, decimal TaxExemption,
        int StandardHoursPerMonth, decimal OvertimeFactor, decimal HousingAllowance,
        decimal FoodAllowance, decimal MarriageAllowance, decimal ChildAllowance,
        decimal SeniorityAnnualRate, bool IsActive);

    private static string? SettingError(SettingInput i)
    {
        if (i.Year is < 1390 or > 1450) return "سال باید بین ۱۳۹۰ تا ۱۴۵۰ باشد.";
        if (i.MinWage < 0) return "حداقل حقوق نمی‌تواند منفی باشد.";
        // نرخ‌ها کسری ذخیره می‌شوند (۰.۰۷ = ۷٪)
        if (i.InsuranceEmployeeRate is < 0 or > 0.5m) return "نرخ بیمهٔ کارمند باید بین ۰ تا ۰.۵ (۰ تا ۵۰٪) باشد.";
        if (i.InsuranceEmployerRate is < 0 or > 0.5m) return "نرخ بیمهٔ کارفرما باید بین ۰ تا ۰.۵ باشد.";
        if (i.InsuranceCeiling < 0) return "سقف بیمه نمی‌تواند منفی باشد.";
        if (i.TaxExemption < 0) return "معافیت مالیات نمی‌تواند منفی باشد.";
        if (i.StandardHoursPerMonth is < 1 or > 300) return "ساعت استاندارد ماه باید بین ۱ تا ۳۰۰ باشد.";
        if (i.OvertimeFactor < 1) return "ضریب اضافه‌کاری نمی‌تواند کمتر از ۱ باشد.";
        if (i.HousingAllowance < 0 || i.FoodAllowance < 0 || i.MarriageAllowance < 0 || i.ChildAllowance < 0)
            return "مبالغ کمک‌هزینه‌ها نمی‌تواند منفی باشد.";
        if (i.SeniorityAnnualRate < 0) return "نرخ سالانهٔ سنوات نمی‌تواند منفی باشد.";
        // سقف منطقی: نرخ سالانه نباید از ۱۰۰٬۰۰۰٬۰۰۰٬۰۰۰ ریال بیشتر باشد (جلوگیری از ورود اشتباه مثلاً به ریال به‌جای تومانِ چندباره)
        if (i.SeniorityAnnualRate > 100_000_000_000m) return "نرخ سالانهٔ سنوات بیش از حد مجاز است (حداکثر ۱۰۰٬۰۰۰٬۰۰۰٬۰۰۰ ریال).";
        return null;
    }

    [HttpPut("settings")]
    public async Task<IActionResult> SaveSettings([FromBody] SettingInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (SettingError(input) is { } err) return BadRequest(new { message = err });

        var setting = await _db.HrmPaySettings.FirstOrDefaultAsync(x => x.Year == input.Year, ct);
        if (setting == null)
        {
            setting = new HrmPaySetting { Year = input.Year };
            _db.HrmPaySettings.Add(setting);
        }
        setting.MinWage = input.MinWage;
        setting.InsuranceEmployeeRate = input.InsuranceEmployeeRate;
        setting.InsuranceEmployerRate = input.InsuranceEmployerRate;
        setting.InsuranceCeiling = input.InsuranceCeiling;
        setting.TaxExemption = input.TaxExemption;
        setting.StandardHoursPerMonth = input.StandardHoursPerMonth;
        setting.OvertimeFactor = input.OvertimeFactor;
        setting.HousingAllowance = input.HousingAllowance;
        setting.FoodAllowance = input.FoodAllowance;
        setting.MarriageAllowance = input.MarriageAllowance;
        setting.ChildAllowance = input.ChildAllowance;
        setting.SeniorityAnnualRate = input.SeniorityAnnualRate;
        setting.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { setting.Id, setting.Year });
    }

    public sealed record BracketInput(byte OrderNo, decimal FromAmount, decimal? ToAmount, decimal Rate);

    /// <summary>جایگزینی کامل پله‌های مالیات یک سال</summary>
    // توجه: قید مسیر `short` در ASP.NET Core وجود ندارد و باعث خطای «constraint reference could not be resolved» می‌شد؛ از int استفاده و به short تبدیل می‌شود.
    [HttpPut("settings/{year:int}/brackets")]
    public async Task<IActionResult> SaveBrackets(int year, [FromBody] List<BracketInput> input,
        CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (year is < 1390 or > 1450) return BadRequest(new { message = "سال باید بین ۱۳۹۰ تا ۱۴۵۰ باشد." });
        if (input == null || input.Count == 0) return BadRequest(new { message = "حداقل یک پلهٔ مالیات لازم است." });
        if (input.GroupBy(x => x.OrderNo).Any(g => g.Count() > 1))
            return BadRequest(new { message = "شمارهٔ ترتیب پله‌ها تکراری است." });

        foreach (var b in input.OrderBy(x => x.OrderNo))
        {
            if (b.FromAmount < 0) return BadRequest(new { message = "مبلغ شروع پله نمی‌تواند منفی باشد." });
            if (b.ToAmount is { } to && to <= b.FromAmount)
                return BadRequest(new { message = $"سقف پلهٔ {b.OrderNo} باید بزرگ‌تر از شروع آن باشد." });
            if (b.Rate is < 0 or > 1) return BadRequest(new { message = "نرخ مالیات باید بین ۰ تا ۱ (۰ تا ۱۰۰٪) باشد." });
        }

        var yearShort = (short)year;
        var existing = await _db.HrmPayTaxBrackets.Where(x => x.Year == yearShort).ToListAsync(ct);
        if (existing.Count > 0) _db.HrmPayTaxBrackets.RemoveRange(existing);
        foreach (var b in input.OrderBy(x => x.OrderNo))
            _db.HrmPayTaxBrackets.Add(new HrmPayTaxBracket
            {
                Year = yearShort, OrderNo = b.OrderNo, FromAmount = b.FromAmount,
                ToAmount = b.ToAmount, Rate = b.Rate
            });
        await _db.SaveChangesAsync(ct);
        return Ok(new { year, rows = input.Count });
    }

    // ------------------------------------------------------------------ اجزای حقوق
    public sealed record ComponentInput(string? Code, string? Title, string? Kind, string? Nature,
        string? Basis, decimal? Amount, decimal? Percent, int SortNo, bool IsInsurable, bool IsTaxable,
        bool IsActive);

    private static string? ComponentError(ComponentInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Code) || string.IsNullOrWhiteSpace(i.Title))
            return "کد و عنوان جزء حقوق الزامی است.";
        if (i.Kind != "مزایا" && i.Kind != "کسور") return "نوع جزء باید «مزایا» یا «کسور» باشد.";
        if (i.Amount is < 0) return "مبلغ نمی‌تواند منفی باشد.";
        if (i.Percent is < 0 or > 100) return "درصد باید بین ۰ تا ۱۰۰ باشد.";
        if (i.Amount == null && i.Percent == null) return "یکی از مبلغ یا درصد باید مشخص شود.";
        return null;
    }

    [HttpPost("components")]
    public async Task<IActionResult> AddComponent([FromBody] ComponentInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (ComponentError(input) is { } err) return BadRequest(new { message = err });
        var code = input.Code!.Trim().ToUpperInvariant();
        if (await _db.HrmPayComponents.AnyAsync(x => x.Code == code, ct))
            return Conflict(new { message = "جزء حقوقی با این کد قبلاً ثبت شده است." });

        var c = new HrmPayComponent
        {
            Code = Cl(code, 20)!, Title = Cl(input.Title, 60)!, Kind = input.Kind!,
            Nature = Cl(input.Nature, 20) ?? "ثابت", Basis = Cl(input.Basis, 30) ?? "مبلغ ثابت",
            Amount = input.Amount, Percent = input.Percent, SortNo = input.SortNo,
            IsInsurable = input.IsInsurable, IsTaxable = input.IsTaxable, IsActive = input.IsActive
        };
        _db.HrmPayComponents.Add(c);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { c.Id, c.Code });
    }

    [HttpPut("components/{id:int}")]
    public async Task<IActionResult> UpdateComponent(int id, [FromBody] ComponentInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (ComponentError(input) is { } err) return BadRequest(new { message = err });
        var c = await _db.HrmPayComponents.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound();
        var code = input.Code!.Trim().ToUpperInvariant();
        if (await _db.HrmPayComponents.AnyAsync(x => x.Id != id && x.Code == code, ct))
            return Conflict(new { message = "کد جزء حقوق تکراری است." });

        var oldCode = c.Code;
        c.Code = Cl(code, 20)!;
        c.Title = Cl(input.Title, 60)!;
        c.Kind = input.Kind!;
        c.Nature = Cl(input.Nature, 20) ?? c.Nature;
        c.Basis = Cl(input.Basis, 30) ?? c.Basis;
        c.Amount = input.Amount;
        c.Percent = input.Percent;
        c.SortNo = input.SortNo;
        c.IsInsurable = input.IsInsurable;
        c.IsTaxable = input.IsTaxable;
        c.IsActive = input.IsActive;

        // اگر کد تغییر کرد، ارجاع‌های پرسنلی هم منتقل شوند تا تخصیص‌ها یتیم نمانند
        if (!string.Equals(oldCode, c.Code, StringComparison.Ordinal))
        {
            foreach (var a in await _db.HrmPayEmployeeComponents.Where(x => x.ComponentCode == oldCode).ToListAsync(ct))
                a.ComponentCode = c.Code;
            foreach (var aj in await _db.HrmPayAdjustments.Where(x => x.ComponentCode == oldCode).ToListAsync(ct))
                aj.ComponentCode = c.Code;
        }

        await _db.SaveChangesAsync(ct);
        return Ok(new { c.Id, c.Code });
    }

    [HttpDelete("components/{id:int}")]
    public async Task<IActionResult> DeleteComponent(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var c = await _db.HrmPayComponents.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound();
        if (await _db.HrmPayEmployeeComponents.AnyAsync(x => x.ComponentCode == c.Code, ct))
            return Conflict(new { message = "این جزء حقوق به پرسنل تخصیص یافته است؛ ابتدا تخصیص‌ها را حذف کنید." });
        if (await _db.HrmPayAdjustments.AnyAsync(x => x.ComponentCode == c.Code, ct))
            return Conflict(new { message = "برای این جزء حقوق، تعدیل ثبت شده است." });
        _db.HrmPayComponents.Remove(c);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ تخصیص جزء به پرسنل
    public sealed record EmployeeComponentInput(int PersonId, string? ComponentCode, decimal? Amount,
        decimal? Percent, string? FromDate, string? ToDate, string? Note);

    [HttpGet("employee-components")]
    public async Task<IActionResult> EmployeeComponents([FromQuery] int? personId, CancellationToken ct)
    {
        var q = from a in _db.HrmPayEmployeeComponents.AsNoTracking()
                join p in _db.HrmEmpPersons.AsNoTracking() on a.PersonId equals p.Id
                join c in _db.HrmPayComponents.AsNoTracking() on a.ComponentCode equals c.Code into gc
                from c in gc.DefaultIfEmpty()
                select new
                {
                    a.Id, a.PersonId, a.ComponentCode, a.Amount, a.Percent, a.FromDate, a.ToDate, a.Note,
                    p.PersonnelCode, p.FirstName, p.LastName,
                    title = c == null ? null : c.Title, kind = c == null ? null : c.Kind
                };
        var rows = await q.ToListAsync(ct);
        if (personId is > 0) rows = rows.Where(x => x.PersonId == personId).ToList();
        return Ok(rows.OrderByDescending(x => x.FromDate));
    }

    private static string? EmployeeComponentError(EmployeeComponentInput i)
    {
        if (i.PersonId <= 0) return "انتخاب پرسنل الزامی است.";
        if (string.IsNullOrWhiteSpace(i.ComponentCode)) return "انتخاب جزء حقوق الزامی است.";
        if (i.Amount is null && i.Percent is null) return "یکی از مبلغ یا درصد باید وارد شود.";
        if (i.Amount is < 0) return "مبلغ نمی‌تواند منفی باشد.";
        if (i.Percent is < 0 or > 100) return "درصد باید بین ۰ تا ۱۰۰ باشد.";
        if (string.IsNullOrWhiteSpace(i.FromDate) || i.FromDate!.Trim().Length != 10)
            return "تاریخ شروع باید به قالب ۱۴۰۵/۰۹/۰۱ باشد.";
        if (!string.IsNullOrWhiteSpace(i.ToDate) && i.ToDate!.Trim().Length != 10)
            return "تاریخ پایان باید به قالب ۱۴۰۵/۰۹/۰۱ باشد.";
        return null;
    }

    [HttpPost("employee-components")]
    public async Task<IActionResult> AddEmployeeComponent([FromBody] EmployeeComponentInput input,
        CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (EmployeeComponentError(input) is { } err) return BadRequest(new { message = err });
        if (!await PersonExistsAsync(input.PersonId, ct)) return NotFound(new { message = "پرسنل پیدا نشد." });
        var code = input.ComponentCode!.Trim().ToUpperInvariant();
        if (!await _db.HrmPayComponents.AnyAsync(x => x.Code == code, ct))
            return BadRequest(new { message = "جزء حقوق انتخاب‌شده معتبر نیست." });
        if (!string.IsNullOrWhiteSpace(input.ToDate)
            && string.CompareOrdinal(input.ToDate!.Trim(), input.FromDate!.Trim()) < 0)
            return BadRequest(new { message = "تاریخ پایان نمی‌تواند قبل از شروع باشد." });

        var row = new HrmPayEmployeeComponent
        {
            PersonId = input.PersonId, ComponentCode = code, Amount = input.Amount, Percent = input.Percent,
            FromDate = input.FromDate!.Trim(), ToDate = Cl(input.ToDate, 10), Note = Cl(input.Note, 200)
        };
        _db.HrmPayEmployeeComponents.Add(row);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { row.Id });
    }

    [HttpPut("employee-components/{id:int}")]
    public async Task<IActionResult> UpdateEmployeeComponent(int id, [FromBody] EmployeeComponentInput input,
        CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (EmployeeComponentError(input) is { } err) return BadRequest(new { message = err });
        var row = await _db.HrmPayEmployeeComponents.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        var code = input.ComponentCode!.Trim().ToUpperInvariant();
        if (!await _db.HrmPayComponents.AnyAsync(x => x.Code == code, ct))
            return BadRequest(new { message = "جزء حقوق انتخاب‌شده معتبر نیست." });

        row.ComponentCode = code;
        row.Amount = input.Amount;
        row.Percent = input.Percent;
        row.FromDate = input.FromDate!.Trim();
        row.ToDate = Cl(input.ToDate, 10);
        row.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { row.Id });
    }

    [HttpDelete("employee-components/{id:int}")]
    public async Task<IActionResult> DeleteEmployeeComponent(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var row = await _db.HrmPayEmployeeComponents.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        _db.HrmPayEmployeeComponents.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ تعدیل‌های دوره
    public sealed record AdjustmentInput(int PersonId, short Year, byte MonthNo, string? ComponentCode,
        string? Kind, decimal Amount, string? Reason);

    private static string? AdjustmentError(AdjustmentInput i)
    {
        if (i.PersonId <= 0) return "انتخاب پرسنل الزامی است.";
        if (i.Year is < 1390 or > 1450) return "سال دوره معتبر نیست.";
        if (i.MonthNo is < 1 or > 12) return "ماه دوره باید بین ۱ تا ۱۲ باشد.";
        if (i.Kind != "مزایا" && i.Kind != "کسور") return "نوع تعدیل باید «مزایا» یا «کسور» باشد.";
        if (i.Amount <= 0) return "مبلغ تعدیل باید بزرگ‌تر از صفر باشد.";
        if (string.IsNullOrWhiteSpace(i.Reason)) return "دلیل تعدیل الزامی است.";
        return null;
    }

    [HttpGet("adjustments")]
    public async Task<IActionResult> Adjustments([FromQuery] short year, [FromQuery] byte month,
        CancellationToken ct)
    {
        if (year == 0) year = DefaultYear;
        if (month == 0) month = DefaultMonth;
        var rows = await (from a in _db.HrmPayAdjustments.AsNoTracking()
                          where a.Year == year && a.MonthNo == month
                          join p in _db.HrmEmpPersons.AsNoTracking() on a.PersonId equals p.Id
                          select new
                          {
                              a.Id, a.PersonId, a.Year, a.MonthNo, a.ComponentCode, a.Kind, a.Amount,
                              a.Reason, a.Status, p.PersonnelCode, p.FirstName, p.LastName
                          }).ToListAsync(ct);
        return Ok(rows.OrderBy(x => x.PersonnelCode));
    }

    [HttpPost("adjustments")]
    public async Task<IActionResult> AddAdjustment([FromBody] AdjustmentInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (AdjustmentError(input) is { } err) return BadRequest(new { message = err });
        if (!await PersonExistsAsync(input.PersonId, ct)) return NotFound(new { message = "پرسنل پیدا نشد." });
        if (!string.IsNullOrWhiteSpace(input.ComponentCode))
        {
            var code = input.ComponentCode!.Trim().ToUpperInvariant();
            if (!await _db.HrmPayComponents.AnyAsync(x => x.Code == code, ct))
                return BadRequest(new { message = "جزء حقوق انتخاب‌شده معتبر نیست." });
            input = input with { ComponentCode = code };
        }

        var period = await _db.HrmPayPeriods.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Year == input.Year && x.MonthNo == input.MonthNo, ct);
        if (period?.Status == "تأیید")
            return Conflict(new { message = "دورهٔ تأییدشده قفل است؛ برای تغییر، دوره را باز کنید." });

        var a = new HrmPayAdjustment
        {
            PersonId = input.PersonId, Year = input.Year, MonthNo = input.MonthNo,
            ComponentCode = Cl(input.ComponentCode, 20) ?? "ADJ", Kind = input.Kind!,
            Amount = input.Amount, Reason = Cl(input.Reason, 200), Status = "در انتظار",
            CreatedAt = DateTime.UtcNow
        };
        _db.HrmPayAdjustments.Add(a);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { a.Id, a.Status });
    }

    [HttpPut("adjustments/{id:int}")]
    public async Task<IActionResult> UpdateAdjustment(int id, [FromBody] AdjustmentInput input,
        CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (AdjustmentError(input) is { } err) return BadRequest(new { message = err });
        var a = await _db.HrmPayAdjustments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a == null) return NotFound();
        if (a.Status == "تأیید") return Conflict(new { message = "تعدیل تأییدشده قابل ویرایش نیست." });
        a.Kind = input.Kind!;
        a.Amount = input.Amount;
        a.Reason = Cl(input.Reason, 200);
        a.ComponentCode = Cl(input.ComponentCode, 20) ?? a.ComponentCode;
        await _db.SaveChangesAsync(ct);
        return Ok(new { a.Id });
    }

    /// <summary>تأیید تعدیل — موتور حقوق فقط تعدیل‌های «تأیید» را در فیش اثر می‌دهد.</summary>
    [HttpPost("adjustments/{id:int}/approve")]
    public async Task<IActionResult> ApproveAdjustment(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var a = await _db.HrmPayAdjustments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a == null) return NotFound();
        if (a.Status == "تأیید") return Conflict(new { message = "این تعدیل قبلاً تأیید شده است." });
        a.Status = "تأیید";
        await _db.SaveChangesAsync(ct);
        return Ok(new { a.Id, a.Status });
    }

    [HttpDelete("adjustments/{id:int}")]
    public async Task<IActionResult> DeleteAdjustment(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var a = await _db.HrmPayAdjustments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a == null) return NotFound();
        if (a.Status == "تأیید") return Conflict(new { message = "تعدیل تأییدشده قابل حذف نیست." });
        _db.HrmPayAdjustments.Remove(a);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    // ------------------------------------------------------------------ وام‌ها
    public sealed record LoanInput(int PersonId, string? Title, decimal Principal, int InstallmentCount,
        string? StartDate, string? Note);

    [HttpPost("loans")]
    public async Task<IActionResult> AddLoan([FromBody] LoanInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (input.PersonId <= 0) return BadRequest(new { message = "انتخاب پرسنل الزامی است." });
        if (string.IsNullOrWhiteSpace(input.Title)) return BadRequest(new { message = "عنوان وام الزامی است." });
        if (input.Principal <= 0) return BadRequest(new { message = "مبلغ وام باید بزرگ‌تر از صفر باشد." });
        if (input.InstallmentCount is < 1 or > 120)
            return BadRequest(new { message = "تعداد اقساط باید بین ۱ تا ۱۲۰ باشد." });
        if (string.IsNullOrWhiteSpace(input.StartDate) || input.StartDate!.Trim().Length != 10)
            return BadRequest(new { message = "تاریخ شروع باید به قالب ۱۴۰۵/۰۹/۰۱ باشد." });
        if (!await PersonExistsAsync(input.PersonId, ct)) return NotFound(new { message = "پرسنل پیدا نشد." });

        var hasOpen = await _db.HrmPayLoans.AnyAsync(l => l.PersonId == input.PersonId
            && l.Status == "جاری" && l.Remaining > 0, ct);
        if (hasOpen) return Conflict(new { message = "این پرسنل یک وام جاری دارد؛ ابتدا آن را تسویه کنید." });

        var loan = new HrmPayLoan
        {
            PersonId = input.PersonId, Title = Cl(input.Title, 80)!,
            Principal = input.Principal, InstallmentCount = input.InstallmentCount,
            InstallmentAmount = Math.Ceiling(input.Principal / input.InstallmentCount),
            PaidCount = 0, Remaining = input.Principal, StartDate = input.StartDate!.Trim(),
            Status = "جاری", ApprovedBy = Cl(User?.Identity?.Name, 80)
        };
        _db.HrmPayLoans.Add(loan);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created,
            new { loan.Id, loan.InstallmentAmount, loan.Remaining });
    }

    /// <summary>ثبت پرداخت یک قسط (خارج از محاسبهٔ دوره — مثلاً کسر نقدی یا تسویهٔ زودهنگام)</summary>
    [HttpPost("loans/{id:int}/pay")]
    public async Task<IActionResult> PayLoanInstallment(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var loan = await _db.HrmPayLoans.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (loan == null) return NotFound();
        if (loan.Remaining <= 0) return Conflict(new { message = "این وام تسویه شده است." });

        var amount = Math.Min(loan.InstallmentAmount, loan.Remaining);
        loan.PaidCount++;
        loan.Remaining -= amount;
        if (loan.Remaining <= 0) { loan.Remaining = 0; loan.Status = "تسویه‌شده"; }

        var last = await _db.HrmPayLoanInstallments.AsNoTracking()
            .Where(x => x.LoanId == id).OrderByDescending(x => x.Year).ThenByDescending(x => x.MonthNo)
            .FirstOrDefaultAsync(ct);
        var year = last?.Year ?? short.Parse(loan.StartDate.Substring(0, 4));
        var month = last == null ? (byte)1 : (byte)(last.MonthNo % 12 + 1);

        _db.HrmPayLoanInstallments.Add(new HrmPayLoanInstallment
        {
            LoanId = loan.Id, PersonId = loan.PersonId, Year = year, MonthNo = month,
            Amount = amount, Status = "پرداخت دستی", PaidAt = HrmPersianCalendar.MonthEndDate(year, month)
        });
        await _db.SaveChangesAsync(ct);
        return Ok(new { loan.Id, loan.PaidCount, loan.Remaining, loan.Status });
    }

    [HttpDelete("loans/{id:int}")]
    public async Task<IActionResult> DeleteLoan(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var loan = await _db.HrmPayLoans.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (loan == null) return NotFound();
        if (loan.PaidCount > 0)
            return Conflict(new { message = "برای این وام قسط کسر شده است؛ حذف مجاز نیست." });
        var installments = await _db.HrmPayLoanInstallments.Where(x => x.LoanId == id).ToListAsync(ct);
        if (installments.Count > 0) _db.HrmPayLoanInstallments.RemoveRange(installments);
        _db.HrmPayLoans.Remove(loan);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    /// <summary>فهرست کوتاه پرسنل فعال برای انتخابگرهای فرم</summary>
    [HttpGet("persons")]
    public async Task<IActionResult> Persons(CancellationToken ct)
        => Ok(await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive)
            .OrderBy(p => p.PersonnelCode)
            .Select(p => new { p.Id, p.PersonnelCode, p.FirstName, p.LastName }).ToListAsync(ct));

    // ------------------------------------------------------------------ نوشتاری
    public sealed record CalcInput(short Year, byte Month, bool Force = false);

    /// <summary>محاسبهٔ حقوق دوره — ایدمپوتنت (فیش‌های قبلی همان دوره بازنویسی می‌شوند).</summary>
    [HttpPost("calculate")]
    public async Task<IActionResult> Calculate([FromBody] CalcInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var year = input.Year == 0 ? DefaultYear : input.Year;
        var month = input.Month == 0 ? DefaultMonth : input.Month;
        if (year is < 1390 or > 1450) return BadRequest(new { message = "سال باید بین ۱۳۹۰ تا ۱۴۵۰ باشد." });
        if (month is < 1 or > 12) return BadRequest(new { message = "ماه باید بین ۱ تا ۱۲ باشد." });
        // 🔒 دورهٔ تأییدشده قفل است: محاسبهٔ مجدد نباید بی‌سروصدا وضعیت را به «محاسبه‌شده» برگرداند
        // (پیش‌تر این کار باعث می‌شد فیش‌های تأییدشده بی‌اطلاع مدیر بازنویسی شوند).
        var locked = await _db.HrmPayPeriods.FirstOrDefaultAsync(x => x.Year == year && x.MonthNo == month, ct);
        if (locked != null && HrPayrollEngine.IsPeriodLocked(locked.Status) && !input.Force)
            return Conflict(new { message = $"دورهٔ حقوق در وضعیت «{locked.Status}» قفل است؛ برای محاسبهٔ مجدد، تأیید صریح (force) لازم است." });
        HrPayrollEngine.CalcResult result;
        try { result = await HrPayrollEngine.CalculateAsync(_db, year, month, ct, force: input.Force); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = ex.Message }); }
        catch (HrBranchCalendarService.BranchCalendarNotConfiguredException ex) { return Conflict(new { message = ex.Message, problems = ex.Problems }); }
        catch (InvalidOperationException ex) { return Conflict(new { message = ex.Message }); }
        if (result.Payslips == 0)
            return BadRequest(new { message = "کارکرد ماهانهٔ این دوره وجود ندارد؛ ابتدا در فاز ۳ «محاسبهٔ مجدد ماه» را اجرا کنید." });
        return Ok(new
        {
            result.Year, result.MonthNo, result.Payslips, result.Lines,
            gross = result.Gross, deduction = result.Deduction, net = result.Net
        });
    }

    /// <summary>تأیید دوره — از این لحظه فیش‌ها آمادهٔ پرداخت‌اند.</summary>
    [HttpPost("period/{id:int}/approve")]
    public async Task<IActionResult> Approve(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var period = await _db.HrmPayPeriods.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (period == null) return NotFound();
        if (period.Status == "تأیید") return Conflict(new { message = "این دوره قبلاً تأیید شده است." });

        period.Status = "تأیید";
        period.ApprovedBy = User?.Identity?.Name ?? "مدیر منابع انسانی";
        await _db.SaveChangesAsync(ct);

        var slips = await _db.HrmPayPayslips
            .Where(x => x.Year == period.Year && x.MonthNo == period.MonthNo).ToListAsync(ct);
        foreach (var s in slips) s.Status = "تأیید";
        await _db.SaveChangesAsync(ct);

        return Ok(new { period.Id, period.Status, payslips = slips.Count, period.NetTotal });
    }

    // ==================================================================
    // مرحلهٔ ۲ — خروجی‌های قانونی (تأمین اجتماعی / مالیات / بانک) و عیدی/سنوات/تسویه
    // ==================================================================

    [HttpGet("statutory/preflight")]
    public async Task<IActionResult> StatutoryPreflight([FromQuery] short? year, [FromQuery] byte? month,
        [FromQuery] string? workshopCode, CancellationToken ct)
    {
        var y = year ?? DefaultYear;
        var m = month ?? DefaultMonth;
        try { return Ok(await HrStatutoryExportService.BuildPreflightAsync(_db, y, m, workshopCode, ct)); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = ex.Message }); }
        catch (HrBranchCalendarService.BranchCalendarNotConfiguredException ex) { return Conflict(new { message = ex.Message, problems = ex.Problems }); }
    }

    [HttpGet("statutory/tamin-zip")]
    public async Task<IActionResult> DownloadTaminZip([FromQuery] short? year, [FromQuery] byte? month,
        [FromQuery] string? workshopCode, [FromQuery] string? listNo, CancellationToken ct)
    {
        var y = year ?? DefaultYear;
        var m = month ?? DefaultMonth;
        byte[] bytes;
        try { bytes = await HrStatutoryExportService.BuildTaminZipAsync(_db, y, m, workshopCode, listNo, ct); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = ex.Message }); }
        catch (HrBranchCalendarService.BranchCalendarNotConfiguredException ex) { return Conflict(new { message = ex.Message, problems = ex.Problems }); }
        return File(bytes, "application/zip", $"Tamin_{y}_{m:00}.zip");
    }

    [HttpGet("statutory/tamin-csv")]
    public async Task<IActionResult> DownloadTaminCsv([FromQuery] short? year, [FromQuery] byte? month,
        [FromQuery] string? workshopCode, CancellationToken ct)
    {
        var y = year ?? DefaultYear;
        var m = month ?? DefaultMonth;
        HrStatutoryExportService.PreflightReport report;
        try { report = await HrStatutoryExportService.BuildPreflightAsync(_db, y, m, workshopCode, ct); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = ex.Message }); }
        catch (HrBranchCalendarService.BranchCalendarNotConfiguredException ex) { return Conflict(new { message = ex.Message, problems = ex.Problems }); }
        return File(HrStatutoryExportService.BuildTaminCsvBytes(report), "text/csv; charset=utf-8", $"Tamin_{y}_{m:00}.csv");
    }

    [HttpGet("statutory/tax-zip")]
    public async Task<IActionResult> DownloadTaxZip([FromQuery] short? year, [FromQuery] byte? month, CancellationToken ct)
    {
        var y = year ?? DefaultYear;
        var m = month ?? DefaultMonth;
        byte[] bytes;
        try { bytes = await HrStatutoryExportService.BuildTaxZipAsync(_db, y, m, ct); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = ex.Message }); }
        catch (HrBranchCalendarService.BranchCalendarNotConfiguredException ex) { return Conflict(new { message = ex.Message, problems = ex.Problems }); }
        return File(bytes, "application/zip", $"Tax_Salary_{y}_{m:00}.zip");
    }

    [HttpGet("statutory/bank-csv")]
    public async Task<IActionResult> DownloadBankCsv([FromQuery] short? year, [FromQuery] byte? month, CancellationToken ct)
    {
        var y = year ?? DefaultYear;
        var m = month ?? DefaultMonth;
        HrStatutoryExportService.PreflightReport report;
        try { report = await HrStatutoryExportService.BuildPreflightAsync(_db, y, m, null, ct); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = ex.Message }); }
        catch (HrBranchCalendarService.BranchCalendarNotConfiguredException ex) { return Conflict(new { message = ex.Message, problems = ex.Problems }); }
        return File(HrStatutoryExportService.BuildBankCsvBytes(report), "text/csv; charset=utf-8", $"Bank_Paya_{y}_{m:00}.csv");
    }

    [HttpGet("statutory/bank-xml")]
    public async Task<IActionResult> DownloadBankXml([FromQuery] short? year, [FromQuery] byte? month, CancellationToken ct)
    {
        var y = year ?? DefaultYear;
        var m = month ?? DefaultMonth;
        HrStatutoryExportService.PreflightReport report;
        try { report = await HrStatutoryExportService.BuildPreflightAsync(_db, y, m, null, ct); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = ex.Message }); }
        catch (HrBranchCalendarService.BranchCalendarNotConfiguredException ex) { return Conflict(new { message = ex.Message, problems = ex.Problems }); }
        return File(HrStatutoryExportService.BuildBankPayaXmlBytes(report), "application/xml; charset=utf-8", $"Bank_ACH_{y}_{m:00}.xml");
    }

    [HttpGet("benefits/eidi-sanavat")]
    public async Task<IActionResult> EidiSanavat([FromQuery] short? year, CancellationToken ct)
    {
        var y = year ?? DefaultYear;
        try { return Ok(await HrIranLaborCalculator.BuildEidiSanavatReportAsync(_db, y, ct)); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = ex.Message }); }
    }

    [HttpGet("benefits/eidi-sanavat-csv")]
    public async Task<IActionResult> DownloadEidiSanavatCsv([FromQuery] short? year, CancellationToken ct)
    {
        var y = year ?? DefaultYear;
        HrIranLaborCalculator.EidiSanavatReport report;
        try { report = await HrIranLaborCalculator.BuildEidiSanavatReportAsync(_db, y, ct); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = ex.Message }); }
        return File(HrStatutoryExportService.BuildEidiSanavatCsvBytes(report), "text/csv; charset=utf-8", $"Eidi_Sanavat_{y}.csv");
    }

    [HttpGet("benefits/settlement")]
    public async Task<IActionResult> CalculateSettlement(
        [FromQuery] int personId,
        [FromQuery] string? exitDate,
        [FromQuery] int? lastMonthDays,
        [FromQuery] decimal? leaveBuyoutDays,
        CancellationToken ct)
    {
        if (personId <= 0) return BadRequest(new { message = "انتخاب پرسنل الزامی است." });
        HrIranLaborCalculator.SettlementResult? result;
        try { result = await HrIranLaborCalculator.CalculateSettlementAsync(_db, personId, exitDate, lastMonthDays, leaveBuyoutDays, ct); }
        catch (HrPayrollEngine.PayrollNotConfiguredException ex) { return Conflict(new { message = ex.Message }); }
        if (result == null) return NotFound(new { message = "پرسنل یافت نشد." });
        return Ok(result);
    }

    // ==================================================================
    // مرحلهٔ ۳ — صدور سند حسابداری خودکار حقوق و دستمزد (اتصال به ماژول مالی)
    // ==================================================================

    [HttpGet("accounting/preview")]
    public async Task<IActionResult> AccountingPreview([FromQuery] short? year, [FromQuery] byte? month, CancellationToken ct)
    {
        var y = year ?? DefaultYear;
        var m = month ?? DefaultMonth;
        return Ok(await HrPayrollAccountingService.BuildPreviewAsync(_db, _rbacDb, _accounting, y, m, ct));
    }

    [HttpPost("accounting/post")]
    public async Task<IActionResult> PostAccountingVoucher(
        [FromBody] HrPayrollAccountingService.VoucherMappingInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("صدور سند حسابداری حقوق") is { } deny) return deny;
        try
        {
            var userName = User?.Identity?.Name ?? "hrm-system";
            var res = await HrPayrollAccountingService.PostPayrollVoucherAsync(_db, _rbacDb, _accounting, input, userName, ct);
            return Ok(res);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("accounting/journal-csv")]
    public async Task<IActionResult> DownloadJournalCsv([FromQuery] short? year, [FromQuery] byte? month, CancellationToken ct)
    {
        var y = year ?? DefaultYear;
        var m = month ?? DefaultMonth;
        var preview = await HrPayrollAccountingService.BuildPreviewAsync(_db, _rbacDb, _accounting, y, m, ct);
        var bytes = HrPayrollAccountingService.BuildJournalCsvBytes(preview);
        return File(bytes, "text/csv; charset=utf-8", $"Payroll_Voucher_{y}_{m:00}.csv");
    }

    // ==================================================================
    // مرحلهٔ ۴ — فیش حقوقی رسمی آمادهٔ چاپ و ذخیرهٔ PDF (تکی و گروهی)
    // ==================================================================

    [HttpGet("payslip/{id:int}/print-html")]
    public async Task<IActionResult> PrintSinglePayslip(int id, CancellationToken ct)
    {
        var html = await HrOfficialPayslipService.BuildSinglePayslipHtmlAsync(_db, id, ct);
        if (html == null) return NotFound(new { message = "فیش حقوقی یافت نشد." });
        return Content(html, "text/html; charset=utf-8");
    }

    [HttpGet("payslips/batch-print-html")]
    public async Task<IActionResult> PrintBatchPayslips([FromQuery] short? year, [FromQuery] byte? month, CancellationToken ct)
    {
        var y = year ?? DefaultYear;
        var m = month ?? DefaultMonth;
        var html = await HrOfficialPayslipService.BuildBatchPayslipsHtmlAsync(_db, y, m, ct);
        return Content(html, "text/html; charset=utf-8");
    }
}
