using Inventory.Api.Modules.Hrm.Services;
using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// بذر فاز ۸ — کمیتهٔ انضباطی، پرونده‌های روابط کار با گردش رسیدگی، تخلف و اخطار،
/// جلسه و رأی، جریمهٔ کسر از حقوق (که به تعدیلات فاز ۴ می‌رود)، شکایت‌ها و پایان خدمت.
/// تاریخ مرجع محاسبات: ۱۴۰۵/۰۹/۰۱. ایدمپوتنت.
/// </summary>
public static class HrLaborSeeder
{
    private const short Year = 1405;
    private const byte PayMonth = 9;
    private const string RefDate = "1405/09/01";

    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!await db.HrmEmpPersons.AnyAsync(ct)) return;

        if (!await db.HrmIrcCommittees.AnyAsync(ct))
        {
            var committees = await SeedCommitteesAsync(db, ct);
            var persons = await db.HrmEmpPersons.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
            var cases = await SeedCasesAsync(db, persons, ct);
            await SeedCaseActionsAsync(db, cases, ct);
            var violations = await SeedViolationsAsync(db, persons, ct);
            var warnings = await SeedWarningsAsync(db, violations, cases, ct);
            var hearings = await SeedHearingsAsync(db, committees, cases, persons, ct);
            var decisions = await SeedDecisionsAsync(db, cases, hearings, persons, violations, ct);
            await SeedPenaltiesAsync(db, decisions, ct);
            await SeedGrievancesAsync(db, persons, ct);
            await SeedTerminationsAsync(db, persons, ct);
        }

        await SeedClearancesAsync(db, ct);
    }

    private static async Task SeedClearancesAsync(HrmDbContext db, CancellationToken ct)
    {
        if (await db.HrmIrcClearances.AnyAsync(ct)) return;
        var terms = await db.HrmIrcTerminations.AsNoTracking().ToListAsync(ct);
        if (terms.Count == 0) return;

        foreach (var t in terms)
        {
            var items = HrLaborEnterpriseEngine.BuildDefaultClearanceChecklist(
                t.Id, t.Status == "اجراشده", t.EffectiveDate);
            db.HrmIrcClearances.AddRange(items);
        }
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ کمیته‌ها
    private static async Task<List<HrmIrcCommittee>> SeedCommitteesAsync(HrmDbContext db, CancellationToken ct)
    {
        var rows = new (string Code, string Title, string Kind, string Members, string Chair)[]
        {
            ("IRC-C1", "کمیتهٔ انضباطی بدوی", "بدوی",
                "مدیر منابع انسانی، مدیر حقوقی، سرپرست واحد، نمایندهٔ کارکنان", "مدیر منابع انسانی"),
            ("IRC-C2", "کمیتهٔ تجدیدنظر", "تجدیدنظر",
                "معاون اداری، مدیر منابع انسانی، مشاور حقوقی", "معاون اداری"),
        };
        var list = new List<HrmIrcCommittee>();
        foreach (var r in rows)
            list.Add(new HrmIrcCommittee
            {
                Code = r.Code, Title = r.Title, Kind = r.Kind, Members = r.Members,
                Chair = r.Chair, EstablishedDate = "1404/02/15", Status = "فعال"
            });
        db.HrmIrcCommittees.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ پرونده‌ها
    private static async Task<List<HrmIrcCase>> SeedCasesAsync(HrmDbContext db, List<int> persons, CancellationToken ct)
    {
        var rows = new (string Kind, string Subject, string Open, string? Close, string Status, int PersonIdx)[]
        {
            ("دادخواست", "مطالبهٔ اضافه‌کارایی معوق سال ۱۴۰۴", "1405/04/12", null, "در بررسی", 0),
            ("اختلاف", "اختلاف بر سر شرح وظایف با سرپرست واحد", "1405/05/03", null, "در بررسی", 2),
            ("شکایت", "شکایت از شرایط ایمنی محل کار", "1405/06/21", null, "باز", 4),
            ("بازرسی", "بازرسی ادارهٔ کار از دفاتر حضور و غیاب", "1405/07/08", "1405/07/25", "مختومه", 6),
            ("دادخواست", "اعتراض به کسر غیرمجاز از فیش حقوقی", "1405/06/02", "1405/07/18", "مختومه", 8),
            ("اختلاف", "اختلاف ساعت کاری شیفت شب", "1405/08/10", null, "باز", 10),
            ("شکایت", "شکایت از رفتار نامناسب سرپرست", "1405/08/22", null, "در بررسی", 12),
            ("بازرسی", "بازرسی ایمنی انبار مرکزی", "1405/09/01", null, "باز", 14),
            ("دادخواست", "مطالبهٔ حق مأموریت", "1405/03/19", "1405/05/20", "مختومه", 16),
            ("اختلاف", "اختلاف در محاسبهٔ سنوات", "1405/07/28", null, "ارجاع به مراجع", 18),
        };
        var list = new List<HrmIrcCase>();
        var n = 1;
        foreach (var r in rows)
        {
            list.Add(new HrmIrcCase
            {
                Code = $"IRC-CS-{Year}-{n:000}",
                PersonId = persons[r.PersonIdx % persons.Count],
                Kind = r.Kind, Subject = r.Subject,
                OpenDate = r.Open, CloseDate = r.Close,
                SlaDays = HrLaborEngine.SlaOf(r.Kind),
                Status = r.Status,
                Owner = "کارشناس روابط کار",
                Note = r.Close == null ? null : "با توافق طرفین و صورت‌جلسهٔ کمیته بسته شد"
            });
            n++;
        }
        db.HrmIrcCases.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ گردش رسیدگی
    private static async Task SeedCaseActionsAsync(HrmDbContext db, List<HrmIrcCase> cases, CancellationToken ct)
    {
        var rows = new List<HrmIrcCaseAction>();
        foreach (var c in cases)
        {
            var steps = c.Status == "مختومه" ? 4 : (c.Status == "باز" ? 1 : 2 + (c.Id % 2));
            for (var s = 1; s <= steps; s++)
            {
                var kind = s switch
                {
                    1 => "ثبت پرونده",
                    2 => "مکاتبه",
                    3 => "جلسه",
                    4 => "رأی",
                    _ => "مذاکره"
                };
                rows.Add(new HrmIrcCaseAction
                {
                    CaseId = c.Id, Step = s,
                    ActionDate = HrLaborEngine.DaysBetween(c.OpenDate, RefDate) > 20
                        ? "1405/07/15" : c.OpenDate,
                    Kind = kind,
                    Actor = s >= 4 ? "کمیتهٔ انضباطی بدوی" : "کارشناس روابط کار",
                    Summary = kind switch
                    {
                        "ثبت پرونده" => "پرونده تشکیل و مستندات اولیه دریافت شد",
                        "مکاتبه" => "استعلام از واحد حقوق و حضور و غیاب",
                        "جلسه" => "جلسهٔ رسیدگی با حضور طرفین برگزار شد",
                        "رأی" => "رأی کمیته صادر و به طرفین ابلاغ شد",
                        _ => "مذاکرهٔ سازشی با طرفین"
                    }
                });
            }
        }
        db.HrmIrcCaseActions.AddRange(rows);
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ تخلف‌ها
    private static async Task<List<HrmIrcViolation>> SeedViolationsAsync(HrmDbContext db, List<int> persons, CancellationToken ct)
    {
        var cats = new (string Cat, string Desc, string Sev)[]
        {
            ("تأخیر", "تأخیر مکرر بیش از ۳۰ دقیقه", "کم"),
            ("غیبت", "غیبت غیرموجه یک روز", "متوسط"),
            ("بی‌انضباطی", "عدم رعایت دستورالعمل داخلی", "متوسط"),
            ("ایمنی", "عدم استفاده از تجهیزات ایمنی", "شدید"),
            ("مالی", "مغایرت در گزارش هزینهٔ مأموریت", "شدید"),
        };
        var sources = new[] { "سرپرست", "حضور و غیاب", "گزارش همکاران", "بازرسی" };
        var list = new List<HrmIrcViolation>();
        for (var i = 0; i < 18; i++)
        {
            var c = cats[i % cats.Length];
            var pid = persons[(i * 5 + 3) % persons.Count];
            list.Add(new HrmIrcViolation
            {
                PersonId = pid, Code = $"IRC-V-{Year}-{i + 1:000}",
                Category = c.Cat, OccurredDate = $"1405/{(4 + i % 5):00}/{(3 + i * 2 % 25):00}",
                Description = c.Desc, Severity = c.Sev,
                Source = sources[i % sources.Length],
                Status = i % 5 == 0 ? "در رسیدگی" : (i % 3 == 0 ? "مختومه" : "ثبت‌شده")
            });
        }
        db.HrmIrcViolations.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ اخطارها
    private static async Task<List<HrmIrcWarning>> SeedWarningsAsync(HrmDbContext db, List<HrmIrcViolation> violations,
        List<HrmIrcCase> cases, CancellationToken ct)
    {
        var list = new List<HrmIrcWarning>();
        var picks = violations.Where((v, i) => i % 3 != 2).Take(12).ToList();
        var n = 1;
        foreach (var v in picks)
        {
            var kind = v.Severity == "شدید" ? "کتبی" : (v.Severity == "متوسط" ? "کتبی" : "شفاهی");
            var months = v.Severity == "شدید" ? 12 : (v.Severity == "متوسط" ? 6 : 3);
            var issue = v.OccurredDate;
            list.Add(new HrmIrcWarning
            {
                PersonId = v.PersonId, Code = $"IRC-W-{Year}-{n:000}",
                Kind = kind, Title = $"اخطار {kind} — {v.Category}",
                Reason = v.Description, IssueDate = issue, EffectiveMonths = months,
                Issuer = "سرپرست واحد",
                Status = HrLaborEngine.WarningStatusOf("فعال", issue, months, RefDate),
                RelatedCaseId = n <= cases.Count ? cases[n - 1].Id : null
            });
            n++;
        }
        db.HrmIrcWarnings.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ جلسات
    private static async Task<List<HrmIrcHearing>> SeedHearingsAsync(HrmDbContext db, List<HrmIrcCommittee> committees,
        List<HrmIrcCase> cases, List<int> persons, CancellationToken ct)
    {
        var rooms = new[] { "اتاق جلسات ۱", "اتاق جلسات ۲", "سالن کمیته" };
        var list = new List<HrmIrcHearing>();
        for (var i = 0; i < 8; i++)
        {
            var c = cases[i % cases.Count];
            var held = i < 5;
            list.Add(new HrmIrcHearing
            {
                CommitteeId = committees[i % committees.Count].Id,
                CaseId = c.Id,
                PersonId = c.PersonId ?? persons[i % persons.Count],
                HearingDate = held ? $"1405/{(6 + i % 3):00}/{(5 + i * 3):00}" : "1405/10/05",
                StartTime = held ? "09:00" : "11:00",
                Room = rooms[i % rooms.Length],
                Status = held ? "برگزارشده" : "در انتظار",
                Decision = held ? (i % 4 == 0 ? "تبرئه" : (i % 4 == 1 ? "تذکر کتبی" : "کسر حقوق")) : null,
                Minutes = held ? "طرفین حاضر شدند؛ مستندات بررسی و رأی صادر شد." : null
            });
        }
        db.HrmIrcHearings.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ آرا
    private static async Task<List<HrmIrcDecision>> SeedDecisionsAsync(HrmDbContext db, List<HrmIrcCase> cases,
        List<HrmIrcHearing> hearings, List<int> persons, List<HrmIrcViolation> violations, CancellationToken ct)
    {
        var list = new List<HrmIrcDecision>();
        var held = hearings.Where(h => h.Status == "برگزارشده").ToList();
        var kinds = new[] { "تبرئه", "تذکر", "اخطار", "کسر حقوق", "کسر حقوق", "تعلیق" };

        for (var i = 0; i < 10; i++)
        {
            var h = held.Count > 0 ? held[i % held.Count] : null;
            var v = violations[i % violations.Count];
            var kind = kinds[i % kinds.Length];
            var amount = HrLaborEngine.PenaltyAmountOf(120_000_000m, kind, v.Severity);
            list.Add(new HrmIrcDecision
            {
                CaseId = h?.CaseId ?? cases[i % cases.Count].Id,
                HearingId = h?.Id,
                PersonId = h?.PersonId ?? persons[i % persons.Count],
                Code = $"IRC-D-{Year}-{i + 1:000}",
                Kind = kind,
                Reason = $"مستند به گزارش {v.Source ?? "سرپرست"} و صورت‌جلسهٔ کمیته",
                Amount = amount,
                EffectiveDate = $"1405/{(8 + i % 2):00}/{(10 + i):00}",
                Status = kind == "تبرئه" || kind == "تذکر" ? "اجراشده" : (i % 3 == 0 ? "در انتظار اجرا" : "اجراشده"),
                ApprovedBy = "کمیتهٔ انضباطی بدوی"
            });
        }
        db.HrmIrcDecisions.AddRange(list);
        await db.SaveChangesAsync(ct);
        return list;
    }

    // ------------------------------------------------------------ جریمه‌ها (زنجیرهٔ فاز ۴)
    private static async Task SeedPenaltiesAsync(HrmDbContext db, List<HrmIrcDecision> decisions,
        CancellationToken ct)
    {
        var emps = await db.HrmEmpEmployments.AsNoTracking().ToListAsync(ct);
        var list = new List<HrmIrcPenalty>();

        foreach (var d in decisions.Where(x => x.Status == "اجراشده" && x.Amount > 0))
        {
            var baseSalary = emps.Where(e => e.PersonId == d.PersonId).OrderByDescending(e => e.Id)
                .Select(e => e.BaseSalary ?? 0m).FirstOrDefault();
            if (baseSalary > 0)
            {
                var capped = Math.Min(d.Amount, HrLaborEngine.PenaltyAmountOf(baseSalary, d.Kind, "شدید"));
                if (capped > 0) d.Amount = capped;
            }

            list.Add(new HrmIrcPenalty
            {
                DecisionId = d.Id, PersonId = d.PersonId, Year = Year, MonthNo = PayMonth,
                Amount = d.Amount, Kind = d.Kind == "تعلیق" ? "تعلیق" : "کسر حقوق",
                Reason = $"اجرای رأی {d.Code} — {d.Kind}", Status = "اعمال‌شده"
            });
        }
        if (list.Count == 0) return;
        db.HrmIrcPenalties.AddRange(list);
        await db.SaveChangesAsync(ct);

        // زنجیرهٔ واقعی: جریمه → تعدیلات فاز ۴ (کسور) → بازمحاسبهٔ فیش آذر
        foreach (var p in list.Where(p => p.Kind == "کسر حقوق" && p.Amount > 0))
        {
            var reason = p.Reason ?? "جریمهٔ انضباطی";
            var exists = await db.HrmPayAdjustments.AnyAsync(a => a.PersonId == p.PersonId && a.Year == Year
                && a.MonthNo == PayMonth && a.ComponentCode == "PENALTY" && a.Reason == reason, ct);
            if (exists) continue;
            db.HrmPayAdjustments.Add(new HrmPayAdjustment
            {
                PersonId = p.PersonId, Year = Year, MonthNo = PayMonth,
                ComponentCode = "PENALTY", Kind = "کسور", Amount = p.Amount,
                Reason = reason, Status = "تأیید", CreatedAt = DateTime.Now
            });
        }
        await db.SaveChangesAsync(ct);
        await HrPayrollEngine.CalculateAsync(db, Year, PayMonth, ct);
    }

    // ------------------------------------------------------------ شکایت‌ها
    private static async Task SeedGrievancesAsync(HrmDbContext db, List<int> persons, CancellationToken ct)
    {
        var rows = new (string Kind, string Subject, string Status, string Conf)[]
        {
            ("شرایط کار", "درخواست بازبینی تهویهٔ محل کار", "پاسخ‌داده", "عادی"),
            ("از سرپرست", "گلایه از برخورد نامناسب سرپرست شیفت", "در بررسی", "محرمانه"),
            ("حقوق و مزایا", "اعتراض به محاسبهٔ اضافه‌کاری", "پاسخ‌داده", "عادی"),
            ("از همکار", "اختلاف با همکار واحد انبار", "ثبت‌شده", "محرمانه"),
            ("شرایط کار", "درخواست تغییر شیفت به‌دلیل شرایط خانوادگی", "بسته", "عادی"),
            ("حقوق و مزایا", "پیگیری حق مأموریت پرداخت‌نشده", "بسته", "عادی"),
        };
        var list = new List<HrmIrcGrievance>();
        var n = 1;
        foreach (var r in rows)
        {
            list.Add(new HrmIrcGrievance
            {
                PersonId = persons[(n * 4) % persons.Count],
                Code = $"IRC-G-{Year}-{n:000}",
                Kind = r.Kind, Subject = r.Subject,
                SubmitDate = $"1405/{(6 + n % 3):00}/{(4 + n * 3):00}",
                Confidentiality = r.Conf, Handler = "کارشناس روابط کار",
                Status = r.Status,
                ResponseDays = r.Status is "پاسخ‌داده" or "بسته" ? 3 + n : 0
            });
            n++;
        }
        db.HrmIrcGrievances.AddRange(list);
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------ پایان خدمت
    private static async Task SeedTerminationsAsync(HrmDbContext db, List<int> persons, CancellationToken ct)
    {
        var emps = await db.HrmEmpEmployments.AsNoTracking().ToListAsync(ct);
        var leaving = emps.Where(e => e.Status == "پایان همکاری").Select(e => e.PersonId).Distinct().ToList();
        if (leaving.Count == 0) leaving = persons.Take(2).ToList();

        var list = new List<HrmIrcTermination>();
        var n = 1;
        foreach (var pid in leaving.Take(3))
        {
            var emp = emps.Where(e => e.PersonId == pid).OrderByDescending(e => e.Id).FirstOrDefault();
            var salary = emp?.BaseSalary ?? 100_000_000m;
            var tenureMonths = emp?.TenureMonths ?? 24;
            var years = Math.Max(1, tenureMonths / 12);
            var kind = n == 1 ? "استعفا" : (n == 2 ? "اخراج" : "پایان قرارداد");

            list.Add(new HrmIrcTermination
            {
                PersonId = pid, Code = $"IRC-T-{Year}-{n:000}", Kind = kind,
                RequestDate = "1405/08/10", EffectiveDate = "1405/09/15",
                NoticeDays = HrLaborEngine.NoticeDaysOf(kind),
                LastSalary = salary,
                SeverancePay = HrLaborEngine.SeveranceOf(salary, years),
                LeavePay = Math.Round(salary / 30m * (10 + n * 3), 0),
                Status = n == 1 ? "اجراشده" : (n == 2 ? "تأییدشده" : "در جریان"),
                Reason = kind switch
                {
                    "استعفا" => "درخواست شخصی کارمند",
                    "اخراج" => "رأی کمیتهٔ انضباطی",
                    _ => "اتمام مدت قرارداد"
                }
            });
            n++;
        }
        if (list.Count == 0) return;
        db.HrmIrcTerminations.AddRange(list);
        await db.SaveChangesAsync(ct);
    }
}
