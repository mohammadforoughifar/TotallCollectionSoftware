using Microsoft.AspNetCore.Http;
using Db = Inventory.Api.Data;
using Inventory.Api.Services;
using Inventory.Api.Services.Reports;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

static void Check(bool pass, string name)
{
    if (!pass) throw new Exception(name);
    Console.WriteLine($"PASS: {name}");
}
static async Task Reject(Func<Task> action, string name)
{
    try { await action(); }
    catch (InvalidOperationException) { Console.WriteLine($"PASS: {name}"); return; }
    throw new Exception(name);
}

await UpgradeChecks.RunAsync(Check);
await PurchaseReturnFinderChecks.RunAsync(Check);
await ScrapChecks.RunAsync(Check);

await using var connection = new SqliteConnection("Data Source=:memory:");
await connection.OpenAsync();
await using var db = new Db.AppDbContext(new DbContextOptionsBuilder<Db.AppDbContext>().UseSqlite(connection).Options);
await db.Database.EnsureCreatedAsync();
await Db.ShopOrderReturnSchemaV1.EnsureAsync(db);
await Db.ShopOrderReturnSchemaV1.EnsureAsync(db);
var svc = new InventoryService(db, NullLogger<InventoryService>.Instance);
var reports = new OperationsReportsService(db);
var wh = new Db.Warehouse { Name = "W" };
var other = new Db.Warehouse { Name = "W2" };
var customer = new Db.Party { Name = "C", Type = PartyType.Customer };
var supplier = new Db.Party { Name = "S", Type = PartyType.Supplier };
var goods = new Db.Product { Code = "P", Name = "Goods", Unit = "کیلوگرم", PurchasePrice = 999m };
var labor = new Db.Product { Code = "L", Name = "Labor", Unit = "خدمت", IsService = true };
db.AddRange(wh, other, customer, supplier, goods, labor);
await db.SaveChangesAsync();
var day = new DateTime(2026, 1, 1);
// Reproduce posted legacy invoices, including a three-decimal quantity, a missing sale cost snapshot,
// and a current catalogue price that must NOT be used when putting the item back into stock.
var purchase = new Db.Transaction { Type = TransactionType.Purchase, Date = day, Number = "B1", WarehouseId = wh.Id,
    PartyId = supplier.Id, PaymentMethod = PaymentMethod.Credit, Amount = 1012.50m,
    Lines = new() { new() { ProductId = goods.Id, Quantity = 10.125m, Price = 100m, GrossAmount = 1012.50m } } };
var sale = new Db.Transaction { Type = TransactionType.Sale, Date = day.AddDays(1), Number = "S1", WarehouseId = wh.Id,
    PartyId = customer.Id, PaymentMethod = PaymentMethod.Credit, Amount = 400m,
    Lines = new() { new() { ProductId = goods.Id, Quantity = 3.125m, Price = 100m, GrossAmount = 312.50m, DiscountAmount = 12.50m, VatAmount = 30m },
                    new() { ProductId = labor.Id, Quantity = 1m, Price = 70m, GrossAmount = 70m } } };
db.AddRange(purchase, sale);
await db.SaveChangesAsync();
db.PurchaseChequeInterests.Add(new() { TransactionId = purchase.Id, Amount = 30m,
    BaseAmount = 1000m, RatePercent = 3m, Months = 1, CalculatorBaseAmount = 1000m, CalculatorRatePercent = 3m, CalculatorMonths = 1 });
await db.SaveChangesAsync();
var buyLine = purchase.Lines.Single().Id;
var saleLine = sale.Lines[0].Id;
var serviceLine = sale.Lines[1].Id;
SaleChequeReturnPreviewRequest Request(int offset, params (int Line, decimal Qty)[] lines) => new()
{
    Date = day.AddDays(offset), Lines = lines.Select(l => new SaleChequeReturnLineDto { OriginalLineId = l.Line, Quantity = l.Qty }).ToList()
};
SaleChequeReturnCommand Confirm(SaleChequeReturnPreviewRequest req, decimal total) => new()
{ OperationId = Guid.NewGuid(), Lines = req.Lines, Date = req.Date, ConfirmedTotalCredit = total };

await Reject(() => svc.PreviewOrderReturnAsync(purchase.Id, Request(2, (buyLine, 8m))), "purchase return cannot consume stock already sold");
await Reject(() => svc.PreviewOrderReturnAsync(sale.Id, Request(5, (buyLine, 1m))), "foreign source line rejected");
await Reject(() => svc.PreviewOrderReturnAsync(sale.Id, Request(5, (saleLine, 1m), (saleLine, 1m))), "duplicate line rejected");
var req = Request(5, (saleLine, 1.125m));
var preview = await svc.PreviewOrderReturnAsync(sale.Id, req);
Check(preview.GoodsBeforeVat == 108m && preview.Vat == 10.80m && preview.TotalCredit == 118.80m &&
      preview.Items.Single().StockBefore == 7m && preview.Items.Single().StockAfter == 8.125m &&
      preview.BalanceBefore == 400m && preview.BalanceAfter == 281.20m, "discounted goods, VAT, dated stock and customer balance");
await Reject(() => svc.PostOrderReturnAsync(sale.Id, Confirm(req, 118m), "test"), "stale confirmation rejected");
Check(await db.Transactions.CountAsync() == 2, "preview and rejected confirmation made no postings");
var cmd = Confirm(req, preview.TotalCredit);
var posted = await svc.PostOrderReturnAsync(sale.Id, cmd, "test");
Check((await svc.PostOrderReturnAsync(sale.Id, cmd, "test")).Id == posted.Id && await db.Transactions.CountAsync() == 3, "retry is idempotent");
cmd.Lines = Request(5, (saleLine, 1.124m)).Lines;
await Reject(() => svc.PostOrderReturnAsync(sale.Id, cmd, "test"), "same operation ID with different payload rejected");
Check((await db.TransactionLines.AsNoTracking().SingleAsync(l => l.TransactionId == posted.Id)).UnitCostSnapshot == 100m, "original warehouse cost, not today's product price");
var singleDay = await reports.GetOrderReportAsync(TransactionType.Sale, req.Date, req.Date, customer.Id, wh.Id);
Check(singleDay.DocumentCount == 0 && singleDay.ReturnCount == 1 && singleDay.TotalAmount == -118.80m &&
      singleDay.Trend.Single().Amount == -118.80m && singleDay.TopParties.Single().TotalQuantity == -1.125m &&
      singleDay.Events.Single().SourceId == sale.Id && singleDay.Events.Single().Number == posted.ReturnNumber,
      "in-period return of out-of-period invoice reconciles across KPI, trend, rank and ledger");
Check(!(await reports.GetOrderReportAsync(TransactionType.Sale, req.Date, req.Date, null, other.Id)).Events.Any(), "source warehouse filter applies to returns");
var partial = (await svc.GetOrderAsync(sale.Id))!;
Check(partial.CanReturnGoods && partial.Lines.Single(l => l.Id == saleLine).RemainingQuantity == 2m &&
      partial.TotalAmount == preview.BalanceAfter && partial.IssuedAmount == 400m &&
      posted.BalanceAfter == preview.BalanceAfter && partial.ChequeReturns.Single().BalanceAfter == preview.BalanceAfter &&
      partial.ChequeReturns.Single().Items.Single().StockAfter == 8.125m, "reloaded source and history reconcile with preview");
await Reject(() => svc.PreviewOrderReturnAsync(sale.Id, Request(6, (saleLine, 2.001m))), "remaining ceiling applies after partial return");
await Reject(() => svc.PreviewOrderReturnAsync(sale.Id, Request(4, (saleLine, 1m))), "cannot backdate before a later return");
var rest = Request(6, (saleLine, 2m), (serviceLine, 1m));
var full = await svc.PreviewOrderReturnAsync(sale.Id, rest);
Check(full.TotalCredit == 281.20m && full.Items.Single(i => i.OriginalLineId == serviceLine).StockAfter is null, "final allocation including service (no stock)");
await svc.PostOrderReturnAsync(sale.Id, Confirm(rest, full.TotalCredit), "test");
var finished = (await svc.GetOrderAsync(sale.Id))!;
Check(finished.IsFullyReturned && !finished.CanReturnGoods && finished.TotalAmount == 0m && finished.ChequeReturns.Count == 2, "exhausted invoice is locked");
var statement = await svc.GetPartyStatementDetailAsync(customer.Id, req.Date, rest.Date);
Check(statement.OpeningBalance == 400m && statement.ClosingBalance == 0m &&
      statement.Rows.Where(r => r.Title == "برگشت از فروش").Sum(r => r.Credit) == 400m, "sale returns credit the dated party statement once");
var pr = Request(8, (buyLine, 10.125m));
var prPlan = await svc.PreviewOrderReturnAsync(purchase.Id, pr);
Check(prPlan.Items.Single().StockBefore == 10.125m && prPlan.Items.Single().StockAfter == 0m &&
      prPlan.TotalCredit == 1012.5m && prPlan.BalanceAfter == 30m, "purchase return removes stock and retains separately posted interest");
var purchaseCommand = Confirm(pr, prPlan.TotalCredit);
await svc.PostOrderReturnAsync(purchase.Id, purchaseCommand, "test");
var prReport = await reports.GetOrderReportAsync(TransactionType.Purchase, day, pr.Date, supplier.Id, wh.Id);
Check(prReport.Events.Count == 2 && prReport.Events.Sum(e => e.Amount) == prReport.TotalAmount && prReport.TotalAmount == 0m &&
      prReport.PurchaseChequeInterestAmount == 30m && prReport.TopParties.Single().TotalAmount == 0m, "separate purchase ledger, with interest not counted as goods");
var supplierDetail = await svc.GetPartyStatementDetailAsync(supplier.Id);
Check(supplierDetail.Rows.Single(r => r.Title == "برگشت از خرید").Debit == 1012.50m && supplierDetail.ClosingBalance == -30m, "purchase return debits supplier exactly once");
var kardex = await svc.GetKardexAsync(goods.Id, wh.Id, null, null);
Check(kardex.Last().Type == TransactionType.PurchaseReturn && kardex.Last().OutQty == 10.125m && kardex.Last().Balance == 0m &&
      (await db.Stocks.AsNoTracking().SingleAsync(s => s.ProductId == goods.Id)).Quantity == 0m &&
      !(await svc.GetKardexAsync(labor.Id, wh.Id, req.Date, null)).Any(), "stock and kardex agree; a returned service has no warehouse movement");
var purchaseDay = (await svc.GetInvoiceStockPageAsync(day, wh.Id, 1, 20)).Items.Single(i => i.ProductId == goods.Id);
Check(purchaseDay.Quantity == 10.125m && purchaseDay.SellableQuantity == 0m,
    "later purchase return consumes the stock available to a backdated sale, not its documented day balance");
Check(!await db.TrsVouchers.AnyAsync() && !await db.Cheques.AnyAsync(), "a goods return does not invent a treasury receipt, payment or cheque");
Check((await svc.GetOrderCreditStateAsync(purchase.Id)).Outstanding == 30m &&
      (await svc.GetPartiesAsync(PartyType.Supplier)).Single(p => p.Id == supplier.Id).Balance == -30m,
      "unpaid purchase and supplier lookup agree with the statement after goods are exhausted");
await Reject(() => svc.DeleteOrderAsync(purchase.Id), "purchase with return history cannot be deleted");
await Reject(() => svc.PreviewOrderReturnAsync(purchase.Id, Request(9, (buyLine, 0.001m))), "fully returned line remains locked on the server");

// Settlement is a later, independent event: it must not rewrite what the original return preview promised.
var cash = new Db.TrsAccount { Name = "test cash", Code = "CASH", OpeningBalance = 100m };
db.TrsAccounts.Add(cash); await db.SaveChangesAsync();
await svc.ReceiveOrderCreditAsync(purchase.Id, new() { OperationId = Guid.NewGuid(), Amount = 20m,
    TrsAccountId = cash.Id, Date = pr.Date.AddDays(1) }, "cashier");
var replay = await svc.PostOrderReturnAsync(purchase.Id, purchaseCommand, "test");
var recorded = (await svc.GetOrderAsync(purchase.Id))!.ChequeReturns.Single();
Check((await svc.GetOrderCreditStateAsync(purchase.Id)).Outstanding == 10m && recorded.BalanceAfter == 30m &&
      replay.BalanceAfter == recorded.BalanceAfter && replay.Id == recorded.Id, "later payment affects live debt, not the replay or historical balance snapshot");
Check((await svc.GetPartyStatementDetailAsync(supplier.Id, null, pr.Date)).ClosingBalance == -30m &&
      (await svc.GetPartyStatementDetailAsync(supplier.Id)).ClosingBalance == -10m,
      "supplier statement recognizes the later payment only from its own date");
var firstStock = (await svc.GetOrderAsync(sale.Id))!.ChequeReturns.Single(r => r.Id == posted.Id).Items.Single();
Check(firstStock.StockBefore == 7m && firstStock.StockAfter == 8.125m && kardex.Last().Balance == 0m,
      "later stock movements do not rewrite the first return's before/after quantities");

// The unit decision is company-owned. Even a built-in name can have a configured override;
// older count-only/unknown units may have a fractional residual which must still be exhaustible.
var countProduct = new Db.Product { Code = "COUNT", Name = "کالای بسته‌ای", Unit = "متر" };
var fracProduct = new Db.Product { Code = "FRAC", Name = "کالای وزنی", Unit = "پیمانه" };
var unsetProduct = new Db.Product { Code = "UNSET", Name = "واحد قدیمی", Unit = "نامشخص" };
db.AddRange(countProduct, fracProduct, unsetProduct,
    new Db.MeasureUnit { Name = countProduct.Unit, AllowsFractionalQuantity = false },
    new Db.MeasureUnit { Name = fracProduct.Unit, AllowsFractionalQuantity = true });
await db.SaveChangesAsync();
var custom = new Db.Transaction { Number = "B-UNITS", Type = TransactionType.Purchase, Date = day, PartyId = supplier.Id,
    WarehouseId = wh.Id, Amount = 510m, PaymentMethod = PaymentMethod.Credit,
    Lines = new[] { countProduct, fracProduct, unsetProduct }.Select(p => new Db.TransactionLine {
        ProductId = p.Id, Quantity = 2.125m, Price = 80m, GrossAmount = 170m }).ToList() };
db.Add(custom); await db.SaveChangesAsync();
var unitLines = (await svc.GetOrderAsync(custom.Id))!.Lines.ToDictionary(l => l.ProductId);
var countLine = unitLines[countProduct.Id]; var fractional = unitLines[fracProduct.Id]; var unknown = unitLines[unsetProduct.Id];
Check(countLine.AllowsFractionalQuantity == false && fractional.AllowsFractionalQuantity == true && unknown.AllowsFractionalQuantity is null,
    "document sends each persisted unit rule to the return dialog");
await Reject(() => svc.PreviewOrderReturnAsync(custom.Id, Request(10, (countLine.Id, .125m))), "configured count unit rejects a fractional partial");
await Reject(() => svc.PreviewOrderReturnAsync(custom.Id, Request(10, (unknown.Id, 1m))), "unresolved unit rejects even a whole partial");
await Reject(() => svc.PreviewOrderReturnAsync(custom.Id, Request(10, (fractional.Id, .0001m))), "configured fractional quantity rejects excess precision");
var firstUnits = Request(10, (countLine.Id, 2m), (fractional.Id, .001m), (unknown.Id, 2.125m));
var unitPreview = await svc.PreviewOrderReturnAsync(custom.Id, firstUnits);
Check(unitPreview.TotalCredit == 330m && unitPreview.BalanceAfter == 180m && unitPreview.Items.Single(l => l.OriginalLineId == fractional.Id).Quantity == .001m,
    "a thousandth-unit purchase return preserves exact quantities and whole-rial credit");
await svc.PostOrderReturnAsync(custom.Id, Confirm(firstUnits, unitPreview.TotalCredit), "unit-test");
var lastUnits = Request(11, (countLine.Id, .125m), (fractional.Id, 2.124m));
var finalUnits = await svc.PreviewOrderReturnAsync(custom.Id, lastUnits);
await svc.PostOrderReturnAsync(custom.Id, Confirm(lastUnits, finalUnits.TotalCredit), "unit-test");
Check(finalUnits.BalanceAfter == 0m && (await svc.GetOrderAsync(custom.Id))!.IsFullyReturned,
    "exact historical count-unit residual exhausts with no quantity or money drift");

// A whole-rial invoice might already have a fractional return from before the change.
// The last return must exhaust the remaining 66.67, not over-credit by rounding it to 67.
var oldSplit = new Db.Transaction { Number = "B-OLD-SPLIT", Type = TransactionType.Purchase, Date = day,
    PartyId = supplier.Id, WarehouseId = wh.Id, Amount = 100m, PaymentMethod = PaymentMethod.Credit,
    Lines = new() { new() { ProductId = countProduct.Id, Quantity = 3m, Price = 34m, GrossAmount = 102m, DiscountAmount = 2m } } };
db.Add(oldSplit); await db.SaveChangesAsync();
var splitId = oldSplit.Lines.Single().Id;
db.Add(new Db.Transaction { Number = "PRR-OLD-SPLIT", Type = TransactionType.PurchaseReturn, Date = day.AddDays(1),
    ReturnOfOrderId = oldSplit.Id, PartyId = supplier.Id, WarehouseId = wh.Id, Amount = 33.33m, PaymentMethod = PaymentMethod.Credit,
    Lines = new() { new() { ProductId = countProduct.Id, ReturnOfLineId = splitId, Quantity = 1m, Price = 34m, GrossAmount = 33.33m } } });
await db.SaveChangesAsync();
var lastSplit = Request(2, (splitId, 2m));
var priorSplit = await svc.PreviewOrderReturnAsync(oldSplit.Id, lastSplit);
Check(priorSplit.TotalCredit == 66.67m && priorSplit.BalanceAfter == 0m, "legacy fractional return remains exactly reversible");

// Exercise both the API's side-specific authorizer and the DbContext filters. A valid ID is not authorization.
db.SystemCompanies.AddRange(new Db.SystemCompany { Id = 41, Name = "A" }, new Db.SystemCompany { Id = 42, Name = "B" });
await db.SaveChangesAsync();
async Task<Db.Transaction> CompanySale(int company)
{
    var w = new Db.Warehouse { CompanyId = company, Name = $"W-{company}" };
    var c = new Db.Party { CompanyId = company, Type = PartyType.Customer, Name = $"C-{company}" };
    var p = new Db.Product { CompanyId = company, Code = $"S-{company}", Name = "اجرت", IsService = true, Unit = "خدمت" };
    db.AddRange(w, c, p); await db.SaveChangesAsync();
    var doc = new Db.Transaction { CompanyId = company, Date = day, Type = TransactionType.Sale, Number = $"COMPANY-{company}",
        PartyId = c.Id, WarehouseId = w.Id, Amount = 100m, PaymentMethod = PaymentMethod.Credit,
        Lines = new() { new() { CompanyId = company, ProductId = p.Id, Price = 100m, Quantity = 1m, GrossAmount = 100m } } };
    db.Add(doc); await db.SaveChangesAsync(); return doc;
}
var ownSale = await CompanySale(41); var foreignSale = await CompanySale(42);
var http = new DefaultHttpContext(); http.Items["ActiveCompanyId"] = 41;
await using var scoped = new Db.AppDbContext(new DbContextOptionsBuilder<Db.AppDbContext>().UseSqlite(connection).Options,
    new HttpContextAccessor { HttpContext = http });
var scopedSvc = new InventoryService(scoped, NullLogger<InventoryService>.Instance);
var foreignReq = Request(12, (foreignSale.Lines.Single().Id, 1m));
await Reject(() => scopedSvc.PreviewOrderReturnAsync(foreignSale.Id, foreignReq), "a foreign invoice cannot be previewed by id");
await Reject(() => scopedSvc.PostOrderReturnAsync(foreignSale.Id, Confirm(foreignReq, 100m), "test"), "a foreign invoice cannot be returned by id");
var ownReq = Request(12, (ownSale.Lines.Single().Id, 1m));
await ReturnEndpointChecks.RunAsync(scoped, http, scopedSvc, ownSale, foreignSale.Id, Confirm(ownReq, 100m), Check);
var scopedReports = new OperationsReportsService(scoped);
var ownReport = await scopedReports.GetOrderReportAsync(TransactionType.Sale, day, ownReq.Date, null, null);
Check(ownReport.Events.Count == 2 && ownReport.Events.All(e => e.SourceId == ownSale.Id) && ownReport.TotalAmount == 0m,
    "scoped report contains only its company's invoice and return");
http.Items["ActiveCompanyId"] = 42;
var foreignReport = await scopedReports.GetOrderReportAsync(TransactionType.Sale, day, ownReq.Date, null, null);
Check(foreignReport.Events.Single().SourceId == foreignSale.Id && foreignReport.TotalAmount == 100m,
    "a company switch does not retain the first company's history");
http.Items["ActiveCompanyId"] = 0;
await Reject(() => scopedSvc.PostOrderReturnAsync(foreignSale.Id, Confirm(foreignReq, 100m), "test"), "no-company context cannot post a return");
