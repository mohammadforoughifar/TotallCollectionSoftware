using Inventory.Client.Pages.Shop;
using Inventory.Shared.Dtos;

var document = new ScrapDocument { Number = "SCR-000123", Date = new DateTime(2026, 12, 7),
    WarehouseName = "انبار & اصلی", ProductName = "بلبرینگ <script>alert(1)</script>",
    Quantity = 2, Unit = "عدد", Reason = "شکستگی <script>", Description = "خرابی <img src=x onerror=alert(1)>" };
var html = ScrapPrint.Build(document);
void Check(bool condition, string name) { if (!condition) throw new Exception(name); Console.WriteLine("PASS: " + name); }
Check(html.Contains("SCR-000123") && html.Contains("سند ضایعات") && html.Contains("انبار &amp; اصلی"), "printed document includes persisted number and warehouse");
Check(html.Contains("بلبرینگ &lt;script&gt;alert(1)&lt;/script&gt;") && !html.Contains("<script>"), "product text is escaped");
Check(html.Contains("&lt;img src=x onerror=alert(1)&gt;") && !html.Contains("<img src=x"), "description is escaped");
Check(html.Contains("شکستگی &lt;script&gt;"), "reason snapshot is printed and escaped");
Check(html.Contains("مقدار") && html.Contains("عدد") && html.Contains("@page") && html.Contains("dir=\"rtl\""), "document is printable and includes quantity and unit");
Check(html.Contains("invoice classic") && html.Contains("invoice-header") && html.Contains("proposal-items"), "scrap shares the shop invoice layout");
var a5 = ScrapPrint.Build(document, new CompanyProfileDto { Name = "شرکت <نمونه>" }, "A5");
Check(a5.Contains("invoice classic a5") && a5.Contains("size:A5") && a5.Contains("شرکت &lt;نمونه&gt;"), "A5 and escaped company profile");
var multi = new ScrapDocument { Number = "SCR-MULTI", Lines = new() {
    new ScrapLineDocument { ProductName = "کالای اول", Quantity = 2, Unit = "عدد", Reason = "شکستگی" },
    new ScrapLineDocument { ProductName = "کالای <دوم>", Quantity = 1, Unit = "عدد", Reason = "خرابی" } } };
var multiHtml = ScrapPrint.Build(multi);
Check(multiHtml.Contains("کالای اول") && multiHtml.Contains("کالای &lt;دوم&gt;") && multiHtml.Contains("شکستگی") && multiHtml.Contains("خرابی"), "all scrap rows and reasons are printed and escaped");
multi.IsReturn = true;
Check(ScrapPrint.Build(multi).Contains("برگشت ضایعات"), "a return prints with its own title");
