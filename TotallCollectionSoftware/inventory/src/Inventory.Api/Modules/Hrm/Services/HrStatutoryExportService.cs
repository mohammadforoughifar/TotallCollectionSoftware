using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Xml.Linq;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// سرویس خروجی‌های رسمی قانونی و بانکی ایران برای ماژول «منابع انسانی پیشرفته (HRM)»:
/// 1) پیش‌بررسی و اعتبارسنجی انطباق (کد ملی ۱۰ رقمی، شماره بیمه، شماره شبا با MOD-97)
/// 2) بستهٔ دیسکت بیمهٔ تأمین اجتماعی (DSKKAR00.DBF + DSKWOR00.DBF باینری dBase III + فایل بازبینی اکسل)
/// 3) بستهٔ سامانهٔ مالیات بر درآمد حقوق (WP / WK / WH مطابق فرمت salary.tax.gov.ir + اکسل بازبینی)
/// 4) فایل پرداخت گروهی بانکی پایا / شبا (CSV اکسل و XML استاندارد بانکی)
/// </summary>
public static class HrStatutoryExportService
{
    public sealed record EmployeeComplianceRow(
        int PersonId,
        string PersonnelCode,
        string FullName,
        string NationalId,
        bool NationalIdValid,
        string InsuranceNo,
        bool InsuranceExempt,
        bool InsuranceValid,
        string BankName,
        string Sheba,
        bool ShebaValid,
        int WorkDays,
        decimal GrossAmount,
        decimal InsurableAmount,
        decimal InsuranceEmployee,
        decimal InsuranceEmployer,
        decimal UnemploymentInsurance,
        decimal TaxAmount,
        decimal NetAmount,
        List<string> Warnings);

    public sealed record PreflightReport(
        short Year,
        byte MonthNo,
        string PeriodTitle,
        string PeriodStatus,
        bool PeriodLocked,
        string CompanyName,
        string WorkshopCode,
        int TotalSlips,
        int ValidNationalIds,
        int ValidInsuranceCount,
        int ExemptInsuranceCount,
        int ValidShebaCount,
        int WarningCount,
        decimal TotalGross,
        decimal TotalInsurable,
        decimal TotalInsuranceEmployee,
        decimal TotalInsuranceEmployer20,
        decimal TotalUnemployment3,
        decimal TotalTax,
        decimal TotalNetPayable,
        decimal ReadyBankPayable,
        List<EmployeeComplianceRow> Rows);

    public static bool IsValidNationalId(string? raw)
    {
        var s = HrmPersianCalendar.NormalizeDigits(raw).Trim();
        if (s.Length != 10 || !s.All(char.IsDigit)) return false;
        if (s.Distinct().Count() == 1) return false;
        var sum = 0;
        for (var i = 0; i < 9; i++) sum += (s[i] - '0') * (10 - i);
        var rem = sum % 11;
        var check = s[9] - '0';
        return rem < 2 ? check == rem : check == (11 - rem);
    }

    public static bool IsValidSheba(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = HrmPersianCalendar.NormalizeDigits(raw).Replace(" ", "").Replace("-", "").Trim().ToUpperInvariant();
        if (s.Length == 24 && s.All(char.IsDigit)) s = "IR" + s;
        if (s.Length != 26 || !s.StartsWith("IR", StringComparison.Ordinal)) return false;
        var digits = s[2..];
        if (!digits.All(char.IsDigit)) return false;
        var rearranged = s[4..] + "1827" + s[2..4];
        return BigInteger.TryParse(rearranged, out var num) && (num % 97 == 1);
    }

    public static string NormalizeSheba(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = HrmPersianCalendar.NormalizeDigits(raw).Replace(" ", "").Replace("-", "").Trim().ToUpperInvariant();
        if (s.Length == 24 && s.All(char.IsDigit)) return "IR" + s;
        return s;
    }

    public static async Task<PreflightReport> BuildPreflightAsync(
        HrmDbContext db, short year, byte monthNo, string? workshopCode = null, CancellationToken ct = default)
    {
        var period = await db.HrmPayPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Year == year && p.MonthNo == monthNo, ct);
        // fail-closed: تنظیمات همین سال لازم است و خروجی قانونی بدون تقویم صریح شعب ثبت نمی‌شود.
        var setting = await db.HrmPaySettings.AsNoTracking().FirstOrDefaultAsync(s => s.Year == year, ct)
            ?? throw new HrPayrollEngine.PayrollNotConfiguredException(
                $"تنظیمات حقوق سال {year} ثبت نشده است؛ خروجی قانونی قابل تهیه نیست.");
        var company = await db.HrmBaseCompanies.AsNoTracking().OrderBy(c => c.Id).FirstOrDefaultAsync(ct);
        var slips = await db.HrmPayPayslips.AsNoTracking()
            .Where(s => s.Year == year && s.MonthNo == monthNo)
            .OrderBy(s => s.PersonId).ToListAsync(ct);
        if (slips.Count > 0)
        {
            var slipIds = slips.Select(x => x.PersonId).Distinct().ToList();
            var monthStart = $"{year:0000}/{monthNo:00}/01";
            var monthEnd = HrmPersianCalendar.MonthEndDate(year, monthNo) ?? $"{year:0000}/{monthNo:00}/30";
            await HrBranchCalendarService.ValidateAttendanceRangeAsync(db, slipIds, monthStart, monthEnd, ct);
        }

        var persons = await db.HrmEmpPersons.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var banks = (await db.HrmEmpBanks.AsNoTracking().ToListAsync(ct))
            .GroupBy(b => b.PersonId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.IsPrimary).First());
        var insurances = (await db.HrmEmpInsurances.AsNoTracking().ToListAsync(ct))
            .GroupBy(i => i.PersonId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First());

        var empRate = setting?.InsuranceEmployeeRate > 0 ? setting.InsuranceEmployeeRate : 0.07m;
        var rows = new List<EmployeeComplianceRow>(slips.Count);

        foreach (var sl in slips)
        {
            persons.TryGetValue(sl.PersonId, out var p);
            banks.TryGetValue(sl.PersonId, out var bk);
            insurances.TryGetValue(sl.PersonId, out var ins);

            var fullName = p == null ? $"پرسنل #{sl.PersonId}" : $"{p.FirstName} {p.LastName}".Trim();
            var natId = HrmPersianCalendar.NormalizeDigits(p?.NationalId).Trim();
            var natOk = IsValidNationalId(natId);

            var insExempt = ins?.IsExempt == true;
            var insNo = HrmPersianCalendar.NormalizeDigits(ins?.InsuranceNo).Trim();
            var insOk = insExempt || (insNo.Length >= 8 && insNo.All(char.IsDigit));

            var sheba = NormalizeSheba(bk?.Sheba);
            var shebaOk = IsValidSheba(sheba);

            var insurable = empRate > 0 ? Math.Round(sl.InsuranceEmployee / empRate, 0) : 0m;
            var employer20 = insExempt ? 0m : Math.Round(insurable * 0.20m, 0);
            var unemployment3 = insExempt ? 0m : Math.Round(insurable * 0.03m, 0);

            var warns = new List<string>();
            if (!natOk) warns.Add("کد ملی نامعتبر یا ناقص");
            if (!insOk) warns.Add("شماره بیمه تأمین اجتماعی ثبت نشده");
            if (!shebaOk) warns.Add("شماره شبا نامعتبر یا ثبت نشده");

            rows.Add(new EmployeeComplianceRow(
                sl.PersonId, p?.PersonnelCode ?? sl.PersonId.ToString(), fullName,
                natId, natOk, insNo, insExempt, insOk,
                bk?.BankName ?? "—", sheba, shebaOk,
                sl.PresentDays > 0 ? sl.PresentDays : sl.WorkDays,
                sl.GrossAmount, insurable, sl.InsuranceEmployee, employer20, unemployment3,
                sl.TaxAmount, sl.NetAmount, warns));
        }

        var rawWs = string.IsNullOrWhiteSpace(workshopCode)
            ? HrmPersianCalendar.NormalizeDigits(company?.RegistrationNo).Trim()
            : HrmPersianCalendar.NormalizeDigits(workshopCode).Trim();
        var paddedWs = rawWs.PadLeft(10, '0');
        var wsCode = paddedWs.Length > 10 ? paddedWs[..10] : paddedWs;

        return new PreflightReport(
            year, monthNo,
            period?.Title ?? $"حقوق {HrPayrollEngine.MonthName(monthNo)} {year}",
            period?.Status ?? "محاسبه‌نشده",
            HrPayrollEngine.IsPeriodLocked(period?.Status),
            company?.Name ?? "سازمان",
            wsCode,
            rows.Count,
            rows.Count(r => r.NationalIdValid),
            rows.Count(r => r.InsuranceValid && !r.InsuranceExempt),
            rows.Count(r => r.InsuranceExempt),
            rows.Count(r => r.ShebaValid),
            rows.Count(r => r.Warnings.Count > 0),
            rows.Sum(r => r.GrossAmount),
            rows.Sum(r => r.InsurableAmount),
            rows.Sum(r => r.InsuranceEmployee),
            rows.Sum(r => r.InsuranceEmployer),
            rows.Sum(r => r.UnemploymentInsurance),
            rows.Sum(r => r.TaxAmount),
            rows.Sum(r => r.NetAmount),
            rows.Where(r => r.ShebaValid && r.NetAmount > 0).Sum(r => r.NetAmount),
            rows);
    }

    public static async Task<byte[]> BuildTaminZipAsync(
        HrmDbContext db, short year, byte monthNo, string? workshopCode = null, string? listNo = null,
        CancellationToken ct = default)
    {
        var report = await BuildPreflightAsync(db, year, monthNo, workshopCode, ct);
        var company = await db.HrmBaseCompanies.AsNoTracking().OrderBy(c => c.Id).FirstOrDefaultAsync(ct);
        var persons = await db.HrmEmpPersons.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var employments = (await db.HrmEmpEmployments.AsNoTracking().ToListAsync(ct))
            .GroupBy(e => e.PersonId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First());
        var positions = await db.HrmBasePositions.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Title, ct);

        var insuredRows = report.Rows.Where(r => !r.InsuranceExempt).ToList();
        var yy = (year % 100).ToString("00");
        var mm = monthNo.ToString("00");
        var lNo = string.IsNullOrWhiteSpace(listNo) ? "01" : HrmPersianCalendar.NormalizeDigits(listNo).Trim();

        var karCols = new (string Name, char Type, byte Len)[]
        {
            ("DSK_ID", 'C', 10), ("DSK_NAME", 'C', 30), ("DSK_FARM", 'C', 30), ("DSK_ADRS", 'C', 40),
            ("DSK_KIND", 'N', 1), ("DSK_YY", 'N', 2), ("DSK_MM", 'N', 2), ("DSK_LISTNO", 'C', 12),
            ("DSK_DISC", 'C', 30), ("DSK_NUM", 'N', 5), ("DSK_TDD", 'N', 6), ("DSK_TROOZ", 'N', 12),
            ("DSK_TMAH", 'N', 12), ("DSK_TMAZ", 'N', 12), ("DSK_TMASH", 'N', 12), ("DSK_TTOTL", 'N', 12),
            ("DSK_TBIME", 'N', 12), ("DSK_TKOSO", 'N', 12), ("DSK_BIC", 'N', 12), ("DSK_RATE", 'N', 2),
            ("DSK_PRATE", 'N', 2), ("DSK_BIMH", 'N', 12), ("MON_PYM", 'C', 3)
        };

        var totalDays = insuredRows.Sum(r => r.WorkDays);
        var totalDaily = insuredRows.Sum(r => r.WorkDays > 0 ? Math.Round(r.InsurableAmount / r.WorkDays, 0) : 0m);
        var karRow = new Dictionary<string, string>
        {
            ["DSK_ID"] = report.WorkshopCode,
            ["DSK_NAME"] = company?.Name ?? "کارگاه",
            ["DSK_FARM"] = company?.LegalName ?? company?.Name ?? "کارفرما",
            ["DSK_ADRS"] = company?.Address ?? "",
            ["DSK_KIND"] = "0",
            ["DSK_YY"] = yy,
            ["DSK_MM"] = mm,
            ["DSK_LISTNO"] = lNo,
            ["DSK_DISC"] = $"لیست بیمه {HrPayrollEngine.MonthName(monthNo)} {year}",
            ["DSK_NUM"] = insuredRows.Count.ToString(),
            ["DSK_TDD"] = totalDays.ToString(),
            ["DSK_TROOZ"] = Math.Round(totalDaily, 0).ToString("0"),
            ["DSK_TMAH"] = Math.Round(insuredRows.Sum(r => r.InsurableAmount), 0).ToString("0"),
            ["DSK_TMAZ"] = "0",
            ["DSK_TMASH"] = Math.Round(insuredRows.Sum(r => r.InsurableAmount), 0).ToString("0"),
            ["DSK_TTOTL"] = Math.Round(insuredRows.Sum(r => r.GrossAmount), 0).ToString("0"),
            ["DSK_TBIME"] = Math.Round(insuredRows.Sum(r => r.InsuranceEmployee), 0).ToString("0"),
            ["DSK_TKOSO"] = Math.Round(insuredRows.Sum(r => r.InsuranceEmployer), 0).ToString("0"),
            ["DSK_BIC"] = Math.Round(insuredRows.Sum(r => r.UnemploymentInsurance), 0).ToString("0"),
            ["DSK_RATE"] = "23",
            ["DSK_PRATE"] = "0",
            ["DSK_BIMH"] = "0",
            ["MON_PYM"] = "000"
        };
        var dskKarBytes = WriteDbf(karCols, new List<Dictionary<string, string>> { karRow });

        var worCols = new (string Name, char Type, byte Len)[]
        {
            ("DSK_ID", 'C', 10), ("DSK_YY", 'N', 2), ("DSK_MM", 'N', 2), ("DSK_LISTNO", 'C', 12),
            ("DSW_ID", 'C', 10), ("DSW_FNAME", 'C', 20), ("DSW_LNAME", 'C', 25), ("DSW_DNAME", 'C', 20),
            ("DSW_IDNO", 'C', 15), ("DSW_IDPLC", 'C', 20), ("DSW_IDATE", 'C', 8), ("DSW_BDATE", 'C', 8),
            ("DSW_SEX", 'C', 4), ("DSW_NAT", 'C', 10), ("DSW_OCP", 'C', 25), ("DSW_SDATE", 'C', 8),
            ("DSW_EDATE", 'C', 8), ("DSW_DD", 'N', 2), ("DSW_ROOZ", 'N', 12), ("DSW_MAH", 'N', 12),
            ("DSW_MAZ", 'N', 12), ("DSW_MASH", 'N', 12), ("DSW_TOTL", 'N', 12), ("DSW_BIME", 'N', 12),
            ("DSW_PRATE", 'N', 2), ("DSW_JOB", 'C', 6), ("PER_NATCOD", 'C', 10)
        };

        var worData = new List<Dictionary<string, string>>(insuredRows.Count);
        foreach (var r in insuredRows)
        {
            persons.TryGetValue(r.PersonId, out var p);
            employments.TryGetValue(r.PersonId, out var emp);
            var jobTitle = emp?.PositionId != null && positions.TryGetValue(emp.PositionId.Value, out var pt) ? pt : "کارمند";
            var daily = r.WorkDays > 0 ? Math.Round(r.InsurableAmount / r.WorkDays, 0) : 0m;

            worData.Add(new Dictionary<string, string>
            {
                ["DSK_ID"] = report.WorkshopCode,
                ["DSK_YY"] = yy,
                ["DSK_MM"] = mm,
                ["DSK_LISTNO"] = lNo,
                ["DSW_ID"] = r.InsuranceNo,
                ["DSW_FNAME"] = p?.FirstName ?? "",
                ["DSW_LNAME"] = p?.LastName ?? "",
                ["DSW_DNAME"] = p?.FatherName ?? "",
                ["DSW_IDNO"] = HrmPersianCalendar.NormalizeDigits(p?.BirthCertNo),
                ["DSW_IDPLC"] = p?.BirthPlace ?? "",
                ["DSW_IDATE"] = CompactJalali8(p?.BirthDate),
                ["DSW_BDATE"] = CompactJalali8(p?.BirthDate),
                ["DSW_SEX"] = p?.Gender == 2 ? "زن" : "مرد",
                ["DSW_NAT"] = "ایرانی",
                ["DSW_OCP"] = jobTitle,
                ["DSW_SDATE"] = CompactJalali8(emp?.HireDate),
                ["DSW_EDATE"] = CompactJalali8(emp?.EndDate),
                ["DSW_DD"] = Math.Clamp(r.WorkDays, 0, 31).ToString(),
                ["DSW_ROOZ"] = daily.ToString("0"),
                ["DSW_MAH"] = Math.Round(r.InsurableAmount, 0).ToString("0"),
                ["DSW_MAZ"] = "0",
                ["DSW_MASH"] = Math.Round(r.InsurableAmount, 0).ToString("0"),
                ["DSW_TOTL"] = Math.Round(r.GrossAmount, 0).ToString("0"),
                ["DSW_BIME"] = Math.Round(r.InsuranceEmployee, 0).ToString("0"),
                ["DSW_PRATE"] = "0",
                ["DSW_JOB"] = "000000",
                ["PER_NATCOD"] = r.NationalId
            });
        }
        var dskWorBytes = WriteDbf(worCols, worData);
        var reviewCsv = BuildTaminCsvBytes(report);

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            WriteZipEntry(zip, "DSKKAR00.DBF", dskKarBytes);
            WriteZipEntry(zip, "DSKWOR00.DBF", dskWorBytes);
            WriteZipEntry(zip, $"Tamin_Review_{year}_{mm}.csv", reviewCsv);
        }
        return ms.ToArray();
    }

    public static byte[] BuildTaminCsvBytes(PreflightReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ردیف,کد پرسنلی,نام و نام خانوادگی,کد ملی,شماره بیمه,روز کارکرد,مشمول بیمه (ریال),ناخالص کل (ریال),سهم بیمه‌شده ۷٪,سهم کارفرما ۲۰٪,بیمه بیکاری ۳٪,وضعیت");
        var i = 1;
        foreach (var r in report.Rows)
        {
            sb.AppendLine(string.Join(",",
                i++, Csv(r.PersonnelCode), Csv(r.FullName), Csv(r.NationalId), Csv(r.InsuranceNo),
                r.WorkDays, r.InsurableAmount.ToString("0"), r.GrossAmount.ToString("0"),
                r.InsuranceEmployee.ToString("0"), r.InsuranceEmployer.ToString("0"), r.UnemploymentInsurance.ToString("0"),
                Csv(r.InsuranceExempt ? "معاف از بیمه" : (r.InsuranceValid ? "آماده ارسال" : "نیاز به تکمیل شماره بیمه"))));
        }
        return Utf8Bom(sb.ToString());
    }

    public static async Task<byte[]> BuildTaxZipAsync(HrmDbContext db, short year, byte monthNo, CancellationToken ct = default)
    {
        var report = await BuildPreflightAsync(db, year, monthNo, null, ct);
        var company = await db.HrmBaseCompanies.AsNoTracking().OrderBy(c => c.Id).FirstOrDefaultAsync(ct);
        var persons = await db.HrmEmpPersons.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var employments = (await db.HrmEmpEmployments.AsNoTracking().ToListAsync(ct))
            .GroupBy(e => e.PersonId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First());
        var mm = monthNo.ToString("00");
        var yy = (year % 100).ToString("00");

        var wp = new StringBuilder();
        wp.AppendLine($"{year},{monthNo},{HrmPersianCalendar.NormalizeDigits(company?.EconomicCode)},{HrmPersianCalendar.NormalizeDigits(company?.NationalId)},{report.TotalSlips},{report.TotalGross:0},{report.TotalTax:0}");

        var wk = new StringBuilder();
        var wh = new StringBuilder();
        var csv = new StringBuilder();
        csv.AppendLine("ردیف,کد پرسنلی,نام و نام خانوادگی,کد ملی,ناخالص ماهانه (ریال),بیمه کارمند (ریال),مالیات حقوق (ریال),خالص پرداختی (ریال),وضعیت کد ملی");

        var idx = 1;
        foreach (var r in report.Rows)
        {
            persons.TryGetValue(r.PersonId, out var p);
            employments.TryGetValue(r.PersonId, out var emp);
            wk.AppendLine($"{r.NationalId},{SanitizeTxt(p?.FirstName)},{SanitizeTxt(p?.LastName)},{SanitizeTxt(p?.FatherName)},{CompactJalali8(emp?.HireDate)},{r.PersonnelCode}");
            wh.AppendLine($"{year},{monthNo},{r.NationalId},{r.WorkDays},{r.GrossAmount:0},{r.InsuranceEmployee:0},{r.TaxAmount:0},{r.NetAmount:0}");
            csv.AppendLine(string.Join(",",
                idx++, Csv(r.PersonnelCode), Csv(r.FullName), Csv(r.NationalId),
                r.GrossAmount.ToString("0"), r.InsuranceEmployee.ToString("0"),
                r.TaxAmount.ToString("0"), r.NetAmount.ToString("0"),
                Csv(r.NationalIdValid ? "معتبر" : "نامعتبر")));
        }

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            WriteZipEntry(zip, $"WP{yy}{mm}.txt", Utf8Bom(wp.ToString()));
            WriteZipEntry(zip, $"WK{yy}{mm}.txt", Utf8Bom(wk.ToString()));
            WriteZipEntry(zip, $"WH{yy}{mm}.txt", Utf8Bom(wh.ToString()));
            WriteZipEntry(zip, $"Tax_Review_{year}_{mm}.csv", Utf8Bom(csv.ToString()));
        }
        return ms.ToArray();
    }

    public static byte[] BuildBankCsvBytes(PreflightReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ردیف,کد پرسنلی,نام و نام خانوادگی,کد ملی,نام بانک,شماره شبا (IBAN),مبلغ خالص پرداختی (ریال),شرح واریز,وضعیت شبا");
        var i = 1;
        var desc = $"حقوق {HrPayrollEngine.MonthName(report.MonthNo)} {report.Year}";
        foreach (var r in report.Rows)
        {
            sb.AppendLine(string.Join(",",
                i++, Csv(r.PersonnelCode), Csv(r.FullName), Csv(r.NationalId),
                Csv(r.BankName), Csv(r.Sheba), r.NetAmount.ToString("0"),
                Csv(desc), Csv(r.ShebaValid ? "معتبر — آماده واریز" : "نیاز به اصلاح شبا")));
        }
        return Utf8Bom(sb.ToString());
    }

    public static byte[] BuildBankPayaXmlBytes(PreflightReport report)
    {
        var ready = report.Rows.Where(r => r.ShebaValid && r.NetAmount > 0).ToList();
        var batchId = $"HRM-PAY-{report.Year}{report.MonthNo:00}-{HrmPersianCalendar.NowIran():HHmmss}";
        var desc = $"حقوق {HrPayrollEngine.MonthName(report.MonthNo)} {report.Year}";

        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement("PayaGroupTransfer",
                new XElement("Header",
                    new XElement("BatchId", batchId),
                    new XElement("CreatedDateJalali", HrmPersianCalendar.Today()),
                    new XElement("CompanyName", report.CompanyName),
                    new XElement("Period", $"{report.Year}/{report.MonthNo:00}"),
                    new XElement("Currency", "IRR"),
                    new XElement("TransactionCount", ready.Count),
                    new XElement("TotalAmountRial", ready.Sum(x => x.NetAmount).ToString("0"))
                ),
                new XElement("Transactions",
                    ready.Select((r, idx) => new XElement("Transaction",
                        new XAttribute("Row", idx + 1),
                        new XElement("PersonnelCode", r.PersonnelCode),
                        new XElement("BeneficiaryName", r.FullName),
                        new XElement("NationalId", r.NationalId),
                        new XElement("BankName", r.BankName),
                        new XElement("DestinationIban", r.Sheba),
                        new XElement("AmountRial", r.NetAmount.ToString("0")),
                        new XElement("Description", desc)
                    ))
                )
            )
        );
        return Utf8Bom(doc.ToString());
    }

    public static byte[] BuildEidiSanavatCsvBytes(HrIranLaborCalculator.EidiSanavatReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ردیف,کد پرسنلی,نام و نام خانوادگی,واحد,تاریخ استخدام,سابقه کل (روز),کارکرد سال (روز),حقوق پایه,عیدی ناخالص,مالیات عیدی,عیدی خالص,ذخیره سنوات سالانه,جمع سنوات کل سابقه");
        var i = 1;
        foreach (var r in report.Rows)
        {
            sb.AppendLine(string.Join(",",
                i++, Csv(r.PersonnelCode), Csv(r.FullName), Csv(r.UnitName), Csv(r.HireDate),
                r.ServiceDaysTotal, r.WorkedDaysInYear, r.BaseSalary.ToString("0"),
                r.EidiGross.ToString("0"), r.EidiTax.ToString("0"), r.EidiNet.ToString("0"),
                r.AnnualSanavat.ToString("0"), r.CumulativeSanavat.ToString("0")));
        }
        return Utf8Bom(sb.ToString());
    }

    private static byte[] WriteDbf((string Name, char Type, byte Len)[] columns, List<Dictionary<string, string>> rows)
    {
        var enc = Encoding.UTF8;
        var headerLen = (short)(32 + columns.Length * 32 + 1);
        var recordLen = (short)(1 + columns.Sum(c => c.Len));
        var now = DateTime.UtcNow;

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);

        bw.Write((byte)0x03);
        bw.Write((byte)(now.Year - 1900));
        bw.Write((byte)now.Month);
        bw.Write((byte)now.Day);
        bw.Write(rows.Count);
        bw.Write(headerLen);
        bw.Write(recordLen);
        bw.Write(new byte[20]);

        foreach (var (name, type, len) in columns)
        {
            var nameBytes = new byte[11];
            var src = Encoding.ASCII.GetBytes(name.Length > 10 ? name[..10] : name);
            Array.Copy(src, nameBytes, src.Length);
            bw.Write(nameBytes);
            bw.Write((byte)type);
            bw.Write(0);
            bw.Write(len);
            bw.Write((byte)0);
            bw.Write(new byte[14]);
        }
        bw.Write((byte)0x0D);

        foreach (var row in rows)
        {
            bw.Write((byte)0x20);
            foreach (var (name, type, len) in columns)
            {
                row.TryGetValue(name, out var val);
                val ??= "";
                var fieldBuf = new byte[len];
                for (var b = 0; b < len; b++) fieldBuf[b] = 0x20;
                var raw = enc.GetBytes(val);
                var copyLen = Math.Min(raw.Length, len);
                if (type == 'N')
                    Array.Copy(raw, 0, fieldBuf, len - copyLen, copyLen);
                else
                    Array.Copy(raw, 0, fieldBuf, 0, copyLen);
                bw.Write(fieldBuf);
            }
        }
        bw.Write((byte)0x1A);
        bw.Flush();
        return ms.ToArray();
    }

    private static void WriteZipEntry(ZipArchive zip, string name, byte[] content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var s = entry.Open();
        s.Write(content, 0, content.Length);
    }

    private static byte[] Utf8Bom(string text)
        => Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray();

    private static string Csv(string? s)
        => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";

    private static string SanitizeTxt(string? s)
        => (s ?? "").Replace(",", " ").Replace("\r", " ").Replace("\n", " ").Trim();

    private static string CompactJalali8(string? jalali)
    {
        if (string.IsNullOrWhiteSpace(jalali)) return "";
        var digits = new string(HrmPersianCalendar.NormalizeDigits(jalali).Where(char.IsDigit).ToArray());
        return digits.Length >= 8 ? digits[..8] : digits;
    }
}
