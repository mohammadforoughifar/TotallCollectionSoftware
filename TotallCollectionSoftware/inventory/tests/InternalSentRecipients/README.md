# Internal sent-letter recipient avatars

Approved scope: **initial primary recipients only** (`Type == "گیرنده"`, root circulation entries). Exclude action referrals, CC/هامش, deleted entries and later circulation. Deduplicate by real login-user ID, not display name.

## Run

From `TotallCollectionSoftware/inventory`, using .NET 8:

```bash
dotnet restore tests/InternalSentRecipients/InternalSentRecipients.csproj --disable-parallel -p:NuGetAudit=false
dotnet build tests/InternalSentRecipients/InternalSentRecipients.csproj --no-restore -m:1 -p:UseSharedCompilation=false -p:RunAnalyzers=false
dotnet tests/InternalSentRecipients/bin/Debug/net8.0/InternalSentRecipients.dll tests/InternalSentRecipients/artifacts

# Optional offline layout validation with Playwright/Chromium:
python -m pip install playwright
python -m playwright install --with-deps chromium --only-shell
python tests/InternalSentRecipients/browser_check.py tests/InternalSentRecipients/artifacts
```

Resource-constrained verification used `DOTNET_PROCESSOR_COUNT=1`, `DOTNET_gcServer=0`, `DOTNET_GCHeapHardLimit=0x40000000`, `DOTNET_GCConserveMemory=9`, and build properties `DebugType=None`, `DebugSymbols=false`, `Optimize=true`, `Nullable=annotations`, `Features=run-nullable-analysis=never`. No production project/build configuration was changed.

## What is real versus synthetic

- The complete production `InnerLetterService`, `InternalSentRecipientReader`, internal-letter/recipient/user/attachment entities and shared DTOs are compiled directly, not copied into tests.
- The actual `GetSentAsync` and recipient batch query run on **relational SQLite** with a small test `AppDbContext`. Notification/group/file-store dependencies and unused outgoing/incoming/HR entity types are test doubles; other service operations are not exercised.
- The real Razor cartable, shared avatar component, existing `UserAvatar`, client services and dependencies are linked via the existing `LetterDetailsPerformance`/avatar harnesses. HTTP, identities and renderer timing are synthetic.
- Browser checks load the **actual HtmlRenderer output and production letter CSS/fonts** in Chromium. Portraits are synthetic data-URI fixtures; no production image endpoint is contacted. This is offline DOM/CSS verification, **not live Blazor/WASM interaction or production SQL Server**.

## Recorded results

- Focused compilation: **0 warnings / 0 errors**.
- **35 dedicated checks passed**: recipient semantics, stable ordering/deduplication, authorization/archive/pagination/search/filter preservation, same-name users, username/default-photo fallbacks, safe encoded labels, capped image elements/tooltips/counter, actual sent/starred/inbox/detail Razor identities.
- Nonempty sent page: **3 reads total** (count, paged list, one metadata read), independent of row count. Empty recipient population performs no query. No body, password or photo-path columns are selected; rendering rows never calls the detail endpoint.
- **336 existing regression checks passed**: 97 detail-performance/lifecycle, 45 internal avatars, 51 outgoing avatars, 73 incoming avatars, 64 unified-secretariat checks, plus 6 detail route/security source contracts.
- **7 Chromium viewport widths / 56 rendered rows passed**: 320, 360, 390, 480, 768, 1024, 1440 pixels; cases 0, 1, 2, 3, 7, 15, 1000, 1005 recipients. No horizontal row/page overflow or avatar/text overlap; groups stay within 96px; no more than 3 images; counter text fits; reduced-motion rule works.

At most three photos appear. The remainder uses a compact badge; above 999 remaining users it shows `۹۹۹+` while the exact count stays in the accessible label/tooltip. Tooltips show at most twelve names plus the remaining count, avoiding huge tooltip text. The received-row photo remains the direct sender/referrer; the reader header remains the original author.

No full Client/API build or publish, production login/HTTP/SQL Server validation, database migration or deployment is claimed. Both API and client need the separately authorized application release for real recipient photos; a client facing older list metadata uses the named default instead of guessing a sender photo.
