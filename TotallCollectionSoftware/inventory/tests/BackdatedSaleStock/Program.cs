using System.Globalization;
using Inventory.Api.Controllers;
using Inventory.Api.Services;
using Inventory.Api.Services.Core;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Db = Inventory.Api.Data;

await using var db = new Db.AppDbContext(new DbContextOptionsBuilder<Db.AppDbContext>()
    .UseSqlite("Data Source=:memory:").Options);
await db.Database.OpenConnectionAsync();
await db.Database.EnsureCreatedAsync();
var warehouse = new Db.Warehouse { Name = "انبار اصلی", IsDefault = true };
var other = new Db.Warehouse { Name = "انبار دوم" };
var customer = new Db.Party { Name = "مشتری آزمون", Type = PartyType.Customer };
db.AddRange(warehouse, other, customer, new Db.AppSetting { AllowNegativeStock = false });
await db.SaveChangesAsync();
var service = new InventoryService(db, NullLogger<InventoryService>.Instance);
var orders = new OrdersController(service, new EffectivePermissions(db));
var product = await service.SaveProductAsync(new Product
{
    Name = "کالای آزمون", Unit = "عدد", InitialQuantity = 8, PurchasePrice = 100, SalePrice = 150
});
var opening = await db.Transactions.Where(t => t.Type == TransactionType.Initial).Select(t => t.Date).SingleAsync();
var earlier = opening.AddDays(-1);
var later = opening.AddDays(1);

OrderCommand Sale(DateTime date, params decimal[] quantities) => new()
{
    Type = TransactionType.Sale, Date = date, WarehouseId = warehouse.Id, PartyId = customer.Id,
    PaymentMethod = PaymentMethod.Credit, DueDate = date.AddDays(30),
    Lines = quantities.Select(q => new OrderLineInput { ProductId = product.Id, Quantity = q, Price = 150 }).ToList()
};
async Task<InvoiceStockItem> Picker(DateTime day, int? editingSaleId = null, int? productId = null, int? warehouseId = null)
{
    var response = await orders.WarehouseStock(warehouseId ?? warehouse.Id, asOf: day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), editingSaleId: editingSaleId);
    if (response.Result is not OkObjectResult { Value: PagedResult<InvoiceStockItem> page }) throw new Exception("Picker lookup failed.");
    return page.Items.Single(p => p.ProductId == (productId ?? product.Id));
}
async Task Reject(Func<Task<Order>> save, DateTime day, string? name = null)
{
    var count = await db.Transactions.CountAsync();
    try { await save(); throw new Exception("Expected insufficient stock."); }
    catch (InvalidOperationException e) when (e.Message.Contains(name ?? product.Name) && e.Message.Contains("کافی نیست") && e.Message.Contains(PersianDate.ToShortFa(day))) { }
    if (await db.Transactions.CountAsync() != count) throw new Exception("Rejected invoice changed the ledger.");
}

// Same chronology as the reported Kardex: INIT on the 17th is not stock on the 16th.
if (await Picker(earlier) is not { Quantity: 0m, SellableQuantity: 0m }) throw new Exception("Future INIT in the picker.");
await Reject(() => service.CreateOrderAsync(Sale(earlier, 1)), earlier);
var saved = await service.CreateOrderAsync(Sale(later, 1));
var edit = Sale(earlier, 1);
edit.Lines[0].Id = saved.Lines.Single().Id;
await Reject(() => service.UpdateOrderAsync(saved.Id, edit), earlier);

var settings = await db.AppSettings.SingleAsync();
settings.AllowNegativeStock = true;
await db.SaveChangesAsync();
await Reject(() => service.CreateOrderAsync(Sale(earlier, 1)), earlier);
await Reject(() => service.UpdateOrderAsync(saved.Id, edit), earlier);
if (await service.GetKardexAsync(product.Id, warehouse.Id, null, null) is not
    [{ Type: TransactionType.Initial, Balance: 8m }, { Type: TransactionType.Sale, Balance: 7m }])
    throw new Exception("Redating the sale changed stock before the opening.");

// The date is sufficient for eight, but one unit is already committed later. Duplicate
// lines share the limit. Only an edit of the original can reclaim its own quantity.
if (await Picker(opening) is not { Quantity: 8m, SellableQuantity: 7m } ||
    await Picker(opening, saved.Id) is not { Quantity: 8m, SellableQuantity: 8m } ||
    await Picker(earlier, saved.Id) is not { Quantity: 0m, SellableQuantity: 0m })
    throw new Exception("Incorrect dated or edit-specific availability.");
await Reject(() => service.CreateOrderAsync(Sale(opening, 4, 4)), opening);
await Reject(() => service.CreateOrderAsync(Sale(later, 4, 4)), later);

var missing = await service.SaveProductAsync(new Product { Name = "قلم بدون گردش", Unit = "عدد", SalePrice = 150 });
var mixed = Sale(later, 1);
mixed.Lines.Add(new OrderLineInput { ProductId = missing.Id, Quantity = 1, Price = 150 });
await Reject(() => service.CreateOrderAsync(mixed), later, missing.Name);

// The opening balance editor handles monetary service sales, not physical goods sales.
var marked = Sale(later, 1);
marked.Description = "[OPENING:PARTY]";
await service.UpdateOrderAsync(saved.Id, marked);
try
{
    await service.UpdateOpeningBalanceAsync(saved.Id, new OpeningBalanceEditCommand { Date = earlier, Amount = 150 });
    throw new Exception("Goods sale moved before opening through a monetary balance edit.");
}
catch (InvalidOperationException e) when (e.Message.Contains("کنترل موجودی")) { }

// A different warehouse cannot donate stock. Nor may an undated summary stand in
// for a receipt: a real dated warehouse entry makes units available only from its day.
var otherSale = Sale(opening, 1);
otherSale.WarehouseId = other.Id;
db.InvStocks.Add(new Db.InvStock { ProductId = product.Id, WarehouseId = other.Id, Quantity = 10 });
await db.SaveChangesAsync();
await Reject(() => service.CreateOrderAsync(otherSale), opening);
db.InvLedger.Add(new Db.InvLedgerEntry { ProductId = product.Id, WarehouseId = other.Id, Date = later, QtyIn = 2 });
await db.SaveChangesAsync();
await Reject(() => service.CreateOrderAsync(otherSale), opening);
if (await Picker(later, warehouseId: other.Id) is not { Quantity: 2m, SellableQuantity: 2m })
    throw new Exception("Picker lost dated warehouse stock without a shop cache row.");
if (await Picker(opening, saved.Id, warehouseId: other.Id) is not { Quantity: 0m, SellableQuantity: 0m })
    throw new Exception("Edit preview credited the original sale in another warehouse.");
await Reject(() => service.UpdateOrderAsync(saved.Id, otherSale), opening);
otherSale.Date = later;
await service.CreateOrderAsync(otherSale);

// A lower undated warehouse summary caps the final balance, not the stock on a day
// before that ledger's first receipt. Seven proven shop units are still free here.
db.InvLedger.Add(new Db.InvLedgerEntry { ProductId = product.Id, WarehouseId = warehouse.Id, Date = later.AddDays(5), QtyIn = 5 });
db.InvStocks.Add(new Db.InvStock { ProductId = product.Id, WarehouseId = warehouse.Id, Quantity = 3 });
await db.SaveChangesAsync();
if (await Picker(opening) is not { Quantity: 8m, SellableQuantity: 7m }) throw new Exception("Undated variance was backdated.");

// Exact limit is legal; another request using the previously displayed balance is not.
await service.CreateOrderAsync(Sale(opening, 3, 4));
await Reject(() => service.CreateOrderAsync(Sale(opening, 1)), opening);
var labor = await service.SaveProductAsync(new Product { Name = "اجرت", IsService = true, SalePrice = 150 });
var serviceOnly = Sale(earlier, 1);
serviceOnly.Lines.Single().ProductId = labor.Id;
await service.CreateOrderAsync(serviceOnly);

// A charged edit really posts a dated full return followed by a replacement. Give its
// original sale a dated purchase (not a reset) so its frozen return cost is reliable.
var chequeGoods = await service.SaveProductAsync(new Product { Name = "کالای فروش چکی", Unit = "عدد", PurchasePrice = 100, SalePrice = 150 });
var supplier = new Db.Party { Name = "تأمین‌کننده", Type = PartyType.Supplier };
db.Add(supplier);
await db.SaveChangesAsync();
var purchase = Sale(opening, 2);
purchase.Type = TransactionType.Purchase;
purchase.PartyId = supplier.Id;
purchase.Lines[0].ProductId = chequeGoods.Id;
purchase.Lines[0].Price = 100;
await service.CreateOrderAsync(purchase);
OrderCommand Charged(DateTime date, int qty, string number)
{
    var cmd = Sale(date, qty);
    cmd.Lines[0].ProductId = chequeGoods.Id;
    cmd.PaymentMethod = PaymentMethod.Cheque;
    cmd.DueDate = null;
    cmd.ChequeCharge = new SaleChequeChargeInput { CalculatorBaseAmount = 150 * qty, CalculatorRatePercent = 10,
        CalculatorMonths = 1, AdjustmentRatePercent = 3, AdjustmentPeriodDays = 30 };
    cmd.Cheques.Add(new ChequeDto { Number = number, Amount = 165 * qty, DueDate = date.AddMonths(1) });
    return cmd;
}
var charged = await service.CreateOrderAsync(Charged(later, 2, "CH-1"));
await Reject(() => service.EditSaleChequeOrderAsync(charged.Id, Charged(earlier, 1, "CH-EARLY"), null), earlier, chequeGoods.Name);
await Reject(() => service.EditSaleChequeOrderAsync(charged.Id, Charged(later, 3, "CH-OVER"), null), later, chequeGoods.Name);
if (await db.SaleChequeCancellations.AnyAsync(c => c.SaleTransactionId == charged.Id) ||
    !(await db.Cheques.AnyAsync(c => c.TransactionId == charged.Id && c.Status == ChequeStatus.InHand)) ||
    await Picker(later, productId: chequeGoods.Id) is not { Quantity: 0m, SellableQuantity: 0m })
    throw new Exception("Rejected replacement did not roll back the return, cheque and stock.");

// A stock count *between* the old sale and the new one distinguishes a real return
// from omitting the old sale: the proposed day has one counted unit plus two returned.
var moveTo = later.AddDays(2);
await service.AdjustStockAsync(new AdjustmentCommand { WarehouseId = warehouse.Id, ProductId = chequeGoods.Id, Date = later.AddDays(1), Quantity = 1 });
if (await Picker(moveTo, charged.Id, chequeGoods.Id) is not { Quantity: 3m, SellableQuantity: 3m })
    throw new Exception("Charged edit preview did not match the dated full return.");
await service.EditSaleChequeOrderAsync(charged.Id, Charged(moveTo, 3, "CH-OK"), null);
if (await Picker(moveTo, productId: chequeGoods.Id) is not { Quantity: 0m, SellableQuantity: 0m })
    throw new Exception("Charged edit did not consume exactly the stock shown in the picker.");

// The imported opening is a dated receipt, not a second carry-forward quantity and
// not stock for a sale on the previous day. Exercise both features on the same document.
var imported = await service.SaveProductAsync(new Product { Name = "کالای افتتاحیه اکسل", Unit = "عدد" });
const decimal openingQty = 91m, unitPrice = 790_000m, openingValue = openingQty * unitPrice;
var receipt = await service.CreateOpeningStockImportAsync(new ExcelImportStockRequest
{
    OperationId = Guid.NewGuid(), WarehouseId = warehouse.Id,
    Lines = new() { new() { ProductId = imported.Id, Quantity = openingQty, Price = unitPrice } }
});
var receiptDate = await db.Transactions.Where(t => t.Id == receipt.OrderId).Select(t => t.Date).SingleAsync();
var dayAfter = receiptDate.Date.AddDays(1);
var rialKardex = new WarehousingService(db);
foreach (var from in new DateTime?[] { null, receiptDate.Date })
{
    var report = await rialKardex.GetKardexAsync(imported.Id, warehouse.Id, from, receiptDate.Date);
    if (report.OpeningQty != 0 || report.OpeningValue != 0 || report.TotalInQty != openingQty || report.TotalInValue != openingValue ||
        report.Rows.Single().DocId != receipt.OrderId || report.ClosingQty != openingQty || report.ClosingValue != openingValue)
        throw new Exception("Excel opening must be a single dated receipt, not part of the balance before the report.");
}
var nextDay = await rialKardex.GetKardexAsync(imported.Id, warehouse.Id, dayAfter, dayAfter);
if (nextDay.OpeningQty != openingQty || nextDay.OpeningValue != openingValue || nextDay.TotalInQty != 0 || nextDay.Rows.Count != 0)
    throw new Exception("After its date the receipt must be carried forward, not counted again.");
var importedSale = Sale(receiptDate.AddDays(-1), openingQty);
importedSale.Lines[0].ProductId = imported.Id;
importedSale.Lines[0].Price = unitPrice;
await Reject(() => service.CreateOrderAsync(importedSale), importedSale.Date, imported.Name);
importedSale.Date = receiptDate;
await service.CreateOrderAsync(importedSale);

Console.WriteLine("PASS: sales and the Rial Kardex respect the dated opening stock, regardless of the negative-stock setting.");
