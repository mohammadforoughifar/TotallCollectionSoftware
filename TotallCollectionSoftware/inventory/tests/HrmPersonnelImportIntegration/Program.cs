using System.Net;
using System.Net.Http.Json;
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

static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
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
hr.HrmUserBranchGrants.Add(new HrmUserBranchGrant { UserId = 2, BranchId = 1 });
hr.HrmBasePositions.Add(new HrmBasePosition { Id = 1, OrgUnitId = 1, Title = "Accountant", Code = "P" });
hr.HrmEmpPersons.Add(new HrmEmpPerson { Id = 25, PersonnelCode = "OLD", FirstName = "legacy", LastName = "legacy", NationalId = "1111111111" });
hr.HrmEmpEmployments.Add(new HrmEmpEmployment { PersonId = 25, CompanyId = 1, BranchId = null });
await app.SaveChangesAsync(); await hr.SaveChangesAsync();
var builder = WebApplication.CreateBuilder(); builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSingleton(hr); builder.Services.AddSingleton(app);
builder.Services.AddSingleton<Inventory.Api.Services.Accounting.IAccountingService>(new TestAccountingService());
builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuth>("test", _ => { });
builder.Services.AddAuthorization(o => o.AddPolicy("HrmAccess", p => p.RequireAuthenticatedUser()));
builder.Services.AddControllers().AddApplicationPart(typeof(HrPersonnelController).Assembly);
await using var web = builder.Build(); web.UseAuthentication(); web.UseAuthorization(); web.MapControllers(); await web.StartAsync();
var address = web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
using var client = new HttpClient { BaseAddress = new Uri(address) };
void Identity(string id, string role) { client.DefaultRequestHeaders.Remove("X-Test-Id"); client.DefaultRequestHeaders.Remove("X-Test-Role"); client.DefaultRequestHeaders.Add("X-Test-Id", id); client.DefaultRequestHeaders.Add("X-Test-Role", role); }
Identity("1", "Admin");
var sample = await client.GetByteArrayAsync("/api/hrm/HrPersonnel/import/sample");
using (var workbook = new XLWorkbook(new MemoryStream(sample)))
{
    Check(workbook.Worksheets.Count == 3, "sample must be valid xlsx");
    Check(workbook.Worksheet(1).LastRowUsed()?.RowNumber() == 1, "sample import sheet must not contain demo people");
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
Check(previewResponse.StatusCode == HttpStatusCode.OK, "preview HTTP response");
var preview = await previewResponse.Content.ReadFromJsonAsync<HrPersonnelImportService.PreviewResult>();
Check(preview is { ValidRows: 1, TotalRows: 1 } && await hr.HrmEmpPersons.CountAsync() == 1, "preview valid and has no side effects");
var rows = preview!.Rows;
async Task<HttpResponseMessage> Commit(int companyId, int branchId, object? payload = null) => await client.PostAsJsonAsync("/api/hrm/HrPersonnel/import/commit", payload ?? new { rows, onlyValid = true, companyId, branchId });
Check((await Commit(0, 0)).StatusCode == HttpStatusCode.BadRequest, "missing branch denied");
Check((await Commit(1, 2)).StatusCode == HttpStatusCode.BadRequest, "branch from other company denied");
Check((await Commit(1, 3)).StatusCode == HttpStatusCode.BadRequest, "inactive branch denied");
Check(await hr.HrmEmpPersons.CountAsync() == 1, "invalid branch cannot write");
Identity("2", "Operator"); Check((await Commit(1, 1)).StatusCode == HttpStatusCode.Forbidden, "branch user blocked at real MVC filter");
Identity("3", "Admin"); Check((await Commit(1, 1)).StatusCode == HttpStatusCode.Forbidden, "inactive admin blocked");
Identity("1", "Admin");
var commitResponse = await Commit(1, 1); Check(commitResponse.IsSuccessStatusCode, "commit real HTTP controller");
var result = await commitResponse.Content.ReadFromJsonAsync<HrPersonnelImportService.CommitResult>();
Check(result is { Created: 1, Skipped: 0 }, "valid row created");
hr.ChangeTracker.Clear();
var person = await hr.HrmEmpPersons.SingleAsync(p => p.NationalId == "0000000001");
var employment = await hr.HrmEmpEmployments.SingleAsync(e => e.PersonId == person.Id);
Check(person.Gender == 2 && employment.CompanyId == 1 && employment.BranchId == 1 && employment.OrgUnitId == 1 && employment.PositionId == 1 && employment.BaseSalary == 90000000, "stored actual branch, personnel fields and organizations");
Check((await hr.HrmEmpEmployments.SingleAsync(e => e.PersonId == 25)).BranchId == null, "legacy branch remains null");
Identity("2", "Operator");
var branchList = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/hrm/HrPersonnel/list");
Check(branchList.GetProperty("total").GetInt32() == 1 && branchList.GetProperty("rows")[0].GetProperty("nationalId").GetString() == "0000000001", "actual list shows only granted branch and hides legacy");
Check((await client.GetAsync($"/api/hrm/HrPersonnel/{person.Id}")).StatusCode == HttpStatusCode.Forbidden, "actual dossier is closed for branch users");
Identity("1", "Admin");
var centralList = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/hrm/HrPersonnel/list");
Check(centralList.GetProperty("total").GetInt32() == 2, "actual admin list includes legacy");
var repeated = await (await Commit(1, 1)).Content.ReadFromJsonAsync<HrPersonnelImportService.CommitResult>(); Check(repeated is { Created: 0, Skipped: 1 }, "repeat cannot duplicate national ID");
var tampered = new HrPersonnelImportService.PreviewRow(5, new() { ["firstName"] = "Tamper", ["lastName"] = "Test", ["nationalId"] = "0000000005", ["hireDate"] = "1400/15/99", ["baseSalary"] = "-200" }, true, new(), new(), false, false);
var denied = await (await Commit(1, 1, new { rows = new[] { tampered }, companyId = 1, branchId = 1 })).Content.ReadFromJsonAsync<HrPersonnelImportService.CommitResult>();
Check(denied is { Created: 0, Skipped: 1 } && !await hr.HrmEmpPersons.AnyAsync(p => p.NationalId == "0000000005"), "tampered preview revalidated at server");
var manualInvalid = await client.PostAsJsonAsync("/api/hrm/HrPersonnel", new { firstName = "Manual", lastName = "Test", nationalId = "0000000007", companyId = 1, branchId = 2, gender = 1, maritalStatus = 2 });
Check(manualInvalid.StatusCode == HttpStatusCode.BadRequest, "manual create rejects foreign company branch");
var manualValid = await client.PostAsJsonAsync("/api/hrm/HrPersonnel", new { firstName = "Manual", lastName = "Test", nationalId = "0000000007", companyId = 1, branchId = 1, gender = 1, maritalStatus = 2 });
Check(manualValid.StatusCode == HttpStatusCode.Created, "manual create succeeds for valid branch");
hr.ChangeTracker.Clear();
var manualPerson = await hr.HrmEmpPersons.SingleAsync(p => p.NationalId == "0000000007");
Check((await hr.HrmEmpEmployments.SingleAsync(e => e.PersonId == manualPerson.Id)).BranchId == 1, "manual create stores branch");
// Trigger database failure after person was inserted; transaction should roll back.
await hr.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_employment BEFORE INSERT ON Hrm_EMP_Employment WHEN (SELECT NationalId FROM Hrm_EMP_Person WHERE Id = NEW.PersonId) = '0000000009' BEGIN SELECT RAISE(FAIL, 'forced failure'); END;");
var failedRow = new HrPersonnelImportService.PreviewRow(9, new() { ["firstName"] = "Fail", ["lastName"] = "Test", ["nationalId"] = "0000000009" }, true, new(), new(), false, false);
var failedResponse = await Commit(1, 1, new { rows = new[] { failedRow }, companyId = 1, branchId = 1 });
await using var verify = new HrmDbContext(hrOptions);
Check(failedResponse.StatusCode == HttpStatusCode.InternalServerError && !await verify.HrmEmpPersons.AnyAsync(p => p.NationalId == "0000000009"), "failure rolled back whole request");
var manualFailed = await client.PostAsJsonAsync("/api/hrm/HrPersonnel", new { firstName = "Manual", lastName = "Fail", nationalId = "0000000009", companyId = 1, branchId = 1, gender = 1, maritalStatus = 2 });
Check(manualFailed.StatusCode == HttpStatusCode.InternalServerError && !await verify.HrmEmpPersons.AnyAsync(p => p.NationalId == "0000000009"), "manual create failure rolls back person");
// Legacy-branch assignment: exercise the actual admin controller and audit end-to-end.
hr.ChangeTracker.Clear();
hr.HrmEmpPersons.AddRange(new HrmEmpPerson { Id = 90, PersonnelCode = "NOEMP", NationalId = "9999999990" }, new HrmEmpPerson { Id = 91, PersonnelCode = "OLD2", NationalId = "9999999991" }, new HrmEmpPerson { Id = 92, PersonnelCode = "ROLLBACK", NationalId = "9999999992" }, new HrmEmpPerson { Id = 93, PersonnelCode = "ZERO", NationalId = "9999999993" });
hr.HrmEmpEmployments.AddRange(new HrmEmpEmployment { Id = 201, PersonId = 91, CompanyId = 2, BranchId = 2, HireDate = "1390/01/01", BaseSalary = 100m }, new HrmEmpEmployment { Id = 202, PersonId = 91, CompanyId = 1, BranchId = null, HireDate = "1400/01/01", BaseSalary = 200m }, new HrmEmpEmployment { Id = 203, PersonId = 92, CompanyId = 1, BranchId = null }, new HrmEmpEmployment { Id = 204, PersonId = 93, CompanyId = 1, BranchId = 0 });
await hr.SaveChangesAsync();
var legacyEmployment = await hr.HrmEmpEmployments.AsNoTracking().SingleAsync(e => e.PersonId == 25);
var pending = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/hrm/legacy-branch/unassigned");
Check(pending.GetProperty("total").GetInt32() == 5, "list includes null branch, zero branch and no employment");
var pendingRows = pending.GetProperty("rows").EnumerateArray().ToArray();
Check(pendingRows.Any(r => r.GetProperty("personId").GetInt32() == 90 && r.GetProperty("employmentId").ValueKind == System.Text.Json.JsonValueKind.Null), "no employment visible but cannot be assigned");
Check(pendingRows.Any(r => r.GetProperty("personId").GetInt32() == 93 && r.GetProperty("branchId").GetInt32() == 0), "zero branch is flagged for review");
var filtered = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/hrm/legacy-branch/unassigned?search=OLD2");
Check(filtered.GetProperty("total").GetInt32() == 1 && filtered.GetProperty("rows")[0].GetProperty("personId").GetInt32() == 91, "search works without exposing assigned rows");
Check((await client.GetAsync("/api/hrm/legacy-branch/unassigned?page=0")).StatusCode == HttpStatusCode.BadRequest, "invalid page rejected");
async Task<HttpResponseMessage> Assign(int personId, int employmentId, int branchId, string? note = null) =>
    await client.PostAsJsonAsync($"/api/hrm/legacy-branch/{personId}/assign", new { employmentId, branchId, note });
Identity("2", "Operator");
Check((await client.GetAsync("/api/hrm/legacy-branch/unassigned")).StatusCode == HttpStatusCode.Forbidden, "branch users cannot list legacy people");
Check((await Assign(25, legacyEmployment.Id, 1)).StatusCode == HttpStatusCode.Forbidden, "branch users cannot assign");
Identity("3", "Admin"); Check((await Assign(25, legacyEmployment.Id, 1)).StatusCode == HttpStatusCode.Forbidden, "inactive admin cannot assign");
Identity("1", "Admin");
Check((await Assign(25, legacyEmployment.Id, 2)).StatusCode == HttpStatusCode.BadRequest, "cross-company branch cannot be assigned");
Check((await Assign(25, legacyEmployment.Id, 3)).StatusCode == HttpStatusCode.BadRequest, "inactive branch cannot be assigned");
Check((await Assign(91, 201, 2)).StatusCode == HttpStatusCode.Conflict, "stale employment rejected");
Check((await Assign(90, 1, 1)).StatusCode == HttpStatusCode.Conflict, "no employment cannot be manufactured");
Check((await Assign(93, 204, 1)).StatusCode == HttpStatusCode.Conflict, "zero branch is flagged but not silently overwritten");
Check((await Assign(9999, 1, 1)).StatusCode == HttpStatusCode.NotFound, "unknown person rejected");
Check(await hr.HrmLegacyBranchAssignmentAudits.CountAsync() == 0, "invalid requests not audited as assignments");
Check((await Assign(25, legacyEmployment.Id, 1, "reviewed")).StatusCode == HttpStatusCode.OK, "valid legacy assignment");
Check((await Assign(25, legacyEmployment.Id, 1)).StatusCode == HttpStatusCode.Conflict, "repeat cannot overwrite or duplicate audit");
Check((await Assign(91, 202, 1)).StatusCode == HttpStatusCode.OK, "latest unassigned employment assigned");
hr.ChangeTracker.Clear();
var prior = await hr.HrmEmpEmployments.AsNoTracking().SingleAsync(e => e.Id == 201);
var current = await hr.HrmEmpEmployments.AsNoTracking().SingleAsync(e => e.Id == 202);
Check(prior.BranchId == 2 && prior.BaseSalary == 100 && prior.HireDate == "1390/01/01", "earlier employment and amounts untouched");
Check(current.BranchId == 1 && current.CompanyId == 1 && current.BaseSalary == 200 && current.HireDate == "1400/01/01", "only branch field changed on latest");
var log = await hr.HrmLegacyBranchAssignmentAudits.AsNoTracking().SingleAsync(a => a.PersonId == 25);
Check(log.ActorUserId == 1 && log.Note == "reviewed" && log.EmploymentId == legacyEmployment.Id && log.BranchId == 1, "assignment audit stores actor and note");
var auditJson = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/hrm/legacy-branch/audit");
Check(auditJson.GetProperty("total").GetInt32() == 2, "audit endpoint returns committed assignments");
await hr.Database.ExecuteSqlRawAsync("CREATE TRIGGER fail_audit BEFORE INSERT ON Hrm_EMP_LegacyBranchAssignmentAudit WHEN NEW.PersonId = 92 BEGIN SELECT RAISE(FAIL, 'audit failure'); END;");
Check((await Assign(92, 203, 1)).StatusCode == HttpStatusCode.InternalServerError, "audit write failure surfaces error");
await using var auditVerify = new HrmDbContext(hrOptions);
Check((await auditVerify.HrmEmpEmployments.SingleAsync(e => e.Id == 203)).BranchId == null && !await auditVerify.HrmLegacyBranchAssignmentAudits.AnyAsync(a => a.PersonId == 92), "audit and assignment rollback together");
// Independent branch calendar: real controller + strict range calculation, no global or prior-year fallback.
const string calendarBase = "/api/hrm/branch-calendar";
async Task<HttpResponseMessage> PutRule(int branch, int year, int mask, string start = "08:00", string end = "17:00") =>
    await client.PutAsJsonAsync($"{calendarBase}/{branch}/{year}", new { workingDaysMask = mask, dayStart = start, dayEnd = end });
async Task<HttpResponseMessage> PutDay(int branch, int year, string date, bool isWorkday, string? note = null) =>
    await client.PutAsJsonAsync($"{calendarBase}/{branch}/{year}/exception", new { date, isWorkday, note });
async Task<HttpResponseMessage> Range(int branch, string from, string to) => await client.GetAsync($"{calendarBase}/{branch}/range?from={Uri.EscapeDataString(from)}&to={Uri.EscapeDataString(to)}");
Check((await client.GetAsync($"{calendarBase}/1/1405")).StatusCode == HttpStatusCode.NotFound, "missing branch rule not silently defaulted");
Check((await Range(1, "1405/01/01", "1405/01/03")).StatusCode == HttpStatusCode.Conflict, "range requires exact year rule");
Check((await PutDay(1, 1405, "1405/01/01", false)).StatusCode == HttpStatusCode.Conflict, "exception cannot create implicit calendar");
Check((await PutRule(3, 1405, 127)).StatusCode == HttpStatusCode.BadRequest, "inactive branch cannot be configured");
Check((await PutRule(1, 1405, 128)).StatusCode == HttpStatusCode.BadRequest, "invalid weekday mask rejected");
Check((await client.PutAsJsonAsync($"{calendarBase}/1/1405", new { dayStart = "08:00", dayEnd = "17:00" })).StatusCode == HttpStatusCode.BadRequest, "missing mask cannot implicitly mean no workdays");
Check((await client.PutAsJsonAsync($"{calendarBase}/1/1405/exception", new { date = "1405/01/01" })).StatusCode == HttpStatusCode.BadRequest, "missing exception status rejected");
Check((await PutRule(1, 1405, 127, "25:00", "17:00")).StatusCode == HttpStatusCode.BadRequest, "invalid time rejected");
Identity("2", "Operator"); Check((await PutRule(1, 1405, 127)).StatusCode == HttpStatusCode.Forbidden, "nonadmin cannot configure calendar");
Identity("3", "Admin"); Check((await PutRule(1, 1405, 127)).StatusCode == HttpStatusCode.Forbidden, "inactive admin cannot configure calendar");
Identity("1", "Admin");
Check((await PutRule(1, 1405, 127)).StatusCode == HttpStatusCode.OK, "explicit branch one rule");
Check((await PutRule(2, 1405, 0, "22:00", "06:00")).StatusCode == HttpStatusCode.OK, "explicit branch two no-work rule and overnight schedule");
Check((await PutDay(1, 1405, "1405/01/02", false, "holiday")).StatusCode == HttpStatusCode.OK, "branch one explicit non-working day");
Check((await PutDay(2, 1405, "1405/01/02", true, "exception")).StatusCode == HttpStatusCode.OK, "branch two explicit working day");
var r1 = await (await Range(1, "1405/01/01", "1405/01/03")).Content.ReadFromJsonAsync<HrBranchCalendarService.RangeResult>();
var r2 = await (await Range(2, "1405/01/01", "1405/01/03")).Content.ReadFromJsonAsync<HrBranchCalendarService.RangeResult>();
Check(r1 is { WorkDays: 2 } && r2 is { WorkDays: 1 }, "same dates isolated by branch");
Check(r1!.Days[1].IsException && !r1.Days[1].IsWorkday && r2!.Days[1].IsWorkday, "per-branch exception isolated");
Check((await PutDay(1, 1405, "1405/12/31", false)).StatusCode == HttpStatusCode.BadRequest, "invalid jalali day not clamped");
Check((await PutDay(1, 1405, "1406/01/01", false)).StatusCode == HttpStatusCode.BadRequest, "exception must match selected year");
Check((await Range(1, "1405/12/29", "1406/01/01")).StatusCode == HttpStatusCode.Conflict, "year-crossing range requires both explicit years");
Check((await PutRule(1, 1406, 0)).StatusCode == HttpStatusCode.OK, "next year explicitly defined");
var spanning = await (await Range(1, "1405/12/29", "1406/01/01")).Content.ReadFromJsonAsync<HrBranchCalendarService.RangeResult>();
Check(spanning != null && spanning.Days.Last().Date == "1406/01/01" && !spanning.Days.Last().IsWorkday, "new year uses its own rule");
Check((await client.DeleteAsync($"{calendarBase}/1/1405/exception?date=1405%2F01%2F02")).StatusCode == HttpStatusCode.OK, "remove exception");
var restored = await (await Range(1, "1405/01/01", "1405/01/03")).Content.ReadFromJsonAsync<HrBranchCalendarService.RangeResult>();
Check(restored?.WorkDays == 3, "deletion restores only branch one weekly rule");
var unaffected = await (await Range(2, "1405/01/01", "1405/01/03")).Content.ReadFromJsonAsync<HrBranchCalendarService.RangeResult>();
Check(unaffected?.WorkDays == 1, "other branch unchanged");
Check((await PutRule(1, 1405, 1)).StatusCode == HttpStatusCode.OK, "update weekday mask");
var oneWeek = await (await Range(1, "1405/01/01", "1405/01/07")).Content.ReadFromJsonAsync<HrBranchCalendarService.RangeResult>();
Check(oneWeek is { WorkDays: 1 } && oneWeek.Days.Single(d => d.IsWorkday).WeekDay == 0, "weekday bit zero is Saturday");
var leapYear = Enumerable.Range(1390, 20).First(y => new System.Globalization.PersianCalendar().IsLeapYear(y));
Check((await PutRule(1, leapYear, 127)).StatusCode == HttpStatusCode.OK, "leap year rule");
var leapDay = $"{leapYear}/12/30";
Check((await PutDay(1, leapYear, leapDay, false)).StatusCode == HttpStatusCode.OK, "valid leap day accepted");
var leap = await (await Range(1, leapDay, leapDay)).Content.ReadFromJsonAsync<HrBranchCalendarService.RangeResult>();
Check(leap is { WorkDays: 0 } && leap.Days.Single().IsException, "leap day evaluated correctly");
Check((await Range(1, "1405/01/01", "1407/01/02")).StatusCode == HttpStatusCode.BadRequest, "excessive range rejected");
// === Attendance engine and operations wired to branch calendar (fail-closed, no fallback) ===
Identity("1", "Admin");
hr.HrmAttLeaveTypes.Add(new HrmAttLeaveType { Code = "ANNUAL", Title = "سالانه", AnnualQuotaDays = 26, IsPaid = true });
foreach (var fixture in await hr.HrmEmpPersons.Where(p => p.Id == 90 || p.Id == 92 || p.Id == 93).ToListAsync()) fixture.IsActive = true;
await hr.SaveChangesAsync();
var deniedRebuild = await client.PostAsJsonAsync("/api/hrm/HrAttendance/rebuild", new { year = 1405, month = 7 });
Check(deniedRebuild.StatusCode == HttpStatusCode.Conflict, "rebuild must fail closed while any active person lacks a branch");
Check(await hr.HrmAttDailies.CountAsync() == 0, "no daily rows written when branch calendar is incomplete");
hr.HrmEmpEmployments.RemoveRange(await hr.HrmEmpEmployments.Where(e => e.PersonId == 90 || e.PersonId == 92 || e.PersonId == 93).ToListAsync());
hr.HrmEmpPersons.RemoveRange(await hr.HrmEmpPersons.Where(p => p.Id == 90 || p.Id == 92 || p.Id == 93).ToListAsync());
await hr.SaveChangesAsync();
Check((await PutRule(1, 1405, 127)).StatusCode == HttpStatusCode.OK, "branch one rule reset to all days");
var rebuilt = await client.PostAsJsonAsync("/api/hrm/HrAttendance/rebuild", new { year = 1405, month = 7 });
Check(rebuilt.IsSuccessStatusCode, "rebuild succeeds once every active person has a configured branch");
hr.ChangeTracker.Clear();
var worker = await hr.HrmEmpPersons.SingleAsync(p => p.NationalId == "0000000001");
var daysInMonth7 = new System.Globalization.PersianCalendar().GetDaysInMonth(1405, 7);
var monthRows = await hr.HrmAttDailies.Where(d => d.WorkDate.StartsWith("1405/07/")).ToListAsync();
var workerRows = monthRows.Where(d => d.PersonId == worker.Id).ToList();
Check(workerRows.Count == daysInMonth7, $"rebuilt every day of the month ({workerRows.Count})");
Check(workerRows.All(d => d.Status == "غایب"), "branch workdays without punches are absent");
Check((await PutDay(1, 1405, "1405/07/15", false, "تعطیل آزمایشی")).StatusCode == HttpStatusCode.OK, "exception stored");
Check((await client.PostAsJsonAsync("/api/hrm/HrAttendance/rebuild", new { year = 1405, month = 7 })).IsSuccessStatusCode, "rebuild after exception");
hr.ChangeTracker.Clear();
var exDay = await hr.HrmAttDailies.SingleAsync(d => d.PersonId == worker.Id && d.WorkDate == "1405/07/15");
Check(exDay.Status == "تعطیل" && exDay.IsHoliday, "branch exception day is non-working");
Check((await client.DeleteAsync($"{calendarBase}/1/1405/exception?date=1405%2F07%2F15")).StatusCode == HttpStatusCode.OK, "exception removed");
Check((await client.PostAsJsonAsync("/api/hrm/HrAttendance/rebuild", new { year = 1405, month = 7 })).IsSuccessStatusCode, "rebuild after exception removal");
var badPunch = await client.PostAsJsonAsync("/api/hrm/HrAttendance/punches", new { personId = worker.Id, workDate = "1407/01/05", punchTime = "08:10", kind = "ورود" });
Check(badPunch.StatusCode == HttpStatusCode.Conflict, "punch blocked without branch calendar");
Check(!await hr.HrmAttPunches.AnyAsync(p => p.PersonId == worker.Id && p.WorkDate == "1407/01/05"), "punch not saved when calendar incomplete");
var okPunch = await client.PostAsJsonAsync("/api/hrm/HrAttendance/punches", new { personId = worker.Id, workDate = "1405/07/05", punchTime = "08:10", kind = "ورود", note = (string?)null });
Check(okPunch.StatusCode == HttpStatusCode.Created, "punch accepted with configured calendar");
var leaveNoCal = await client.PostAsJsonAsync("/api/hrm/HrAttendance/leave-requests", new { personId = worker.Id, leaveTypeCode = "ANNUAL", fromDate = "1407/07/01", toDate = "1407/07/02", isHourly = false, days = (decimal?)null, reason = "test" });
Check(leaveNoCal.StatusCode == HttpStatusCode.Conflict, "leave blocked without branch calendar");
var leave = await client.PostAsJsonAsync("/api/hrm/HrAttendance/leave-requests", new { personId = worker.Id, leaveTypeCode = "ANNUAL", fromDate = "1405/07/01", toDate = "1405/07/03", isHourly = false, days = (decimal?)null, reason = "test" });
Check(leave.StatusCode == HttpStatusCode.Created, "leave created with branch calendar");
var leaveResult = await leave.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
Check(leaveResult.GetProperty("days").GetDecimal() == 3, "leave days counted from branch calendar");
hr.HrmAttLeaveRequests.Remove(await hr.HrmAttLeaveRequests.FirstAsync(l => l.Id == leaveResult.GetProperty("id").GetInt32()));
await hr.SaveChangesAsync();
Check((await PutDay(1, 1405, "1405/07/03", false)).StatusCode == HttpStatusCode.OK, "exception for leave count");
var leave2 = await client.PostAsJsonAsync("/api/hrm/HrAttendance/leave-requests", new { personId = worker.Id, leaveTypeCode = "ANNUAL", fromDate = "1405/07/01", toDate = "1405/07/03", isHourly = false, days = (decimal?)null, reason = "test" });
var leave2Result = await leave2.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
Check(leave2.StatusCode == HttpStatusCode.Created && leave2Result.GetProperty("days").GetDecimal() == 2, "branch exception reduces leave days");
hr.HrmAttLeaveRequests.Remove(await hr.HrmAttLeaveRequests.FirstAsync(l => l.Id == leave2Result.GetProperty("id").GetInt32()));
await hr.SaveChangesAsync();
Check((await client.DeleteAsync($"{calendarBase}/1/1405/exception?date=1405%2F07%2F03")).StatusCode == HttpStatusCode.OK, "exception removed");
// === Payroll wired to branch attendance + explicit settings (fail-closed) ===
Identity("1", "Admin");
async Task<HttpResponseMessage> PutSettings(short year, decimal seniorityRate = 0m, decimal minWage = 100_000_000m) =>
    await client.PutAsJsonAsync("/api/hrm/HrPayroll/settings", new
    {
        year, minWage, insuranceEmployeeRate = 0.07m, insuranceEmployerRate = 0.23m,
        insuranceCeiling = 0m, taxExemption = 100_000_000m, standardHoursPerMonth = 220,
        overtimeFactor = 1.4m, housingAllowance = 9_000_000m, foodAllowance = 14_000_000m,
        marriageAllowance = 0m, childAllowance = 0m, seniorityAnnualRate = seniorityRate, isActive = true
    });
async Task<HttpResponseMessage> CalcPayroll(short year, byte month, bool force = false) =>
    await client.PostAsJsonAsync("/api/hrm/HrPayroll/calculate", new { year, month, force });
Check((await CalcPayroll(1405, 7)).StatusCode == HttpStatusCode.Conflict, "payroll blocked until explicit settings exist for the year");
Check(await hr.HrmPayPayslips.CountAsync() == 0, "no payslips written without settings");
Check((await PutSettings(1405, seniorityRate: 73_000_000m)).StatusCode == HttpStatusCode.OK, "settings saved for 1405");
var payRes = await CalcPayroll(1405, 7);
Check(payRes.IsSuccessStatusCode, "payroll calculates once attendance, calendar and settings exist");
var payJson = await payRes.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
Check(payJson.GetProperty("payslips").GetInt32() == 2 && payJson.GetProperty("gross").GetDecimal() > 0, "one payslip per active person with monthly attendance (person 25 is inactive)");
hr.ChangeTracker.Clear();
var slips = await hr.HrmPayPayslips.AsNoTracking().ToListAsync();
Check(slips.Count == 2 && slips.All(x => x.WorkDays == 30), "payslips use branch workdays (1405/07 = 30 Jalali days)");
var workerSlip = slips.Single(x => x.PersonId == worker.Id);
Check(workerSlip.AbsentDays == 29 && workerSlip.OvertimeHours == 0, "punch day is no longer counted absent because monthly rebuild is immediate");
var fullAbsentSlip = slips.Single(x => x.PersonId == manualPerson.Id);
Check(fullAbsentSlip.BaseSalary == 100_000_000m, "missing base salary falls back to explicit year MinWage setting");
var slipLines = await hr.HrmPayPayslipLines.AsNoTracking().ToListAsync();
Check(slipLines.Count(l => l.ComponentCode == "ABSENCE") >= 1, "absence deduction lines produced");
var fullAbsence = slipLines.Single(l => l.PayslipId == fullAbsentSlip.Id && l.ComponentCode == "ABSENCE");
Check(fullAbsence.Amount == 100_000_000m, "absence deduction = 30 days x MinWage / 30 branch workdays");
var grossBefore = slips.Sum(x => x.GrossAmount);
var rerun = await CalcPayroll(1405, 7);
Check(rerun.IsSuccessStatusCode, "recalculation is supported for unlocked period");
hr.ChangeTracker.Clear();
Check(await hr.HrmPayPayslips.CountAsync() == 2 && (await hr.HrmPayPayslips.Select(x => x.GrossAmount).ToListAsync()).Sum() == grossBefore, "recalculation is idempotent (same slips, same gross)");
var periodId = (await hr.HrmPayPeriods.SingleAsync(x => x.Year == 1405 && x.MonthNo == 7)).Id;
Check((await client.PostAsync($"/api/hrm/HrPayroll/period/{periodId}/approve", null)).IsSuccessStatusCode, "period approved");
Check((await CalcPayroll(1405, 7)).StatusCode == HttpStatusCode.Conflict, "approved period cannot be recalculated silently");
Check((await CalcPayroll(1405, 7, force: true)).IsSuccessStatusCode, "explicit force recalculates under lock");
// stale monthly rows cannot be paid once the branch calendar is gone (fail-closed, no silent recalc)
var rule = await hr.HrmBranchCalendarRules.SingleAsync(x => x.BranchId == 1 && x.Year == 1405);
var grossAtLock = slips.Sum(x => x.GrossAmount);
hr.HrmBranchCalendarRules.Remove(rule);
await hr.SaveChangesAsync();
Check((await CalcPayroll(1406, 1)).StatusCode == HttpStatusCode.Conflict, "no settings for 1406: year fallback refused");
Check(await hr.HrmPayPayslips.CountAsync(x => x.Year == 1406) == 0, "no payslips written for unconfigured year");
var blocked = await CalcPayroll(1405, 7, force: true);
Check(blocked.StatusCode == HttpStatusCode.Conflict, "missing branch calendar blocks payroll even with existing monthly rows and force");
hr.ChangeTracker.Clear();
Check((await hr.HrmPayPayslips.Select(x => x.GrossAmount).ToListAsync()).Sum() == grossAtLock, "blocked payroll left approved payslips untouched");
hr.HrmBranchCalendarRules.Add(new HrmBranchCalendarRule { BranchId = 1, Year = 1405, WorkingDaysMask = 127, DayStart = "08:00", DayEnd = "17:00" });
await hr.SaveChangesAsync();
Check((await CalcPayroll(1405, 7, force: true)).IsSuccessStatusCode, "restoring explicit calendar re-enables payroll");
await web.StopAsync();
Console.WriteLine("PASS: personnel, legacy assignment, branch calendar, attendance AND payroll engines wired to it (fail-closed, SQLite).");

sealed class TestAccountingService : Inventory.Api.Services.Accounting.IAccountingService { }
