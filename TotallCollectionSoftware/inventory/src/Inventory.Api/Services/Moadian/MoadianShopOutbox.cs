using Inventory.Api.Data;
using Inventory.Shared;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Moadian;

/// <summary>خواندن/ساختن تنظیمات پل «فروشگاهی ← مؤدیان» برای شرکت فعال.</summary>
public static class MoadianShopSettingsStore
{
    public const string ModePerInvoice = "PerInvoice";
    public const string ModeAggregate = "Aggregate";

    /// <summary>حالت ارسال: خودکار پس از ثبت فاکتور.</summary>
    public const string SendAuto = "Auto";

    /// <summary>حالت ارسال: فقط با دکمهٔ کاربر (هیچ چیز خودکار نمی‌رود).</summary>
    public const string SendManual = "Manual";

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
            // فروش خرد: پیش‌فرض «نوع اول» تا رفتار فعلی هیچ شرکتی عوض نشود.
            RetailInvoicePattern = 1,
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
                // ویرایش فاکتور: مبالغ عوض شده‌اند، پس payload و ایرادها باید از نو ساخته شوند.
                // وضعیت‌های پایانی (ارسال‌شده/ابطالی) دست‌نخورده می‌مانند.
                if (existing.Status is StatusPending or StatusAwaitingAggregate or StatusNeedsFix or StatusFailed)
                    await MoadianQueueValidation.RefreshAsync(db, existing);
                else if (txn.MoadianStatus != existing.Status)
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

            var cpInfoId = await db.CPInfos.Where(c => !c.IsDelete && c.CompanyId == companyId)
                .OrderBy(c => c.Id).Select(c => (int?)c.Id).FirstOrDefaultAsync();

            var row = new MoadianOutbox
            {
                CompanyId = companyId,
                CpInfoId = cpInfoId,
                SourceType = sourceType,
                SourceId = txn.Id,
                Operation = operation,
                SubmissionMode = settings.DefaultMode,
                Status = status,
                Attempts = 0,
                // فاز ۶: در حالت «با دکمه»، سند تا فشردن دکمهٔ ارسال دست‌نخورده می‌ماند.
                ManualSend = settings.SendMode == MoadianShopSettingsStore.SendManual,
                LastError = note,
                CreatedAt = DateTime.Now
            };
            db.MoadianOutbox.Add(row);

            if (status is StatusPending or StatusAwaitingAggregate)
            {
                // فاز ۲: payload فقط ساخته و اعتبارسنجی می‌شود؛ ارسال در فاز ۳.
                // وضعیت واقعی (Pending/AwaitingAggregate/NeedsFix) از دل اعتبارسنجی درمی‌آید.
                await db.SaveChangesAsync();          // رکورد صف اول ثبت شود تا کلید یکتا حفظ شود
                await MoadianQueueValidation.RefreshAsync(db, row);

                // فاز ۴: اگر حالت تجمیعی است، سند به بستهٔ باز همان روز وصل می‌شود.
                if (row.Status == StatusAwaitingAggregate)
                    await MoadianAggregateService.AssignAwaitingRowsAsync(db, settings, companyId);
            }
            else
            {
                txn.MoadianStatus = status;
                await db.SaveChangesAsync();
            }
        }
        catch (Exception ex)
        {
            // صف نباید هرگز مانع ثبت فروش شود.
            Console.WriteLine($"[Moadian] enqueue failed for txn {txn?.Id}: {ex.Message}");
        }
    }
}
