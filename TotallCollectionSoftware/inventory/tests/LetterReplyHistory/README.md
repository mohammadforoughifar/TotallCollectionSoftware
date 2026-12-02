# Append-only letter reply history

This focused harness links the **real** history entity/model/schema upgrade, append service, shared controller and RBAC base, legacy incoming detail/circulation services, client request-key helper and real Razor components. It does not reference/build the complete API project.

## Accepted behavior

- Internal, incoming and outgoing letters use the same append-only `LetterReplies` store and detail-footer conversation.
- Root responses remain recipient-only. The three existing answer routes keep their module `Read` gate and now bind the expected source type. A direct referrer can continue by replying to a visible message, even if not the original creator.
- A private root is visible to its author and **direct referral sender** only. Admin, original creator and secretariat privileges never bypass per-message privacy. A private reply keeps its parent's exact audience; public parents may be narrowed to a private two-party reply.
- Parent text/author/ID are projected only through the same visible-row predicate. Privacy filtering precedes paging and serialization. Hidden/foreign parents and cursors are rejected without returning their metadata.
- Compatibility consumers are protected too: circulation/incoming detail mask private answer text/date/approval; sent summaries and Report Studio mask response existence; the overdue dashboard KPI is based on visible answers. The AI data explorer projects a redacted referral query **before** filtering/counting/sorting/grouping/export, including for `ViewAll` and legacy administrators. Referral metadata and authorized public answers remain available. Its internal-letter answer action is bound to source type 1, matching its existing module permission.
- New messages never update earlier `LetterReplies` rows. `Erja.Answer`, `ShowForAll`, `TypeTaeed` and `DateAnswer` remain a **latest workflow snapshot**, not the history source. Thread follow-ups do not change approvals/signatures/read workflow state.
- Per-author request IDs deduplicate retries and concurrent submissions. Reusing an ID for changed content is rejected. Updated clients retain the same key and draft after ambiguous failures. Old clients without a request key remain compatible but cannot receive retry deduplication guarantees.

## Data upgrade and operation

`LetterReplySchemaV1.Configure` is registered with `AppDbContext`, and `EnsureAsync` is called from the common startup initializer after the existing office tables. Both SQLite and SQL Server receive additive, idempotent table/index creation and backfill. SQL Server uses a transaction-scoped application lock and locked absence check. The history and latest workflow snapshot are saved atomically.

Backfill preserves the one **currently available** legacy answer for a referral, including its visibility, approval and exact nullable saved date. It never invents earlier overwritten text or missing timestamps. Restoring genuinely lost replies requires a historical backup. Legacy text is not trimmed or truncated. A write-time fallback also preserves late-imported legacy snapshots before appending.

Deployment is **not performed by this task**. Before applying to a real installation, take a verified database backup, update the API and Client together (all API nodes), and validate the upgrade against a staging copy for the site's database provider. There is no destructive down-migration; reverting code must not drop the history table. Old API binaries still contain the old overwrite implementation, so do not keep them serving writes alongside the new API. Startup data upgrades require the same schema permissions as the application's other additive repairs.

## API

- `GET api/letter-replies/{inner|incoming|outgoing}/{sourceId}?beforeId={visibleReplyId}` returns a latest/older page of 30 visible rows, chronologically ascending within the page, plus visible-only `HasOlder`, `BeforeId`, `CanReply` and optional recipient-owned `AnswerErjaId`.
- Ordering is `(CreatedAt, Id)`; unknown legacy dates are explicitly null and sort before known dates. The stable visible cursor can traverse equal timestamps without duplicates. Service page size is clamped to 1–50; the public controller fixes the normal size.
- `POST api/letter-replies/{kind}/{sourceId}` accepts `ParentReplyId`, plain `Text`, `ShowForAll`, and a nonempty `RequestId` GUID. Author/audience are resolved on the server. Parent privacy can narrow, never widen.
- The existing `api/{letters|incoming-letters|outgoing-letters}/erja/{id}/answer` routes accept an optional `RequestId` and append new roots. No history update/delete endpoint exists.
- `NoStore` prevents history response caching. Letter-level authorization and message-level visibility are separate. Existing broad outgoing/unified-secretariat detail access is preserved without private-message privileges.

## Client behavior

All five concrete detail surfaces use `LetterConversation` (the internal dedicated route redirects into its cartable; unified incoming secretariat reuses the incoming modal). The footer provides photos/default portraits, encoded multiline text, parent quotes, private/public badges, known/unknown dates, older-page loading, retry and a reply composer. Selecting a message focuses its composer. Private parent privacy controls are locked; the server enforces the same rule independently.

History is fetched separately from image-heavy letter detail. Root and thread submissions do not reload the full letter body; recipient root forms start blank, not as edits of the last response. Incoming response callbacks refresh the reader/modal/archive conversation and lists without fetching full detail; normal edit/reload retains its existing detail refresh. `OnAnswered` replaces, rather than duplicates, the legacy `OnSubmitted` fallback. Account/letter switches cancel/ignore stale history results and late send acknowledgements. The existing company selector performs a full page reload, so no conversation state survives that boundary. Existing referral, attachment, signature, personal-photo and sole-self-signer row policies remain unchanged.

## Run

```sh
dotnet restore tests/LetterReplyHistory/LetterReplyHistory.csproj --disable-parallel -p:NuGetAudit=false
dotnet build tests/LetterReplyHistory/LetterReplyHistory.csproj --no-restore -m:1 -p:UseSharedCompilation=false -p:RunAnalyzers=false
dotnet tests/LetterReplyHistory/bin/Debug/net8.0/LetterReplyHistory.dll /absolute/artifacts
python tests/LetterReplyHistory/source_contracts.py
```

For interactive browser testing of the **real shared Razor** against synthetic data:

```sh
# Run from the inventory directory; this fixture binds port 5187, never production.
dotnet tests/LetterReplyHistory/bin/Debug/net8.0/LetterReplyHistory.dll --serve
python tests/LetterReplyHistory/browser_check.py --url http://127.0.0.1:5187 --output /absolute/browser-artifacts
```

The browser helper requires Playwright/Chromium and host browser dependencies. Browser data and accounts are synthetic. Do not run the fixture as a production application. `make_preview.py --url http://127.0.0.1:5187 --output /absolute/preview.html` exports the real Razor fixture into a read-only, self-contained Persian preview with embedded assets; it is not a replacement for the server-side authorization tests.

## Validation boundaries

SQLite runs real queries, upgrades, backfills, atomic failures and concurrent retries. SQL Server checks compile real LINQ to SQL and capture/suppress the provider-specific upgrade command with the connection closed: **not a live SQL Server migration/execution test**. Controller checks execute the actual controller/RBAC methods and DTO serialization with fixture principals, not the deployed authentication middleware. The AI tests link the real explorer/catalog and text/date utilities; AI permission decisions are fixture grants and unrelated catalog entities are name-only shells outside the test model. UI/browser checks compile and interact with real Razor plus synthetic services; they do not prove a complete production WASM/API release. No full application build, deployment, production database write or email-delivery test is claimed. `source_contracts.py` guards startup/route/report/list/dashboard/AI-action integration edits outside the restricted executable backend model. Notifications occur after commit: a transport failure can report an error despite a saved response; request-key retry prevents duplicate history but this is not an outbox or notification-delivery guarantee.

The executable emits `checks.json` in its artifact directory. The interactive browser script emits a separate `verification.json` in its own output directory. The versioned `verification.json` beside this README is the aggregate verification record, not either raw result file. See `PRIVACY-AUDIT.md` for the reviewed response consumers and delivery evidence for exact source hashes.
