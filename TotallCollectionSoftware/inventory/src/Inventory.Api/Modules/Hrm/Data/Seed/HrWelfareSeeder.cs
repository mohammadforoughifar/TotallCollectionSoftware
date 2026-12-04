using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// بذر فاز ۷ — سبد رفاهی، اقلام، قواعد استحقاق، سهمیهٔ هر نفر، درخواست و گردش تأیید،
/// پرداخت‌ها، مسیرهای ایاب‌وذهاب، سهمیهٔ حمل‌ونقل و امکانات.
/// در پایان، پرداخت‌های نقدی به **تعدیلات فاز ۴** نوشته می‌شود و حقوق آذر دوباره محاسبه
/// می‌شود تا مزایای رفاهی در فیش‌ها دیده شود. ایدمپوتنت.
/// </summary>
public static class HrWelfareSeeder
{
    private const short Year = 1405;
    private const byte PayMonth = 9;
    private static readonly Random Rnd = new(1407);

    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!await db.HrmEmpPersons.AnyAsync(ct)) return;

        if (!await db.HrmWelPackages.AnyAsync(ct))
        {
            var package = await SeedPackagesAsync(db, ct);
            var items = await SeedItemsAsync(db, package.Id, ct);
            var rules = await SeedRulesAsync(db, package.Id, ct);
            var entitlements = await SeedEntitlementsAsync(db, package, rules, ct);
            var requests = await SeedRequestsAsync(db, items, entitlements, ct);
            await SeedApprovalsAsync(db, requests, ct);
            await SeedPaymentsAsync(db, requests, items, ct);
            await SeedRoutesAsync(db, ct);
            await SeedTransportsAsync(db, ct);
            await SeedFacilitiesAsync(db, ct);
            await PushToPayrollAsync(db, ct);
        }

        await SeedEnterpriseWelfareAsync(db, ct);
    }

    private static async Task SeedEnterpriseWelfareAsync(HrmDbContext db, CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Id).Take(10).ToListAsync(ct);
        if (persons.Count == 0) return;
        var curYear = HrmPersianCalendar.CurrentYear();
        var today = HrmPersianCalendar.Today();

        if (!await db.HrmWelLoans.AnyAsync(ct))
        {
            var defs = new (int Idx, string Type, decimal Principal, decimal Fee, int Months, short StartY, byte StartM, int Step, string Status, int PaidCount)[]
            {
                (0, "وام ضروری", 300_000_000m, 4m, 12, curYear, 7, 3, "فعال و در حال بازپرداخت", 2),
                (Math.Min(1, persons.Count - 1), "وام مسکن", 800_000_000m, 4m, 24, curYear, 8, 3, "فعال و در حال بازپرداخت", 1),
                (Math.Min(2, persons.Count - 1), "وام ازدواج", 500_000_000m, 0m, 18, curYear, 10, 2, "تأیید رفاه — در انتظار مالی", 0),
                (Math.Min(3, persons.Count - 1), "وام خرید کالا", 200_000_000m, 4m, 10, curYear, 10, 1, "در انتظار رفاه", 0),
            };
            var seq = 1;
            foreach (var d in defs)
            {
                var p = persons[d.Idx];
                var loan = new HrmWelLoan
                {
                    Code = $"LN-{curYear}-{seq:000}", PersonId = p.Id, LoanType = d.Type,
                    PrincipalAmount = d.Principal, AnnualFeePercent = d.Fee, InstallmentsCount = d.Months,
                    StartYear = d.StartY, StartMonth = d.StartM, RequestDate = today,
                    GuarantorName = persons[(d.Idx + 1) % persons.Count].FullName,
                    WorkflowStep = d.Step, Status = d.Status,
                    WelfareApprover = d.Step >= 2 ? "کارشناس رفاه" : null,
                    FinanceApprover = d.Step >= 3 ? "مدیر امور مالی" : null,
                    Note = "تسهیلات رفاهی مطابق آیین‌نامه وام کارکنان"
                };
                var schedule = HrWelfareEnterpriseEngine.BuildLoanSchedule(loan);
                db.HrmWelLoans.Add(loan);
                await db.SaveChangesAsync(ct);

                if (d.Step >= 3)
                {
                    decimal paid = 0m;
                    for (var i = 0; i < schedule.Count; i++)
                    {
                        schedule[i].LoanId = loan.Id;
                        if (i < d.PaidCount)
                        {
                            schedule[i].Status = "کسرشده در حقوق";
                            schedule[i].PayrollRef = $"PAY-{schedule[i].DueYear}-{schedule[i].DueMonth:00}";
                            schedule[i].PaidAt = DateTime.UtcNow.AddDays(-25 * (d.PaidCount - i));
                            paid += schedule[i].Amount;
                        }
                    }
                    loan.PaidAmount = paid;
                    db.HrmWelLoanInstallments.AddRange(schedule);
                    await db.SaveChangesAsync(ct);
                }
                seq++;
            }
        }

        if (!await db.HrmWelInsurances.AnyAsync(ct))
        {
            var plans = new (string Plan, decimal PerPerson, decimal CompPct, decimal Hosp, decimal Dent, decimal Opt)[]
            {
                ("طرح VIP", 8_500_000m, 70m, 1_500_000_000m, 120_000_000m, 45_000_000m),
                ("طرح ویژه", 6_200_000m, 65m, 900_000_000m, 80_000_000m, 30_000_000m),
                ("طرح پایه", 4_400_000m, 60m, 500_000_000m, 45_000_000m, 18_000_000m),
            };
            var createdIns = new List<HrmWelInsurance>();
            for (var i = 0; i < Math.Min(6, persons.Count); i++)
            {
                var pl = plans[i % plans.Length];
                var dep = i % 3;
                var ins = new HrmWelInsurance
                {
                    Year = curYear, PersonId = persons[i].Id, InsurerName = "بیمهٔ ایران (قرارداد گروهی)",
                    PlanName = pl.Plan, PolicyNo = $"SUP-{curYear}-{1001 + i}",
                    DependentsCount = dep, DependentsText = dep == 0 ? "فقط بیمه‌شده اصلی" : dep == 1 ? "همسر" : "همسر و ۱ فرزند",
                    MonthlyPerPerson = pl.PerPerson, CompanySharePercent = pl.CompPct,
                    HospitalCeiling = pl.Hosp, DentalCeiling = pl.Dent, OpticalCeiling = pl.Opt,
                    Status = "فعال", StartDate = $"{curYear}/01/01", EndDate = $"{curYear}/12/29"
                };
                HrWelfareEnterpriseEngine.ComputeInsuranceSplit(ins);
                db.HrmWelInsurances.Add(ins);
                createdIns.Add(ins);
            }
            await db.SaveChangesAsync(ct);

            if (!await db.HrmWelInsuranceClaims.AnyAsync(ct) && createdIns.Count > 0)
            {
                var cats = new[] { "دندانپزشکی", "بستری و جراحی", "عینک", "آزمایش و تصویربرداری", "سرپایی و دارو" };
                var amounts = new[] { 32_000_000m, 145_000_000m, 18_000_000m, 12_500_000m, 9_800_000m };
                var statuses = new[] { "تأیید و پرداخت‌شده", "تأیید و پرداخت‌شده", "در بررسی بیمه‌گر", "ثبت‌شده", "تأیید و پرداخت‌شده" };
                for (var i = 0; i < Math.Min(5, createdIns.Count); i++)
                {
                    var ins = createdIns[i];
                    var p = persons[i];
                    db.HrmWelInsuranceClaims.Add(new HrmWelInsuranceClaim
                    {
                        Code = $"CLM-{curYear}-{i + 1:000}", InsuranceId = ins.Id, PersonId = p.Id,
                        PatientName = i % 2 == 0 ? p.FullName : "همسر " + p.FullName,
                        Relation = i % 2 == 0 ? "خود کارمند" : "همسر", ClaimCategory = cats[i],
                        ExpenseDate = today, ClaimedAmount = amounts[i], DeductiblePercent = 10m,
                        ApprovedAmount = HrWelfareEnterpriseEngine.ComputeClaimApprovedAmount(amounts[i], 10m),
                        Status = statuses[i], Note = "مدارک و فاکتور رسمی پزشک بارگذاری و تطبیق شد."
                    });
                }
                await db.SaveChangesAsync(ct);
            }
        }

        if (!await db.HrmWelVouchers.AnyAsync(ct))
        {
            for (var i = 0; i < Math.Min(6, persons.Count); i++)
            {
                db.HrmWelVouchers.Add(new HrmWelVoucher
                {
                    Year = curYear, CampaignCode = $"VCH-{curYear}-YALDA", OccasionTitle = "بن کارت رفاهی شب یلدا",
                    PersonId = persons[i].Id, Amount = 25_000_000m,
                    DeliveryKind = i % 2 == 0 ? "کارت رفاهی" : "واریز در حقوق",
                    VoucherCode = $"YLD-{curYear}-{4001 + i}",
                    Status = i < 3 ? "تحویل‌شده" : "تخصیص‌یافته", IssueDate = today,
                    Note = "تخصیص مناسبتی کل کارکنان فعال"
                });
            }
            await db.SaveChangesAsync(ct);
        }

        if (!await db.HrmWelFacilityBookings.AnyAsync(ct))
        {
            var facs = await db.HrmWelFacilities.AsNoTracking().OrderBy(f => f.Id).ToListAsync(ct);
            if (facs.Count > 0)
            {
                for (var i = 0; i < Math.Min(4, persons.Count); i++)
                {
                    var f = facs[i % facs.Count];
                    db.HrmWelFacilityBookings.Add(new HrmWelFacilityBooking
                    {
                        FacilityId = f.Id, PersonId = persons[i].Id, FromDate = today, ToDate = today,
                        TimeSlot = i % 2 == 0 ? "شیفت عصر (۱۷ تا ۱۹)" : "تمام روز",
                        GuestsCount = 1 + (i % 3), Status = i < 2 ? "تأییدشده" : "در انتظار",
                        Note = "رزرو از طریق سامانه رفاه"
                    });
                }
                await db.SaveChangesAsync(ct);
            }
        }
    }

    // ------------------------------------------------------------ سبد
    private static async Task<HrmWelPackage> SeedPackagesAsync(HrmDbContext db, CancellationToken ct)
    {
        var package = new HrmWelPackage
        {
            Year = Year, Code = "WEL-1405", Title = "سبد رفاهی سال ۱۴۰۵", Kind = "ترکیبی",
            PerCapita = 48_000_000m, Budget = 1_200_000_000m,
            StartDate = "1405/01/01", EndDate = "1405/12/29", Status = "فعال", IsActive = true
        };
        db.HrmWelPackages.Add(package);
        db.HrmWelPackages.Add(new HrmWelPackage
        {
            Year = 1406, Code = "WEL-1406", Title = "سبد رفاهی سال ۱۴۰۶ (پیش‌نویس)", Kind = "ترکیبی",
            PerCapita = 60_000_000m, Budget = 1_500_000_000m,
            StartDate = "1406/01/01", EndDate = "1406/12/29", Status = "پیش‌نویس", IsActive = false
        });
        await db.SaveChangesAsync(ct);
        return package;
    }

    // ------------------------------------------------------------ اقلام
    private static async Task<List<HrmWelItem>> SeedItemsAsync(HrmDbContext db, int packageId, CancellationToken ct)
    {
        var rows = new (string Code, string Title, string Cat, string Kind, string Unit,
            decimal Price, decimal Ceiling, int Limit, string? Vendor)[]
        {
            ("WEL-I01", "بن کارت خرید ماهانه", "غذا", "اعتبار", "ماه", 1_500_000m, 18_000_000m, 12, "فروشگاه زنجیره‌ای"),
            ("WEL-I02", "غذای روزانه کارکنان", "غذا", "خدمت", "پرس", 180_000m, 3_600_000m, 20, "کیترینگ آرین"),
            ("WEL-I03", "بیمهٔ تکمیلی درمان", "درمان", "خدمت", "سال", 12_000_000m, 12_000_000m, 1, "بیمهٔ ایران"),
            ("WEL-I04", "کمک‌هزینهٔ درمان", "درمان", "اعتبار", "فقره", 5_000_000m, 5_000_000m, 2, null),
            ("WEL-I05", "اشتراک سالن ورزش", "ورزش", "خدمت", "ماه", 1_200_000m, 14_400_000m, 12, "باشگاه پرشین"),
            ("WEL-I06", "اقامتگاه سفر (ویلا/هتل)", "سفر", "خدمت", "شب", 3_500_000m, 7_000_000m, 2, "آژانس آرامش"),
            ("WEL-I07", "بلیت سینما و رویداد فرهنگی", "فرهنگی", "خدمت", "بلیت", 400_000m, 2_400_000m, 6, "سینما فرهنگ"),
            ("WEL-I08", "بستهٔ لوازم خانگی", "لوازم", "کالا", "بسته", 15_000_000m, 15_000_000m, 1, "فروشگاه لوازم"),
            ("WEL-I09", "کمک‌هزینهٔ ازدواج", "مناسبتی", "اعتبار", "فقره", 20_000_000m, 20_000_000m, 1, null),
            ("WEL-I10", "کمک‌هزینهٔ تولد فرزند", "مناسبتی", "اعتبار", "فقره", 10_000_000m, 10_000_000m, 1, null),
            ("WEL-I11", "هزینهٔ ایاب‌وذهاب درون‌شهری", "حمل‌ونقل", "اعتبار", "ماه", 1_000_000m, 12_000_000m, 12, null),
            ("WEL-I12", "بستهٔ مناسبتی یلدا/نوروز", "مناسبتی", "کالا", "بسته", 2_500_000m, 2_500_000m, 2, "فروشگاه زنجیره‌ای"),
        };
        var list = new List<HrmWelItem>();
        foreach (var r in rows)
            list.Add(new HrmWelItem
            {
                PackageId = packageId, Code = r.Code, Title = r.Title, Category = r.Cat, Kind = r.Kind,
                Unit = r.Unit, UnitPrice = r.Price, Ceiling = r.Ceiling, PerPersonLimit = r.Limit,
                Vendor = r.Vendor, IsActive = true
            });
        db.HrmWelItems.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ قواعد استحقاق
    private static async Task<List<HrmWelRule>> SeedRulesAsync(HrmDbContext db, int packageId, CancellationToken ct)
    {
        var rows = new (string Code, string Title, string? Emp, int Tenure, string? Band, decimal Amount, int Priority)[]
        {
            ("WEL-R1", "رسمی — سقف کامل", "رسمی", 0, null, 48_000_000m, 100),
            ("WEL-R2", "پیمانی — از ۶ ماه سابقه", "پیمانی", 6, null, 42_000_000m, 90),
            ("WEL-R3", "قراردادی — از ۱۲ ماه سابقه", "قراردادی", 12, null, 36_000_000m, 80),
            ("WEL-R4", "ساعتی — پایهٔ حداقلی", "ساعتی", 12, null, 24_000_000m, 70),
        };
        var list = new List<HrmWelRule>();
        foreach (var r in rows)
            list.Add(new HrmWelRule
            {
                PackageId = packageId, Code = r.Code, Title = r.Title, EmploymentType = r.Emp,
                MinTenureMonths = r.Tenure, GradeBand = r.Band, Amount = r.Amount,
                Priority = r.Priority, IsActive = true
            });
        db.HrmWelRules.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ سهمیهٔ هر نفر
    private static async Task<List<HrmWelEntitlement>> SeedEntitlementsAsync(HrmDbContext db,
        HrmWelPackage package, List<HrmWelRule> rules, CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        var employments = await db.HrmEmpEmployments.AsNoTracking().ToListAsync(ct);
        var grades = await db.HrmBaseGrades.AsNoTracking().ToListAsync(ct);

        var list = new List<HrmWelEntitlement>();
        foreach (var pid in persons)
        {
            var emp = employments.Where(e => e.PersonId == pid).OrderByDescending(e => e.Id).FirstOrDefault();
            var tenure = emp?.TenureMonths ?? 0;
            var band = grades.FirstOrDefault(g => g.Id == emp?.GradeId)?.Band;
            var rule = HrWelfareEngine.ResolveRule(rules, emp?.EmploymentType, tenure, band);

            var months = Math.Clamp(tenure, 0, 12);
            var credit = rule == null ? 0m : HrWelfareEngine.ProrateCredit(rule.Amount, months == 0 ? 12 : months);
            list.Add(new HrmWelEntitlement
            {
                PersonId = pid, PackageId = package.Id, Year = Year,
                TotalCredit = credit, UsedCredit = 0m,
                Status = rule == null ? "مسدود" : "فعال",
                ComputedAt = DateTime.Now,
                Note = rule == null
                    ? "قاعدهٔ استحقاق منطبق پیدا نشد"
                    : $"قاعدهٔ {rule.Code} · سابقه {tenure} ماه"
            });
        }
        db.HrmWelEntitlements.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ درخواست‌ها
    private static async Task<List<HrmWelRequest>> SeedRequestsAsync(HrmDbContext db,
        List<HrmWelItem> items, List<HrmWelEntitlement> entitlements, CancellationToken ct)
    {
        var active = entitlements.Where(e => e.Status == "فعال").OrderBy(e => e.PersonId).ToList();
        var list = new List<HrmWelRequest>();
        var i = 0;
        foreach (var ent in active)
        {
            var take = 1 + (ent.PersonId % 3);                    // ۱ تا ۳ درخواست برای هر نفر
            for (var k = 0; k < take; k++)
            {
                var item = items[(ent.PersonId * 3 + k * 5) % items.Count];
                var qty = Math.Max(1, Math.Min(item.PerPersonLimit, 1 + k));
                var amount = HrWelfareEngine.RequestAmount(item.UnitPrice, qty, item.Ceiling);
                var roll = (i * 37 + ent.PersonId * 11) % 100;
                var status = roll < 45 ? "پرداخت‌شده" : roll < 70 ? "تأییدشده" : roll < 85 ? "در انتظار" : "ردشده";
                list.Add(new HrmWelRequest
                {
                    PersonId = ent.PersonId, ItemId = item.Id, EntitlementId = ent.Id,
                    RequestDate = $"1405/{(7 + (k % 3)):00}/{(5 + (ent.PersonId * 3) % 22):00}",
                    Qty = qty, Amount = amount, Status = status,
                    Description = roll < 85 ? null : "مدارک ناقص / خارج از سقف قلم",
                    DecidedBy = status == "در انتظار" ? null : "مدیر منابع انسانی",
                    DecidedAt = status == "در انتظار" ? null : DateTime.Now.AddDays(-(7 + ent.PersonId % 20))
                });
                i++;
            }
        }
        db.HrmWelRequests.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ گردش تأیید
    private static async Task SeedApprovalsAsync(HrmDbContext db, List<HrmWelRequest> requests, CancellationToken ct)
    {
        var approvers = new Dictionary<string, string>
        {
            ["سرپرست واحد"] = "سرپرست واحد سازمانی",
            ["مدیر منابع انسانی"] = "مدیر منابع انسانی",
            ["کمیتهٔ رفاه"] = "کمیتهٔ رفاه و خدمات",
        };

        var rows = new List<HrmWelApproval>();
        foreach (var r in requests.Where(x => x.Status != "در انتظار"))
        {
            var steps = HrWelfareEngine.ApprovalStepsOf(r.Amount);
            for (var s = 0; s < steps.Length; s++)
            {
                var isLast = s == steps.Length - 1;
                var rejected = r.Status == "ردشده" && isLast;
                rows.Add(new HrmWelApproval
                {
                    RequestId = r.Id, Step = s + 1, RoleName = steps[s],
                    ApproverName = approvers[steps[s]],
                    Action = rejected ? "رد" : "تأیید",
                    ActionDate = r.RequestDate,
                    Comment = rejected ? "عدم انطباق با سقف/شرایط قلم رفاهی" : (s == 0 ? "بررسی اولیه انجام شد" : null)
                });
                if (rejected) break;
            }
        }
        db.HrmWelApprovals.AddRange(rows);
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ پرداخت‌ها
    private static async Task SeedPaymentsAsync(HrmDbContext db, List<HrmWelRequest> requests,
        List<HrmWelItem> items, CancellationToken ct)
    {
        var itemById = items.ToDictionary(x => x.Id, x => x);
        var rows = new List<HrmWelPayment>();
        var n = 1;
        foreach (var r in requests.Where(x => x.Status == "پرداخت‌شده"))
        {
            var kind = itemById.TryGetValue(r.ItemId, out var item) && item.Kind == "اعتبار" ? "اعتبار" : "نقدی";
            rows.Add(new HrmWelPayment
            {
                RequestId = r.Id, PayYear = Year, PayMonth = PayMonth, Amount = r.Amount,
                Kind = kind,
                RefNo = $"WEL-{Year}-{PayMonth:00}-{n:0000}",
                Status = "پرداخت‌شده", PaidAt = DateTime.Now.AddDays(-(3 + n % 12))
            });
            n++;
        }
        db.HrmWelPayments.AddRange(rows);
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ مسیرهای سرویس
    private static async Task SeedRoutesAsync(HrmDbContext db, CancellationToken ct)
    {
        var rows = new (string Code, string Title, string Driver, string Vehicle, int Cap, string Stops, decimal Fee)[]
        {
            ("WEL-RT1", "مسیر شرق تهران", "آقای مرادی", "مینی‌بوس ۱۴ نفر", 14, "تهرانپارس، فلکه دوم، خیابان ۱۹۶", 24_000_000m),
            ("WEL-RT2", "مسیر غرب تهران", "آقای رضایی", "ون ۱۲ نفر", 12, "صادقیه، بلوار فردوس، شهران", 22_000_000m),
            ("WEL-RT3", "مسیر جنوب تهران", "آقای کاظمی", "مینی‌بوس ۱۸ نفر", 18, "نازی‌آباد، یافت‌آباد، خزانه", 20_000_000m),
            ("WEL-RT4", "مسیر کرج", "آقای نیک‌نام", "ون ۱۲ نفر", 12, "گوهردشت، چهارباغ، مهرشهر", 26_000_000m),
            ("WEL-RT5", "مسیر مرکز (کارخانه)", "آقای دادگر", "اتوبوس ۲۵ نفر", 25, "آزادی، انقلاب، خیابان کارخانه", 18_000_000m),
        };
        var list = new List<HrmWelRoute>();
        foreach (var r in rows)
            list.Add(new HrmWelRoute
            {
                Code = r.Code, Title = r.Title, Driver = r.Driver, Vehicle = r.Vehicle,
                Capacity = r.Cap, Stops = r.Stops, MonthlyFee = r.Fee, IsActive = true
            });
        db.HrmWelRoutes.AddRange(list);
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ ایاب‌وذهاب پرسنل
    private static async Task SeedTransportsAsync(HrmDbContext db, CancellationToken ct)
    {
        var persons = await db.HrmEmpPersons.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        var routes = await db.HrmWelRoutes.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct);
        if (routes.Count == 0) return;

        var rows = new List<HrmWelTransport>();
        for (var i = 0; i < Math.Min(persons.Count, 12); i++)
        {
            var pid = persons[i];
            if (i % 4 == 3)
            {
                rows.Add(new HrmWelTransport
                {
                    PersonId = pid, RouteId = null, Kind = "خودرو شخصی",
                    MonthlyFee = 3_000_000m, CompanySharePercent = 50m,
                    Status = "فعال", StartDate = "1405/03/01"
                });
            }
            else
            {
                var route = routes[i % routes.Count];
                rows.Add(new HrmWelTransport
                {
                    PersonId = pid, RouteId = route.Id, Kind = "سرویس",
                    MonthlyFee = route.MonthlyFee, CompanySharePercent = 100m,
                    Status = "فعال", StartDate = "1405/02/15"
                });
            }
        }
        db.HrmWelTransports.AddRange(rows);
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ امکانات
    private static async Task SeedFacilitiesAsync(HrmDbContext db, CancellationToken ct)
    {
        var rows = new (string Code, string Title, string Kind, int Cap, decimal Cost, string? Vendor, string Status, int Usage)[]
        {
            ("WEL-F1", "غذاخوری مرکزی", "غذاخوری", 120, 180_000_000m, "کیترینگ آرین", "فعال", 78),
            ("WEL-F2", "سالن ورزش و بدنسازی", "ورزشی", 45, 65_000_000m, "باشگاه پرشین", "فعال", 62),
            ("WEL-F3", "درمانگاه سازمانی", "درمانی", 20, 95_000_000m, "درمانگاه مهر", "فعال", 54),
            ("WEL-F4", "سالن اجتماعات و فرهنگی", "فرهنگی", 150, 30_000_000m, null, "فعال", 41),
            ("WEL-F5", "کتابخانه و اتاق مطالعه", "فرهنگی", 30, 12_000_000m, null, "فعال", 27),
            ("WEL-F6", "استخر و سونا (طرح تخفیفی)", "ورزشی", 25, 40_000_000m, "مجموعهٔ آبی", "در حال تعمیر", 0),
        };
        var list = new List<HrmWelFacility>();
        foreach (var r in rows)
            list.Add(new HrmWelFacility
            {
                Code = r.Code, Title = r.Title, Kind = r.Kind, Capacity = r.Cap,
                MonthlyCost = r.Cost, Vendor = r.Vendor, Status = r.Status, UsagePercent = r.Usage
            });
        db.HrmWelFacilities.AddRange(list);
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ زنجیرهٔ فاز ۴
    private static async Task PushToPayrollAsync(HrmDbContext db, CancellationToken ct)
    {
        if (!await db.HrmPayComponents.AnyAsync(c => c.Code == "WELFARE", ct))
        {
            db.HrmPayComponents.Add(new HrmPayComponent
            {
                Code = "WELFARE", Title = "مزایای رفاهی", Kind = "مزایا", Nature = "متغیر",
                Basis = "تعدیل دوره", Amount = 0m, SortNo = 95,
                IsInsurable = false, IsTaxable = true, IsActive = true
            });
            await db.SaveChangesAsync(ct);
        }

        var payments = await db.HrmWelPayments.AsNoTracking().Where(p => p.Status == "پرداخت‌شده").ToListAsync(ct);
        var requests = await db.HrmWelRequests.AsNoTracking().ToListAsync(ct);
        var items = await db.HrmWelItems.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x, ct);
        var requestById = requests.ToDictionary(r => r.Id, r => r);

        var existing = await db.HrmPayAdjustments
            .Where(a => a.Year == Year && a.MonthNo == PayMonth && a.ComponentCode == "WELFARE").ToListAsync(ct);

        foreach (var p in payments.Where(x => x.Kind == "نقدی"))
        {
            if (!requestById.TryGetValue(p.RequestId, out var req)) continue;
            var item = items.TryGetValue(req.ItemId, out var it) ? it : null;
            var reason = $"مزایای رفاهی {item?.Title ?? "قلم رفاهی"} — {p.RefNo}";

            var adj = existing.FirstOrDefault(a => a.PersonId == req.PersonId && a.Reason == reason);
            if (adj == null)
            {
                adj = new HrmPayAdjustment
                {
                    PersonId = req.PersonId, Year = Year, MonthNo = PayMonth,
                    ComponentCode = "WELFARE", Kind = "مزایا", Amount = p.Amount,
                    Reason = reason, Status = "تأیید", CreatedAt = DateTime.Now
                };
                db.HrmPayAdjustments.Add(adj);
            }
            else
            {
                adj.Amount = p.Amount;
            }
        }
        await db.SaveChangesAsync(ct);

        // سهمیهٔ مصرف‌شده را با مبالغ پرداخت‌شده هم‌تراز کن
        var entitles = await db.HrmWelEntitlements.ToListAsync(ct);
        var paidByPerson = payments.Select(p => requestById.TryGetValue(p.RequestId, out var r) ? r : null)
            .Where(r => r != null).GroupBy(r => r!.PersonId)
            .ToDictionary(g => g.Key, g => g!.Sum(x => x!.Amount));
        foreach (var e in entitles)
        {
            e.UsedCredit = paidByPerson.TryGetValue(e.PersonId, out var used) ? used : 0m;
            if (e.UsedCredit > 0 && e.TotalCredit > 0 && e.UsedCredit >= e.TotalCredit) e.Status = "پایان‌یافته";
        }
        await db.SaveChangesAsync(ct);

        // فیش حقوقی آذر ۱۴۰۵ با مزایای رفاهی بازمحاسبه می‌شود
        await HrPayrollEngine.CalculateAsync(db, Year, PayMonth, ct);
    }
}
