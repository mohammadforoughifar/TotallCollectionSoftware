"""All detail-opening routes must reach the same guarded/cached readers."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
CLIENT = ROOT / 'src/Inventory.Client'
LETTERS = CLIENT / 'Pages/Office/Letters'
READERS = [LETTERS / 'LetterCartable.razor', LETTERS / 'Outgoing/OutgoingLetterCartable.razor', LETTERS / 'Outgoing/OutgoingLetterView.razor']


class DetailEntryPoints(unittest.TestCase):
    def test_every_body_reader_uses_the_shared_progress_and_cache(self):
        for path in READERS:
            source = path.read_text()
            with self.subTest(reader=path.name):
                self.assertIn('<LoadProgressBar ', source)
                self.assertIn('data-letter-detail-progress', source)
                self.assertIn('private readonly LetterDetailLoad detailLoad', source)
                self.assertIn('SanitizedLetterBody safeBody = new(deferImages: true)', source)
                self.assertIn('@safeBody.Get(', source)
                self.assertNotIn('@((MarkupString)RichLetterHtml.Sanitize(', source)
                self.assertIn('detailLoad.Dispose()', source)
                self.assertIn('تلاش دوباره', source)

    def test_internal_legacy_route_redirects_to_the_guarded_reader(self):
        source = (LETTERS / 'LetterView.razor').read_text()
        self.assertIn('@page "/letters/view/{LetterId:int}"', source)
        self.assertIn('letters?open={LetterId}', source)

    def test_unified_secretariat_list_and_archive_use_the_full_outgoing_reader(self):
        source = (LETTERS / 'Outgoing/OutgoingDabirkhane.razor').read_text()
        self.assertIn('OnOpen="View"', source)
        self.assertIn('() => View(ll.LetterId)', source)
        self.assertIn('outgoing-letters/view/{letterId}', source)
        self.assertIn('@page "/outgoing-letters/view/{LetterId:int}"', READERS[2].read_text())

    def test_cartable_lists_related_links_and_archives_share_one_load_method(self):
        for path in READERS[:2]:
            source = path.read_text()
            with self.subTest(reader=path.name):
                self.assertIn('await LoadDetailAsync(l.LetterId);', source)
                self.assertIn('await LoadDetailAsync(letterId);', source)
                self.assertIn('private async Task OpenById(int letterId)', source)
                self.assertIn('private void CloseReader()', source)
                self.assertIn('detailLoad.IsCurrent(token)', source)
                direct = source[source.index('_openingFromLink = hasOpenParam;'):]
                self.assertLess(direct.index('await OpenById(openId)'), direct.index('await ReloadAsync('))

    def test_html_sanitization_is_not_disabled_to_gain_speed(self):
        cache = (CLIENT / 'Services/SanitizedLetterBody.cs').read_text()
        self.assertLess(cache.index('RichLetterHtml.Sanitize(html)'), cache.index('new MarkupString(safe)'))
        sanitizer = (ROOT / 'src/Inventory.Shared/Security/RichLetterHtml.cs').read_text()
        for guard in ('AllowedTags.Contains', 'DangerousBlocks.Replace', 'DangerousTags.Replace', 'SafeImageSource(value)', 'SafeLink(value)', 'HtmlEncoder.Default.Encode(value)'):
            self.assertIn(guard, sanitizer)

    def test_cancellation_uses_the_existing_detail_endpoints(self):
        for file, route in [('LetterServices.cs', 'api/letters/{letterId}'), ('OutgoingLetterServices.cs', 'api/outgoing-letters/{letterId}')]:
            source = (CLIENT / 'Services' / file).read_text()
            self.assertIn('GetDetailAsync(int letterId, CancellationToken cancellationToken)', source)
            self.assertIn(f'($"{route}", cancellationToken)', source)


if __name__ == '__main__':
    unittest.main()
