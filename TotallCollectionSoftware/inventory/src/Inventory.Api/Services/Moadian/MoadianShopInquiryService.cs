using Inventory.Api.Data;
using Inventory.Shared.Dtos.Moadian;
using Microsoft.EntityFrameworkCore;
using TaxCollectData.Library.Abstraction;
using TaxCollectData.Library.Business;

namespace Inventory.Api.Services.Moadian;

/// <summary>
/// استعلام وضعیت اسناد ارسال‌شده از سامانهٔ مؤدیان (فاز ۵).
/// <para>
/// فقط می‌خواند: هیچ سندی نمی‌فرستد و هیچ مبلغی را تغییر نمی‌دهد. نتیجهٔ سامانه روی صف
/// (<c>ProviderStatus</c>/<c>ProviderStatusCode</c>) و روی رکورد صورتحساب مؤدیان
/// (<c>StatusSentToSystem</c>) نوشته می‌شود تا فهرست صورتحساب‌های ماژول دستی هم هم‌گام بماند.
/// </para>
/// <para>
/// نگاشت وضعیت‌ها دقیقاً همان نگاشت مسیر دستی است:
/// IN_PROGRESS→۲ | SUCCESS/PENDING→۴ | SYSTEM_CONFIRM/RECEIVE_INVOICE_CONFIRM→۷ | REJECT→۸ | FAILED→۵
/// </para>
/// </summary>
public static class MoadianShopInquiryService
{
    /// <summary>نتیجهٔ استعلام یک سند.</summary>
    public sealed class InquiryResult
    {
        public bool Ok { get; init; }
        public string Message { get; init; } = "";
        public string? ProviderStatus { get; init; }
        public string? ProviderStatusCode { get; init; }
    }

    /// <summary>نگاشت وضعیت خام سامانه به کد وضعیت محلی (هم‌خوان با مسیر دستی مؤدیان).</summary>
    public static string? MapStatus(string? providerStatus) => (providerStatus ?? "").Trim().ToUpperInvariant() switch
    {
        "IN_PROGRESS" => "2",
        "SUCCESS" => "4",
        "PENDING" => "4",
        "RECEIVE_INVOICE_CONFIRM" => "7",
        "SYSTEM_CONFIRM" => "7",
        "REJECT" => "8",
        "FAILED" => "5",
        _ => null
    };

    /// <summary>برچسب فارسی وضعیت سامانه برای نمایش.</summary>
    public static string StatusLabel(string? providerStatus, string? code) => (providerStatus ?? "").Trim().ToUpperInvariant() switch
    {
        "SUCCESS" => "پذیرفته‌شده",
        "PENDING" => "در انتظار واکنش خریدار",
        "IN_PROGRESS" => "در حال بررسی سامانه",
        "RECEIVE_INVOICE_CONFIRM" => "تأیید خریدار",
        "SYSTEM_CONFIRM" => "تأیید سیستمی",
        "REJECT" => "رد شده توسط خریدار",
        "FAILED" => "دارای خطا",
        _ => code switch
        {
            "7" => "تأیید شده",
            "8" => "رد شده",
            "5" => "دارای خطا",
            "4" => "در انتظار واکنش",
            "2" => "در انتظار بررسی",
            _ => "—"
        }
    };

    /// <summary>استعلام وضعیت یک رکورد صف که قبلاً ارسال شده است.</summary>
    public static async Task<InquiryResult> InquireAsync(AppDbContext db, MoadianOutbox row)
    {
        if (string.IsNullOrWhiteSpace(row.ReferenceId))
            return new InquiryResult { Message = "این سند ReferenceId ندارد (ارسال نشده است)." };

        var settings = await MoadianShopSettingsStore.GetAsync(db, row.CompanyId ?? db.ActiveCompanyId);
        if (!settings.InquiryEnabled)
            return new InquiryResult { Message = "استعلام برای این شرکت خاموش است." };

        var cpInfo = await db.CPInfos.FirstOrDefaultAsync(c => !c.IsDelete && c.Id == row.CpInfoId)
                     ?? await db.CPInfos.Where(c => !c.IsDelete && c.CompanyId == row.CompanyId)
                         .OrderBy(c => c.Id).FirstOrDefaultAsync();
        if (cpInfo is null) return new InquiryResult { Message = "خدمات‌دهندهٔ مؤدیان یافت نشد." };

        var connection = await db.ConnectInfos.Where(c => !c.IsDelete && c.CpInfo == cpInfo.Id)
            .OrderByDescending(c => c.Id).FirstOrDefaultAsync();
        if (connection is null || string.IsNullOrWhiteSpace(connection.TaxMemoryID) ||
            string.IsNullOrWhiteSpace(connection.PrivateKeyPath) || string.IsNullOrWhiteSpace(connection.WebServiceAddress))
            return new InquiryResult { Message = "اطلاعات اتصال شرکت کامل نیست." };

        var keyPath = MoadianKeyPath.Resolve(cpInfo.PersianName, cpInfo.Id, connection.PrivateKeyPath!);
        if (!System.IO.File.Exists(keyPath))
            return new InquiryResult { Message = "فایل کلید خصوصی روی سرور یافت نشد." };

        var result = await MoadianShopSender.WithSdkLockAsync(async () =>
        {
            var initError = MoadianShopSender.InitSdk(connection, keyPath);
            if (initError is not null)
                return new InquiryResult { Message = initError };

            try
            {
                var inquiry = TaxApiService.Instance.TaxApis
                    .InquiryByReferenceId(new List<string> { row.ReferenceId! });

                var item = inquiry?.FirstOrDefault();
                if (item is null) return new InquiryResult { Message = "سامانه پاسخی برای این ReferenceId نداد." };

                var providerStatus = item.Status ?? "";
                var code = MapStatus(providerStatus);
                var note = ExtractErrorText(item.Data);
                return new InquiryResult
                {
                    Ok = true,
                    ProviderStatus = providerStatus,
                    ProviderStatusCode = code,
                    Message = string.IsNullOrWhiteSpace(note) ? StatusLabel(providerStatus, code) : $"{StatusLabel(providerStatus, code)} — {note}"
                };
            }
            catch (Exception ex)
            {
                return new InquiryResult { Message = $"خطای استعلام: {ex.Message}" };
            }
        });

        row.InquiryAttempts += 1;
        row.InquiredAt = DateTime.Now;

        if (result.Ok)
        {
            row.ProviderStatus = result.ProviderStatus;
            row.ProviderStatusCode = result.ProviderStatusCode;
            if (result.ProviderStatusCode is "5" or "8")
                row.LastError = result.Message;
            else if (result.ProviderStatusCode is "7" or "4" && row.IssueCount == 0)
                row.LastError = null;

            // رکورد صورتحساب مؤدیان هم هم‌گام می‌شود تا فهرست ماژول دستی همان وضعیت را نشان بدهد.
            if (row.MoadianInvoiceId is int invoiceId && result.ProviderStatusCode is not null)
            {
                var invoice = await db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId);
                // وضعیت‌های پایانی محلی (۹ باطل / ۱۰ اصلاحی / ۱۱ تأیید سیستمی) بازنویسی نمی‌شوند.
                if (invoice is not null && invoice.StatusSentToSystem is not ("9" or "10" or "11"))
                    invoice.StatusSentToSystem = result.ProviderStatusCode;
            }
        }

        await db.SaveChangesAsync();
        return result;
    }

    /// <summary>
    /// استعلام دسته‌ای برای یک شرکت: قدیمی‌ترین استعلام‌ها اول. حداکثر <paramref name="take"/> سند.
    /// </summary>
    public static async Task<(int Checked, int Failed)> InquirePendingAsync(AppDbContext db, int? companyId, int take = 20)
    {
        var rows = await db.MoadianOutbox
            .Where(o => o.Status == MoadianShopOutbox.StatusSent && o.ReferenceId != null &&
                        (companyId == null || o.CompanyId == companyId))
            .OrderBy(o => o.InquiredAt ?? o.SentAt ?? o.CreatedAt)
            .Take(Math.Clamp(take, 1, 100))
            .ToListAsync();

        var failed = 0;
        foreach (var row in rows)
        {
            var result = await InquireAsync(db, row);
            if (!result.Ok) failed++;
        }
        return (rows.Count, failed);
    }

    /// <summary>متن خطای داخل دادهٔ پاسخ (بازتابی و ساده؛ فقط برای نمایش).</summary>
    private static string ExtractErrorText(object? data)
    {
        if (data is null) return "";
        try
        {
            var text = data.ToString() ?? "";
            if (text.Length == 0) return "";
            var errorIndex = text.IndexOf("message", StringComparison.OrdinalIgnoreCase);
            if (errorIndex < 0) return text.Length <= 200 ? text : text[..200];
            return text.Length <= 200 ? text : text[..200] + "…";
        }
        catch { return ""; }
    }
}
