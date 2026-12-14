using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Inventory.Api.Data;
using Inventory.Api.Modules.Hrm.Controllers;
using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

// Real production controllers/engines and EF mappings, isolated SQLite databases.
// Authentication/RBAC/core app DB, accounting and unrelated report/PDF services are test doubles.
// Full HRM model, schema initializers and module extensions compile here; SQL Server startup is not exercised.
var checks = 0;
void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; Console.WriteLine("PASS " + message); }
async Task<JsonElement> JsonOk(HttpResponseMessage response, string message, HttpStatusCode status = HttpStatusCode.OK)
{
    var body = await response.Content.ReadAsStringAsync();
    Check(response.StatusCode == status, $"{message}: expected {(int)status}, got {(int)response.StatusCode}; {(!response.IsSuccessStatusCode ? body : "")}");
    return JsonDocument.Parse(body).RootElement.Clone();
}
await using var hc = new SqliteConnection("Data Source=:memory:"); await hc.OpenAsync();
await using var ac = new SqliteConnection("Data Source=:memory:"); await ac.OpenAsync();
var hrOptions = new DbContextOptionsBuilder<HrmDbContext>().UseSqlite(hc).Options;
var appOptions = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(ac).Options;
await using var hr = new HrmDbContext(hrOptions); await using var app = new AppDbContext(appOptions);
await hr.Database.EnsureCreatedAsync(); await app.Database.EnsureCreatedAsync();
app.Users.AddRange(new User { Id = 1, IsActive = true }, new User { Id = 2, IsActive = true }, new User { Id = 3, IsActive = false });
hr.HrmBaseCompanies.AddRange(new HrmBaseCompany { Id = 1, Name = "A", Code = "A" }, new HrmBaseCompany { Id = 2, Name = "B", Code = "B" });
hr.HrmBaseBranches.AddRange(new HrmBaseBranch { Id = 1, CompanyId = 1, Name = "A", Code = "A" }, new HrmBaseBranch { Id = 2, CompanyId = 2, Name = "B", Code = "B" }, new HrmBaseBranch { Id = 3, CompanyId = 1, Name = "inactive", Code = "C", IsActive = false });
hr.HrmBaseOrgUnits.AddRange(new HrmBaseOrgUnit { Id = 1, CompanyId = 1, Name = "Finance", Code = "FIN" }, new HrmBaseOrgUnit { Id = 2, CompanyId = 2, Name = "Other", Code = "OTHER" });
hr.HrmBasePositions.Add(new HrmBasePosition { Id = 1, OrgUnitId = 1, Title = "Accountant", Code = "P" });
hr.HrmUserBranchGrants.Add(new HrmUserBranchGrant { UserId = 2, BranchId = 1 });
hr.HrmUserBranchGrantAudits.Add(new HrmUserBranchGrantAudit { UserId = 2, BranchId = 1, ActorUserId = 1, Granted = true });
// A conflicting retired branch calendar must neither supply missing global days nor affect calculations.
hr.HrmBranchCalendarRules.Add(new HrmBranchCalendarRule { BranchId = 1, Year = 1405, WorkingDaysMask = 0, DayStart = "00:00", DayEnd = "01:00" });
hr.HrmBranchCalendarExceptions.Add(new HrmBranchCalendarException { BranchId = 1, Date = "1405/07/03", IsWorkday = true });
hr.HrmEmpPersons.Add(new HrmEmpPerson { Id = 25, PersonnelCode = "OLD", FirstName = "Legacy", LastName = "Person", NationalId = "1111111111", IsActive = true });
hr.HrmEmpEmployments.Add(new HrmEmpEmployment { Id = 25, PersonId = 25, CompanyId = 1, BranchId = null, HireDate = "1390/01/01", BaseSalary = 12345678m });
hr.HrmLegacyBranchAssignmentAudits.Add(new HrmLegacyBranchAssignmentAudit { PersonId = 25, EmploymentId = 25, CompanyId = 1, BranchId = 1, ActorUserId = 1, Note = "historical audit retained" });
hr.HrmPayPeriods.Add(new HrmPayPeriod { Year = 1404, MonthNo = 1, Title = "Historical approved period", Status = "تأیید", NetTotal = 7654321m });
hr.HrmPayPayslips.Add(new HrmPayPayslip { PersonId = 25, Year = 1404, MonthNo = 1, NetAmount = 7654321m, Status = "تأیید" });
await app.SaveChangesAsync(); await hr.SaveChangesAsync();
var historicalEmployment = JsonSerializer.Serialize(await hr.HrmEmpEmployments.AsNoTracking().SingleAsync(e => e.Id == 25));
var historicalSlip = JsonSerializer.Serialize(await hr.HrmPayPayslips.AsNoTracking().SingleAsync(e => e.Year == 1404));
var oldRules = JsonSerializer.Serialize(await hr.HrmBranchCalendarRules.AsNoTracking().ToListAsync());
var oldAudit = JsonSerializer.Serialize(await hr.HrmLegacyBranchAssignmentAudits.AsNoTracking().ToListAsync());
var builder = WebApplication.CreateBuilder(); builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSingleton(hr); builder.Services.AddSingleton(app);
builder.Services.AddSingleton<Inventory.Api.Services.Accounting.IAccountingService>(new TestAccountingService());
builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuth>("test", _ => { });
builder.Services.AddAuthorization(o => o.AddPolicy("HrmAccess", p => p.RequireAuthenticatedUser().RequireClaim("permission", "Hrm.Access")));
builder.Services.AddControllers().AddApplicationPart(typeof(HrPersonnelController).Assembly);
await using var web = builder.Build(); web.UseAuthentication(); web.UseAuthorization(); web.MapControllers(); await web.StartAsync();
var address = web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
using var client = new HttpClient { BaseAddress = new Uri(address) };
void Identity(string id, string role) { client.DefaultRequestHeaders.Remove("X-Test-Id"); client.DefaultRequestHeaders.Remove("X-Test-Role"); client.DefaultRequestHeaders.Add("X-Test-Id", id); client.DefaultRequestHeaders.Add("X-Test-Role", role); }
Check((await client.GetAsync("/api/hrm/HrPersonnel/list")).StatusCode == HttpStatusCode.Unauthorized, "anonymous list blocked");
Identity("2", "NoAccess"); Check((await client.GetAsync("/api/hrm/HrPersonnel/list")).StatusCode == HttpStatusCode.Forbidden, "HrmAccess policy preserved");
Identity("3", "Admin"); Check((await client.GetAsync("/api/hrm/HrPersonnel/list")).StatusCode == HttpStatusCode.Forbidden, "inactive admin blocked");
Identity("2", "Operator");
Check((await client.GetAsync("/api/hrm/HrPersonnel/25")).StatusCode == HttpStatusCode.OK, "authorized operator opens unassigned legacy dossier");
var branches = await client.GetFromJsonAsync<JsonElement>("/api/hrm/HrBase/branches");
Check(branches.GetArrayLength() == 3, "ordinary branch lookup is not filtered by legacy grants");
var sample = await client.GetByteArrayAsync("/api/hrm/HrPersonnel/import/sample");
using (var workbook = new XLWorkbook(new MemoryStream(sample)))
{
    Check(workbook.Worksheets.Count == 3, "sample is valid XLSX");
    Check(workbook.Worksheet(1).LastRowUsed()?.RowNumber() == 1, "sample does not silently import demo people");
}
using var file = new MemoryStream();
using (var workbook = new XLWorkbook())
{
    var ws = workbook.Worksheets.Add("Data");
    string[] headers = { "نام", "نام خانوادگی", "کد ملی", "واحد سازمانی", "پست سازمانی", "جنسیت", "تاریخ استخدام", "حقوق پایه" };
    string[] values = { "Sara", "Example", "0000000001", "Finance", "Accountant", "زن", "1404/01/01", "90000000" };
    for (var i = 0; i < headers.Length; i++) { ws.Cell(1, i + 1).Value = headers[i]; ws.Cell(2, i + 1).Value = values[i]; }
    workbook.SaveAs(file);
}
var previewResponse = await client.PostAsJsonAsync("/api/hrm/HrPersonnel/import/preview", new { fileName = "test.xlsx", fileDataBase64 = Convert.ToBase64String(file.ToArray()) });
Check(previewResponse.StatusCode == HttpStatusCode.OK, "operator may preview XLSX without branch grants");
var preview = await previewResponse.Content.ReadFromJsonAsync<HrPersonnelImportService.PreviewResult>();
Check(preview is { ValidRows: 1, TotalRows: 1 } && await hr.HrmEmpPersons.CountAsync() == 1, "preview has no side effects");
var rows = preview!.Rows;
async Task<HttpResponseMessage> Commit(int companyId, int? branchId, object? payload = null) => await client.PostAsJsonAsync("/api/hrm/HrPersonnel/import/commit", payload ?? new { rows, onlyValid = true, companyId, branchId });
Check((await Commit(0, null)).StatusCode == HttpStatusCode.BadRequest, "company remains required");
Check((await Commit(1, 2)).StatusCode == HttpStatusCode.BadRequest, "optional branch from foreign company rejected");
Check((await Commit(1, 3)).StatusCode == HttpStatusCode.BadRequest, "optional inactive branch rejected");
Identity("2", "NoWrite"); Check((await Commit(1, null)).StatusCode == HttpStatusCode.Forbidden, "ordinary write permission hook still enforced (test RBAC)");
Identity("2", "Operator");
var committed = await JsonOk(await Commit(1, null), "operator imports without a branch");
Check(committed.GetProperty("created").GetInt32() == 1, "one person imported");
hr.ChangeTracker.Clear();
var worker = await hr.HrmEmpPersons.SingleAsync(p => p.NationalId == "0000000001");
var employment = await hr.HrmEmpEmployments.SingleAsync(e => e.PersonId == worker.Id);
Check(worker.Gender == 2 && employment.BranchId == null && employment.OrgUnitId == 1 && employment.PositionId == 1 && employment.BaseSalary == 90000000m, "unassigned import preserves all employee fields");
var repeated = await JsonOk(await Commit(1, null), "repeat import accepted as duplicate check");
Check(repeated.GetProperty("created").GetInt32() == 0 && repeated.GetProperty("skipped").GetInt32() == 1, "duplicate national ID not reinserted");
var tampered = new HrPersonnelImportService.PreviewRow(5, new() { ["firstName"] = "Tamper", ["lastName"] = "Test", ["nationalId"] = "0000000005", ["hireDate"] = "1400/15/99", ["baseSalary"] = "-200" }, true, new(), new(), false, false);
var tamperedResult = await JsonOk(await Commit(1, null, new { rows = new[] { tampered }, companyId = 1 }), "tampered preview revalidated");
Check(tamperedResult.GetProperty("created").GetInt32() == 0 && !await hr.HrmEmpPersons.AnyAsync(p => p.NationalId == "0000000005"), "forged preview cannot bypass date or salary validation");
var manualResponse = await client.PostAsJsonAsync("/api/hrm/HrPersonnel", new { firstName = "Manual", lastName = "NoBranch", nationalId = "0000000007", companyId = 1, gender = 1, maritalStatus = 1 });
await JsonOk(manualResponse, "manual create with omitted branch", HttpStatusCode.Created);
var otherResponse = await client.PostAsJsonAsync("/api/hrm/HrPersonnel", new { firstName = "Other", lastName = "Branch", nationalId = "0000000012", companyId = 2, branchId = 2, gender = 1, maritalStatus = 1 });
await JsonOk(otherResponse, "manual create with optional valid branch", HttpStatusCode.Created);
hr.ChangeTracker.Clear();
var manual = await hr.HrmEmpPersons.SingleAsync(p => p.NationalId == "0000000007");
var other = await hr.HrmEmpPersons.SingleAsync(p => p.NationalId == "0000000012");
Check((await hr.HrmEmpEmployments.SingleAsync(e => e.PersonId == manual.Id)).BranchId == null, "omitted branch stored null");
var visible = await client.GetFromJsonAsync<JsonElement>("/api/hrm/HrPersonnel/list");
Check(visible.GetProperty("total").GetInt32() == 4, "real list includes all branches and unassigned people");
Check((await client.GetAsync($"/api/hrm/HrPersonnel/{other.Id}")).StatusCode == HttpStatusCode.OK, "other-branch dossier available under ordinary module permission");

// Retired endpoints never mutate grants, calendars or old employment assignments.
foreach (var route in new[] { "branch-access", "branch-calendar", "legacy-branch" })
{
    Check((await client.GetAsync($"/api/hrm/{route}")).StatusCode == HttpStatusCode.Gone, route + " GET retired");
    Check((await client.PostAsJsonAsync($"/api/hrm/{route}/25/assign", new { branchId = 2 })).StatusCode == HttpStatusCode.Gone, route + " POST retired");
    Check((await client.PutAsJsonAsync($"/api/hrm/{route}/1/1405", new { workingDaysMask = 127 })).StatusCode == HttpStatusCode.Gone, route + " PUT retired");
    Check((await client.DeleteAsync($"/api/hrm/{route}/1")).StatusCode == HttpStatusCode.Gone, route + " DELETE retired");
    Check((await client.PatchAsJsonAsync($"/api/hrm/{route}/1", new { branchId = 2 })).StatusCode == HttpStatusCode.Gone, route + " PATCH retired");
}

// Shared calendar: no fallback from the retained branch calendar, and no writes when incomplete.
Identity("1", "Admin");
Check(HrWorkCalendarService.ParseStrict("1405/12/31") == null && HrWorkCalendarService.ParseStrict("1405/13/01") == null, "invalid Persian dates never clamp silently");
Check(HrWorkCalendarService.ParseStrict("۱۴۰۵/۰۱/۰۱") != null, "Persian digit dates parse correctly");
Check(await HrWorkCalendarService.GetAttendanceRangeProblemsAsync(hr, Array.Empty<int>(), "1405/02/01", "1405/01/01") != null, "reversed empty-person range rejected");
var failedRebuild = await client.PostAsJsonAsync("/api/hrm/HrAttendance/rebuild", new { year = 1405, month = 7 });
Check(failedRebuild.StatusCode == HttpStatusCode.Conflict && await hr.HrmAttDailies.CountAsync() == 0, "missing common calendar returns 409 with zero attendance writes");
Check((await client.PostAsJsonAsync("/api/hrm/HrAttendance/rebuild", new { year = 1405, month = 13 })).StatusCode == HttpStatusCode.BadRequest, "invalid rebuild month is 400, not 500");
Check((await client.PostAsJsonAsync("/api/hrm/HrAttendance/rebuild", new { year = 1601, month = 1 })).StatusCode == HttpStatusCode.BadRequest, "out-of-range rebuild year is 400, not 500");
var common = await JsonOk(await client.GetAsync("/api/hrm/HrBase/calendar?year=1405"), "real shared-calendar maintenance endpoint");
Check(common.GetProperty("days").GetArrayLength() == new PersianCalendar().GetDaysInYear(1405), "complete Persian year generated");
Check(await hr.HrmAttDailies.CountAsync() == 0 && await hr.HrmPayPayslips.CountAsync() == 1, "calendar maintenance does not rebuild attendance or historical payslips");
// Explicit synthetic calendar for an independently checkable payroll example: 30 days, day 3 off.
foreach (var d in await hr.HrmBaseCalendarDays.Where(d => d.Year == 1405 && (d.MonthNo == 7 || d.MonthNo == 1)).ToListAsync())
{
    d.IsManual = true; d.IsWorkday = !(d.MonthNo == 7 && d.DayNo == 3); d.IsHoliday = !d.IsWorkday;
}
await hr.SaveChangesAsync();
var leaveDays = await HrWorkCalendarService.CountWorkDaysForPersonAsync(hr, worker.Id, "1405/07/01", "1405/07/03");
var otherLeaveDays = await HrWorkCalendarService.CountWorkDaysForPersonAsync(hr, other.Id, "1405/07/01", "1405/07/03");
Check(leaveDays.WorkDays == 2 && otherLeaveDays.WorkDays == 2, "same common calendar for unassigned and other-branch people");
Check(leaveDays.Days[2].IsException && !leaveDays.Days[2].IsWorkday, "manual shared-calendar override wins over conflicting retired branch exception");
var rebuilt = await JsonOk(await client.PostAsJsonAsync("/api/hrm/HrAttendance/rebuild", new { year = 1405, month = 7 }), "rebuild without mandatory branch");
Check(rebuilt.GetProperty("calendar").GetProperty("workDays").GetInt32() == 29, "response describes one shared month, not branch calendars");
var activeCount = await hr.HrmEmpPersons.CountAsync(p => p.IsActive);
Check(await hr.HrmAttDailies.CountAsync(d => d.WorkDate.StartsWith("1405/07/")) == activeCount * 30, "all active people receive every day of a 30-day month");
Check((await hr.HrmAttMonthlies.Where(m => m.Year == 1405 && m.MonthNo == 7).ToListAsync()).All(m => m.WorkDays == 29 && m.AbsentDays == 29), "shared nonworking day excluded from salary denominator");
await JsonOk(await client.PostAsJsonAsync("/api/hrm/HrAttendance/rebuild", new { year = 1405, month = 1 }), "31-day rebuild");
Check(await hr.HrmAttDailies.CountAsync(d => d.WorkDate.StartsWith("1405/01/")) == activeCount * 31, "day 31 retained for all people");
var beforePunches = await hr.HrmAttPunches.CountAsync();
var badPunch = await client.PostAsJsonAsync("/api/hrm/HrAttendance/punches", new { personId = worker.Id, workDate = "1407/01/05", punchTime = "08:00", kind = "ورود" });
Check(badPunch.StatusCode == HttpStatusCode.Conflict && await hr.HrmAttPunches.CountAsync() == beforePunches, "unconfigured year does not save a punch");
await JsonOk(await client.PostAsJsonAsync("/api/hrm/HrAttendance/punches", new { personId = worker.Id, workDate = "1405/07/05", punchTime = "08:00", kind = "ورود" }), "unassigned employee arrival", HttpStatusCode.Created);
await JsonOk(await client.PostAsJsonAsync("/api/hrm/HrAttendance/punches", new { personId = worker.Id, workDate = "1405/07/05", punchTime = "16:00", kind = "خروج" }), "unassigned employee departure", HttpStatusCode.Created);
hr.ChangeTracker.Clear();
var workerMonth = await hr.HrmAttMonthlies.SingleAsync(m => m.PersonId == worker.Id && m.Year == 1405 && m.MonthNo == 7);
Check(workerMonth.PresentDays == 1 && workerMonth.AbsentDays == 28 && workerMonth.PayableMinutes == 480, "single-day edits immediately refresh monthly attendance");
hr.HrmAttLeaveTypes.Add(new HrmAttLeaveType { Code = "ANNUAL", Title = "Annual", AnnualQuotaDays = 26, IsPaid = true });
await hr.SaveChangesAsync();
var leave = await JsonOk(await client.PostAsJsonAsync("/api/hrm/HrAttendance/leave-requests", new { personId = 25, leaveTypeCode = "ANNUAL", fromDate = "1405/07/01", toDate = "1405/07/03", isHourly = false, days = (decimal?)null, reason = "test" }), "unassigned legacy employee leave", HttpStatusCode.Created);
Check(leave.GetProperty("days").GetDecimal() == 2m, "leave count comes from common workdays");
await JsonOk(await client.PostAsync($"/api/hrm/HrAttendance/leave-requests/{leave.GetProperty("id").GetInt32()}/approve", null), "leave approval without a branch");
Check((await hr.HrmAttMonthlies.AsNoTracking().SingleAsync(m => m.PersonId == 25 && m.Year == 1405 && m.MonthNo == 7)).LeaveDays == 2, "approved leave refreshes daily and monthly results");

// Payroll and statutory outputs retain exact-year settings and approved-period protection.
async Task<HttpResponseMessage> Calc(short year = 1405, byte month = 7, bool force = false) => await client.PostAsJsonAsync("/api/hrm/HrPayroll/calculate", new { year, month, force });
Check((await Calc()).StatusCode == HttpStatusCode.Conflict && await hr.HrmPayPayslips.CountAsync() == 1, "no invented payroll settings or changes to old payslips");
await JsonOk(await client.PutAsJsonAsync("/api/hrm/HrPayroll/settings", new
{
    year = 1405, minWage = 100000000m, insuranceEmployeeRate = .07m, insuranceEmployerRate = .23m,
    insuranceCeiling = 0m, taxExemption = 100000000m, standardHoursPerMonth = 220,
    overtimeFactor = 1.4m, housingAllowance = 9000000m, foodAllowance = 14000000m,
    marriageAllowance = 0m, childAllowance = 0m, seniorityAnnualRate = 0m, isActive = true
}), "explicit same-year payroll settings");
var paid = await JsonOk(await Calc(), "payroll without branch calendar or assignment");
Check(paid.GetProperty("payslips").GetInt32() == activeCount, "one payslip per monthly attendance record");
hr.ChangeTracker.Clear();
var workerSlip = await hr.HrmPayPayslips.AsNoTracking().SingleAsync(s => s.PersonId == worker.Id && s.Year == 1405 && s.MonthNo == 7);
Check(workerSlip.WorkDays == 29 && workerSlip.AbsentDays == 28, "payslip uses common workday denominator");
Check(workerSlip.GrossAmount == 113000000m && workerSlip.InsuranceEmployee == 7910000m, "golden example: 90m salary + 23m allowances; 7% insurance");
var absence = await hr.HrmPayPayslipLines.AsNoTracking().SingleAsync(l => l.PayslipId == workerSlip.Id && l.ComponentCode == "ABSENCE");
Check(absence.Amount == 86896552m && workerSlip.NetAmount == 18193448m, "golden example: 28/29 absence deduction and exact net amount");
var beforeRerun = JsonSerializer.Serialize(await hr.HrmPayPayslips.AsNoTracking().Where(s => s.Year == 1405).OrderBy(s => s.Id).Select(s => new { s.Id, s.PersonId, s.GrossAmount, s.NetAmount }).ToListAsync());
await JsonOk(await Calc(), "unlocked payroll rerun");
Check(beforeRerun == JsonSerializer.Serialize(await hr.HrmPayPayslips.AsNoTracking().Where(s => s.Year == 1405).OrderBy(s => s.Id).Select(s => new { s.Id, s.PersonId, s.GrossAmount, s.NetAmount }).ToListAsync()), "rerun keeps IDs and amounts without duplicate payslips");
foreach (var route in new[] { "preflight", "tamin-csv", "tax-zip", "bank-csv" })
{
    var response = await client.GetAsync($"/api/hrm/HrPayroll/statutory/{route}?year=1405&month=7");
    Check(response.StatusCode == HttpStatusCode.OK && (await response.Content.ReadAsByteArrayAsync()).Length > 0, "statutory " + route + " no longer requires branch rules");
}
var periodId = (await hr.HrmPayPeriods.SingleAsync(p => p.Year == 1405 && p.MonthNo == 7)).Id;
await JsonOk(await client.PostAsync($"/api/hrm/HrPayroll/period/{periodId}/approve", null), "approve period");
Check((await Calc()).StatusCode == HttpStatusCode.Conflict, "approved period not silently recalculated");
Check((await Calc(1406, 1)).StatusCode == HttpStatusCode.Conflict, "no salary-setting fallback from another year");
var missingDay = await hr.HrmBaseCalendarDays.SingleAsync(d => d.Year == 1405 && d.MonthNo == 7 && d.DayNo == 2);
hr.HrmBaseCalendarDays.Remove(missingDay); await hr.SaveChangesAsync();
var lockedAmounts = JsonSerializer.Serialize(await hr.HrmPayPayslips.AsNoTracking().Where(s => s.Year == 1405).OrderBy(s => s.Id).Select(s => new { s.Id, s.NetAmount, s.Status }).ToListAsync());
Check((await Calc(force: true)).StatusCode == HttpStatusCode.Conflict, "even explicit force cannot invent a missing common-calendar day");
Check((await client.GetAsync("/api/hrm/HrPayroll/statutory/preflight?year=1405&month=7")).StatusCode == HttpStatusCode.Conflict, "statutory preflight reports missing common calendar");
Check(lockedAmounts == JsonSerializer.Serialize(await hr.HrmPayPayslips.AsNoTracking().Where(s => s.Year == 1405).OrderBy(s => s.Id).Select(s => new { s.Id, s.NetAmount, s.Status }).ToListAsync()), "failed calculation leaves approved amounts and status unchanged");
hr.HrmBaseCalendarDays.Add(missingDay); await hr.SaveChangesAsync();

// Cross-Persian-year range updates both months, rather than iterating Gregorian month starts.
await JsonOk(await client.GetAsync("/api/hrm/HrBase/calendar?year=1406"), "next common calendar year");
var end1405 = HrmPersianCalendar.MonthEndDate(1405, 12)!;
foreach (var d in await hr.HrmBaseCalendarDays.Where(d => (d.Year == 1405 && d.MonthNo == 12 && d.DayNo >= 29) || (d.Year == 1406 && d.MonthNo == 1 && d.DayNo == 1)).ToListAsync())
{ d.IsManual = true; d.IsWorkday = true; d.IsHoliday = false; }
hr.HrmAttPunches.AddRange(new HrmAttPunch { PersonId = worker.Id, WorkDate = "1406/01/01", PunchTime = "08:00", Kind = "ورود" }, new HrmAttPunch { PersonId = worker.Id, WorkDate = "1406/01/01", PunchTime = "16:00", Kind = "خروج" });
await hr.SaveChangesAsync();
await HrmAttendanceEngine.RebuildRangeAndMonthsAsync(hr, end1405, "1406/01/01");
Check(await hr.HrmAttMonthlies.AnyAsync(m => m.PersonId == worker.Id && m.Year == 1405 && m.MonthNo == 12), "last Persian month rebuilt");
Check((await hr.HrmAttMonthlies.SingleAsync(m => m.PersonId == worker.Id && m.Year == 1406 && m.MonthNo == 1)).PresentDays == 1, "next Persian month and its punches rebuilt");
Check(HrWorkCalendarService.ParseStrict("1403/12/30") != null && HrWorkCalendarService.ParseStrict("1405/12/30") == null, "Persian leap day boundary respected");

// Bulk contracts: the optional filter must include unassigned employees and retain atomic validation.
var today = HrmPersianCalendar.Today();
var d1 = new HrmEmpDecree { PersonId = worker.Id, DecreeNo = "D-A", EffectiveDate = today, Status = "اجرایی", TotalGross = 25000000m };
var d2 = new HrmEmpDecree { PersonId = manual.Id, DecreeNo = "D-B", EffectiveDate = today, Status = "اجرایی", TotalGross = 35000000m };
hr.HrmEmpDecrees.AddRange(d1, d2, new HrmEmpDecree { PersonId = worker.Id, DecreeNo = "D-FUTURE", EffectiveDate = HrmPersianCalendar.Format(HrmPersianCalendar.NowIran().AddDays(20)), Status = "اجرایی", TotalGross = 99000000m });
await hr.SaveChangesAsync();
var candidates = await JsonOk(await client.GetAsync("/api/hrm/personnel-enterprise/contracts/bulk-candidates"), "bulk candidates with omitted branch");
var candidatesArray = candidates.GetProperty("items").EnumerateArray().ToList();
Check(candidatesArray.Count == 4 && candidatesArray.Any(p => p.GetProperty("personId").GetInt32() == worker.Id) && candidatesArray.Any(p => p.GetProperty("personId").GetInt32() == manual.Id), "all employments included, including unassigned people");
Check(candidatesArray.Single(p => p.GetProperty("personId").GetInt32() == worker.Id).GetProperty("decreeId").GetInt32() == d1.Id, "future decree ignored");
var request = new HrPersonnelEnterpriseController.BulkContractInput(Guid.NewGuid(), null, null,
    new() { new(worker.Id, d1.Id, 25000000m, 0), new(manual.Id, d2.Id, 35000000m, 0) }, "موقت", today, null, 44, "Office", null, null, null);
var stale = request with { People = new() { new(worker.Id, d1.Id, 25000001m, 0), new(manual.Id, d2.Id, 35000000m, 0) } };
Check((await client.PostAsJsonAsync("/api/hrm/personnel-enterprise/contracts/bulk-create", stale)).StatusCode == HttpStatusCode.Conflict && await hr.HrmEmpContracts.CountAsync() == 0, "bulk revalidation failure writes no contracts");
var bulk = await JsonOk(await client.PostAsJsonAsync("/api/hrm/personnel-enterprise/contracts/bulk-create", request), "bulk contracts without a branch");
Check(bulk.GetProperty("created").GetInt32() == 2 && await hr.HrmEmpContracts.CountAsync() == 2, "both unassigned employees receive contracts");
Check((await client.PostAsJsonAsync("/api/hrm/personnel-enterprise/contracts/bulk-create", request)).StatusCode == HttpStatusCode.Conflict && await hr.HrmEmpContracts.CountAsync() == 2, "bulk request repeat cannot duplicate contracts");
var filteredCandidates = await JsonOk(await client.GetAsync("/api/hrm/personnel-enterprise/contracts/bulk-candidates?branchId=2"), "optional descriptive branch filter");
Check(filteredCandidates.GetProperty("items").GetArrayLength() == 1, "explicit optional filter still works without becoming a security boundary");

// Inject a transaction failure and verify a fresh context sees no partial person row.
await hr.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_employment BEFORE INSERT ON Hrm_EMP_Employment WHEN (SELECT NationalId FROM Hrm_EMP_Person WHERE Id = NEW.PersonId) = '0000000009' BEGIN SELECT RAISE(FAIL, 'forced failure'); END;");
var failedRow = new HrPersonnelImportService.PreviewRow(9, new() { ["firstName"] = "Fail", ["lastName"] = "Test", ["nationalId"] = "0000000009" }, true, new(), new(), false, false);
var failedResponse = await Commit(1, null, new { rows = new[] { failedRow }, companyId = 1 });
await using var verify = new HrmDbContext(hrOptions);
Check(failedResponse.StatusCode == HttpStatusCode.InternalServerError && !await verify.HrmEmpPersons.AnyAsync(p => p.NationalId == "0000000009"), "injected import failure rolls back the entire request");
Check(historicalEmployment == JsonSerializer.Serialize(await verify.HrmEmpEmployments.AsNoTracking().SingleAsync(e => e.Id == 25)), "old employment fields not rewritten or auto-assigned");
Check(historicalSlip == JsonSerializer.Serialize(await verify.HrmPayPayslips.AsNoTracking().SingleAsync(e => e.Year == 1404)), "historical approved payslip preserved byte-for-byte in serialized fields");
Check(oldRules == JsonSerializer.Serialize(await verify.HrmBranchCalendarRules.AsNoTracking().ToListAsync()), "old branch calendar rows retained unchanged");
Check(oldAudit == JsonSerializer.Serialize(await verify.HrmLegacyBranchAssignmentAudits.AsNoTracking().ToListAsync()) && await verify.HrmUserBranchGrants.CountAsync() == 1 && await verify.HrmUserBranchGrantAudits.CountAsync() == 1, "legacy assignment and access audit history retained");
await web.StopAsync();
Console.WriteLine($"PASS: {checks} HTTP/data assertions for shared HRM personnel, calendar, attendance, payroll, exports, contracts and preservation (SQLite; test auth/RBAC).");

sealed class TestAccountingService : Inventory.Api.Services.Accounting.IAccountingService { }
