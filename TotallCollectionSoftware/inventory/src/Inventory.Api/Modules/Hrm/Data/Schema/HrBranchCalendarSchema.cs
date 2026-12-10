using Inventory.Api.Modules.Hrm.Data;
using Microsoft.EntityFrameworkCore;
namespace Inventory.Api.Modules.Hrm.Data.Schema;

public static class HrBranchCalendarSchema
{
    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        string[] sql =
        [
            @"IF OBJECT_ID(N'dbo.Hrm_BAS_BranchCalendarRule','U') IS NULL
              CREATE TABLE dbo.Hrm_BAS_BranchCalendarRule (
                BranchId INT NOT NULL, [Year] SMALLINT NOT NULL, WorkingDaysMask TINYINT NOT NULL,
                DayStart NVARCHAR(5) NOT NULL, DayEnd NVARCHAR(5) NOT NULL,
                CONSTRAINT PK_Hrm_BAS_BranchCalendarRule PRIMARY KEY (BranchId, [Year]));",
            @"IF OBJECT_ID(N'dbo.Hrm_BAS_BranchCalendarException','U') IS NULL
              CREATE TABLE dbo.Hrm_BAS_BranchCalendarException (
                BranchId INT NOT NULL, [Date] NVARCHAR(10) NOT NULL, IsWorkday BIT NOT NULL, Note NVARCHAR(120) NULL,
                CONSTRAINT PK_Hrm_BAS_BranchCalendarException PRIMARY KEY (BranchId, [Date]));"
        ];
        await HrSchemaRunner.RunAsync(db, nameof(HrBranchCalendarSchema), sql, ct);
    }
}
