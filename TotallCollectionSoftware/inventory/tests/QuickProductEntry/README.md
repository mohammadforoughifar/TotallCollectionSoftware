# Quick product/service entry

Run from the inventory directory:

```sh
dotnet run --project tests/QuickProductEntry/QuickProductEntry.csproj
```

The harness links the **actual production Razor** for `QuickProductModal`, `OrderForm` and the repair pages, along with their actual shared components and client services. It references the complete production Shared project. `HtmlRenderer` runs lifecycle and event handlers against synthetic service doubles; the real `ProductService`/`ApiClient` transport is tested against an in-memory HTTP handler. No production network request, database, invoice, SMS or stock write is performed.

Coverage includes purchase goods-only mode; sale goods/services; repair row identity; preserving other rows, manual prices, party/date/notes/payment/device fields and the upstream manual commission; returned ID/price/unit metadata; stock rules; explicit create/price permissions and independent lookup permissions; unit/group/whole-rial validation; inline errors; cancellation; duplicate clicks; stale responses; callback retry; repair warranty flags; active-company headers and the existing products endpoint.

## Recorded verification on current main

The feature was integrated onto `252cd85` without overwriting newer upstream work. The sale form's manual commission and the repair form's compact layout are retained.

- **95 feature checks pass:** 36 dialog, 14 purchase, 19 sale, 11 repair, 9 permissions and 6 real-client/in-memory transport checks. Focused harness build: 0 errors / 0 warnings with the constrained build settings below.
- **117 existing regression tests:** 113 pass and the same 4 source-contract failures occur on both this feature and an untouched archive of current main; no errors. No additional failures appear in this comparison. The inherited failing tests concern shortcut asset scope/version, local search-input contracts, an optional purchase-pricing source contract and an older pricing permission/date-resolver expectation.
- The existing repair-layout test's expected column label is updated from the stock-part wording to `کالا / خدمت (اختیاری)`. No layout assertion is removed; all seven columns and the upstream alignment structure remain.
- Keyboard source review: the quick dialog is a sibling of the repair intake, so the root-scoped `repairFormKeyboard` handler does not receive its input events. Existing shop shortcuts select the topmost visible modal for F1/Esc rather than the parent. The modal's busy guard rejects another save or dismissal while its request is in flight. No shared JavaScript was changed. This is source review, not browser execution.

## Full-system limitations

The user explicitly requested **no visitor-module fixes**. Earlier Shared compile blockers were fixed independently upstream; this harness no longer needs visitor source exclusions. Subsequent upstream updates were preserved, including the repair redesign, manual commission and live dashboard changes.

The latest full API build exceeded the environment's **600-second limit** before completion; the full Client build was not reached. After environment recovery, the user chose focused revalidation and a normal main push **without repeating the full build**. Therefore full-system build/publish success is **not verified for this revision**; earlier full-build results must not be attributed to the current main.

Browser end-to-end, production HTTP/SQL integration, API startup, publish and deployment were not performed. The 95 checks above are not substitutes for those validations.

Constrained build used for the recorded focused verification:

```sh
DOTNET_PROCESSOR_COUNT=1 DOTNET_gcServer=0 DOTNET_GCHeapHardLimit=0x50000000 \
DOTNET_GCConserveMemory=9 \
  dotnet build tests/QuickProductEntry/QuickProductEntry.csproj -m:1 \
  -p:UseSharedCompilation=false -p:RunAnalyzers=false \
  -p:DebugType=None -p:DebugSymbols=false -p:Optimize=true \
  -p:Nullable=annotations -p:Features=run-nullable-analysis=never
```
