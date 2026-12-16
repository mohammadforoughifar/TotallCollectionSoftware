using Inventory.Api.Services;
using ClosedXML.Excel;
using Inventory.Api.Services.Finance;
using Inventory.Api.Infrastructure;
using Inventory.Shared.Dtos;
using Inventory.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Inventory.Api.Data;

namespace Inventory.Api.Controllers;

/// <summary>اسناد هزینه.</summary>
[Route("api/expenses")]
[Inventory.Api.Infrastructure.ModulePermission("Expenses")]
public class ExpensesController : ApiControllerBase
{
    private readonly IExpenseService _svc;
    private readonly ShopExpenseChequeService _cheques;
    public ExpensesController(IExpenseService svc, ShopExpenseChequeService cheques) { _svc = svc; _cheques = cheques; }
    private string? Actor => User.Identity?.Name ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

    /// <summary>فهرست اسناد هزینه با جستجو/فیلتر/صفحه‌بندی.</summary>
    [HttpGet]
    public async Task<ActionResult<PagedResult<ExpenseDto>>> GetAll(
        [FromQuery] string? search, [FromQuery] int? categoryId,
        [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 15, [FromQuery] int? skip = null, [FromQuery] int? take = null)
        => Ok(await _svc.GetExpensesAsync(search, categoryId, from, to, Paging.ToPage(skip, take, page), Paging.ToPageSize(take, pageSize)));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ExpenseDto>> Get(int id)
    {
        var expense = await _svc.GetExpenseAsync(id);
        return expense is null ? NotFound() : Ok(expense);
    }

    /// <summary>گزارش همه اسناد هزینه مطابق فیلتر، بدون دوباره‌شماری تسویه‌ها.</summary>
    [HttpGet("report")]
    public async Task<ActionResult<ExpenseReportDto>> Report([FromQuery] int? categoryId, [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? payment)
        => Ok(await _svc.GetReportAsync(categoryId, from, to, payment));

    [HttpGet("report.xlsx")]
    public async Task<IActionResult> ExportReport([FromQuery] int? categoryId, [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? payment)
    {
        var report = await _svc.GetReportAsync(categoryId, from, to, payment);
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("هزینه‌ها");
        sheet.RightToLeft = true;
        string[] headers = { "شماره", "تاریخ", "نوع هزینه", "دریافت‌کننده", "روش پرداخت", "توضیحات", "مبلغ (ریال)" };
        for (int i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
        sheet.Row(1).Style.Font.Bold = true;
        var calendar = new System.Globalization.PersianCalendar();
        var rowNumber = 2;
        foreach (var row in report.Items)
        {
            sheet.Cell(rowNumber, 1).Value = row.Number;
            sheet.Cell(rowNumber, 2).Value = $"{calendar.GetYear(row.Date):0000}/{calendar.GetMonth(row.Date):00}/{calendar.GetDayOfMonth(row.Date):00}";
            sheet.Cell(rowNumber, 3).Value = row.CategoryName ?? "";
            sheet.Cell(rowNumber, 4).Value = row.Payee ?? "";
            sheet.Cell(rowNumber, 5).Value = ExpensePaymentFilter.Name(row);
            sheet.Cell(rowNumber, 6).Value = row.Description ?? "";
            sheet.Cell(rowNumber, 7).Value = row.Amount;
            rowNumber++;
        }
        sheet.Cell(rowNumber, 1).Value = "جمع کل";
        sheet.Cell(rowNumber, 7).Value = report.TotalAmount;
        sheet.Row(rowNumber).Style.Font.Bold = true;
        sheet.Column(7).Style.NumberFormat.Format = "#,##0.##";
        sheet.Columns().AdjustToContents();
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "expenses.xlsx");
    }

    [HttpGet("payees")]
    public async Task<IActionResult> Payees([FromQuery] string? term) => Ok(await _svc.SuggestPayeesAsync(term ?? ""));

    [HttpGet("cheque-banks")]
    public async Task<IActionResult> ChequeBanks() => Ok(await _cheques.BanksAsync());

    [HttpGet("replacement-accounts")]
    public async Task<IActionResult> ReplacementAccounts() => Ok(await _cheques.ReplacementAccountsAsync());

    [HttpPost("{id:int}/replacement-payment")]
    public async Task<IActionResult> ReplacementPayment(int id, [FromBody] ExpenseReplacementPaymentCommand cmd)
    { await _cheques.SettleReturnedAsync(id, cmd, Actor); return Ok(new { ok = true }); }

    [HttpGet("available-received-cheques")]
    [RequirePermission("Orders", "Read")]
    public async Task<IActionResult> AvailableReceivedCheques() => Ok(await _cheques.EligibleReceivedAsync());

    [HttpPost("issued-cheque")]
    public async Task<IActionResult> CreateIssuedCheque([FromBody] ExpenseChequeCreateCommand cmd)
        => Ok(new { id = await _cheques.CreateAsync(cmd, ExpenseChequeKind.Issued, Actor) });

    [HttpPost("received-cheque")]
    [RequirePermission("Orders", "Update")]
    public async Task<IActionResult> CreateReceivedCheque([FromBody] ExpenseChequeCreateCommand cmd)
        => Ok(new { id = await _cheques.CreateAsync(cmd, ExpenseChequeKind.Received, Actor) });

    [HttpPost("cheques/{id:int}/issued-status")]
    public async Task<IActionResult> IssuedChequeStatus(int id, [FromBody] ExpenseChequeStatusCommand cmd)
    { await _cheques.ChangeStatusAsync(id, cmd, ExpenseChequeKind.Issued, Actor); return Ok(new { ok = true }); }

    [HttpPost("cheques/{id:int}/received-status")]
    [RequirePermission("Orders", "Update")]
    public async Task<IActionResult> ReceivedChequeStatus(int id, [FromBody] ExpenseChequeStatusCommand cmd)
    { await _cheques.ChangeStatusAsync(id, cmd, ExpenseChequeKind.Received, Actor); return Ok(new { ok = true }); }

    /// <summary>ایجاد / ویرایش سند هزینه.</summary>
    [HttpPost]
    public async Task<ActionResult<ExpenseDto>> Save([FromBody] ExpenseDto expense)
        => Ok(await _svc.SaveExpenseAsync(expense));

    /// <summary>حذف سند هزینه.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, [FromServices] AppDbContext db, [FromServices] FileStore store, [FromServices] ILogger<ExpensesController> logger)
    {
        if (!await db.Expenses.AnyAsync(e => e.Id == id)) return NotFound();
        await _svc.DeleteExpenseAsync(id);
        // حذف فایل پس از حذف موفق سند؛ خطای دیسک نباید نتیجهٔ ثبت‌شده را وارونه گزارش کند.
        try { System.IO.File.Delete(Path.Combine(store.RootPath, "expense-receipts", $"{id}.bin")); }
        catch (IOException ex) { logger.LogWarning(ex, "Receipt cleanup failed for expense {ExpenseId}", id); }
        catch (UnauthorizedAccessException ex) { logger.LogWarning(ex, "Receipt cleanup failed for expense {ExpenseId}", id); }
        return Ok(new { ok = true });
    }
}

/// <summary>دسته‌های هزینه (قابل مدیریت).</summary>
[Route("api/expense-categories")]
[Inventory.Api.Infrastructure.ModulePermission("Expenses")]
public class ExpenseCategoriesController : ApiControllerBase
{
    private readonly IExpenseService _svc;

    public ExpenseCategoriesController(IExpenseService svc) => _svc = svc;

    [HttpGet]
    public async Task<ActionResult<List<ExpenseCategoryDto>>> GetAll([FromQuery] bool activeOnly = false, [FromQuery] int skip = 0, [FromQuery] int? take = null)
        => Ok(await Paging.ResultAsync(async pagination => await _svc.GetCategoriesAsync(activeOnly, pagination: pagination), skip, take));

    [HttpPost]
    public async Task<ActionResult<ExpenseCategoryDto>> Save([FromBody] ExpenseCategoryDto category)
        => Ok(await _svc.SaveCategoryAsync(category));

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        await _svc.DeleteCategoryAsync(id);
        return Ok(new { ok = true });
    }
}
