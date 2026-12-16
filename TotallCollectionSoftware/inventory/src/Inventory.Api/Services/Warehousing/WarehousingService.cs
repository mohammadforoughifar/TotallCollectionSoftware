using System.Data;
using Db = Inventory.Api.Data;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services;

/// <summary>
/// پیاده‌سازی ماژول انبارداری.
///
/// موتور قیمت‌گذاری: پس از هر تغییر در اسناد قطعی، دفتر کاردکس هر زوج (کالا، انبار)
/// از ابتدا بازسازی می‌شود؛ بنابراین ویرایش/ابطال اسناد گذشته هم مانده و بهای
/// تمام‌شده را دقیقاً اصلاح می‌کند. روش قیمت‌گذاری به ترتیب از «کالا»، سپس
/// «گروه کالا (و والدهایش)» و در نهایت «تنظیمات کلی» گرفته می‌شود.
/// </summary>
public class WarehousingService : IWarehousingService
{
    private readonly Db.AppDbContext _db;

    public WarehousingService(Db.AppDbContext db) => _db = db;

    // =====================================================================
    //  گروه کالا (درختی)
    // =====================================================================

    public Task<List<InvCategory>> GetCategoriesFlatAsync(bool activeOnly = false, Paging.Request? pagination = null)
        => BuildCategoriesAsync(activeOnly, pagination);

    private async Task<List<InvCategory>> BuildCategoriesAsync(bool activeOnly, Paging.Request? pagination)
    {
        var scope = _db.ProductCategories.AsNoTracking().Where(c => !activeOnly || c.IsActive);
        IOrderedQueryable<Db.ProductCategory> Order(IQueryable<Db.ProductCategory> q) => q
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ThenBy(c => c.Id);
        var all = await Order(scope).ReadTreePageAsync(
            Order(scope.Where(c => c.ParentId == null || c.ParentId == 0)),
            ids => Order(scope.Where(c => c.ParentId != null && ids.Contains(c.ParentId.Value))),
            c => c.Id, pagination);
        var categoryIds = all.Select(c => c.Id).ToList();

        var counts = await _db.Products
            .Where(p => p.CategoryId != null && categoryIds.Contains(p.CategoryId.Value))
            .GroupBy(p => p.CategoryId!.Value)
            .Select(g => new { Id = g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.N);

        var vatStats = await _db.Products.AsNoTracking()
            .Where(p => p.CategoryId != null && categoryIds.Contains(p.CategoryId.Value))
            .GroupBy(p => p.CategoryId!.Value)
            .Select(g => new
            {
                Id = g.Key,
                HasVat = g.Any(p => p.IsVatIncluded),
                Rate = g.Where(p => p.IsVatIncluded).Select(p => p.VatRate).FirstOrDefault()
            })
            .ToDictionaryAsync(x => x.Id);

        var settingsMethod = await GetSettingsMethodAsync();
        var whSettings = await GetWarehousingSettingsAsync();
        var catCodeLen = whSettings.CategoryCodeLength > 0 ? whSettings.CategoryCodeLength : 2;
        var delim = whSettings.CodeDelimiter ?? "";
        var byParent = all.GroupBy(c => c.ParentId ?? 0).ToDictionary(g => g.Key, g => g.OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ThenBy(c => c.Id).ToList());

        var result = new List<InvCategory>();

        void Walk(int parentKey, int depth, string path, string parentHierCode, ValuationMethod inherited, bool inheritedFlag)
        {
            if (!byParent.TryGetValue(parentKey, out var children)) return;
            foreach (var c in children)
            {
                var eff = c.Valuation ?? inherited;
                var isInherited = c.Valuation is null;
                var full = string.IsNullOrEmpty(path) ? c.Name : $"{path} ← {c.Name}";
                var vat = vatStats.TryGetValue(c.Id, out var vs) ? (vs.HasVat, vs.Rate > 0 ? vs.Rate : 10m) : (true, 10m);

                var stepCode = (c.Code ?? "").Trim();
                if (string.IsNullOrEmpty(stepCode))
                {
                    stepCode = c.Id.ToString().PadLeft(catCodeLen, '0');
                }
                else if (stepCode.All(char.IsDigit) && stepCode.Length < catCodeLen)
                {
                    stepCode = stepCode.PadLeft(catCodeLen, '0');
                }

                var hierCode = string.IsNullOrEmpty(parentHierCode)
                    ? stepCode
                    : (string.IsNullOrEmpty(delim) ? $"{parentHierCode}{stepCode}" : $"{parentHierCode}{delim}{stepCode}");

                result.Add(new InvCategory
                {
                    Id = c.Id,
                    Code = c.Code,
                    Name = c.Name,
                    ParentId = c.ParentId,
                    Description = c.Description,
                    IsActive = c.IsActive,
                    SortOrder = c.SortOrder,
                    Valuation = c.Valuation,
                    IsVatIncluded = vat.Item1,
                    VatRate = vat.Item2,
                    EffectiveValuation = eff,
                    ValuationInherited = isInherited,
                    CreatedAt = c.CreatedAt,
                    ProductCount = counts.TryGetValue(c.Id, out var n) ? n : 0,
                    Depth = depth,
                    FullPath = full,
                    HierarchyCode = hierCode
                });

                Walk(c.Id, depth + 1, full, hierCode, eff, isInherited);
            }
        }

        Walk(0, 0, "", "", settingsMethod, true);

        // تعداد کالا با احتساب زیرگروه‌ها
        var map = result.ToDictionary(c => c.Id);
        foreach (var c in result) c.TotalProductCount = c.ProductCount;
        foreach (var c in result)
        {
            var pid = c.ParentId;
            while (pid is > 0 && map.TryGetValue(pid.Value, out var parent))
            {
                parent.TotalProductCount += c.ProductCount;
                pid = parent.ParentId;
            }
        }

        return result;
    }

    public async Task<List<InvCategory>> GetCategoryTreeAsync(bool activeOnly = false, Paging.Request? pagination = null)
    {
        var flat = await BuildCategoriesAsync(activeOnly, pagination);
        var map = flat.ToDictionary(c => c.Id, c => c);
        var roots = new List<InvCategory>();

        foreach (var c in flat)
        {
            if (c.ParentId is > 0 && map.TryGetValue(c.ParentId.Value, out var parent))
                parent.Children.Add(c);
            else
                roots.Add(c);
        }
        return roots;
    }

    public async Task<InvCategory> SaveCategoryAsync(InvCategory dto)
    {
        var name = (dto.Name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("نام گروه کالا الزامی است.");

        if (await _db.ProductCategories.AnyAsync(c => c.Name == name && c.Id != dto.Id))
            throw new InvalidOperationException($"گروه کالایی با نام «{name}» قبلاً ثبت شده است.");

        if (dto.ParentId == dto.Id && dto.Id != 0)
            throw new InvalidOperationException("گروه نمی‌تواند والد خودش باشد.");

        if (dto.Id != 0 && dto.ParentId is > 0 && await IsDescendantAsync(dto.ParentId.Value, dto.Id))
            throw new InvalidOperationException("گروه والد نمی‌تواند یکی از زیرگروه‌های همین گروه باشد.");

        Db.ProductCategory entity;
        if (dto.Id == 0)
        {
            entity = new Db.ProductCategory { CreatedAt = DateTime.Now };
            _db.ProductCategories.Add(entity);
        }
        else
        {
            entity = await _db.ProductCategories.FindAsync(dto.Id)
                     ?? throw new InvalidOperationException("گروه کالا یافت نشد.");
        }

        var oldName = entity.Name;

        entity.Name = name;
        entity.Code = NullIfEmpty(dto.Code);
        entity.ParentId = dto.ParentId is > 0 ? dto.ParentId : null;
        entity.Description = NullIfEmpty(dto.Description);
        entity.IsActive = dto.IsActive;
        entity.SortOrder = dto.SortOrder;
        entity.Valuation = dto.Valuation;
        entity.IsVatIncluded = dto.IsVatIncluded;
        entity.VatRate = dto.VatRate;

        await _db.SaveChangesAsync();

        // همگام‌سازی نام گروه روی کالاها (فیلد متنی قدیمی)
        if (!string.IsNullOrEmpty(oldName) && oldName != name)
        {
            var prods = await _db.Products.Where(p => p.CategoryId == entity.Id).ToListAsync();
            foreach (var p in prods) p.Category = name;
            await _db.SaveChangesAsync();
        }

        var flat = await GetCategoriesFlatAsync();
        return flat.First(c => c.Id == entity.Id);
    }

    public async Task<int> ApplyCategoryVatAsync(int categoryId, bool isVatIncluded, decimal vatRate)
    {
        var cat = await _db.ProductCategories.FindAsync(categoryId);
        if (cat is not null)
        {
            cat.IsVatIncluded = isVatIncluded;
            cat.VatRate = vatRate;
        }

        var subtreeIds = await CategorySubtreeIdsAsync(categoryId);
        var products = await _db.Products
            .Where(p => p.CategoryId.HasValue && subtreeIds.Contains(p.CategoryId.Value))
            .ToListAsync();

        foreach (var p in products)
        {
            p.IsVatIncluded = isVatIncluded;
            p.VatRate = vatRate;
        }

        await _db.SaveChangesAsync();
        return products.Count;
    }

    private async Task<List<int>> CategorySubtreeIdsAsync(int categoryId)
    {
        var all = await _db.ProductCategories.AsNoTracking()
            .Select(c => new { c.Id, c.ParentId }).ToListAsync();
        var result = new HashSet<int> { categoryId };
        bool added;
        do
        {
            added = false;
            foreach (var c in all)
            {
                if (c.ParentId.HasValue && result.Contains(c.ParentId.Value) && !result.Contains(c.Id))
                {
                    result.Add(c.Id);
                    added = true;
                }
            }
        } while (added);
        return result.ToList();
    }

    public async Task DeleteCategoryAsync(int id)
    {
        var entity = await _db.ProductCategories.FindAsync(id)
                     ?? throw new InvalidOperationException("گروه کالا یافت نشد.");

        if (await _db.ProductCategories.AnyAsync(c => c.ParentId == id))
            throw new InvalidOperationException("این گروه زیرگروه دارد؛ ابتدا زیرگروه‌ها را حذف یا جابه‌جا کنید.");

        if (await _db.Products.AnyAsync(p => p.CategoryId == id))
            throw new InvalidOperationException("برای این گروه کالا ثبت شده است؛ امکان حذف وجود ندارد.");

        _db.ProductCategories.Remove(entity);
        await _db.SaveChangesAsync();
    }

    public async Task MoveCategoryAsync(InvCategoryMove cmd)
    {
        var entity = await _db.ProductCategories.FindAsync(cmd.Id)
                     ?? throw new InvalidOperationException("گروه کالا یافت نشد.");

        if (cmd.NewParentId is > 0)
        {
            if (cmd.NewParentId == cmd.Id)
                throw new InvalidOperationException("گروه نمی‌تواند والد خودش باشد.");
            if (await IsDescendantAsync(cmd.NewParentId.Value, cmd.Id))
                throw new InvalidOperationException("گروه والد نمی‌تواند یکی از زیرگروه‌های همین گروه باشد.");
        }

        entity.ParentId = cmd.NewParentId is > 0 ? cmd.NewParentId : null;
        entity.SortOrder = cmd.SortOrder;
        await _db.SaveChangesAsync();
    }

    /// <summary>آیا candidate یکی از فرزندان (در هر عمقی) ancestorId است؟</summary>
    private async Task<bool> IsDescendantAsync(int candidateId, int ancestorId)
    {
        var all = await _db.ProductCategories.AsNoTracking()
            .Select(c => new { c.Id, c.ParentId }).ToListAsync();
        var map = all.ToDictionary(c => c.Id, c => c.ParentId);

        var cur = candidateId;
        var guard = 0;
        while (map.TryGetValue(cur, out var parent) && parent is > 0 && guard++ < 100)
        {
            if (parent.Value == ancestorId) return true;
            cur = parent.Value;
        }
        return false;
    }

    // =====================================================================
    //  ویژگی‌های کالا
    // =====================================================================

    public async Task<List<InvAttribute>> GetAttributesAsync(bool activeOnly = false, int? categoryId = null, Paging.Request? pagination = null)
    {
        var q = _db.ProductAttributeDefs.AsNoTracking().AsQueryable();
        if (activeOnly) q = q.Where(a => a.IsActive);

        if (categoryId is > 0)
        {
            var chain = await CategoryChainAsync(categoryId.Value);
            q = q.Where(a => a.CategoryId == null || chain.Contains(a.CategoryId.Value));
        }
        var list = await q.OrderBy(a => a.SortOrder).ThenBy(a => a.Name).ThenBy(a => a.Id).ToPageListAsync(pagination);

        var ids = list.Select(a => a.Id).ToList();
        var options = await _db.ProductAttributeOptions.AsNoTracking()
            .Where(o => ids.Contains(o.AttributeId))
            .OrderBy(o => o.SortOrder).ThenBy(o => o.Id).ToListAsync();
        var usage = await _db.ProductAttributeValues
            .Where(v => ids.Contains(v.AttributeId))
            .GroupBy(v => v.AttributeId)
            .Select(g => new { Id = g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.N);
        var catNames = await _db.ProductCategories.AsNoTracking()
            .ToDictionaryAsync(c => c.Id, c => c.Name);

        return list.Select(a => new InvAttribute
        {
            Id = a.Id,
            Name = a.Name,
            Code = a.Code,
            ValueType = a.ValueType,
            Unit = a.Unit,
            CategoryId = a.CategoryId,
            CategoryName = a.CategoryId is > 0 && catNames.TryGetValue(a.CategoryId.Value, out var cn) ? cn : null,
            IsRequired = a.IsRequired,
            ShowInList = a.ShowInList,
            SortOrder = a.SortOrder,
            IsActive = a.IsActive,
            Description = a.Description,
            UsageCount = usage.TryGetValue(a.Id, out var u) ? u : 0,
            Options = options.Where(o => o.AttributeId == a.Id)
                .Select(o => new InvAttributeOption { Id = o.Id, AttributeId = o.AttributeId, Title = o.Title, SortOrder = o.SortOrder })
                .ToList()
        }).ToList();
    }

    public async Task<InvAttribute> SaveAttributeAsync(InvAttribute dto)
    {
        var name = (dto.Name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("نام ویژگی الزامی است.");

        if (dto.ValueType == AttrValueType.List && dto.Options.Count(o => !string.IsNullOrWhiteSpace(o.Title)) == 0)
            throw new InvalidOperationException("برای ویژگی فهرستی حداقل یک گزینه تعریف کنید.");

        Db.ProductAttributeDef entity;
        if (dto.Id == 0)
        {
            entity = new Db.ProductAttributeDef { CreatedAt = DateTime.Now };
            _db.ProductAttributeDefs.Add(entity);
        }
        else
        {
            entity = await _db.ProductAttributeDefs.FindAsync(dto.Id)
                     ?? throw new InvalidOperationException("ویژگی یافت نشد.");
        }

        entity.Name = name;
        entity.Code = NullIfEmpty(dto.Code);
        entity.ValueType = dto.ValueType;
        entity.Unit = NullIfEmpty(dto.Unit);
        entity.CategoryId = dto.CategoryId is > 0 ? dto.CategoryId : null;
        entity.IsRequired = dto.IsRequired;
        entity.ShowInList = dto.ShowInList;
        entity.SortOrder = dto.SortOrder;
        entity.IsActive = dto.IsActive;
        entity.Description = NullIfEmpty(dto.Description);
        await _db.SaveChangesAsync();

        // ---------- گزینه‌ها ----------
        var current = await _db.ProductAttributeOptions.Where(o => o.AttributeId == entity.Id).ToListAsync();
        var keep = dto.Options.Where(o => !string.IsNullOrWhiteSpace(o.Title)).ToList();

        foreach (var old in current.Where(c => keep.All(k => k.Id != c.Id)))
            _db.ProductAttributeOptions.Remove(old);

        var i = 0;
        foreach (var o in keep)
        {
            var opt = current.FirstOrDefault(c => c.Id == o.Id && o.Id != 0);
            if (opt is null)
            {
                opt = new Db.ProductAttributeOption { AttributeId = entity.Id };
                _db.ProductAttributeOptions.Add(opt);
            }
            opt.Title = o.Title.Trim();
            opt.SortOrder = i++;
        }
        await _db.SaveChangesAsync();

        var all = await GetAttributesAsync();
        return all.First(a => a.Id == entity.Id);
    }

    public async Task DeleteAttributeAsync(int id)
    {
        var entity = await _db.ProductAttributeDefs.FindAsync(id)
                     ?? throw new InvalidOperationException("ویژگی یافت نشد.");

        var values = await _db.ProductAttributeValues.Where(v => v.AttributeId == id).ToListAsync();
        var options = await _db.ProductAttributeOptions.Where(o => o.AttributeId == id).ToListAsync();

        _db.ProductAttributeValues.RemoveRange(values);
        _db.ProductAttributeOptions.RemoveRange(options);
        _db.ProductAttributeDefs.Remove(entity);
        await _db.SaveChangesAsync();
    }

    /// <summary>زنجیره‌ی گروه و همه‌ی والدهایش (برای ارث‌بری ویژگی و روش قیمت‌گذاری).</summary>
    private async Task<List<int>> CategoryChainAsync(int categoryId)
    {
        var all = await _db.ProductCategories.AsNoTracking()
            .Select(c => new { c.Id, c.ParentId }).ToListAsync();
        var map = all.ToDictionary(c => c.Id, c => c.ParentId);

        var chain = new List<int>();
        var cur = (int?)categoryId;
        var guard = 0;
        while (cur is > 0 && guard++ < 100)
        {
            chain.Add(cur.Value);
            cur = map.TryGetValue(cur.Value, out var p) ? p : null;
        }
        return chain;
    }

    // =====================================================================
    //  کالا
    // =====================================================================

    public async Task<PagedResult<InvProduct>> GetProductsAsync(string? search, int? categoryId, int? warehouseId,
        bool belowOnly, bool activeOnly, int page, int pageSize)
    {
        var q = _db.Products.AsNoTracking().AsQueryable();

        if (activeOnly) q = q.Where(p => p.IsActive);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(p => p.Name.Contains(s) || p.Code.Contains(s)
                          || (p.Barcode != null && p.Barcode.Contains(s))
                          || (p.TaxCode != null && p.TaxCode.Contains(s))
                          || (p.Brand != null && p.Brand.Contains(s))
                          || (p.PartNumber != null && p.PartNumber.Contains(s)));
        }

        if (categoryId is > 0)
        {
            var ids = await DescendantCategoryIdsAsync(categoryId.Value);
            var categoryNames = await _db.ProductCategories.AsNoTracking()
                .Where(c => ids.Contains(c.Id)).Select(c => c.Name).ToListAsync();
            q = q.Where(p =>
                (p.CategoryId != null && ids.Contains(p.CategoryId.Value))
                || (p.Category != null && categoryNames.Contains(p.Category)));
        }

        if (warehouseId is > 0)
            q = q.Where(p => p.IsService || p.WarehouseId == warehouseId);

        var stockQuery = _db.InvStocks.AsNoTracking()
            .Where(s => warehouseId == null || warehouseId == 0 || s.WarehouseId == warehouseId);
        if (belowOnly)
        {
            // SQLite 8 cannot SUM decimal. Only the quantity predicate uses REAL,
            // rounded to the model's 3 decimal places; monetary values stay decimal.
            if (_db.Database.IsSqlite())
                q = q.Where(p => p.ReorderPoint > 0 && Math.Round(stockQuery
                    .Where(s => s.ProductId == p.Id).Sum(s => (double?)s.Quantity) ?? 0, 3) <= (double)p.ReorderPoint);
            else
                q = q.Where(p => p.ReorderPoint > 0 && (stockQuery
                    .Where(s => s.ProductId == p.Id).Sum(s => (decimal?)s.Quantity) ?? 0) <= p.ReorderPoint);
        }
        page = Math.Max(1, page);
        pageSize = pageSize <= 0 ? 15 : pageSize;
        var total = await q.CountAsync();
        var list = await q.OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Skip(Paging.Offset(page, pageSize)).Take(pageSize).ToListAsync();
        var productIds = list.Select(p => p.Id).ToList();
        var stocks = await stockQuery.Where(s => productIds.Contains(s.ProductId)).ToListAsync();

        var qtyMap = stocks.GroupBy(s => s.ProductId)
            .ToDictionary(g => g.Key, g => new { Qty = g.Sum(x => x.Quantity), Val = g.Sum(x => x.Value) });

        var items = new List<InvProduct>();
        var catFlat = await GetCategoriesFlatAsync();
        var catMap = catFlat.ToDictionary(c => c.Id);
        var whMap = await _db.Warehouses.AsNoTracking().ToDictionaryAsync(w => w.Id, w => (w.Name, w.Valuation));
        var settingsMethod = await GetSettingsMethodAsync();
        var effectivePrices = await ShopPricingService.ResolveAsync(_db, productIds, DateTime.Today);

        foreach (var p in list)
        {
            var dto = MapProduct(p, catMap, whMap, settingsMethod);
            if (effectivePrices.TryGetValue(p.Id, out var effective)) dto.SalePrice = effective.Price;
            if (qtyMap.TryGetValue(p.Id, out var st))
            {
                dto.TotalStock = st.Qty;
                dto.StockValue = st.Val;
                dto.AvgCost = st.Qty != 0 ? st.Val / st.Qty : 0;
            }
            items.Add(dto);
        }

        return new PagedResult<InvProduct> { Items = items, TotalCount = total, Page = page, PageSize = pageSize };
    }

    public async Task<InvProduct?> GetProductAsync(int id)
    {
        var p = await _db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return null;

        var catFlat = await GetCategoriesFlatAsync();
        var catMap = catFlat.ToDictionary(c => c.Id);
        var whMap = await _db.Warehouses.AsNoTracking().ToDictionaryAsync(w => w.Id, w => (w.Name, w.Valuation));
        var dto = MapProduct(p, catMap, whMap, await GetSettingsMethodAsync());
        var effectivePrices = await ShopPricingService.ResolveAsync(_db, new[] { id }, DateTime.Today);
        if (effectivePrices.TryGetValue(id, out var effective)) dto.SalePrice = effective.Price;

        var st = await _db.InvStocks.AsNoTracking().Where(s => s.ProductId == id).ToListAsync();
        dto.TotalStock = st.Sum(s => s.Quantity);
        dto.StockValue = st.Sum(s => s.Value);
        dto.AvgCost = dto.TotalStock != 0 ? dto.StockValue / dto.TotalStock : 0;

        dto.Attributes = await BuildAttributeValuesAsync(p.CategoryId, id);
        return dto;
    }

    public async Task<InvProduct> NewProductAsync(int? categoryId)
    {
        var whSettings = await GetWarehousingSettingsAsync();
        var settingsMethod = await GetSettingsMethodAsync();
        var dto = new InvProduct
        {
            IsActive = true,
            Unit = "عدد",
            VatRate = whSettings.DefaultVatRate > 0 ? whSettings.DefaultVatRate : 10,
            InvoiceVatValue = 0,
            IsVatIncluded = true,
            CategoryId = categoryId is > 0 ? categoryId : null,
            EffectiveValuation = settingsMethod,
            ValuationSource = "تنظیمات کلی"
        };

        InvCategory? cat = null;
        if (categoryId is > 0)
        {
            var catFlat = await GetCategoriesFlatAsync();
            cat = catFlat.FirstOrDefault(c => c.Id == categoryId);
            if (cat is not null)
            {
                dto.CategoryName = cat.Name;
                dto.CategoryPath = cat.FullPath;
                dto.EffectiveValuation = cat.EffectiveValuation;
                dto.ValuationSource = $"گروه کالا: {cat.Name}";
                if (cat.IsVatIncluded.HasValue)
                {
                    dto.IsVatIncluded = cat.IsVatIncluded.Value;
                    dto.VatRate = cat.VatRate ?? whSettings.DefaultVatRate;
                }
            }
        }

        var (prefix, suffix, code) = await GenerateProductCodeAsync(cat, whSettings);
        dto.CategoryCodePrefix = prefix;
        dto.ProductCodeSuffix = suffix;
        dto.Code = code;

        dto.Attributes = await BuildAttributeValuesAsync(dto.CategoryId, 0);
        return dto;
    }

    public async Task<InvProduct> SaveProductAsync(InvProduct dto)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var name = (dto.Name ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException("نام کالا الزامی است.");
            if (!dto.IsService)
            {
                if (dto.WarehouseId is not > 0)
                    throw new InvalidOperationException("برای هر کالا باید یک انبار مشخص انتخاب شود.");
                if (!await _db.Warehouses.AnyAsync(w => w.Id == dto.WarehouseId.Value))
                    throw new InvalidOperationException("انبار انتخاب‌شده برای کالا یافت نشد.");
            }

            var whSettings = await GetWarehousingSettingsAsync();
            var code = (dto.Code ?? "").Trim();
            if (string.IsNullOrWhiteSpace(code))
            {
                InvCategory? cat = null;
                if (dto.CategoryId is > 0)
                {
                    var catFlat = await GetCategoriesFlatAsync();
                    cat = catFlat.FirstOrDefault(c => c.Id == dto.CategoryId);
                }
                var (_, _, generated) = await GenerateProductCodeAsync(cat, whSettings);
                code = generated;
            }

            if (await _db.Products.AnyAsync(p => p.Code == code && p.Id != dto.Id))
                throw new InvalidOperationException($"کالایی با کد «{code}» قبلاً ثبت شده است.");

            if (!string.IsNullOrWhiteSpace(dto.TaxCode))
            {
                var tc = dto.TaxCode.Trim();
                if (tc.Length is < 5 or > 20)
                    throw new InvalidOperationException("کد (شناسه) کالای مالیاتی معتبر نیست.");
                if (await _db.Products.AnyAsync(p => p.TaxCode == tc && p.Id != dto.Id))
                    throw new InvalidOperationException($"شناسه کالای مالیاتی «{tc}» برای کالای دیگری ثبت شده است.");
            }

            // ---------- بررسی یکتایی کد مالیاتی ----------

            Db.Product entity;
            if (dto.Id == 0)
            {
                entity = new Db.Product { CreatedAt = DateTime.Now };
                _db.Products.Add(entity);
            }
            else
            {
                entity = await _db.Products.FirstOrDefaultAsync(p => p.Id == dto.Id)
                         ?? throw new InvalidOperationException("کالا یافت نشد.");
            }

            ShopPricingService.ValidatePrice(dto.SalePrice);
            var currentPrices = entity.Id == 0 ? new Dictionary<int, Db.ShopSalePrice>()
                : await ShopPricingService.ResolveAsync(_db, new[] { entity.Id }, DateTime.Today);
            decimal? previousSalePrice = entity.Id == 0 ? null : currentPrices.TryGetValue(entity.Id, out var currentPrice)
                ? currentPrice.Price : entity.SalePrice;
            await ShopCommissionProductKindGuard.EnsureChangeAllowedAsync(_db, entity, dto.IsService);
            var catName = dto.CategoryId is > 0
                ? (await _db.ProductCategories.FindAsync(dto.CategoryId.Value))?.Name
                : null;

            entity.Code = code;
            entity.Name = name;
            entity.EnName = NullIfEmpty(dto.EnName);
            entity.CategoryId = dto.CategoryId is > 0 ? dto.CategoryId : null;
            entity.Category = catName;
            entity.Unit = string.IsNullOrWhiteSpace(dto.Unit) ? "عدد" : dto.Unit.Trim();
            entity.SecondUnit = NullIfEmpty(dto.SecondUnit);
            entity.UnitFactor = dto.UnitFactor;
            entity.Brand = NullIfEmpty(dto.Brand);
            entity.Model = NullIfEmpty(dto.Model);
            entity.PartNumber = NullIfEmpty(dto.PartNumber);
            entity.Barcode = NullIfEmpty(dto.Barcode);
            entity.IsActive = dto.IsActive;
            entity.IsService = dto.IsService;

            entity.PurchasePrice = dto.PurchasePrice;
            entity.SalePrice = dto.SalePrice;
            entity.SalePrice2 = dto.SalePrice2;
            entity.TaxCode = NullIfEmpty(dto.TaxCode);
            entity.TaxUnitCode = NullIfEmpty(dto.TaxUnitCode);
            entity.IsVatIncluded = dto.IsVatIncluded;
            entity.VatRate = dto.VatRate;
            if (dto.InvoiceVatValue.HasValue && !OrderLineAmounts.IsValidVatValue(dto.InvoiceVatValue.Value))
                throw new InvalidOperationException("ارزش افزوده فاکتور باید عددی غیرمنفی با حداکثر دو رقم اعشار باشد.");
            if (dto.InvoiceVatValue.HasValue) entity.InvoiceVatValue = dto.InvoiceVatValue.Value;
            entity.DutyRate = dto.DutyRate;
            entity.OtherTaxRate = dto.OtherTaxRate;
            entity.CustomsCode = NullIfEmpty(dto.CustomsCode);
            entity.CountryOfOrigin = NullIfEmpty(dto.CountryOfOrigin);

            entity.WarehouseId = dto.IsService ? null : dto.WarehouseId;
            entity.Valuation = dto.Valuation;
            entity.ReorderPoint = dto.ReorderPoint;
            entity.MaxStock = dto.MaxStock;
            entity.MinOrderQty = dto.MinOrderQty;
            entity.ShelfCode = NullIfEmpty(dto.ShelfCode);
            entity.TrackBatch = dto.TrackBatch;
            entity.TrackSerial = dto.TrackSerial;
            entity.TrackExpiry = dto.TrackExpiry;
            entity.ShelfLifeDays = dto.ShelfLifeDays;
            entity.Weight = dto.Weight;
            entity.Length = dto.Length;
            entity.Width = dto.Width;
            entity.Height = dto.Height;

            entity.Description = NullIfEmpty(dto.Description);
            entity.Note = NullIfEmpty(dto.Note);
            entity.ImageUrl = NullIfEmpty(dto.ImageUrl);
            if (entity.Id == 0 || previousSalePrice != dto.SalePrice || !currentPrices.ContainsKey(entity.Id))
                ShopPricingService.RecordCatalogPrice(_db, entity, previousSalePrice, _db.CurrentUserName);
            await _db.SaveChangesAsync();

            // ---------- تعداد اولیه (فقط هنگام تعریف کالای تازه) ----------
            if (dto.InitialQuantity is > 0)
                await ApplyOpeningStockAsync(entity, dto.InitialQuantity.Value);

            // ---------- ویژگی‌های کالا و الزام آن‌ها ----------
            var currentValues = await _db.ProductAttributeValues.Where(v => v.ProductId == entity.Id).ToListAsync();
            var incomingAttrIds = dto.Attributes.Where(v => v.AttributeId > 0).Select(v => v.AttributeId).ToHashSet();
            var toRemove = currentValues.Where(x => !incomingAttrIds.Contains(x.AttributeId)).ToList();
            _db.ProductAttributeValues.RemoveRange(toRemove);

            foreach (var v in dto.Attributes.Where(x => x.AttributeId > 0))
            {
                var row = currentValues.FirstOrDefault(x => x.AttributeId == v.AttributeId);
                if (row is null)
                {
                    row = new Db.ProductAttributeValue { ProductId = entity.Id, AttributeId = v.AttributeId };
                    _db.ProductAttributeValues.Add(row);
                }
                row.IsRequired = v.IsRequired;
                row.OptionId = v.OptionId is > 0 ? v.OptionId : null;
                row.TextValue = NullIfEmpty(v.TextValue);
                row.NumberValue = v.NumberValue;
                row.BoolValue = v.BoolValue;
                row.DateValue = v.DateValue;
            }
            await _db.SaveChangesAsync();

            var result = (await GetProductAsync(entity.Id))!;
            await transaction.CommitAsync();
            return result;
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await transaction.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task DeleteProductAsync(int id)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            // A product with substantive price changes is retained for audit.
            if (await _db.ShopSalePrices.CountAsync(h => h.ProductId == id) > 1 ||
                await _db.ShopSalePrices.AnyAsync(h => h.ProductId == id && (h.Source == "group" || h.Source == "purchase")))
                throw new InvalidOperationException("کالا دارای سابقه تغییر قیمت است؛ برای حفظ سابقه می‌توانید آن را غیرفعال کنید.");
            var entity = await _db.Products.FirstOrDefaultAsync(p => p.Id == id)
                         ?? throw new InvalidOperationException("کالا یافت نشد.");

            if (await _db.InvDocLines.AnyAsync(l => l.ProductId == id))
                throw new InvalidOperationException("برای این کالا سند انبار ثبت شده است؛ امکان حذف وجود ندارد. می‌توانید آن را غیرفعال کنید.");

            if (await _db.TransactionLines.AnyAsync(l => l.ProductId == id) ||
                await _db.ShopWarrantyItems.AnyAsync(i => i.ProductId == id) ||
                await _db.RepairItems.AnyAsync(i => i.ProductId == id && i.WarrantyDecision != WarrantyDecision.Unspecified))
                throw new InvalidOperationException("این کالا در اسناد یا پذیرش گارانتی استفاده شده است؛ امکان حذف وجود ندارد.");

            var values = await _db.ProductAttributeValues.Where(v => v.ProductId == id).ToListAsync();
            _db.ProductAttributeValues.RemoveRange(values);

            var invStocks = await _db.InvStocks.Where(s => s.ProductId == id).ToListAsync();
            _db.InvStocks.RemoveRange(invStocks);

            var stocks = await _db.Stocks.Where(s => s.ProductId == id).ToListAsync();
            _db.Stocks.RemoveRange(stocks);

            _db.Products.Remove(entity);
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            try { if (_db.Database.CurrentTransaction is not null) await transaction.RollbackAsync(); } catch { }
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<List<LookupItem>> GetProductLookupsAsync(string? search = null, int? warehouseId = null, Paging.Request? pagination = null)
    {
        var q = _db.Products.AsNoTracking().Where(p => p.IsActive && !p.IsService);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(p => p.Name.Contains(s) || p.Code.Contains(s) || (p.Barcode != null && p.Barcode.Contains(s)));
        }
        if (warehouseId is > 0)
            q = q.Where(p => p.WarehouseId == warehouseId);

        return await q.OrderBy(p => p.Name).ThenBy(x => x.Id)
            .Select(p => new LookupItem { Id = p.Id, Name = p.Code + " — " + p.Name })
            .ToPageListAsync(pagination, defaultCap: 500);
    }

    private static bool IsEmptyValue(InvProductAttrValue v) =>
        v.OptionId is null or 0
        && string.IsNullOrWhiteSpace(v.TextValue)
        && v.NumberValue is null
        && v.BoolValue is null
        && v.DateValue is null;

    /// <summary>ساخت فهرست ویژگی‌های قابل ثبت برای یک کالا (تعریف‌ها + مقدار فعلی).</summary>
    private async Task<List<InvProductAttrValue>> BuildAttributeValuesAsync(int? categoryId, int productId)
    {
        var defs = await GetAttributesAsync(activeOnly: true, categoryId: categoryId);
        var values = productId == 0
            ? new List<Db.ProductAttributeValue>()
            : await _db.ProductAttributeValues.AsNoTracking().Where(v => v.ProductId == productId).ToListAsync();

        // ویژگی‌هایی که مقدار دارند ولی دیگر به گروه فعلی مربوط نیستند هم نمایش داده می‌شوند
        var extraIds = values.Select(v => v.AttributeId).Except(defs.Select(d => d.Id)).ToList();
        if (extraIds.Count > 0)
        {
            var extras = (await GetAttributesAsync()).Where(a => extraIds.Contains(a.Id));
            defs = defs.Concat(extras).ToList();
        }

        var list = new List<InvProductAttrValue>();
        foreach (var d in defs.OrderBy(x => x.SortOrder).ThenBy(x => x.Name))
        {
            var v = values.FirstOrDefault(x => x.AttributeId == d.Id);
            var item = new InvProductAttrValue
            {
                Id = v?.Id ?? 0,
                AttributeId = d.Id,
                AttributeName = d.Name,
                ValueType = d.ValueType,
                Unit = d.Unit,
                IsRequired = v is not null ? v.IsRequired : d.IsRequired,
                OptionId = v?.OptionId,
                TextValue = v?.TextValue,
                NumberValue = v?.NumberValue,
                BoolValue = v?.BoolValue,
                DateValue = v?.DateValue,
                Options = d.Options
            };
            item.Display = DisplayValue(item);
            list.Add(item);
        }
        return list;
    }

    private static string DisplayValue(InvProductAttrValue v) => v.ValueType switch
    {
        AttrValueType.Text => v.TextValue ?? "",
        AttrValueType.Number => v.NumberValue?.ToString("0.###") ?? "",
        AttrValueType.Boolean => v.BoolValue is null ? "" : (v.BoolValue.Value ? "بله" : "خیر"),
        AttrValueType.Date => v.DateValue is null ? "" : PersianDate.ToShort(v.DateValue.Value),
        AttrValueType.List => v.Options.FirstOrDefault(o => o.Id == v.OptionId)?.Title ?? "",
        _ => ""
    };

    private InvProduct MapProduct(Db.Product p, Dictionary<int, InvCategory> catMap,
        Dictionary<int, (string Name, ValuationMethod? Valuation)> whMap, ValuationMethod settingsMethod)
    {
        InvCategory? cat = p.CategoryId is > 0 && catMap.TryGetValue(p.CategoryId.Value, out var c) ? c : null;
        (string Name, ValuationMethod? Valuation) whInfo = default;
        var hasWh = p.WarehouseId is > 0 && whMap.TryGetValue(p.WarehouseId.Value, out whInfo);

        // اولویت قیمت‌گذاری: ۱) کالا ← ۲) گروه کالا ← ۳) انبار ← ۴) تنظیمات کلی سیستم
        ValuationMethod eff;
        string src;

        if (p.Valuation is not null)
        {
            eff = p.Valuation.Value;
            src = "کالا (اولویت ۱)";
        }
        else if (cat is not null && (cat.Valuation is not null || !cat.ValuationInherited))
        {
            eff = cat.EffectiveValuation;
            src = cat.Valuation is not null ? $"گروه کالا: {cat.Name} (اولویت ۲)" : "گروه کالای والد (اولویت ۲)";
        }
        else if (hasWh && whInfo.Valuation is not null)
        {
            eff = whInfo.Valuation.Value;
            src = $"انبار: {whInfo.Name} (اولویت ۳)";
        }
        else
        {
            eff = cat?.EffectiveValuation ?? settingsMethod;
            src = "تنظیمات کلی سیستم (پیش‌فرض)";
        }

        string prefix = cat?.HierarchyCode ?? "";
        string suffix = p.Code ?? "";
        if (!string.IsNullOrEmpty(prefix) && suffix.StartsWith(prefix))
        {
            suffix = suffix.Substring(prefix.Length).TrimStart('-', '/', '.');
        }

        return new InvProduct
        {
            Id = p.Id,
            Code = p.Code,
            CategoryCodePrefix = prefix,
            ProductCodeSuffix = suffix,
            Name = p.Name,
            EnName = p.EnName,
            CategoryId = p.CategoryId,
            CategoryName = cat?.Name ?? p.Category,
            CategoryPath = cat?.FullPath,
            Unit = p.Unit,
            SecondUnit = p.SecondUnit,
            UnitFactor = p.UnitFactor,
            Brand = p.Brand,
            Model = p.Model,
            PartNumber = p.PartNumber,
            Barcode = p.Barcode,
            IsActive = p.IsActive,
            IsService = p.IsService,

            PurchasePrice = p.PurchasePrice,
            SalePrice = p.SalePrice,
            SalePrice2 = p.SalePrice2,
            TaxCode = p.TaxCode,
            TaxUnitCode = p.TaxUnitCode,
            IsVatIncluded = p.IsVatIncluded,
            VatRate = p.VatRate,
            InvoiceVatValue = p.InvoiceVatValue ?? (p.IsVatIncluded && p.VatRate >= 0 && p.VatRate <= 100 ? p.VatRate : 0),
            DutyRate = p.DutyRate,
            OtherTaxRate = p.OtherTaxRate,
            CustomsCode = p.CustomsCode,
            CountryOfOrigin = p.CountryOfOrigin,

            WarehouseId = p.WarehouseId,
            WarehouseName = hasWh ? whInfo.Name : null,
            Valuation = p.Valuation,
            EffectiveValuation = eff,
            ValuationSource = src,
            ReorderPoint = p.ReorderPoint,
            MaxStock = p.MaxStock,
            MinOrderQty = p.MinOrderQty,
            ShelfCode = p.ShelfCode,
            TrackBatch = p.TrackBatch,
            TrackSerial = p.TrackSerial,
            TrackExpiry = p.TrackExpiry,
            ShelfLifeDays = p.ShelfLifeDays,
            Weight = p.Weight,
            Length = p.Length,
            Width = p.Width,
            Height = p.Height,

            Description = p.Description,
            Note = p.Note,
            ImageUrl = p.ImageUrl,
            CreatedAt = p.CreatedAt
        };
    }

    private async Task<List<int>> DescendantCategoryIdsAsync(int rootId)
    {
        var all = await _db.ProductCategories.AsNoTracking()
            .Select(c => new { c.Id, c.ParentId }).ToListAsync();

        var result = new List<int> { rootId };
        var added = true;
        var guard = 0;
        while (added && guard++ < 50)
        {
            added = false;
            foreach (var c in all)
            {
                if (c.ParentId is > 0 && result.Contains(c.ParentId.Value) && !result.Contains(c.Id))
                {
                    result.Add(c.Id);
                    added = true;
                }
            }
        }
        return result;
    }

    private async Task<string> NextProductCodeAsync()
    {
        var whSettings = await GetWarehousingSettingsAsync();
        var (_, _, fullCode) = await GenerateProductCodeAsync(null, whSettings);
        return fullCode;
    }

    private async Task<(string prefix, string suffix, string fullCode)> GenerateProductCodeAsync(
        InvCategory? cat, WarehousingSettingsDto settings)
    {
        var prodLen = settings.ProductCodeLength > 0 ? settings.ProductCodeLength : 4;
        var delim = settings.CodeDelimiter ?? "";

        string prefix = "";
        if (cat is not null && settings.AutoCodeFromCategory)
        {
            prefix = (cat.HierarchyCode ?? "").Trim();
        }

        int maxSerial = 0;
        var query = _db.Products.AsNoTracking().AsQueryable();
        if (cat is not null && !string.IsNullOrEmpty(prefix))
        {
            query = query.Where(p => p.CategoryId == cat.Id || (p.Code != null && p.Code.StartsWith(prefix)));
        }

        var codes = await query.Select(p => p.Code).ToListAsync();
        foreach (var c in codes)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            var rem = c.Trim();
            if (!string.IsNullOrEmpty(prefix) && rem.StartsWith(prefix))
            {
                rem = rem.Substring(prefix.Length);
                if (!string.IsNullOrEmpty(delim) && rem.StartsWith(delim))
                    rem = rem.Substring(delim.Length);
            }
            var digits = new string(rem.Where(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var n) && n > maxSerial)
                maxSerial = n;
        }

        var nextSerial = (maxSerial + 1).ToString().PadLeft(prodLen, '0');
        string fullCode;
        if (string.IsNullOrEmpty(prefix))
        {
            fullCode = nextSerial;
        }
        else
        {
            fullCode = string.IsNullOrEmpty(delim) ? $"{prefix}{nextSerial}" : $"{prefix}{delim}{nextSerial}";
        }

        return (prefix, nextSerial, fullCode);
    }

    // =====================================================================
    //  تنظیمات جامع انبارداری و ساختار کدینگ
    // =====================================================================

    public async Task<WarehousingSettingsDto> GetWarehousingSettingsAsync()
    {
        var s = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync();
        if (s is null) return new WarehousingSettingsDto();
        return new WarehousingSettingsDto
        {
            CostingMethod = s.CostingMethod ?? "Average",
            AllowNegativeStock = s.AllowNegativeStock,
            DefaultVatRate = s.DefaultVatRate > 0 ? s.DefaultVatRate : 10m,
            DefaultDutyRate = s.DefaultDutyRate,
            CategoryCodeLength = s.CategoryCodeLength > 0 ? s.CategoryCodeLength : 2,
            ProductCodeLength = s.ProductCodeLength > 0 ? s.ProductCodeLength : 4,
            AutoCodeFromCategory = s.AutoCodeFromCategory,
            CodeDelimiter = s.CodeDelimiter ?? ""
        };
    }

    public async Task<WarehousingSettingsDto> SaveWarehousingSettingsAsync(WarehousingSettingsDto dto)
    {
        var s = await _db.AppSettings.FirstOrDefaultAsync();
        if (s is null)
        {
            s = new Db.AppSetting();
            _db.AppSettings.Add(s);
        }
        if (!string.IsNullOrWhiteSpace(dto.CostingMethod)) s.CostingMethod = dto.CostingMethod;
        s.AllowNegativeStock = dto.AllowNegativeStock;
        s.DefaultVatRate = dto.DefaultVatRate;
        s.DefaultDutyRate = dto.DefaultDutyRate;
        s.CategoryCodeLength = Math.Clamp(dto.CategoryCodeLength, 1, 10);
        s.ProductCodeLength = Math.Clamp(dto.ProductCodeLength, 1, 15);
        s.AutoCodeFromCategory = dto.AutoCodeFromCategory;
        s.CodeDelimiter = dto.CodeDelimiter ?? "";
        await _db.SaveChangesAsync();
        return await GetWarehousingSettingsAsync();
    }

    // =====================================================================
    //  انبارها
    // =====================================================================

    public async Task<List<InvWarehouse>> GetWarehousesAsync(bool activeOnly = false, Paging.Request? pagination = null)
    {
        var q = _db.Warehouses.AsNoTracking().AsQueryable();
        if (activeOnly) q = q.Where(w => w.IsActive);
        var list = await q.OrderByDescending(w => w.IsDefault).ThenBy(w => w.Name).ThenBy(x => x.Id).ToPageListAsync(pagination);

        var ids = list.Select(w => w.Id).ToList();
        var stocks = await _db.InvStocks.AsNoTracking().Where(s => ids.Contains(s.WarehouseId)).ToListAsync();
        var docCounts = await _db.InvDocs.GroupBy(d => d.WarehouseId)
            .Select(g => new { Id = g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.N);

        return list.Select(w =>
        {
            var st = stocks.Where(s => s.WarehouseId == w.Id).ToList();
            return new InvWarehouse
            {
                Id = w.Id,
                Code = w.Code,
                Name = w.Name,
                Kind = w.Kind,
                Valuation = w.Valuation,
                Address = w.Address,
                Phone = w.Phone,
                KeeperName = w.KeeperName,
                IsDefault = w.IsDefault,
                AllowNegative = w.AllowNegative,
                IsActive = w.IsActive,
                Note = w.Note,
                ItemCount = st.Count(s => s.Quantity != 0),
                TotalQuantity = st.Sum(s => s.Quantity),
                TotalValue = st.Sum(s => s.Value),
                DocCount = docCounts.TryGetValue(w.Id, out var n) ? n : 0
            };
        }).ToList();
    }

    public async Task<InvWarehouse> SaveWarehouseAsync(InvWarehouse dto)
    {
        var name = (dto.Name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("نام انبار الزامی است.");

        if (await _db.Warehouses.AnyAsync(w => w.Name == name && w.Id != dto.Id))
            throw new InvalidOperationException($"انباری با نام «{name}» قبلاً ثبت شده است.");

        var code = NullIfEmpty(dto.Code);
        if (code is not null && await _db.Warehouses.AnyAsync(w => w.Code == code && w.Id != dto.Id))
            throw new InvalidOperationException($"کد انبار «{code}» تکراری است.");

        Db.Warehouse entity;
        if (dto.Id == 0)
        {
            entity = new Db.Warehouse();
            _db.Warehouses.Add(entity);
        }
        else
        {
            entity = await _db.Warehouses.FindAsync(dto.Id)
                     ?? throw new InvalidOperationException("انبار یافت نشد.");
        }

        entity.Name = name;
        entity.Code = code;
        entity.Kind = dto.Kind;
        entity.Valuation = dto.Valuation;
        entity.Address = NullIfEmpty(dto.Address);
        entity.Phone = NullIfEmpty(dto.Phone);
        entity.KeeperName = NullIfEmpty(dto.KeeperName);
        entity.AllowNegative = dto.AllowNegative;
        entity.IsActive = dto.IsActive;
        entity.Note = NullIfEmpty(dto.Note);
        entity.IsDefault = dto.IsDefault;

        await _db.SaveChangesAsync();

        if (dto.IsDefault)
        {
            var others = await _db.Warehouses.Where(w => w.Id != entity.Id && w.IsDefault).ToListAsync();
            foreach (var o in others) o.IsDefault = false;
            await _db.SaveChangesAsync();
        }

        return (await GetWarehousesAsync()).First(w => w.Id == entity.Id);
    }

    public async Task DeleteWarehouseAsync(int id)
    {
        var entity = await _db.Warehouses.FindAsync(id)
                     ?? throw new InvalidOperationException("انبار یافت نشد.");

        if (await _db.InvDocs.AnyAsync(d => d.WarehouseId == id || d.CounterWarehouseId == id))
            throw new InvalidOperationException("برای این انبار سند ثبت شده است؛ امکان حذف وجود ندارد.");

        if (await _db.InvStocks.AnyAsync(s => s.WarehouseId == id && s.Quantity != 0))
            throw new InvalidOperationException("این انبار موجودی دارد؛ امکان حذف وجود ندارد.");

        if (await _db.Transactions.AnyAsync(t => t.WarehouseId == id))
            throw new InvalidOperationException("این انبار در اسناد خرید/فروش استفاده شده است؛ امکان حذف وجود ندارد.");

        _db.Warehouses.Remove(entity);
        await _db.SaveChangesAsync();
    }

    // =====================================================================
    //  انواع رسید و حواله
    // =====================================================================

    public async Task<List<InvDocType>> GetDocTypesAsync(bool activeOnly = false, StockNature? nature = null, Paging.Request? pagination = null)
    {
        var q = _db.InvDocTypes.AsNoTracking().AsQueryable();
        if (activeOnly) q = q.Where(t => t.IsActive);
        if (nature.HasValue) q = q.Where(t => t.Nature == nature.Value);

        var list = await q.OrderBy(t => t.Nature).ThenBy(t => t.SortOrder).ThenBy(t => t.Name).ThenBy(x => x.Id).ToPageListAsync(pagination);

        var counts = await _db.InvDocs.GroupBy(d => d.DocTypeId)
            .Select(g => new { Id = g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.N);

        return list.Select(t => MapDocType(t, counts.TryGetValue(t.Id, out var n) ? n : 0)).ToList();
    }

    public async Task<InvDocType> SaveDocTypeAsync(InvDocType dto)
    {
        var name = (dto.Name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("نام نوع سند الزامی است.");

        var code = (dto.Code ?? "").Trim();
        if (string.IsNullOrWhiteSpace(code))
            throw new InvalidOperationException("کد نوع سند الزامی است.");

        if (await _db.InvDocTypes.AnyAsync(t => t.Code == code && t.Id != dto.Id))
            throw new InvalidOperationException($"کد «{code}» برای نوع سند دیگری ثبت شده است.");

        Db.InvDocType entity;
        if (dto.Id == 0)
        {
            entity = new Db.InvDocType { CreatedAt = DateTime.Now };
            _db.InvDocTypes.Add(entity);
        }
        else
        {
            entity = await _db.InvDocTypes.FindAsync(dto.Id)
                     ?? throw new InvalidOperationException("نوع سند یافت نشد.");

            // تغییر ماهیت نوع سندی که سند قطعی دارد، مانده انبار را به‌هم می‌ریزد
            if (entity.Nature != dto.Nature &&
                await _db.InvDocs.AnyAsync(d => d.DocTypeId == entity.Id && d.Status == InvDocStatus.Confirmed))
                throw new InvalidOperationException("برای این نوع سند، سند قطعی ثبت شده است؛ تغییر ماهیت مجاز نیست.");
        }

        entity.Code = code;
        entity.Name = name;
        entity.Nature = dto.Nature;
        entity.IsTransfer = dto.Nature == StockNature.Neutral && dto.IsTransfer;
        entity.RequiresParty = dto.RequiresParty;
        entity.RequiresPrice = dto.RequiresPrice;
        entity.NumberPrefix = NullIfEmpty(dto.NumberPrefix) ?? code;
        entity.Color = NullIfEmpty(dto.Color);
        entity.Icon = NullIfEmpty(dto.Icon);
        entity.IsActive = dto.IsActive;
        entity.SortOrder = dto.SortOrder;
        entity.Description = NullIfEmpty(dto.Description);

        await _db.SaveChangesAsync();
        return MapDocType(entity, await _db.InvDocs.CountAsync(d => d.DocTypeId == entity.Id));
    }

    public async Task DeleteDocTypeAsync(int id)
    {
        var entity = await _db.InvDocTypes.FindAsync(id)
                     ?? throw new InvalidOperationException("نوع سند یافت نشد.");

        if (entity.IsSystem)
            throw new InvalidOperationException("این نوع سند سیستمی است و حذف نمی‌شود؛ می‌توانید آن را غیرفعال کنید.");

        if (await _db.InvDocs.AnyAsync(d => d.DocTypeId == id))
            throw new InvalidOperationException("برای این نوع سند، سند ثبت شده است؛ امکان حذف وجود ندارد.");

        _db.InvDocTypes.Remove(entity);
        await _db.SaveChangesAsync();
    }

    private static InvDocType MapDocType(Db.InvDocType t, int docCount) => new()
    {
        Id = t.Id,
        Code = t.Code,
        Name = t.Name,
        Nature = t.Nature,
        IsTransfer = t.IsTransfer,
        RequiresParty = t.RequiresParty,
        RequiresPrice = t.RequiresPrice,
        NumberPrefix = t.NumberPrefix,
        Color = t.Color,
        Icon = t.Icon,
        IsSystem = t.IsSystem,
        IsActive = t.IsActive,
        SortOrder = t.SortOrder,
        Description = t.Description,
        DocCount = docCount
    };

    // =====================================================================
    //  اسناد انبار
    // =====================================================================

    public async Task<PagedResult<InvDoc>> GetDocsAsync(StockNature? nature, int? docTypeId, int? warehouseId,
        InvDocStatus? status, string? search, DateTime? from, DateTime? to, int page, int pageSize)
    {
        DateRangeFilter.EnsureValid(from, to);
        var types = await _db.InvDocTypes.AsNoTracking().ToDictionaryAsync(t => t.Id);

        var q = _db.InvDocs.AsNoTracking().AsQueryable();

        if (docTypeId is > 0) q = q.Where(d => d.DocTypeId == docTypeId);
        else if (nature.HasValue)
        {
            var ids = types.Values.Where(t => t.Nature == nature.Value).Select(t => t.Id).ToList();
            q = q.Where(d => ids.Contains(d.DocTypeId));
        }

        if (warehouseId is > 0) q = q.Where(d => d.WarehouseId == warehouseId || d.CounterWarehouseId == warehouseId);
        if (status.HasValue) q = q.Where(d => d.Status == status.Value);
        if (from.HasValue) q = q.Where(d => d.Date >= from.Value.Date);
        if (to.HasValue) q = q.Where(d => d.Date < to.Value.Date.AddDays(1));

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(d => d.Number.Contains(s)
                          || (d.RefNumber != null && d.RefNumber.Contains(s))
                          || (d.Description != null && d.Description.Contains(s)));
        }

        var total = await q.CountAsync();
        var list = await q.OrderByDescending(d => d.Date).ThenByDescending(d => d.Id)
            .Skip((Math.Max(1, page) - 1) * pageSize).Take(pageSize).ToListAsync();

        var whNames = await _db.Warehouses.AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name);
        var partyNames = await _db.Parties.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name);
        var docIds = list.Select(d => d.Id).ToList();
        var lineCounts = await _db.InvDocLines.Where(l => docIds.Contains(l.DocId))
            .GroupBy(l => l.DocId).Select(g => new { Id = g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.N);

        var items = list.Select(d => MapDoc(d, types, whNames, partyNames,
            lineCounts.TryGetValue(d.Id, out var n) ? n : 0)).ToList();

        return new PagedResult<InvDoc> { Items = items, TotalCount = total };
    }

    public async Task<InvDoc?> GetDocAsync(int id)
    {
        var d = await _db.InvDocs.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        if (d is null) return null;

        var types = await _db.InvDocTypes.AsNoTracking().ToDictionaryAsync(t => t.Id);
        var whNames = await _db.Warehouses.AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name);
        var partyNames = await _db.Parties.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name);

        var dto = MapDoc(d, types, whNames, partyNames, d.Lines.Count);

        var productIds = d.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await _db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var stocks = await _db.InvStocks.AsNoTracking()
            .Where(s => productIds.Contains(s.ProductId) && s.WarehouseId == d.WarehouseId)
            .ToDictionaryAsync(s => s.ProductId, s => s.Quantity);

        dto.Lines = d.Lines.OrderBy(l => l.RowNo).ThenBy(l => l.Id).Select(l => new InvDocLine
        {
            Id = l.Id,
            RowNo = l.RowNo,
            ProductId = l.ProductId,
            ProductCode = products.TryGetValue(l.ProductId, out var p) ? p.Code : "",
            ProductName = products.TryGetValue(l.ProductId, out var p2) ? p2.Name : "—",
            Unit = products.TryGetValue(l.ProductId, out var p3) ? p3.Unit : "",
            Quantity = l.Quantity,
            UnitPrice = l.UnitPrice,
            Discount = l.Discount,
            IsVatIncluded = l.IsVatIncluded,
            VatRate = l.VatRate,
            BatchNo = l.BatchNo,
            SerialNo = l.SerialNo,
            ExpiryDate = l.ExpiryDate,
            Description = l.Description,
            OutCost = l.OutCost,
            CurrentStock = stocks.TryGetValue(l.ProductId, out var q) ? q : 0
        }).ToList();

        return dto;
    }

    public async Task<InvDoc> SaveDocAsync(InvDoc dto, string? user)
    {
        var type = await _db.InvDocTypes.FindAsync(dto.DocTypeId)
                   ?? throw new InvalidOperationException("نوع سند را انتخاب کنید.");

        if (!type.IsActive)
            throw new InvalidOperationException("این نوع سند غیرفعال است.");

        var warehouse = await _db.Warehouses.FindAsync(dto.WarehouseId)
                        ?? throw new InvalidOperationException("انبار را انتخاب کنید.");

        if (type.IsTransfer)
        {
            if (dto.CounterWarehouseId is null or 0)
                throw new InvalidOperationException("برای سند انتقال، انبار مقصد را انتخاب کنید.");
            if (dto.CounterWarehouseId == dto.WarehouseId)
                throw new InvalidOperationException("انبار مبدأ و مقصد نمی‌توانند یکی باشند.");
        }

        if (type.RequiresParty && dto.PartyId is null or 0)
            throw new InvalidOperationException("انتخاب طرف حساب برای این نوع سند الزامی است.");

        var lines = dto.Lines.Where(l => l.ProductId > 0 && l.Quantity != 0).ToList();
        if (lines.Count == 0)
            throw new InvalidOperationException("حداقل یک سطر کالا وارد کنید.");

        if (lines.Any(l => l.Quantity < 0))
            throw new InvalidOperationException("مقدار سطرها نمی‌تواند منفی باشد.");

        if (type.RequiresPrice && lines.Any(l => l.UnitPrice <= 0))
            throw new InvalidOperationException("برای این نوع سند، مبلغ واحد همه سطرها الزامی است.");

        Db.InvDoc entity;
        if (dto.Id == 0)
        {
            entity = new Db.InvDoc
            {
                CreatedAt = DateTime.Now,
                CreatedBy = user,
                Number = await NextDocNumberAsync(type)
            };
            _db.InvDocs.Add(entity);
        }
        else
        {
            entity = await _db.InvDocs.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == dto.Id)
                     ?? throw new InvalidOperationException("سند یافت نشد.");

            if (entity.Status == InvDocStatus.Cancelled)
                throw new InvalidOperationException("سند ابطال‌شده قابل ویرایش نیست.");
        }

        // زوج‌های (کالا، انبار) که قبل از ویرایش درگیر بودند — برای بازسازی کاردکس
        var affected = await CollectAffectedAsync(entity);

        entity.DocTypeId = type.Id;
        entity.WarehouseId = warehouse.Id;
        entity.CounterWarehouseId = type.IsTransfer ? dto.CounterWarehouseId : null;
        entity.PartyId = dto.PartyId is > 0 ? dto.PartyId : null;
        entity.Date = dto.Date == default ? DateTime.Now : dto.Date;
        entity.RefNumber = NullIfEmpty(dto.RefNumber);
        entity.Description = NullIfEmpty(dto.Description);

        // ---------- سطرها ----------
        var current = entity.Lines.ToList();
        foreach (var old in current.Where(c => lines.All(l => l.Id != c.Id)))
            _db.InvDocLines.Remove(old);

        var rowNo = 1;
        foreach (var l in lines)
        {
            var row = l.Id != 0 ? current.FirstOrDefault(c => c.Id == l.Id) : null;
            if (row is null)
            {
                row = new Db.InvDocLine { DocId = entity.Id };
                entity.Lines.Add(row);
            }
            row.RowNo = rowNo++;
            row.ProductId = l.ProductId;
            row.Quantity = l.Quantity;
            row.UnitPrice = l.UnitPrice;
            row.Discount = l.Discount;
            row.IsVatIncluded = l.IsVatIncluded;
            row.VatRate = l.VatRate;
            row.VatAmount = l.VatAmount;
            row.BatchNo = NullIfEmpty(l.BatchNo);
            row.SerialNo = NullIfEmpty(l.SerialNo);
            row.ExpiryDate = l.ExpiryDate;
            row.Description = NullIfEmpty(l.Description);
        }

        entity.TotalQuantity = lines.Sum(l => l.Quantity);
        entity.TotalValue = lines.Sum(l => l.Amount);

        await _db.SaveChangesAsync();

        // اگر سند قطعی ویرایش شد، کاردکس همه‌ی زوج‌های درگیر (قبل و بعد) بازسازی می‌شود
        if (entity.Status == InvDocStatus.Confirmed)
        {
            foreach (var pair in await CollectAffectedAsync(entity)) affected.Add(pair);
            await ValidateStockAsync(entity);
            await RebuildManyAsync(affected);
        }

        return (await GetDocAsync(entity.Id))!;
    }

    public async Task DeleteDocAsync(int id)
    {
        var entity = await _db.InvDocs.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id)
                     ?? throw new InvalidOperationException("سند یافت نشد.");

        if (entity.Status == InvDocStatus.Confirmed)
            throw new InvalidOperationException("سند قطعی قابل حذف نیست؛ ابتدا آن را به پیش‌نویس برگردانید یا ابطال کنید.");

        var affected = await CollectAffectedAsync(entity);

        _db.InvDocLines.RemoveRange(entity.Lines);
        _db.InvDocs.Remove(entity);
        await _db.SaveChangesAsync();

        await RebuildManyAsync(affected);
    }

    public async Task<InvDoc> ConfirmDocAsync(int id, string? user)
    {
        var entity = await _db.InvDocs.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id)
                     ?? throw new InvalidOperationException("سند یافت نشد.");

        if (entity.Status == InvDocStatus.Confirmed)
            throw new InvalidOperationException("این سند قبلاً قطعی شده است.");
        if (entity.Status == InvDocStatus.Cancelled)
            throw new InvalidOperationException("سند ابطال‌شده قابل قطعی‌سازی نیست.");
        if (entity.Lines.Count == 0)
            throw new InvalidOperationException("سند بدون سطر کالا قابل قطعی‌سازی نیست.");

        entity.Status = InvDocStatus.Confirmed;
        entity.ConfirmedBy = user;
        entity.ConfirmedAt = DateTime.Now;
        await _db.SaveChangesAsync();

        try
        {
            await ValidateStockAsync(entity);
            await RebuildManyAsync(await CollectAffectedAsync(entity));
        }
        catch
        {
            entity.Status = InvDocStatus.Draft;
            entity.ConfirmedBy = null;
            entity.ConfirmedAt = null;
            await _db.SaveChangesAsync();
            throw;
        }

        return (await GetDocAsync(entity.Id))!;
    }

    public async Task<InvDoc> UnconfirmDocAsync(int id, string? user)
    {
        var entity = await _db.InvDocs.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id)
                     ?? throw new InvalidOperationException("سند یافت نشد.");

        if (entity.Status != InvDocStatus.Confirmed)
            throw new InvalidOperationException("فقط سند قطعی به پیش‌نویس برمی‌گردد.");

        var affected = await CollectAffectedAsync(entity);

        entity.Status = InvDocStatus.Draft;
        entity.ConfirmedBy = null;
        entity.ConfirmedAt = null;
        await _db.SaveChangesAsync();

        await RebuildManyAsync(affected);
        return (await GetDocAsync(entity.Id))!;
    }

    public async Task<InvDoc> CancelDocAsync(int id, string? user)
    {
        var entity = await _db.InvDocs.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id)
                     ?? throw new InvalidOperationException("سند یافت نشد.");

        if (entity.Status == InvDocStatus.Cancelled)
            throw new InvalidOperationException("این سند قبلاً ابطال شده است.");

        var affected = await CollectAffectedAsync(entity);

        entity.Status = InvDocStatus.Cancelled;
        entity.ConfirmedBy = null;
        entity.ConfirmedAt = null;
        await _db.SaveChangesAsync();

        await RebuildManyAsync(affected);
        return (await GetDocAsync(entity.Id))!;
    }

    private InvDoc MapDoc(Db.InvDoc d, Dictionary<int, Db.InvDocType> types,
        Dictionary<int, string> whNames, Dictionary<int, string> partyNames, int lineCount)
    {
        types.TryGetValue(d.DocTypeId, out var t);
        return new InvDoc
        {
            Id = d.Id,
            Number = d.Number,
            DocTypeId = d.DocTypeId,
            DocTypeName = t?.Name ?? "—",
            DocTypeColor = t?.Color,
            DocTypeIcon = t?.Icon,
            Nature = t?.Nature ?? StockNature.Increase,
            IsTransfer = t?.IsTransfer ?? false,
            WarehouseId = d.WarehouseId,
            WarehouseName = whNames.TryGetValue(d.WarehouseId, out var wn) ? wn : null,
            CounterWarehouseId = d.CounterWarehouseId,
            CounterWarehouseName = d.CounterWarehouseId is > 0 && whNames.TryGetValue(d.CounterWarehouseId.Value, out var cwn) ? cwn : null,
            PartyId = d.PartyId,
            PartyName = d.PartyId is > 0 && partyNames.TryGetValue(d.PartyId.Value, out var pn) ? pn : null,
            Date = d.Date,
            RefNumber = d.RefNumber,
            Description = d.Description,
            Status = d.Status,
            TotalQuantity = d.TotalQuantity,
            TotalValue = d.TotalValue,
            LineCount = lineCount,
            CreatedBy = d.CreatedBy,
            CreatedAt = d.CreatedAt,
            ConfirmedBy = d.ConfirmedBy,
            ConfirmedAt = d.ConfirmedAt
        };
    }

    private async Task<string> NextDocNumberAsync(Db.InvDocType type)
    {
        var prefix = string.IsNullOrWhiteSpace(type.NumberPrefix) ? type.Code : type.NumberPrefix!;
        var year = PersianDate.FromGregorian(DateTime.Now).Year % 100;
        var head = $"{prefix}-{year:00}-";

        var numbers = await _db.InvDocs.Where(d => d.Number.StartsWith(head))
            .Select(d => d.Number).ToListAsync();

        var max = 0;
        foreach (var n in numbers)
        {
            var tail = n[head.Length..];
            if (int.TryParse(tail, out var v) && v > max) max = v;
        }
        return $"{head}{max + 1:0000}";
    }

    // =====================================================================
    //  موجودی اولیهٔ کالای تازه (تعداد اولیهٔ فرم تعریف کالا)
    // =====================================================================

    /// <summary>
    /// ثبت «تعداد اولیه» کالای تازه به‌صورت یک سند «رسید موجودی اول دوره» قطعی.
    /// از مسیر سند استفاده می‌شود (نه نوشتن مستقیم در جدول مانده) تا کاردکس،
    /// بهای تمام‌شده و ماندهٔ قدیمی همگی یک‌جا به‌روز شوند.
    /// انبار: انبار پیش‌فرض کالا، وگرنه انبار پیش‌فرض سیستم، وگرنه اولین انبار فعال.
    /// </summary>
    private async Task ApplyOpeningStockAsync(Db.Product product, decimal quantity)
    {
        if (product.IsService)
            throw new InvalidOperationException("خدمات موجودی انبار ندارد؛ «تعداد اولیه» فقط برای کالا معنا دارد.");

        var unitRule = await _db.MeasureUnits.AsNoTracking()
            .Where(u => u.CompanyId == product.CompanyId && u.Name == product.Unit)
            .Select(u => (bool?)u.AllowsFractionalQuantity).ToListAsync();
        var allowsFraction = unitRule.Count == 1
            ? unitRule[0] : ShopQuantityRules.DefaultAllowsFraction(product.Unit);
        if (allowsFraction == false && !ShopQuantityRules.IsWhole(quantity))
            throw new InvalidOperationException(
                $"واحد «{product.Unit}» فقط مقدار صحیح می‌پذیرد؛ تعداد اولیه نمی‌تواند اعشاری باشد.");
        if (quantity != decimal.Round(quantity, 3))
            throw new InvalidOperationException("تعداد اولیه حداکثر تا سه رقم اعشار قابل ثبت است.");

        var warehouseId = product.WarehouseId
            ?? (await _db.Warehouses.AsNoTracking().Where(w => w.IsDefault).OrderBy(w => w.Id)
                .Select(w => (int?)w.Id).FirstOrDefaultAsync())
            ?? (await _db.Warehouses.AsNoTracking().Where(w => w.IsActive).OrderBy(w => w.Id)
                .Select(w => (int?)w.Id).FirstOrDefaultAsync())
            ?? (await _db.Warehouses.AsNoTracking().OrderBy(w => w.Id)
                .Select(w => (int?)w.Id).FirstOrDefaultAsync())
            ?? throw new InvalidOperationException(
                "برای ثبت تعداد اولیه، ابتدا حداقل یک انبار تعریف کنید یا انبار پیش‌فرض کالا را انتخاب کنید.");

        // نوع سند سیستمیِ موجودی اول دوره (در نصب‌های قدیمی هم اگر نبود ساخته می‌شود).
        var docType = await _db.InvDocTypes.FirstOrDefaultAsync(t => t.Code == "RC-OPEN")
            ?? await _db.InvDocTypes.FirstOrDefaultAsync(
                t => t.Nature == StockNature.Increase && t.NumberPrefix == "RCO");
        if (docType is null)
        {
            docType = new Db.InvDocType
            {
                Code = "RC-OPEN", Name = "رسید موجودی اول دوره", Nature = StockNature.Increase,
                RequiresPrice = false, NumberPrefix = "RCO", Color = "success",
                Icon = "bi-box-arrow-in-down", SortOrder = 1
            };
            _db.InvDocTypes.Add(docType);
            await _db.SaveChangesAsync();
        }

        var doc = new Db.InvDoc
        {
            DocTypeId = docType.Id,
            WarehouseId = warehouseId,
            Date = DateTime.Now,
            Number = await NextDocNumberAsync(docType),
            Description = $"موجودی اولیه هنگام تعریف کالا — {product.Code} {product.Name}".Trim(),
            Status = InvDocStatus.Confirmed,
            CreatedBy = _db.CurrentUserName,
            CreatedAt = DateTime.Now,
            ConfirmedBy = _db.CurrentUserName,
            ConfirmedAt = DateTime.Now
        };
        doc.Lines.Add(new Db.InvDocLine
        {
            RowNo = 1,
            ProductId = product.Id,
            Quantity = quantity,
            UnitPrice = product.PurchasePrice,
            Description = "موجودی اولیه کالا"
        });
        doc.TotalQuantity = quantity;
        doc.TotalValue = quantity * product.PurchasePrice;

        _db.InvDocs.Add(doc);
        await _db.SaveChangesAsync();

        await RebuildManyAsync(new[] { (product.Id, warehouseId) }.ToList());
    }

    // =====================================================================
    //  موتور موجودی و قیمت‌گذاری (کاردکس)
    // =====================================================================

    /// <summary>زوج‌های (کالا، انبار) که این سند رویشان اثر دارد.</summary>
    private async Task<HashSet<(int ProductId, int WarehouseId)>> CollectAffectedAsync(Db.InvDoc doc)
    {
        var set = new HashSet<(int, int)>();
        var lines = doc.Lines.Count > 0
            ? doc.Lines.ToList()
            : await _db.InvDocLines.Where(l => l.DocId == doc.Id).ToListAsync();

        foreach (var l in lines)
        {
            set.Add((l.ProductId, doc.WarehouseId));
            if (doc.CounterWarehouseId is > 0) set.Add((l.ProductId, doc.CounterWarehouseId.Value));
        }
        return set;
    }

    private async Task RebuildManyAsync(IEnumerable<(int ProductId, int WarehouseId)> pairs)
    {
        // انبار مبدأ پیش از مقصد بازسازی می‌شود تا بهای انتقال درست منتقل شود
        foreach (var pair in pairs.Distinct().OrderBy(p => p.ProductId).ThenBy(p => p.WarehouseId))
            await RebuildLedgerAsync(pair.ProductId, pair.WarehouseId);

        // اسناد انتقال: بار دوم برای انتقال بهای تمام‌شده مبدأ به مقصد
        foreach (var pair in pairs.Distinct().OrderBy(p => p.ProductId).ThenBy(p => p.WarehouseId))
            await RebuildLedgerAsync(pair.ProductId, pair.WarehouseId);

        await _db.SaveChangesAsync();
    }

    /// <summary>
    /// بازسازی کامل دفتر کاردکس یک کالا در یک انبار بر اساس همه‌ی اسناد قطعی —
    /// با روش قیمت‌گذاری موثر آن کالا (میانگین / FIFO / LIFO).
    /// </summary>
    private async Task RebuildLedgerAsync(int productId, int warehouseId)
    {
        var method = await GetEffectiveMethodAsync(productId, warehouseId);

        var old = await _db.InvLedger.Where(e => e.ProductId == productId && e.WarehouseId == warehouseId).ToListAsync();
        _db.InvLedger.RemoveRange(old);

        var docs = await _db.InvDocs.Include(d => d.Lines)
            .Where(d => d.Status == InvDocStatus.Confirmed
                        && (d.WarehouseId == warehouseId || d.CounterWarehouseId == warehouseId)
                        && d.Lines.Any(l => l.ProductId == productId))
            .OrderBy(d => d.Date).ThenBy(d => d.Id)
            .ToListAsync();

        var typeIds = docs.Select(d => d.DocTypeId).Distinct().ToList();
        var types = await _db.InvDocTypes.Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id);

        var product = await _db.Products.FindAsync(productId);
        var fallbackCost = product?.PurchasePrice ?? 0;

        // لایه‌های موجودی (برای FIFO/LIFO)
        var layers = new List<(decimal Qty, decimal Cost)>();
        decimal balQty = 0, balValue = 0;
        var seq = 0;

        foreach (var doc in docs)
        {
            if (!types.TryGetValue(doc.DocTypeId, out var type)) continue;

            var isSource = doc.WarehouseId == warehouseId;
            var isDestination = doc.CounterWarehouseId == warehouseId;

            foreach (var line in doc.Lines.Where(l => l.ProductId == productId).OrderBy(l => l.RowNo).ThenBy(l => l.Id))
            {
                var entry = new Db.InvLedgerEntry
                {
                    ProductId = productId,
                    WarehouseId = warehouseId,
                    Date = doc.Date,
                    DocId = doc.Id,
                    DocLineId = line.Id,
                    DocTypeId = doc.DocTypeId,
                    Nature = type.Nature,
                    Number = doc.Number,
                    Description = line.Description ?? doc.Description,
                    Seq = ++seq
                };

                var incoming = (type.Nature == StockNature.Increase && isSource)
                               || (type.IsTransfer && isDestination);
                var outgoing = (type.Nature == StockNature.Decrease && isSource)
                               || (type.IsTransfer && isSource);

                if (incoming)
                {
                    var unitCost = type.IsTransfer && isDestination
                        ? (line.OutCost ?? (line.UnitPrice > 0 ? line.UnitPrice : fallbackCost))
                        : (line.UnitPrice > 0 ? line.UnitPrice : (balQty > 0 ? balValue / balQty : fallbackCost));

                    var value = line.Quantity * unitCost;
                    layers.Add((line.Quantity, unitCost));
                    balQty += line.Quantity;
                    balValue += value;

                    entry.QtyIn = line.Quantity;
                    entry.UnitCost = unitCost;
                    entry.ValueIn = value;
                    entry.RemainingQty = line.Quantity;
                }
                else if (outgoing)
                {
                    var outValue = ConsumeLayers(layers, line.Quantity, method, balQty, balValue, fallbackCost);
                    var unitCost = line.Quantity != 0 ? outValue / line.Quantity : 0;

                    balQty -= line.Quantity;
                    balValue -= outValue;
                    if (balQty == 0) balValue = 0;

                    entry.QtyOut = line.Quantity;
                    entry.UnitCost = unitCost;
                    entry.ValueOut = outValue;

                    // بهای خروج روی سطر ذخیره می‌شود (برای اسناد انتقال و گزارش‌های ریالی)
                    if (isSource)
                    {
                        var dbLine = await _db.InvDocLines.FindAsync(line.Id);
                        if (dbLine is not null) dbLine.OutCost = unitCost;
                    }
                }
                else
                {
                    // ماهیت خنثی بدون انتقال — فقط یادداشت در کاردکس، بدون اثر بر مانده
                    entry.UnitCost = line.UnitPrice;
                }

                entry.BalanceQty = balQty;
                entry.BalanceValue = balValue;
                _db.InvLedger.Add(entry);
            }
        }

        // ---------- مانده انبارداری ----------
        var stock = await _db.InvStocks.FirstOrDefaultAsync(s => s.ProductId == productId && s.WarehouseId == warehouseId);
        if (stock is null && balQty == 0 && balValue == 0)
        {
            await _db.SaveChangesAsync();
            await SyncLegacyStockAsync(productId, warehouseId, 0);
            return;
        }
        if (stock is null)
        {
            stock = new Db.InvStock { ProductId = productId, WarehouseId = warehouseId };
            _db.InvStocks.Add(stock);
        }
        stock.Quantity = balQty;
        stock.Value = balValue;
        stock.AvgCost = balQty != 0 ? balValue / balQty : 0;
        stock.UpdatedAt = DateTime.Now;

        await _db.SaveChangesAsync();
        await SyncLegacyStockAsync(productId, warehouseId, balQty);
    }

    /// <summary>مصرف لایه‌های موجودی بر اساس روش قیمت‌گذاری و برگرداندن بهای تمام‌شده خروج.</summary>
    private static decimal ConsumeLayers(List<(decimal Qty, decimal Cost)> layers, decimal qty,
        ValuationMethod method, decimal balQty, decimal balValue, decimal fallbackCost)
    {
        if (qty <= 0) return 0;

        if (method == ValuationMethod.Average)
        {
            var avg = balQty > 0 ? balValue / balQty : (layers.Count > 0 ? layers[^1].Cost : fallbackCost);
            if (avg == 0) avg = fallbackCost;

            // لایه‌ها هم به‌روز می‌شوند تا مانده‌ی مقداری درست بماند
            var rem = qty;
            while (rem > 0 && layers.Count > 0)
            {
                var first = layers[0];
                if (first.Qty <= rem) { rem -= first.Qty; layers.RemoveAt(0); }
                else { layers[0] = (first.Qty - rem, first.Cost); rem = 0; }
            }
            return qty * avg;
        }

        decimal value = 0, remaining = qty;
        while (remaining > 0 && layers.Count > 0)
        {
            var index = method == ValuationMethod.Fifo ? 0 : layers.Count - 1;
            var layer = layers[index];

            var take = Math.Min(layer.Qty, remaining);
            value += take * layer.Cost;
            remaining -= take;

            if (layer.Qty - take <= 0) layers.RemoveAt(index);
            else layers[index] = (layer.Qty - take, layer.Cost);
        }

        // خروج بیش از موجودی (اگر مجاز باشد) با آخرین بها یا بهای پیش‌فرض
        if (remaining > 0)
        {
            var cost = balQty > 0 ? balValue / balQty : fallbackCost;
            value += remaining * cost;
        }
        return value;
    }

    /// <summary>روش قیمت‌گذاری موثر: ۱) کالا ← ۲) گروه کالا (و والدها) ← ۳) انبار ← ۴) تنظیمات کلی.</summary>
    private async Task<ValuationMethod> GetEffectiveMethodAsync(int productId, int? warehouseId = null)
    {
        var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId);
        // اولویت ۱: کالا
        if (product?.Valuation is not null) return product.Valuation.Value;

        // اولویت ۲: گروه کالا
        if (product?.CategoryId is > 0)
        {
            var chain = await CategoryChainAsync(product.CategoryId.Value);
            var cats = await _db.ProductCategories.AsNoTracking()
                .Where(c => chain.Contains(c.Id)).ToDictionaryAsync(c => c.Id);
            foreach (var id in chain)
                if (cats.TryGetValue(id, out var c) && c.Valuation is not null)
                    return c.Valuation.Value;
        }

        // اولویت ۳: انبار
        var whId = warehouseId ?? product?.WarehouseId;
        if (whId is > 0)
        {
            var wh = await _db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == whId.Value);
            if (wh?.Valuation is not null)
                return wh.Valuation.Value;
        }

        // اولویت ۴: تنظیمات کلی
        return await GetSettingsMethodAsync();
    }

    private async Task<ValuationMethod> GetSettingsMethodAsync()
    {
        var s = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync();
        return (s?.CostingMethod ?? "Average").ToUpperInvariant() switch
        {
            "FIFO" => ValuationMethod.Fifo,
            "LIFO" => ValuationMethod.Lifo,
            _ => ValuationMethod.Average
        };
    }

    /// <summary>بررسی منفی نشدن موجودی هنگام قطعی‌سازی سند.</summary>
    private async Task ValidateStockAsync(Db.InvDoc doc)
    {
        var type = await _db.InvDocTypes.FindAsync(doc.DocTypeId);
        if (type is null) return;

        var takesOut = type.Nature == StockNature.Decrease || type.IsTransfer;
        if (!takesOut) return;

        var settings = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync();
        var warehouse = await _db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == doc.WarehouseId);
        if ((settings?.AllowNegativeStock ?? false) || (warehouse?.AllowNegative ?? false)) return;

        var lines = doc.Lines.Count > 0 ? doc.Lines.ToList()
            : await _db.InvDocLines.Where(l => l.DocId == doc.Id).ToListAsync();

        foreach (var g in lines.GroupBy(l => l.ProductId))
        {
            var need = g.Sum(l => l.Quantity);

            // موجودی بدون احتساب همین سند.
            // SQLite جمعِ decimal را در SQL پشتیبانی نمی‌کند؛ روی SQLite مقدارها خوانده و در حافظه جمع می‌شوند
            // (همان الگویی که در همین فایل برای بهای تمام‌شده هم به‌کار رفته است).
            decimal balance;
            var ledgerQ = _db.InvLedger
                .Where(e => e.ProductId == g.Key && e.WarehouseId == doc.WarehouseId && e.DocId != doc.Id);
            if (_db.Database.IsSqlite())
            {
                var rows = await ledgerQ.Select(e => new { e.QtyIn, e.QtyOut }).ToListAsync();
                balance = rows.Sum(x => x.QtyIn - x.QtyOut);
            }
            else
            {
                balance = await ledgerQ.SumAsync(e => (decimal?)(e.QtyIn - e.QtyOut)) ?? 0;
            }

            if (need > balance)
            {
                var p = await _db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == g.Key);
                throw new InvalidOperationException(
                    $"موجودی کالای «{p?.Name}» در انبار «{warehouse?.Name}» کافی نیست. " +
                    $"موجودی: {balance:0.###} — درخواستی: {need:0.###}");
            }
        }
    }

    /// <summary>
    /// همگام‌سازی مانده با جدول قدیمی Stocks تا صفحات قبلی (نقطه سفارش، داشبورد، فروش)
    /// اثر اسناد انبارداری را ببینند: مانده = گردش اسناد خرید/فروش + گردش اسناد انبار.
    /// </summary>
    private async Task SyncLegacyStockAsync(int productId, int warehouseId, decimal invQty)
    {
        var legacyQty = await LegacyQuantityAsync(productId, warehouseId);
        var total = legacyQty + invQty;

        var stock = await _db.Stocks.FirstOrDefaultAsync(s => s.ProductId == productId && s.WarehouseId == warehouseId);
        if (stock is null)
        {
            if (total == 0) return;
            stock = new Db.Stock { ProductId = productId, WarehouseId = warehouseId };
            _db.Stocks.Add(stock);
        }
        stock.Quantity = total;

        var inv = await _db.InvStocks.AsNoTracking()
            .FirstOrDefaultAsync(s => s.ProductId == productId && s.WarehouseId == warehouseId);
        if (inv is not null && inv.AvgCost > 0) stock.AvgCost = inv.AvgCost;

        await _db.SaveChangesAsync();
    }

    /// <summary>مانده حاصل از اسناد قدیمی خرید/فروش/اصلاح.</summary>
    private async Task<decimal> LegacyQuantityAsync(int productId, int warehouseId)
    {
        var txns = await _db.Transactions.Include(t => t.Lines)
            .Where(t => t.WarehouseId == warehouseId && t.Lines.Any(l => l.ProductId == productId))
            .ToListAsync();
        txns = await ShopStockChronology.OrderForReplayAsync(_db, txns);

        decimal qty = 0;
        foreach (var t in txns)
            foreach (var l in t.Lines.Where(l => l.ProductId == productId && !l.NonStockReturn))
                qty = t.Type switch
                {
                    TransactionType.Purchase => qty + l.Quantity,
                    TransactionType.SaleReturn or TransactionType.ScrapReturn => qty + l.Quantity,
                    TransactionType.Sale or TransactionType.PurchaseReturn or TransactionType.WarrantyOut or TransactionType.Scrap => qty - l.Quantity,
                    _ => l.Quantity
                };
        return qty;
    }

    // =====================================================================
    //  کاردکس و موجودی
    // =====================================================================

    /// <summary>
    /// کاردکس مقداری و ریالی یک کالا — از «هر دو» منبع گردش انبار:
    /// <list type="bullet">
    ///   <item><c>InvLedger</c> — دفتر ماژول انبارداری (اسناد قطعی رسید/حواله/انتقال/انبارگردانی).</item>
    ///   <item><c>Transactions</c> — گردش سامانهٔ فروشگاهی (فاکتور خرید/فروش/برگشت/موجودی اول دوره).</item>
    /// </list>
    /// <para>
    /// پیش‌تر فقط <c>InvLedger</c> خوانده می‌شد؛ در نصب‌های فروشگاهی که خرید و فروش از
    /// مسیر «سفارش‌ها» ثبت می‌شود، دفتر انبارداری خالی می‌ماند و گزارش با همهٔ کارت‌های
    /// صفر و پیام «گردشی ثبت نشده» باز می‌شد. حالا هر دو منبع در یک خط زمانی ادغام
    /// می‌شوند و ماندهٔ مقداری/ریالی به‌ترتیب رخداد بازپخش می‌شود؛ «موجودی اول دوره» و
    /// «تعدیل» مقدار را «تنظیم» می‌کنند (نه افزایش/کاهش) و بهای واحدشان میانگین فعلی است،
    /// پس ارزش دفتری هرگز از مقدار صفر جدا نمی‌شود.
    /// </para>
    /// </summary>
    public async Task<InvKardexResult> GetKardexAsync(int productId, int? warehouseId, DateTime? from, DateTime? to,
        Paging.Request? pagination = null)
    {
        DateRangeFilter.EnsureValid(from, to);
        var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId)
                      ?? throw new InvalidOperationException("کالا یافت نشد.");

        var method = await GetEffectiveMethodAsync(productId, warehouseId);

        // ---------- ۱) جمع‌آوری رخدادهای هر دو منبع (بدون بازه؛ بازه فقط برای نمایش) ----------
        var events = new List<KardexEvent>();

        var ledgerQuery = _db.InvLedger.AsNoTracking().Where(e => e.ProductId == productId);
        if (warehouseId is > 0) ledgerQuery = ledgerQuery.Where(e => e.WarehouseId == warehouseId);
        var ledgerRows = await ledgerQuery
            .Select(e => new
            {
                e.Id, e.Date, e.DocId, e.DocTypeId, e.Number, e.Description, e.Nature,
                e.QtyIn, e.QtyOut, e.UnitCost, e.ValueIn, e.ValueOut, e.WarehouseId
            })
            .ToListAsync();

        var ledgerTypeIds = ledgerRows.Select(e => e.DocTypeId).Distinct().ToList();
        var ledgerTypes = ledgerTypeIds.Count == 0
            ? new Dictionary<int, Db.InvDocType>()
            : await _db.InvDocTypes.AsNoTracking().Where(t => ledgerTypeIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id);

        var ledgerDocIds = ledgerRows.Select(e => e.DocId).Distinct().ToList();
        var ledgerDocParties = ledgerDocIds.Count == 0
            ? new Dictionary<int, int?>()
            : await _db.InvDocs.AsNoTracking().Where(d => ledgerDocIds.Contains(d.Id))
                .Select(d => new { d.Id, d.PartyId }).ToDictionaryAsync(d => d.Id, d => d.PartyId);

        foreach (var e in ledgerRows)
        {
            ledgerTypes.TryGetValue(e.DocTypeId, out var type);
            ledgerDocParties.TryGetValue(e.DocId, out var partyId);
            events.Add(new KardexEvent
            {
                Source = 1,
                SortId = e.Id,
                Date = e.Date,
                SortDate = e.Date,
                DocId = e.DocId,
                Number = e.Number,
                DocTypeName = type?.Name ?? "—",
                Nature = e.Nature,
                WarehouseId = e.WarehouseId,
                PartyId = partyId,
                Description = e.Description,
                InQty = e.QtyIn,
                OutQty = e.QtyOut,
                InUnitCost = e.QtyIn > 0 ? e.UnitCost : 0,
                OutUnitCost = e.QtyOut > 0 ? e.UnitCost : 0,
                InValue = e.ValueIn,
                OutValue = e.ValueOut
            });
        }

        // گردش سامانهٔ فروشگاهی. موجودی اول دوره/تعدیل «تنظیم» هستند و در بازپخش
        // به‌صورت رسیدن به مقدار هدف (یا صفر) رفتار می‌کنند.
        var txnQuery = _db.Transactions.AsNoTracking()
            .Where(t => t.Lines.Any(l => l.ProductId == productId));
        if (warehouseId is > 0) txnQuery = txnQuery.Where(t => t.WarehouseId == warehouseId);
        var txns = await txnQuery
            .Select(t => new
            {
                t.Id, t.Date, t.CreatedAt, t.ReturnOfOrderId, t.Type, t.Number, t.Description, t.PartyId, t.WarehouseId,
                Lines = t.Lines.Where(l => l.ProductId == productId && !l.NonStockReturn)
                    .Select(l => new { l.Id, l.Quantity, l.Price, l.UnitCostSnapshot, l.Description }).ToList()
            })
            .ToListAsync();

        var transactionDates = txns.ToDictionary(t => t.Id, t => t.Date);
        var dedicatedReturnIds = txns.Where(t => t.Type == TransactionType.SaleReturn && !t.ReturnOfOrderId.HasValue)
            .Select(t => t.Id).ToList();
        var dedicatedSourceDates = new Dictionary<int, DateTime>();
        if (dedicatedReturnIds.Count > 0)
        {
            var charged = await _db.SaleChequeReturns.AsNoTracking()
                .Where(r => dedicatedReturnIds.Contains(r.ReturnTransactionId))
                .Select(r => new { r.ReturnTransactionId, r.SaleTransaction.Date }).ToListAsync();
            foreach (var r in charged) dedicatedSourceDates[r.ReturnTransactionId] = r.Date;
            var cancelled = await _db.SaleChequeCancellations.AsNoTracking()
                .Where(c => c.ReturnTransactionId.HasValue && dedicatedReturnIds.Contains(c.ReturnTransactionId.Value))
                .Select(c => new { ReturnTransactionId = c.ReturnTransactionId!.Value, c.SaleTransaction.Date }).ToListAsync();
            foreach (var c in cancelled) dedicatedSourceDates[c.ReturnTransactionId] = c.Date;
        }

        foreach (var t in txns)
        {
            DateTime? sourceDate = null;
            if (t.ReturnOfOrderId is int sourceId && transactionDates.TryGetValue(sourceId, out var sourceAt)) sourceDate = sourceAt;
            else if (dedicatedSourceDates.TryGetValue(t.Id, out var dedicatedAt)) sourceDate = dedicatedAt;
            var chronology = ShopStockChronology.Resolve(t.Date, t.CreatedAt, sourceDate);
            foreach (var l in t.Lines)
            {
                // قیمت واحد: بهای قفل‌شده (تعمیر/گارانتی/برگشت) وگرنه قیمت سطر سند.
                var unitCost = l.UnitCostSnapshot ?? l.Price;
                var ev = new KardexEvent
                {
                    Source = 0,
                    SortId = l.Id,
                    Date = chronology.DisplayDate,
                    SortDate = chronology.SortDate,
                    DocId = t.Id,
                    Number = t.Number,
                    DocTypeName = TransactionTypeTitle(t.Type),
                    WarehouseId = t.WarehouseId,
                    PartyId = t.PartyId,
                    Description = string.IsNullOrWhiteSpace(t.Description) ? l.Description : t.Description,
                    InUnitCost = unitCost,
                    OutUnitCost = unitCost,
                    DocTypeId = 0
                };
                switch (t.Type)
                {
                    case TransactionType.Purchase:
                    case TransactionType.SaleReturn:
                    case TransactionType.ScrapReturn:
                        ev.Nature = StockNature.Increase;
                        ev.InQty = l.Quantity;
                        ev.InValue = l.Quantity * unitCost;
                        break;
                    case TransactionType.Sale:
                    case TransactionType.PurchaseReturn:
                    case TransactionType.WarrantyOut:
                    case TransactionType.Scrap:
                        ev.Nature = StockNature.Decrease;
                        ev.OutQty = l.Quantity;
                        ev.OutValue = l.Quantity * unitCost;
                        break;
                    default:
                        // Initial / Adjustment — تنظیم موجودی به مقدار سطر.
                        ev.Nature = StockNature.Neutral;
                        ev.ResetQty = l.Quantity;
                        break;
                }
                events.Add(ev);
            }
        }

        // ---------- ۲) نام‌های نمایشی (انبار / طرف‌حساب) ----------
        var whIds = events.Select(e => e.WarehouseId).Distinct().ToList();
        if (warehouseId is > 0 && !whIds.Contains(warehouseId.Value)) whIds.Add(warehouseId.Value);
        var whNames = whIds.Count == 0
            ? new Dictionary<int, string>()
            : await _db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id))
                .ToDictionaryAsync(w => w.Id, w => w.Name);

        var partyIds = events.Where(e => e.PartyId is > 0).Select(e => e.PartyId!.Value).Distinct().ToList();
        var partyNames = partyIds.Count == 0
            ? new Dictionary<int, string>()
            : await _db.Parties.AsNoTracking().Where(p => partyIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name);

        // ---------- ۳) بازپخش خط زمانی و ساخت ردیف‌ها ----------
        // ترتیب پایدار: تاریخ → منبع → شناسه (ردیف‌های دفتر انبار و سند فروش هرگز قاطی نمی‌شوند).
        var ordered = events
            .OrderBy(e => e.SortDate).ThenBy(e => e.Source).ThenBy(e => e.SortId)
            .ToList();

        var result = new InvKardexResult
        {
            ProductId = product.Id,
            ProductCode = product.Code,
            ProductName = product.Name,
            Unit = product.Unit,
            WarehouseName = warehouseId is > 0 && whNames.TryGetValue(warehouseId.Value, out var wn) ? wn : "همه انبارها",
            Method = method,
            MethodTitle = method switch
            {
                ValuationMethod.Fifo => "اولین صادره از اولین وارده (FIFO)",
                ValuationMethod.Lifo => "اولین صادره از آخرین وارده (LIFO)",
                _ => "میانگین موزون"
            }
        };

        decimal runQty = 0, runValue = 0;
        var fromDay = from?.Date;
        var toDay = to?.Date;
        // ردیف‌های صفحه فقط وقتی لازم می‌شوند که واقعاً صفحه‌بندی درخواست شده باشد.
        var paged = pagination?.IsPaged == true;
        var displayIndex = 0;

        foreach (var e in ordered)
        {
            // ماندهٔ ابتدای بازه: وضعیت ماشین در پایان روز قبل از «از تاریخ».
            var beforeWindow = fromDay.HasValue && e.Date.Date < fromDay.Value;
            var inWindow = (!fromDay.HasValue || e.Date.Date >= fromDay.Value)
                           && (!toDay.HasValue || e.Date.Date <= toDay.Value);

            decimal inQty = 0, outQty = 0, inValue = 0, outValue = 0;
            decimal inUnit = 0, outUnit = 0;

            if (e.ResetQty.HasValue)
            {
                // تنظیم: مقدار به هدف می‌رسد و ارزش با میانگین فعلی هم‌تراز می‌شود.
                var target = e.ResetQty.Value;
                var avg = runQty != 0 ? runValue / runQty : e.InUnitCost;
                var delta = target - runQty;
                if (delta > 0) { inQty = delta; inUnit = avg; inValue = delta * avg; }
                else if (delta < 0) { outQty = -delta; outUnit = avg; outValue = -delta * avg; }
                runQty = target;
                runValue = target != 0 ? target * avg : 0;
            }
            else if (e.InQty != 0)
            {
                inQty = e.InQty;
                inValue = e.InValue != 0 ? e.InValue : e.InQty * e.InUnitCost;
                inUnit = e.InUnitCost != 0 ? e.InUnitCost : (inQty != 0 ? inValue / inQty : 0);
                runQty += inQty;
                runValue += inValue;
            }
            else if (e.OutQty != 0)
            {
                outQty = e.OutQty;
                outValue = e.OutValue != 0 ? e.OutValue : e.OutQty * e.OutUnitCost;
                outUnit = e.OutUnitCost != 0 ? e.OutUnitCost : (outQty != 0 ? outValue / outQty : 0);
                runQty -= outQty;
                runValue -= outValue;
            }
            // ماندهٔ مقداری صفر ⇒ ارزش دفتری هم صفر (هم‌راستا با RebuildLedgerAsync).
            if (runQty == 0) runValue = 0;

            if (beforeWindow)
            {
                result.OpeningQty = runQty;
                result.OpeningValue = runValue;
                continue;
            }
            if (!inWindow) continue;

            result.TotalInQty += inQty;
            result.TotalInValue += inValue;
            result.TotalOutQty += outQty;
            result.TotalOutValue += outValue;

            displayIndex++;
            if (paged && displayIndex <= (pagination!.Skip)) continue;
            if (paged && pagination!.Take is > 0 && result.Rows.Count >= pagination.Take.Value) continue;

            result.Rows.Add(new InvKardexRow
            {
                Date = e.Date,
                DocId = e.DocId,
                Number = e.Number,
                DocTypeName = e.DocTypeName,
                Nature = e.Nature,
                WarehouseName = e.WarehouseId > 0 && whNames.TryGetValue(e.WarehouseId, out var whn) ? whn : null,
                PartyName = e.PartyId is > 0 && partyNames.TryGetValue(e.PartyId.Value, out var pn) ? pn : null,
                Description = e.Description,
                InQty = inQty,
                InPrice = inUnit,
                InValue = inValue,
                OutQty = outQty,
                OutPrice = outUnit,
                OutValue = outValue,
                BalanceQty = runQty,
                BalanceValue = runValue,
                FromWarehouseDoc = e.Source == 1
            });
        }

        if (paged) pagination!.SetTotal(displayIndex);

        // ماندهٔ پایانی = وضعیت ماشین پس از تمام گردش‌ها (مستقل از صفحه).
        result.ClosingQty = runQty;
        result.ClosingValue = runValue;

        return result;
    }

    /// <summary>یک رخداد گردش انبار (از دفتر انبارداری یا از سند سامانهٔ فروشگاهی).</summary>
    private sealed class KardexEvent
    {
        /// <summary>۰ = سند فروشگاهی، ۱ = دفتر انبارداری — فقط برای ترتیب پایدار.</summary>
        public int Source { get; set; }

        /// <summary>
        /// شناسهٔ ردیف مبدأ در منبع خودش. <c>InvLedgerEntry.Id</c> از نوع <c>long</c> است
        /// (دفتر انبار می‌تواند از محدودهٔ int بگذرد) و <c>TransactionLine.Id</c> از نوع int؛
        /// به‌همین‌دلیل نوع مشترک <c>long</c> گرفته شده تا تبدیل ضمنی لازم نباشد.
        /// </summary>
        public long SortId { get; set; }
        public DateTime Date { get; set; }
        public DateTime SortDate { get; set; }
        public int DocId { get; set; }
        public int DocTypeId { get; set; }
        public string Number { get; set; } = "";
        public string DocTypeName { get; set; } = "";
        public StockNature Nature { get; set; }
        public int WarehouseId { get; set; }
        public int? PartyId { get; set; }
        public string? Description { get; set; }

        public decimal InQty { get; set; }
        public decimal OutQty { get; set; }
        public decimal InUnitCost { get; set; }
        public decimal OutUnitCost { get; set; }
        public decimal InValue { get; set; }
        public decimal OutValue { get; set; }

        /// <summary>مقدار هدف برای «موجودی اول دوره» و «تعدیل»؛ در بقیهٔ رخدادها null.</summary>
        public decimal? ResetQty { get; set; }
    }

    private static string TransactionTypeTitle(TransactionType t) => t switch
    {
        TransactionType.Initial => "موجودی اول دوره",
        TransactionType.Purchase => "رسید خرید",
        TransactionType.Sale => "حواله فروش",
        TransactionType.SaleReturn => "برگشت از فروش",
        TransactionType.PurchaseReturn => "برگشت از خرید",
        TransactionType.WarrantyOut => "خروج گارانتی",
        TransactionType.Scrap => "ضایعات",
        TransactionType.ScrapReturn => "برگشت ضایعات",
        TransactionType.Adjustment => "تعدیل موجودی",
        _ => "سند انبار"
    };

    public async Task<PagedResult<InvStockRow>> GetStockAsync(int? warehouseId, int? categoryId, string? search,
        bool belowOnly, int page, int pageSize)
    {
        var stocks = _db.InvStocks.AsNoTracking().AsQueryable();
        if (warehouseId is > 0) stocks = stocks.Where(s => s.WarehouseId == warehouseId);
        var products = _db.Products.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            products = products.Where(p => p.Name.Contains(term) || p.Code.Contains(term)
                || (p.Barcode != null && p.Barcode.Contains(term)));
        }
        if (categoryId is > 0)
        {
            var ids = await DescendantCategoryIdsAsync(categoryId.Value);
            products = products.Where(p => p.CategoryId != null && ids.Contains(p.CategoryId.Value));
        }
        var query = from stock in stocks
                    join product in products on stock.ProductId equals product.Id
                    join warehouse in _db.Warehouses on stock.WarehouseId equals warehouse.Id into warehouses
                    from warehouse in warehouses.DefaultIfEmpty()
                    select new InvStockRow
                    {
                        ProductId = product.Id, ProductCode = product.Code, ProductName = product.Name,
                        Unit = product.Unit, CategoryName = product.Category,
                        WarehouseId = stock.WarehouseId, WarehouseName = warehouse == null ? null : warehouse.Name,
                        Quantity = stock.Quantity, AvgCost = stock.AvgCost, Value = stock.Value,
                        ReorderPoint = product.ReorderPoint
                    };
        if (belowOnly) query = query.Where(r => r.ReorderPoint > 0 && r.Quantity <= r.ReorderPoint);
        page = Math.Max(1, page);
        pageSize = pageSize <= 0 ? 15 : pageSize;
        var total = await query.CountAsync();
        var rows = await query.OrderBy(r => r.ProductName).ThenBy(r => r.ProductId).ThenBy(r => r.WarehouseId)
            .Skip(Paging.Offset(page, pageSize)).Take(pageSize).ToListAsync();
        return new PagedResult<InvStockRow> { Items = rows, TotalCount = total, Page = page, PageSize = pageSize };
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
