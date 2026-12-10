using Inventory.Api.Modules.Hrm.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

public static class HrLegacyBranchSchema
{
    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        string[] sql =
        [
            @"IF OBJECT_ID(N'dbo.Hrm_EMP_LegacyBranchAssignmentAudit','U') IS NULL
              CREATE TABLE dbo.Hrm_EMP_LegacyBranchAssignmentAudit (
                Id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_EMP_LegacyBranchAssignmentAudit PRIMARY KEY,
                PersonId INT NOT NULL, EmploymentId INT NOT NULL, CompanyId INT NOT NULL, BranchId INT NOT NULL,
                ActorUserId INT NOT NULL, AssignedAtUtc DATETIME2 NOT NULL, Note NVARCHAR(300) NULL);",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.Hrm_EMP_LegacyBranchAssignmentAudit') AND name=N'IX_Hrm_EMP_LegacyBranchAssignmentAudit_EmploymentId')
              CREATE UNIQUE INDEX IX_Hrm_EMP_LegacyBranchAssignmentAudit_EmploymentId ON dbo.Hrm_EMP_LegacyBranchAssignmentAudit(EmploymentId);",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.Hrm_EMP_LegacyBranchAssignmentAudit') AND name=N'IX_Hrm_EMP_LegacyBranchAssignmentAudit_PersonId_AssignedAtUtc')
              CREATE INDEX IX_Hrm_EMP_LegacyBranchAssignmentAudit_PersonId_AssignedAtUtc ON dbo.Hrm_EMP_LegacyBranchAssignmentAudit(PersonId, AssignedAtUtc);"
        ];
        await HrSchemaRunner.RunAsync(db, nameof(HrLegacyBranchSchema), sql, ct);
    }
}
