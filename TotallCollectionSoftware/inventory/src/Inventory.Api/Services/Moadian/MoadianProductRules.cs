using Inventory.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Moadian;

/// <summary>
/// قاعدهٔ «اطلاعات پایهٔ کالا برای مؤدیان» (فاز ۶).
/// <para>
/// اگر شرکت اتصال مؤدیانِ فروشگاهی دارد (خدمات‌دهنده + اتصال کامل + سوئیچ روشن)، کالا بدون
/// <b>شناسهٔ کالا/خدمت (IRC)</b> و <b>کد واحد سنجش (mu)</b> ذخیره نمی‌شود؛ چون چنین کالایی در
/// صورتحساب با ایراد <c>IrcMissing</c>/<c>UnitMissing</c> رد می‌شود و سند تا ابد در صف می‌ماند.
/// </para>
/// <para>
/// همان منابعی معتبر شمرده می‌شوند که <see cref="MoadianMappingResolver"/> استفاده می‌کند
/// (نگاشت کالا ← اطلاعات پایهٔ مؤدیان ← خود کالا ← شناسهٔ عمومی خدمات) تا هرگز کالای سالم
/// بی‌دلیل رد نشود.
/// </para>
/// </summary>
public static class MoadianProductRules
{
    /// <summary>پیام خطا، یا <c>null</c> اگر کالا مجاز باشد.</summary>
    public static async Task<string?> ValidateAsync(AppDbContext db, Product product, int? companyId)
    {
        if (product is null) return null;

        var settings = await MoadianShopSettingsStore.GetAsync(db, companyId, createIfMissing: false);
        if (!settings.EnforceProductMoadianFields) return null;
        if (!settings.Enabled) return null;

        // بدون اتصال واقعی به مؤدیان، الزام فیلدهای مالیاتی معنا ندارد.
        var cpInfo = await db.CPInfos.AsNoTracking()
            .Where(c => !c.IsDelete && (companyId == null || c.CompanyId == companyId))
            .OrderBy(c => c.Id)
            .FirstOrDefaultAsync();
        if (cpInfo is null) return null;

        var hasConnection = await db.ConnectInfos.AsNoTracking().AnyAsync(c =>
            !c.IsDelete && c.CpInfo == cpInfo.Id &&
            c.TaxMemoryID != null && c.PrivateKeyPath != null);
        if (!hasConnection) return null;

        // ---------- ۱) شناسهٔ کالا/خدمت ----------
        MoadianGoodsMap? map = null;
        if (product.Id > 0)
            map = await db.MoadianGoodsMaps.AsNoTracking().FirstOrDefaultAsync(m => m.ProductId == product.Id);

        var irc = FirstNonEmpty(map?.IrcCode, product.TaxCode,
            product.IsService ? settings.GenericServiceCode : null);

        if (string.IsNullOrWhiteSpace(irc))
        {
            return product.IsService
                ? "این شرکت به سامانهٔ مؤدیان وصل است؛ برای خدمت باید «شناسهٔ کالا/خدمت» ثبت شود یا «شناسهٔ عمومی خدمات» در تنظیمات مؤدیان فروشگاهی تعیین گردد."
                : "این شرکت به سامانهٔ مؤدیان وصل است؛ ثبت کالا بدون «شناسهٔ کالا/خدمت» (شناسهٔ ۱۳ رقمی سازمان امور مالیاتی) مجاز نیست. آن را در فیلد «شناسهٔ کالا/خدمت مؤدیان» یا در نقشهٔ نگاشت کالا وارد کنید.";
        }

        var ircTrimmed = irc!.Trim();
        if (!ircTrimmed.All(char.IsDigit))
            return "«شناسهٔ کالا/خدمت» باید فقط رقم باشد (شناسهٔ ۱۳ رقمی سازمان امور مالیاتی).";

        // ---------- ۲) واحد سنجش ----------
        var unitCodes = await MoadianMappingResolver.LoadUnitCodesAsync(db, cpInfo.Id);
        string? unitByName = null;
        if (!string.IsNullOrWhiteSpace(product.Unit))
            unitCodes.TryGetValue(product.Unit.Trim(), out unitByName);
        var unitCode = FirstNonEmpty(map?.UnitCode, product.TaxUnitCode, unitByName);

        if (string.IsNullOrWhiteSpace(unitCode))
            return $"کد واحد سنجش مؤدیان برای واحد «{product.Unit}» پیدا نشد. یا «کد واحد سنجش» را در اطلاعات کالا وارد کنید، یا واحد کالا را به یکی از واحدهای تعریف‌شده در اطلاعات پایهٔ مؤدیان تغییر دهید.";

        return null;
    }

    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
}
