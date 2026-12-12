# Published client console regressions

## Source-contract checks (Python, no .NET SDK required)

From the repository root:

```sh
python3 -m unittest discover -s TotallCollectionSoftware/inventory/tests/PublishConsoleErrors -p 'test_*.py' -v
```

These check custom-event discovery conventions and permission guards. They do **not** compile Razor, run SignalR, or simulate a browser.

## Release/browser checks before deployment

1. Build and publish the client and API using the normal deployment process. Deploy the matching client `_framework` files together; do not edit `blazor.webassembly.js` or only copy a single application DLL.
2. Load the external HTTPS address/port and confirm that the browser uses the new service-worker version. If needed, unregister the old worker/clear this site's cached assets and reload (clearing all site storage also removes local login/settings).
3. Sign in as a user without `Chat.View`. On a non-chat page, wait at least 40 seconds, navigate to another page, and open the notifications panel. There should be no chat summary requests or chat hub negotiations, while normal notifications still work. The chat badge/button should be absent.
4. Sign in as a user with `Chat.View`. Check summary requests succeed, new messages update the badge, and reconnecting the network still restores the chat connection. Server permission checks must remain enabled.
5. Open a page containing `DatePicker` (e.g. an order form). It must render without `InvalidCharacterError`. Open the calendar, choose a date, reopen it, click outside it, and verify it closes. Also exercise the order-entry keyboard flow which dispatches `dpclose`.
6. Sign out and sign in as the other user without reloading. The previous user's badge/connection must not persist.

A 403 response alone does not prove an external-port or CORS problem. The chat controller explicitly requires `Chat.View`; inspect the response body if a permitted user still gets a 403 (effective server-side roles may differ from the locally cached login permissions). Sign out/in after permission changes. Do not grant chat access just to silence the console or disable API authorization.

## Root causes addressed

- `MainLayout` initialized chat and refreshed its badge regardless of chat permission; the maintenance loop repeatedly requested sync. Client-side guards now match `Chat.View` in the API and skip background chat work for users without it.
- Razor custom DOM event discovery requires a public `EventHandlers` class and the directive name `ondpclose` in `EventHandlerAttribute`. The native JavaScript event is still `dpclose`; the existing bubbling dispatches are unchanged.
