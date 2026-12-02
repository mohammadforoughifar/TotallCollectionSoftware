"""Source-level regression checks for visitor catalog image URLs and failure fallback."""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "src"
CATALOG = (ROOT / "Inventory.Client/Pages/SalesVisit/VisitCatalog.razor").read_text(encoding="utf-8")
CSS = (ROOT / "Inventory.Client/wwwroot/css/app.css").read_text(encoding="utf-8")
HTML = (ROOT / "Inventory.Client/wwwroot/index.html").read_text(encoding="utf-8")
UPLOAD = (ROOT / "Inventory.Api/Services/Warehousing/ProductImageService.cs").read_text(encoding="utf-8")


class VisitorCatalogImages(unittest.TestCase):
    def test_uploaded_relative_url_uses_configured_api_origin_not_client_origin(self):
        self.assertIn('@inject ApiOptions ApiCfg', CATALOG)
        self.assertIn('private string ProductImageUrl(VisProductLite product)', CATALOG)
        self.assertIn('var url = product.ImageUrlResolved;', CATALOG)
        for scheme in ('http://', 'https://', 'data:'):
            self.assertIn(f'url.StartsWith("{scheme}"', CATALOG)
        self.assertIn('return $"{ApiCfg.BaseUrl.TrimEnd(\'/\')}/{url.TrimStart(\'/\')}";', CATALOG)
        self.assertIn('var url = $"/uploads/{rel.TrimStart(\'/\')}";', UPLOAD)

    def test_cards_and_basket_hide_failed_images_and_keep_initial_fallback(self):
        card = CATALOG.split('<div class="catord-thumb">', 1)[1].split('@if (p.IsService)', 1)[0]
        basket = CATALOG.split('<div class="catord-line-thumb">', 1)[1].split('</div>', 1)[0]
        for piece, image in ((card, 'p'), (basket, 'l.P')):
            self.assertIn('data-cat="@TintOf(', piece)
            self.assertIn(f'<img src="@ProductImageUrl({image})" alt=""', piece)
            self.assertIn('onerror="this.style.display=\'none\'"', piece)
        self.assertIn('.catord-thumb img { position: absolute; inset: 0;', CSS)
        self.assertIn('.catord-line-thumb img { position: absolute; inset: 0;', CSS)
        self.assertRegex(HTML, r'href="css/app\.css\?v=(?:4[1-9]|[5-9][0-9])"')


if __name__ == "__main__":
    unittest.main()
