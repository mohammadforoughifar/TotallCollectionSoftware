using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>موتور محاسباتی سازمانی فاز ۷ (وام، دفترچه اقساط، بیمه تکمیلی و خسارت درمان — تمام مبالغ به ریال).</summary>
public static class HrWelfareEnterpriseEngine
{
    public static (short Year, byte Month) AdvanceJalaliMonth(short startYear, byte startMonth, int offset)
    {
        var total = (startYear * 12 + (startMonth - 1)) + offset;
        return ((short)(total / 12), (byte)((total % 12) + 1));
    }

    public static List<HrmWelLoanInstallment> BuildLoanSchedule(HrmWelLoan loan)
    {
        var principal = Math.Max(0m, Math.Round(loan.PrincipalAmount, 0, MidpointRounding.AwayFromZero));
        var n = Math.Clamp(loan.InstallmentsCount, 1, 120);
        var rate = Math.Clamp(loan.AnnualFeePercent, 0m, 40m);

        var totalFee = Math.Round(principal * (rate / 100m) * (n / 12m), 0, MidpointRounding.AwayFromZero);
        var totalRepayable = principal + totalFee;
        var baseInstallment = Math.Round(totalRepayable / n, 0, MidpointRounding.AwayFromZero);
        var basePrincipal = Math.Round(principal / n, 0, MidpointRounding.AwayFromZero);
        var baseFee = Math.Round(totalFee / n, 0, MidpointRounding.AwayFromZero);

        loan.PrincipalAmount = principal;
        loan.InstallmentsCount = n;
        loan.AnnualFeePercent = rate;
        loan.TotalFeeAmount = totalFee;
        loan.TotalRepayable = totalRepayable;
        loan.MonthlyInstallment = baseInstallment;

        var list = new List<HrmWelLoanInstallment>(n);
        decimal remaining = totalRepayable, sumPrincipal = 0m, sumFee = 0m;
        for (var i = 1; i <= n; i++)
        {
            var isLast = i == n;
            var pPart = isLast ? (principal - sumPrincipal) : basePrincipal;
            var fPart = isLast ? (totalFee - sumFee) : baseFee;
            var amt = pPart + fPart;
            sumPrincipal += pPart;
            sumFee += fPart;
            remaining = Math.Max(0m, remaining - amt);
            var (dy, dm) = AdvanceJalaliMonth(loan.StartYear, loan.StartMonth, i - 1);
            list.Add(new HrmWelLoanInstallment
            {
                LoanId = loan.Id, InstallmentNo = i, DueYear = dy, DueMonth = dm,
                PrincipalPart = pPart, FeePart = fPart, Amount = amt,
                RemainingBalance = remaining, Status = "سررسید نشده"
            });
        }
        return list;
    }

    public static void ComputeInsuranceSplit(HrmWelInsurance ins)
    {
        var persons = 1 + Math.Max(0, ins.DependentsCount);
        var perPerson = Math.Max(0m, Math.Round(ins.MonthlyPerPerson, 0, MidpointRounding.AwayFromZero));
        var companyPct = Math.Clamp(ins.CompanySharePercent, 0m, 100m);

        ins.MonthlyPerPerson = perPerson;
        ins.CompanySharePercent = companyPct;
        ins.TotalMonthlyPremium = perPerson * persons;
        ins.CompanyMonthlyShare = Math.Round(ins.TotalMonthlyPremium * companyPct / 100m, 0, MidpointRounding.AwayFromZero);
        ins.EmployeeMonthlyShare = ins.TotalMonthlyPremium - ins.CompanyMonthlyShare;
    }

    public static decimal ComputeClaimApprovedAmount(decimal claimedAmount, decimal deductiblePercent, decimal ceiling = 0m)
    {
        var raw = Math.Max(0m, claimedAmount);
        var ded = Math.Clamp(deductiblePercent, 0m, 100m);
        var afterDed = Math.Round(raw * (100m - ded) / 100m, 0, MidpointRounding.AwayFromZero);
        return ceiling > 0m ? Math.Min(afterDed, ceiling) : afterDed;
    }
}
