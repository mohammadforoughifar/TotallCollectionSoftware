using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// Startup-only, insert-only reconstruction of legacy product category names.
/// The destination database's equality rules, not a CLR string comparer, decide
/// which (CompanyId, Name) pairs already exist. Never updates existing rows.
/// </summary>
public static class ProductCategoryRebuilder
{
    public static async Task<int> RebuildAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        // Raw SQL intentionally sees all companies at startup. Do not reuse this
        // cross-company repair from a request with an active (or denied) company.
        if (db.ActiveCompanyId.HasValue)
            throw new InvalidOperationException("Product category reconstruction is only allowed outside a company-scoped request.");
        if (db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null)
            throw new InvalidOperationException("Product category reconstruction must own its transaction.");
        var sqlite = db.Database.IsSqlite();
        if (!sqlite && !db.Database.IsSqlServer())
            throw new NotSupportedException("Product category reconstruction requires SQLite or SQL Server.");

        var createdAt = DateTime.Now;
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // Disposal rolls back on SQL errors, lock failure or cancellation,
            // including when the caller already has the connection open. SQLite's
            // provider starts a non-deferred write transaction; competing startup
            // instances wait for the writer rather than upgrading a read snapshot.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            int inserted;
            if (sqlite)
                inserted = await db.Database.ExecuteSqlRawAsync(SqliteSql, new object[] { createdAt }, cancellationToken);
            else
            {
                // Enumerate the non-composable batch before reading its scalar.
                var result = await db.Database.SqlQueryRaw<int>(SqlServerSql, createdAt).ToListAsync(cancellationToken);
                inserted = result.Single();
            }
            await transaction.CommitAsync(cancellationToken);
            return inserted;
        });
    }

    // c.Name is the left operand, so its declared collation controls existence.
    // The *target* composite unique index de-duplicates the incoming rows too,
    // even when Products.Category has a different collation. The conflict target
    // matches both the normal unique index and the legacy non-null-owner index.
    // Other uniqueness, NOT NULL, CHECK and FK errors are not swallowed.
    internal const string SqliteSql = """
INSERT INTO "ProductCategories"
    ("CompanyId", "Name", "ParentId", "Description", "IsActive", "CreatedAt", "Code", "SortOrder", "Valuation")
SELECT p."CompanyId", p."Category", NULL, NULL, 1, {0}, NULL, 0, NULL
FROM "Products" AS p
WHERE p."CompanyId" > 0 AND p."Category" IS NOT NULL
  AND length(trim(p."Category")) > 0
  AND NOT EXISTS (
      SELECT 1 FROM "ProductCategories" AS c
      WHERE c."CompanyId" = p."CompanyId" AND c."Name" = p."Category")
ORDER BY p."Id"
ON CONFLICT ("CompanyId", "Name") WHERE "CompanyId" IS NOT NULL DO NOTHING;
""";

    // COLLATE needs an unquoted literal token, not a SQL parameter or a bracketed
    // identifier. Resolve the destination metadata through the engine's built-in
    // collation catalog before using that canonical token. No product text or
    // caller-supplied identifier is interpolated. DATABASE_DEFAULT and the source
    // column may differ from the destination's actual equality rules.
    internal const string SqlServerSql = """
DECLARE @lockResult int;
EXEC @lockResult = sys.sp_getapplock
    @Resource = N'Inventory.ProductCategoryRebuilder',
    @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 60000;
IF @lockResult < 0
    THROW 51001, 'Could not acquire the product category reconstruction lock.', 1;

DECLARE @nameCollation sysname;
SELECT @nameCollation = c.collation_name
FROM sys.columns AS c
WHERE c.object_id = OBJECT_ID(N'dbo.ProductCategories', N'U') AND c.name = N'Name';
SET @nameCollation = (SELECT h.name FROM sys.fn_helpcollations() AS h WHERE h.name = @nameCollation);
IF @nameCollation IS NULL
    THROW 51002, 'ProductCategories.Name collation could not be determined.', 1;

DECLARE @createdAt datetime2 = {0};
DECLARE @inserted int = 0;
DECLARE @sql nvarchar(max) = N'
;WITH candidates AS (
    SELECT p.CompanyId, p.Category,
        ROW_NUMBER() OVER (
            PARTITION BY p.CompanyId, p.Category COLLATE ' + @nameCollation + N'
            ORDER BY p.Id) AS rn
    FROM dbo.Products AS p
    WHERE p.CompanyId > 0 AND p.Category IS NOT NULL AND LEN(p.Category) > 0
)
INSERT INTO dbo.ProductCategories
    (CompanyId, Name, ParentId, Description, IsActive, CreatedAt, Code, SortOrder, Valuation)
SELECT p.CompanyId, p.Category, NULL, NULL, 1, @createdAt, NULL, 0, NULL
FROM candidates AS p
WHERE p.rn = 1 AND NOT EXISTS (
    SELECT 1 FROM dbo.ProductCategories AS c WITH (UPDLOCK, HOLDLOCK)
    WHERE c.CompanyId = p.CompanyId
      AND c.Name = p.Category COLLATE ' + @nameCollation + N');
SET @inserted = @@ROWCOUNT;';
EXEC sys.sp_executesql @sql, N'@createdAt datetime2, @inserted int OUTPUT',
    @createdAt = @createdAt, @inserted = @inserted OUTPUT;
SELECT @inserted AS [Value];
""";
}
