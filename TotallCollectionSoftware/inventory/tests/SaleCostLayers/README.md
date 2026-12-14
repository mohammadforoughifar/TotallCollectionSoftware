# Costing-method profit preview — regression probes

The sales invoice profit column used to be computed from the product's average cost while the
posted document was costed with the configured method (FIFO/LIFO/Average). These probes lock the
fix: one shared engine, one set of numbers, and an explicit "estimated" state when the history is
not trustworthy.

* `python3 -m unittest discover -s tests/SaleCostLayers -p 'test*.py' -v` — no .NET needed.
  Ports `SaleCostLayers.Compute` to Python and checks the reported scenario
  (91 × 790,000 + 9 × 900,000 + 19,000 × 1,000,000 ریال; sale of 200 at 1,200,000 ریال) for all
  three methods, plus source contracts: the shared engine is used by both the posting path and the
  form preview, the preview endpoint is profit-permission protected and date based, warehouse-ledger
  products are never guessed, and the form no longer uses `AvgCost` for the profit column.
* `dotnet run --project tests/SaleCostLayers/SaleCostLayers.csproj` — the same expectations against
  the real `Inventory.Shared.SaleCostLayers` implementation (no EF/API dependency).

Expected numbers for the reported scenario:

| method | cost of 200 units | line profit |
|---|---|---|
| FIFO | 179,990,000 | 60,010,000 |
| LIFO | 200,000,000 | 40,000,000 |
| Average | 199,790,471.20 | 40,209,528.80 |

The Arena environment used for this change has no .NET SDK, so the C# probe was written but has
**not** been compiled or run here; the Python port and the source contracts were executed and pass.
A browser/API end-to-end check still needs an environment with the .NET SDK and SQL Server.
