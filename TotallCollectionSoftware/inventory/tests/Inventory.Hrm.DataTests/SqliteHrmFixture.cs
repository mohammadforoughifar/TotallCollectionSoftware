using System.Data;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm;
using Inventory.Api.Modules.Hrm.Controllers;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Data.Schema;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Shared.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmDataTests;

/// <summary>
/// محیط واقعی هر تست: دو فایل SQLite موقت — یکی برای جدول‌های Hrm_* و دیگری برای جدول‌های RBAC برنامه.
/// هیچ داده‌ای بیرون از این پوشهٔ موقت نوشته نمی‌شود و در پایان تست پاک می‌گردد.
/// </summary>
public sealed class SqliteHrmFixture : IDisposable
{
    private readonly string _dir;

    public string HrmConnectionString { get; }
    public string AppConnectionString { get; }

    /// <summary>پنج ستونِ موضوع این تغییر: نرخ سالانهٔ سنوات، تضمین و طب کار قرارداد، آزمایش‌ها و ارجاع.</summary>
    public static readonly (Type Entity, string Column)[] NewColumns =
    [
        (typeof(HrmPaySetting), nameof(HrmPaySetting.SeniorityAnnualRate)),
        (typeof(HrmEmpContract), nameof(HrmEmpContract.GuaranteeTerms)),
        (typeof(HrmEmpContract), nameof(HrmEmpContract.OccupationalHealthTerms)),
        (typeof(HrmEmpMedicalExam), nameof(HrmEmpMedicalExam.TestsPerformed)),
        (typeof(HrmEmpMedicalExam), nameof(HrmEmpMedicalExam.ReferralTo)),
    ];

    public SqliteHrmFixture()
    {
        _dir = Path.Combine(Path.GetTempPath(), "hrm-datatests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        HrmConnectionString = $"Data Source={Path.Combine(_dir, "hrm.db")}";
        AppConnectionString = $"Data Source={Path.Combine(_dir, "app.db")}";
    }

    public HrmDbContext CreateHrmContext()
        => new(new DbContextOptionsBuilder<HrmDbContext>().UseSqlite(HrmConnectionString).Options);

    public AppDbContext CreateAppContext()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(AppConnectionString).Options);

    /// <summary>همان ترتیب راه‌اندازی واقعی ماژول روی SQLite: ساخت جدول‌ها، سپس ترمیم ستون‌های گمشده.</summary>
    public static async Task<HrSchemaRepair.Result> EnsureHrmSchemaAsync(HrmDbContext db)
    {
        await HrmModuleExtensions.EnsureSqliteHrmTablesAsync(db);
        return await HrSchemaRepair.EnsureModelColumnsAsync(db);
    }

    public static string TableOf(HrmDbContext db, Type entity)
        => db.Model.FindEntityType(entity)?.GetTableName()
           ?? throw new InvalidOperationException($"نگاشت جدول برای {entity.Name} پیدا نشد.");

    /// <summary>ستون‌های واقعی یک جدول در دیتابیس (PRAGMA table_info) — نه آنچه مدل EF ادعا می‌کند.</summary>
    public static async Task<HashSet<string>> ColumnsAsync(HrmDbContext db, string table)
    {
        var conn = db.Database.GetDbConnection();
        var openedHere = conn.State != ConnectionState.Open;
        if (openedHere) await conn.OpenAsync();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info(\"{table}\")";
            var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync()) cols.Add(reader.GetString(1));
            return cols;
        }
        finally { if (openedHere) await conn.CloseAsync(); }
    }

    /// <summary>ساخت جدول‌های RBAC لازم برای بررسی مجوز، از روی مدل واقعی AppDbContext.</summary>
    public async Task EnsureRbacTablesAsync(AppDbContext app)
    {
        var needed = new[] { typeof(UserRole), typeof(Role) }
            .Select(t => app.Model.FindEntityType(t)?.GetTableName())
            .Where(n => !string.IsNullOrEmpty(n))
            .Select(n => n!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var script = app.Database.GenerateCreateScript();
        foreach (var raw in script.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = Regex.Match(raw, @"^\s*CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?[""`\[]?([^\s""`\]]+)",
                RegexOptions.IgnoreCase);
            if (!m.Success || !needed.Contains(m.Groups[1].Value.Trim('"'))) continue;
            var sql = Regex.Replace(raw, @"^\s*CREATE\s+TABLE\s+", "CREATE TABLE IF NOT EXISTS ", RegexOptions.IgnoreCase);
            await app.Database.ExecuteSqlRawAsync(sql);
        }
    }

    public HrPersonnelEnterpriseController CreatePersonnelController(HrmDbContext db, AppDbContext app, bool admin)
        => new(db, app) { ControllerContext = new ControllerContext { HttpContext = HttpContextFor(admin) } };

    public HrPayrollController CreatePayrollController(HrmDbContext db, AppDbContext app, bool admin)
        // سرویس حسابداری در مسیر SaveSettings استفاده نمی‌شود
        => new(db, app, null!) { ControllerContext = new ControllerContext { HttpContext = HttpContextFor(admin) } };

    private static HttpContext HttpContextFor(bool admin)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, "1"),
            new(ClaimTypes.Name, "کارشناس آزمون")
        };
        // مسیر واقعی «کاربر legacy بدون نقش RBAC»: ادمین مجاز، بقیه ۴۰۳ می‌گیرند
        if (admin) claims.Add(new Claim(ClaimTypes.Role, "Admin"));
        return new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"))
        };
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch { /* قفل موقت SQLite روی فایل */ }
    }
}
