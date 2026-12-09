"""The photo and row order forms must render the same shared header."""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "src" / "Inventory.Client"
ROW = (ROOT / "Pages/SalesVisit/VisitForm.razor").read_text(encoding="utf-8")
PHOTO = (ROOT / "Pages/SalesVisit/VisitCatalog.razor").read_text(encoding="utf-8")
HEADER = (ROOT / "Pages/SalesVisit/VisitOrderHeader.razor").read_text(encoding="utf-8")
CSS = (ROOT / "wwwroot/css/app.css").read_text(encoding="utf-8")
PREVIEW = (Path(__file__).parent / "visit-order-header-preview.html").read_text(encoding="utf-8")


class SharedHeaderTests(unittest.TestCase):
    def test_both_styles_use_one_header_and_same_page_title(self):
        self.assertIn('<VisitOrderHeader PhotoStyle="false" IsEdit="@(Id > 0)"', ROW)
        self.assertIn('OnSwitch="GoCatalogStyle"', ROW)
        self.assertIn('<VisitOrderHeader PhotoStyle="true"', PHOTO)
        self.assertIn('OnSwitch="GoRowStyle"', PHOTO)
        self.assertIn('CompanyName="@(me?.CompanyName)"', ROW)
        self.assertIn('CompanyName="@(me?.CompanyName)"', PHOTO)
        self.assertEqual(ROW.count('<VisitOrderHeader'), 1)
        self.assertEqual(PHOTO.count('<VisitOrderHeader'), 1)
        self.assertIn('<PageTitle>ثبت سفارش ویزیتوری جدید</PageTitle>', PHOTO)
        self.assertIn('Layout.SetTitle("سفارش جدید");', PHOTO)
        self.assertIn('<div class="fin-page-container fade-in vis-form">', ROW)
        self.assertIn('<div class="catord">', PHOTO)
        header_css = CSS.split('.visit-order-header.fin-header {', 1)[1].split('\n}', 1)[0]
        self.assertIn('width: 100%;', header_css)
        self.assertIn('max-width: none; margin-inline: 0;', header_css)
        self.assertNotIn('max-width: 1440px', header_css)
        self.assertNotIn('.visit-order-page', CSS)

    def test_switch_changes_active_style_not_header_content(self):
        for text in ('ثبت سفارش ویزیتوری جدید', 'ثبت فروش میدانی',
                     'بازگشت به سفارش‌ها', 'سبک سطری', 'سبک عکسی', 'شرکت مجاز:'):
            self.assertIn(text, HEADER)
        self.assertIn('data-order-style-switch', HEADER)
        self.assertIn('photo == PhotoStyle ? Task.CompletedTask : OnSwitch.InvokeAsync()', HEADER)
        self.assertIn('data-company-scope', HEADER)
        self.assertIn('.visit-order-header-main', CSS)
        self.assertIn('.visit-order-actions', CSS)

    def test_warehouse_moves_from_photo_header_to_catalog_toolbar(self):
        self.assertNotIn('warehouseId', HEADER)
        toolbar = PHOTO.split('<div class="catord-toolbar">', 1)[1].split('<div class="catord-toolbar-side">', 1)[0]
        self.assertIn('catord-warehouse-field', toolbar)
        self.assertLess(toolbar.index('catord-search'), toolbar.index('catord-warehouse-field'))
        self.assertIn('@bind="warehouseId" @bind:after="OnWarehouseChanged"', toolbar)
        self.assertIn('catord-switch', PHOTO)
        self.assertIn('catord-sort', PHOTO)
        self.assertIn('catord-chips', PHOTO)
        self.assertIn('.catord-warehouse-field', CSS)
        self.assertIn('display: flex; align-items: center; gap: .6rem; flex-wrap: wrap;', CSS)
        self.assertIn('.catord-warehouse-field .catord-mini-label { margin: 0;', CSS)
        self.assertIn('.catord-warehouse-field .form-select { flex: 1 1 auto;', CSS)

    def test_photo_category_chips_stay_on_one_horizontally_scrollable_row(self):
        chips = PHOTO.split('<div class="catord-chips"', 1)[1].split('</div>', 1)[0]
        self.assertIn('role="group" aria-label="گروه‌بندی کالاها" tabindex="0"', chips)
        chip_list = CSS.split('.catord-chips {', 1)[1].split('.catord-chip:hover', 1)[0]
        self.assertIn('flex-wrap: nowrap', chip_list)
        self.assertIn('overflow-x: auto', chip_list)
        self.assertIn('overflow-y: hidden', chip_list)
        self.assertIn('scrollbar-width: thin; scrollbar-color: #d8deea transparent;', chip_list)
        self.assertIn('.catord-chips::-webkit-scrollbar { height: 2px; }', chip_list)
        self.assertIn('.catord-chips::-webkit-scrollbar-track { background: transparent; }', chip_list)
        self.assertIn('.catord-chips::-webkit-scrollbar-thumb {', chip_list)
        self.assertIn('background: #d8deea; border-radius: 999px;', chip_list)
        self.assertIn('.catord-chips::-webkit-scrollbar-thumb:hover,', chip_list)
        self.assertIn('.catord-chips:focus-visible::-webkit-scrollbar-thumb', chip_list)
        self.assertIn('background: #a5b4fc;', chip_list)
        chip = CSS.split('.catord-chip {', 1)[1].split('.catord-chip:hover', 1)[0]
        self.assertIn('flex: 0 0 auto; white-space: nowrap;', chip)

    def test_preview_contains_enough_categories_to_show_horizontal_scrolling(self):
        preview_chips = PREVIEW.split('<div class="catord-chips" id="demoCategories"', 1)[1].split('</div>', 1)[0]
        self.assertGreaterEqual(preview_chips.count('class="catord-chip'), 17)
        self.assertIn('نوار زیر آن‌ها را افقی پیمایش کنید', PREVIEW)

    def test_catalog_basket_remains_in_its_existing_layout(self):
        self.assertIn('<div class="catord-layout">', PHOTO)
        self.assertIn('<aside class="catord-cart @(cartOpen ? "is-open" : "")">', PHOTO)
        self.assertIn('@foreach (var l in cart)', PHOTO)
        self.assertIn('catord-mobilebar', PHOTO)
        self.assertNotIn('visit-order-page', PHOTO)

    def test_tablet_and_phone_toolbar_keep_controls_within_viewport(self):
        tablet = CSS.split('@media (max-width: 991.98px) {', 1)[1].split('@media (max-width: 900px)', 1)[0]
        self.assertIn('grid-template-columns: minmax(0, 1fr) minmax(160px, 220px)', tablet)
        self.assertIn('align-items: center;', tablet)
        self.assertIn('.catord-toolbar .catord-toolbar-side { grid-column: 1 / -1; }', tablet)
        phone = CSS.split('/* گوشی: کنترل‌ها تمام‌عرض', 1)[1].split('.catord-saved {', 1)[0]
        self.assertIn('grid-template-columns: minmax(0, 1fr)', phone)
        self.assertIn('flex-wrap: wrap;', phone)
        self.assertIn('.visit-order-header-main { flex-direction: column;', CSS)

    def test_back_button_is_shared_accessible_and_responsive(self):
        self.assertIn('data-hotkey="esc"', HEADER)
        self.assertIn('@onclick="GoBack"', HEADER)
        self.assertIn('private void GoBack() => Nav.NavigateTo("/sales/visits");', HEADER)
        self.assertNotIn('@onclick="() => Nav.NavigateTo("', HEADER)
        self.assertIn('visit-order-back-icon', HEADER)
        self.assertIn('<span>بازگشت</span>\n                <span class="visit-order-back-icon" aria-hidden="true"><i class="bi bi-arrow-left"></i></span>', HEADER)
        self.assertIn('aria-label="بازگشت به سفارش‌ها"', HEADER)
        self.assertIn('<span>بازگشت</span>', HEADER)
        self.assertNotIn('visit-order-back-key', HEADER)
        self.assertIn('min-height: 32px', CSS)
        self.assertIn('width: 22px; height: 22px', CSS)
        self.assertIn('.visit-order-back:focus-visible', CSS)
        self.assertIn('visit-order-back-icon', PREVIEW)
        self.assertIn('<span>بازگشت</span><span class="visit-order-back-icon" aria-hidden="true"><i class="bi bi-arrow-left"></i></span>', PREVIEW)
        self.assertNotIn('visit-order-back-key', PREVIEW)

    def test_preview_keeps_existing_catalog_controls_alongside_warehouse(self):
        toolbar = PREVIEW.split('data-demo-catalog-toolbar', 1)[1].split('id="demoCategories"', 1)[0]
        for control in ('demoSearch', 'demoWarehouse', 'demoStock', 'demoSort'):
            self.assertIn(control, toolbar)
        self.assertLess(toolbar.index('demoSearch'), toolbar.index('demoWarehouse'))
        self.assertLess(toolbar.index('demoWarehouse'), toolbar.index('demoStock'))
        self.assertIn('id="demoCategories"', PREVIEW)
        self.assertIn('id="demoGrid"', PREVIEW)
        self.assertIn('id="photoBody" class="demo-body"', PREVIEW)
        for width in ('0', '768', '390'):
            self.assertIn(f'data-preview-width="{width}"', PREVIEW)
        self.assertIn('id="demoFrame"', PREVIEW)
        self.assertIn("frame.src = '?frame=1'", PREVIEW)


if __name__ == '__main__':
    unittest.main()
