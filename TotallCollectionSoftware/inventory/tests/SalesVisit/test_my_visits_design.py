"""قرارداد طراحی «سفارش‌های من» (فهرست سفارش‌های ویزیتور).

خواستهٔ کارفرما: ظاهر صفحهٔ «سفارش‌های من» زیبا و کاربرپسند نیست؛ باید کارتی،
خوانا و قابل‌فیلتر باشد و در موبایل هم خوب بنشیند — بدون از دست رفتن هیچ
قابلیت قبلی (فیلتر وضعیت، جستجو، آمار، ورود به پرونده، ارسال، ابطال).

اجرا:
    python3 -m unittest discover -s inventory/tests/SalesVisit -p 'test_my_visits_design.py' -v
"""
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "src"
PAGE = ROOT / "Inventory.Client/Pages/SalesVisit/MyVisits.razor"
CSS = ROOT / "Inventory.Client/wwwroot/css/app.css"
API = ROOT / "Inventory.Client/Services/SalesVisitApi.cs"
MENU = ROOT / "Inventory.Client/Layout/NavMenu.razor"


def read(p: Path) -> str:
    return p.read_text(encoding="utf-8")


class MyVisitsCardDesign(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.page = read(PAGE)
        cls.css = read(CSS)

    # ---------- ساختار تازه ----------
    def test_cards_replace_the_plain_table(self):
        self.assertIn("data-vmo-order", self.page)
        self.assertNotIn("<table", self.page, "فهرست سفارش‌ها از جدول ساده به کارت تبدیل شد")
        self.assertIn("data-vmo-amount", self.page)
        self.assertIn("data-vmo-payment", self.page)

    def test_status_is_always_visible(self):
        # باگ قبلی: کلاس vis-badge در این صفحه تعریف نشده بود و نشان وضعیت نامرئی می‌شد.
        self.assertIn('data-vmo-status="@o.Status"', self.page)
        self.assertIn("vmo-badge-status", self.page)
        for tone in ("is-draft", "is-submitted", "is-approved", "is-returned", "is-invoiced", "is-canceled"):
            self.assertIn(f".vmo-badge-status.{tone}", self.css, tone)

    def test_workflow_steps_show_progress(self):
        self.assertIn("data-vmo-steps", self.page)
        self.assertIn("StepClass(o.Status, idx)", self.page)
        self.assertIn(".vmo-step.is-done", self.css)
        self.assertIn(".vmo-step.is-now", self.css)

    def test_payment_parts_are_shown_per_order(self):
        self.assertIn("PaymentParts(o)", self.page)
        for tone in ("is-cash", "is-cheque", "is-inst", "is-credit"):
            self.assertIn(f".vmo-pay-chip.{tone}", self.css, tone)

    # ---------- فیلتر و جستجو ----------
    def test_status_pills_and_mobile_select(self):
        self.assertIn("data-vmo-filter", self.page)
        self.assertIn("vmo-status-native", self.page, "روی موبایل انتخابگر بومی جای پیل‌ها را می‌گیرد")
        self.assertIn('@bind:after="ReloadAsync"', self.page)

    def test_stat_tiles_filter_the_list(self):
        self.assertIn("data-vmo-stat", self.page)
        self.assertIn('@onclick=\'() => PickStatus("0")\'', self.page)
        self.assertIn("private async Task PickStatus(string key)", self.page)

    def test_search_is_debounced_and_clears(self):
        self.assertIn('@bind:event="oninput" @bind:after="SearchChanged"', self.page)
        self.assertIn("private async Task ClearSearch()", self.page)
        self.assertIn("تلفن مشتری", self.page)

    def test_sorting_options(self):
        self.assertIn("data-vmo-sort", self.page)
        self.assertIn("SortedItems", self.page)
        for key in ('value="new"', 'value="amount"', 'value="delivery"'):
            self.assertIn(key, self.page, key)

    # ---------- قابلیت‌های قبلی حفظ شده ----------
    def test_previous_actions_are_intact(self):
        self.assertIn("data-new-order", self.page)
        self.assertIn('Nav.NavigateTo("/sales/visits/new")', self.page)
        self.assertIn("me?.CanCreate == true", self.page)
        self.assertIn('Nav.NavigateTo("/sales/visits/catalog")', self.page, "میان‌بر کاتالوگ عکسی")
        self.assertIn('data-vmo-open="@o.Number"', self.page)
        self.assertIn('data-vmo-edit="@o.Number"', self.page)
        self.assertIn('data-vmo-submit="@o.Number"', self.page)
        self.assertIn('data-vmo-cancel="@o.Number"', self.page)
        self.assertIn('JS.InvokeAsync<bool>("confirm"', self.page, "ابطال باید تأیید بگیرد")

    def test_tab_refresh_and_api_contract(self):
        self.assertIn('<TabAutoRefresh OnRefresh="ReloadAsync" />', self.page)
        self.assertIn("Api.ListAsync(st, search, mine: true)", self.page)
        self.assertIn("Api.StatsAsync(mine: true)", self.page)
        self.assertIn('@onclick="ReloadAsync"', self.page)
        body = self.page.split("private async Task ReloadAsync()", 1)[1]
        self.assertIn("await LoadAsync();", body)
        self.assertIn("await InvokeAsync(StateHasChanged);", body)

    def test_creator_name_rule_is_kept(self):
        self.assertIn("CreatedByName", self.page)
        self.assertIn("ثبت‌کننده نامشخص", self.page)
        self.assertNotIn(".ReferrerName", self.page)

    def test_return_reason_is_visible(self):
        self.assertIn("data-vmo-return-note", self.page)
        self.assertIn("o.DecisionNote", self.page)

    # ---------- ظاهر ----------
    def test_loading_and_empty_states_exist(self):
        self.assertIn("data-vmo-loading", self.page)
        self.assertIn("vmo-skel", self.page)
        self.assertIn("data-vmo-empty", self.page)

    def test_design_tokens_and_responsive_rules(self):
        for cls in ("vmo-hero", "vmo-stats", "vmo-toolbar", "vmo-card", "vmo-avatar", "vmo-act"):
            self.assertIn(f".{cls}", self.css, cls)
        self.assertIn("grid-template-areas", self.css)
        # هر سه نقطهٔ شکست برای کارت تعریف شده تا در موبایل نریزد
        self.assertIn('"id pay money actions"', self.css)
        self.assertIn('"pay pay pay"', self.css)
        self.assertIn('"pay pay"', self.css)
        self.assertIn("@media (max-width: 575.98px)", self.css)

    def test_no_inline_style_blocks_left(self):
        # استایل‌های fin-* داخل صفحه حذف شد؛ همهٔ ظاهر از app.css می‌آید
        self.assertNotIn("<style>", self.page)

    def test_version_cache_buster_is_bumped(self):
        index = read(ROOT / "Inventory.Client/wwwroot/index.html")
        m = re.search(r"css/app\.css\?v=(\d+)", index)
        self.assertIsNotNone(m)
        self.assertGreaterEqual(int(m.group(1)), 31)


class VisMenuLinkTests(unittest.TestCase):
    def test_menu_label_points_to_my_orders(self):
        menu = read(MENU)
        self.assertIn('href="sales/visits"', menu)
        self.assertIn("سفارش‌های من", menu)


if __name__ == "__main__":
    unittest.main()
