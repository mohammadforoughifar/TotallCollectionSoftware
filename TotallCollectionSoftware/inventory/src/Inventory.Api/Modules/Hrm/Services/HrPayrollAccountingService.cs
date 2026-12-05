using System.Text;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Services.Accounting;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور صدور سند حسابداری خودکار حقوق و دستمزد (اتصال مستقیم HRM به ماژول حسابداری).
/// از <see cref="VoucherSource.Payroll"/> و شناسهٔ یکتای <c>SourceId = Year * 100 + MonthNo</c>
/// برای جلوگیری از ثبت سند تکراری استفاده می‌کند و تراز دقیق بدهکار = بستانکار را تضمین می‌نماید.
/// </summary>
public static class HrPayrollAccountingService
{
    public sealed record AccountOption(int Id, string Code, string Name);

    public sealed record FiscalYearOption(int Id, string Title, DateTime StartDate, DateTime EndDate, bool IsCurrent, bool IsClosed);

    public sealed record ExistingVoucherInfo(
        int Id, int Number, string Status, string StatusTitle,
        DateTime Date, decimal TotalDebit, decimal TotalCredit, string? ConfirmedBy);

    public sealed record VoucherLineSpec(
        string Key,
        string Side,
        string Title,
        string Description,
        decimal Debit,
        decimal Credit,
        int? SuggestedAccountId,
        string? SuggestedAccountLabel);

    public sealed record VoucherMappingInput(
        short Year,
        byte MonthNo,
        int? FiscalYearId,
        DateTime? VoucherDate,
        string? Description,
        bool AutoConfirm,
        int SalaryExpenseAccountId,
        int EmployerInsuranceExpenseAccountId,
        int SalaryPayableAccountId,
        int InsurancePayableAccountId,
        int TaxPayableAccountId,
        int LoanReceivableAccountId);

    public sealed record VoucherPreview(
        short Year,
        byte MonthNo,
        string PeriodTitle,
        string PeriodStatus,
        int SlipCount,
        decimal TotalGross,
        decimal TotalOtherDeductions,
        decimal EffectiveSalaryExpense,
        decimal EmployerInsuranceExpense,
        decimal TotalNetPayable,
        decimal TotalInsurancePayable,
        decimal TotalTaxPayable,
        decimal TotalLoanRecovery,
        decimal TotalDebit,
        decimal TotalCredit,
        bool IsBalanced,
        string SuggestedDescription,
        DateTime SuggestedDate,
        ExistingVoucherInfo? ExistingVoucher,
        List<VoucherLineSpec> Lines,
        List<AccountOption> Accounts,
        List<FiscalYearOption> FiscalYears);

    public sealed record PostVoucherResult(
        int VoucherId,
        int VoucherNumber,
        string StatusTitle,
        decimal TotalDebit,
        decimal TotalCredit,
        string Message);

    public static int BuildSourceId(short year, byte monthNo) => year * 100 + monthNo;

    /// <summary>محاسبهٔ خالص آرتیکل‌های دوطرفهٔ سند حقوق (تضمین تراز بدهکار = بستانکار تا تک ریال).</summary>
    public static (
        decimal SalaryExpenseDebit,
        decimal EmployerInsuranceDebit,
        decimal NetPayableCredit,
        decimal InsurancePayableCredit,
        decimal TaxPayableCredit,
        decimal LoanRecoveryCredit,
        decimal TotalDebit,
        decimal TotalCredit) ComputeBalancedTotals(
            decimal sumNet,
            decimal sumInsEmployee,
            decimal sumInsEmployer,
            decimal sumTax,
            decimal sumLoan)
    {
        var salaryExpenseDebit = sumNet + sumInsEmployee + sumTax + sumLoan;
        var employerInsuranceDebit = sumInsEmployer;
        var insurancePayableCredit = sumInsEmployee + sumInsEmployer;

        var totalDebit = salaryExpenseDebit + employerInsuranceDebit;
        var totalCredit = sumNet + insurancePayableCredit + sumTax + sumLoan;
        return (salaryExpenseDebit, employerInsuranceDebit, sumNet, insurancePayableCredit, sumTax, sumLoan, totalDebit, totalCredit);
    }

    public static async Task<VoucherPreview> BuildPreviewAsync(
        HrmDbContext hrmDb, AppDbContext appDb, IAccountingService accounting,
        short year, byte monthNo, CancellationToken ct = default)
    {
        var period = await hrmDb.HrmPayPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Year == year && p.MonthNo == monthNo, ct);
        var slips = await hrmDb.HrmPayPayslips.AsNoTracking()
            .Where(s => s.Year == year && s.MonthNo == monthNo)
            .ToListAsync(ct);

        var sumGross = slips.Sum(s => s.GrossAmount);
        var sumOtherDed = slips.Sum(s => s.OtherDeduction);
        var sumNet = slips.Sum(s => s.NetAmount);
        var sumInsEmp = slips.Sum(s => s.InsuranceEmployee);
        var sumInsEmployer = slips.Sum(s => s.InsuranceEmployer);
        var sumTax = slips.Sum(s => s.TaxAmount);
        var sumLoan = slips.Sum(s => s.LoanDeduction);

        var (salaryExp, empInsExp, netPayable, insPayable, taxPayable, loanRec, totalDebit, totalCredit) =
            ComputeBalancedTotals(sumNet, sumInsEmp, sumInsEmployer, sumTax, sumLoan);

        var postable = await appDb.AccAccounts.AsNoTracking()
            .Where(a => a.IsActive && a.IsPostable)
            .OrderBy(a => a.Code)
            .Select(a => new AccountOption(a.Id, a.Code, a.Name))
            .ToListAsync(ct);

        var fiscalYears = await appDb.AccFiscalYears.AsNoTracking()
            .OrderByDescending(f => f.IsCurrent).ThenByDescending(f => f.StartDate)
            .Select(f => new FiscalYearOption(f.Id, f.Title, f.StartDate, f.EndDate, f.IsCurrent, f.IsClosed))
            .ToListAsync(ct);

        var srcId = BuildSourceId(year, monthNo);
        var existing = await appDb.AccVouchers.AsNoTracking()
            .Where(v => v.Source == VoucherSource.Payroll && v.SourceId == srcId && v.Status != VoucherStatus.Cancelled)
            .OrderByDescending(v => v.Id)
            .FirstOrDefaultAsync(ct);

        ExistingVoucherInfo? existingInfo = existing == null ? null : new ExistingVoucherInfo(
            existing.Id, existing.Number, existing.Status.ToString(),
            existing.Status == VoucherStatus.Confirmed ? "قطعی" : "پیش‌نویس",
            existing.Date, existing.TotalDebit, existing.TotalCredit, existing.ConfirmedBy);

        var monthTitle = $"{HrPayrollEngine.MonthName(monthNo)} {year}";
        var desc = $"سند حقوق و دستمزد دورهٔ {monthTitle} ({slips.Count} نفر)";

        var sugSalaryExp = FindAccount(postable, "هزینه حقوق", "حقوق و دستمزد", "حقوق", "دستمزد");
        var sugEmpIns = FindAccount(postable, "هزینه بیمه", "بیمه سهم کارفرما", "بیمه کارفرما", "بیمه");
        var sugSalaryPay = FindAccount(postable, "حقوق پرداختنی", "دستمزد پرداختنی", "پرداختنی حقوق", "حساب‌های پرداختنی");
        var sugInsPay = FindAccount(postable, "بیمه پرداختنی", "تأمین اجتماعی", "سازمان بیمه", "پرداختنی بیمه");
        var sugTaxPay = FindAccount(postable, "مالیات حقوق", "مالیات پرداختنی", "سازمان امور مالیاتی", "مالیات");
        var sugLoan = FindAccount(postable, "وام کارکنان", "وام پرسنل", "مساعده", "وام");

        var lines = new List<VoucherLineSpec>();
        if (salaryExp > 0)
            lines.Add(new("salary_expense", "بدهکار", "هزینه حقوق و مزایای پرسنل",
                $"هزینه حقوق و مزایای {monthTitle}", salaryExp, 0m, sugSalaryExp?.Id, LabelOf(sugSalaryExp)));
        if (empInsExp > 0)
            lines.Add(new("employer_insurance", "بدهکار", "هزینه بیمه سهم کارفرما (۲۳٪)",
                $"بیمه سهم کارفرما (۲۰٪ + ۳٪ بیکاری) {monthTitle}", empInsExp, 0m, sugEmpIns?.Id, LabelOf(sugEmpIns)));
        if (netPayable > 0)
            lines.Add(new("salary_payable", "بستانکار", "حقوق و دستمزد پرداختنی",
                $"خالص حقوق پرداختنی پرسنل {monthTitle}", 0m, netPayable, sugSalaryPay?.Id, LabelOf(sugSalaryPay)));
        if (insPayable > 0)
            lines.Add(new("insurance_payable", "بستانکار", "بیمه تأمین اجتماعی پرداختنی (۳۰٪)",
                $"جمع حق بیمه (۷٪ کارمند + ۲۳٪ کارفرما) {monthTitle}", 0m, insPayable, sugInsPay?.Id, LabelOf(sugInsPay)));
        if (taxPayable > 0)
            lines.Add(new("tax_payable", "بستانکار", "مالیات حقوق پرداختنی",
                $"مالیات بر درآمد حقوق {monthTitle}", 0m, taxPayable, sugTaxPay?.Id, LabelOf(sugTaxPay)));
        if (loanRec > 0)
            lines.Add(new("loan_recovery", "بستانکار", "حساب وام و مساعده کارکنان",
                $"کسر اقساط وام کارکنان {monthTitle}", 0m, loanRec, sugLoan?.Id, LabelOf(sugLoan)));

        var curFy = fiscalYears.FirstOrDefault(f => f.IsCurrent && !f.IsClosed) ?? fiscalYears.FirstOrDefault(f => !f.IsClosed);
        var suggestedDate = DateTime.Today;
        if (curFy != null && (suggestedDate < curFy.StartDate.Date || suggestedDate > curFy.EndDate.Date))
            suggestedDate = curFy.EndDate.Date;

        return new VoucherPreview(
            year, monthNo,
            period?.Title ?? $"حقوق {monthTitle}",
            period?.Status ?? "محاسبه‌نشده",
            slips.Count,
            sumGross, sumOtherDed, salaryExp, empInsExp,
            netPayable, insPayable, taxPayable, loanRec,
            totalDebit, totalCredit,
            totalDebit == totalCredit && totalDebit > 0,
            desc, suggestedDate,
            existingInfo, lines, postable, fiscalYears);
    }

    public static async Task<PostVoucherResult> PostPayrollVoucherAsync(
        HrmDbContext hrmDb, AppDbContext appDb, IAccountingService accounting,
        VoucherMappingInput input, string? userName, CancellationToken ct = default)
    {
        var preview = await BuildPreviewAsync(hrmDb, appDb, accounting, input.Year, input.MonthNo, ct);
        if (preview.SlipCount == 0 || preview.TotalDebit <= 0)
            throw new InvalidOperationException("برای این دوره فیش حقوقی محاسبه نشده است؛ ابتدا حقوق دوره را محاسبه کنید.");
        if (!preview.IsBalanced)
            throw new InvalidOperationException("سند حقوق تراز نیست و قابل صدور نمی‌باشد.");

        var srcId = BuildSourceId(input.Year, input.MonthNo);
        var existing = await appDb.AccVouchers.AsNoTracking()
            .Where(v => v.Source == VoucherSource.Payroll && v.SourceId == srcId && v.Status != VoucherStatus.Cancelled)
            .OrderByDescending(v => v.Id)
            .FirstOrDefaultAsync(ct);

        if (existing != null && existing.Status == VoucherStatus.Confirmed)
            throw new InvalidOperationException($"برای دورهٔ {preview.PeriodTitle} قبلاً سند قطعی شماره {existing.Number} ثبت شده است.");

        var monthTitle = $"{HrPayrollEngine.MonthName(input.MonthNo)} {input.Year}";
        var voucherDesc = string.IsNullOrWhiteSpace(input.Description) ? preview.SuggestedDescription : input.Description.Trim();
        var refNo = $"HRM-PAY-{input.Year}{input.MonthNo:00}";

        var dtoLines = new List<Inventory.Shared.Dtos.AccVoucherLine>();
        var row = 1;

        void AddLine(string title, int accountId, decimal debit, decimal credit, string lineDesc)
        {
            if (debit <= 0 && credit <= 0) return;
            if (accountId <= 0)
                throw new InvalidOperationException($"لطفاً حساب معین/تفصیلی مربوط به «{title}» را انتخاب کنید.");
            dtoLines.Add(new Inventory.Shared.Dtos.AccVoucherLine
            {
                RowNo = row++,
                AccountId = accountId,
                Debit = debit,
                Credit = credit,
                Description = lineDesc,
                RefNumber = refNo
            });
        }

        AddLine("هزینه حقوق و مزایای پرسنل", input.SalaryExpenseAccountId, preview.EffectiveSalaryExpense, 0m, $"هزینه حقوق و مزایای {monthTitle}");
        AddLine("هزینه بیمه سهم کارفرما (۲۳٪)", input.EmployerInsuranceExpenseAccountId, preview.EmployerInsuranceExpense, 0m, $"بیمه سهم کارفرما (۲۳٪) {monthTitle}");
        AddLine("حقوق و دستمزد پرداختنی", input.SalaryPayableAccountId, 0m, preview.TotalNetPayable, $"خالص حقوق پرداختنی پرسنل {monthTitle}");
        AddLine("بیمه تأمین اجتماعی پرداختنی (۳۰٪)", input.InsurancePayableAccountId, 0m, preview.TotalInsurancePayable, $"جمع حق بیمه تأمین اجتماعی (۳۰٪) {monthTitle}");
        AddLine("مالیات حقوق پرداختنی", input.TaxPayableAccountId, 0m, preview.TotalTaxPayable, $"مالیات بر درآمد حقوق {monthTitle}");
        AddLine("حساب وام و مساعده کارکنان", input.LoanReceivableAccountId, 0m, preview.TotalLoanRecovery, $"کسر اقساط وام کارکنان {monthTitle}");

        var voucherDto = new Inventory.Shared.Dtos.AccVoucher
        {
            Id = existing?.Id ?? 0,
            FiscalYearId = input.FiscalYearId ?? 0,
            Date = (input.VoucherDate ?? preview.SuggestedDate).Date,
            Description = voucherDesc,
            RefNumber = refNo,
            Source = VoucherSource.Payroll,
            SourceId = srcId,
            SourceTitle = $"حقوق {monthTitle}",
            Lines = dtoLines
        };

        var saved = await accounting.SaveVoucherAsync(voucherDto, userName);
        if (input.AutoConfirm && saved.Status == VoucherStatus.Draft)
            saved = await accounting.ConfirmVoucherAsync(saved.Id, userName);

        var verb = existing != null ? "به‌روزرسانی" : "صادر";
        var stateFa = saved.Status == VoucherStatus.Confirmed ? "قطعی" : "پیش‌نویس";
        return new PostVoucherResult(
            saved.Id, saved.Number, stateFa, saved.TotalDebit, saved.TotalCredit,
            $"سند حسابداری شماره {saved.Number} ({stateFa}) با موفقیت {verb} شد.");
    }

    public static byte[] BuildJournalCsvBytes(VoucherPreview preview)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ردیف,ماهیت,شرح آرتیکل,حساب پیشنهادی,بدهکار (ریال),بستانکار (ریال)");
        var i = 1;
        foreach (var l in preview.Lines)
        {
            sb.AppendLine(string.Join(",",
                i++,
                Csv(l.Side),
                Csv(l.Description),
                Csv(l.SuggestedAccountLabel ?? "انتخاب نشده"),
                l.Debit.ToString("0"),
                l.Credit.ToString("0")));
        }
        sb.AppendLine($"جمع کل,,,تراز,{preview.TotalDebit:0},{preview.TotalCredit:0}");
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static AccountOption? FindAccount(List<AccountOption> list, params string[] keywords)
    {
        foreach (var kw in keywords)
        {
            var m = list.FirstOrDefault(a => a.Name.Contains(kw, StringComparison.OrdinalIgnoreCase));
            if (m != null) return m;
        }
        return null;
    }

    private static string? LabelOf(AccountOption? a) => a == null ? null : $"{a.Code} — {a.Name}";
    private static string Csv(string? s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
}
