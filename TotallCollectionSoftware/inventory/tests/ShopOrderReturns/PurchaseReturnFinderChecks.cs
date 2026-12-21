using Inventory.Api.Services;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Db = Inventory.Api.Data;

internal static class PurchaseReturnFinderChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new Db.AppDbContext(new DbContextOptionsBuilder<Db.AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var svc = new InventoryService(db, NullLogger<InventoryService>.Instance);
        var wh = new Db.Warehouse { Name = "انبار" };
        var party = new Db.Party { Name = "تأمین‌کننده", Type = PartyType.Supplier };
        var product = new Db.Product { Name = "بلبرینگ", Code = "BR-6202", Barcode = "6261000000013", Unit = "عدد" };
        db.AddRange(wh, party, product); await db.SaveChangesAsync();
        var date = new DateTime(2026, 3, 1);
        var old = new Db.Transaction { Type = TransactionType.Purchase, Date = date, Number = "PR-OLD", WarehouseId = wh.Id, PartyId = party.Id, PaymentMethod = PaymentMethod.Cash,
            Lines = new() { new() { ProductId = product.Id, Quantity = 7, Price = 90 } } };
        var recent = new Db.Transaction { Type = TransactionType.Purchase, Date = date.AddDays(1), Number = "PR-NEW", WarehouseId = wh.Id, PartyId = party.Id, PaymentMethod = PaymentMethod.Credit,
            Lines = new() { new() { ProductId = product.Id, Quantity = 10, Price = 100 }, new() { ProductId = product.Id, Quantity = 4, Price = 95 } } };
        var opening = new Db.Transaction { Type = TransactionType.Purchase, Date = date.AddDays(2), Number = "OPEN", Description = "[OPENING:test]", WarehouseId = wh.Id,
            Lines = new() { new() { ProductId = product.Id, Quantity = 5, Price = 1 } } };
        db.AddRange(old, recent, opening); await db.SaveChangesAsync();
        db.Transactions.AddRange(
            new Db.Transaction { Type = TransactionType.PurchaseReturn, Number = "R1", Date = date.AddDays(3), WarehouseId = wh.Id, ReturnOfOrderId = recent.Id,
                Lines = new() { new() { ProductId = product.Id, ReturnOfLineId = recent.Lines[0].Id, Quantity = 2, Price = 100 }, new() { ProductId = product.Id, ReturnOfLineId = recent.Lines[1].Id, Quantity = 4, Price = 95 } } },
            new Db.Transaction { Type = TransactionType.PurchaseReturn, Number = "R2", Date = date.AddDays(4), WarehouseId = wh.Id, ReturnOfOrderId = recent.Id,
                Lines = new() { new() { ProductId = product.Id, ReturnOfLineId = recent.Lines[0].Id, Quantity = 1, Price = 100 } } });
        await db.SaveChangesAsync();
        var products = await svc.SearchPurchaseReturnProductsAsync("۶۲۶۱۰۰۰۰۰۰۰۱۳", 1, 20);
        check(products.TotalCount == 1 && products.Items.Single().Id == product.Id, "product selection searches barcode with Persian digits");
        check((await svc.SearchPurchaseReturnProductsAsync(null, 1, 20)).TotalCount == 0, "unscoped product search requires a search term");

        var otherSupplier = new Db.Party { Name = "تأمین‌کننده دیگر", Type = PartyType.Supplier };
        var customer = new Db.Party { Name = "مشتری", Type = PartyType.Customer };
        var otherProduct = new Db.Product { Name = "تسمه", Code = "BLT-1", Unit = "عدد" };
        var fullyReturnedProduct = new Db.Product { Name = "واشر", Code = "WSH-1", Unit = "عدد" };
        var openingOnlyProduct = new Db.Product { Name = "کالای افتتاحیه", Code = "OPN-ONLY", Unit = "عدد" };
        var soldProduct = new Db.Product { Name = "فیلتر", Code = "FLT-1", Unit = "عدد" };
        db.AddRange(otherSupplier, customer, otherProduct, fullyReturnedProduct, openingOnlyProduct, soldProduct);
        await db.SaveChangesAsync();
        var otherPurchase = new Db.Transaction { Type = TransactionType.Purchase, Date = date, Number = "PR-OTHER", WarehouseId = wh.Id, PartyId = otherSupplier.Id,
            Lines = new() { new() { ProductId = otherProduct.Id, Quantity = 3, Price = 50 } } };
        var exhaustedPurchase = new Db.Transaction { Type = TransactionType.Purchase, Date = date, Number = "PR-EXHAUSTED", WarehouseId = wh.Id, PartyId = party.Id,
            Lines = new() { new() { ProductId = fullyReturnedProduct.Id, Quantity = 2, Price = 10 } } };
        var openingPartyPurchase = new Db.Transaction { Type = TransactionType.Purchase, Date = date, Number = "PR-OPEN-PARTY", Description = "[OPENING:party]", WarehouseId = wh.Id, PartyId = party.Id,
            Lines = new() { new() { ProductId = openingOnlyProduct.Id, Quantity = 5, Price = 1 } } };
        var customerSale = new Db.Transaction { Type = TransactionType.Sale, Date = date, Number = "SL-1", WarehouseId = wh.Id, PartyId = customer.Id,
            Lines = new() { new() { ProductId = soldProduct.Id, Quantity = 4, Price = 80 } } };
        db.AddRange(otherPurchase, exhaustedPurchase, openingPartyPurchase, customerSale);
        await db.SaveChangesAsync();
        db.Transactions.Add(new Db.Transaction { Type = TransactionType.PurchaseReturn, Number = "R-EXHAUSTED", Date = date.AddDays(1), WarehouseId = wh.Id, ReturnOfOrderId = exhaustedPurchase.Id,
            Lines = new() { new() { ProductId = fullyReturnedProduct.Id, ReturnOfLineId = exhaustedPurchase.Lines[0].Id, Quantity = 2, Price = 10 } } });
        await db.SaveChangesAsync();

        var supplierProducts = await svc.SearchPurchaseReturnProductsAsync(null, 1, 20, isSale: false, partyId: party.Id);
        check(supplierProducts.TotalCount == 1 && supplierProducts.Items.Single().Id == product.Id,
            "supplier product list returns only returnable non-opening products bought from that supplier");
        var supplierSearch = await svc.SearchPurchaseReturnProductsAsync("۶۲۶۱۰۰۰۰۰۰۰۱۳", 1, 20, isSale: false, partyId: party.Id);
        check(supplierSearch.TotalCount == 1 && supplierSearch.Items.Single().Id == product.Id,
            "supplier product list filters by Persian barcode digits");
        var supplierMiss = await svc.SearchPurchaseReturnProductsAsync("BLT-1", 1, 20, isSale: false, partyId: party.Id);
        check(supplierMiss.TotalCount == 0, "supplier product list excludes products bought from other suppliers");
        var customerProducts = await svc.SearchPurchaseReturnProductsAsync(null, 1, 20, isSale: true, partyId: customer.Id);
        check(customerProducts.TotalCount == 1 && customerProducts.Items.Single().Id == soldProduct.Id,
            "customer product list returns only returnable products sold to that customer");
        var productLines = await svc.SearchPurchaseReturnLinesAsync(new() { ProductId = product.Id, PartyId = party.Id });
        check(productLines.TotalCount == 2 && productLines.Items.All(x => x.ProductId == product.Id && x.PartyId == party.Id),
            "selecting a supplier product returns its returnable invoice lines");
        var result = await svc.SearchPurchaseReturnLinesAsync(new() { Search = "br-6202", PageSize = 1 });
        check(result.TotalCount == 2 && result.Items.Single().OrderId == recent.Id && result.Items.Single().ReturnedQuantity == 3 && result.Items.Single().RemainingQuantity == 7 && result.Items.Single().Price == 100,
            "purchase finder sorts and pages after aggregating returns per source line");
        var next = await svc.SearchPurchaseReturnLinesAsync(new() { Search = "بلبرینگ", Page = 2, PageSize = 1 });
        check(next.Items.Single().OrderId == old.Id && next.TotalCount == 2, "purchase finder paginates across history");
        var all = await svc.SearchPurchaseReturnLinesAsync(new() { Search = "۶۲۶۱۰۰۰۰۰۰۰۱۳", IncludeFullyReturned = true });
        check(all.TotalCount == 3 && all.Items.Any(x => x.LineId == recent.Lines[1].Id && x.ReturnedQuantity == 4 && x.RemainingQuantity == 0) && all.Items.All(x => x.OrderId != opening.Id),
            "purchase finder accepts Persian barcode digits, excludes openings and optionally shows fully returned lines");
        var filtered = await svc.SearchPurchaseReturnLinesAsync(new() { Search = "بلبرینگ", PartyId = party.Id, WarehouseId = wh.Id, PaymentMethod = PaymentMethod.Credit, From = date.AddDays(1), To = date.AddDays(1), InvoiceNumber = "pr-new" });
        check(filtered.TotalCount == 1 && filtered.Items.Single().OrderId == recent.Id, "purchase finder applies supplier, warehouse, date, payment and invoice filters together");
        check((await svc.SearchPurchaseReturnLinesAsync(new())).TotalCount == 0, "purchase finder requires a product search");
        db.SystemCompanies.AddRange(new Db.SystemCompany { Id = 81, Name = "A" }, new Db.SystemCompany { Id = 82, Name = "B" });
        await db.SaveChangesAsync();
        var scopedParties = new Dictionary<int, int>();
        foreach (var company in new[] { 81, 82 })
        {
            var companyParty = new Db.Party { CompanyId = company, Name = $"Scoped supplier {company}", Type = PartyType.Supplier };
            var companyProduct = new Db.Product { CompanyId = company, Name = "Scoped bearing", Code = "SCOPED" };
            var companyWarehouse = new Db.Warehouse { CompanyId = company, Name = "Scoped warehouse" };
            db.AddRange(companyParty, companyProduct, companyWarehouse); await db.SaveChangesAsync();
            scopedParties[company] = companyParty.Id;
            db.Transactions.Add(new Db.Transaction { CompanyId = company, Type = TransactionType.Purchase, Date = date, Number = $"C-{company}", WarehouseId = companyWarehouse.Id, PartyId = companyParty.Id,
                Lines = new() { new() { CompanyId = company, ProductId = companyProduct.Id, Quantity = 5, Price = 10 } } });
            await db.SaveChangesAsync();
        }
        var http = new DefaultHttpContext(); http.Items["ActiveCompanyId"] = 81;
        await using var scoped = new Db.AppDbContext(new DbContextOptionsBuilder<Db.AppDbContext>().UseSqlite(connection).Options,
            new HttpContextAccessor { HttpContext = http });
        var scopedService = new InventoryService(scoped, NullLogger<InventoryService>.Instance);
        check((await scopedService.SearchPurchaseReturnLinesAsync(new() { Search = "SCOPED" })).Items.Single().OrderNumber == "C-81" &&
              (await scopedService.SearchPurchaseReturnProductsAsync("SCOPED", 1, 20)).TotalCount == 1 &&
              (await scopedService.SearchPurchaseReturnProductsAsync(null, 1, 20, partyId: scopedParties[81])).TotalCount == 1 &&
              (await scopedService.SearchPurchaseReturnProductsAsync(null, 1, 20, partyId: scopedParties[82])).TotalCount == 0,
            "purchase finder scopes products, supplier product lists and lines to active company");
        http.Items["ActiveCompanyId"] = 82;
        check((await scopedService.SearchPurchaseReturnLinesAsync(new() { Search = "SCOPED" })).Items.Single().OrderNumber == "C-82" &&
              (await scopedService.SearchPurchaseReturnProductsAsync(null, 1, 20, partyId: scopedParties[82])).TotalCount == 1 &&
              (await scopedService.SearchPurchaseReturnProductsAsync(null, 1, 20, partyId: scopedParties[81])).TotalCount == 0,
            "purchase finder follows company switches");
    }
}
