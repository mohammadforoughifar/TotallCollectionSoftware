using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// فاز ۲ منابع انسانی — پرسنل و پرونده (جدول‌های Hrm_EMP_*).
/// فهرست با جست‌وجو/فیلتر/صفحه‌بندی، پروندهٔ کامل یک نفر، ثبت و ویرایش، تغییر وضعیت.
/// </summary>
[ApiController]
[Route("api/hrm/[controller]")]
public class HrPersonnelController : HrmControllerBase
{
    public HrPersonnelController(HrmDbContext db, AppDbContext rbacDb) : base(db, rbacDb) { }

    /// <summary>دسترسی نوشتن: یا از ماژول «منابع انسانی اصلی (HrMain)» یا «کارگزینی (HrCore)»</summary>
    private Task<IActionResult?> DenyWriteAsync(string action) => DenyHrmWriteAsync("Personnel", action);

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

        // Latest employment is the current branch; missing-branch records are central-only.
        if (!User.IsInRole("Admin"))
            q = q.Where(x => x.e != null && x.e.BranchId != null && AllowedBranchIds.Contains(x.e.BranchId.Value));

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
            // فایل اسکن در پاسخ پرونده ارسال نمی‌شود (می‌تواند مگابایتی باشد)؛
            // فقط پرچم «فایل دارد» تا رابط کاربری آیکون نمایش/دانلود را نشان دهد.
            documents = await _db.HrmEmpDocuments.AsNoTracking().Where(x => x.PersonId == id)
                .OrderBy(x => x.DocType)
                .Select(x => new
                {
                    x.Id, x.PersonId, x.DocType, x.Title, x.DocNo, x.IssueDate, x.ExpireDate,
                    x.FilePath, x.MimeType, x.FileSizeKb, x.IsVerified, x.VerifiedBy,
                    hasFile = x.FileDataUrl != null && x.FileDataUrl != ""
                }).ToListAsync(ct),
            families = await _db.HrmEmpFamilies.AsNoTracking().Where(x => x.PersonId == id).ToListAsync(ct),
            history
        });
    }

    /// <summary>تصویر کوچک پرسنل برای رابط کاربری؛ از همان عکس پرونده ساخته می‌شود.</summary>
    [HttpGet("{id:int}/avatar")]
    public async Task<IActionResult> Avatar(int id, CancellationToken ct)
    {
        var person = await _db.HrmEmpPersons.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.PhotoDataUrl }).FirstOrDefaultAsync(ct);
        if (person == null) return NotFound();
        Response.Headers.CacheControl = "no-store";
        var value = person.PhotoDataUrl;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2_200_000 ||
            !value.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            return Ok(new { photoDataUrl = (string?)null });
        try
        {
            var comma = value.IndexOf(',');
            if (comma < 0 || !value[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                return Ok(new { photoDataUrl = (string?)null });
            var bytes = Convert.FromBase64String(value[(comma + 1)..]);
            var info = Image.Identify(bytes);
            if (info == null || (long)info.Width * info.Height > 24_000_000)
                return Ok(new { photoDataUrl = (string?)null });
            using var image = Image.Load(bytes);
            image.Mutate(x => x.AutoOrient().Resize(new ResizeOptions { Size = new Size(96, 96), Mode = ResizeMode.Max }));
            using var stream = new MemoryStream();
            await image.SaveAsPngAsync(stream, ct);
            return Ok(new { photoDataUrl = "data:image/png;base64," + Convert.ToBase64String(stream.ToArray()) });
        }
        catch (Exception ex) when (ex is FormatException or SixLabors.ImageSharp.UnknownImageFormatException or SixLabors.ImageSharp.InvalidImageContentException or NotSupportedException)
        {
            return Ok(new { photoDataUrl = (string?)null });
        }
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
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync<IActionResult>(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            if (string.IsNullOrWhiteSpace(input.FirstName) || string.IsNullOrWhiteSpace(input.LastName))
                return BadRequest("نام و نام خانوادگی الزامی است.");
            if (string.IsNullOrWhiteSpace(input.NationalId) || input.NationalId.Length != 10)
                return BadRequest("کد ملی باید ۱۰ رقم باشد.");
            if (input.BranchId is not > 0 ||
                !await _db.HrmBaseBranches.AsNoTracking().AnyAsync(
                    x => x.Id == input.BranchId && x.CompanyId == input.CompanyId && x.IsActive, ct) ||
                !await _db.HrmBaseCompanies.AsNoTracking().AnyAsync(x => x.Id == input.CompanyId && x.IsActive, ct))
                return BadRequest("شرکت و شعبهٔ فعال مربوط به آن الزامی است.");
            if (await _db.HrmEmpPersons.AnyAsync(x => x.NationalId == input.NationalId, ct))
                return Conflict("پرسنلی با این کد ملی ثبت شده است.");

            // Person, employment and supporting rows must succeed or roll back together.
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
        await tx.CommitAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { person.Id, person.PersonnelCode });
        });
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
        var newStatus = input.Status.Trim();

        // نوع اقدام را از ماهیت تغییر تشخیص می‌دهیم تا تاریخچه معنادار باشد
        var kind =
            HrPersonnelStatusService.IsClosedStatus(newStatus) ? "پایان همکاری"
            : input.ToUnitId is > 0 && input.ToUnitId != employment.OrgUnitId ? "انتقال واحد"
            : input.ToPositionId is > 0 && input.ToPositionId != employment.PositionId ? "تغییر پست"
            : "تغییر وضعیت";

        // تمام منطق در یک سرویس واحد است: اعمال تغییر + تاریخچهٔ درست + هم‌زمان‌سازی IsActive
        await HrPersonnelStatusService.ApplyAsync(_db, id, new HrPersonnelStatusService.ChangeRequest(
            PersonId: id,
            ActionKind: kind,
            FromStatus: from,
            ToStatus: newStatus,
            FromUnitId: employment.OrgUnitId,
            ToUnitId: input.ToUnitId is > 0 ? input.ToUnitId : null,
            FromPositionId: employment.PositionId,
            ToPositionId: input.ToPositionId is > 0 ? input.ToPositionId : null,
            FromGradeId: employment.GradeId,
            ToGradeId: null,
            ActionDate: input.ActionDate ?? HrmPersianCalendar.Today(),
            Note: input.Note,
            ActorName: User?.Identity?.Name ?? "سیستم"), ct);

        var updated = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return Ok(new { id, from, to = newStatus, isActive = updated?.IsActive ?? true, actionKind = kind });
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
        string? ExpireDate, string? FilePath, bool IsVerified,
        string? FileDataUrl = null, string? MimeType = null, int? FileSizeKb = null);

    /// <summary>سقف حجم فایل مدرک (نویسهٔ Base64 ≈ ۳ مگابایت فایل خام).</summary>
    private const int MaxDocDataUrlChars = 4_500_000;

    [HttpPost("{id:int}/documents")]
    public async Task<IActionResult> AddDocument(int id, [FromBody] DocumentInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("Create") is { } deny) return deny;
        if (!await PersonExistsAsync(id, ct)) return NotFound(new { message = "پرسنل پیدا نشد." });
        string docType, title;
        try { docType = Cl(Req(input.DocType, "نوع مدرک"), 60)!; title = Cl(Req(input.Title, "عنوان مدرک"), 160)!; }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }

        if (!string.IsNullOrWhiteSpace(input.FileDataUrl) && input.FileDataUrl.Length > MaxDocDataUrlChars)
            return BadRequest(new { message = "حجم فایل مدرک باید کمتر از ۳ مگابایت باشد." });

        var e = new HrmEmpDocument
        {
            PersonId = id, DocType = docType, Title = title, DocNo = Cl(input.DocNo, 40),
            IssueDate = Cl(input.IssueDate, 10), ExpireDate = Cl(input.ExpireDate, 10),
            FilePath = Cl(input.FilePath, 300), IsVerified = input.IsVerified,
            VerifiedBy = input.IsVerified ? User?.Identity?.Name : null,
            FileDataUrl = string.IsNullOrWhiteSpace(input.FileDataUrl) ? null : input.FileDataUrl,
            MimeType = Cl(input.MimeType, 60),
            FileSizeKb = input.FileSizeKb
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

        // فایل: اگر ارسال شده باشد جایگزین می‌شود؛ رشتهٔ خالی = حذف فایل موجود
        if (input.FileDataUrl is not null)
        {
            if (input.FileDataUrl.Length > MaxDocDataUrlChars)
                return BadRequest(new { message = "حجم فایل مدرک باید کمتر از ۳ مگابایت باشد." });
            if (input.FileDataUrl == "")
            {
                e.FileDataUrl = null; e.MimeType = null; e.FileSizeKb = null;
            }
            else
            {
                e.FileDataUrl = input.FileDataUrl;
                e.MimeType = Cl(input.MimeType, 60);
                e.FileSizeKb = input.FileSizeKb;
            }
        }

        if (input.IsVerified && !e.IsVerified) e.VerifiedBy = User?.Identity?.Name;
        if (!input.IsVerified) e.VerifiedBy = null;
        e.IsVerified = input.IsVerified;
        await _db.SaveChangesAsync(ct);
        return Ok(new { e.Id });
    }

    /// <summary>دانلود فایل اسکن مدرک — با download=true فایل خام برمی‌گردد، وگرنه JSON با DataUrl.</summary>
    [HttpGet("documents/{eid:int}/file")]
    public async Task<IActionResult> GetDocumentFile(int eid, [FromQuery] bool download, CancellationToken ct)
    {
        var d = await _db.HrmEmpDocuments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == eid, ct);
        if (d == null) return NotFound(new { message = "مدرک یافت نشد." });
        if (string.IsNullOrWhiteSpace(d.FileDataUrl))
            return NotFound(new { message = "برای این مدرک فایلی آپلود نشده است." });

        if (!download)
            return Ok(new { d.Id, d.Title, fileName = d.FilePath, d.MimeType, d.FileSizeKb, d.FileDataUrl });

        byte[] bytes;
        try
        {
            var idx = d.FileDataUrl.IndexOf("base64,", StringComparison.Ordinal);
            bytes = Convert.FromBase64String(idx >= 0 ? d.FileDataUrl[(idx + 7)..] : d.FileDataUrl);
        }
        catch { return StatusCode(500, new { message = "فایل ذخیره‌شدهٔ این مدرک معتبر نیست." }); }

        var name = string.IsNullOrWhiteSpace(d.FilePath) ? $"document-{d.Id}" : d.FilePath!;
        if (!Path.HasExtension(name))
            name += d.MimeType switch
            {
                "application/pdf" => ".pdf",
                "image/png" => ".png",
                "image/webp" => ".webp",
                "image/gif" => ".gif",
                _ => ".jpg"
            };
        return File(bytes, string.IsNullOrWhiteSpace(d.MimeType) ? "application/octet-stream" : d.MimeType!, name);
    }

    /// <summary>حذف فقط فایل اسکن (خود رکورد مدرک می‌ماند).</summary>
    [HttpDelete("documents/{eid:int}/file")]
    public async Task<IActionResult> DeleteDocumentFile(int eid, CancellationToken ct)
    {
        if (await DenyWriteAsync("DeleteDocumentFile") is { } deny) return deny;
        var d = await _db.HrmEmpDocuments.FirstOrDefaultAsync(x => x.Id == eid, ct);
        if (d == null) return NotFound(new { message = "مدرک یافت نشد." });
        d.FileDataUrl = null;
        d.MimeType = null;
        d.FileSizeKb = null;
        await _db.SaveChangesAsync(ct);
        return Ok(new { ok = true, id = eid });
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

    // ==================================================================
    //  ورود گروهی از اکسل — سه مرحله: نمونه → پیش‌نمایش → ثبت
    // ==================================================================

    /// <summary>فهرست ستون‌های استاندارد ورود گروهی (برای نمایش راهنما در UI).</summary>
    [HttpGet("import/columns")]
    public IActionResult ImportColumns()
        => Ok(HrPersonnelImportService.Columns.Select(c => new
        {
            c.Key, c.Title, c.Required, c.Description, c.Example,
            aliases = c.Aliases
        }));

    /// <summary>دریافت فایل نمونهٔ اکسل با برگه‍های داده، راهنما و مقادیر مجاز.</summary>
    [HttpGet("import/sample")]
    public async Task<IActionResult> ImportSample(CancellationToken ct)
    {
        var units = await _db.HrmBaseOrgUnits.AsNoTracking().Where(u => u.IsActive)
            .OrderBy(u => u.Name).Select(u => u.Name).ToListAsync(ct);
        var positions = await _db.HrmBasePositions.AsNoTracking().Where(p => p.IsActive)
            .OrderBy(p => p.Title).Select(p => p.Title).ToListAsync(ct);

        var bytes = HrPersonnelImportService.BuildSampleWorkbook(units, positions);
        return File(bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "نمونه-ورود-گروهی-پرسنل.xlsx");
    }

    /// <summary>فایل ارسالی به‌صورت base64 (بدون پیشوند data:).</summary>
    public sealed record ImportPreviewInput(string FileName, string FileDataBase64);

    /// <summary>
    /// مرحلهٔ ۱ — پیش‌نمایش: فایل خوانده می‌شود، ستون‌ها خودکار تشخیص داده می‌شوند،
    /// هر ردیف اعتبارسنجی می‌شود، و نتیجه برگردانده می‌شود. <b>هیچ چیز ذخیره نمی‌شود.</b>
    /// </summary>
    [HttpPost("import/preview")]
    public async Task<IActionResult> ImportPreview([FromBody] ImportPreviewInput input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.FileDataBase64))
            return BadRequest(new { message = "فایلی ارسال نشده است." });

        var b64 = input.FileDataBase64.Contains(',')
            ? input.FileDataBase64[(input.FileDataBase64.IndexOf(',') + 1)..]
            : input.FileDataBase64;

        byte[] bytes;
        try { bytes = Convert.FromBase64String(b64); }
        catch { return BadRequest(new { message = "محتوای فایل معتبر نیست." }); }

        if (bytes.Length > 12_000_000)
            return BadRequest(new { message = "حجم فایل بیش از ۱۲ مگابایت است." });
        if (bytes.Length == 0)
            return BadRequest(new { message = "فایل خالی است." });

        var result = await HrPersonnelImportService.PreviewAsync(_db, bytes, input.FileName, ct);
        if (!result.Ok) return BadRequest(new { message = result.Message });
        return Ok(result);
    }

    /// <summary>ردیف‌های تأییدشده برای ثبت.</summary>
    public sealed record ImportCommitInput(List<HrPersonnelImportService.PreviewRow> Rows, bool OnlyValid = true,
        int CompanyId = 0, int BranchId = 0);

    /// <summary>
    /// مرحلهٔ ۲ — ثبت واقعی. ردیف‌های معتبر نوشته می‌شوند؛ ردیف‌های نامعتبر رد می‌شوند.
    /// </summary>
    [HttpPost("import/commit")]
    public async Task<IActionResult> ImportCommit([FromBody] ImportCommitInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("ورود گروهی پرسنل از اکسل") is { } deny) return deny;
        if (input.Rows == null || input.Rows.Count == 0)
            return BadRequest(new { message = "هیچ ردیفی برای ثبت ارسال نشده است." });

        var rows = input.OnlyValid ? input.Rows.Where(r => r.IsValid).ToList() : input.Rows;
        if (rows.Count == 0)
            return BadRequest(new { message = "همهٔ ردیف‌ها نامعتبر بودند؛ چیزی ثبت نشد." });

        if (input.CompanyId <= 0 || input.BranchId <= 0)
            return BadRequest(new { message = "شرکت و شعبهٔ فعال مربوط به آن الزامی است." });
        var actor = User?.Identity?.Name ?? "سیستم";
        try
        {
            var result = await HrPersonnelImportService.CommitAsync(_db, rows, actor, input.CompanyId, input.BranchId, ct);
            return Ok(result);
        }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
    }


    // ==================================================================
    //  تاریخچهٔ جابه‌جایی سازمانی و وضعیت
    // ==================================================================

    /// <summary>
    /// تاریخچهٔ کامل تغییرات یک پرسنل: استخدام، تغییر وضعیت، انتقال واحد،
    /// تغییر پست، ارتقاء و پایان همکاری — با نام واحد/پست «قبل» و «بعد».
    /// </summary>
    [HttpGet("{id:int}/history")]
    public async Task<IActionResult> History(int id, CancellationToken ct)
    {
        var person = await _db.HrmEmpPersons.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (person == null) return NotFound(new { message = "پرسنل یافت نشد." });

        var logs = await _db.HrmEmpStatusLogs.AsNoTracking()
            .Where(l => l.PersonId == id)
            .OrderByDescending(l => l.ActionDate).ThenByDescending(l => l.Id)
            .ToListAsync(ct);

        var units = await HrPersonnelStatusService.UnitNamesAsync(_db, ct);
        var positions = await HrPersonnelStatusService.PositionNamesAsync(_db, ct);

        string? U(int? unitId) => unitId is > 0 && units.TryGetValue(unitId.Value, out var n) ? n : null;
        string? P(int? posId) => posId is > 0 && positions.TryGetValue(posId.Value, out var t) ? t : null;

        return Ok(new
        {
            personId = id,
            personName = person.FullName,
            personnelCode = person.PersonnelCode,
            isActive = person.IsActive,
            count = logs.Count,
            rows = logs.Select(l => new
            {
                l.Id,
                l.ActionDate,
                l.ActionKind,
                l.FromStatus,
                l.ToStatus,
                fromUnitId = l.FromUnitId,
                toUnitId = l.ToUnitId,
                fromUnitName = U(l.FromUnitId),
                toUnitName = U(l.ToUnitId),
                fromPositionId = l.FromPositionId,
                toPositionId = l.ToPositionId,
                fromPositionTitle = P(l.FromPositionId),
                toPositionTitle = P(l.ToPositionId),
                l.Note,
                l.ActorName,
                isTransfer = l.FromUnitId != l.ToUnitId && l.ToUnitId != null,
                isPositionChange = l.FromPositionId != l.ToPositionId && l.ToPositionId != null,
                isStatusChange = l.FromStatus != null && l.FromStatus != l.ToStatus
            })
        });
    }

    /// <summary>
    /// جابه‌جایی سازمانی یک نفر یا گروهی از پرسنل — با ثبت تاریخچه.
    /// برخلاف <c>{id}/status</c> که وضعیت را عوض می‌کند، این یکی مخصوص انتقال است.
    /// </summary>
    public sealed record TransferInput(
        List<int> PersonIds,
        int? ToUnitId,
        int? ToPositionId,
        int? ToGradeId,
        decimal? NewBaseSalary,
        string? EffectiveDate,
        string? Note);

    [HttpPost("transfer")]
    public async Task<IActionResult> Transfer([FromBody] TransferInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("جابه‌جایی سازمانی پرسنل") is { } deny) return deny;
        if (input.PersonIds == null || input.PersonIds.Count == 0)
            return BadRequest(new { message = "هیچ پرسنلی انتخاب نشده است." });
        if (input.ToUnitId is null && input.ToPositionId is null
            && input.ToGradeId is null && input.NewBaseSalary is null)
            return BadRequest(new { message = "حداقل یکی از مقصدها (واحد/پست/رتبه/حقوق) باید مشخص شود." });

        if (input.ToUnitId is <= 0 || input.ToPositionId is <= 0 || input.ToGradeId is <= 0 || input.NewBaseSalary is < 0)
            return BadRequest(new { message = "مقصد یا مبلغ حقوق معتبر نیست." });
        if (input.ToUnitId is int unitId && !await _db.HrmBaseOrgUnits.AnyAsync(x => x.Id == unitId && x.IsActive, ct))
            return BadRequest(new { message = "واحد سازمانی انتخاب‌شده وجود ندارد یا غیرفعال است." });
        if (input.ToGradeId is int gradeId && !await _db.HrmBaseGrades.AnyAsync(x => x.Id == gradeId, ct))
            return BadRequest(new { message = "رتبهٔ انتخاب‌شده وجود ندارد." });
        if (input.ToPositionId is int positionId)
        {
            var position = await _db.HrmBasePositions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == positionId && x.IsActive, ct);
            if (position == null)
                return BadRequest(new { message = "پست سازمانی انتخاب‌شده وجود ندارد یا غیرفعال است." });
            if (input.ToUnitId is int targetUnit && position.OrgUnitId is int positionUnit && targetUnit != positionUnit)
                return BadRequest(new { message = "پست انتخاب‌شده متعلق به واحد مقصد نیست." });
        }

        var date = HrmPersianCalendar.Today();
        if (!string.IsNullOrWhiteSpace(input.EffectiveDate))
        {
            var normalized = HrmPersianCalendar.NormalizeDigits(input.EffectiveDate.Trim());
            var parsed = HrmPersianCalendar.Parse(normalized);
            if (parsed == null || HrmPersianCalendar.Format(parsed.Value) != normalized)
                return BadRequest(new { message = "تاریخ اجرا باید یک تاریخ شمسی معتبر با قالب yyyy/MM/dd باشد." });
            date = normalized;
            if (string.CompareOrdinal(date, HrmPersianCalendar.Today()) > 0)
                return BadRequest(new { message = "جابه‌جایی بلافاصله اعمال می‌شود؛ تاریخ آینده قابل ثبت نیست." });
        }
        var actor = User?.Identity?.Name ?? "سیستم";
        var done = 0;
        var errors = new List<string>();

        foreach (var personId in input.PersonIds.Distinct())
        {
            var exists = await _db.HrmEmpPersons.AnyAsync(x => x.Id == personId, ct);
            if (!exists) { errors.Add($"پرسنل {personId} یافت نشد"); continue; }
            var current = await _db.HrmEmpEmployments.AsNoTracking().OrderByDescending(x => x.Id)
                .FirstOrDefaultAsync(x => x.PersonId == personId, ct);
            if (current == null) { errors.Add($"دورهٔ اشتغال برای پرسنل {personId} یافت نشد"); continue; }
            if ((input.ToUnitId == null || input.ToUnitId == current.OrgUnitId) &&
                (input.ToPositionId == null || input.ToPositionId == current.PositionId) &&
                (input.ToGradeId == null || input.ToGradeId == current.GradeId) &&
                (input.NewBaseSalary == null || input.NewBaseSalary == current.BaseSalary))
            { errors.Add($"هیچ تغییری برای پرسنل {personId} مشخص نشده است"); continue; }

            var kind =
                input.ToUnitId is not null && input.ToUnitId != current.OrgUnitId ? "انتقال واحد"
                : input.ToPositionId is not null && input.ToPositionId != current.PositionId ? "تغییر پست"
                : input.ToGradeId is not null && input.ToGradeId != current.GradeId ? "ارتقاء"
                : "تغییر حقوق";

            await HrPersonnelStatusService.ApplyAsync(_db, personId,
                new HrPersonnelStatusService.ChangeRequest(
                    PersonId: personId,
                    ActionKind: kind,
                    FromStatus: null, ToStatus: null,
                    FromUnitId: null, ToUnitId: input.ToUnitId,
                    FromPositionId: null, ToPositionId: input.ToPositionId,
                    FromGradeId: null, ToGradeId: input.ToGradeId,
                    ActionDate: date,
                    Note: input.Note,
                    ActorName: actor,
                    SalaryAfter: input.NewBaseSalary), ct);
            done++;
        }

        return Ok(new { transferred = done, errors, date });
    }

    /// <summary>
    /// هم‌زمان‌سازی یک‌بارهٔ پرچم «فعال» با وضعیت واقعی اشتغال همهٔ پرسنل.
    /// برای اصلاح داده‌های قدیمی که پیش از رفع باگ ساخته شده‌اند.
    /// </summary>
    [HttpPost("resync-active")]
    public async Task<IActionResult> ResyncActive(CancellationToken ct)
    {
        if (await DenyWriteAsync("هم‌زمان‌سازی وضعیت فعال پرسنل") is { } deny) return deny;
        var changed = await HrPersonnelStatusService.ResyncAllAsync(_db, ct);
        return Ok(new
        {
            changed,
            message = changed == 0
                ? "همهٔ پرسنل از قبل درست بودند."
                : $"پرچم فعال بودن {changed} پرسنل اصلاح شد."
        });
    }


    // ==================================================================
    //  آمادگی بازنشستگی و وضعیت نظام وظیفه
    // ==================================================================

    /// <summary>
    /// تحلیل آمادگی بازنشستگی: سن، سابقهٔ مؤثر، واجد شرایط بودن و ماه‌های باقی‌مانده.
    /// مبنا: ۳۰ سال سابقه یا سن ۶۵ (مرد) / ۶۰ (زن) با حداقل ۱۰ سال سابقه.
    /// </summary>
    [HttpGet("retirement")]
    public async Task<IActionResult> Retirement([FromQuery] int? unitId, CancellationToken ct)
        => Ok(await HrRetirementService.BuildRetirementAsync(_db, unitId, ct));

    /// <summary>وضعیت نظام وظیفهٔ پرسنل مرد با تشخیص موارد نیازمند پیگیری.</summary>
    [HttpGet("military")]
    public async Task<IActionResult> Military([FromQuery] int? unitId, CancellationToken ct)
        => Ok(await HrRetirementService.BuildMilitaryAsync(_db, unitId, ct));

    /// <summary>ثبت کامل مشخصات نظام وظیفه (وضعیت + شمارهٔ کارت + تاریخ).</summary>
    public sealed record MilitaryInput(string? Status, string? CardNo, string? IssueDate, string? ExemptReason);

    [HttpPut("{id:int}/military")]
    public async Task<IActionResult> SaveMilitary(int id, [FromBody] MilitaryInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("ثبت وضعیت نظام وظیفه") is { } deny) return deny;
        var p = await _db.HrmEmpPersons.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p == null) return NotFound(new { message = "پرسنل یافت نشد." });

        var normalized = HrRetirementService.NormalizeMilitary(input.Status);
        if (normalized == "نامشخص" && !string.IsNullOrWhiteSpace(input.Status))
            return BadRequest(new { message = $"وضعیت «{input.Status}» شناخته نشد. یکی از: پایان خدمت، معافیت دائم، معافیت پزشکی، معافیت تحصیلی، مشمول" });

        // وضعیت استاندارد + جزئیات را در همان فیلد متنی می‌نویسیم
        var note = new List<string> { normalized };
        if (!string.IsNullOrWhiteSpace(input.CardNo)) note.Add($"کارت: {input.CardNo.Trim()}");
        if (!string.IsNullOrWhiteSpace(input.IssueDate)) note.Add($"تاریخ: {input.IssueDate.Trim()}");
        if (!string.IsNullOrWhiteSpace(input.ExemptReason)) note.Add($"علت: {input.ExemptReason.Trim()}");

        var combined = string.Join(" · ", note);
        p.MilitaryStatus = combined.Length > 30 ? combined[..30] : combined;

        await HrPersonnelStatusService.ApplyAsync(_db, id, new HrPersonnelStatusService.ChangeRequest(
            PersonId: id, ActionKind: "ثبت نظام وظیفه",
            FromStatus: null, ToStatus: null,
            FromUnitId: null, ToUnitId: null, FromPositionId: null, ToPositionId: null,
            FromGradeId: null, ToGradeId: null,
            ActionDate: HrmPersianCalendar.Today(),
            Note: combined, ActorName: User?.Identity?.Name ?? "سیستم"), ct);

        return Ok(new { id, status = normalized, stored = p.MilitaryStatus });
    }


    // ==================================================================
    //  جست‌وجوی پیشرفتهٔ پرونده — فیلتر ترکیبی + خروجی اکسل
    // ==================================================================

    /// <summary>اجرای جست‌وجوی پیشرفته با هر ترکیبی از ۱۸ شرط.</summary>
    [HttpGet("advanced-search")]
    public async Task<IActionResult> AdvancedSearch(
        [FromQuery] string? search,
        [FromQuery] int? unitId, [FromQuery] int? positionId, [FromQuery] int? gradeId,
        [FromQuery] string? status, [FromQuery] string? employmentType, [FromQuery] string? contractType,
        [FromQuery] int? gender, [FromQuery] int? maritalStatus, [FromQuery] string? educationLevel,
        [FromQuery] int? ageFrom, [FromQuery] int? ageTo,
        [FromQuery] decimal? salaryFrom, [FromQuery] decimal? salaryTo,
        [FromQuery] int? tenureFrom, [FromQuery] int? tenureTo,
        [FromQuery] string? hireFrom, [FromQuery] string? hireTo,
        [FromQuery] bool? activeOnly,
        [FromQuery] bool? missingPhoto, [FromQuery] bool? missingSheba,
        [FromQuery] bool? missingInsurance, [FromQuery] bool? incompleteDossier,
        [FromQuery] string? militaryStatus,
        [FromQuery] bool? hasExpiringDocs, [FromQuery] int? expiryDays,
        [FromQuery] string? sortBy = "code", [FromQuery] bool sortDesc = false,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
    {
        var criteria = new HrPersonnelSearchService.Criteria(
            Search: search, UnitId: unitId, PositionId: positionId, GradeId: gradeId,
            Status: status, EmploymentType: employmentType, ContractType: contractType,
            Gender: gender is > 0 ? (byte)gender : null,
            MaritalStatus: maritalStatus is > 0 ? (byte)maritalStatus : null,
            EducationLevel: educationLevel,
            AgeFrom: ageFrom, AgeTo: ageTo,
            SalaryFrom: salaryFrom, SalaryTo: salaryTo,
            TenureFromMonths: tenureFrom, TenureToMonths: tenureTo,
            HireDateFrom: hireFrom, HireDateTo: hireTo,
            ActiveOnly: activeOnly,
            MissingPhoto: missingPhoto, MissingSheba: missingSheba,
            MissingInsurance: missingInsurance, IncompleteDossier: incompleteDossier,
            MilitaryStatus: militaryStatus,
            HasExpiringDocuments: hasExpiringDocs, DocumentExpiryDays: expiryDays,
            SortBy: sortBy, SortDesc: sortDesc, Page: page, PageSize: pageSize);

        return Ok(await HrPersonnelSearchService.SearchAsync(_db, criteria, ct));
    }

    /// <summary>
    /// خروجی اکسل نتیجهٔ جست‌وجو — همان فیلترها، بدون صفحه‌بندی (حداکثر ۵۰۰۰ ردیف).
    /// </summary>
    [HttpGet("advanced-search/export")]
    public async Task<IActionResult> AdvancedSearchExport(
        [FromQuery] string? search,
        [FromQuery] int? unitId, [FromQuery] int? positionId, [FromQuery] int? gradeId,
        [FromQuery] string? status, [FromQuery] string? employmentType, [FromQuery] string? contractType,
        [FromQuery] int? gender, [FromQuery] int? maritalStatus, [FromQuery] string? educationLevel,
        [FromQuery] int? ageFrom, [FromQuery] int? ageTo,
        [FromQuery] decimal? salaryFrom, [FromQuery] decimal? salaryTo,
        [FromQuery] int? tenureFrom, [FromQuery] int? tenureTo,
        [FromQuery] string? hireFrom, [FromQuery] string? hireTo,
        [FromQuery] bool? activeOnly,
        [FromQuery] bool? missingPhoto, [FromQuery] bool? missingSheba,
        [FromQuery] bool? missingInsurance, [FromQuery] bool? incompleteDossier,
        [FromQuery] string? militaryStatus,
        [FromQuery] bool? hasExpiringDocs, [FromQuery] int? expiryDays,
        [FromQuery] string? sortBy = "code", [FromQuery] bool sortDesc = false,
        [FromQuery] bool asCsv = false,
        CancellationToken ct = default)
    {
        var criteria = new HrPersonnelSearchService.Criteria(
            Search: search, UnitId: unitId, PositionId: positionId, GradeId: gradeId,
            Status: status, EmploymentType: employmentType, ContractType: contractType,
            Gender: gender is > 0 ? (byte)gender : null,
            MaritalStatus: maritalStatus is > 0 ? (byte)maritalStatus : null,
            EducationLevel: educationLevel,
            AgeFrom: ageFrom, AgeTo: ageTo,
            SalaryFrom: salaryFrom, SalaryTo: salaryTo,
            TenureFromMonths: tenureFrom, TenureToMonths: tenureTo,
            HireDateFrom: hireFrom, HireDateTo: hireTo,
            ActiveOnly: activeOnly,
            MissingPhoto: missingPhoto, MissingSheba: missingSheba,
            MissingInsurance: missingInsurance, IncompleteDossier: incompleteDossier,
            MilitaryStatus: militaryStatus,
            HasExpiringDocuments: hasExpiringDocs, DocumentExpiryDays: expiryDays,
            SortBy: sortBy, SortDesc: sortDesc, Page: 1, PageSize: 5000);

        var result = await HrPersonnelSearchService.SearchAsync(_db, criteria, ct);

        // ساخت جدول خروجی
        var cols = HrPersonnelSearchService.ExportColumns;
        var dataRows = result.Rows.Select(r => new Dictionary<string, object?>
        {
            ["personnelCode"] = r.PersonnelCode,
            ["fullName"] = $"{r.FirstName} {r.LastName}",
            ["nationalId"] = r.NationalId,
            ["unitName"] = r.UnitName,
            ["positionTitle"] = r.PositionTitle,
            ["employmentType"] = r.EmploymentType,
            ["status"] = r.Status,
            ["hireDate"] = r.HireDate,
            ["tenure"] = r.TenureMonths,
            ["age"] = r.AgeYears,
            ["baseSalary"] = r.BaseSalary,
            ["education"] = r.EducationLevel,
            ["military"] = r.MilitaryStatus,
            ["completeness"] = r.CompletenessPercent,
            ["expiringDocs"] = r.ExpiringDocs + r.ExpiredDocs,
        }).ToList();

        var filterSummary = result.AppliedFilters.Count == 0
            ? "بدون فیلتر — همهٔ پرسنل"
            : string.Join(" · ", result.AppliedFilters);

        var report = new HrReportEnterpriseEngine.DynamicReportResult(
            Source: "Hrm_EMP_Person",
            Title: "نتیجهٔ جست‌وجوی پیشرفتهٔ پرونده",
            Category: "پرسنلی",
            GeneratedAt: HrmPersianCalendar.Today(),
            FilterSummary: $"{filterSummary} | {result.Total} ردیف",
            Columns: cols.Select(c => new HrReportEnterpriseEngine.DynamicReportColumn(
                c.Key, c.Header, IsMoney: c.Money, IsNumber: c.Number)).ToList(),
            Rows: dataRows,
            Totals: new Dictionary<string, decimal>());

        var bytes = asCsv
            ? HrReportEnterpriseEngine.BuildCsvBytes(report)
            : HrReportEnterpriseEngine.BuildExcelBytes(report);

        var name = $"پرسنل-جست‌وجو-{HrmPersianCalendar.Today().Replace("/", "-")}.{(asCsv ? "csv" : "xlsx")}";
        return File(bytes,
            asCsv ? "text/csv; charset=utf-8"
                  : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            name);
    }

    /// <summary>گزینه‌های قابل انتخاب در فرم جست‌وجوی پیشرفته.</summary>
    [HttpGet("search-options")]
    public async Task<IActionResult> SearchOptions(CancellationToken ct)
        => Ok(new
        {
            units = await _db.HrmBaseOrgUnits.AsNoTracking().Where(x => x.IsActive)
                .OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(ct),
            positions = await _db.HrmBasePositions.AsNoTracking().Where(x => x.IsActive)
                .OrderBy(x => x.Title).Select(x => new { x.Id, x.Title }).ToListAsync(ct),
            grades = await _db.HrmBaseGrades.AsNoTracking()
                .OrderBy(x => x.LevelFrom).ThenBy(x => x.Code)
                .Select(x => new { x.Id, x.Title, x.Band, x.LevelFrom, x.LevelTo }).ToListAsync(ct),
            statuses = new[] { "فعال", "آزمایشی", "مرخصی بدون حقوق", "تعلیق", "پایان همکاری", "استعفا", "اخراج", "بازنشسته" },
            employmentTypes = new[] { "رسمی", "پیمانی", "قراردادی", "شرکتی", "تمام‌وقت", "پاره‌وقت", "ساعتی" },
            contractTypes = new[] { "تمام‌وقت", "پاره‌وقت", "پروژه‌ای" },
            educations = new[] { "بی‌سواد", "ابتدایی", "سیکل", "دیپلم", "کاردانی", "کارشناسی", "کارشناسی ارشد", "دکتری" },
            militaryStatuses = new[] { "پایان خدمت", "معافیت دائم", "معافیت پزشکی", "معافیت تحصیلی", "مشمول", "نامشخص" },
            sortOptions = new[]
            {
                new { key = "code", title = "کد پرسنلی" },
                new { key = "name", title = "نام خانوادگی" },
                new { key = "salary", title = "حقوق پایه" },
                new { key = "hire", title = "تاریخ استخدام" },
                new { key = "tenure", title = "سابقه" },
                new { key = "age", title = "سن" },
                new { key = "completeness", title = "تکمیل پرونده" },
            }
        });


    // ------------------------------------------------------------------ PDF پروندهٔ فردی
    /// <summary>
    /// کارنامهٔ کامل پرسنلی یک نفر به‌صورت PDF رسمی و بایگانی‌شدنی.
    /// هویت + اشتغال + تحصیلات + سابقه + بانک/بیمه + خانواده + احکام + قراردادها +
    /// تضامین + طب کار + گواهی‌ها + مدارک + تاریخچه + درصد تکمیل پرونده.
    /// </summary>
    [HttpGet("{id:int}/dossier-pdf")]
    public async Task<IActionResult> DossierPdf(int id, CancellationToken ct)
    {
        var person = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (person == null) return NotFound(new { message = "پرسنل یافت نشد." });

        var employment = await _db.HrmEmpEmployments.AsNoTracking()
            .Where(e => e.PersonId == id).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);

        string? unitName = null, posTitle = null, gradeTitle = null, companyName = null;
        if (employment != null)
        {
            if (employment.OrgUnitId is > 0)
                unitName = await _db.HrmBaseOrgUnits.AsNoTracking()
                    .Where(u => u.Id == employment.OrgUnitId).Select(u => u.Name).FirstOrDefaultAsync(ct);
            if (employment.PositionId is > 0)
                posTitle = await _db.HrmBasePositions.AsNoTracking()
                    .Where(u => u.Id == employment.PositionId).Select(u => u.Title).FirstOrDefaultAsync(ct);
            if (employment.GradeId is > 0)
                gradeTitle = await _db.HrmBaseGrades.AsNoTracking()
                    .Where(u => u.Id == employment.GradeId).Select(u => u.Title).FirstOrDefaultAsync(ct);
            companyName = await _db.HrmBaseCompanies.AsNoTracking()
                .Where(c => c.Id == employment.CompanyId).Select(c => c.Name).FirstOrDefaultAsync(ct);
        }

        var data = new HrDossierPdfData
        {
            Person = person,
            Employment = employment,
            UnitName = unitName,
            PositionTitle = posTitle,
            GradeTitle = gradeTitle,
            CompanyName = companyName,
            Contact = await _db.HrmEmpContacts.AsNoTracking()
                .Where(x => x.PersonId == id).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct),
            Educations = await _db.HrmEmpEducations.AsNoTracking()
                .Where(x => x.PersonId == id).OrderByDescending(x => x.EndYear).ToListAsync(ct),
            Experiences = await _db.HrmEmpExperiences.AsNoTracking()
                .Where(x => x.PersonId == id).OrderByDescending(x => x.Id).ToListAsync(ct),
            Banks = await _db.HrmEmpBanks.AsNoTracking()
                .Where(x => x.PersonId == id).OrderByDescending(x => x.IsPrimary).ToListAsync(ct),
            Insurances = await _db.HrmEmpInsurances.AsNoTracking()
                .Where(x => x.PersonId == id).ToListAsync(ct),
            Families = await _db.HrmEmpFamilies.AsNoTracking()
                .Where(x => x.PersonId == id).ToListAsync(ct),
            Documents = await _db.HrmEmpDocuments.AsNoTracking()
                .Where(x => x.PersonId == id).OrderBy(x => x.DocType).ToListAsync(ct),
            Decrees = await _db.HrmEmpDecrees.AsNoTracking()
                .Where(x => x.PersonId == id).OrderByDescending(x => x.EffectiveDate).ToListAsync(ct),
            Contracts = await _db.HrmEmpContracts.AsNoTracking()
                .Where(x => x.PersonId == id).OrderByDescending(x => x.StartDate).ToListAsync(ct),
            Guarantees = await _db.HrmEmpGuarantees.AsNoTracking()
                .Where(x => x.PersonId == id).OrderByDescending(x => x.ReceiveDate).ToListAsync(ct),
            MedicalExams = await _db.HrmEmpMedicalExams.AsNoTracking()
                .Where(x => x.PersonId == id).OrderByDescending(x => x.ExamDate).ToListAsync(ct),
            Certificates = await _db.HrmEmpCertificates.AsNoTracking()
                .Where(x => x.PersonId == id).OrderByDescending(x => x.IssueDate).ToListAsync(ct),
            History = await _db.HrmEmpStatusLogs.AsNoTracking()
                .Where(x => x.PersonId == id).OrderByDescending(x => x.ActionDate).ToListAsync(ct),
        };

        byte[] pdf;
        try
        {
            pdf = HrDossierPdfService.Build(data);
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { message = "خطا در تولید PDF پرونده: " + ex.Message });
        }

        var name = $"dossier-{person.PersonnelCode}-{HrmPersianCalendar.Today().Replace('/', '-')}.pdf";
        return File(pdf, "application/pdf", name);
    }

}
