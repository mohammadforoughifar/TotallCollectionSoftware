using Inventory.Api.Services;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Db = Inventory.Api.Data;

internal static class DirectScrapPostingChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new Db.AppDbContext(new DbContextOptionsBuilder<Db.AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var service = new InventoryService(db, NullLogger<InventoryService>.Instance);
        var warehouse = new Db.Warehouse { Name = "انبار ثبت مستقیم" };
        var product = new Db.Product { Name = "کالای ضایعات", Code = "DIRECT-SCRAP", Unit = "عدد" };
        var reason = new Db.ScrapReason { Name = "شکستگی" };
        db.AddRange(warehouse, product, reason);
        await db.SaveChangesAsync();
        db.Transactions.Add(new Db.Transaction
        {
            Type = TransactionType.Purchase, Number = "DIRECT-SCRAP-PURCHASE", WarehouseId = warehouse.Id,
            Date = DateTime.Today.AddDays(-1),
            Lines = new() { new Db.TransactionLine { ProductId = product.Id, Quantity = 5, Price = 1250 } }
        });
        await db.SaveChangesAsync();

        var input = new ScrapPostInput
        {
            OperationId = Guid.NewGuid(), WarehouseId = warehouse.Id, Date = DateTime.Today,
            Description = "ثبت مستقیم چندردیفی",
            Lines = new()
            {
                new() { ProductId = product.Id, ProductName = product.Name, Quantity = 2, ReasonId = reason.Id, ReasonName = reason.Name },
                new() { ProductId = product.Id, ProductName = product.Name, Quantity = 1, ReasonId = reason.Id, ReasonName = reason.Name }
            }
        };
        var posted = await service.PostScrapAsync(input);
        var retry = await service.PostScrapAsync(input);
        db.ChangeTracker.Clear();
        var movement = await db.Transactions.Include(t => t.Lines).SingleAsync(t => t.Id == posted.TransactionId);
        var stock = await db.Stocks.SingleAsync(s => s.WarehouseId == warehouse.Id && s.ProductId == product.Id);
        check(posted.TransactionId == retry.TransactionId && posted.Number == retry.Number &&
              movement.Type == TransactionType.Scrap && movement.ReturnOperationId == input.OperationId &&
              movement.Lines.Count == 2 && movement.Lines.All(l => l.UnitCostSnapshot == 1250m) &&
              stock.Quantity == 2m && await db.Transactions.CountAsync(t => t.Type == TransactionType.Scrap) == 1,
            "direct multi-line scrap posts atomically, deducts stock, snapshots cost, and safely retries");

        var overstock = new ScrapPostInput
        {
            OperationId = Guid.NewGuid(), WarehouseId = warehouse.Id, Date = DateTime.Today,
            Lines = new() { new() { ProductId = product.Id, Quantity = 3, ReasonId = reason.Id, ReasonName = reason.Name } }
        };
        try { await service.PostScrapAsync(overstock); throw new Exception("direct scrap allowed insufficient stock"); }
        catch (InvalidOperationException)
        {
            check(await db.Transactions.CountAsync(t => t.Type == TransactionType.Scrap) == 1 &&
                  (await db.Stocks.SingleAsync(s => s.WarehouseId == warehouse.Id && s.ProductId == product.Id)).Quantity == 2m,
                "direct posting rejects insufficient stock without a partial document");
        }
    }
}
