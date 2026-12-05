using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Inventory.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Inventory.Api.Data
{
    // Test-only restricted model. The entities and rebuild helper are linked from
    // production; no full API project or production database is used.
    public sealed class AppDbContext(DbContextOptions<AppDbContext> options,
        string targetCollation = "BINARY", string sourceCollation = "BINARY", bool partialIndex = true) : DbContext(options)
    {
        public string TargetCollation { get; } = targetCollation;
        public string SourceCollation { get; } = sourceCollation;
        public bool PartialIndex { get; } = partialIndex;
        public int? ActiveCompanyId { get; set; }
        public int SaveCalls { get; private set; }
        public DbSet<Product> Products => Set<Product>();
        public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();
        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        { SaveCalls++; return base.SaveChangesAsync(cancellationToken); }
        protected override void OnModelCreating(ModelBuilder model)
        {
            model.Entity<Product>().ToTable("Products");
            model.Entity<Product>().Property(p => p.Category).UseCollation(SourceCollation);
            model.Entity<Product>().HasIndex(p => new { p.CompanyId, p.Code }).IsUnique();
            model.Entity<ProductCategory>().ToTable("ProductCategories");
            model.Entity<ProductCategory>().Property(c => c.Name).UseCollation(TargetCollation).IsRequired();
            var index = model.Entity<ProductCategory>().HasIndex(c => new { c.CompanyId, c.Name }).IsUnique();
            if (PartialIndex) index.HasFilter("[CompanyId] IS NOT NULL");
            model.Entity<ProductCategory>().HasIndex(c => c.ParentId);
            model.Entity<Product>().HasQueryFilter(p => ActiveCompanyId == null || p.CompanyId == ActiveCompanyId);
            model.Entity<ProductCategory>().HasQueryFilter(c => ActiveCompanyId == null || c.CompanyId == ActiveCompanyId);
        }
    }
}
namespace CategoryRebuildTests
{
    public sealed class FixtureModelCacheKeyFactory : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => context is AppDbContext d
            ? (context.GetType(), d.Database.ProviderName, d.TargetCollation, d.SourceCollation, d.PartialIndex, designTime)
            : (object)(context.GetType(), designTime);
    }
    public sealed class CommandLog : DbCommandInterceptor
    {
        public List<string> Commands { get; } = new();
        public List<object?> Values { get; } = new();
        private void Record(DbCommand c) { Commands.Add(c.CommandText); Values.AddRange(c.Parameters.Cast<DbParameter>().Select(p => p.Value)); }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand c, CommandEventData e, InterceptionResult<int> r, CancellationToken ct = default)
        { Record(c); return ValueTask.FromResult(r); }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand c, CommandEventData e, InterceptionResult<DbDataReader> r, CancellationToken ct = default)
        { Record(c); return ValueTask.FromResult(r); }
    }
    public sealed class Fixture : IAsyncDisposable
    {
        public const string SyntheticCollation = "TEST_CI_AI_PAD";
        public SqliteConnection Connection { get; }
        public AppDbContext Db { get; }
        public CommandLog Log { get; } = new();
        public Fixture(string target = "BINARY", string source = "BINARY", bool partial = true, string? file = null, IInterceptor? probe = null)
        {
            Connection = new(new SqliteConnectionStringBuilder { DataSource = file ?? ":memory:", DefaultTimeout = 15, Pooling = false }.ToString());
            // This is an actual custom SQLite collation for testing target-rule
            // dispatch; it is explicitly NOT a live SQL Server collation test.
            Connection.CreateCollation(SyntheticCollation, (a, b) => CultureInfo.GetCultureInfo("en-US").CompareInfo.Compare(
                a?.TrimEnd(' '), b?.TrimEnd(' '), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType));
            Connection.Open();
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(Connection)
                .ReplaceService<IModelCacheKeyFactory, FixtureModelCacheKeyFactory>().AddInterceptors(Log);
            if (probe != null) options.AddInterceptors(probe);
            Db = new(options.Options, target, source, partial);
        }
        public async Task Init() => await Db.Database.EnsureCreatedAsync();
        public static Product Product(int id, int? company, string? category, int? categoryId = null) => new()
        { Id = id, Code = "P" + id, Name = "Synthetic product " + id, CompanyId = company, Category = category, CategoryId = categoryId, CreatedAt = new(2024, 2, 3, 4, 5, 6), PurchasePrice = 13m, SalePrice = 17m };
        public async Task<string> ProductsSnapshot() => JsonSerializer.Serialize(await Db.Products.IgnoreQueryFilters().AsNoTracking().OrderBy(p => p.Id).ToListAsync());
        public async Task<string> CategoriesSnapshot() => JsonSerializer.Serialize(await Db.ProductCategories.IgnoreQueryFilters().AsNoTracking().OrderBy(c => c.Id).ToListAsync());
        public async Task<string> IndexSnapshot()
        {
            using var command = Connection.CreateCommand();
            command.CommandText = "SELECT name || ':' || sql FROM sqlite_master WHERE type='index' AND sql IS NOT NULL ORDER BY name";
            using var reader = await command.ExecuteReaderAsync(); var rows = new List<string>();
            while (await reader.ReadAsync()) rows.Add(reader.GetString(0));
            return string.Join("\n", rows);
        }
        public async ValueTask DisposeAsync() { await Db.DisposeAsync(); await Connection.DisposeAsync(); }
    }
    public static class Expect
    {
        public static async Task<T> Throws<T>(Func<Task> call) where T : Exception
        {
            try { await call(); }
            catch (T e) { return e; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }
    }
}
