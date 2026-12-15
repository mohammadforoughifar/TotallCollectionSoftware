"""قرارداد فهرست «صندوق/بانک/کارتخوان» در فرم سطری سفارش ویزیتوری.

خواستهٔ کارفرما: در «سبک سطری» وقتی نوع پرداخت «نقدی» است، ممکن است پول نقد،
کارت به کارت یا دستگاه کارتخوان باشد؛ پس کمبوی صندوق/بانک باید حساب‌های تعریف‌شده
در «اطلاعات پایه» (صندوق، تنخواه، بانک و کارتخوان) را نشان دهد — نه فقط صندوق‌ها.

اجرا (بدون .NET SDK):
    python3 -m unittest discover -s inventory/tests/SalesVisit -p 'test_*.py' -v
"""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "src"
VISIT_FORM = ROOT / "Inventory.Client/Pages/SalesVisit/VisitForm.razor"
VISIT_CATALOG = ROOT / "Inventory.Client/Pages/SalesVisit/VisitCatalog.razor"
SERVICE = ROOT / "Inventory.Api/Services/SalesVisit/VisOrderService.cs"


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8")


class RowStyleCashAccountsListAllBasicDataAccounts(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.form = read(VISIT_FORM)

    def test_cash_account_lookup_is_not_filtered_by_cash_type(self):
        """کمبوی صندوق/بانک همهٔ حساب‌های فعال خزانه را نشان می‌دهد، نه فقط صندوق را."""
        self.assertIn("private List<LookupItem> CashAccountLookup => bankAccounts", self.form)
        lookup = self.form.split("private List<LookupItem> CashAccountLookup =>", 1)[1].split(";", 1)[0]
        self.assertNotIn("AccountsForCashType", lookup,
                         "فیلتر نوع دریافت نباید حساب‌های بانک/کارتخوان را از کمبو پنهان کند")
        self.assertIn("Name = a.DisplayName", lookup)
        self.assertIn("InfoText = a.KindTitle", lookup)

    def test_accounts_are_loaded_from_basic_data_treasury_endpoint(self):
        self.assertIn("bankAccounts = await AccountSvc.GetAllAsync(activeOnly: true) ?? new();", self.form)

    def test_kind_compatibility_matches_server_rule(self):
        for token in (
            "private static bool IsCompatibleCashAccount(CashType ct, TreasuryAccountKind kind)",
            "CashType.Cash => kind is TreasuryAccountKind.Cash or TreasuryAccountKind.PettyCash",
            "CashType.CardReader => kind is TreasuryAccountKind.Pos or TreasuryAccountKind.Bank",
            "CashType.CardTransfer => kind is TreasuryAccountKind.Bank or TreasuryAccountKind.Pos",
        ):
            self.assertIn(token, self.form, token)
        service = read(SERVICE)
        self.assertIn("Inventory.Shared.CashType.Cash => account.Kind is TreasuryAccountKind.Cash or TreasuryAccountKind.PettyCash", service)
        self.assertIn("Inventory.Shared.CashType.CardReader => account.Kind is TreasuryAccountKind.Pos or TreasuryAccountKind.Bank", service)
        self.assertIn("Inventory.Shared.CashType.CardTransfer => account.Kind is TreasuryAccountKind.Bank or TreasuryAccountKind.Pos", service)

    def test_picking_bank_or_pos_sets_matching_cash_type(self):
        """انتخاب حساب بانک/کارتخوان نوع دریافت نقدی را هم‌خوان می‌کند تا قاعدهٔ سرور رد نکند."""
        self.assertIn("TreasuryAccountKind.Cash or TreasuryAccountKind.PettyCash => CashType.Cash", self.form)
        self.assertIn("TreasuryAccountKind.Pos => CashType.CardReader", self.form)
        self.assertIn("TreasuryAccountKind.Bank => CashType.CardTransfer", self.form)
        picker = self.form.split("private void OnCashAccountPicked(int id)", 1)[1].split("\n    }", 1)[0]
        self.assertIn("trsAccountId = id > 0 ? id : null;", picker)
        self.assertIn("SyncCashTypeWithAccount();", picker)

    def test_quick_bank_creation_selects_new_account_and_syncs_type(self):
        handler = self.form.split("private void OnQuickBankCreated(TrsAccount account)", 1)[1].split("\n    }", 1)[0]
        self.assertIn("trsAccountId = account.Id;", handler)
        self.assertIn("SyncCashTypeWithAccount();", handler)

    def test_payment_plan_syncs_type_with_account_before_saving(self):
        apply_body = self.form.split("private string? ApplyPaymentPlanToModel()", 1)[1]
        sync_at = apply_body.index("SyncCashTypeWithAccount();")
        type_at = apply_body.index("model.CashType = cash > 0 ? cashKind : null;")
        self.assertLess(sync_at, type_at, "هم‌خوان‌سازی نوع دریافت باید پیش از ساخت فرمان باشد")

    def test_default_account_selection_prefers_compatible_then_syncs(self):
        selector = self.form.split("private void SelectDefaultAccount()", 1)[1].split("\n    }", 1)[0]
        self.assertIn("var compatible = AccountsForCashType(cashKind);", selector)
        self.assertIn("bankAccounts.FirstOrDefault(a => a.IsDefault)", selector)
        self.assertIn("SyncCashTypeWithAccount();", selector)
        self.assertIn("private async Task EnsureAccountsAsync()", self.form)
        self.assertIn("SelectDefaultAccount();", self.form)


class PhotoStyleKeepsPerKindAccountFilter(unittest.TestCase):
    """سبک عکسی (VisitCatalog) عمداً فیلتر حساب بر اساس نوع دریافت را نگه می‌دارد."""

    def test_photo_style_still_filters_accounts_by_cash_kind(self):
        catalog = read(VISIT_CATALOG)
        body = catalog.split("private List<TrsAccount> CashAccountOptions => cashKind switch", 1)[1].split("};", 1)[0]
        self.assertIn("TreasuryAccountKind.Cash or TreasuryAccountKind.PettyCash", body)
        self.assertIn("TreasuryAccountKind.Pos or TreasuryAccountKind.Bank", body)


if __name__ == "__main__":
    unittest.main()
