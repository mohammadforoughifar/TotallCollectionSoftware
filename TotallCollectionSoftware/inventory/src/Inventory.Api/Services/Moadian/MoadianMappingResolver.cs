using Inventory.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services.Moadian;

/// <summary>نتیجهٔ حل نگاشت یک کالای فروشگاهی به قلم مؤدیان.</summary>
public sealed class MoadianGoodsResolution
{
    public int ProductId { get; init; }
    public int? GoodsOrServiceId { get; init; }
    public string? Irc { get; init; }
    public string? UnitCode { get; init; }
    public string? Name { get; init; }
    public bool IsService { get; init; }
    /// <summary>map | goods | product | generic | none</summary>
    public string IrcSource { get; init; } = "none";
    /// <summary>map | product | goods | none</summary>
    public string UnitSource { get; init; } = "none";
    public bool FromGenericServiceCode => IrcSource == "generic";
}

/// <summary>نتیجهٔ حل نگاشت یک طرف حساب فروشگاهی به مشتری مؤدیان.</summary>
public sealed class MoadianPartyResolution
{
    public int? CustomerId { get; init; }
    public string? Name { get; init; }
    public string? NationalId { get; init; }
    public string? EconomicCode { get; init; }
    public string? PersonType { get; init; }
    public string? PostalCode { get; init; }
    /// <summary>map | customer | party | none</summary>
    public string IdentitySource { get; init; } = "none";
}

/// <summary>
/// حل نگاشت کالا/طرف حساب — تنها یک نسخه از قاعدهٔ «این کالا در مؤدیان چه شناسه‌ای دارد؟»
/// تا فهرست نگاشت، پیش‌نمایش و صف همه یک جواب بدهند.
/// </summary>
public static class MoadianMappingResolver
{
    /// <summary>
    /// نگاشت گروهی کالاها. اولویت: نگاشت دستی (map) ← قلم مؤدیانِ هم‌شناسه‌کالا ← خود کالا ← شناسهٔ عمومی خدمات.
    /// </summary>
    public static async Task<Dictionary<int, MoadianGoodsResolution>> ResolveGoodsAsync(
        AppDbContext db, int cpInfoId, IReadOnlyCollection<int> productIds, string? genericServiceCode)
    {
        var result = new Dictionary<int, MoadianGoodsResolution>();
        if (productIds.Count == 0) return result;

        var products = await db.Products.Where(p => productIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.IsService, p.TaxCode, p.TaxUnitCode, p.Unit })
            .ToListAsync();
        var maps = await db.MoadianGoodsMaps.Where(m => productIds.Contains(m.ProductId)).ToListAsync();
        var mapByProduct = maps.GroupBy(m => m.ProductId).ToDictionary(g => g.Key, g => g.First());
        var goods = await db.GoodsOrServices.Where(g => !g.IsDelete && g.CpInfo == cpInfoId).ToListAsync();
        var goodsById = goods.GroupBy(g => g.Id).ToDictionary(g => g.Key, g => g.First());
        var goodsByIrc = goods
            .Where(g => !string.IsNullOrWhiteSpace(g.UniqueIdentifier))
            .GroupBy(g => g.UniqueIdentifier!.Trim())
            .ToDictionary(g => g.Key, g => g.First());
        var unitCode = await LoadUnitCodesAsync(db, cpInfoId);

        foreach (var product in products)
        {
            mapByProduct.TryGetValue(product.Id, out var map);

            GoodsOrService? taxGoods = null;
            if (map?.GoodsOrServiceId is int gid) goodsById.TryGetValue(gid, out taxGoods);
            if (taxGoods is null && !string.IsNullOrWhiteSpace(product.TaxCode))
                goodsByIrc.TryGetValue(product.TaxCode!.Trim(), out taxGoods);
            if (taxGoods is null && !string.IsNullOrWhiteSpace(product.Name))
                taxGoods = goods.FirstOrDefault(g => string.Equals(g.Name?.Trim(), product.Name.Trim(), StringComparison.OrdinalIgnoreCase));

            var (irc, ircSource) = ResolveIrc(map, taxGoods, product.TaxCode, product.IsService, genericServiceCode);
            var (unit, unitSource) = ResolveUnit(map, taxGoods, product.TaxUnitCode, product.Unit, unitCode);

            result[product.Id] = new MoadianGoodsResolution
            {
                ProductId = product.Id,
                GoodsOrServiceId = taxGoods?.Id ?? map?.GoodsOrServiceId,
                Irc = irc,
                UnitCode = unit,
                Name = FirstNonNull(map?.TaxName, taxGoods?.Name, product.Name),
                IsService = product.IsService,
                IrcSource = ircSource,
                UnitSource = unitSource
            };
        }
        return result;
    }

    private static (string? Irc, string Source) ResolveIrc(
        MoadianGoodsMap? map, GoodsOrService? goods, string? productTaxCode, bool isService, string? genericServiceCode)
    {
        if (!string.IsNullOrWhiteSpace(map?.IrcCode)) return (map!.IrcCode!.Trim(), "map");
        if (!string.IsNullOrWhiteSpace(goods?.UniqueIdentifier)) return (goods!.UniqueIdentifier!.Trim(), "goods");
        if (!string.IsNullOrWhiteSpace(productTaxCode)) return (productTaxCode!.Trim(), "product");
        if (isService && !string.IsNullOrWhiteSpace(genericServiceCode)) return (genericServiceCode!.Trim(), "generic");
        return (null, "none");
    }

    private static (string? Code, string Source) ResolveUnit(
        MoadianGoodsMap? map, GoodsOrService? goods, string? productUnitCode, string? productUnit,
        Dictionary<string, string> unitCodeByName)
    {
        if (!string.IsNullOrWhiteSpace(map?.UnitCode)) return (map!.UnitCode!.Trim(), "map");
        if (!string.IsNullOrWhiteSpace(productUnitCode)) return (productUnitCode!.Trim(), "product");
        if (!string.IsNullOrWhiteSpace(goods?.UnitOfMeasurement) &&
            unitCodeByName.TryGetValue(goods!.UnitOfMeasurement!.Trim(), out var byGoods))
            return (byGoods, "goods");
        if (!string.IsNullOrWhiteSpace(productUnit) &&
            unitCodeByName.TryGetValue(productUnit!.Trim(), out var byName))
            return (byName, "product");
        return (null, "none");
    }

    /// <summary>کد واحد سنجش به تفکیک نام واحد در مؤدیان این خدمات‌دهنده.</summary>
    public static async Task<Dictionary<string, string>> LoadUnitCodesAsync(AppDbContext db, int cpInfoId)
        => (await db.UnitOfMeasurements
                .Where(u => !u.IsDelete && (u.CpInfo == cpInfoId || u.CpInfo == null))
                .ToListAsync())
            .Where(u => !string.IsNullOrWhiteSpace(u.Name) && !string.IsNullOrWhiteSpace(u.Code))
            .GroupBy(u => u.Name!.Trim())
            .ToDictionary(g => g.Key, g => g.First().Code!, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// نگاشت طرف حساب. اولویت: نگاشت دستی ← مشتری مؤدیانِ هم‌شناسه ← خود طرف حساب.
    /// </summary>
    public static async Task<MoadianPartyResolution> ResolvePartyAsync(
        AppDbContext db, int cpInfoId, Party? party, MoadianPartyMap? map = null)
    {
        if (party is null)
            return new MoadianPartyResolution { IdentitySource = "none" };

        map ??= await db.MoadianPartyMaps.FirstOrDefaultAsync(m => m.PartyId == party.Id);

        Customer? customer = null;
        if (map?.CustomerId is int customerId)
            customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDelete);
        if (customer is null && !string.IsNullOrWhiteSpace(party.TaxId))
            customer = await db.Customers.FirstOrDefaultAsync(c =>
                !c.IsDelete && c.CpInfoId == cpInfoId && c.NationalID == party.TaxId!.Trim());

        // فاز ۸: خودِ رکورد طرف حساب هم می‌تواند منبعِ مشخصات مؤدیانی باشد
        // (نوع شخص و شمارهٔ اقتصادی در فرم مشتری ثبت می‌شوند؛ شناسهٔ ملی همان ستون TaxId است).
        var nationalId = FirstNonNull(map?.NationalId, customer?.NationalID, party.TaxId);
        var source = !string.IsNullOrWhiteSpace(map?.NationalId) ? "map"
            : !string.IsNullOrWhiteSpace(customer?.NationalID) ? "customer"
            : !string.IsNullOrWhiteSpace(party.TaxId) ? "party"
            : "none";

        return new MoadianPartyResolution
        {
            CustomerId = customer?.Id,
            Name = FirstNonNull(customer?.Name, party.Name),
            NationalId = nationalId,
            EconomicCode = FirstNonNull(map?.EconomicCode, customer?.EconomicNumber, party.EconomicCode),
            PersonType = FirstNonNull(map?.PersonType, customer?.Type, party.PersonType),
            PostalCode = FirstNonNull(map?.PostalCode, customer?.PostalCode, party.PostalCode),
            IdentitySource = source
        };
    }

    private static string? FirstNonNull(params string?[] values)
        => values.Select(v => v?.Trim()).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
}
