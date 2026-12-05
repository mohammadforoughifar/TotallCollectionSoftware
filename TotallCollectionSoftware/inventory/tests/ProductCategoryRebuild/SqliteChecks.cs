using System.Data;
using System.Data.Common;
using System.Text.Json;
using System.Transactions;
using Inventory.Api.Data;
using Inventory.Shared;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CategoryRebuildTests;

public static class SqliteChecks
{
    public static async Task Run(Action<bool, string> check, string artifacts)
    {
        foreach (var partial in new[] { false, true }) await MixedOwners(check, artifacts, partial);
        await Collations(check);
        await Failures(check);
        await Concurrent(check, artifacts);
    }
    private static async Task MixedOwners(Action<bool, string> check, string artifacts, bool partial)
    {
        await using var f = new Fixture(Fixture.SyntheticCollation, "BINARY", partial); await f.Init();
        var oldDate = new DateTime(2003, 2, 1, 4, 5, 6);
        f.Db.ProductCategories.AddRange(
            new() { Id = 40, CompanyId = 1, Name = "Root", Description = "unchanged parent", CreatedAt = oldDate },
            new() { Id = 41, CompanyId = 1, Name = "Dahua", ParentId = 40, Description = "keep", IsActive = false, Code = "OLD", SortOrder = 37, Valuation = (ValuationMethod)1, CreatedAt = oldDate },
            new() { Id = 42, CompanyId = null, Name = "UnownedExisting", CreatedAt = oldDate });
        var attack = "Camera'); DROP TABLE Products;--";
        f.Db.Products.AddRange(
            Fixture.Product(1, 1, "DAHUA", 41), Fixture.Product(2, 1, "Dahua   ", 41),
            Fixture.Product(3, 2, "DAHUA"), Fixture.Product(4, 2, "dahua  "),
            Fixture.Product(5, 1, "Café"), Fixture.Product(6, 1, "CAFE"),
            Fixture.Product(7, 1, "Fresh  "), Fixture.Product(8, 1, "fresh"),
            Fixture.Product(9, null, "UnownedOnly"), Fixture.Product(10, 0, "ZeroOwner"), Fixture.Product(11, -2, "InvalidOwner"),
            Fixture.Product(12, 1, null), Fixture.Product(13, 1, ""), Fixture.Product(14, 1, "   "),
            Fixture.Product(15, 77, "ExplicitOwner"), Fixture.Product(16, 1, attack),
            Fixture.Product(17, 1, "  Leading Spaces"), Fixture.Product(18, 1, new string('گ', 100)),
            Fixture.Product(19, 1, "UnownedExisting"));
        await f.Db.SaveChangesAsync(); f.Db.ChangeTracker.Clear();
        var old = await f.CategoriesSnapshot(); var products = await f.ProductsSnapshot(); var indexes = await f.IndexSnapshot();
        var saves = f.Db.SaveCalls; var began = DateTime.Now; f.Log.Commands.Clear(); f.Log.Values.Clear();
        var inserted = await ProductCategoryRebuilder.RebuildAsync(f.Db); var ended = DateTime.Now;
        var categories = await f.Db.ProductCategories.AsNoTracking().OrderBy(c => c.Id).ToListAsync();
        var tag = partial ? "partial index" : "full index";
        check(inserted == 8, $"{tag}: inserted only eight genuinely missing owner/name pairs");
        check(categories.Count(c => c.CompanyId == 1 && c.Name.StartsWith("Dahua", StringComparison.Ordinal)) == 1
            && categories.Single(c => c.Id == 41).Name == "Dahua", $"{tag}: existing Dahua matches DAHUA/trailing spaces using target database collation");
        check(categories.Count(c => c.CompanyId == 2) == 1 && categories.Single(c => c.CompanyId == 2).Name == "DAHUA",
            $"{tag}: same name in another company creates exactly one separately owned category");
        check(categories.Count(c => c.Name is "Café" or "CAFE") == 1 && categories.Any(c => c.Name == "Café"),
            $"{tag}: missing accent/case variants deduplicate with the target rule, not source DISTINCT");
        check(categories.Count(c => c.Name.TrimEnd(' ').Equals("fresh", StringComparison.OrdinalIgnoreCase)) == 1 && categories.Any(c => c.Name == "Fresh  "),
            $"{tag}: trailing-space equivalents use earliest product spelling without trimming stored text");
        check(!categories.Any(c => c.Name is "UnownedOnly" or "ZeroOwner" or "InvalidOwner")
            && categories.Count(c => c.CompanyId == null) == 1, $"{tag}: null/zero/negative owners are not guessed or assigned a default");
        check(categories.Any(c => c.CompanyId == 77 && c.Name == "ExplicitOwner"), $"{tag}: explicit product owner is copied, not replaced with first/default/active company");
        check(!categories.Any(c => c.Name.Length == 0 || c.Name.All(ch => ch == ' ')), $"{tag}: null/empty/space-only names do not create empty categories");
        check(categories.Any(c => c.Name == attack) && categories.Any(c => c.Name == "  Leading Spaces") && categories.Any(c => c.Name == new string('گ', 100)),
            $"{tag}: quotes, SQL-looking text, leading spaces and full-length Unicode remain literal data");
        check(categories.Any(c => c.CompanyId == 1 && c.Name == "UnownedExisting") && categories.Any(c => c.CompanyId == null && c.Name == "UnownedExisting"),
            $"{tag}: an unowned category does not falsely satisfy an owned product's category");
        check(JsonSerializer.Serialize(categories.Where(c => c.Id <= 42)) == old, $"{tag}: existing IDs/names/parent/active/code/sort/valuation/timestamps preserved exactly");
        check(await f.ProductsSnapshot() == products, $"{tag}: every product field and CategoryId link remains unchanged");
        check(await f.IndexSnapshot() == indexes, $"{tag}: original indexes remain byte-for-byte unchanged");
        var fresh = categories.Where(c => c.Id > 42).ToList();
        check(fresh.All(c => c.CompanyId > 0 && c.IsActive && c.ParentId == null && c.Code == null && c.Description == null
            && c.SortOrder == 0 && c.Valuation == null && c.CreatedAt >= began && c.CreatedAt <= ended), $"{tag}: new roots have the original constructor defaults and a bound creation timestamp");
        check(f.Db.SaveCalls == saves && f.Db.ChangeTracker.Entries().Count() == 0, $"{tag}: rebuild does not call SaveChanges or create tracked categories/default-company assignments");
        var insertCommand = f.Log.Commands.Single(c => c.Contains("ON CONFLICT"));
        check(insertCommand.Contains("@p0") && !insertCommand.Contains(attack) && f.Log.Values.Any(v => v is DateTime), $"{tag}: timestamp is parameterized; category strings never become SQL text");
        var complete = await f.CategoriesSnapshot();
        check(await ProductCategoryRebuilder.RebuildAsync(f.Db) == 0 && await f.CategoriesSnapshot() == complete, $"{tag}: second sequential startup inserts nothing and preserves every row");
        check(f.Db.Database.CurrentTransaction == null && f.Connection.State == ConnectionState.Open, $"{tag}: helper releases its transaction and preserves a caller-open connection");
        await File.WriteAllTextAsync(Path.Combine(artifacts, partial ? "sqlite-partial-rebuild.sql" : "sqlite-full-rebuild.sql"), insertCommand);
    }
    private static async Task Collations(Action<bool, string> check)
    {
        foreach (var target in new[] { "BINARY", "NOCASE", "RTRIM", Fixture.SyntheticCollation })
        {
            await using var f = new Fixture(target, "NOCASE"); await f.Init();
            f.Db.ProductCategories.Add(new() { CompanyId = 1, Name = "Dahua" });
            f.Db.Products.AddRange(Fixture.Product(1, 1, "DAHUA"), Fixture.Product(2, 1, "Dahua "),
                Fixture.Product(3, 1, "New"), Fixture.Product(4, 1, "new"), Fixture.Product(5, 1, "New "));
            await f.Db.SaveChangesAsync(); f.Db.ChangeTracker.Clear();
            var expected = target switch { "BINARY" => 5, "NOCASE" => 3, "RTRIM" => 3, _ => 1 };
            var actual = await ProductCategoryRebuilder.RebuildAsync(f.Db);
            check(actual == expected, $"SQLite {target}: destination comparison wins over different Products.Category collation ({expected} inserts)");
            check(await ProductCategoryRebuilder.RebuildAsync(f.Db) == 0, $"SQLite {target}: repeated run remains idempotent under its own equality rules");
        }
        await using var empty = new Fixture(); await empty.Init();
        check(await ProductCategoryRebuilder.RebuildAsync(empty.Db) == 0, "Empty installation is a successful no-op");
        empty.Db.Products.Add(Fixture.Product(1, null, "NoOwner")); await empty.Db.SaveChangesAsync(); empty.Db.ChangeTracker.Clear();
        check(await ProductCategoryRebuilder.RebuildAsync(empty.Db) == 0 && !await empty.Db.ProductCategories.AnyAsync(), "Installation containing only unowned products creates no guessed categories");
        var tracked = await empty.Db.Products.SingleAsync(); tracked.CompanyId = 8; tracked.Category = "UNSAVED";
        var saves = empty.Db.SaveCalls;
        check(await ProductCategoryRebuilder.RebuildAsync(empty.Db) == 0 && empty.Db.SaveCalls == saves && empty.Db.ChangeTracker.HasChanges(),
            "Rebuild neither flushes nor discards an unrelated caller's unsaved tracked edits");
    }
    private static async Task Failures(Action<bool, string> check)
    {
        await using var f = new Fixture(); await f.Init();
        f.Db.Products.AddRange(Fixture.Product(1, 1, "A-New"), Fixture.Product(2, 1, "Z-Fail"));
        await f.Db.SaveChangesAsync(); f.Db.ChangeTracker.Clear();
        var products = await f.ProductsSnapshot();
        await f.Db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_new_category BEFORE INSERT ON ProductCategories WHEN NEW.Name='Z-Fail' BEGIN SELECT RAISE(ABORT,'synthetic insertion failure'); END;");
        await Expect.Throws<SqliteException>(() => ProductCategoryRebuilder.RebuildAsync(f.Db));
        check(!await f.Db.ProductCategories.AnyAsync() && await f.ProductsSnapshot() == products, "Failure part-way through insert rolls back all new categories without changing products");
        check(f.Db.Database.CurrentTransaction == null, "Failed rebuild disposes its transaction rather than leaving a startup lock held");
        await f.Db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_new_category;");
        check(await ProductCategoryRebuilder.RebuildAsync(f.Db) == 2, "Retry after a real constraint failure can safely complete the untouched rebuild");
        await f.Db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX TestOtherConstraint ON ProductCategories(Name);");
        f.Db.Products.Add(Fixture.Product(3, 2, "A-New")); await f.Db.SaveChangesAsync(); f.Db.ChangeTracker.Clear();
        var rows = await f.CategoriesSnapshot();
        await Expect.Throws<SqliteException>(() => ProductCategoryRebuilder.RebuildAsync(f.Db));
        check(await f.CategoriesSnapshot() == rows, "Targeted ON CONFLICT does not hide a different unique-constraint failure or remove its index");
        await f.Db.Database.ExecuteSqlRawAsync("DROP INDEX TestOtherConstraint;");
        foreach (int company in new[] { 0, 1, 2 })
        {
            f.Db.ActiveCompanyId = company; f.Log.Commands.Clear();
            await Expect.Throws<InvalidOperationException>(() => ProductCategoryRebuilder.RebuildAsync(f.Db));
            check(f.Log.Commands.Count == 0 && f.Db.Database.CurrentTransaction == null, $"Request company {company}: startup-only repair refuses cross-company SQL before opening a transaction");
        }
        f.Db.ActiveCompanyId = null;
        await using (var outer = await f.Db.Database.BeginTransactionAsync())
        {
            await Expect.Throws<InvalidOperationException>(() => ProductCategoryRebuilder.RebuildAsync(f.Db));
            check(ReferenceEquals(f.Db.Database.CurrentTransaction, outer), "Externally owned transaction is rejected without committing or rolling it back");
            await outer.RollbackAsync();
        }
        using (var ambient = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
        {
            await Expect.Throws<InvalidOperationException>(() => ProductCategoryRebuilder.RebuildAsync(f.Db));
            check(f.Db.Database.CurrentTransaction == null, "Ambient transaction is rejected before provider operations");
        }
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Expect.Throws<OperationCanceledException>(() => ProductCategoryRebuilder.RebuildAsync(f.Db, cancelled.Token));
        check(f.Db.Database.CurrentTransaction == null && await f.CategoriesSnapshot() == rows, "Cancelled invocation leaves no partial insert or held transaction");
        await using var unsupported = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("unsupported").Options);
        await Expect.Throws<NotSupportedException>(() => ProductCategoryRebuilder.RebuildAsync(unsupported));
        check(true, "Unknown/nonrelational provider is rejected, not silently given SQL Server syntax");
    }
    private static async Task Concurrent(Action<bool, string> check, string artifacts)
    {
        var file = Path.Combine(artifacts, "concurrent-" + Guid.NewGuid().ToString("N") + ".sqlite");
        await using (var seed = new Fixture(Fixture.SyntheticCollation, file: file))
        {
            await seed.Init(); await seed.Db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
            int id = 0;
            for (var company = 1; company <= 2; company++)
            for (var category = 1; category <= 20; category++)
                seed.Db.Products.AddRange(Fixture.Product(++id, company, "Camera" + category), Fixture.Product(++id, company, "CAMERA" + category + "  "));
            await seed.Db.SaveChangesAsync();
        }
        // SQLite async ADO calls execute synchronously. Force real transaction
        // overlap instead of merely scheduling two tasks on a one-core test runner.
        ThreadPool.GetMinThreads(out var oldWorkers, out var oldIo);
        ThreadPool.SetMinThreads(Math.Max(4, oldWorkers), oldIo);
        var gate = new WriterGate();
        Task<int> Run(bool first) => Task.Run(async () =>
        {
            await using var worker = new Fixture(Fixture.SyntheticCollation, file: file, probe: new WriterProbe(gate, first));
            return await ProductCategoryRebuilder.RebuildAsync(worker.Db);
        });
        var firstRun = Run(true); Task<int>? secondRun = null;
        bool overlapped = false, blocked = false;
        try
        {
            await gate.FirstLocked.Task.WaitAsync(TimeSpan.FromSeconds(10));
            secondRun = Run(false);
            await gate.SecondAttempt.Task.WaitAsync(TimeSpan.FromSeconds(10));
            overlapped = !firstRun.IsCompleted && !secondRun.IsCompleted;
            blocked = await Task.WhenAny(gate.SecondLocked.Task, Task.Delay(150)) != gate.SecondLocked.Task;
        }
        finally { gate.ReleaseFirst.TrySetResult(); }
        var results = await Task.WhenAll(firstRun, secondRun!);
        ThreadPool.SetMinThreads(oldWorkers, oldIo);
        check(overlapped, "Concurrency probe forces one real write transaction to stay open while the other rebuild starts");
        check(blocked && gate.SecondLocked.Task.IsCompleted, "Second SQLite writer cannot acquire the transaction until the first releases it");
        await using var verify = new Fixture(Fixture.SyntheticCollation, file: file);
        var rows = await verify.Db.ProductCategories.AsNoTracking().ToListAsync();
        check(results.Sum() == 40 && results.Count(n => n == 0) == 1, "Two independently connected simultaneous startup tasks converge to 40 inserts and one no-op");
        check(rows.Count == 40 && rows.Count(r => r.CompanyId == 1) == 20 && rows.Count(r => r.CompanyId == 2) == 20,
            "Concurrent startup yields exactly one category per destination-equivalent owner/name pair");
        check(await verify.Db.Products.CountAsync() == 80 && rows.All(c => c.Name.StartsWith("Camera", StringComparison.Ordinal)),
            "Concurrent runs preserve products and deterministic earliest spelling");
        check(await ProductCategoryRebuilder.RebuildAsync(verify.Db) == 0, "A third startup after concurrent completion is still a no-op");
        await File.WriteAllTextAsync(Path.Combine(artifacts, "concurrency.json"), JsonSerializer.Serialize(new { results, categories = rows.Count, products = 80, independent_connections = 2 }, new JsonSerializerOptions { WriteIndented = true }));
    }
    private sealed class WriterGate
    {
        public TaskCompletionSource FirstLocked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondAttempt { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondLocked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirst { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private sealed class WriterProbe(WriterGate gate, bool first) : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection c, TransactionStartingEventData e,
            InterceptionResult<DbTransaction> result, CancellationToken ct = default)
        { if (!first) gate.SecondAttempt.TrySetResult(); return ValueTask.FromResult(result); }
        public override async ValueTask<DbTransaction> TransactionStartedAsync(DbConnection c, TransactionEndEventData e, DbTransaction transaction,
            CancellationToken ct = default)
        {
            if (first)
            {
                gate.FirstLocked.TrySetResult();
                await gate.ReleaseFirst.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            }
            else gate.SecondLocked.TrySetResult();
            return transaction;
        }
    }
}
