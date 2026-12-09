using System.Globalization;
using System.Text;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Shared;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

// =====================================================================
// فاز ۱۷ — سابقهٔ بیمهٔ ماه‌به‌ماه
// منطق خالص (بدون EF) در HrInsuranceCalc، و لایهٔ سرویس روی HrmDbContext.
// =====================================================================

/// <summary>ورودی محاسبهٔ سهم‌های بیمه برای یک ماه.</summary>
public sealed record InsCalcInput(
    decimal WageBase,
    decimal EmployeeRatePct = 7m,
    decimal EmployerRatePct = 23m,
    decimal GovRatePct = 3m,
    decimal CeilingWageBase = 0m,
    int Days = 30,
    int DaysPerMonth = 30);

/// <summary>نتیجهٔ محاسبه — همه به ریال.</summary>
public sealed record InsCalcResult(
    decimal WageBase, decimal EffectiveWageBase, decimal EmployeeShare,
    decimal EmployerShare, decimal GovShare, decimal Total, bool Capped, int Days);

/// <summary>نتیجهٔ تطبیق یک ماه با فیش حقوقی.</summary>
public sealed record InsMatchRow(
    short Year, byte MonthNo, decimal? WageBase, decimal? PayrollGross,
    decimal? Diff, decimal? DiffPct, string Verdict, int? Days);

public static class HrInsuranceCalc
{
    // ---------------- نرمال‌سازی
    /// <summary>سال/ماه را در بازهٔ معتبر شمسی نگه می‌دارد (ماه ۱..۱۲).</summary>
    public static (short Year, byte Month) Normalize(short year, int month)
    {
        while (month > 12) { month -= 12; year++; }
        while (month < 1) { month += 12; year--; }
        return (year, (byte)month);
    }

    public static string Key(short year, byte month) => $"{year:D4}/{month:D2}";

    public static string MonthName(byte m) => m switch
    {
        1 => "فروردین", 2 => "اردیبهشت", 3 => "خرداد", 4 => "تیر",
        5 => "مرداد", 6 => "شهریور", 7 => "مهر", 8 => "آبان",
        9 => "آذر", 10 => "دی", 11 => "بهمن", 12 => "اسفند",
        _ => "—"
    };

    // ---------------- محاسبه
    /// <summary>
    /// محاسبهٔ سهم‌های بیمه. اگر سقف تعریف شده باشد و دستمزد از آن بیشتر باشد،
    /// مبنای مؤثر برابر سقف می‌شود و Capped=true.
    /// اگر روزها کمتر از روزهای ماه باشد، مبنا به نسبت روز محاسبه می‌شود.
    /// </summary>
    public static InsCalcResult Compute(InsCalcInput i)
    {
        var wage = i.WageBase < 0 ? 0 : i.WageBase;
        var days = i.Days <= 0 ? 0 : Math.Min(i.Days, Math.Max(i.DaysPerMonth, 1));

        var capped = false;
        var effective = wage;
        if (i.CeilingWageBase > 0 && wage > i.CeilingWageBase)
        {
            effective = i.CeilingWageBase;
            capped = true;
        }

        // نسبت روز: ۳۰ روز معادل ماه کامل
        var baseDays = i.DaysPerMonth <= 0 ? 30 : i.DaysPerMonth;
        var dayRatio = days >= baseDays ? 1m : (decimal)days / baseDays;
        var prorated = Math.Round(effective * dayRatio, 0, MidpointRounding.AwayFromZero);

        var emp = Math.Round(prorated * i.EmployeeRatePct / 100m, 0, MidpointRounding.AwayFromZero);
        var empr = Math.Round(prorated * i.EmployerRatePct / 100m, 0, MidpointRounding.AwayFromZero);
        var gov = Math.Round(prorated * i.GovRatePct / 100m, 0, MidpointRounding.AwayFromZero);

        return new InsCalcResult(wage, prorated, emp, empr, gov, emp + empr + gov, capped, days);
    }

    /// <summary>سقف بیمه از تنظیمات سال؛ اگر نبود صفر (بدون سقف).</summary>
    public static decimal CeilingOf(HrmInsSetting? s) => s?.CeilingWageBase ?? 0m;

    // ---------------- تطبیق
    /// <summary>
    /// تطبیق دستمزد مبنای بیمه با حقوق پرداختی همان ماه.
    /// آستانهٔ ۵٪ برای اختلاف مجاز در نظر گرفته شده (گردکردن، مزایای غیرمشمول).
    /// </summary>
    public static InsMatchRow Match(int year, int month, decimal? wageBase, decimal? payrollGross, int? days,
                                    decimal tolerancePct = 5m)
    {
        var y = (short)year; var m = (byte)month;

        if (wageBase is null or 0 && payrollGross is null or 0)
            return new InsMatchRow(y, m, wageBase, payrollGross, null, null, "هر دو خالی", days);

        if (wageBase is null or 0)
            return new InsMatchRow(y, m, wageBase, payrollGross, null, null, "بیمه ثبت نشده", days);

        if (payrollGross is null or 0)
            return new InsMatchRow(y, m, wageBase, payrollGross, null, null, "فیش حقوقی ندارد", days);

        var diff = wageBase.Value - payrollGross.Value;
        var pct = payrollGross.Value == 0 ? 0m : Math.Round(Math.Abs(diff) / payrollGross.Value * 100m, 1);

        var verdict = pct <= tolerancePct ? "منطبق" : diff < 0 ? "بیمه کمتر از حقوق" : "بیمه بیشتر از حقوق";
        return new InsMatchRow(y, m, wageBase, payrollGross, diff, pct, verdict, days);
    }

    /// <summary>ماه‌های غایب بین دو ماه (شامل هر دو سر) — برای یافتن شکاف سابقه.</summary>
    public static List<(short Year, byte Month)> MonthRange(short fromYear, byte fromMonth, short toYear, byte toMonth)
    {
        var list = new List<(short, byte)>();
        var y = fromYear; var m = (int)fromMonth;
        var guard = 0;
        while ((y < toYear || (y == toYear && m <= toMonth)) && guard++ < 1200)
        {
            list.Add((y, (byte)m));
            m++;
            if (m > 12) { m = 1; y++; }
        }
        return list;
    }

    /// <summary>
    /// شکاف‌های سابقه در یک بازه: ماه‌هایی که رکورد بیمه ندارند.
    /// خروجی: بازه‌های پیوستهٔ غایب، فشرده‌شده (نه تک‌تک ماه‌ها).
    /// </summary>
    public static List<string> Gaps(short fromYear, byte fromMonth, short toYear, byte toMonth,
                                    IEnumerable<(short Year, byte Month)> present)
    {
        var have = present.Select(p => (p.Year, p.Month)).ToHashSet();
        var gapMonths = MonthRange(fromYear, fromMonth, toYear, toMonth)
                        .Where(m => !have.Contains(m)).ToList();

        var ranges = new List<string>();
        int i = 0;
        while (i < gapMonths.Count)
        {
            var start = gapMonths[i];
            var j = i;
            while (j + 1 < gapMonths.Count && Next(start.Item1, start.Item2, j - i + 1) == gapMonths[j + 1]) j++;
            var end = gapMonths[j];
            var count = j - i + 1;
            ranges.Add(count == 1
                ? Key(start.Item1, start.Item2)
                : $"{Key(start.Item1, start.Item2)} تا {Key(end.Item1, end.Item2)} ({Fa.Digits(count.ToString())} ماه)");
            i = j + 1;
        }
        return ranges;
    }

    private static (short, byte) Next(short y, byte m, int offset)
    {
        var mm = m + offset;
        var yy = y;
        while (mm > 12) { mm -= 12; yy++; }
        return (yy, (byte)mm);
    }

    /// <summary>جمع ماه‌های بیمه‌شده (۹۰٪ ماه = ماه کامل؟ نه — هر رکورد یک ماه).</summary>
    public static int TotalMonths(IEnumerable<HrmInsRecord> rows) => rows.Count();

    /// <summary>ابزار: خروجی CSV فارسی برای اکسل.</summary>
    public static string Csv(IEnumerable<string[]> rows, string[] headers)
    {
        var sb = new StringBuilder();
        sb.Append('\uFEFF'); // BOM برای اکسل فارسی
        sb.AppendLine(string.Join(",", headers.Select(H)));
        foreach (var r in rows) sb.AppendLine(string.Join(",", r.Select(H)));
        return sb.ToString();

        static string H(string? v)
        {
            v ??= "";
            return v.Contains(',') || v.Contains('"') || v.Contains('\n')
                ? "\"" + v.Replace("\"", "\"\"") + "\""
                : v;
        }
    }

    public static string Money(decimal? v)
        => v is null ? "—" : Fa.Digits(v.Value.ToString("#,0", CultureInfo.InvariantCulture));
}

// =====================================================================
public interface IHrInsuranceService
{
    Task<object> SummaryAsync(int? companyId, short year, CancellationToken ct = default);
    Task<object> ListAsync(int? personId, int? companyId, short? year, byte? month, string? status, CancellationToken ct = default);
    Task<object> PersonAsync(int personId, short? fromYear, short? toYear, CancellationToken ct = default);
    Task<object> UpsertAsync(InsUpsertDto dto, CancellationToken ct = default);
    Task<object> BulkAsync(InsBulkDto dto, CancellationToken ct = default);
    Task<int> DeleteAsync(int id, CancellationToken ct = default);
    Task<object> GenerateAsync(InsGenerateDto dto, CancellationToken ct = default);
    Task<object> RecalcAsync(InsRecalcDto dto, CancellationToken ct = default);
    Task<object> MatchAsync(int? companyId, short year, byte? month, CancellationToken ct = default);
    Task<object> GapsAsync(int personId, short? fromYear, short? toYear, CancellationToken ct = default);
    Task<byte[]> ExportAsync(int? companyId, short year, byte? month, bool asCsv, CancellationToken ct = default);
    Task<object> SettingsAsync(int companyId, CancellationToken ct = default);
    Task<object> SaveSettingsAsync(InsSettingDto dto, CancellationToken ct = default);
}

public sealed record InsUpsertDto(int? Id, int PersonId, int CompanyId, short Year, byte MonthNo,
    int Days, decimal WageBase, decimal? EmployeeRate, decimal? EmployerRate, decimal? GovRate,
    string? ListNo, string? Status, string? Note, decimal? PayrollGross);

public sealed record InsBulkDto(List<InsUpsertDto> Rows);

public sealed record InsGenerateDto(int CompanyId, short Year, byte MonthNo,
    string? EmploymentStatus, bool UseDecreeGross, bool UsePayrollGross, bool Overwrite);

public sealed record InsRecalcDto(int CompanyId, short Year, byte? MonthNo, bool Overwrite);

public sealed record InsSettingDto(int CompanyId, short Year, decimal EmployeeRate, decimal EmployerRate,
    decimal GovRate, decimal MinWageBase, decimal CeilingWageBase, int DaysPerMonth, string? Note);

public sealed class HrInsuranceService : IHrInsuranceService
{
    private readonly HrmDbContext _db;
    public HrInsuranceService(HrmDbContext db) => _db = db;

    // ---------------- تنظیمات
    public async Task<object> SettingsAsync(int companyId, CancellationToken ct = default)
    {
        var rows = await _db.HrmInsSettings.AsNoTracking()
            .Where(s => s.CompanyId == companyId).OrderByDescending(s => s.Year).ToListAsync(ct);
        return new { companyId, rows };
    }

    public async Task<object> SaveSettingsAsync(InsSettingDto dto, CancellationToken ct = default)
    {
        if (dto.MonthNoGuard()) throw new ArgumentException("سال نامعتبر است.");
        if (dto.EmployeeRate < 0 || dto.EmployerRate < 0 || dto.GovRate < 0)
            throw new ArgumentException("نرخ‌ها نمی‌توانند منفی باشند.");
        if (dto.DaysPerMonth is < 28 or > 31)
            throw new ArgumentException("روزهای ماه باید بین ۲۸ و ۳۱ باشد.");

        var e = await _db.HrmInsSettings.FirstOrDefaultAsync(
            x => x.CompanyId == dto.CompanyId && x.Year == dto.Year, ct);
        if (e == null)
        {
            e = new HrmInsSetting { CompanyId = dto.CompanyId, Year = dto.Year };
            _db.HrmInsSettings.Add(e);
        }
        e.EmployeeRate = dto.EmployeeRate;
        e.EmployerRate = dto.EmployerRate;
        e.GovRate = dto.GovRate;
        e.MinWageBase = dto.MinWageBase;
        e.CeilingWageBase = dto.CeilingWageBase;
        e.DaysPerMonth = dto.DaysPerMonth;
        e.Note = dto.Note;
        e.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return new { ok = true, id = e.Id };
    }

    private static HrmInsSetting? PickSetting(List<HrmInsSetting> all, short year)
        => all.FirstOrDefault(s => s.Year == year) ?? all.OrderByDescending(s => s.Year).FirstOrDefault(s => s.Year <= year);

    // ---------------- فهرست
    public async Task<object> ListAsync(int? personId, int? companyId, short? year, byte? month,
                                        string? status, CancellationToken ct = default)
    {
        var q = _db.HrmInsRecords.AsNoTracking().AsQueryable();
        if (personId is > 0) q = q.Where(x => x.PersonId == personId);
        if (companyId is > 0) q = q.Where(x => x.CompanyId == companyId);
        if (year is > 0) q = q.Where(x => x.Year == year);
        if (month is > 0) q = q.Where(x => x.MonthNo == month);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);

        var rows = await q.OrderByDescending(x => x.Year).ThenByDescending(x => x.MonthNo)
                          .ThenBy(x => x.PersonId).Take(2000).ToListAsync(ct);

        var people = await _db.HrmEmpPersons.AsNoTracking()
            .Select(p => new { p.Id, p.PersonnelCode, p.FirstName, p.LastName }).ToDictionaryAsync(p => p.Id, ct);

        var list = rows.Select(r =>
        {
            people.TryGetValue(r.PersonId, out var p);
            return new
            {
                r.Id, r.PersonId, r.Year, r.MonthNo,
                monthName = HrInsuranceCalc.MonthName(r.MonthNo),
                personName = p == null ? "—" : $"{p.FirstName} {p.LastName}",
                personnelCode = p?.PersonnelCode ?? "—",
                r.InsuranceType, r.InsuranceNo, r.Days, r.WageBase,
                r.EmployeeShare, r.EmployerShare, r.GovShare,
                total = r.EmployeeShare + r.EmployerShare + r.GovShare,
                r.PayrollGross, r.ListNo, r.Status, r.Source, r.Note
            };
        }).ToList();

        return new { total = list.Count, rows = list };
    }

    // ---------------- کارت پرسنل
    public async Task<object> PersonAsync(int personId, short? fromYear, short? toYear, CancellationToken ct = default)
    {
        var person = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(p => p.Id == personId, ct)
                     ?? throw new InvalidOperationException("پرسنل یافت نشد.");

        var q = _db.HrmInsRecords.AsNoTracking().Where(x => x.PersonId == personId);
        if (fromYear is > 0) q = q.Where(x => x.Year >= fromYear);
        if (toYear is > 0) q = q.Where(x => x.Year <= toYear);
        var rows = await q.OrderBy(x => x.Year).ThenBy(x => x.MonthNo).ToListAsync(ct);

        var employment = await _db.HrmEmpEmployments.AsNoTracking()
            .Where(e => e.PersonId == personId).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);

        var matches = rows.Select(r => HrInsuranceCalc.Match(r.Year, r.MonthNo, r.WageBase, r.PayrollGross, r.Days)).ToList();

        // شکاف‌ها: از اولین استخدام تا آخرین ماه ثبت‌شده (یا امروز)
        var gaps = new List<string>();
        var hire = HrmPersianCalendar.Parse(employment?.HireDate);
        if (hire != null)
        {
            var (hy, hm, _) = (HrmPersianCalendar.Parse(employment!.HireDate)!.Value.Year, 0, 0);
            var hireStr = employment.HireDate!;
            var hyy = short.Parse(hireStr[..4]);
            var hmm = byte.Parse(hireStr.Substring(5, 2));
            var todayStr = HrmPersianCalendar.Today();
            var tyy = short.Parse(todayStr[..4]);
            var tmm = byte.Parse(todayStr.Substring(5, 2));
            gaps = HrInsuranceCalc.Gaps(hyy, hmm, tyy, tmm, rows.Select(r => (r.Year, r.MonthNo)));
        }

        var byYear = rows.GroupBy(r => r.Year).OrderBy(g => g.Key).Select(g => new
        {
            year = g.Key,
            months = g.Count(),
            wageBase = g.Sum(x => x.WageBase),
            employee = g.Sum(x => x.EmployeeShare),
            employer = g.Sum(x => x.EmployerShare),
            gov = g.Sum(x => x.GovShare),
            total = g.Sum(x => x.EmployeeShare + x.EmployerShare + x.GovShare)
        }).ToList();

        var declared = employment?.TenureMonths ?? 0;
        var insured = rows.Count;

        return new
        {
            person = new { person.Id, person.PersonnelCode, fullName = person.FullName, person.NationalId },
            employment = employment == null ? null : new
            {
                employment.HireDate, employment.Status, employment.EmploymentType, employment.TenureMonths, employment.BaseSalary
            },
            totals = new
            {
                months = insured,
                declaredMonths = declared,
                difference = declared - insured,
                wageBase = rows.Sum(x => x.WageBase),
                employee = rows.Sum(x => x.EmployeeShare),
                employer = rows.Sum(x => x.EmployerShare),
                gov = rows.Sum(x => x.GovShare),
                total = rows.Sum(x => x.EmployeeShare + x.EmployerShare + x.GovShare),
                matched = matches.Count(m => m.Verdict == "منطبق"),
                mismatched = matches.Count(m => m.Verdict is "بیمه کمتر از حقوق" or "بیمه بیشتر از حقوق"),
                missingPayroll = matches.Count(m => m.Verdict == "فیش حقوقی ندارد"),
                gapRanges = gaps.Count
            },
            gaps,
            byYear,
            matches,
            rows
        };
    }

    // ---------------- ثبت/ویرایش
    public async Task<object> UpsertAsync(InsUpsertDto dto, CancellationToken ct = default)
    {
        ValidateMonth(dto.Year, dto.MonthNo);
        if (dto.PersonId <= 0) throw new ArgumentException("پرسنل الزامی است.");
        if (!await _db.HrmEmpPersons.AnyAsync(p => p.Id == dto.PersonId, ct))
            throw new ArgumentException("پرسنل یافت نشد.");
        if (dto.CompanyId <= 0) throw new ArgumentException("شرکت الزامی است.");
        if (dto.WageBase < 0) throw new ArgumentException("دستمزد مبنا نمی‌تواند منفی باشد.");
        if (dto.Days is < 0 or > 31) throw new ArgumentException("روزها باید بین ۰ و ۳۱ باشد.");

        var settingsAll = await _db.HrmInsSettings.AsNoTracking().Where(s => s.CompanyId == dto.CompanyId).ToListAsync(ct);
        var setting = PickSetting(settingsAll, dto.Year);

        var empRate = dto.EmployeeRate ?? setting?.EmployeeRate ?? 7m;
        var emprRate = dto.EmployerRate ?? setting?.EmployerRate ?? 23m;
        var govRate = dto.GovRate ?? setting?.GovRate ?? 3m;
        var daysPerMonth = setting?.DaysPerMonth is > 0 ? setting.DaysPerMonth : 30;

        var calc = HrInsuranceCalc.Compute(new InsCalcInput(
            dto.WageBase, empRate, emprRate, govRate, HrInsuranceCalc.CeilingOf(setting), dto.Days, daysPerMonth));

        HrmInsRecord? e = dto.Id is > 0
            ? await _db.HrmInsRecords.FirstOrDefaultAsync(x => x.Id == dto.Id, ct)
            : await _db.HrmInsRecords.FirstOrDefaultAsync(
                x => x.PersonId == dto.PersonId && x.Year == dto.Year && x.MonthNo == dto.MonthNo, ct);

        var created = e == null;
        if (e == null)
        {
            e = new HrmInsRecord { PersonId = dto.PersonId, Year = dto.Year, MonthNo = dto.MonthNo, CreatedAt = DateTime.UtcNow };
            _db.HrmInsRecords.Add(e);
        }

        e.CompanyId = dto.CompanyId;
        e.Days = dto.Days;
        e.WageBase = dto.WageBase;
        e.EmployeeRate = empRate;
        e.EmployerRate = emprRate;
        e.EmployeeShare = calc.EmployeeShare;
        e.EmployerShare = calc.EmployerShare;
        e.GovShare = calc.GovShare;
        e.PayrollGross = dto.PayrollGross;
        e.ListNo = dto.ListNo;
        e.Status = string.IsNullOrWhiteSpace(dto.Status) ? "ثبت‌شده" : dto.Status;
        e.Note = dto.Note;
        e.Source = "دستی";
        e.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        return new
        {
            ok = true, id = e.Id, created,
            calc = new
            {
                calc.EffectiveWageBase, calc.EmployeeShare, calc.EmployerShare, calc.GovShare,
                calc.Total, calc.Capped
            }
        };
    }

    public async Task<object> BulkAsync(InsBulkDto dto, CancellationToken ct = default)
    {
        if (dto.Rows == null || dto.Rows.Count == 0) throw new ArgumentException("ردیفی برای ثبت وجود ندارد.");
        if (dto.Rows.Count > 2000) throw new ArgumentException("حداکثر ۲۰۰۰ ردیف در هر بار.");

        var errors = new List<string>();
        var done = 0;
        for (var i = 0; i < dto.Rows.Count; i++)
        {
            try { await UpsertAsync(dto.Rows[i], ct); done++; }
            catch (Exception ex) { errors.Add($"ردیف {i + 1}: {ex.Message}"); }
        }
        return new { ok = errors.Count == 0, inserted = done, failed = errors.Count, errors };
    }

    public async Task<int> DeleteAsync(int id, CancellationToken ct = default)
    {
        var e = await _db.HrmInsRecords.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new InvalidOperationException("ردیف بیمه یافت نشد.");
        _db.HrmInsRecords.Remove(e);
        await _db.SaveChangesAsync(ct);
        return id;
    }

    // ---------------- تولید خودکار
    /// <summary>
    /// ساخت رکورد بیمه برای یک ماه از داده‌های موجود:
    /// اولویت دستمزد مبنا: (۱) فیش حقوقی همان ماه، (۲) جمع کل آخرین حکم اجرایی، (۳) حقوق پایهٔ اشتغال.
    /// رکوردهای موجود به‌صورت پیش‌فرض دست نمی‌خورند مگر Overwrite=true.
    /// </summary>
    public async Task<object> GenerateAsync(InsGenerateDto dto, CancellationToken ct = default)
    {
        ValidateMonth(dto.Year, dto.MonthNo);
        if (dto.CompanyId <= 0) throw new ArgumentException("شرکت الزامی است.");

        var settingsAll = await _db.HrmInsSettings.AsNoTracking().Where(s => s.CompanyId == dto.CompanyId).ToListAsync(ct);
        var setting = PickSetting(settingsAll, dto.Year);
        var ceiling = HrInsuranceCalc.CeilingOf(setting);

        var q = from e in _db.HrmEmpEmployments.AsNoTracking()
                where e.CompanyId == dto.CompanyId
                select e;
        if (!string.IsNullOrWhiteSpace(dto.EmploymentStatus))
            q = q.Where(e => e.Status == dto.EmploymentStatus);

        // آخرین اشتغال هر نفر
        var employments = await q.GroupBy(e => e.PersonId)
            .Select(g => g.OrderByDescending(x => x.Id).First())
            .ToListAsync(ct);

        var personIds = employments.Select(e => e.PersonId).ToList();
        var insInfo = await _db.HrmEmpInsurances.AsNoTracking()
            .Where(i => personIds.Contains(i.PersonId))
            .GroupBy(i => i.PersonId)
            .Select(g => new { PersonId = g.Key, No = g.Max(x => x.InsuranceNo) })
            .ToDictionaryAsync(x => x.PersonId, x => x.No, ct);

        var payroll = await _db.HrmPayPayslips.AsNoTracking()
            .Where(p => p.Year == dto.Year && p.MonthNo == dto.MonthNo && personIds.Contains(p.PersonId))
            .ToDictionaryAsync(p => p.PersonId, p => p.GrossAmount, ct);

        var decrees = await _db.HrmEmpDecrees.AsNoTracking()
            .Where(d => personIds.Contains(d.PersonId) && d.Status == "اجرایی")
            .GroupBy(d => d.PersonId)
            .Select(g => new { PersonId = g.Key, Gross = g.OrderByDescending(x => x.EffectiveDate).Select(x => x.TotalGross).FirstOrDefault() })
            .ToDictionaryAsync(x => x.PersonId, x => x.Gross, ct);

        var existing = await _db.HrmInsRecords
            .Where(x => x.CompanyId == dto.CompanyId && x.Year == dto.Year && x.MonthNo == dto.MonthNo)
            .ToDictionaryAsync(x => x.PersonId, ct);

        var daysPerMonth = setting?.DaysPerMonth is > 0 ? setting.DaysPerMonth : 30;
        int created = 0, updated = 0, skipped = 0;
        var sources = new Dictionary<string, int>();

        foreach (var emp in employments)
        {
            if (existing.ContainsKey(emp.PersonId) && !dto.Overwrite) { skipped++; continue; }

            decimal wage;
            string src;
            if (dto.UsePayrollGross && payroll.TryGetValue(emp.PersonId, out var pg) && pg > 0) { wage = pg; src = "فیش حقوقی"; }
            else if (dto.UseDecreeGross && decrees.TryGetValue(emp.PersonId, out var dg) && dg > 0) { wage = dg; src = "حکم کارگزینی"; }
            else if (emp.BaseSalary is > 0) { wage = emp.BaseSalary!.Value; src = "حقوق پایه"; }
            else { skipped++; continue; }

            sources[src] = sources.TryGetValue(src, out var c0) ? c0 + 1 : 1;

            var calc = HrInsuranceCalc.Compute(new InsCalcInput(wage, setting?.EmployeeRate ?? 7m,
                setting?.EmployerRate ?? 23m, setting?.GovRate ?? 3m, ceiling, daysPerMonth, daysPerMonth));

            var row = existing.TryGetValue(emp.PersonId, out var ex) ? ex : null;
            if (row == null)
            {
                row = new HrmInsRecord
                {
                    PersonId = emp.PersonId, CompanyId = dto.CompanyId,
                    Year = dto.Year, MonthNo = dto.MonthNo, CreatedAt = DateTime.UtcNow
                };
                _db.HrmInsRecords.Add(row);
                created++;
            }
            else updated++;

            row.Days = calc.Days;
            row.WageBase = calc.WageBase;
            row.EmployeeRate = setting?.EmployeeRate ?? 7m;
            row.EmployerRate = setting?.EmployerRate ?? 23m;
            row.EmployeeShare = calc.EmployeeShare;
            row.EmployerShare = calc.EmployerShare;
            row.GovShare = calc.GovShare;
            row.PayrollGross = payroll.TryGetValue(emp.PersonId, out var gp) ? gp : null;
            row.InsuranceNo = insInfo.TryGetValue(emp.PersonId, out var no) ? no : row.InsuranceNo;
            row.Status = "ثبت‌شده";
            row.Source = src;
            row.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync(ct);

        return new
        {
            ok = true, created, updated, skipped,
            total = employments.Count,
            month = HrInsuranceCalc.Key(dto.Year, dto.MonthNo),
            sources,
            message = $"برای {HrInsuranceCalc.MonthName(dto.MonthNo)} {Fa.Digits(dto.Year.ToString())}: " +
                      $"{Fa.Digits(created.ToString())} رکورد جدید، {Fa.Digits(updated.ToString())} به‌روزرسانی، " +
                      $"{Fa.Digits(skipped.ToString())} رد شد."
        };
    }

    /// <summary>بازمحاسبهٔ سهم‌ها با نرخ‌های جدید تنظیمات (بدون تغییر دستمزد مبنا).</summary>
    public async Task<object> RecalcAsync(InsRecalcDto dto, CancellationToken ct = default)
    {
        if (dto.CompanyId <= 0) throw new ArgumentException("شرکت الزامی است.");
        var settingsAll = await _db.HrmInsSettings.AsNoTracking().Where(s => s.CompanyId == dto.CompanyId).ToListAsync(ct);
        if (settingsAll.Count == 0)
            throw new InvalidOperationException("برای این شرکت هیچ تنظیم بیمه‌ای تعریف نشده است.");

        var q = _db.HrmInsRecords.Where(x => x.CompanyId == dto.CompanyId);
        if (dto.Year > 0) q = q.Where(x => x.Year == dto.Year);
        if (dto.MonthNo is > 0) q = q.Where(x => x.MonthNo == dto.MonthNo);

        var rows = await q.ToListAsync(ct);
        var changed = 0;
        foreach (var r in rows)
        {
            var s = PickSetting(settingsAll, r.Year);
            if (s == null) continue;
            var calc = HrInsuranceCalc.Compute(new InsCalcInput(r.WageBase, s.EmployeeRate, s.EmployerRate,
                s.GovRate, s.CeilingWageBase, r.Days, s.DaysPerMonth));
            if (calc.EmployeeShare == r.EmployeeShare && calc.EmployerShare == r.EmployerShare && calc.GovShare == r.GovShare)
                continue;
            r.EmployeeRate = s.EmployeeRate;
            r.EmployerRate = s.EmployerRate;
            r.EmployeeShare = calc.EmployeeShare;
            r.EmployerShare = calc.EmployerShare;
            r.GovShare = calc.GovShare;
            r.UpdatedAt = DateTime.UtcNow;
            changed++;
        }
        await _db.SaveChangesAsync(ct);
        return new { ok = true, scanned = rows.Count, changed };
    }

    // ---------------- تطبیق گروهی
    public async Task<object> MatchAsync(int? companyId, short year, byte? month, CancellationToken ct = default)
    {
        var q = _db.HrmInsRecords.AsNoTracking().Where(x => x.Year == year);
        if (companyId is > 0) q = q.Where(x => x.CompanyId == companyId);
        if (month is > 0) q = q.Where(x => x.MonthNo == month);
        var rows = await q.ToListAsync(ct);

        var people = await _db.HrmEmpPersons.AsNoTracking()
            .Select(p => new { p.Id, p.PersonnelCode, p.FirstName, p.LastName }).ToDictionaryAsync(p => p.Id, ct);

        var list = rows.Select(r =>
        {
            people.TryGetValue(r.PersonId, out var p);
            var m = HrInsuranceCalc.Match(r.Year, r.MonthNo, r.WageBase, r.PayrollGross, r.Days);
            return new
            {
                r.PersonId,
                personName = p == null ? "—" : $"{p.FirstName} {p.LastName}",
                personnelCode = p?.PersonnelCode ?? "—",
                m.Year, m.MonthNo, monthName = HrInsuranceCalc.MonthName(r.MonthNo),
                m.WageBase, m.PayrollGross, m.Diff, m.DiffPct, m.Verdict
            };
        }).OrderBy(x => x.Year).ThenBy(x => x.MonthNo).ToList();

        return new
        {
            year,
            total = list.Count,
            matched = list.Count(x => x.Verdict == "منطبق"),
            less = list.Count(x => x.Verdict == "بیمه کمتر از حقوق"),
            more = list.Count(x => x.Verdict == "بیمه بیشتر از حقوق"),
            noPayroll = list.Count(x => x.Verdict == "فیش حقوقی ندارد"),
            rows = list
        };
    }

    public async Task<object> GapsAsync(int personId, short? fromYear, short? toYear, CancellationToken ct = default)
    {
        var person = await _db.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(p => p.Id == personId, ct)
                     ?? throw new InvalidOperationException("پرسنل یافت نشد.");
        var employment = await _db.HrmEmpEmployments.AsNoTracking()
            .Where(e => e.PersonId == personId).OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);

        var rows = await _db.HrmInsRecords.AsNoTracking()
            .Where(x => x.PersonId == personId).ToListAsync(ct);

        short fy = fromYear ?? 0; byte fm = 1;
        if (fy == 0 && !string.IsNullOrWhiteSpace(employment?.HireDate) && employment.HireDate.Length >= 7)
        { fy = short.Parse(employment.HireDate[..4]); fm = byte.Parse(employment.HireDate.Substring(5, 2)); }
        if (fy == 0) fy = HrmPersianCalendar.CurrentYear();

        var todayStr = HrmPersianCalendar.Today();
        short ty = toYear ?? short.Parse(todayStr[..4]);
        byte tm = toYear is > 0 ? (byte)12 : byte.Parse(todayStr.Substring(5, 2));

        var gaps = HrInsuranceCalc.Gaps(fy, fm, ty, tm, rows.Select(r => (r.Year, r.MonthNo)));
        return new
        {
            personId, fullName = person.FullName, from = HrInsuranceCalc.Key(fy, fm), to = HrInsuranceCalc.Key(ty, tm),
            insuredMonths = rows.Count, gapRanges = gaps.Count, gaps
        };
    }

    // ---------------- خلاصه
    public async Task<object> SummaryAsync(int? companyId, short year, CancellationToken ct = default)
    {
        var q = _db.HrmInsRecords.AsNoTracking().Where(x => x.Year == year);
        if (companyId is > 0) q = q.Where(x => x.CompanyId == companyId);

        var rows = await q.ToListAsync(ct);
        var byMonth = Enumerable.Range(1, 12).Select(m =>
        {
            var mr = rows.Where(r => r.MonthNo == m).ToList();
            return new
            {
                monthNo = m, monthName = HrInsuranceCalc.MonthName((byte)m),
                count = mr.Count,
                wageBase = mr.Sum(x => x.WageBase),
                employee = mr.Sum(x => x.EmployeeShare),
                employer = mr.Sum(x => x.EmployerShare),
                gov = mr.Sum(x => x.GovShare),
                total = mr.Sum(x => x.EmployeeShare + x.EmployerShare + x.GovShare)
            };
        }).ToList();

        var activePeople = await _db.HrmEmpEmployments.AsNoTracking()
            .Where(e => e.Status == "فعال" && (companyId == null || companyId <= 0 || e.CompanyId == companyId))
            .Select(e => e.PersonId).Distinct().CountAsync(ct);

        return new
        {
            year,
            activePeople,
            insuredPeople = rows.Select(x => x.PersonId).Distinct().Count(),
            records = rows.Count,
            wageBase = rows.Sum(x => x.WageBase),
            employee = rows.Sum(x => x.EmployeeShare),
            employer = rows.Sum(x => x.EmployerShare),
            gov = rows.Sum(x => x.GovShare),
            total = rows.Sum(x => x.EmployeeShare + x.EmployerShare + x.GovShare),
            byMonth
        };
    }

    // ---------------- خروجی اکسل
    public async Task<byte[]> ExportAsync(int? companyId, short year, byte? month, bool asCsv, CancellationToken ct = default)
    {
        var q = _db.HrmInsRecords.AsNoTracking().Where(x => x.Year == year);
        if (companyId is > 0) q = q.Where(x => x.CompanyId == companyId);
        if (month is > 0) q = q.Where(x => x.MonthNo == month);
        var rows = await q.OrderBy(x => x.MonthNo).ThenBy(x => x.PersonId).ToListAsync(ct);

        var people = await _db.HrmEmpPersons.AsNoTracking()
            .Select(p => new { p.Id, p.PersonnelCode, p.FirstName, p.LastName, p.NationalId })
            .ToDictionaryAsync(p => p.Id, ct);
        var banks = await _db.HrmEmpBanks.AsNoTracking().Where(b => b.IsPrimary)
            .GroupBy(b => b.PersonId).Select(g => new { PersonId = g.Key, Sheba = g.Max(x => x.Sheba) })
            .ToDictionaryAsync(x => x.PersonId, x => x.Sheba, ct);

        var headers = new[]
        {
            "کد پرسنلی", "نام و نام خانوادگی", "کد ملی", "شبا", "سال", "ماه",
            "نوع بیمه", "شمارهٔ بیمه", "کد کارگاه", "روز", "دستمزد مبنا",
            "سهم کارمند", "سهم کارفرما", "سهم دولت", "جمع", "حقوق فیش", "شمارهٔ لیست", "وضعیت"
        };

        var data = rows.Select(r =>
        {
            people.TryGetValue(r.PersonId, out var p);
            banks.TryGetValue(r.PersonId, out var sheba);
            return new[]
            {
                p?.PersonnelCode ?? "", p == null ? "" : $"{p.FirstName} {p.LastName}", p?.NationalId ?? "",
                sheba ?? "",
                r.Year.ToString(), HrInsuranceCalc.MonthName(r.MonthNo),
                r.InsuranceType, r.InsuranceNo ?? "", r.WorkshopCode ?? "",
                r.Days.ToString(), r.WageBase.ToString("0"),
                r.EmployeeShare.ToString("0"), r.EmployerShare.ToString("0"), r.GovShare.ToString("0"),
                (r.EmployeeShare + r.EmployerShare + r.GovShare).ToString("0"),
                r.PayrollGross?.ToString("0") ?? "", r.ListNo ?? "", r.Status ?? ""
            };
        }).ToList();

        if (asCsv)
            return Encoding.UTF8.GetBytes(HrInsuranceCalc.Csv(data, headers));

        using var ms = new MemoryStream();
        using (var wb = new ClosedXML.Excel.XLWorkbook())
        {
            var ws = wb.Worksheets.Add("بیمه");
            ws.RightToLeft = true;
            for (var i = 0; i < headers.Length; i++)
            {
                var c = ws.Cell(1, i + 1);
                c.Value = headers[i];
                c.Style.Font.Bold = true;
                c.Style.Fill.BackgroundColor = ClosedXML.Excel.XLColor.FromHtml("#1e3a5f");
                c.Style.Font.FontColor = ClosedXML.Excel.XLColor.White;
                c.Style.Alignment.Horizontal = ClosedXML.Excel.XLAlignmentHorizontalValues.Center;
            }
            for (var r = 0; r < data.Count; r++)
                for (var c = 0; c < data[r].Length; c++)
                {
                    var cell = ws.Cell(r + 2, c + 1);
                    var val = data[r][c];
                    if (int.TryParse(val, out var n) && c is >= 9 and <= 14) cell.Value = n;
                    else cell.Value = val;
                }
            ws.SheetView.FreezeRows(1);
            ws.Columns().AdjustToContents();
            if (ws.Columns().Count() > 0) ws.Column(2).Width = 26;
            wb.SaveAs(ms);
        }
        return ms.ToArray();
    }

    private static void ValidateMonth(short year, byte month)
    {
        if (year is < 1300 or > 1500) throw new ArgumentException("سال باید بین ۱۳۰۰ و ۱۵۰۰ باشد.");
        if (month is < 1 or > 12) throw new ArgumentException("ماه باید بین ۱ و ۱۲ باشد.");
    }
}

internal static class InsDtoGuards
{
    public static bool MonthNoGuard(this InsSettingDto d) => d.Year is < 1300 or > 1500;
}
