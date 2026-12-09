using Inventory.Api.Data;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using TrsAccount = Inventory.Api.Data.TrsAccount;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Invoicing;

/// <summary>
/// منبع واحد محاسبه و راستی‌آزمایی تسویه، مانده بدهی و بستانکاری قابل مصرف فاکتور فروش.
/// </summary>
public static class SaleChequeSettlementLedger
{
    public static async Task<decimal> ExpectedSettledAmountAsync(AppDbContext db, Transaction sale)
    {
        var activeCheques = (await db.SaleChequeReceipts.AsNoTracking()
            .Where(r => r.TransactionId == sale.Id && r.ReversalDate == null)
            .Select(r => r.Amount).ToListAsync()).Sum();
        var activeInstallments = (await db.SaleChequeInstallmentReceipts.AsNoTracking()
            .Where(r => r.TransactionId == sale.Id && r.ReversalDate == null)
            .Select(r => r.Amount).ToListAsync()).Sum();
        var activeCreditReceipts = (await db.ShopOrderCreditReceipts.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.TransactionId == sale.Id && r.ReversalDate == null)
            .Select(r => r.Amount).ToListAsync()).Sum();
        var inboundAllocations = (await db.SaleChequeCreditSettlements.AsNoTracking()
            .Where(s => s.Kind == SaleChequeCreditSettlementKind.ApplyToSale && s.TargetSaleTransactionId == sale.Id)
            .Select(s => s.Amount).ToListAsync()).Sum();
        var tradeInAllocations = (await db.ShopTradeInUses.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.Kind == TradeInUseKind.ApplyToSale && u.TargetSaleId == sale.Id)
            .Select(u => u.Amount).ToListAsync()).Sum();
        var endorsedCleared = (await db.ShopExpenseCheques.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.SourceTransactionId == sale.Id && c.Kind == ExpenseChequeKind.Received && c.State == ExpenseChequeState.Cleared)
            .Select(c => c.Amount).ToListAsync()).Sum();
        var refundedInitialCash = (await db.SaleChequeCancellations.AsNoTracking()
            .Where(c => c.SaleTransactionId == sale.Id)
            .Select(c => c.RefundedCashAmount).ToListAsync()).Sum();

        return sale.CashAmount - refundedInitialCash + activeCheques + activeInstallments + activeCreditReceipts + inboundAllocations + tradeInAllocations + endorsedCleared;
    }

    public static async Task EnsureSettledAmountConsistentAsync(AppDbContext db, Transaction sale, bool allowUnpostedLegacy = false)
    {
        var charge = await db.SaleChequeCharges.AsNoTracking().FirstOrDefaultAsync(c => c.TransactionId == sale.Id);
        if (charge is not null)
            await SaleChequeShopLedgerIntegrity.EnsureAsync(db, sale, charge, allowUnpostedLegacy);
        // Receipt consistency also matters on ordinary purchase/sale invoices.
        var cheques = await db.SaleChequeReceipts.AsNoTracking().Include(r => r.Cheque)
            .Where(r => r.TransactionId == sale.Id).ToListAsync();
        var installments = await db.SaleChequeInstallmentReceipts.AsNoTracking().Include(r => r.Installment)
            .Where(r => r.TransactionId == sale.Id).ToListAsync();
        var creditReceipts = await db.ShopOrderCreditReceipts.IgnoreQueryFilters().AsNoTracking().Include(r => r.TrsAccount)
            .Where(r => r.TransactionId == sale.Id).ToListAsync();
        var multiCompany = creditReceipts.Count > 0 && await db.SystemCompanies.CountAsync() > 1;
        if (creditReceipts.Any(r => r.CompanyId != sale.CompanyId || r.OperationId == Guid.Empty ||
                (r.TrsAccount.CompanyId.HasValue && r.TrsAccount.CompanyId != sale.CompanyId) ||
                (multiCompany && (sale.CompanyId is not > 0 || r.TrsAccount.CompanyId != sale.CompanyId)) ||
                r.Amount <= 0 || decimal.Round(r.Amount, 2) != r.Amount || r.TrsAccountId <= 0 || r.OrderType != sale.Type || r.OrderNumber != sale.Number ||
                r.PartyId != sale.PartyId || r.Date == default || r.Date.Date < sale.Date.Date ||
                r.ReversalDate.HasValue != r.ReversalOperationId.HasValue || r.ReversalDate.HasValue != r.ReversedAt.HasValue ||
                r.ReversalOperationId == Guid.Empty || (r.ReversalDate.HasValue && r.ReversalDate.Value.Date < r.Date.Date)))
            throw new InvalidOperationException("تاریخچه تسویه نسیه با فاکتور مطابقت ندارد.");
        if (cheques.Any(r => r.CompanyId != sale.CompanyId || r.Amount <= 0 || r.Cheque.TransactionId != sale.Id ||
                r.Cheque.CompanyId != sale.CompanyId || r.ReversalDate.HasValue != r.ReversalOperationId.HasValue ||
                (r.ReversalDate.HasValue && r.ReversalDate.Value.Date < r.Date.Date) ||
                (!r.ReversalDate.HasValue && (!r.Cheque.IsCleared || r.Cheque.Status != ChequeStatus.Cleared ||
                    r.Cheque.Amount != r.Amount || r.Cheque.TrsAccountId != r.TrsAccountId))) ||
            installments.Any(r => r.CompanyId != sale.CompanyId || r.Amount <= 0 || r.Installment.TransactionId != sale.Id ||
                r.Installment.CompanyId != sale.CompanyId || r.ReversalDate.HasValue != r.ReversalOperationId.HasValue ||
                (r.ReversalDate.HasValue && r.ReversalDate.Value.Date < r.Date.Date) ||
                (!r.ReversalDate.HasValue && (!r.Installment.IsPaid || r.Installment.Amount != r.Amount))))
            throw new InvalidOperationException("تاریخچه دریافت یا لغو دریافت فاکتور ناسازگار است.");
        if (!allowUnpostedLegacy)
        {
            // A legacy paid flag is not proof of a dated bank movement.  In particular,
            // do not treat an untracked paid installment/cheque as free credit merely
            // because an old status-only client failed to update SettledAmount.
            var activeBankReceipts = cheques.Where(r => !r.ReversalDate.HasValue)
                .Select(r => (r.TrsAccountId, r.OperationId, r.Date, r.Amount))
                .Concat(installments.Where(r => !r.ReversalDate.HasValue)
                    .Select(r => (r.TrsAccountId, r.OperationId, r.Date, r.Amount))).ToList();
            var receiptAccountIds = activeBankReceipts.Select(r => r.TrsAccountId).Distinct().ToList();
            var receiptAccounts = receiptAccountIds.Count == 0 ? new Dictionary<int, TrsAccount>() :
                await db.TrsAccounts.AsNoTracking().Where(a => receiptAccountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
            var receiptMultiCompany = receiptAccountIds.Count > 0 && await db.SystemCompanies.CountAsync() > 1;
            if (activeBankReceipts.Any(r => r.OperationId == Guid.Empty || r.TrsAccountId <= 0 ||
                    r.Date == default || r.Date.Date < sale.Date.Date || decimal.Round(r.Amount, 2) != r.Amount ||
                    !receiptAccounts.TryGetValue(r.TrsAccountId, out var account) ||
                    (account.CompanyId.HasValue && account.CompanyId != sale.CompanyId) ||
                    (receiptMultiCompany && (sale.CompanyId is not > 0 || account.CompanyId != sale.CompanyId))))
                throw new InvalidOperationException("حساب یا تاریخ دریافت چک و قسط با فاکتور مطابقت ندارد.");
            var orderCheques = await db.Cheques.IgnoreQueryFilters().AsNoTracking()
                .Where(c => c.TransactionId == sale.Id).ToListAsync();
            var orderInstallments = await db.Installments.IgnoreQueryFilters().AsNoTracking()
                .Where(i => i.TransactionId == sale.Id).ToListAsync();
            if (orderCheques.Any(c => c.CompanyId != sale.CompanyId ||
                    ((c.IsCleared || c.Status == ChequeStatus.Cleared) &&
                     !cheques.Any(r => r.ChequeId == c.Id && !r.ReversalDate.HasValue))) ||
                orderInstallments.Any(i => i.CompanyId != sale.CompanyId ||
                    (i.IsPaid && !installments.Any(r => r.InstallmentId == i.Id && !r.ReversalDate.HasValue))))
                throw new InvalidOperationException("چک یا قسط پرداخت‌شده بدون تاریخچه معتبر حساب وجود دارد؛ ابتدا سوابق قدیمی را بررسی کنید.");
        }
        // Trade-in allocations have no bank receipt: they consume an already recorded customer liability.
        var tradeUses = await db.ShopTradeInUses.IgnoreQueryFilters().AsNoTracking().Include(u => u.TradeIn)
            .Where(u => u.TargetSaleId == sale.Id).ToListAsync();
        if (tradeUses.Any(u => u.Kind != TradeInUseKind.ApplyToSale || u.CompanyId != sale.CompanyId ||
                u.TradeIn.CompanyId != sale.CompanyId || u.TradeIn.PartyId != sale.PartyId ||
                !u.TradeIn.FinalizedAt.HasValue || u.OperationId == Guid.Empty || u.Amount <= 0 ||
                u.Date.Date < u.TradeIn.FinalizedAt.Value.Date || u.Date.Date < sale.Date.Date ||
                u.TrsAccountId.HasValue || u.TrsVoucherId.HasValue))
            throw new InvalidOperationException("گردش اعتبار تعویض با فاکتور مطابقت ندارد.");
        if (tradeUses.Count > 0)
        {
            var sourceIds = tradeUses.Select(u => u.TradeInId).Distinct().ToList();
            var allUses = await db.ShopTradeInUses.IgnoreQueryFilters().AsNoTracking()
                .Where(u => sourceIds.Contains(u.TradeInId)).ToListAsync();
            if (tradeUses.Any(u => allUses.Where(x => x.TradeInId == u.TradeInId).Sum(x => x.Amount) > u.TradeIn.Value))
                throw new InvalidOperationException("مصرف اعتبار تعویض بیش از ارزش پذیرش است.");
        }
        var endorsements = await db.ShopExpenseCheques.IgnoreQueryFilters().AsNoTracking().Include(c => c.Expense).Include(c => c.SourceCheque)
            .Where(c => c.SourceTransactionId == sale.Id).ToListAsync();
        if (endorsements.Any(c => c.CompanyId != sale.CompanyId || c.Expense.CompanyId != sale.CompanyId ||
                c.Kind != ExpenseChequeKind.Received || c.SourceCheque is null || c.SourceCheque.TransactionId != sale.Id ||
                c.SourceCheque.CompanyId != sale.CompanyId || c.OperationId == Guid.Empty || c.Amount <= 0 ||
                c.Amount != c.Expense.Amount || c.HandedAt == default || c.HandedAt.Date < sale.Date.Date ||
                c.State is not (ExpenseChequeState.Outstanding or ExpenseChequeState.Cleared or ExpenseChequeState.Returned) ||
                (c.State == ExpenseChequeState.Outstanding && (c.SettledAt.HasValue || c.StatusOperationId.HasValue)) ||
                (c.State != ExpenseChequeState.Outstanding && (!c.SettledAt.HasValue || !c.StatusOperationId.HasValue || c.SettledAt.Value.Date < c.HandedAt.Date)) ||
                (c.State != ExpenseChequeState.Returned && (c.SourceCheque.Status != ChequeStatus.Endorsed || c.SourceCheque.IsCleared ||
                    c.SourceCheque.Amount != c.Amount || c.SourceCheque.Number != c.Number || c.SourceCheque.DueDate.Date != c.DueDate.Date))))
            throw new InvalidOperationException("گردش چک خرج‌شده با هزینه یا فاکتور مبدأ مطابقت ندارد.");
        var expected = await ExpectedSettledAmountAsync(db, sale);
        if (sale.SettledAmount != expected)
            throw new InvalidOperationException("مبلغ تسویه فاکتور با تاریخچه دریافت‌ها و تخصیص‌ها مطابقت ندارد.");
    }

    /// <summary>
    /// بررسی یک‌جای سازگاری فاکتورهای سوددار در گزارش صورت‌حساب. مسیر عادی ثبت عملیات
    /// همچنان از اعتبارسنجی تک‌فاکتور استفاده می‌کند؛ گزارش با چند کوئری گروهی از N+1 جلوگیری می‌کند.
    /// </summary>
    public static async Task EnsureStatementConsistencyAsync(AppDbContext db, IReadOnlyCollection<SaleChequeCharge> charges)
    {
        if (charges.Count == 0) return;
        if (charges.Any(c => c.Transaction is null))
            throw new InvalidOperationException("فاکتور گردش چک برای راستی‌آزمایی بارگذاری نشده است.");

        var saleIds = charges.Select(c => c.TransactionId).Distinct().ToList();
        await SaleChequeShopLedgerIntegrity.EnsureManyAsync(db, charges, allowUnpostedLegacy: true);

        var cheques = await db.SaleChequeReceipts.AsNoTracking().Include(r => r.Cheque)
            .Where(r => saleIds.Contains(r.TransactionId)).ToListAsync();
        var installments = await db.SaleChequeInstallmentReceipts.AsNoTracking().Include(r => r.Installment)
            .Where(r => saleIds.Contains(r.TransactionId)).ToListAsync();
        var creditReceipts = await db.ShopOrderCreditReceipts.IgnoreQueryFilters().AsNoTracking().Include(r => r.TrsAccount)
            .Where(r => saleIds.Contains(r.TransactionId)).ToListAsync();
        var multiCompany = creditReceipts.Count > 0 && await db.SystemCompanies.CountAsync() > 1;
        var tradeUses = await db.ShopTradeInUses.IgnoreQueryFilters().AsNoTracking().Include(u => u.TradeIn)
            .Where(u => u.TargetSaleId.HasValue && saleIds.Contains(u.TargetSaleId.Value)).ToListAsync();
        var tradeInIds = tradeUses.Select(u => u.TradeInId).Distinct().ToList();
        var allTradeUses = tradeInIds.Count == 0
            ? new List<ShopTradeInUse>()
            : await db.ShopTradeInUses.IgnoreQueryFilters().AsNoTracking()
                .Where(u => tradeInIds.Contains(u.TradeInId)).ToListAsync();
        var endorsements = await db.ShopExpenseCheques.IgnoreQueryFilters().AsNoTracking()
            .Include(c => c.Expense).Include(c => c.SourceCheque)
            .Where(c => c.SourceTransactionId.HasValue && saleIds.Contains(c.SourceTransactionId.Value)).ToListAsync();
        var refundedCash = await db.SaleChequeCancellations.AsNoTracking()
            .Where(c => saleIds.Contains(c.SaleTransactionId))
            .GroupBy(c => c.SaleTransactionId)
            .Select(g => new { SaleId = g.Key, Amount = g.Sum(c => c.RefundedCashAmount) })
            .ToDictionaryAsync(x => x.SaleId, x => x.Amount);
        var inboundAllocations = await db.SaleChequeCreditSettlements.AsNoTracking()
            .Where(s => s.Kind == SaleChequeCreditSettlementKind.ApplyToSale && s.TargetSaleTransactionId.HasValue &&
                        saleIds.Contains(s.TargetSaleTransactionId.Value))
            .GroupBy(s => s.TargetSaleTransactionId!.Value)
            .Select(g => new { SaleId = g.Key, Amount = g.Sum(s => s.Amount) })
            .ToDictionaryAsync(x => x.SaleId, x => x.Amount);

        var chequeBySale = cheques.ToLookup(r => r.TransactionId);
        var installmentBySale = installments.ToLookup(r => r.TransactionId);
        var creditBySale = creditReceipts.ToLookup(r => r.TransactionId);
        var tradeUsesBySale = tradeUses.ToLookup(u => u.TargetSaleId!.Value);
        var tradeTotalsBySource = allTradeUses.GroupBy(u => u.TradeInId).ToDictionary(g => g.Key, g => g.Sum(u => u.Amount));
        var endorsementsBySale = endorsements.ToLookup(c => c.SourceTransactionId!.Value);

        foreach (var charge in charges)
        {
            var sale = charge.Transaction;
            var saleCheques = chequeBySale[sale.Id];
            var saleInstallments = installmentBySale[sale.Id];
            var saleCredits = creditBySale[sale.Id];
            if (saleCredits.Any(r => r.CompanyId != sale.CompanyId || r.OperationId == Guid.Empty ||
                    (r.TrsAccount.CompanyId.HasValue && r.TrsAccount.CompanyId != sale.CompanyId) ||
                    (multiCompany && (sale.CompanyId is not > 0 || r.TrsAccount.CompanyId != sale.CompanyId)) ||
                    r.Amount <= 0 || decimal.Round(r.Amount, 2) != r.Amount || r.TrsAccountId <= 0 || r.OrderType != sale.Type ||
                    r.OrderNumber != sale.Number || r.PartyId != sale.PartyId || r.Date == default || r.Date.Date < sale.Date.Date ||
                    r.ReversalDate.HasValue != r.ReversalOperationId.HasValue || r.ReversalDate.HasValue != r.ReversedAt.HasValue ||
                    r.ReversalOperationId == Guid.Empty || (r.ReversalDate.HasValue && r.ReversalDate.Value.Date < r.Date.Date)))
                throw new InvalidOperationException("تاریخچه تسویه نسیه با فاکتور مطابقت ندارد.");
            if (saleCheques.Any(r => r.CompanyId != sale.CompanyId || r.Amount <= 0 || r.Cheque.TransactionId != sale.Id ||
                    r.Cheque.CompanyId != sale.CompanyId || r.ReversalDate.HasValue != r.ReversalOperationId.HasValue ||
                    (r.ReversalDate.HasValue && r.ReversalDate.Value.Date < r.Date.Date) ||
                    (!r.ReversalDate.HasValue && (!r.Cheque.IsCleared || r.Cheque.Status != ChequeStatus.Cleared ||
                        r.Cheque.Amount != r.Amount || r.Cheque.TrsAccountId != r.TrsAccountId))) ||
                saleInstallments.Any(r => r.CompanyId != sale.CompanyId || r.Amount <= 0 || r.Installment.TransactionId != sale.Id ||
                    r.Installment.CompanyId != sale.CompanyId || r.ReversalDate.HasValue != r.ReversalOperationId.HasValue ||
                    (r.ReversalDate.HasValue && r.ReversalDate.Value.Date < r.Date.Date) ||
                    (!r.ReversalDate.HasValue && (!r.Installment.IsPaid || r.Installment.Amount != r.Amount))))
                throw new InvalidOperationException("تاریخچه دریافت یا لغو دریافت فاکتور ناسازگار است.");

            var saleTradeUses = tradeUsesBySale[sale.Id];
            if (saleTradeUses.Any(u => u.Kind != TradeInUseKind.ApplyToSale || u.CompanyId != sale.CompanyId ||
                    u.TradeIn.CompanyId != sale.CompanyId || u.TradeIn.PartyId != sale.PartyId ||
                    !u.TradeIn.FinalizedAt.HasValue || u.OperationId == Guid.Empty || u.Amount <= 0 ||
                    u.Date.Date < u.TradeIn.FinalizedAt.Value.Date || u.Date.Date < sale.Date.Date ||
                    u.TrsAccountId.HasValue || u.TrsVoucherId.HasValue))
                throw new InvalidOperationException("گردش اعتبار تعویض با فاکتور مطابقت ندارد.");
            if (saleTradeUses.Any(u => tradeTotalsBySource.GetValueOrDefault(u.TradeInId) > u.TradeIn.Value))
                throw new InvalidOperationException("مصرف اعتبار تعویض بیش از ارزش پذیرش است.");

            var saleEndorsements = endorsementsBySale[sale.Id];
            if (saleEndorsements.Any(c => c.CompanyId != sale.CompanyId || c.Expense.CompanyId != sale.CompanyId ||
                    c.Kind != ExpenseChequeKind.Received || c.SourceCheque is null || c.SourceCheque.TransactionId != sale.Id ||
                    c.SourceCheque.CompanyId != sale.CompanyId || c.OperationId == Guid.Empty || c.Amount <= 0 ||
                    c.Amount != c.Expense.Amount || c.HandedAt == default || c.HandedAt.Date < sale.Date.Date ||
                    c.State is not (ExpenseChequeState.Outstanding or ExpenseChequeState.Cleared or ExpenseChequeState.Returned) ||
                    (c.State == ExpenseChequeState.Outstanding && (c.SettledAt.HasValue || c.StatusOperationId.HasValue)) ||
                    (c.State != ExpenseChequeState.Outstanding && (!c.SettledAt.HasValue || !c.StatusOperationId.HasValue ||
                        c.SettledAt.Value.Date < c.HandedAt.Date)) ||
                    (c.State != ExpenseChequeState.Returned && (c.SourceCheque.Status != ChequeStatus.Endorsed || c.SourceCheque.IsCleared ||
                        c.SourceCheque.Amount != c.Amount || c.SourceCheque.Number != c.Number || c.SourceCheque.DueDate.Date != c.DueDate.Date))))
                throw new InvalidOperationException("گردش چک خرج‌شده با هزینه یا فاکتور مبدأ مطابقت ندارد.");

            var expected = sale.CashAmount - refundedCash.GetValueOrDefault(sale.Id)
                + saleCheques.Where(r => !r.ReversalDate.HasValue).Sum(r => r.Amount)
                + saleInstallments.Where(r => !r.ReversalDate.HasValue).Sum(r => r.Amount)
                + saleCredits.Where(r => !r.ReversalDate.HasValue).Sum(r => r.Amount)
                + inboundAllocations.GetValueOrDefault(sale.Id)
                + saleTradeUses.Where(u => u.Kind == TradeInUseKind.ApplyToSale).Sum(u => u.Amount)
                + saleEndorsements.Where(c => c.Kind == ExpenseChequeKind.Received && c.State == ExpenseChequeState.Cleared).Sum(c => c.Amount);
            if (sale.SettledAmount != expected)
                throw new InvalidOperationException("مبلغ تسویه فاکتور با تاریخچه دریافت‌ها و تخصیص‌ها مطابقت ندارد.");
        }
    }

    /// <summary>
    /// مانده علامت‌دار فاکتور سوددار: مثبت = بدهی باقی‌مانده مشتری، منفی = بستانکاری باقی‌مانده مشتری.
    /// </summary>
    public static async Task<decimal> SignedChargedSaleBalanceAsync(AppDbContext db, Transaction sale, SaleChequeCharge charge)
    {
        await EnsureSettledAmountConsistentAsync(db, sale);
        var returns = await db.SaleChequeReturns.AsNoTracking()
            .Where(r => r.SaleTransactionId == sale.Id)
            .Select(r => new { r.GoodsAmount, r.VatAmount }).ToListAsync();
        var cancellations = await db.SaleChequeCancellations.AsNoTracking()
            .Where(c => c.SaleTransactionId == sale.Id)
            .Select(c => new { c.ReversedGoodsAmount, c.ReversedVatAmount }).ToListAsync();
        var outboundSettlements = (await db.SaleChequeCreditSettlements.AsNoTracking()
            .Where(s => s.SaleTransactionId == sale.Id)
            .Select(s => s.Amount).ToListAsync()).Sum();

        var remainingBase = charge.BaseAmount
                          - returns.Sum(r => r.GoodsAmount + r.VatAmount)
                          - cancellations.Sum(c => c.ReversedGoodsAmount + c.ReversedVatAmount);
        return remainingBase + charge.Amount - charge.CustomerCredit - sale.SettledAmount + outboundSettlements;
    }

    public static async Task<decimal> UnpaidSaleBalanceAsync(AppDbContext db, Transaction sale)
    {
        var charge = await db.SaleChequeCharges.AsNoTracking().FirstOrDefaultAsync(c => c.TransactionId == sale.Id);
        if (charge is not null)
        {
            var signed = await SignedChargedSaleBalanceAsync(db, sale, charge);
            return Math.Max(0m, signed);
        }
        var returns = await db.Transactions.AsNoTracking().Where(t => t.ReturnOfOrderId == sale.Id).Select(t => t.Amount).ToListAsync();
        var purchaseInterest = sale.Type == TransactionType.Purchase
            ? await db.PurchaseChequeInterests.Where(c => c.TransactionId == sale.Id).Select(c => c.Amount).FirstOrDefaultAsync() : 0m;
        return Math.Max(0m, sale.Amount + purchaseInterest - returns.Sum() - Math.Max(0m, sale.SettledAmount));
    }
}
