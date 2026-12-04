using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// بذر پایهٔ فاز ۱ — شرکت، شعبه‌ها، واحدهای سازمانی، پایه‌های شغلی، پست‌ها،
/// فرهنگ جغرافیایی، تقویم ۱۴۰۵ (۳۶۵ روز)، تعطیلات و فرهنگ داده‌ها.
/// هر بخش جداگانه بررسی می‌شود؛ اجرای دوباره ردیف تکراری نمی‌سازد.
/// </summary>
public static class HrBaseSeeder
{
    private const short Year = 1405;

    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        var company = await SeedCompanyAsync(db, ct);
        await SeedBranchesAsync(db, company.Id, ct);
        await SeedOrgUnitsAsync(db, company.Id, ct);
        await SeedGradesAsync(db, ct);
        await SeedPositionsAsync(db, ct);
        await SeedLocalesAsync(db, ct);
        await SeedCalendarSettingAsync(db, company.Id, ct);
        await SeedHolidaysAsync(db, ct);
        await SeedCalendarDaysAsync(db, ct);
        await SeedLookupsAsync(db, ct);
    }

    private static async Task<HrmBaseCompany> SeedCompanyAsync(HrmDbContext db, CancellationToken ct)
    {
        var c = await db.HrmBaseCompanies.FirstOrDefaultAsync(x => x.Code == "1", ct);
        if (c != null) return c;
        c = new HrmBaseCompany
        {
            Code = "1",
            Name = "فروغ آریا",
            LegalName = "شرکت فروغ آریا",
            NationalId = "10101010101",
            RegistrationNo = "111111",
            EconomicCode = "411111111111",
            Phone = "021-00000000",
            Address = "تهران، خیابان آزادی",
            IsActive = true
        };
        db.HrmBaseCompanies.Add(c);
        await db.SaveChangesAsync(ct);
        return c;
    }

    private static async Task SeedBranchesAsync(HrmDbContext db, int companyId, CancellationToken ct)
    {
        if (await db.HrmBaseBranches.AnyAsync(ct)) return;
        db.HrmBaseBranches.AddRange(
            new HrmBaseBranch { CompanyId = companyId, Code = "BR-01", Name = "دفتر مرکزی", City = "تهران", Address = "خیابان آزادی" },
            new HrmBaseBranch { CompanyId = companyId, Code = "BR-02", Name = "کارخانه", City = "تهران", Address = "جاده قدیم کرج، کیلومتر ۱۲" },
            new HrmBaseBranch { CompanyId = companyId, Code = "BR-03", Name = "انبار غرب", City = "شهریار", Address = "شهرک صنعتی غرب" });
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedOrgUnitsAsync(HrmDbContext db, int companyId, CancellationToken ct)
    {
        if (await db.HrmBaseOrgUnits.AnyAsync(ct)) return;
        var root = new HrmBaseOrgUnit { CompanyId = companyId, Code = "OU-100", Name = "مدیرعامل و دفتر", LevelNo = 1, ManagerName = "الهام سلیمانی", CostCenter = "CC-100" };
        db.HrmBaseOrgUnits.Add(root);
        await db.SaveChangesAsync(ct);

        var children = new[]
        {
            ("OU-200", "منابع انسانی", "مریم رضایی", "CC-200"),
            ("OU-300", "مالی و حسابداری", "علی اکبری", "CC-300"),
            ("OU-400", "فروش و بازاریابی", "مهدی شافی", "CC-400"),
            ("OU-500", "انبار و لجستیک", "شادی ارجمند", "CC-500"),
            ("OU-600", "فن و تولید", "سعید خسروی", "CC-600"),
            ("OU-700", "فناوری اطلاعات", "میلاد چراغی", "CC-700"),
            ("OU-800", "حقوقی و قراردادها", "سجاد مقصودی", "CC-800"),
            ("OU-900", "پشتیبانی و خدمات", "محمد قاسمی", "CC-900"),
        };
        foreach (var (code, name, mgr, cc) in children)
            db.HrmBaseOrgUnits.Add(new HrmBaseOrgUnit
            {
                CompanyId = companyId, ParentId = root.Id, Code = code, Name = name,
                LevelNo = 2, ManagerName = mgr, CostCenter = cc
            });
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedGradesAsync(HrmDbContext db, CancellationToken ct)
    {
        if (await db.HrmBaseGrades.AnyAsync(ct)) return;
        db.HrmBaseGrades.AddRange(
            new HrmBaseGrade { Code = "GR-A", Title = "مدیریتی ارشد", Band = "A", Factor = 2.0m, LevelFrom = 1, LevelTo = 3 },
            new HrmBaseGrade { Code = "GR-B", Title = "کارشناسی ارشد", Band = "B", Factor = 1.6m, LevelFrom = 1, LevelTo = 5 },
            new HrmBaseGrade { Code = "GR-C", Title = "کارشناسی", Band = "C", Factor = 1.3m, LevelFrom = 1, LevelTo = 6 },
            new HrmBaseGrade { Code = "GR-D", Title = "عملیاتی", Band = "D", Factor = 1.0m, LevelFrom = 1, LevelTo = 8 });
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedPositionsAsync(HrmDbContext db, CancellationToken ct)
    {
        if (await db.HrmBasePositions.AnyAsync(ct)) return;
        var units = await db.HrmBaseOrgUnits.ToDictionaryAsync(u => u.Code, u => u.Id, ct);
        var grades = await db.HrmBaseGrades.ToDictionaryAsync(g => g.Code, g => g.Id, ct);

        void Add(string code, string title, string unitCode, string gradeCode, byte level, bool mgr, long min, long max)
            => db.HrmBasePositions.Add(new HrmBasePosition
            {
                Code = code, Title = title,
                OrgUnitId = units.TryGetValue(unitCode, out var uid) ? uid : null,
                GradeId = grades.TryGetValue(gradeCode, out var gid) ? gid : null,
                LevelNo = level, IsManagerial = mgr, MinSalary = min, MaxSalary = max, IsActive = true
            });

        Add("POS-1001", "مدیرعامل", "OU-100", "GR-A", 1, true, 400_000_000, 700_000_000);
        Add("POS-1002", "کارشناس دفتر", "OU-100", "GR-C", 3, false, 120_000_000, 200_000_000);
        Add("POS-2001", "مدیر منابع انسانی", "OU-200", "GR-A", 1, true, 300_000_000, 480_000_000);
        Add("POS-2002", "کارشناس جذب و استخدام", "OU-200", "GR-C", 3, false, 130_000_000, 220_000_000);
        Add("POS-3001", "مدیر مالی", "OU-300", "GR-A", 1, true, 300_000_000, 460_000_000);
        Add("POS-3002", "حسابدار ارشد", "OU-300", "GR-B", 2, false, 180_000_000, 280_000_000);
        Add("POS-4001", "کارشناس فروش", "OU-400", "GR-C", 3, false, 130_000_000, 240_000_000);
        Add("POS-5001", "انباردار", "OU-500", "GR-D", 4, false, 90_000_000, 150_000_000);
        Add("POS-6001", "سرپرست تولید", "OU-600", "GR-B", 2, true, 200_000_000, 300_000_000);
        Add("POS-6002", "اپراتور خط", "OU-600", "GR-D", 5, false, 85_000_000, 140_000_000);
        Add("POS-7001", "کارشناس فناوری اطلاعات", "OU-700", "GR-C", 3, false, 150_000_000, 250_000_000);
        Add("POS-8001", "کارشناس حقوقی", "OU-800", "GR-C", 3, false, 140_000_000, 230_000_000);
        Add("POS-9001", "کارشناس پشتیبانی", "OU-900", "GR-D", 4, false, 90_000_000, 160_000_000);
        Add("POS-9002", "خدمات و انتظامات", "OU-900", "GR-D", 6, false, 70_000_000, 110_000_000);
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedLocalesAsync(HrmDbContext db, CancellationToken ct)
    {
        if (await db.HrmBaseLocales.AnyAsync(ct)) return;
        var tehran = new HrmBaseLocale { Kind = "Province", Code = "THR", Name = "تهران" };
        db.HrmBaseLocales.Add(tehran);
        await db.SaveChangesAsync(ct);
        db.HrmBaseLocales.AddRange(
            new HrmBaseLocale { Kind = "City", Code = "THR-01", Name = "تهران", ParentId = tehran.Id },
            new HrmBaseLocale { Kind = "City", Code = "THR-02", Name = "شهریار", ParentId = tehran.Id },
            new HrmBaseLocale { Kind = "City", Code = "THR-03", Name = "اسلامشهر", ParentId = tehran.Id });
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedCalendarSettingAsync(HrmDbContext db, int companyId, CancellationToken ct)
    {
        if (await db.HrmBaseCalendarSettings.AnyAsync(x => x.Year == Year, ct)) return;
        db.HrmBaseCalendarSettings.Add(new HrmBaseCalendarSetting
        {
            CompanyId = companyId, Year = Year, WeekStart = 0, WorkDays = "0,1,2,3,4",
            DayStart = "08:00", DayEnd = "17:00", FridayIsHoliday = true, IsActive = true
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>تعطیلات رسمی ۱۴۰۵ — تاریخ‌های قمری تقریبی هستند و هر سال بازبینی می‌شوند.</summary>
    private static (byte m, byte d, string title, string kind, bool recurring)[] Holidays() => new[]
    {
        ((byte)1, (byte)1, "نوروز", "ملی", true),
        ((byte)1, (byte)2, "نوروز", "ملی", true),
        ((byte)1, (byte)3, "نوروز", "ملی", true),
        ((byte)1, (byte)4, "نوروز", "ملی", true),
        ((byte)1, (byte)12, "روز جمهوری اسلامی", "ملی", true),
        ((byte)1, (byte)13, "سیزده‌بدر", "ملی", true),
        ((byte)2, (byte)10, "عید فطر (تقریبی)", "مذهبی", false),
        ((byte)2, (byte)11, "تعطیل عید فطر (تقریبی)", "مذهبی", false),
        ((byte)3, (byte)14, "رحلت امام خمینی", "ملی", true),
        ((byte)3, (byte)15, "قیام ۱۵ خرداد", "ملی", true),
        ((byte)3, (byte)17, "عید قربان (تقریبی)", "مذهبی", false),
        ((byte)4, (byte)6, "عاشورا (تقریبی)", "مذهبی", false),
        ((byte)4, (byte)25, "اربعین (تقریبی)", "مذهبی", false),
        ((byte)5, (byte)3, "رحلت پیامبر و شهادت امام حسن (تقریبی)", "مذهبی", false),
        ((byte)5, (byte)5, "شهادت امام رضا (تقریبی)", "مذهبی", false),
        ((byte)7, (byte)16, "میلاد پیامبر (تقریبی)", "مذهبی", false),
        ((byte)9, (byte)19, "شهادت حضرت فاطمه (تقریبی)", "مذهبی", false),
        ((byte)10, (byte)22, "پیروزی انقلاب اسلامی", "ملی", true),
        ((byte)11, (byte)4, "شهادت امام حسن عسکری (تقریبی)", "مذهبی", false),
        ((byte)11, (byte)22, "میلاد امام مهدی (تقریبی)", "مذهبی", false),
        ((byte)12, (byte)29, "روز ملی شدن صنعت نفت", "ملی", true),
        ((byte)12, (byte)5, "روز کارگر و بیمه", "شرکتی", false),
        ((byte)8, (byte)15, "سالگرد تأسیس شرکت", "شرکتی", true),
    };

    private static async Task SeedHolidaysAsync(HrmDbContext db, CancellationToken ct)
    {
        if (await db.HrmBaseHolidays.AnyAsync(x => x.Year == Year, ct)) return;
        foreach (var h in Holidays())
            db.HrmBaseHolidays.Add(new HrmBaseHoliday
            {
                Year = Year, MonthNo = h.m, DayNo = h.d, Title = h.title, Kind = h.kind, IsRecurring = h.recurring
            });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>۳۶۵ روز سال ۱۴۰۵ — ۱/۱/۱۴۰۵ شنبه است.</summary>
    private static async Task SeedCalendarDaysAsync(HrmDbContext db, CancellationToken ct)
    {
        if (await db.HrmBaseCalendarDays.AnyAsync(x => x.Year == Year, ct)) return;
        var monthLen = new byte[] { 31, 31, 31, 31, 31, 31, 30, 30, 30, 30, 30, 29 };
        var holidays = Holidays().Select(h => (h.m, h.d)).ToHashSet();
        var workDays = new HashSet<byte> { 0, 1, 2, 3, 4 };   // شنبه تا چهارشنبه

        var rows = new List<HrmBaseCalendarDay>(365);
        var weekDay = 0;   // شنبه
        for (byte m = 1; m <= 12; m++)
        {
            for (byte d = 1; d <= monthLen[m - 1]; d++)
            {
                var isHoliday = holidays.Contains((m, d)) || weekDay == 6;
                rows.Add(new HrmBaseCalendarDay
                {
                    Year = Year, MonthNo = m, DayNo = d, WeekDay = (byte)weekDay,
                    IsHoliday = isHoliday, IsWorkday = !isHoliday && workDays.Contains((byte)weekDay),
                    Note = null
                });
                weekDay = (weekDay + 1) % 7;
            }
        }
        db.HrmBaseCalendarDays.AddRange(rows);
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedLookupsAsync(HrmDbContext db, CancellationToken ct)
    {
        if (await db.HrmBaseLookups.AnyAsync(ct)) return;
        var data = new (string cat, string code, string title)[]
        {
            ("EmploymentType", "PERM", "قرارداد دائم"),
            ("EmploymentType", "TEMP", "قرارداد موقت"),
            ("EmploymentType", "PROJ", "پیمانی / پروژه‌ای"),
            ("ContractType", "FULL", "تمام‌وقت"),
            ("ContractType", "PART", "پاره‌وقت"),
            ("ContractType", "HOURLY", "ساعتی"),
            ("MaritalStatus", "SINGLE", "مجرد"),
            ("MaritalStatus", "MARRIED", "متأهل"),
            ("MilitaryStatus", "DONE", "پایان خدمت"),
            ("MilitaryStatus", "EXEMPT", "معاف"),
            ("MilitaryStatus", "NA", "مشمول نیست"),
            ("Education", "DIP", "دیپلم"),
            ("Education", "AD", "کاردانی"),
            ("Education", "BA", "کارشناسی"),
            ("Education", "MA", "کارشناسی ارشد"),
            ("Education", "PHD", "دکتری"),
            ("Gender", "M", "مرد"),
            ("Gender", "F", "زن"),
            ("Relation", "SPOUSE", "همسر"),
            ("Relation", "CHILD", "فرزند"),
            ("Relation", "FATHER", "پدر"),
            ("Relation", "MOTHER", "مادر"),
            ("DocumentType", "ID", "کارت ملی"),
            ("DocumentType", "BIRTH", "شناسنامه"),
            ("DocumentType", "DEGREE", "مدرک تحصیلی"),
            ("DocumentType", "CONTRACT", "قرارداد"),
            ("RequestKind", "LEAVE", "مرخصی"),
            ("RequestKind", "MISSION", "مأموریت"),
            ("RequestKind", "OVERTIME", "اضافه‌کاری"),
            ("ExitType", "RESIGN", "استعفا"),
            ("ExitType", "CONTRACT_END", "پایان قرارداد"),
            ("ExitType", "RETIRE", "بازنشستگی"),
        };
        short sort = 1;
        foreach (var (cat, code, title) in data)
            db.HrmBaseLookups.Add(new HrmBaseLookup
            {
                Category = cat, Code = code, Title = title, SortNo = sort++, IsActive = true
            });
        await db.SaveChangesAsync(ct);
    }
}
