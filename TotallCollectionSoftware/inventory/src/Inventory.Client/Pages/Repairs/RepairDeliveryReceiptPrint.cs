using System.Net;
using System.Text;
using Inventory.Client.Extensions;
using Inventory.Shared;
using Inventory.Shared.Dtos;

namespace Inventory.Client.Pages;

/// <summary>
/// ساخت «فیش تحویل و خدمات دستگاه»؛
/// با همان قالب ظاهری فاکتور فروش تعمیرات و تمرکز بر مشخصات دستگاه،
/// متعلقات همراه، گزارش فنی خدمات، تاییدیه رضایت/سلامت دستگاه توسط مشتری و گارانتی.
/// </summary>
public static class RepairDeliveryReceiptPrint
{
    public static string Build(RepairOrderDto repair, string? companyName, CompanyProfileDto? profile = null)
    {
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
        sb.Append("<style>").Append(Css).Append("</style></head><body><main class=\"sheet\">");

        // قالب دقیقاً همان قالب «فاکتور فروش تعمیرات» (RepairInvoicePrint) است؛
        // فقط محتوای اختصاصی تحویل (اقرارنامه، گارانتی و امضاها) متفاوت است.

        // ---------- سربرگ ----------
        sb.Append("<header class=\"header\"><div class=\"brand\"><div class=\"mark\">ت</div><div><div class=\"company\">")
            .Append(Esc(company)).Append("</div><div class=\"caption\">فیش تحویل دستگاه</div></div></div>")
            .Append("<div class=\"invoice-stamp\"><span>فیش تحویل</span><strong>").Append(Esc(repair.Number)).Append("</strong></div></header>");

        // ---------- مشخصات پذیرش و ترخیص ----------
        sb.Append("<section class=\"meta\">");
        Meta(sb, "شماره پذیرش", repair.Number);
        Meta(sb, "تاریخ و ساعت پذیرش", repair.ReceivedAt.ToFaDateTime().FaDigits());
        Meta(sb, "تاریخ تحویل دستگاه", deliveryDate.ToFaDateTime().FaDigits());
        Meta(sb, "تعمیرکار", string.IsNullOrWhiteSpace(repair.TechnicianName) ? "—" : repair.TechnicianName!);
        Meta(sb, "وضعیت", repair.DeliveredAt.HasValue ? "تحویل شده" : "آماده تحویل");
        sb.Append("</section>");

        // ---------- مشتری ----------
        sb.Append("<section class=\"party\"><div class=\"party-icon\">م</div><div class=\"party-info\"><div class=\"eyebrow\">تحویل‌گیرنده / صاحب دستگاه</div><strong>")
            .Append(Esc(repair.PartyName ?? "مشتری")).Append("</strong>");
        if (!string.IsNullOrWhiteSpace(phone))
            sb.Append("<span class=\"phone\" dir=\"ltr\">").Append(Esc(phone)).Append("</span>");
        sb.Append("</div><div class=\"party-note\">ارائهٔ این فیش هنگام پیگیری و استفاده از گارانتی الزامی است.</div></section>");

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

        // ---------- جمع و تسویه ----------
        var grandTotal = hasWarrantyRows ? repair.TotalPrice : (repair.TotalPrice > 0 ? repair.TotalPrice : repair.QuotedPrice);
        var settlement = repair.InvoiceTransactionId is > 0 ? "طبق فاکتور فروش؛ مانده در حساب مشتری"
            : (hasWarrantyRows ? "گارانتی / بدون فاکتور" : "تسویه نقدی کارگاهی");
        sb.Append("<section class=\"grand-total\"><div><span>مبلغ کل خدمات و قطعات</span><small>روش تسویه: ")
            .Append(settlement).Append("</small></div><strong>")
            .Append(grandTotal.Money()).Append(" <small>ریال</small></strong></section>");

        if (!string.IsNullOrWhiteSpace(repair.Note))
            sb.Append("<div class=\"delivered\">یادداشت ترخیص: <strong>").Append(Esc(repair.Note)).Append("</strong></div>");

        // ---------- اقرارنامه تحویل ----------
        sb.Append("<div class=\"terms\"><b>اقرارنامه و تاییدیه تحویل دستگاه توسط مشتری:</b>")
            .Append("<div>اینجانب (صاحب دستگاه یا نماینده تام‌الاختیار وی)، بدینوسیله تایید و اقرار می‌نمایم که دستگاه مندرج در این فیش را به همراه کلیه لوازم، قطعات جانبی و متعلقات تحویل داده شده، به صورت <b>روشن، تست‌شده، سالم و بدون هیچ‌گونه ایراد فیزیکی، شکستگی یا نقص ظاهری</b> تحویل گرفتم.</div></div>");

        // ---------- گارانتی ----------
        sb.Append("<div class=\"terms\"><b>شرایط گارانتی و ضوابط ترخیص:</b>")
            .Append("<div>۱. قطعات تعویضی و خدمات فنی انجام‌شده دارای ۱۰ روز مهلت تست و ضمانت کارگاهی می‌باشند.</div>")
            .Append("<div>۲. صدمات ناشی از ضربه، نوسانات الکتریکی، آب‌خوردگی، شکستگی، باز شدن دستگاه توسط افراد غیرمجاز و مشکلات نرم‌افزاری جدید شامل گارانتی نمی‌باشد.</div>")
            .Append("<div>۳. ارائه اصل این فیش جهت هرگونه استفاده از گارانتی یا پیگیری بعدی الزامی است.</div></div>");

        // ---------- امضاها ----------
        sb.Append("<section class=\"signatures\"><div><span>نام و امضای تحویل‌گیرنده (مشتری)</span></div><div><span>مهر و امضای واحد فنی و تحویل خدمات</span></div></section>");
        sb.Append("<footer>از اعتماد شما سپاسگزاریم <span>•</span> ").Append(Esc(company)).Append(" <span>•</span> چاپ‌شده در ")
            .Append(DateTime.Now.ToFaDateTime().FaDigits()).Append("</footer>");
        sb.Append("</main></body></html>");
        return sb.ToString();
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

    private static string Esc(string? value) => WebUtility.HtmlEncode(value ?? "");

    public const string Css = RepairInvoicePrint.Css;
}
