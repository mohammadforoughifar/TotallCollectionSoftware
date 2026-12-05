# Company/collation-safe startup category reconstruction

## Scope

`DbInitializer` delegates its legacy product-category rebuild to `ProductCategoryRebuilder.RebuildAsync`. This is an **insert-only startup repair**, not a category cleanup, rename, merge, reparenting operation or product-link migration. Existing category IDs/names/metadata and all product fields, including `CategoryId`, stay untouched. The `(CompanyId, Name)` unique index is retained. No other startup reconstruction is changed.

## Rules

- Reconstruct missing pairs using each product's **explicit positive `CompanyId`**. NULL, zero and negative owners are skipped; no default company is inferred. Positive IDs are copied as recorded, not reassigned based on active-company order. This does not validate or repair orphaned positive ownership IDs.
- The preceding existing `SalesCompanySchemaV1` single-company ownership/backfill rule is unchanged. This helper itself never assigns ownership to an unowned product.
- SQL Server obtains `ProductCategories.Name`'s actual `sys.columns.collation_name`, resolves it through `sys.fn_helpcollations()`, and uses that canonical engine token in both candidate partitioning and the target existence check. `COLLATE` requires an unquoted literal token: bracket quoting and SQL parameterization are not valid in that grammar position. No user-supplied identifier or category text is interpolated.
- Candidate duplicates are grouped in the database by `(CompanyId, Category COLLATE <target>)`. The earliest product ID supplies the original spelling. Do not substitute CLR `OrdinalIgnoreCase`, source `DISTINCT`, a hard-coded collation or `DATABASE_DEFAULT`; these can disagree with the destination column.
- SQLite uses target-column equality (`c.Name` on the left), plus a **targeted** composite-key `ON CONFLICT DO NOTHING`, letting the destination unique index deduplicate source rows. Both full and existing non-null-company partial indexes are supported. Other constraint errors are not hidden. SQLite's native/custom collation rules remain its own; it is not forced to behave like SQL Server.
- NULL, empty and space-only category labels are skipped. Existing/new spelling is otherwise not trimmed or normalized. Creation time is passed as a bound parameter and new category defaults match the existing entity (active root, null parent/code/description/valuation, sort zero).

## Concurrency and failure handling

The helper owns an EF transaction inside the configured execution strategy. SQL Server takes a transaction-owned exclusive application lock and uses `UPDLOCK,HOLDLOCK` on the target absence check; this serializes rebuild instances and protects missing keys against concurrent category writers. SQLite's provider uses a non-deferred writer transaction and the unique target is the final arbiter. Repeated execution is idempotent.

A command/lock/constraint failure or cancellation propagates and disposes/rolls back the helper transaction, including when the connection was already open. No broad duplicate-error catch, `MERGE`, index drop or `SaveChanges` call is used. Request/company-scoped contexts and ambient/external transactions are rejected: this cross-company operation is deliberately startup-only. Existing database/provider timeouts still apply; a legitimate timeout remains an error, not silently successful reconstruction.

## Focused verification

```sh
# Run from inventory. This compiles real helper/entities, not the complete API.
dotnet restore tests/ProductCategoryRebuild/ProductCategoryRebuild.csproj --disable-parallel
dotnet build tests/ProductCategoryRebuild/ProductCategoryRebuild.csproj --no-restore -m:1 -p:UseSharedCompilation=false
dotnet tests/ProductCategoryRebuild/bin/Debug/net8.0/ProductCategoryRebuild.dll /absolute/artifacts
python tests/ProductCategoryRebuild/source_contracts.py
```

The default suite executes real SQLite transactions/queries with the actual production helper and entities in a restricted relational model. It covers existing `Dahua` vs product `DAHUA`, identical names across companies, trailing spaces, target/source collation mismatch, accent-sensitive behavior, full/partial unique indexes, two sequential and simultaneous runs, complete existing-row/product snapshots, errors/cancellation and scope boundaries. A custom SQLite collation exercises combined case/accent/padding rules; it does **not** prove SQL Server collation behavior.

SQL Server verification in the default suite uses the real EF SQL Server provider over a **simulated ADO transport**, transaction lifecycle probes and the Microsoft T-SQL parser. Both the outer batch and the actual parsed/expanded dynamic statement are syntax checked. This is **not a live SQL Server execution/locking test**. Source contracts guard the common startup call and the untouched mapping boundary. No full API/application build, deployment or production database changes are claimed. See `verification.json` for the recorded executed results.

## Optional live SQL Server integration

Only on a disposable SQL Server, supply `CATEGORY_REBUILD_SQLSERVER` through your secure environment configuration, then run:

```sh
dotnet tests/ProductCategoryRebuild/bin/Debug/net8.0/ProductCategoryRebuild.dll /absolute/artifacts --sqlserver
```

The explicit `--sqlserver` flag is mandatory. The account needs `CREATE DATABASE`; the test creates a fresh random `CategoryRebuildTests_<guid>` database and drops **only that database** in a `finally` block. It never reads the application's connection string. Four actual target collations, a different source/default collation, repeated and simultaneous rebuilds are tested. Connection strings are not logged. An interrupted process can leave the clearly named synthetic test database behind for manual cleanup. Do not point this at a production server.

Before applying the corrected API to a real installation, take a verified backup and run the live fixture/staging startup against the site's supported SQL Server version/collation. No SQL cleanup or removal of `DAHUA`/the unique index is required by this repair.
