using Inventory.Api.Modules.Hrm.Services;
using Xunit;

namespace Inventory.Hrm.Tests;

/// <summary>تست‌های «پایهٔ سنوات» — منطق خالص HrSeniorityCalculator.</summary>
public class SeniorityCalculatorTests
{
    // ── روزهای خدمت در ماه ────────────────────────────────────────────────────

    [Fact]
    public void FullMonth_WhenHiredBeforeMonthStart()
    {
        // استخدام سال‌ها قبل: کل ماه اردیبهشت (۳۱ روز) خدمت محسوب می‌شود، نه سابقهٔ تجمعی
        Assert.Equal(31, HrSeniorityCalculator.ServiceDaysInMonth("1400/01/01", 1405, 2, 22));
    }

    [Fact]
    public void MidMonthHire_CountsFromHireDateToMonthEnd_Inclusive()
    {
        // ۱۶ تا ۳۱ اردیبهشت با احتساب هر دو سر = ۱۶ روز
        Assert.Equal(16, HrSeniorityCalculator.ServiceDaysInMonth("1405/02/16", 1405, 2, 22));
    }

    [Fact]
    public void LessThanMonth_HiredNearMonthEnd()
    {
        Assert.Equal(2, HrSeniorityCalculator.ServiceDaysInMonth("1405/02/30", 1405, 2, 22));
        Assert.Equal(1, HrSeniorityCalculator.ServiceDaysInMonth("1405/02/31", 1405, 2, 22));
    }

    [Fact]
    public void HiredOnFirstDayOfMonth_CountsWholeMonth()
    {
        Assert.Equal(31, HrSeniorityCalculator.ServiceDaysInMonth("1405/02/01", 1405, 2, 22));
    }

    [Fact]
    public void ZeroService_NoHireDateAndNoStoredDays()
    {
        Assert.Equal(0, HrSeniorityCalculator.ServiceDaysInMonth(null, 1405, 2, 0));
        Assert.Equal(0, HrSeniorityCalculator.ServiceDaysInMonth("", 1405, 2, 0));
    }

    [Fact]
    public void Fallback_ToStoredMonthlyRecord_WhenHireDateMissing()
    {
        Assert.Equal(22, HrSeniorityCalculator.ServiceDaysInMonth(null, 1405, 2, 22));
        Assert.Equal(22, HrSeniorityCalculator.ServiceDaysInMonth("   ", 1405, 2, 22));
    }

    [Fact]
    public void Fallback_WhenHireDateIsNotReliable()
    {
        Assert.Equal(22, HrSeniorityCalculator.ServiceDaysInMonth("نامعتبر", 1405, 2, 22));
        Assert.Equal(22, HrSeniorityCalculator.ServiceDaysInMonth("1405/13/01", 1405, 2, 22));
    }

    [Fact]
    public void Fallback_WhenHireDateIsAfterMonthEnd()
    {
        // تاریخ استخدام بعد از پایان ماه است؛ ملاک، سابقهٔ ماهانهٔ ذخیره‌شده است
        Assert.Equal(22, HrSeniorityCalculator.ServiceDaysInMonth("1405/03/01", 1405, 2, 22));
    }

    [Fact]
    public void Fallback_IsClampedToDaysInMonth()
    {
        Assert.Equal(31, HrSeniorityCalculator.ServiceDaysInMonth(null, 1405, 2, 40));
        Assert.Equal(0, HrSeniorityCalculator.ServiceDaysInMonth(null, 1405, 2, -3));
    }

    [Fact]
    public void NoDoubleCounting_OfPreviousMonths()
    {
        // سابقهٔ ۵ سال گذشته نباید در هر ماه دوباره شمرده شود: نتیجه همیشه ≤ طول ماه است
        var days = HrSeniorityCalculator.ServiceDaysInMonth("1400/01/01", 1405, 2, 22);
        Assert.InRange(days, 1, HrmPersianCalendar.DaysInMonth(1405, 2));
        Assert.Equal(HrmPersianCalendar.DaysInMonth(1405, 2), days);
    }

    [Fact]
    public void PersianDigits_AreAccepted()
    {
        Assert.Equal(16, HrSeniorityCalculator.ServiceDaysInMonth("۱۴۰۵/۰۲/۱۶", 1405, 2, 22));
    }

    [Fact]
    public void MonthLength_FollowsRealPersianCalendar()
    {
        // ماه‌های ۱ تا ۶ سی‌ویک روزه، ۷ تا ۱۱ سی روزه و اسفند ۲۹/۳۰ روزه است
        Assert.Equal(31, HrmPersianCalendar.DaysInMonth(1405, 1));
        Assert.Equal(31, HrmPersianCalendar.DaysInMonth(1405, 2));
        Assert.Equal(31, HrmPersianCalendar.DaysInMonth(1405, 3));
        Assert.Equal(30, HrmPersianCalendar.DaysInMonth(1405, 7));
        Assert.Equal(30, HrmPersianCalendar.DaysInMonth(1405, 11));
        Assert.InRange(HrmPersianCalendar.DaysInMonth(1405, 12), 29, 30);

        // سال کبیسه (به تشخیص خود سرویس تقویم): اسفند ۳۰ روزه است و استخدام قبل از ماه ← کل ماه
        var leapYear = Enumerable.Range(1400, 11).First(y => HrmPersianCalendar.IsLeapYear(y));
        Assert.Equal(30, HrmPersianCalendar.DaysInMonth(leapYear, 12));
        Assert.Equal(30, HrSeniorityCalculator.ServiceDaysInMonth($"{leapYear - 1}/01/01", leapYear, 12, 22));
    }

    // ── مبلغ پایهٔ سنوات ───────────────────────────────────────────────────────

    [Fact]
    public void MonthlyBase_ZeroRate_IsZero()
    {
        Assert.Equal(0m, HrSeniorityCalculator.MonthlyBase(0m, 31));
    }

    [Fact]
    public void MonthlyBase_NegativeRate_IsZero()
    {
        Assert.Equal(0m, HrSeniorityCalculator.MonthlyBase(-1_000_000m, 31));
    }

    [Fact]
    public void MonthlyBase_ZeroDays_IsZero()
    {
        Assert.Equal(0m, HrSeniorityCalculator.MonthlyBase(36_500_000m, 0));
    }

    [Fact]
    public void MonthlyBase_FullMonth_IsAnnualRateTimesDaysOver365()
    {
        // ۳۶٬۵۰۰٬۰۰۰ × ۳۱ ÷ ۳۶۵ = ۳٬۱۰۰٬۰۰۰
        Assert.Equal(3_100_000m, HrSeniorityCalculator.MonthlyBase(36_500_000m, 31));
    }

    [Fact]
    public void MonthlyBase_RoundsToRial()
    {
        // ۱٬۰۰۰٬۰۰۰ × ۱۰ ÷ ۳۶۵ = ۲۷٬۳۹۷٫۲۶ → ۲۷٬۳۹۷
        Assert.Equal(27_397m, HrSeniorityCalculator.MonthlyBase(1_000_000m, 10));
    }

    [Fact]
    public void MonthlyBase_MidMonthHire_IsProportional()
    {
        var full = HrSeniorityCalculator.MonthlyBase(36_500_000m, 31);
        var half = HrSeniorityCalculator.MonthlyBase(36_500_000m, 16);
        Assert.True(half < full);
        Assert.Equal(1_600_000m, half); // ۳۶٬۵۰۰٬۰۰۰ × ۱۶ ÷ ۳۶۵
    }
}
