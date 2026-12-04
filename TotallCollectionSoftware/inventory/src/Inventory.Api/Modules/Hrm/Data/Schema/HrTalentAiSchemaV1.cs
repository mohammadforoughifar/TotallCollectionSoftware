using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>ساخت ۱۰ جدول فاز ۱۲ (Hrm_AIT_*) در SQL Server — ایدمپوتنت.</summary>
public static class HrTalentAiSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_AIT_Model','U') IS NULL
          CREATE TABLE dbo.Hrm_AIT_Model (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_AIT_Model PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(120) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            Version NVARCHAR(20) NOT NULL,
            Algorithm NVARCHAR(60) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            TrainedAt NVARCHAR(19) NULL,
            SampleSize INT NOT NULL,
            Accuracy DECIMAL(5,2) NOT NULL,
            Mae DECIMAL(5,2) NOT NULL,
            HorizonMonths INT NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_AIT_Feature','U') IS NULL
          CREATE TABLE dbo.Hrm_AIT_Feature (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_AIT_Feature PRIMARY KEY,
            Code NVARCHAR(40) NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            Category NVARCHAR(30) NOT NULL,
            Source NVARCHAR(40) NOT NULL,
            Weight DECIMAL(6,2) NOT NULL,
            Importance DECIMAL(6,2) NOT NULL,
            Direction NVARCHAR(20) NOT NULL,
            IsActive BIT NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_AIT_Prediction','U') IS NULL
          CREATE TABLE dbo.Hrm_AIT_Prediction (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_AIT_Prediction PRIMARY KEY,
            ModelCode NVARCHAR(20) NOT NULL,
            PersonId INT NOT NULL,
            RiskScore INT NOT NULL,
            RiskBand NVARCHAR(20) NOT NULL,
            Confidence INT NOT NULL,
            HorizonMonths INT NOT NULL,
            TopFactorCode NVARCHAR(60) NOT NULL,
            Trend NVARCHAR(20) NOT NULL,
            PreviousScore INT NOT NULL,
            PredictedAt NVARCHAR(19) NOT NULL,
            ActionKind NVARCHAR(30) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_AIT_ScoreFactor','U') IS NULL
          CREATE TABLE dbo.Hrm_AIT_ScoreFactor (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_AIT_ScoreFactor PRIMARY KEY,
            PredictionId INT NOT NULL,
            FactorCode NVARCHAR(40) NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            ObservedValue NVARCHAR(60) NOT NULL,
            Contribution DECIMAL(6,2) NOT NULL,
            Effect NVARCHAR(20) NOT NULL,
            Explanation NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_AIT_Succession','U') IS NULL
          CREATE TABLE dbo.Hrm_AIT_Succession (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_AIT_Succession PRIMARY KEY,
            PositionId INT NOT NULL,
            PositionTitle NVARCHAR(80) NOT NULL,
            CurrentHolderPersonId INT NULL,
            CandidatePersonId INT NOT NULL,
            Rank INT NOT NULL,
            ReadinessScore INT NOT NULL,
            ReadinessBand NVARCHAR(20) NOT NULL,
            Criticality NVARCHAR(30) NOT NULL,
            GapSummary NVARCHAR(200) NULL,
            Status NVARCHAR(30) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_AIT_CareerPath','U') IS NULL
          CREATE TABLE dbo.Hrm_AIT_CareerPath (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_AIT_CareerPath PRIMARY KEY,
            PersonId INT NOT NULL,
            FromPosition NVARCHAR(80) NOT NULL,
            TargetPosition NVARCHAR(80) NOT NULL,
            [Step] INT NOT NULL,
            FitScore INT NOT NULL,
            MonthsToReady INT NOT NULL,
            RequiredSkills NVARCHAR(200) NULL,
            Rationale NVARCHAR(200) NULL,
            Status NVARCHAR(20) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_AIT_SkillGap','U') IS NULL
          CREATE TABLE dbo.Hrm_AIT_SkillGap (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_AIT_SkillGap PRIMARY KEY,
            PersonId INT NOT NULL,
            SkillCode NVARCHAR(40) NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            CurrentLevel INT NOT NULL,
            RequiredLevel INT NOT NULL,
            Gap INT NOT NULL,
            Priority NVARCHAR(20) NOT NULL,
            Source NVARCHAR(40) NOT NULL,
            Suggestion NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_AIT_Recommendation','U') IS NULL
          CREATE TABLE dbo.Hrm_AIT_Recommendation (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_AIT_Recommendation PRIMARY KEY,
            PersonId INT NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            Title NVARCHAR(120) NOT NULL,
            Detail NVARCHAR(300) NOT NULL,
            Priority NVARCHAR(20) NOT NULL,
            ImpactScore INT NOT NULL,
            EffortScore INT NOT NULL,
            Status NVARCHAR(30) NOT NULL,
            CreatedAt NVARCHAR(19) NOT NULL,
            DueDate NVARCHAR(19) NULL,
            Owner NVARCHAR(80) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_AIT_Run','U') IS NULL
          CREATE TABLE dbo.Hrm_AIT_Run (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_AIT_Run PRIMARY KEY,
            ModelCode NVARCHAR(20) NOT NULL,
            RunAt NVARCHAR(19) NOT NULL,
            DurationSeconds INT NOT NULL,
            RecordsScored INT NOT NULL,
            DriftPercent INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            [Trigger] NVARCHAR(20) NOT NULL,
            RunBy NVARCHAR(80) NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_AIT_Scenario','U') IS NULL
          CREATE TABLE dbo.Hrm_AIT_Scenario (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_AIT_Scenario PRIMARY KEY,
            Title NVARCHAR(120) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            SalaryRaisePercent DECIMAL(5,2) NOT NULL,
            OvertimeCutPercent DECIMAL(5,2) NOT NULL,
            TrainingHours INT NOT NULL,
            BaseAvgRisk INT NOT NULL,
            SimulatedAvgRisk INT NOT NULL,
            AffectedCount INT NOT NULL,
            CostEstimate DECIMAL(18,0) NOT NULL,
            RetentionGain INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            CreatedAt NVARCHAR(19) NOT NULL,
            CreatedBy NVARCHAR(80) NULL,
            Note NVARCHAR(200) NULL);"
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        // دستورهای DDL زیر مخصوص SQL Server هستند؛ روی SQLite ساخت جدول‌ها از مدل (EnsureCreated) انجام می‌شود.
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrTalentAiSchemaV1), Statements, ct);
    }
}
