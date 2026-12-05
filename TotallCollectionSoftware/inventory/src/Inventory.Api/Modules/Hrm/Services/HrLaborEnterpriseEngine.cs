using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// موتور سازمانی فاز ۸ — محاسبهٔ دقیق تسویه‌حساب پایان خدمت مطابق قانون کار ایران (ریال)،
/// کسر خودکار مانده وام‌های فاز ۷، کنترل چک‌لیست ۵ واحدی مفاصاحساب و ارزیابی ریسک انضباطی.
/// </summary>
public static class HrLaborEnterpriseEngine
{
    public sealed record ExitSettlementBreakdown(
        decimal MonthlyBaseSalary,
        decimal DailyWage,
        int ServiceDays,
        decimal ServiceYears,
        decimal SeverancePay,          // سنوات خدمت (ماده ۲۴ قانون کار)
        int UnusedLeaveDays,
        decimal LeaveEncashmentPay,    // بازخرید مرخصی استحقاقی (ماده ۶۶ و ۷۱)
        int CurrentYearWorkedDays,
        decimal ProRataEidBonus,       // عیدی و پاداش پایان‌سال به نسبت کارکرد (۶۰ روز مزد در سال)
        decimal UnpaidSalary,          // حقوق و مزایای معوق ماه آخر
        decimal GrossEntitlement,      // جمع کل مطالبات (ریال)
        decimal LoanRemainingDeduction,// کسر مانده وام‌های فعال فاز ۷ (ریال)
        decimal ClearanceDebtDeduction,// کسر بدهی‌های ثبت‌شده در چک‌لیست مفاصاحساب (ریال)
        decimal OtherDeductions,       // سایر کسور قانونی/جرایم (ریال)
        decimal TotalDeductions,       // جمع کل کسور (ریال)
        decimal NetPayable,            // خالص قابل پرداخت به کارمند (ریال)
        string NetPayableWords);       // خالص به حروف فارسی

    /// <summary>
    /// محاسبهٔ تسویه‌حساب کامل پایان خدمت مطابق قانون کار ایران (همه مبالغ به ریال).
    /// </summary>
    public static ExitSettlementBreakdown ComputeExitSettlement(
        decimal monthlyBaseSalary,
        int serviceDays,
        int unusedLeaveDays,
        int currentYearWorkedDays,
        decimal unpaidSalary,
        decimal activeLoanRemaining,
        decimal clearanceDebts,
        decimal otherDeductions)
    {
        var salary = Math.Max(0m, monthlyBaseSalary);
        var daily = Math.Round(salary / 30m, 0);
        var sDays = Math.Max(0, serviceDays);
        var years = Math.Round(sDays / 365m, 2);

        // سنوات: به ازای هر سال ۱ ماه آخرین مزد (متناسب با روز کارکرد، حداکثر ۳۰ سال)
        var cappedDays = Math.Min(sDays, 30 * 365);
        var severance = Math.Round(salary * cappedDays / 365m, 0);

        // بازخرید مرخصی استحقاقی ذخیره‌شده
        var leaveDays = Math.Max(0, unusedLeaveDays);
        var leavePay = Math.Round(daily * leaveDays, 0);

        // عیدی پایان‌سال متناسب با کارکرد سال جاری (۶۰ روز مزد به ازای ۳۶۵ روز کارکرد)
        var cyDays = Math.Clamp(currentYearWorkedDays, 0, 365);
        var eidBonus = Math.Round((daily * 60m) * cyDays / 365m, 0);

        var unpaid = Math.Max(0m, unpaidSalary);
        var gross = severance + leavePay + eidBonus + unpaid;

        var loanDed = Math.Max(0m, activeLoanRemaining);
        var clearDed = Math.Max(0m, clearanceDebts);
        var otherDed = Math.Max(0m, otherDeductions);
        var totalDed = loanDed + clearDed + otherDed;

        var net = Math.Max(0m, gross - totalDed);
        var words = HrOfficialPayslipService.NumberToPersianWords((long)Math.Round(net, 0)) + " ریال";

        return new ExitSettlementBreakdown(
            salary, daily, sDays, years, severance, leaveDays, leavePay, cyDays, eidBonus, unpaid,
            gross, loanDed, clearDed, otherDed, totalDed, net, words);
    }

    /// <summary>تولید چک‌لیست استاندارد ۵ واحدی مفاصاحساب پایان خدمت.</summary>
    public static List<HrmIrcClearance> BuildDefaultClearanceChecklist(int terminationId, bool alreadyExecuted, string? effectiveDate)
    {
        var units = new (string Unit, string Item)[]
        {
            ("فناوری اطلاعات (IT)", "تحویل لپ‌تاپ/سیستم، ابطال حساب کاربری، ایمیل سازمانی و دسترسی VPN"),
            ("انبار و اموال", "تحویل اموال جمعی‌سپاری‌شده، تجهیزات کارگاهی، ابزارآلات و لباس کار"),
            ("مالی و حسابداری", "تسویه تنخواه، مساعده، پیش‌پرداخت سفر و کنترل اسناد بدهکار"),
            ("رفاه و تسهیلات", "کنترل و تسویه مانده وام‌های فعال (فاز ۷)، بن‌کارت و ابطال بیمه تکمیلی"),
            ("منابع انسانی و حراست", "تحویل کارت پرسنلی و تردد، مصاحبه خروج، قطع بیمه تأمین اجتماعی و صدور گواهی اشتغال"),
        };

        var list = new List<HrmIrcClearance>();
        for (var i = 0; i < units.Length; i++)
        {
            list.Add(new HrmIrcClearance
            {
                TerminationId = terminationId,
                SortOrder = i + 1,
                UnitName = units[i].Unit,
                CheckItem = units[i].Item,
                Status = alreadyExecuted ? "تأییدشده" : (i < 2 ? "تأییدشده" : "در انتظار"),
                SignerName = alreadyExecuted || i < 2 ? "مسئول واحد " + units[i].Unit : null,
                SignedDate = alreadyExecuted || i < 2 ? (effectiveDate ?? HrmPersianCalendar.Today()) : null,
                DebtAmount = 0m,
                Note = alreadyExecuted ? "مفاصاحساب واحد تکمیل و امضا شد." : null
            });
        }
        return list;
    }

    /// <summary>آیا همهٔ واحدهای چک‌لیست مفاصاحساب تأیید شده‌اند؟</summary>
    public static bool IsClearanceComplete(IEnumerable<HrmIrcClearance> items)
    {
        var list = items.ToList();
        return list.Count > 0 && list.All(x => x.Status == "تأییدشده");
    }
}
