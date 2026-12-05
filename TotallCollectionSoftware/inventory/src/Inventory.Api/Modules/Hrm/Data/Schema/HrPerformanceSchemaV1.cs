using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>ساخت ۱۰ جدول فاز ۵ (Hrm_PRF_*) در SQL Server — ایدمپوتنت.</summary>
public static class HrPerformanceSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_PRF_Cycle','U') IS NULL
          CREATE TABLE dbo.Hrm_PRF_Cycle (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PRF_Cycle PRIMARY KEY,
            Year SMALLINT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(60) NOT NULL,
            Kind NVARCHAR(20) NOT NULL,
            StartDate NVARCHAR(10) NOT NULL,
            EndDate NVARCHAR(10) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            GoalWeight DECIMAL(12,6) NOT NULL,
            CompetencyWeight DECIMAL(12,6) NOT NULL,
            ScaleMax INT NOT NULL,
            FinalizedAt DATETIME2 NULL,
            FinalizedBy NVARCHAR(80) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_PRF_Template','U') IS NULL
          CREATE TABLE dbo.Hrm_PRF_Template (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PRF_Template PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(60) NOT NULL,
            Kind NVARCHAR(20) NOT NULL,
            Description NVARCHAR(300) NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_PRF_Template_IsActive DEFAULT(0));",
        @"IF OBJECT_ID(N'dbo.Hrm_PRF_Criterion','U') IS NULL
          CREATE TABLE dbo.Hrm_PRF_Criterion (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PRF_Criterion PRIMARY KEY,
            TemplateId INT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(120) NOT NULL,
            Category NVARCHAR(30) NOT NULL,
            Weight DECIMAL(12,6) NOT NULL,
            MeasureKind NVARCHAR(20) NOT NULL,
            MaxScore INT NOT NULL,
            SortNo INT NOT NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_PRF_Criterion_IsActive DEFAULT(0));",
        @"IF OBJECT_ID(N'dbo.Hrm_PRF_Goal','U') IS NULL
          CREATE TABLE dbo.Hrm_PRF_Goal (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PRF_Goal PRIMARY KEY,
            CycleId INT NOT NULL,
            PersonId INT NOT NULL,
            Title NVARCHAR(160) NOT NULL,
            Weight DECIMAL(12,6) NOT NULL,
            TargetValue DECIMAL(12,6) NOT NULL,
            ActualValue DECIMAL(12,6) NOT NULL,
            Unit NVARCHAR(20) NULL,
            MeasureNote NVARCHAR(200) NULL,
            AchievementPercent DECIMAL(12,6) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            DueDate NVARCHAR(10) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_PRF_Evaluation','U') IS NULL
          CREATE TABLE dbo.Hrm_PRF_Evaluation (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PRF_Evaluation PRIMARY KEY,
            CycleId INT NOT NULL,
            PersonId INT NOT NULL,
            EvaluatorPersonId INT NULL,
            EvaluatorKind NVARCHAR(20) NOT NULL,
            EvaluatorName NVARCHAR(80) NULL,
            Status NVARCHAR(20) NOT NULL,
            TotalScore DECIMAL(12,6) NOT NULL,
            Grade NVARCHAR(5) NULL,
            SubmittedAt DATETIME2 NULL,
            Note NVARCHAR(300) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_PRF_Score','U') IS NULL
          CREATE TABLE dbo.Hrm_PRF_Score (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PRF_Score PRIMARY KEY,
            EvaluationId INT NOT NULL,
            CriterionId INT NOT NULL,
            Score DECIMAL(12,6) NOT NULL,
            Weight DECIMAL(12,6) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_PRF_Competency','U') IS NULL
          CREATE TABLE dbo.Hrm_PRF_Competency (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PRF_Competency PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Category NVARCHAR(30) NOT NULL,
            Description NVARCHAR(300) NULL,
            RequiredLevel INT NOT NULL,
            IsCore BIT NOT NULL CONSTRAINT DF_Hrm_PRF_Competency_IsCore DEFAULT(0));",
        @"IF OBJECT_ID(N'dbo.Hrm_PRF_PersonCompetency','U') IS NULL
          CREATE TABLE dbo.Hrm_PRF_PersonCompetency (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PRF_PersonCompetency PRIMARY KEY,
            PersonId INT NOT NULL,
            CompetencyCode NVARCHAR(20) NOT NULL,
            CurrentLevel INT NOT NULL,
            TargetLevel INT NOT NULL,
            AssessedAt NVARCHAR(10) NOT NULL,
            Source NVARCHAR(40) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_PRF_Review','U') IS NULL
          CREATE TABLE dbo.Hrm_PRF_Review (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PRF_Review PRIMARY KEY,
            EvaluationId INT NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            MeetingDate NVARCHAR(10) NOT NULL,
            Summary NVARCHAR(400) NULL,
            EvaluatorName NVARCHAR(80) NULL,
            Status NVARCHAR(20) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_PRF_Plan','U') IS NULL
          CREATE TABLE dbo.Hrm_PRF_Plan (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PRF_Plan PRIMARY KEY,
            PersonId INT NOT NULL,
            CycleId INT NULL,
            Source NVARCHAR(30) NOT NULL,
            Title NVARCHAR(160) NOT NULL,
            StartDate NVARCHAR(10) NOT NULL,
            EndDate NVARCHAR(10) NOT NULL,
            Progress INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Owner NVARCHAR(80) NULL);",
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrPerformanceSchemaV1), Statements, ct);
    }
}
