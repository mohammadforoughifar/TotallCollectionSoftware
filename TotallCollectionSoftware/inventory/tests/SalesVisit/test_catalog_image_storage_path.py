"""Product image uploads and the HTTP image endpoint must share a physical root."""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "src" / "Inventory.Api"
PROGRAM = (ROOT / "Program.cs").read_text(encoding="utf-8")
STORE = (ROOT / "Services/System/FileStore.cs").read_text(encoding="utf-8")
IMAGES = (ROOT / "Services/Warehousing/ProductImageService.cs").read_text(encoding="utf-8")


class CatalogImageStoragePath(unittest.TestCase):
    def test_http_endpoint_reads_from_same_filestore_root_as_upload(self):
        self.assertIn('builder.Services.AddSingleton<FileStore>();', PROGRAM)
        self.assertIn('var fileStore = app.Services.GetRequiredService<FileStore>();', PROGRAM)
        self.assertIn('var uploadsRoot = fileStore.RootPath;', PROGRAM)
        self.assertIn('var productImagesRoot = Path.Combine(uploadsRoot, "products");', PROGRAM)
        self.assertIn('new Microsoft.Extensions.FileProviders.PhysicalFileProvider(productImagesRoot)', PROGRAM)
        self.assertIn('RequestPath = "/uploads/products"', PROGRAM)
        self.assertIn('_root = Path.Combine(_webRoot, "uploads");', STORE)
        self.assertIn('public string RootPath => _root;', STORE)
        self.assertIn('var rel = await _store.SaveAsync(Module, productId, upload, Path.GetFileName(name));', IMAGES)
        self.assertIn('public const string Module = "products";', IMAGES)
        self.assertNotIn('var uploadsRoot = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "uploads");', PROGRAM)

    def test_default_image_comes_from_the_same_webroot(self):
        self.assertIn('var appImagesRoot = Path.Combine(fileStore.WebRootPath, "img");', PROGRAM)


if __name__ == "__main__":
    unittest.main()
