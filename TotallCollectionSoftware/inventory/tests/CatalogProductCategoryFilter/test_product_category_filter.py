"""Contracts for category filtering in the base product catalog."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / "src"


def read(path):
    return (SRC / path).read_text(encoding="utf-8")


PAGE = read("Inventory.Client/Pages/Catalog/Products.razor")
CLIENT_CONTRACT = read("Inventory.Client/Services/IInventoryApi.cs")
CLIENT_SERVICE = read("Inventory.Client/Services/InventoryApiServices.cs")
API_CONTROLLER = read("Inventory.Api/Controllers/Catalog/ProductsController.cs")
API_CONTRACT = read("Inventory.Api/Services/Catalog/IInventoryService.cs")
API_SERVICE = read("Inventory.Api/Services/Catalog/InventoryService.cs")
EXPORT_SERVICE = read("Inventory.Api/Services/Export/ExportService.cs")
WAREHOUSING_SERVICE = read("Inventory.Api/Services/Warehousing/WarehousingService.cs")


class CatalogProductCategoryFilterTests(unittest.TestCase):
    def test_page_filter_reloads_from_first_page_and_is_in_export_query(self):
        self.assertIn('aria-label="فیلتر بر اساس گروه کالا"', PAGE)
        self.assertIn('value=""', PAGE)
        self.assertIn("categoryFilterOptions", PAGE)
        self.assertIn("GetAllAsync(activeOnly: false)", PAGE)
        self.assertIn("OnCategoryFilterChanged", PAGE)
        self.assertIn("page = 1;", PAGE.split("private async Task OnCategoryFilterChanged", 1)[1].split("private async Task OnBelowChanged", 1)[0])
        self.assertIn("categoryId: categoryFilterId", PAGE)
        self.assertIn('["categoryId"] = categoryFilterId is > 0 ? categoryFilterId.Value : null', PAGE)
        self.assertIn("زیرگروه‌های آن نیز نمایش داده می‌شوند", PAGE)

    def test_client_and_api_forward_category_id(self):
        self.assertIn("int? categoryId = null", CLIENT_CONTRACT)
        self.assertIn('if (categoryId is > 0) q += $"&categoryId={categoryId.Value}";', CLIENT_SERVICE)
        self.assertIn("[FromQuery] int? categoryId", API_CONTROLLER)
        self.assertIn("warehouseId, categoryId));", API_CONTROLLER)
        self.assertIn("int? categoryId = null", API_CONTRACT)

    def test_backend_filters_descendants_and_legacy_category_names_before_paging(self):
        method = API_SERVICE.split("public async Task<PagedResult<Product>> GetProductsAsync(", 1)[1].split(
            "public Task<List<LookupItem>> GetProductLookupsAsync", 1)[0]
        category_filter = method.split("if (categoryId is > 0)", 1)[1].split(
            "// Filtering belongs to the same SQL query", 1)[0]
        self.assertIn("category.ParentId", category_filter)
        self.assertIn("categoryIds.Contains(p.CategoryId.Value)", category_filter)
        self.assertIn("categoryNames.Contains(p.Category)", category_filter)
        self.assertLess(method.index("if (categoryId is > 0)"), method.index("var total = await q.CountAsync()"))
        self.assertIn("categoryFilterId", PAGE)

    def test_product_exports_keep_the_same_category_filter(self):
        self.assertGreaterEqual(EXPORT_SERVICE.count("q.Search, q.CategoryId, q.WarehouseId"), 2)
        products_method = WAREHOUSING_SERVICE.split("public async Task<PagedResult<InvProduct>> GetProductsAsync(", 1)[1].split(
            "public async Task<PagedResult<InvStockRow>> GetStockAsync", 1)[0]
        self.assertIn("categoryNames.Contains(p.Category)", products_method)
        self.assertIn('["categoryId"] = categoryFilterId is > 0 ? categoryFilterId.Value : null', PAGE)


if __name__ == "__main__":
    unittest.main()
