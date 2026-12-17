"""قرارداد «روش پرداخت» در سبک عکسی سفارش ویزیتور.

خواستهٔ کارفرما: سبک سطری روش پرداخت کامل دارد (نقدی/چک/اقساط/نسیه) ولی سبک عکسی
نداشت. الان هر دو سبک **هم‌ارز** هستند و ظاهر سبک عکسی هم حفظ شده است.
همچنین تقویم شمسی باید در جای خودِ فیلد باز شود، نه پرت‌شده به لبهٔ صفحه.

اجرا (بدون .NET SDK):
    python3 -m unittest discover -s inventory/tests/SalesVisit -p 'test_visitor_photo_style_payment.py' -v
"""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "src"
CATALOG = ROOT / "Inventory.Client/Pages/SalesVisit/VisitCatalog.razor"
ROW_FORM = ROOT / "Inventory.Client/Pages/SalesVisit/VisitForm.razor"
DATE_PICKER = ROOT / "Inventory.Client/Shared/DatePicker.razor"
CSS = ROOT / "Inventory.Client/wwwroot/css/app.css"
SERVICE = ROOT / "Inventory.Api/Services/SalesVisit/VisOrderService.cs"
PLAN = ROOT / "Inventory.Shared/SalesVisitPaymentPlan.cs"


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8")


class PhotoStylePaymentParity(unittest.TestCase):
    """چهار جزء پرداخت سبک سطری باید در سبک عکسی هم باشد."""

    @classmethod
    def setUpClass(cls):
        cls.catalog = read(CATALOG)
        cls.css = read(CSS)
        cls.row = read(ROW_FORM)

    def test_all_four_parts_exist_like_row_style(self):
        for part in ("cash", "cheque", "installment", "credit"):
            self.assertIn(f'data-catord-part="{part}"', self.catalog, part)
            self.assertIn(f'data-vis-pay-comp="{part}"', self.row, part)

    def test_payment_card_sits_in_cart_before_submit(self):
        self.assertIn("data-catord-payment", self.catalog)
        self.assertIn('class="catord-pay"', self.catalog)
        self.assertLess(self.catalog.index("data-catord-payment"), self.catalog.index("catord-submit"))

    def test_folded_focus_keeps_cart_compact(self):
        # اجزای فعالِ غیرجاری جمع‌شده می‌مانند تا کارت بی‌جهت بلند نشود (حفظ زیبایی)
        self.assertIn("private VisPaymentPart payFocus", self.catalog)
        self.assertIn("data-catord-fold=", self.catalog)
        self.assertIn(".catord-pay-fold", self.css)

    # ---------- نقدی ----------
    def test_cash_kinds_and_account_filters(self):
        for kind in ("CashType.Cash", "CashType.CardReader", "CashType.CardTransfer"):
            self.assertIn(kind, self.catalog)
        self.assertIn("TreasuryAccountKind.Cash or TreasuryAccountKind.PettyCash", self.catalog)
        self.assertIn("TreasuryAccountKind.Pos or TreasuryAccountKind.Bank", self.catalog)
        self.assertIn('data-catord-cash-input', self.catalog)
        self.assertIn("data-catord-account", self.catalog)

    def test_quick_add_account_reuses_shared_modal(self):
        self.assertIn('<QuickBankModal @bind-Visible="showQuickAccount"', self.catalog)
        self.assertIn('OnAccountCreated="OnQuickAccountCreated"', self.catalog)

    # ---------- چک ----------
    def test_cheque_part_matches_row_style_fields(self):
        for attr in ("data-catord-add-cheque", "data-catord-cheque-number", "data-catord-cheque-amount",
                     "data-catord-cheque-bank", "data-catord-remove-cheque"):
            self.assertIn(attr, self.catalog, attr)
        # عکس چک همان کامپوننت مشترک فرم سطری است (مالی همان‌ها را تأیید می‌کند)
        self.assertIn("<VisChequePhotos", self.catalog)
        self.assertIn("OnLoaded=\"OnChequePhotosLoaded\"", self.catalog)
        self.assertIn("عکس چک را در بخش «عکس چک‌ها» بارگذاری کنید.", self.catalog)

    # ---------- اقساط ----------
    def test_installment_part_builds_booklet(self):
        for attr in ("data-catord-inst-count", "data-catord-inst-interval", "data-catord-build-inst",
                     "data-catord-inst-row", "data-catord-inst-amount", "data-catord-remove-inst"):
            self.assertIn(attr, self.catalog, attr)
        self.assertIn("private void BuildInstallments(bool silent = false)", self.catalog)
        self.assertIn("instIntervalDays", self.catalog)

    # ---------- نسیه ----------
    def test_credit_part_keeps_remainder_and_due_date(self):
        self.assertIn("data-catord-credit-box", self.catalog)
        self.assertIn("data-catord-credit-amount", self.catalog)
        self.assertIn("تاریخ سررسید نسیه", self.catalog)
        self.assertIn("private void ToggleCredit()", self.catalog)

    # ---------- مدل ارسالی ----------
    def test_command_carries_every_payment_part(self):
        for field in ("PaymentMethod = DeclaredMethod", "CashAmount = CashPart",
                      "CashType = CashPart > 0 ? cashKind : null",
                      "TrsAccountId = CashPart > 0 ? trsAccountId : null",
                      "DueDate =", "Cheques = useCheque ? BuildChequeList()",
                      "Installments = useInstallment ? BuildInstallmentList()",
                      "ChequeAttachmentIds = chequePhotos"):
            self.assertIn(field, self.catalog, field)
        self.assertNotIn("PaymentMethod = PaymentMethod.Cash,\n                CashAmount = Net,", self.catalog)

    def test_client_validation_matches_shared_rules(self):
        for call in ("SalesVisitPaymentPlan.ValidateCheques", "SalesVisitPaymentPlan.ValidateInstallments",
                     "SalesVisitPaymentPlan.ValidateRemainder", "SalesVisitPaymentPlan.MethodOf"):
            self.assertIn(call, self.catalog, call)

    def test_review_shows_every_part(self):
        for attr in ("data-catord-review-method", "data-catord-review-cash", "data-catord-review-cheque",
                     "data-catord-review-inst", "data-catord-review-credit"):
            self.assertIn(attr, self.catalog, attr)

    # ---------- طراحی ----------
    def test_no_design_regression(self):
        for cls in ("catord-pay", "catord-pay-tabs", "catord-pay-tab", "catord-pay-sum-cell",
                    "catord-chq", "catord-pay-fold", "catord-inst-setup"):
            self.assertIn(f".{cls}", self.css, cls)
        self.assertIn(".catord-submit", self.css)
        self.assertIn(".catord-sum.total", self.css)
        self.assertIn("grid-template-columns: repeat(4, minmax(0, 1fr))", self.css)


class DatePickerPositioning(unittest.TestCase):
    """تقویم شمسی باید در جای خودِ فیلد باز شود (نه پرت‌شده به لبهٔ راست صفحه)."""

    @classmethod
    def setUpClass(cls):
        cls.dp = read(DATE_PICKER)

    def test_anchor_is_input_group_not_viewport_corner(self):
        self.assertIn('<div class="input-group input-group-sm" @ref="_inputGroup">', self.dp)
        self.assertIn('await JS.InvokeVoidAsync("dpPlace", _inputGroup, _pop);', self.dp)
        self.assertIn("var left = r.right - pw;", self.dp)
        self.assertIn("pop.style.left = Math.round(left) + 'px';", self.dp)
        self.assertIn("pop.style.right = 'auto';", self.dp)

    def test_old_viewport_right_jump_is_gone(self):
        self.assertNotIn("var right = vw - r.right;", self.dp)
        self.assertNotIn("if (right + pw > vw - m) right = m + 4;", self.dp)

    def test_prefers_below_and_flips_only_when_the_page_cannot_make_room(self):
        self.assertIn("var vp = window.visualViewport;", self.dp)
        self.assertIn("var top = r.bottom + 6;", self.dp)
        self.assertIn("anchor.scrollIntoView({ block: 'start', inline: 'nearest', behavior: 'instant' });", self.dp)
        self.assertIn("var availableBelow = Math.max(0, safeBottom - top);", self.dp)
        self.assertIn("var availableAbove = Math.max(0, r.top - 6 - safeTop);", self.dp)
        self.assertIn("availableBelow < naturalHeight && availableAbove > availableBelow", self.dp)
        self.assertIn("if (above) top = r.top - 6 - Math.min(naturalHeight, available);", self.dp)
        self.assertIn("pop.style.maxHeight = available + 'px'", self.dp)
        self.assertIn("if (left < vl + m) left = Math.max(vl + m, Math.min(r.left, vr - pw - m));", self.dp)
        self.assertIn("if (left + pw > vr - m) left = Math.max(vl + m, vr - pw - m);", self.dp)


class MixedPaymentWithoutCheque(unittest.TestCase):
    """«ترکیبی» همیشه به معنی داشتن چک نیست: نقد + نسیه باید ذخیره شود."""

    @classmethod
    def setUpClass(cls):
        cls.service = read(SERVICE)

    def test_save_derives_parts_from_real_amounts(self):
        self.assertIn("var useCheque = declared is PaymentMethod.Cheque || cheques.Count > 0;", self.service)
        self.assertIn("var useInstallment = declared is PaymentMethod.Installment || installments.Count > 0;",
                      self.service)
        self.assertNotIn("declared is PaymentMethod.Cheque or PaymentMethod.Mixed", self.service)

    def test_submit_does_not_force_cheque_for_mixed(self):
        self.assertIn("order.PaymentMethod is PaymentMethod.Cheque ||", self.service)
        self.assertNotIn("order.PaymentMethod is PaymentMethod.Cheque or PaymentMethod.Mixed", self.service)
        self.assertIn("order.PaymentMethod is PaymentMethod.Installment || installments.Count > 0", self.service)


if __name__ == "__main__":
    unittest.main()
