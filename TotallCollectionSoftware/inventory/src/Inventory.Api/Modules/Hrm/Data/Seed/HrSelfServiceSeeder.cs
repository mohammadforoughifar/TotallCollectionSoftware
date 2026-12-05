using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// بذر فاز ۱۰ — حساب خودخدمتی کارمند، نشست ورود، نوع درخواست، درخواست و
/// گردش تأیید، اعلان، مدرک، بازدید فیش (از فیش‌های فاز ۴)، تغییر اطلاعات
/// (که پس از تأیید در پروندهٔ فاز ۲ اعمال می‌شود) و راهنمای کاربر.
/// ایدمپوتنت: با وجود حساب‌ها از درج دوباره جلوگیری می‌شود.
/// </summary>
public static class HrSelfServiceSeeder
{
    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (await db.HrmSspAccounts.AnyAsync(ct)) return;

        var today = HrSelfServiceEngine.Today;
        var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

        var persons = await db.HrmEmpPersons.OrderBy(p => p.Id).Take(24).ToListAsync(ct);
        if (persons.Count == 0) return;

        var contacts = await db.HrmEmpContacts.AsNoTracking().ToListAsync(ct);
        var employments = await db.HrmEmpEmployments.AsNoTracking().ToListAsync(ct);

        // ---------- ۱) نوع درخواست‌ها ----------
        var types = new (string Code, string Title, string Cat, int Sla, bool Doc, string Chain, string Desc)[]
        {
            ("SSP-LV-01", "مرخصی استحقاقی", "حضور", 3, false, "سرپرست مستقیم، مدیر منابع انسانی",
                "ثبت درخواست مرخصی از ماندهٔ فاز ۳ و ارسال به سرپرست"),
            ("SSP-LV-02", "مرخصی استعلاجی", "حضور", 2, true, "سرپرست مستقیم، کارشناس حضور",
                "نیازمند گواهی پزشکی پیوست"),
            ("SSP-LV-03", "مرخصی بدون حقوق", "حضور", 5, true, "سرپرست مستقیم، مدیر منابع انسانی",
                "تأثیر مستقیم بر کارکرد و حقوق ماه"),
            ("SSP-PAY-01", "دریافت فیش حقوقی", "حقوق", 1, false, "",
                "مشاهده و دانلود فیش از جدول فاز ۴"),
            ("SSP-PAY-02", "اعتراض به فیش حقوقی", "حقوق", 7, false, "کارشناس حقوق و دستمزد، مدیر منابع انسانی",
                "ثبت مغایرت و ارجاع به کارشناس حقوق"),
            ("SSP-DOC-01", "گواهی اشتغال به کار", "هویتی", 2, false, "کارشناس منابع انسانی",
                "صدور گواهی با مهر سازمان برای ارائه به مراجع"),
            ("SSP-DOC-02", "گواهی سابقه و حقوق", "هویتی", 3, false, "کارشناس منابع انسانی",
                "گواهی میزان حقوق برای بانک یا سفارت"),
            ("SSP-ID-01", "تغییر شماره تماس یا ایمیل", "هویتی", 2, false, "کارشناس منابع انسانی",
                "پس از تأیید در پروندهٔ پرسنلی فاز ۲ اعمال می‌شود"),
            ("SSP-ID-02", "تغییر شماره حساب یا شبا", "هویتی", 4, true, "کارشناس منابع انسانی، مدیر مالی",
                "نیازمند تصویر کارت بانکی، اثر مستقیم در واریز حقوق"),
            ("SSP-TRN-01", "ثبت‌نام در دورهٔ آموزشی", "آموزش", 3, false, "کارشناس آموزش",
                "اتصال به دوره‌های فاز ۶ و کنترل ظرفیت"),
            ("SSP-WEL-01", "درخواست خدمات رفاهی", "رفاه", 5, false, "کارشناس رفاه، مدیر منابع انسانی",
                "اتصال به اقلام و سهمیهٔ فاز ۷"),
            ("SSP-FIN-01", "درخواست وام یا پیش‌پرداخت", "حقوق", 10, true, "مدیر منابع انسانی، مدیر مالی",
                "پس از تأیید به اقساط فاز ۴ اضافه می‌شود")
        };

        foreach (var t in types)
        {
            db.HrmSspRequestTypes.Add(new HrmSspRequestType
            {
                Code = t.Code,
                Title = t.Title,
                Category = t.Cat,
                SlaDays = t.Sla,
                NeedsAttachment = t.Doc,
                ApprovalChain = t.Chain,
                IsActive = true,
                Description = t.Desc
            });
        }
        await db.SaveChangesAsync(ct);

        var typeRows = await db.HrmSspRequestTypes.AsNoTracking().ToListAsync(ct);

        // ---------- ۲) حساب‌های خودخدمتی ----------
        for (var i = 0; i < persons.Count; i++)
        {
            var p = persons[i];
            var contact = contacts.FirstOrDefault(c => c.PersonId == p.Id);
            var locked = i == 19;    // یک حساب قفل‌شده برای نمایش حالت خطا
            db.HrmSspAccounts.Add(new HrmSspAccount
            {
                Code = $"SSP-{p.PersonnelCode.Replace("HR-", "")}",
                PersonId = p.Id,
                PersonnelCode = p.PersonnelCode,
                LoginName = p.PersonnelCode,
                AuthMethod = i % 4 == 0 ? "رمز ثابت" : "OTP",
                MobileMasked = HrSelfServiceEngine.MaskMobile(contact?.Mobile),
                Status = locked ? "قفل‌شده" : (i == 23 ? "غیرفعال" : "فعال"),
                FailedCount = locked ? 5 : 0,
                LastLoginAt = i % 8 == 5 ? null : $"1405/09/0{1 + i % 5} 08:{10 + (i * 7) % 45:00}",
                CreatedAt = stamp,
                Note = locked ? "پنج بار رمز اشتباه — نیازمند بازنشانی توسط مدیر سامانه"
                     : (i == 23 ? "کارمند در مرخصی طولانی مدت" : null)
            });
        }
        await db.SaveChangesAsync(ct);

        var accounts = await db.HrmSspAccounts.AsNoTracking().OrderBy(a => a.Id).ToListAsync(ct);

        // ---------- ۳) نشست‌های ورود ----------
        var devices = new[] { "موبایل", "رایانهٔ اداری", "تبلت" };
        var failures = new[] { "رمز یک‌بارمصرف اشتباه", "کد منقضی‌شده", "حساب قفل‌شده" };
        for (var i = 0; i < 30; i++)
        {
            var acc = accounts[i % accounts.Count];
            var failed = i % 9 == 7;
            db.HrmSspSessions.Add(new HrmSspSession
            {
                AccountId = acc.Id,
                Token = HrSelfServiceEngine.NewToken(),
                StartedAt = $"1405/09/0{1 + i % 5} {8 + i % 10:00}:{(i * 3) % 60:00}",
                EndedAt = failed ? null : $"1405/09/0{1 + i % 5} {9 + i % 10:00}:{(i * 3 + 18) % 60:00}",
                Minutes = failed ? 0 : 18 + i % 12,
                Device = devices[i % 3],
                Ip = $"10.20.{i % 8}.{20 + i * 3 % 200}",
                Result = failed ? "ناموفق" : "موفق",
                Reason = failed ? failures[i % 3] : null
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۴) درخواست‌ها ----------
        var reqs = new (int P, string Type, string Subject, int Back, string Status, decimal Amount)[]
        {
            (0, "SSP-LV-01", "مرخصی سه روزه — سفر خانوادگی", 12, "تأییدشده", 0),
            (1, "SSP-PAY-01", "دریافت فیش حقوقی شهریور ۱۴۰۵", 1, "تأییدشده", 0),
            (2, "SSP-DOC-01", "گواهی اشتغال برای بانک", 8, "تأییدشده", 0),
            (3, "SSP-LV-02", "مرخصی استعلاجی دو روزه", 5, "تأییدشده", 0),
            (4, "SSP-ID-01", "به‌روزرسانی شماره موبایل", 15, "تأییدشده", 0),
            (5, "SSP-TRN-01", "ثبت‌نام دورهٔ اکسل پیشرفته", 9, "تأییدشده", 0),
            (6, "SSP-WEL-01", "درخواست سبد کالای مهر", 20, "تأییدشده", 4_500_000),
            (7, "SSP-FIN-01", "درخواست پیش‌پرداخت حقوق", 18, "تأییدشده", 120_000_000),
            (8, "SSP-PAY-02", "اعتراض به کسر بیمه", 11, "تأییدشده", 0),
            (9, "SSP-LV-01", "مرخصی یک روزه", 30, "تأییدشده", 0),
            (10, "SSP-DOC-02", "گواهی حقوق برای سفارت", 22, "تأییدشده", 0),
            (11, "SSP-ID-02", "تغییر شماره شبا", 25, "تأییدشده", 0),
            (12, "SSP-LV-01", "مرخصی پنج روزه — نوروز", 4, "در حال تأیید", 0),
            (13, "SSP-LV-02", "مرخصی استعلاجی (گواهی پیوست شد)", 3, "در حال تأیید", 0),
            (14, "SSP-FIN-01", "درخواست وام ضروری", 6, "در حال تأیید", 250_000_000),
            (15, "SSP-WEL-01", "درخواست بلیت سفر", 7, "در حال تأیید", 8_200_000),
            (16, "SSP-ID-01", "اصلاح نام خانوادگی", 10, "در حال تأیید", 0),
            (17, "SSP-PAY-02", "اعتراض به اضافه‌کاری محاسبه‌نشده", 5, "در حال تأیید", 0),
            (18, "SSP-LV-03", "مرخصی بدون حقوق یک هفته", 2, "در انتظار", 0),
            (19, "SSP-DOC-01", "گواهی اشتغال برای ویزا", 2, "در انتظار", 0),
            (20, "SSP-TRN-01", "ثبت‌نام دورهٔ ایمنی کار", 1, "در انتظار", 0),
            (21, "SSP-ID-02", "تغییر حساب واریز حقوق", 1, "در انتظار", 0),
            (22, "SSP-WEL-01", "درخواست کمک‌هزینهٔ درمان", 3, "در انتظار", 12_000_000),
            (23, "SSP-FIN-01", "درخواست مساعده", 12, "در انتظار", 60_000_000),
            (24, "SSP-PAY-01", "دریافت فیش مرداد", 40, "در انتظار", 0),
            (25, "SSP-LV-01", "مرخصی دو روزه", 14, "ردشده", 0),
            (26, "SSP-FIN-01", "درخواست وام دوم", 16, "ردشده", 300_000_000),
            (27, "SSP-ID-02", "تغییر شبا بدون مدرک", 9, "ردشده", 0),
            (28, "SSP-WEL-01", "درخواست سبد کالا (سهمیه مصرف‌شده)", 21, "ردشده", 4_500_000),
            (29, "SSP-TRN-01", "ثبت‌نام دورهٔ پرظرفیت", 13, "ردشده", 0),
            (30, "SSP-LV-01", "مرخصی هفت‌روزه", 8, "لغو", 0),
            (31, "SSP-DOC-02", "گواهی حقوق (لغو توسط کارمند)", 6, "لغو", 0),
            (32, "SSP-PAY-02", "اعتراض به مالیات", 19, "لغو", 0),
            (33, "SSP-LV-02", "مرخصی استعلاجی (لغو شد)", 11, "لغو", 0),
            (34, "SSP-WEL-01", "درخواست تعمیر خودرو", 17, "لغو", 0),
            (35, "SSP-LV-01", "مرخصی استحقاقی دو روزه", 45, "تأییدشده", 0),
            (36, "SSP-DOC-01", "گواهی اشتغال برای تسهیلات", 33, "تأییدشده", 0),
            (37, "SSP-PAY-01", "دریافت فیش مرداد", 35, "تأییدشده", 0),
            (38, "SSP-TRN-01", "ثبت‌نام دورهٔ مدیریت پروژه", 27, "تأییدشده", 0),
            (39, "SSP-ID-01", "اصلاح آدرس محل سکونت", 28, "در حال تأیید", 0)
        };

        var approvers = new[] { "سرپرست واحد", "مدیر منابع انسانی", "کارشناس منابع انسانی", "مدیر مالی" };
        var reqNo = 1;

        foreach (var r in reqs)
        {
            var person = persons[r.P % persons.Count];
            var type = typeRows.Find(t => t.Code == r.Type) ?? typeRows[0];
            var roles = HrSelfServiceEngine.ApprovalRoles(type.ApprovalChain);
            var totalSteps = Math.Max(1, roles.Count);
            var submit = HrSelfServiceEngine.AddDays(today, -r.Back);
            var due = HrSelfServiceEngine.AddDays(submit, type.SlaDays);
            var closed = HrSelfServiceEngine.IsClosed(r.Status);

            var request = new HrmSspRequest
            {
                Code = $"SSP-RQ-1405-{reqNo:000}",
                PersonId = person.Id,
                TypeCode = type.Code,
                Subject = r.Subject,
                Detail = $"{type.Description} — کارمند: {person.FirstName} {person.LastName} ({person.PersonnelCode})",
                SubmitDate = submit,
                DueDate = due,
                CloseDate = closed ? HrSelfServiceEngine.AddDays(submit, Math.Max(1, type.SlaDays - 1)) : null,
                Status = r.Status,
                CurrentStep = r.Status switch
                {
                    "تأییدشده" => totalSteps,
                    "در حال تأیید" => Math.Min(1, totalSteps),
                    "ردشده" => 1,
                    _ => 0
                },
                TotalSteps = totalSteps,
                DecidedBy = closed && r.Status == "تأییدشده" ? approvers[Math.Min(1, approvers.Length - 1)] : null,
                DecisionNote = r.Status switch
                {
                    "ردشده" => "مدارک ناقص یا سهمیه تکمیل است — درخواست جدید ثبت شود.",
                    "تأییدشده" => "تأیید شد و در سیستم ثبت گردید.",
                    _ => null
                },
                Amount = r.Amount
            };
            db.HrmSspRequests.Add(request);
            await db.SaveChangesAsync(ct);

            for (var s = 0; s < totalSteps; s++)
            {
                var status = "در انتظار";
                string? acted = null;
                string? comment = null;

                if (r.Status == "تأییدشده")
                {
                    status = "تأییدشده";
                    acted = HrSelfServiceEngine.AddDays(submit, s + 1) + " 09:" + (10 + s * 7 % 45).ToString("00");
                    comment = "تأیید مرحله " + (s + 1) + " ثبت شد.";
                }
                else if (r.Status == "در حال تأیید")
                {
                    if (s == 0) { status = "تأییدشده"; acted = submit + " 10:20"; comment = "تأیید سرپرست."; }
                }
                else if (r.Status == "ردشده" && s == 0)
                {
                    status = "ردشده";
                    acted = HrSelfServiceEngine.AddDays(submit, 2) + " 11:05";
                    comment = "شرایط درخواست احراز نشد.";
                }

                db.HrmSspRequestSteps.Add(new HrmSspRequestStep
                {
                    RequestId = request.Id,
                    StepNo = s + 1,
                    Role = roles.Count == 0 ? "ثبت خودکار (بدون تأیید)" : roles[Math.Min(s, roles.Count - 1)],
                    Approver = status == "در انتظار" ? null : approvers[Math.Min(s, approvers.Length - 1)],
                    Status = roles.Count == 0 ? "تأییدشده" : status,
                    ActedAt = acted,
                    Comment = comment
                });
            }

            reqNo++;
        }
        await db.SaveChangesAsync(ct);

        var requestRows = await db.HrmSspRequests.AsNoTracking().OrderBy(r => r.Id).ToListAsync(ct);

        // ---------- ۵) اعلان‌ها ----------
        for (var i = 0; i < requestRows.Count; i++)
        {
            var r = requestRows[i];
            var type = typeRows.Find(t => t.Code == r.TypeCode);
            string title, kind;
            if (r.Status == "تأییدشده") { title = $"درخواست {type?.Title} تأیید شد"; kind = "درخواست"; }
            else if (r.Status == "ردشده") { title = $"درخواست {type?.Title} رد شد"; kind = "درخواست"; }
            else if (r.Status == "در حال تأیید") { title = $"درخواست {type?.Title} در حال تأیید است"; kind = "درخواست"; }
            else { title = $"درخواست {type?.Title} ثبت شد و در انتظار پاسخ است"; kind = "درخواست"; }

            db.HrmSspNotifications.Add(new HrmSspNotification
            {
                PersonId = r.PersonId,
                Kind = kind,
                Title = title,
                Body = r.DecisionNote ?? "پیگیری وضعیت از صفحهٔ درخواست‌های من.",
                IsRead = i % 3 != 0,
                CreatedAt = r.SubmitDate + " 09:30",
                Link = "/hrm/self-service"
            });
        }

        // اعلان‌های سیستمی حقوق، آموزش و رفاه
        for (var i = 0; i < 8; i++)
        {
            var p = persons[(i * 3) % persons.Count];
            db.HrmSspNotifications.Add(new HrmSspNotification
            {
                PersonId = p.Id,
                Kind = i % 3 == 0 ? "حقوق" : (i % 3 == 1 ? "آموزش" : "رفاه"),
                Title = i % 3 == 0 ? "فیش حقوقی شهریور ۱۴۰۵ آماده است"
                      : (i % 3 == 1 ? "دورهٔ آموزشی جدید برای شما پیشنهاد شد" : "سهمیهٔ رفاهی ماه جدید فعال شد"),
                Body = "برای مشاهده به بخش مربوطه در خودخدمتی مراجعه کنید.",
                IsRead = i % 2 == 0,
                CreatedAt = $"1405/09/0{1 + i % 5} 08:00",
                Link = "/hrm/self-service"
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۶) مدارک پیوست ----------
        var docKinds = new (string Kind, string Ext)[]
        {
            ("گواهی پزشکی", "pdf"), ("سند بانکی", "jpg"), ("مدرک تحصیلی", "pdf"), ("گواهی اشتغال", "pdf")
        };
        var withDoc = requestRows.Where(r => typeRows.Find(t => t.Code == r.TypeCode)?.NeedsAttachment == true).ToList();
        for (var i = 0; i < 18; i++)
        {
            var src = withDoc.Count > 0 ? withDoc[i % withDoc.Count] : requestRows[i % requestRows.Count];
            var dk = docKinds[i % docKinds.Length];
            db.HrmSspDocuments.Add(new HrmSspDocument
            {
                PersonId = src.PersonId,
                RequestId = src.Id,
                Kind = dk.Kind,
                FileName = $"SSP-{src.Code}-{(i + 1):00}.{dk.Ext}",
                Extension = dk.Ext,
                SizeKb = 120 + (i * 37) % 900,
                UploadedAt = src.SubmitDate + " 09:05",
                Status = i % 7 == 5 ? "مردود" : (i % 4 == 0 ? "تأییدشده" : "ثبت‌شده"),
                Note = i % 7 == 5 ? "تصویر ناخوانا — ارسال مجدد لازم است" : null
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۷) بازدید فیش حقوقی (پل به فاز ۴) ----------
        var payslips = await db.HrmPayPayslips.AsNoTracking()
            .Where(p => p.Year == 1405).OrderByDescending(p => p.MonthNo).Take(48).ToListAsync(ct);

        for (var i = 0; i < payslips.Count && i < 40; i++)
        {
            var ps = payslips[i];
            db.HrmSspPayslipViews.Add(new HrmSspPayslipView
            {
                PersonId = ps.PersonId,
                PayslipId = ps.Id,
                Year = ps.Year,
                MonthNo = ps.MonthNo,
                ViewedAt = $"1405/09/0{1 + i % 5} 1{i % 9}:{(i * 7) % 60:00}",
                Downloaded = i % 3 == 0,
                Ip = $"10.20.{i % 8}.{30 + i * 2 % 190}",
                Device = devices[i % 3]
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۸) درخواست تغییر اطلاعات (تأییدشده‌ها در فاز ۲ اعمال می‌شوند) ----------
        var changes = new (int P, string Field, string Title, string NewValue, string Status)[]
        {
            (4, "Mobile", "موبایل", "09123334455", "تأییدشده"),
            (16, "Email", "ایمیل", "updated.user@company.local", "تأییدشده"),
            (7, "Address", "نشانی", "تهران، سعادت‌آباد، خیابان ۱۲، پلاک ۴", "تأییدشده"),
            (11, "BankAccount", "شبا", "IR620170000000123456789012", "تأییدشده"),
            (20, "Mobile", "موبایل", "09357778899", "در انتظار"),
            (3, "Email", "ایمیل", "sahar.new@company.local", "در انتظار"),
            (9, "Address", "نشانی", "اصفهان، خیابان توحید، پلاک ۹", "در انتظار"),
            (14, "BankAccount", "شبا", "IR000000000000000000000000", "ردشده")
        };

        var changeNo = 1;
        foreach (var c in changes)
        {
            var person = persons[c.P % persons.Count];
            var contact = contacts.FirstOrDefault(x => x.PersonId == person.Id);
            var oldValue = c.Field switch
            {
                "Mobile" => contact?.Mobile ?? "—",
                "Email" => contact?.Email ?? person.Email ?? "—",
                "Address" => contact?.Address ?? "—",
                _ => "IR" + new string('*', 22)
            };

            var row = new HrmSspProfileChange
            {
                Code = $"SSP-CH-1405-{changeNo:00}",
                PersonId = person.Id,
                Field = c.Field,
                FieldTitle = c.Title,
                OldValue = c.Field == "BankAccount" ? HrSelfServiceEngine.MaskIban(oldValue) : oldValue,
                NewValue = c.Field == "BankAccount" ? HrSelfServiceEngine.MaskIban(c.NewValue) : c.NewValue,
                SubmitDate = HrSelfServiceEngine.AddDays(today, -(3 + changeNo * 2)),
                Status = c.Status,
                Reviewer = c.Status == "در انتظار" ? null : "کارشناس منابع انسانی",
                Note = c.Status == "ردشده" ? "شماره شبا با نام صاحب حساب مطابقت ندارد." : null,
                AppliedAt = c.Status == "تأییدشده" ? HrSelfServiceEngine.AddDays(today, -(2 + changeNo)) + " 10:15" : null
            };
            db.HrmSspProfileChanges.Add(row);
            changeNo++;
        }
        await db.SaveChangesAsync(ct);

        // اعمال تغییرهای تأییدشده روی پروندهٔ پرسنلی فاز ۲
        var approved = await db.HrmSspProfileChanges.AsNoTracking()
            .Where(c => c.Status == "تأییدشده").ToListAsync(ct);

        foreach (var ch in approved)
        {
            var person = await db.HrmEmpPersons.FirstOrDefaultAsync(p => p.Id == ch.PersonId, ct);
            if (person == null) continue;

            if (ch.Field == "Email" && !string.IsNullOrWhiteSpace(ch.NewValue))
                person.Email = ch.NewValue;

            if (ch.Field is "Mobile" or "Address")
            {
                var contact = await db.HrmEmpContacts.FirstOrDefaultAsync(c => c.PersonId == ch.PersonId, ct);
                if (contact != null)
                {
                    if (ch.Field == "Mobile") contact.Mobile = ch.NewValue;
                    else contact.Address = ch.NewValue;
                }
                else
                {
                    db.HrmEmpContacts.Add(new HrmEmpContact
                    {
                        PersonId = ch.PersonId,
                        Mobile = ch.Field == "Mobile" ? ch.NewValue : "",
                        Address = ch.Field == "Address" ? ch.NewValue : ""
                    });
                }
            }
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۹) راهنمای کاربر ----------
        var helps = new (string Code, string Cat, string Title, string Body)[]
        {
            ("HLP-01", "ورود", "چگونه وارد سامانهٔ خودخدمتی شوم؟",
                "با کد پرسنلی و کد یک‌بارمصرف پیامک‌شده وارد شوید. کد تا ۲ دقیقه اعتبار دارد و هر بار فقط یک بار قابل استفاده است."),
            ("HLP-02", "ورود", "کد یک‌بارمصرف را دریافت نکردم",
                "شمارهٔ موبایل ثبت‌شده در پرونده را بررسی کنید؛ در صورت تغییر، ابتدا درخواست «تغییر شماره تماس» ثبت دهید."),
            ("HLP-03", "امنیت", "حساب من چرا قفل شد؟",
                "پس از پنج ورود ناموفق، حساب به‌طور خودکار قفل می‌شود. برای بازنشانی با مدیر سامانه تماس بگیرید."),
            ("HLP-04", "مرخصی", "ماندهٔ مرخصی من چگونه محاسبه می‌شود؟",
                "مانده از جدول ماندهٔ مرخصی فاز ۳ خوانده می‌شود: استحقاقی منهای مصرف‌شده به‌همراه ماندهٔ انتقالی سال قبل."),
            ("HLP-05", "مرخصی", "حداکثر روز در هر درخواست مرخصی چقدر است؟",
                "سقف هر درخواست در تنظیمات نوع مرخصی مشخص شده است و در فرم درخواست کنترل می‌شود."),
            ("HLP-06", "درخواست", "گردش تأیید درخواست‌ها چگونه است؟",
                "هر نوع درخواست زنجیرهٔ تأیید خود را دارد؛ مثلاً مرخصی: سرپرست مستقیم ← مدیر منابع انسانی."),
            ("HLP-07", "درخواست", "چرا درخواستم رد شد؟",
                "علت رد در ستون تصمیم و در اعلان‌ها نوشته می‌شود. می‌توانید پس از رفع نقص، درخواست جدید ثبت کنید."),
            ("HLP-08", "حقوق", "فیش حقوقی را از کجا ببینم؟",
                "از تب «فیش و مدارک» فیش دوره‌های گذشته را مشاهده یا دانلود کنید؛ بازدید شما در سابقه ثبت می‌شود."),
            ("HLP-09", "حقوق", "اعتراض به فیش را چگونه ثبت کنم؟",
                "نوع درخواست «اعتراض به فیش حقوقی» را انتخاب کنید و مغایرت را با ذکر دوره توضیح دهید."),
            ("HLP-10", "هویتی", "تغییر شماره حساب چقدر طول می‌کشد؟",
                "پس از تأیید کارشناس و مدیر مالی، در حقوق همان ماه اعمال می‌شود؛ مدرک کارت بانکی الزامی است."),
            ("HLP-11", "رفاه", "سهمیهٔ رفاهی من چه زمانی پر می‌شود؟",
                "با تأیید درخواست رفاهی، مبلغ از سهمیهٔ فاز ۷ کسر و به پرداخت ماه اضافه می‌شود."),
            ("HLP-12", "امنیت", "اطلاعات من در سامانه چقدر امن است؟",
                "کد ملی، موبایل و شبا در نمایش ماسک می‌شوند و هر نشست پس از ۳۰ دقیقه بی‌کاری منقضی می‌شود.")
        };

        var order = 1;
        var views = new[] { 412, 388, 205, 344, 251, 298, 187, 366, 143, 168, 132, 96 };
        foreach (var h in helps)
        {
            db.HrmSspHelpTopics.Add(new HrmSspHelpTopic
            {
                Code = h.Code,
                Category = h.Cat,
                Title = h.Title,
                Body = h.Body,
                Views = views[(order - 1) % views.Length],
                Helpful = views[(order - 1) % views.Length] / 3,
                NotHelpful = views[(order - 1) % views.Length] / 22,
                SortOrder = order
            });
            order++;
        }

        await db.SaveChangesAsync(ct);
    }
}
