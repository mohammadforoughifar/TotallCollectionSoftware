"""Contracts for re-importable product-list Excel exports."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2] / "src"
API = ROOT / "Inventory.Api"
CLIENT = ROOT / "Inventory.Client"

INVENTORY = (API / "Services/Catalog/InventoryService.cs").read_text(encoding="utf-8")
EXPORT = (API / "Services/Export/ExportService.cs").read_text(encoding="utf-8")
EXPORT_INTERFACE = (API / "Services/Export/IExportService.cs").read_text(encoding="utf-8")
EXPORT_CONTROLLER = (API / "Controllers/Export/ExportController.cs").read_text(encoding="utf-8")
EXCEL_WRITER = (API / "Services/Export/ExcelWriter.cs").read_text(encoding="utf-8")
PRODUCT_PAGE = (CLIENT / "Pages/Catalog/Products.razor").read_text(encoding="utf-8")


class ProductExportImportFormatTests(unittest.TestCase):
    def test_export_reuses_the_same_header_contract_as_both_import_templates(self):
        self.assertIn("internal static string[] ProductTemplateHeaders(ProductImportKind kind)", INVENTORY)
        self.assertIn("var headers = ProductTemplateHeaders(kind);", INVENTORY)
        self.assertIn("var headers = InventoryService.ProductTemplateHeaders(kind);", EXPORT)
        self.assertIn("ProductImportSheet(ProductImportKind.Goods", EXPORT)
        self.assertIn("ProductImportSheet(ProductImportKind.Services", EXPORT)
        self.assertIn("BuildProductImportSheetsAsync", EXPORT_INTERFACE)

    def test_goods_and_service_rows_match_the_import_column_order(self):
        self.assertIn("p.Code, p.Name, detail.Category ?? p.CategoryName, p.Unit,", EXPORT)
        self.assertIn("p.PurchasePrice, p.SalePrice, p.ReorderPoint, p.MaxStock,", EXPORT)
        self.assertIn("p.Barcode, p.Description, p.InvoiceVatValue,", EXPORT)
        self.assertIn('p.IsActive ? "فعال" : "غیرفعال", p.TaxCode,', EXPORT)
        self.assertIn("isService ? 0m : detail.InitialQuantity", EXPORT)
        self.assertIn('Title = isService ? "خدمات" : "کالاها"', EXPORT)
        self.assertIn('ShowRowNumbers = false', EXPORT)

    def test_fraction_permission_is_opt_in_and_exported(self):
        self.assertIn("allowsFraction = importedFraction ?? false;", INVENTORY)
        self.assertIn("importedFraction.Value != allowsFraction", INVENTORY)
        self.assertIn('cells.Add(detail.AllowsFractionalQuantity == true ? "بله" : "خیر")', EXPORT)

    def test_integer_formats_have_no_decimal_separator(self):
        self.assertIn('if (value == decimal.Truncate(value)) return forImport ? "0" : MoneyFormat;', EXCEL_WRITER)
        self.assertIn('NumberFormat(num, preserveFractionalDigits)', EXCEL_WRITER)
        self.assertIn('NumberFormat(money, true)', EXCEL_WRITER)
        self.assertIn('ws.Column(column).Style.NumberFormat.Format = "@"', INVENTORY)

    def test_opening_documents_and_manual_fields(self):
        self.assertIn("t.Type == TransactionType.Initial", INVENTORY)
        self.assertIn('t.Description.StartsWith("[OPENING:STOCK]")', INVENTORY)
        self.assertIn("product.InitialQuantity += line.Quantity", INVENTORY)
        self.assertIn("cells.Add(detail.WarehouseName)", EXPORT)
        self.assertIn("cells.Add(detail.ImageUrl)", EXPORT)
        self.assertIn("InitialQuantity = manualOpening ? openingQty : null", INVENTORY)
        self.assertIn("if (!manualOpening && openingQty > 0)", INVENTORY)

    def test_product_excel_endpoint_uses_a_raw_import_compatible_workbook(self):
        self.assertIn('isExcel && report.Key.Equals("inv-products", StringComparison.OrdinalIgnoreCase)', EXPORT_CONTROLLER)
        self.assertIn("BuildProductImportSheetsAsync(query)", EXPORT_CONTROLLER)
        self.assertIn("ExcelWriter.BuildImportCompatible(importSheets)", EXPORT_CONTROLLER)
        builder = EXCEL_WRITER.split("public static byte[] BuildImportCompatible(", 1)[1].split(
            "// بخش‌های سربرگ", 1)[0]
        self.assertIn("WriteHeader(ws, spec, 1);", builder)
        self.assertIn("var r = 2;", builder)
        self.assertIn("ws.SheetView.FreezeRows(1);", builder)
        self.assertNotIn("WriteTitle(ws, spec", builder)
        self.assertNotIn("WriteSummary(ws, spec", builder)
        self.assertNotIn("EffectiveTotalRow", builder)

    def test_importer_selects_the_sheet_for_the_chosen_kind(self):
        self.assertIn('var expectedSheet = isService ? "خدمات" : "کالاها";', INVENTORY)
        self.assertIn('var oppositeSheet = isService ? "کالاها" : "خدمات";', INVENTORY)
        self.assertIn("نوع ورود انتخاب‌شده با برگهٔ", INVENTORY)
        self.assertIn('ws.Row(1)', INVENTORY)
        self.assertIn("برگهٔ کالا یا خدمات بر اساس نوع انتخاب‌شده خوانده می‌شود", PRODUCT_PAGE)

    def test_export_button_explains_the_import_ready_sheets(self):
        self.assertIn('ExcelTitle="خروجی سازگار با قالب ورود اکسل؛ کالاها و خدمات در برگه‌های جداگانه"', PRODUCT_PAGE)


if __name__ == "__main__":
    unittest.main()
