using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Services;

/// <summary>
/// ورود گروهی پرسنل از فایل اکسل با نقشه‌برداری ستون و اعتبارسنجی کامل.
/// <para>
/// الگوی سه‌مرحله‌ای (مانند همان الگوی همگام‌سازی دستگاه حضوروغیاب):
/// </para>
/// <list type="number">
/// <item><b>نمونه</b> — فایل نمونهٔ اکسل با ستون‌های استاندارد و توضیح فارسی هر ستون.</item>
/// <item><b>پیش‌نمایش</b> — فایل کاربر خوانده می‌شود، ستون‌ها خودکار شناسایی می‌شوند،
/// هر ردیف اعتبارسنجی می‌شود و نتیجه با خطا/هشدار برگردانده می‌شود. <b>هیچ چیزی ذخیره نمی‌شود.</b></item>
/// <item><b>ثبت</b> — ردیف‌های معتبر (یا انتخاب‌شده توسط کاربر) در دیتابیس نوشته می‌شوند.</item>
/// </list>
/// </summary>
public static class HrPersonnelImportService
{
    // ================================================================= تعریف ستون‌ها

    /// <summary>
    /// تعریف یک ستون قابل ورود. <paramref name="Aliases"/> نام‌هایی هستند که
    /// در فایل‌های واقعی کاربران دیده می‌شوند و به همین ستون نگاشت می‌شوند.
    /// </summary>
    public sealed record ColumnDef(
        string Key, string Title, bool Required, string Description, string[] Aliases,
        string Example = "");

    /// <summary>ستون‌های استاندارد ورود گروهی — مرجع واحد برای فایل نمونه، تشخیص خودکار و اعتبارسنجی.</summary>
    public static readonly ColumnDef[] Columns =
    [
        new("firstName", "نام", true, "نام کوچک پرسنل — الزامی", ["نام", "firstname", "first name", "name"], "مریم"),
        new("lastName", "نام خانوادگی", true, "نام خانوادگی — الزامی", ["نام خانوادگی", "فامیل", "lastname", "last name", "surname", "family"], "رضایی"),
        new("nationalId", "کد ملی", true, "ده رقم بدون خط تیره — الزامی و یکتا", ["کد ملی", "کدملی", "nationalid", "national code", "melli", "کد ملی پرسنل"], "0071234567"),
        new("personnelCode", "کد پرسنلی", false, "اگر خالی بماند خودکار ساخته می‌شود", ["کد پرسنلی", "کد پرسنل", "شماره پرسنلی", "personnelcode", "personnel code", "code", "کد"], "HR-1001"),
        new("fatherName", "نام پدر", false, "نام پدر", ["نام پدر", "fathername", "father"], "علی"),
        new("birthDate", "تاریخ تولد", false, "شمسی به شکل ۱۳۷۰/۰۵/۱۲", ["تاریخ تولد", "تولد", "birthdate", "birth date", "dob"], "1370/05/12"),
        new("birthPlace", "محل تولد", false, "شهر تولد", ["محل تولد", "birthplace"], "تهران"),
        new("gender", "جنسیت", false, "مرد / زن / ۱ / ۲ — پیش‌فرض مرد", ["جنسیت", "gender", "sex"], "زن"),
        new("maritalStatus", "وضعیت تأهل", false, "مجرد / متأهل — پیش‌فرض مجرد", ["وضعیت تأهل", "تأهل", "maritalstatus", "marital", "تاهل"], "متأهل"),
        new("militaryStatus", "وضعیت خدمت", false, "پایان خدمت / معافیت دائم / معافیت تحصیلی / مشمول", ["وضعیت خدمت", "خدمت سربازی", "militarystatus", "military"], "پایان خدمت"),
        new("educationLevel", "مدرک تحصیلی", false, "دیپلم / کاردانی / کارشناسی / کارشناسی ارشد / دکتری", ["مدرک تحصیلی", "تحصیلات", "مدرک", "educationlevel", "education"], "کارشناسی"),
        new("email", "ایمیل", false, "رایانامه", ["ایمیل", "پست الکترونیک", "email", "e-mail"], "m.rezaei@example.com"),
        new("mobile", "موبایل", false, "۰۹xxxxxxxxx — با یا بدون صفر", ["موبایل", "همراه", "تلفن همراه", "mobile", "phone", "cell"], "09121234567"),
        new("phone", "تلفن ثابت", false, "تلفن محل سکونت", ["تلفن", "تلفن ثابت", "phone", "telephone"], "02188776655"),
        new("city", "شهر", false, "شهر محل سکونت", ["شهر", "city"], "تهران"),
        new("address", "آدرس", false, "نشانی کامل", ["آدرس", "نشانی", "address"], "خیابان ولیعصر، پلاک ۱۲"),
        new("orgUnit", "واحد سازمانی", false, "نام واحد — باید با واحدهای فاز ۱ یکی باشد", ["واحد سازمانی", "واحد", "دپارتمان", "orgunit", "unit", "department"], "مالی"),
        new("position", "پست سازمانی", false, "عنوان پست — باید با پست‌های فاز ۱ یکی باشد", ["پست سازمانی", "پست", "عنوان شغلی", "position", "job title", "title"], "کارشناس حسابداری"),
        new("employmentType", "نوع استخدام", false, "رسمی / پیمانی / قراردادی / شرکتی / تمام‌وقت / پاره‌وقت / ساعتی", ["نوع استخدام", "employmenttype", "employment type"], "قراردادی"),
        new("contractType", "نوع قرارداد", false, "متن آزاد — مثلاً «یک‌ساله»", ["نوع قرارداد", "contracttype", "contract type"], "یک‌ساله"),
        new("hireDate", "تاریخ استخدام", false, "شمسی به شکل ۱۴۰۵/۰۹/۰۱ — سابقه از همین محاسبه می‌شود", ["تاریخ استخدام", "تاریخ به‌کارگیری", "hiredate", "hire date", "start date"], "1405/09/01"),
        new("baseSalary", "حقوق پایه", false, "عدد به ریال — بدون جداکننده هم قبول است", ["حقوق پایه", "حقوق", "basesalary", "base salary", "salary"], "85000000"),
        new("bankName", "نام بانک", false, "مثلاً بانک ملت", ["نام بانک", "بانک", "bankname", "bank"], "بانک ملت"),
        new("accountNo", "شماره حساب", false, "شماره حساب بانکی", ["شماره حساب", "حساب", "accountno", "account"], "1234567890"),
        new("sheba", "شبا", false, "با یا بدون IR — اعتبارسنجی می‌شود", ["شبا", "شماره شبا", "sheba", "iban"], "IR620170000000123456789012"),
        new("insuranceNo", "شماره بیمه", false, "شماره بیمهٔ تأمین اجتماعی", ["شماره بیمه", "بیمه", "insuranceno", "insurance"], "1234567890"),
        new("insuranceJobCode", "کد شغل بیمه‌ای", false, "کد شغل در لیست بیمه", ["کد شغل بیمه‌ای", "کد شغل", "insurancejobcode"], "2131"),
        new("tenureMonths", "سابقهٔ ماه", false, "اگر خالی بماند از تاریخ استخدام محاسبه می‌شود", ["سابقه", "سابقه ماه", "tenure", "tenuremonths"], "24"),
    ];

    // ================================================================= فایل نمونه

    /// <summary>ساخت فایل اکسل نمونه با سه برگ: داده، راهنما، و فهرست واحد/پست موجود.</summary>
    public static byte[] BuildSampleWorkbook(IReadOnlyList<string> orgUnits, IReadOnlyList<string> positions)
    {
        using var wb = new XLWorkbook();

        // ---------- برگ ۱: داده
        var ws = wb.Worksheets.Add("پرسنل");
        ws.RightToLeft = true;

        for (var c = 0; c < Columns.Length; c++)
        {
            var cell = ws.Cell(1, c + 1);
            cell.Value = Columns[c].Title + (Columns[c].Required ? " *" : "");
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontName = "Tahoma";
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = Columns[c].Required
                ? XLColor.FromHtml("#be123c")     // اجباری: قرمز
                : XLColor.FromHtml("#0f766e");    // اختیاری: سبز
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        }

        // دو ردیف نمونه
        var s1 = Columns.Select(c => c.Key switch
        {
            "firstName" => "مریم", "lastName" => "رضایی", "nationalId" => "0071234567",
            "fatherName" => "علی", "birthDate" => "1370/05/12", "gender" => "زن",
            "maritalStatus" => "متأهل", "educationLevel" => "کارشناسی",
            "mobile" => "09121234567", "city" => "تهران", "orgUnit" => "مالی",
            "position" => "کارشناس حسابداری", "employmentType" => "قراردادی",
            "hireDate" => "1405/09/01", "baseSalary" => 85000000,
            "bankName" => "بانک ملت", "sheba" => "IR620170000000123456789012",
            _ => (object?)null
        }).ToArray();
        var s2 = Columns.Select(c => c.Key switch
        {
            "firstName" => "سعید", "lastName" => "کریمی", "nationalId" => "0079876543",
            "fatherName" => "حسن", "birthDate" => "1365/11/03", "gender" => "مرد",
            "maritalStatus" => "مجرد", "educationLevel" => "کارشناسی ارشد",
            "mobile" => "09351112233", "city" => "اصفهان", "orgUnit" => "فنی",
            "position" => "سرپرست خط تولید", "employmentType" => "رسمی",
            "hireDate" => "1399/04/15", "baseSalary" => 120000000,
            "bankName" => "بانک صادرات", "sheba" => "IR190190000000987654321098",
            _ => (object?)null
        }).ToArray();

        for (var c = 0; c < Columns.Length; c++)
        {
            ws.Cell(2, c + 1).Value = XLCellValue.FromObject(s1[c]);
            ws.Cell(3, c + 1).Value = XLCellValue.FromObject(s2[c]);
            ws.Cell(2, c + 1).Style.Font.FontName = "Tahoma";
            ws.Cell(3, c + 1).Style.Font.FontName = "Tahoma";
        }
        ws.Row(1).Height = 24;
        ws.Columns().AdjustToContents(10, 34);
        ws.SheetView.FreezeRows(1);

        // ---------- برگ ۲: راهنما
        var gh = wb.Worksheets.Add("راهنما");
        gh.RightToLeft = true;
        gh.Cell(1, 1).Value = "راهنمای ستون‌های ورود گروهی پرسنل";
        gh.Cell(1, 1).Style.Font.Bold = true;
        gh.Cell(1, 1).Style.Font.FontSize = 14;
        gh.Range(1, 1, 1, 4).Merge();

        gh.Cell(3, 1).Value = "ستون";
        gh.Cell(3, 2).Value = "اجباری";
        gh.Cell(3, 3).Value = "توضیح";
        gh.Cell(3, 4).Value = "نمونه";
        for (var c = 1; c <= 4; c++)
        {
            gh.Cell(3, c).Style.Font.Bold = true;
            gh.Cell(3, c).Style.Fill.BackgroundColor = XLColor.FromHtml("#1e3a8a");
            gh.Cell(3, c).Style.Font.FontColor = XLColor.White;
        }

        for (var i = 0; i < Columns.Length; i++)
        {
            var d = Columns[i];
            gh.Cell(4 + i, 1).Value = d.Title;
            gh.Cell(4 + i, 2).Value = d.Required ? "بله" : "خیر";
            gh.Cell(4 + i, 2).Style.Font.FontColor = d.Required ? XLColor.FromHtml("#be123c") : XLColor.FromHtml("#0f766e");
            gh.Cell(4 + i, 3).Value = d.Description;
            gh.Cell(4 + i, 4).Value = d.Example;
        }
        gh.Columns().AdjustToContents(12, 60);

        // ---------- برگ ۳: مقادیر مجاز
        var gv = wb.Worksheets.Add("مقادیر مجاز");
        gv.RightToLeft = true;
        var row = 1;
        void Section(string title, IEnumerable<string> values)
        {
            gv.Cell(row, 1).Value = title;
            gv.Cell(row, 1).Style.Font.Bold = true;
            gv.Cell(row, 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#ecfdf5");
            row++;
            foreach (var v in values) { gv.Cell(row, 1).Value = v; row++; }
            row++;
        }
        Section("جنسیت", ["مرد", "زن"]);
        Section("وضعیت تأهل", ["مجرد", "متأهل"]);
        Section("نوع استخدام", ["رسمی", "پیمانی", "قراردادی", "شرکتی", "تمام‌وقت", "پاره‌وقت", "ساعتی"]);
        Section("مدرک تحصیلی", ["بی‌سواد", "ابتدایی", "سیکل", "دیپلم", "کاردانی", "کارشناسی", "کارشناسی ارشد", "دکتری"]);
        Section("وضعیت خدمت", ["پایان خدمت", "معافیت دائم", "معافیت تحصیلی", "معافیت پزشکی", "مشمول"]);
        Section("واحدهای سازمانی موجود", orgUnits);
        Section("پست‌های سازمانی موجود", positions);
        gv.Column(1).Width = 40;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // ================================================================= تشخیص خودکار ستون

    /// <summary>نتیجهٔ تشخیص خودکار: نگاشت شاخص ستون فایل به کلید استاندارد.</summary>
    public sealed record DetectionResult(
        Dictionary<int, string> Map,
        List<string> UnmappedHeaders,
        List<string> MissingRequired);

    /// <summary>
    /// عنوان‌های ستون را با نام‌های استاندارد مقایسه می‌کند؛ هم عنوان فارسی و هم انگلیسی
    /// و هم فاصله/نیم‌فاصله/ی/ک عربی را نرمال می‌کند.
    /// </summary>
    public static DetectionResult DetectColumns(IReadOnlyList<string> headers)
    {
        var map = new Dictionary<int, string>();
        var used = new HashSet<string>();
        var unmapped = new List<string>();

        for (var i = 0; i < headers.Count; i++)
        {
            var norm = Normalize(headers[i]);
            if (string.IsNullOrEmpty(norm)) continue;

            // ۱) تطابق دقیق
            var def = Columns.FirstOrDefault(c =>
                !used.Contains(c.Key) &&
                (Normalize(c.Title) == norm || c.Aliases.Any(a => Normalize(a) == norm)));
            // ۲) تطابق شامل (مثلاً «کد ملی پرسنل»)
            def ??= Columns.FirstOrDefault(c =>
                !used.Contains(c.Key) &&
                (norm.Contains(Normalize(c.Title)) || c.Aliases.Any(a => norm.Contains(Normalize(a)))));

            if (def != null)
            {
                map[i] = def.Key;
                used.Add(def.Key);
            }
            else unmapped.Add(headers[i]);
        }

        var missing = Columns.Where(c => c.Required && !used.Contains(c.Key))
                             .Select(c => c.Title).ToList();
        return new DetectionResult(map, unmapped, missing);
    }

    /// <summary>نرمال‌سازی عنوان: یکسان‌سازی الفبا، حذف فاصله و علائم.</summary>
    public static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        // نرمال‌سازی حروف عربی/فارسی + همزه‌ها.
        // بدون این، «متأهل» هرگز با «متاهل» یکی نمی‌شد و به «مجرد» تبدیل می‌شد (باگ واقعی).
        var t = s.Trim().ToLowerInvariant()
                 .Replace('ي', 'ی').Replace('ك', 'ک')
                 .Replace('أ', 'ا').Replace('إ', 'ا').Replace('آ', 'ا')
                 .Replace('ة', 'ه').Replace('ؤ', 'و').Replace('ئ', 'ی')
                 .Replace('\u200c', ' ')
                 .Replace('_', ' ').Replace('-', ' ').Replace('.', ' ');
        var sb = new StringBuilder();
        foreach (var ch in t)
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
        }
        return sb.ToString();
    }

    // ================================================================= پیش‌نمایش

    /// <summary>یک ردیف خوانده‌شده با نتیجهٔ اعتبارسنجی.</summary>
    public sealed record PreviewRow(
        int RowNumber,
        Dictionary<string, string?> Data,
        bool IsValid,
        List<string> Errors,
        List<string> Warnings,
        bool IsDuplicate,        // کد ملی قبلاً در دیتابیس هست
        bool IsDuplicateInFile); // کد ملی در خود فایل تکرار شده

    /// <summary>نتیجهٔ پیش‌نمایش کامل یک فایل.</summary>
    public sealed record PreviewResult(
        bool Ok,
        string? Message,
        int TotalRows,
        int ValidRows,
        int InvalidRows,
        int DuplicateRows,
        List<string> Headers,
        Dictionary<string, string> ColumnMap,      // عنوان فایل → عنوان استاندارد
        List<string> UnmappedHeaders,
        List<string> MissingRequired,
        List<PreviewRow> Rows);

    /// <summary>فایل را می‌خواند، ستون‌ها را خودکار تشخیص می‌دهد و همهٔ ردیف‌ها را اعتبارسنجی می‌کند.</summary>
    public static async Task<PreviewResult> PreviewAsync(
        HrmDbContext db, byte[] fileBytes, string fileName, CancellationToken ct = default)
    {
        XLWorkbook wb;
        try { wb = new XLWorkbook(new MemoryStream(fileBytes)); }
        catch (Exception ex)
        {
            return Empty($"فایل قابل خواندن نیست: {ex.Message}");
        }

        using (wb)
        {
            var ws = wb.Worksheets.FirstOrDefault();
            if (ws == null) return Empty("فایل هیچ برگه‌ای ندارد.");

            var used = ws.RangeUsed();
            if (used == null) return Empty("برگهٔ اول خالی است.");

            var firstRow = used.FirstRowUsed()!.RowNumber();
            var lastRow = used.LastRowUsed()!.RowNumber();
            var firstCol = used.FirstColumnUsed()!.ColumnNumber();
            var lastCol = used.LastColumnUsed()!.ColumnNumber();

            // ---------- خواندن سرستون‌ها
            var headers = new List<string>();
            for (var c = firstCol; c <= lastCol; c++)
                headers.Add(ws.Cell(firstRow, c).GetString().Trim());

            var detection = DetectColumns(headers);
            if (detection.Map.Count == 0)
                return Empty("هیچ ستون شناخته‌شده‌ای در فایل پیدا نشد. ستون‌ها را با فایل نمونه مقایسه کنید.");

            // ---------- داده‌های مرجع برای اعتبارسنجی
            var existingNationalIds = (await db.HrmEmpPersons.AsNoTracking()
                .Select(p => p.NationalId).ToListAsync(ct)).ToHashSet();
            var existingCodes = (await db.HrmEmpPersons.AsNoTracking()
                .Select(p => p.PersonnelCode).ToListAsync(ct)).ToHashSet();

            // ---------- خواندن و اعتبارسنجی ردیف‌ها
            var rows = new List<PreviewRow>();
            var seenNationalIds = new Dictionary<string, int>();   // کد ملی → شمارهٔ ردیف اول
            var seenInFile = new Dictionary<string, int>();

            for (var r = firstRow + 1; r <= lastRow; r++)
            {
                var data = new Dictionary<string, string?>();
                var isEmpty = true;
                foreach (var (colIdx, key) in detection.Map)
                {
                    var raw = ws.Cell(r, firstCol + colIdx).GetFormattedString().Trim();
                    if (!string.IsNullOrWhiteSpace(raw)) isEmpty = false;
                    data[key] = string.IsNullOrWhiteSpace(raw) ? null : raw;
                }
                if (isEmpty) continue;   // ردیف کاملاً خالی نادیده گرفته می‌شود

                var errors = new List<string>();
                var warnings = new List<string>();

                // نام و نام خانوادگی
                if (string.IsNullOrWhiteSpace(data.GetValueOrDefault("firstName")))
                    errors.Add("نام خالی است");
                if (string.IsNullOrWhiteSpace(data.GetValueOrDefault("lastName")))
                    errors.Add("نام خانوادگی خالی است");

                // کد ملی — ۱۰ رقم + یکتا
                var nid = Digits(data.GetValueOrDefault("nationalId"));
                if (string.IsNullOrEmpty(nid)) errors.Add("کد ملی خالی است");
                else if (nid.Length != 10) errors.Add($"کد ملی باید ۱۰ رقم باشد (الان {nid.Length} رقم)");
                else
                {
                    if (existingNationalIds.Contains(nid))
                        errors.Add("این کد ملی قبلاً در سامانه ثبت شده");
                    if (seenInFile.TryGetValue(nid, out var dupRow))
                        errors.Add($"کد ملی تکراری — همان کد در ردیف {dupRow} هم آمده");
                    else seenInFile[nid] = r;
                }
                data["nationalId"] = nid;

                // تاریخ‌ها — شمسی معتبر؟
                foreach (var dk in new[] { "birthDate", "hireDate" })
                {
                    var v = data.GetValueOrDefault(dk);
                    if (string.IsNullOrWhiteSpace(v)) continue;
                    var norm = NormalizeDate(v);
                    if (norm == null) errors.Add($"{TitleOf(dk)} «{v}» معتبر نیست (قالب درست: ۱۴۰۵/۰۹/۰۱)");
                    else data[dk] = norm;
                }

                // موبایل — ۱۱ رقم با صفر
                var mob = Digits(data.GetValueOrDefault("mobile"));
                if (!string.IsNullOrEmpty(mob))
                {
                    if (mob.Length == 10) mob = "0" + mob;
                    if (mob.Length != 11) warnings.Add($"موبایل ۱۱ رقم نیست ({mob})");
                    data["mobile"] = mob;
                }

                // حقوق پایه — عدد
                var sal = Digits(data.GetValueOrDefault("baseSalary"));
                if (!string.IsNullOrEmpty(sal) && !decimal.TryParse(sal, out _))
                    errors.Add($"حقوق پایه «{sal}» عدد نیست");

                // شبا — IR + ۲۴ رقم
                var sheba = NormalizeSheba(data.GetValueOrDefault("sheba"));
                if (data.GetValueOrDefault("sheba") is { Length: > 0 } rawSheba)
                {
                    if (sheba == null) errors.Add($"شبا «{rawSheba}» معتبر نیست (IR + ۲۴ رقم)");
                    else data["sheba"] = sheba;
                }

                // پرسنلی تکرارنشده باشد
                var code = data.GetValueOrDefault("personnelCode");
                if (!string.IsNullOrWhiteSpace(code) && existingCodes.Contains(code.Trim()))
                    errors.Add($"کد پرسنلی «{code}» قبلاً استفاده شده");

                // جنسیت / تأهل / استخدام — نگاشت متنی
                data["gender"] = MapGender(data.GetValueOrDefault("gender"), warnings);
                data["maritalStatus"] = MapMarital(data.GetValueOrDefault("maritalStatus"), warnings);
                data["employmentType"] = MapEmployment(data.GetValueOrDefault("employmentType"), warnings);
                data["educationLevel"] = MapEducation(data.GetValueOrDefault("educationLevel"), warnings);

                rows.Add(new PreviewRow(r, data, errors.Count == 0, errors, warnings,
                    IsDuplicate: false, IsDuplicateInFile: false));
            }

            var valid = rows.Count(x => x.IsValid);
            return new PreviewResult(
                Ok: true,
                Message: rows.Count == 0 ? "هیچ ردیف داده‌ای در فایل پیدا نشد." : null,
                TotalRows: rows.Count,
                ValidRows: valid,
                InvalidRows: rows.Count - valid,
                DuplicateRows: rows.Count(x => x.Errors.Any(e => e.Contains("قبلاً"))),
                Headers: headers,
                ColumnMap: detection.Map.ToDictionary(
                    kv => headers[kv.Key], kv => TitleOf(kv.Value)),
                UnmappedHeaders: detection.UnmappedHeaders,
                MissingRequired: detection.MissingRequired,
                Rows: rows);
        }
    }

    private static PreviewResult Empty(string msg) => new(
        false, msg, 0, 0, 0, 0, [], new(), [], [], []);

    // ================================================================= ثبت واقعی

    public sealed record CommitResult(
        int Created, int Skipped, List<string> Errors, List<string> CreatedCodes);

    /// <summary>
    /// ردیف‌های معتبر را در دیتابیس ثبت می‌کند. ردیف‌های نامعتبر نادیده گرفته می‌شوند.
    /// <paramref name="rows"/> معمولاً همان ردیف‌های پیش‌نمایش است که کاربر انتخاب کرده.
    /// </summary>
    public static async Task<CommitResult> CommitAsync(
        HrmDbContext db, IReadOnlyList<PreviewRow> rows, string actor, CancellationToken ct = default)
    {
        var created = 0;
        var skipped = 0;
        var errors = new List<string>();
        var codes = new List<string>();

        // مراجع سازمانی
        var units = await db.HrmBaseOrgUnits.AsNoTracking()
            .ToDictionaryAsync(u => Normalize(u.Name), u => u.Id, ct);
        var positions = await db.HrmBasePositions.AsNoTracking()
            .ToDictionaryAsync(p => Normalize(p.Title), p => p.Id, ct);
        var companyId = await db.HrmBaseCompanies.AsNoTracking()
            .Where(c => c.IsActive).Select(c => c.Id).FirstOrDefaultAsync(ct);

        // کد پرسنلی بعدی
        var maxCode = 1000;
        var allCodes = await db.HrmEmpPersons.AsNoTracking()
            .Select(p => p.PersonnelCode).ToListAsync(ct);
        foreach (var c in allCodes)
        {
            var digits = new string(c.Where(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var n) && n > maxCode) maxCode = n;
        }

        var existingNids = (await db.HrmEmpPersons.AsNoTracking()
            .Select(p => p.NationalId).ToListAsync(ct)).ToHashSet();
        var existingCodes = allCodes.ToHashSet();
        var hireDate = HrmPersianCalendar.Today();

        foreach (var row in rows.Where(x => x.IsValid))
        {
            var d = row.Data;
            var nid = d.GetValueOrDefault("nationalId");
            if (string.IsNullOrEmpty(nid) || existingNids.Contains(nid))
            {
                skipped++;
                errors.Add($"ردیف {row.RowNumber}: کد ملی تکراری یا خالی");
                continue;
            }

            var code = d.GetValueOrDefault("personnelCode");
            if (string.IsNullOrWhiteSpace(code) || existingCodes.Contains(code))
            {
                do { maxCode++; code = $"HR-{maxCode}"; } while (existingCodes.Contains(code!));
            }
            code = code!.Trim();

            var person = new HrmEmpPerson
            {
                PersonnelCode = code,
                FirstName = d.GetValueOrDefault("firstName")?.Trim() ?? "",
                LastName = d.GetValueOrDefault("lastName")?.Trim() ?? "",
                NationalId = nid,
                FatherName = d.GetValueOrDefault("fatherName"),
                BirthDate = d.GetValueOrDefault("birthDate"),
                BirthPlace = d.GetValueOrDefault("birthPlace"),
                Gender = (byte)(d.GetValueOrDefault("gender") == "زن" ? 2 : 1),
                MaritalStatus = (byte)(d.GetValueOrDefault("maritalStatus") == "متأهل" ? 1 : 2),
                MilitaryStatus = d.GetValueOrDefault("militaryStatus"),
                EducationLevel = d.GetValueOrDefault("educationLevel"),
                Email = d.GetValueOrDefault("email"),
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                InsuranceJobCode = d.GetValueOrDefault("insuranceJobCode"),
            };
            db.HrmEmpPersons.Add(person);
            await db.SaveChangesAsync(ct);   // برای گرفتن Id

            db.HrmEmpContacts.Add(new HrmEmpContact
            {
                PersonId = person.Id,
                Mobile = d.GetValueOrDefault("mobile"),
                Phone = d.GetValueOrDefault("phone"),
                Email = d.GetValueOrDefault("email"),
                Address = d.GetValueOrDefault("address"),
                City = d.GetValueOrDefault("city"),
            });

            var hd = d.GetValueOrDefault("hireDate") ?? hireDate;
            decimal? salary = null;
            if (decimal.TryParse(Digits(d.GetValueOrDefault("baseSalary")), out var s)) salary = s;

            var empType = d.GetValueOrDefault("employmentType") ?? "قراردادی";
            db.HrmEmpEmployments.Add(new HrmEmpEmployment
            {
                PersonId = person.Id,
                CompanyId = companyId,
                OrgUnitId = Lookup(units, d.GetValueOrDefault("orgUnit")),
                PositionId = Lookup(positions, d.GetValueOrDefault("position")),
                EmploymentType = empType,
                ContractType = d.GetValueOrDefault("contractType"),
                HireDate = hd,
                Status = empType == "رسمی" ? "فعال" : "آزمایشی",
                BaseSalary = salary,
                TenureMonths = TenureFromHire(hd, hireDate)
            });

            // بانک
            var sheba = d.GetValueOrDefault("sheba");
            var bankName = d.GetValueOrDefault("bankName");
            if (!string.IsNullOrWhiteSpace(sheba) || !string.IsNullOrWhiteSpace(bankName))
                db.HrmEmpBanks.Add(new HrmEmpBank
                {
                    PersonId = person.Id,
                    BankName = bankName ?? "",
                    AccountNo = d.GetValueOrDefault("accountNo") ?? "",
                    Sheba = sheba,
                    IsPrimary = true
                });

            // بیمه
            var insNo = d.GetValueOrDefault("insuranceNo");
            if (!string.IsNullOrWhiteSpace(insNo))
                db.HrmEmpInsurances.Add(new HrmEmpInsurance
                {
                    PersonId = person.Id,
                    InsuranceType = "تأمین اجتماعی",
                    InsuranceNo = insNo,
                    StartDate = hd,
                });

            db.HrmEmpStatusLogs.Add(new HrmEmpStatusLog
            {
                PersonId = person.Id,
                ActionDate = hd,
                ActionKind = "استخدام",
                ToStatus = empType == "رسمی" ? "فعال" : "آزمایشی",
                Note = "ورود گروهی از اکسل",
                ActorName = actor
            });

            existingNids.Add(nid);
            existingCodes.Add(code);
            created++;
            codes.Add(code);
            await db.SaveChangesAsync(ct);
        }

        return new CommitResult(created, skipped, errors, codes);
    }

    // ================================================================= کمکی‌ها

    private static string TitleOf(string key) => Columns.FirstOrDefault(c => c.Key == key)?.Title ?? key;

    private static int? Lookup(Dictionary<string, int> dict, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = Normalize(name);
        return dict.TryGetValue(n, out var id) ? id : null;
    }

    /// <summary>محاسبهٔ سابقهٔ ماه از تاریخ استخدام (شمسی) تا امروز.</summary>
    public static int TenureFromHire(string? hireDate, string today)
    {
        var from = HrmPersianCalendar.DaySerial(hireDate);
        var to = HrmPersianCalendar.DaySerial(today);
        if (from <= 0 || to <= 0 || to < from) return 0;
        return (to - from) / 30;
    }

    /// <summary>فقط ارقام — ارقام فارسی/عربی هم به لاتین تبدیل می‌شوند.</summary>
    public static string Digits(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var sb = new StringBuilder();
        foreach (var ch in s)
        {
            if (ch >= '0' && ch <= '9') sb.Append(ch);
            else if (ch >= '۰' && ch <= '۹') sb.Append((char)('0' + (ch - '۰')));
            else if (ch >= '٠' && ch <= '٩') sb.Append((char)('0' + (ch - '٠')));
        }
        return sb.ToString();
    }

    /// <summary>تاریخ شمسی را به قالب یکسان ۱۴۰۵/۰۹/۰۱ درمی‌آورد؛ نامعتبر ⇒ null.</summary>
    public static string? NormalizeDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var d = Digits(s);
        if (d.Length != 8) return null;
        var y = int.Parse(d[..4]);
        var m = int.Parse(d.Substring(4, 2));
        var day = int.Parse(d.Substring(6, 2));
        if (y < 1300 || y > 1500) return null;
        if (m < 1 || m > 12) return null;
        var maxDay = HrmPersianCalendar.DaysInMonth(y, m);
        if (day < 1 || day > maxDay) return null;
        return $"{y}/{m:00}/{day:00}";
    }

    /// <summary>شبا را به قالب IR + ۲۴ رقم نرمال می‌کند.</summary>
    public static string? NormalizeSheba(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim().ToUpperInvariant().Replace(" ", "");
        var digits = Digits(t.Replace("IR", ""));
        if (digits.Length != 24) return null;
        return "IR" + digits;
    }

    private static string MapGender(string? v, List<string> w)
    {
        if (string.IsNullOrWhiteSpace(v)) return "مرد";
        var n = Normalize(v);
        if (n is "زن" or "خانم" or "female" or "f" or "2" or "۲") return "زن";
        if (n is "مرد" or "آقا" or "male" or "m" or "1" or "۱") return "مرد";
        w.Add($"جنسیت «{v}» شناخته نشد — مرد در نظر گرفته شد");
        return "مرد";
    }

    private static string MapMarital(string? v, List<string> w)
    {
        if (string.IsNullOrWhiteSpace(v)) return "مجرد";
        var n = Normalize(v);
        if (n is "متاهل" or "متاهله" or "married" or "m" or "1" or "۱") return "متأهل";
        if (n is "مجرد" or "single" or "s" or "2" or "۲") return "مجرد";
        w.Add($"وضعیت تأهل «{v}» شناخته نشد — مجرد در نظر گرفته شد");
        return "مجرد";
    }

    private static readonly string[] EmpTypes = ["رسمی", "پیمانی", "قراردادی", "شرکتی", "تمام‌وقت", "پاره‌وقت", "ساعتی"];

    private static string? MapEmployment(string? v, List<string> w)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var n = Normalize(v);
        foreach (var t in EmpTypes)
            if (Normalize(t) == n) return t;
        w.Add($"نوع استخدام «{v}» شناخته نشد — متن همان‌طور ذخیره می‌شود");
        return v.Trim();
    }

    private static readonly string[] EduLevels =
        ["بی‌سواد", "ابتدایی", "سیکل", "دیپلم", "کاردانی", "کارشناسی", "کارشناسی ارشد", "دکتری"];

    private static string? MapEducation(string? v, List<string> w)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var n = Normalize(v);
        foreach (var t in EduLevels)
            if (Normalize(t) == n) return t;
        // کوتاه‌نویسی رایج
        if (n.Contains("ارشد") || n.Contains("msc") || n.Contains("master")) return "کارشناسی ارشد";
        if (n.Contains("دکتر") || n.Contains("phd")) return "دکتری";
        if (n.Contains("کارشناس")) return "کارشناسی";
        if (n.Contains("کاردان")) return "کاردانی";
        if (n.Contains("دیپلم")) return "دیپلم";
        w.Add($"مدرک «{v}» شناخته نشد — متن همان‌طور ذخیره می‌شود");
        return v.Trim();
    }
}
