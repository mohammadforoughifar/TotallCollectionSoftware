using Inventory.Api.Data;
using Inventory.Api.Infrastructure;
using Inventory.Api.Services;
using Inventory.Api.Services.Warehousing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Controllers;

/// <summary>رسید اختیاری هزینه؛ فایل فقط از مسیر دارای مجوز در دسترس است.</summary>
[Route("api/expenses/{id:int}/receipt")]
[ModulePermission("Expenses")]
public class ExpenseReceiptsController : ApiControllerBase
{
    private const int MaxBytes = 5 * 1024 * 1024;
    private readonly AppDbContext _db;
    private readonly FileStore _store;
    public ExpenseReceiptsController(AppDbContext db, FileStore store) { _db = db; _store = store; }

    // شناسه سند سراسری است و ابتدا وجود آن در شرکت فعال بررسی می‌شود.
    private string PathFor(int id) => Path.Combine(_store.RootPath, "expense-receipts", $"{id}.bin");
    private Task<bool> Exists(int id) => _db.Expenses.AsNoTracking().AnyAsync(e => e.Id == id);
    private static string? Mime(byte[] data) => ProductImageService.SniffImageFormat(data) switch
    {
        "jpg" => "image/jpeg", "png" => "image/png", "webp" => "image/webp", _ => null
    };

    [HttpGet]
    public async Task<IActionResult> Get(int id)
    {
        if (!await Exists(id)) return NotFound();
        var path = PathFor(id);
        if (!System.IO.File.Exists(path)) return NoContent();
        var bytes = await System.IO.File.ReadAllBytesAsync(path);
        var mime = Mime(bytes);
        if (mime is null) return NotFound();
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(bytes, mime);
    }

    [HttpPost]
    [RequestSizeLimit(MaxBytes + 65536)]
    public async Task<IActionResult> Upload(int id, [FromForm] IFormFile? file)
    {
        if (!await Exists(id)) return NotFound();
        if (file is null || file.Length <= 0 || file.Length > MaxBytes)
            return BadRequest(new { message = "تصویر رسید باید حداکثر ۵ مگابایت باشد." });
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        var bytes = buffer.ToArray();
        if (Mime(bytes) is null) return BadRequest(new { message = "فقط تصویر JPG، PNG یا WEBP مجاز است." });
        var path = PathFor(id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await System.IO.File.WriteAllBytesAsync(temp, bytes);
            System.IO.File.Move(temp, path, overwrite: true);
        }
        finally { if (System.IO.File.Exists(temp)) System.IO.File.Delete(temp); }
        return Ok(new { ok = true });
    }

    [HttpDelete]
    public async Task<IActionResult> Delete(int id)
    {
        if (!await Exists(id)) return NotFound();
        System.IO.File.Delete(PathFor(id));
        return Ok(new { ok = true });
    }
}
