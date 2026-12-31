using System.Globalization;
using Inventory.Api.Data;
using Inventory.Api.Services;
using Inventory.Api.Services.Core;
using Inventory.Api.Services.Export;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers;

/// <summary>
/// مدیریت پورسانت معرف‌های فروشگاه — برای واحد مالی.
/// <para>
/// سطوح دسترسی از بخش «Commission» سامانه فروشگاهی می‌آید:
/// <c>Shop.Commission.View</c> (مشاهده و گزارش) و <c>Shop.Commission.Manage</c>
/// (ثبت پرداخت، ابطال و بازسازی). معرف‌ها و کارکنان فروش هیچ دسترسی‌ای به این بخش ندارند.
/// </para>
/// </summary>
[Route("api/shop-commissions")]
public class ShopCommissionController : ApiControllerBase
{
    private readonly ShopCommissionService _service;
    private readonly AppDbContext _db;
    private readonly IEffectivePermissions _permissions;

    public ShopCommissionController(ShopCommissionService service, AppDbContext db, IEffectivePermissions permissions)
    {
        _service = service;
        _db = db;
        _permissions = permissions;
    }

    private string? CurrentActor =>
        User.Identity?.Name ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

    private async Task<bool> AllowedAsync(bool write)
    {
        if (User.Identity?.IsAuthenticated != true) return false;
        if (await _permissions.IsLegacyAdminAsync(User)) return true;
        var granted = await _permissions.GetAsync(User);
        return write
            ? granted.Contains($"{ShopSections.Module}.Commission.Manage")
            : granted.Contains($"{ShopSections.Module}.Commission.Manage") ||
              granted.Contains($"{ShopSections.Module}.Commission.View");
    }

    private ObjectResult Deny(bool write) => StatusCode(403, new
    {
        message = write
            ? "مجوز «مدیریت پورسانت» لازم است."
            : "مجوز «مشاهدهٔ پورسانت» لازم است."
    });

    private static CommissionFilter FilterFromQuery(DateTime? from, DateTime? to, int? referrerId,
        string? status, string? search, int page, int pageSize) => new()
    {
        From = from,
        To = to,
        ReferrerId = referrerId,
        Status = status,
        Search = search,
        Page = page,
        PageSize = pageSize
    };

    // ---------------- خواندن ----------------

    [HttpGet("ledger")]
    public async Task<ActionResult<CommissionLedgerPage>> Ledger([FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int? referrerId, [FromQuery] string? status, [FromQuery] string? search,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        if (!await AllowedAsync(false)) return Deny(false);
        return Ok(await _service.GetLedgerAsync(FilterFromQuery(from, to, referrerId, status, search, page, pageSize)));
    }

    [HttpGet("payments")]
    public async Task<ActionResult<CommissionPaymentPage>> Payments([FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int? referrerId, [FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        if (!await AllowedAsync(false)) return Deny(false);
        return Ok(await _service.GetPaymentsAsync(FilterFromQuery(from, to, referrerId, status, null, page, pageSize)));
    }

    [HttpGet("summary")]
    public async Task<ActionResult<List<CommissionSummaryRow>>> Summary([FromQuery] DateTime? from,
        [FromQuery] DateTime? to, [FromQuery] int? referrerId)
    {
        if (!await AllowedAsync(false)) return Deny(false);
        var today = DateTime.Today;
        var start = new DateTime(today.Year, today.Month, 1);
        return Ok(await _service.GetSummaryRowsAsync(from?.Date ?? start, to?.Date ?? today, referrerId));
    }

    [HttpGet("overview")]
    public async Task<ActionResult<CommissionOverviewDto>> Overview([FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int? referrerId)
    {
        if (!await AllowedAsync(false)) return Deny(false);
        var today = DateTime.Today;
        var start = new DateTime(today.Year, today.Month, 1);
        return Ok(await _service.BuildOverviewAsync(from?.Date ?? start, to?.Date ?? today, referrerId));
    }

    /// <summary>ماندهٔ تجمعی همهٔ معرف‌ها از دفتر پورسانت (مبنای فرم پرداخت).</summary>
    [HttpGet("referrer-balances")]
    public async Task<ActionResult<List<CommissionSummaryRow>>> ReferrerBalances()
    {
        if (!await AllowedAsync(false)) return Deny(false);
        return Ok(await _service.GetReferrerBalancesAsync());
    }

    [HttpGet("accounts")]
    public async Task<ActionResult<List<CommissionAccountOption>>> Accounts()
    {
        if (!await AllowedAsync(false)) return Deny(false);
        return Ok(await _service.GetAccountsAsync());
    }

    /// <summary>حساب‌های کدینگ برای انتخاب حساب‌های سند خودکار پورسانت.</summary>
    [HttpGet("accounting-accounts")]
    public async Task<ActionResult> AccountingAccounts()
    {
        if (!await AllowedAsync(false)) return Deny(false);
        var accounts = await _db.AccAccounts.AsNoTracking()
            .OrderBy(a => a.Code)
            .Select(a => new { a.Id, a.Code, a.Name })
            .Take(500).ToListAsync();
        var settings = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync();
        return Ok(new
        {
            accounts,
            expenseAccountId = settings?.CommissionExpenseAccountId,
            payableAccountId = settings?.CommissionPayableAccountId
        });
    }

    public class CommissionAccountsCommand
    {
        public int? ExpenseAccountId { get; set; }
        public int? PayableAccountId { get; set; }
    }

    /// <summary>ذخیرهٔ دو حساب سند حسابداری خودکار پورسانت.</summary>
    [HttpPut("accounting-accounts")]
    public async Task<ActionResult> SaveAccountingAccounts([FromBody] CommissionAccountsCommand cmd)
    {
        if (!await AllowedAsync(true)) return Deny(true);
        var ids = new[] { cmd.ExpenseAccountId, cmd.PayableAccountId }.Where(x => x is > 0).Select(x => x!.Value).ToList();
        if (ids.Count > 0)
        {
            var found = await _db.AccAccounts.Where(a => ids.Contains(a.Id)).Select(a => a.Id).ToListAsync();
            var missing = ids.Except(found).ToList();
            if (missing.Count > 0)
                return BadRequest(new { message = "حساب انتخاب‌شده در کدینگ حسابداری یافت نشد." });
        }

        var settings = await _db.AppSettings.FirstOrDefaultAsync();
        if (settings is null)
        {
            settings = new AppSetting();
            _db.AppSettings.Add(settings);
        }
        settings.CommissionExpenseAccountId = cmd.ExpenseAccountId is > 0 ? cmd.ExpenseAccountId : null;
        settings.CommissionPayableAccountId = cmd.PayableAccountId is > 0 ? cmd.PayableAccountId : null;
        await _db.SaveChangesAsync();
        return Ok(new { message = "حساب‌های سند پورسانت ذخیره شد." });
    }

    // ---------------- نوشتن ----------------

    [HttpPost("payments")]
    public async Task<ActionResult<CommissionPaymentResultDto>> AddPayment([FromBody] CommissionPaymentCommand cmd)
    {
        if (!await AllowedAsync(true)) return Deny(true);
        try
        {
            var result = await _service.AddPaymentAsync(cmd, CurrentActor);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (DbUpdateException)
        {
            return Conflict(new { message = "این پرداخت هم‌زمان ثبت شده است؛ فهرست را دوباره بارگذاری کنید." });
        }
    }

    [HttpGet("visitors/balances")]
    public async Task<ActionResult<List<VisitorCommissionRow>>> VisitorBalances()
    {
        if (!await AllowedAsync(false)) return Deny(false);
        try { return Ok(await _service.GetVisitorBalancesAsync()); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("visitors/{userId:int}/payments")]
    public async Task<ActionResult<List<CommissionPaymentDto>>> VisitorPayments(int userId)
    {
        if (!await AllowedAsync(false)) return Deny(false);
        return Ok(await _service.GetVisitorPaymentsAsync(userId));
    }

    [HttpGet("visitors/{userId:int}/statement")]
    public async Task<ActionResult<VisitorStatementDto>> VisitorStatement(int userId, [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        if (!await AllowedAsync(false)) return Deny(false);
        return Ok(await _service.GetVisitorStatementAsync(userId, from, to));
    }

    [HttpPost("visitor-payments")]
    public async Task<ActionResult<CommissionPaymentResultDto>> AddVisitorPayment([FromBody] VisitorPaymentCommand cmd)
    {
        if (!await AllowedAsync(true)) return Deny(true);
        try
        {
            return Ok(await _service.AddVisitorPaymentAsync(cmd, CurrentActor));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (DbUpdateException)
        {
            return Conflict(new { message = "این پرداخت هم‌زمان ثبت شده است؛ فهرست را دوباره بارگذاری کنید." });
        }
    }

    [HttpPost("payments/{id:int}/reverse")]
    public async Task<ActionResult<CommissionPaymentDto>> ReversePayment(int id, [FromBody] CommissionReverseCommand cmd)
    {
        if (!await AllowedAsync(true)) return Deny(true);
        try
        {
            return Ok(await _service.ReversePaymentAsync(id, cmd, CurrentActor));
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("یافت نشد"))
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("resync")]
    public async Task<ActionResult<CommissionResyncResult>> Resync([FromBody] CommissionResyncCommand? command)
    {
        if (!await AllowedAsync(true)) return Deny(true);
        try
        {
            return Ok(await _service.ResyncAsync(command ?? new CommissionResyncCommand(), CurrentActor));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>پرداخت گروهی: چند معرف در یک مرحله، همه از یک صندوق/بانک — اتمی.</summary>
    [HttpPost("payments/batch")]
    public async Task<ActionResult<CommissionBatchResult>> AddBatch([FromBody] CommissionBatchPaymentCommand cmd)
    {
        if (!await AllowedAsync(true)) return Deny(true);
        try
        {
            return Ok(await _service.AddBatchAsync(cmd, CurrentActor));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (DbUpdateException)
        {
            return Conflict(new { message = "این پرداخت هم‌زمان ثبت شده است؛ فهرست را دوباره بارگذاری کنید." });
        }
    }

    /// <summary>اعلان پرداخت به معرف (پیامک). اگر پیامک تنظیم نشده باشد متن پیام برمی‌گردد.</summary>
    [HttpPost("payments/{id:int}/notify")]
    public async Task<ActionResult<CommissionNotifyResult>> NotifyPayment(int id)
    {
        if (!await AllowedAsync(true)) return Deny(true);
        try
        {
            return Ok(await _service.NotifyPaymentAsync(id, CurrentActor));
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("یافت نشد"))
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // ---------------- دوره‌ها (قفل پورسانت) ----------------

    [HttpGet("periods")]
    public async Task<ActionResult<List<CommissionPeriodDto>>> Periods()
    {
        if (!await AllowedAsync(false)) return Deny(false);
        return Ok(await _service.GetPeriodsAsync());
    }

    [HttpPost("periods/close")]
    public async Task<ActionResult<CommissionPeriodDto>> ClosePeriod([FromBody] CommissionPeriodCommand cmd)
    {
        if (!await AllowedAsync(true)) return Deny(true);
        try
        {
            return Ok(await _service.ClosePeriodAsync(cmd, CurrentActor));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("periods/{id:int}/reopen")]
    public async Task<ActionResult<CommissionPeriodDto>> ReopenPeriod(int id, [FromBody] CommissionPeriodCommand cmd)
    {
        if (!await AllowedAsync(true)) return Deny(true);
        try
        {
            return Ok(await _service.ReopenPeriodAsync(id, cmd, CurrentActor));
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("یافت نشد"))
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // ---------------- کارت حساب معرف ----------------

    [HttpGet("referrers/{id:int}/statement")]
    public async Task<ActionResult<CommissionStatementDto>> Statement(int id, [FromQuery] DateTime? from,
        [FromQuery] DateTime? to)
    {
        if (!await AllowedAsync(false)) return Deny(false);
        try
        {
            return Ok(await _service.GetStatementAsync(id, from, to));
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("یافت نشد"))
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>صورت‌حساب معرف به صورت اکسل یا PDF (قابل چاپ).</summary>
    [HttpGet("referrers/{id:int}/statement/export")]
    public async Task<IActionResult> StatementExport(int id, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] string format = "xlsx")
    {
        if (!await AllowedAsync(false))
            return StatusCode(403, new { message = "مجوز «مشاهدهٔ پورسانت» لازم است." });
        CommissionStatementDto st;
        try
        {
            st = await _service.GetStatementAsync(id, from, to);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("یافت نشد"))
        {
            return NotFound(new { message = ex.Message });
        }

        var spec = new ExportSpec
        {
            Title = $"کارت حساب معرف — {st.ReferrerName}",
            Subtitle = "صورت‌حساب پورسانت",
            Module = "مدیریت پورسانت",
            FileBaseName = $"commission-statement-{id}",
            Landscape = true,
            Columns =
            {
                new("تاریخ", ExportValueKind.Date, 58),
                new("شرح", ExportValueKind.Text) { Wrap = true },
                new("نوع", ExportValueKind.Text, 80) { ExcelOnly = true },
                new("شماره سند", ExportValueKind.Text, 62) { ExcelOnly = true },
                new("بدهکار (پورسانت)", ExportValueKind.Money, 76) { Sum = true },
                new("بستانکار (پرداخت)", ExportValueKind.Money, 76) { Sum = true },
                new("مانده", ExportValueKind.Money, 70)
            }
        };

        spec.Meta.Add(new ExportMeta("معرف", st.ReferrerName));
        spec.Meta.Add(new ExportMeta("از تاریخ", st.From.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)));
        spec.Meta.Add(new ExportMeta("تا تاریخ", st.To.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)));
        spec.Meta.Add(new ExportMeta("کارت / شبا", st.CardNumber ?? st.Iban ?? "—"));
        spec.Summary.Add(new ExportMeta("ماندهٔ ابتدای بازه", $"{st.OpeningBalance:N0}"));
        spec.Summary.Add(new ExportMeta("جمع بدهکار", $"{st.DebitTotal:N0}"));
        spec.Summary.Add(new ExportMeta("جمع بستانکار", $"{st.CreditTotal:N0}"));
        spec.Summary.Add(new ExportMeta("ماندهٔ پایان بازه", $"{st.ClosingBalance:N0}"));

        foreach (var line in st.Lines)
        {
            spec.Rows.Add(new ExportRow(
                line.Date,
                line.Description ?? line.KindTitle,
                line.KindTitle,
                line.Reference ?? "—",
                line.Debit,
                line.Credit,
                line.Running));
        }

        spec.Notes.Add($"ماندهٔ تجمعی معرف تا پایان این بازه: {st.LifetimeBalance:N0} ریال.");
        spec.Notes.Add("سطرهای پرداخت، سند خزانه و سند حسابداری تسویهٔ بدهی پورسانت دارند و در گزارش سامانه قابل پیگیری‌اند.");

        var isExcel = format.Equals("xlsx", StringComparison.OrdinalIgnoreCase);
        if (isExcel) foreach (var column in spec.Columns) column.Width = 0;
        var bytes = isExcel ? ExcelWriter.Build(spec) : PdfWriter.Build(spec);
        return File(bytes,
            isExcel ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" : "application/pdf",
            spec.FileName(isExcel ? "xlsx" : "pdf"));
    }

    // ---------------- فاز ۴: داشبورد، فایل واریز، اعلان دسته‌ای ----------------

    /// <summary>داشبورد مدیریتی پورسانت: روند ماهانه، بدهی انباشته، سنی بدهی و هشدارها.</summary>
    [HttpGet("dashboard")]
    public async Task<ActionResult<CommissionDashboardDto>> Dashboard([FromQuery] DateTime? from,
        [FromQuery] DateTime? to)
    {
        if (!await AllowedAsync(false)) return Deny(false);
        var today = DateTime.Today;
        var start = from?.Date ?? new DateTime(today.Year, today.Month, 1).AddMonths(-5);
        return Ok(await _service.GetDashboardAsync(start, to?.Date ?? today));
    }

    /// <summary>پیش‌نمایش ردیف‌های فایل واریز بانکی (کنترل شبا/کارت و مبلغ).</summary>
    [HttpPost("payments/bank-file/preview")]
    public async Task<ActionResult<CommissionBankFilePreview>> BankFilePreview([FromBody] CommissionBankFileCommand cmd)
    {
        if (!await AllowedAsync(false)) return Deny(false);
        try
        {
            return Ok(await _service.PreviewBankFileAsync(cmd));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>فایل واریز گروهی (xlsx یا csv) — از مودال پرداخت گروهی یا از یک گروه پرداخت ثبت‌شده.</summary>
    [HttpPost("payments/bank-file")]
    public async Task<IActionResult> BankFile([FromBody] CommissionBankFileCommand cmd)
    {
        if (!await AllowedAsync(false))
            return StatusCode(403, new { message = "مجوز «مشاهدهٔ پورسانت» لازم است." });
        try
        {
            var (bytes, fileName, contentType) = await _service.BuildBankFileAsync(cmd);
            return File(bytes, contentType, fileName);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>اعلان دسته‌ای چند سند پرداخت با قالب تأییدشده.</summary>
    [HttpPost("payments/notify-batch")]
    public async Task<ActionResult<CommissionNotifyBatchResult>> NotifyBatch([FromBody] CommissionNotifyBatchCommand cmd)
    {
        if (!await AllowedAsync(true)) return Deny(true);
        try
        {
            return Ok(await _service.NotifyBatchAsync(cmd, CurrentActor));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>سابقهٔ اعلان‌ها (گزارش ارسال/تحویل).</summary>
    [HttpGet("notify-logs")]
    public async Task<ActionResult<List<CommissionNotifyLogDto>>> NotifyLogs([FromQuery] DateTime? from,
        [FromQuery] DateTime? to, [FromQuery] int take = 50)
    {
        if (!await AllowedAsync(false)) return Deny(false);
        var today = DateTime.Today;
        return Ok(await _service.GetNotifyLogsAsync(from ?? today.AddMonths(-1), to ?? today, take));
    }

    // ---------------- خروجی اکسل و چاپ ----------------

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int? referrerId, [FromQuery] string? status, [FromQuery] string format = "xlsx")
    {
        if (!await AllowedAsync(false))
            return StatusCode(403, new { message = "مجوز «مشاهدهٔ پورسانت» لازم است." });

        var today = DateTime.Today;
        var start = from?.Date ?? new DateTime(today.Year, today.Month, 1);
        var end = to?.Date ?? today;
        if (end < start) (start, end) = (end, start);

        var rows = await _service.GetSummaryRowsAsync(start, end, referrerId);
        var overview = await _service.BuildOverviewAsync(start, end, referrerId);
        var payments = await _service.GetPaymentsAsync(new CommissionFilter
        {
            From = start, To = end, ReferrerId = referrerId, Status = status, Page = 1, PageSize = 500
        });

        var spec = new ExportSpec
        {
            Title = "گزارش مدیریت پورسانت",
            Subtitle = "پورسانت معرف‌های سامانه فروشگاهی",
            Module = "مدیریت پورسانت",
            FileBaseName = "shop-commissions",
            Landscape = true,
            // عرض‌ها بر حسب point برای A4 افقی — جمع عرض‌های ثابت زیر ۷۴۰ می‌ماند تا چیدمان PDF
            // «conflicting size constraints» ندهد؛ ستون‌های کم‌اهمیت فقط در اکسل می‌آیند.
            Columns =
            {
                new("معرف", ExportValueKind.Text) { Wrap = true },
                new("تعداد فاکتور", ExportValueKind.Int, 40) { Sum = true },
                new("مبلغ فروش", ExportValueKind.Money, 72) { Sum = true },
                new("جمع پورسانت", ExportValueKind.Money, 66) { Sum = true },
                new("پرداخت‌شده", ExportValueKind.Money, 66) { Sum = true },
                new("ماندهٔ بازه", ExportValueKind.Money, 62) { Sum = true },
                new("ماندهٔ کل", ExportValueKind.Money, 66) { Sum = true },
                new("آخرین فاکتور", ExportValueKind.Date, 58),
                new("پورسانت کالا", ExportValueKind.Money, 60) { Sum = true, ExcelOnly = true },
                new("پورسانت خدمت", ExportValueKind.Money, 60) { Sum = true, ExcelOnly = true },
                new("درصد کالا", ExportValueKind.Percent, 40) { ExcelOnly = true },
                new("درصد خدمت", ExportValueKind.Percent, 40) { ExcelOnly = true },
                new("آخرین پرداخت", ExportValueKind.Date, 58) { ExcelOnly = true },
                new("کارت / شبا", ExportValueKind.Text, 80) { ExcelOnly = true }
            }
        };

        spec.Meta.Add(new ExportMeta("از تاریخ", start.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)));
        spec.Meta.Add(new ExportMeta("تا تاریخ", end.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)));
        spec.Summary.Add(new ExportMeta("جمع پورسانت", $"{overview.Accrued:N0}"));
        spec.Summary.Add(new ExportMeta("جمع پرداخت", $"{overview.Paid:N0}"));
        spec.Summary.Add(new ExportMeta("ماندهٔ کل", $"{overview.Balance:N0}"));
        spec.Summary.Add(new ExportMeta("تعداد شرکت‌کننده", rows.Count.ToString()));

        foreach (var row in rows)
        {
            spec.Rows.Add(new ExportRow(
                row.ReferrerName,
                row.InvoiceCount,
                row.SalesAmount,
                row.Accrued,
                row.Paid,
                row.Balance,
                row.LifetimeBalance,
                row.LastAccrualDate,
                row.GoodsCommission,
                row.ServiceCommission,
                row.GoodsPercent,
                row.ServicePercent,
                row.LastPaymentDate,
                row.CardNumber ?? row.Iban ?? "—"));
        }

        spec.Notes.Add("مبنای پورسانت کالا سود مثبت سطر کالا و مبنای پورسانت خدمت مبلغ پس از تخفیف سطر خدمت است؛ مبالغ در لحظهٔ ثبت فاکتور قفل می‌شوند.");
        if (payments.Items.Count > 0)
            spec.Notes.Add($"در این بازه {payments.Total} سند پرداخت به مبلغ {payments.TotalAmount:N0} ریال ثبت شده است.");

        var isExcel = format.Equals("xlsx", StringComparison.OrdinalIgnoreCase);
        if (isExcel) foreach (var column in spec.Columns) column.Width = 0;
        var bytes = isExcel ? ExcelWriter.Build(spec) : PdfWriter.Build(spec);
        return File(bytes,
            isExcel ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" : "application/pdf",
            spec.FileName(isExcel ? "xlsx" : "pdf"));
    }
}
