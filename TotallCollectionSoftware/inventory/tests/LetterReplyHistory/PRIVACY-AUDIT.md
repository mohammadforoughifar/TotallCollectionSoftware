# Letter response privacy — consumer audit

Policy: private roots belong to the responder and **direct referral sender**. A private descendant keeps that pair. Original authors, other participants, administrators and secretariat users gain no private-message access merely by being allowed to read the letter.

## Reviewed boundaries

| Consumer | Rule / result | Evidence type |
|---|---|---|
| `LetterReplyService` / `LetterRepliesController` | Source/module gate followed by author/addressee/public predicate; the same visible query is used for parents, cursor validation, paging and serialization. No hidden totals, update/delete route or admin override. | Real restricted SQLite service/controller/RBAC tests; SQL Server translation only |
| Existing internal/outgoing/incoming answer routes | Recipient-only append; expected source type 1/2/3; stable optional request key; atomic insert plus workflow snapshot. | Real service validation/concurrency; source guards for controller call sites |
| `ErjaService.GetGardeshTreeAsync` | Response text/date/approval masked for a nonparty, even when broad letter access is supplied. Referral identities/notes remain referral metadata. | Real SQLite/circulation DTO checks |
| Incoming `GetDetailAsync` / `Erjas` / aliases | Response text/date/approval masked in SQL projection before the DTO and aliases are serialized. Active root target is a current user's own referral. | Real incoming service and serialization tests |
| Internal/outgoing `MyErja`, inbox and personal archives | Existing query is limited to `ReciverUserId == userId`; other people's raw answer entities are not serialized. Whole-letter sent `HasAnswer` now considers only visible snapshots. | Source review and sent-summary guards; existing service regressions |
| Report Studio `ErjaBase` | ViewAll still grants referral rows, not private text or approval. Answered/overdue aggregates derive from the masked projection. | Source guard; not a full Report Studio runtime execution |
| AI `AiDataExplorer` | Redacted scalar referral query is the source of user filtering, count, ordering, grouping and exported cells. ViewAll/legacy admin cannot infer private values through these operations. Existing catalog fields and referral-row permissions are retained. | Real explorer/catalog on SQLite; fixture permission grants; SQL Server translation only |
| AI `LetterDetailTool` / `LetterAiService` | Consume the masked circulation DTO rather than querying raw reply text; the latter builds its context from referral notes, not answers. | Source review plus circulation tests |
| AI `answer_referral` action | Calls append service with source type 1, matching its existing `InnerLetters.Read` permission. | Source guard and real source-gate service tests; not a complete AI action confirmation workflow test |
| AI digest/briefing | Existing unanswered/deadline queries are restricted to referrals addressed to the current user. | Source review |
| `WidgetDataService` overdue KPI | Uses blank text for private answers outside the pair, before aggregation. A private answer therefore cannot change an outsider's KPI. This count means no **visible** answer, not proof that no private answer exists. | Source guard; not a full dashboard runtime execution |
| Print/archives/recipient readers/WorkOrders | Reviewed direct Erja consumers project referral notes/identities or use recipient-bound archive operations; no response history serialization added. Printing continues to use hamesh notes, not private answers. WorkOrders' one hard cleanup path targets only unread, unanswered synthetic self-referrals; new root replies mark a referral read and history FKs restrict deletion. | Source review; existing focused regressions |
| Notifications/realtime | Text sent only to the server-resolved addressee. Global events contain only the module scope, never reply text/IDs/audience. | Notification-double tests; no actual delivery test |
| Shared Razor and incoming callbacks | Encoded text/quotes; request epochs and auth cancellation; company change force reloads; retries retain their key. Incoming answers refresh reader/modal/archive history and lists only, while normal detail reload remains intact. | Real Razor/HtmlRenderer, actual parent callback interactions and synthetic Chromium fixture |

## Audit scope and limits

The review searched direct `Erja`/`Erjas`, `Answer`, `DateAnswer`, `TypeTaeed`, raw table-name and dynamic catalog consumers in the API, and traced their identified response projections. It found and closed the AI ViewAll query bypass and the overdue-count inference path. This is a focused code/test review, not a formal whole-application security certification.

The API continues to keep the latest `Erja` workflow snapshot for compatibility; it is never used as historical truth after upgrade. A new public response does not alter earlier private rows. Backfill preserves only the available old snapshot and real nullable date. Deleted history cannot be reconstructed without a backup.

No production database, live SQL Server migration, deployed auth/tenant middleware, complete API/WASM build or deployment was tested. Existing referral read-state, signatures, archive ownership, photos and permissions outside the response boundary are intentionally not redesigned. Old API nodes must not remain able to write alongside the upgraded API. Historical AI/chat/report exports already generated by older software are not retroactively purged by this change.
