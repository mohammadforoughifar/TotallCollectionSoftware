using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>ساخت ۱۰ جدول فاز ۱۴ (Hrm_SUC_*) در SQL Server — ایدمپوتنت.</summary>
public static class HrSuccessionSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_SUC_Track','U') IS NULL
          CREATE TABLE dbo.Hrm_SUC_Track (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SUC_Track PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            Family NVARCHAR(40) NOT NULL,
            Description NVARCHAR(200) NULL,
            OwnerName NVARCHAR(80) NULL,
            Status NVARCHAR(20) NOT NULL,
            CreatedAt DATETIME2 NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SUC_TrackLevel','U') IS NULL
          CREATE TABLE dbo.Hrm_SUC_TrackLevel (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SUC_TrackLevel PRIMARY KEY,
            TrackId INT NOT NULL,
            LevelNo INT NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            MinYears INT NOT NULL,
            RequiredEducation NVARCHAR(30) NOT NULL,
            RequiredSkills NVARCHAR(200) NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SUC_Pool','U') IS NULL
          CREATE TABLE dbo.Hrm_SUC_Pool (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SUC_Pool PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Scope NVARCHAR(30) NOT NULL,
            OwnerName NVARCHAR(80) NULL,
            TargetYear NVARCHAR(4) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SUC_Member','U') IS NULL
          CREATE TABLE dbo.Hrm_SUC_Member (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SUC_Member PRIMARY KEY,
            PoolId INT NOT NULL,
            PersonId INT NULL,
            FullName NVARCHAR(120) NOT NULL,
            PositionTitle NVARCHAR(80) NULL,
            OrgUnitId INT NULL,
            Performance INT NOT NULL,
            Potential INT NOT NULL,
            Box NVARCHAR(30) NOT NULL,
            Tier NVARCHAR(2) NOT NULL,
            JoinedDate NVARCHAR(10) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SUC_KeyPosition','U') IS NULL
          CREATE TABLE dbo.Hrm_SUC_KeyPosition (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SUC_KeyPosition PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            OrgUnitId INT NULL,
            IncumbentName NVARCHAR(120) NULL,
            Criticality NVARCHAR(20) NOT NULL,
            VacancyRisk NVARCHAR(20) NOT NULL,
            ImpactScore INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SUC_Successor','U') IS NULL
          CREATE TABLE dbo.Hrm_SUC_Successor (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SUC_Successor PRIMARY KEY,
            KeyPositionId INT NOT NULL,
            MemberId INT NULL,
            FullName NVARCHAR(120) NOT NULL,
            Readiness NVARCHAR(30) NOT NULL,
            ReadinessPercent INT NOT NULL,
            Rank INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SUC_Assessment','U') IS NULL
          CREATE TABLE dbo.Hrm_SUC_Assessment (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SUC_Assessment PRIMARY KEY,
            MemberId INT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            AssessDate NVARCHAR(10) NOT NULL,
            Competency NVARCHAR(60) NOT NULL,
            Score DECIMAL(18,4) NOT NULL,
            MaxScore DECIMAL(18,4) NOT NULL,
            PassScore DECIMAL(18,4) NOT NULL,
            [Percent] INT NOT NULL,
            Result NVARCHAR(20) NOT NULL,
            EvaluatorName NVARCHAR(80) NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SUC_DevPlan','U') IS NULL
          CREATE TABLE dbo.Hrm_SUC_DevPlan (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SUC_DevPlan PRIMARY KEY,
            MemberId INT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(120) NOT NULL,
            StartDate NVARCHAR(10) NOT NULL,
            EndDate NVARCHAR(10) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            ProgressPercent INT NOT NULL,
            OwnerName NVARCHAR(80) NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SUC_PlanItem','U') IS NULL
          CREATE TABLE dbo.Hrm_SUC_PlanItem (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SUC_PlanItem PRIMARY KEY,
            PlanId INT NOT NULL,
            Title NVARCHAR(120) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            DueDate NVARCHAR(10) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            ProgressPercent INT NOT NULL,
            Cost DECIMAL(18,4) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SUC_Review','U') IS NULL
          CREATE TABLE dbo.Hrm_SUC_Review (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SUC_Review PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            ReviewDate NVARCHAR(10) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            ChairName NVARCHAR(80) NOT NULL,
            PoolId INT NULL,
            Participants INT NOT NULL,
            Decisions INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Note NVARCHAR(200) NULL);",
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrSuccessionSchemaV1), Statements, ct);
    }
}
