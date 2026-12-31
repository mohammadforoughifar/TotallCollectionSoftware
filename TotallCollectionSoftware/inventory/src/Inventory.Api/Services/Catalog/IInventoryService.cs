using Inventory.Shared;
using Inventory.Shared.Dtos;
using Inventory.Shared.Dtos.Moadian;

namespace Inventory.Api.Services;

/// <summary>
/// قرارداد (اینترفیس) سرویس اصلی برنامه: کالا، انبار، طرف حساب، خرید/فروش،
/// موجودی، کاردکس، نقطه سفارش و داشبورد.
/// کنترلرها فقط با این اینترفیس کار می‌کنند، نه با پیاده‌سازی.
/// </summary>
public interface IInventoryService
{
    // ---------------- تنظیمات ----------------
    Task<AppSettings> GetSettingsAsync();
    Task<AppSettings> SaveSettingsAsync(AppSettings dto);
    Task<ShopCostingMethodDto> SaveCostingMethodAsync(string? method);

    // ---------------- معرف (بازاریاب) ----------------
    Task<List<Referrer>> GetReferrersAsync(bool activeOnly = false, Paging.Request? pagination = null, string? search = null);
    Task<Referrer> SaveReferrerAsync(Referrer dto);
    Task DeleteReferrerAsync(int id);

    // ---------------- کیف پول و پرداخت معرف ----------------
    /// <summary>فهرست کیف پول معرف‌ها با فیلتر و مرتب‌سازی (sortBy: name|commission|paid|balance، desc)</summary>
    Task<List<Referrer>> GetReferrerWalletsAsync(string? search, string? sortBy, bool desc, Paging.Request? pagination = null);
    /// <summary>کیف پول یک معرف، بدون وابسته کردن پنل او به محاسبهٔ سایر معرف‌ها.</summary>
    Task<Referrer?> GetReferrerWalletAsync(int referrerId);
    Task<List<ReferrerPayment>> GetReferrerPaymentsAsync(int? referrerId, Paging.Request? pagination = null);
    Task<ReferrerPayment> AddReferrerPaymentAsync(ReferrerPayment dto);
    Task DeleteReferrerPaymentAsync(int id);

    // ---------------- گروه کالا (درختی) ----------------
    Task<List<ProductCategory>> GetCategoriesAsync(bool activeOnly = false, Paging.Request? pagination = null);
    Task<ProductCategory> SaveCategoryAsync(ProductCategory dto);
    Task DeleteCategoryAsync(int id);

    // ---------------- واحد شمارش ----------------
    Task<List<MeasureUnit>> GetUnitsAsync(bool activeOnly = false, Paging.Request? pagination = null, string? search = null);
    Task<MeasureUnit> SaveUnitAsync(MeasureUnit dto);
    Task DeleteUnitAsync(int id);

    // ---------------- ورود اکسل کالا ----------------
    Task<Dictionary<int, Product>> GetExcelProductDetailsAsync(int[] ids, int? warehouseId);
    Task<ExcelImportResult> ImportProductsAsync(Stream excelStream, int? warehouseId = null,
        ProductImportKind kind = ProductImportKind.Goods);
    Task<ExcelImportResult> ImportProductsBatchAsync(Stream excelStream, int? warehouseId,
        ProductImportKind kind, int startRow, int maxRows);
    Task<ExcelImportStockResult> CreateOpeningStockImportAsync(ExcelImportStockRequest request);
    byte[] BuildProductTemplate(ProductImportKind kind = ProductImportKind.Goods);

    // ---------------- کالا ----------------
    /// <summary>فهرست کالاها با فیلتر گروه (همراه زیرگروه‌ها)، جستجو، انبار و نقطه سفارش.</summary>
    Task<PagedResult<Product>> GetProductsAsync(string? search, bool belowReorderOnly, int page, int pageSize, int? warehouseId = null, int? categoryId = null);
    Task<List<LookupItem>> GetProductLookupsAsync(Paging.Request? pagination = null);

    /// <summary>جست‌وجوی سریع کدهای مؤدیان (واحد سنجش یا کالا/خدمت) برای فرم کالا.</summary>
    Task<List<MoadianCodeLookupItem>> SearchMoadianCodesAsync(string kind, string? query, int take = 40);
    Task<Product?> GetProductAsync(int id);
    Task<Product> SaveProductAsync(Product dto);
    Task DeleteProductAsync(int id);

    // ---------------- انبار ----------------
    Task<List<Warehouse>> GetWarehousesAsync(Paging.Request? pagination = null);
    Task<Warehouse> SaveWarehouseAsync(Warehouse dto);
    Task DeleteWarehouseAsync(int id);

    // ---------------- طرف حساب ----------------
    /// <param name="referrerScope">محدودکردن به پروندهٔ یک معرف (ویزیتور بدون مجوز دیدن کل مشتریان).</param>
    Task<List<Party>> GetPartiesAsync(PartyType type, Paging.Request? pagination = null, int? referrerScope = null);
    /// <summary>فقط مشخصات انتخاب طرف حساب در ثبت فاکتور، بدون مانده و اطلاعات تماس.</summary>
    Task<List<Party>> GetInvoicePartiesAsync(PartyType type);
    Task<Party> SavePartyAsync(Party dto);
    Task DeletePartyAsync(int id);

    // ---------------- موجودی ----------------
    Task<PagedResult<StockItem>> GetStockAsync(int? warehouseId, string? search, bool belowOnly, int page, int pageSize);
    /// <summary>
    /// موجودی تعدادی «تا پایان تاریخ asOf» بر اساس اسناد dated (نه جدول تجمیعی فعلی).
    /// اسناد آینده (مثلاً خرید ۱۴۰۵/۰۸/۲۱) در موجودی فاکتور ۱۴۰۵/۰۸/۲۰ دیده نمیشوند.
    /// گردش ماژول انبارداری هم از دفتر گردشِ تاریخ‌دار تا همین روز بازپخش می‌شود.
    /// </summary>
    Task<Dictionary<(int WarehouseId, int ProductId), decimal>> GetStockQuantitiesAsOfAsync(
        DateTime asOf, int? warehouseId = null, IReadOnlyCollection<int>? productIds = null,
        int? excludeTransactionId = null);
    /// <summary>حد قابل خروج برای هر کالا و انبار؛ شامل اثر برگشت خرید و ضایعات بعد از تاریخ سند.</summary>
    Task<Dictionary<(int WarehouseId, int ProductId), decimal>> GetSellableQuantitiesAsync(
        DateTime asOf, int? warehouseId = null, IReadOnlyCollection<int>? productIds = null,
        int? excludeTransactionId = null);
    /// <summary>
    /// مقدار «قابل ثبت» در تاریخ asOf: کمینهٔ موجودی از پایان همان روز به بعد.
    /// موجودی «تا تاریخ» فقط گذشته را می‌بیند؛ اگر همان کالا بعد از این تاریخ فروش
    /// رفته باشد، فروش عقب‌تاریخ‌خورده آن را دوباره می‌فروشد و موجودی آینده منفی
    /// می‌شود. هم ماندهٔ روز سند و هم سقف قابل‌فروش برای همان انبار برگردانده می‌شود.
    /// </summary>
    Task<PagedResult<InvoiceStockItem>> GetInvoiceStockPageAsync(
        DateTime asOf, int warehouseId, int page, int pageSize, int? editingSaleId = null);
    /// <summary>
    /// تاریخچهٔ حرکات یک کالا در یک انبار تا تاریخ سند، همراه با روش قیمت‌گذاری مؤثر.
    /// فرم فاکتور با همین داده و کلاس مشترک <see cref="SaleCostLayers"/> بهای تمام‌شده را
    /// می‌سازد، تا ستون سود پیش از ثبت با سود ثبت‌شده یکی باشد.
    /// </summary>
    Task<SaleCostHistoryDto> GetSaleCostHistoryAsync(int productId, int warehouseId, DateTime asOf);
    Task AdjustStockAsync(AdjustmentCommand cmd);
    /// <summary>خروج واقعی گارانتی؛ فقط داخل تراکنش سریال‌پذیر پذیرش گارانتی فراخوانی شود.</summary>
    Task<int?> ConsumeWarrantyStockAsync(int warehouseId, int partyId, string warrantyNumber, DateTime at, IReadOnlyCollection<ShopWarrantyItemDto> supplied);

    // ---------------- خرید و فروش ----------------
    Task<Order> CreateOrderAsync(OrderCommand cmd, string? user = null, bool trackShopCash = true);
    Task ReconcileLegacyOrderCashAsync(int id, ShopCashReconciliationCommand cmd, string? user);
    Task<ShopOrderCreditState> GetOrderCreditStateAsync(int id);
    Task ReceiveOrderCreditAsync(int id, ShopOrderCreditReceiptCommand cmd, string? user);
    Task ReverseOrderCreditAsync(int id, int receiptId, ShopOrderCreditReversalCommand cmd, string? user);
    /// <summary>فاکتورهای بازِ نسیهٔ فروش/خرید یک طرف حساب برای تسویهٔ طرف‌حساب‌محور</summary>
    Task<List<ShopOrderCreditOpenItem>> GetOpenOrderCreditAsync(int partyId, TransactionType type);
    /// <summary>تقسیم یک دریافت/پرداخت بین چند فاکتور بازِ یک طرف حساب؛ از مسیر تسویهٔ نسیهٔ بدون سند</summary>
    Task ReceiveOrderCreditBatchAsync(ShopOrderCreditBatchCommand cmd, string? user);
    Task<SaleChequeReschedulePreview> PreviewSaleChequeRescheduleAsync(int chequeId, DateTime expectedDueDate, DateTime newDueDate);
    Task<SaleChequeReschedulePreview> RescheduleSaleChequeAsync(int chequeId, SaleChequeRescheduleCommand cmd, string? user);
    Task ReceiveSaleChequeAsync(int chequeId, SaleChequeReceiptCommand cmd, string? user);
    Task ReverseSaleChequeReceiptAsync(int chequeId, SaleChequeReceiptReversalCommand cmd, string? user);
    Task ChangeSaleChequeStatusAsync(int chequeId, SaleChequeStatusCommand cmd, string? user);
    Task<List<SaleChequeStatusHistoryItem>> GetSaleChequeStatusHistoryAsync(int chequeId);
    Task<SaleChequeReturnPreviewDto> PreviewOrderReturnAsync(int id, SaleChequeReturnPreviewRequest request);
    Task<SaleChequeReturnSummaryDto> PostOrderReturnAsync(int id, SaleChequeReturnCommand cmd, string? actor);
    Task<SaleChequeReturnPreviewDto> PreviewSaleChequeReturnAsync(int saleId, SaleChequeReturnPreviewRequest req);
    Task<SaleChequeReturnSummaryDto> ReturnSaleChequeOrderAsync(int saleId, SaleChequeReturnCommand cmd, string? user);
    Task ReplaceSaleChequeAsync(int chequeId, SaleChequeReplaceCommand cmd, string? user);
    Task RefundSaleChequeCreditAsync(int saleId, SaleChequeCreditRefundCommand cmd, string? user);
    Task ApplySaleChequeCreditAsync(int saleId, SaleChequeCreditAllocationCommand cmd, string? user);
    Task ReceiveSaleChequeInstallmentAsync(int installmentId, SaleChequeInstallmentReceiptCommand cmd, string? user);
    Task ReverseSaleChequeInstallmentReceiptAsync(int installmentId, SaleChequeInstallmentReversalCommand cmd, string? user);
    Task CancelSaleChequeOrderAsync(int saleId, SaleChequeCancelCommand cmd, string? user);
    Task<Order> EditSaleChequeOrderAsync(int saleId, OrderCommand cmd, string? user);
    Task<List<TrsAccount>> GetActiveCompanyTreasuryAccountsAsync(TreasuryAccountKind? kind = null);
    Task<Order> UpdateOrderAsync(int id, OrderCommand cmd, string? user = null, bool allowCashHistoryOverride = false);
    Task<Order?> GetOrderAsync(int id);

    /// <summary>ثبت تحویل فاکتور فروش به مشتری همراه امضای الکترونیکی (الزامی).</summary>
    Task<Order> DeliverOrderAsync(int id, OrderDeliveryCommand cmd, string? user = null);

    /// <summary>وضعیت ویرایش‌پذیری یک سند افتتاحیه (چهار بخش ماژول مانده‌های اول دوره).</summary>
    Task<OpeningBalanceEditState> GetOpeningBalanceEditStateAsync(int id);

    /// <summary>ویرایش سند افتتاحیه در همان سند و با حفظ شناسه؛ گردش‌دار رد می‌شود.</summary>
    Task<Order> UpdateOpeningBalanceAsync(int id, OpeningBalanceEditCommand cmd, string? user = null);

    /// <summary>حذف کامل سند افتتاحیهٔ دست‌نخورده؛ سند دارای گردش رد می‌شود.</summary>
    Task DeleteOpeningBalanceAsync(int id, string? user = null);

    // ---------------- داشبورد ادمین و پرداخت ----------------
    Task<AdminDashboard> GetAdminDashboardAsync();
    Task<PartyStatementReportDto> GetPartyStatementSummaryReportAsync(PartyType? type = null, DateTime? from = null, DateTime? to = null, string? search = null);
    Task<PartyStatementDetailDto> GetPartyStatementDetailAsync(int partyId, DateTime? from = null, DateTime? to = null);

    Task ClearChequeAsync(int chequeId);
    Task BounceChequeAsync(int chequeId, string? reason);
    Task ResetChequeAsync(int chequeId);
    Task PayInstallmentAsync(int installmentId);
    Task UnpayInstallmentAsync(int installmentId);
    Task SettleCreditAsync(int transactionId, decimal amount);

    // ---------------- مدیریت چک و اقساط فروشگاهی ----------------
    Task<ShopCreditSummary> GetShopCreditSummaryAsync();
    Task<List<ShopChequeItem>> GetShopChequesAsync(ChequeStatus? status, TransactionType? txnType, string? search);
    Task<List<ShopInstallmentItem>> GetShopInstallmentsAsync(bool? isPaid, string? search);

    /// <summary>کالاهای موجود برای پنل معرف (نیازمند دسترسی CanViewProducts).</summary>
    Task<List<ReferrerProductItem>> GetReferrerProductsAsync(int referrerId, string? search, bool bypassFlag = false, Paging.Request? pagination = null);
    Task<PagedResult<Order>> GetOrdersAsync(TransactionType type, DateTime? from, DateTime? to, int? partyId, int? warehouseId, int page, int pageSize, bool? hasChequeIncome = null, bool openingOnly = false);
    Task<ScrapDocument> CreateScrapAsync(ScrapCommand command);
    Task<ScrapPostResult> PostScrapAsync(ScrapPostInput input);
    Task<PagedResult<ScrapDocument>> GetScrapAsync(int page, int pageSize);
    Task<ScrapDraftDto> SaveScrapDraftAsync(int? id, ScrapDraftInput input);
    Task<ScrapDraftDto?> GetScrapDraftAsync(int id);
    Task<PagedResult<ScrapDraftDto>> GetScrapDraftsAsync(int page, int pageSize);
    Task DeleteScrapDraftAsync(int id, string version);
    Task<ConfirmScrapDraftResult> ConfirmScrapDraftAsync(int id, ConfirmScrapDraftInput input);
    Task<ScrapReturnResult> ReturnScrapAsync(int id, ScrapReturnInput input);
    Task<ScrapReportDto> GetScrapReportAsync(DateTime? from, DateTime? to, int? warehouseId);
    Task DeleteOrderAsync(int id, string? user = null, bool allowUntrackedRollback = false);
    Task<decimal> SuggestPriceAsync(int productId, TransactionType type);

    /// <summary>آخرین سند خریدی که شامل این کالاست (برای نمایش در فرم فروش).</summary>
    Task<Order?> GetLastPurchaseAsync(int productId);

    /// <summary>
    /// تاریخچهٔ کامل قیمت خرید کالا از نخستین خرید تا امروز؛ برای بررسی سطر فاکتور
    /// فروش. ردیف‌ها قدیمی‌به‌جدید و همراه با تغییر هر خرید نسبت به خرید پیشین‌اند.
    /// </summary>
    Task<ProductPurchasePriceHistoryDto> GetPurchasePriceHistoryAsync(int productId, int take = 200);

    /// <summary>
    /// فهرست ردیف‌های خرید حاوی کالا/عبارت جستجو به ترتیب جدیدترین فاکتور، همراه با ماندهٔ
    /// «قابل برگشت» هر ردیف. صرفاً فهرست نامزد است؛ ثبت برگشت از مسیر عادی دیالوگ انجام می‌شود.
    /// </summary>
    Task<PagedResult<PurchaseReturnProductDto>> SearchPurchaseReturnProductsAsync(string? search, int page, int pageSize, bool isSale = false, int? partyId = null);
    Task<PagedResult<PurchaseReturnLineCandidateDto>> SearchPurchaseReturnLinesAsync(PurchaseReturnLineQuery query);

    // ---------------- گزارش‌ها ----------------
    Task<List<KardexRow>> GetKardexAsync(int productId, int? warehouseId, DateTime? from, DateTime? to, Paging.Request? pagination = null);
    Task<List<ReorderItem>> GetReorderAsync(int? warehouseId, Paging.Request? pagination = null);

    // ---------------- داشبورد ----------------
    Task<DashboardSummary> GetDashboardAsync();
    Task<List<RecentActivity>> GetRecentAsync(int count);
}
