using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;

namespace Inventory.Api.Modules.Hrm.Data.Seed;

/// <summary>
/// بذر فاز ۲ — ۲۴ پرسنل با پروندهٔ کامل (تماس، تحصیلات، سابقه، بانک، بیمه، مدارک، خانواده، تاریخچه).
/// داده قطعی است و اجرای دوباره ردیف تکراری نمی‌سازد (بر اساس PersonnelCode).
/// </summary>
public static class HrPersonnelSeeder
{
    private sealed record Row(
        string Code, string First, string Last, string Father, string Nid, string Birth,
        byte Gender, byte Marital, string Mil, string EduLevel, string Unit, string Pos,
        string Grade, string EmpType, string Contract, string Hire, string Status,
        decimal Salary, int Tenure, string Mobile, string City, string Bank, string Sheba,
        string Acct, string Field, string Inst, string FamLast);

    private static readonly Row[] Data =
    [
        new("HR-1001", "محمد", "احمدی", "حسن", "6383233564", "1353/07/02", 1, 2, "پایان خدمت", "کارشناسی", "OU-100", "POS-1001", "GR-A", "رسمی", "تمام‌وقت", "1400/05/11", "فعال", 85000000m, 64, "09121021153", "تهران", "بانک ملت", "IR081610890893757879820673", "3374216618193", "مهندسی کامپیوتر", "دانشگاه تهران", "کریمی"),
        new("HR-1002", "فاطمه", "محمدی", "عباس", "9077476864", "1354/09/08", 2, 1, "معاف پزشکی", "کارشناسی ارشد", "OU-200", "POS-2001", "GR-B", "پیمانی", "پاره‌وقت", "1400/04/17", "فعال", 94500000m, 68, "09128893381", "اراک", "بانک صادرات", "IR656698966710821130670426", "5842074922594", "حسابداری", "دانشگاه شریف", "موسوی"),
        new("HR-1003", "رضا", "رضایی", "ابراهیم", "7839124072", "1370/06/05", 1, 1, "معاف تحصیلی", "کاردانی", "OU-300", "POS-3001", "GR-C", "قراردادی", "پروژه‌ای", "1403/10/15", "فعال", 104000000m, 31, "09121392109", "اصفهان", "بانک تجارت", "IR089775755125316888713193", "3498969416059", "مدیریت بازرگانی", "دانشگاه اراک", "حسینی"),
        new("HR-1004", "سحر", "کریمی", "اسماعیل", "7096690780", "1369/04/18", 2, 2, "مشمول", "دکتری", "OU-400", "POS-4001", "GR-D", "ساعتی", "تمام‌وقت", "1396/09/26", "آزمایشی", 113500000m, 113, "09121462561", "مشهد", "بانک پاسارگاد", "IR429438460839159823520008", "6552458123501", "مهندسی صنایع", "آزاد تهران مرکز", "صادقی"),
        new("HR-1005", "امیر", "موسوی", "جواد", "7315763259", "1368/03/27", 1, 1, "پایان خدمت", "دیپلم", "OU-500", "POS-5001", "GR-A", "رسمی", "پاره‌وقت", "1401/10/07", "مرخصی بدون حقوق", 123000000m, 51, "09124247277", "تبریز", "بانک سامان", "IR695518230740554554918466", "3233611597305", "حقوق", "دانشگاه علم و صنعت", "نوری"),
        new("HR-1006", "نیلوفر", "حسینی", "کاظم", "7498323140", "1352/09/15", 2, 1, "معاف پزشکی", "کارشناسی", "OU-600", "POS-6002", "GR-B", "پیمانی", "پروژه‌ای", "1401/11/21", "پایان همکاری", 132500000m, 52, "09127024036", "شیراز", "بانک ملی", "IR342900995740695935371123", "0634243194125", "روان‌شناسی", "دانشگاه اصفهان", "علوی"),
        new("HR-1007", "سعید", "صادقی", "ناصر", "3597446172", "1374/10/06", 1, 2, "معاف تحصیلی", "کارشناسی ارشد", "OU-700", "POS-7001", "GR-C", "قراردادی", "تمام‌وقت", "1397/05/14", "فعال", 142000000m, 106, "09124663536", "تهران", "بانک ملت", "IR739817159588718497591793", "8115523600558", "برق", "دانشگاه تهران", "شریفی"),
        new("HR-1008", "پریسا", "نوری", "قاسم", "2146287755", "1362/04/15", 2, 1, "مشمول", "کاردانی", "OU-800", "POS-8001", "GR-D", "ساعتی", "پاره‌وقت", "1401/12/08", "فعال", 151500000m, 57, "09126030158", "اراک", "بانک صادرات", "IR170935781973915868826078", "0947888684056", "عمران", "دانشگاه شریف", "قاسمی"),
        new("HR-1009", "کامران", "علوی", "منصور", "3335016106", "1355/02/03", 1, 1, "پایان خدمت", "دکتری", "OU-900", "POS-9001", "GR-A", "رسمی", "پروژه‌ای", "1397/12/24", "فعال", 161000000m, 102, "09128423141", "اصفهان", "بانک تجارت", "IR667810191450557305743258", "9137631029181", "مهندسی کامپیوتر", "دانشگاه اراک", "طاهری"),
        new("HR-1010", "سمیرا", "شریفی", "یدالله", "4841363548", "1354/09/24", 2, 2, "معاف پزشکی", "دیپلم", "OU-100", "POS-1002", "GR-B", "پیمانی", "تمام‌وقت", "1402/02/17", "آزمایشی", 85000000m, 40, "09126057948", "مشهد", "بانک پاسارگاد", "IR405738534181455143738346", "1748180628576", "حسابداری", "آزاد تهران مرکز", "فرهادی"),
        new("HR-1011", "یاسر", "قاسمی", "غلامرضا", "2341432313", "1358/01/24", 1, 1, "معاف تحصیلی", "کارشناسی", "OU-200", "POS-2001", "GR-C", "قراردادی", "پاره‌وقت", "1394/02/18", "مرخصی بدون حقوق", 94500000m, 142, "09126895637", "تبریز", "بانک سامان", "IR715953976156879794734954", "2779709959279", "مدیریت بازرگانی", "دانشگاه علم و صنعت", "جعفری"),
        new("HR-1012", "نرگس", "طاهری", "محسن", "2862876058", "1383/01/14", 2, 1, "مشمول", "کارشناسی ارشد", "OU-300", "POS-3001", "GR-D", "ساعتی", "پروژه‌ای", "1401/10/13", "پایان همکاری", 104000000m, 58, "09124542574", "شیراز", "بانک ملی", "IR246417989560283583467039", "0134583206651", "مهندسی صنایع", "دانشگاه اصفهان", "بیات"),
        new("HR-1013", "محمد", "فرهادی", "حسن", "8978800624", "1381/05/27", 1, 2, "پایان خدمت", "کاردانی", "OU-400", "POS-4001", "GR-A", "رسمی", "تمام‌وقت", "1403/07/04", "فعال", 113500000m, 27, "09127466333", "تهران", "بانک ملت", "IR683112877625717796226232", "4258671636070", "حقوق", "دانشگاه تهران", "کاظمی"),
        new("HR-1014", "فاطمه", "جعفری", "عباس", "6105860110", "1364/07/19", 2, 1, "معاف پزشکی", "دکتری", "OU-500", "POS-5001", "GR-B", "پیمانی", "پاره‌وقت", "1395/06/07", "فعال", 123000000m, 124, "09120097196", "اراک", "بانک صادرات", "IR762391683711321123550971", "0418170772167", "روان‌شناسی", "دانشگاه شریف", "مرادی"),
        new("HR-1015", "رضا", "بیات", "ابراهیم", "6615488918", "1380/07/02", 1, 1, "معاف تحصیلی", "دیپلم", "OU-600", "POS-6001", "GR-C", "قراردادی", "پروژه‌ای", "1398/03/20", "فعال", 132500000m, 85, "09123043592", "اصفهان", "بانک تجارت", "IR801308647291880764532029", "3887083655780", "برق", "دانشگاه اراک", "زمانی"),
        new("HR-1016", "سحر", "کاظمی", "اسماعیل", "8340627184", "1379/11/01", 2, 2, "مشمول", "کارشناسی", "OU-700", "POS-7001", "GR-D", "ساعتی", "تمام‌وقت", "1402/03/10", "آزمایشی", 142000000m, 45, "09127335320", "مشهد", "بانک پاسارگاد", "IR436652949306816081359426", "7593276188902", "عمران", "آزاد تهران مرکز", "سلیمانی"),
        new("HR-1017", "امیر", "مرادی", "جواد", "8734738658", "1375/03/26", 1, 1, "پایان خدمت", "کارشناسی ارشد", "OU-800", "POS-8001", "GR-A", "رسمی", "پاره‌وقت", "1400/10/09", "مرخصی بدون حقوق", 151500000m, 69, "09127595759", "تبریز", "بانک سامان", "IR782612733557977976074201", "2348039471811", "مهندسی کامپیوتر", "دانشگاه علم و صنعت", "هاشمی"),
        new("HR-1018", "نیلوفر", "زمانی", "کاظم", "3176033136", "1375/12/05", 2, 1, "معاف پزشکی", "کاردانی", "OU-900", "POS-9002", "GR-B", "پیمانی", "پروژه‌ای", "1396/07/24", "پایان همکاری", 161000000m, 115, "09125802484", "شیراز", "بانک ملی", "IR836463390111160511231098", "0768177587759", "حسابداری", "دانشگاه اصفهان", "بهرامی"),
        new("HR-1019", "سعید", "سلیمانی", "ناصر", "2893705265", "1369/07/13", 1, 2, "معاف تحصیلی", "دکتری", "OU-100", "POS-1001", "GR-C", "قراردادی", "تمام‌وقت", "1399/12/17", "فعال", 85000000m, 82, "09128096276", "تهران", "بانک ملت", "IR783126325466361894000243", "1583989799369", "مدیریت بازرگانی", "دانشگاه تهران", "یوسفی"),
        new("HR-1020", "پریسا", "هاشمی", "قاسم", "3200431416", "1373/02/06", 2, 1, "مشمول", "دیپلم", "OU-200", "POS-2001", "GR-D", "ساعتی", "پاره‌وقت", "1399/05/20", "فعال", 94500000m, 83, "09122272444", "اراک", "بانک صادرات", "IR259136915607018313629437", "7214636807529", "مهندسی صنایع", "دانشگاه شریف", "اکبری"),
        new("HR-1021", "کامران", "بهرامی", "منصور", "6092290185", "1365/02/15", 1, 1, "پایان خدمت", "کارشناسی", "OU-300", "POS-3001", "GR-A", "رسمی", "پروژه‌ای", "1394/11/08", "فعال", 104000000m, 136, "09129820245", "اصفهان", "بانک تجارت", "IR900843025250909052517826", "0467792330724", "حقوق", "دانشگاه اراک", "ملکی"),
        new("HR-1022", "سمیرا", "یوسفی", "یدالله", "5938541345", "1368/07/24", 2, 2, "معاف پزشکی", "کارشناسی ارشد", "OU-400", "POS-4001", "GR-B", "پیمانی", "تمام‌وقت", "1403/09/17", "آزمایشی", 113500000m, 26, "09125736752", "مشهد", "بانک پاسارگاد", "IR436860169649090078541134", "4417439890076", "روان‌شناسی", "آزاد تهران مرکز", "احمدی"),
        new("HR-1023", "یاسر", "اکبری", "غلامرضا", "5218108248", "1353/02/15", 1, 1, "معاف تحصیلی", "کاردانی", "OU-500", "POS-5001", "GR-C", "قراردادی", "پاره‌وقت", "1394/11/05", "مرخصی بدون حقوق", 123000000m, 140, "09127716079", "تبریز", "بانک سامان", "IR117450964304291163350231", "5746684613112", "برق", "دانشگاه علم و صنعت", "محمدی"),
        new("HR-1024", "نرگس", "ملکی", "محسن", "1988228610", "1355/10/01", 2, 1, "مشمول", "دکتری", "OU-600", "POS-6002", "GR-D", "ساعتی", "پروژه‌ای", "1398/03/02", "پایان همکاری", 132500000m, 91, "09120010805", "شیراز", "بانک ملی", "IR585568685361891069778526", "1347384538618", "عمران", "دانشگاه اصفهان", "رضایی"),
    ];

    public static async Task SeedAsync(HrmDbContext db, CancellationToken ct = default)
    {
        var company = await db.HrmBaseCompanies.OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (company == null) return;                       // فاز ۱ هنوز بذر نشده
        if (await db.HrmEmpPersons.AnyAsync(ct)) return;

        var units = await db.HrmBaseOrgUnits.ToDictionaryAsync(x => x.Code, x => x.Id, ct);
        var positions = await db.HrmBasePositions.ToDictionaryAsync(x => x.Code, x => x.Id, ct);
        var grades = await db.HrmBaseGrades.ToDictionaryAsync(x => x.Code, x => x.Id, ct);
        var branch = await db.HrmBaseBranches.OrderBy(x => x.Id).FirstOrDefaultAsync(ct);

        var index = 0;
        foreach (var r in Data)
        {
            index++;
            var person = new HrmEmpPerson
            {
                PersonnelCode = r.Code, FirstName = r.First, LastName = r.Last, FatherName = r.Father,
                NationalId = r.Nid, BirthCertNo = (1000 + index).ToString(),
                BirthDate = r.Birth, BirthPlace = r.City, Gender = r.Gender, MaritalStatus = r.Marital,
                MilitaryStatus = r.Gender == 2 ? null : r.Mil, EducationLevel = r.EduLevel,
                Email = $"emp{index:000}@forougharya.ir", IsActive = r.Status != "پایان همکاری",
                CreatedAt = DateTime.UtcNow
            };
            db.HrmEmpPersons.Add(person);
            await db.SaveChangesAsync(ct);                 // برای گرفتن Id

            var unitId = units.TryGetValue(r.Unit, out var u) ? u : (int?)null;
            var posId = positions.TryGetValue(r.Pos, out var p) ? p : (int?)null;
            var gradeId = grades.TryGetValue(r.Grade, out var g) ? g : (int?)null;

            db.HrmEmpEmployments.Add(new HrmEmpEmployment
            {
                PersonId = person.Id, CompanyId = company.Id, BranchId = branch?.Id,
                OrgUnitId = unitId, PositionId = posId, GradeId = gradeId,
                EmploymentType = r.EmpType, ContractType = r.Contract, HireDate = r.Hire,
                ProbationEnd = r.Status == "آزمایشی" ? "1405/12/29" : null,
                EndDate = r.Status == "پایان همکاری" ? "1405/06/31" : null,
                WorkLocation = r.City,
                ShiftType = index % 5 == 0 ? "شیفت شب" : "اداری ۸–۱۶",
                Status = r.Status, BaseSalary = r.Salary, TenureMonths = r.Tenure
            });

            db.HrmEmpContacts.Add(new HrmEmpContact
            {
                PersonId = person.Id, Mobile = r.Mobile, Phone = "021-" + (33000000 + index * 137),
                Email = $"emp{index:000}@forougharya.ir",
                Address = $"{r.City}، خیابان اصلی، پلاک {index * 7}",
                PostalCode = (1111111111 + index * 12345).ToString(),
                City = r.City, EmergencyName = $"{r.FamLast}", EmergencyPhone = "0918" + (1000000 + index * 97),
                EmergencyRelation = index % 3 == 0 ? "همسر" : (index % 3 == 1 ? "پدر" : "برادر")
            });

            db.HrmEmpEducations.Add(new HrmEmpEducation
            {
                PersonId = person.Id, DegreeLevel = r.EduLevel, Field = r.Field, Institution = r.Inst,
                StartYear = 1370 + (index % 12), EndYear = 1374 + (index % 12),
                Gpa = Math.Round(13m + (index % 7), 2), IsMain = true, CertificateNo = $"EDU-{2000 + index}"
            });

            db.HrmEmpExperiences.Add(new HrmEmpExperience
            {
                PersonId = person.Id, CompanyName = $"شرکت نمونهٔ {index}",
                JobTitle = index % 2 == 0 ? "کارشناس" : "کارشناس ارشد",
                FromDate = "1390/01/15", ToDate = "1393/12/29", Months = 36 + (index % 12),
                LeaveReason = "بهبود شرایط", LastSalary = 45000000 + index * 1000000, IsVerified = index % 4 != 0
            });

            db.HrmEmpBanks.Add(new HrmEmpBank
            {
                PersonId = person.Id, BankName = r.Bank, AccountNo = r.Acct, Sheba = r.Sheba,
                BranchName = $"شعبهٔ مرکزی {r.City}", AccountType = "جاری", IsPrimary = true
            });

            db.HrmEmpInsurances.Add(new HrmEmpInsurance
            {
                PersonId = person.Id, InsuranceType = "تأمین اجتماعی",
                InsuranceNo = (9000000000 + index).ToString(), StartDate = r.Hire,
                RecordMonths = r.Tenure, IsExempt = false, CoverageRate = 7m
            });

            db.HrmEmpDocuments.Add(new HrmEmpDocument
            {
                PersonId = person.Id, DocType = DocTypes[index % DocTypes.Length], Title = "مدرک " + DocTypes[index % DocTypes.Length],
                DocNo = $"DOC-{3000 + index}", IssueDate = r.Birth,
                ExpireDate = index % 3 == 0 ? "1410/12/29" : null,
                FilePath = $"/hr-docs/{r.Code}/doc-{index}.pdf",
                IsVerified = index % 5 != 0, VerifiedBy = index % 5 != 0 ? "مدیر منابع انسانی" : null
            });
            db.HrmEmpDocuments.Add(new HrmEmpDocument
            {
                PersonId = person.Id, DocType = "قرارداد کار", Title = "نسخهٔ امضاشدهٔ قرارداد",
                DocNo = $"CTR-{4000 + index}", IssueDate = r.Hire,
                FilePath = $"/hr-docs/{r.Code}/contract.pdf", IsVerified = true, VerifiedBy = "کارگزینی"
            });

            db.HrmEmpFamilies.Add(new HrmEmpFamily
            {
                PersonId = person.Id, FullName = $"{r.FamLast} {r.First}",
                Relation = r.Marital == 1 ? "همسر" : "مادر", BirthDate = "1360/05/12",
                NationalId = "00" + r.Nid[2..], IsDependent = r.Marital == 1, IsInsuranceCovered = r.Marital == 1
            });

            db.HrmEmpStatusLogs.Add(new HrmEmpStatusLog
            {
                PersonId = person.Id, ActionDate = r.Hire, ActionKind = "استخدام",
                ToStatus = "آزمایشی", ToUnitId = unitId, ToPositionId = posId,
                Note = "ورود اولیهٔ پرسنل به سازمان", ActorName = "کارگزینی"
            });
            if (r.Status != "آزمایشی")
                db.HrmEmpStatusLogs.Add(new HrmEmpStatusLog
                {
                    PersonId = person.Id, ActionDate = "1405/01/05", ActionKind = "تثبیت وضعیت",
                    FromStatus = "آزمایشی", ToStatus = r.Status, FromUnitId = unitId, ToUnitId = unitId,
                    Note = "پایان دورهٔ آزمایشی", ActorName = "مدیر منابع انسانی"
                });

            await db.SaveChangesAsync(ct);
        }
    }

    public static readonly string[] DocTypes =
    [
        "شناسنامه",
        "کارت ملی",
        "مدرک تحصیلی",
        "قرارداد کار",
        "گواهی عدم سوءپیشینه",
        "بیمه‌نامه",
    ];
}
