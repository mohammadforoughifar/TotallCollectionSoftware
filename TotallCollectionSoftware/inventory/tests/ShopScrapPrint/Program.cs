using Inventory.Client.Pages.Shop;
using Inventory.Shared.Dtos;

var document = new ScrapDocument { Number = "SCR-000123", Date = new DateTime(2026, 12, 7),
    WarehouseName = "انبار & اصلی", ProductName = "بلبرینگ <script>alert(1)</script>",
    Quantity = 2, Unit = "عدد", Description = "خرابی <img src=x onerror=alert(1)>" };
var html = ScrapPrint.Build(document);
void Check(bool condition, string name) { if (!condition) throw new Exception(name); Console.WriteLine("PASS: " + name); }
Check(html.Contains("SCR-000123") && html.Contains("سند ضایعات") && html.Contains("انبار &amp; اصلی"), "printed document includes persisted number and warehouse");
Check(html.Contains("بلبرینگ &lt;script&gt;alert(1)&lt;/script&gt;") && !html.Contains("<script>"), "product text is escaped");
Check(html.Contains("&lt;img src=x onerror=alert(1)&gt;") && !html.Contains("<img src=x"), "description is escaped");
Check(html.Contains("مقدار") && html.Contains("عدد") && html.Contains("@page") && html.Contains("dir=\"rtl\""), "document is printable and includes quantity and unit");
