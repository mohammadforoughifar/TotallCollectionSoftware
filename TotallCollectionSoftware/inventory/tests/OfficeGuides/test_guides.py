"""Dependency-free source contracts; run: python3 -m unittest discover -s inventory/tests/OfficeGuides -v.
These complement, not replace, the Razor build and browser integration checks.
"""
from pathlib import Path
import re
import unittest

CLIENT = Path(__file__).resolve().parents[2] / "src/Inventory.Client"
OFFICE = CLIENT / "Pages/Office"
GUIDES = OFFICE / "Guides"


class OfficeGuideContracts(unittest.TestCase):
    def test_all_guides_share_the_inner_letter_design(self):
        pages = list(GUIDES.glob("*Guide.razor")) + [OFFICE / "Letters/InnerLetterGuide.razor"]
        pages.remove(GUIDES / "OfficeGuide.razor")
        self.assertEqual(6, len(pages))
        for page in pages:
            with self.subTest(page=page.name):
                text = page.read_text()
                self.assertIn("<OfficeGuide", text)
                self.assertIn('OnBack="OnBack"', text)
                self.assertIn('Steps="QuickSteps"', text)
                self.assertIn('Sections="GuideSections"', text)
                steps = text.split("GuideStep[] QuickSteps", 1)[1].split("GuideLink[]", 1)[0]
                self.assertEqual(3, len(re.findall(r'^        new\("', steps, re.M)))
                self.assertEqual(3, steps.count("new(GuideSceneKind."))
                self.assertIn("new GuideVisualField[]", steps)

    def test_toc_targets_are_complete_ordered_and_globally_unique(self):
        seen = set()
        for page in [*GUIDES.glob("*Guide.razor"), OFFICE / "Letters/InnerLetterGuide.razor"]:
            if page.name == "OfficeGuide.razor":
                continue
            text = page.read_text()
            ids = re.findall(r'(?:Id|id)="([a-z-]+)"', text)
            toc = re.findall(r'new\("([a-z-]+)",', text.split("GuideLink[] GuideSections", 1)[1])
            with self.subTest(page=page.name):
                self.assertEqual(ids, toc)
                self.assertGreaterEqual(len(ids), 7)
                self.assertEqual(len(ids), len(set(ids)))
                self.assertFalse(set(ids) & seen)
                seen.update(ids)

    def test_each_module_has_the_right_entry_and_back_action(self):
        for page, components in {
            "Letters/Incoming/IncomingLetterCartable.razor": ["IncomingLetterGuide"],
            "Letters/Outgoing/OutgoingLetterCartable.razor": ["OutgoingLetterGuide"],
            "Letters/Outgoing/OutgoingDabirkhane.razor": ["DabirkhaneGuide"],
            "Email.razor": ["PersonalEmailGuide", "OrganizationalEmailGuide"],
        }.items():
            text = (OFFICE / page).read_text()
            with self.subTest(page=page):
                self.assertIn('aria-pressed="@showGuide"', text)
                self.assertIn('showGuide ? "guide-open"', text)
                self.assertIn('class="guide-workspace"', text)
                self.assertIn('private void BackFromGuide() => showGuide = false;', text)
                for component in components:
                    self.assertIn(f'<{component} OnBack="BackFromGuide"', text)
                # Opening help is a local view change, not a fictitious API folder/tab.
                self.assertNotRegex(text, r'(?:folder|tab) = "guide"')

    def test_all_six_office_guides_enable_the_in_page_mode_picker(self):
        pages = [
            GUIDES / "DabirkhaneGuide.razor",
            GUIDES / "IncomingLetterGuide.razor",
            GUIDES / "OrganizationalEmailGuide.razor",
            GUIDES / "OutgoingLetterGuide.razor",
            GUIDES / "PersonalEmailGuide.razor",
            OFFICE / "Letters/InnerLetterGuide.razor",
        ]
        self.assertEqual(6, len(pages))
        for page in pages:
            with self.subTest(page=page.name):
                self.assertIn('EnableViewModePicker="true"', page.read_text())

    def test_visual_mode_is_a_summary_and_topic_cards_open_full_text(self):
        template = (GUIDES / "OfficeGuide.razor").read_text()
        self.assertIn('@if (EnableViewModePicker)', template)
        self.assertIn('role="group" aria-label="شیوه نمایش محتوا"', template)
        self.assertIn('تصویری و خلاصه', template)
        self.assertIn('متنی با جزئیات', template)
        self.assertIn('aria-pressed="@visualMode"', template)
        self.assertIn('aria-pressed="@(!visualMode)"', template)
        self.assertIn('private bool visualMode = true;', template)
        self.assertIn('@if (!EnableViewModePicker || !visualMode)', template)
        self.assertIn('@ChildContent', template)
        self.assertIn('Steps.Count', template)
        self.assertIn('OfficeGuideStepIllustration Scene="visualStep.Scene"', template)
        self.assertIn('Sections.Count', template)
        self.assertIn('OpenDetailedSection(visualTopic.Id)', template)
        self.assertIn('pendingSectionId', template)
        self.assertIn('await ScrollTo(sectionId)', template)

    def test_visual_walkthroughs_show_examples_for_every_office_guide(self):
        pages = [
            GUIDES / "DabirkhaneGuide.razor",
            GUIDES / "IncomingLetterGuide.razor",
            GUIDES / "OrganizationalEmailGuide.razor",
            GUIDES / "OutgoingLetterGuide.razor",
            GUIDES / "PersonalEmailGuide.razor",
            OFFICE / "Letters/InnerLetterGuide.razor",
        ]
        component = (GUIDES / "OfficeGuideStepIllustration.razor").read_text()
        models = (GUIDES / "GuideModels.cs").read_text()
        for page in pages:
            with self.subTest(page=page.name):
                steps = page.read_text().split("GuideStep[] QuickSteps", 1)[1].split("GuideLink[]", 1)[0]
                self.assertEqual(3, steps.count("new(GuideSceneKind."))
                self.assertIn("new GuideVisualField[]", steps)
        inner = (OFFICE / "Letters/InnerLetterGuide.razor").read_text()
        self.assertIn("GuideSceneKind.LetterDocument", inner)
        self.assertIn("درخواست بررسی تجهیزات", inner)
        self.assertIn("با سلام، به‌منظور برنامه‌ریزی خرید", inner)
        personal = (GUIDES / "PersonalEmailGuide.razor").read_text()
        organization = (GUIDES / "OrganizationalEmailGuide.razor").read_text()
        for text in (personal, organization):
            self.assertIn("example.invalid", text)
        self.assertIn("••••••••", personal)
        self.assertIn("تصویر آموزشی؛ داده‌ها ساختگی‌اند", component)
        self.assertIn("اسکرین‌شات واقعی سامانه نیست", component)
        self.assertIn("GuideSceneKind.LetterDocument", component)
        self.assertIn("GuideSceneKind.Form", component)
        self.assertIn("GuideSceneKind.Inbox", component)
        self.assertIn("GuideSceneKind.Workflow", component)
        self.assertIn("GuideSceneKind.Account", component)
        self.assertIn("GuideSceneKind.RouteMap", component)
        self.assertIn("GuideScene", models)

    def test_mode_preference_is_remembered_without_account_or_server_data(self):
        template = (GUIDES / "OfficeGuide.razor").read_text()
        self.assertIn('ViewPreferenceKey = "officeGuideDisplayMode"', template)
        self.assertIn('ModePreferenceKey => Sections.Count > 0', template)
        self.assertIn('Sections[0].Id', template)
        self.assertIn('localStorage.getItem', template)
        self.assertIn('localStorage.setItem', template)
        self.assertIn('savedMode, "text"', template)
        self.assertIn('catch (Exception ex) when (ex is JSException or InvalidOperationException)', template)

    def test_sidebar_stays_unchanged_and_other_module_guides_do_not_get_the_picker(self):
        nav = (CLIENT / "Layout/NavMenu.razor").read_text()
        office_group = nav.split("@* ============ اتوماسیون اداری توکا ============ *@", 1)[1].split("@* ============ صورتجلسه", 1)[0]
        self.assertNotIn("راهنما", office_group)
        self.assertNotIn("guide-reading-mode", nav)
        self.assertNotIn('EnableViewModePicker="true"', (CLIENT / "Pages/ItAssets/WorkOrdersGuide.razor").read_text())
        self.assertNotIn('EnableViewModePicker="true"', (CLIENT / "Pages/Shop/ShopGuide.razor").read_text())
        self.assertNotIn('EnableViewModePicker="true"', (CLIENT / "Pages/Moadian/Guides/MoadianGuide.razor").read_text())
        self.assertIn('[Parameter] public bool EnableViewModePicker { get; set; }', (GUIDES / "OfficeGuide.razor").read_text())

    def test_visual_mode_is_responsive_accessible_and_print_controls_remain_hidden(self):
        css = (GUIDES / "OfficeGuide.razor.css").read_text()
        for rule in [
            "::deep .guide-reading-mode", "::deep .guide-visual-steps", "::deep .guide-visual-topic-grid",
            "::deep .guide-step-illustration", "::deep .guide-scene-document-stage", "::deep .guide-scene-workflow",
            "::deep .guide-reading-option:focus-visible", "@media (max-width: 640px)", "@media print"
        ]:
            self.assertIn(rule, css)
        template = (GUIDES / "OfficeGuide.razor").read_text()
        self.assertIn('class="guide-reading-mode no-print"', template)
        self.assertIn('officeGuides.print', template)

    def test_email_modes_have_distinct_instructions(self):
        personal = (GUIDES / "PersonalEmailGuide.razor").read_text()
        organization = (GUIDES / "OrganizationalEmailGuide.razor").read_text()
        self.assertIn('Id="personal-email-privacy"', personal)
        self.assertNotIn('Id="organization-email-official"', personal)
        self.assertIn('Id="organization-email-official"', organization)
        self.assertIn('if (personalMode)', (OFFICE / "Email.razor").read_text())

    def test_shared_mobile_and_print_support(self):
        css = (GUIDES / "OfficeGuide.razor.css").read_text()
        for rule in ['::deep .guide-hero', '::deep .guide-section', '@media (max-width: 640px)', '@media print']:
            self.assertIn(rule, css)
        template = (GUIDES / "OfficeGuide.razor").read_text()
        self.assertIn('officeGuides.scrollTo', template)
        self.assertIn('officeGuides.print', template)
        host_css = (CLIENT / "wwwroot/css/letters.css").read_text()
        self.assertIn('.ltx.guide-open .email-shell', host_css)
        self.assertIn('.ltx.guide-open .rail { display:none !important;', host_css)


if __name__ == "__main__":
    unittest.main()
