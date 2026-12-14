using Inventory.Api.Modules.Hrm.Data;
using Inventory.Api.Modules.Hrm.Entities;
using Inventory.Api.Modules.Hrm.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

static class ImportTests
{
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static HrPersonnelImportService.PreviewRow Row(int number, string nid, string? unit = null, string? position = null) =>
        new(number, new Dictionary<string, string?> { ["firstName"] = "Test", ["lastName"] = "Employee", ["nationalId"] = nid, ["orgUnit"] = unit, ["position"] = position }, true, new(), new(), false, false);
    public static async Task Run()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<HrmDbContext>().UseSqlite(connection).Options;
        await using var db = new HrmDbContext(options);
        await db.Database.EnsureCreatedAsync();
        db.HrmBaseCompanies.AddRange(new HrmBaseCompany { Id = 1, Name = "A" }, new HrmBaseCompany { Id = 2, Name = "B" }, new HrmBaseCompany { Id = 3, Name = "off", IsActive = false });
        db.HrmBaseBranches.AddRange(new HrmBaseBranch { Id = 1, CompanyId = 1 }, new HrmBaseBranch { Id = 2, CompanyId = 2 }, new HrmBaseBranch { Id = 3, CompanyId = 1, IsActive = false }, new HrmBaseBranch { Id = 4, CompanyId = 3 });
        db.HrmBaseOrgUnits.AddRange(new HrmBaseOrgUnit { Id = 1, CompanyId = 1, Name = "A unit" }, new HrmBaseOrgUnit { Id = 2, CompanyId = 2, Name = "B unit" });
        db.HrmBasePositions.AddRange(new HrmBasePosition { Id = 1, OrgUnitId = 1, Title = "A job" }, new HrmBasePosition { Id = 2, OrgUnitId = 2, Title = "B job" });
        db.HrmEmpPersons.Add(new HrmEmpPerson { Id = 20, PersonnelCode = "OLD", NationalId = "1234567890" });
        db.HrmEmpEmployments.Add(new HrmEmpEmployment { PersonId = 20, BranchId = null });
        await db.SaveChangesAsync();
        var row = Row(1, "0000000001", "A unit", "A job");
        foreach (var (company, branch) in new[] { (0, 1), (1, -1), (1, 2), (1, 3), (3, 4), (1, 99) })
        {
            var rejected = false;
            try { await HrPersonnelImportService.CommitAsync(db, new[] { row }, "manager", company, branch); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected && await db.HrmEmpPersons.CountAsync() == 1, "invalid selection created a person");
        }
        var result = await HrPersonnelImportService.CommitAsync(db, new[] { row, Row(2, "0000000002", "B unit"), Row(3, "0000000003", "A unit", "B job"), Row(4, "0000000004") }, "manager", 1, 1);
        Check(result.Created == 2 && result.Skipped == 2, "reject foreign unit/job and retain valid rows");
        var employments = await db.HrmEmpEmployments.AsNoTracking().Where(e => e.PersonId != 20).ToListAsync();
        Check(employments.Count == 2 && employments.All(e => e.BranchId == 1 && e.CompanyId == 1), "branch and company must be recorded for all new rows");
        Check(employments.Single(e => e.OrgUnitId != null).PositionId == 1, "correct unit and position");
        Check((await db.HrmEmpEmployments.AsNoTracking().SingleAsync(e => e.PersonId == 20)).BranchId == null, "legacy unchanged");
        var duplicate = await HrPersonnelImportService.CommitAsync(db, new[] { row }, "manager", 1, 1);
        Check(duplicate.Created == 0 && duplicate.Skipped == 1, "repeat national ID skipped");
        var forged = Row(8, "bad");
        var invalid = await HrPersonnelImportService.CommitAsync(db, new[] { forged }, "manager", 1, 1);
        Check(invalid.Created == 0 && invalid.Skipped == 1, "untrusted preview flags cannot bypass required national ID");
        var noBranch = await HrPersonnelImportService.CommitAsync(db, new[] { Row(10, "0000000010") }, "manager", 1, null);
        var zeroBranch = await HrPersonnelImportService.CommitAsync(db, new[] { Row(11, "0000000011") }, "manager", 1, 0);
        Check(noBranch.Created == 1 && zeroBranch.Created == 1, "null and legacy zero branch both accepted");
        var optionalIds = await db.HrmEmpPersons.Where(p => p.NationalId == "0000000010" || p.NationalId == "0000000011").Select(p => p.Id).ToListAsync();
        Check(await db.HrmEmpEmployments.CountAsync(e => optionalIds.Contains(e.PersonId) && e.BranchId == null) == 2, "optional branch stored as null without inventing an assignment");
        Console.WriteLine("PASS optional-branch import, validation, repeat protection and historical preservation");
        // Force a failure after the first SaveChanges has inserted the person.
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_employment BEFORE INSERT ON HrmEmpEmployments BEGIN SELECT RAISE(FAIL, 'forced failure'); END;");
        var failed = false;
        try { await HrPersonnelImportService.CommitAsync(db, new[] { Row(9, "0000000009") }, "manager", 1, 1); }
        catch (DbUpdateException) { failed = true; }
        await using var verify = new HrmDbContext(options);
        Check(failed && !await verify.HrmEmpPersons.AnyAsync(x => x.NationalId == "0000000009"), "transaction must roll back person when employment fails");
        Console.WriteLine("PASS import transaction rollback after injected database failure");
    }
}
