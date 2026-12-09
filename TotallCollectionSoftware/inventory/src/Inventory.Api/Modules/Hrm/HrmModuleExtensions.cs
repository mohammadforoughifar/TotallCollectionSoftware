using System.Text.RegularExpressions;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Data.Schema;
using Inventory.Api.Modules.Hrm.Data.Seed;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm;

/// <summary>
/// ثبت و راه‌اندازی مستقل ماژول «منابع انسانی پیشرفته (HRM)» — ۱۶ فاز، ۱۶۰+ جدول با پیشوند Hrm_*.
/// هر فاز و سیدر به‌صورت ایزوله اجرا می‌شود تا خطای احتمالی در یک جدولِ دیتابیس قدیمی هرگز
/// مانع ساخته شدن جدول‌های فازهای جدید (رفاه، تسویه‌حساب، گزارش‌ساز، میز کار پرسنلی) نشود.
/// </summary>
public static class HrmModuleExtensions
{
    public static IServiceCollection AddHrmModule(
        this IServiceCollection services,
        string provider,
        string connectionString)
    {
        services.AddDbContext<HrmDbContext>(options =>
        {
            if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
                options.UseSqlite(connectionString);
            else
                options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(3));
        });
        return services;
    }

    public static async Task InitializeHrmModuleAsync(
        this WebApplication app,
        bool isDesignTime,
        bool failOnError = false)
    {
        if (isDesignTime) return;

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HrmDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("HrmModule");

        async Task RunStepAsync(string name, Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                // سیدرها دادهٔ نمونه می‌سازند؛ شکست یکی از آن‌ها نباید راه‌اندازی ماژول را متوقف یا
                // لاگ را با StackTrace خطا پر کند. مرحله‌های schema همچنان Error ثبت می‌شوند.
                var isSeed = name.EndsWith("Seeder", StringComparison.Ordinal);
                if (isSeed)
                    logger.LogWarning("[HRM] سیدر {Step} اجرا نشد ({Message}) — بقیهٔ فازها ادامه می‌یابد.",
                        name, ex.GetBaseException().Message);
                else
                    logger.LogError(ex, "[HRM] خطا در مرحلهٔ {Step} — ادامهٔ راه‌اندازی سایر فازها.", name);
                if (failOnError) throw;
            }
        }

        async Task RepairColumnsAsync()
        {
            // ترمیم نصب‌های موجود: جداول قدیمی ممکن است ستون‌های تازهٔ مدل را نداشته باشند.
            // بدون این مرحله، اولین پرس‌وجوی EF با «Invalid column name» (Error 208) شکست می‌خورد.
            var repair = await HrSchemaRepair.EnsureModelColumnsAsync(db, logger);
            if (repair.Added > 0)
                logger.LogInformation("[HRM] {Count} ستون گمشده در دیتابیس موجود اضافه شد (نصب قدیمی بود).", repair.Added);
            if (repair.Problems.Count > 0)
                logger.LogWarning("[HRM] موارد نیازمند بررسی دستی: {Problems}", string.Join(" | ", repair.Problems.Take(10)));
        }

        if (db.Database.IsSqlite())
        {
            await RunStepAsync("SqliteSchema", () => EnsureSqliteHrmTablesAsync(db, logger));
            await RunStepAsync("SchemaColumnRepair", RepairColumnsAsync);
        }
        else if (db.Database.IsSqlServer())
        {
            await RunStepAsync(nameof(HrBaseSchemaV1), () => HrBaseSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrPersonnelSchemaV1), () => HrPersonnelSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrPersonnelEnterpriseSchemaV1), () => HrPersonnelEnterpriseSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrAttendanceSchemaV1), () => HrAttendanceSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrPayrollSchemaV1), () => HrPayrollSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrPerformanceSchemaV1), () => HrPerformanceSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrTrainingSchemaV1), () => HrTrainingSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrWelfareSchemaV1), () => HrWelfareSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrLaborSchemaV1), () => HrLaborSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrReportHubSchemaV1), () => HrReportHubSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrSelfServiceSchemaV1), () => HrSelfServiceSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrMigrationSchemaV1), () => HrMigrationSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrTalentAiSchemaV1), () => HrTalentAiSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrRecruitmentSchemaV2), () => HrRecruitmentSchemaV2.EnsureAsync(db));
            await RunStepAsync(nameof(HrSuccessionSchemaV1), () => HrSuccessionSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrAnalyticsSchemaV1), () => HrAnalyticsSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrDashboardVisualSchemaV1), () => HrDashboardVisualSchemaV1.EnsureAsync(db));
            await RunStepAsync(nameof(HrInsuranceSchemaV1), () => HrInsuranceSchemaV1.EnsureAsync(db));

            await RunStepAsync("SchemaColumnRepair", RepairColumnsAsync);
        }

        // اجرای ایدمپوتنت و ایزولهٔ سیدرهای هر ۱۶ فاز
        await RunStepAsync(nameof(HrBaseSeeder), () => HrBaseSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrPersonnelSeeder), () => HrPersonnelSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrPersonnelEnterpriseSeeder), () => HrPersonnelEnterpriseSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrAttendanceSeeder), () => HrAttendanceSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrPayrollSeeder), () => HrPayrollSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrPerformanceSeeder), () => HrPerformanceSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrTrainingSeeder), () => HrTrainingSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrWelfareSeeder), () => HrWelfareSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrLaborSeeder), () => HrLaborSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrReportSeeder), () => HrReportSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrSelfServiceSeeder), () => HrSelfServiceSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrMigrationSeeder), () => HrMigrationSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrTalentAiSeeder), () => HrTalentAiSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrRecruitmentSeeder), () => HrRecruitmentSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrSuccessionSeeder), () => HrSuccessionSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrAnalyticsSeeder), () => HrAnalyticsSeeder.SeedAsync(db));
        await RunStepAsync(nameof(HrDashboardVisualSeeder), () => HrDashboardVisualSeeder.SeedAsync(db));

        logger.LogInformation("[HRM] ماژول مستقل «منابع انسانی پیشرفته (HRM)» (۱۶ فاز / جداول Hrm_*) با موفقیت آماده شد.");
    }

    /// <summary>
    /// ساخت ایدمپوتنت و مقاوم در برابر خطای جداول Hrm_* در SQLite (حتی روی فایل دیتابیس قدیمی).
    /// هر دستور DDL به‌صورت مستقل اجرا می‌شود تا خطای یک ایندکس یا جدول قدیمی مانع ساخت جداول جدید نشود.
    /// </summary>
    public static async Task EnsureSqliteHrmTablesAsync(HrmDbContext db, ILogger? logger = null)
    {
        var script = db.Database.GenerateCreateScript();
        var statements = script.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // گام اول: ساخت همهٔ جدول‌ها (CREATE TABLE IF NOT EXISTS)
        foreach (var raw in statements)
        {
            if (!Regex.IsMatch(raw, @"^\s*CREATE\s+TABLE\s+", RegexOptions.IgnoreCase)) continue;
            var sql = Regex.Replace(raw, @"^\s*CREATE\s+TABLE\s+", "CREATE TABLE IF NOT EXISTS ", RegexOptions.IgnoreCase);
            try { await db.Database.ExecuteSqlRawAsync(sql); }
            catch (Exception ex) { logger?.LogWarning("[HRM-SQLite] DDL table skipped: {Msg}", ex.GetBaseException().Message); }
        }

        // گام دوم: ارتقای ایدمپوتنت ستون‌های جدید روی دیتابیس‌های SQLite موجود (پیش از ساخت ایندکس‌ها)
        var sqliteAlters = new[]
        {
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN Latitude REAL NULL",
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN Longitude REAL NULL",
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN AccuracyMeters REAL NULL",
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN GeofenceId INTEGER NULL",
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN GeofenceTitle TEXT NULL",
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN DistanceMeters REAL NULL",
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN IsOutsideGeofence INTEGER NOT NULL DEFAULT 0",
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN ApprovalStatus TEXT NULL",
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN ApproverName TEXT NULL",
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN ApprovedAt TEXT NULL",
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN SelfiePath TEXT NULL",
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN ClientIp TEXT NULL",
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN DeviceInfo TEXT NULL",
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN RiskFlag TEXT NULL",
            "ALTER TABLE Hrm_ATT_Punch ADD COLUMN CreatedByUserId INTEGER NULL",
            "ALTER TABLE Hrm_ATT_LeaveRequest ADD COLUMN IsHourly INTEGER NOT NULL DEFAULT 0",
            "ALTER TABLE Hrm_ATT_LeaveRequest ADD COLUMN FromTime TEXT NULL",
            "ALTER TABLE Hrm_ATT_LeaveRequest ADD COLUMN ToTime TEXT NULL",
            "ALTER TABLE Hrm_ATT_LeaveRequest ADD COLUMN DurationMinutes INTEGER NOT NULL DEFAULT 0",
            "ALTER TABLE Hrm_EMP_Person ADD COLUMN PhotoDataUrl TEXT NULL",
            "ALTER TABLE Hrm_EMP_Person ADD COLUMN InsuranceJobCode TEXT NULL",
            "ALTER TABLE Hrm_EMP_Person ADD COLUMN InsuranceJobTitle TEXT NULL",
            "ALTER TABLE Hrm_EMP_Person ADD COLUMN WorkshopCode TEXT NULL",
            "ALTER TABLE Hrm_EMP_Person ADD COLUMN TaxExemptionType TEXT NULL",
            "ALTER TABLE Hrm_EMP_Person ADD COLUMN BloodGroup TEXT NULL",
            "ALTER TABLE Hrm_EMP_Person ADD COLUMN UniformSize TEXT NULL",
            "ALTER TABLE Hrm_EMP_Person ADD COLUMN DrivingLicenseNo TEXT NULL",
            "ALTER TABLE Hrm_EMP_Person ADD COLUMN PassportNo TEXT NULL",
            "ALTER TABLE Hrm_EMP_Document ADD COLUMN FileDataUrl TEXT NULL",
            "ALTER TABLE Hrm_EMP_Document ADD COLUMN MimeType TEXT NULL",
            "ALTER TABLE Hrm_EMP_Document ADD COLUMN FileSizeKb INTEGER NULL"
        };
        foreach (var alter in sqliteAlters)
        {
            try { await db.Database.ExecuteSqlRawAsync(alter); }
            catch { /* ستون قبلاً موجود است */ }
        }

        // گام سوم: ساخت ایندکس‌ها (CREATE [UNIQUE] INDEX IF NOT EXISTS)
        foreach (var raw in statements)
        {
            if (!Regex.IsMatch(raw, @"^\s*CREATE\s+(UNIQUE\s+)?INDEX\s+", RegexOptions.IgnoreCase)) continue;
            var sql = Regex.Replace(raw, @"^\s*CREATE\s+UNIQUE\s+INDEX\s+", "CREATE UNIQUE INDEX IF NOT EXISTS ", RegexOptions.IgnoreCase);
            sql = Regex.Replace(sql, @"^\s*CREATE\s+INDEX\s+", "CREATE INDEX IF NOT EXISTS ", RegexOptions.IgnoreCase);
            try { await db.Database.ExecuteSqlRawAsync(sql); }
            catch (Exception ex) { logger?.LogWarning("[HRM-SQLite] DDL index skipped: {Msg}", ex.GetBaseException().Message); }
        }
    }

    /// <summary>تضمین آنی وجود جداول فاز ۷ و ۸ روی دیتابیس در زمان اجرا (خودترمیمی).</summary>
    public static async Task EnsurePhase7And8TablesAsync(HrmDbContext db, CancellationToken ct = default)
    {
        try
        {
            if (db.Database.IsSqlServer())
            {
                await HrWelfareSchemaV1.EnsureAsync(db, ct);
                await HrLaborSchemaV1.EnsureAsync(db, ct);
                await HrPersonnelEnterpriseSchemaV1.EnsureAsync(db, ct);
            }
            else if (db.Database.IsSqlite())
            {
                await EnsureSqliteHrmTablesAsync(db);
            }
        }
        catch
        {
            // در صورت وجود جداول یا نبود دسترسی DDL، ادامه می‌دهیم
        }
    }
}
