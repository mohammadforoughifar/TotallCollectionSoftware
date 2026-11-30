# Outgoing sent recipient **and signer** avatars

Read-only regression coverage for the user's expanded requirement: **show initial primary internal recipients and assigned signers together**, not signer fallback only. Each login identity appears once, with both roles when applicable. External destinations remain separate text; action/CC/later circulation or authorship alone do not qualify. Internal sent remains primary-only.

This intentionally supersedes the outgoing signer-only exclusion in the original `22cdfe2` version of this suite. It does **not** weaken the primary-recipient query, substitute arbitrary sender photos or change signer/received/detail identities.

## What executes

- The complete production `OutgoingLetterService.cs` main file and `OutgoingSentRecipientReader`; no copied/extracted query.
- Real outgoing/source/Erja/signer/user/attachment entities and shared DTOs with a restricted in-memory **relational SQLite** context.
- Actual outgoing cartable Razor, `LetterRecipientAvatars` and `UserAvatar` through the existing linked-Razor harness.
- Actual client `ApiClient`, `ListOrPaged` and outgoing service with synthetic, fail-fast HTTP responses, never production networking.
- The real combined identity query translated by **EF SQL Server 8.0.1** against the same restricted model. A connection interceptor suppresses opening; a command interceptor captures and stops the initialized command before execution. Connection state is asserted closed. No database server is required or contacted.
- Unrelated permissions/notifications/groups/email dependencies use fail-fast shapes/doubles. The separate email-registration partial is replaced by a throwing test method. This is not a full API build or production database schema.

## Coverage

The **76 dedicated checks** include:

- owner/deletion boundaries, stable paging/search/filters and page-bounded identity parameters;
- unchanged primary/root semantics, action/CC/later/work-order exclusions;
- signed and pending signers, soft deletion, signature-order/row-ID tie-breakers, duplicates/invalid IDs, same-name users, inactive users and name fallback;
- simultaneous visible recipient/signer roles, cross-role deduplication, dual-role tooltips and correctly labelled captions/counters;
- a directly issued `Test Aria / salam` fixture with no internal circulation, 1/1 signature and signer = sender;
- constant three nonempty-page reads / two empty-page reads, no heavy/sensitive columns, no tracked entities or workflow writes;
- sent and mixed-starred rows versus received/archive/signing/detail identity preservation, defensive null handling, HTML encoding and immutable input metadata;
- **11 transport checks** for nested camelCase/PascalCase fields, paged/array envelopes, older/omitted/null fields, and list-only GETs without per-row detail/signer reads;
- **3 SQL Server translation checks**, explicitly not live SQL execution;
- bounded rendering up to 1005 distinct people.

The six existing behavior suites plus six detail-entry-point checks pass separately: **371 regressions**, **447 combined**. See `verification.json` for exact counts and limits. Seven focused builds complete with zero warnings/errors; analyzers are disabled for these resource-bounded builds.

## Run

From `inventory`, with a .NET 8 SDK and Playwright/Chromium available:

```bash
export DOTNET_PROCESSOR_COUNT=1 DOTNET_gcServer=0
export DOTNET_GCHeapHardLimit=0x40000000 DOTNET_GCConserveMemory=9
export DOTNET_CLI_TELEMETRY_OPTOUT=1

dotnet restore tests/OutgoingSentRecipients/OutgoingSentRecipients.csproj \
  --disable-parallel -p:NuGetAudit=false

dotnet build tests/OutgoingSentRecipients/OutgoingSentRecipients.csproj \
  --no-restore -m:1 -p:UseSharedCompilation=false -p:RunAnalyzers=false \
  -p:DebugType=None -p:DebugSymbols=false -p:Optimize=true \
  -p:Nullable=annotations -p:Features=run-nullable-analysis=never

dotnet tests/OutgoingSentRecipients/bin/Debug/net8.0/OutgoingSentRecipients.dll \
  /path/to/evidence
python tests/OutgoingSentRecipients/browser_check.py /path/to/evidence
```

Artifacts include `outgoing-cartable-rendered.html`, `sqlserver-identity-query.sql` (generated, **never executed**), `outgoing-recipient-signer-preview.html`, `browser-checks.json` and screenshots at 390/1440px.

The browser test embeds actual production Bootstrap, app/letter CSS, icons and fonts; uses actual rendered Razor and synthetic data-URI portraits; and blocks HTTP. It checks **nine viewport widths and twelve role/count fixtures (108 rows)**: primary-only, signer-only, shared identity, mixed roles, same-name signers and no roles. It asserts that each nonempty role is represented within the three visible photos, group width/counter/tooltips stay bounded, external destinations remain separate, control/avatar/text regions do not overlap, text remains usable and reduced motion is respected. Existing internal browser tests pass at seven widths / 56 rows as well.

This does **not** exercise live Blazor/WASM events, production login/photo HTTP, production SQL Server/schema, a full Client/API publish, deployment or real email delivery. Test dates/portraits/data are fixtures. Both API and Client of this expansion must be released together by an authorized operator; no schema migration or deployment is performed by these tests.
