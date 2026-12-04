using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;

// =========================================================================
// مجموعه تست‌های واحد هستهٔ ماژول «منابع انسانی پیشرفته (HRM)»
// اجرا: dotnet run --project inventory/tests/HrmCoreTests
// =========================================================================

var passed = 0;
var failed = 0;

void Check(string name, bool condition, string? detail = null)
{
    if (condition)
    {
        passed++;
        Console.WriteLine($"  [PASS] {name}");
    }
    else
    {
        failed++;
        Console.WriteLine($"  [FAIL] {name}" + (detail == null ? "" : $" -> {detail}"));
    }
}

Console.WriteLine("=== HRM Core Automated Test Suite ===");

// 1. HrmPersianCalendar — Leap year & exact month/year lengths
Check("Calendar: 1403 is leap year (366 days, Esfand=30)",
    HrmPersianCalendar.IsLeapYear(1403)
    && HrmPersianCalendar.DaysInYear(1403) == 366
    && HrmPersianCalendar.DaysInMonth(1403, 12) == 30);

Check("Calendar: 1404 is non-leap year (365 days, Esfand=29)",
    !HrmPersianCalendar.IsLeapYear(1404)
    && HrmPersianCalendar.DaysInYear(1404) == 365
    && HrmPersianCalendar.DaysInMonth(1404, 12) == 29);

Check("Calendar: MonthEndDate formats Esfand 1403 & 1404 accurately",
    HrmPersianCalendar.MonthEndDate(1403, 12) == "1403/12/30"
    && HrmPersianCalendar.MonthEndDate(1404, 12) == "1404/12/29");

Check("Calendar: DaysBetween exact span across full non-leap year = 364",
    HrmPersianCalendar.DaysBetween("1404/01/01", "1404/12/29") == 364);

Check("Calendar: Persian/Arabic digit normalization",
    HrmPersianCalendar.NormalizeDigits("۱۴۰۵/۰۹/۱۲") == "1405/09/12");

// 2. HrIranLaborCalculator — Night work & Shift rates
Check("Labor: Night work 22:00..06:00 full overnight shift (21:00 -> 07:00 = 480 min)",
    HrIranLaborCalculator.CalculateNightMinutes("21:00", "07:00") == 480);

Check("Labor: Daytime shift 08:00..16:30 has 0 night minutes",
    HrIranLaborCalculator.CalculateNightMinutes("08:00", "16:30") == 0);

Check("Labor: Partial night shift 18:00..23:30 has 90 night minutes",
    HrIranLaborCalculator.CalculateNightMinutes("18:00", "23:30") == 90);

Check("Labor: Shift bonus rates Art. 56 (10% / 15% / 22.5%)",
    HrIranLaborCalculator.ResolveShiftBonusRate("دونوبته", null).Rate == 0.10m
    && HrIranLaborCalculator.ResolveShiftBonusRate("سه‌نوبته", null).Rate == 0.15m
    && HrIranLaborCalculator.ResolveShiftBonusRate("صبح و شب", null).Rate == 0.225m);

// 3. HrStatutoryExportService — National ID & ISO-7064 MOD-97 Sheba
Check("Statutory: Valid Iranian National ID accepted (0013542419)",
    HrStatutoryExportService.IsValidNationalId("0013542419"));

Check("Statutory: Repeated-digit National ID rejected (1111111111)",
    !HrStatutoryExportService.IsValidNationalId("1111111111"));

Check("Statutory: Bad checksum National ID rejected (0013542418)",
    !HrStatutoryExportService.IsValidNationalId("0013542418"));

Check("Statutory: Valid Iranian Sheba IBAN passes ISO-7064 MOD-97",
    HrStatutoryExportService.IsValidSheba("IR820540102680020817909002"));

Check("Statutory: Invalid Sheba IBAN fails MOD-97",
    !HrStatutoryExportService.IsValidSheba("IR820540102680020817909003"));

// 4. HrPayrollAccountingService — Double-Entry Debit == Credit invariant
var bal = HrPayrollAccountingService.ComputeBalancedTotals(
    sumNet: 412_500_000m,
    sumInsEmployee: 35_000_000m,
    sumInsEmployer: 115_000_000m,
    sumTax: 27_500_000m,
    sumLoan: 25_000_000m);
Check("Accounting GL: Double-entry payroll voucher strictly balanced (Debit == Credit)",
    bal.TotalDebit == bal.TotalCredit
    && bal.TotalDebit == 615_000_000m
    && bal.InsurancePayableCredit == 150_000_000m);

// 5. HrBiometricSyncService — ZKTeco attlog.dat & CSV parsers
var zkSample = "1001\t2026-03-21 08:04:12\t1\t0\n1001\t2026-03-21 16:48:00\t1\t1\n";
var (zkFmt, zkRows) = HrBiometricSyncService.ParseRawContent(zkSample);
Check("Biometric: ZKTeco attlog.dat Gregorian -> Jalali (1405/01/01) + In/Out",
    zkFmt.Contains("ZKTeco")
    && zkRows.Count == 2
    && zkRows[0].WorkDate == "1405/01/01"
    && zkRows[0].PunchTime == "08:04"
    && zkRows[0].Kind == "ورود"
    && zkRows[1].Kind == "خروج");

var csvSample = "کد پرسنلی,تاریخ شمسی,ساعت,نوع\nEMP-1002,۱۴۰۵/۰۹/۱۵,۰۸:۱۵,ورود\nEMP-1002,bad-date,17:00,خروج\n";
var (_, csvRows) = HrBiometricSyncService.ParseRawContent(csvSample);
Check("Biometric: CSV Persian digits + invalid date error detection",
    csvRows.Count == 2
    && csvRows[0].Error == null
    && csvRows[0].WorkDate == "1405/09/15"
    && csvRows[0].PunchTime == "08:15"
    && csvRows[1].Error != null);


// 6. HrOfficialPayslipService — Persian Words & Print HTML XSS safety
Check("Payslip: NumberToPersianWords(0) == صفر",
    HrOfficialPayslipService.NumberToPersianWords(0) == "صفر");

Check("Payslip: NumberToPersianWords(412_500_000) exact Persian wording",
    HrOfficialPayslipService.NumberToPersianWords(412_500_000) == "چهارصد و دوازده میلیون و پانصد هزار");

var sampleSlip = new HrOfficialPayslipService.PayslipPrintData(
    "شرکت نمونه <آزمایشی>", "شرکت نمونه", "10101234567", 1405, 9, "آذر ۱۴۰۵",
    "EMP-1001", "علی رضایی", "0013542419", "فنی", "مهندس ارشد", "رسمی",
    "12345678", "ملت", "IR820540102680020817909002",
    new HrmPayPayslip { Id = 7, Year = 1405, MonthNo = 9, WorkDays = 26, PresentDays = 26, GrossAmount = 250_000_000m, InsuranceEmployer = 50_000_000m, NetAmount = 215_000_000m, Status = "تأیید" },
    new List<HrmPayPayslipLine> { new() { Kind = "مزایا", Title = "حقوق پایه", Basis = "حکم", Amount = 250_000_000m } },
    new List<HrmPayPayslipLine> { new() { Kind = "کسور", Title = "بیمه و مالیات", Basis = "قانونی", Amount = 35_000_000m } });
var html = HrOfficialPayslipService.BuildDocumentHtml(new List<HrOfficialPayslipService.PayslipPrintData> { sampleSlip }, "فیش تستی");
Check("Payslip: HTML contains Persian amount in words, print CSS, and encodes XSS tags",
    html.Contains("@media print")
    && html.Contains("دویست و پانزده میلیون ریال")
    && !html.Contains("<آزمایشی>")
    && html.Contains("&lt;آزمایشی&gt;"));

// 7. HrSmartAlertsService — Jalali Birthday countdown & Nowruz wraparound
Check("SmartAlerts: Birthday today returns 0 days remaining",
    HrSmartAlertsService.DaysUntilNextJalaliBirthday("1372/09/15", "1405/09/15") == 0);

Check("SmartAlerts: Birthday wraparound across Nowruz (1405/12/25 -> 1406/01/03 = 7 days)",
    HrSmartAlertsService.DaysUntilNextJalaliBirthday("1370/01/03", "1405/12/25") == 7);

// 8. HrGeofenceService — Haversine distance & Geofence evaluation (AllowWithFlag + IP Whitelist)
var distZero = HrGeofenceService.HaversineMeters(35.7219, 51.3347, 35.7219, 51.3347);
Check("Geofence: Same coordinate distance is 0m", distZero == 0);

var distTehran = HrGeofenceService.HaversineMeters(35.7219, 51.3347, 35.7237, 51.3347); // ~200m North
Check("Geofence: ~200m north distance is within 190..210m", distTehran >= 190 && distTehran <= 210);

var testZones = new List<HrmAttGeofence>
{
    new() { Id = 1, Code = "HQ", Title = "دفتر مرکزی", Latitude = 35.7219, Longitude = 51.3347, RadiusMeters = 150, RequireSelfie = true, OutsidePolicy = "AllowWithFlag", AllowedIpPrefixes = "192.168.10.", IsActive = true }
};

var insideEval = HrGeofenceService.EvaluateLocation(testZones, null, 35.7224, 51.3347, 15, "10.0.0.5");
Check("Geofence: Inside 150m radius returns IsInside=true without outside flag",
    insideEval.HasZones && insideEval.IsInside && !insideEval.MatchedByIp && insideEval.NearestZone?.Id == 1);

var outsideEval = HrGeofenceService.EvaluateLocation(testZones, null, 35.7300, 51.3347, 15, "10.0.0.5");
Check("Geofence: Outside radius returns IsInside=false with AllowWithFlag and RiskFlag",
    outsideEval.HasZones && !outsideEval.IsInside && outsideEval.Policy == "AllowWithFlag" && (outsideEval.RiskFlag?.Contains("خارج از محدوده") ?? false));

var ipEval = HrGeofenceService.EvaluateLocation(testZones, null, null, null, null, "192.168.10.42");
Check("Geofence: Matching office IP prefix accepts indoor punch",
    ipEval.HasZones && ipEval.IsInside && ipEval.MatchedByIp && ipEval.DistanceMeters == 0);

// 9. HrTrainingIsoEngine — Cost Estimate Direct + Indirect totals
var estSample = new HrmLmsCostEstimate
{
    Headcount = 10, Hours = 16,
    InstructorFee = 30_000_000m, VenueFee = 5_000_000m, CateringFee = 8_000_000m,
    MaterialsFee = 2_000_000m, ExamCertFee = 1_500_000m, TravelMiscFee = 1_500_000m,
    IndirectCost = 12_000_000m
};
HrTrainingIsoEngine.ComputeEstimateTotals(estSample);
Check("TrainingISO: Direct cost sum is 48,000,000 and TotalEstimated (direct+indirect) is 60,000,000",
    estSample.TotalDirect == 48_000_000m && estSample.TotalEstimated == 60_000_000m);

// 10. HrTrainingStage2Engine — Schedule Conflict Detection, Kirkpatrick L1-L4 & Certificate Eligibility
var s2Courses = new Dictionary<int, HrmLmsCourse>
{
    [1] = new() { Id = 1, Code = "C1", Title = "دوره اول", InstructorId = 7 },
    [2] = new() { Id = 2, Code = "C2", Title = "دوره دوم", InstructorId = 7 }
};
var s2Sessions = new List<HrmLmsSession>
{
    new() { Id = 10, CourseId = 1, SessionDate = "1405/09/20", StartTime = "09:00", EndTime = "12:00", Room = "سالن ۱", Status = "در انتظار" },
    new() { Id = 11, CourseId = 2, SessionDate = "1405/09/20", StartTime = "11:00", EndTime = "13:00", Room = "سالن ۱", Status = "در انتظار" }
};
var s2Conflicts = HrTrainingStage2Engine.DetectScheduleConflicts(
    s2Sessions, s2Courses,
    new Dictionary<int, string> { [7] = "دکتر راد" },
    new Dictionary<int, HashSet<int>> { [1] = new() { 101 }, [2] = new() { 101 } },
    new Dictionary<int, string> { [101] = "علی رضایی" });
Check("TrainingStage2: Detects instructor, room, and learner conflicts simultaneously",
    s2Conflicts.Count == 3 && s2Conflicts.Any(c => c.Kind == "مدرس") && s2Conflicts.Any(c => c.Kind == "مکان") && s2Conflicts.Any(c => c.Kind == "فراگیر"));

var evL2 = new HrmLmsEvaluation { Level = 2, PreTestScore = 40m, PostTestScore = 85m };
HrTrainingStage2Engine.ComputeEvaluationScores(evL2);
Check("TrainingStage2: Kirkpatrick L2 learning gain is +45 and normalized gain is 75%",
    evL2.LearningGain == 45m && HrTrainingStage2Engine.ComputeNormalizedGain(40m, 85m) == 75m);

var evL4 = new HrmLmsEvaluation { Level = 4, BaseCost = 50_000_000m, EstimatedBenefit = 125_000_000m };
HrTrainingStage2Engine.ComputeEvaluationScores(evL4);
Check("TrainingStage2: Kirkpatrick L4 Phillips ROI is 150%",
    evL4.RoiPercent == 150m);

Check("TrainingStage2: Certificate eligibility enforces 75% attendance & Jalali expiry math",
    HrTrainingStage2Engine.IsEligibleForCertificate(80m, 85, true)
    && !HrTrainingStage2Engine.IsEligibleForCertificate(60m, 85, true)
    && HrTrainingStage2Engine.AddJalaliMonths("1405/09/15", 18) == "1407/03/15");

// 11. Phase 7 — HrWelfareEnterpriseEngine (Loan Schedule, Insurance Split, Claim Deductible — Rial)
var sampleLoan = new HrmWelLoan
{
    PrincipalAmount = 120_000_000m, AnnualFeePercent = 4m, InstallmentsCount = 12,
    StartYear = 1405, StartMonth = 10
};
var loanSchedule = HrWelfareEnterpriseEngine.BuildLoanSchedule(sampleLoan);
Check("WelfareP7: Loan schedule sums exactly to TotalRepayable (124,800,000 Rial) with Shamsi rollover",
    loanSchedule.Count == 12
    && sampleLoan.TotalRepayable == 124_800_000m
    && loanSchedule.Sum(x => x.Amount) == sampleLoan.TotalRepayable
    && loanSchedule[3].DueYear == 1406 && loanSchedule[3].DueMonth == 1);

var sampleIns = new HrmWelInsurance { DependentsCount = 2, MonthlyPerPerson = 6_000_000m, CompanySharePercent = 70m };
HrWelfareEnterpriseEngine.ComputeInsuranceSplit(sampleIns);
Check("WelfareP7: Insurance split computes 3 covered lives = 18,000,000 Rial (70% company / 30% employee)",
    sampleIns.TotalMonthlyPremium == 18_000_000m
    && sampleIns.CompanyMonthlyShare == 12_600_000m
    && sampleIns.EmployeeMonthlyShare == 5_400_000m);

Check("WelfareP7: Insurance claim deductible (10%) & ceiling cap calculation in Rials",
    HrWelfareEnterpriseEngine.ComputeClaimApprovedAmount(20_000_000m, 10m, 50_000_000m) == 18_000_000m
    && HrWelfareEnterpriseEngine.ComputeClaimApprovedAmount(80_000_000m, 10m, 50_000_000m) == 50_000_000m);

// 12. Phase 8 — HrLaborEnterpriseEngine (Iran Labor Law Exit Settlement, Phase 7 Loan Offset & 5-Unit Clearance)
var exitCalc = HrLaborEnterpriseEngine.ComputeExitSettlement(
    monthlyBaseSalary: 180_000_000m,
    serviceDays: 730,          // 2 years -> 360,000,000 severance
    unusedLeaveDays: 10,       // 10 * 6,000,000 = 60,000,000
    currentYearWorkedDays: 365,// 60 * 6,000,000 = 360,000,000 Eid bonus
    unpaidSalary: 0m,
    activeLoanRemaining: 80_000_000m,
    clearanceDebts: 10_000_000m,
    otherDeductions: 0m);
Check("LaborP8: Exit settlement calculates Severance + Leave + Eid - Phase7 Loans accurately in Rials",
    exitCalc.SeverancePay == 360_000_000m
    && exitCalc.LeaveEncashmentPay == 60_000_000m
    && exitCalc.ProRataEidBonus == 360_000_000m
    && exitCalc.GrossEntitlement == 780_000_000m
    && exitCalc.TotalDeductions == 90_000_000m
    && exitCalc.NetPayable == 690_000_000m
    && exitCalc.NetPayableWords.EndsWith("ریال"));

var defaultClr = HrLaborEnterpriseEngine.BuildDefaultClearanceChecklist(1, alreadyExecuted: false, effectiveDate: "1405/09/14");
Check("LaborP8: Default clearance builds 5 units and blocks finalization until all 5 are approved",
    defaultClr.Count == 5 && !HrLaborEnterpriseEngine.IsClearanceComplete(defaultClr));

foreach (var c in defaultClr) c.Status = "تأییدشده";
Check("LaborP8: Clearance completes once all 5 units approve",
    HrLaborEnterpriseEngine.IsClearanceComplete(defaultClr));

// 13. Phase 9 — HrReportEnterpriseEngine (Shamsi Range, Unit Scorecard, Real Excel .xlsx & UTF-8 BOM CSV)
Check("ReportP9: Shamsi date range filter validates boundaries accurately",
    HrReportEnterpriseEngine.InShamsiRange("1405/06/15", "1405/01/01", "1405/12/29")
    && !HrReportEnterpriseEngine.InShamsiRange("1404/12/29", "1405/01/01", "1405/12/29")
    && !HrReportEnterpriseEngine.InShamsiRange("1406/01/01", "1405/01/01", "1405/12/29"));

var (uScoreA, uGradeA) = HrReportEnterpriseEngine.ComputeUnitScore(96m, 92m, 90m, 0m);
var (uScoreC, uGradeC) = HrReportEnterpriseEngine.ComputeUnitScore(70m, 65m, 60m, 10m);
Check("ReportP9: Unit scorecard computes weighted score & A/B/C/D grade properly",
    uGradeA == "A" && uScoreA >= 90m && uGradeC == "C" && uScoreC >= 60m && uScoreC < 75m);

var sampleRep = new HrReportEnterpriseEngine.DynamicReportResult(
    "Hrm_PAY_Payslip", "تست خروجی اکسل", "حقوق و دستمزد", "1405/09/14 10:00", "همه",
    new()
    {
        new("fullName", "نام پرسنل"),
        new("net", "خالص پرداختی (ریال)", IsMoney: true, IsNumber: true)
    },
    new()
    {
        new() { ["fullName"] = "علی رضایی", ["net"] = 185_000_000m },
        new() { ["fullName"] = "مریم محمدی", ["net"] = 215_000_000m }
    },
    new() { ["net"] = 400_000_000m });
var csvBytes = HrReportEnterpriseEngine.BuildCsvBytes(sampleRep);
var xlsxBytes = HrReportEnterpriseEngine.BuildExcelBytes(sampleRep);
Check("ReportP9: Real CSV (UTF-8 BOM) and Excel (.xlsx PK zip header) export non-empty valid files",
    csvBytes.Length > 40 && csvBytes[0] == 0xEF && csvBytes[1] == 0xBB && csvBytes[2] == 0xBF
    && xlsxBytes.Length > 2000 && xlsxBytes[0] == (byte)'P' && xlsxBytes[1] == (byte)'K');

Console.WriteLine($"\nResult: {passed} passed, {failed} failed.");
Environment.Exit(failed == 0 ? 0 : 1);
