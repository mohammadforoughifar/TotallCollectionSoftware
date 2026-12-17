"""The supervisor approval calendar must stay visible and scrollable on laptops."""
from pathlib import Path
import re
import unittest

CLIENT = Path(__file__).resolve().parents[2] / 'src/Inventory.Client'
PAGE = (CLIENT / 'Pages/SalesVisit/Approvals.razor').read_text(encoding='utf-8')
PICKER = (CLIENT / 'Shared/DatePicker.razor').read_text(encoding='utf-8')
CSS = (CLIENT / 'wwwroot/css/app.css').read_text(encoding='utf-8')


class ApprovalDeliveryCalendarTests(unittest.TestCase):
    def test_final_date_opens_from_its_input_and_uses_the_shared_picker(self):
        markup = PAGE.split('<style>', 1)[0]
        self.assertIn('class="fin-page-container sales-approvals"', markup)
        self.assertIn('<div class="col-12" @key="o.Id">', markup)
        self.assertIn('for="@($"approval-final-date-{o.Id}")"', markup)
        picker = re.search(r'<DatePicker\s+id="@\(\$"approval-final-date-\{o\.Id\}"\)"\s+Value="FinalDateOf\(o\.Id\)"\s+ValueChanged="d => SetFinalDate\(o\.Id, d\)"\s+AllowClear="false" OpenOnFocus="true"', markup)
        self.assertIsNotNone(picker)
        self.assertIn('@attributes="AdditionalAttributes"', PICKER)
        self.assertIn('@onfocus="OnFocus"', PICKER)
        self.assertIn('@onpointerdown="OnInputPointerDown"', PICKER)
        self.assertIn('@onclick="OnInputClick"', PICKER)
        self.assertIn('if (OpenOnFocus && !open && !_pointerFocus) Toggle();', PICKER)
        self.assertIn('if (OpenOnFocus && !open) Toggle();', PICKER)

    def test_page_animation_does_not_create_a_fixed_containing_block(self):
        self.assertNotIn('class="fin-page-container fade-in"', PAGE)
        self.assertIn('.sales-approvals .card { overflow: visible; }', PAGE)
        self.assertRegex(PAGE, r'\.sales-approvals\s*\{\s*animation:\s*salesApprovalsFadeIn')
        animation = re.search(r'@@keyframes salesApprovalsFadeIn\s*\{(.*?)\n\}', PAGE, re.S)
        self.assertIsNotNone(animation)
        self.assertIn('opacity:', animation.group(1))
        self.assertNotIn('transform', animation.group(1))

    def test_calendar_scroll_is_contained_and_refreshes_after_month_changes(self):
        picker_css = CSS.split('.dp-popover {', 1)[1].split('}', 1)[0]
        self.assertIn('overflow-y: auto;', picker_css)
        self.assertIn('overscroll-behavior: contain;', picker_css)
        self.assertIn('-webkit-overflow-scrolling: touch;', picker_css)
        self.assertNotIn('overflow: hidden;', picker_css)
        self.assertNotIn('touch-action: none', picker_css)
        self.assertIn("target.closest('.dp-popover')) return;", PICKER)
        self.assertIn('window.dpPlace(p._dpAnchor, p, false);', PICKER)
        self.assertNotIn('preventDefault', PICKER.split('window.dpPlaceV', 1)[1])
        self.assertIn('class="dp-popover" role="group" aria-label="تقویم شمسی" tabindex="0"', PICKER)
        self.assertIn('window.dpPlaceV = 5;', PICKER)
        self.assertIn('window.dpPlaceV === 5', PICKER)
        self.assertIn('await JS.InvokeVoidAsync("dpPlace", _inputGroup, _pop, false);', PICKER)

    def test_laptop_midpoint_fallback_and_sticky_controls(self):
        self.assertIn('var targetHeight = safeHeight >= naturalHeight ? naturalHeight : minCalendarHeight;', PICKER)
        self.assertIn('var available = Math.min(safeHeight, above ? availableAbove : availableBelow);', PICKER)
        self.assertIn('safeHeight >= naturalHeight || availableBelow + availableAbove >= minCalendarHeight', PICKER)
        self.assertIn('available = Math.max(available, Math.min(naturalHeight, safeHeight));', PICKER)
        self.assertIn('Math.max(safeTop, Math.min(top, safeBottom - Math.min(naturalHeight, available)))', PICKER)
        self.assertIn('Math.abs(parseFloat(pop.style.maxHeight) - available) > .1', PICKER)
        self.assertIn('class="dp-footer d-flex', PICKER)
        self.assertIn('.dp-head, .dp-footer { position: sticky; z-index: 2; background: #fff; }', CSS)
        self.assertIn('.dp-head { top: 0;', CSS)
        self.assertIn('.dp-footer { bottom: 0;', CSS)


if __name__ == '__main__':
    unittest.main()
