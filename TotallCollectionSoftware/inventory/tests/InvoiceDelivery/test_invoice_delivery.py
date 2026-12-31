"""Contracts: an invoice can be delivered to the customer with a digital signature.

Requirement (Persian): "امکان تحویل فاکتور به مشتری (مشخص شدن تحویل شدن) و در زمان تحویل
امضای دیجیتالی مشتری (مشابه بخش تعمیرات) و همچنین چاپ فیش تحویل با امضای خطی مشتری
(مشابه فیش تحویل در بخش تعمیر)".

These tests pin the whole path:

  1. the transaction entity carries the delivery state and the signature,
  2. a self-healing schema adds those columns on both providers,
  3. the DTOs expose delivery state + signature (and a command with a signature),
  4. the server records a delivery only for a not-yet-delivered, not-cancelled sale
     and always requires a validated signature image,
  5. the client can request a delivery and print a delivery receipt,
  6. the invoice list/detail make the delivered state visible.
"""

from __future__ import annotations

import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / "src"

ENTITY = SRC / "Inventory.Api/Entities/Sales/Transaction.cs"
SCHEMA = SRC / "Inventory.Api/Data/OrderDeliverySchemaV1.cs"
INITIALIZER = SRC / "Inventory.Api/Data/DbInitializer.cs"
OPERATION_DTO = SRC / "Inventory.Shared/Dtos/OperationDtos.cs"
SERVICE = SRC / "Inventory.Api/Services/Catalog/InventoryService.cs"
SERVICE_CONTRACT = SRC / "Inventory.Api/Services/Catalog/IInventoryService.cs"
CONTROLLER = SRC / "Inventory.Api/Controllers/Sales/OrdersController.cs"
CLIENT_IFACE = SRC / "Inventory.Client/Services/IInventoryApi.cs"
CLIENT_IMPL = SRC / "Inventory.Client/Services/InventoryApiServices.cs"
ORDERS_PAGE = SRC / "Inventory.Client/Pages/Orders/Orders.razor"
RECEIPT_PRINT = SRC / "Inventory.Client/Pages/Orders/OrderDeliveryReceiptPrint.cs"


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8")


def method_body(source: str, signature: str) -> str:
    """Return the brace-balanced body of the first method whose signature contains `signature`."""
    index = source.find(signature)
    assert index >= 0, f"signature not found: {signature}"
    start = source.index("{", index)
    depth = 0
    for position in range(start, len(source)):
        if source[position] == "{":
            depth += 1
        elif source[position] == "}":
            depth -= 1
            if depth == 0:
                return source[start:position + 1]
    raise AssertionError("unbalanced braces")


class EntityAndSchemaTests(unittest.TestCase):
    def test_transaction_carries_delivery_state_and_signature(self):
        source = read(ENTITY)
        self.assertIn("public bool Delivered { get; set; }", source)
        self.assertIn("public DateTime? DeliveredAt { get; set; }", source)
        self.assertIn("public string? DeliveryReceiverName { get; set; }", source)
        self.assertIn("public string? DeliveryNote { get; set; }", source)
        self.assertIn("public string? DeliverySignatureDataUrl { get; set; }", source)
        self.assertIn("public string? DeliverySignatureSignerName { get; set; }", source)
        self.assertIn("public DateTime? DeliverySignatureSignedAt { get; set; }", source)
        # existing invoices are already handed over: the column must default to true
        self.assertRegex(source, r"Delivered \{ get; set; \} = true;")

    def test_schema_adds_every_column_for_both_providers(self):
        source = read(SCHEMA)
        for column in ("Delivered", "DeliveredAt", "DeliveryReceiverName", "DeliveryNote",
                       "DeliverySignatureDataUrl", "DeliverySignatureSignerName",
                       "DeliverySignatureDeviceSummary", "DeliverySignatureSignedAt"):
            self.assertIn(column, source, f"missing column {column}")
        self.assertIn("COL_LENGTH(N'dbo.Transactions', N'Delivered')", source)
        self.assertIn("ALTER TABLE [dbo].[Transactions] ADD [Delivered]", source)
        self.assertIn("ALTER TABLE [Transactions] ADD COLUMN [{name}] {definition}", source)
        self.assertIn('EnsureSqliteColumnAsync(db, columns, "Delivered", "INTEGER NOT NULL DEFAULT 1")', source)
        self.assertIn("PRAGMA table_info([Transactions])", source)

    def test_schema_is_wired_into_both_startup_paths(self):
        initializer = read(INITIALIZER)
        self.assertEqual(initializer.count("OrderDeliverySchemaV1.EnsureAsync(db)"), 2,
                         "both the SQLite and SQL Server startup paths must repair the columns")
        # each startup path must call it exactly once, right after the cheque-opening repair
        lines = [line.strip() for line in initializer.splitlines()]
        sites = [index for index, line in enumerate(lines)
                 if line == "await TrsChequeOpeningSchemaV1.EnsureAsync(db);"]
        self.assertEqual(len(sites), 2)
        for site in sites:
            self.assertEqual(lines[site + 1], "await OrderDeliverySchemaV1.EnsureAsync(db);",
                             "the delivery columns must be repaired in every startup path")


class DtoTests(unittest.TestCase):
    def test_order_dto_exposes_delivery_state(self):
        source = read(OPERATION_DTO)
        self.assertIn("public bool Delivered { get; set; } = true;", source)
        self.assertIn("public DateTime? DeliveredAt { get; set; }", source)
        self.assertIn("public OrderDeliverySignatureDto? DeliverySignature { get; set; }", source)

    def test_command_and_signature_dtos_exist(self):
        source = read(OPERATION_DTO)
        self.assertIn("public class OrderDeliverySignatureDto", source)
        self.assertIn("public class OrderDeliveryCommand", source)
        self.assertIn("public OrderDeliverySignatureDto? Signature { get; set; }", source)
        self.assertIn("public string? ReceiverName { get; set; }", source)
        self.assertIn("public string? Note { get; set; }", source)


class ServerContractTests(unittest.TestCase):
    def test_deliver_method_is_exposed_on_the_service_contract(self):
        contract = read(SERVICE_CONTRACT)
        self.assertIn("Task<Order> DeliverOrderAsync(int id, OrderDeliveryCommand cmd", contract)

    def test_controller_has_a_deliver_endpoint(self):
        source = read(CONTROLLER)
        self.assertIn("[HttpPost(\"{id:int}/deliver\")]", source)
        self.assertIn("Task<ActionResult<Order>> Deliver(int id, [FromBody] OrderDeliveryCommand cmd)", source)

    def test_delivery_requires_a_signature_image(self):
        body = method_body(read(SERVICE), "public async Task<Order> DeliverOrderAsync")
        self.assertIn("ValidateDeliverySignatureDataUrl", body)
        self.assertIn("برای تحویل فاکتور، امضای الکترونیکی مشتری الزامی است.", body)

    def test_delivery_is_refused_for_the_wrong_documents(self):
        body = method_body(read(SERVICE), "public async Task<Order> DeliverOrderAsync")
        self.assertIn("t.Type != TransactionType.Sale", body, "purchases and returns cannot be delivered")
        self.assertIn("فاکتور ابطال‌شده تحویل داده نمی‌شود.", body)
        self.assertIn("این فاکتور قبلاً تحویل داده شده است.", body)

    def test_delivery_stamps_the_state_and_signature(self):
        body = method_body(read(SERVICE), "public async Task<Order> DeliverOrderAsync")
        for fragment in ("t.Delivered = true;", "t.DeliveredAt = DateTime.Now;",
                         "t.DeliverySignatureDataUrl = cmd.Signature.DataUrl;",
                         "t.DeliverySignatureSignedAt = DateTime.Now;"):
            self.assertIn(fragment, body)

    def test_signature_validation_rejects_foreign_payloads(self):
        body = method_body(read(SERVICE), "private static void ValidateDeliverySignatureDataUrl")
        self.assertIn("data:image/png;base64,", body)
        self.assertIn("data:image/jpeg;base64,", body)
        self.assertIn("InvalidOperationException", body)

    def test_mapping_never_marks_a_cancelled_invoice_as_delivered(self):
        body = method_body(read(SERVICE), "private async Task<Order> ToOrderDtoAsync")
        self.assertIn("Delivered = t.Delivered && cancelRecord is null", body)

    def test_a_lightweight_flag_marks_a_signed_document(self):
        # the list never loads the image, but it must still know that a receipt exists
        self.assertIn("public bool HasDeliverySignature { get; set; }", read(OPERATION_DTO))
        body = method_body(read(SERVICE), "private async Task<Order> ToOrderDtoAsync")
        self.assertIn("HasDeliverySignature = cancelRecord is null && !string.IsNullOrWhiteSpace(t.DeliverySignatureDataUrl)", body)
        page = read(ORDERS_PAGE)
        self.assertIn("o.HasDeliverySignature", page)
        self.assertIn("viewing.HasDeliverySignature", page)

    def test_list_projection_skips_the_signature_image(self):
        body = method_body(read(SERVICE), "private async Task<Order> ToOrderDtoAsync")
        self.assertIn("includeDeliverySignature", body)
        source = read(SERVICE)
        self.assertIn("includeDeliverySignature: false", source,
                      "the invoice list must not load the (heavy) signature image")


class ClientContractTests(unittest.TestCase):
    def test_client_service_can_deliver(self):
        self.assertIn("Task<Order> DeliverAsync(int id, OrderDeliveryCommand cmd);", read(CLIENT_IFACE))
        impl = read(CLIENT_IMPL)
        self.assertIn('PostLongAsync<Order>($"api/orders/{id}/deliver", cmd)', impl)

    def test_orders_page_lets_the_user_deliver_and_print(self):
        source = read(ORDERS_PAGE)
        self.assertIn("private async Task PrintDeliveryReceipt(Order order)", source)
        self.assertIn("OrderDeliveryReceiptPrint.Build(full, profile, selectedPaper)", source)
        self.assertIn("OrderSvc.DeliverAsync(", source)
        self.assertIn("private void OpenDeliver(Order o)", source)

    def test_orders_page_shows_the_delivered_state(self):
        source = read(ORDERS_PAGE)
        self.assertIn("تحویل شده", source)
        self.assertIn("تحویل نشده", source)
        self.assertIn("o.Delivered", source)

    def test_delivery_requires_a_signature_in_the_ui(self):
        source = read(ORDERS_PAGE)
        self.assertIn("برای ثبت تحویل، امضای الکترونیکی مشتری را روی بوم وارد کنید.", source)
        self.assertIn("deliverySignaturePad", source)

    def test_receipt_builder_references_only_existing_members(self):
        # regression: the builder once used `PaymentMethod` without the enum's namespace
        # and `CompanyProfileDto.LogoBase64` instead of `LogoDataUrl`
        source = read(RECEIPT_PRINT)
        self.assertIn("using Inventory.Shared;", source, "PaymentMethod lives in Inventory.Shared")
        self.assertIn("profile?.LogoDataUrl", source)
        self.assertNotIn("LogoBase64", source)

    def test_receipt_prints_a_signature_line_for_the_customer(self):
        source = read(RECEIPT_PRINT)
        self.assertIn("public static string Build(Order order, CompanyProfileDto? profile, string? paperSize = null)", source)
        self.assertIn("فیش تحویل فاکتور", source)
        self.assertIn("امضای تحویل‌گیرنده", source)
        self.assertIn("signature-proof-image", source)
        self.assertIn("مهر و امضای فروشگاه", source)
        # thermal-only, exactly like the repair delivery receipt
        self.assertIn("58mm", source)
        self.assertIn("80mm", source)
        self.assertIn("data:image/png;base64,", source)


if __name__ == "__main__":
    unittest.main()
