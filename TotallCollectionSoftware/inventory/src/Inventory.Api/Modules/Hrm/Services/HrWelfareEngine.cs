using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور فاز ۷ — همهٔ محاسبات رفاه و خدمات از این‌جا می‌آید:
/// <list type="bullet">
/// <item>اعتبار هر نفر = سرانهٔ سبد پروفایل‌شده بر اساس ماه‌های استحقاق (۱۲ ماه = ۱۰۰٪).</item>
/// <item>مبلغ درخواست = مقدار × قیمت واحد، محدود به سقف قلم.</item>
/// <item>زنجیرهٔ تأیید بر پایهٔ مبلغ: تا ۱۰ میلیون یک‌مرحله، تا ۳۰ میلیون دومرحله، بالاتر کمیتهٔ رفاه.</item>
/// <item>سهم شرکت در ایاب‌وذهاب از درصد توافقی؛ باقی سهم کارمند.</item>
/// </list>
/// </summary>
public static class HrWelfareEngine
{
    /// <summary>سقف مرحلهٔ اول تأیید (ریال).</summary>
    public const decimal Step1Limit = 10_000_000m;

    /// <summary>سقف مرحلهٔ دوم؛ بالاتر از آن کمیتهٔ رفاه هم تأیید می‌کند.</summary>
    public const decimal Step2Limit = 30_000_000m;

    /// <summary>اعتبار باقی‌ماندهٔ سهمیه.</summary>
    public static decimal Remaining(decimal totalCredit, decimal usedCredit) =>
        Math.Max(0m, totalCredit - usedCredit);

    /// <summary>درصد مصرف سهمیه (۰ تا ۱۰۰).</summary>
    public static int BurnPercent(decimal totalCredit, decimal usedCredit)
    {
        if (totalCredit <= 0) return 0;
        var pct = usedCredit * 100m / totalCredit;
        return (int)Math.Round(Math.Clamp(pct, 0m, 100m), MidpointRounding.AwayFromZero);
    }

    /// <summary>اعتبار پروفایل‌شده: سرانهٔ سالانه × ماه‌های استحقاق ÷ ۱۲.</summary>
    public static decimal ProrateCredit(decimal annualPerCapita, int eligibleMonths)
    {
        var months = Math.Clamp(eligibleMonths, 0, 12);
        return Math.Round(annualPerCapita * months / 12m, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>مبلغ درخواست: مقدار × قیمت واحد، محدود به سقف قلم (سقف صفر = بی‌سقف).</summary>
    public static decimal RequestAmount(decimal unitPrice, int qty, decimal ceiling)
    {
        var raw = unitPrice * Math.Max(0, qty);
        return ceiling > 0 ? Math.Min(raw, ceiling) : raw;
    }

    /// <summary>آیا این نفر با قاعدهٔ استحقاق هم‌خوان است؟</summary>
    public static bool IsEligible(HrmWelRule rule, string? employmentType, int tenureMonths, string? gradeBand)
    {
        if (!rule.IsActive) return false;
        if (tenureMonths < rule.MinTenureMonths) return false;
        if (!string.IsNullOrWhiteSpace(rule.EmploymentType) &&
            !string.Equals(rule.EmploymentType, employmentType, StringComparison.Ordinal))
            return false;
        if (!string.IsNullOrWhiteSpace(rule.GradeBand) &&
            !string.Equals(rule.GradeBand, gradeBand, StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    /// <summary>قاعدهٔ حاکم: بالاترین اولویتِ هم‌خوان.</summary>
    public static HrmWelRule? ResolveRule(IEnumerable<HrmWelRule> rules, string? employmentType,
        int tenureMonths, string? gradeBand) =>
        rules.Where(r => IsEligible(r, employmentType, tenureMonths, gradeBand))
             .OrderByDescending(r => r.Priority).FirstOrDefault();

    /// <summary>زنجیرهٔ تأیید بر اساس مبلغ درخواست (نام نقش‌ها).</summary>
    public static string[] ApprovalStepsOf(decimal amount) => amount switch
    {
        > Step2Limit => ["سرپرست واحد", "مدیر منابع انسانی", "کمیتهٔ رفاه"],
        > Step1Limit => ["سرپرست واحد", "مدیر منابع انسانی"],
        _ => ["سرپرست واحد"],
    };

    /// <summary>سهم شرکت از هزینهٔ ماهانهٔ ایاب‌وذهاب.</summary>
    public static decimal CompanyShareOf(decimal monthlyFee, decimal sharePercent) =>
        Math.Round(monthlyFee * Math.Clamp(sharePercent, 0m, 100m) / 100m, 0, MidpointRounding.AwayFromZero);

    /// <summary>سهم کارمند از هزینهٔ ماهانهٔ ایاب‌وذهاب.</summary>
    public static decimal PersonShareOf(decimal monthlyFee, decimal sharePercent) =>
        monthlyFee - CompanyShareOf(monthlyFee, sharePercent);

    /// <summary>آیا این درخواست هنوز قابل تصمیم‌گیری است؟</summary>
    public static bool IsDecidable(string? status) => status == "در انتظار";

    /// <summary>وضعیت پس از تصمیم: پرداخت‌شده در گام پرداخت، وگرنه تأییدشده/ردشده.</summary>
    public static string StatusAfter(string decision) => decision switch
    {
        "تأیید" => "تأییدشده",
        "رد" => "ردشده",
        _ => "در انتظار",
    };

    /// <summary>درصد استفاده از بودجهٔ سبد.</summary>
    public static int BudgetUsagePercent(decimal budget, decimal committed)
    {
        if (budget <= 0) return 0;
        var pct = committed * 100m / budget;
        return (int)Math.Round(Math.Clamp(pct, 0m, 999m), MidpointRounding.AwayFromZero);
    }
}
