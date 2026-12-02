"""Regression contracts for reading old private chat attachments."""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "src" / "Inventory.Api"
SERVICE = (ROOT / "Services/Chat/ChatAttachmentService.cs").read_text()
SETTINGS = (ROOT / "appsettings.json").read_text()
CONTROLLER = (ROOT / "Controllers/System/ChatController.cs").read_text()
PROGRAM = (ROOT / "Program.cs").read_text()


class ChatLegacyRoots(unittest.TestCase):
    def test_configured_old_folder_is_checked_for_guid_files_as_well(self):
        candidates = SERVICE.split("private IEnumerable<string> NewFileCandidates(Guid id)", 1)[1].split(
            "private IEnumerable<string> LegacyFileCandidates", 1)[0]
        self.assertIn("_root,", candidates)
        self.assertIn("_legacyRoot,", candidates)
        self.assertIn('Path.Combine(_contentRoot, "App_Data", "chat")', candidates)
        self.assertIn("NewFileCandidates(id).Skip(1)", SERVICE)
        self.assertIn("ResolveExisting(id)", SERVICE)
        self.assertIn("_legacyRoot,", SERVICE.split("var newRoots = new[]", 1)[1].split("var legacyRoots", 1)[0])

    def test_old_public_urls_still_resolve_from_legacy_root_through_authorized_route(self):
        legacy = SERVICE.split("private IEnumerable<string> LegacyFileCandidates", 1)[1].split(
            "private async Task RequireAccessAsync", 1)[0]
        self.assertIn("_legacyRoot,", legacy)
        self.assertIn("await RequireAccessAsync(userId, message.ConversationId)", SERVICE)
        self.assertIn("LegacyFileCandidates(leaf).FirstOrDefault(File.Exists)", SERVICE)
        self.assertIn('IsLegacyPublicPath(ctx.Request.Path.Value)', PROGRAM)
        self.assertIn('FileResponseAsync(() => _files.GetMessageFileAsync(CurrentUserId, id)', CONTROLLER)

    def test_settings_do_not_claim_that_app_data_is_the_default(self):
        self.assertIn('Path.Combine(_webRoot, "uploads", "chat")', SERVICE)
        self.assertIn('خالی = wwwroot/uploads/chat', SETTINGS)
        self.assertIn('Files__ChatLegacyRoot', SETTINGS)


if __name__ == "__main__":
    unittest.main()
