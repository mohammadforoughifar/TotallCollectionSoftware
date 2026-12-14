# Shop invoice returns

Run from the `inventory` directory (the C# probes require the .NET 8 SDK and restored project dependencies):

```sh
python3 -m unittest discover -s tests/ShopOrderReturns -p 'test_*.py'
dotnet run --project tests/ShopOrderReturns/ShopOrderReturns.csproj
dotnet run --project tests/SaleChequeCharge/SaleChequeCharge.csproj
dotnet run --project tests/ShopInvoiceEnhancements/ShopInvoiceEnhancements.csproj
```

`Program.cs` posts ordinary sales and purchase returns to an in-memory SQLite database through `InventoryService`. It checks the original invoice, remaining quantities, unit rules, discounts/VAT, stock and kardex, party balances, separate purchase interest, period reports, idempotent replay and tenant scope. A return credits/debits the trading account; it does **not** automatically move cash or replace a cheque. The balance and stock shown in return history are snapshots, not today's balances.

`ReturnEndpointChecks.cs` exercises the controllers and both action filters attached to the ordinary return endpoints against persisted RBAC grants. The action on the source invoice requires update permission (posting creates a separate return document): `Orders.Create` and report access alone must not suffice. The two shop manage permissions apply only to the corresponding side. The tests also revoke `Orders.ViewProfit` without replacing the principal and verify the report values, cheque filter and sale cost/profit disclosure. These are direct calls, not tests of routing, JWT authentication or the entire HTTP pipeline.

`UpgradeChecks.cs` executes the EF-generated SQLite migration script against populated legacy tables and also resumes a partial startup repair. `test_schema.py` independently checks the SQLite keys, indexes and defaults. Neither validates a SQL Server installation.

## Hosted acceptance checks

Use a test company, not a production ledger. The four routes are `/orders/sale`, `/orders/purchase`, `/operations/reports/orders/sale` and `/operations/reports/orders/purchase`. The [four-view reference](../../docs/prototypes/invoice-returns-preview.html) is illustrative; the application must use the company's documents.

- On desktop and mobile, preview a partial return, post it, open its history and then exhaust the remaining quantity. Verify the opposite stock signs for sale and purchase, and that neither a second click nor replay creates a second return.
- Post a sale or purchase invoice and then return it on the same day. The return must carry the browser's current clock (not `00:00`) and appear **after** its source invoice in Kardex; repeat for a sale with a cheque charge.
- Reproduce the reported Kardex sequence: opening/previous stock `19092`, sale `200`, then sale return `100`. The rows must read `19092 → 18892 → 18992` in both quantity and rial Kardex, including when the return was saved by an older build at `00:00`. A legacy row must use its persisted registration time only when valid; a mismatched server clock must never move it back above its invoice.
- Register another sale of the same product later that afternoon, then preview an earlier same-day return. Its before/after stock must stop at the return's exact hour and agree with the corresponding Kardex row; purchase-return sellable limits must still protect stock needed by later issues.
- With a slow request, open a sale invoice or return, switch to purchase and **back to sale** before the response arrives. No old dialog should reopen. Repeat while the report refreshes after a successful post; the new ledger row should be present once.
- Search for a term with more than ten matching ledger rows. Print from page two. The preview must include **all matching** rows, no unrelated rows, and the expanded trend table. Close it: the same search and page must remain selected.
- Sign in as a report-only reader and a side-specific manager. Check the reader's customer statement print, disabled return action, restricted report totals and redacted sale cost. Check that only the manager of the corresponding side can post. Repeat with a different active company.
- Before deployment, build the client and API with the SDK, then test the migration and repeated startup against a backed-up copy of a representative SQL Server database. Check existing invoice/return rows, protected links and thousandth-unit quantities. The SQLite checks above are not a substitute for that upgrade.
