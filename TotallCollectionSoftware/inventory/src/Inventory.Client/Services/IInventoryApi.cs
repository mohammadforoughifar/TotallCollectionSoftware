using Inventory.Shared;
using Inventory.Shared.Dtos;

namespace Inventory.Client.Services;

// =====================================================================
// اینترفیس‌های سرویس‌های سمت کلاینت — صفحات فقط با این قراردادها کار می‌کنند
// و هیچ صفحه‌ای مستقیماً URL یا HttpClient صدا نمی‌زند.
// =====================================================================

/// <summary>سرویس تنظیمات برنامه.</summary>
public interface ISettingsService
{
    Task<AppSettings> GetAsync();
    Task<AppSettings> SaveAsync(AppSettings settings);
}

/// <summary>پروفایل شرکت/فروشگاه (تعریف شرکت) + تنظیمات چاپ فاکتور.</summary>
public interface ICompanyProfileService
{
    Task<CompanyProfileDto> GetAsync();
    Task<CompanyProfileDto> SaveAsync(CompanyProfileDto profile);
}

/// <summary>سرویس معرف‌ها (بازاریاب‌ها) + کیف پول و پرداخت‌ها.</summary>
public interface IReferrerService
{
    Task<PagedResult<Referrer>> GetPagedAsync(int skip, int take, bool activeOnly = false, string? search = null);
    Task<List<Referrer>> GetAllAsync(bool activeOnly = false);
    Task<Referrer> SaveAsync(Referrer referrer);
    Task DeleteAsync(int id);



    /// <summary>کیف پول معرف‌ها با جستجو و مرتب‌سازی (sortBy: name|commission|paid|balance).</summary>
    Task<List<Referrer>> GetWalletsAsync(string? search = null, string sortBy = "name", bool desc = false);
    Task<List<ReferrerPayment>> GetPaymentsAsync(int? referrerId = null);
    Task<ReferrerPayment> AddPaymentAsync(ReferrerPayment payment);
    Task DeletePaymentAsync(int id);
}

/// <summary>سرویس گروه‌های کالا (درختی).</summary>
public interface ICategoryService
{
    Task<List<ProductCategory>> GetAllAsync(bool activeOnly = false);
    Task<ProductCategory> SaveAsync(ProductCategory category);
    Task DeleteAsync(int id);
}

/// <summary>سرویس واحدهای شمارش.</summary>
public interface IUnitService
{
    Task<PagedResult<MeasureUnit>> GetPagedAsync(int skip, int take, bool activeOnly = false, string? search = null);
    Task<List<MeasureUnit>> GetAllAsync(bool activeOnly = false);
    Task<MeasureUnit> SaveAsync(MeasureUnit unit);
    Task DeleteAsync(int id);
}

/// <summary>سرویس کالاها.</summary>
public interface IProductService
{
    Task<PagedResult<Product>> GetProductsAsync(string? search = null, bool belowOnly = false, int page = 1, int pageSize = 20, int? warehouseId = null, int? categoryId = null);
    Task<List<LookupItem>> GetLookupsAsync();
    Task<Product?> GetByIdAsync(int id);
    Task<Product> SaveAsync(Product product);
    Task DeleteAsync(int id);

    /// <summary>بارگذاری تصویر کالا (فرم تعریف کالای سامانهٔ فروشگاهی) — پاسخ شامل آدرس نسبی تصویر است.</summary>
    Task<ProductImageUploadResult> UploadImageAsync(Stream fileStream, string fileName, int productId = 0, string? contentType = null);

    /// <summary>حذف تصویر کالا و بازگشت به تصویر پیش‌فرض.</summary>
    Task DeleteImageAsync(int productId);

    /// <summary>ورود گروهی کالا «یا» خدمات از فایل اکسل (kind تعیین‌کنندهٔ نوع است).</summary>
    Task<ExcelImportResult> ImportExcelAsync(Stream fileStream, string fileName, int warehouseId,
        ProductImportKind kind = ProductImportKind.Goods);
    Task<ExcelImportResult> ImportExcelBatchAsync(Stream fileStream, string fileName, int warehouseId,
        ProductImportKind kind, int startRow);
    Task<ExcelImportStockResult> CreateOpeningStockImportAsync(ExcelImportStockRequest request);

    /// <summary>دانلود فایل اکسل نمونهٔ کالا یا خدمات (با توکن احراز هویت؛ مرورگر را از صفحه خارج نمی‌کند).</summary>
    Task<(byte[] Data, string FileName, string ContentType)> DownloadTemplateAsync(
        ProductImportKind kind = ProductImportKind.Goods);
}

/// <summary>سرویس انبارها.</summary>
public interface IWarehouseService
{
    Task<PagedResult<Warehouse>> GetPagedAsync(int skip, int take);
    Task<List<Warehouse>> GetAllAsync();
    Task<List<LookupItem>> GetLookupsAsync(bool activeOnly = false);
    Task<Warehouse> SaveAsync(Warehouse warehouse);
    Task DeleteAsync(int id);
}

/// <summary>سرویس طرف حساب‌ها.</summary>
public interface IPartyService
{
    Task<PagedResult<Party>> GetPagedAsync(PartyType type, int skip, int take);
    Task<List<Party>> GetAsync(PartyType type);
    Task<List<LookupItem>> GetLookupsAsync(PartyType type, bool activeOnly = false);
    Task<List<LookupItem>> GetShopCustomerLookupsAsync(string context);
    Task<Party> SaveAsync(Party party);
    Task<Party> SaveShopQuickAsync(Party party);
    Task DeleteAsync(int id);
    Task<PartyStatementReportDto> GetPartyStatementsSummaryAsync(PartyType? type = null, DateTime? from = null, DateTime? to = null, string? search = null);
    Task<PartyStatementDetailDto> GetPartyStatementDetailAsync(int partyId, DateTime? from = null, DateTime? to = null);
}

/// <summary>سرویس موجودی انبار.</summary>
public interface IStockService
{
    Task<PagedResult<StockItem>> GetStockAsync(int? warehouseId = null, string? search = null, bool belowOnly = false, int page = 1, int pageSize = 20);
    Task AdjustAsync(AdjustmentCommand cmd);
}

/// <summary>سرویس اسناد خرید و فروش.</summary>
public interface IOrderService
{
    Task<bool> CanManagePricingAsync();
    Task<DatedSalePriceDto> GetDatedSalePriceAsync(int productId, DateTime date);
    Task<ShopMinimumProfitBasisDto> GetMinimumProfitBasisAsync(int productId, DateTime date, int? saleId);
    /// <summary>
    /// تاریخچهٔ حرکات کالا تا تاریخ سند + روش قیمت‌گذاری مؤثر؛ مبنای ستون سود فرم فاکتور.
    /// نیازمند مجوز «مشاهده سود» است (همان مجوز نمایش ستون سود).
    /// </summary>
    Task<SaleCostHistoryDto> GetSaleCostHistoryAsync(int productId, int warehouseId, DateTime date);

    /// <summary>مجوز فعلی سمت سرور برای نمایش سود فروش.</summary>
    Task<bool> CanViewProfitAsync();
    Task<PagedResult<Product>> GetInvoiceProductsAsync(TransactionType type, int page = 1, int pageSize = 10000);
    Task<List<LookupItem>> GetInvoiceWarehousesAsync(TransactionType type, bool activeOnly = false);
    Task<List<Party>> GetInvoicePartiesAsync(TransactionType type);
    /// <summary>
    /// موجودی تعدادی انبار برای فهرست کالای فاکتور، بدون بهای تمام‌شده.
    /// asOf = تاریخ سند؛ اسناد بعد از آن در موجودی دیده نمیشوند.
    /// </summary>
    Task<PagedResult<InvoiceStockItem>> GetWarehouseStockAsync(int warehouseId, int page = 1,
        int pageSize = 10000, DateTime? asOf = null, int? editingSaleId = null);
    Task<PagedResult<PurchaseReturnProductDto>> SearchPurchaseReturnProductsAsync(string search, int page = 1, bool isSale = false, int? partyId = null, int pageSize = 20, CancellationToken cancellationToken = default);
    Task<PagedResult<PurchaseReturnLineCandidateDto>> SearchPurchaseReturnLinesAsync(PurchaseReturnLineQuery query);
    Task<PagedResult<Order>> GetOrdersAsync(TransactionType type, DateTime? from = null, DateTime? to = null, int? partyId = null, int? warehouseId = null, int page = 1, int pageSize = 20, bool? hasChequeIncome = null, bool openingOnly = false);
    Task<OperationsOrderReportDto> GetReportSummaryAsync(TransactionType type, DateTime? from = null, DateTime? to = null,
        int? partyId = null, int? warehouseId = null, bool? hasChequeIncome = null);
    Task<ChequeIncomeReportDto> GetChequeIncomeReportAsync(DateTime? from = null, DateTime? to = null, int? partyId = null);
    Task<Order?> GetAsync(int id);
    Task<Order> CreateAsync(OrderCommand cmd);
    Task<Order> UpdateAsync(int id, OrderCommand cmd);

    /// <summary>ثبت تحویل فاکتور فروش به مشتری همراه امضای الکترونیکی (الزامی).</summary>
    Task<Order> DeliverAsync(int id, OrderDeliveryCommand cmd);

    /// <summary>وضعیت ویرایش یک سند ماندهٔ اول دوره؛ منبع فعال/غیرفعال بودن دکمهٔ ویرایش.</summary>
    Task<OpeningBalanceEditState> GetOpeningEditStateAsync(int id);

    /// <summary>ویرایش سند ماندهٔ اول دوره با حفظ شناسهٔ همان سند.</summary>
    Task<Order> UpdateOpeningBalanceAsync(int id, OpeningBalanceEditCommand cmd);

    /// <summary>حذف کامل یک ردیف ماندهٔ اول دوره؛ تنها برای سند دست‌نخورده.</summary>
    Task DeleteOpeningBalanceAsync(int id);
    Task ReconcileCashAsync(int id, ShopCashReconciliationCommand cmd);
    Task<ShopOrderCreditState> GetCreditStateAsync(int id);
    Task ReceiveCreditAsync(int id, ShopOrderCreditReceiptCommand cmd);
    Task ReverseCreditReceiptAsync(int id, int receiptId, ShopOrderCreditReversalCommand cmd);
    /// <summary>فاکتورهای بازِ نسیهٔ فروش/خرید یک طرف حساب برای تسویهٔ طرف‌حساب‌محور</summary>
    Task<List<ShopOrderCreditOpenItem>> GetOpenOrderCreditAsync(int partyId, TransactionType type);
    /// <summary>تقسیم یک دریافت/پرداخت بین چند فاکتور بازِ یک طرف حساب؛ از مسیر تسویهٔ نسیهٔ بدون سند</summary>
    Task SettleOrderCreditAsync(ShopOrderCreditBatchCommand cmd);
    Task<SaleChequeReschedulePreview> PreviewChequeRescheduleAsync(int chequeId, DateTime expectedDueDate, DateTime newDueDate);
    Task<SaleChequeReschedulePreview> RescheduleChequeAsync(int chequeId, SaleChequeRescheduleCommand cmd);
    Task ReceiveChequeAsync(int chequeId, SaleChequeReceiptCommand cmd);
    Task ReverseChequeReceiptAsync(int chequeId, SaleChequeReceiptReversalCommand cmd);
    Task ChangeChequeStatusAsync(int chequeId, SaleChequeStatusCommand cmd);
    Task<List<SaleChequeStatusHistoryItem>> GetChequeStatusHistoryAsync(int chequeId);
    Task<SaleChequeReturnPreviewDto> PreviewOrderReturnAsync(int id, SaleChequeReturnPreviewRequest request);
    Task<SaleChequeReturnSummaryDto> PostOrderReturnAsync(int id, SaleChequeReturnCommand cmd);
    Task<SaleChequeReturnPreviewDto> PreviewChequeReturnAsync(int saleId, SaleChequeReturnPreviewRequest req);
    Task<SaleChequeReturnSummaryDto> ReturnChequeOrderAsync(int saleId, SaleChequeReturnCommand cmd);
    Task ReplaceChequeAsync(int chequeId, SaleChequeReplaceCommand cmd);
    Task RefundChequeCreditAsync(int saleId, SaleChequeCreditRefundCommand cmd);
    Task AllocateChequeCreditAsync(int saleId, SaleChequeCreditAllocationCommand cmd);
    Task ReceiveChequeInstallmentAsync(int installmentId, SaleChequeInstallmentReceiptCommand cmd);
    Task ReverseChequeInstallmentReceiptAsync(int installmentId, SaleChequeInstallmentReversalCommand cmd);
    Task CancelChequeOrderAsync(int saleId, SaleChequeCancelCommand cmd);
    Task<Order> EditChequeOrderAsync(int saleId, OrderCommand cmd);
    Task<List<TrsAccount>> GetActiveTreasuryAccountsAsync(TreasuryAccountKind? kind = null);
    Task DeleteAsync(int id);
    Task<decimal> SuggestPriceAsync(int productId, TransactionType type);

    /// <summary>آخرین فاکتور خریدی که شامل این کالاست.</summary>
    Task<Order?> GetLastPurchaseAsync(int productId);

    /// <summary>تاریخچهٔ کامل قیمت خرید کالا از نخستین خرید تا امروز.</summary>
    Task<ProductPurchasePriceHistoryDto> GetPurchasePriceHistoryAsync(int productId, int take = 200);
}

/// <summary>سرویس گزارش‌ها (کاردکس و نقطه سفارش).</summary>
public interface IReportService
{
    Task<List<KardexRow>> GetKardexAsync(int productId, int? warehouseId = null, DateTime? from = null, DateTime? to = null);
    Task<List<ReorderItem>> GetReorderAsync(int? warehouseId = null);
    Task<PagedResult<ReorderItem>> GetReorderPageAsync(int skip, int take, int? warehouseId = null);
}

/// <summary>سرویس داشبورد.</summary>
public interface IDashboardService
{
    Task<DashboardSummary> GetSummaryAsync();
    Task<OperationsDashboardDto> GetOperationsDashboardAsync(DateTime? from = null, DateTime? to = null);
    Task<List<RecentActivity>> GetRecentAsync(int count = 8);
    Task<AdminDashboard> GetAdminDashboardAsync();
    Task ClearChequeAsync(int chequeId);
    Task BounceChequeAsync(int chequeId, string? reason = null);
    Task ResetChequeAsync(int chequeId);
    Task PayInstallmentAsync(int installmentId);
    Task UnpayInstallmentAsync(int installmentId);
    Task SettleCreditAsync(int transactionId, decimal amount);

    // مدیریت اقساط و چک‌های فروشگاهی
    Task<ShopCreditSummary> GetShopCreditSummaryAsync();
    Task<List<ShopChequeItem>> GetShopChequesAsync(ChequeStatus? status = null, TransactionType? txnType = null, string? search = null);
    Task<List<ShopInstallmentItem>> GetShopInstallmentsAsync(bool? isPaid = null, string? search = null);
}

/// <summary>سرویس اعلان‌ها (Toast).</summary>
public interface IToastService
{
    IReadOnlyList<ToastMessage> Toasts { get; }
    event Action? OnChange;
    void Success(string message);
    void Error(string message);
    void Warning(string message);
    void Info(string message);
    /// <summary>اعلان اختصاصی بالای سمت راست برای گردش ثبت فاکتور.</summary>
    void ShowAtTopRight(string message, string kind);
    void Remove(Guid id);
}

/// <summary>سرویس تعمیرات سمت کلاینت.</summary>
public interface IRepairService
{
    // تعمیرکارها
    Task<List<Technician>> GetTechniciansAsync(bool activeOnly = false);
    Task<Technician> SaveTechnicianAsync(Technician technician);
    Task DeleteTechnicianAsync(int id);

    // پذیرش‌ها
    Task<PagedResult<RepairOrderDto>> GetRepairsAsync(string? search, RepairStatus? status, int? technicianId, int page, int pageSize);
    Task<RepairOrderDto> GetRepairAsync(int id);
    Task<RepairOrderDto> SaveRepairAsync(RepairOrderDto repair);
    Task DeleteRepairAsync(int id);
    Task<RepairOrderDto> SetStatusAsync(int id, RepairStatus status);
    Task<RepairOrderDto> InvoiceAsync(int id, RepairInvoiceRequest request);
    Task<RepairOrderDto> InvoiceAsync(int id, int warehouseId);
    Task<Order> LinkedInvoiceAsync(int id);
}


/// <summary>سرویس هزینه‌ها سمت کلاینت.</summary>
public interface IExpenseService
{
    Task<List<ExpenseCategoryDto>> GetCategoriesAsync(bool activeOnly = false);
    Task<ExpenseCategoryDto> SaveCategoryAsync(ExpenseCategoryDto category);
    Task DeleteCategoryAsync(int id);

    Task<PagedResult<ExpenseDto>> GetExpensesAsync(string? search, int? categoryId, DateTime? from, DateTime? to, int page, int pageSize);
    Task<ExpenseDto?> GetExpenseAsync(int id);
    Task<ExpenseReportDto> GetReportAsync(int? categoryId, DateTime? from, DateTime? to, string? payment = null);
    Task<List<TrsAccount>> GetChequeBanksAsync();
    Task<List<TrsAccount>> GetExpenseReplacementAccountsAsync();
    Task SettleReturnedExpenseAsync(int id, ExpenseReplacementPaymentCommand command);
    Task<List<ShopChequeItem>> GetAvailableReceivedChequesAsync();
    Task<ExpenseChequeCreatedResult> CreateChequeExpenseAsync(ExpenseChequeCreateCommand command);
    Task ChangeChequeStatusAsync(int id, ExpenseChequeKind kind, ExpenseChequeStatusCommand command);
    Task<List<string>> SuggestExpensePayeesAsync(string term);
    Task<ExpenseDto> SaveExpenseAsync(ExpenseDto expense);
    Task DeleteExpenseAsync(int id);
}

/// <summary>سرویس حواله تحویل کالا — سند «فقط مقدار» (بدون قیمت/ریال).</summary>
public interface IGoodsIssueService
{
    /// <summary>فهرست حواله‌ها با فیلتر مشتری/بازه تاریخ/جستجو (قابل لغو — هر فیلتر تازه، درخواست قبلی را کنار می‌گذارد).</summary>
    Task<List<GoodsIssueDto>> GetAsync(int? partyId = null, DateTime? from = null, DateTime? to = null, string? search = null, CancellationToken ct = default);
    Task<GoodsIssueDto?> GetAsync(int id);
    Task<GoodsIssueDto> SaveAsync(GoodsIssueCommand cmd);
    Task DeleteAsync(int id);

    /// <summary>کالاهای انباری با موجودی — برای انتخاب در سطر بیجک (ورود دستی هم مجاز است).</summary>
    Task<List<GoodsIssueProductOptionDto>> GetProductOptionsAsync();
    Task<List<LookupItem>> GetWarehouseOptionsAsync();
}

/// <summary>مدیریت پورسانت معرف‌های فروشگاه (واحد مالی).</summary>
public interface IShopCommissionClient
{
    Task<CommissionLedgerPage> GetLedgerAsync(DateTime? from, DateTime? to, int? referrerId, string? status,
        string? search, int page = 1, int pageSize = 50);
    Task<CommissionPaymentPage> GetPaymentsAsync(DateTime? from, DateTime? to, int? referrerId, string? status,
        int page = 1, int pageSize = 50);
    Task<CommissionOverviewDto> GetOverviewAsync(DateTime? from, DateTime? to, int? referrerId);
    Task<List<CommissionSummaryRow>> GetSummaryAsync(DateTime? from, DateTime? to, int? referrerId);
    Task<List<CommissionSummaryRow>> GetReferrerBalancesAsync();
    Task<List<CommissionAccountOption>> GetAccountsAsync();
    Task<CommissionPaymentResultDto> AddPaymentAsync(CommissionPaymentCommand command);
    Task<CommissionPaymentDto> ReversePaymentAsync(int id, string reason);
    Task<CommissionResyncResult> ResyncAsync(DateTime? from, DateTime? to, bool withVoucher = false);
    Task<CommissionAccountingAccountsDto> GetAccountingAccountsAsync();
    Task SaveAccountingAccountsAsync(int? expenseAccountId, int? payableAccountId);

    // فاز ۳ — پرداخت گروهی، کارت حساب، دوره‌ها و اعلان
    Task<CommissionBatchResult> AddBatchAsync(CommissionBatchPaymentCommand command);
    Task<CommissionStatementDto> GetStatementAsync(int referrerId, DateTime? from, DateTime? to);
    Task<CommissionNotifyResult> NotifyPaymentAsync(int paymentId);
    Task<List<CommissionPeriodDto>> GetPeriodsAsync();
    Task<CommissionPeriodDto> ClosePeriodAsync(DateTime from, DateTime to, string? note);
    Task<CommissionPeriodDto> ReopenPeriodAsync(int id, string reason);

    // فاز ۴ — داشبورد، فایل واریز و اعلان دسته‌ای
    Task<CommissionDashboardDto> GetDashboardAsync(DateTime? from, DateTime? to);
    Task<CommissionBankFilePreview> PreviewBankFileAsync(CommissionBankFileCommand command);
    Task<CommissionNotifyBatchResult> NotifyBatchAsync(List<int> paymentIds);
    Task<List<CommissionNotifyLogDto>> GetNotifyLogsAsync(DateTime? from, DateTime? to, int take = 50);

    // پورسانت ویزیتور — مستقل از معرف و بدون سند ERP
    Task<List<VisitorCommissionRow>> GetVisitorBalancesAsync();
    Task<CommissionPaymentResultDto> AddVisitorPaymentAsync(VisitorPaymentCommand command);
    Task<List<CommissionPaymentDto>> GetVisitorPaymentsAsync(int userId);
    Task<VisitorStatementDto> GetVisitorStatementAsync(int userId, DateTime? from, DateTime? to);
}

/// <summary>Shop-scoped policy, dated batch preview and audit history.</summary>
public interface IShopPricingClient
{
    Task<ShopPricingPolicyDto> GetPolicyAsync();
    Task<ShopPricingPolicyDto> SavePolicyAsync(ShopPricingPolicyDto policy);
    Task<List<LookupItem>> GetCategoriesAsync();
    Task<ShopPriceAdjustmentPreview> PreviewAsync(ShopPriceAdjustmentRequest request);
    Task<ShopPriceAdjustmentPreview> ApplyAsync(ShopPriceAdjustmentCommand command);
    Task<List<ShopPriceHistoryItem>> GetHistoryAsync();
}
