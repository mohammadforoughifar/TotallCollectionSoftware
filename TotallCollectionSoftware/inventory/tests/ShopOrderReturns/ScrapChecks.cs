using Inventory.Api.Services;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Db = Inventory.Api.Data;

internal static class ScrapChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new Db.AppDbContext(new DbContextOptionsBuilder<Db.AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var service = new InventoryService(db, NullLogger<InventoryService>.Instance);
        var warehouse = new Db.Warehouse { Name = "انبار" };
        var product = new Db.Product { Name = "کالا", Code = "A", Unit = "عدد" };
        db.AddRange(warehouse, product); await db.SaveChangesAsync();
        var today = DateTime.Today;
        db.Transactions.Add(new Db.Transaction { Type = TransactionType.Purchase, Number = "BUY", Date = today.AddDays(-2), WarehouseId = warehouse.Id,
            Lines = new() { new() { ProductId = product.Id, Quantity = 10, Price = 20 } } });
        db.Transactions.Add(new Db.Transaction { Type = TransactionType.Sale, Number = "SELL", Date = today.AddDays(-1), WarehouseId = warehouse.Id,
            Lines = new() { new() { ProductId = product.Id, Quantity = 3, Price = 25 } } });
        db.Stocks.Add(new Db.Stock { ProductId = product.Id, WarehouseId = warehouse.Id, Quantity = 7, AvgCost = 20 });
        var reason = new Db.ScrapReason { Name = "شکستگی" };
        db.ScrapReasons.Add(reason);
        await db.SaveChangesAsync();
        var transactionCountBeforeDraft = await db.Transactions.CountAsync();
        var draft = await service.SaveScrapDraftAsync(null, new ScrapDraftInput { WarehouseId = warehouse.Id, Date = today,
            Lines = new() { new() { ProductId = product.Id, Quantity = 2, ReasonId = reason.Id },
                            new() { ProductId = product.Id, Quantity = 1, ReasonId = reason.Id } } });
        check(draft.Lines.Count == 2 && (await service.GetScrapDraftAsync(draft.Id))?.Lines.Count == 2 &&
              await db.Transactions.CountAsync() == transactionCountBeforeDraft && (await db.Stocks.SingleAsync()).Quantity == 7,
            "multi-line draft persists without stock movement");
        var savedDraft = await service.SaveScrapDraftAsync(draft.Id, new ScrapDraftInput { WarehouseId = warehouse.Id, Date = today,
            Version = draft.Version, Lines = new() { new() { ProductId = product.Id, Quantity = 3, ReasonId = reason.Id } } });
        try { await service.DeleteScrapDraftAsync(draft.Id, draft.Version!); throw new Exception("stale draft deleted"); }
        catch (InvalidOperationException) { check((await service.GetScrapDraftAsync(draft.Id))?.Lines.Single().Quantity == 3,
            "stale draft version cannot delete the edited draft"); }
        await service.DeleteScrapDraftAsync(draft.Id, savedDraft.Version!);
        check(await service.GetScrapDraftAsync(draft.Id) is null && await db.Transactions.CountAsync() == transactionCountBeforeDraft,
            "deleting a draft does not change stock movements");
        var doc = await service.CreateScrapAsync(new ScrapCommand { WarehouseId = warehouse.Id, ProductId = product.Id, Date = today, Quantity = 2, ReasonId = reason.Id, Description = "خرابی" });
        reason.Name = "عنوان تغییر یافته"; await db.SaveChangesAsync();
        check(doc.Reason == "شکستگی" && (await service.GetScrapAsync(1, 20)).Items.Single().Reason == "شکستگی",
            "scrap retains its original reason when the reason dictionary changes");
        var stock = await service.GetStockQuantitiesAsOfAsync(today, warehouse.Id, new[] { product.Id });
        check(stock[(warehouse.Id, product.Id)] == 5 && (await db.Stocks.SingleAsync()).Quantity == 5 && doc.Quantity == 2,
            "scrap posts a distinct document and reduces physical and displayed stock");
        var onPurchaseDay = (await service.GetInvoiceStockPageAsync(today.AddDays(-2), warehouse.Id, 1, 20)).Items.Single();
        check(onPurchaseDay.Quantity == 10m && onPurchaseDay.SellableQuantity == 5m,
            "backdated sales reserve both later sale and later scrap in the invoice picker");
        var kardex = await service.GetKardexAsync(product.Id, warehouse.Id, null, null);
        check(kardex.Last().Type == TransactionType.Scrap && kardex.Last().OutQty == 2 && kardex.Last().Balance == 5,
            "scrap appears as an outgoing movement in quantity kardex");
        try { await service.CreateScrapAsync(new() { WarehouseId = warehouse.Id, ProductId = product.Id, Date = today, Quantity = 6 }); throw new Exception("overstock allowed"); }
        catch (InvalidOperationException) { check((await db.Transactions.CountAsync(t => t.Type == TransactionType.Scrap)) == 1, "scrap rejects insufficient stock without posting"); }
        try { await service.CreateScrapAsync(new() { WarehouseId = warehouse.Id, ProductId = product.Id, Date = today, Quantity = 0.5m }); throw new Exception("fraction allowed"); }
        catch (InvalidOperationException) { check(true, "scrap validates count-unit quantity"); }
        check(doc.Number.StartsWith("SCR-") && (await service.GetScrapAsync(1, 20)).Items.Single().Id == doc.Id &&
              !(await db.Transactions.SingleAsync(t => t.Id == doc.Id)).ShopCashLedgerEnabled,
            "scrap is listed and does not create an invoice payment");
        // Explicit four-unit scenario: the selected shop warehouse and its quantity/value kardex
        // change together, while a different warehouse remains untouched.
        var exampleProduct = new Db.Product { Name = "example", Code = "SCR-EXAMPLE", Unit = "عدد" };
        var otherWarehouse = new Db.Warehouse { Name = "انبار دیگر" };
        db.AddRange(exampleProduct, otherWarehouse); await db.SaveChangesAsync();
        db.Transactions.AddRange(
            new Db.Transaction { Type = TransactionType.Purchase, Number = "SCR-BUY-1", Date = today.AddDays(-1), WarehouseId = warehouse.Id,
                Lines = new() { new() { ProductId = exampleProduct.Id, Quantity = 10, Price = 100000 } } },
            new Db.Transaction { Type = TransactionType.Purchase, Number = "SCR-BUY-2", Date = today.AddDays(-1), WarehouseId = otherWarehouse.Id,
                Lines = new() { new() { ProductId = exampleProduct.Id, Quantity = 9, Price = 100000 } } });
        db.Stocks.AddRange(new Db.Stock { ProductId = exampleProduct.Id, WarehouseId = warehouse.Id, Quantity = 10, AvgCost = 100000 },
            new Db.Stock { ProductId = exampleProduct.Id, WarehouseId = otherWarehouse.Id, Quantity = 9, AvgCost = 100000 });
        await db.SaveChangesAsync();
        var exampleDoc = await service.CreateScrapAsync(new() { WarehouseId = warehouse.Id, ProductId = exampleProduct.Id, Date = today, Quantity = 4 });
        var exampleStock = await db.Stocks.AsNoTracking().Where(s => s.ProductId == exampleProduct.Id).ToListAsync();
        var exampleKardex = await service.GetKardexAsync(exampleProduct.Id, warehouse.Id, null, null);
        var exampleRow = exampleKardex.Single(r => r.DocumentNo == exampleDoc.Number);
        check(exampleStock.Single(s => s.WarehouseId == warehouse.Id).Quantity == 6 &&
              exampleStock.Single(s => s.WarehouseId == otherWarehouse.Id).Quantity == 9 &&
              exampleRow.OutQty == 4 && exampleRow.Balance == 6 && exampleRow.UnitPrice == 100000 &&
              exampleRow.OutQty * exampleRow.UnitPrice == 400000,
              "four-unit scrap reduces only its warehouse and records quantity and historical value in kardex");
        // Backdated scrap posts at the chosen date and consumes the cost layer existing then.
        var backdated = await service.CreateScrapAsync(new() { WarehouseId = warehouse.Id, ProductId = product.Id, Date = today.AddDays(-1), Quantity = 1, Description = "backdated" });
        check(backdated.Date.Date == today.AddDays(-1) && backdated.Quantity == 1,
            "scrap accepts a document dated to any chosen day");
        check((await db.TransactionLines.AsNoTracking().SingleAsync(l => l.TransactionId == backdated.Id)).UnitCostSnapshot == 20m,
            "backdated scrap locks the cost layer existing at its document date");
        check((await service.GetStockQuantitiesAsOfAsync(today, warehouse.Id, new[] { product.Id }))[(warehouse.Id, product.Id)] == 4,
            "backdated scrap reduces stock visible at every later point");
        // Stock is validated against the chosen date: before the receipt nothing was available.
        try { await service.CreateScrapAsync(new() { WarehouseId = warehouse.Id, ProductId = product.Id, Date = today.AddDays(-3), Quantity = 1 }); throw new Exception("empty-day scrap allowed"); }
        catch (InvalidOperationException) { check(true, "scrap rejects quantity the product does not have at the chosen date"); }
        try { await service.DeleteOrderAsync(doc.Id); throw new Exception("deleted"); }
        catch (InvalidOperationException) { check(true, "scrap cannot be deleted via invoice API"); }
        // Two purchase layers prove the selected valuation method is used for the outgoing document.
        foreach (var (method, expected) in new[] { ("FIFO", 10m), ("LIFO", 30m), ("Average", 20m) })
        {
            await using var layerConnection = new SqliteConnection("Data Source=:memory:");
            await layerConnection.OpenAsync();
            await using var layerDb = new Db.AppDbContext(new DbContextOptionsBuilder<Db.AppDbContext>().UseSqlite(layerConnection).Options);
            await layerDb.Database.EnsureCreatedAsync();
            var layerService = new InventoryService(layerDb, NullLogger<InventoryService>.Instance);
            var layerWarehouse = new Db.Warehouse { Name = "انبار" };
            var layered = new Db.Product { Name = method, Code = method, Unit = "عدد" };
            layerDb.AddRange(layerWarehouse, layered, new Db.AppSetting { CostingMethod = method });
            await layerDb.SaveChangesAsync();
            layerDb.Transactions.AddRange(
                new Db.Transaction { Type = TransactionType.Purchase, Number = $"{method}-1", Date = today.AddDays(-2), WarehouseId = layerWarehouse.Id,
                    Lines = new() { new() { ProductId = layered.Id, Quantity = 2, Price = 10 } } },
                new Db.Transaction { Type = TransactionType.Purchase, Number = $"{method}-2", Date = today.AddDays(-1), WarehouseId = layerWarehouse.Id,
                    Lines = new() { new() { ProductId = layered.Id, Quantity = 2, Price = 30 } } });
            await layerDb.SaveChangesAsync();
            var posted = await layerService.CreateScrapAsync(new() { ProductId = layered.Id, WarehouseId = layerWarehouse.Id, Date = today, Quantity = 1 });
            var saved = await layerDb.TransactionLines.AsNoTracking().SingleAsync(l => l.TransactionId == posted.Id);
            check(saved.UnitCostSnapshot == expected, $"scrap locks the {method} cost of the consumed layer");
        }
        // An explicitly priced initial balance is a reliable first cost layer.
        var pricedOpening = new Db.Product { Name = "priced opening", Code = "OPEN-PRICED", Unit = "عدد" };
        db.Products.Add(pricedOpening); await db.SaveChangesAsync();
        db.Transactions.Add(new Db.Transaction { Type = TransactionType.Initial, Number = "INIT-PRICED", Date = today.AddDays(-1), WarehouseId = warehouse.Id,
            Lines = new() { new() { ProductId = pricedOpening.Id, Quantity = 4, Price = 100000 } } });
        await db.SaveChangesAsync();
        var openingScrap = await service.CreateScrapAsync(new() { WarehouseId = warehouse.Id, ProductId = pricedOpening.Id, Date = today, Quantity = 4 });
        var openingLine = await db.TransactionLines.AsNoTracking().SingleAsync(l => l.TransactionId == openingScrap.Id);
        check(openingLine.UnitCostSnapshot == 100000m && openingLine.Quantity * openingLine.UnitCostSnapshot == 400000m,
            "scrap snapshots the actual cost of a priced opening layer");
        var unknownOpening = new Db.Product { Name = "unknown opening", Code = "OPEN-UNKNOWN", Unit = "عدد", PurchasePrice = 999m };
        db.Products.Add(unknownOpening); await db.SaveChangesAsync();
        db.Transactions.Add(new Db.Transaction { Type = TransactionType.Initial, Number = "INIT-UNKNOWN", Date = today.AddDays(-1), WarehouseId = warehouse.Id,
            Lines = new() { new() { ProductId = unknownOpening.Id, Quantity = 4, Price = 0 } } });
        await db.SaveChangesAsync();
        try { await service.CreateScrapAsync(new() { WarehouseId = warehouse.Id, ProductId = unknownOpening.Id, Date = today, Quantity = 1 }); throw new Exception("unknown opening cost accepted"); }
        catch (InvalidOperationException) { check(!await db.TransactionLines.AsNoTracking().AnyAsync(l => l.ProductId == unknownOpening.Id && l.UnitCostSnapshot.HasValue),
            "scrap rejects an opening without a reliable cost instead of guessing the current price"); }

        // A separate warehouse ledger remains the source for starting cost and stock. A
        // historical scrap return is allowed even when a later shop purchase already exists.
        var independentProduct = new Db.Product { Name = "independent ledger item", Code = "INDEPENDENT-LEDGER", Unit = "عدد", WarehouseId = warehouse.Id };
        var receiptType = new Db.InvDocType { Code = "RC-OPEN", Name = "رسید اول دوره", Nature = StockNature.Increase, NumberPrefix = "RCO" };
        db.AddRange(independentProduct, receiptType); await db.SaveChangesAsync();
        var receipt = new Db.InvDoc { Number = "RC-OPEN-TEST", DocTypeId = receiptType.Id, WarehouseId = warehouse.Id,
            Date = today.AddDays(-6), Status = InvDocStatus.Confirmed, TotalQuantity = 10, TotalValue = 750,
            Lines = new() { new Db.InvDocLine { ProductId = independentProduct.Id, Quantity = 10, UnitPrice = 75, RowNo = 1 } } };
        db.InvDocs.Add(receipt); await db.SaveChangesAsync();
        var receiptLine = receipt.Lines.Single();
        db.InvLedger.Add(new Db.InvLedgerEntry { ProductId = independentProduct.Id, WarehouseId = warehouse.Id,
            Date = receipt.Date, DocId = receipt.Id, DocLineId = receiptLine.Id, DocTypeId = receiptType.Id,
            Nature = StockNature.Increase, Number = receipt.Number, QtyIn = 10, UnitCost = 75,
            ValueIn = 750, BalanceQty = 10, BalanceValue = 750, RemainingQty = 10, Seq = 1 });
        db.InvStocks.Add(new Db.InvStock { ProductId = independentProduct.Id, WarehouseId = warehouse.Id,
            Quantity = 10, Value = 750, AvgCost = 75 });
        await db.SaveChangesAsync();
        var independentScrap = await service.CreateScrapAsync(new() { WarehouseId = warehouse.Id, ProductId = independentProduct.Id,
            Date = today.AddDays(-4), Quantity = 2 });
        var independentScrapLine = await db.TransactionLines.AsNoTracking().SingleAsync(l => l.TransactionId == independentScrap.Id);
        db.Transactions.Add(new Db.Transaction { Type = TransactionType.Purchase, Number = "INDEPENDENT-LATER-PURCHASE",
            Date = today.AddDays(-1), WarehouseId = warehouse.Id,
            Lines = new() { new() { ProductId = independentProduct.Id, Quantity = 3, Price = 90 } } });
        await db.SaveChangesAsync();
        var independentReturn = await service.ReturnScrapAsync(independentScrap.Id, new ScrapReturnInput { Date = today.AddDays(-2),
            OperationId = Guid.NewGuid(), Lines = new() { new() { OriginalLineId = independentScrapLine.Id, Quantity = 1 } } });
        var independentReturnLine = await db.TransactionLines.AsNoTracking().SingleAsync(l => l.TransactionId == independentReturn.Id);
        var independentStock = await service.GetStockQuantitiesAsOfAsync(today, warehouse.Id, new[] { independentProduct.Id });
        check(independentScrapLine.UnitCostSnapshot == 75m && independentReturnLine.UnitCostSnapshot == 75m &&
              independentStock[(warehouse.Id, independentProduct.Id)] == 12m,
            "independent warehousing layers value scrap and a backdated return without dropping later movements");

        // The product-form opening-stock editor from main must not rewrite layers
        // underlying already-posted immutable return/scrap cost snapshots.
        var initialProduct = new Db.Product { Name = "opening", Code = "OPEN", Unit = "عدد", WarehouseId = warehouse.Id };
        db.Products.Add(initialProduct); await db.SaveChangesAsync();
        var opening = new Db.Transaction { Type = TransactionType.Initial, Number = "OPEN", Date = today.AddDays(-1), WarehouseId = warehouse.Id,
            Description = "موجودی اولیه هنگام تعریف کالا — OPEN opening",
            Lines = new() { new() { ProductId = initialProduct.Id, Quantity = 10, Price = 20 } } };
        db.Transactions.Add(opening); await db.SaveChangesAsync();
        db.Transactions.Add(new Db.Transaction { Type = TransactionType.Scrap, Number = "SCR-OPEN", Date = today, WarehouseId = warehouse.Id,
            Lines = new() { new() { ProductId = initialProduct.Id, Quantity = 2, UnitCostSnapshot = 20 } } });
        await db.SaveChangesAsync();
        var edit = typeof(InventoryService).GetMethod("ApplyEditedInitialQuantityAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        try
        {
            await (Task)edit.Invoke(service, new object[] { initialProduct, new Product { InitialQuantity = 1 } })!;
            throw new Exception("opening edit allowed after scrap");
        }
        catch (InvalidOperationException)
        {
            check((await db.TransactionLines.AsNoTracking().SingleAsync(l => l.TransactionId == opening.Id)).Quantity == 10,
                "opening stock cannot be changed after scrap, preserving cost and stock history");
        }
        // Confirming a draft posts one multi-line document exactly once and freezes each line's cost.
        var draftProduct = new Db.Product { Name = "draft item", Code = "DRAFT-ITEM", Unit = "عدد" };
        db.Products.Add(draftProduct); await db.SaveChangesAsync();
        db.Transactions.Add(new Db.Transaction { Type = TransactionType.Purchase, Number = "DRAFT-BUY", Date = today.AddDays(-1), WarehouseId = warehouse.Id,
            Lines = new() { new() { ProductId = draftProduct.Id, Quantity = 4, Price = 100000 } } });
        db.Stocks.Add(new Db.Stock { WarehouseId = warehouse.Id, ProductId = draftProduct.Id, Quantity = 4, AvgCost = 100000 });
        await db.SaveChangesAsync();
        var multi = await service.SaveScrapDraftAsync(null, new ScrapDraftInput { WarehouseId = warehouse.Id, Date = today,
            Lines = new() { new() { ProductId = draftProduct.Id, Quantity = 2, ReasonId = reason.Id },
                            new() { ProductId = draftProduct.Id, Quantity = 2, ReasonId = reason.Id } } });
        var confirmation = new ConfirmScrapDraftInput { Version = multi.Version!, OperationId = Guid.NewGuid() };
        var postedMulti = await service.ConfirmScrapDraftAsync(multi.Id, confirmation);
        var retriedMulti = await service.ConfirmScrapDraftAsync(multi.Id, confirmation);
        var postedLines = await db.TransactionLines.AsNoTracking().Where(l => l.TransactionId == postedMulti.TransactionId).ToListAsync();
        var multiPage = await service.GetScrapAsync(1, 100);
        check(retriedMulti.TransactionId == postedMulti.TransactionId && postedLines.Count == 2 &&
              postedLines.All(l => l.UnitCostSnapshot == 100000m) && postedLines.Sum(l => l.Quantity * l.UnitCostSnapshot!.Value) == 400000m &&
              multiPage.Items.Single(d => d.Id == postedMulti.TransactionId).Lines.Count == 2 &&
              (await db.Stocks.SingleAsync(s => s.WarehouseId == warehouse.Id && s.ProductId == draftProduct.Id)).Quantity == 0,
            "multi-line draft confirms atomically and retries without duplicate stock movements");
        try { await service.ConfirmScrapDraftAsync(multi.Id, new ConfirmScrapDraftInput { Version = multi.Version!, OperationId = Guid.NewGuid() }); throw new Exception("draft confirmed twice"); }
        catch (InvalidOperationException) { check(true, "a different confirmation operation cannot repost a confirmed draft"); }
        var returnedLine = postedLines.OrderBy(l => l.Id).First();
        var scrapReturn = new ScrapReturnInput { Date = today, OperationId = Guid.NewGuid(),
            Lines = new() { new() { OriginalLineId = returnedLine.Id, Quantity = 1 } } };
        var returnedDoc = await service.ReturnScrapAsync(postedMulti.TransactionId, scrapReturn);
        var returnedRetry = await service.ReturnScrapAsync(postedMulti.TransactionId, scrapReturn);
        var returnedSnapshot = await db.TransactionLines.AsNoTracking().SingleAsync(l => l.TransactionId == returnedDoc.Id);
        var afterReturn = (await service.GetScrapAsync(1, 100)).Items.Single(d => d.Id == postedMulti.TransactionId);
        var returnKardex = await service.GetKardexAsync(draftProduct.Id, warehouse.Id, null, null);
        var rialKardex = await new WarehousingService(db).GetKardexAsync(draftProduct.Id, warehouse.Id, null, null);
        check(returnedRetry.Id == returnedDoc.Id && returnedSnapshot.UnitCostSnapshot == 100000m &&
              returnedSnapshot.ReturnOfLineId == returnedLine.Id && afterReturn.Lines.Sum(l => l.RemainingQuantity) == 3 &&
              afterReturn.Returns.Single().Id == returnedDoc.Id && afterReturn.Returns.Single().IsReturn &&
              (await db.Stocks.SingleAsync(s => s.WarehouseId == warehouse.Id && s.ProductId == draftProduct.Id)).Quantity == 1 &&
              returnKardex.Single(r => r.DocumentNo == returnedDoc.Number).InQty == 1 &&
              returnKardex.Single(r => r.DocumentNo == returnedDoc.Number).UnitPrice == 100000 &&
              rialKardex.Rows.Single(r => r.Number == returnedDoc.Number).InValue == 100000m &&
              rialKardex.Rows.Where(r => r.Number == postedMulti.Number).Sum(r => r.OutValue) == 400000m,
            "partial scrap return is idempotent, restores stock at the historical cost, and leaves net three");
        var scrapReport = await service.GetScrapReportAsync(today, today, warehouse.Id);
        var reportRow = scrapReport.Rows.Single(r => r.ProductId == draftProduct.Id);
        check(reportRow.ScrapQuantity == 4m && reportRow.ReturnQuantity == 1m && reportRow.NetQuantity == 3m &&
              reportRow.ScrapValue == 400000m && reportRow.ReturnValue == 100000m && reportRow.NetValue == 300000m,
            "scrap report reconciles four units and one return at historical cost");
        try { await service.ReturnScrapAsync(postedMulti.TransactionId, new ScrapReturnInput { Date = today, OperationId = Guid.NewGuid(),
            Lines = new() { new() { OriginalLineId = returnedLine.Id, Quantity = 2 } } }); throw new Exception("over-return allowed"); }
        catch (InvalidOperationException) { check(await db.Transactions.CountAsync(t => t.Type == TransactionType.ScrapReturn && t.ReturnOfOrderId == postedMulti.TransactionId) == 1,
            "cumulative return cannot exceed the original line"); }
        db.SystemCompanies.AddRange(new Db.SystemCompany { Id = 71, Name = "A" }, new Db.SystemCompany { Id = 72, Name = "B" });
        await db.SaveChangesAsync();
        var w1 = new Db.Warehouse { CompanyId = 71, Name = "A" }; var w2 = new Db.Warehouse { CompanyId = 72, Name = "B" };
        var p1 = new Db.Product { CompanyId = 71, Name = "A", Code = "A", Unit = "عدد" }; var p2 = new Db.Product { CompanyId = 72, Name = "B", Code = "B", Unit = "عدد" };
        db.AddRange(w1, w2, p1, p2); await db.SaveChangesAsync();
        var http = new DefaultHttpContext(); http.Items["ActiveCompanyId"] = 71;
        await using var scoped = new Db.AppDbContext(new DbContextOptionsBuilder<Db.AppDbContext>().UseSqlite(connection).Options, new HttpContextAccessor { HttpContext = http });
        var scopedService = new InventoryService(scoped, NullLogger<InventoryService>.Instance);
        try { await scopedService.CreateScrapAsync(new() { WarehouseId = w2.Id, ProductId = p2.Id, Date = today, Quantity = 1 }); throw new Exception("foreign allowed"); }
        catch (InvalidOperationException) { check((await scopedService.GetScrapAsync(1, 20)).TotalCount == 0, "scrap rejects foreign company references and scopes history"); }
        http.Items["ActiveCompanyId"] = 0;
        try { await scopedService.CreateScrapAsync(new() { WarehouseId = w1.Id, ProductId = p1.Id, Date = today, Quantity = 1 }); throw new Exception("no company allowed"); }
        catch (InvalidOperationException) { check(true, "scrap cannot post without an active company"); }
    }
}
