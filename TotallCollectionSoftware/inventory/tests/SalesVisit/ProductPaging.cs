using Inventory.Api.Data;
using Inventory.Api.Services.SalesVisit;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

// Run with: dotnet run --project inventory/tests/SalesVisit/ProductPaging.csproj
static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

await using var connection = new SqliteConnection("Data Source=:memory:");
await connection.OpenAsync();
var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
await using var db = new AppDbContext(options);
await db.Database.EnsureCreatedAsync();

var company = new SystemCompany { Name = "Shop" };
var otherCompany = new SystemCompany { Name = "Other" };
db.SystemCompanies.AddRange(company, otherCompany);
await db.SaveChangesAsync();

var warehouse = new Warehouse { Name = "Main", CompanyId = company.Id };
var secondWarehouse = new Warehouse { Name = "Secondary", CompanyId = company.Id };
var otherWarehouse = new Warehouse { Name = "Other", CompanyId = otherCompany.Id };
db.Warehouses.AddRange(warehouse, secondWarehouse, otherWarehouse);
await db.SaveChangesAsync();

var goods = Enumerable.Range(1, 57).Select(i => new Product
{
    Name = $"Item {i:D3}", Code = $"P{i:D3}", Category = i <= 30 ? "A" : "B",
    SalePrice = i * 10, CompanyId = company.Id
}).ToList();
var service = new Product { Name = "Service", Code = "S001", IsService = true, SalePrice = 50, CompanyId = company.Id };
db.Products.AddRange(goods);
db.Products.AddRange(service,
    new Product { Name = "Other warehouse", Code = "W001", WarehouseId = secondWarehouse.Id, CompanyId = company.Id },
    new Product { Name = "Inactive", Code = "I001", IsActive = false, CompanyId = company.Id },
    new Product { Name = "Other company", Code = "C001", CompanyId = otherCompany.Id });
await db.SaveChangesAsync();

db.Stocks.AddRange(goods.Select((p, i) => new Stock
{
    ProductId = p.Id, WarehouseId = warehouse.Id, CompanyId = company.Id,
    Quantity = i % 3 == 0 ? 0 : 5
}));
var discounted = goods[55];
db.ShopSalePrices.AddRange(
    new ShopSalePrice { ProductId = discounted.Id, CompanyId = company.Id,
        EffectiveDate = DateTime.Today.AddDays(-1), Price = 1m },
    new ShopSalePrice { ProductId = discounted.Id, CompanyId = company.Id,
        EffectiveDate = DateTime.Today.AddDays(1), Price = 9999m });
await db.SaveChangesAsync();

var visitor = new VisActor(1, "Visitor", null, "", false, true, false, false, 0m)
    { CompanyId = company.Id };
var svc = new VisOrderService(db, null!, null!, null!, null!, NullLogger<VisOrderService>.Instance);
var first = await svc.ProductsAsync(visitor, warehouse.Id, null, page: 1, take: 20, includeCategories: true);
var second = await svc.ProductsAsync(visitor, warehouse.Id, null, page: 2, take: 20);
var last = await svc.ProductsAsync(visitor, warehouse.Id, null, page: 999, take: 20);
Check(first.TotalCount == 58 && first.Items.Count == 20 && first.PageCount == 3, "first page and full count");
Check(second.Items.Count == 20 && !first.Items.Select(p => p.Id).Intersect(second.Items.Select(p => p.Id)).Any(),
    "second page has distinct products");
Check(last.Page == 3 && last.Items.Count == 18, "out-of-range page clamps to last page");
Check(first.AllCount == 58 && first.CategoryCounts["A"] == 30 && first.CategoryCounts["B"] == 27,
    "all categories counted before paging");

var searched = await svc.ProductsAsync(visitor, warehouse.Id, "P056", take: 5);
Check(searched.TotalCount == 1 && searched.Items.Single().Id == discounted.Id, "search covers later pages");
var lowercaseSearch = await svc.ProductsAsync(visitor, warehouse.Id, "p056", take: 5);
Check(lowercaseSearch.TotalCount == 1 && lowercaseSearch.Items.Single().Id == discounted.Id,
    "code search remains case insensitive across pages");
var category = await svc.ProductsAsync(visitor, warehouse.Id, null, take: 20, category: "B", includeCategories: true);
Check(category.TotalCount == 27 && category.AllCount == 58 && category.Items.All(p => p.Category == "B"),
    "category filter and counts cover the full catalog");
var available = await svc.ProductsAsync(visitor, warehouse.Id, null, take: 20, onlyInStock: true);
Check(available.TotalCount == 39 && available.Items.All(p => p.IsService || p.Stock > 0),
    "stock filter is applied before paging, including services");
var price = await svc.ProductsAsync(visitor, warehouse.Id, null, take: 5, sort: "price-asc");
Check(price.Items[0].Id == discounted.Id && price.Items[0].SalePrice == 1m,
    "sort uses today's effective shop price, not a future or stale price");
var stock = await svc.ProductsAsync(visitor, warehouse.Id, null, take: 5, sort: "stock");
Check(stock.Items.All(p => p.Stock == 5m), "stock sort happens before paging");
var selected = await svc.ProductPricesAsync(visitor, new List<int> { discounted.Id }, warehouse.Id);
Check(selected.Single().SalePrice == 1m && selected.Single().Stock == 5m,
    "off-page selected product has current price and warehouse stock");
var otherVisitor = visitor with { CompanyId = otherCompany.Id };
var other = await svc.ProductsAsync(otherVisitor, otherWarehouse.Id, null, take: 5);
Check(other.TotalCount == 1 && other.Items.Single().Code == "C001", "actor company scope is enforced");

Console.WriteLine("PASS: visitor product paging (SQLite)");
