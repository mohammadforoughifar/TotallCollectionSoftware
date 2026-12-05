"""Contract checks for the photo catalog's server-side product paging."""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "src"
SERVICE = (ROOT / "Inventory.Api/Services/SalesVisit/VisOrderService.cs").read_text(encoding="utf-8")
CONTROLLER = (ROOT / "Inventory.Api/Controllers/SalesVisit/SalesVisitController.cs").read_text(encoding="utf-8")
CLIENT = (ROOT / "Inventory.Client/Services/SalesVisitApi.cs").read_text(encoding="utf-8")
CATALOG = (ROOT / "Inventory.Client/Pages/SalesVisit/VisitCatalog.razor").read_text(encoding="utf-8")


class CatalogPaginationTests(unittest.TestCase):
    def test_api_pages_on_server_with_stable_order(self):
        listing = SERVICE.split('public async Task<VisProductPage> ProductsAsync(', 1)[1].split(
            'private async Task PopulateProductDetailsAsync', 1)[0]
        self.assertIn('int page = 1, int take = 50', SERVICE)
        self.assertIn('OrderBy(p => p.Name).ThenBy(p => p.Id)', listing)
        self.assertIn('.Skip(Paging.Offset(page, take)).Take(take)', listing)
        self.assertLess(listing.index('.Skip(Paging.Offset(page, take)).Take(take)'), listing.index('.ToListAsync();'))
        self.assertIn('int page = 1, [FromQuery] int take = 50', CONTROLLER)
        self.assertIn('_svc.ProductsAsync(actor, warehouseId, search, page, take, category,', CONTROLLER)
        self.assertIn('Task<VisProductPage> ProductsAsync(int? warehouseId, string? search, int page, int take,', CLIENT)

    def test_catalog_requests_page_and_ignores_stale_responses(self):
        loader = CATALOG.split('private async Task LoadProductsAsync(int requestedPage = 0)', 1)[1]
        self.assertIn('var version = ++productRequestVersion;', loader)
        self.assertIn('Api.ProductsAsync(warehouseId, search.Trim(), page, PageSize,', loader)
        self.assertIn('if (version != productRequestVersion) return;', loader)
        self.assertIn('productPage = result ?? new VisProductPage();', loader)
        self.assertNotIn('ProductsPageAsync', loader)

    def test_only_current_page_cards_and_images_render(self):
        self.assertIn('private const int PageSize = 24;', CATALOG)
        self.assertIn('@foreach (var p in products)', CATALOG)
        self.assertIn('private List<VisProductLite> products => productPage.Items;', CATALOG)
        self.assertRegex(CATALOG, r'<img src="@ProductImageUrl\(p\)"[^>]*loading="lazy"[^>]*decoding="async"')
        self.assertIn('data-products-pagination', CATALOG)
        self.assertIn('LoadProductsAsync(page + 1)', CATALOG)
        self.assertIn('LoadProductsAsync(page - 1)', CATALOG)
        self.assertNotIn('data-catord-pagination', CATALOG)

    def test_filters_reset_page_but_cart_is_preserved(self):
        for hook in ('@bind:after="OnSearchChanged"', '@onchange="OnStockChanged"',
                     'private Task AllCategories() { category = ""; return LoadProductsAsync(1); }',
                     'private Task PickCategory(string c) { category = c; return LoadProductsAsync(1); }'):
            self.assertIn(hook, CATALOG)
        change_page = CATALOG.split('private async Task OnSearchChanged()', 1)[1].split(
            'private void ClearCart()', 1)[0]
        self.assertNotIn('cart.Clear()', change_page)
        self.assertIn('cart.Clear();', CATALOG.split('private async Task OnWarehouseChanged()', 1)[1].split(
            'private async Task LoadProductsAsync(', 1)[0])


if __name__ == '__main__':
    unittest.main()
