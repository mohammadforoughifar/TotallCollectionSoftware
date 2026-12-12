"""Contracts for editing and filtering products on the catalog page."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / "src"


def read(path):
    return (SRC / path).read_text(encoding="utf-8")


PRODUCTS_PAGE = read("Inventory.Client/Pages/Catalog/Products.razor")
PRODUCT_DTO = read("Inventory.Shared/Dtos/CatalogDtos.cs")
INVENTORY_SERVICE = read("Inventory.Api/Services/Catalog/InventoryService.cs")
WAREHOUSING_SERVICE = read("Inventory.Api/Services/Warehousing/WarehousingService.cs")
WAREHOUSING_PAGE = read("Inventory.Client/Pages/Warehousing/InvProducts.razor")
OPENING_WIZARD = read("Inventory.Client/Pages/Shop/OpeningBalanceWizard.razor")
PRODUCTS_CONTROLLER = read("Inventory.Api/Controllers/Catalog/ProductsController.cs")
EXPORT_SERVICE = read("Inventory.Api/Services/Export/ExportService.cs")


class CatalogProductMaintenanceTests(unittest.TestCase):
    def test_image_removal_is_pending_until_save_and_a_new_upload_cancels_it(self):
        remove = PRODUCTS_PAGE.split("private void RemoveImage()", 1)[1].split("private void SetKind", 1)[0]
        self.assertIn('title="حذف عکس" @onclick="RemoveImage"', PRODUCTS_PAGE)
        self.assertIn("form.ImageUrl = null;", remove)
        self.assertIn("form.ClearImage = editing;", remove)
        self.assertIn("imagePreviewData = null;", remove)
        self.assertNotIn("ProductSvc.", remove)  # Cancel must leave the saved photo untouched.
        upload = PRODUCTS_PAGE.split("form.ImageUrl = res.Url;", 1)[1].split("else", 1)[0]
        self.assertIn("form.ClearImage = false;", upload)
        self.assertIn("await ProductSvc.SaveAsync(form);", PRODUCTS_PAGE)
        self.assertIn("public bool ClearImage { get; set; }", PRODUCT_DTO)

    def test_initial_quantity_is_loaded_for_edit_and_can_be_set_to_zero(self):
        self.assertIn("private async Task OpenEdit(Product p)", PRODUCTS_PAGE)
        self.assertIn("details = await ProductSvc.GetByIdAsync(p.Id)", PRODUCTS_PAGE)
        self.assertIn("details.InitialQuantity.HasValue", PRODUCTS_PAGE)
        self.assertIn('data-initial-quantity', PRODUCTS_PAGE)
        self.assertIn("disabled=\"@(editing && !initialQuantityEditable)\"", PRODUCTS_PAGE)
        self.assertIn("form.InitialQuantity = initialQuantityEditable ? initial : null;", PRODUCTS_PAGE)
        self.assertIn("public decimal? InitialQuantity { get; set; }", PRODUCT_DTO)

    def test_backend_updates_only_a_single_initial_line_and_recalculates_stock(self):
        self.assertIn("IsEditableProductInitialStockTransaction(initialTransactions[0])", INVENTORY_SERVICE)
        self.assertIn("ProductInitialStockDescriptionPrefix", INVENTORY_SERVICE)
        self.assertIn("transaction.Lines.Count == 1", INVENTORY_SERVICE)
        self.assertIn("dto.InitialQuantity = hasLinkedHistory ? null : initialLines[0].Line.Quantity;", INVENTORY_SERVICE)
        self.assertIn("dto.InitialQuantity = hasStockHistory ? null : 0m;", INVENTORY_SERVICE)
        self.assertIn("ApplyEditedInitialQuantityAsync(entity, dto)", INVENTORY_SERVICE)
        self.assertIn("_db.InvDocLines.AsNoTracking().AnyAsync(l => l.ProductId == id)", INVENTORY_SERVICE)
        edit = INVENTORY_SERVICE.split("private async Task ApplyEditedInitialQuantityAsync(", 1)[1].split(
            "private async Task ValidateInitialQuantityAsync", 1)[0]
        self.assertIn("initialLines.Count > 1", edit)
        self.assertIn("!IsEditableProductInitialStockTransaction(transaction) || hasLinkedHistory", edit)
        self.assertIn("line.Quantity = quantity;", edit)
        self.assertIn("await RecalcStockAsync(transaction.WarehouseId, entity.Id);", edit)
        self.assertIn("await EnsureNoNegativeStockAsync(new[] { (transaction.WarehouseId, entity.Id) });", edit)
        self.assertIn("if (line.Quantity == quantity) return;", edit)
        self.assertIn("if (quantity < 0)", INVENTORY_SERVICE)

    def test_non_service_products_require_a_specific_warehouse(self):
        assignment = PRODUCTS_PAGE.split('<label class="form-label">انبار کالا', 1)[1].split("</div>", 1)[0]
        self.assertIn("required", assignment)
        self.assertIn('option value="" disabled', assignment)
        self.assertNotIn("همه انبارها", assignment)
        self.assertIn("if (assignedWarehouseId is null)", PRODUCTS_PAGE)
        self.assertIn("if (!dto.IsService)", INVENTORY_SERVICE)
        self.assertIn("برای هر کالا باید یک انبار مشخص انتخاب شود.", INVENTORY_SERVICE)

        self.assertIn("if (!form.IsService && assignedWarehouseId is null)", WAREHOUSING_PAGE)
        self.assertIn("if (!dto.IsService)", WAREHOUSING_SERVICE)
        self.assertIn("WarehouseId = warehouseLookup.FirstOrDefault()?.Id", OPENING_WIZARD)

    def test_warehouse_filter_is_applied_to_list_and_exports(self):
        self.assertIn('aria-label="فیلتر بر اساس انبار"', PRODUCTS_PAGE)
        self.assertIn("@foreach (var warehouse in whLookup)", PRODUCTS_PAGE)
        self.assertIn("private async Task OnWarehouseFilterChanged(ChangeEventArgs e)", PRODUCTS_PAGE)
        self.assertIn("GetProductsAsync(search, belowOnly, page, PageSize,", PRODUCTS_PAGE)
        self.assertIn("warehouseId: warehouseFilterId, categoryId: categoryFilterId", PRODUCTS_PAGE)
        self.assertIn('["search"] = search', PRODUCTS_PAGE)
        self.assertIn('["categoryId"] = categoryFilterId is > 0 ? categoryFilterId.Value : null', PRODUCTS_PAGE)
        self.assertIn('["warehouseId"] = warehouseFilterId is > 0 ? warehouseFilterId.Value : null', PRODUCTS_PAGE)
        self.assertIn('["below"] = belowOnly', PRODUCTS_PAGE)
        self.assertIn("[FromQuery] int? warehouseId", PRODUCTS_CONTROLLER)
        self.assertIn("p.IsService || p.WarehouseId == warehouseId", INVENTORY_SERVICE)
        self.assertGreaterEqual(EXPORT_SERVICE.count("q.Search, q.CategoryId, q.WarehouseId"), 2)


if __name__ == "__main__":
    unittest.main()
