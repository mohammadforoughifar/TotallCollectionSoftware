using Inventory.Api.Modules.Hrm.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

public static class HrBranchAccessSchema
{
    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        string[] sql =
        [
            @"IF OBJECT_ID(N'dbo.Hrm_SEC_UserBranchGrant','U') IS NULL
              CREATE TABLE dbo.Hrm_SEC_UserBranchGrant (
                UserId INT NOT NULL, BranchId INT NOT NULL,
                CONSTRAINT PK_Hrm_SEC_UserBranchGrant PRIMARY KEY (UserId, BranchId),
                CONSTRAINT FK_Hrm_SEC_UserBranchGrant_Branch FOREIGN KEY (BranchId) REFERENCES dbo.Hrm_BAS_Branch(Id));",
            @"IF OBJECT_ID(N'dbo.Hrm_SEC_UserBranchGrantAudit','U') IS NULL
              CREATE TABLE dbo.Hrm_SEC_UserBranchGrantAudit (
                Id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SEC_UserBranchGrantAudit PRIMARY KEY,
                UserId INT NOT NULL, BranchId INT NOT NULL, ActorUserId INT NOT NULL,
                Granted BIT NOT NULL, ChangedAtUtc DATETIME2 NOT NULL);",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.Hrm_SEC_UserBranchGrantAudit') AND name=N'IX_Hrm_SEC_UserBranchGrantAudit_UserId_ChangedAtUtc')
              CREATE INDEX IX_Hrm_SEC_UserBranchGrantAudit_UserId_ChangedAtUtc ON dbo.Hrm_SEC_UserBranchGrantAudit(UserId, ChangedAtUtc);"
        ];
        await HrSchemaRunner.RunAsync(db, nameof(HrBranchAccessSchema), sql, ct);
    }
}
