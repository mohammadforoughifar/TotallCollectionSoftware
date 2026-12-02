# Outgoing list avatars and complete detail/circulation identities

Approved follow-up to `44a1b13`:

- **Sent:** original primary internal recipients + signers.
- **Signing:** original author + signers (`author_and_signers`).
- If the current login user is one of multiple distinct signers, reserve a visible photo slot for them, plus the base role and another signer.
- If the current user is the only distinct signer, hide that user across **all row roles**, including author/primary (`hide_self_entirely`). Preserve other people; if none remain, render no avatar/default frame or reserved photo space.
- This is list-only. **Details and circulation retain everyone**, including sole-self signers and later circulation senders/recipients. Received/referrer and internal-cartable semantics stay unchanged.

## Coverage

**144 dedicated checks** cover the original simultaneous-role feature plus the new rule, through:

- Complete production `OutgoingLetterService.cs` sent/signing/detail methods and identity readers; no extracted/copied queries.
- Real queried entities/DTOs with a restricted relational SQLite model. Related-source relationships are configured so the actual detail projection compiles. Incoming-letter related metadata is a minimal fixture shape, not its production entity/schema.
- Real `OutgoingListAvatarPolicy`, outgoing Razor, shared avatars and the new complete detail-roster component. Auth identities are synthetic and can be varied independently.
- **18 actual client transport checks:** 11 sent and 7 signing; real `ApiClient`/`ListOrPaged`, synthetic HTTP. camelCase/PascalCase, array/page envelopes, old/missing/null metadata; no inferred signer identity from counts or names.
- **6 SQL Server translation-only checks** against the restricted model for the actual sent and signing identity queries. Connection opening is suppressed; commands are captured/stopped before execution; the connection remains closed. No SQL server/network is contacted.
- All-depth authorized detail participants, role deduplication, inactive users, later stations and sender-only users. An orphan historical sender fixture proves the new enrichment does not alter the original recipient query or receiver access.
- Actual complete detail roster in cartable and standalone/unified-secretariat readers, including old-response fallback and HTML encoding; signature-image preview retained.
- Actual circulation component in all three views: all senders/recipients/signers, multi-signer and sole-self/no-internal-circulation cases; existing read-only call behavior preserved.
- Pure/current-user/actual-Razor cases: priority beyond the first three, duplicate signer rows, distinct same-name users, unknown current user, deleted/invalid IDs, independent recipient/author roles, stale/missing metadata, mutable current identity, immutable input arrays and unchanged counts/permissions/status.

The only old-contract assertion intentionally changed is signing-row rendering: it now shows **author plus signers** when metadata is available. Existing received/archive/starred-referrer assertions remain. Other-author and old-response cases keep their known author photo.

Six existing suites plus six route contracts pass separately: **371 regressions; 515 combined checks**. Seven focused builds have zero warnings/errors with analyzers disabled for resource limits. See `verification.json`.

## Run

From `inventory` with .NET 8 and Playwright/Chromium:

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

dotnet tests/OutgoingSentRecipients/bin/Debug/net8.0/OutgoingSentRecipients.dll /path/to/evidence
python tests/OutgoingSentRecipients/self_visibility_browser.py /path/to/evidence
python tests/OutgoingSentRecipients/browser_check.py /path/to/evidence
```

Artifacts: `self-{sent,signing}-preview.html`, `complete-detail-preview.html`, rendered Razor, screenshots, `self-browser-checks.json`, existing combined-role previews, and generated SQL files (**never executed**).

Browser coverage uses production Bootstrap/app/letter CSS, icons/fonts, actual rendered Razor and synthetic data-URI portraits with HTTP blocked:

- sent/signing: **9 widths / 180 rows**, twenty explicit expected-ID/self/count fixtures; exact visible IDs, no empty frame or reserved avatar area, capped photos, counter fitting, role presence and no row/control/text overflow;
- complete detail roster: all eight fixture identities visible, uncapped, at nine widths;
- original combined-role regression: nine widths / 108 rows;
- internal regression: seven widths / 56 rows;
- reduced motion respected.

## Boundaries

This is not a full API/Client publish, production SQL Server/schema validation, live WASM/photo HTTP or deployment. The unrelated email-registration partial and services use fail-fast doubles. Existing full-build/visitor issues are not retried/repaired. Both API and Client must be released together by an authorized operator; no schema migration is required. Test dates/data/portraits are synthetic.
