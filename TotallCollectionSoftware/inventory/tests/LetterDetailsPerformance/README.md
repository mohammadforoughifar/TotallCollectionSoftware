# Letter detail loading and image-body regression checks

## Scope

The executable uses `HtmlRenderer` with the **actual linked Razor components and client services** through the existing outgoing-avatar/inner-UI harness. Transport, identities and timing are synthetic; it does not contact production HTTP or SQL and does not build the entire API.

```bash
# From TotallCollectionSoftware/inventory, with .NET 8 installed:
dotnet restore tests/LetterDetailsPerformance/LetterDetailsPerformance.csproj --disable-parallel -p:NuGetAudit=false
dotnet build tests/LetterDetailsPerformance/LetterDetailsPerformance.csproj --no-restore -m:1 -p:UseSharedCompilation=false -p:RunAnalyzers=false
dotnet tests/LetterDetailsPerformance/bin/Debug/net8.0/LetterDetailsPerformance.dll
python -m unittest discover -s tests/LetterDetailsPerformance -p 'test_*.py'
python tests/LetterDetailsPerformance/benchmark.py
```

For constrained runners, set `DOTNET_PROCESSOR_COUNT=1`, `DOTNET_gcServer=0`, `DOTNET_GCHeapHardLimit=0x40000000` and `DOTNET_GCConserveMemory=9`. The recorded focused build also used `DebugType=None`, `DebugSymbols=false`, `Optimize=true`, `Nullable=annotations` and `Features=run-nullable-analysis=never`. These test settings are not changes to production project configuration.

## Coverage

- One cached safe body for internal/outgoing cartables and the full outgoing reader; unchanged text/reference reuse, edited-text invalidation and reset on close.
- Preservation of a synthetic four-megabyte inline payload. No stored-image truncation or recompression.
- Sanitizer allow-list, executable tags/attributes/URLs, escaped markup, malformed tags, tables and raster/SVG data URL distinctions.
- `loading="lazy" decoding="async"` in sanitized reader output only; incoming/default policy unchanged.
- Progress immediately visible before delayed detail completion, advancing below 100; completion/reset/disposal and overlapping timer generations.
- Repeated pending clicks, rapid row changes, late responses, close/folder/disposal, optional metadata failures and retry.
- Late **noncancellable** attachment, read-status and signature responses cannot overwrite a newer reader or initiate subsequent stale read-status work.
- Row-menu continuations cannot open a reply against a different selected letter.
- Initial query links do not wait for unrelated cartable lists. New query links on the same component leave the guide, restart progress and cancel older requests without duplicate loads.
- Full outgoing route-ID changes, same-ID deduplication and captured-ID read-status writes. This is also the unified-secretariat/shared-archive detail route.
- Real detail services forward cancellation to the existing endpoints and retain their one-argument methods.
- Source contracts cover the legacy internal redirect, cartable/archive routes, unified-secretariat outgoing navigation and the sanitation boundary.

`benchmark.py` obtains the **pre-fix** sanitizer from commit `8b7e81929647ea9c76da5a60f2cf90dbcbe2fbac`, builds only the sanitizer/cache helpers in a temporary directory, checks 10,000 deterministic valid/malformed tag cases for byte-identical output, and reports five-sample native medians. It never changes the working tree. No timing threshold is asserted because host load varies.

## Recorded verification

See `verification.json` and `../../docs/LETTER-DETAIL-PERFORMANCE-FA.md`.

- Focused Razor/services compilation: **0 warnings, 0 errors**.
- Dedicated executable: **97 checks passed**.
- Entry-point/security source contracts: **6 tests passed**.
- Differential sanitizer comparison: **10,000 cases passed**.
- Existing real-Razor regressions: **233 passed** (45 internal, 51 outgoing, 73 incoming, 64 unified secretariat).
- Expanded existing letter/printing source suite: **284 test methods**. Current and untouched baseline both have **126 passing / 158 failing methods**, producing the same 36 assertion-failure and 178 error events, including subtests. There are **no new failure/error identities**. Many old contracts reference the absent parallel source tree; other old print assumptions also fail on baseline. These unrelated contracts/production files were not repaired in this task. Only the old inline-sanitation assertion was updated to require the new safe-cache boundary.

## Limits and acceptance checks still needed

These are native .NET/HtmlRenderer and source-contract tests, **not browser/WASM image decoding or live integration tests**. The first sanitization still allocates in proportion to the body; the fix eliminates repeated sanitization on later renders, not all initial allocation. Lazy/async image attributes are browser hints, not a memory or latency guarantee.

No full Client/API publish, production login, live HTTP/SQL, deployment or actual-user browser verification is claimed. The API-referencing `SharedSecretariatArchive` executable was not run; the 64-check linked Razor secretariat suite covers UI/archive regression only.

Manual browser acceptance after a separate authorized deployment should exercise a real large inline image, multi-image letter, menus/reply/realtime refresh, quick row/query/route switching, cancellation/retry, internal/outgoing archives and outgoing full-page/secretariat detail routes. Confirm text/images remain intact and existing print/PDF behavior and personal/shared archive boundaries remain unchanged.
