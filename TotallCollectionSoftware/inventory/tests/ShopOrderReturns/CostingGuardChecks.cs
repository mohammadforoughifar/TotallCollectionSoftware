using Inventory.Api.Services;
using Inventory.Shared;
using Inventory.Shared.Dtos;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Db = Inventory.Api.Data;

internal static class CostingGuardChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new Db.AppDbContext(new DbContextOptionsBuilder<Db.AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var service = new InventoryService(db, NullLogger<InventoryService>.Instance);
        var warehouse = new Db.Warehouse { Name = "انبار" };
        var product = new Db.Product { Name = "کالا", Code = "TEST", Unit = "عدد" };
        db.AddRange(warehouse, product); await db.SaveChangesAsync();
        db.Transactions.Add(new Db.Transaction { Type = TransactionType.Initial, Number = "INIT", WarehouseId = warehouse.Id,
            Date = DateTime.Today, Lines = new() { new() { ProductId = product.Id, Quantity = 1, Price = 100 } } });
        await db.SaveChangesAsync();
        var settings = await service.GetSettingsAsync();
        check(!settings.CostingMethodLocked, "opening balance alone does not lock costing");
        settings.CostingMethod = "FIFO";
        await service.SaveSettingsAsync(settings);
        check((await service.GetSettingsAsync()).CostingMethod == "FIFO", "administrator can change costing before operations");
        await using (var rollback = await db.Database.BeginTransactionAsync())
        {
            db.Transactions.Add(new Db.Transaction { Type = TransactionType.Purchase, Number = "ROLLBACK", WarehouseId = warehouse.Id,
                Date = DateTime.Today, Lines = new() { new() { ProductId = product.Id, Quantity = 1, Price = 100 } } });
            await db.SaveChangesAsync();
            await rollback.RollbackAsync();
        }
        db.ChangeTracker.Clear();
        check(!(await service.GetSettingsAsync()).CostingMethodLocked, "rolled-back operation does not lock costing");
        db.Transactions.Add(new Db.Transaction { Type = TransactionType.Purchase, Number = "BUY", WarehouseId = warehouse.Id,
            Date = DateTime.Today, Lines = new() { new() { ProductId = product.Id, Quantity = 1, Price = 100 } } });
        await db.SaveChangesAsync();
        settings = await service.GetSettingsAsync();
        check(settings.CostingMethodLocked, "purchase locks costing");
        settings.CostingMethod = "LIFO";
        try { await service.SaveSettingsAsync(settings); throw new Exception("cost change accepted"); }
        catch (InvalidOperationException) { check((await service.GetSettingsAsync()).CostingMethod == "FIFO", "locked costing cannot change"); }
        db.ChangeTracker.Clear();
        var buy = await db.Transactions.Include(t => t.Lines).SingleAsync(t => t.Number == "BUY");
        db.Transactions.Remove(buy); await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        check((await service.GetSettingsAsync()).CostingMethodLocked, "deleting the first movement cannot reopen costing");
        var warehouseService = new WarehousingService(db);
        var warehouseSettings = await warehouseService.GetWarehousingSettingsAsync();
        warehouseSettings.CostingMethod = "LIFO";
        try { await warehouseService.SaveWarehousingSettingsAsync(warehouseSettings); throw new Exception("secondary settings bypass accepted"); }
        catch (InvalidOperationException) { check((await service.GetSettingsAsync()).CostingMethod == "FIFO", "secondary warehouse endpoint cannot change costing"); }
    }
}
