using System.Net;
using System.Text;
using Inventory.Client.Extensions;
using Inventory.Shared;
using Inventory.Shared.Dtos;

namespace Inventory.Client.Pages;

/// <summary>
/// ساخت «فیش تحویل و خدمات دستگاه» با رول حرارتی ۵۸/۸۰ میلی‌متری؛
/// شامل مشخصات دستگاه، متعلقات، خدمات فنی، اقرارنامهٔ تحویل و امضاها.
/// بخش گارانتی فقط زمانی چاپ می‌شود که در تنظیمات چاپ فروشگاه فعال شده باشد.
/// </summary>
public static class RepairDeliveryReceiptPrint
{
    public static string Build(RepairOrderDto repair, string? companyName, CompanyProfileDto? profile = null, bool showWarranty = false, string? paperSize = null)
    {
        var thermalWidth = ThermalWidth(paperSize);
        var company = !string.IsNullOrWhiteSpace(profile?.Name)
            ? profile!.Name.Trim()
            : (!string.IsNullOrWhiteSpace(companyName) ? companyName.Trim() : "فروغ آریا");

        var devices = DevicesFor(repair);
        var phone = !string.IsNullOrWhiteSpace(repair.PartyMobile) ? repair.PartyMobile : repair.PartyPhone;
        var deliveryDate = repair.DeliveredAt ?? DateTime.Now;

        var sb = new StringBuilder();
        sb.Append("<!doctype html><html lang=\"fa\" dir=\"rtl\"><head><meta charset=\"utf-8\">");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.Append("<title>").Append("فیش تحویل دستگاه ").Append(Esc(repair.Number)).Append("</title>");
        // A4/A5 belongs to invoices. This receipt has its own thermal-only stylesheet.
        var css = ThermalCss(thermalWidth);
        sb.Append("<style>").Append(css);
        sb.Append("</style></head><body><main class=\"sheet thermal thermal-").Append(thermalWidth).Append(" receipt-compact\">");

        // ---------- سربرگ ----------
        sb.Append("<header class=\"header\"><div class=\"brand\">").Append(CompanyMark(profile)).Append("<div class=\"brand-copy\"><div class=\"company\">")
            .Append(Esc(company)).Append("</div>");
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
            .Append("<div class=\"invoice-stamp document-heading\"><span>فیش تحویل دستگاه</span><strong>").Append(Esc(repair.Number)).Append("</strong></div></header>");

        // ---------- مشخصات پذیرش و ترخیص ----------
        sb.Append("<section class=\"meta\" aria-label=\"اطلاعات پذیرش و تحویل\">");
        Meta(sb, "تاریخ و ساعت پذیرش", repair.ReceivedAt.ToFaDateTime().FaDigits());
        Meta(sb, "تاریخ تحویل دستگاه", deliveryDate.ToFaDateTime().FaDigits());
        Meta(sb, "وضعیت", repair.DeliveredAt.HasValue ? "تحویل شده" : "آماده تحویل");
        sb.Append("</section>");

        // ---------- مشتری ----------
        sb.Append("<section class=\"party\"><div class=\"party-icon\">م</div><div class=\"party-info\"><div class=\"eyebrow\">تحویل‌گیرنده / صاحب دستگاه</div><strong>")
            .Append(Esc(repair.PartyName ?? "مشتری")).Append("</strong>");
        if (!string.IsNullOrWhiteSpace(phone))
            sb.Append("<span class=\"phone\" dir=\"ltr\">").Append(Esc(phone)).Append("</span>");
        sb.Append("</div></section>");

        // ---------- بخش ۱: دستگاه‌ها و متعلقات ----------
        SectionHead(sb, 1, "دستگاه‌های تحویل‌شده", devices.Count.Num() + " دستگاه");
        sb.Append("<div class=\"devices\">");
        for (var i = 0; i < devices.Count; i++)
        {
            var d = devices[i];
            sb.Append("<article class=\"device\"><div class=\"device-title\"><span class=\"device-no\">")
                .Append((i + 1).Num()).Append("</span><strong>").Append(Esc(DeviceLabel(d))).Append("</strong></div>");
            if (d.QuotedPrice > 0)
                sb.Append("<div class=\"device-detail\"><span>برآورد اولیه</span><b>").Append(d.QuotedPrice.Money()).Append(" ریال</b></div>");
            if (!string.IsNullOrWhiteSpace(d.SerialNumber))
                sb.Append("<div class=\"device-detail\"><span>سریال</span><b dir=\"ltr\">").Append(Esc(d.SerialNumber)).Append("</b></div>");
            if (!string.IsNullOrWhiteSpace(d.ProblemDescription))
                sb.Append("<div class=\"device-detail\"><span>ایراد اعلامی</span><b>").Append(Esc(d.ProblemDescription)).Append("</b></div>");
            if (!string.IsNullOrWhiteSpace(d.Accessories))
                sb.Append("<div class=\"device-detail\"><span>لوازم همراه</span><b>").Append(Esc(d.Accessories)).Append("</b></div>");
            sb.Append("</article>");
        }
        sb.Append("</div></section>");

        // ---------- بخش ۲: خدمات و قطعات ----------
        SectionHead(sb, 2, "شرح خدمات و قطعات", "اقدامات فنی انجام‌شده");
        sb.Append("<table><thead><tr><th class=\"num-col\">ردیف</th><th>شرح</th><th class=\"qty-col\">تعداد</th><th class=\"money-col\">فی (ریال)</th><th class=\"money-col\">مبلغ (ریال)</th></tr></thead><tbody>");
        var hasWarrantyRows = repair.Items.Any(i => i.WarrantyDecision != WarrantyDecision.Unspecified);
        var items = repair.Items.OrderBy(i => i.Id).ToList();
        for (var i = 0; i < items.Count; i++)
        {
            var it = items[i];
            var desc = !string.IsNullOrWhiteSpace(it.Description) ? it.Description : (it.ProductName ?? "خدمت تعمیراتی");
            var total = hasWarrantyRows ? ShopInvoiceAmounts.Gross(it.Quantity, it.CustomerUnitPrice) : it.Quantity * it.Price;
            sb.Append("<tr><td class=\"num-cell\">").Append((i + 1).Num()).Append("</td><td><strong>")
                .Append(Esc(desc)).Append("</strong>");
            if (!string.IsNullOrWhiteSpace(it.ProductName) && !string.Equals(desc, it.ProductName, StringComparison.Ordinal))
                sb.Append("<small class=\"subline\">").Append(Esc(it.ProductName)).Append("</small>");
            sb.Append("</td><td class=\"qty-cell\">").Append(it.Quantity.Qty())
                .Append("</td><td class=\"money-cell\">").Append(it.CustomerUnitPrice.Money())
                .Append("</td><td class=\"money-cell total-cell\">").Append(total.Money()).Append("</td></tr>");
        }
        if (items.Count == 0)
            sb.Append("<tr><td colspan=\"5\" class=\"empty\">سرویس و بازبینی فنی دستگاه طبق درخواست انجام گرفت.</td></tr>");
        sb.Append("</tbody></table></section>");

        if (!string.IsNullOrWhiteSpace(repair.Note))
            sb.Append("<div class=\"delivered\">یادداشت ترخیص: <strong>").Append(Esc(repair.Note)).Append("</strong></div>");

        // ---------- جمع و تسویه ----------
        var grandTotal = hasWarrantyRows ? repair.TotalPrice : (repair.TotalPrice > 0 ? repair.TotalPrice : repair.QuotedPrice);
        var settlement = repair.InvoiceTransactionId is > 0 ? "طبق فاکتور فروش؛ مانده در حساب مشتری"
            : (hasWarrantyRows ? "گارانتی / بدون فاکتور" : "تسویه نقدی کارگاهی");
        sb.Append("<section class=\"grand-total\"><div><span>مبلغ کل خدمات و قطعات</span><small>روش تسویه: ")
            .Append(settlement).Append("</small></div><strong>")
            .Append(grandTotal.Money()).Append(" <small>ریال</small></strong></section>");

        // ---------- گارانتی: فقط بر اساس تنظیم چاپ شرکت ----------
        if (showWarranty)
        {
            sb.Append("<div class=\"terms warranty-terms\"><b>شرایط گارانتی و ضوابط ترخیص:</b>")
                .Append("<div>۱. قطعات و خدمات تعویضی: ۱۰ روز مهلت تست و ضمانت کارگاهی.</div>")
                .Append("<div>۲. ضربه، نوسان برق، آب‌خوردگی، دستکاری و ایراد نرم‌افزاری جدید شامل گارانتی نیست؛ اصل فیش را نگه دارید.</div></div>");
        }

        // ---------- اقرارنامه تحویل (همیشه چاپ می‌شود) ----------
        sb.Append("<div class=\"terms declaration\"><b>اقرارنامه و تاییدیه تحویل دستگاه:</b>")
            .Append("<div>مشتری تأیید می‌کند دستگاه و لوازم همراه را <b>روشن، تست‌شده، سالم و بدون آسیب ظاهری</b> تحویل گرفته است.</div></div>");

        // ---------- هر دو امضای مشتری: دریافت و تحویل ----------
        var signatureNoun = devices.Count > 1 ? "دستگاه‌ها" : "دستگاه";
        sb.Append("<section class=\"signature-proofs\">");
        AppendSignatureProof(sb, "دریافت دستگاه", repair.ReceivedSignature,
            $"این {signatureNoun} با مشخصات زیر را از شما دریافت کردیم.");
        AppendSignatureProof(sb, "تحویل بعد از تعمیر", repair.DeliverySignature,
            $"این {signatureNoun} با مشخصات زیر را تحویل گرفتیم.");
        sb.Append("</section>");

        // ---------- مهر و امضای فنی و فروشگاه در انتهای فیش ----------
        sb.Append("<section class=\"signatures\">")
            .Append("<div class=\"signature-box\"><span>مهر و امضای فنی</span></div>")
            .Append("<div class=\"signature-box shop-signature\"><span>مهر و امضای فروشگاه</span>")
            .Append("<div class=\"shop-signature-space\" aria-label=\"جای مهر و امضای فروشگاه\"></div></div></section>");
        sb.Append("<footer>با تشکر از اعتماد شما</footer>");
        sb.Append("</main></body></html>");
        return sb.ToString();
    }

    private static int ThermalWidth(string? paperSize)
    {
        var value = (paperSize ?? "").Trim().ToLowerInvariant();
        if (value is "58" or "58mm") return 58;
        if (value is "80" or "80mm") return 80;
        // Direct callers and older paper settings must not silently produce A4.
        return 58;
    }

    private static string ThermalCss(int thermalWidth) => Css
        .Replace("__RECEIPT_PAPER__", $"{thermalWidth}mm 280mm")
        .Replace("__WIDTH__", thermalWidth.ToString());

    private static bool IsSignatureImage(string? value)
        => value?.StartsWith("data:image/png;base64,", StringComparison.OrdinalIgnoreCase) == true
           || value?.StartsWith("data:image/jpeg;base64,", StringComparison.OrdinalIgnoreCase) == true;

    private static void AppendSignatureProof(StringBuilder sb, string title, RepairSignatureDto? signature, string declaration)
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

    private static void Meta(StringBuilder sb, string label, string value)
        => sb.Append("<div class=\"meta-item\"><span>").Append(Esc(label)).Append("</span><strong>").Append(Esc(value)).Append("</strong></div>");

    private static void SectionHead(StringBuilder sb, int step, string title, string sub)
        => sb.Append("<section class=\"section\"><div class=\"section-head\"><span class=\"step\">").Append(step.Num())
            .Append("</span><div><h2>").Append(title).Append("</h2><small>").Append(sub).Append("</small></div></div>");

    private static List<RepairDeviceDto> DevicesFor(RepairOrderDto repair)
    {
        if (repair.Devices is { Count: > 0 }) return repair.Devices;
        return new List<RepairDeviceDto>
        {
            new()
            {
                DeviceType = repair.DeviceType,
                DeviceModel = repair.DeviceModel,
                SerialNumber = repair.SerialNumber,
                ProblemDescription = repair.ProblemDescription,
                Accessories = repair.Accessories,
                QuotedPrice = repair.QuotedPrice
            }
        };
    }

    private static string DeviceLabel(RepairDeviceDto d)
        => string.IsNullOrWhiteSpace(d.DeviceModel)
            ? (string.IsNullOrWhiteSpace(d.DeviceType) ? "دستگاه" : d.DeviceType)
            : $"{d.DeviceType} {d.DeviceModel}".Trim();

    private static string CompanyMark(CompanyProfileDto? profile)
    {
        var logo = profile?.LogoDataUrl;
        var isPng = logo?.StartsWith("data:image/png;base64,", StringComparison.Ordinal) == true;
        var isJpeg = logo?.StartsWith("data:image/jpeg;base64,", StringComparison.Ordinal) == true;
        return isPng || isJpeg
            ? "<img class=\"mark company-logo\" src=\"" + Esc(logo) + "\" alt=\"لوگوی شرکت\">"
            : "<div class=\"mark\">ت</div>";
    }

    private static string Esc(string? value) => WebUtility.HtmlEncode(value ?? "");

    public const string Css = @"/* Dedicated 58/80 mm roll layout; no invoice/A4 rules are inherited. */
@font-face { font-family:'Vazirmatn'; src:url('__FONT_BASE__fonts/Vazirmatn-Regular.woff2') format('woff2'); font-weight:400; font-display:swap; }
@font-face { font-family:'Vazirmatn'; src:url('__FONT_BASE__fonts/Vazirmatn-Medium.woff2') format('woff2'); font-weight:500; font-display:swap; }
@font-face { font-family:'Vazirmatn'; src:url('__FONT_BASE__fonts/Vazirmatn-Bold.woff2') format('woff2'); font-weight:700; font-display:swap; }
@page { size:__RECEIPT_PAPER__; margin:1mm 0mm; }
* { box-sizing:border-box; }
html,body { margin:0; padding:0; background:#fff; }
body { color:#111; font-family:'Vazirmatn',Tahoma,'Segoe UI',sans-serif; font-size:14px; line-height:1.5; }
.sheet.thermal { width:__WIDTH__mm; max-width:__WIDTH__mm; min-width:0; margin:0 auto; padding:0 1mm; color:#111; background:#fff; font-size:14px; line-height:1.35; }
.sheet.thermal * { min-width:0; }
.thermal .header { display:block; padding:0 0 2mm; border-bottom:2px solid #111; }
.thermal .brand { display:flex; flex-direction:column; align-items:center; justify-content:center; gap:1mm; text-align:center; }
.thermal .brand-copy { width:100%; }
.thermal .mark { width:9mm; height:8mm; display:grid; place-items:center; border:0; border-radius:0; background:transparent; color:#111; font-size:18px; }
.thermal .mark.company-logo { display:block; width:14mm; height:10mm; padding:0; border:0; border-radius:0; background:transparent; object-fit:contain; }
.thermal .company { color:#111; font-size:18px; font-weight:800; line-height:1.35; overflow-wrap:anywhere; }
.thermal .caption { margin-top:1mm; color:#111; font-size:13px; font-weight:500; }
.thermal .company-contact { display:none; }
.thermal .invoice-stamp,.thermal .document-heading { display:block; min-width:0; width:100%; margin-top:2mm; padding:1mm 0; border:0; border-top:1px dashed #777; border-bottom:1px dashed #777; border-radius:0; background:transparent; color:#111; text-align:center; }
.thermal .invoice-stamp span,.thermal .document-heading span { display:block; font-size:12px; font-weight:700; }
.thermal .invoice-stamp strong,.thermal .document-heading strong { display:block; margin-top:1mm; font-size:16px; font-weight:800; direction:ltr; }
.thermal .meta { display:grid; grid-template-columns:repeat(2,minmax(0,1fr)); gap:0; margin:2mm 0; border-top:1px solid #111; border-bottom:1px solid #111; }
.thermal .meta-item { display:block; padding:1mm; border:0; border-bottom:1px dotted #999; border-radius:0; background:transparent; }
.thermal .meta-item:last-child { border-bottom:0; }
.thermal .meta-item span,.thermal .eyebrow { display:block; color:#333; font-size:11px; line-height:1.4; }
.thermal .meta-item strong { display:block; margin-top:.5mm; color:#111; font-size:12px; font-weight:700; line-height:1.45; overflow-wrap:anywhere; }
.thermal-58 .meta-item strong { font-size:11px; }
.thermal .party { display:block; margin:0 0 2mm; padding:1mm 0; border:0; border-top:1px dashed #777; border-bottom:1px dashed #777; border-radius:0; background:transparent; }
.thermal .party-icon { display:none; }
.thermal .party-info { display:block; }
.thermal .party-info strong { display:block; margin-top:1mm; color:#111; font-size:16px; font-weight:800; overflow-wrap:anywhere; }
.thermal .phone { display:block; margin-top:1mm; color:#111; font-size:12px; }
.thermal .section { margin-top:2mm; }
.thermal .section-head { display:flex; align-items:center; gap:2mm; margin-bottom:1mm; }
.thermal .section-head h2 { margin:0; color:#111; font-size:15px; font-weight:800; line-height:1.4; }
.thermal .section-head small { display:none; }
.thermal .step { width:6mm; height:6mm; display:inline-grid; place-items:center; flex:0 0 auto; border:1px solid #111; border-radius:0; background:transparent; color:#111; font-size:11px; font-weight:700; }
.thermal .devices { display:block; }
.thermal .device { margin:0 0 1mm; padding:0 0 1mm; border:0; border-bottom:1px dashed #999; border-radius:0; break-inside:avoid; }
.thermal .device-title { display:flex; align-items:center; gap:2mm; margin-bottom:1mm; color:#111; font-size:14px; font-weight:700; }
.thermal .device-no { width:5mm; height:5mm; display:inline-grid; place-items:center; flex:0 0 auto; border:1px solid #777; border-radius:0; background:transparent; color:#111; font-size:10px; }
.thermal .device-detail { display:flex; flex-wrap:wrap; gap:1mm 2mm; padding-top:1mm; color:#111; font-size:12px; line-height:1.45; }
.thermal .device-detail span { flex:0 0 auto; color:#333; }
.thermal .device-detail b { min-width:0; color:#111; font-weight:700; overflow-wrap:anywhere; }
.thermal table { display:block; width:100%; border-collapse:collapse; }
.thermal table thead { display:none; }
.thermal table,.thermal tbody { display:block; width:100%; }
.thermal table tr { display:grid; grid-template-columns:minmax(0,1fr) auto; gap:1mm 2mm; padding:1mm 0; border-bottom:1px dashed #999; break-inside:avoid; page-break-inside:avoid; }
.thermal table td { display:block; padding:0; border:0; background:transparent; color:#111; font-size:12px; line-height:1.45; text-align:right; white-space:normal; overflow-wrap:anywhere; }
.thermal table .num-cell { display:none; }
.thermal table td:nth-child(2) { grid-column:1 / -1; grid-row:1; font-size:14px; font-weight:700; }
.thermal table .subline { display:block; margin-top:1mm; color:#333; font-size:11px; font-weight:400; }
.thermal table .qty-cell { grid-column:1; grid-row:2; font-size:12px; text-align:right; }
.thermal table .qty-cell::before { content:'تعداد: '; }
.thermal table .money-cell:not(.total-cell) { grid-column:2; grid-row:2; font-size:12px; text-align:left; white-space:normal; }
.thermal table .money-cell:not(.total-cell)::before { content:'فی: '; }
.thermal table .total-cell { grid-column:1 / -1; grid-row:3; padding-top:1mm; border-top:1px dotted #999; font-size:14px; font-weight:700; text-align:left; white-space:normal; }
.thermal table .total-cell::before { content:'مبلغ: '; }
.thermal table .empty { grid-column:1 / -1; padding:2mm 0; font-size:12px; }
.thermal .grand-total { display:flex; flex-direction:column; align-items:stretch; gap:1mm; margin-top:2mm; padding:1mm 0; border:0; border-top:2px solid #111; border-bottom:2px solid #111; border-radius:0; background:transparent; }
.thermal .grand-total div { display:block; }
.thermal .grand-total span { display:block; color:#111; font-size:14px; font-weight:800; }
.thermal .grand-total div small { display:block; margin-top:1mm; color:#333; font-size:11px; }
.thermal .grand-total strong { display:block; color:#111; font-size:22px; font-weight:800; line-height:1.35; text-align:left; white-space:normal; overflow-wrap:anywhere; }
.thermal .grand-total strong small { font-size:12px; }
.thermal .delivered { margin-top:2mm; padding:1mm 0; border-top:1px dashed #777; color:#111; font-size:12px; line-height:1.4; }
.thermal .terms { margin-top:2mm; padding:1mm 0; border:0; border-top:1px dashed #777; border-radius:0; background:transparent; color:#111; font-size:11px; line-height:1.4; }
.thermal .terms b { display:block; margin-bottom:1mm; color:#111; font-size:13px; font-weight:800; }
.thermal .terms div + div { margin-top:1mm; }
.thermal .warranty-terms { padding:1mm 0; border:0; border-top:1px dashed #777; background:transparent; }
.thermal .warranty-terms b { color:#111; }
.thermal .signature-proofs { display:flex; flex-direction:column; gap:2mm; margin-top:2mm; }
.thermal .signature-proof { border-top:1px dashed #777; padding-top:1mm; break-inside:avoid; page-break-inside:avoid; }
.thermal .signature-proof-title { color:#111; font-size:13px; font-weight:800; line-height:1.35; }
.thermal .signature-proof-declaration,.thermal .signature-proof-summary,.thermal .signature-proof-meta { color:#333; font-size:10px; line-height:1.35; overflow-wrap:anywhere; }
.thermal .signature-proof-summary { margin-top:.5mm; }
.thermal .signature-proof-image { display:block; width:100%; max-height:18mm; object-fit:contain; margin:1mm 0; }
.thermal .signature-proof-meta { margin-top:.5mm; }
.thermal .signature-proof-empty { height:10mm; border-bottom:1px dashed #999; color:#555; font-size:10px; text-align:center; padding-top:3mm; }
.thermal .signatures { display:flex; flex-direction:row; gap:4mm; margin-top:3mm; }
.thermal-80 .signatures { flex-direction:row; gap:6mm; }
.thermal .signatures div { flex:1; height:9mm; border-top:1px dashed #777; text-align:center; }
.thermal .signatures .signature-box { height:18mm; }
.thermal .signatures .shop-signature-space { flex:none; height:11mm; border-top:0; }
.thermal .signatures span { position:static; display:block; padding-top:1mm; color:#111; font-size:11px; line-height:1.4; }
.thermal footer { margin-top:2mm; padding-top:1mm; border-top:1px solid #111; color:#111; text-align:center; font-size:11px; line-height:1.4; }
.thermal footer span { padding:0 1mm; color:#555; }
/* Keep the complete delivery receipt, including both proofs and the shop seal,
   on the established 280 mm roll instead of pushing the last block to page two. */
.thermal.receipt-compact { font-size:12px; line-height:1.2; }
.thermal.receipt-compact .header { padding-bottom:1mm; }
.thermal.receipt-compact .brand { gap:.5mm; }
.thermal.receipt-compact .mark { width:8mm; height:7mm; font-size:16px; }
.thermal.receipt-compact .mark.company-logo { width:12mm; height:8mm; }
.thermal.receipt-compact .company { font-size:16px; line-height:1.2; }
.thermal.receipt-compact .document-heading { margin-top:1mm; padding:.5mm 0; }
.thermal.receipt-compact .document-heading span { font-size:11px; }
.thermal.receipt-compact .document-heading strong { margin-top:.5mm; font-size:14px; }
.thermal.receipt-compact .meta { margin:1mm 0; }
.thermal.receipt-compact .meta-item { padding:.5mm; }
.thermal.receipt-compact .meta-item span,.thermal.receipt-compact .eyebrow { font-size:10px; line-height:1.2; }
.thermal.receipt-compact .meta-item strong { margin-top:.25mm; font-size:11px; line-height:1.2; }
.thermal.receipt-compact .party { margin-bottom:1mm; padding:.5mm 0; }
.thermal.receipt-compact .party-info strong { margin-top:.5mm; font-size:14px; }
.thermal.receipt-compact .phone { margin-top:.5mm; font-size:11px; }
.thermal.receipt-compact .section { margin-top:1mm; }
.thermal.receipt-compact .section-head { gap:1mm; margin-bottom:.5mm; }
.thermal.receipt-compact .section-head h2 { font-size:13px; line-height:1.2; }
.thermal.receipt-compact .step { width:5mm; height:5mm; font-size:10px; }
.thermal.receipt-compact .device { margin-bottom:.5mm; padding-bottom:.5mm; }
.thermal.receipt-compact .device-title { margin-bottom:.5mm; font-size:13px; }
.thermal.receipt-compact .device-no { width:5mm; height:5mm; }
.thermal.receipt-compact .device-detail { gap:.5mm 1mm; padding-top:.5mm; font-size:11px; line-height:1.2; }
.thermal.receipt-compact table tr { gap:.5mm 1mm; padding:.5mm 0; }
.thermal.receipt-compact table td { font-size:11px; line-height:1.2; }
.thermal.receipt-compact table td:nth-child(2) { font-size:13px; }
.thermal.receipt-compact table .subline { margin-top:.5mm; font-size:10px; }
.thermal.receipt-compact table .total-cell { padding-top:.5mm; font-size:13px; }
.thermal.receipt-compact .grand-total { gap:.5mm; margin-top:1mm; padding:.5mm 0; }
.thermal.receipt-compact .grand-total span { font-size:13px; }
.thermal.receipt-compact .grand-total div small { margin-top:.5mm; font-size:10px; }
.thermal.receipt-compact .grand-total strong { font-size:19px; line-height:1.2; }
.thermal.receipt-compact .grand-total strong small { font-size:11px; }
.thermal.receipt-compact .delivered,.thermal.receipt-compact .terms { margin-top:1mm; padding:.5mm 0; font-size:10px; line-height:1.2; }
.thermal.receipt-compact .terms b { margin-bottom:.5mm; font-size:11px; }
.thermal.receipt-compact .terms div + div { margin-top:.5mm; }
.thermal.receipt-compact .signature-proofs { gap:1mm; margin-top:1mm; }
.thermal.receipt-compact .signature-proof { padding-top:.5mm; }
.thermal.receipt-compact .signature-proof-title { font-size:12px; line-height:1.2; }
.thermal.receipt-compact .signature-proof-declaration,.thermal.receipt-compact .signature-proof-summary,.thermal.receipt-compact .signature-proof-meta { font-size:9.5px; line-height:1.2; }
.thermal.receipt-compact .signature-proof-summary { margin-top:.25mm; }
.thermal.receipt-compact .signature-proof-image { max-height:8mm; margin:.5mm 0; }
.thermal.receipt-compact .signature-proof-meta { margin-top:.25mm; }
.thermal.receipt-compact .signature-proof-empty { height:7mm; padding-top:1mm; }
.thermal.receipt-compact .signatures { gap:3mm; margin-top:1mm; }
.thermal.receipt-compact .signatures .signature-box { height:14mm; }
.thermal.receipt-compact .signatures .shop-signature-space { height:8mm; }
.thermal.receipt-compact .signatures span { padding-top:.5mm; font-size:10px; }
.thermal.receipt-compact footer { margin-top:1mm; padding-top:.5mm; font-size:10px; }
@media print {
 html,body { margin:0; padding:0; background:#fff; }
 .sheet.thermal { width:__WIDTH__mm; max-width:__WIDTH__mm; margin:0; padding:0 1mm; }
 .thermal .device,.thermal table tr,.thermal .grand-total,.thermal .delivered,.thermal .terms,.thermal .signatures { break-inside:avoid; page-break-inside:avoid; }
}
";
}
