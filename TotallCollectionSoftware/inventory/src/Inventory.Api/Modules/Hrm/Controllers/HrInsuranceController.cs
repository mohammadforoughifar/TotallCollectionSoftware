using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Controllers;

/// <summary>
/// فاز ۱۷ — سابقهٔ بیمهٔ ماه‌به‌ماه.
/// هر ردیف = یک ماه بیمه برای یک نفر: دستمزد مبنا، سهم کارمند/کارفرما/دولت، لیست و وضعیت.
/// تولید خودکار از فیش حقوقی/حکم/حقوق پایه، بازمحاسبه با نرخ‌های جدید، تطبیق با حقوق و شکاف‌یابی.
/// </summary>
[ApiController]
[Route("api/hrm/insurance")]
public class HrInsuranceController : HrmControllerBase
{
    private readonly IHrInsuranceService _svc;
    public HrInsuranceController(HrmDbContext db, AppDbContext rbacDb, IHrInsuranceService svc) : base(db, rbacDb)
        => _svc = svc;

    private Task<IActionResult?> DenyAsync(string action) => DenyHrmWriteAsync("Personnel", action);

    // ---------------- خلاصه سالانه
    [HttpGet("summary")]
    public async Task<IActionResult> Summary([FromQuery] int? companyId, [FromQuery] short? year, CancellationToken ct)
        => Ok(await _svc.SummaryAsync(companyId, year is > 0 ? year.Value : HrmPersianCalendar.CurrentYear(), ct));

    // ---------------- فهرست ماهانه
    [HttpGet("records")]
    public async Task<IActionResult> Records([FromQuery] int? personId, [FromQuery] int? companyId,
        [FromQuery] short? year, [FromQuery] byte? month, [FromQuery] string? status, CancellationToken ct)
        => Ok(await _svc.ListAsync(personId, companyId, year, month, status, ct));

    // ---------------- کارت بیمهٔ یک نفر
    [HttpGet("person/{personId:int}")]
    public async Task<IActionResult> Person(int personId, [FromQuery] short? fromYear, [FromQuery] short? toYear, CancellationToken ct)
    {
        try { return Ok(await _svc.PersonAsync(personId, fromYear, toYear, ct)); }
        catch (InvalidOperationException ex) { return NotFound(new { message = ex.Message }); }
    }

    // ---------------- ثبت/ویرایش یک ماه
    [HttpPost("records")]
    public async Task<IActionResult> Upsert([FromBody] InsUpsertDto dto, CancellationToken ct)
    {
        if (await DenyAsync("UpsertInsurance") is { } deny) return deny;
        try { return Ok(await _svc.UpsertAsync(dto, ct)); }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ---------------- ثبت گروهی
    [HttpPost("records/bulk")]
    public async Task<IActionResult> Bulk([FromBody] InsBulkDto dto, CancellationToken ct)
    {
        if (await DenyAsync("BulkInsurance") is { } deny) return deny;
        try { return Ok(await _svc.BulkAsync(dto, ct)); }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("records/{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        if (await DenyAsync("DeleteInsurance") is { } deny) return deny;
        try { return Ok(new { ok = true, id = await _svc.DeleteAsync(id, ct) }); }
        catch (InvalidOperationException ex) { return NotFound(new { message = ex.Message }); }
    }

    // ---------------- تولید خودکار ماه
    [HttpPost("generate")]
    public async Task<IActionResult> Generate([FromBody] InsGenerateDto dto, CancellationToken ct)
    {
        if (await DenyAsync("GenerateInsurance") is { } deny) return deny;
        try { return Ok(await _svc.GenerateAsync(dto, ct)); }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ---------------- بازمحاسبه
    [HttpPost("recalc")]
    public async Task<IActionResult> Recalc([FromBody] InsRecalcDto dto, CancellationToken ct)
    {
        if (await DenyAsync("RecalcInsurance") is { } deny) return deny;
        try { return Ok(await _svc.RecalcAsync(dto, ct)); }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ---------------- تطبیق با حقوق
    [HttpGet("match")]
    public async Task<IActionResult> Match([FromQuery] int? companyId, [FromQuery] short? year,
        [FromQuery] byte? month, CancellationToken ct)
        => Ok(await _svc.MatchAsync(companyId, year is > 0 ? year.Value : HrmPersianCalendar.CurrentYear(), month, ct));

    // ---------------- شکاف سابقه
    [HttpGet("person/{personId:int}/gaps")]
    public async Task<IActionResult> Gaps(int personId, [FromQuery] short? fromYear, [FromQuery] short? toYear, CancellationToken ct)
    {
        try { return Ok(await _svc.GapsAsync(personId, fromYear, toYear, ct)); }
        catch (InvalidOperationException ex) { return NotFound(new { message = ex.Message }); }
    }

    // ---------------- خروجی
    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] int? companyId, [FromQuery] short? year,
        [FromQuery] byte? month, [FromQuery] bool asCsv, CancellationToken ct)
    {
        var y = year is > 0 ? year.Value : HrmPersianCalendar.CurrentYear();
        var bytes = await _svc.ExportAsync(companyId, y, month, asCsv, ct);
        var name = $"لیست-بیمه-{y}{(month is > 0 ? "-" + month.Value.ToString("D2") : "")}.{(asCsv ? "csv" : "xlsx")}";
        return File(bytes, asCsv
            ? "text/csv; charset=utf-8"
            : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
    }

    // ---------------- تنظیمات نرخ و سقف
    [HttpGet("settings")]
    public async Task<IActionResult> Settings([FromQuery] int companyId, CancellationToken ct)
        => Ok(await _svc.SettingsAsync(companyId, ct));

    [HttpPost("settings")]
    public async Task<IActionResult> SaveSettings([FromBody] InsSettingDto dto, CancellationToken ct)
    {
        if (await DenyAsync("SaveInsuranceSettings") is { } deny) return deny;
        try { return Ok(await _svc.SaveSettingsAsync(dto, ct)); }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ---------------- گزینه‌های فرم
    [HttpGet("options")]
    public async Task<IActionResult> Options(CancellationToken ct)
    {
        var companies = await _db.HrmBaseCompanies.AsNoTracking()
            .OrderBy(c => c.Code).Select(c => new { c.Id, c.Name }).ToListAsync(ct);
        return Ok(new
        {
            companies,
            statuses = new[] { "ثبت‌شده", "ارسال‌شده", "پرداخت‌شده", "اصلاحی", "رد‌شده" },
            insuranceTypes = new[] { "تأمین اجتماعی", "بیمهٔ تکمیلی", "بیمهٔ عمر", "سایر" },
            months = Enumerable.Range(1, 12).Select(m => new
            {
                no = m,
                name = HrInsuranceCalc.MonthName((byte)m)
            }),
            employmentStatuses = new[] { "فعال", "آزمایشی", "مرخصی بدون حقوق", "تعلیق", "پایان همکاری", "استعفا", "اخراج", "بازنشسته" }
        });
    }
}
