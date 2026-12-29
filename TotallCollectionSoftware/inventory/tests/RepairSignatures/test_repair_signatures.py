"""Static regression contracts for the two repair customer-signature events.

The repository's .NET SDK is not available in the lightweight receipt-test environment;
these checks intentionally complement (not replace) the C# integration tests.
"""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
CLIENT = ROOT / 'src/Inventory.Client'
API = ROOT / 'src/Inventory.Api'
SHARED = ROOT / 'src/Inventory.Shared'


def read(path: Path) -> str:
    return path.read_text(encoding='utf-8')


class RepairSignatureContracts(unittest.TestCase):
    def test_intake_and_delivery_have_independent_capture_and_save_paths(self):
        page = read(CLIENT / 'Pages/Repairs/Repairs.razor')
        self.assertEqual(page.count('<RepairSignaturePad'), 2)
        self.assertIn('@ref="receivedSignaturePad"', page)
        self.assertIn('@ref="deliverySignaturePad"', page)
        self.assertIn('form.ReceivedSignature = new RepairSignatureDto', page)
        self.assertIn('invoicing.DeliverySignature = new RepairSignatureDto', page)
        self.assertIn('DeliverySignature = invoicing.DeliverySignature', page)

        service = read(API / 'Services/Repairs/RepairService.cs')
        self.assertIn('ApplyReceivedSignature(entity, incomingReceivedSignature, party.Name)', service)
        self.assertIn('ApplyDeliverySignatureAsync(r, request.DeliverySignature)', service)
        self.assertIn('public RepairSignatureDto? DeliverySignature', read(SHARED / 'Dtos/RepairDtos.cs'))

    def test_snapshot_is_built_from_all_devices_and_keeps_technical_details(self):
        service = read(API / 'Services/Repairs/RepairService.cs')
        self.assertGreaterEqual(service.count('BuildSignatureDeviceSummary(entity)'), 2)
        summary = service[service.index('private static string BuildSignatureDeviceSummary'):]
        for field in ('DeviceType', 'DeviceModel', 'SerialNumber', 'Accessories', 'ProblemDescription'):
            self.assertIn(field, summary)
        self.assertIn('string.Join(" | ", rows)', service)
        self.assertIn('entity.DeliverySignatureDeviceSummary = BuildSignatureDeviceSummary(entity)', service)
        self.assertIn('entity.Devices is { Count: > 0 }', summary)

    def test_schema_has_eight_independent_columns_and_startup_repair(self):
        entity = read(API / 'Entities/Repairs/RepairOrder.cs')
        schema = read(API / 'Data/RepairSignatureSchemaV1.cs')
        initializer = read(API / 'Data/DbInitializer.cs')
        prefixes = ('ReceivedSignature', 'DeliverySignature')
        suffixes = ('DataUrl', 'SignerName', 'DeviceSummary', 'SignedAt')
        for prefix in prefixes:
            for suffix in suffixes:
                name = prefix + suffix
                self.assertIn(name, entity)
                self.assertIn(name, schema)
        self.assertEqual(initializer.count('RepairSignatureSchemaV1.EnsureAsync(db)'), 2)

    def test_delivery_receipt_prints_captured_proof_and_snapshot(self):
        receipt = read(CLIENT / 'Pages/Repairs/RepairDeliveryReceiptPrint.cs')
        for marker in ('signature-proof-image', 'signature-proof-summary',
                       'signature.SignerName', 'signature.SignedAt', 'repair.ReceivedSignature',
                       'repair.DeliverySignature', 'مهر و امضای فروشگاه', 'shop-signature-space',
                       'با این مشخصات به فروشگاه تحویل داده شده'):
            self.assertIn(marker, receipt)
        self.assertEqual(receipt.count('AppendSignatureProof(sb,'), 2)
        self.assertIn('با این مشخصات به فروشگاه تحویل داده شده',
                      read(CLIENT / 'Pages/Repairs/Repairs.razor'))
        # The ordinary no-signature roll remains the established regression default.
        self.assertIn('{thermalWidth}mm 280mm', receipt)
        self.assertIn('ThermalCss(thermalWidth)', receipt)


if __name__ == '__main__':
    unittest.main()
