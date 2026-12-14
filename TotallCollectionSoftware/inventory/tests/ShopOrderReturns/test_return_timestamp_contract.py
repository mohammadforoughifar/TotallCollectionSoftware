"""Source contracts for return timestamps; executable ledger probes are in Program.cs."""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]


class ReturnTimestampContract(unittest.TestCase):
    def test_dialog_uses_browser_wall_clock_at_preview_and_submission(self):
        ui = (ROOT / "src/Inventory.Client/Shared/OrderReturnDialog.razor").read_text(encoding="utf8")
        self.assertIn("date.Date.Add(DateTime.Now.TimeOfDay)", ui)
        self.assertIn("DateTime.SpecifyKind(timestamp, DateTimeKind.Unspecified)", ui)
        self.assertIn("Date = AtUserSystemTime(returnDate), Lines = lines", ui)
        self.assertIn("submittedReturnDate ?? AtUserSystemTime(returnDate)", ui)
        self.assertIn("Date = operationDate", ui)
        self.assertNotIn("Date = returnDate,", ui)

    def test_ordinary_returns_preserve_and_validate_the_exact_timestamp(self):
        src = (ROOT / "src/Inventory.Api/Services/Catalog/InventoryService.OrderReturns.cs").read_text(encoding="utf8")
        post = src[src.index("public async Task<SaleChequeReturnSummaryDto> PostOrderReturnAsync"):src.index("private async Task<ReturnPlan>")]
        plan = src[src.index("private async Task<ReturnPlan> PlanOrdinaryReturnAsync"):src.index("private static string NormalizeProductDigits")]
        self.assertIn("prior.Date != cmd.Date", post)
        self.assertNotIn("prior.Date != cmd.Date.Date", post)
        self.assertNotIn("date = date.Date", plan)
        self.assertIn("date < source.Date", plan)
        self.assertIn("exactReturnTime: true", plan)
        self.assertIn("ReturnOfOrderId = id, Date = date", plan)

    def test_charged_return_document_has_time_while_finance_stays_day_based(self):
        src = (ROOT / "src/Inventory.Api/Services/Invoicing/SaleChequeReturnService.cs").read_text(encoding="utf8")
        self.assertNotIn("operationDate = operationDate.Date;", src)
        self.assertIn("prior.ReturnTransaction.Date != operationDate", src)
        self.assertIn("operationDate < sale.Date", src)
        self.assertIn("exactReturnTime: true", src)
        document = src[src.index("var returnTxn = new Transaction"):src.index("var linePairs")]
        self.assertIn("Date = operationDate", document)
        event = src[src.index("incomeEvent = new SaleChequeChargeEvent"):src.index("db.SaleChequeChargeEvents.Add")]
        record = src[src.index("var record = new SaleChequeReturn"):src.index("foreach (var (item, retLine)")]
        self.assertIn("Date = financialDate", event)
        self.assertIn("Date = financialDate", record)

        api = (ROOT / "src/Inventory.Api/Services/Catalog/InventoryService.cs").read_text(encoding="utf8")
        self.assertIn("Date = r.ReturnTransaction.Date", api)
        self.assertIn("Date = record.ReturnTransaction.Date", api)

    def test_day_based_credit_events_allow_a_timestamped_return_on_the_same_day(self):
        src = (ROOT / "src/Inventory.Api/Services/Invoicing/ShopOrderCreditPosting.cs").read_text(encoding="utf8")
        guard = src[src.index("public static async Task<bool> HasLaterEventsAsync"):src.index("private static async Task<(decimal Outstanding")]
        self.assertIn("exactReturnTime ? t.Date > date : t.Date >= nextDay", guard)
        self.assertIn("exactReturnTime ? r.ReturnTransaction.Date > date : r.Date > date", guard)


if __name__ == "__main__":
    unittest.main()
