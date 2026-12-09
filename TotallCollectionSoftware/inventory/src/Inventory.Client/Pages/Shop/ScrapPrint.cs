using System.Net;
using System.Text;
using Inventory.Client.Extensions;
using Inventory.Shared.Dtos;

namespace Inventory.Client.Pages.Shop;

/// <summary>چاپ سند ثبت‌شدهٔ ضایعات، بدون تغییر موجودی یا ثبت سند تازه.</summary>
public static class ScrapPrint
{
    private static string Escape(string? value) => WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(value) ? "—" : value);

    public static string Build(ScrapDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var html = new StringBuilder();
        html.Append("""
<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>سند ضایعات</title><style>
@page { size: A4; margin: 14mm; }
* { box-sizing: border-box; }
body { font-family: Tahoma, Arial, sans-serif; color: #172033; margin: 0; font-size: 13px; }
.document { max-width: 190mm; margin: 0 auto; border: 1px solid #cbd5e1; padding: 9mm; }
header { display: flex; justify-content: space-between; align-items: start; border-bottom: 2px solid #334155; padding-bottom: 5mm; gap: 12px; }
h1 { margin: 0 0 5px; font-size: 21px; } header p { margin: 0; color: #64748b; }
.meta { margin: 0; display: grid; gap: 6px; } .meta div { display: flex; gap: 8px; } dt { color: #64748b; } dd { margin: 0; font-weight: bold; }
.warehouse { margin: 6mm 0; } table { width: 100%; border-collapse: collapse; } th, td { border: 1px solid #cbd5e1; padding: 10px; text-align: right; } th { background: #f1f5f9; }
.notes { margin-top: 7mm; min-height: 20mm; overflow-wrap: anywhere; white-space: pre-wrap; } .signatures { display: flex; justify-content: space-around; margin-top: 20mm; color: #475569; }
@media screen { body { padding: 20px; background: #f1f5f9; } .document { background: white; } }
</style></head><body><article class="document" aria-label="سند ضایعات"><header><div><h1>سند ضایعات</h1><p>خروج کالای غیرقابل استفاده از انبار</p></div><dl class="meta"><div><dt>شماره سند:</dt><dd>
""");
        html.Append(Escape(document.Number)).Append("</dd></div><div><dt>تاریخ:</dt><dd>")
            .Append(Escape(document.Date.ToFa())).Append("</dd></div></dl></header><div class=\"warehouse\">انبار: <strong>")
            .Append(Escape(document.WarehouseName)).Append("</strong></div><table><thead><tr><th>ردیف</th><th>کالا</th><th>مقدار</th><th>واحد</th></tr></thead><tbody><tr><td>۱</td><td>")
            .Append(Escape(document.ProductName)).Append("</td><td>").Append(Escape(document.Quantity.Qty()))
            .Append("</td><td>").Append(Escape(document.Unit)).Append("</td></tr></tbody></table><div class=\"notes\"><strong>شرح: </strong>")
            .Append(Escape(document.Description)).Append("</div><div class=\"signatures\"><span>امضای ثبت‌کننده</span><span>امضای مسئول انبار</span></div></article></body></html>");
        return html.ToString();
    }
}
