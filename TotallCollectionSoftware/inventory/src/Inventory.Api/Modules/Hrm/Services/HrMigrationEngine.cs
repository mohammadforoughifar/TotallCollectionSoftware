namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور مهاجرت داده (فاز ۱۱).
/// کارها: نرمال‌سازی ارقام و تاریخ و موبایل، اعتبارسنجی کد ملی (الگوریتم ۱۱)،
/// تشخیص تکراری، ساخت نگاشت پیش‌فرض هر موجودیت، و امتیاز تطبیق نام
/// برای جلوگیری از درج دوبارهٔ پرسنل موجود.
/// </summary>
public static class HrMigrationEngine
{
    private static readonly char[] FaDigits = { '۰', '۱', '۲', '۳', '۴', '۵', '۶', '۷', '۸', '۹' };
    private static readonly char[] ArDigits = { '٠', '١', '٢', '٣', '٤', '٥', '٦', '٧', '٨', '٩' };

    /// <summary>ارقام فارسی/عربی را لاتین می‌کند و فاصله‌های اضافی را حذف.</summary>
    public static string NormalizeDigits(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var chars = text.Trim().ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            var idx = Array.IndexOf(FaDigits, chars[i]);
            if (idx >= 0) { chars[i] = (char)('0' + idx); continue; }
            idx = Array.IndexOf(ArDigits, chars[i]);
            if (idx >= 0) chars[i] = (char)('0' + idx);
        }
        return new string(chars).Replace("ي", "ی").Replace("ك", "ک");
    }

    /// <summary>
    /// تاریخ‌های رایج سامانهٔ پیشین را به قالب یکدست ۱۴۰۵/۰۹/۰۱ می‌برد.
    /// ورودی‌ها: 1405-9-1 · 1405/09/01 · ۱۴۰۵.۹.۱ · 14050901
    /// </summary>
    public static string NormalizeDate(string? raw)
    {
        var s = NormalizeDigits(raw).Replace('-', '/').Replace('.', '/').Replace('\\', '/');
        if (s.Length == 8 && s.All(char.IsDigit))
            return $"{s[..4]}/{s[4..6]}/{s[6..8]}";

        var parts = s.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 3
            && int.TryParse(parts[0], out var y)
            && int.TryParse(parts[1], out var m)
            && int.TryParse(parts[2], out var d))
        {
            if (y < 100) y += 1400;      // سال دو رقمی سامانهٔ قدیم
            if (m is < 1 or > 12 || d is < 1 or > 31) return string.Empty;
            return $"{y}/{m:00}/{d:00}";
        }
        return string.Empty;
    }

    /// <summary>اعتبارسنجی کد ملی ایران (الگوریتم جمع وزنی ۱۱).</summary>
    public static bool IsValidNationalId(string? nationalId)
    {
        var s = NormalizeDigits(nationalId).PadLeft(10, '0');
        if (s.Length != 10 || !s.All(char.IsDigit)) return false;
        if (s.Distinct().Count() == 1) return false;     // ۱۱۱۱۱۱۱۱۱۱ نامعتبر است

        var sum = 0;
        for (var i = 0; i < 9; i++) sum += (s[i] - '0') * (10 - i);
        var r = sum % 11;
        var check = s[9] - '0';
        return r < 2 ? check == r : check == 11 - r;
    }

    /// <summary>موبایل را به قالب ۰۹xxxxxxxxx می‌برد (پیشوندهای +۹۸ و ۹۸ و ۰).</summary>
    public static string NormalizeMobile(string? mobile)
    {
        var s = NormalizeDigits(mobile).Replace(" ", "").Replace("-", "").Replace("(", "").Replace(")", "");
        if (s.StartsWith("+98")) s = "0" + s[3..];
        else if (s.StartsWith("0098")) s = "0" + s[4..];
        else if (s.StartsWith("98") && s.Length == 12) s = "0" + s[2..];
        else if (s.Length == 10 && s.StartsWith('9')) s = "0" + s;
        return s;
    }

    public static bool IsValidMobile(string? mobile)
    {
        var s = NormalizeMobile(mobile);
        return s.Length == 11 && s.StartsWith("09") && s.All(char.IsDigit);
    }

    /// <summary>کلید یکدست برای تشخیص تکراری (نام + تاریخ تولد).</summary>
    public static string DuplicateKey(string? firstName, string? lastName, string? birthDate)
    {
        var name = (NormalizeDigits(firstName) + "|" + NormalizeDigits(lastName))
            .Replace(" ", "").ToLowerInvariant();
        return name + "|" + NormalizeDate(birthDate);
    }

    /// <summary>
    /// امتیاز تطبیق نام (۰..۱۰۰) — برای جلوگیری از درج دوبارهٔ پرسنل موجود.
    /// مقایسهٔ سادهٔ نویسه‌به‌نویسه با تحمل اختلاف طول.
    /// </summary>
    public static int MatchScore(string? a, string? b)
    {
        var x = NormalizeDigits(a).Replace(" ", "");
        var y = NormalizeDigits(b).Replace(" ", "");
        if (x.Length == 0 || y.Length == 0) return 0;
        if (x == y) return 100;

        var same = 0;
        var len = Math.Min(x.Length, y.Length);
        for (var i = 0; i < len; i++) if (x[i] == y[i]) same++;
        return Math.Clamp((int)Math.Round(same * 100m / Math.Max(x.Length, y.Length)), 0, 99);
    }

    /// <summary>وضعیت رکورد در برابر آستانهٔ تطبیق: درج / به‌روزرسانی / بررسی دستی.</summary>
    public static string DecisionOf(int matchScore) => matchScore switch
    {
        >= 95 => "به‌روزرسانی",
        >= 70 => "بررسی دستی",
        _ => "درج جدید"
    };

    /// <summary>نگاشت پیش‌فرض هر موجودیت هدف — مبنای ساخت خودکار نگاشت‌ها.</summary>
    public static List<(string Source, string Target, string Transform, bool Required)> DefaultMapping(string targetEntity) =>
        targetEntity switch
        {
            "Hrm_EMP_Person" => new()
            {
                ("PCODE", "PersonnelCode", "همان‌طور", true),
                ("FNAME", "FirstName", "همان‌طور", true),
                ("LNAME", "LastName", "همان‌طور", true),
                ("MELI", "NationalId", "کد ملی", true),
                ("BIRTH", "BirthDate", "تاریخ", false),
                ("MOBILE", "Mobile", "موبایل", false)
            },
            "Hrm_EMP_Employment" => new()
            {
                ("PCODE", "PersonId", "کد پرسنلی ← شناسه", true),
                ("HIRED", "HireDate", "تاریخ", true),
                ("CTYPE", "ContractType", "همان‌طور", false),
                ("BASE", "BaseSalary", "عدد", true),
                ("ORG", "OrgUnitId", "کد واحد ← شناسه", false)
            },
            "Hrm_ATT_Monthly" => new()
            {
                ("PCODE", "PersonId", "کد پرسنلی ← شناسه", true),
                ("YM", "Year,MonthNo", "دوره", true),
                ("WORKD", "WorkDays", "عدد", true),
                ("PRESD", "PresentDays", "عدد", true),
                ("LATE", "LateMinutes", "عدد", false)
            },
            "Hrm_PAY_Payslip" => new()
            {
                ("PCODE", "PersonId", "کد پرسنلی ← شناسه", true),
                ("YM", "Year,MonthNo", "دوره", true),
                ("GROSS", "GrossAmount", "عدد", true),
                ("NET", "NetAmount", "عدد", true),
                ("TAX", "TaxAmount", "عدد", false)
            },
            "Hrm_LMS_Enrollment" => new()
            {
                ("PCODE", "PersonId", "کد پرسنلی ← شناسه", true),
                ("CCODE", "CourseId", "کد دوره ← شناسه", true),
                ("EDATE", "EnrolledDate", "تاریخ", false),
                ("PROG", "Progress", "عدد", false)
            },
            _ => new()
            {
                ("PCODE", "PersonId", "کد پرسنلی ← شناسه", true),
                ("TITLE", "Title", "همان‌طور", false)
            }
        };

    /// <summary>درصد پیشرفت یک دسته.</summary>
    public static int ProgressOf(int totalRows, int migratedRows, int failedRows)
    {
        if (totalRows <= 0) return 0;
        return Math.Clamp((int)Math.Round((migratedRows + failedRows) * 100m / totalRows), 0, 100);
    }

    public static string StatusClass(string status) => status switch
    {
        "تکمیل‌شده" or "موفق" or "اصلاح‌شده" => "ok",
        "در حال اجرا" or "آزمایشی" => "good",
        "در انتظار" or "باز" or "بررسی دستی" => "warn",
        "ناموفق" or "خطا" or "بحرانی" => "bad",
        _ => "kind"
    };

    public static string KindIcon(string kind) => kind switch
    {
        "SQL Server" => "🗄",
        "اکسل" => "📊",
        "API" => "🔌",
        "فایل CSV" => "📄",
        _ => "📦"
    };
}
