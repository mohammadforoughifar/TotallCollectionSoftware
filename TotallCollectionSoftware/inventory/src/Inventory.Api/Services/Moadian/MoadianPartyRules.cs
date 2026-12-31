using Inventory.Api.Data;
using Inventory.Shared;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Moadian;

/// <summary>
/// قاعدهٔ «مشخصات مؤدیانی طرف حساب» (فاز ۸).
/// <para>
/// چون خریدار از خودِ سامانهٔ فروشگاهی می‌آید، رکورد مشتری باید همان چیزهایی را داشته باشد که
/// سامانهٔ مؤدیان در صورتحساب نوع اول می‌خواهد: <b>نوع شخص</b>، <b>کد ملی/شناسهٔ ملی</b> با طول درست،
/// و برای حقوقی/مشارکت مدنی <b>شمارهٔ اقتصادی</b>. اگر نداشته باشد، سند در صف «نیازمند اصلاح» می‌ماند.
/// </para>
/// <para>
/// این کنترل فقط وقتی سخت‌گیر می‌شود که شرکت واقعاً به مؤدیان وصل باشد (خدمات‌دهنده + اتصال کامل)
/// و سوئیچ «الزام مشخصات مؤدیانی طرف حساب» روشن باشد؛ همچنین اگر طرف حساب به مشتری مؤدیان
/// نگاشت شده باشد یا نوع صورتحساب فروش خرد روی «نوع دوم» باشد، الزامی اعمال نمی‌شود.
/// </para>
/// </summary>
public static class MoadianPartyRules
{
    /// <summary>پیام خطای فارسی، یا <c>null</c> اگر طرف حساب مجاز باشد.</summary>
    public static async Task<string?> ValidateAsync(AppDbContext db, Inventory.Shared.Dtos.Party? dto)
    {
        // فقط مشتری (خریدار) به مؤدیان می‌رود؛ تأمین‌کننده در صورتحساب فروش نقشی ندارد.
        if (dto is null || dto.Type != PartyType.Customer) return null;

        var settings = await MoadianShopSettingsStore.GetAsync(db, db.ActiveCompanyId, createIfMissing: false);
        if (!settings.EnforcePartyMoadianFields) return null;
        if (!settings.Enabled) return null;

        // نوع دوم (بدون افشای خریدار) شناسهٔ خریدار نمی‌خواهد.
        if (settings.RetailInvoicePattern == 2) return null;

        // بدون اتصال واقعی به مؤدیان، الزام فیلدهای مالیاتی معنا ندارد.
        var cpInfo = await db.CPInfos.AsNoTracking()
            .Where(c => !c.IsDelete && (db.ActiveCompanyId == null || c.CompanyId == db.ActiveCompanyId))
            .OrderBy(c => c.Id).FirstOrDefaultAsync();
        if (cpInfo is null) return null;

        var hasConnection = await db.ConnectInfos.AsNoTracking().AnyAsync(c =>
            !c.IsDelete && c.CpInfo == cpInfo.Id &&
            c.TaxMemoryID != null && c.PrivateKeyPath != null);
        if (!hasConnection) return null;

        // اگر این طرف حساب به مشتری اطلاعات پایهٔ مؤدیان نگاشت شده و شناسه‌اش آنجا کامل است،
        // نباید کاربر را مجبور به تکرار داده کنیم.
        if (dto.Id > 0)
        {
            var map = await db.MoadianPartyMaps.AsNoTracking().FirstOrDefaultAsync(m => m.PartyId == dto.Id);
            if (map is not null)
            {
                var customer = map.CustomerId is int customerId
                    ? await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDelete)
                    : null;
                var mappedType = FirstNonEmpty(map.PersonType, customer?.Type);
                var mappedNational = FirstNonEmpty(map.NationalId, customer?.NationalID);
                var mappedEconomic = FirstNonEmpty(map.EconomicCode, customer?.EconomicNumber);
                if (MoadianInvoiceRules.ValidateBuyerIdentity(mappedType, mappedNational, mappedEconomic, 1) is null)
                    return null;
            }
        }

        // ---------- ۱) نوع شخص ----------
        var personType = (dto.PersonType ?? "").Trim();
        if (personType.Length == 0)
            return "این شرکت به سامانهٔ مؤدیان وصل است؛ برای مشتری «نوع شخص» را مشخص کنید (حقیقی / حقوقی / مشارکت مدنی / اتباع غیرایرانی) — سامانهٔ مؤدیان صورتحساب نوع اول را بدون آن نمی‌پذیرد.";
        if (!MoadianPersonType.All.Contains(personType))
            return $"«{personType}» نوع شخص معتبر نیست؛ یکی از این مقادیر را انتخاب کنید: {string.Join(" / ", MoadianPersonType.All)}.";

        // ---------- ۲) کد ملی / شناسهٔ ملی ----------
        var nationalId = (dto.TaxId ?? "").Trim();
        var expected = MoadianPersonType.IdLength(personType);
        var label = MoadianPersonType.IdLabel(personType);
        if (nationalId.Length == 0)
            return $"برای «{personType}»، درج «{label}» الزامی است (دقیقاً {expected} رقم).";
        if (!nationalId.All(char.IsAsciiDigit) || nationalId.Length != expected)
            return $"«{label}» برای «{personType}» باید دقیقاً {expected} رقم عددی باشد (مقدار فعلی: «{nationalId}»).";

        // ---------- ۳) شمارهٔ اقتصادی ----------
        var economicCode = (dto.EconomicCode ?? "").Trim();
        if (MoadianPersonType.NeedsEconomicNumber(personType) && economicCode.Length == 0)
            return $"برای خریدار «{personType}» درج «شمارهٔ اقتصادی» الزامی است (الزام سامانهٔ مؤدیان).";
        if (economicCode.Length > 0 && !economicCode.All(char.IsAsciiDigit))
            return "«شمارهٔ اقتصادی» باید فقط رقم باشد.";

        return null;
    }

    private static string? FirstNonEmpty(params string?[] values)
        => values.Select(v => v?.Trim()).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
}
