using System.Globalization;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Shared;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Inventory.Api.Modules.Hrm.Services;

// =====================================================================
// فاز ۴ — PDF پروندهٔ فردی (کارنامهٔ کامل پرسنلی)
// خروجی رسمی و بایگانی‌شدنی برای یک نفر: هویت، اشتغال، تحصیلات، سابقهٔ پیش از
// استخدام، بانک/بیمه، خانواده، نظام وظیفه، احکام، قراردادها، تضامین، طب کار،
// گواهی‌ها، مدارک، تاریخچهٔ رخدادها و درصد تکمیل پرونده.
// =====================================================================

/// <summary>دادهٔ خام پروندهٔ یک نفر — آماده برای چاپ.</summary>
public sealed class HrDossierPdfData
{
    public HrmEmpPerson Person { get; set; } = new();
    public HrmEmpEmployment? Employment { get; set; }
    public string? UnitName { get; set; }
    public string? PositionTitle { get; set; }
    public string? GradeTitle { get; set; }
    public string? CompanyName { get; set; }
    public HrmEmpContact? Contact { get; set; }
    public List<HrmEmpEducation> Educations { get; set; } = new();
    public List<HrmEmpExperience> Experiences { get; set; } = new();
    public List<HrmEmpBank> Banks { get; set; } = new();
    public List<HrmEmpInsurance> Insurances { get; set; } = new();
    public List<HrmEmpFamily> Families { get; set; } = new();
    public List<HrmEmpDocument> Documents { get; set; } = new();
    public List<HrmEmpDecree> Decrees { get; set; } = new();
    public List<HrmEmpContract> Contracts { get; set; } = new();
    public List<HrmEmpGuarantee> Guarantees { get; set; } = new();
    public List<HrmEmpMedicalExam> MedicalExams { get; set; } = new();
    public List<HrmEmpCertificate> Certificates { get; set; } = new();
    public List<HrmEmpStatusLog> History { get; set; } = new();
}

public static class HrDossierPdfService
{
    private const string Font = "HrDossier";
    private const string FontBold = "HrDossier-Bold";
    private static bool _fontsOk;
    private static readonly object FontLock = new();

    // ---------------- رنگ‌ها
    private static readonly string Navy = "#1e3a5f";
    private static readonly string Teal = "#0f6e64";
    private static readonly string Gray = "#5b6673";
    private static readonly string Line = "#c9d3de";
    private static readonly string SoftBg = "#f4f7fa";

    public static void EnsureFonts()
    {
        if (_fontsOk) return;
        lock (FontLock)
        {
            if (_fontsOk) return;
            try
            {
                var dir = Path.Combine(AppContext.BaseDirectory, "Resources", "fonts");
                var reg = Path.Combine(dir, "Vazirmatn-Regular.ttf");
                var bold = Path.Combine(dir, "Vazirmatn-Bold.ttf");
                if (File.Exists(reg)) QuestPDF.Drawing.FontManager.RegisterFontWithCustomName(Font, File.OpenRead(reg));
                if (File.Exists(bold)) QuestPDF.Drawing.FontManager.RegisterFontWithCustomName(FontBold, File.OpenRead(bold));
                QuestPDF.Settings.License = LicenseType.Community;
            }
            catch { }
            _fontsOk = true;
        }
    }

    // ---------------- تبدیل‌های کمکی
    private static string D(string? v) => string.IsNullOrWhiteSpace(v) ? "—" : Fa.Digits(v);
    private static string Num(decimal? v) => v == null ? "—" : Fa.Digits(v.Value.ToString("#,0", CultureInfo.InvariantCulture));
    private static string Int(int? v) => v == null ? "—" : Fa.Digits(v.Value.ToString(CultureInfo.InvariantCulture));
    private static string Yes(bool b) => b ? "دارد" : "ندارد";

    private static string Gender(byte g) => g == 1 ? "زن" : "مرد";
    private static string Marital(byte m) => m switch { 1 => "متأهل", 2 => "مطلّقه", 3 => "بیوه", _ => "مجرد" };

    private static string Mil(string? s) => (s ?? "").Trim() switch
    {
        "پایان خدمت" or "معاف" or "معافیت دائم" or "معافیت پزشکی" or "معافیت تحصیلی" or "مشمول" or "در حال خدمت" => Fa.Digits(s!.Trim()),
        "" => "—",
        var x => Fa.Digits(x)
    };

    private static string StatusColor(string? s) => (s ?? "") switch
    {
        "فعال" => "#0f6e64",
        "آزمایشی" => "#b06a00",
        "پایان همکاری" or "منتظر" => "#8a2b2b",
        _ => Gray
    };

    /// <summary>درصد تکمیل پرونده — همان ۱۰ شاخص جست‌وجوی پیشرفته.</summary>
    public static int Completeness(HrDossierPdfData d)
    {
        var p = d.Person;
        var hits = 0;
        if (p.NationalId?.Length == 10 && p.NationalId.All(char.IsDigit)) hits++;
        if (!string.IsNullOrWhiteSpace(p.PhotoDataUrl)) hits++;
        if (!string.IsNullOrWhiteSpace(p.BirthDate)) hits++;
        if (!string.IsNullOrWhiteSpace(p.EducationLevel) || d.Educations.Count > 0) hits++;
        if (d.Banks.Any(b => !string.IsNullOrWhiteSpace(b.Sheba))) hits++;
        if (d.Insurances.Any(i => !string.IsNullOrWhiteSpace(i.InsuranceNo))) hits++;
        if (p.Gender == 1 || !string.IsNullOrWhiteSpace(p.MilitaryStatus)) hits++;
        if (!string.IsNullOrWhiteSpace(d.Employment?.HireDate)) hits++;
        if (!string.IsNullOrWhiteSpace(d.Employment?.EmploymentType)) hits++;
        if (d.Documents.Count > 0) hits++;
        return hits * 10;
    }

    /// <summary>سال‌های سابقه از مجموع ماه‌ها.</summary>
    public static string TenureText(int? months)
    {
        if (months is not > 0) return "—";
        var y = months.Value / 12;
        var m = months.Value % 12;
        if (y == 0) return $"{Fa.Digits(m.ToString())} ماه";
        if (m == 0) return $"{Fa.Digits(y.ToString())} سال";
        return $"{Fa.Digits(y.ToString())} سال و {Fa.Digits(m.ToString())} ماه";
    }

    // =================================================================
    public static byte[] Build(HrDossierPdfData d, string? issuedBy = null)
    {
        EnsureFonts();
        var today = HrmPersianCalendar.Today();
        var pct = Completeness(d);

        var doc = Document.Create(c =>
        {
            c.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(26);
                page.MarginBottom(34);
                page.ContentFromRightToLeft();
                page.DefaultTextStyle(t => t.FontFamily(Font).FontSize(8.5f).FontColor("#1f2933"));

                page.Header().Element(h => Header(h, d, pct, today));
                page.Content().Element(cont => Content(cont, d));
                page.Footer().Element(f => Footer(f, d, today, issuedBy));
            });
        });
        return doc.GeneratePdf();
    }

    // ---------------- سربرگ هر صفحه
    private static void Header(IContainer c, HrDossierPdfData d, int pct, string today)
    {
        c.PaddingBottom(6).BorderBottom(1.6f).BorderColor(Navy).Row(row =>
        {
            row.RelativeItem().Column(col =>
            {
                col.Item().Text("کارنامهٔ پرسنلی").FontFamily(FontBold).FontSize(15).FontColor(Navy);
                col.Item().PaddingTop(2).Text($"{d.CompanyName ?? "—"}").FontSize(9).FontColor(Gray);
            });
            row.ConstantItem(150).Column(col =>
            {
                col.Item().AlignLeft().Text($"تاریخ صدور: {Fa.Digits(today)}").FontSize(8).FontColor(Gray);
                col.Item().AlignLeft().Text($"کد پرسنلی: {D(d.Person.PersonnelCode)}").FontSize(8).FontColor(Gray);
                col.Item().AlignLeft().PaddingTop(3)
                   .Text($"تکمیل پرونده: {Fa.Digits(pct.ToString())}٪")
                   .FontFamily(FontBold).FontSize(8.5f)
                   .FontColor(pct >= 85 ? Teal : pct >= 55 ? "#b06a00" : "#8a2b2b");
            });
        });
    }

    // ---------------- پاورقی هر صفحه
    private static void Footer(IContainer c, HrDossierPdfData d, string today, string? issuedBy)
    {
        c.PaddingTop(4).BorderTop(0.7f).BorderColor(Line).Row(row =>
        {
            row.RelativeItem().Text(t =>
            {
                t.DefaultTextStyle(x => x.FontSize(7).FontColor(Gray));
                t.Span($"این سند از سامانهٔ منابع انسانی — پروندهٔ {d.Person.FullName} ({D(d.Person.PersonnelCode)}) — تاریخ {Fa.Digits(today)}");
                if (!string.IsNullOrWhiteSpace(issuedBy)) t.Span($" · صادرکننده: {issuedBy}");
            });
            row.ConstantItem(70).AlignLeft().Text(t =>
            {
                t.DefaultTextStyle(x => x.FontSize(7).FontColor(Gray));
                t.Span("صفحهٔ ");
                t.CurrentPageNumber();
                t.Span(" از ");
                t.TotalPages();
            });
        });
    }

    // ---------------- بدنه
    private static void Content(IContainer c, HrDossierPdfData d)
    {
        var p = d.Person;
        c.PaddingTop(6).Column(col =>
        {
            col.Spacing(9);

            // ===== هویت
            col.Item().Row(row =>
            {
                if (!string.IsNullOrWhiteSpace(p.PhotoDataUrl) && TryDecodePhoto(p.PhotoDataUrl, out var bytes))
                {
                    row.ConstantItem(74).Height(88).Border(0.8f).BorderColor(Line)
                       .Image(bytes).FitArea();
                }
                else
                {
                    row.ConstantItem(74).Height(88).Border(0.8f).BorderColor(Line).Background(SoftBg)
                       .AlignCenter().AlignMiddle()
                       .Text("بدون\nعکس").FontSize(7).FontColor(Gray).AlignCenter();
                }

                row.ConstantItem(8);
                row.RelativeItem().Column(info =>
                {
                    info.Item().Row(r2 =>
                    {
                        r2.RelativeItem().Text(p.FullName).FontFamily(FontBold).FontSize(13).FontColor(Navy);
                        if (!string.IsNullOrWhiteSpace(d.Employment?.Status))
                            r2.ConstantItem(64).AlignLeft()
                              .Background(StatusColor(d.Employment.Status)).PaddingVertical(2).PaddingHorizontal(6)
                              .Text(Fa.Digits(d.Employment!.Status)).FontFamily(FontBold).FontSize(8).FontColor("#ffffff").AlignCenter();
                    });

                    info.Item().PaddingTop(4).Table(t =>
                    {
                        t.ColumnsDefinition(cd =>
                        {
                            cd.RelativeColumn(); cd.RelativeColumn();
                            cd.RelativeColumn(); cd.RelativeColumn();
                        });
                        Kv(t, "کد ملی", D(p.NationalId));
                        Kv(t, "نام پدر", D(p.FatherName));
                        Kv(t, "تاریخ تولد", D(p.BirthDate));
                        Kv(t, "محل تولد", D(p.BirthPlace));
                        Kv(t, "جنسیت", Gender(p.Gender));
                        Kv(t, "وضعیت تأهل", Marital(p.MaritalStatus));
                        Kv(t, "مدرک", D(p.EducationLevel));
                        Kv(t, "نظام وظیفه", Mil(p.MilitaryStatus));
                    });
                });
            });

            // ===== نوار آماری
            col.Item().PaddingTop(2).Row(r =>
            {
                Stat(r, "سابقهٔ کل", TenureText(d.Employment?.TenureMonths), Navy);
                Stat(r, "مدارک پرونده", Fa.Digits(d.Documents.Count.ToString()) + " فقره", Teal);
                Stat(r, "احکام", Fa.Digits(d.Decrees.Count.ToString()) + " حکم", "#4a3f8f");
                Stat(r, "قراردادها", Fa.Digits(d.Contracts.Count.ToString()) + " قرارداد", "#8a5a00");
                Stat(r, "افراد تحت تکفل", Fa.Digits(d.Families.Count.ToString()) + " نفر", "#7a2f5e");
                Stat(r, "رخدادها", Fa.Digits(d.History.Count.ToString()) + " مورد", Gray);
            });

            // ===== اشتغال جاری
            SectionTitle(col, "اطلاعات اشتغال");
            col.Item().Table(t =>
            {
                t.ColumnsDefinition(cd =>
                {
                    cd.RelativeColumn(); cd.RelativeColumn(); cd.RelativeColumn(); cd.RelativeColumn();
                });
                Kv(t, "واحد سازمانی", D(d.UnitName));
                Kv(t, "پست", D(d.PositionTitle));
                Kv(t, "رتبه/گروه", D(d.GradeTitle));
                Kv(t, "نوع استخدام", D(d.Employment?.EmploymentType));
                Kv(t, "نوع قرارداد", D(d.Employment?.ContractType));
                Kv(t, "تاریخ استخدام", D(d.Employment?.HireDate));
                Kv(t, "سابقه", TenureText(d.Employment?.TenureMonths));
                Kv(t, "حقوق پایه", Num(d.Employment?.BaseSalary) + (d.Employment?.BaseSalary != null ? " ریال" : ""));
                Kv(t, "محل خدمت", D(d.Employment?.WorkLocation));
                Kv(t, "نوع شیفت", D(d.Employment?.ShiftType));
                Kv(t, "پایان دورهٔ آزمایشی", D(d.Employment?.ProbationEnd));
                Kv(t, "تاریخ پایان", D(d.Employment?.EndDate));
            });

            // ===== تماس
            if (d.Contact != null)
            {
                SectionTitle(col, "راه‌های ارتباطی");
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd =>
                    {
                        cd.RelativeColumn(); cd.RelativeColumn(); cd.RelativeColumn(); cd.RelativeColumn();
                    });
                    Kv(t, "موبایل", D(d.Contact.Mobile));
                    Kv(t, "تلفن", D(d.Contact.Phone));
                    Kv(t, "ایمیل", string.IsNullOrWhiteSpace(d.Contact.Email) ? "—" : d.Contact.Email);
                    Kv(t, "کد پستی", D(d.Contact.PostalCode));
                    Kv(t, "شهر", D(d.Contact.City));
                    Kv(t, "آدرس", D(d.Contact.Address));
                    Kv(t, "تماس اضطراری", D(d.Contact.EmergencyName));
                    Kv(t, "نسبت", D(d.Contact.EmergencyRelation));
                });
            }

            // ===== تحصیلات
            if (d.Educations.Count > 0)
            {
                Section(col, $"تحصیلات ({Fa.Digits(d.Educations.Count.ToString())} ردیف)", box => G(box,
                    new[] { "مدرک", "رشته", "مؤسسه", "سال شروع", "سال پایان", "معدل", "مدرک اصلی" },
                    new[] { 2.0f, 3.0f, 4.0f, 1.5f, 1.5f, 1.2f, 1.4f },
                    d.Educations.Select(x => new[]
                    {
                        D(x.DegreeLevel), D(x.Field), D(x.Institution),
                        Int(x.StartYear), Int(x.EndYear), Num(x.Gpa), x.IsMain ? "بله" : "—"
                    }).ToList()));
            }

            // ===== سابقهٔ پیش از استخدام
            if (d.Experiences.Count > 0)
            {
                Section(col, $"سابقهٔ کار پیش از استخدام ({Fa.Digits(d.Experiences.Count.ToString())} ردیف)", box => G(box,
                    new[] { "شرکت", "عنوان شغلی", "از", "تا", "مدت (ماه)", "آخرین حقوق", "تأیید" },
                    new[] { 3.2f, 3.2f, 1.5f, 1.5f, 1.6f, 2.0f, 1.2f },
                    d.Experiences.Select(x => new[]
                    {
                        D(x.CompanyName), D(x.JobTitle), D(x.FromDate), D(x.ToDate),
                        Int(x.Months), Num(x.LastSalary), x.IsVerified ? "بله" : "—"
                    }).ToList()));
            }

            // ===== بانک و بیمه
            if (d.Banks.Count > 0 || d.Insurances.Count > 0)
            {
                Section(col, "بانک و بیمه", box =>
                {
                    if (d.Banks.Count > 0)
                        G(box, new[] { "بانک", "شماره شبا", "شماره حساب", "شعبه", "نوع", "اصلی" },
                            new[] { 2.6f, 4.6f, 3.0f, 2.4f, 1.8f, 1.0f },
                            d.Banks.Select(x => new[]
                            {
                                D(x.BankName), Ltr(x.Sheba), Ltr(x.AccountNo), D(x.BranchName), D(x.AccountType),
                                x.IsPrimary ? "بله" : "—"
                            }).ToList());

                    if (d.Insurances.Count > 0)
                    {
                        G(box, new[] { "نوع بیمه", "شمارهٔ بیمه", "تاریخ شروع", "سابقهٔ منتقل‌شده", "معاف", "نرخ پوشش" },
                            new[] { 2.6f, 2.8f, 2.0f, 2.6f, 1.0f, 1.6f },
                            d.Insurances.Select(x => new[]
                            {
                                D(x.InsuranceType), Ltr(x.InsuranceNo), D(x.StartDate),
                                TenureText(x.RecordMonths), x.IsExempt ? "بله" : "—",
                                x.CoverageRate == null ? "—" : Fa.Digits(x.CoverageRate.Value.ToString("0.#")) + "٪"
                            }).ToList());
                    }
                });
            }

            // ===== خانواده
            if (d.Families.Count > 0)
            {
                Section(col, $"افراد تحت تکفل ({Fa.Digits(d.Families.Count.ToString())} نفر)", box => G(box,
                    new[] { "نام", "نسبت", "تاریخ تولد", "کد ملی", "تحت تکفل", "بیمه" },
                    new[] { 3.4f, 2.0f, 2.0f, 2.6f, 1.4f, 1.4f },
                    d.Families.Select(x => new[]
                    {
                        D(x.FullName), D(x.Relation), D(x.BirthDate), Ltr(x.NationalId),
                        x.IsDependent ? "بله" : "—", x.IsInsuranceCovered ? "بله" : "—"
                    }).ToList()));
            }

            // ===== احکام
            if (d.Decrees.Count > 0)
            {
                Section(col, $"احکام کارگزینی ({Fa.Digits(d.Decrees.Count.ToString())} ردیف)", box => G(box,
                    new[] { "شمارهٔ حکم", "نوع", "تاریخ صدور", "تاریخ اجرا", "وضعیت", "حقوق پایه", "جمع کل" },
                    new[] { 2.2f, 2.4f, 1.8f, 1.8f, 1.6f, 2.2f, 2.2f },
                    d.Decrees.Take(12).Select(x => new[]
                    {
                        Ltr(x.DecreeNo), D(x.DecreeType), D(x.IssueDate), D(x.EffectiveDate),
                        D(x.Status), Num(x.BaseSalary), Num(x.TotalGross)
                    }).ToList()));
                if (d.Decrees.Count > 12)
                    col.Item().PaddingTop(2).Text($"و {Fa.Digits((d.Decrees.Count - 12).ToString())} حکم دیگر…")
                       .FontSize(7).FontColor(Gray);
            }

            // ===== قراردادها
            if (d.Contracts.Count > 0)
            {
                Section(col, $"قراردادها ({Fa.Digits(d.Contracts.Count.ToString())} ردیف)", box => G(box,
                    new[] { "شماره", "نوع", "از", "تا", "مبلغ ماهانه", "ساعت", "وضعیت", "امضا" },
                    new[] { 2.0f, 1.8f, 1.6f, 1.6f, 2.2f, 1.2f, 1.6f, 1.0f },
                    d.Contracts.Take(10).Select(x => new[]
                    {
                        Ltr(x.ContractNo), D(x.ContractType), D(x.StartDate), D(x.EndDate),
                        Num(x.MonthlyGross), Int(x.WorkHoursPerWeek), D(x.Status),
                        x.SignedByEmployee ? "بله" : "—"
                    }).ToList()));
            }

            // ===== تضامین
            if (d.Guarantees.Count > 0)
            {
                Section(col, $"تضامین و وثایق ({Fa.Digits(d.Guarantees.Count.ToString())} ردیف)", box => G(box,
                    new[] { "نوع", "شمارهٔ سری", "مبلغ", "تاریخ دریافت", "سررسید", "ضامن", "وضعیت" },
                    new[] { 1.8f, 2.2f, 2.4f, 2.0f, 2.0f, 2.6f, 1.8f },
                    d.Guarantees.Select(x => new[]
                    {
                        D(x.Kind), Ltr(x.SerialNo), Num(x.AmountRial), D(x.ReceiveDate),
                        D(x.DueDate), D(x.GuarantorName), D(x.Status)
                    }).ToList()));
            }

            // ===== طب کار
            if (d.MedicalExams.Count > 0)
            {
                Section(col, $"طب کار و معاینات ({Fa.Digits(d.MedicalExams.Count.ToString())} ردیف)", box => G(box,
                    new[] { "نوع", "تاریخ", "نوبت بعدی", "مرکز", "پزشک", "نتیجه" },
                    new[] { 2.4f, 1.8f, 1.8f, 3.0f, 2.4f, 1.8f },
                    d.MedicalExams.Select(x => new[]
                    {
                        D(x.ExamType), D(x.ExamDate), D(x.NextDueDate), D(x.CenterName),
                        D(x.DoctorName), D(x.Result)
                    }).ToList()));
            }

            // ===== گواهی‌ها
            if (d.Certificates.Count > 0)
            {
                Section(col, $"گواهی‌ها و مکاتبات ({Fa.Digits(d.Certificates.Count.ToString())} ردیف)", box => G(box,
                    new[] { "شماره", "نوع گواهی", "گیرنده", "تاریخ صدور", "اعتبار تا", "وضعیت" },
                    new[] { 2.2f, 3.2f, 3.4f, 1.8f, 1.8f, 1.6f },
                    d.Certificates.Take(10).Select(x => new[]
                    {
                        Ltr(x.LetterNo), D(x.CertType), D(x.RecipientName), D(x.IssueDate),
                        D(x.ValidUntil), D(x.Status)
                    }).ToList()));
            }

            // ===== مدارک
            if (d.Documents.Count > 0)
            {
                Section(col, $"مدارک پرونده ({Fa.Digits(d.Documents.Count.ToString())} فقره)", box => G(box,
                    new[] { "نوع", "عنوان", "شماره", "تاریخ صدور", "انقضا", "بررسی‌شده" },
                    new[] { 2.2f, 4.0f, 2.2f, 1.8f, 1.8f, 1.6f },
                    d.Documents.Select(x => new[]
                    {
                        D(x.DocType), D(x.Title), Ltr(x.DocNo), D(x.IssueDate), D(x.ExpireDate),
                        x.IsVerified ? "بله" : "—"
                    }).ToList()));
            }

            // ===== تاریخچه
            if (d.History.Count > 0)
            {
                Section(col, $"تاریخچهٔ رخدادها ({Fa.Digits(d.History.Count.ToString())} ردیف)", box => G(box,
                    new[] { "تاریخ", "رخداد", "از وضعیت", "به وضعیت", "توضیح" },
                    new[] { 1.8f, 2.4f, 1.8f, 1.8f, 5.0f },
                    d.History.Take(20).Select(x => new[]
                    {
                        D(x.ActionDate), D(x.ActionKind), D(x.FromStatus), D(x.ToStatus), D(x.Note)
                    }).ToList()));
            }

            // ===== امضاها
            col.Item().PaddingTop(14).EnsureSpace(58).Row(row =>
            {
                foreach (var label in new[] { "مهر و امضای کارگزینی", "امضای مدیر منابع انسانی", "امضای پرسنل" })
                {
                    row.RelativeItem().Column(c2 =>
                    {
                        c2.Item().Text(label).FontSize(7.5f).FontColor(Gray);
                        c2.Item().PaddingTop(22).LineHorizontal(0.7f).LineColor(Line);
                    });
                    row.ConstantItem(10);
                }
            });
        });
    }

    // ---------------- اجزای کوچک
    private static void Stat(RowDescriptor r, string label, string value, string color)
    {
        r.RelativeItem().PaddingHorizontal(1.5f).Background(SoftBg).BorderTop(2.2f).BorderColor(color)
            .PaddingVertical(4).PaddingHorizontal(4).Column(c =>
            {
                c.Item().Text(label).FontSize(6.6f).FontColor(Gray);
                c.Item().PaddingTop(1).Text(value).FontFamily(FontBold).FontSize(9).FontColor(color);
            });
    }

    private static void SectionTitle(ColumnDescriptor col, string text)
    {
        col.Item().PaddingTop(3).Row(r =>
        {
            r.ConstantItem(3).Background(Teal).Height(12);
            r.ConstantItem(4);
            r.RelativeItem().AlignMiddle().Text(Fa.Digits(text)).FontFamily(FontBold).FontSize(9.5f).FontColor(Navy);
        });
    }

    /// <summary>
    /// یک بخش کامل (عنوان + محتوا) به‌صورت اتمیک — اگر جای کافی در انتهای صفحه نباشد
    /// کل بخش به صفحهٔ بعد می‌رود و عنوان از جدولش جدا نمی‌شود.
    /// </summary>
    private static void Section(ColumnDescriptor col, string title, Action<ColumnDescriptor> body, float minSpace = 96)
    {
        col.Item().EnsureSpace(minSpace).Column(sec =>
        {
            SectionTitle(sec, title);
            body(sec);
        });
    }

    /// <summary>درج یک جدول داخل ستون بخش.</summary>
    private static void G(ColumnDescriptor col, string[] heads, float[] widths, List<string[]> rows)
        => col.Item().PaddingTop(2).Element(e => Grid(e, heads, widths, rows));

    private static void Kv(TableDescriptor t, string label, string value)
    {
        t.Cell().BorderBottom(0.5f).BorderColor(Line).PaddingVertical(2.2f).PaddingHorizontal(3)
            .Text(label).FontSize(7.2f).FontColor(Gray);
        t.Cell().BorderBottom(0.5f).BorderColor(Line).PaddingVertical(2.2f).PaddingHorizontal(3)
            .Text(value).FontSize(8.2f);
    }

    private static IContainer Grid(IContainer c, string[] heads, float[] widths, List<string[]> rows)
    {
        c.Table(t =>
        {
            t.ColumnsDefinition(cd =>
            {
                foreach (var w in widths) cd.RelativeColumn(w);
            });

            t.Header(h =>
            {
                foreach (var head in heads)
                    h.Cell().Background(Navy).PaddingVertical(3).PaddingHorizontal(3)
                        .Text(head).FontFamily(FontBold).FontSize(7.4f).FontColor("#ffffff").AlignCenter();
            });

            var i = 0;
            foreach (var row in rows)
            {
                var bg = (i++ % 2 == 0) ? "#ffffff" : SoftBg;
                foreach (var cell in row)
                    t.Cell().Background(bg).BorderBottom(0.4f).BorderColor(Line)
                        .PaddingVertical(2.2f).PaddingHorizontal(3)
                        .Text(cell).FontSize(7.8f);
            }
        });
        return c;
    }

    /// <summary>متن لاتین (شبا، شمارهٔ حساب، کد ملی) — راست‌به‌چپ نشود.</summary>
    private static string Ltr(string? v)
        => string.IsNullOrWhiteSpace(v) ? "—" : Fa.Digits(v.Trim());

    private static bool TryDecodePhoto(string dataUrl, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        try
        {
            var idx = dataUrl.IndexOf("base64,", StringComparison.Ordinal);
            var raw = idx >= 0 ? dataUrl[(idx + 7)..] : dataUrl;
            bytes = Convert.FromBase64String(raw);
            return bytes.Length > 32;
        }
        catch { return false; }
    }
}
