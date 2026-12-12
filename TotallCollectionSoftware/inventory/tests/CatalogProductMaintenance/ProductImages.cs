using Inventory.Api.Controllers;
using Inventory.Api.Data;
using Inventory.Api.Services;
using Inventory.Api.Services.Core;
using Inventory.Api.Services.Warehousing;
using Inventory.Shared.Warehousing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using ProductDto = Inventory.Shared.Dtos.Product;

// dotnet run --project tests/CatalogProductMaintenance/ProductImages.csproj
static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    Console.WriteLine("PASS: " + message);
}

var temp = Directory.CreateTempSubdirectory("catalog-images-");
try
{
    await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
        .UseSqlite("Data Source=:memory:").Options);
    await db.Database.OpenConnectionAsync();
    await db.Database.EnsureCreatedAsync();
    var warehouse = new Warehouse { Name = "Main" };
    db.Warehouses.Add(warehouse);
    await db.SaveChangesAsync();

    var store = new FileStore(new TestEnvironment(temp.FullName));
    var images = new ProductImageService(store, db, NullLogger<ProductImageService>.Instance);
    var service = new InventoryService(db, NullLogger<InventoryService>.Instance);
    var controller = new ProductsController(service, store);

    async Task<string> Upload(int id)
    {
        using var png = new MemoryStream(Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        var (error, result) = await images.SaveAsync(new FormFile(png, 0, png.Length, "file", "عکس کالا.png"), id);
        return result?.Url ?? throw new Exception(error);
    }

    bool Exists(string url) => File.Exists(Path.Combine(store.WebRootPath, url.TrimStart('/')));
    async Task<ProductDto> Save(ProductDto dto)
    {
        var response = await controller.Save(dto, new EffectivePermissions(db), images);
        return (response.Result as OkObjectResult)?.Value as ProductDto ?? throw new Exception("Save rejected");
    }

    var first = await Upload(0);
    var product = await Save(new ProductDto { Name = "Sample", Code = "P1", Category = "A",
        WarehouseId = warehouse.Id, ImageUrl = first });
    Check(first.StartsWith("/uploads/products/0/") && Exists(first), "Upload before product creation uses the API web root");

    product.ImageUrl = null;
    product = await Save(product);
    Check(product.ImageUrl == first && Exists(first), "Omitting the image in a legacy edit keeps it");

    product.ImageUrl = null;
    product.ClearImage = true;
    product.InitialQuantity = -1; // rejected after SaveChanges, before the transaction commits
    try { await Save(product); throw new Exception("Expected initial quantity validation to fail"); }
    catch (InvalidOperationException ex) when (ex.Message.Contains("موجودی اول دوره")) { }
    Check((await db.Products.AsNoTracking().SingleAsync(p => p.Id == product.Id)).ImageUrl == first && Exists(first),
        "Failed edit preserves both the reference and file");

    product.InitialQuantity = null;
    product = await Save(product);
    db.ChangeTracker.Clear();
    var reloaded = await service.GetProductAsync(product.Id);
    Check(reloaded is { ImageUrl: null, HasImage: false, ClearImage: false } &&
          reloaded.ImageUrlResolved == ProductImageDefaults.Url && !Exists(first),
        "Explicit removal survives reload, restores the placeholder and removes the file under 0");

    var previous = await Upload(product.Id);
    product.ImageUrl = previous;
    product = await Save(product);
    var replacement = await Upload(product.Id);
    product.ImageUrl = replacement;
    product = await Save(product);
    Check(product.ImageUrl == replacement && !Exists(previous) && Exists(replacement), "Replacement removes only the old file");

    db.Products.Add(new Product { Name = "Other", Code = "P2", ImageUrl = replacement.TrimStart('/') });
    await db.SaveChangesAsync();
    await controller.DeleteImage(product.Id, db, images);
    Check((await db.Products.AsNoTracking().SingleAsync(p => p.Id == product.Id)).ImageUrl == null && Exists(replacement),
        "Direct deletion clears the reference but keeps a file used by another product");

    var local = await Upload(product.Id);
    await images.DeleteIfOwnedAsync(product.Id, "https://example.invalid" + local);
    await images.DeleteIfOwnedAsync(product.Id + 1, local);
    await images.DeleteIfOwnedAsync(product.Id, $"/uploads/products/0/../{product.Id}/{Path.GetFileName(local)}");
    Check(Exists(local), "External URLs, unrelated products and traversal cannot delete a local upload");

    product.ImageUrl = local.TrimStart('/');
    await Save(product);
    await controller.Delete(product.Id, db, images);
    Check(!Exists(local) && Exists(replacement), "Deleting a product cleans up its own relative URL only");
}
finally
{
    temp.Delete(recursive: true);
}

sealed class TestEnvironment(string root) : IWebHostEnvironment
{
    public string ContentRootPath { get; set; } = root;
    public string WebRootPath { get; set; } = Path.Combine(root, "custom-webroot");
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    public string ApplicationName { get; set; } = "Inventory.Api";
    public string EnvironmentName { get; set; } = "Testing";
}
