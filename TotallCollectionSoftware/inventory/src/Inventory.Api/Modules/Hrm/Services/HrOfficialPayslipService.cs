using System.Net;
using System.Text;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// تولیدکنندهٔ فیش حقوقی رسمی آمادهٔ چاپ و ذخیرهٔ PDF (تکی و گروهی A4/A5):
/// • کاملاً مستقل و بدون وابستگی به CDN بیرونی (چاپ تمیز در مرورگر و آفلاین)
/// • تبدیل خودکار مبلغ خالص پرداختی به حروف فارسی
/// • جدول دو ستونه رسمی مزایا و کسورات، اطلاعات شبا، سهم بیمه کارفرما و کادر مهر و امضا
/// • حفاظت کامل در برابر XSS با <see cref="WebUtility.HtmlEncode(string?)"/>
/// </summary>
public static class HrOfficialPayslipService
{
    public sealed record PayslipPrintData(
        string CompanyName,
        string CompanyLegalName,
        string CompanyNationalId,
        short Year,
        byte MonthNo,
        string PeriodTitle,
        string PersonnelCode,
        string FullName,
        string NationalId,
        string UnitName,
        string PositionTitle,
        string EmploymentType,
        string InsuranceNo,
        string BankName,
        string Sheba,
        HrmPayPayslip Slip,
        List<HrmPayPayslipLine> Earnings,
        List<HrmPayPayslipLine> Deductions);

    private static readonly string[] Ones =
        { "", "یک", "دو", "سه", "چهار", "پنج", "شش", "هفت", "هشت", "نه" };
    private static readonly string[] Teens =
        { "ده", "یازده", "دوازده", "سیزده", "چهارده", "پانزده", "شانزده", "هفده", "هجده", "نوزده" };
    private static readonly string[] Tens =
        { "", "", "بیست", "سی", "چهل", "پنجاه", "شصت", "هفتاد", "هشتاد", "نود" };
    private static readonly string[] Hundreds =
        { "", "صد", "دویست", "سیصد", "چهارصد", "پانصد", "ششصد", "هفتصد", "هشتصد", "نهصد" };
    private static readonly string[] Scales =
        { "", "هزار", "میلیون", "میلیارد", "تریلیون" };

    /// <summary>تبدیل عدد صحیح ریالی به حروف فارسی معیار.</summary>
    public static string NumberToPersianWords(long number)
    {
        if (number == 0) return "صفر";
        if (number < 0) return "منفی " + NumberToPersianWords(-number);

        var parts = new List<string>();
        var scaleIdx = 0;
        while (number > 0 && scaleIdx < Scales.Length)
        {
            var chunk = (int)(number % 1000);
            if (chunk > 0)
            {
                var words = ThreeDigitsToWords(chunk);
                if (!string.IsNullOrEmpty(Scales[scaleIdx]))
                    words = $"{words} {Scales[scaleIdx]}";
                parts.Insert(0, words);
            }
            number /= 1000;
            scaleIdx++;
        }
        return string.Join(" و ", parts);
    }

    private static string ThreeDigitsToWords(int n)
    {
        var p = new List<string>();
        var h = n / 100;
        var rem = n % 100;
        if (h > 0) p.Add(Hundreds[h]);
        if (rem >= 10 && rem <= 19)
        {
            p.Add(Teens[rem - 10]);
        }
        else
        {
            var t = rem / 10;
            var o = rem % 10;
            if (t > 0) p.Add(Tens[t]);
            if (o > 0) p.Add(Ones[o]);
        }
        return string.Join(" و ", p);
    }

    public static async Task<string?> BuildSinglePayslipHtmlAsync(HrmDbContext db, int payslipId, CancellationToken ct = default)
    {
        var slip = await db.HrmPayPayslips.AsNoTracking().FirstOrDefaultAsync(s => s.Id == payslipId, ct);
        if (slip == null) return null;
        var items = await LoadPrintDataAsync(db, new List<HrmPayPayslip> { slip }, ct);
        return BuildDocumentHtml(items, $"فیش حقوقی {items[0].FullName} — {items[0].PeriodTitle}");
    }

    public static async Task<string> BuildBatchPayslipsHtmlAsync(HrmDbContext db, short year, byte monthNo, CancellationToken ct = default)
    {
        var slips = await db.HrmPayPayslips.AsNoTracking()
            .Where(s => s.Year == year && s.MonthNo == monthNo)
            .OrderBy(s => s.PersonId)
            .ToListAsync(ct);
        var items = await LoadPrintDataAsync(db, slips, ct);
        var title = $"فیش‌های حقوقی {HrPayrollEngine.MonthName(monthNo)} {year}";
        return BuildDocumentHtml(items, title);
    }

    private static async Task<List<PayslipPrintData>> LoadPrintDataAsync(
        HrmDbContext db, List<HrmPayPayslip> slips, CancellationToken ct)
    {
        if (slips.Count == 0) return new List<PayslipPrintData>();

        var company = await db.HrmBaseCompanies.AsNoTracking().OrderBy(c => c.Id).FirstOrDefaultAsync(ct);
        var personIds = slips.Select(s => s.PersonId).Distinct().ToList();
        var slipIds = slips.Select(s => s.Id).ToList();

        var persons = await db.HrmEmpPersons.AsNoTracking()
            .Where(p => personIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var employments = (await db.HrmEmpEmployments.AsNoTracking()
            .Where(e => personIds.Contains(e.PersonId)).ToListAsync(ct))
            .GroupBy(e => e.PersonId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First());
        var banks = (await db.HrmEmpBanks.AsNoTracking()
            .Where(b => personIds.Contains(b.PersonId)).ToListAsync(ct))
            .GroupBy(b => b.PersonId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.IsPrimary).First());
        var insurances = (await db.HrmEmpInsurances.AsNoTracking()
            .Where(i => personIds.Contains(i.PersonId)).ToListAsync(ct))
            .GroupBy(i => i.PersonId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First());
        var units = await db.HrmBaseOrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var positions = await db.HrmBasePositions.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Title, ct);
        var allLines = (await db.HrmPayPayslipLines.AsNoTracking()
            .Where(l => slipIds.Contains(l.PayslipId)).OrderBy(l => l.SortNo).ToListAsync(ct))
            .GroupBy(l => l.PayslipId).ToDictionary(g => g.Key, g => g.ToList());

        var result = new List<PayslipPrintData>(slips.Count);
        foreach (var sl in slips)
        {
            persons.TryGetValue(sl.PersonId, out var p);
            employments.TryGetValue(sl.PersonId, out var emp);
            banks.TryGetValue(sl.PersonId, out var bk);
            insurances.TryGetValue(sl.PersonId, out var ins);
            allLines.TryGetValue(sl.Id, out var lines);
            lines ??= new List<HrmPayPayslipLine>();

            var unitName = emp?.OrgUnitId != null && units.TryGetValue(emp.OrgUnitId.Value, out var u) ? u : "—";
            var posTitle = emp?.PositionId != null && positions.TryGetValue(emp.PositionId.Value, out var pt) ? pt : "—";

            result.Add(new PayslipPrintData(
                company?.Name ?? "سازمان",
                company?.LegalName ?? company?.Name ?? "سازمان",
                company?.NationalId ?? "—",
                sl.Year, sl.MonthNo,
                $"{HrPayrollEngine.MonthName(sl.MonthNo)} {sl.Year}",
                p?.PersonnelCode ?? sl.PersonId.ToString(),
                p == null ? $"پرسنل #{sl.PersonId}" : $"{p.FirstName} {p.LastName}".Trim(),
                p?.NationalId ?? "—",
                unitName, posTitle, emp?.EmploymentType ?? "—",
                ins?.InsuranceNo ?? "—",
                bk?.BankName ?? "—",
                bk?.Sheba ?? "—",
                sl,
                lines.Where(l => l.Kind == "مزایا").ToList(),
                lines.Where(l => l.Kind == "کسور").ToList()));
        }
        return result;
    }

    /// <summary>تولید سند HTML کامل و آمادهٔ چاپ/PDF برای یک یا چند فیش حقوقی.</summary>
    public static string BuildDocumentHtml(List<PayslipPrintData> slips, string docTitle)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"fa\" dir=\"rtl\">");
        sb.AppendLine("<head><meta charset=\"utf-8\" />");
        sb.AppendLine($"<title>{E(docTitle)}</title>");
        sb.AppendLine("""
<style>
  @page { size: A4 portrait; margin: 12mm; }
  * { box-sizing: border-box; }
  body { font-family: 'Vazirmatn', 'IRANSans', Tahoma, 'Segoe UI', sans-serif; background: #eef2f7; color: #0f172a; margin: 0; padding: 20px; direction: rtl; }
  .toolbar { max-width: 820px; margin: 0 auto 16px; background: #1e1b4b; color: #fff; padding: 12px 18px; border-radius: 12px; display: flex; justify-content: space-between; align-items: center; gap: 12px; }
  .toolbar button { background: #10b981; color: #fff; border: 0; border-radius: 8px; padding: 8px 18px; font-weight: 700; font-family: inherit; cursor: pointer; font-size: 13px; }
  .toolbar button.sec { background: rgba(255,255,255,.15); margin-right: 6px; }
  .sheet { max-width: 820px; margin: 0 auto 24px; background: #fff; border: 1px solid #cbd5e1; border-radius: 14px; overflow: hidden; box-shadow: 0 10px 30px rgba(15,23,42,.08); page-break-after: always; }
  .sheet:last-child { page-break-after: auto; }
  .head { background: linear-gradient(135deg, #1b1035, #4c1d95); color: #fff; padding: 18px 22px; display: flex; justify-content: space-between; align-items: center; border-bottom: 4px solid #10b981; }
  .co-name { font-size: 18px; font-weight: 800; }
  .co-sub { font-size: 11px; opacity: .82; margin-top: 3px; }
  .slip-badge { background: rgba(255,255,255,.14); border: 1px solid rgba(255,255,255,.28); border-radius: 10px; padding: 8px 14px; text-align: center; }
  .slip-badge .t { font-size: 11px; opacity: .82; }
  .slip-badge .v { font-size: 15px; font-weight: 800; margin-top: 2px; }
  .meta-grid { display: grid; grid-template-columns: repeat(4, 1fr); gap: 8px; padding: 14px 22px; background: #f8fafc; border-bottom: 1px solid #e2e8f0; font-size: 12px; }
  .meta-cell small { display: block; color: #64748b; font-size: 10.5px; }
  .meta-cell b { color: #0f172a; font-weight: 700; }
  .att-strip { display: grid; grid-template-columns: repeat(5, 1fr); gap: 8px; padding: 10px 22px; border-bottom: 1px solid #e2e8f0; background: #fff; text-align: center; }
  .att-pill { background: #f1f5f9; border-radius: 8px; padding: 6px 8px; }
  .att-pill small { display: block; font-size: 10px; color: #64748b; }
  .att-pill b { font-size: 13px; color: #1e293b; }
  .cols { display: grid; grid-template-columns: 1fr 1fr; border-bottom: 1px solid #e2e8f0; }
  .col { padding: 14px 18px; }
  .col.earn { border-left: 1px solid #e2e8f0; }
  .col-cap { font-size: 13px; font-weight: 800; padding: 6px 10px; border-radius: 8px; margin-bottom: 8px; display: flex; justify-content: space-between; }
  .col-cap.earn { background: #ecfdf5; color: #047857; }
  .col-cap.ded { background: #fef2f2; color: #b91c1c; }
  table.lines { width: 100%; border-collapse: collapse; font-size: 12px; }
  table.lines td { padding: 6px 4px; border-bottom: 1px dashed #e2e8f0; vertical-align: top; }
  table.lines tr:last-child td { border-bottom: 0; }
  .basis { font-size: 10px; color: #64748b; }
  .amt { text-align: left; font-weight: 700; white-space: nowrap; font-variant-numeric: tabular-nums; }
  .sub-row { display: flex; justify-content: space-between; margin-top: 10px; padding: 8px 10px; border-radius: 8px; font-size: 12.5px; font-weight: 800; }
  .sub-row.earn { background: #f0fdf4; color: #065f46; }
  .sub-row.ded { background: #fff1f2; color: #9f1239; }
  .net-bar { margin: 14px 22px; background: linear-gradient(135deg, #064e3b, #059669); color: #fff; border-radius: 12px; padding: 14px 18px; display: flex; justify-content: space-between; align-items: center; gap: 14px; }
  .net-words { font-size: 11.5px; opacity: .9; margin-top: 4px; }
  .net-num { font-size: 20px; font-weight: 900; white-space: nowrap; }
  .bank-row { padding: 0 22px 14px; display: flex; justify-content: space-between; flex-wrap: wrap; gap: 10px; font-size: 11.5px; color: #475569; }
  .sign-row { display: grid; grid-template-columns: repeat(3, 1fr); gap: 16px; padding: 14px 22px 22px; border-top: 1px dashed #cbd5e1; text-align: center; font-size: 11.5px; color: #475569; }
  .sign-box { min-height: 54px; display: flex; flex-direction: column; justify-content: space-between; }
  .sign-line { border-bottom: 1px dotted #94a3b8; width: 75%; margin: 28px auto 0; }
  @media print {
    body { background: #fff; padding: 0; }
    .toolbar { display: none !important; }
    .sheet { box-shadow: none; border: 1px solid #94a3b8; border-radius: 0; margin: 0; max-width: none; }
    .head, .net-bar, .col-cap, .att-pill, .sub-row { -webkit-print-color-adjust: exact; print-color-adjust: exact; }
  }
</style>
</head>
<body>
""");

        sb.AppendLine($"""
<div class="toolbar">
  <div><b>{E(docTitle)}</b> · تعداد فیش: {slips.Count}</div>
  <div>
    <button onclick="window.print()">چاپ / ذخیره PDF</button>
    <button class="sec" onclick="window.close()">بستن</button>
  </div>
</div>
""");

        if (slips.Count == 0)
        {
            sb.AppendLine("<div class=\"sheet\" style=\"padding:40px;text-align:center\">فیش حقوقی برای چاپ یافت نشد.</div>");
        }

        foreach (var s in slips)
        {
            var totalDed = s.Deductions.Sum(d => d.Amount);
            var netRounded = (long)Math.Round(s.Slip.NetAmount, 0);
            var words = NumberToPersianWords(netRounded) + " ریال";
            var refCode = $"PAY-{s.Year}{s.MonthNo:00}-{s.Slip.Id:D5}";

            sb.AppendLine("<div class=\"sheet\">");
            sb.AppendLine($"""
  <div class="head">
    <div>
      <div class="co-name">{E(s.CompanyName)}</div>
      <div class="co-sub">{E(s.CompanyLegalName)} · شناسه ملی: {E(s.CompanyNationalId)} · کد فیش: <span dir="ltr">{E(refCode)}</span></div>
    </div>
    <div class="slip-badge">
      <div class="t">فیش رسمی حقوق و دستمزد</div>
      <div class="v">{E(s.PeriodTitle)}</div>
    </div>
  </div>
  <div class="meta-grid">
    <div class="meta-cell"><small>نام و نام خانوادگی</small><b>{E(s.FullName)}</b></div>
    <div class="meta-cell"><small>کد پرسنلی</small><b dir="ltr">{E(s.PersonnelCode)}</b></div>
    <div class="meta-cell"><small>کد ملی</small><b dir="ltr">{E(s.NationalId)}</b></div>
    <div class="meta-cell"><small>شماره بیمه</small><b dir="ltr">{E(s.InsuranceNo)}</b></div>
    <div class="meta-cell"><small>واحد سازمانی</small><b>{E(s.UnitName)}</b></div>
    <div class="meta-cell"><small>سمت / شغل</small><b>{E(s.PositionTitle)}</b></div>
    <div class="meta-cell"><small>نوع استخدام</small><b>{E(s.EmploymentType)}</b></div>
    <div class="meta-cell"><small>وضعیت فیش</small><b>{E(s.Slip.Status)}</b></div>
  </div>
  <div class="att-strip">
    <div class="att-pill"><small>روز کاری دوره</small><b>{s.Slip.WorkDays} روز</b></div>
    <div class="att-pill"><small>روز حضور</small><b>{s.Slip.PresentDays} روز</b></div>
    <div class="att-pill"><small>مرخصی</small><b>{s.Slip.LeaveDays} روز</b></div>
    <div class="att-pill"><small>غیبت</small><b>{s.Slip.AbsentDays} روز</b></div>
    <div class="att-pill"><small>اضافه‌کاری</small><b>{s.Slip.OvertimeHours:0.##} ساعت</b></div>
  </div>
  <div class="cols">
    <div class="col earn">
      <div class="col-cap earn"><span>حقوق و مزایا</span><span>مبلغ (ریال)</span></div>
      <table class="lines">
""");
            foreach (var e in s.Earnings)
            {
                sb.AppendLine($"        <tr><td><div>{E(e.Title)}</div><div class=\"basis\">{E(e.Basis)}</div></td><td class=\"amt\">{e.Amount:N0}</td></tr>");
            }
            sb.AppendLine($"""
      </table>
      <div class="sub-row earn"><span>جمع کل مزایا (ناخالص)</span><span>{s.Slip.GrossAmount:N0} ریال</span></div>
    </div>
    <div class="col ded">
      <div class="col-cap ded"><span>کسورات و تعهدات</span><span>مبلغ (ریال)</span></div>
      <table class="lines">
""");
            foreach (var d in s.Deductions)
            {
                sb.AppendLine($"        <tr><td><div>{E(d.Title)}</div><div class=\"basis\">{E(d.Basis)}</div></td><td class=\"amt\">{d.Amount:N0}</td></tr>");
            }
            sb.AppendLine($"""
      </table>
      <div class="sub-row ded"><span>جمع کل کسورات</span><span>{totalDed:N0} ریال</span></div>
    </div>
  </div>
  <div class="net-bar">
    <div>
      <div style="font-size:12px;opacity:.85">خالص قابل پرداخت به پرسنل</div>
      <div class="net-words">به حروف: <b>{E(words)}</b></div>
    </div>
    <div class="net-num">{s.Slip.NetAmount:N0} <span style="font-size:12px;font-weight:600">ریال</span></div>
  </div>
  <div class="bank-row">
    <div>بانک عامل: <b>{E(s.BankName)}</b></div>
    <div>شماره شبا: <b dir="ltr">{E(s.Sheba)}</b></div>
    <div>بیمه سهم کارفرما (۲۳٪): <b>{s.Slip.InsuranceEmployer:N0} ریال</b></div>
    <div>تاریخ چاپ: <b dir="ltr">{E(HrmPersianCalendar.Today())}</b></div>
  </div>
  <div class="sign-row">
    <div class="sign-box"><div>امور اداری و منابع انسانی</div><div class="sign-line"></div></div>
    <div class="sign-box"><div>مدیریت مالی و حسابداری</div><div class="sign-line"></div></div>
    <div class="sign-box"><div>امضای پرسنل (دریافت‌کننده)</div><div class="sign-line"></div></div>
  </div>
</div>
""");
        }

        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
}
