using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// منطق واحد تغییر وضعیت و جابه‌جایی پرسنل.
/// <para>
/// رفع سه باگ که پیش‌تر در کنترلرهای مختلف تکرار می‌شد:
/// </para>
/// <list type="number">
/// <item><b>پرچم <c>IsActive</c> هرگز به‌روز نمی‌شد.</b> پرسنل «پایان همکاری»
/// همچنان در گزارش‌ها فعال شمرده می‌شد. حالا وضعیت یک مرجع دارد.</item>
/// <item><b>واحد/پست «قبل» در تاریخچه اشتباه ثبت می‌شد.</b> کد ابتدا مقدار را
/// عوض می‌کرد و بعد آن را به‌عنوان «قبل» می‌نوشت؛ یعنی قبلی و بعدی یکی می‌شدند.</item>
/// <item><b>جابه‌جایی از طریق حکم هیچ لاگی ثبت نمی‌کرد.</b> حالا اجرای حکم
/// «انتقال واحد» یا «تغییر پست» در تاریخچهٔ جابه‌جایی می‌نشیند.</item>
/// </list>
/// </summary>
public static class HrPersonnelStatusService
{
    /// <summary>وضعیت‌هایی که پرسنل در آن‌ها فعال محسوب می‌شود.</summary>
    public static readonly string[] ActiveStatuses = ["فعال", "آزمایشی", "مرخصی بدون حقوق", "تعلیق", "مرخصی"];

    /// <summary>وضعیت‌هایی که پرونده را می‌بندند.</summary>
    public static readonly string[] ClosedStatuses = ["پایان همکاری", "استعفا", "اخراج", "بازنشسته"];

    /// <summary>آیا این وضعیت، پرسنل را فعال نگه می‌دارد؟</summary>
    public static bool IsActiveStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return true;
        var s = status.Trim();
        if (ClosedStatuses.Contains(s)) return false;
        return true;   // هر وضعیت ناشناخته محافظه‌کارانه فعال در نظر گرفته می‌شود
    }

    /// <summary>آیا این وضعیت، پایان همکاری است؟</summary>
    public static bool IsClosedStatus(string? status)
        => !string.IsNullOrWhiteSpace(status) && ClosedStatuses.Contains(status.Trim());

    /// <summary>
    /// هم‌زمان‌سازی پرچم <c>IsActive</c> با وضعیت اشتغال.
    /// <para>این تابع مرجع واحد است؛ هر جا وضعیت عوض شد باید صدا زده شود.</para>
    /// </summary>
    public static void SyncActiveFlag(HrmEmpPerson? person, string? employmentStatus)
    {
        if (person == null) return;
        person.IsActive = IsActiveStatus(employmentStatus);
    }

    /// <summary>یک تغییر وضعیت/جابه‌جایی که باید ثبت شود.</summary>
    public sealed record ChangeRequest(
        int PersonId,
        string ActionKind,              // استخدام | تغییر وضعیت | انتقال واحد | تغییر پست | ارتقاء | پایان همکاری
        string? FromStatus,
        string? ToStatus,
        int? FromUnitId,
        int? ToUnitId,
        int? FromPositionId,
        int? ToPositionId,
        int? FromGradeId,
        int? ToGradeId,
        string ActionDate,
        string? Note,
        string? ActorName,
        decimal? SalaryBefore = null,
        decimal? SalaryAfter = null);

    /// <summary>
    /// اعمال تغییر روی دورهٔ اشتغال + ثبت لاگ تاریخچه + هم‌زمان‌سازی <c>IsActive</c>.
    /// <para>
    /// ترتیب کار مهم است: ابتدا مقادیر «قبل» خوانده و نگه داشته می‌شوند، سپس تغییر اعمال می‌شود،
    /// سپس لاگ با مقادیر قبل/بعد درست نوشته می‌شود.
    /// </para>
    /// </summary>
    public static async Task<HrmEmpEmployment?> ApplyAsync(
        HrmDbContext db,
        int personId,
        ChangeRequest req,
        CancellationToken ct = default)
    {
        var employment = await db.HrmEmpEmployments.OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(x => x.PersonId == personId, ct);

        var person = await db.HrmEmpPersons.FirstOrDefaultAsync(x => x.Id == personId, ct);

        // ---------- مقادیر «قبل» را پیش از هر تغییری نگه می‌داریم
        var beforeStatus = employment?.Status;
        var beforeUnit = employment?.OrgUnitId;
        var beforePos = employment?.PositionId;
        var beforeGrade = employment?.GradeId;
        var beforeSalary = employment?.BaseSalary;

        if (employment != null)
        {
            if (!string.IsNullOrWhiteSpace(req.ToStatus)) employment.Status = req.ToStatus.Trim();
            if (req.ToUnitId is not null) employment.OrgUnitId = req.ToUnitId;
            if (req.ToPositionId is not null) employment.PositionId = req.ToPositionId;
            if (req.ToGradeId is not null) employment.GradeId = req.ToGradeId;
            if (req.SalaryAfter is not null) employment.BaseSalary = req.SalaryAfter;

            // پایان همکاری ⇒ ثبت تاریخ پایان
            if (IsClosedStatus(employment.Status))
            {
                employment.EndDate = req.ActionDate;
                // سابقه را یک بار نهایی می‌کنیم
                employment.TenureMonths = HrPersonnelImportService.TenureFromHire(
                    employment.HireDate, req.ActionDate);
            }
            else
            {
                employment.EndDate = null;
                // بازگشت به خدمت ⇒ تاریخ پایان پاک و سابقه بازمحاسبه می‌شود
                employment.TenureMonths = HrPersonnelImportService.TenureFromHire(
                    employment.HireDate, HrmPersianCalendar.Today());
            }
        }

        // ---------- هم‌زمان‌سازی پرچم فعال بودن (باگ اصلی)
        SyncActiveFlag(person, employment?.Status ?? req.ToStatus);

        // ---------- تاریخچه
        db.HrmEmpStatusLogs.Add(new HrmEmpStatusLog
        {
            PersonId = personId,
            ActionDate = string.IsNullOrWhiteSpace(req.ActionDate) ? HrmPersianCalendar.Today() : req.ActionDate,
            ActionKind = req.ActionKind,
            FromStatus = beforeStatus ?? req.FromStatus,
            ToStatus = employment?.Status ?? req.ToStatus,
            FromUnitId = beforeUnit,
            ToUnitId = employment?.OrgUnitId ?? req.ToUnitId,
            FromPositionId = beforePos,
            ToPositionId = employment?.PositionId ?? req.ToPositionId,
            Note = BuildNote(req, beforeUnit, beforePos, beforeGrade, beforeSalary, employment),
            ActorName = req.ActorName,
        });

        await db.SaveChangesAsync(ct);
        return employment;
    }

    private static string? BuildNote(ChangeRequest req,
        int? beforeUnit, int? beforePos, int? beforeGrade, decimal? beforeSalary,
        HrmEmpEmployment? employment)
    {
        if (!string.IsNullOrWhiteSpace(req.Note)) return req.Note;

        var bits = new List<string>();
        if (beforeUnit != employment?.OrgUnitId) bits.Add("واحد تغییر کرد");
        if (beforePos != employment?.PositionId) bits.Add("پست تغییر کرد");
        if (beforeGrade != employment?.GradeId) bits.Add("رتبه تغییر کرد");
        if (beforeSalary != employment?.BaseSalary)
            bits.Add($"حقوق: {beforeSalary:N0} → {employment?.BaseSalary:N0}");

        return bits.Count == 0 ? null : string.Join(" · ", bits);
    }

    /// <summary>هم‌زمان‌سازی گروهی: پرچم همهٔ پرسنل با آخرین وضعیت اشتغالشان تطبیق داده می‌شود.</summary>
    public static async Task<int> ResyncAllAsync(HrmDbContext db, CancellationToken ct = default)
    {
        var latest = await db.HrmEmpEmployments.AsNoTracking()
            .GroupBy(e => e.PersonId)
            .Select(g => g.OrderByDescending(x => x.Id).First())
            .Select(e => new { e.PersonId, e.Status })
            .ToListAsync(ct);

        var statusByPerson = latest.ToDictionary(x => x.PersonId, x => x.Status);
        var persons = await db.HrmEmpPersons.ToListAsync(ct);

        var changed = 0;
        foreach (var p in persons)
        {
            var status = statusByPerson.TryGetValue(p.Id, out var s) ? s : null;
            var expected = IsActiveStatus(status);
            if (p.IsActive != expected)
            {
                p.IsActive = expected;
                changed++;
            }
        }
        if (changed > 0) await db.SaveChangesAsync(ct);
        return changed;
    }

    /// <summary>نام واحد را برمی‌گرداند (برای نمایش در تاریخچه).</summary>
    public static async Task<Dictionary<int, string>> UnitNamesAsync(HrmDbContext db, CancellationToken ct = default)
        => await db.HrmBaseOrgUnits.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => u.Name, ct);

    /// <summary>عنوان پست را برمی‌گرداند (برای نمایش در تاریخچه).</summary>
    public static async Task<Dictionary<int, string>> PositionNamesAsync(HrmDbContext db, CancellationToken ct = default)
        => await db.HrmBasePositions.AsNoTracking()
            .ToDictionaryAsync(p => p.Id, p => p.Title, ct);
}
