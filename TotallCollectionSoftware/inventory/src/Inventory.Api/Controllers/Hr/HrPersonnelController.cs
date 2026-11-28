using Inventory.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers;

/// <summary>
/// فاز ۲ منابع انسانی — پرسنل و پرونده (جدول‌های Hrm_EMP_*).
/// فهرست با جست‌وجو/فیلتر/صفحه‌بندی، پروندهٔ کامل یک نفر، ثبت و ویرایش، تغییر وضعیت.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class HrPersonnelController : RbacControllerBase
{
    private readonly AppDbContext _db;
    public HrPersonnelController(AppDbContext db) : base(db) => _db = db;

    /// <summary>دسترسی نوشتن: یا از ماژول «منابع انسانی اصلی (HrMain)» یا «کارگزینی (HrCore)»</summary>
    private async Task<IActionResult?> DenyWriteAsync(string action)
    {
        if (await ForbiddenUnlessAnyAsync("HrMain", action, "Manage") is null) return null;
        return await ForbiddenUnlessAnyAsync("HrCore", action, "Manage");
    }

    private static string? Cl(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        return v.Length <= max ? v : v[..max];
    }

    private static string Req(string? value, string label)
        => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException($"{label} الزامی است.") : value.Trim();

    // ------------------------------------------------------------------ خلاصه
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var persons = await _db.HrmEmpPersons.AsNoTracking().CountAsync(ct);
        var byStatus = await _db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(x => x.Status).Select(g => new { status = g.Key, count = g.Count() })
            .ToListAsync(ct);
        var byUnit = await (
            from e in _db.HrmEmpEmployments.AsNoTracking()
            join u in _db.HrmBaseOrgUnits.AsNoTracking() on e.OrgUnitId equals u.Id into gu
            from u in gu.DefaultIfEmpty()
            group e by (u == null ? null : u.Name) into g
            select new { unit = g.Key ?? "بدون واحد", count = g.Count() }).ToListAsync(ct);
        var byGender = await _db.HrmEmpPersons.AsNoTracking()
            .GroupBy(x => x.Gender).Select(g => new { gender = g.Key, count = g.Count() }).ToListAsync(ct);
        var byEducation = await _db.HrmEmpPersons.AsNoTracking()
            .GroupBy(x => x.EducationLevel).Select(g => new { level = g.Key ?? "نامشخص", count = g.Count() })
            .ToListAsync(ct);

        var docs = await _db.HrmEmpDocuments.AsNoTracking().CountAsync(ct);
        var docsVerified = await _db.HrmEmpDocuments.AsNoTracking().CountAsync(x => x.IsVerified, ct);
        var expiring = await _db.HrmEmpDocuments.AsNoTracking()
            .CountAsync(x => x.ExpireDate != null && x.ExpireDate != "", ct);

        return Ok(new
        {
            persons,
            documents = docs,
            documentsVerified = docsVerified,
            documentsWithExpiry = expiring,
            employments = await _db.HrmEmpEmployments.AsNoTracking().CountAsync(ct),
            dependents = await _db.HrmEmpFamilies.AsNoTracking().CountAsync(x => x.IsDependent, ct),
            byStatus, byUnit, byGender, byEducation
        });
    }

    // ------------------------------------------------------------------ فهرست
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] string? search, [FromQuery] int? unitId,
        [FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 12,
        CancellationToken ct = default)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 200) pageSize = 12;

        // آخرین رکورد اشتغال هر پرسنل — با GroupBy/Max نوشته شده تا روی SQLite هم
        // (بدون نیاز به CROSS APPLY) ترجمه شود؛ قبلاً Take(1).DefaultIfEmpty() باعث خطای
        // «SQL APPLY not supported on SQLite» می‌شد.
        var latestEmployment = _db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(e => e.PersonId)
            .Select(g => new { PersonId = g.Key, MaxId = g.Max(x => x.Id) });

        var q =
            from p in _db.HrmEmpPersons.AsNoTracking()
            join l in latestEmployment on p.Id equals l.PersonId into gl
            from l in gl.DefaultIfEmpty()
            join e0 in _db.HrmEmpEmployments.AsNoTracking() on l.MaxId equals e0.Id into ge
            from e in ge.DefaultIfEmpty()
            join u in _db.HrmBaseOrgUnits.AsNoTracking() on e.OrgUnitId equals u.Id into gu
            from u in gu.DefaultIfEmpty()
            join pos in _db.HrmBasePositions.AsNoTracking() on e.PositionId equals pos.Id into gp
            from pos in gp.DefaultIfEmpty()
            select new { p, e, unitName = u == null ? null : u.Name, posTitle = pos == null ? null : pos.Title };

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(x => x.p.PersonnelCode.Contains(s) || x.p.FirstName.Contains(s)
                             || x.p.LastName.Contains(s) || x.p.NationalId.Contains(s)
                             || (x.p.FirstName + " " + x.p.LastName).Contains(s));
        }
        if (unitId is > 0) q = q.Where(x => x.e != null && x.e.OrgUnitId == unitId);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.e != null && x.e.Status == status);

        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(x => x.p.PersonnelCode)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                x.p.Id, x.p.PersonnelCode, x.p.FirstName, x.p.LastName, x.p.NationalId,
                x.p.Gender, x.p.EducationLevel, x.p.IsActive,
                x.unitName, x.posTitle,
                employmentType = x.e == null ? null : x.e.EmploymentType,
                hireDate = x.e == null ? null : x.e.HireDate,
                status = x.e == null ? null : x.e.Status,
                tenureMonths = x.e == null ? 0 : (x.e.TenureMonths ?? 0),
                baseSalary = x.e == null ? null : x.e.BaseSalary
            }).ToListAsync(ct);

        return Ok(new { total, page, pageSize, pages = (int)Math.Ceiling(total / (double)pageSize), rows });
    }

    // ------------------------------------------------------------------ پروندهٔ کامل
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Dossier(int id, CancellationToken ct)
    {
        var person = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (person == null) return NotFound();

        var employment = await (
            from e in _db.HrmEmpEmployments.AsNoTracking()
            where e.PersonId == id
            orderby e.Id descending
            join u in _db.HrmBaseOrgUnits.AsNoTracking() on e.OrgUnitId equals u.Id into gu
            from u in gu.DefaultIfEmpty()
            join pos in _db.HrmBasePositions.AsNoTracking() on e.PositionId equals pos.Id into gp
            from pos in gp.DefaultIfEmpty()
            join g in _db.HrmBaseGrades.AsNoTracking() on e.GradeId equals g.Id into gg
            from g in gg.DefaultIfEmpty()
            select new
            {
                e.Id, e.CompanyId, e.BranchId, e.OrgUnitId, e.PositionId, e.GradeId,
                e.EmploymentType, e.ContractType, e.HireDate, e.ProbationEnd, e.EndDate,
                e.WorkLocation, e.ShiftType, e.Status, e.BaseSalary, e.TenureMonths,
                unitName = u == null ? null : u.Name,
                positionTitle = pos == null ? null : pos.Title,
                gradeTitle = g == null ? null : g.Title
            }).FirstOrDefaultAsync(ct);

        var history = await (
            from h in _db.HrmEmpStatusLogs.AsNoTracking()
            where h.PersonId == id
            orderby h.ActionDate descending
            join fu in _db.HrmBaseOrgUnits.AsNoTracking() on h.FromUnitId equals fu.Id into gfu
            from fu in gfu.DefaultIfEmpty()
            join tu in _db.HrmBaseOrgUnits.AsNoTracking() on h.ToUnitId equals tu.Id into gtu
            from tu in gtu.DefaultIfEmpty()
            select new
            {
                h.Id, h.ActionDate, h.ActionKind, h.FromStatus, h.ToStatus, h.Note, h.ActorName,
                fromUnit = fu == null ? null : fu.Name,
                toUnit = tu == null ? null : tu.Name
            }).ToListAsync(ct);

        return Ok(new
        {
            person,
            employment,
            contact = await _db.HrmEmpContacts.AsNoTracking().OrderByDescending(x => x.Id)
                .FirstOrDefaultAsync(x => x.PersonId == id, ct),
            educations = await _db.HrmEmpEducations.AsNoTracking().OrderByDescending(x => x.EndYear)
                .Where(x => x.PersonId == id).ToListAsync(ct),
            experiences = await _db.HrmEmpExperiences.AsNoTracking().OrderByDescending(x => x.Id)
                .Where(x => x.PersonId == id).ToListAsync(ct),
            banks = await _db.HrmEmpBanks.AsNoTracking().Where(x => x.PersonId == id).ToListAsync(ct),
            insurances = await _db.HrmEmpInsurances.AsNoTracking().Where(x => x.PersonId == id).ToListAsync(ct),
            documents = await _db.HrmEmpDocuments.AsNoTracking().OrderBy(x => x.DocType)
                .Where(x => x.PersonId == id).ToListAsync(ct),
            families = await _db.HrmEmpFamilies.AsNoTracking().Where(x => x.PersonId == id).ToListAsync(ct),
            history
        });
    }

    // ------------------------------------------------------------------ ثبت
    public sealed record CreateInput(string FirstName, string LastName, string NationalId,
        string? FatherName, string? BirthDate, string? BirthPlace, byte Gender, byte MaritalStatus,
        string? EducationLevel, string? Mobile, string? City, int CompanyId, int? BranchId,
        int? OrgUnitId, int? PositionId, int? GradeId, string? EmploymentType, string? ContractType,
        string? HireDate, decimal? BaseSalary);

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(input.FirstName) || string.IsNullOrWhiteSpace(input.LastName))
            return BadRequest("نام و نام خانوادگی الزامی است.");
        if (string.IsNullOrWhiteSpace(input.NationalId) || input.NationalId.Length != 10)
            return BadRequest("کد ملی باید ۱۰ رقم باشد.");
        if (await _db.HrmEmpPersons.AnyAsync(x => x.NationalId == input.NationalId, ct))
            return Conflict("پرسنلی با این کد ملی ثبت شده است.");

        var next = await _db.HrmEmpPersons.CountAsync(ct) + 1001;
        var person = new HrmEmpPerson
        {
            PersonnelCode = $"HR-{next}", FirstName = input.FirstName.Trim(), LastName = input.LastName.Trim(),
            NationalId = input.NationalId.Trim(), FatherName = input.FatherName, BirthDate = input.BirthDate,
            BirthPlace = input.BirthPlace, Gender = input.Gender, MaritalStatus = input.MaritalStatus,
            EducationLevel = input.EducationLevel, Email = null, IsActive = true, CreatedAt = DateTime.UtcNow
        };
        _db.HrmEmpPersons.Add(person);
        await _db.SaveChangesAsync(ct);

        _db.HrmEmpContacts.Add(new HrmEmpContact { PersonId = person.Id, Mobile = input.Mobile, City = input.City });
        var employment = new HrmEmpEmployment
        {
            PersonId = person.Id, CompanyId = input.CompanyId, BranchId = input.BranchId,
            OrgUnitId = input.OrgUnitId, PositionId = input.PositionId, GradeId = input.GradeId,
            EmploymentType = input.EmploymentType, ContractType = input.ContractType,
            HireDate = input.HireDate, Status = "آزمایشی", BaseSalary = input.BaseSalary, TenureMonths = 0
        };
        _db.HrmEmpEmployments.Add(employment);
        _db.HrmEmpStatusLogs.Add(new HrmEmpStatusLog
        {
            PersonId = person.Id, ActionDate = input.HireDate ?? "", ActionKind = "استخدام",
            ToStatus = "آزمایشی", ToUnitId = input.OrgUnitId, ToPositionId = input.PositionId,
            Note = "ثبت از فرم پرسنل", ActorName = User?.Identity?.Name ?? "سیستم"
        });
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { person.Id, person.PersonnelCode });
    }

    // ------------------------------------------------------------------ ویرایش
    public sealed record UpdateInput(string FirstName, string LastName, string? FatherName,
        string? BirthDate, string? BirthPlace, byte Gender, byte MaritalStatus, string? EducationLevel,
        string? Mobile, string? City, string? Address, int? OrgUnitId, int? PositionId, int? GradeId,
        string? EmploymentType, string? ContractType, string? WorkLocation, string? ShiftType,
        decimal? BaseSalary);

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var person = await _db.HrmEmpPersons.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (person == null) return NotFound();

        person.FirstName = input.FirstName?.Trim() ?? person.FirstName;
        person.LastName = input.LastName?.Trim() ?? person.LastName;
        person.FatherName = input.FatherName ?? person.FatherName;
        person.BirthDate = input.BirthDate ?? person.BirthDate;
        person.BirthPlace = input.BirthPlace ?? person.BirthPlace;
        person.Gender = input.Gender == 0 ? person.Gender : input.Gender;
        person.MaritalStatus = input.MaritalStatus == 0 ? person.MaritalStatus : input.MaritalStatus;
        person.EducationLevel = input.EducationLevel ?? person.EducationLevel;

        var contact = await _db.HrmEmpContacts.OrderByDescending(x => x.Id).FirstOrDefaultAsync(x => x.PersonId == id, ct);
        if (contact == null)
        {
            contact = new HrmEmpContact { PersonId = id };
            _db.HrmEmpContacts.Add(contact);
        }
        contact.Mobile = input.Mobile ?? contact.Mobile;
        contact.City = input.City ?? contact.City;
        contact.Address = input.Address ?? contact.Address;

        var employment = await _db.HrmEmpEmployments.OrderByDescending(x => x.Id).FirstOrDefaultAsync(x => x.PersonId == id, ct);
        if (employment != null)
        {
            employment.OrgUnitId = input.OrgUnitId ?? employment.OrgUnitId;
            employment.PositionId = input.PositionId ?? employment.PositionId;
            employment.GradeId = input.GradeId ?? employment.GradeId;
            employment.EmploymentType = input.EmploymentType ?? employment.EmploymentType;
            employment.ContractType = input.ContractType ?? employment.ContractType;
            employment.WorkLocation = input.WorkLocation ?? employment.WorkLocation;
            employment.ShiftType = input.ShiftType ?? employment.ShiftType;
            employment.BaseSalary = input.BaseSalary ?? employment.BaseSalary;
        }

        await _db.SaveChangesAsync(ct);
        return Ok(new { person.Id, person.FirstName, person.LastName });
    }

    // ------------------------------------------------------------------ تغییر وضعیت
    public sealed record StatusInput(string Status, string? ActionDate, int? ToUnitId, int? ToPositionId, string? Note);

    [HttpPost("{id:int}/status")]
    public async Task<IActionResult> ChangeStatus(int id, [FromBody] StatusInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (string.IsNullOrWhiteSpace(input.Status)) return BadRequest("وضعیت جدید الزامی است.");
        var employment = await _db.HrmEmpEmployments.OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(x => x.PersonId == id, ct);
        if (employment == null) return NotFound("دورهٔ اشتغالی برای این پرسنل ثبت نشده است.");

        var from = employment.Status;
        employment.Status = input.Status.Trim();
        if (employment.Status == "پایان همکاری") employment.EndDate = input.ActionDate;
        if (input.ToUnitId is > 0) employment.OrgUnitId = input.ToUnitId;
        if (input.ToPositionId is > 0) employment.PositionId = input.ToPositionId;

        _db.HrmEmpStatusLogs.Add(new HrmEmpStatusLog
        {
            PersonId = id, ActionDate = input.ActionDate ?? "", ActionKind = "تغییر وضعیت",
            FromStatus = from, ToStatus = employment.Status, FromUnitId = employment.OrgUnitId,
            ToUnitId = input.ToUnitId ?? employment.OrgUnitId,
            FromPositionId = employment.PositionId, ToPositionId = input.ToPositionId ?? employment.PositionId,
            Note = input.Note, ActorName = User?.Identity?.Name ?? "سیستم"
        });
        await _db.SaveChangesAsync(ct);
        return Ok(new { id, from, to = employment.Status });
    }


    // ==================================================================
    // ورود دادهٔ پرونده: تماس، تحصیلات، سابقه، بانک، بیمه، خانواده، مدارک
    // ==================================================================

    private Task<bool> PersonExistsAsync(int personId, CancellationToken ct)
        => _db.HrmEmpPersons.AnyAsync(x => x.Id == personId, ct);

    public sealed record ContactInput(string? Mobile, string? Phone, string? Email, string? Address,
        string? PostalCode, string? City, string? EmergencyName, string? EmergencyPhone, string? EmergencyRelation);

    [HttpPut("{id:int}/contact")]
    public async Task<IActionResult> SaveContact(int id, [FromBody] ContactInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        if (!await PersonExistsAsync(id, ct)) return NotFound(new { message = "پرسنل پیدا نشد." });

        var c = await _db.HrmEmpContacts.OrderByDescending(x => x.Id).FirstOrDefaultAsync(x => x.PersonId == id, ct);
        if (c == null) { c = new HrmEmpContact { PersonId = id }; _db.HrmEmpContacts.Add(c); }
        c.Mobile = Cl(input.Mobile, 20);
        c.Phone = Cl(input.Phone, 20);
        c.Email = Cl(input.Email, 120);
        c.Address = Cl(input.Address, 300);
        c.PostalCode = Cl(input.PostalCode, 12);
        c.City = Cl(input.City, 60);
        c.EmergencyName = Cl(input.EmergencyName, 80);
        c.EmergencyPhone = Cl(input.EmergencyPhone, 20);
        c.EmergencyRelation = Cl(input.EmergencyRelation, 40);
        await _db.SaveChangesAsync(ct);
        return Ok(new { c.Id });
    }

    public sealed record EducationInput(string? DegreeLevel, string? Field, string? Institution,
        int? StartYear, int? EndYear, decimal? Gpa, bool IsMain, string? CertificateNo);

    [HttpPost("{id:int}/educations")]
    public async Task<IActionResult> AddEducation(int id, [FromBody] EducationInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (!await PersonExistsAsync(id, ct)) return NotFound(new { message = "پرسنل پیدا نشد." });
        string degree, field;
        try { degree = Cl(Req(input.DegreeLevel, "مقطع"), 40)!; field = Cl(Req(input.Field, "رشته"), 120)!; }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        if (input.StartYear is > 0 && input.EndYear is > 0 && input.EndYear < input.StartYear)
            return BadRequest(new { message = "سال پایان نمی‌تواند پیش از سال شروع باشد." });

        var e = new HrmEmpEducation
        {
            PersonId = id, DegreeLevel = degree, Field = field, Institution = Cl(input.Institution, 160),
            StartYear = input.StartYear, EndYear = input.EndYear, Gpa = input.Gpa, IsMain = input.IsMain,
            CertificateNo = Cl(input.CertificateNo, 40)
        };
        _db.HrmEmpEducations.Add(e);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { e.Id });
    }

    [HttpPut("educations/{eid:int}")]
    public async Task<IActionResult> UpdateEducation(int eid, [FromBody] EducationInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var e = await _db.HrmEmpEducations.FirstOrDefaultAsync(x => x.Id == eid, ct);
        if (e == null) return NotFound();
        var degree = Cl(input.DegreeLevel, 40);
        var field = Cl(input.Field, 120);
        if (degree != null) e.DegreeLevel = degree;
        if (field != null) e.Field = field;
        e.Institution = Cl(input.Institution, 160);
        e.StartYear = input.StartYear;
        e.EndYear = input.EndYear;
        e.Gpa = input.Gpa;
        e.IsMain = input.IsMain;
        e.CertificateNo = Cl(input.CertificateNo, 40);
        await _db.SaveChangesAsync(ct);
        return Ok(new { e.Id });
    }

    [HttpDelete("educations/{eid:int}")]
    public async Task<IActionResult> DeleteEducation(int eid, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var e = await _db.HrmEmpEducations.FirstOrDefaultAsync(x => x.Id == eid, ct);
        if (e == null) return NotFound();
        _db.HrmEmpEducations.Remove(e);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = eid });
    }

    public sealed record ExperienceInput(string? CompanyName, string? JobTitle, string? FromDate, string? ToDate,
        int? Months, string? LeaveReason, decimal? LastSalary, bool IsVerified);

    [HttpPost("{id:int}/experiences")]
    public async Task<IActionResult> AddExperience(int id, [FromBody] ExperienceInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (!await PersonExistsAsync(id, ct)) return NotFound(new { message = "پرسنل پیدا نشد." });
        string company, job;
        try { company = Cl(Req(input.CompanyName, "نام شرکت"), 160)!; job = Cl(Req(input.JobTitle, "عنوان شغل"), 120)!; }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }

        var e = new HrmEmpExperience
        {
            PersonId = id, CompanyName = company, JobTitle = job,
            FromDate = Cl(input.FromDate, 10), ToDate = Cl(input.ToDate, 10),
            Months = input.Months, LeaveReason = Cl(input.LeaveReason, 120),
            LastSalary = input.LastSalary, IsVerified = input.IsVerified
        };
        _db.HrmEmpExperiences.Add(e);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { e.Id });
    }

    [HttpPut("experiences/{eid:int}")]
    public async Task<IActionResult> UpdateExperience(int eid, [FromBody] ExperienceInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var e = await _db.HrmEmpExperiences.FirstOrDefaultAsync(x => x.Id == eid, ct);
        if (e == null) return NotFound();
        var company = Cl(input.CompanyName, 160);
        var job = Cl(input.JobTitle, 120);
        if (company != null) e.CompanyName = company;
        if (job != null) e.JobTitle = job;
        e.FromDate = Cl(input.FromDate, 10);
        e.ToDate = Cl(input.ToDate, 10);
        e.Months = input.Months;
        e.LeaveReason = Cl(input.LeaveReason, 120);
        e.LastSalary = input.LastSalary;
        e.IsVerified = input.IsVerified;
        await _db.SaveChangesAsync(ct);
        return Ok(new { e.Id });
    }

    [HttpDelete("experiences/{eid:int}")]
    public async Task<IActionResult> DeleteExperience(int eid, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var e = await _db.HrmEmpExperiences.FirstOrDefaultAsync(x => x.Id == eid, ct);
        if (e == null) return NotFound();
        _db.HrmEmpExperiences.Remove(e);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = eid });
    }

    public sealed record BankInput(string? BankName, string? AccountNo, string? Sheba, string? BranchName,
        string? AccountType, bool IsPrimary);

    // شبا/IBAN ایران: «IR» + ۲۴ رقم = ۲۶ کاراکتر (MaxLength ستون هم ۲۶ است)
    private static bool ValidSheba(string? sheba)
        => string.IsNullOrWhiteSpace(sheba)
           || (sheba.Trim().Length == 26 && sheba.Trim().ToUpperInvariant().StartsWith("IR"));

    [HttpPost("{id:int}/banks")]
    public async Task<IActionResult> AddBank(int id, [FromBody] BankInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (!await PersonExistsAsync(id, ct)) return NotFound(new { message = "پرسنل پیدا نشد." });
        if (!ValidSheba(input.Sheba)) return BadRequest(new { message = "شمارهٔ شبا باید ۲۶ کاراکتر (IR + ۲۴ رقم) باشد." });
        string bank;
        try { bank = Cl(Req(input.BankName, "نام بانک"), 80)!; }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }

        if (input.IsPrimary)
        {
            var others = await _db.HrmEmpBanks.Where(x => x.PersonId == id && x.IsPrimary).ToListAsync(ct);
            foreach (var o in others) o.IsPrimary = false;
        }
        var e = new HrmEmpBank
        {
            PersonId = id, BankName = bank, AccountNo = Cl(input.AccountNo, 30),
            Sheba = Cl(input.Sheba, 26)?.ToUpperInvariant(), BranchName = Cl(input.BranchName, 80),
            AccountType = Cl(input.AccountType, 30), IsPrimary = input.IsPrimary
        };
        _db.HrmEmpBanks.Add(e);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { e.Id });
    }

    [HttpPut("banks/{eid:int}")]
    public async Task<IActionResult> UpdateBank(int eid, [FromBody] BankInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var e = await _db.HrmEmpBanks.FirstOrDefaultAsync(x => x.Id == eid, ct);
        if (e == null) return NotFound();
        if (!ValidSheba(input.Sheba)) return BadRequest(new { message = "شمارهٔ شبا باید ۲۶ کاراکتر (IR + ۲۴ رقم) باشد." });
        var bank = Cl(input.BankName, 80);
        if (bank != null) e.BankName = bank;
        e.AccountNo = Cl(input.AccountNo, 30);
        e.Sheba = Cl(input.Sheba, 26)?.ToUpperInvariant();
        e.BranchName = Cl(input.BranchName, 80);
        e.AccountType = Cl(input.AccountType, 30);
        if (input.IsPrimary)
        {
            var others = await _db.HrmEmpBanks.Where(x => x.PersonId == e.PersonId && x.Id != eid && x.IsPrimary).ToListAsync(ct);
            foreach (var o in others) o.IsPrimary = false;
        }
        e.IsPrimary = input.IsPrimary;
        await _db.SaveChangesAsync(ct);
        return Ok(new { e.Id });
    }

    [HttpDelete("banks/{eid:int}")]
    public async Task<IActionResult> DeleteBank(int eid, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var e = await _db.HrmEmpBanks.FirstOrDefaultAsync(x => x.Id == eid, ct);
        if (e == null) return NotFound();
        _db.HrmEmpBanks.Remove(e);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = eid });
    }

    public sealed record InsuranceInput(string? InsuranceType, string? InsuranceNo, string? StartDate,
        int? RecordMonths, bool IsExempt, string? ExemptReason, decimal? CoverageRate);

    [HttpPost("{id:int}/insurances")]
    public async Task<IActionResult> AddInsurance(int id, [FromBody] InsuranceInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (!await PersonExistsAsync(id, ct)) return NotFound(new { message = "پرسنل پیدا نشد." });
        if (input.CoverageRate is < 0 or > 100) return BadRequest(new { message = "درصد پوشش باید بین ۰ تا ۱۰۰ باشد." });
        if (input.IsExempt && string.IsNullOrWhiteSpace(input.ExemptReason))
            return BadRequest(new { message = "برای معافیت بیمه، دلیل معافیت الزامی است." });

        var e = new HrmEmpInsurance
        {
            PersonId = id, InsuranceType = Cl(input.InsuranceType, 40), InsuranceNo = Cl(input.InsuranceNo, 25),
            StartDate = Cl(input.StartDate, 10), RecordMonths = input.RecordMonths,
            IsExempt = input.IsExempt, ExemptReason = Cl(input.ExemptReason, 120), CoverageRate = input.CoverageRate
        };
        _db.HrmEmpInsurances.Add(e);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { e.Id });
    }

    [HttpPut("insurances/{eid:int}")]
    public async Task<IActionResult> UpdateInsurance(int eid, [FromBody] InsuranceInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var e = await _db.HrmEmpInsurances.FirstOrDefaultAsync(x => x.Id == eid, ct);
        if (e == null) return NotFound();
        if (input.CoverageRate is < 0 or > 100) return BadRequest(new { message = "درصد پوشش باید بین ۰ تا ۱۰۰ باشد." });
        if (input.IsExempt && string.IsNullOrWhiteSpace(input.ExemptReason))
            return BadRequest(new { message = "برای معافیت بیمه، دلیل معافیت الزامی است." });
        e.InsuranceType = Cl(input.InsuranceType, 40);
        e.InsuranceNo = Cl(input.InsuranceNo, 25);
        e.StartDate = Cl(input.StartDate, 10);
        e.RecordMonths = input.RecordMonths;
        e.IsExempt = input.IsExempt;
        e.ExemptReason = Cl(input.ExemptReason, 120);
        e.CoverageRate = input.CoverageRate;
        await _db.SaveChangesAsync(ct);
        return Ok(new { e.Id });
    }

    [HttpDelete("insurances/{eid:int}")]
    public async Task<IActionResult> DeleteInsurance(int eid, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var e = await _db.HrmEmpInsurances.FirstOrDefaultAsync(x => x.Id == eid, ct);
        if (e == null) return NotFound();
        _db.HrmEmpInsurances.Remove(e);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = eid });
    }

    public sealed record FamilyInput(string? FullName, string? Relation, string? BirthDate, string? NationalId,
        bool IsDependent, bool IsInsuranceCovered, string? Note);

    [HttpPost("{id:int}/families")]
    public async Task<IActionResult> AddFamily(int id, [FromBody] FamilyInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (!await PersonExistsAsync(id, ct)) return NotFound(new { message = "پرسنل پیدا نشد." });
        string name, relation;
        try { name = Cl(Req(input.FullName, "نام عضو خانواده"), 120)!; relation = Cl(Req(input.Relation, "نسبت"), 40)!; }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        if (!string.IsNullOrWhiteSpace(input.NationalId) && input.NationalId.Trim().Length != 10)
            return BadRequest(new { message = "کد ملی عضو خانواده باید ۱۰ رقم باشد." });

        var e = new HrmEmpFamily
        {
            PersonId = id, FullName = name, Relation = relation, BirthDate = Cl(input.BirthDate, 10),
            NationalId = Cl(input.NationalId, 10), IsDependent = input.IsDependent,
            IsInsuranceCovered = input.IsInsuranceCovered, Note = Cl(input.Note, 200)
        };
        _db.HrmEmpFamilies.Add(e);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { e.Id });
    }

    [HttpPut("families/{eid:int}")]
    public async Task<IActionResult> UpdateFamily(int eid, [FromBody] FamilyInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var e = await _db.HrmEmpFamilies.FirstOrDefaultAsync(x => x.Id == eid, ct);
        if (e == null) return NotFound();
        var name = Cl(input.FullName, 120);
        var relation = Cl(input.Relation, 40);
        if (name != null) e.FullName = name;
        if (relation != null) e.Relation = relation;
        e.BirthDate = Cl(input.BirthDate, 10);
        e.NationalId = Cl(input.NationalId, 10);
        e.IsDependent = input.IsDependent;
        e.IsInsuranceCovered = input.IsInsuranceCovered;
        e.Note = Cl(input.Note, 200);
        await _db.SaveChangesAsync(ct);
        return Ok(new { e.Id });
    }

    [HttpDelete("families/{eid:int}")]
    public async Task<IActionResult> DeleteFamily(int eid, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var e = await _db.HrmEmpFamilies.FirstOrDefaultAsync(x => x.Id == eid, ct);
        if (e == null) return NotFound();
        _db.HrmEmpFamilies.Remove(e);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = eid });
    }

    public sealed record DocumentInput(string? DocType, string? Title, string? DocNo, string? IssueDate,
        string? ExpireDate, string? FilePath, bool IsVerified);

    [HttpPost("{id:int}/documents")]
    public async Task<IActionResult> AddDocument(int id, [FromBody] DocumentInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (!await PersonExistsAsync(id, ct)) return NotFound(new { message = "پرسنل پیدا نشد." });
        string docType, title;
        try { docType = Cl(Req(input.DocType, "نوع مدرک"), 60)!; title = Cl(Req(input.Title, "عنوان مدرک"), 160)!; }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }

        var e = new HrmEmpDocument
        {
            PersonId = id, DocType = docType, Title = title, DocNo = Cl(input.DocNo, 40),
            IssueDate = Cl(input.IssueDate, 10), ExpireDate = Cl(input.ExpireDate, 10),
            FilePath = Cl(input.FilePath, 300), IsVerified = input.IsVerified,
            VerifiedBy = input.IsVerified ? User?.Identity?.Name : null
        };
        _db.HrmEmpDocuments.Add(e);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { e.Id });
    }

    [HttpPut("documents/{eid:int}")]
    public async Task<IActionResult> UpdateDocument(int eid, [FromBody] DocumentInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Update") is { } deny) return deny;
        var e = await _db.HrmEmpDocuments.FirstOrDefaultAsync(x => x.Id == eid, ct);
        if (e == null) return NotFound();
        var docType = Cl(input.DocType, 60);
        var title = Cl(input.Title, 160);
        if (docType != null) e.DocType = docType;
        if (title != null) e.Title = title;
        e.DocNo = Cl(input.DocNo, 40);
        e.IssueDate = Cl(input.IssueDate, 10);
        e.ExpireDate = Cl(input.ExpireDate, 10);
        e.FilePath = Cl(input.FilePath, 300);
        if (input.IsVerified && !e.IsVerified) e.VerifiedBy = User?.Identity?.Name;
        if (!input.IsVerified) e.VerifiedBy = null;
        e.IsVerified = input.IsVerified;
        await _db.SaveChangesAsync(ct);
        return Ok(new { e.Id });
    }

    [HttpDelete("documents/{eid:int}")]
    public async Task<IActionResult> DeleteDocument(int eid, CancellationToken ct)
    {
        if (await DenyWriteAsync("Delete") is { } deny) return deny;
        var e = await _db.HrmEmpDocuments.FirstOrDefaultAsync(x => x.Id == eid, ct);
        if (e == null) return NotFound();
        _db.HrmEmpDocuments.Remove(e);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = eid });
    }

    // ------------------------------------------------------------------ فهرست‌های کمکی فرم
    [HttpGet("form-data")]
    public async Task<IActionResult> FormData(CancellationToken ct) => Ok(new
    {
        units = await _db.HrmBaseOrgUnits.AsNoTracking().Where(x => x.IsActive)
            .OrderBy(x => x.LevelNo).ThenBy(x => x.Code)
            .Select(x => new { x.Id, x.Code, x.Name, x.LevelNo }).ToListAsync(ct),
        positions = await _db.HrmBasePositions.AsNoTracking().Where(x => x.IsActive)
            .OrderBy(x => x.Code).Select(x => new { x.Id, x.Code, x.Title, x.OrgUnitId }).ToListAsync(ct),
        grades = await _db.HrmBaseGrades.AsNoTracking().OrderBy(x => x.Code)
            .Select(x => new { x.Id, x.Code, x.Title }).ToListAsync(ct),
        companies = await _db.HrmBaseCompanies.AsNoTracking().Where(x => x.IsActive)
            .Select(x => new { x.Id, x.Name }).ToListAsync(ct),
        branches = await _db.HrmBaseBranches.AsNoTracking().Where(x => x.IsActive)
            .Select(x => new { x.Id, x.Name, x.CompanyId }).ToListAsync(ct),
        statuses = new[] { "آزمایشی", "فعال", "مرخصی بدون حقوق", "تعلیق", "پایان همکاری" },
        employmentTypes = new[] { "رسمی", "پیمانی", "قراردادی", "ساعتی", "کارآموز" },
        contractTypes = new[] { "تمام‌وقت", "پاره‌وقت", "پروژه‌ای" }
    });
}
