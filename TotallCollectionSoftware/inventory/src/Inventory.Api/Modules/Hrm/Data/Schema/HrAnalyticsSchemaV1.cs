using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>ساخت ۱۰ جدول فاز ۱۵ (Hrm_ANL_*) در SQL Server — ایدمپوتنت.</summary>
public static class HrAnalyticsSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_ANL_Dashboard','U') IS NULL
          CREATE TABLE dbo.Hrm_ANL_Dashboard (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ANL_Dashboard PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            Audience NVARCHAR(30) NOT NULL,
            Period NVARCHAR(20) NOT NULL,
            OwnerName NVARCHAR(80) NULL,
            Status NVARCHAR(20) NOT NULL,
            IsDefault BIT NOT NULL CONSTRAINT DF_Hrm_ANL_Dashboard_IsDefault DEFAULT(0),
            Note NVARCHAR(200) NULL,
            CreatedAt DATETIME2 NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ANL_Widget','U') IS NULL
          CREATE TABLE dbo.Hrm_ANL_Widget (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ANL_Widget PRIMARY KEY,
            DashboardId INT NOT NULL,
            MetricId INT NULL,
            Title NVARCHAR(100) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            Size NVARCHAR(10) NOT NULL,
            OrderNo INT NOT NULL,
            Color NVARCHAR(20) NULL,
            WarnBelow DECIMAL(18,4) NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ANL_Metric','U') IS NULL
          CREATE TABLE dbo.Hrm_ANL_Metric (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ANL_Metric PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            Category NVARCHAR(30) NOT NULL,
            Source NVARCHAR(30) NOT NULL,
            Unit NVARCHAR(20) NOT NULL,
            Direction NVARCHAR(20) NOT NULL,
            Formula NVARCHAR(200) NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_ANL_Metric_IsActive DEFAULT(1));",
        @"IF OBJECT_ID(N'dbo.Hrm_ANL_Snapshot','U') IS NULL
          CREATE TABLE dbo.Hrm_ANL_Snapshot (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ANL_Snapshot PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Period NVARCHAR(7) NOT NULL,
            SnapshotDate NVARCHAR(10) NOT NULL,
            Scope NVARCHAR(30) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            PreparedBy NVARCHAR(80) NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ANL_SnapshotValue','U') IS NULL
          CREATE TABLE dbo.Hrm_ANL_SnapshotValue (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ANL_SnapshotValue PRIMARY KEY,
            SnapshotId INT NOT NULL,
            MetricId INT NOT NULL,
            Value DECIMAL(18,4) NOT NULL,
            TargetValue DECIMAL(18,4) NOT NULL,
            [Percent] INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Trend NVARCHAR(20) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ANL_Target','U') IS NULL
          CREATE TABLE dbo.Hrm_ANL_Target (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ANL_Target PRIMARY KEY,
            MetricId INT NOT NULL,
            Period NVARCHAR(7) NOT NULL,
            TargetValue DECIMAL(18,4) NOT NULL,
            TolerancePercent INT NOT NULL,
            OwnerName NVARCHAR(80) NULL,
            Status NVARCHAR(20) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ANL_AlertRule','U') IS NULL
          CREATE TABLE dbo.Hrm_ANL_AlertRule (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ANL_AlertRule PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            MetricId INT NOT NULL,
            Operator NVARCHAR(20) NOT NULL,
            Threshold DECIMAL(18,4) NOT NULL,
            Threshold2 DECIMAL(18,4) NULL,
            Severity NVARCHAR(20) NOT NULL,
            Message NVARCHAR(200) NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_ANL_AlertRule_IsActive DEFAULT(1));",
        @"IF OBJECT_ID(N'dbo.Hrm_ANL_Alert','U') IS NULL
          CREATE TABLE dbo.Hrm_ANL_Alert (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ANL_Alert PRIMARY KEY,
            RuleId INT NULL,
            MetricId INT NOT NULL,
            Period NVARCHAR(7) NOT NULL,
            Value DECIMAL(18,4) NOT NULL,
            Threshold DECIMAL(18,4) NOT NULL,
            Severity NVARCHAR(20) NOT NULL,
            Message NVARCHAR(200) NOT NULL,
            DetectedDate NVARCHAR(10) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            OwnerName NVARCHAR(80) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ANL_Forecast','U') IS NULL
          CREATE TABLE dbo.Hrm_ANL_Forecast (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ANL_Forecast PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            UnitName NVARCHAR(100) NOT NULL,
            Period NVARCHAR(7) NOT NULL,
            Horizon NVARCHAR(20) NOT NULL,
            Scenario NVARCHAR(20) NOT NULL,
            CurrentHeadCount INT NOT NULL,
            ExpectedExits INT NOT NULL,
            ExpectedHires INT NOT NULL,
            Gap INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            OwnerName NVARCHAR(80) NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ANL_Insight','U') IS NULL
          CREATE TABLE dbo.Hrm_ANL_Insight (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ANL_Insight PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            Period NVARCHAR(7) NOT NULL,
            Category NVARCHAR(30) NOT NULL,
            Body NVARCHAR(400) NOT NULL,
            Action NVARCHAR(200) NULL,
            OwnerName NVARCHAR(80) NULL,
            Status NVARCHAR(20) NOT NULL);",
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrAnalyticsSchemaV1), Statements, ct);
    }
}
