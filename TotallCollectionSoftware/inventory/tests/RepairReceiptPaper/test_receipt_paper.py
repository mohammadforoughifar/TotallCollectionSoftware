"""Contracts for repair-delivery receipt paper choices; no .NET runtime required."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
CLIENT = ROOT / 'src/Inventory.Client'
PREVIEW = ROOT.parent.parent / 'preview/repair-delivery-receipt'


def read(relative):
    return (CLIENT / relative).read_text(encoding='utf-8')


class RepairReceiptPaperContracts(unittest.TestCase):
    def test_only_delivery_receipt_offers_thermal_widths(self):
        repairs = read('Pages/Repairs/Repairs.razor')
        self.assertIn('new object[] { new[] { "58mm", "80mm" } }', repairs)
        self.assertNotIn('new object[] { new[] { "A4", "58mm", "80mm" } }', repairs)
        self.assertIn('printSettings.RepairDeliveryWarrantyEnabled, selectedPaper', repairs)
        # Existing invoice entry points keep the shared A4/A5 chooser.
        self.assertIn('"shopPrintPreview.choosePaper"', read('Pages/Repairs/Repairs.razor'))
        self.assertNotIn('58mm', read('Pages/Orders/SaleInvoicePrint.cs'))

    def test_builder_always_uses_thermal_layout(self):
        builder = read('Pages/Repairs/RepairDeliveryReceiptPrint.cs')
        self.assertIn('string? paperSize = null', builder)
        self.assertIn('ThermalWidth(paperSize)', builder)
        self.assertIn('{thermalWidth}mm 280mm', builder)
        self.assertIn('ThermalCss(thermalWidth)', builder)
        self.assertIn('A4/A5 belongs to invoices', builder)
        self.assertIn('__RECEIPT_PAPER__', builder)
        self.assertNotIn('@page { size:A4 portrait', builder)
        self.assertIn('return 58;', builder)
        self.assertNotIn('thermalWidth > 0', builder)
        self.assertIn('thermal-58', builder)
        self.assertIn('if (value is "80" or "80mm") return 80;', builder)
        self.assertIn('sheet thermal thermal-', builder)
        self.assertNotIn('public const string Css = RepairInvoicePrint.Css', builder)
        self.assertIn('@page { size:__RECEIPT_PAPER__; margin:1mm 0mm; }', builder)
        self.assertIn('font-size:14px', builder)

    def test_shared_chooser_keeps_default_and_supports_custom_widths(self):
        script = read('wwwroot/js/shop-print-preview.js')
        self.assertIn("['A4', 'A5']", script)
        self.assertIn("'58mm': '۵۸ میلی‌متر (حرارتی)'", script)
        self.assertIn("'80mm': '۸۰ میلی‌متر (حرارتی)'", script)
        self.assertIn('const length = /(\\d+(?:\\.\\d+)?)(mm|cm|in|pt|px)', script)

        self.assertIn('session.thermal', script)
        self.assertIn('session.zoom = settings.thermal ? 1.5 : 1;', script)

    def test_preview_contains_both_widths_and_warranty_states(self):
        index = (PREVIEW / 'index.html').read_text(encoding='utf-8')
        self.assertIn('function sizePreview()', index)
        self.assertIn('id="receiptFrameWrap"', index)
        for value in ('58mm', '80mm'):
            self.assertIn(f'value="{value}"', index)
        self.assertNotIn('value="A4"', index)
        self.assertIn('src="receipt-no-warranty-58mm.html"', index)
        self.assertNotIn('id="warrantyToggle"', index)
        self.assertIn('تنظیمات فروشگاه ← چاپ فیش تحویل تعمیرات', index)
        for width in (58, 80):
            for state in ('warranty', 'no-warranty'):
                path = PREVIEW / f'receipt-{state}-{width}mm.html'
                self.assertTrue(path.is_file(), path)
                html = path.read_text(encoding='utf-8')
                self.assertIn(f'size:{width}mm 280mm', html)
                self.assertIn(f'thermal-{width}', html)
                self.assertIn('class="mark company-logo"', html)

    def test_duplicate_notes_and_legal_text_are_compact(self):
        builder = read('Pages/Repairs/RepairDeliveryReceiptPrint.cs')
        self.assertNotIn('var partyNote', builder)
        self.assertNotIn('Meta(sb, "شماره پذیرش"', builder)
        self.assertNotIn('Meta(sb, "تعمیرکار"', builder)
        self.assertIn('مشتری تأیید می‌کند', builder)
        self.assertIn('با تشکر از اعتماد شما', builder)
        for width in (58, 80):
            for state in ('warranty', 'no-warranty'):
                html = (PREVIEW / f'receipt-{state}-{width}mm.html').read_text(encoding='utf-8')
                body = html.split('<body>', 1)[1]
                self.assertNotIn('party-note', body)
                self.assertNotIn('caption">فیش تحویل', body)
                self.assertNotIn('<span>تعمیرکار</span>', body)

    def test_delivery_sections_follow_thermal_receipt_order(self):
        builder = read('Pages/Repairs/RepairDeliveryReceiptPrint.cs')
        builder_markers = (
            'SectionHead(sb, 1,', 'SectionHead(sb, 2,',
            'class=\\"delivered\\"', 'class=\\"grand-total\\"',
            'class=\\"terms warranty-terms\\"', 'class=\\"terms declaration\\"',
            'class=\\"signatures\\"',
        )
        positions = [builder.index(marker) for marker in builder_markers]
        self.assertEqual(positions, sorted(positions))
        for width in (58, 80):
            for state in ('warranty', 'no-warranty'):
                html = (PREVIEW / f'receipt-{state}-{width}mm.html').read_text(encoding='utf-8')
                markers = [
                    '<section class="meta"', '<div class="devices">',
                    '<h2>شرح خدمات و قطعات</h2>', '<div class="delivered">',
                    '<section class="grand-total">',
                ]
                self.assertNotIn('<section class="party">', html)
                if state == 'warranty':
                    markers.append('<div class="terms warranty-terms">')
                else:
                    self.assertNotIn('<div class="terms warranty-terms">', html)
                markers.extend(('<div class="terms declaration">', '<section class="signature-proofs">', '<section class="signatures">'))
                self.assertIn('shop-signature', html)
                positions = [html.index(marker) for marker in markers]
                self.assertEqual(positions, sorted(positions), f'{state} {width}mm')

    def test_recipient_is_merged_into_acceptance_meta(self):
        builder = read('Pages/Repairs/RepairDeliveryReceiptPrint.cs')
        self.assertIn('Meta(sb, "تحویل‌گیرنده"', builder)
        self.assertIn('Meta(sb, "شماره تحویل‌گیرنده", phone, true)', builder)
        self.assertNotIn('تحویل‌گیرنده / صاحب دستگاه', builder)

    def test_compact_delivery_receipt_keeps_proof_and_shop_blocks(self):
        builder = read('Pages/Repairs/RepairDeliveryReceiptPrint.cs')
        self.assertIn('receipt-compact', builder)
        self.assertIn('.thermal.receipt-compact .signature-proof-image', builder)
        self.assertIn('max-height:8mm', builder)
        self.assertIn('padding:0 1mm; color:#111', builder)
        self.assertIn('.thermal.receipt-compact .signatures .signature-box', builder)
        self.assertIn('height:14mm', builder)
        self.assertIn('.thermal.receipt-compact .signatures .shop-signature-space', builder)
        self.assertIn('{thermalWidth}mm 280mm', builder)
        self.assertEqual(builder.count('AppendSignatureProof(sb,'), 2)


if __name__ == '__main__':
    unittest.main()
