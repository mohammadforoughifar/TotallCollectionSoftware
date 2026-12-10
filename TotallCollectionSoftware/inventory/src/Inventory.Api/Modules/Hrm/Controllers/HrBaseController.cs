using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// فاز ۱ منابع انسانی — پایه و سازمان (جدول‌های Hrm_BAS_*).
/// خواندن کامل + ساخت/ویرایش واحد سازمانی و فرهنگ داده‌ها.
/// </summary>
[ApiController]
[Route("api/hrm/[controller]")]
public class HrBaseController : HrmControllerBase
{
    private const string Mod = HrmModule;
    public HrBaseController(HrmDbContext db, AppDbContext rbacDb) : base(db, rbacDb) { }

    /// <summary>خلاصهٔ شاخص‌های فاز ۱ — برای کارت داشبورد</summary>
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var calendarDays = await _db.HrmBaseCalendarDays.CountAsync(ct);
        var workDays = await _db.HrmBaseCalendarDays.CountAsync(x => x.IsWorkday, ct);
        var holidays = await _db.HrmBaseCalendarDays.CountAsync(x => x.IsHoliday, ct);
        return Ok(new
        {
            companies = await _db.HrmBaseCompanies.CountAsync(ct),
            branches = await _db.HrmBaseBranches.CountAsync(ct),
            orgUnits = await _db.HrmBaseOrgUnits.CountAsync(ct),
            positions = await _db.HrmBasePositions.CountAsync(ct),
            grades = await _db.HrmBaseGrades.CountAsync(ct),
            lookups = await _db.HrmBaseLookups.CountAsync(ct),
            calendarDays,
            workDays,
            holidays
        });
    }

    [HttpGet("companies")]
    public async Task<IActionResult> Companies(CancellationToken ct) =>
        Ok(await _db.HrmBaseCompanies.AsNoTracking().OrderBy(x => x.Code)
            .Select(x => new
            {
                x.Id, x.Code, x.Name, x.LegalName, x.NationalId, x.RegistrationNo, x.EconomicCode,
                x.Phone, x.Address, x.IsActive
            }).ToListAsync(ct));

    [HttpGet("branches")]
    public async Task<IActionResult> Branches(CancellationToken ct)
    {
        var query = _db.HrmBaseBranches.AsNoTracking().AsQueryable();
        if (!User.IsInRole("Admin")) query = query.Where(x => AllowedBranchIds.Contains(x.Id));
        return Ok(await query.OrderBy(x => x.Code)
            .Select(x => new { x.Id, x.CompanyId, x.Code, x.Name, x.City, x.Address, x.IsActive }).ToListAsync(ct));
    }

    /// <summary>درخت واحدهای سازمانی</summary>
    [HttpGet("org-units")]
    public async Task<IActionResult> OrgUnits(CancellationToken ct)
    {
        var rows = await _db.HrmBaseOrgUnits.AsNoTracking().OrderBy(x => x.LevelNo).ThenBy(x => x.Code)
            .Select(x => new { x.Id, x.ParentId, x.Code, x.Name, x.LevelNo, x.ManagerName, x.CostCenter, x.IsActive })
            .ToListAsync(ct);

        var positionsPerUnit = await _db.HrmBasePositions.AsNoTracking()
            .Where(p => p.OrgUnitId != null)
            .GroupBy(p => p.OrgUnitId!.Value)
            .Select(g => new { UnitId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UnitId, x => x.Count, ct);

        return Ok(rows.Select(u => new
        {
            u.Id, u.ParentId, u.Code, u.Name, u.LevelNo, u.ManagerName, u.CostCenter, u.IsActive,
            positionCount = positionsPerUnit.TryGetValue(u.Id, out var c) ? c : 0
        }));
    }

    [HttpGet("positions")]
    public async Task<IActionResult> Positions(CancellationToken ct) =>
        Ok(await _db.HrmBasePositions.AsNoTracking().OrderBy(x => x.Code)
            .Select(p => new
            {
                p.Id, p.Code, p.Title, p.LevelNo, p.MinSalary, p.MaxSalary, p.IsManagerial, p.IsActive, p.OrgUnitId, p.GradeId,
                unitName = _db.HrmBaseOrgUnits.Where(u => u.Id == p.OrgUnitId).Select(u => u.Name).FirstOrDefault(),
                gradeTitle = _db.HrmBaseGrades.Where(g => g.Id == p.GradeId).Select(g => g.Title).FirstOrDefault()
            }).ToListAsync(ct));

    [HttpGet("grades")]
    public async Task<IActionResult> Grades(CancellationToken ct) =>
        Ok(await _db.HrmBaseGrades.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct));

    [HttpGet("lookups")]
    public async Task<IActionResult> Lookups([FromQuery] string? category, CancellationToken ct)
    {
        var q = _db.HrmBaseLookups.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(category)) q = q.Where(x => x.Category == category);
        return Ok(await q.OrderBy(x => x.Category).ThenBy(x => x.SortNo)
            .Select(x => new { x.Id, x.Category, x.Code, x.Title, x.SortNo, x.IsActive }).ToListAsync(ct));
    }

    /// <summary>
    /// تقویم کامل سال — تمام ۱۲ ماه با پرچم هر روز.
    /// اگر سال تازه باشد، روزهایش خودکار ساخته می‌شوند (رفع باگ «سال جدید تقویم نداشت»).
    /// </summary>
    [HttpGet("calendar")]
    public async Task<IActionResult> Calendar([FromQuery] short year, CancellationToken ct)
    {
        if (year == 0) year = (short)DateTime.Now.Year;
        await HrCalendarEngine.EnsureYearAsync(_db, year, ct);
        await HrCalendarEngine.ReplayRecurringAsync(_db, year, ct);
        await HrCalendarEngine.RecalcYearAsync(_db, year, ct);

        var days = await _db.HrmBaseCalendarDays.AsNoTracking()
            .Where(x => x.Year == year).OrderBy(x => x.MonthNo).ThenBy(x => x.DayNo)
            .ToListAsync(ct);
        var setting = await _db.HrmBaseCalendarSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Year == year, ct);
        var holidays = await _db.HrmBaseHolidays.AsNoTracking()
            .Where(x => x.Year == year).OrderBy(x => x.MonthNo).ThenBy(x => x.DayNo)
            .Select(x => new { x.Id, x.MonthNo, x.DayNo, x.Title, x.Kind, x.IsRecurring })
            .ToListAsync(ct);

        return Ok(new
        {
            year,
            setting,
            monthLengths = Enumerable.Range(1, 12).Select(m => new { month = m, length = (int)HrCalendarEngine.MonthLength(year, m) }),
            workDays = days.Count(d => d.IsWorkday),
            holidays = days.Count(d => d.IsHoliday),
            extraWorkDays = days.Count(d => d.DayKind == "EXTRAWORK"),
            days = days.Select(d => new
            {
                d.MonthNo, d.DayNo, d.WeekDay, d.IsHoliday, d.IsWorkday,
                d.DayKind, d.Note, d.IsManual
            }),
            holidayList = holidays
        });
    }

    [HttpGet("holidays")]
    public async Task<IActionResult> Holidays([FromQuery] short year, CancellationToken ct)
    {
        if (year == 0) year = (short)DateTime.Now.Year;
        return Ok(await _db.HrmBaseHolidays.AsNoTracking().Where(x => x.Year == year)
            .OrderBy(x => x.MonthNo).ThenBy(x => x.DayNo)
            .Select(x => new { x.Id, x.MonthNo, x.DayNo, x.Title, x.Kind, x.IsRecurring }).ToListAsync(ct));
    }

    /// <summary>پرکردن یک‌کلیکی تعطیلات رسمی ایران برای سال — موارد موجود دست نمی‌خورند.</summary>
    [HttpPost("holidays/preset/{year:int}")]
    public async Task<IActionResult> ApplyPreset(short year, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Create") is { } f) return f;
        await HrCalendarEngine.EnsureYearAsync(_db, year, ct);

        var existing = (await _db.HrmBaseHolidays.AsNoTracking().Where(x => x.Year == year)
                .Select(x => new { x.MonthNo, x.DayNo, x.Title }).ToListAsync(ct))
            .Select(x => $"{(int)x.MonthNo}-{(int)x.DayNo}-{x.Title}")
            .ToHashSet();

        var added = 0;
        foreach (var h in HrCalendarEngine.IranOfficialHolidays())
        {
            if (h.Day > HrCalendarEngine.MonthLength(year, h.Month)) continue;
            var key = $"{(int)h.Month}-{(int)h.Day}-{h.Title}";
            if (existing.Contains(key)) continue;
            _db.HrmBaseHolidays.Add(new HrmBaseHoliday
            {
                Year = year, MonthNo = h.Month, DayNo = h.Day,
                Title = h.Title, Kind = h.Kind, IsRecurring = h.Recurring
            });
            existing.Add(key);
            added++;
        }
        if (added > 0) await _db.SaveChangesAsync(ct);
        await HrCalendarEngine.RecalcYearAsync(_db, year, ct);
        return Ok(new { year, added });
    }

    /// <summary>
    /// ثبت تعطیلی — با پشتیبانی بازه (از روز تا روز).
    /// رفع باگ‌ها: تکرارشونده در سال‌های بعد بازپخش می‌شود، طول ماه اعتبارسنجی می‌شود،
    /// و روزهای بازه یک‌جا ثبت می‌شوند.
    /// </summary>
    [HttpPost("holidays")]
    public async Task<IActionResult> CreateHoliday([FromBody] HolidayInput input, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Create") is { } f) return f;

        string title;
        try { title = Cl(Req(input.Title, "عنوان تعطیلی"), 120)!; }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }

        // اعتبارسنجی طول واقعی ماه
        var monthLen = HrCalendarEngine.MonthLength(input.Year, input.MonthNo);
        if (input.MonthNo is < 1 or > 12 || input.DayNo < 1 || input.DayNo > monthLen)
            return BadRequest(new { message = $"تاریخ وارد‌شده معتبر نیست. ماه {input.MonthNo} سال {input.Year} فقط {monthLen} روز دارد." });

        var toDay = input.ToDayNo is > 0 ? input.ToDayNo : input.DayNo;
        if (toDay < input.DayNo || toDay > monthLen)
            return BadRequest(new { message = "بازهٔ تاریخ معتبر نیست." });

        await HrCalendarEngine.EnsureYearAsync(_db, input.Year, ct);

        var kind = Cl(input.Kind, 20) ?? "ملی";
        var existing = (await _db.HrmBaseHolidays.AsNoTracking()
                .Where(x => x.Year == input.Year && x.MonthNo == input.MonthNo
                            && x.DayNo >= input.DayNo && x.DayNo <= toDay)
                .Select(x => x.DayNo).ToListAsync(ct))
            .ToHashSet();

        var created = new List<int>();
        for (var d = input.DayNo; d <= toDay; d++)
        {
            if (existing.Contains(d)) continue;
            var e = new HrmBaseHoliday
            {
                Year = input.Year, MonthNo = input.MonthNo, DayNo = d,
                Title = title, Kind = kind, IsRecurring = input.IsRecurring
            };
            _db.HrmBaseHolidays.Add(e);
            await _db.SaveChangesAsync(ct);      // برای گرفتن Id
            created.Add(e.Id);
        }

        if (created.Count == 0)
            return Conflict(new { message = "این بازه قبلاً ثبت شده است." });

        // بازپخش تکرارشونده در سال‌های دیگر (وقتی «هر سال» انتخاب شده)
        if (input.IsRecurring)
        {
            foreach (var y in new[] { input.Year + 1, input.Year + 2 })
                await HrCalendarEngine.ReplayRecurringAsync(_db, y, ct);
        }

        await HrCalendarEngine.RecalcYearAsync(_db, input.Year, ct);
        if (input.IsRecurring)
        {
            foreach (var y in new[] { input.Year + 1, input.Year + 2 })
                await HrCalendarEngine.RecalcYearAsync(_db, y, ct);
        }

        return StatusCode(StatusCodes.Status201Created, new { year = input.Year, created = created.Count, message = "تعطیلی ثبت شد." });
    }

    [HttpPut("holidays/{id:int}")]
    public async Task<IActionResult> UpdateHoliday(int id, [FromBody] HolidayInput input, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Update") is { } f) return f;
        var e = await _db.HrmBaseHolidays.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e == null) return NotFound(new { message = "تعطیلی پیدا نشد." });

        var title = Cl(input.Title, 120);
        var monthLen = HrCalendarEngine.MonthLength(e.Year, input.MonthNo >= 1 && input.MonthNo <= 12 ? input.MonthNo : e.MonthNo);
        if (input.MonthNo is >= 1 and <= 12 && input.DayNo >= 1 && input.DayNo <= monthLen)
        {
            e.MonthNo = input.MonthNo;
            e.DayNo = input.DayNo;
        }
        if (title != null) e.Title = title;
        e.Kind = Cl(input.Kind, 20) ?? e.Kind;
        e.IsRecurring = input.IsRecurring;

        await _db.SaveChangesAsync(ct);
        await HrCalendarEngine.RecalcYearAsync(_db, e.Year, ct);
        return Ok(new { e.Id, e.Title });
    }

    [HttpDelete("holidays/{id:int}")]
    public async Task<IActionResult> DeleteHoliday(int id, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Delete") is { } f) return f;
        var e = await _db.HrmBaseHolidays.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e == null) return NotFound();
        var year = e.Year;
        _db.HrmBaseHolidays.Remove(e);
        await _db.SaveChangesAsync(ct);
        await HrCalendarEngine.RecalcYearAsync(_db, year, ct);
        return Ok(new { deleted = id });
    }

    /// <summary>
    /// تغییر وضعیت یک روز به‌صورت دستی — «روز کاری استثنایی» یا «تعطیل».
    /// رفع باگ: قبلاً راهی برای کاری‌کردن یک روز تعطیل وجود نداشت.
    /// </summary>
    [HttpPut("calendar-day")]
    public async Task<IActionResult> SetDayState([FromBody] DayStateInput input, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Update") is { } f) return f;

        await HrCalendarEngine.EnsureYearAsync(_db, input.Year, ct);
        var d = await _db.HrmBaseCalendarDays
            .FirstOrDefaultAsync(x => x.Year == input.Year && x.MonthNo == input.MonthNo && x.DayNo == input.DayNo, ct);
        if (d == null) return NotFound(new { message = "روز پیدا نشد." });

        var mode = (input.Mode ?? "").Trim().ToUpperInvariant();

        if (mode == "RESET")
        {
            // برگشت به حالت خودکار (حذف ثبت دستی)
            d.IsManual = false;
            var kindNow = d.DayKind == "EXTRAWORK" ? null : d.DayKind;
            d.DayKind = kindNow;
            await _db.SaveChangesAsync(ct);
        }
        else
        {
            var isWork = mode == "WORK";
            d.IsManual = true;
            d.IsHoliday = !isWork;
            d.IsWorkday = isWork;
            d.DayKind = isWork ? "EXTRAWORK" : (string.IsNullOrWhiteSpace(input.Kind) ? "COMPANY" : HrCalendarEngine.KindToCode(input.Kind));
            var note = Cl(input.Note, 120);
            d.Note = note;
            await _db.SaveChangesAsync(ct);
        }

        await HrCalendarEngine.RecalcYearAsync(_db, input.Year, ct);

        var fresh = await _db.HrmBaseCalendarDays.AsNoTracking()
            .FirstAsync(x => x.Year == input.Year && x.MonthNo == input.MonthNo && x.DayNo == input.DayNo, ct);
        return Ok(new { fresh.MonthNo, fresh.DayNo, fresh.IsHoliday, fresh.IsWorkday, fresh.DayKind, fresh.Note, fresh.IsManual });
    }

    /// <summary>بازمحاسبهٔ کامل یک سال — پس از تغییر روزهای کاری هفته یا برای ترمیم.</summary>
    [HttpPost("calendar/recalc/{year:int}")]
    public async Task<IActionResult> RecalcYear(short year, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Update") is { } f) return f;
        var added = await HrCalendarEngine.EnsureYearAsync(_db, year, ct);
        var replayed = await HrCalendarEngine.ReplayRecurringAsync(_db, year, ct);
        var changed = await HrCalendarEngine.RecalcYearAsync(_db, year, ct);
        return Ok(new { year, added, replayed, changed });
    }

    public sealed record DayStateInput(short Year, byte MonthNo, byte DayNo, string? Mode, string? Kind, string? Note);

    /// <summary>ورودی ثبت/ویرایش تعطیلی — <c>ToDayNo</c> برای ثبت بازه‌ای است.</summary>
    public sealed record HolidayInput(short Year, byte MonthNo, byte DayNo, byte? ToDayNo, string? Title, string? Kind, bool IsRecurring);

    public sealed record OrgUnitInput(int CompanyId, int? ParentId, string Code, string Name,
        byte LevelNo, string? ManagerName, string? CostCenter);

    /// <summary>ساخت واحد سازمانی — کد یکتا در همان شرکت</summary>
    [HttpPost("org-units")]
    public async Task<IActionResult> CreateOrgUnit([FromBody] OrgUnitInput input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.Name))
            return BadRequest("کد و عنوان واحد الزامی است.");
        if (await _db.HrmBaseOrgUnits.AnyAsync(x => x.CompanyId == input.CompanyId && x.Code == input.Code, ct))
            return Conflict("این کد واحد قبلاً ثبت شده است.");

        var entity = new HrmBaseOrgUnit
        {
            CompanyId = input.CompanyId, ParentId = input.ParentId, Code = input.Code.Trim(),
            Name = input.Name.Trim(), LevelNo = input.LevelNo,
            ManagerName = input.ManagerName, CostCenter = input.CostCenter, IsActive = true
        };
        _db.HrmBaseOrgUnits.Add(entity);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { entity.Id, entity.Code });
    }

    /// <summary>ویرایش عنوان/مدیر/مرکز هزینه — کد تغییر نمی‌کند</summary>
    [HttpPut("org-units/{id:int}")]
    public async Task<IActionResult> UpdateOrgUnit(int id, [FromBody] OrgUnitInput input, CancellationToken ct)
    {
        var entity = await _db.HrmBaseOrgUnits.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (entity == null) return NotFound();
        entity.Name = input.Name?.Trim() ?? entity.Name;
        entity.ManagerName = input.ManagerName;
        entity.CostCenter = input.CostCenter;
        await _db.SaveChangesAsync(ct);
        return Ok(new { entity.Id, entity.Name, entity.ManagerName, entity.CostCenter });
    }

    /// <summary>تعطیلات سال آینده از سال جاری کپی می‌شود (تعطیلات تکرارشونده)</summary>
    [HttpPost("holidays/carry/{fromYear:int}/{toYear:int}")]
    public async Task<IActionResult> CarryHolidays(int fromYear, int toYear, CancellationToken ct)
    {
        var recurring = await _db.HrmBaseHolidays.AsNoTracking()
            .Where(x => x.Year == fromYear && x.IsRecurring).ToListAsync(ct);
        var existing = await _db.HrmBaseHolidays.Where(x => x.Year == toYear)
            .Select(x => new { x.MonthNo, x.DayNo, x.Title }).ToListAsync(ct);

        var added = 0;
        foreach (var h in recurring)
        {
            if (existing.Any(e => e.MonthNo == h.MonthNo && e.DayNo == h.DayNo && e.Title == h.Title)) continue;
            _db.HrmBaseHolidays.Add(new HrmBaseHoliday
            {
                Year = (short)toYear, MonthNo = h.MonthNo, DayNo = h.DayNo,
                Title = h.Title, Kind = h.Kind, IsRecurring = true
            });
            added++;
        }
        if (added > 0) await _db.SaveChangesAsync(ct);
        return Ok(new { fromYear, toYear, carried = added });
    }

    // ==================== نوشتن (ورود داده) ====================
    // همهٔ اکشن‌های زیر با مجوز ماژول HrMain محافظت می‌شوند:
    //   Read  → فقط مشاهده | Create/Update/Delete → تغییر | Manage → همه‌چیز

    /// <summary>کوتاه‌کردن امن مقدار به طول ستون (جلوگیری از خطای Truncation در SQL Server)</summary>
    private static string? Cl(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        return v.Length <= max ? v : v[..max];
    }

    private static string Req(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"{field} الزامی است.");
        return value.Trim();
    }

    public sealed record CompanyInput(string? Name, string? LegalName, string? NationalId, string? RegistrationNo,
        string? EconomicCode, string? Phone, string? Address, bool IsActive);

    /// <summary>ویرایش پروفایل شرکت</summary>
    [HttpPut("companies/{id:int}")]
    public async Task<IActionResult> UpdateCompany(int id, [FromBody] CompanyInput input, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Update") is { } f) return f;
        var e = await _db.HrmBaseCompanies.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e == null) return NotFound(new { message = "شرکت پیدا نشد." });

        var name = Cl(input.Name, 120);
        if (name != null) e.Name = name;
        e.LegalName = Cl(input.LegalName, 160);
        e.NationalId = Cl(input.NationalId, 20);
        e.RegistrationNo = Cl(input.RegistrationNo, 20);
        e.EconomicCode = Cl(input.EconomicCode, 20);
        e.Phone = Cl(input.Phone, 30);
        e.Address = Cl(input.Address, 300);
        e.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { e.Id, e.Code, e.Name });
    }

    public sealed record BranchInput(int CompanyId, string? Code, string? Name, string? City, string? Address, bool IsActive);

    [HttpPost("branches")]
    public async Task<IActionResult> CreateBranch([FromBody] BranchInput input, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Create") is { } f) return f;
        string code, name;
        try { code = Cl(Req(input.Code, "کد شعبه"), 20)!; name = Cl(Req(input.Name, "عنوان شعبه"), 120)!; }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }

        if (!await _db.HrmBaseCompanies.AnyAsync(x => x.Id == input.CompanyId, ct))
            return BadRequest(new { message = "شرکت انتخاب‌شده معتبر نیست." });
        if (await _db.HrmBaseBranches.AnyAsync(x => x.CompanyId == input.CompanyId && x.Code == code, ct))
            return Conflict(new { message = "این کد شعبه در همین شرکت قبلاً ثبت شده است." });

        var e = new HrmBaseBranch
        {
            CompanyId = input.CompanyId, Code = code, Name = name,
            City = Cl(input.City, 60), Address = Cl(input.Address, 300), IsActive = input.IsActive
        };
        _db.HrmBaseBranches.Add(e);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { e.Id, e.Code, e.Name });
    }

    [HttpPut("branches/{id:int}")]
    public async Task<IActionResult> UpdateBranch(int id, [FromBody] BranchInput input, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Update") is { } f) return f;
        var e = await _db.HrmBaseBranches.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e == null) return NotFound(new { message = "شعبه پیدا نشد." });

        var code = Cl(input.Code, 20);
        if (code != null && code != e.Code)
        {
            if (await _db.HrmBaseBranches.AnyAsync(x => x.CompanyId == e.CompanyId && x.Code == code && x.Id != id, ct))
                return Conflict(new { message = "این کد شعبه در همین شرکت قبلاً ثبت شده است." });
            e.Code = code;
        }
        var name = Cl(input.Name, 120);
        if (name != null) e.Name = name;
        e.City = Cl(input.City, 60);
        e.Address = Cl(input.Address, 300);
        e.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { e.Id, e.Code, e.Name });
    }

    [HttpDelete("branches/{id:int}")]
    public async Task<IActionResult> DeleteBranch(int id, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Delete") is { } f) return f;
        var e = await _db.HrmBaseBranches.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e == null) return NotFound();
        if (await _db.HrmEmpEmployments.AnyAsync(x => x.BranchId == id, ct))
            return Conflict(new { message = "این شعبه در پروندهٔ پرسنل استفاده شده است؛ به‌جای حذف غیرفعالش کنید." });
        _db.HrmBaseBranches.Remove(e);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    [HttpDelete("org-units/{id:int}")]
    public async Task<IActionResult> DeleteOrgUnit(int id, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Delete") is { } f) return f;
        var e = await _db.HrmBaseOrgUnits.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e == null) return NotFound();
        if (await _db.HrmBaseOrgUnits.AnyAsync(x => x.ParentId == id, ct))
            return Conflict(new { message = "این واحد زیرمجموعه دارد؛ اول واحدهای فرزند را جابه‌جا یا حذف کنید." });
        if (await _db.HrmBasePositions.AnyAsync(x => x.OrgUnitId == id, ct))
            return Conflict(new { message = "برای این واحد پست سازمانی تعریف شده است؛ اول پست‌ها را جابه‌جا کنید." });
        if (await _db.HrmEmpEmployments.AnyAsync(x => x.OrgUnitId == id, ct))
            return Conflict(new { message = "این واحد در پروندهٔ پرسنل استفاده شده است؛ به‌جای حذف غیرفعالش کنید." });
        _db.HrmBaseOrgUnits.Remove(e);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    public sealed record PositionInput(int? OrgUnitId, int? GradeId, string? Code, string? Title, byte LevelNo,
        long? MinSalary, long? MaxSalary, bool IsManagerial, bool IsActive);

    [HttpPost("positions")]
    public async Task<IActionResult> CreatePosition([FromBody] PositionInput input, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Create") is { } f) return f;
        string code, title;
        try { code = Cl(Req(input.Code, "کد پست"), 20)!; title = Cl(Req(input.Title, "عنوان پست"), 120)!; }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }

        if (await _db.HrmBasePositions.AnyAsync(x => x.Code == code, ct))
            return Conflict(new { message = "این کد پست قبلاً ثبت شده است." });
        if (input.MinSalary is > 0 && input.MaxSalary is > 0 && input.MaxSalary < input.MinSalary)
            return BadRequest(new { message = "حداکثر حقوق نمی‌تواند از حداقل کمتر باشد." });

        var e = new HrmBasePosition
        {
            OrgUnitId = input.OrgUnitId, GradeId = input.GradeId, Code = code, Title = title,
            LevelNo = input.LevelNo == 0 ? (byte)1 : input.LevelNo,
            MinSalary = input.MinSalary, MaxSalary = input.MaxSalary,
            IsManagerial = input.IsManagerial, IsActive = input.IsActive
        };
        _db.HrmBasePositions.Add(e);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { e.Id, e.Code, e.Title });
    }

    [HttpPut("positions/{id:int}")]
    public async Task<IActionResult> UpdatePosition(int id, [FromBody] PositionInput input, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Update") is { } f) return f;
        var e = await _db.HrmBasePositions.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e == null) return NotFound(new { message = "پست پیدا نشد." });
        if (input.MinSalary is > 0 && input.MaxSalary is > 0 && input.MaxSalary < input.MinSalary)
            return BadRequest(new { message = "حداکثر حقوق نمی‌تواند از حداقل کمتر باشد." });

        var code = Cl(input.Code, 20);
        if (code != null && code != e.Code)
        {
            if (await _db.HrmBasePositions.AnyAsync(x => x.Code == code && x.Id != id, ct))
                return Conflict(new { message = "این کد پست قبلاً ثبت شده است." });
            e.Code = code;
        }
        var title = Cl(input.Title, 120);
        if (title != null) e.Title = title;
        e.OrgUnitId = input.OrgUnitId;
        e.GradeId = input.GradeId;
        if (input.LevelNo > 0) e.LevelNo = input.LevelNo;
        e.MinSalary = input.MinSalary;
        e.MaxSalary = input.MaxSalary;
        e.IsManagerial = input.IsManagerial;
        e.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { e.Id, e.Code, e.Title });
    }

    [HttpDelete("positions/{id:int}")]
    public async Task<IActionResult> DeletePosition(int id, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Delete") is { } f) return f;
        var e = await _db.HrmBasePositions.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e == null) return NotFound();
        if (await _db.HrmEmpEmployments.AnyAsync(x => x.PositionId == id, ct))
            return Conflict(new { message = "این پست در پروندهٔ پرسنل استفاده شده است؛ به‌جای حذف غیرفعالش کنید." });
        _db.HrmBasePositions.Remove(e);
        await _db.SaveChangesAsync(ct);
        return Ok(new { deleted = id });
    }

    public sealed record GradeInput(string? Code, string? Title, string? Band, decimal Factor, byte LevelFrom, byte LevelTo);

    [HttpPost("grades")]
    public async Task<IActionResult> CreateGrade([FromBody] GradeInput input, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Create") is { } f) return f;
        string code, title;
        try { code = Cl(Req(input.Code, "کد رتبه"), 20)!; title = Cl(Req(input.Title, "عنوان رتبه"), 120)!; }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        if (await _db.HrmBaseGrades.AnyAsync(x => x.Code == code, ct))
            return Conflict(new { message = "این کد رتبه قبلاً ثبت شده است." });

        var e = new HrmBaseGrade
        {
            Code = code, Title = title, Band = (Cl(input.Band, 2) ?? "C").ToUpperInvariant(),
            Factor = input.Factor <= 0 ? 1m : input.Factor,
            LevelFrom = input.LevelFrom == 0 ? (byte)1 : input.LevelFrom,
            LevelTo = input.LevelTo == 0 ? (byte)5 : input.LevelTo
        };
        _db.HrmBaseGrades.Add(e);
        await _db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { e.Id, e.Code, e.Title });
    }

    [HttpPut("grades/{id:int}")]
    public async Task<IActionResult> UpdateGrade(int id, [FromBody] GradeInput input, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Update") is { } f) return f;
        var e = await _db.HrmBaseGrades.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e == null) return NotFound(new { message = "رتبه پیدا نشد." });
        var code = Cl(input.Code, 20);
        if (code != null && code != e.Code)
        {
            if (await _db.HrmBaseGrades.AnyAsync(x => x.Code == code && x.Id != id, ct))
                return Conflict(new { message = "این کد رتبه قبلاً ثبت شده است." });
            e.Code = code;
        }
        var title = Cl(input.Title, 120);
        if (title != null) e.Title = title;
        e.Band = (Cl(input.Band, 2) ?? e.Band).ToUpperInvariant();
        if (input.Factor > 0) e.Factor = input.Factor;
        if (input.LevelFrom > 0) e.LevelFrom = input.LevelFrom;
        if (input.LevelTo > 0) e.LevelTo = input.LevelTo;
        await _db.SaveChangesAsync(ct);
        return Ok(new { e.Id, e.Code, e.Title });
    }

    public sealed record CalendarSettingInput(short Year, int CompanyId, byte WeekStart, string? WorkDays,
        string? DayStart, string? DayEnd, bool FridayIsHoliday);

    /// <summary>تنظیم ساعت کاری و روزهای کاری سال</summary>
    [HttpPut("calendar-settings")]
    public async Task<IActionResult> UpdateCalendarSetting([FromBody] CalendarSettingInput input, CancellationToken ct)
    {
        if (await DenyHrmWriteAsync("Base", "Update") is { } f) return f;
        var e = await _db.HrmBaseCalendarSettings.FirstOrDefaultAsync(x => x.Year == input.Year, ct);
        if (e == null)
        {
            e = new HrmBaseCalendarSetting { Year = input.Year, CompanyId = input.CompanyId == 0 ? 1 : input.CompanyId };
            _db.HrmBaseCalendarSettings.Add(e);
        }
        e.WeekStart = input.WeekStart;
        e.WorkDays = Cl(input.WorkDays, 20) ?? e.WorkDays;
        e.DayStart = Cl(input.DayStart, 5) ?? e.DayStart;
        e.DayEnd = Cl(input.DayEnd, 5) ?? e.DayEnd;
        e.FridayIsHoliday = input.FridayIsHoliday;
        await _db.SaveChangesAsync(ct);

        // پرچم روزهای کاری همهٔ روزهای همان سال بازمحاسبه می‌شود
        var days = await _db.HrmBaseCalendarDays.Where(x => x.Year == input.Year).ToListAsync(ct);
        var allowed = e.WorkDays.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var d in days)
            d.IsWorkday = allowed.Contains(d.WeekDay.ToString()) && !d.IsHoliday;
        await _db.SaveChangesAsync(ct);
        return Ok(new { e.Year, e.WorkDays, e.DayStart, e.DayEnd, workDayCount = days.Count(x => x.IsWorkday) });
    }
}
