using ClosedXML.Excel;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Data.Schema;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// کارگزینی سازمانی (Enterprise Personnel & Decrees):
/// احکام کارگزینی (تکی و گروهی افزایش سالانه)، مدیریت چرخه قراردادها و هشدار انقضا و تمدید گروهی،
/// گواهی‌های رسمی (اشتغال به کار، کسر از حقوق، معرفی‌نامه)، تضامین/سفته، طب کار،
/// تکمیل‌سنجی پرونده و لیست نواقص، آپلود عکس پرسنلی و اسکن مدارک، و خروجی اکسل RTL.
/// </summary>
[ApiController]
[Route("api/hrm/personnel-enterprise")]
public class HrPersonnelEnterpriseController : HrmControllerBase
{
    private static volatile bool _tablesReady;

    public HrPersonnelEnterpriseController(HrmDbContext db, AppDbContext rbacDb) : base(db, rbacDb) { }

    private Task<IActionResult?> DenyWriteAsync(string action) => DenyHrmWriteAsync("Personnel", action);

    private string ActorName => User?.Identity?.Name ?? "کارشناس کارگزینی";

    private async Task EnsureReadyAsync(CancellationToken ct)
    {
        if (_tablesReady) return;
        try
        {
            await HrmModuleExtensions.EnsurePhase7And8TablesAsync(_db, ct);
            _tablesReady = true;
        }
        catch { /* ادامه بدون وقفه */ }
    }

    private static string? Cl(string? v, int max)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var s = v.Trim();
        return s.Length <= max ? s : s[..max];
    }

    private static int? DaysUntilJalali(string? jalali)
    {
        var dt = HrmPersianCalendar.Parse(jalali);
        if (!dt.HasValue) return null;
        var today = HrmPersianCalendar.NowIran().Date;
        return (int)(dt.Value.Date - today).TotalDays;
    }

    private static string AddMonthsJalali(string? startJalali, int months)
    {
        var dt = HrmPersianCalendar.Parse(startJalali) ?? HrmPersianCalendar.NowIran().Date;
        return HrmPersianCalendar.Format(dt.AddMonths(Math.Max(1, months)));
    }

    private async Task<Dictionary<int, (string Code, string Name, string NationalId, string? FatherName, string? Photo, string? JobCode, string? JobTitle, string? WorkshopCode, string? TaxExemption)>> LoadPersonMapAsync(CancellationToken ct)
    {
        var list = await _db.HrmEmpPersons.AsNoTracking()
            .Select(p => new
            {
                p.Id,
                p.PersonnelCode,
                p.FirstName,
                p.LastName,
                p.NationalId,
                p.FatherName,
                p.PhotoDataUrl,
                p.InsuranceJobCode,
                p.InsuranceJobTitle,
                p.WorkshopCode,
                p.TaxExemptionType
            }).ToListAsync(ct);

        return list.ToDictionary(
            x => x.Id,
            x => (x.PersonnelCode, $"{x.FirstName} {x.LastName}".Trim(), x.NationalId, x.FatherName, x.PhotoDataUrl, x.InsuranceJobCode, x.InsuranceJobTitle, x.WorkshopCode, x.TaxExemptionType));
    }

    private async Task<(string CompanyName, string EconomicCode, string NationalId, string Address, string Phone)> GetCompanyInfoAsync(CancellationToken ct)
    {
        var c = await _db.HrmBaseCompanies.AsNoTracking().OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (c == null) return ("شرکت / سازمان", "—", "—", "—", "—");
        return (string.IsNullOrWhiteSpace(c.LegalName) ? c.Name : c.LegalName!, c.EconomicCode ?? "—", c.NationalId ?? "—", c.Address ?? "—", c.Phone ?? "—");
    }

    // =========================================================================
    // 1. داشبورد خلاصه و فهرست پرسنل برای کمبوباکس‌ها
    // =========================================================================
    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard(CancellationToken ct)
    {
        await EnsureReadyAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().ToListAsync(ct);
        var activePersons = persons.Where(p => p.IsActive).ToList();
        var decrees = await _db.HrmEmpDecrees.AsNoTracking().ToListAsync(ct);
        var contracts = await _db.HrmEmpContracts.AsNoTracking().ToListAsync(ct);
        var guarantees = await _db.HrmEmpGuarantees.AsNoTracking().ToListAsync(ct);
        var exams = await _db.HrmEmpMedicalExams.AsNoTracking().ToListAsync(ct);
        var certs = await _db.HrmEmpCertificates.AsNoTracking().ToListAsync(ct);

        var activeContracts = contracts.Where(c => c.Status == "فعال" || c.Status == "در آستانه انقضا").ToList();
        var expiredContracts = contracts.Count(c =>
            c.Status == "منقضی" || ((c.Status == "فعال" || c.Status == "در آستانه انقضا") && (DaysUntilJalali(c.EndDate) ?? 999) < 0));
        var expiring30 = activeContracts.Count(c =>
        {
            var d = DaysUntilJalali(c.EndDate);
            return d.HasValue && d.Value >= 0 && d.Value <= 30;
        });

        var medicalDue30 = exams.Count(e =>
        {
            var d = DaysUntilJalali(e.NextDueDate);
            return d.HasValue && d.Value <= 30;
        });

        var vaultGuarantees = guarantees.Where(g => g.Status == "در خزانه").ToList();
        var vaultTotalRial = vaultGuarantees.Select(g => g.AmountRial).Sum();
        var monthlyPayrollGross = decrees.Where(d => d.Status == "اجرایی")
            .GroupBy(d => d.PersonId)
            .Select(g => g.OrderByDescending(x => x.EffectiveDate).ThenByDescending(x => x.Id).First().TotalGross)
            .Sum();

        var personOptions = persons.OrderBy(p => p.PersonnelCode)
            .Select(p => new
            {
                id = p.Id,
                code = p.PersonnelCode,
                name = $"{p.FirstName} {p.LastName}".Trim(),
                nationalId = p.NationalId,
                isActive = p.IsActive
            }).ToList();

        var units = await _db.HrmBaseOrgUnits.AsNoTracking().OrderBy(u => u.Name)
            .Select(u => new { id = u.Id, name = u.Name }).ToListAsync(ct);
        var positions = await _db.HrmBasePositions.AsNoTracking().OrderBy(p => p.Title)
            .Select(p => new { id = p.Id, title = p.Title, orgUnitId = p.OrgUnitId }).ToListAsync(ct);
        var grades = await _db.HrmBaseGrades.AsNoTracking().OrderBy(g => g.Title)
            .Select(g => new { id = g.Id, title = g.Title }).ToListAsync(ct);

        return Ok(new
        {
            today = HrmPersianCalendar.Today(),
            currentYear = HrmPersianCalendar.CurrentYear(),
            kpis = new
            {
                totalPersons = persons.Count,
                activePersons = activePersons.Count,
                totalDecrees = decrees.Count,
                activeDecrees = decrees.Count(d => d.Status == "اجرایی"),
                monthlyPayrollGross,
                activeContracts = activeContracts.Count,
                expiringContracts30 = expiring30,
                expiredContracts,
                vaultGuaranteesCount = vaultGuarantees.Count,
                vaultGuaranteesRial = vaultTotalRial,
                medicalDue30,
                certificatesIssued = certs.Count(c => c.Status == "صادرشده")
            },
            persons = personOptions,
            units,
            positions,
            grades
        });
    }

    // =========================================================================
    // 2. احکام کارگزینی (تکی + صدور گروهی افزایش سالانه + چاپ رسمی)
    // =========================================================================
    [HttpGet("decrees")]
    public async Task<IActionResult> ListDecrees([FromQuery] int? personId, [FromQuery] string? status, [FromQuery] string? search, CancellationToken ct)
    {
        await EnsureReadyAsync(ct);
        var pMap = await LoadPersonMapAsync(ct);
        var unitMap = await _db.HrmBaseOrgUnits.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var posMap = await _db.HrmBasePositions.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Title, ct);
        var gradeMap = await _db.HrmBaseGrades.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Title, ct);

        var q = _db.HrmEmpDecrees.AsNoTracking().AsQueryable();
        if (personId.HasValue) q = q.Where(x => x.PersonId == personId.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status.Trim());

        var rows = await q.OrderByDescending(x => x.EffectiveDate).ThenByDescending(x => x.Id).ToListAsync(ct);
        var result = rows.Select(d =>
        {
            pMap.TryGetValue(d.PersonId, out var pm);
            return new
            {
                d.Id,
                d.PersonId,
                personnelCode = pm.Code ?? "—",
                personName = pm.Name ?? $"پرسنل #{d.PersonId}",
                d.DecreeNo,
                d.DecreeType,
                d.IssueDate,
                d.EffectiveDate,
                d.OrgUnitId,
                unitName = d.OrgUnitId.HasValue && unitMap.TryGetValue(d.OrgUnitId.Value, out var u) ? u : "—",
                d.PositionId,
                positionTitle = d.PositionId.HasValue && posMap.TryGetValue(d.PositionId.Value, out var pos) ? pos : "—",
                d.GradeId,
                gradeTitle = d.GradeId.HasValue && gradeMap.TryGetValue(d.GradeId.Value, out var gr) ? gr : "—",
                d.Status,
                d.BaseSalary,
                d.HousingAllowance,
                d.FoodAllowance,
                d.ChildAllowance,
                d.MaritalAllowance,
                d.SeniorityPay,
                d.JobAllowance,
                d.ManagementAllowance,
                d.OtherAllowance,
                d.TotalGross,
                d.Description,
                d.IssuedBy,
                d.ApprovedBy,
                d.ApprovedDate,
                d.BatchCode
            };
        }).ToList();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            result = result.Where(r =>
                r.personName.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                r.personnelCode.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                r.DecreeNo.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                r.DecreeType.Contains(s, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        return Ok(new { items = result, totalGross = result.Where(x => x.Status == "اجرایی").Select(x => x.TotalGross).Sum() });
    }

    public sealed record DecreeInput(
        int PersonId, string? DecreeNo, string? DecreeType, string? IssueDate, string? EffectiveDate,
        int? OrgUnitId, int? PositionId, int? GradeId, string? Status,
        decimal BaseSalary, decimal HousingAllowance, decimal FoodAllowance, decimal ChildAllowance,
        decimal MaritalAllowance, decimal SeniorityPay, decimal JobAllowance, decimal ManagementAllowance,
        decimal OtherAllowance, string? Description, bool SyncToEmployment = true);

    [HttpPost("decrees")]
    public async Task<IActionResult> CreateDecree([FromBody] DecreeInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("صدور حکم کارگزینی") is { } deny) return deny;
        await EnsureReadyAsync(ct);

        var person = await _db.HrmEmpPersons.FindAsync(new object[] { input.PersonId }, ct);
        if (person == null) return NotFound(new { error = "پرسنل انتخاب‌شده یافت نشد." });

        var emp = await _db.HrmEmpEmployments.Where(x => x.PersonId == input.PersonId).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var count = await _db.HrmEmpDecrees.CountAsync(ct);
        var year = HrmPersianCalendar.CurrentYear();
        var today = HrmPersianCalendar.Today();

        var total = input.BaseSalary + input.HousingAllowance + input.FoodAllowance + input.ChildAllowance
            + input.MaritalAllowance + input.SeniorityPay + input.JobAllowance + input.ManagementAllowance + input.OtherAllowance;

        var st = string.IsNullOrWhiteSpace(input.Status) ? "اجرایی" : input.Status.Trim();
        var decree = new HrmEmpDecree
        {
            PersonId = input.PersonId,
            DecreeNo = string.IsNullOrWhiteSpace(input.DecreeNo) ? $"HK-{year}-{count + 1:000}" : Cl(input.DecreeNo, 40)!,
            DecreeType = string.IsNullOrWhiteSpace(input.DecreeType) ? "افزایش سالانه" : Cl(input.DecreeType, 40)!,
            IssueDate = string.IsNullOrWhiteSpace(input.IssueDate) ? today : Cl(input.IssueDate, 10)!,
            EffectiveDate = string.IsNullOrWhiteSpace(input.EffectiveDate) ? today : Cl(input.EffectiveDate, 10)!,
            OrgUnitId = input.OrgUnitId ?? emp?.OrgUnitId,
            PositionId = input.PositionId ?? emp?.PositionId,
            GradeId = input.GradeId ?? emp?.GradeId,
            Status = st,
            BaseSalary = input.BaseSalary,
            HousingAllowance = input.HousingAllowance,
            FoodAllowance = input.FoodAllowance,
            ChildAllowance = input.ChildAllowance,
            MaritalAllowance = input.MaritalAllowance,
            SeniorityPay = input.SeniorityPay,
            JobAllowance = input.JobAllowance,
            ManagementAllowance = input.ManagementAllowance,
            OtherAllowance = input.OtherAllowance,
            TotalGross = total,
            Description = Cl(input.Description, 500),
            IssuedBy = ActorName,
            ApprovedBy = st == "اجرایی" ? ActorName : null,
            ApprovedDate = st == "اجرایی" ? today : null
        };

        _db.HrmEmpDecrees.Add(decree);

        // همگام‌سازی خودکار حکم اجرایی با پرونده اشتغال و حقوق پایه
        if (input.SyncToEmployment && st == "اجرایی" && emp != null)
        {
            var oldUnit = emp.OrgUnitId;
            var oldPos = emp.PositionId;
            emp.BaseSalary = input.BaseSalary;
            if (input.OrgUnitId.HasValue) emp.OrgUnitId = input.OrgUnitId;
            if (input.PositionId.HasValue) emp.PositionId = input.PositionId;
            if (input.GradeId.HasValue) emp.GradeId = input.GradeId;

            _db.HrmEmpStatusLogs.Add(new HrmEmpStatusLog
            {
                PersonId = input.PersonId,
                ActionDate = decree.EffectiveDate,
                ActionKind = $"حکم {decree.DecreeType}",
                FromStatus = emp.Status,
                ToStatus = emp.Status,
                FromUnitId = oldUnit,
                ToUnitId = emp.OrgUnitId,
                FromPositionId = oldPos,
                ToPositionId = emp.PositionId,
                Note = $"شماره حکم {decree.DecreeNo} — جمع ناخالص {decree.TotalGross:N0} ریال",
                ActorName = ActorName
            });
        }

        await _db.SaveChangesAsync(ct);
        return Ok(new { id = decree.Id, decreeNo = decree.DecreeNo, totalGross = decree.TotalGross });
    }

    public sealed record DecreeStatusInput(string Status);

    [HttpPut("decrees/{id:int}/status")]
    public async Task<IActionResult> UpdateDecreeStatus(int id, [FromBody] DecreeStatusInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("تغییر وضعیت حکم") is { } deny) return deny;
        var d = await _db.HrmEmpDecrees.FindAsync(new object[] { id }, ct);
        if (d == null) return NotFound(new { error = "حکم یافت نشد." });

        d.Status = Cl(input.Status, 30) ?? d.Status;
        if (d.Status == "اجرایی" || d.Status == "تأییدشده")
        {
            d.ApprovedBy = ActorName;
            d.ApprovedDate = HrmPersianCalendar.Today();
        }
        if (d.Status == "اجرایی")
        {
            // اجرای حکم از مسیر سرویس واحد می‌گذرد تا:
            //   ۱) تاریخچهٔ جابه‌جایی ثبت شود (قبلاً هیچ لاگی نوشته نمی‌شد)
            //   ۲) پرچم IsActive با وضعیت جدید هم‌قدم شود
            //   ۳) سابقه بازمحاسبه شود
            var emp = await _db.HrmEmpEmployments.AsNoTracking()
                .Where(x => x.PersonId == d.PersonId)
                .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);

            var kind = !string.IsNullOrWhiteSpace(d.DecreeType) ? d.DecreeType.Trim() : "اجرای حکم";

            await HrPersonnelStatusService.ApplyAsync(_db, d.PersonId,
                new HrPersonnelStatusService.ChangeRequest(
                    PersonId: d.PersonId,
                    ActionKind: kind,
                    FromStatus: emp?.Status,
                    ToStatus: null,                       // وضعیت تغییر نمی‌کند
                    FromUnitId: emp?.OrgUnitId,
                    ToUnitId: d.OrgUnitId,
                    FromPositionId: emp?.PositionId,
                    ToPositionId: d.PositionId,
                    FromGradeId: emp?.GradeId,
                    ToGradeId: d.GradeId,
                    ActionDate: string.IsNullOrWhiteSpace(d.EffectiveDate)
                        ? HrmPersianCalendar.Today() : d.EffectiveDate,
                    Note: $"اجرای حکم شمارهٔ {d.DecreeNo}",
                    ActorName: ActorName,
                    SalaryAfter: d.BaseSalary), ct);
        }
        else
        {
            await _db.SaveChangesAsync(ct);
        }
        return Ok(new { ok = true, status = d.Status });
    }

    public sealed record BulkRaiseInput(
        string? EffectiveDate, int? OrgUnitId, decimal BaseIncreasePercent, decimal FixedBaseAdditionRial,
        decimal NewHousingAllowance, decimal NewFoodAllowance, decimal NewMaritalAllowance, decimal NewSeniorityPay,
        string? Description, bool DryRun = true);

    [HttpPost("decrees/bulk-annual-raise")]
    public async Task<IActionResult> BulkAnnualRaise([FromBody] BulkRaiseInput input, CancellationToken ct)
    {
        if (!input.DryRun && await DenyWriteAsync("صدور حکم گروهی افزایش سالانه") is { } deny) return deny;
        await EnsureReadyAsync(ct);

        var persons = await _db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive).ToListAsync(ct);
        var emps = await _db.HrmEmpEmployments.ToListAsync(ct);
        var empMap = emps.GroupBy(e => e.PersonId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First());
        var existingDecrees = await _db.HrmEmpDecrees.AsNoTracking().ToListAsync(ct);
        var lastDecreeMap = existingDecrees.Where(d => d.Status != "باطل‌شده")
            .GroupBy(d => d.PersonId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.EffectiveDate).ThenByDescending(x => x.Id).First());

        var year = HrmPersianCalendar.CurrentYear();
        var today = HrmPersianCalendar.Today();
        var effDate = string.IsNullOrWhiteSpace(input.EffectiveDate) ? $"{year}/01/01" : Cl(input.EffectiveDate, 10)!;
        var batchCode = $"BATCH-{year}-{DateTime.UtcNow:MMddHHmm}";
        var seq = existingDecrees.Count;

        var previewRows = new List<object>();
        decimal sumOld = 0m, sumNew = 0m;
        int created = 0;

        foreach (var p in persons)
        {
            empMap.TryGetValue(p.Id, out var emp);
            if (emp != null && emp.Status == "پایان همکاری") continue;
            if (input.OrgUnitId.HasValue && emp?.OrgUnitId != input.OrgUnitId.Value) continue;

            lastDecreeMap.TryGetValue(p.Id, out var prev);
            var oldBase = prev?.BaseSalary ?? emp?.BaseSalary ?? 103_909_680m;
            var newBase = Math.Round((oldBase * (1m + input.BaseIncreasePercent / 100m) + input.FixedBaseAdditionRial) / 10_000m) * 10_000m;
            var housing = input.NewHousingAllowance > 0 ? input.NewHousingAllowance : (prev?.HousingAllowance ?? 9_000_000m);
            var food = input.NewFoodAllowance > 0 ? input.NewFoodAllowance : (prev?.FoodAllowance ?? 22_000_000m);
            var marital = p.MaritalStatus == 1 ? (input.NewMaritalAllowance > 0 ? input.NewMaritalAllowance : (prev?.MaritalAllowance ?? 5_000_000m)) : 0m;
            var seniority = input.NewSeniorityPay > 0 ? input.NewSeniorityPay : (prev?.SeniorityPay ?? 2_820_000m);
            var child = prev?.ChildAllowance ?? 0m;
            var jobAllow = prev?.JobAllowance ?? 0m;
            var mgmtAllow = prev?.ManagementAllowance ?? 0m;
            var otherAllow = prev?.OtherAllowance ?? 0m;

            var oldGross = prev?.TotalGross ?? (oldBase + housing + food + marital + seniority + child + jobAllow + mgmtAllow + otherAllow);
            var newGross = newBase + housing + food + marital + seniority + child + jobAllow + mgmtAllow + otherAllow;
            sumOld += oldGross;
            sumNew += newGross;

            previewRows.Add(new
            {
                personId = p.Id,
                personnelCode = p.PersonnelCode,
                personName = $"{p.FirstName} {p.LastName}".Trim(),
                oldBase,
                newBase,
                oldGross,
                newGross,
                deltaRial = newGross - oldGross
            });

            if (!input.DryRun)
            {
                seq++;
                var d = new HrmEmpDecree
                {
                    PersonId = p.Id,
                    DecreeNo = $"HK-{year}-{seq:000}",
                    DecreeType = "افزایش سالانه گروهی",
                    IssueDate = today,
                    EffectiveDate = effDate,
                    OrgUnitId = emp?.OrgUnitId,
                    PositionId = emp?.PositionId,
                    GradeId = emp?.GradeId,
                    Status = "اجرایی",
                    BaseSalary = newBase,
                    HousingAllowance = housing,
                    FoodAllowance = food,
                    ChildAllowance = child,
                    MaritalAllowance = marital,
                    SeniorityPay = seniority,
                    JobAllowance = jobAllow,
                    ManagementAllowance = mgmtAllow,
                    OtherAllowance = otherAllow,
                    TotalGross = newGross,
                    Description = string.IsNullOrWhiteSpace(input.Description)
                        ? $"افزایش سالانه گروهی ({input.BaseIncreasePercent:0.#}٪ + {input.FixedBaseAdditionRial:N0} ریال) — کد دسته {batchCode}"
                        : Cl(input.Description, 500),
                    IssuedBy = ActorName,
                    ApprovedBy = ActorName,
                    ApprovedDate = today,
                    BatchCode = batchCode
                };
                _db.HrmEmpDecrees.Add(d);
                if (emp != null) emp.BaseSalary = newBase;
                created++;
            }
        }

        if (!input.DryRun && created > 0) await _db.SaveChangesAsync(ct);

        return Ok(new
        {
            dryRun = input.DryRun,
            batchCode,
            count = previewRows.Count,
            created,
            sumOldGross = sumOld,
            sumNewGross = sumNew,
            totalDeltaRial = sumNew - sumOld,
            rows = previewRows
        });
    }

    [HttpGet("decrees/{id:int}/print-data")]
    public async Task<IActionResult> PrintDecree(int id, CancellationToken ct)
    {
        var d = await _db.HrmEmpDecrees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d == null) return NotFound(new { error = "حکم یافت نشد." });

        var p = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == d.PersonId, ct);
        var emp = await _db.HrmEmpEmployments.AsNoTracking().Where(x => x.PersonId == d.PersonId).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var unit = d.OrgUnitId.HasValue ? await _db.HrmBaseOrgUnits.AsNoTracking().FirstOrDefaultAsync(x => x.Id == d.OrgUnitId.Value, ct) : null;
        var pos = d.PositionId.HasValue ? await _db.HrmBasePositions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == d.PositionId.Value, ct) : null;
        var grade = d.GradeId.HasValue ? await _db.HrmBaseGrades.AsNoTracking().FirstOrDefaultAsync(x => x.Id == d.GradeId.Value, ct) : null;
        var co = await GetCompanyInfoAsync(ct);

        return Ok(new
        {
            company = new { name = co.CompanyName, nationalId = co.NationalId, address = co.Address, phone = co.Phone },
            person = new
            {
                code = p?.PersonnelCode ?? "—",
                fullName = p != null ? $"{p.FirstName} {p.LastName}".Trim() : "—",
                fatherName = p?.FatherName ?? "—",
                nationalId = p?.NationalId ?? "—",
                hireDate = emp?.HireDate ?? "—",
                insuranceJobCode = p?.InsuranceJobCode ?? "—",
                insuranceJobTitle = p?.InsuranceJobTitle ?? "—",
                photoDataUrl = p?.PhotoDataUrl
            },
            decree = new
            {
                d.Id,
                d.DecreeNo,
                d.DecreeType,
                d.IssueDate,
                d.EffectiveDate,
                unitName = unit?.Name ?? "—",
                positionTitle = pos?.Title ?? "—",
                gradeTitle = grade?.Title ?? "—",
                d.Status,
                d.BaseSalary,
                d.HousingAllowance,
                d.FoodAllowance,
                d.ChildAllowance,
                d.MaritalAllowance,
                d.SeniorityPay,
                d.JobAllowance,
                d.ManagementAllowance,
                d.OtherAllowance,
                d.TotalGross,
                d.Description,
                d.IssuedBy,
                d.ApprovedBy,
                d.ApprovedDate
            }
        });
    }

    // =========================================================================
    // 3. مدیریت چرخه قراردادها (هشدار انقضا + تمدید تکی/گروهی + امضاء + چاپ)
    // =========================================================================
    [HttpGet("contracts")]
    public async Task<IActionResult> ListContracts([FromQuery] string? alertFilter, [FromQuery] string? search, CancellationToken ct)
    {
        await EnsureReadyAsync(ct);
        var pMap = await LoadPersonMapAsync(ct);
        var rows = await _db.HrmEmpContracts.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct);
        // Deliberately uses the latest employment, including for older contracts.
        var latestEmployment = (await _db.HrmEmpEmployments.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct))
            .GroupBy(x => x.PersonId).ToDictionary(g => g.Key, g => g.First());
        var branchNames = await _db.HrmBaseBranches.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var unitNames = await _db.HrmBaseOrgUnits.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        var items = rows.Select(c =>
        {
            pMap.TryGetValue(c.PersonId, out var pm);
            latestEmployment.TryGetValue(c.PersonId, out var employment);
            var daysLeft = DaysUntilJalali(c.EndDate);
            var alert = c.Status == "تمدیدشده" ? "تمدیدشده"
                : c.Status == "فسخ‌شده" ? "فسخ‌شده"
                : !daysLeft.HasValue ? "دائم / نامحدود"
                : daysLeft.Value < 0 ? "منقضی"
                : daysLeft.Value <= 15 ? "هشدار فوری"
                : daysLeft.Value <= 30 ? "رو به انقضا"
                : "فعال";

            return new
            {
                c.Id,
                c.PersonId,
                personnelCode = pm.Code ?? "—",
                personName = pm.Name ?? $"پرسنل #{c.PersonId}",
                branchId = employment?.BranchId,
                branchName = employment?.BranchId is int branchId && branchNames.TryGetValue(branchId, out var bn) ? bn : null,
                orgUnitId = employment?.OrgUnitId,
                orgUnitName = employment?.OrgUnitId is int unitId && unitNames.TryGetValue(unitId, out var un) ? un : null,
                c.ContractNo,
                c.ContractType,
                c.StartDate,
                c.EndDate,
                c.ProbationEndDate,
                c.MonthlyGross,
                c.WorkHoursPerWeek,
                c.WorkLocation,
                c.Status,
                c.ParentContractId,
                c.TermsNote,
                c.GuaranteeTerms,
                c.OccupationalHealthTerms,
                c.SignedByEmployee,
                c.SignedDate,
                daysLeft,
                alert
            };
        }).ToList();

        if (!string.IsNullOrWhiteSpace(alertFilter))
        {
            var af = alertFilter.Trim();
            items = af switch
            {
                "expiring" => items.Where(x => x.alert == "هشدار فوری" || x.alert == "رو به انقضا").ToList(),
                "expired" => items.Where(x => x.alert == "منقضی").ToList(),
                "unsigned" => items.Where(x => !x.SignedByEmployee && x.Status == "فعال").ToList(),
                "active" => items.Where(x => x.Status == "فعال").ToList(),
                _ => items
            };
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            items = items.Where(x =>
                x.personName.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                x.personnelCode.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                x.ContractNo.Contains(s, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        return Ok(new
        {
            items,
            counts = new
            {
                total = rows.Count,
                expired = items.Count(x => x.alert == "منقضی"),
                urgent15 = items.Count(x => x.alert == "هشدار فوری"),
                expiring30 = items.Count(x => x.alert == "رو به انقضا"),
                unsigned = items.Count(x => !x.SignedByEmployee && x.Status == "فعال")
            }
        });
    }

    // تضمین و طب کار فیلدهای مستقل‌اند و در یادداشت مشترک ادغام نمی‌شوند.
    public sealed record ContractInput(
        int PersonId, string? ContractNo, string? ContractType, string? StartDate, string? EndDate,
        string? ProbationEndDate, decimal MonthlyGross, int WorkHoursPerWeek, string? WorkLocation,
        string? TermsNote, bool SignedByEmployee, string? GuaranteeTerms = null,
        string? OccupationalHealthTerms = null);

    [HttpPost("contracts")]
    public async Task<IActionResult> CreateContract([FromBody] ContractInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("ثبت قرارداد کار") is { } deny) return deny;
        await EnsureReadyAsync(ct);

        var cnt = await _db.HrmEmpContracts.CountAsync(ct);
        var year = HrmPersianCalendar.CurrentYear();
        var today = HrmPersianCalendar.Today();

        var c = new HrmEmpContract
        {
            PersonId = input.PersonId,
            ContractNo = string.IsNullOrWhiteSpace(input.ContractNo) ? $"CT-{year}-{cnt + 1:000}" : Cl(input.ContractNo, 40)!,
            ContractType = string.IsNullOrWhiteSpace(input.ContractType) ? "موقت" : Cl(input.ContractType, 40)!,
            StartDate = string.IsNullOrWhiteSpace(input.StartDate) ? today : Cl(input.StartDate, 10)!,
            EndDate = Cl(input.EndDate, 10),
            ProbationEndDate = Cl(input.ProbationEndDate, 10),
            MonthlyGross = input.MonthlyGross,
            WorkHoursPerWeek = input.WorkHoursPerWeek > 0 ? input.WorkHoursPerWeek : 44,
            WorkLocation = Cl(input.WorkLocation, 120) ?? "دفتر مرکزی",
            Status = "فعال",
            TermsNote = Cl(input.TermsNote, 600),
            GuaranteeTerms = Cl(input.GuaranteeTerms, 600),
            OccupationalHealthTerms = Cl(input.OccupationalHealthTerms, 600),
            SignedByEmployee = input.SignedByEmployee,
            SignedDate = input.SignedByEmployee ? today : null,
            CreatedBy = ActorName
        };
        _db.HrmEmpContracts.Add(c);

        var emp = await _db.HrmEmpEmployments.Where(x => x.PersonId == input.PersonId).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (emp != null)
        {
            emp.ContractType = c.ContractType;
            emp.EndDate = c.EndDate;
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { id = c.Id, contractNo = c.ContractNo });
    }

    public sealed record BulkContractPerson(int PersonId, int DecreeId, decimal ExpectedGross, int ExpectedActiveContracts);
    public sealed record BulkContractInput(Guid RequestId, int? BranchId, int? UnitId,
        List<BulkContractPerson> People, string? ContractType, string? StartDate, string? EndDate,
        int WorkHoursPerWeek, string? WorkLocation, string? TermsNote,
        string? GuaranteeTerms, string? OccupationalHealthTerms);
    private sealed record ContractCandidate(int PersonId, string PersonnelCode, string PersonName,
        int? OrgUnitId, string? OrgUnitName, int? DecreeId, string? DecreeNo, decimal? Gross,
        int ActiveContracts, string? Reason);

    // The latest employment is the current display/filter context, not a historical snapshot.
    private async Task<List<ContractCandidate>> ContractCandidatesAsync(int? branchId, int? unitId, CancellationToken ct)
    {
        var branchCompanyId = await _db.HrmBaseBranches.AsNoTracking().Where(x => x.Id == branchId)
            .Select(x => (int?)x.CompanyId).FirstOrDefaultAsync(ct);
        var emps = (await _db.HrmEmpEmployments.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct))
            .GroupBy(x => x.PersonId).Select(g => g.First())
            .Where(x => (branchId is null or 0 || x.BranchId == branchId) && (unitId == null || x.OrgUnitId == unitId)).ToList();
        var ids = emps.Select(x => x.PersonId).Distinct().ToList();
        var persons = await _db.HrmEmpPersons.AsNoTracking().Where(x => ids.Contains(x.Id) && x.IsActive).ToListAsync(ct);
        var units = await _db.HrmBaseOrgUnits.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var decrees = await _db.HrmEmpDecrees.AsNoTracking().Where(x => ids.Contains(x.PersonId) && x.Status == "اجرایی").ToListAsync(ct);
        var counts = await _db.HrmEmpContracts.AsNoTracking().Where(x => ids.Contains(x.PersonId) && (x.Status == "فعال" || x.Status == "در آستانه انقضا"))
            .GroupBy(x => x.PersonId).Select(g => new { PersonId = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.PersonId, x => x.Count, ct);
        var now = HrmPersianCalendar.NowIran().Date;
        var lastDecrees = decrees.Select(d => new { Decree = d, Date = HrmPersianCalendar.Parse(d.EffectiveDate) })
            .Where(x => x.Date.HasValue && x.Date.Value.Date <= now &&
                HrmPersianCalendar.Format(x.Date.Value) == HrmPersianCalendar.NormalizeDigits(x.Decree.EffectiveDate?.Trim()))
            .GroupBy(x => x.Decree.PersonId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Date).ThenByDescending(x => x.Decree.Id).First().Decree);
        var empMap = emps.ToDictionary(x => x.PersonId);
        return persons.OrderBy(x => x.PersonnelCode).Select(person =>
        {
            var emp = empMap[person.Id];
            lastDecrees.TryGetValue(person.Id, out var decree);
            var reason = branchId is > 0 && emp.CompanyId != branchCompanyId ? "شرکت اشتغال با شرکت شعبه مطابقت ندارد" :
                decree == null ? "حکم اجرایی معتبر تا امروز یافت نشد" : decree.TotalGross <= 0 ? "مبلغ ناخالص حکم معتبر نیست" : null;
            return new ContractCandidate(person.Id, person.PersonnelCode, $"{person.FirstName} {person.LastName}".Trim(),
                emp.OrgUnitId, emp.OrgUnitId is int id && units.TryGetValue(id, out var name) ? name : null,
                decree?.Id, decree?.DecreeNo, decree?.TotalGross, counts.GetValueOrDefault(person.Id), reason);
        }).ToList();
    }

    [HttpGet("contracts/bulk-candidates")]
    public async Task<IActionResult> BulkContractCandidates([FromQuery] int? branchId, [FromQuery] int? unitId, CancellationToken ct)
    {
        await EnsureReadyAsync(ct);
        if (branchId is < 0 || (branchId is > 0 && !await _db.HrmBaseBranches.AsNoTracking().AnyAsync(x => x.Id == branchId && x.IsActive, ct)))
            return BadRequest(new { error = "فیلتر شعبه معتبر نیست؛ برای همهٔ پرسنل آن را خالی بگذارید." });
        if (unitId is <= 0) return BadRequest(new { error = "واحد انتخاب‌شده معتبر نیست." });
        return Ok(new { items = await ContractCandidatesAsync(branchId, unitId, ct) });
    }

    [HttpPost("contracts/bulk-create")]
    public async Task<IActionResult> BulkCreateContracts([FromBody] BulkContractInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("ثبت گروهی قرارداد کار") is { } deny) return deny;
        await EnsureReadyAsync(ct);
        if (input.RequestId == Guid.Empty || input.BranchId is < 0 || input.UnitId is <= 0 ||
            input.People == null || input.People.Count == 0 || input.People.Count > 200 ||
            input.People.Select(x => x.PersonId).Distinct().Count() != input.People.Count)
            return BadRequest(new { error = "درخواست، فیلتر یا فهرست پرسنل معتبر نیست (حداکثر ۲۰۰ نفر)." });
        if (input.WorkHoursPerWeek is < 1 or > 168)
            return BadRequest(new { error = "ساعت کار هفتگی باید بین ۱ و ۱۶۸ باشد." });
        var start = HrmPersianCalendar.NormalizeDigits(input.StartDate?.Trim());
        var end = HrmPersianCalendar.NormalizeDigits(input.EndDate?.Trim());
        var startDate = HrmPersianCalendar.Parse(start);
        var endDate = string.IsNullOrWhiteSpace(end) ? null : HrmPersianCalendar.Parse(end);
        if (startDate == null || HrmPersianCalendar.Format(startDate.Value) != start ||
            (!string.IsNullOrWhiteSpace(end) && (endDate == null || HrmPersianCalendar.Format(endDate.Value) != end || endDate < startDate)))
            return BadRequest(new { error = "تاریخ شروع و پایان شمسی معتبر نیست یا پایان پیش از شروع است." });
        if (input.BranchId is > 0 && !await _db.HrmBaseBranches.AsNoTracking().AnyAsync(x => x.Id == input.BranchId && x.IsActive, ct))
            return BadRequest(new { error = "شعبهٔ فعال یافت نشد." });

        // One transaction for re-validation and the entire batch; retries use the same request id.
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync<IActionResult>(async () =>
        {
        _db.ChangeTracker.Clear();
        await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        if (input.BranchId is > 0 && !await _db.HrmBaseBranches.AsNoTracking().AnyAsync(x => x.Id == input.BranchId && x.IsActive, ct))
            return (IActionResult)Conflict(new { error = "شعبه دیگر فعال نیست؛ پیش‌نمایش را دوباره بررسی کنید." });
        var candidates = (await ContractCandidatesAsync(input.BranchId, input.UnitId, ct)).ToDictionary(x => x.PersonId);
        // Stable across changes to the start year; 104 bits fit together with a 10-digit person id in ContractNo (40 chars).
        var prefix = "G" + input.RequestId.ToString("N")[..26];
        if (await _db.HrmEmpContracts.AnyAsync(x => x.ContractNo.StartsWith(prefix + "-"), ct))
            return Conflict(new { error = "این درخواست قبلاً ثبت شده است؛ فهرست قراردادها را بررسی کنید." });
        foreach (var person in input.People)
        {
            if (!candidates.TryGetValue(person.PersonId, out var current) || current.Reason != null ||
                current.DecreeId != person.DecreeId || current.Gross != person.ExpectedGross ||
                current.ActiveContracts != person.ExpectedActiveContracts)
                return Conflict(new { error = "اطلاعات پرسنل یا حکم تغییر کرده است؛ پیش‌نمایش را دوباره دریافت کنید." });
        }
        foreach (var person in input.People)
        {
            var candidate = candidates[person.PersonId];
            _db.HrmEmpContracts.Add(new HrmEmpContract
            {
                PersonId = person.PersonId, ContractNo = $"{prefix}-{person.PersonId}",
                ContractType = Cl(input.ContractType, 40) ?? "موقت", StartDate = start,
                EndDate = string.IsNullOrWhiteSpace(end) ? null : end,
                MonthlyGross = candidate.Gross!.Value, WorkHoursPerWeek = input.WorkHoursPerWeek,
                WorkLocation = Cl(input.WorkLocation, 120), Status = "فعال",
                TermsNote = Cl(input.TermsNote, 600), GuaranteeTerms = Cl(input.GuaranteeTerms, 600),
                OccupationalHealthTerms = Cl(input.OccupationalHealthTerms, 600),
                SignedByEmployee = false, SignedDate = null, CreatedBy = ActorName
            });
        }
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (IActionResult)Ok(new { created = input.People.Count });
        });
    }

    /// <summary>
    /// تمدید قرارداد. دو فیلد تضمین و طب کار عمداً اختیاری‌اند تا کلاینت‌های قدیمی همچنان کار کنند:
    /// null = انتقال از قرارداد قبلی، رشتهٔ خالی = پاک‌شدن، مقدار جدید = جایگزینی.
    /// </summary>
    public sealed record RenewInput(int Months, decimal? NewMonthlyGross, string? TermsNote,
        string? GuaranteeTerms = null, string? OccupationalHealthTerms = null);

    [HttpPost("contracts/{id:int}/renew")]
    public async Task<IActionResult> RenewContract(int id, [FromBody] RenewInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("تمدید قرارداد") is { } deny) return deny;
        var old = await _db.HrmEmpContracts.FindAsync(new object[] { id }, ct);
        if (old == null) return NotFound(new { error = "قرارداد یافت نشد." });

        var months = Math.Clamp(input.Months, 1, 60);
        var baseStart = HrmPersianCalendar.Parse(old.EndDate) is { } dt
            ? HrmPersianCalendar.Format(dt.AddDays(1))
            : HrmPersianCalendar.Today();
        var newEnd = AddMonthsJalali(baseStart, months);
        var year = HrmPersianCalendar.CurrentYear();
        var cnt = await _db.HrmEmpContracts.CountAsync(ct);

        old.Status = "تمدیدشده";
        var next = new HrmEmpContract
        {
            PersonId = old.PersonId,
            ContractNo = $"CT-{year}-{cnt + 1:000}",
            ContractType = old.ContractType,
            StartDate = baseStart,
            EndDate = newEnd,
            MonthlyGross = input.NewMonthlyGross is > 0 ? input.NewMonthlyGross.Value : old.MonthlyGross,
            WorkHoursPerWeek = old.WorkHoursPerWeek,
            WorkLocation = old.WorkLocation,
            Status = "فعال",
            ParentContractId = old.Id,
            TermsNote = string.IsNullOrWhiteSpace(input.TermsNote) ? $"تمدید به مدت {months} ماه پیرو قرارداد شماره {old.ContractNo}" : Cl(input.TermsNote, 600),
            // null = انتقال از قرارداد قبلی؛ رشتهٔ خالی = پاک‌شدن (Cl آن را null می‌کند)؛ مقدار جدید = جایگزینی
            GuaranteeTerms = input.GuaranteeTerms is null ? old.GuaranteeTerms : Cl(input.GuaranteeTerms, 600),
            OccupationalHealthTerms = input.OccupationalHealthTerms is null ? old.OccupationalHealthTerms : Cl(input.OccupationalHealthTerms, 600),
            SignedByEmployee = false,
            CreatedBy = ActorName
        };
        _db.HrmEmpContracts.Add(next);

        var emp = await _db.HrmEmpEmployments.Where(x => x.PersonId == old.PersonId).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (emp != null) emp.EndDate = next.EndDate;

        await _db.SaveChangesAsync(ct);
        return Ok(new { id = next.Id, contractNo = next.ContractNo, startDate = next.StartDate, endDate = next.EndDate });
    }

    public sealed record BulkRenewInput(List<int> ContractIds, int Months);

    [HttpPost("contracts/bulk-renew")]
    public async Task<IActionResult> BulkRenewContracts([FromBody] BulkRenewInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("تمدید گروهی قراردادها") is { } deny) return deny;
        if (input.ContractIds == null || input.ContractIds.Count == 0)
            return BadRequest(new { error = "حداقل یک قرارداد برای تمدید گروهی انتخاب کنید." });

        var months = Math.Clamp(input.Months, 1, 60);
        var olds = await _db.HrmEmpContracts.Where(x => input.ContractIds.Contains(x.Id)).ToListAsync(ct);
        var year = HrmPersianCalendar.CurrentYear();
        var cnt = await _db.HrmEmpContracts.CountAsync(ct);
        int renewed = 0;

        foreach (var old in olds)
        {
            cnt++;
            var baseStart = HrmPersianCalendar.Parse(old.EndDate) is { } dt
                ? HrmPersianCalendar.Format(dt.AddDays(1))
                : HrmPersianCalendar.Today();
            var newEnd = AddMonthsJalali(baseStart, months);
            old.Status = "تمدیدشده";

            _db.HrmEmpContracts.Add(new HrmEmpContract
            {
                PersonId = old.PersonId,
                ContractNo = $"CT-{year}-{cnt:000}",
                ContractType = old.ContractType,
                StartDate = baseStart,
                EndDate = newEnd,
                MonthlyGross = old.MonthlyGross,
                WorkHoursPerWeek = old.WorkHoursPerWeek,
                WorkLocation = old.WorkLocation,
                Status = "فعال",
                ParentContractId = old.Id,
                TermsNote = $"تمدید گروهی ({months} ماهه) پیرو قرارداد {old.ContractNo}",
                // در تمدید گروهی شرایط تضمین و طب کار همان شرایط قرارداد قبلی است
                GuaranteeTerms = old.GuaranteeTerms,
                OccupationalHealthTerms = old.OccupationalHealthTerms,
                SignedByEmployee = false,
                CreatedBy = ActorName
            });
            var emp = await _db.HrmEmpEmployments.Where(x => x.PersonId == old.PersonId).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
            if (emp != null) emp.EndDate = newEnd;
            renewed++;
        }

        await _db.SaveChangesAsync(ct);
        return Ok(new { renewed, months });
    }

    [HttpPut("contracts/{id:int}/sign")]
    public async Task<IActionResult> SignContract(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("ثبت امضای قرارداد") is { } deny) return deny;
        var c = await _db.HrmEmpContracts.FindAsync(new object[] { id }, ct);
        if (c == null) return NotFound(new { error = "قرارداد یافت نشد." });
        c.SignedByEmployee = true;
        c.SignedDate = HrmPersianCalendar.Today();
        await _db.SaveChangesAsync(ct);
        return Ok(new { ok = true, signedDate = c.SignedDate });
    }

    [HttpGet("contracts/{id:int}/print-data")]
    public async Task<IActionResult> PrintContract(int id, CancellationToken ct)
    {
        var c = await _db.HrmEmpContracts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound(new { error = "قرارداد یافت نشد." });
        var p = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == c.PersonId, ct);
        var contact = await _db.HrmEmpContacts.AsNoTracking().FirstOrDefaultAsync(x => x.PersonId == c.PersonId, ct);
        var emp = await _db.HrmEmpEmployments.AsNoTracking().Where(x => x.PersonId == c.PersonId).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var pos = emp?.PositionId.HasValue == true ? await _db.HrmBasePositions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == emp.PositionId.Value, ct) : null;
        var unit = emp?.OrgUnitId.HasValue == true ? await _db.HrmBaseOrgUnits.AsNoTracking().FirstOrDefaultAsync(x => x.Id == emp.OrgUnitId.Value, ct) : null;
        var branch = emp?.BranchId.HasValue == true ? await _db.HrmBaseBranches.AsNoTracking().FirstOrDefaultAsync(x => x.Id == emp.BranchId.Value, ct) : null;
        var company = emp == null ? null : await _db.HrmBaseCompanies.AsNoTracking().FirstOrDefaultAsync(x => x.Id == emp.CompanyId, ct);

        return Ok(new
        {
            company = new { name = company == null ? "—" : (string.IsNullOrWhiteSpace(company.LegalName) ? company.Name : company.LegalName),
                nationalId = company?.NationalId ?? "—", address = company?.Address ?? "—", phone = company?.Phone ?? "—" },
            person = new
            {
                code = p?.PersonnelCode ?? "—",
                fullName = p != null ? $"{p.FirstName} {p.LastName}".Trim() : "—",
                fatherName = p?.FatherName ?? "—",
                nationalId = p?.NationalId ?? "—",
                birthCertNo = p?.BirthCertNo ?? "—",
                birthDate = p?.BirthDate ?? "—",
                address = contact?.Address ?? "—",
                mobile = contact?.Mobile ?? "—",
                positionTitle = pos?.Title ?? "—",
                unitName = unit?.Name ?? "—",
                branchName = branch?.Name ?? "—"
            },
            contract = new
            {
                c.Id,
                c.ContractNo,
                c.ContractType,
                c.StartDate,
                c.EndDate,
                c.ProbationEndDate,
                c.MonthlyGross,
                c.WorkHoursPerWeek,
                c.WorkLocation,
                c.TermsNote,
                c.GuaranteeTerms,
                c.OccupationalHealthTerms,
                c.SignedByEmployee,
                c.SignedDate
            }
        });
    }

    // =========================================================================
    // 4. گواهی‌ها و مکاتبات رسمی کارگزینی (اشتغال به کار، کسر از حقوق، معرفی‌نامه)
    // =========================================================================
    [HttpGet("certificates")]
    public async Task<IActionResult> ListCertificates(CancellationToken ct)
    {
        await EnsureReadyAsync(ct);
        var pMap = await LoadPersonMapAsync(ct);
        var rows = await _db.HrmEmpCertificates.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct);
        return Ok(rows.Select(c =>
        {
            pMap.TryGetValue(c.PersonId, out var pm);
            return new
            {
                c.Id,
                c.PersonId,
                personnelCode = pm.Code ?? "—",
                personName = pm.Name ?? $"پرسنل #{c.PersonId}",
                c.LetterNo,
                c.CertType,
                c.RecipientName,
                c.IssueDate,
                c.ValidUntil,
                c.IncludeSalary,
                c.LoanAmountRial,
                c.InstallmentsCount,
                c.MonthlyDeductionRial,
                c.MonthlyGrossSnapshot,
                c.BodyNote,
                c.IssuedBy,
                c.Status
            };
        }).ToList());
    }

    public sealed record CertInput(
        int PersonId, string? CertType, string RecipientName, string? IssueDate, string? ValidUntil,
        bool IncludeSalary, decimal? LoanAmountRial, int? InstallmentsCount, decimal? MonthlyDeductionRial, string? BodyNote);

    [HttpPost("certificates")]
    public async Task<IActionResult> CreateCertificate([FromBody] CertInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("صدور گواهی رسمی") is { } deny) return deny;
        await EnsureReadyAsync(ct);
        if (string.IsNullOrWhiteSpace(input.RecipientName))
            return BadRequest(new { error = "عنوان مخاطب (مثلاً بانک یا سازمان مقصد) الزامی است." });

        var year = HrmPersianCalendar.CurrentYear();
        var today = HrmPersianCalendar.Today();
        var cnt = await _db.HrmEmpCertificates.CountAsync(ct);

        var lastDecree = await _db.HrmEmpDecrees.AsNoTracking()
            .Where(d => d.PersonId == input.PersonId && d.Status == "اجرایی")
            .OrderByDescending(d => d.EffectiveDate).ThenByDescending(d => d.Id).FirstOrDefaultAsync(ct);
        var emp = await _db.HrmEmpEmployments.AsNoTracking()
            .Where(e => e.PersonId == input.PersonId).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);

        var grossSnap = lastDecree?.TotalGross ?? (emp?.BaseSalary ?? 0m);

        var cert = new HrmEmpCertificate
        {
            PersonId = input.PersonId,
            LetterNo = $"HR-{year}-{1001 + cnt}",
            CertType = string.IsNullOrWhiteSpace(input.CertType) ? "گواهی اشتغال به کار" : Cl(input.CertType, 50)!,
            RecipientName = Cl(input.RecipientName, 180)!,
            IssueDate = string.IsNullOrWhiteSpace(input.IssueDate) ? today : Cl(input.IssueDate, 10)!,
            ValidUntil = string.IsNullOrWhiteSpace(input.ValidUntil) ? HrmPersianCalendar.Format(HrmPersianCalendar.NowIran().AddDays(30)) : Cl(input.ValidUntil, 10),
            IncludeSalary = input.IncludeSalary,
            LoanAmountRial = input.LoanAmountRial,
            InstallmentsCount = input.InstallmentsCount,
            MonthlyDeductionRial = input.MonthlyDeductionRial,
            MonthlyGrossSnapshot = grossSnap,
            BodyNote = Cl(input.BodyNote, 500),
            IssuedBy = ActorName,
            Status = "صادرشده"
        };
        _db.HrmEmpCertificates.Add(cert);
        await _db.SaveChangesAsync(ct);
        return Ok(new { id = cert.Id, letterNo = cert.LetterNo });
    }

    [HttpGet("certificates/{id:int}/print-data")]
    public async Task<IActionResult> PrintCertificate(int id, CancellationToken ct)
    {
        var cert = await _db.HrmEmpCertificates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (cert == null) return NotFound(new { error = "گواهی یافت نشد." });

        var p = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == cert.PersonId, ct);
        var emp = await _db.HrmEmpEmployments.AsNoTracking().Where(x => x.PersonId == cert.PersonId).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var pos = emp?.PositionId.HasValue == true ? await _db.HrmBasePositions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == emp.PositionId.Value, ct) : null;
        var unit = emp?.OrgUnitId.HasValue == true ? await _db.HrmBaseOrgUnits.AsNoTracking().FirstOrDefaultAsync(x => x.Id == emp.OrgUnitId.Value, ct) : null;
        var ins = await _db.HrmEmpInsurances.AsNoTracking().Where(x => x.PersonId == cert.PersonId).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var co = await GetCompanyInfoAsync(ct);

        return Ok(new
        {
            company = new { name = co.CompanyName, nationalId = co.NationalId, address = co.Address, phone = co.Phone },
            person = new
            {
                code = p?.PersonnelCode ?? "—",
                fullName = p != null ? $"{p.FirstName} {p.LastName}".Trim() : "—",
                fatherName = p?.FatherName ?? "—",
                nationalId = p?.NationalId ?? "—",
                birthCertNo = p?.BirthCertNo ?? "—",
                hireDate = emp?.HireDate ?? "—",
                contractType = emp?.ContractType ?? "رسمی / قراردادی",
                positionTitle = pos?.Title ?? "کارشناس",
                unitName = unit?.Name ?? "—",
                insuranceNo = ins?.InsuranceNo ?? "—"
            },
            cert = new
            {
                cert.Id,
                cert.LetterNo,
                cert.CertType,
                cert.RecipientName,
                cert.IssueDate,
                cert.ValidUntil,
                cert.IncludeSalary,
                cert.LoanAmountRial,
                cert.InstallmentsCount,
                cert.MonthlyDeductionRial,
                cert.MonthlyGrossSnapshot,
                cert.BodyNote,
                cert.IssuedBy
            }
        });
    }

    // =========================================================================
    // 5. تضامین / سفته و طب کار
    // =========================================================================
    [HttpGet("guarantees")]
    public async Task<IActionResult> ListGuarantees(CancellationToken ct)
    {
        await EnsureReadyAsync(ct);
        var pMap = await LoadPersonMapAsync(ct);
        var rows = await _db.HrmEmpGuarantees.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct);
        return Ok(rows.Select(g =>
        {
            pMap.TryGetValue(g.PersonId, out var pm);
            return new
            {
                g.Id,
                g.PersonId,
                personnelCode = pm.Code ?? "—",
                personName = pm.Name ?? $"پرسنل #{g.PersonId}",
                g.Kind,
                g.SerialNo,
                g.AmountRial,
                g.ReceiveDate,
                g.DueDate,
                g.GuarantorName,
                g.GuarantorPhone,
                g.VaultLocation,
                g.Status,
                g.ReturnDate,
                g.Note
            };
        }).ToList());
    }

    public sealed record GuaranteeInput(
        int PersonId, string? Kind, string SerialNo, decimal AmountRial, string? ReceiveDate,
        string? DueDate, string? GuarantorName, string? GuarantorPhone, string? VaultLocation, string? Note);

    [HttpPost("guarantees")]
    public async Task<IActionResult> CreateGuarantee([FromBody] GuaranteeInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("ثبت تضمین/سفته") is { } deny) return deny;
        await EnsureReadyAsync(ct);
        if (string.IsNullOrWhiteSpace(input.SerialNo))
            return BadRequest(new { error = "شماره سریال سفته یا چک الزامی است." });

        var g = new HrmEmpGuarantee
        {
            PersonId = input.PersonId,
            Kind = string.IsNullOrWhiteSpace(input.Kind) ? "سفته" : Cl(input.Kind, 40)!,
            SerialNo = Cl(input.SerialNo, 60)!,
            AmountRial = input.AmountRial,
            ReceiveDate = string.IsNullOrWhiteSpace(input.ReceiveDate) ? HrmPersianCalendar.Today() : Cl(input.ReceiveDate, 10)!,
            DueDate = Cl(input.DueDate, 10),
            GuarantorName = Cl(input.GuarantorName, 100),
            GuarantorPhone = Cl(input.GuarantorPhone, 25),
            VaultLocation = Cl(input.VaultLocation, 80) ?? "خزانه مرکزی کارگزینی",
            Status = "در خزانه",
            Note = Cl(input.Note, 300)
        };
        _db.HrmEmpGuarantees.Add(g);
        await _db.SaveChangesAsync(ct);
        return Ok(new { id = g.Id });
    }

    [HttpPut("guarantees/{id:int}/return")]
    public async Task<IActionResult> ReturnGuarantee(int id, CancellationToken ct)
    {
        if (await DenyWriteAsync("عودت سفته/تضمین") is { } deny) return deny;
        var g = await _db.HrmEmpGuarantees.FindAsync(new object[] { id }, ct);
        if (g == null) return NotFound(new { error = "تضمین یافت نشد." });
        g.Status = "عودت‌شده";
        g.ReturnDate = HrmPersianCalendar.Today();
        await _db.SaveChangesAsync(ct);
        return Ok(new { ok = true, returnDate = g.ReturnDate });
    }

    [HttpGet("guarantees/{id:int}/print-data")]
    public async Task<IActionResult> PrintGuarantee(int id, CancellationToken ct)
    {
        var g = await _db.HrmEmpGuarantees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (g == null) return NotFound(new { error = "تضمین یافت نشد." });
        var p = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == g.PersonId, ct);
        var co = await GetCompanyInfoAsync(ct);
        return Ok(new
        {
            company = new { name = co.CompanyName, address = co.Address, phone = co.Phone },
            person = new
            {
                code = p?.PersonnelCode ?? "—",
                fullName = p != null ? $"{p.FirstName} {p.LastName}".Trim() : "—",
                nationalId = p?.NationalId ?? "—"
            },
            guarantee = g
        });
    }

    [HttpGet("medical-exams")]
    public async Task<IActionResult> ListMedicalExams(CancellationToken ct)
    {
        await EnsureReadyAsync(ct);
        var pMap = await LoadPersonMapAsync(ct);
        var rows = await _db.HrmEmpMedicalExams.AsNoTracking().OrderByDescending(x => x.ExamDate).ThenByDescending(x => x.Id).ToListAsync(ct);
        return Ok(rows.Select(m =>
        {
            pMap.TryGetValue(m.PersonId, out var pm);
            var daysLeft = DaysUntilJalali(m.NextDueDate);
            return new
            {
                m.Id,
                m.PersonId,
                personnelCode = pm.Code ?? "—",
                personName = pm.Name ?? $"پرسنل #{m.PersonId}",
                m.ExamType,
                m.ExamDate,
                m.NextDueDate,
                daysLeft,
                m.CenterName,
                m.DoctorName,
                m.Result,
                m.Restrictions,
                m.HealthCardNo,
                m.TestsPerformed,
                m.ReferralTo,
                m.Note
            };
        }).ToList());
    }

    public sealed record MedicalInput(
        int PersonId, string? ExamType, string? ExamDate, string? NextDueDate,
        string? CenterName, string? DoctorName, string? Result, string? Restrictions, string? HealthCardNo, string? Note,
        string? TestsPerformed = null, string? ReferralTo = null);

    [HttpPost("medical-exams")]
    public async Task<IActionResult> CreateMedicalExam([FromBody] MedicalInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("ثبت معاینه طب کار") is { } deny) return deny;
        await EnsureReadyAsync(ct);

        var examDate = string.IsNullOrWhiteSpace(input.ExamDate) ? HrmPersianCalendar.Today() : Cl(input.ExamDate, 10)!;
        var nextDue = string.IsNullOrWhiteSpace(input.NextDueDate) ? AddMonthsJalali(examDate, 12) : Cl(input.NextDueDate, 10);

        var m = new HrmEmpMedicalExam
        {
            PersonId = input.PersonId,
            ExamType = string.IsNullOrWhiteSpace(input.ExamType) ? "ادواری سالانه" : Cl(input.ExamType, 40)!,
            ExamDate = examDate,
            NextDueDate = nextDue,
            CenterName = Cl(input.CenterName, 140),
            DoctorName = Cl(input.DoctorName, 100),
            Result = string.IsNullOrWhiteSpace(input.Result) ? "بلامانع" : Cl(input.Result, 30)!,
            Restrictions = Cl(input.Restrictions, 250),
            HealthCardNo = Cl(input.HealthCardNo, 50),
            TestsPerformed = Cl(input.TestsPerformed, 400),
            ReferralTo = Cl(input.ReferralTo, 250),
            Note = Cl(input.Note, 300)
        };
        _db.HrmEmpMedicalExams.Add(m);
        await _db.SaveChangesAsync(ct);
        return Ok(new { id = m.Id });
    }

    // =========================================================================
    // 6. تکمیل‌سنجی پرونده پرسنلی و گزارش نواقص (۱۰ شاخص اجباری کارگزینی)
    // =========================================================================
    [HttpGet("completeness")]
    public async Task<IActionResult> Completeness(CancellationToken ct)
    {
        await EnsureReadyAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().OrderBy(p => p.PersonnelCode).ToListAsync(ct);
        var contacts = await _db.HrmEmpContacts.AsNoTracking().ToListAsync(ct);
        var banks = await _db.HrmEmpBanks.AsNoTracking().ToListAsync(ct);
        var insurances = await _db.HrmEmpInsurances.AsNoTracking().ToListAsync(ct);
        var docs = await _db.HrmEmpDocuments.AsNoTracking().ToListAsync(ct);
        var decrees = await _db.HrmEmpDecrees.AsNoTracking().Where(d => d.Status == "اجرایی").ToListAsync(ct);
        var contracts = await _db.HrmEmpContracts.AsNoTracking().Where(c => c.Status == "فعال").ToListAsync(ct);
        var guarantees = await _db.HrmEmpGuarantees.AsNoTracking().Where(g => g.Status == "در خزانه").ToListAsync(ct);
        var exams = await _db.HrmEmpMedicalExams.AsNoTracking().ToListAsync(ct);
        var emps = await _db.HrmEmpEmployments.AsNoTracking().ToListAsync(ct);
        var units = await _db.HrmBaseOrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var contactByP = contacts.GroupBy(x => x.PersonId).ToDictionary(g => g.Key, g => g.First());
        var empByP = emps.GroupBy(x => x.PersonId).ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.Id).First());

        var rows = new List<object>();
        double sumPct = 0;

        foreach (var p in persons)
        {
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(p.PhotoDataUrl)) missing.Add("عکس پرسنلی");
            if (string.IsNullOrWhiteSpace(p.NationalId) || string.IsNullOrWhiteSpace(p.BirthDate)) missing.Add("هویت و کد ملی");
            if (!contactByP.TryGetValue(p.Id, out var c) || string.IsNullOrWhiteSpace(c.Mobile)) missing.Add("موبایل / تماس");
            if (!banks.Any(b => b.PersonId == p.Id && !string.IsNullOrWhiteSpace(b.Sheba))) missing.Add("شماره شبا");
            if (!insurances.Any(i => i.PersonId == p.Id && !string.IsNullOrWhiteSpace(i.InsuranceNo)) || string.IsNullOrWhiteSpace(p.InsuranceJobCode))
                missing.Add("بیمه / کد شغل");
            if (!contracts.Any(x => x.PersonId == p.Id && x.SignedByEmployee)) missing.Add("قرارداد امضاشده");
            if (!decrees.Any(x => x.PersonId == p.Id)) missing.Add("حکم اجرایی");
            if (!guarantees.Any(x => x.PersonId == p.Id)) missing.Add("سفته / تضمین");
            if (!exams.Any(x => x.PersonId == p.Id)) missing.Add("معاینه طب کار");
            if (!docs.Any(x => x.PersonId == p.Id && x.IsVerified)) missing.Add("مدارک تأییدشده");

            var score = (10 - missing.Count) * 10;
            sumPct += score;
            empByP.TryGetValue(p.Id, out var emp);
            var unitName = emp?.OrgUnitId.HasValue == true && units.TryGetValue(emp.OrgUnitId.Value, out var u) ? u : "—";

            rows.Add(new
            {
                personId = p.Id,
                personnelCode = p.PersonnelCode,
                personName = $"{p.FirstName} {p.LastName}".Trim(),
                unitName,
                isActive = p.IsActive,
                score,
                missingCount = missing.Count,
                missing
            });
        }

        var avg = persons.Count > 0 ? Math.Round(sumPct / persons.Count, 1) : 0;
        return Ok(new { averageScore = avg, totalPersons = persons.Count, items = rows });
    }

    // =========================================================================
    // 7. آپلود عکس پرسنلی، آپلود اسکن مدرک، و ذخیره مشخصات قانونی/بیمه‌ای ایران
    // =========================================================================
    public sealed record PhotoUploadInput(string PhotoDataUrl);

    [HttpPost("persons/{id:int}/photo")]
    public async Task<IActionResult> UploadPhoto(int id, [FromBody] PhotoUploadInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("آپلود عکس پرسنلی") is { } deny) return deny;
        await EnsureReadyAsync(ct);
        var p = await _db.HrmEmpPersons.FindAsync(new object[] { id }, ct);
        if (p == null) return NotFound(new { error = "پرسنل یافت نشد." });

        if (string.IsNullOrWhiteSpace(input.PhotoDataUrl) || !input.PhotoDataUrl.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { error = "فرمت تصویر نامعتبر است (PNG/JPG/WebP مجاز است)." });
        if (input.PhotoDataUrl.Length > 2_200_000)
            return BadRequest(new { error = "حجم عکس پرسنلی بیش از حد مجاز (۱.۵ مگابایت) است." });

        p.PhotoDataUrl = input.PhotoDataUrl;
        await _db.SaveChangesAsync(ct);
        return Ok(new { ok = true });
    }

    public sealed record LegalProfileInput(
        string? InsuranceJobCode, string? InsuranceJobTitle, string? WorkshopCode,
        string? TaxExemptionType, string? BloodGroup, string? UniformSize,
        string? DrivingLicenseNo, string? PassportNo);

    [HttpGet("persons/{id:int}/legal-profile")]
    public async Task<IActionResult> GetLegalProfile(int id, CancellationToken ct)
    {
        await EnsureReadyAsync(ct);
        var p = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p == null) return NotFound(new { error = "پرسنل یافت نشد." });
        return Ok(new
        {
            p.Id,
            p.PhotoDataUrl,
            p.InsuranceJobCode,
            p.InsuranceJobTitle,
            p.WorkshopCode,
            p.TaxExemptionType,
            p.BloodGroup,
            p.UniformSize,
            p.DrivingLicenseNo,
            p.PassportNo
        });
    }

    [HttpPut("persons/{id:int}/legal-profile")]
    public async Task<IActionResult> SaveLegalProfile(int id, [FromBody] LegalProfileInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("ویرایش مشخصات بیمه‌ای و تکمیلی پرسنل") is { } deny) return deny;
        await EnsureReadyAsync(ct);
        var p = await _db.HrmEmpPersons.FindAsync(new object[] { id }, ct);
        if (p == null) return NotFound(new { error = "پرسنل یافت نشد." });

        p.InsuranceJobCode = Cl(input.InsuranceJobCode, 12);
        p.InsuranceJobTitle = Cl(input.InsuranceJobTitle, 100);
        p.WorkshopCode = Cl(input.WorkshopCode, 20);
        p.TaxExemptionType = Cl(input.TaxExemptionType, 60);
        p.BloodGroup = Cl(input.BloodGroup, 10);
        p.UniformSize = Cl(input.UniformSize, 20);
        p.DrivingLicenseNo = Cl(input.DrivingLicenseNo, 30);
        p.PassportNo = Cl(input.PassportNo, 30);
        await _db.SaveChangesAsync(ct);
        return Ok(new { ok = true });
    }

    public sealed record DocScanUploadInput(
        string DocType, string Title, string? DocNo, string? IssueDate, string? ExpireDate,
        string FileName, string FileDataUrl, string? MimeType, int? FileSizeKb, bool IsVerified);

    [HttpPost("persons/{id:int}/documents/upload")]
    public async Task<IActionResult> UploadDocumentScan(int id, [FromBody] DocScanUploadInput input, CancellationToken ct)
    {
        if (await DenyWriteAsync("آپلود اسکن مدرک پرسنلی") is { } deny) return deny;
        await EnsureReadyAsync(ct);
        var p = await _db.HrmEmpPersons.FindAsync(new object[] { id }, ct);
        if (p == null) return NotFound(new { error = "پرسنل یافت نشد." });

        if (string.IsNullOrWhiteSpace(input.FileDataUrl) || input.FileDataUrl.Length > 4_500_000)
            return BadRequest(new { error = "حجم فایل اسکن باید کمتر از ۳ مگابایت باشد." });

        var doc = new HrmEmpDocument
        {
            PersonId = id,
            DocType = Cl(input.DocType, 60) ?? "سایر مدارک",
            Title = Cl(input.Title, 160) ?? Cl(input.FileName, 160) ?? "مدرک پرسنلی",
            DocNo = Cl(input.DocNo, 40),
            IssueDate = Cl(input.IssueDate, 10),
            ExpireDate = Cl(input.ExpireDate, 10),
            FilePath = Cl(input.FileName, 300),
            FileDataUrl = input.FileDataUrl,
            MimeType = Cl(input.MimeType, 60),
            FileSizeKb = input.FileSizeKb,
            IsVerified = input.IsVerified,
            VerifiedBy = input.IsVerified ? ActorName : null
        };
        _db.HrmEmpDocuments.Add(doc);
        await _db.SaveChangesAsync(ct);
        return Ok(new { id = doc.Id });
    }

    [HttpGet("documents/{docId:int}/file")]
    public async Task<IActionResult> GetDocumentFile(int docId, CancellationToken ct)
    {
        var doc = await _db.HrmEmpDocuments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == docId, ct);
        if (doc == null || string.IsNullOrWhiteSpace(doc.FileDataUrl))
            return NotFound(new { error = "فایل اسکن برای این مدرک ثبت نشده است." });
        return Ok(new { doc.Id, doc.Title, fileName = doc.FilePath, doc.MimeType, doc.FileSizeKb, doc.FileDataUrl });
    }

    // =========================================================================
    // 8. خروجی اکسل رسمی RTL (بانک پرسنلی + احکام + نواقص پرونده)
    // =========================================================================
    [HttpGet("export/personnel-xlsx")]
    public async Task<IActionResult> ExportPersonnelExcel(CancellationToken ct)
    {
        await EnsureReadyAsync(ct);
        var persons = await _db.HrmEmpPersons.AsNoTracking().OrderBy(p => p.PersonnelCode).ToListAsync(ct);
        var emps = await _db.HrmEmpEmployments.AsNoTracking().ToListAsync(ct);
        var contacts = await _db.HrmEmpContacts.AsNoTracking().ToListAsync(ct);
        var banks = await _db.HrmEmpBanks.AsNoTracking().ToListAsync(ct);
        var insList = await _db.HrmEmpInsurances.AsNoTracking().ToListAsync(ct);
        var decrees = await _db.HrmEmpDecrees.AsNoTracking().Where(d => d.Status == "اجرایی").ToListAsync(ct);
        var units = await _db.HrmBaseOrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var positions = await _db.HrmBasePositions.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Title, ct);

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("بانک جامع پرسنل");
        ws.RightToLeft = true;

        var headers = new[]
        {
            "کد پرسنلی", "نام و نام خانوادگی", "کد ملی", "واحد سازمانی", "پست سازمانی",
            "وضعیت", "تاریخ استخدام", "موبایل", "شماره شبا", "شماره بیمه",
            "کد شغل بیمه‌ای", "معافیت مالیاتی", "حقوق پایه (ریال)", "جمع حکم اجرایی (ریال)"
        };
        for (var i = 0; i < headers.Length; i++)
        {
            var cell = ws.Cell(1, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1e1b4b");
            cell.Style.Font.FontColor = XLColor.White;
        }

        var r = 2;
        foreach (var p in persons)
        {
            var emp = emps.Where(x => x.PersonId == p.Id).OrderByDescending(x => x.Id).FirstOrDefault();
            var con = contacts.FirstOrDefault(x => x.PersonId == p.Id);
            var bnk = banks.FirstOrDefault(x => x.PersonId == p.Id && x.IsPrimary) ?? banks.FirstOrDefault(x => x.PersonId == p.Id);
            var ins = insList.FirstOrDefault(x => x.PersonId == p.Id);
            var dec = decrees.Where(x => x.PersonId == p.Id).OrderByDescending(x => x.EffectiveDate).FirstOrDefault();

            ws.Cell(r, 1).Value = p.PersonnelCode;
            ws.Cell(r, 2).Value = $"{p.FirstName} {p.LastName}".Trim();
            ws.Cell(r, 3).Value = p.NationalId;
            ws.Cell(r, 4).Value = emp?.OrgUnitId.HasValue == true && units.TryGetValue(emp.OrgUnitId.Value, out var u) ? u : "—";
            ws.Cell(r, 5).Value = emp?.PositionId.HasValue == true && positions.TryGetValue(emp.PositionId.Value, out var pos) ? pos : "—";
            ws.Cell(r, 6).Value = emp?.Status ?? (p.IsActive ? "فعال" : "غیرفعال");
            ws.Cell(r, 7).Value = emp?.HireDate ?? "—";
            ws.Cell(r, 8).Value = con?.Mobile ?? "—";
            ws.Cell(r, 9).Value = bnk?.Sheba ?? "—";
            ws.Cell(r, 10).Value = ins?.InsuranceNo ?? "—";
            ws.Cell(r, 11).Value = p.InsuranceJobCode ?? "—";
            ws.Cell(r, 12).Value = p.TaxExemptionType ?? "ندارد";
            ws.Cell(r, 13).Value = (double)(dec?.BaseSalary ?? emp?.BaseSalary ?? 0m);
            ws.Cell(r, 13).Style.NumberFormat.Format = "#,##0";
            ws.Cell(r, 14).Value = (double)(dec?.TotalGross ?? 0m);
            ws.Cell(r, 14).Style.NumberFormat.Format = "#,##0";
            r++;
        }
        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        var fname = $"HRM-Personnel-Master-{HrmPersianCalendar.Today().Replace("/", "-")}.xlsx";
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fname);
    }
}
