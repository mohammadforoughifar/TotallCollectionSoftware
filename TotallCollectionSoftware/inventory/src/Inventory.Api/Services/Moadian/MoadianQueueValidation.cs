using System.Text.Json;
using Inventory.Api.Data;
using Inventory.Shared.Dtos.Moadian;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Moadian;

/// <summary>
/// اعتبارسنجی و به‌روزرسانی رکوردهای صف با استفاده از <see cref="MoadianPayloadBuilder"/>.
/// <para>
/// این‌جا تنها جایی است که نتیجهٔ ساخت payload در صف <b>ذخیره</b> می‌شود: شمار ایرادها،
/// مبلغ، نام خریدار، JSON آمادهٔ ارسال و وضعیت (Pending / AwaitingAggregate / NeedsFix).
/// </para>
/// </summary>
public static class MoadianQueueValidation
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    /// <summary>وضعیت‌هایی که با اعتبارسنجی مجدد بازمحاسبه می‌شوند (وضعیت‌های پایانی دست‌نخورده می‌مانند).</summary>
    private static bool IsRecomputable(string status) => status is
        MoadianShopOutbox.StatusPending or MoadianShopOutbox.StatusAwaitingAggregate or
        MoadianShopOutbox.StatusNeedsFix or MoadianShopOutbox.StatusFailed;

    /// <summary>
    /// payload و وضعیت یک رکورد صف را از نو می‌سازد و ذخیره می‌کند.
    /// اگر سند مبدأ حذف شده باشد، رکورد «نیازمند اصلاح» می‌شود (نه حذف) تا سابقه بماند.
    /// </summary>
    public static async Task<MoadianDraftInvoice?> RefreshAsync(AppDbContext db, MoadianOutbox row)
    {
        var txn = await db.Transactions.Include(t => t.Lines)
            .FirstOrDefaultAsync(t => t.Id == row.SourceId);

        if (txn is null)
        {
            row.IssueCount = 1;
            row.LastError = "سند مبدأ این صف یافت نشد (حذف شده است).";
            if (IsRecomputable(row.Status)) row.Status = MoadianShopOutbox.StatusNeedsFix;
            row.RefreshedAt = DateTime.Now;
            await db.SaveChangesAsync();
            return null;
        }

        var settings = await MoadianShopSettingsStore.GetAsync(db, row.CompanyId ?? txn.CompanyId ?? db.ActiveCompanyId);
        var draft = await MoadianPayloadBuilder.BuildAsync(db, txn, settings, row.SubmissionMode);

        Apply(row, txn, draft);
        await db.SaveChangesAsync();
        return draft;
    }

    /// <summary>نتیجهٔ ساخت payload را روی رکورد صف و سند مبدأ می‌نشاند (بدون ذخیره).</summary>
    public static void Apply(MoadianOutbox row, Transaction txn, MoadianDraftInvoice draft)
    {
        var errors = draft.Issues.Where(i => i.IsError).ToList();

        row.IssueCount = errors.Count;
        row.InvoiceAmount = draft.TotalPayable;
        row.BuyerName = draft.BuyerName;
        row.PayloadJson = JsonSerializer.Serialize(draft, JsonOpts);
        row.RefreshedAt = DateTime.Now;
        row.UsedGenericServiceCode = draft.UsedGenericServiceCode;
        row.LastError = errors.Count == 0
            ? (draft.Issues.Count == 0 ? null : $"{draft.Issues.Count} هشدار (ارسال مجاز است)")
            : Truncate(string.Join(" • ", errors.Select(e => e.Message)), 1000);

        if (!IsRecomputable(row.Status)) return;

        row.Status = errors.Count > 0
            ? MoadianShopOutbox.StatusNeedsFix
            : draft.SubmissionMode == MoadianShopSettingsStore.ModeAggregate
                ? MoadianShopOutbox.StatusAwaitingAggregate
                : MoadianShopOutbox.StatusPending;

        txn.MoadianStatus = row.Status;
        txn.MoadianInvoiceId = null; // هنوز چیزی ساخته نشده (فاز ۳)
    }

    /// <summary>ساخت payload برای پیش‌نمایش بدون ذخیره — برای endpoint پیش‌نمایش.</summary>
    public static async Task<MoadianDraftInvoice?> PreviewAsync(AppDbContext db, MoadianOutbox row, string? mode = null)
    {
        var txn = await db.Transactions.Include(t => t.Lines).FirstOrDefaultAsync(t => t.Id == row.SourceId);
        if (txn is null) return null;
        var settings = await MoadianShopSettingsStore.GetAsync(db, row.CompanyId ?? db.ActiveCompanyId);
        return await MoadianPayloadBuilder.BuildAsync(db, txn, settings, mode ?? row.SubmissionMode);
    }

    private static string Truncate(string value, int max)
        => value.Length <= max ? value : value[..(max - 1)] + "…";
}
