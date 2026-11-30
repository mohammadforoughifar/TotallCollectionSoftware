"""Contracts for complete, bounded rendering of the visit photo catalog."""
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "src"
SERVICE = (ROOT / "Inventory.Api/Services/SalesVisit/VisOrderService.cs").read_text(encoding="utf-8")
CONTROLLER = (ROOT / "Inventory.Api/Controllers/SalesVisit/SalesVisitController.cs").read_text(encoding="utf-8")
CLIENT = (ROOT / "Inventory.Client/Services/SalesVisitApi.cs").read_text(encoding="utf-8")
CATALOG = (ROOT / "Inventory.Client/Pages/SalesVisit/VisitCatalog.razor").read_text(encoding="utf-8")


class CatalogPaginationTests(unittest.TestCase):
    def test_api_has_stable_paging_and_keeps_old_default_for_row_form(self):
        self.assertIn('int take = 50, int page = 1', SERVICE)
        listing = SERVICE.split('public async Task<List<VisProductLite>> ProductsAsync(', 1)[1].split('return list;', 1)[0]
        self.assertIn('OrderBy(p => p.Name).ThenBy(p => p.Id)', listing)
        self.assertIn('.Skip(offset).Take(pageSize)', listing)
        self.assertLess(listing.index('.Skip(offset).Take(pageSize)'), listing.index('.ToListAsync();'))
        self.assertIn('int page = 1, [FromQuery] int take = 50', CONTROLLER)
        self.assertIn('_svc.ProductsAsync(actor, warehouseId, search, take, page)', CONTROLLER)
        self.assertIn('ProductsPageAsync(int? warehouseId, int page, int pageSize = 100)', CLIENT)
        self.assertIn('Math.Clamp(pageSize, 1, 100)', CLIENT)

    def test_catalog_fetches_every_batch_and_ignores_outdated_warehouse(self):
        loader = CATALOG.split('private async Task LoadProductsAsync()', 1)[1]
        self.assertIn('var selectedWarehouse = warehouseId;', loader)
        self.assertIn('var version = ++productLoadVersion;', loader)
        self.assertIn('for (var batch = 1; ; batch++)', loader)
        self.assertIn('Api.ProductsPageAsync(selectedWarehouse, batch, FetchPageSize)', loader)
        self.assertIn('all.AddRange(chunk);', loader)
        self.assertIn('if (chunk.Count < FetchPageSize) break;', loader)
        self.assertIn('if (version != productLoadVersion) return;', loader)
        self.assertIn('products = all;', loader)
        self.assertIn('private const int FetchPageSize = 100;', CATALOG)

    def test_only_current_page_cards_and_images_are_rendered(self):
        self.assertIn('private const int PageSize = 24;', CATALOG)
        self.assertIn('filteredProducts.Skip((currentPage - 1) * PageSize).Take(PageSize).ToList()', CATALOG)
        self.assertIn('@foreach (var p in pageProducts)', CATALOG)
        self.assertNotIn('@foreach (var p in visible)', CATALOG)
        self.assertRegex(CATALOG, r'<img src="@p.ImageUrlResolved"[^>]*loading="lazy"[^>]*decoding="async"')
        self.assertIn('data-catord-pagination', CATALOG)
        self.assertIn('GoToPage(currentPage + 1)', CATALOG)
        self.assertIn('GoToPage(currentPage - 1)', CATALOG)

    def test_filters_restart_from_page_one_but_cart_remains_across_pages(self):
        for hook in ('@bind:after="ResetPage"', '@onchange="OnStockFilterChanged"',
                     'private void AllCategories() { category = ""; ResetPage(); }',
                     'private void PickCategory(string c) { category = c; ResetPage(); }'):
            self.assertIn(hook, CATALOG)
        change_page = CATALOG.split('private async Task GoToPage(', 1)[1].split('private void ClearCart()', 1)[0]
        self.assertNotIn('cart.Clear()', change_page)
        self.assertIn('private async Task OnWarehouseChanged()', CATALOG)
        self.assertIn('cart.Clear();', CATALOG.split('private async Task OnWarehouseChanged()', 1)[1].split('private async Task LoadProductsAsync()', 1)[0])


if __name__ == '__main__':
    unittest.main()
