using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>ساخت ۱۰ جدول فاز ۹ (Hrm_RPT_*) در SQL Server — ایدمپوتنت.
/// نام کلاس از HrReportSchemaV1 به HrReportHubSchemaV1 تغییر کرد تا با اسکیمای قدیمی «گزارش‌ساز»
/// در همان فضای‌نام (Data/HrReportSchemaV1.cs) تعارض نداشته باشد.</summary>
public static class HrReportHubSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_RPT_Definition','U') IS NULL
          CREATE TABLE dbo.Hrm_RPT_Definition (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_RPT_Definition PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(120) NOT NULL,
            Category NVARCHAR(30) NOT NULL,
            Source NVARCHAR(60) NOT NULL,
            Columns NVARCHAR(300) NOT NULL,
            FilterText NVARCHAR(200) NULL,
            Format NVARCHAR(10) NOT NULL,
            Access NVARCHAR(40) NOT NULL,
            IsSystem BIT NOT NULL,
            Description NVARCHAR(300) NULL,
            LastRunAt NVARCHAR(19) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_RPT_Dashboard','U') IS NULL
          CREATE TABLE dbo.Hrm_RPT_Dashboard (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_RPT_Dashboard PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(120) NOT NULL,
            Audience NVARCHAR(60) NOT NULL,
            Layout NVARCHAR(20) NOT NULL,
            IsDefault BIT NOT NULL,
            Description NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_RPT_Widget','U') IS NULL
          CREATE TABLE dbo.Hrm_RPT_Widget (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_RPT_Widget PRIMARY KEY,
            DashboardId INT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Kind NVARCHAR(20) NOT NULL,
            KpiCode NVARCHAR(20) NULL,
            Position INT NOT NULL,
            Span INT NOT NULL,
            Note NVARCHAR(120) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_RPT_Kpi','U') IS NULL
          CREATE TABLE dbo.Hrm_RPT_Kpi (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_RPT_Kpi PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            Unit NVARCHAR(20) NOT NULL,
            Direction NVARCHAR(10) NOT NULL,
            Formula NVARCHAR(200) NOT NULL,
            Target DECIMAL(18,2) NOT NULL,
            Category NVARCHAR(30) NOT NULL,
            Decimals INT NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_RPT_Snapshot','U') IS NULL
          CREATE TABLE dbo.Hrm_RPT_Snapshot (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_RPT_Snapshot PRIMARY KEY,
            KpiCode NVARCHAR(20) NOT NULL,
            Period NVARCHAR(7) NOT NULL,
            Value DECIMAL(18,2) NOT NULL,
            TargetValue DECIMAL(18,2) NOT NULL,
            CapturedAt NVARCHAR(19) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_RPT_Schedule','U') IS NULL
          CREATE TABLE dbo.Hrm_RPT_Schedule (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_RPT_Schedule PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            ReportCode NVARCHAR(20) NOT NULL,
            Frequency NVARCHAR(20) NOT NULL,
            SendTime NVARCHAR(5) NOT NULL,
            Channel NVARCHAR(20) NOT NULL,
            Recipients NVARCHAR(300) NOT NULL,
            IsActive BIT NOT NULL,
            LastSentAt NVARCHAR(19) NULL);",
        // ROWCOUNT کلیدواژهٔ رزرو SQL Server است؛ نام ستون باید براکت‌گذاری شود ([RowCount]).
        @"IF OBJECT_ID(N'dbo.Hrm_RPT_Run','U') IS NULL
          CREATE TABLE dbo.Hrm_RPT_Run (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_RPT_Run PRIMARY KEY,
            ReportCode NVARCHAR(20) NOT NULL,
            RunAt NVARCHAR(19) NOT NULL,
            DurationMs INT NOT NULL,
            [RowCount] INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            RequestedBy NVARCHAR(80) NULL,
            ParamText NVARCHAR(120) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_RPT_Export','U') IS NULL
          CREATE TABLE dbo.Hrm_RPT_Export (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_RPT_Export PRIMARY KEY,
            ReportCode NVARCHAR(20) NOT NULL,
            Format NVARCHAR(10) NOT NULL,
            FileName NVARCHAR(120) NOT NULL,
            SizeKb INT NOT NULL,
            ExportedAt NVARCHAR(19) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            [By] NVARCHAR(80) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_RPT_Alert','U') IS NULL
          CREATE TABLE dbo.Hrm_RPT_Alert (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_RPT_Alert PRIMARY KEY,
            KpiCode NVARCHAR(20) NOT NULL,
            Operator NVARCHAR(4) NOT NULL,
            Threshold DECIMAL(18,2) NOT NULL,
            Severity NVARCHAR(20) NOT NULL,
            Message NVARCHAR(200) NOT NULL,
            IsActive BIT NOT NULL,
            CreatedAt NVARCHAR(19) NOT NULL,
            ResolvedAt NVARCHAR(19) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_RPT_Scorecard','U') IS NULL
          CREATE TABLE dbo.Hrm_RPT_Scorecard (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_RPT_Scorecard PRIMARY KEY,
            Period NVARCHAR(7) NOT NULL,
            UnitName NVARCHAR(80) NOT NULL,
            KpiCode NVARCHAR(20) NOT NULL,
            Score DECIMAL(18,2) NOT NULL,
            Weight DECIMAL(18,2) NOT NULL,
            Rank INT NOT NULL,
            Grade NVARCHAR(4) NOT NULL);"
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        // دستورهای DDL زیر مخصوص SQL Server هستند؛ روی SQLite ساخت جدول‌ها از مدل (EnsureCreated) انجام می‌شود.
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrReportHubSchemaV1), Statements, ct);
    }
}
