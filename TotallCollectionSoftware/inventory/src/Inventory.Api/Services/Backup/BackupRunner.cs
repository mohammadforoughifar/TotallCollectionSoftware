using System.IO.Compression;
using Inventory.Api.Data;
using Microsoft.Data.SqlClient;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Backup;

/// <summary>نتیجهٔ یک اجرای موفق بک‌آپ.</summary>
public sealed record BackupRunResult(
    string FileName,
    string FilePath,
    long SizeBytes,
    string Compression,
    string? LogicalName,
    string? SqlVersion,
    string? SqlEdition,
    bool? VerifyPassed);

public interface IBackupRunner
{
    Task<SqlServerInfo> DetectAsync();
    Task<BackupRunResult> RunAsync(BackupPlan? plan, string moduleKey, string moduleName,
        string? outputPathOverride, string? compressionOverride, bool? verifyOverride,
        CancellationToken ct);
    Task<long> LogHistoryAsync(BackupRunLog log, CancellationToken ct);
    Task UpdateHistoryAsync(BackupRunLog log, CancellationToken ct);
    Task<int> PruneAsync(BackupPlan plan, CancellationToken ct);
    Task<(bool ok, string message)> TestPathAsync(string path, CancellationToken ct);

    /// <summary>مرور پوشه‌های روی سرور SQL — برای انتخاب مسیر خروجی از UI.</summary>
    Task<BackupFolderListDto> BrowseFoldersAsync(string? path, CancellationToken ct);
}

/// <summary>
/// اجرای واقعی BACKUP DATABASE و ثبت تاریخچه.
///
/// نکتهٔ حیاتی: دستور BACKUP DATABASE روی **سرور SQL** اجرا می‌شود و فایل را
/// همان‌جا می‌نویسد — نه روی ماشین سرویس برنامه. پس مسیر OutputPath باید
/// روی سرور SQL معتبر و قابل نوشتن برای سرویس SQL باشد.
/// این کلاس قبل از اجرا این را اعتبارسنجی می‌کند و پیام خطای روشن می‌دهد.
/// </summary>
public sealed class BackupRunner : IBackupRunner
{
    private readonly IConfiguration _cfg;
    private readonly IWebHostEnvironment _env;
    private readonly AppDbContext _db;
    private readonly ILogger<BackupRunner> _log;

    public BackupRunner(IConfiguration cfg, IWebHostEnvironment env, AppDbContext db, ILogger<BackupRunner> log)
    {
        _cfg = cfg; _env = env; _db = db; _log = log;
    }

    private string ConnectionString => _cfg.GetConnectionString("Default")
        ?? throw new InvalidOperationException("رشته اتصال دیتابیس پیدا نشد.");

    // ─────────────────────────── تشخیص محیط ───────────────────────────

    public async Task<SqlServerInfo> DetectAsync()
    {
        var provider = _cfg["Database:Provider"] ?? "SqlServer";
        if (!provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
            return new SqlServerInfo(provider, null, null, false, null);

        await using var conn = new SqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(100)),
                                   CAST(SERVERPROPERTY('Edition') AS nvarchar(100)),
                                   DB_NAME(),
                                   CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(400));";
        await using var rd = await cmd.ExecuteReaderAsync();
        if (!await rd.ReadAsync()) return new SqlServerInfo(provider, null, null, false, null);
        var version = rd.IsDBNull(0) ? null : rd.GetString(0);
        var edition = rd.IsDBNull(1) ? null : rd.GetString(1);
        var db = rd.IsDBNull(2) ? null : rd.GetString(2);
        var native = !string.IsNullOrWhiteSpace(edition) &&
                     !edition.Contains("Express", StringComparison.OrdinalIgnoreCase);
        return new SqlServerInfo(provider, version, edition, native, db);
    }

    // ─────────────────────────── اجرای بک‌آپ ───────────────────────────

    public async Task<BackupRunResult> RunAsync(BackupPlan? plan, string moduleKey, string moduleName,
        string? outputPathOverride, string? compressionOverride, bool? verifyOverride, CancellationToken ct)
    {
        var info = await DetectAsync();
        if (!info.Provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("بک‌آپ فقط برای SQL Server پشتیبانی می‌شود.");
        if (string.IsNullOrWhiteSpace(info.DatabaseName))
            throw new InvalidOperationException("نام دیتابیس قابل تشخیص نیست.");

        // ─ مسیر خروجی ─
        var rawPath = outputPathOverride ?? plan?.OutputPath;
        var dir = string.IsNullOrWhiteSpace(rawPath)
            ? await GetDefaultOutputPathAsync(info, ct)
            : rawPath.Trim();

        ValidateOutputPath(dir);

        var verify = verifyOverride ?? plan?.VerifyAfter ?? true;
        var wantCompression = (compressionOverride ?? plan?.CompressionMode ?? "Server")
            .Equals("Server", StringComparison.OrdinalIgnoreCase);

        var dbName = info.DatabaseName!;
        var safeDb = new string(dbName.Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').ToArray());
        var safeModule = new string(moduleKey.Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').ToArray());
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var baseName = $"{safeDb}_{safeModule}_{stamp}";
        var bakPath = Path.Combine(dir, baseName + ".bak");

        await using var conn = new SqlConnection(ConnectionString);
        await conn.OpenAsync(ct);

        // ─ اجرا: نسخهٔ فشرده، و اگر سرور پشتیبانی نکرد، بدون فشرده‌سازی ─
        var compressionUsed = wantCompression && info.NativeCompressionSupported;
        try
        {
            await BackupDatabaseAsync(conn, dbName, bakPath, compressionUsed, ct);
        }
        catch (SqlException ex) when (compressionUsed && IsCompressionUnsupported(ex))
        {
            _log.LogWarning(ex, "COMPRESSION پشتیبانی نشد؛ اجرای مجدد بدون فشرده‌سازی");
            compressionUsed = false;
            await BackupDatabaseAsync(conn, dbName, bakPath, false, ct);
        }

        // ─ تأیید سالم بودن فایل ─
        bool? verifyPassed = null;
        if (verify)
        {
            try
            {
                await VerifyBackupAsync(conn, bakPath, ct);
                verifyPassed = true;
            }
            catch (SqlException ex)
            {
                verifyPassed = false;
                _log.LogWarning(ex, "RESTORE VERIFYONLY با خطا برگشت — فایل نامطمئن است");
                throw new InvalidOperationException(
                    $"فایل بک‌آپ تولید شد اما تأیید سالم بودن رد شد: {ex.Message}", ex);
            }
        }

        // ─ فشرده‌سازی ZIP در صورت انتخاب ─
        string finalPath = bakPath;
        var compressionLabel = compressionUsed ? "Server" : "None";
        if (!compressionUsed && wantCompression)
        {
            // سرور فشرده‌سازی نکرد → خودمان zip می‌کنیم تا حجم کمتر شود
            var zipPath = Path.Combine(dir, baseName + ".bak.zip");
            try
            {
                using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
                zip.CreateEntryFromFile(bakPath, Path.GetFileName(bakPath), CompressionLevel.Optimal);
                // فایل .bak اصلی را پاک می‌کنیم؛ ZIP شامل همان .bak است
                TryDelete(bakPath);
                finalPath = zipPath;
                compressionLabel = "Zip";
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "ZIP ناموفق — فایل .bak دست‌نخورده باقی می‌ماند");
                TryDelete(zipPath);
            }
        }

        long size;
        try { size = new FileInfo(finalPath).Length; }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"فایل بک‌آپ روی سرور SQL ساخته شد ({bakPath}) اما سرویس برنامه به آن دسترسی ندارد. " +
                "این طبیعی است وقتی سرویس برنامه و SQL Server روی دو ماشین جدا هستند. " +
                "مسیر فایل و حجم آن در تاریخچه ثبت می‌شود.", ex);
        }

        return new BackupRunResult(
            Path.GetFileName(finalPath), finalPath, size, compressionLabel,
            Path.GetFileNameWithoutExtension(bakPath), info.Version, info.Edition, verifyPassed);
    }

    // ─────────────────────────── تاریخچه ───────────────────────────

    public async Task<long> LogHistoryAsync(BackupRunLog log, CancellationToken ct)
    {
        _db.BackupRunLogs.Add(log);
        await _db.SaveChangesAsync(ct);
        return log.Id;
    }

    public async Task UpdateHistoryAsync(BackupRunLog log, CancellationToken ct)
    {
        _db.BackupRunLogs.Update(log);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>حذف فایل‌های قدیمی‌تر از KeepCount برای همان برنامه.</summary>
    public async Task<int> PruneAsync(BackupPlan plan, CancellationToken ct)
    {
        var keep = Math.Clamp(plan.KeepCount, 1, 500);
        var old = await _db.BackupRunLogs
            .Where(x => x.PlanId == plan.Id && x.Status == "Success" && x.FilePath != null)
            .OrderByDescending(x => x.CompletedAt)
            .Skip(keep)
            .ToListAsync(ct);

        var deleted = 0;
        foreach (var row in old)
        {
            try
            {
                if (row.FilePath != null && File.Exists(row.FilePath))
                {
                    File.Delete(row.FilePath);
                    deleted++;
                }
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "حذف فایل بک‌آپ قدیمی ناموفق: {Path}", row.FilePath);
            }
        }
        return deleted;
    }

    // ─────────────────────────── تست مسیر ───────────────────────────

    /// <summary>
    /// اعتبارسنجی مسیر خروجی.
    /// سه لایه بررسی:
    ///   ۱) شکل مسیر (مطلق ویندوزی)
    ///   ۲) سرویس برنامه آیا آن پوشه را می‌بیند؟ (اگر همان ماشین باشد)
    ///   ۳) با xp_fileexist روی SQL بپرس آیا سرور SQL پوشه را می‌بیند؟
    /// اگر SQL موفق شد، پاسخ قطعی است؛ اگر برنامه دید و SQL ندید، هشدار می‌دهیم
    /// که سرویس SQL به مسیر دسترسی ندارد.
    /// </summary>
    public async Task<(bool ok, string message)> TestPathAsync(string path, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path))
            return (false, "مسیر خالی است.");
        var p = path.Trim();
        if (!IsValidWindowsPath(p))
            return (false, "مسیر معتبر نیست. نمونهٔ درست: D:\\Backups یا C:\\Backup\\DB");

        // لایهٔ ۲ — از دید سرویس برنامه
        var appSees = false;
        string? appErr = null;
        try { appSees = Directory.Exists(p); }
        catch (Exception ex) { appErr = ex.Message; }

        // لایهٔ ۳ — از دید SQL Server.
        // توجه: xp_fileexist برای «پوشه» هم برمی‌گرداند ولی رفتارش بین نسخه‌ها
        // متفاوت است؛ قابل‌اعتمادترین راه این است که مسیر را با پایان «\\» امتحان کنیم
        // که به‌صراحت به‌عنوان پوشه تفسیر شود.
        bool? sqlSees = null;
        string? sqlErr = null;
        try
        {
            await using var conn = new SqlConnection(ConnectionString);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            // N'\' در T-SQL یعنی یک بک‌اسلش؛ در verbatim string همان \ را می‌نویسیم.
            cmd.CommandText = @"DECLARE @e int, @d int;
                                DECLARE @dir nvarchar(520) = @p;
                                IF RIGHT(@dir, 1) <> N'\' SET @dir = @dir + N'\';
                                EXEC master.dbo.xp_fileexist @dir, @e OUTPUT, @d OUTPUT;
                                SELECT ISNULL(@d, @e);";
            cmd.Parameters.AddWithValue("@p", p);
            var obj = await cmd.ExecuteScalarAsync(ct);
            if (obj != null && obj != DBNull.Value) sqlSees = Convert.ToInt32(obj) == 1;
        }
        catch (Exception ex)
        {
            sqlErr = ex.Message;
        }

        if (sqlSees == true)
            return (true, "مسیر روی سرور SQL دیده می‌شود و معتبر است.");

        if (sqlSees == false && appSees)
            return (false,
                "سرویس SQL Server این پوشه را نمی‌بیند (ولی سرور برنامه می‌بیند). " +
                "پوشه را روی همان ماشینی بسازید که SQL Server روی آن است، یا مسیر share شبکه‌ای بدهید " +
                "و به حساب سرویس SQL دسترسی بدهید.");

        if (sqlSees == false)
            return (false, "پوشه روی سرور SQL وجود ندارد. ابتدا آن را بسازید.");

        // sqlSees == null → xp_fileexist در دسترس نبود؛ برنامه تنها مرجع است
        if (appSees)
            return (true, "مسیر از نظر سرویس برنامه درست است (xp_fileexist روی SQL در دسترس نبود). " +
                          "برای اطمینان قطعی یک بک‌آپ دستی بگیرید.");
        return (false, $"پوشه دیده نشد. {(appErr != null ? "خطا: " + appErr + " — " : "")}" +
                       $"{(sqlErr != null ? "SQL: " + sqlErr : "")}".Trim());
    }

    // ─────────────────────── مرور پوشه‌های سرور SQL ───────────────────────

    /// <summary>
    /// مرور پوشه‌های روی ماشین SQL Server.
    ///
    /// چرا از خود سرویس برنامه فایل‌سیستم خوانده نمی‌شود؟
    ///   چون مسیر بک‌آپ باید روی ماشین SQL باشد و معمولاً سرویس برنامه
    ///   و SQL Server دو ماشین جدا هستند. پس با xp_dirtree روی خود SQL
    ///   لیست پوشه‌ها را می‌گیریم.
    ///
    /// اگر path خالی باشد، درایوها (C:, D:, …) برگردانده می‌شوند:
    ///   با xp_dirtree نمی‌شود درایوها را لیست کرد، پس از
    ///   sys.master_files (مسیر فایل‌های دیتابیس) درایوها را استخراج می‌کنیم
    ///   و C: و D: را همیشه اضافه می‌کنیم.
    ///
    /// xp_dirtree برای هر پوشه برگرداندن file=1 (فایل) و file=0 (پوشه)
    /// را برمی‌گرداند و depth=1 فقط یک سطح می‌دهد.
    /// </summary>
    public async Task<BackupFolderListDto> BrowseFoldersAsync(string? path, CancellationToken ct)
    {
        var result = new BackupFolderListDto { Path = (path ?? "").Trim() };

        await using var conn = new SqlConnection(ConnectionString);
        await conn.OpenAsync(ct);

        // ── حالت ۱: مسیر خالی → لیست درایوها ──
        if (string.IsNullOrWhiteSpace(result.Path))
        {
            var drives = new SortedSet<string>(StringComparer.OrdinalIgnoreCase) { "C:", "D:" };
            try
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    SELECT DISTINCT LEFT(physical_name, 2)
                    FROM sys.master_files
                    WHERE physical_name LIKE '[A-Za-z]:%';";
                await using var rd = await cmd.ExecuteReaderAsync(ct);
                while (await rd.ReadAsync(ct))
                {
                    var d = rd.IsDBNull(0) ? null : rd.GetString(0);
                    if (!string.IsNullOrWhiteSpace(d)) drives.Add(d.ToUpperInvariant());
                }
            }
            catch { /* اگر نشد، حداقل C: و D: را نشان بده */ }

            result.Drives = drives.ToList();
            return result;
        }

        // ── حالت ۲: مسیر مشخص → لیست زیرپوشه‌ها ──
        ValidateOutputPath(result.Path);
        result.ParentPath = ParentOf(result.Path);

        try
        {
            await using var cmd = conn.CreateCommand();
            // xp_dirtree جدول موقتی می‌سازد؛ باید داخل یک exec با INSERT ... EXEC آید
            cmd.CommandText = @"
                IF OBJECT_ID(N'tempdb..#dt') IS NOT NULL DROP TABLE #dt;
                CREATE TABLE #dt (
                    subdirectory nvarchar(512) NULL,
                    depth        int NULL,
                    file         int NULL
                );
                INSERT INTO #dt EXEC master.dbo.xp_dirtree @path, 1, 1;
                SELECT subdirectory, file FROM #dt ORDER BY file DESC, subdirectory;";
            cmd.Parameters.AddWithValue("@path", result.Path);

            await using var rd = await cmd.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct))
            {
                if (rd.IsDBNull(0)) continue;
                var name = rd.GetString(0);
                var isFile = !rd.IsDBNull(1) && rd.GetInt32(1) == 1;
                if (isFile) continue; // فقط پوشه‌ها
                result.Folders.Add(new BackupFolderDto
                {
                    Name = name,
                    FullPath = CombinePath(result.Path, name),
                    ParentPath = result.Path
                });
            }
        }
        catch (SqlException ex)
        {
            result.Error = "مرور پوشه‌های سرور SQL ممکن نشد: " + ex.Message +
                           " — می‌توانید مسیر را دستی وارد کنید.";
        }

        return result;
    }

    /// <summary>مسیر والد — برای دکمهٔ «بالا». ریشهٔ درایو برای خودش null برمی‌گرداند.</summary>
    private static string? ParentOf(string path)
    {
        var p = path.TrimEnd('\\', '/');
        var idx = p.LastIndexOfAny(new[] { '\\', '/' });
        if (idx <= 0) return null;
        var parent = p[..idx];
        // ریشهٔ درایو («D:») والد ندارد
        if (parent.Length == 2 && parent[1] == ':') return null;
        return parent;
    }

    private static string CombinePath(string dir, string name) =>
        dir.TrimEnd('\\', '/') + "\\" + name;

    // ─────────────────────────── کمکی‌ها ───────────────────────────

    private async Task<string> GetDefaultOutputPathAsync(SqlServerInfo info, CancellationToken ct)
    {
        // تلاش برای خواندن مسیر پیش‌فرض بک‌آپ سرور
        try
        {
            await using var conn = new SqlConnection(ConnectionString);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(400))";
            var obj = await cmd.ExecuteScalarAsync(ct);
            if (obj is string s && !string.IsNullOrWhiteSpace(s)) return s;
        }
        catch { /* نادیده */ }
        return Path.Combine(_env.ContentRootPath, "App_Data", "Backups");
    }

    /// <summary>مسیر باید مطلق ویندوزی باشد — مسیر نسبی در BACKUP DATABASE خطا می‌دهد.</summary>
    private static void ValidateOutputPath(string path)
    {
        if (!IsValidWindowsPath(path))
            throw new InvalidOperationException(
                "مسیر خروجی باید یک مسیر مطلق ویندوزی باشد (مثل D:\\Backups). " +
                "مسیر نسبی یا مسیر با کاراکتر غیرمجاز در BACKUP DATABASE خطا می‌دهد.");
    }

    private static bool IsValidWindowsPath(string p)
    {
        if (string.IsNullOrWhiteSpace(p)) return false;
        if (p.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
        // مسیر مطلق: X:\... یا \\server\share
        return p.Length >= 3 && char.IsLetter(p[0]) && p[1] == ':' && (p[2] == '\\' || p[2] == '/')
               || p.StartsWith(@"\\", StringComparison.Ordinal);
    }

    private static async Task BackupDatabaseAsync(SqlConnection conn, string database, string path, bool compression, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandTimeout = 0; // بک‌آپ ممکن است طولانی باشد
        cmd.CommandText =
            $"BACKUP DATABASE [{database.Replace("]", "]]")}] TO DISK = @path " +
            "WITH COPY_ONLY, CHECKSUM, INIT, FORMAT, STATS = 10" +
            (compression ? ", COMPRESSION" : "") + ";";
        cmd.Parameters.AddWithValue("@path", path);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task VerifyBackupAsync(SqlConnection conn, string path, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandTimeout = 0;
        cmd.CommandText = "RESTORE VERIFYONLY FROM DISK = @path WITH CHECKSUM;";
        cmd.Parameters.AddWithValue("@path", path);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static bool IsCompressionUnsupported(SqlException ex) =>
        ex.Number is 3013 or 1809 ||
        ex.Message.Contains("COMPRESSION", StringComparison.OrdinalIgnoreCase);

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
