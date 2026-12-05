using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// سیدر ایدمپوتنت کارگزینی سازمانی — فقط در صورت خالی بودن جداول جدید، نمونه‌های واقعی برای پرسنل موجود تولید می‌کند.
/// </summary>
public static class HrPersonnelEnterpriseSeeder
{
    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        var persons = await db.HrmEmpPersons.OrderBy(p => p.Id).Take(6).ToListAsync(ct);
        if (persons.Count == 0) return;

        var emps = await db.HrmEmpEmployments.AsNoTracking().ToListAsync(ct);
        var empByPerson = emps.GroupBy(e => e.PersonId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Id).First());

        var year = HrmPersianCalendar.CurrentYear();
        var today = HrmPersianCalendar.Today();
        var now = HrmPersianCalendar.NowIran();

        // تکمیل فیلدهای کد شغل بیمه‌ای برای پرسنل اولیه (اگر خالی باشد)
        var jobCodes = new[] { ("012101", "مدیر اجرایی"), ("024111", "حسابدار ارشد"), ("025120", "برنامه‌نویس نرم‌افزار"), ("033220", "کارشناس فروش"), ("041100", "کارشناس اداری و کارگزینی"), ("043210", "مسئول انبار و لجستیک") };
        var changedPerson = false;
        for (var i = 0; i < persons.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(persons[i].InsuranceJobCode))
            {
                persons[i].InsuranceJobCode = jobCodes[i % jobCodes.Length].Item1;
                persons[i].InsuranceJobTitle = jobCodes[i % jobCodes.Length].Item2;
                persons[i].WorkshopCode = "0120045819";
                persons[i].TaxExemptionType = i == 0 ? "ندارد" : (i == 2 ? "دانش‌بنیان" : "ندارد");
                persons[i].BloodGroup = (i % 4) switch { 0 => "O+", 1 => "A+", 2 => "B+", _ => "AB+" };
                changedPerson = true;
            }
        }
        if (changedPerson) await db.SaveChangesAsync(ct);

        // ۱. احکام کارگزینی
        if (!await db.HrmEmpDecrees.AnyAsync(ct))
        {
            var idx = 1;
            foreach (var p in persons)
            {
                empByPerson.TryGetValue(p.Id, out var emp);
                var baseSal = emp?.BaseSalary is > 0 ? emp.BaseSalary.Value : 120_000_000m;
                var housing = 9_000_000m;
                var food = 22_000_000m;
                var marital = p.MaritalStatus == 1 ? 5_000_000m : 0m;
                var seniority = 2_820_000m;
                var jobAllow = Math.Round(baseSal * 0.20m / 100_000m) * 100_000m;
                var mgmtAllow = idx == 1 ? 35_000_000m : 0m;
                var total = baseSal + housing + food + marital + seniority + jobAllow + mgmtAllow;

                db.HrmEmpDecrees.Add(new HrmEmpDecree
                {
                    PersonId = p.Id,
                    DecreeNo = $"HK-{year}-{idx:000}",
                    DecreeType = idx == 1 ? "انتصاب و ارتقاء" : "افزایش سالانه",
                    IssueDate = $"{year}/01/05",
                    EffectiveDate = $"{year}/01/01",
                    OrgUnitId = emp?.OrgUnitId,
                    PositionId = emp?.PositionId,
                    GradeId = emp?.GradeId,
                    Status = "اجرایی",
                    BaseSalary = baseSal,
                    HousingAllowance = housing,
                    FoodAllowance = food,
                    ChildAllowance = 0m,
                    MaritalAllowance = marital,
                    SeniorityPay = seniority,
                    JobAllowance = jobAllow,
                    ManagementAllowance = mgmtAllow,
                    OtherAllowance = 0m,
                    TotalGross = total,
                    Description = $"حکم کارگزینی سال {year} منطبق با مصوبه شورای عالی کار و نظام جبران خدمات شرکت",
                    IssuedBy = "واحد کارگزینی",
                    ApprovedBy = "مدیریت منابع انسانی",
                    ApprovedDate = $"{year}/01/06",
                    BatchCode = $"BATCH-{year}-ANNUAL"
                });
                idx++;
            }
            await db.SaveChangesAsync(ct);
        }

        // ۲. قراردادهای کار (شامل قرارداد فعال، رو به انقضا برای نمایش هشدار و منقضی)
        if (!await db.HrmEmpContracts.AnyAsync(ct))
        {
            var idx = 1;
            foreach (var p in persons)
            {
                empByPerson.TryGetValue(p.Id, out var emp);
                var gross = (emp?.BaseSalary is > 0 ? emp.BaseSalary.Value : 120_000_000m) + 38_000_000m;
                var endDt = idx switch
                {
                    2 => HrmPersianCalendar.Format(now.AddDays(11)),  // هشدار فوری ≤۱۵ روز
                    3 => HrmPersianCalendar.Format(now.AddDays(24)),  // رو به انقضا ≤۳۰ روز
                    4 => HrmPersianCalendar.Format(now.AddDays(-5)),  // منقضی‌شده
                    _ => HrmPersianCalendar.Format(now.AddDays(180))  // فعال
                };
                db.HrmEmpContracts.Add(new HrmEmpContract
                {
                    PersonId = p.Id,
                    ContractNo = $"CT-{year}-{idx:000}",
                    ContractType = emp?.ContractType ?? "موقت",
                    StartDate = $"{year}/01/01",
                    EndDate = endDt,
                    MonthlyGross = gross,
                    WorkHoursPerWeek = 44,
                    WorkLocation = emp?.WorkLocation ?? "دفتر مرکزی تهران",
                    Status = idx == 4 ? "منقضی" : "فعال",
                    TermsNote = "تابع قانون کار جمهوری اسلامی ایران، تعهد محرمانگی اطلاعات سازمانی و رعایت آیین‌نامه انضباطی.",
                    SignedByEmployee = idx != 3,
                    SignedDate = idx != 3 ? $"{year}/01/02" : null,
                    CreatedBy = "کارگزینی"
                });
                idx++;
            }
            await db.SaveChangesAsync(ct);
        }

        // ۳. تضامین و سفته
        if (!await db.HrmEmpGuarantees.AnyAsync(ct))
        {
            for (var i = 0; i < Math.Min(4, persons.Count); i++)
            {
                db.HrmEmpGuarantees.Add(new HrmEmpGuarantee
                {
                    PersonId = persons[i].Id,
                    Kind = i == 3 ? "چک ضمانت" : "سفته",
                    SerialNo = i == 3 ? $"CHK-405-{88120 + i}" : $"SFT-{year}-{540100 + i}",
                    AmountRial = i == 0 ? 5_000_000_000m : 2_000_000_000m,
                    ReceiveDate = $"{year}/01/10",
                    GuarantorName = "ضامن رسمی ثبت‌شده در پرونده",
                    VaultLocation = "خزانه مرکزی — زونکن تضامین کارگزینی",
                    Status = "در خزانه",
                    Note = "بابت حسن انجام کار و امانت‌داری تجهیزات سازمانی"
                });
            }
            await db.SaveChangesAsync(ct);
        }

        // ۴. طب کار و معاینات دوره‌ای
        if (!await db.HrmEmpMedicalExams.AnyAsync(ct))
        {
            for (var i = 0; i < Math.Min(4, persons.Count); i++)
            {
                var nextDue = i == 2
                    ? HrmPersianCalendar.Format(now.AddDays(18))
                    : HrmPersianCalendar.Format(now.AddDays(240));
                db.HrmEmpMedicalExams.Add(new HrmEmpMedicalExam
                {
                    PersonId = persons[i].Id,
                    ExamType = i == 0 ? "بدو استخدام" : "ادواری سالانه",
                    ExamDate = HrmPersianCalendar.Format(now.AddDays(-120)),
                    NextDueDate = nextDue,
                    CenterName = "مرکز تخصصی طب کار رازی",
                    DoctorName = "دکتر بهرامی (متخصص طب کار)",
                    Result = i == 3 ? "مشروط" : "بلامانع",
                    Restrictions = i == 3 ? "استفاده از عینک طبی حین کار با نمایشگر" : null,
                    HealthCardNo = $"MED-{year}-{201 + i}"
                });
            }
            await db.SaveChangesAsync(ct);
        }

        // ۵. نمونه گواهی اشتغال و کسر از حقوق
        if (!await db.HrmEmpCertificates.AnyAsync(ct))
        {
            var p0 = persons[0];
            empByPerson.TryGetValue(p0.Id, out var emp0);
            db.HrmEmpCertificates.Add(new HrmEmpCertificate
            {
                PersonId = p0.Id,
                LetterNo = $"HR-{year}-1001",
                CertType = "گواهی اشتغال به کار",
                RecipientName = "بانک ملت — شعبه مرکزی",
                IssueDate = today,
                ValidUntil = HrmPersianCalendar.Format(now.AddDays(30)),
                IncludeSalary = true,
                MonthlyGrossSnapshot = (emp0?.BaseSalary ?? 120_000_000m) + 38_000_000m,
                BodyNote = "بنا به درخواست نامبرده جهت ارائه به بانک محترم صادر گردید.",
                IssuedBy = "مدیریت منابع انسانی",
                Status = "صادرشده"
            });
            await db.SaveChangesAsync(ct);
        }
    }
}
