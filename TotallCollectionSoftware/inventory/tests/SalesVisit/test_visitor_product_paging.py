"""Server-side product paging contract for the shop's two visitor order styles."""
import unittest
from pathlib import Path


SRC = Path(__file__).resolve().parents[2] / "src"


def source(path):
    return (SRC / path).read_text(encoding="utf-8")


class VisitorProductPagingTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.service = source("Inventory.Api/Services/SalesVisit/VisOrderService.cs")
        cls.controller = source("Inventory.Api/Controllers/SalesVisit/SalesVisitController.cs")
        cls.api = source("Inventory.Client/Services/SalesVisitApi.cs")
        cls.catalog = source("Inventory.Client/Pages/SalesVisit/VisitCatalog.razor")
        cls.form = source("Inventory.Client/Pages/SalesVisit/VisitForm.razor")

    def test_count_filter_and_order_precede_database_skip_take(self):
        query = self.service.split("public async Task<VisProductPage> ProductsAsync", 1)[1].split(
            "private async Task PopulateProductDetailsAsync", 1)[0]
        self.assertIn("p.CompanyId == null || p.CompanyId == cid", query)
        self.assertIn("p.WarehouseId == null || p.WarehouseId == warehouseId", query)
        self.assertLess(query.index("if (!string.IsNullOrWhiteSpace(search))"), query.index("var allCount = await q.CountAsync()"))
        self.assertLess(query.index("if (onlyInStock)"), query.index("var allCount = await q.CountAsync()"))
        self.assertLess(query.index("if (!string.IsNullOrEmpty(category))"), query.index("var total ="))
        self.assertLess(query.index("var ordered = sort switch"), query.index(".Skip(Paging.Offset(page, take)).Take(take)"))
        self.assertLess(query.index(".Skip(Paging.Offset(page, take)).Take(take)"), query.index(".ToListAsync()"))
        self.assertIn("ThenBy(p => p.Id)", query)
        self.assertIn("Take(take)", query)
        self.assertIn("TotalCount = total", query)
        self.assertIn("AllCount = allCount", query)

    def test_shop_filters_and_prices_apply_to_all_pages(self):
        query = self.service.split("public async Task<VisProductPage> ProductsAsync", 1)[1].split(
            "private async Task PopulateProductDetailsAsync", 1)[0]
        self.assertIn("_db.Stocks.Any", query)
        self.assertIn("p.IsService ||", query)
        self.assertIn("_db.ShopSalePrices", query)
        self.assertIn("h.EffectiveDate < tomorrow", query)
        self.assertIn("categoryCounts = includeCategories", query)
        self.assertIn("take = Math.Clamp(take, 1, 100)", query)

    def test_controller_and_client_pass_page_and_take(self):
        self.assertIn("ActionResult<VisProductPage>> Products", self.controller)
        self.assertIn("_svc.ProductsAsync(actor, warehouseId, search, page, take, category,", self.controller)
        self.assertIn("&page={page}&take={take}", self.api)
        self.assertIn("&onlyInStock={onlyInStock.ToString().ToLowerInvariant()}", self.api)
        self.assertIn("ProductCount = (await _svc.ProductsAsync", self.controller)
        self.assertIn(")).TotalCount", self.controller)

    def test_photo_catalog_paginates_without_filtering_one_page_locally(self):
        self.assertIn("private const int PageSize = 24;", self.catalog)
        self.assertIn("includeCategories: true", self.catalog)
        self.assertIn("data-products-pagination", self.catalog)
        self.assertIn("LoadProductsAsync(page + 1)", self.catalog)
        self.assertIn("LoadProductsAsync(page - 1)", self.catalog)
        self.assertIn("productPage.CategoryCounts", self.catalog)
        self.assertNotIn("private List<VisProductLite> visible", self.catalog)

    def test_row_combo_paginates_search_and_preserves_selected_items(self):
        self.assertIn("private const int ComboPageSize = 5;", self.form)
        self.assertIn("Api.ProductsAsync(model.WarehouseId, comboQuery.Trim(), page, ComboPageSize)", self.form)
        self.assertIn("LoadProductPageAsync(comboProducts.Page + 1)", self.form)
        self.assertIn("LoadProductPageAsync(comboProducts.Page - 1)", self.form)
        self.assertIn("await Task.Delay(250, debounce.Token)", self.form)
        self.assertIn("selectedIds.Contains(id)", self.form)
        self.assertIn("Api.ProductPricesAsync(ids, warehouseId)", self.form)


if __name__ == "__main__":
    unittest.main()
