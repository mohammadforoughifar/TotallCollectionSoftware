using Inventory.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

internal static class UpgradeChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        const string migration = "20261207000000_AddShopOrderReturns";
        foreach (var migrate in new[] { false, true })
        {
            await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
            await connection.OpenAsync();
            await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE Transactions (Id INTEGER PRIMARY KEY);
                CREATE TABLE TransactionLines (Id INTEGER PRIMARY KEY, TransactionId INTEGER REFERENCES Transactions(Id));
                INSERT INTO Transactions VALUES(1); INSERT INTO TransactionLines VALUES(1,1);
                """);
            if (migrate)
            {
                // Run just this upgrade against a populated legacy shape, never earlier, unrelated migrations.
                var migrations = db.Database.GetMigrations().ToList();
                check(migrations.Contains(migration), "EF discovers the invoice returns migration");
                var previous = migrations.TakeWhile(id => id != migration).LastOrDefault();
                await db.Database.ExecuteSqlRawAsync(db.GetService<IHistoryRepository>().GetCreateIfNotExistsScript());
                var script = db.GetService<IMigrator>().GenerateScript(previous, migration);
                await db.Database.ExecuteSqlRawAsync(script);
                check((await db.Database.GetAppliedMigrationsAsync()).Contains(migration), "EF-generated SQLite upgrade script executed and recorded");
            }
            else
            {
                // Simulate a startup repair interrupted after adding its first nullable column.
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE Transactions ADD COLUMN ReturnOfOrderId INTEGER REFERENCES Transactions(Id)");
            }
            await ShopOrderReturnSchemaV1.EnsureAsync(db);
            await ShopOrderReturnSchemaV1.EnsureAsync(db);
            await using var read = connection.CreateCommand();
            read.CommandText = """
                SELECT COUNT(*) FROM Transactions t JOIN TransactionLines l ON t.Id=l.TransactionId
                WHERE t.Id=1 AND t.ReturnOfOrderId IS NULL AND t.ReturnOperationId IS NULL AND t.ReturnedBy IS NULL
                  AND t.ReturnBalanceAfter IS NULL AND l.ReturnOfLineId IS NULL AND l.StockBeforeReturn IS NULL AND l.NonStockReturn=0
                """;
            check(Convert.ToInt32(await read.ExecuteScalarAsync()) == 1,
                $"SQLite {(migrate ? "migration then repair" : "partial then repeated repair")} leaves legacy amounts and links unknown");
        }
    }
}
