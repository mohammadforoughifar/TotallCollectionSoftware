using System.Net;
using System.Text;
using Inventory.Client.Extensions;
using Inventory.Shared;
using Inventory.Shared.Dtos;

namespace Inventory.Client.Pages;

/// <summary>
/// ساخت «فیش تحویل فاکتور» با رول حرارتی ۵۸/۸۰ میلی‌متری؛
/// شامل اقلام تحویل‌شده، جمع و تسویه، اقرارنامهٔ تحویل و امضای الکترونیکی مشتری.
/// همان الگوی فیش تحویل دستگاه در بخش تعمیرات، اما برای فاکتور فروش.
/// </summary>
public static class OrderDeliveryReceiptPrint
{
    public static string Build(Order order, CompanyProfileDto? profile, string? paperSize = null)
    {
        var thermalWidth = ThermalWidth(paperSize);
        var company = !string.IsNullOrWhiteSpace(profile?.Name)
            ? profile!.Name.Trim()
            : "فروغ آریا";

        var deliveredAt = order.DeliveredAt ?? DateTime.Now;
        var receiver = !string.IsNullOrWhiteSpace(order.DeliveryReceiverName)
            ? order.DeliveryReceiverName
            : (!string.IsNullOrWhiteSpace(order.PartyName) ? order.PartyName : "مشتری");

        var sb = new StringBuilder();
        sb.Append("<!doctype html><html lang=\"fa\" dir=\"rtl\"><head><meta charset=\"utf-8\">");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.Append("<title>").Append("فیش تحویل فاکتور ").Append(Esc(order.Number)).Append("</title>");
        var css = ThermalCss(thermalWidth);
        sb.Append("<style>").Append(css).Append("</style></head><body><main class=\"sheet thermal thermal-")
            .Append(thermalWidth).Append(" receipt-compact\">");

        // ---------- سربرگ ----------
        sb.Append("<header class=\"header\"><div class=\"brand\">").Append(CompanyMark(profile))
            .Append("<div class=\"brand-copy\"><div class=\"company\">").Append(Esc(company)).Append("</div>");
        if (!string.IsNullOrWhiteSpace(profile?.Phone) || !string.IsNullOrWhiteSpace(profile?.Address))
        {
            sb.Append("<div class=\"company-contact\">");
            if (!string.IsNullOrWhiteSpace(profile?.Phone))
                sb.Append("<span dir=\"ltr\">").Append(Esc(profile?.Phone)).Append("</span>");
            if (!string.IsNullOrWhiteSpace(profile?.Address))
                sb.Append("<span>").Append(Esc(profile?.Address)).Append("</span>");
            sb.Append("</div>");
        }
        sb.Append("</div></div>")
            .Append("<div class=\"invoice-stamp document-heading\"><span>فیش تحویل فاکتور</span><strong>")
            .Append(Esc(order.Number)).Append("</strong></div></header>");

        // ---------- اطلاعات فاکتور و تحویل ----------
        sb.Append("<section class=\"meta\" aria-label=\"اطلاعات فاکتور و تحویل\">");
        Meta(sb, "تاریخ فاکتور", order.Date.ToFaDateTime().FaDigits());
        Meta(sb, "تاریخ تحویل", deliveredAt.ToFaDateTime().FaDigits());
        Meta(sb, "وضعیت", order.Delivered ? "تحویل شده" : "تحویل داده نشده");
        Meta(sb, "طرف حساب", order.PartyName ?? "—");
        Meta(sb, "تحویل‌گیرنده", receiver);
        if (!string.IsNullOrWhiteSpace(order.PartyPhone))
            Meta(sb, "شماره تماس", order.PartyPhone, true);
        if (!string.IsNullOrWhiteSpace(order.DeliveryNote))
            Meta(sb, "توضیح تحویل", order.DeliveryNote);
        sb.Append("</section>");

        // ---------- بخش ۱: اقلام تحویل‌شده ----------
        SectionHead(sb, 1, "اقلام تحویل‌شده", order.Lines.Count.Num() + " قلم");
        sb.Append("<table><thead><tr><th class=\"num-col\">ردیف</th><th>شرح کالا / خدمت</th>"
            + "<th class=\"qty-col\">تعداد</th><th class=\"money-col\">مبلغ (ریال)</th></tr></thead><tbody>");
        var lines = order.Lines.OrderBy(l => l.Id).ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var description = !string.IsNullOrWhiteSpace(line.ProductName) ? line.ProductName : "قلم";
            sb.Append("<tr><td class=\"num-cell\">").Append((i + 1).Num()).Append("</td><td><strong>")
                .Append(Esc(description)).Append("</strong>");
            if (!string.IsNullOrWhiteSpace(line.ProductCode))
                sb.Append("<small class=\"subline\" dir=\"ltr\">").Append(Esc(line.ProductCode)).Append("</small>");
            sb.Append("</td><td class=\"qty-cell\">").Append(line.Quantity.Qty())
                .Append("</td><td class=\"money-cell total-cell\">")
                .Append(line.Total.Money()).Append("</td></tr>");
        }
        if (lines.Count == 0)
            sb.Append("<tr><td colspan=\"4\" class=\"empty\">قلمی در این فاکتور ثبت نشده است.</td></tr>");
        sb.Append("</tbody></table></section>");

        // ---------- جمع و تسویه ----------
        var settlement = SettlementLabel(order);
        sb.Append("<section class=\"grand-total\"><div><span>مبلغ کل فاکتور</span><small>روش تسویه: ")
            .Append(settlement).Append("</small></div><strong>")
            .Append(order.TotalAmount.Money()).Append(" <small>ریال</small></strong></section>");

        // ---------- اقرارنامه تحویل (همیشه چاپ می‌شود) ----------
        sb.Append("<div class=\"terms declaration\"><b>اقرارنامه و تاییدیه تحویل کالا:</b>")
            .Append("<div>تحویل‌گیرنده تأیید می‌کند کالاهای فوق را با مشخصات و تعداد اعلام‌شده")
            .Append(" <b>سالم، کامل و مطابق فاکتور</b> تحویل گرفته است.</div></div>");

        // ---------- امضای مشتری ----------
        sb.Append("<section class=\"signature-proofs\">");
        AppendSignatureProof(sb, "امضای تحویل‌گیرنده", order.DeliverySignature,
            $"این فاکتور توسط {receiver} تحویل گرفته شد.");
        sb.Append("</section>");

        // ---------- مهر و امضای فروشگاه در انتهای فیش ----------
        sb.Append("<section class=\"signatures\">")
            .Append("<div class=\"signature-box shop-signature\"><span>مهر و امضای فروشگاه</span>")
            .Append("<div class=\"shop-signature-space\" aria-label=\"جای مهر و امضای فروشگاه\"></div></div></section>");
        sb.Append("<footer>با تشکر از اعتماد شما</footer>");
        sb.Append("</main></body></html>");
        return sb.ToString();
    }

    private static string SettlementLabel(Order order)
    {
        if (order.IsCancelled) return "سند ابطال‌شده";
        if (order.SettledAmount > 0 && order.SettledAmount >= order.TotalAmount) return "تسویه‌شده";
        return order.PaymentMethod switch
        {
            PaymentMethod.Cash => "نقدی",
            PaymentMethod.Credit => "نسیه",
            PaymentMethod.Cheque => "چک",
            PaymentMethod.Installment => "اقساطی",
            _ => "طبق فاکتور"
        };
    }

    private static int ThermalWidth(string? paperSize)
    {
        var value = (paperSize ?? "").Trim().ToLowerInvariant();
        if (value is "58" or "58mm") return 58;
        if (value is "80" or "80mm") return 80;
        // مستقیم در فراخوانی‌ها و تنظیمات قدیمی نباید بی‌صدا A4 تولید شود.
        return 58;
    }

    private static string ThermalCss(int thermalWidth) => Css
        .Replace("__RECEIPT_PAPER__", $"{thermalWidth}mm 280mm")
        .Replace("__WIDTH__", thermalWidth.ToString());

    private static bool IsSignatureImage(string? value)
        => value?.StartsWith("data:image/png;base64,", StringComparison.OrdinalIgnoreCase) == true
           || value?.StartsWith("data:image/jpeg;base64,", StringComparison.OrdinalIgnoreCase) == true;

    private static void AppendSignatureProof(StringBuilder sb, string title, OrderDeliverySignatureDto? signature, string declaration)
    {
        sb.Append("<div class=\"signature-proof\"><div class=\"signature-proof-title\">").Append(Esc(title)).Append("</div>");
        sb.Append("<div class=\"signature-proof-declaration\">").Append(Esc(declaration)).Append("</div>");
        if (!string.IsNullOrWhiteSpace(signature?.DeviceSummary))
            sb.Append("<div class=\"signature-proof-summary\">").Append(Esc(signature.DeviceSummary)).Append("</div>");

        if (signature is not null && IsSignatureImage(signature.DataUrl))
        {
            sb.Append("<img class=\"signature-proof-image\" src=\"").Append(Esc(signature.DataUrl))
                .Append("\" alt=\"").Append(Esc(title)).Append("\">");
            sb.Append("<div class=\"signature-proof-meta\">").Append(Esc(signature.SignerName ?? "مشتری"));
            if (signature.SignedAt.HasValue)
                sb.Append(" · ").Append(Esc(signature.SignedAt.Value.ToFaDateTime().FaDigits()));
            sb.Append("</div>");
        }
        else
        {
            sb.Append("<div class=\"signature-proof-empty\"><span>امضا ثبت نشده است</span></div>");
        }
        sb.Append("</div>");
    }

    private static void Meta(StringBuilder sb, string label, string value, bool ltr = false)
        => sb.Append("<div class=\"meta-item\"><span>").Append(Esc(label)).Append("</span><strong")
            .Append(ltr ? " dir=\"ltr\"" : "").Append(">").Append(Esc(value)).Append("</strong></div>");

    private static void SectionHead(StringBuilder sb, int step, string title, string sub)
        => sb.Append("<section class=\"section\"><div class=\"section-head\"><span class=\"step\">").Append(step.Num())
            .Append("</span><div><h2>").Append(title).Append("</h2><small>").Append(sub).Append("</small></div></div>");

    private static string Esc(string? value)
        => string.IsNullOrWhiteSpace(value) ? "" : WebUtility.HtmlEncode(value);

    /// <summary>لوگوی شرکت؛ در نبود تصویر، حرف اول نام شرکت در کادر برند نمایش داده می‌شود.</summary>
    private static string CompanyMark(CompanyProfileDto? profile)
    {
        var logo = profile?.LogoDataUrl;
        var isPng = logo?.StartsWith("data:image/png;base64,", StringComparison.Ordinal) == true;
        var isJpeg = logo?.StartsWith("data:image/jpeg;base64,", StringComparison.Ordinal) == true;
        return isPng || isJpeg
            ? "<img class=\"mark company-logo\" src=\"" + Esc(logo) + "\" alt=\"لوگوی شرکت\">"
            : "<div class=\"mark\">ف</div>";
    }

    private const string Css = """
:root{color-scheme:light}
*{box-sizing:border-box}
@page{size:__RECEIPT_PAPER__;margin:0}
html,body{margin:0;padding:0;background:#fff;color:#111;font-family:Tahoma,'Segoe UI',sans-serif}
body{padding:0}
.sheet.thermal{width:__WIDTH__mm;min-height:280mm;margin:0 auto;padding:3mm 2.5mm;background:#fff}
.header{display:flex;align-items:flex-start;justify-content:space-between;gap:2mm;border-bottom:1.5px solid #111;padding-bottom:1.5mm;margin-bottom:1.5mm}
.brand{display:flex;align-items:center;gap:1.5mm;min-width:0}
.brand-logo img,.company-logo{max-width:16mm;max-height:12mm;object-fit:contain}
.mark{display:inline-flex;align-items:center;justify-content:center;width:9mm;height:9mm;border-radius:50%;background:#111;color:#fff;font-weight:800;font-size:12px}
.brand-copy{min-width:0}
.company{font-weight:800;font-size:11px;line-height:1.4}
.company-contact{font-size:8px;color:#333;line-height:1.6}
.invoice-stamp{flex:0 0 auto;text-align:center;border:1.5px solid #111;padding:1mm 2mm;border-radius:2mm}
.invoice-stamp span{display:block;font-size:8px}
.invoice-stamp strong{display:block;font-size:10px}
.meta{display:grid;grid-template-columns:1fr;gap:.8mm;font-size:9px;margin:1.5mm 0}
.meta-item{display:flex;justify-content:space-between;gap:2mm;border-bottom:1px dotted #bbb;padding-bottom:.6mm}
.meta-item span{color:#444}
.meta-item strong{font-weight:700;text-align:left}
.section{margin-top:1.5mm}
.section-head{display:flex;align-items:center;gap:1.5mm;margin-bottom:1mm}
.section-head .step{display:inline-flex;align-items:center;justify-content:center;width:5mm;height:5mm;border-radius:50%;background:#111;color:#fff;font-size:8px;font-weight:700}
.section-head h2{font-size:10px;margin:0}
.section-head small{display:block;font-size:8px;color:#555;font-weight:400}
table{width:100%;border-collapse:collapse;font-size:9px}
th,td{border-bottom:1px solid #ddd;padding:1mm .5mm;text-align:right;vertical-align:top}
th{background:#f2f2f2;font-size:8px}
.num-col{width:8mm;text-align:center}
.qty-col,.money-col{width:16mm;text-align:center;white-space:nowrap}
.num-cell{text-align:center;color:#555}
.qty-cell{text-align:center}
.money-cell{text-align:left;white-space:nowrap;font-variant-numeric:tabular-nums}
.total-cell{font-weight:700}
.subline{display:block;font-size:7.5px;color:#555}
.empty{text-align:center;color:#555;padding:2mm}
.grand-total{display:flex;justify-content:space-between;align-items:center;gap:2mm;border:1.5px solid #111;border-radius:2mm;padding:1.5mm 2mm;margin-top:1.5mm}
.grand-total span{font-size:9px;font-weight:700}
.grand-total small{display:block;font-size:8px;color:#444;font-weight:400}
.grand-total strong{font-size:12px;white-space:nowrap}
.grand-total strong small{display:inline;font-size:9px;font-weight:400}
.terms{margin-top:1.5mm;border:1px dashed #555;border-radius:2mm;padding:1.5mm 2mm;font-size:8.5px;line-height:1.9}
.terms b{display:block;margin-bottom:.5mm}
.declaration{border-style:solid}
.signature-proofs{margin-top:1.5mm}
.signature-proof{border:1px solid #111;border-radius:2mm;padding:1.5mm 2mm;margin-top:1mm}
.signature-proof-title{font-size:9px;font-weight:800}
.signature-proof-declaration{font-size:8px;color:#333;margin-top:.5mm}
.signature-proof-summary{font-size:7.5px;color:#555;margin-top:.5mm}
.signature-proof-image{display:block;max-width:100%;max-height:26mm;object-fit:contain;margin:1mm auto 0}
.signature-proof-meta{font-size:8px;color:#333;text-align:center;margin-top:.5mm}
.signature-proof-empty{display:flex;align-items:center;justify-content:center;min-height:14mm;border:1px dashed #999;border-radius:1.5mm;color:#777;font-size:8px;margin-top:1mm}
.signatures{display:flex;gap:2mm;margin-top:1.5mm}
.signature-box{flex:1;border:1px solid #111;border-radius:2mm;padding:1.5mm 2mm;font-size:8.5px;min-height:16mm}
.signature-box span{display:block;font-weight:700}
.shop-signature-space{min-height:9mm}
footer{margin-top:1.5mm;text-align:center;font-size:8.5px;color:#333;border-top:1px solid #111;padding-top:1mm}
@media print{html,body{background:#fff}.sheet.thermal{margin:0}}
""";
}
