"""Source-contract checks; these do not replace a Razor build or browser smoke test."""
from pathlib import Path
import re
import unittest

SRC = Path(__file__).resolve().parents[2] / "src"
CLIENT = SRC / "Inventory.Client"
CHAT = (CLIENT / "Services/ChatClientService.cs").read_text(encoding="utf-8-sig")
LAYOUT = (CLIENT / "Layout/MainLayout.razor").read_text(encoding="utf-8-sig")


def method(source, signature, next_signature):
    return source.split(signature, 1)[1].split(next_signature, 1)[0]


class PublishConsoleErrorsTests(unittest.TestCase):
    def test_razor_discovers_native_date_close_event(self):
        handler = (CLIENT / "Shared/DpCloseEvent.cs").read_text(encoding="utf-8")
        self.assertRegex(handler, r"public\s+static\s+class\s+EventHandlers\b")
        self.assertIn('[EventHandler("ondpclose", typeof(EventArgs)', handler)
        self.assertIn('@using Inventory.Client.Shared', (CLIENT / "_Imports.razor").read_text())
        picker = (CLIENT / "Shared/DatePicker.razor").read_text()
        self.assertIn('@ondpclose="ClosePop"', picker)
        self.assertIn("new CustomEvent('dpclose', { bubbles: true })", picker)
        js = (CLIENT / "wwwroot/js/order-entry.js").read_text()
        self.assertIn("new CustomEvent('dpclose', { bubbles: true })", js)
        self.assertNotIn("new CustomEvent('ondpclose'", picker + js)

    def test_summary_is_gated_before_http(self):
        summary = method(CHAT, "public async Task<ChatSummaryDto> GetSummaryAsync()", "public async Task<ChatUploadResultDto>")
        guard = 'if (!_auth.IsLoggedIn || !_auth.Has("Chat.View")) return new();'
        self.assertIn(guard, summary)
        self.assertLess(summary.index(guard), summary.index('_api.GetAsync<ChatSummaryDto>'))

    def test_background_connection_and_sync_require_view_permission(self):
        connect = method(CHAT, "public async Task EnsureHubConnectedAsync()", "private void CreateHub()")
        self.assertIn('!_auth.Has("Chat.View")', connect)
        self.assertLess(connect.index('!_auth.Has("Chat.View")'), connect.index('CreateHub();'))
        self.assertIn('await DisposeHubAsync();', connect)
        maintenance = method(CHAT, "private async Task MaintainConnectionAsync()", "private async Task RestoreRoomsAsync")
        guard = 'if (!_auth.IsLoggedIn || !_auth.Has("Chat.View")) continue;'
        self.assertLess(maintenance.index(guard), maintenance.index('OnSyncRequested?.Invoke();'))
        auth = method(CHAT, "private async Task RefreshAuthAsync()", "private async Task DisposeHubAsync()")
        self.assertIn('_auth.IsLoggedIn && _auth.Has("Chat.View")', auth)
        self.assertIn('else await StopAsync();', auth)

    def test_layout_clears_badge_and_rejects_stale_permission_results(self):
        refresh = method(LAYOUT, "private async Task RefreshChatSummaryAsync()", "private class UnreadRes")
        self.assertLess(refresh.index('!Auth.Has("Chat.View")'), refresh.index('Chat.GetSummaryAsync()'))
        self.assertIn('chatUnreadCount = 0;', refresh)
        self.assertIn('++chatSummaryVersion;', refresh)
        self.assertRegex(refresh, r'Auth\.IsLoggedIn && Auth\.Has\("Chat.View"\)\)\s+chatUnreadCount = summary')
        self.assertIn('@if (Auth.Has("Chat.View"))', LAYOUT)

    def test_server_authorization_has_not_been_removed(self):
        controller = (SRC / "Inventory.Api/Controllers/System/ChatController.cs").read_text()
        self.assertRegex(controller, r'\[Authorize\]\s*\[RequirePermission\("Chat", "View"\)\]\s*public class ChatController')
        self.assertIn('[HttpGet("summary")]', controller)


if __name__ == "__main__":
    unittest.main()
