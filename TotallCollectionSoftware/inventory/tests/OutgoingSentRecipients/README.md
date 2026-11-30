# Outgoing sent primary-recipient avatars

Focused, read-only regression coverage for the approved **initial primary internal recipients** scope. External destinations remain text; action/CC/later circulation and signer-only people do not become primary-recipient photos.

## What executes

- The complete production `OutgoingLetterService.cs` main file and new `OutgoingSentRecipientReader`, not copied/extracted LINQ.
- Real outgoing/source/Erja/signer/user/attachment entities and shared DTOs, using an intentionally restricted in-memory **relational SQLite** context.
- Actual outgoing cartable Razor, shared `LetterRecipientAvatars` and `UserAvatar` through the existing linked-Razor harness.
- Unrelated permissions/notifications/groups/email dependencies are fail-fast shapes/doubles. The separate email-registration partial is not compiled; it is replaced by a throwing test method. This is not a full API build or the production database schema.
- Existing UI and detail-loading suites are rerun separately; see `verification.json` for results and limitations.

The 46 checks cover owner/deletion boundaries, stable paging and filters, primary-only/root/deduplication semantics, same-name distinct users, null/whitespace names, inactive historical users, excluding signer-only/free-text copies/work-order referrals, preserving signature/read/archive metadata, constant query counts and page-bounded parameters, no heavy/sensitive columns or tracked writes, old JSON compatibility, sent/starred/inbox/archive/signing/detail identities, encoded names, missing metadata and bounded large groups.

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

The browser test embeds actual production Bootstrap, app/letter CSS, icons and font files. It uses actual rendered Razor, synthetic data-URI portraits and blocked HTTP. It checks nine viewport widths (including both sides of the 480px mobile breakpoint), eight recipient counts (0/1/2/3/7/15/1000/1005), horizontal overflow, minimum usable text width, control/avatar/text separation, counter fit, independent external-destination labels, exact bounded image counts and reduced motion. It saves self-contained preview HTML, top/bottom screenshots at 390/1440px and `browser-checks.json`.

This does **not** exercise live Blazor/WASM events, production login/photo HTTP, SQL Server, a full Client/API publish, deployment, or real email delivery. A preview is evidence, not a deployed application. Test dates and portraits are fixtures.
