using Inventory.Api.Data;
using Inventory.Shared;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Moadian;

/// <summary>خواندن/ساختن تنظیمات پل «فروشگاهی ← مؤدیان» برای شرکت فعال.</summary>
public static class MoadianShopSettingsStore
{
    public const string ModePerInvoice = "PerInvoice";
    public const string ModeAggregate = "Aggregate";

    /// <summary>تنظیمات شرکت را می‌خواند و اگر نبود، ردیف پیش‌فرضِ «خاموش» می‌سازد.</summary>
    public static async Task<MoadianSettings> GetAsync(AppDbContext db, int? companyId, bool createIfMissing = true)
    {
        var row = await db.MoadianSettings.FirstOrDefaultAsync(s => s.CompanyId == companyId);
        if (row is not null || !createIfMissing) return row ?? new MoadianSettings { CompanyId = companyId };

        row = new MoadianSettings
        {
            CompanyId = companyId,
            // تصمیم کارفرما: پیش‌فرض هر شرکت «روشن» است تا از روز نصب صف شود.
            Enabled = true,
            // تصمیم کارفرما: «از امروز به بعد» — تاریخ برش روز اول استفاده است، نه گذشته.
            CutoverDate = DateTime.Today,
            DefaultMode = ModePerInvoice,
            InvoicePattern = 1,
            BatchCloseHour = 23,
            UpdatedAt = DateTime.Now
        };
        db.MoadianSettings.Add(row);
        return row;
    }
}

/// <summary>
/// صف ارسال (Outbox) فاکتورهای فروشگاهی به مؤدیان — فاز ۱.
/// <para>
/// تنها کارِ این کلاس «ثبت قصد ارسال» است، داخل همان تراکنشِ ثبت فاکتور؛ هیچ ارسال شبکه‌ای
/// انجام نمی‌شود. فاز ۳ رکوردهای <see cref="MoadianOutbox.Status"/> = Pending را برمی‌دارد.
/// </para>
/// </summary>
public static class MoadianShopOutbox
{
    // وضعیت‌ها (رشته‌ای نگه‌داری می‌شوند تا افزودن وضعیت تازه مهاجرت نخواهد)
    public const string StatusPending            = "Pending";
    public const string StatusAwaitingAggregate  = "AwaitingAggregate";
    public const string StatusSending            = "Sending";
    public const string StatusSent               = "Sent";
    public const string StatusNeedsFix           = "NeedsFix";
    public const string StatusFailed             = "Failed";
    public const string StatusCancelled          = "Cancelled";
    public const string StatusDisabled           = "Disabled";
    public const string StatusSkippedBeforeCutover = "SkippedBeforeCutover";

    public const string SourceSale       = "ShopSale";
    public const string SourceSaleReturn = "ShopSaleReturn";

    public const string OpIssue       = "Issue";
    public const string OpCorrective  = "Corrective";
    public const string OpCancel      = "Cancel";

    /// <summary>
    /// سند فروش/برگشت فروش را در صف می‌گذارد. هرگز throw نمی‌کند و در هیچ حالتی
    /// ثبت فاکتور را نمی‌شکند؛ خطا فقط لاگ می‌شود. (SaveChanges با متد صدازننده انجام می‌شود.)
    /// </summary>
    public static async Task EnqueueForSaleAsync(AppDbContext db, Transaction txn, string? user = null)
    {
        try
        {
            if (txn is null) return;
            if (txn.Type != TransactionType.Sale && txn.Type != TransactionType.SaleReturn) return;
            // اسناد افتتاحیه فروش واقعی نیستند و به مؤدیان نمی‌روند.
            if (!string.IsNullOrWhiteSpace(txn.Description) &&
                txn.Description.TrimStart().StartsWith("[OPENING:", StringComparison.Ordinal)) return;

            var companyId = txn.CompanyId ?? db.ActiveCompanyId;
            var settings  = await MoadianShopSettingsStore.GetAsync(db, companyId);
            var sourceType = txn.Type == TransactionType.SaleReturn ? SourceSaleReturn : SourceSale;
            var operation  = txn.Type == TransactionType.SaleReturn ? OpCorrective : OpIssue;

            // همان سند قبلاً صف شده است؟ (ویرایش فاکتور نباید رکورد تکراری بسازد)
            var existing = await db.MoadianOutbox
                .FirstOrDefaultAsync(o => o.SourceType == sourceType && o.SourceId == txn.Id && o.Operation == operation);
            if (existing is not null)
            {
                // فقط وضعیت آینه روی سند را تازه می‌کنیم؛ رکورد صف و تاریخچه‌اش دست‌نخورده می‌ماند.
                if (txn.MoadianStatus != existing.Status)
                {
                    txn.MoadianStatus = existing.Status;
                    await db.SaveChangesAsync();
                }
                return;
            }

            var status = StatusPending;
            string? note = null;

            if (!settings.Enabled)
            {
                status = StatusDisabled;
                note = "ارسال خودکار این شرکت خاموش است.";
            }
            else if (settings.CutoverDate.HasValue && txn.Date.Date < settings.CutoverDate.Value.Date)
            {
                // تصمیم کارفرما: گذشته بازفرست نمی‌شود — نه خطا، نه صف.
                status = StatusSkippedBeforeCutover;
                note = $"سند پیش از تاریخ برش ({settings.CutoverDate:yyyy-MM-dd}) است.";
            }

            // خدمات/کالا بدون کد: خدمات با «شناسهٔ عمومی خدمات» مجازند؛ کالای انباردار بدون کد مانع است.
            var usedGeneric = false;
            if (status == StatusPending)
            {
                var productIds = txn.Lines.Select(l => l.ProductId).Distinct().ToList();
                var products = await db.Products.Where(p => productIds.Contains(p.Id))
                    .Select(p => new { p.Id, p.IsService, p.TaxCode }).ToListAsync();
                var byId = products.ToDictionary(p => p.Id);

                var blocked = txn.Lines
                    .Where(l => byId.TryGetValue(l.ProductId, out var p) && string.IsNullOrWhiteSpace(p.TaxCode) && !p.IsService)
                    .Select(l => l.ProductId).Distinct().ToList();

                if (blocked.Count > 0)
                {
                    status = StatusNeedsFix;
                    note = "کالای بدون شناسهٔ کالا/خدمت در سند وجود دارد.";
                }
                else
                {
                    var serviceWithoutCode = txn.Lines
                        .Any(l => byId.TryGetValue(l.ProductId, out var p) && p.IsService && string.IsNullOrWhiteSpace(p.TaxCode));
                    if (serviceWithoutCode)
                    {
                        if (string.IsNullOrWhiteSpace(settings.GenericServiceCode))
                        {
                            status = StatusNeedsFix;
                            note = "خدمت بدون کد و «شناسهٔ عمومی خدمات» در تنظیمات خالی است.";
                        }
                        else usedGeneric = true;
                    }
                }
            }

            if (status == StatusPending && string.Equals(settings.DefaultMode, MoadianShopSettingsStore.ModeAggregate, StringComparison.OrdinalIgnoreCase))
                status = StatusAwaitingAggregate;

            var cpInfoId = await db.CPInfos.Where(c => !c.IsDelete && c.CompanyId == companyId)
                .OrderBy(c => c.Id).Select(c => (int?)c.Id).FirstOrDefaultAsync();

            db.MoadianOutbox.Add(new MoadianOutbox
            {
                CompanyId = companyId,
                CpInfoId = cpInfoId,
                SourceType = sourceType,
                SourceId = txn.Id,
                Operation = operation,
                SubmissionMode = settings.DefaultMode,
                Status = status,
                Attempts = 0,
                LastError = note,
                UsedGenericServiceCode = usedGeneric,
                CreatedAt = DateTime.Now
            });
            txn.MoadianStatus = status;
            // رکورد صف باید در همان تراکنشِ ثبت فاکتور بنشیند؛ صدازننده بعد از این متد
            // دیگر SaveChanges ندارد، پس خودمان ذخیره می‌کنیم.
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            // صف نباید هرگز مانع ثبت فروش شود.
            Console.WriteLine($"[Moadian] enqueue failed for txn {txn?.Id}: {ex.Message}");
        }
    }
}
