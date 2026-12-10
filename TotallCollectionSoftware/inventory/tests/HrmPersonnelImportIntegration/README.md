# Personnel import integration harness

Run from repository project root:

```
dotnet run --project inventory/tests/HrmPersonnelImportIntegration/HrmPersonnelImportIntegration.csproj
```

Uses the actual HrPersonnelController, HrmControllerBase, import service, relevant personnel entities and EF mappings, real MVC HTTP routing and ClosedXML workbook generation and parsing, and isolated in-memory SQLite databases. The test exercises blank sample, preview with no writes, valid and invalid branch selections, forged fields, repeated import, active/inactive user gate, branch-scoped actual list, manual creation and forced rollback on save failure. It never connects to a real production database.

This is not the complete application: AppDbContext, RBAC base and authentication are test substitutes; reporting/PDF dependencies unused by these tests are stubs. SQL Server, actual authorization permissions, browser UI, concurrency and uncertain-commit idempotency are not tested. Running restore also exposes known vulnerabilities reported by NuGet for ImageSharp 3.1.12, the same version referenced by the API.

The harness also links the actual legacy branch assignment controller and audit model, testing listing/search, authorization gate with test identities, validation, assignment, stale requests, historical-row preservation and atomic audit rollback. SQL Server schema source is compiled but its DDL is not executed. It does not test real production auth, real SQL Server concurrency or a browser.

Branch calendar tests use the actual new controller/service and SQLite to verify branch isolation, no fallback between years, required fields, exceptions, weekday mapping, leap day, invalid values and authorization using test identities. The older attendance, leave and payroll services are not connected to this calendar and are not covered by these tests.

The harness also exercises the attendance engine through the real HTTP controller: fail-closed rebuild (409, no daily rows) while any active person lacks a branch, full Persian month rebuild (including the 31-day bug fix), branch exception => تعطیل and back, punch preflight 409 without a calendar (nothing saved), leave-day counting from the branch calendar with and without a branch exception. The self-service punch/leave path uses the same shared validation helpers but is not driven through its own HTTP route here.
