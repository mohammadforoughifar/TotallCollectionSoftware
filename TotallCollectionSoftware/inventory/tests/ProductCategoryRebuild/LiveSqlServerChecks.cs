using System.Text.Json;
using Inventory.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace CategoryRebuildTests;

/// <summary>
/// Optional integration suite. Requires an explicitly supplied disposable SQL Server
/// with CREATE DATABASE permission. Never uses the application's configuration.
/// Creates and drops only a random test database, not any caller-named database.
/// </summary>
public static class LiveSqlServerChecks
{
    public static async Task Run(Action<bool, string> check, string artifacts)
    {
        var supplied = Environment.GetEnvironmentVariable("CATEGORY_REBUILD_SQLSERVER");
        if (string.IsNullOrWhiteSpace(supplied))
            throw new InvalidOperationException("--sqlserver requires CATEGORY_REBUILD_SQLSERVER for a disposable test server; do not use production.");
        var adminString = new SqlConnectionStringBuilder(supplied) { InitialCatalog = "master", Pooling = false };
        await using var admin = new SqlConnection(adminString.ConnectionString); await admin.OpenAsync();
        var name = "CategoryRebuildTests_" + Guid.NewGuid().ToString("N");
        await Exec(admin, $"CREATE DATABASE [{name}] COLLATE Latin1_General_100_CS_AS;");
        var testString = new SqlConnectionStringBuilder(adminString.ConnectionString) { InitialCatalog = name };
        try
        {
            foreach (var target in new[] { "Latin1_General_100_CI_AS", "Latin1_General_100_CI_AI", "Latin1_General_100_CS_AS", "Latin1_General_100_BIN2" })
            {
                await using var db = Context(testString.ConnectionString, target);
                await db.Database.EnsureCreatedAsync();
                db.ProductCategories.Add(new() { CompanyId = 1, Name = "Dahua", Description = "Keep", SortOrder = 7, IsActive = false, CreatedAt = new(2020, 1, 2) });
                // Let SQL Server assign identity IDs for fixture rows.
                var products = new[]
                {
                    Fixture.Product(1, 1, "DAHUA"), Fixture.Product(2, 1, "Dahua   "),
                    Fixture.Product(3, 1, "Fresh"), Fixture.Product(4, 1, "FRESH  "), Fixture.Product(5, 2, "DAHUA"),
                    Fixture.Product(6, null, "Unowned"), Fixture.Product(7, 0, "ZeroOwner"),
                    Fixture.Product(8, 1, "CAFÉ"), Fixture.Product(9, 1, "CAFE")
                };
                foreach (var product in products) { product.Id = 0; db.Products.Add(product); }
                await db.SaveChangesAsync(); db.ChangeTracker.Clear();
                var original = JsonSerializer.Serialize(await db.ProductCategories.AsNoTracking().OrderBy(c => c.Id).ToListAsync());
                var productSnapshot = JsonSerializer.Serialize(await db.Products.AsNoTracking().OrderBy(p => p.Id).ToListAsync());
                var expected = target.EndsWith("CI_AI", StringComparison.Ordinal) ? 3 : target.EndsWith("CI_AS", StringComparison.Ordinal) ? 4 : 6;
                check(await ProductCategoryRebuilder.RebuildAsync(db) == expected, $"LIVE SQL Server {target}: case/accent/trailing-space/company reconstruction follows target column ({expected} inserts)");
                var categories = await db.ProductCategories.AsNoTracking().OrderBy(c => c.Id).ToListAsync();
                check(JsonSerializer.Serialize(categories.Take(1)) == original && categories.Count(c => c.CompanyId == 2) == 1
                    && !categories.Any(c => c.CompanyId is null or <= 0), $"LIVE SQL Server {target}: existing category stays unchanged and ownership is explicit");
                check(JsonSerializer.Serialize(await db.Products.AsNoTracking().OrderBy(p => p.Id).ToListAsync()) == productSnapshot,
                    $"LIVE SQL Server {target}: all original product fields/links preserved");
                var snapshot = JsonSerializer.Serialize(categories);
                check(await ProductCategoryRebuilder.RebuildAsync(db) == 0
                    && JsonSerializer.Serialize(await db.ProductCategories.AsNoTracking().OrderBy(c => c.Id).ToListAsync()) == snapshot,
                    $"LIVE SQL Server {target}: second sequential startup is an exact no-op");
                for (var i = 0; i < 20; i++)
                {
                    var p = Fixture.Product(100 + i, 3, "Race-" + i); p.Id = 0; db.Products.Add(p);
                }
                await db.SaveChangesAsync(); db.ChangeTracker.Clear();
                var ready = 0; var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<int> Rebuild() => Task.Run(async () =>
                {
                    await using var worker = Context(testString.ConnectionString, target);
                    if (Interlocked.Increment(ref ready) == 2) gate.SetResult();
                    await gate.Task; return await ProductCategoryRebuilder.RebuildAsync(worker);
                });
                var counts = await Task.WhenAll(Rebuild(), Rebuild());
                check(counts.Sum() == 20 && counts.Count(n => n == 0) == 1 && await db.ProductCategories.CountAsync(c => c.CompanyId == 3) == 20,
                    $"LIVE SQL Server {target}: simultaneous independent transactions insert each new pair only once");
                await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.Products; DROP TABLE dbo.ProductCategories;");
            }
            await File.WriteAllTextAsync(Path.Combine(artifacts, "live-sqlserver.json"), JsonSerializer.Serialize(new
            { completed = true, data = "synthetic in an isolated random test database", collation_cases = 4, connection_string_recorded = false }, new JsonSerializerOptions { WriteIndented = true }));
        }
        finally
        {
            // name is generated above, never supplied by a user or configuration.
            await Exec(admin, $"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}];");
        }
    }
    private static AppDbContext Context(string connection, string target) => new(
        new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connection, sql => sql.CommandTimeout(90))
            .ReplaceService<IModelCacheKeyFactory, FixtureModelCacheKeyFactory>().Options, target, "Latin1_General_100_BIN2");
    private static async Task Exec(SqlConnection connection, string sql)
    { await using var cmd = connection.CreateCommand(); cmd.CommandText = sql; cmd.CommandTimeout = 90; await cmd.ExecuteNonQueryAsync(); }
}
