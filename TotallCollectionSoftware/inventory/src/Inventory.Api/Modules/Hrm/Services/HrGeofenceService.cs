using System.Text.RegularExpressions;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// سرویس حضور و غیاب مکانی (Geofencing) + ذخیرهٔ امن سلفی + نگاشت کاربر سیستم به پرسنل HRM.
/// • فاصلهٔ جغرافیایی با فرمول دقیق Haversine روی سرور محاسبه می‌شود.
/// • ساعت و تاریخ شمسی تردد همیشه از ساعت سرور (وقت تهران) گرفته می‌شود (نه ساعت گوشی).
/// • عکس سلفی فقط به صورت JPEG/PNG/WebP فشرده در پوشهٔ محافظت‌شدهٔ uploads/hrm/selfies ذخیره می‌شود.
/// </summary>
public static class HrGeofenceService
{
    private const double EarthRadiusMeters = 6_371_000.0;
    private const int MaxSelfieBytes = 900_000; // ~900 KB max

    /// <summary>فاصلهٔ دقیق دو نقطهٔ جغرافیایی بر حسب متر (فرمول Haversine).</summary>
    public static double HaversineMeters(double lat1, double lon1, double lat2, double lon2)
    {
        static double ToRad(double deg) => deg * (Math.PI / 180.0);
        var dLat = ToRad(lat2 - lat1);
        var dLon = ToRad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
              + Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2))
              * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(Math.Max(0, 1 - a)));
        return Math.Round(EarthRadiusMeters * c, 1);
    }

    public sealed record GeoEvalResult(
        bool HasZones,
        bool IsInside,
        bool MatchedByIp,
        HrmAttGeofence? NearestZone,
        double? DistanceMeters,
        string Policy,
        bool RequireSelfie,
        string? RiskFlag
    );

    /// <summary>
    /// ارزیابی موقعیت کارمند نسبت به محدوده‌های فعال مجاز برای او (همهٔ پرسنل یا واحد سازمانی فرد).
    /// بافر ایمن حداکثر ۴۰ متری برای جبران خطای عادی GPS داخل ساختمان اعمال می‌شود.
    /// </summary>
    public static GeoEvalResult EvaluateLocation(
        IReadOnlyList<HrmAttGeofence> zones,
        int? personOrgUnitId,
        double? lat,
        double? lon,
        double? accuracyMeters,
        string? clientIp)
    {
        var active = zones
            .Where(z => z.IsActive && (z.OrgUnitId == null || z.OrgUnitId == 0 || z.OrgUnitId == personOrgUnitId))
            .ToList();

        if (active.Count == 0)
        {
            return new GeoEvalResult(false, true, false, null, null, "AllowWithFlag", true, null);
        }

        // ۱. بررسی انطباق اختیاری با IP شبکه/وای‌فای دفتر
        if (!string.IsNullOrWhiteSpace(clientIp))
        {
            var ip = clientIp.Trim();
            foreach (var z in active)
            {
                if (string.IsNullOrWhiteSpace(z.AllowedIpPrefixes)) continue;
                var prefixes = z.AllowedIpPrefixes.Split(new[] { ',', ';', '\n' },
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (prefixes.Any(p => ip.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                {
                    return new GeoEvalResult(true, true, true, z, 0,
                        string.IsNullOrWhiteSpace(z.OutsidePolicy) ? "AllowWithFlag" : z.OutsidePolicy,
                        z.RequireSelfie, null);
                }
            }
        }

        var flags = new List<string>();
        if (lat is null || lon is null || Math.Abs(lat.Value) > 90 || Math.Abs(lon.Value) > 180)
        {
            var first = active[0];
            flags.Add("بدون موقعیت GPS");
            return new GeoEvalResult(true, false, false, first, null,
                string.IsNullOrWhiteSpace(first.OutsidePolicy) ? "AllowWithFlag" : first.OutsidePolicy,
                first.RequireSelfie, string.Join(" · ", flags));
        }

        if (accuracyMeters is > 250)
            flags.Add($"دقت GPS پایین ({Math.Round(accuracyMeters.Value)} متر)");
        else if (accuracyMeters is <= 0.1)
            flags.Add("دقت GPS غیرعادی (نیازمند بررسی)");

        // بافر خطای GPS داخل ساختمان.
        // سقف مطلق ۴۰ متر، و هرگز بیشتر از ۲۵٪ خودِ شعاع — وگرنه محدودهٔ ۱۰ متری
        // عملاً ۳۰ متری می‌شود و «دقت» تعریف‌شده بی‌معنی خواهد بود.
        var indoorBufferRaw = accuracyMeters is > 0 ? Math.Min(accuracyMeters.Value * 0.5, 40.0) : 0.0;

        HrmAttGeofence? nearest = null;
        double minDist = double.MaxValue;
        HrmAttGeofence? matched = null;
        double matchedDist = double.MaxValue;

        foreach (var z in active)
        {
            var dist = HaversineMeters(lat.Value, lon.Value, z.Latitude, z.Longitude);
            if (dist < minDist)
            {
                minDist = dist;
                nearest = z;
            }
            // حداقل ۵ متر (نه ۲۰) تا محدوده‌های کوچک هم همان‌قدر که تعریف شده‌اند بمانند.
            var radius = Math.Max(5, z.RadiusMeters);
            var buffer = Math.Min(indoorBufferRaw, radius * 0.25);
            var effectiveRadius = radius + buffer;
            if (dist <= effectiveRadius && dist < matchedDist)
            {
                matched = z;
                matchedDist = dist;
            }
        }

        if (matched != null)
        {
            return new GeoEvalResult(true, true, false, matched, Math.Round(matchedDist, 1),
                string.IsNullOrWhiteSpace(matched.OutsidePolicy) ? "AllowWithFlag" : matched.OutsidePolicy,
                matched.RequireSelfie, flags.Count > 0 ? string.Join(" · ", flags) : null);
        }

        flags.Insert(0, $"خارج از محدوده ({Math.Round(minDist)} متر تا {nearest!.Title})");
        return new GeoEvalResult(true, false, false, nearest, Math.Round(minDist, 1),
            string.IsNullOrWhiteSpace(nearest.OutsidePolicy) ? "AllowWithFlag" : nearest.OutsidePolicy,
            nearest.RequireSelfie, string.Join(" · ", flags));
    }

    /// <summary>ساعت فعلی سرور به وقت ایران (تهران) برای جلوگیری از دست‌کاری ساعت گوشی.</summary>
    public static DateTime NowTehran()
    {
        var utc = DateTime.UtcNow;
        foreach (var id in new[] { "Asia/Tehran", "Iran Standard Time" })
        {
            try
            {
                var tz = TimeZoneInfo.FindSystemTimeZoneById(id);
                return TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
            }
            catch { }
        }
        return utc.AddHours(3.5);
    }

    /// <summary>ذخیرهٔ امن تصویر سلفی در مسیر uploads/hrm/selfies/{yyyyMM}/{personId}_{guid}.jpg</summary>
    public static async Task<(string? RelPath, string? Error)> SaveSelfieAsync(
        string uploadsRoot, int personId, string? base64DataUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(base64DataUrl))
            return (null, null);

        var raw = base64DataUrl.Trim();
        var ext = ".jpg";
        var commaIdx = raw.IndexOf(',');
        if (commaIdx > 0)
        {
            var header = raw[..commaIdx].ToLowerInvariant();
            if (header.Contains("image/png")) ext = ".png";
            else if (header.Contains("image/webp")) ext = ".webp";
            else if (header.Contains("image/jpeg") || header.Contains("image/jpg")) ext = ".jpg";
            else return (null, "فرمت تصویر سلفی معتبر نیست (فقط JPEG/PNG/WebP).");
            raw = raw[(commaIdx + 1)..];
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(raw);
        }
        catch
        {
            return (null, "دادهٔ تصویر سلفی نامعتبر است.");
        }

        if (bytes.Length < 1024)
            return (null, "تصویر سلفی ناقص است؛ لطفاً دوباره عکس بگیرید.");
        if (bytes.Length > MaxSelfieBytes)
            return (null, "حجم تصویر سلفی بیش از حد مجاز است.");

        var monthFolder = NowTehran().ToString("yyyyMM");
        var relDir = Path.Combine("hrm", "selfies", monthFolder);
        var absDir = Path.Combine(uploadsRoot, relDir);
        Directory.CreateDirectory(absDir);

        var fileName = $"p{personId}_{Guid.NewGuid():N}{ext}";
        var absPath = Path.Combine(absDir, fileName);
        await File.WriteAllBytesAsync(absPath, bytes, ct);

        return ($"hrm/selfies/{monthFolder}/{fileName}", null);
    }

    /// <summary>خواندن امن فایل سلفی از دیسک و تبدیل به Data URL برای نمایش احراز هویت‌شده.</summary>
    public static async Task<string?> ReadSelfieDataUrlAsync(string uploadsRoot, string? relPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(relPath)) return null;
        var clean = relPath.Replace('\\', '/').TrimStart('/');
        if (!clean.StartsWith("hrm/selfies/", StringComparison.OrdinalIgnoreCase) || clean.Contains(".."))
            return null;

        var abs = Path.GetFullPath(Path.Combine(uploadsRoot, clean.Replace('/', Path.DirectorySeparatorChar)));
        var rootFull = Path.GetFullPath(Path.Combine(uploadsRoot, "hrm", "selfies"));
        if (!abs.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) || !File.Exists(abs))
            return null;

        var bytes = await File.ReadAllBytesAsync(abs, ct);
        var mime = abs.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png"
                 : abs.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ? "image/webp"
                 : "image/jpeg";
        return $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
    }

    /// <summary>
    /// یافتن پرسنل HRM متصل به کاربر لاگین‌شدهٔ سیستم:
    /// ۱) تطبیق با حساب خودخدمتی (HrmSspAccount.LoginName == username یا PersonnelCode == username)
    /// ۲) تطبیق مستقیم نام کاربری با کد پرسنلی یا ایمیل (HrmEmpPerson)
    /// ۳) تطبیق مشخصات کاربر در جدول Users (ایمیل، موبایل یا نام و نام‌خانوادگی)
    /// </summary>
    public static async Task<HrmEmpPerson?> ResolveCurrentPersonAsync(
        HrmDbContext hrmDb, AppDbContext rbacDb, int userId, string username, CancellationToken ct = default)
    {
        var uname = (username ?? "").Trim();
        if (!string.IsNullOrEmpty(uname))
        {
            var unameLow = uname.ToLowerInvariant();

            var acc = await hrmDb.HrmSspAccounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.LoginName.ToLower() == unameLow || a.PersonnelCode.ToLower() == unameLow, ct);
            if (acc != null)
            {
                var p = await hrmDb.HrmEmpPersons.AsNoTracking().FirstOrDefaultAsync(x => x.Id == acc.PersonId, ct);
                if (p != null) return p;
            }

            var direct = await hrmDb.HrmEmpPersons.AsNoTracking()
                .FirstOrDefaultAsync(x => x.PersonnelCode.ToLower() == unameLow
                                       || (x.Email != null && x.Email.ToLower() == unameLow), ct);
            if (direct != null) return direct;
        }

        if (userId > 0)
        {
            var sysUser = await rbacDb.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (sysUser != null)
            {
                if (!string.IsNullOrWhiteSpace(sysUser.Email))
                {
                    var em = sysUser.Email.Trim().ToLowerInvariant();
                    var byEmail = await hrmDb.HrmEmpPersons.AsNoTracking()
                        .FirstOrDefaultAsync(x => x.Email != null && x.Email.ToLower() == em, ct);
                    if (byEmail != null) return byEmail;
                }

                if (!string.IsNullOrWhiteSpace(sysUser.Mobile))
                {
                    var mob = NormalizeMobile(sysUser.Mobile);
                    if (mob.Length >= 10)
                    {
                        var contacts = await hrmDb.HrmEmpContacts.AsNoTracking()
                            .Where(c => c.Mobile != null).ToListAsync(ct);
                        var matchedContact = contacts.FirstOrDefault(c => NormalizeMobile(c.Mobile!) == mob);
                        if (matchedContact != null)
                        {
                            var byMob = await hrmDb.HrmEmpPersons.AsNoTracking()
                                .FirstOrDefaultAsync(x => x.Id == matchedContact.PersonId, ct);
                            if (byMob != null) return byMob;
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(sysUser.FirstName) && !string.IsNullOrWhiteSpace(sysUser.LastName))
                {
                    var fn = sysUser.FirstName.Trim();
                    var ln = sysUser.LastName.Trim();
                    var byName = await hrmDb.HrmEmpPersons.AsNoTracking()
                        .FirstOrDefaultAsync(x => x.FirstName == fn && x.LastName == ln, ct);
                    if (byName != null) return byName;
                }
            }
        }

        return null;
    }

    private static string NormalizeMobile(string m)
    {
        var digits = Regex.Replace(m, @"\D", "");
        if (digits.StartsWith("98") && digits.Length == 12) return "0" + digits[2..];
        if (digits.Length == 10 && digits.StartsWith("9")) return "0" + digits;
        return digits;
    }
}
