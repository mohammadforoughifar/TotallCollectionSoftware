"""قرارداد «روش پرداخت» در سبک عکسی سفارش ویزیتور.

خواستهٔ کارفرما: در سبک سطری روش پرداخت وجود دارد ولی در سبک عکسی دیده نمی‌شد.
قاعدهٔ ثابت (تصمیم قبلی کارفرما): پرداخت سبک عکسی فقط **نقدی** است (وجه نقد /
کارت‌خوان / کارت به کارت) با انتخاب صندوق یا بانک و تأیید در مرحلهٔ بازبینی؛
چک و اقساط همچنان فقط در «سبک سطری» ثبت می‌شوند.

اجرا (بدون .NET SDK):
    python3 -m unittest discover -s inventory/tests/SalesVisit -p 'test_visitor_photo_style_payment.py' -v
"""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "src"
CATALOG = ROOT / "Inventory.Client/Pages/SalesVisit/VisitCatalog.razor"
ROW_FORM = ROOT / "Inventory.Client/Pages/SalesVisit/VisitForm.razor"
CSS = ROOT / "Inventory.Client/wwwroot/css/app.css"


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8")


class PhotoStylePaymentSection(unittest.TestCase):
    """بخش روش پرداخت باید در خودِ سبد سبک عکسی باشد، نه فقط در پنجرهٔ بازبینی."""

    @classmethod
    def setUpClass(cls):
        cls.catalog = read(CATALOG)
        cls.css = read(CSS)

    def test_payment_card_exists_in_cart(self):
        self.assertIn("data-catord-payment", self.catalog)
        self.assertIn('class="catord-pay"', self.catalog)
        self.assertIn("روش پرداخت", self.catalog)
        # پیش از دکمهٔ ثبت قرار می‌گیرد تا کاربر بدون باز کردن بازبینی هم آن را ببیند
        self.assertLess(self.catalog.index("data-catord-payment"), self.catalog.index("catord-submit"))

    def test_cash_kinds_cover_three_options(self):
        for kind in ("CashType.Cash", "CashType.CardReader", "CashType.CardTransfer"):
            self.assertIn(kind, self.catalog)
        for label in ("وجه نقد", "کارت‌خوان", "کارت به کارت"):
            self.assertIn(label, self.catalog)
        self.assertIn('data-catord-kind="@k.Kind"', self.catalog)

    def test_account_list_follows_payment_kind(self):
        # صندوق/تنخواه برای وجه نقد، بانک/کارت‌خوان برای کارت‌خوان و کارت به کارت
        self.assertIn("TreasuryAccountKind.Cash or TreasuryAccountKind.PettyCash", self.catalog)
        self.assertIn("TreasuryAccountKind.Pos or TreasuryAccountKind.Bank", self.catalog)
        self.assertIn("private void EnsureAccountValid()", self.catalog)
        self.assertIn("CashAccountOptions", self.catalog)

    def test_quick_add_account_reuses_shared_modal(self):
        self.assertIn("<QuickBankModal @bind-Visible=\"showQuickAccount\"", self.catalog)
        self.assertIn("OnAccountCreated=\"OnQuickAccountCreated\"", self.catalog)
        self.assertIn("data-catord-add-account", self.catalog)

    def test_saved_order_carries_selected_cash_kind_and_account(self):
        # قبلاً CashType همیشه Cash بود؛ حالا انتخاب کاربر ذخیره می‌شود
        self.assertIn("CashType = cashKind,", self.catalog)
        self.assertNotIn("CashType = CashType.Cash,", self.catalog)
        self.assertIn("TrsAccountId = trsAccountId,", self.catalog)
        self.assertIn("PaymentMethod = PaymentMethod.Cash,", self.catalog)

    def test_account_is_required_before_saving(self):
        self.assertIn("if (trsAccountId <= 0)", self.catalog)
        self.assertIn("صندوق یا بانک دریافت", self.catalog)
        self.assertIn("data-catord-account", self.catalog)

    def test_review_step_shows_payment_summary(self):
        self.assertIn("data-catord-review-payment", self.catalog)
        self.assertIn("نقدی — @CashKindLabel", self.catalog)
        self.assertIn("data-catord-review-account", self.catalog)

    def test_cheque_and_installments_stay_in_row_style_only(self):
        # قاعدهٔ محصول: سبک عکسی نقدی است و کاربر برای چک/اقساط به سبک سطری هدایت می‌شود
        self.assertIn("چک و اقساط در «سبک سطری» ثبت می‌شوند.", self.catalog)
        self.assertNotIn("PaymentMethod.Cheque", self.catalog)
        self.assertNotIn("PaymentMethod.Installment", self.catalog)
        row = read(ROW_FORM)
        self.assertIn("data-vis-pay-comp=\"cheque\"", row)
        self.assertIn("data-vis-pay-comp=\"installment\"", row)

    def test_no_design_regression_in_cart(self):
        # کلاس‌های ظاهری بخش تازه در CSS تعریف شده‌اند و ظاهر سبد دست‌نخورده می‌ماند
        for cls in ("catord-pay", "catord-pay-head", "catord-pay-kind", "catord-pay-acct", "catord-pay-note"):
            self.assertIn(f".{cls}", self.css)
        self.assertIn(".catord-submit", self.css)
        self.assertIn(".catord-sum.total", self.css)
        # راهنمای قدیمیِ «در مرحلهٔ بازبینی ثبت می‌شود» جای خود را به بخش واقعی پرداخت داد
        self.assertNotIn("پرداخت نقدی از صندوق/بانک انتخابی در مرحلهٔ بازبینی ثبت می‌شود.", self.catalog)


if __name__ == "__main__":
    unittest.main()
