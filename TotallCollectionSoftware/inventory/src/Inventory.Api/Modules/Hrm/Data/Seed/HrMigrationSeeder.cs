using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// بذر فاز ۱۱ — منبع داده، دستهٔ مهاجرت، نگاشت فیلد، رکورد و خطای ردیف،
/// قاعدهٔ پاک‌سازی، اجرا، نقطهٔ توقف، پیوند کلید قدیم↔جدید و لاگ همگام‌سازی.
/// ایدمپوتنت: با وجود منبع‌ها از درج دوباره جلوگیری می‌شود.
/// </summary>
public static class HrMigrationSeeder
{
    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (await db.HrmMigSources.AnyAsync(ct)) return;

        var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        var today = "1405/09/01";

        // ---------- ۱) منابع داده ----------
        var sources = new (string Code, string Title, string Kind, string Endpoint, string Version, string Status, string Note)[]
        {
            ("SRC-OLD", "سامانهٔ پیشین منابع انسانی", "SQL Server", "10.10.4.21\\HRDB / ForoughHR", "8.4.2", "فعال",
                "پایگاه دادهٔ اصلی سامانهٔ قبل از بازسازی — فقط خواندنی"),
            ("SRC-XLS", "فایل‌های اکسل پرسنلی", "اکسل", "\\\\fileserver\\HR\\migration\\*.xlsx", "Excel 2016", "فعال",
                "فایل‌های واحدها که خارج از سامانه نگهداری می‌شد"),
            ("SRC-CORE", "هستهٔ فروش و مشتریان", "API", "https://core.local/api/v1", "v3", "فعال",
                "منبع واحد سازمانی، مرکز هزینه و کد پرسنلی مشترک"),
            ("SRC-ATT", "دستگاه حضور و غیاب", "فایل CSV", "\\\\10.10.4.55\\zkteco\\export", "ZKFinger 6", "قطع",
                "خروجی روزانهٔ دستگاه؛ در حال تعویض با دستگاه جدید")
        };

        foreach (var s in sources)
        {
            db.HrmMigSources.Add(new HrmMigSource
            {
                Code = s.Code,
                Title = s.Title,
                Kind = s.Kind,
                Endpoint = s.Endpoint,
                Version = s.Version,
                Status = s.Status,
                LastCheckedAt = s.Status == "قطع" ? "1405/08/22 09:10" : $"{today} 07:30",
                Note = s.Note
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۲) دسته‌های مهاجرت ----------
        var batches = new (string Code, string Source, string Entity, string Title, int Total, int Migrated, int Failed,
            int Skipped, string Status, bool Dry)[]
        {
            ("MIG-01", "SRC-OLD", "Hrm_BAS_OrgUnit", "واحدهای سازمانی", 42, 40, 2, 0, "تکمیل‌شده", false),
            ("MIG-02", "SRC-OLD", "Hrm_EMP_Person", "پروندهٔ پرسنلی", 118, 112, 4, 2, "تکمیل‌شده", false),
            ("MIG-03", "SRC-XLS", "Hrm_EMP_Employment", "اطلاعات اشتغال و قرارداد", 112, 108, 3, 1, "تکمیل‌شده", false),
            ("MIG-04", "SRC-OLD", "Hrm_ATT_Monthly", "کارکرد ماهانه (دو سال)", 1240, 1215, 18, 7, "تکمیل‌شده", false),
            ("MIG-05", "SRC-ATT", "Hrm_ATT_Punch", "ترددهای خام دستگاه", 38600, 38210, 390, 0, "در حال اجرا", false),
            ("MIG-06", "SRC-OLD", "Hrm_PAY_Payslip", "فیش‌های حقوقی گذشته", 980, 964, 12, 4, "تکمیل‌شده", false),
            ("MIG-07", "SRC-XLS", "Hrm_LMS_Enrollment", "ثبت‌نام دوره‌های آموزشی", 340, 0, 0, 0, "آزمایشی", true),
            ("MIG-08", "SRC-OLD", "Hrm_WEL_Request", "درخواست‌های رفاهی سال قبل", 96, 88, 6, 2, "ناموفق", false),
            ("MIG-09", "SRC-CORE", "Hrm_BAS_Company", "شرکت‌ها و مراکز هزینه", 8, 8, 0, 0, "تکمیل‌شده", false),
            ("MIG-10", "SRC-OLD", "Hrm_IRC_Case", "پرونده‌های انضباطی بایگانی", 34, 0, 0, 0, "در انتظار", false)
        };

        foreach (var b in batches)
        {
            var started = b.Status is "در انتظار" ? null : "1405/08/25 22:00";
            db.HrmMigBatches.Add(new HrmMigBatch
            {
                Code = b.Code,
                SourceCode = b.Source,
                TargetEntity = b.Entity,
                Title = b.Title,
                TotalRows = b.Total,
                MigratedRows = b.Migrated,
                FailedRows = b.Failed,
                SkippedRows = b.Skipped,
                Status = b.Status,
                StartedAt = started,
                FinishedAt = b.Status is "تکمیل‌شده" or "ناموفق" or "آزمایشی" ? "1405/08/26 01:40" : null,
                RunBy = b.Status is "در انتظار" ? null : "کارشناس مهاجرت داده",
                DryRun = b.Dry
            });
        }
        await db.SaveChangesAsync(ct);

        var batchRows = await db.HrmMigBatches.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct);

        // ---------- ۳) نگاشت فیلدها (از موتور + نگاشت‌های ثابت) ----------
        foreach (var b in batchRows)
        {
            foreach (var m in HrMigrationEngine.DefaultMapping(b.TargetEntity))
            {
                db.HrmMigMappings.Add(new HrmMigMapping
                {
                    BatchCode = b.Code,
                    SourceField = m.Source,
                    TargetField = m.Target,
                    Transform = m.Transform,
                    IsRequired = m.Required,
                    IsActive = true,
                    Note = m.Transform == "همان‌طور" ? null : "قاعدهٔ تبدیل در موتور مهاجرت اعمال می‌شود"
                });
            }
        }

        var extraMaps = new (string Batch, string Src, string Tgt, string Tr, string? Def, bool Req, bool Act, string? Note)[]
        {
            ("MIG-02", "GENDER", "Gender", "کد جنسیت", "1", true, true, "در سامانهٔ قدیم ۱=مرد، ۲=زن"),
            ("MIG-02", "MARITAL", "MaritalStatus", "عدد", "0", false, true, "۰=مجرد، ۱=متأهل"),
            ("MIG-02", "EDU", "EducationLevel", "همان‌طور", "دیپلم", false, true, null),
            ("MIG-03", "EMPTYPE", "EmploymentType", "همان‌طور", "رسمی", false, false, "غیرفعال: مقدار پیش‌فرض استفاده می‌شود"),
            ("MIG-04", "WORKD", "WorkDays", "عدد", "30", true, true, null),
            ("MIG-06", "INS", "InsuranceEmployee", "عدد", "0", false, true, null),
            ("MIG-07", "CCODE", "CourseId", "کد دوره ← شناسه", null, true, true, "نگاشت به دوره‌های فاز ۶"),
            ("MIG-08", "ITEM", "ItemId", "کد قلم ← شناسه", null, true, true, null),
            ("MIG-09", "CC", "CostCenter", "همان‌طور", null, false, true, null),
            ("MIG-10", "CASEKIND", "Kind", "همان‌طور", "شکایت", false, true, "در سامانهٔ قدیم نوع پرونده آزاد بود")
        };

        foreach (var m in extraMaps)
        {
            db.HrmMigMappings.Add(new HrmMigMapping
            {
                BatchCode = m.Batch,
                SourceField = m.Src,
                TargetField = m.Tgt,
                Transform = m.Tr,
                DefaultValue = m.Def,
                IsRequired = m.Req,
                IsActive = m.Act,
                Note = m.Note
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۴) رکوردهای مهاجرت‌شده ----------
        var persons = await db.HrmEmpPersons.AsNoTracking().OrderBy(p => p.Id).Take(24).ToListAsync(ct);

        var recordStates = new (string Status, string Message, int Count)[]
        {
            ("موفق", "درج شد و کلید جدید ثبت گردید", 30),
            ("تکراری", "با کد ملی موجود تطبیق داده شد — به‌روزرسانی شد", 12),
            ("خطا", "کد ملی معتبر نیست — ردیف در صف اصلاح قرار گرفت", 10),
            ("ردشده", "ردیف ناقص (نام خانوادگی خالی) — نیازمند بررسی دستی", 8)
        };

        var recNo = 1;
        foreach (var state in recordStates)
        {
            for (var i = 0; i < state.Count; i++)
            {
                var person = persons[(recNo * 5) % Math.Max(1, persons.Count)];
                var batch = batchRows[recNo % batchRows.Count];
                db.HrmMigRecords.Add(new HrmMigRecord
                {
                    BatchCode = batch.Code,
                    OldKey = $"F-{120000 + recNo * 13}",
                    NewKey = state.Status == "موفق" || state.Status == "تکراری" ? person.Id.ToString() : null,
                    Title = $"{person.FirstName} {person.LastName}",
                    Status = state.Status,
                    Message = state.Message,
                    MigratedAt = $"1405/08/26 0{1 + recNo % 8}:{recNo * 7 % 60:00}"
                });
                recNo++;
            }
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۵) خطاهای ردیف ----------
        var errors = new (string Kind, string Field, string? Value, string Message, string Severity, string Status)[]
        {
            ("کد ملی نامعتبر", "NationalId", "0012345670", "رقم کنترل کد ملی با الگوریتم ۱۱ مطابقت ندارد", "بحرانی", "باز"),
            ("کد ملی نامعتبر", "NationalId", "1111111111", "کد ملی تکراری‌رقم نامعتبر است", "بحرانی", "باز"),
            ("تاریخ نامعتبر", "HireDate", "1405/13/05", "ماه ۱۳ وجود ندارد", "بحرانی", "باز"),
            ("تاریخ نامعتبر", "BirthDate", "1370.2", "قالب تاریخ ناقص است", "متوسط", "اصلاح‌شده"),
            ("تکراری", "NationalId", "0078901234", "پرسنل با همین کد ملی از قبل وجود دارد", "متوسط", "اصلاح‌شده"),
            ("موبایل نامعتبر", "Mobile", "9121234567", "پیشوند ۰۹ درج نشده است", "کم", "اصلاح‌شده"),
            ("موبایل نامعتبر", "Mobile", "021-88776655", "شمارهٔ ثابت به‌جای موبایل ثبت شده", "متوسط", "باز"),
            ("الزامی خالی", "LastName", null, "نام خانوادگی خالی است", "بحرانی", "باز"),
            ("الزامی خالی", "BaseSalary", null, "حقوق پایه خالی — قرارداد بدون مبلغ", "بحرانی", "باز"),
            ("مقدار خارج از بازه", "WorkDays", "45", "روز کارکرد بیشتر از ۳۱ است", "متوسط", "باز"),
            ("مقدار خارج از بازه", "NetAmount", "-1200000", "مبلغ خالص منفی", "بحرانی", "باز"),
            ("کلید بی‌مرجع", "PersonId", "F-999001", "کد پرسنلی در دستهٔ پرسنل یافت نشد", "بحرانی", "باز"),
            ("کلید بی‌مرجع", "CourseId", "C-777", "کد دوره در فاز آموزش وجود ندارد", "متوسط", "نادیده‌گرفته"),
            ("تاریخ نامعتبر", "PeriodEnd", "1405/00/10", "ماه صفر مجاز نیست", "بحرانی", "اصلاح‌شده"),
            ("تکراری", "OldKey", "F-120156", "کلید مبدأ دو بار در فایل آمده است", "متوسط", "باز"),
            ("موبایل نامعتبر", "Mobile", "+98 912 111 2233", "قالب بین‌المللی نرمال‌سازی نشد", "کم", "اصلاح‌شده"),
            ("کد ملی نامعتبر", "NationalId", "0000000000", "کد ملی صفر نامعتبر است", "بحرانی", "باز"),
            ("الزامی خالی", "ContractType", null, "نوع قرارداد خالی", "متوسط", "باز"),
            ("مقدار خارج از بازه", "LateMinutes", "9999", "دقایق تأخیر غیرمنطقی", "کم", "نادیده‌گرفته"),
            ("کلید بی‌مرجع", "OrgUnitId", "U-404", "واحد سازمانی در دستهٔ سازمان یافت نشد", "متوسط", "باز"),
            ("تکراری", "OldKey", "F-120233", "کلید مبدأ تکراری در همان دسته", "متوسط", "اصلاح‌شده"),
            ("تاریخ نامعتبر", "EnrolledDate", "1405/09/31", "روز ۳۱ در شهریور وجود ندارد", "متوسط", "باز"),
            ("کد ملی نامعتبر", "NationalId", "12345", "طول کد ملی کمتر از ۱۰ است", "بحرانی", "باز"),
            ("موبایل نامعتبر", "Mobile", "0912ABC4567", "حرف در شمارهٔ موبایل", "کم", "اصلاح‌شده"),
            ("الزامی خالی", "Title", null, "عنوان درخواست رفاهی خالی", "کم", "نادیده‌گرفته")
        };

        var errNo = 1;
        foreach (var e in errors)
        {
            var batch = batchRows[errNo % batchRows.Count];
            db.HrmMigErrors.Add(new HrmMigError
            {
                BatchCode = batch.Code,
                RecordId = $"F-{120000 + errNo * 11}",
                Kind = e.Kind,
                Field = e.Field,
                Value = e.Value,
                Message = e.Message,
                Severity = e.Severity,
                Status = e.Status,
                CreatedAt = $"1405/08/26 0{1 + errNo % 8}:{errNo * 5 % 60:00}"
            });
            errNo++;
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۶) قاعده‌های پاک‌سازی ----------
        var rules = new (string Code, string Title, string Kind, string Expression, int Order, bool Active, int Hits)[]
        {
            ("RULE-01", "تبدیل ارقام فارسی و عربی به لاتین", "نرمال‌سازی",
                "REPLACE(REPLACE(...)) روی ۰-۹ و ٠-٩", 1, true, 2418),
            ("RULE-02", "یکدست‌سازی «ی» و «ک» عربی", "نرمال‌سازی", "ي → ی ، ك → ک", 2, true, 963),
            ("RULE-03", "یکدست‌سازی قالب تاریخ", "نرمال‌سازی", "1405-9-1 → 1405/09/01", 3, true, 1587),
            ("RULE-04", "اعتبارسنجی کد ملی (الگوریتم ۱۱)", "اعتبارسنجی", "SUM(d[i]*(10-i)) % 11", 4, true, 118),
            ("RULE-05", "نرمال‌سازی موبایل به ۰۹xxxxxxxxx", "نرمال‌سازی", "+98 / 0098 / 9xxxxxxxxx → 09…", 5, true, 96),
            ("RULE-06", "حذف فاصله و خط تیره از کد پرسنلی", "نرمال‌سازی", "TRIM(REPLACE(PCODE,'-',''))", 6, true, 420),
            ("RULE-07", "تشخیص پرسنل تکراری با نام و تاریخ تولد", "تکراریابی", "KEY = FNAME|LNAME|BIRTH", 7, true, 37),
            ("RULE-08", "کنترل الزامی بودن نام خانوادگی", "اعتبارسنجی", "LNAME IS NOT NULL AND LNAME <> ''", 8, true, 8),
            ("RULE-09", "کنترل بازهٔ روز کارکرد (۰..۳۱)", "اعتبارسنجی", "0 <= WORKD <= 31", 9, true, 14),
            ("RULE-10", "کنترل منفی نبودن مبالغ", "اعتبارسنجی", "GROSS >= 0 AND NET >= 0", 10, true, 6),
            ("RULE-11", "نگاشت کد واحد قدیم به شناسهٔ جدید", "نرمال‌سازی", "JOIN Hrm_MIG_Link ON OldKey", 11, true, 108),
            ("RULE-12", "بازبینی خودکار پس از مهاجرت", "تکراریابی", "COUNT(new) = COUNT(old) - skipped", 12, false, 0)
        };

        foreach (var r in rules)
        {
            db.HrmMigRules.Add(new HrmMigRule
            {
                Code = r.Code,
                Title = r.Title,
                Kind = r.Kind,
                Expression = r.Expression,
                Order = r.Order,
                IsActive = r.Active,
                HitCount = r.Hits,
                Note = r.Active ? null : "پس از پایان همهٔ دسته‌ها فعال می‌شود"
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۷) اجراها ----------
        var runs = new (string Batch, string Start, string? End, int Sec, int Mig, int Fail, string Status, bool Dry, string By)[]
        {
            ("MIG-01", "1405/08/25 22:00", "1405/08/25 22:02", 118, 40, 2, "موفق", false, "کارشناس مهاجرت داده"),
            ("MIG-02", "1405/08/26 00:10", "1405/08/26 00:34", 1440, 112, 4, "موفق", false, "کارشناس مهاجرت داده"),
            ("MIG-02", "1405/08/24 21:00", "1405/08/24 21:26", 1560, 110, 6, "موفق", true, "کارشناس مهاجرت داده"),
            ("MIG-03", "1405/08/26 01:00", "1405/08/26 01:08", 480, 108, 3, "موفق", false, "کارشناس منابع انسانی"),
            ("MIG-04", "1405/08/26 02:00", "1405/08/26 03:12", 4320, 1215, 18, "موفق", false, "کارشناس حضور و غیاب"),
            ("MIG-05", "1405/08/30 23:00", null, 5220, 38210, 390, "متوقف", false, "کارشناس حضور و غیاب"),
            ("MIG-06", "1405/08/27 01:00", "1405/08/27 02:05", 3900, 964, 12, "موفق", false, "کارشناس حقوق و دستمزد"),
            ("MIG-07", "1405/08/28 10:00", "1405/08/28 10:06", 360, 0, 0, "موفق", true, "کارشناس آموزش"),
            ("MIG-08", "1405/08/28 11:00", "1405/08/28 11:02", 120, 0, 96, "ناموفق", false, "کارشناس رفاه"),
            ("MIG-09", "1405/08/25 20:00", "1405/08/25 20:01", 40, 8, 0, "موفق", false, "کارشناس مهاجرت داده"),
            ("MIG-04", "1405/08/25 23:00", "1405/08/26 00:00", 3600, 1180, 24, "موفق", true, "کارشناس حضور و غیاب"),
            ("MIG-01", "1405/08/24 20:00", "1405/08/24 20:01", 55, 38, 4, "موفق", true, "کارشناس مهاجرت داده")
        };

        foreach (var r in runs)
        {
            db.HrmMigRuns.Add(new HrmMigRun
            {
                BatchCode = r.Batch,
                StartedAt = r.Start,
                FinishedAt = r.End,
                DurationSeconds = r.Sec,
                Migrated = r.Mig,
                Failed = r.Fail,
                Status = r.Status,
                DryRun = r.Dry,
                RunBy = r.By,
                Note = r.Status == "متوقف" ? "اجرا برای بازبینی ترددهای خام متوقف شد — از نقطهٔ توقف ادامه می‌یابد"
                     : (r.Status == "ناموفق" ? "خطای کلید خارجی: اقلام رفاهی سال قبل مهاجرت نشده‌اند" : null)
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۸) نقطه‌های توقف ----------
        var checkpoints = new (string Batch, string Key, int Processed, bool Resumable)[]
        {
            ("MIG-05", "P-031120", 31220, true),
            ("MIG-04", "A-1405-08-24", 1215, true),
            ("MIG-02", "F-120233", 112, true),
            ("MIG-06", "P-1404-12", 964, true),
            ("MIG-07", "E-00340", 340, true),
            ("MIG-10", "CASE-000", 0, false)
        };

        foreach (var c in checkpoints)
        {
            db.HrmMigCheckpoints.Add(new HrmMigCheckpoint
            {
                BatchCode = c.Batch,
                LastRowKey = c.Key,
                Processed = c.Processed,
                SavedAt = "1405/08/31 02:15",
                IsResumable = c.Resumable
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۹) پیوند کلید قدیم ↔ جدید (روی پرونده‌های واقعی فاز ۲) ----------
        for (var i = 0; i < persons.Count; i++)
        {
            var p = persons[i];
            db.HrmMigLinks.Add(new HrmMigLink
            {
                SourceCode = "SRC-OLD",
                Entity = "Hrm_EMP_Person",
                OldKey = $"F-{120000 + (i + 1) * 13}",
                NewId = p.Id,
                NewCode = p.PersonnelCode,
                LinkedAt = "1405/08/26 00:34",
                Verified = HrMigrationEngine.IsValidNationalId(p.NationalId)
            });
        }

        // پیوند چند قلم سازمانی و دوره‌ای برای نمایش موجودیت‌های دیگر
        var units = await db.HrmBaseOrgUnits.AsNoTracking().OrderBy(u => u.Id).Take(10).ToListAsync(ct);
        for (var i = 0; i < units.Count; i++)
        {
            db.HrmMigLinks.Add(new HrmMigLink
            {
                SourceCode = "SRC-OLD",
                Entity = "Hrm_BAS_OrgUnit",
                OldKey = $"U-{400 + i}",
                NewId = units[i].Id,
                NewCode = units[i].Code,
                LinkedAt = "1405/08/25 22:02",
                Verified = true
            });
        }
        await db.SaveChangesAsync(ct);

        // ---------- ۱۰) لاگ همگام‌سازی با هسته ----------
        var syncs = new (string Dir, string Entity, string At, int Rows, int Conflicts, string Status, string? Note)[]
        {
            ("از هسته", "Hrm_BAS_Company", "1405/08/25 20:01", 8, 0, "موفق", "شرکت‌ها و مراکز هزینه از هسته خوانده شد"),
            ("از هسته", "Hrm_BAS_OrgUnit", "1405/08/25 22:02", 42, 2, "با تعارض", "دو واحد با کد یکسان در هسته — کد سامانهٔ قدیم حفظ شد"),
            ("به هسته", "Hrm_EMP_Person", "1405/08/26 00:40", 112, 4, "موفق", "کد پرسنلی و نام به هسته ارسال شد"),
            ("به هسته", "Hrm_PAY_Payslip", "1405/08/27 02:10", 964, 0, "موفق", "خلاصهٔ حقوق برای حسابداری هسته"),
            ("از هسته", "Hrm_EMP_Person", "1405/08/29 08:00", 3, 1, "با تعارض", "سه تغییر نام از هسته؛ یکی با پروندهٔ منابع انسانی ناسازگار بود"),
            ("به هسته", "Hrm_ATT_Monthly", "1405/08/29 09:00", 1215, 0, "موفق", null),
            ("به هسته", "Hrm_LMS_Enrollment", "1405/08/30 10:00", 0, 0, "موفق", "دستهٔ آموزشی هنوز در حالت آزمایشی است"),
            ("از هسته", "Hrm_BAS_Position", "1405/08/31 07:30", 12, 0, "موفق", null),
            ("به هسته", "Hrm_IRC_Case", "1405/08/31 11:00", 0, 0, "ناموفق", "دستهٔ بایگانی انضباطی هنوز مهاجرت نشده است"),
            ("از هسته", "Hrm_EMP_Employment", "1405/09/01 07:45", 2, 0, "موفق", "آخرین همگام‌سازی روزانه")
        };

        foreach (var s in syncs)
        {
            db.HrmMigSyncLogs.Add(new HrmMigSyncLog
            {
                Direction = s.Dir,
                Entity = s.Entity,
                RunAt = s.At,
                Rows = s.Rows,
                Conflicts = s.Conflicts,
                Status = s.Status,
                Note = s.Note
            });
        }

        await db.SaveChangesAsync(ct);
    }
}
