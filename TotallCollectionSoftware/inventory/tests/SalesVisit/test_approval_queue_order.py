"""The supervisor approval inbox defaults to the newest submitted orders first."""
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "src"
SERVICE = ROOT / "Inventory.Api/Services/SalesVisit/VisOrderService.cs"
PAGE = ROOT / "Inventory.Client/Pages/SalesVisit/Approvals.razor"


class ApprovalQueueOrderTests(unittest.TestCase):
    def test_queue_sorts_by_submission_before_limiting_results(self):
        source = SERVICE.read_text(encoding="utf-8")
        queue = source.split("public async Task<List<VisApprovalItem>> ApprovalsQueueAsync", 1)[1]
        query = queue.split(".ToListAsync();", 1)[0]
        self.assertRegex(query, re.compile(
            r"\.Where\(o => o\.Status == VisOrderStatus\.Submitted\)\s*"
            r"(?:\/\/[^\n]*\n\s*)?"
            r"\.OrderByDescending\(o => o\.SubmittedAt \?\? o\.CreatedAt\)\s*"
            r"\.ThenByDescending\(o => o\.Id\)\s*"
            r"\.Take\(Math\.Clamp\(take, 1, 200\)\)", re.S))
        self.assertNotIn(".OrderBy(o => o.SubmittedAt", query)

    def test_page_displays_queue_in_service_order_on_refresh(self):
        page = PAGE.read_text(encoding="utf-8")
        self.assertIn("items = await Api.ApprovalsAsync();", page)
        self.assertIn("@foreach (var item in items)", page)
        self.assertIn("await LoadAsync();", page.split("private async Task ReloadOnTabAsync()", 1)[1])


if __name__ == "__main__":
    unittest.main()
