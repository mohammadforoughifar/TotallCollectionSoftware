using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور خودخدمتی کارکنان (فاز ۱۰).
/// کارها: ورود دومرحله‌ای (OTP)، ماسک‌کردن اطلاعات حساس، ساخت زنجیرهٔ تأیید،
/// محاسبهٔ مهلت پاسخ (SLA)، کنترل ماندهٔ مرخصی از فاز ۳، و امنیت نشست.
/// </summary>
public static class HrSelfServiceEngine
{
    /// <summary>تاریخ جاری سامانه در تقویم شمسی (مبنای محاسبهٔ مهلت‌ها).</summary>
    public static string Today => HrmPersianCalendar.Today();

    public const int SessionMinutes = 30;
    public const int MaxFailedAttempts = 5;

    private static readonly char[] FaDigits = { '۰', '۱', '۲', '۳', '۴', '۵', '۶', '۷', '۸', '۹' };

    public static string Fa(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] >= '0' && chars[i] <= '9') chars[i] = FaDigits[chars[i] - '0'];
        }
        return new string(chars);
    }

    // ---------------------------------------------------------------- تاریخ (تقویم شمسی واقعی)
    public static int DaysBetween(string from, string to)
        => Math.Max(0, HrmPersianCalendar.DaysBetween(from, to));

    /// <summary>افزودن روز به تاریخ شمسی با تقویم واقعی هجری شمسی.</summary>
    public static string AddDays(string date, int days)
        => HrmPersianCalendar.AddDays(date, days);

    public static bool IsOverdue(string? dueDate, string? closeDate)
    {
        if (string.IsNullOrWhiteSpace(dueDate)) return false;
        var reference = string.IsNullOrWhiteSpace(closeDate) ? Today : closeDate;
        return DaysBetween(dueDate, reference) > 0;
    }

    /// <summary>روزهای باقی‌مانده تا مهلت (منفی = گذشته).</summary>
    public static int DaysLeft(string? dueDate, string? closeDate = null)
    {
        if (string.IsNullOrWhiteSpace(dueDate)) return 0;
        var reference = string.IsNullOrWhiteSpace(closeDate) ? Today : closeDate;
        return DaysBetween(reference, dueDate);
    }

    // ------------------------------------------------------------ ماسک‌کردن
    /// <summary>کد ملی: سه رقم اول و دو رقم آخر نمایان.</summary>
    public static string MaskNationalId(string? nationalId)
    {
        var s = (nationalId ?? "").Trim();
        if (s.Length < 6) return "***";
        return s[..3] + new string('*', Math.Max(0, s.Length - 5)) + s[^2..];
    }

    /// <summary>موبایل: چهار رقم آخر نمایان (۰۹۱۲***۴۵۶۷).</summary>
    public static string MaskMobile(string? mobile)
    {
        var s = (mobile ?? "").Trim();
        if (s.Length < 7) return "***";
        return s[..4] + "***" + s[^4..];
    }

    /// <summary>شماره شبا: فقط چهار رقم آخر.</summary>
    public static string MaskIban(string? iban)
    {
        var s = (iban ?? "").Replace(" ", "").Trim();
        if (s.Length < 8) return "IR**";
        return "IR" + new string('*', s.Length - 6) + s[^4..];
    }

    /// <summary>شماره کارت: چهار رقم آخر نمایان.</summary>
    public static string MaskCard(string? card)
    {
        var s = (card ?? "").Replace("-", "").Replace(" ", "").Trim();
        if (s.Length < 8) return "****";
        return "**** **** **** " + s[^4..];
    }

    // ------------------------------------------------------------- ورود/OTP امن (رمزنگاری‌شده)
    public const int OtpTtlSeconds = 120;
    private sealed record PendingOtp(byte[] Hash, DateTime ExpiresAtUtc);
    private static readonly ConcurrentDictionary<string, PendingOtp> OtpStore = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>ساخت کد یک‌بارمصرف شش‌رقمی امن با RandomNumberGenerator.</summary>
    public static string NewOtp() => RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");

    /// <summary>تولید و ذخیرهٔ امن هش SHA-256 کد یک‌بارمصرف با انقضای ۱۲۰ ثانیه (یک‌بارمصرف).</summary>
    public static string IssueOtp(string loginName)
    {
        var code = NewOtp();
        var key = (loginName ?? "").Trim();
        var hash = HashOtp(key, code);
        OtpStore[key] = new PendingOtp(hash, DateTime.UtcNow.AddSeconds(OtpTtlSeconds));
        return code;
    }

    /// <summary>راستی‌آزمایی زمان‌ثابت (Constant-Time) و مصرف یک‌بارهٔ کد OTP.</summary>
    public static bool VerifyAndConsumeOtp(string loginName, string? code)
    {
        var key = (loginName ?? "").Trim();
        var clean = (code ?? "").Trim();
        if (clean.Length != 6 || !clean.All(char.IsDigit)) return false;
        if (!OtpStore.TryGetValue(key, out var pending)) return false;
        if (DateTime.UtcNow > pending.ExpiresAtUtc)
        {
            OtpStore.TryRemove(key, out _);
            return false;
        }
        var candidate = HashOtp(key, clean);
        if (!CryptographicOperations.FixedTimeEquals(candidate, pending.Hash)) return false;
        OtpStore.TryRemove(key, out _);
        return true;
    }

    private static byte[] HashOtp(string loginName, string otp)
        => SHA256.HashData(Encoding.UTF8.GetBytes($"HRM-SSP-OTP:{loginName.ToLowerInvariant()}:{otp}"));

    /// <summary>توکن نشست تصادفی امن (۳۲ نویسهٔ هگز از RandomNumberGenerator).</summary>
    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    /// <summary>پایان نشست بر پایهٔ زمان شروع و مدت مجاز.</summary>
    public static bool SessionExpired(string? startedAt, int minutes = SessionMinutes)
    {
        if (string.IsNullOrWhiteSpace(startedAt)) return true;
        if (!DateTime.TryParse(startedAt, out var start)) return true;
        return DateTime.Now > start.AddMinutes(minutes);
    }

    public static string SessionRemainingText(string? startedAt, int minutes = SessionMinutes)
    {
        if (string.IsNullOrWhiteSpace(startedAt) || !DateTime.TryParse(startedAt, out var start)) return "—";
        var left = minutes - (int)(DateTime.Now - start).TotalMinutes;
        return left <= 0 ? "منقضی" : $"{Fa(left.ToString())} دقیقه";
    }

    /// <summary>آیا حساب باید قفل شود؟</summary>
    public static bool ShouldLock(int failedCount) => failedCount >= MaxFailedAttempts;

    // ------------------------------------------------------------ گردش تأیید
    /// <summary>زنجیرهٔ تأیید یک نوع درخواست را به فهرست نقش‌ها تبدیل می‌کند.</summary>
    public static List<string> ApprovalRoles(string? chain)
    {
        var roles = new List<string>();
        foreach (var part in (chain ?? "").Split('،', ','))
        {
            var role = part.Trim();
            if (role.Length > 0 && !roles.Contains(role)) roles.Add(role);
        }
        return roles;
    }

    public static int TotalStepsOf(string? chain) => Math.Max(1, ApprovalRoles(chain).Count);

    /// <summary>وضعیت جاری درخواست از روی وضعیت گام فعلی.</summary>
    public static string StatusAfterStep(string stepStatus, int stepNo, int totalSteps)
    {
        if (stepStatus == "ردشده") return "ردشده";
        return stepNo >= totalSteps ? "تأییدشده" : "در حال تأیید";
    }

    /// <summary>پیشرفت تأیید (۰..۱۰۰).</summary>
    public static int ProgressPercent(int currentStep, int totalSteps, string status)
    {
        if (status is "تأییدشده") return 100;
        if (status is "ردشده" or "لغو") return 0;
        if (totalSteps <= 0) return 0;
        return Math.Clamp((int)Math.Round(currentStep * 100m / totalSteps), 0, 100);
    }

    public static bool IsClosed(string status) => status is "تأییدشده" or "ردشده" or "لغو";

    public static string StatusClass(string status) => status switch
    {
        "تأییدشده" => "ok",
        "در حال تأیید" => "good",
        "در انتظار" => "warn",
        "ردشده" => "bad",
        "لغو" => "wait",
        _ => "kind"
    };

    // --------------------------------------------------------- ماندهٔ مرخصی
    /// <summary>
    /// کنترل ماندهٔ مرخصی از جدول فاز ۳ پیش از ثبت درخواست.
    /// خروجی: (مجاز؟، مانده، پیام)
    /// </summary>
    public static async Task<(bool Allowed, decimal Remaining, string Message)> CheckLeaveAsync(
        HrmDbContext db, int personId, string leaveTypeCode, decimal requestedDays, short year,
        CancellationToken ct = default)
    {
        var balance = await db.HrmAttLeaveBalances.AsNoTracking()
            .FirstOrDefaultAsync(b => b.PersonId == personId && b.LeaveTypeCode == leaveTypeCode && b.Year == year, ct);

        if (balance == null)
            return (false, 0, "ماندهٔ مرخصی برای این نوع تعریف نشده است — با کارشناس حضور و غیاب تماس بگیرید.");

        var remaining = balance.RemainingDays;
        if (requestedDays <= 0)
            return (false, remaining, "تعداد روز درخواستی باید بزرگ‌تر از صفر باشد.");

        var type = await db.HrmAttLeaveTypes.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Code == leaveTypeCode, ct);
        var max = type == null ? 30 : type.MaxPerRequestDays;
        if (max > 0 && requestedDays > max)
            return (false, remaining, $"سقف هر درخواست {Fa(max.ToString())} روز است.");

        if (requestedDays > remaining)
            return (false, remaining, $"ماندهٔ شما {Fa(remaining.ToString("N1"))} روز است و کافی نیست.");

        return (true, remaining, "ماندهٔ مرخصی کافی است.");
    }

    /// <summary>آیا این نوع درخواست نیازمند مدرک پیوست است؟</summary>
    public static bool RequiresAttachment(string? typeCode) =>
        typeCode is "SSP-LV-02" or "SSP-LV-03" or "SSP-DOC-01" or "SSP-FIN-02";

    // --------------------------------------------------------------- کمکی‌ها
    public static string TypeIcon(string? typeCode) => typeCode switch
    {
        "SSP-LV-01" or "SSP-LV-02" or "SSP-LV-03" => "🌴",
        "SSP-PAY-01" or "SSP-PAY-02" => "🧾",
        "SSP-DOC-01" or "SSP-DOC-02" => "📄",
        "SSP-ID-01" or "SSP-ID-02" => "🪪",
        "SSP-TRN-01" => "🎓",
        "SSP-WEL-01" => "🎁",
        "SSP-FIN-01" or "SSP-FIN-02" => "💳",
        _ => "📌"
    };

    public static string ProgressBarWidth(int percent) => $"width:{Math.Max(2, Math.Min(100, percent))}%";
}
