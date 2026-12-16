using System.Net;
using System.Text;
using Inventory.Client.Extensions;
using Inventory.Client.Pages.Orders;
using Inventory.Shared.Dtos;

namespace Inventory.Client.Pages.Shop;

/// <summary>چاپ سند ضایعات با سبک مشترک فاکتور فروش، بدون ایجاد گردش جدید.</summary>
public static class ScrapPrint
{
    private static string Escape(string? value) => WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(value) ? "—" : value);

    public static string Build(ScrapDocument document, CompanyProfileDto? profile = null, string? paperSize = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var a5 = string.Equals(paperSize, "A5", StringComparison.OrdinalIgnoreCase);
        var css = ShopSaleInvoicePrint.Style
            .Replace("__PAGE_SIZE__", a5 ? "A5" : "A4")
            .Replace("__PAGE_MARGIN__", a5 ? "6mm" : "10mm");
        var logo = profile?.LogoDataUrl?.StartsWith("data:image/png;base64,", StringComparison.Ordinal) == true
            ? "<img src=\"" + Escape(profile.LogoDataUrl) + "\" alt=\"لوگوی شرکت\">"
            : "<span class=\"letter-logo\" aria-label=\"بدون لوگو\">ض</span>";
        var html = new StringBuilder();
        html.Append("<!doctype html><html lang=\"fa\" dir=\"rtl\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>سند ضایعات</title><style>")
            .Append(css).Append("</style></head><body><article class=\"invoice classic")
            .Append(a5 ? " a5" : "").Append("\" aria-label=\"سند ضایعات\">")
            .Append("<header class=\"invoice-header\"><div class=\"logo-cell\">").Append(logo)
            .Append("</div><div class=\"title-cell\"><span class=\"document-kind\">سند ضایعات</span><h2>")
            .Append(Escape(profile?.Name)).Append("</h2></div><dl class=\"document-meta\"><div><dt>شماره سند</dt><dd><bdi>")
            .Append(Escape(document.Number)).Append("</bdi></dd></div><div><dt>تاریخ</dt><dd>")
            .Append(Escape(document.Date.ToFa())).Append("</dd></div></dl></header>")
            .Append("<section class=\"buyer\"><div class=\"section-tag\">اطلاعات سند</div><div class=\"buyer-details\"><div><span>انبار</span><strong>")
            .Append(Escape(document.WarehouseName)).Append("</strong></div></div></section>")
            .Append("<section class=\"items-section\"><div class=\"table-caption\"><strong>اقلام ضایعات</strong><span>۱ ردیف</span></div>")
            .Append("<table class=\"items proposal-items detailed-items\"><thead><tr><th>ردیف</th><th>کالا</th><th>مقدار</th><th>واحد</th></tr></thead><tbody><tr><td>۱</td><td>")
            .Append(Escape(document.ProductName)).Append("</td><td>").Append(Escape(document.Quantity.Qty()))
            .Append("</td><td>").Append(Escape(document.Unit)).Append("</td></tr></tbody></table></section>")
            .Append("<section class=\"signatures\"><div><strong>امضای ثبت‌کننده</strong><span>نام و امضا</span></div><div><strong>امضای مسئول انبار</strong><span>نام و امضا</span></div></section>")
            .Append("<section class=\"invoice-notes\"><p>شرح: ").Append(Escape(document.Description))
            .Append("</p></section></article></body></html>");
        return html.ToString();
    }
}
