using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Inventory.Api.Controllers;
using Inventory.Api.Data;
using Inventory.Api.Services;
using Inventory.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using UserDefaultAvatarTests;

var output = Path.GetFullPath(args.FirstOrDefault() ?? "artifacts");
Directory.CreateDirectory(output);
var checks = new List<string>();
void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException("FAIL: " + label);
    checks.Add(label); Console.WriteLine("PASS: " + label);
}
var temp = Path.Combine(output, "temporary-storage");
if (Directory.Exists(temp)) Directory.Delete(temp, true);
Directory.CreateDirectory(temp);
var store = new FileStore(new TestEnvironment(temp));
var photos = new UserPhotoService(store, NullLogger<UserPhotoService>.Instance);
var common = UserPhotoDefaults.GetBytes();
bool IsDefault((byte[] Data, string ContentType) r) => r.ContentType == UserPhotoDefaults.ContentType && r.Data.SequenceEqual(common);
var xml = XDocument.Parse(UserPhotoDefaults.Svg);
Check(xml.Root?.Name.LocalName == "svg" && xml.Root.Attribute("width")?.Value == "128" && xml.Root.Attribute("height")?.Value == "128", "built-in portrait is a valid 128px SVG, not a blank pixel");
Check(!xml.Descendants().Any(e => e.Name.LocalName is "script" or "image" or "foreignObject") && !xml.Descendants().Attributes().Any(a => a.Name.LocalName is "href" or "onload"), "shared image has no script, foreign content or external resource");
Check(UserPhotoDefaults.DataUrl == "data:image/svg+xml;base64," + Convert.ToBase64String(common), "API bytes and browser fallback are exactly the same portrait");
var clone = UserPhotoDefaults.GetBytes(); clone[0] = 0;
Check(UserPhotoDefaults.GetBytes().SequenceEqual(common), "callers cannot mutate the canonical default bytes");
foreach (var path in new string?[] { null, "", " ", "users/missing.jpg", "../outside.jpg", "/uploads/users/missing.jpg" })
    Check(IsDefault(photos.GetPhoto(path)), "missing/unsafe photo path uses visible default: " + (path ?? "null"));
Directory.CreateDirectory(Path.Combine(store.RootPath, "users"));
File.WriteAllBytes(Path.Combine(store.RootPath, "users", "empty.jpg"), Array.Empty<byte>());
Check(IsDefault(photos.GetPhoto("users/empty.jpg")), "zero-byte personal file uses the common default");
var oldDefault = Encoding.UTF8.GetBytes("an old deployment-specific default file");
File.WriteAllBytes(Path.Combine(store.RootPath, "users", "default.jpg"), oldDefault);
var beforeRead = Directory.GetFiles(temp, "*", SearchOption.AllDirectories).Order().ToArray();
Check(IsDefault(photos.GetPhoto(null)), "legacy uploads/default file is not required or a different global fallback");
Check(Directory.GetFiles(temp, "*", SearchOption.AllDirectories).Order().SequenceEqual(beforeRead) && File.ReadAllBytes(Path.Combine(store.RootPath, "users", "default.jpg")).SequenceEqual(oldDefault), "default reads do not seed, overwrite or create files");

byte[] Portrait(Rgb24 foreground)
{
    using var image = new Image<Rgb24>(420, 240, new Rgb24(235, 239, 248));
    for (var y = 0; y < 240; y++)
    for (var x = 0; x < 420; x++)
        if ((x - 210) * (x - 210) + (y - 83) * (y - 83) < 38 * 38 ||
            (y > 145 && (x - 210) * (x - 210) / 1.8 + (y - 222) * (y - 222) < 77 * 77))
            image[x, y] = foreground;
    using var ms = new MemoryStream(); image.SaveAsPng(ms); return ms.ToArray();
}
var loginPng = Portrait(new Rgb24(54, 119, 134));
var systemPng = Portrait(new Rgb24(165, 100, 69));
var loginPath = await photos.SaveUserPhotoAsync(11, new MemoryStream(loginPng), "login.png");
var systemPath = await photos.SaveUserPhotoAsync(11, new MemoryStream(systemPng), "system.png");
var loginBytes = store.ReadBytes(loginPath)!;
var systemBytes = store.ReadBytes(systemPath)!;
Check(loginPath != systemPath && loginPath.StartsWith("users/11/") && systemPath.StartsWith("users/11/"), "same numeric ID uploads receive separate paths, not a cross-domain overwrite");
using (var saved = Image.Load(loginBytes)) Check(saved.Width == 300 && saved.Height == 300, "personal photo crop/resize remains 300 by 300");
Check(loginBytes[0] == 255 && loginBytes[1] == 216 && photos.GetPhoto(loginPath).ContentType == "image/jpeg", "uploads remain JPEG with existing content type");
Check(photos.GetPhoto(loginPath).Data.SequenceEqual(loginBytes) && !loginBytes.SequenceEqual(common), "saved personal photo bytes are served unchanged instead of the default");
Check(!loginBytes.SequenceEqual(systemBytes), "synthetic login/system portraits are distinguishable for namespace checks");
foreach (var ext in new[] { ".jpg", ".png", ".webp", ".unknown" })
{
    var path = await photos.SaveUserPhotoAsync(70, new MemoryStream(loginPng), "photo" + ext);
    Check(photos.GetPhoto(path).Data.SequenceEqual(store.ReadBytes(path)!), "existing extension/magic-byte upload acceptance preserved: " + ext);
}
async Task Reject(byte[] bytes, string name, string label)
{
    var count = Directory.GetFiles(temp, "*", SearchOption.AllDirectories).Length;
    try { await photos.SaveUserPhotoAsync(90, new MemoryStream(bytes), name); Check(false, label); }
    catch (InvalidOperationException ex) when (!ex.Message.StartsWith("FAIL:"))
    { Check(count == Directory.GetFiles(temp, "*", SearchOption.AllDirectories).Length, label); }
}
await Reject(Array.Empty<byte>(), "empty.jpg", "empty upload rejected without a file write");
await Reject(new byte[5 * 1024 * 1024 + 1], "large.jpg", "5MB upload limit preserved");
await Reject(Encoding.UTF8.GetBytes("not a picture"), "broken.jpg", "corrupt photo upload rejected without replacing a real photo");
await Reject(Encoding.UTF8.GetBytes("<svg/>"), "unsafe.svg", "unsupported SVG upload is not accepted as a user photo");

using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
await db.Database.EnsureCreatedAsync();
var signature = await store.SaveRawAsync("UserSignatures", new byte[] { 1, 2, 3 }, "png", 11);
db.Users.AddRange(new User { Id = 11, Username = "login", PhotoPath = loginPath, SignaturePath = signature },
    new User { Id = 12, Username = "missing" }, new User { Id = 13, Username = "stale", PhotoPath = "users/deleted.jpg" });
db.SystemUsers.AddRange(new SystemUser { Id = 11, FirstName = "system", PhotoPath = systemPath },
    new SystemUser { Id = 12, FirstName = "missing" }, new SystemUser { Id = 13, FirstName = "stale", PhotoPath = "users/deleted.jpg" });
await db.SaveChangesAsync(); db.ChangeTracker.Clear();
var auth = new AuthController(DispatchProxy.Create<IAuthService, NoCallsProxy>(), db, store, photos);
var sys = new SystemUsersController(db, store, photos);
FileContentResult Login(int id) => (FileContentResult)auth.UserPhoto(id);
FileContentResult SystemPhoto(int id) => (FileContentResult)sys.Photo(id);
Check(Login(11).FileContents.SequenceEqual(loginBytes) && SystemPhoto(11).FileContents.SequenceEqual(systemBytes), "real controller actions keep login/system identity namespaces separate");
foreach (var id in new[] { 12, 13, 999 })
{
    var a = Login(id); var b = SystemPhoto(id);
    Check(a.ContentType == UserPhotoDefaults.ContentType && a.FileContents.SequenceEqual(common), $"login controller returns visible SVG for no-photo/stale/missing user {id}");
    Check(b.ContentType == a.ContentType && b.FileContents.SequenceEqual(a.FileContents), $"system controller returns identical common portrait for user {id}");
}
Check(!db.ChangeTracker.Entries().Any(), "photo GET actions keep no entities tracked and perform no writes");
Check(await auth.UserSignature(12) is NotFoundObjectResult, "absent handwritten signature is not replaced with a profile avatar");
Check(typeof(AuthController).GetMethod(nameof(AuthController.UserPhoto))!.IsDefined(typeof(AllowAnonymousAttribute)) && typeof(SystemUsersController).GetMethod(nameof(SystemUsersController.Photo))!.IsDefined(typeof(AllowAnonymousAttribute)), "both photo GET actions retain their anonymous image-tag access metadata");
Check(typeof(AuthController).GetMethod(nameof(AuthController.UploadUserPhoto))!.GetCustomAttribute<AuthorizeAttribute>()?.Roles == "Admin", "login photo upload retains Admin authorization metadata");
// Headers must be initialized before the ContentType setter on FormFile.
var uploaded = new FormFile(new MemoryStream(systemPng), 0, systemPng.Length, "file", "portrait.png") { Headers = new HeaderDictionary(), ContentType = "image/png" };
Check(await auth.UploadUserPhoto(11, uploaded) is OkObjectResult, "real login controller still accepts a normal personal-photo upload");
Check(store.ReadBytes(loginPath) is null && store.ReadBytes(systemPath)!.SequenceEqual(systemBytes), "login replacement deletes only its old photo, not system-user photo with same ID");
var changedLogin = (await db.Users.SingleAsync(u => u.Id == 11)).PhotoPath;
Check(changedLogin != loginPath && store.ReadBytes(signature)!.SequenceEqual(new byte[] { 1, 2, 3 }), "photo replacement leaves handwritten signature unchanged");
var sysUploaded = new FormFile(new MemoryStream(loginPng), 0, loginPng.Length, "file", "portrait.png") { Headers = new HeaderDictionary(), ContentType = "image/png" };
Check(await sys.UploadPhoto(11, sysUploaded) is OkObjectResult, "real system-user controller preserves photo upload behavior");
Check(store.ReadBytes(systemPath) is null && store.ReadBytes(changedLogin) is { Length: > 0 }, "system replacement does not delete the login user's new photo");
Check((await db.Users.SingleAsync(u => u.Id == 12)).PhotoPath is null && (await db.SystemUsers.SingleAsync(u => u.Id == 12)).PhotoPath is null, "missing-photo users still have null PhotoPath, not fake default assignments");

var images = new Dictionary<string, ImageResponse>();
void Add(string url, FileContentResult result) => images[url] = new(200, result.ContentType, Convert.ToBase64String(result.FileContents));
foreach (var id in new[] { 11, 12, 13, 999 }) { Add($"/api/auth/users/photo/{id}", Login(id)); Add($"/api/SystemUsers/photo/{id}", SystemPhoto(id)); }
var onePixel = Convert.FromBase64String("/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAgGBgcGBQgHBwcJCQgKDBQNDAsLDBkSEw8UHRofHh0aHBwgJC4nICIsIxwcKDcpLDAxNDQ0Hyc5PTgyPC4zNDL/wAALCAABAAEBAREA/8QAFAABAAAAAAAAAAAAAAAAAAAACf/EABQQAQAAAAAAAAAAAAAAAAAAAAD/2gAIAQEAAD8AVN//2Q==");
images["/api/auth/users/photo/71"] = new(200, "image/jpeg", Convert.ToBase64String(onePixel));
images["/api/auth/users/photo/72"] = new(200, "image/jpeg", Convert.ToBase64String(Encoding.UTF8.GetBytes("broken image")));
foreach (var status in new[] { 401, 404, 500 }) images[$"/api/auth/users/photo/{status}"] = new(status, "text/plain", Convert.ToBase64String(Encoding.UTF8.GetBytes("fixture")));
File.WriteAllText(Path.Combine(output, "image-responses.json"), JsonSerializer.Serialize(images, new JsonSerializerOptions { WriteIndented = true }));
File.WriteAllText(Path.Combine(output, "default.svg"), UserPhotoDefaults.Svg);
File.WriteAllText(Path.Combine(output, "default-data-url.txt"), UserPhotoDefaults.DataUrl);
await UiChecks.Run(output, loginPng, Check);
File.WriteAllText(Path.Combine(output, "checks.json"), JsonSerializer.Serialize(new { count = checks.Count, checks, limitations = new[] { "SQLite fixture and direct production controller actions, not live SQL Server or production HTTP/auth middleware", "actual Razor rendered by HtmlRenderer with synthetic services; not a full application publish" } }, new JsonSerializerOptions { WriteIndented = true }));
Directory.Delete(temp, true);
Console.WriteLine($"ALL {checks.Count} USER-DEFAULT AVATAR CHECKS PASSED.");
