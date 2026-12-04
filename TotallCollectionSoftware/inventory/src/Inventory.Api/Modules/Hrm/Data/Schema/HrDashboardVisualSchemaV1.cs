using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>ساخت ۱۰ جدول فاز ۱۶ (Hrm_DBV_*) در SQL Server — ایدمپوتنت.</summary>
public static class HrDashboardVisualSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_DBV_Theme','U') IS NULL
          CREATE TABLE dbo.Hrm_DBV_Theme (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_DBV_Theme PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Mode NVARCHAR(20) NOT NULL,
            PrimaryColor NVARCHAR(9) NOT NULL,
            AccentColor NVARCHAR(9) NOT NULL,
            FontFamily NVARCHAR(40) NULL,
            IsDefault BIT NOT NULL CONSTRAINT DF_Hrm_DBV_Theme_IsDefault DEFAULT(0),
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_DBV_Board','U') IS NULL
          CREATE TABLE dbo.Hrm_DBV_Board (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_DBV_Board PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            Audience NVARCHAR(30) NOT NULL,
            ThemeId INT NULL,
            Period NVARCHAR(7) NOT NULL,
            Columns INT NOT NULL CONSTRAINT DF_Hrm_DBV_Board_Columns DEFAULT(12),
            Status NVARCHAR(20) NOT NULL,
            OwnerName NVARCHAR(80) NULL,
            Note NVARCHAR(200) NULL,
            CreatedAt DATETIME2 NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_DBV_Card','U') IS NULL
          CREATE TABLE dbo.Hrm_DBV_Card (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_DBV_Card PRIMARY KEY,
            BoardId INT NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            X INT NOT NULL,
            Y INT NOT NULL,
            W INT NOT NULL,
            H INT NOT NULL,
            OrderNo INT NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_DBV_Chart','U') IS NULL
          CREATE TABLE dbo.Hrm_DBV_Chart (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_DBV_Chart PRIMARY KEY,
            CardId INT NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            ShowLegend BIT NOT NULL CONSTRAINT DF_Hrm_DBV_Chart_ShowLegend DEFAULT(1),
            ShowValues BIT NOT NULL CONSTRAINT DF_Hrm_DBV_Chart_ShowValues DEFAULT(0),
            MaxPoints INT NOT NULL CONSTRAINT DF_Hrm_DBV_Chart_MaxPoints DEFAULT(12),
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_DBV_Series','U') IS NULL
          CREATE TABLE dbo.Hrm_DBV_Series (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_DBV_Series PRIMARY KEY,
            ChartId INT NOT NULL,
            Label NVARCHAR(60) NOT NULL,
            SourceKind NVARCHAR(20) NOT NULL,
            MetricId INT NULL,
            Color NVARCHAR(9) NOT NULL,
            LineWidth INT NOT NULL CONSTRAINT DF_Hrm_DBV_Series_LineWidth DEFAULT(2),
            Aggregate NVARCHAR(20) NOT NULL,
            OrderNo INT NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_DBV_Point','U') IS NULL
          CREATE TABLE dbo.Hrm_DBV_Point (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_DBV_Point PRIMARY KEY,
            SeriesId INT NOT NULL,
            Period NVARCHAR(7) NOT NULL,
            Value DECIMAL(18,4) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_DBV_Filter','U') IS NULL
          CREATE TABLE dbo.Hrm_DBV_Filter (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_DBV_Filter PRIMARY KEY,
            BoardId INT NOT NULL,
            Field NVARCHAR(20) NOT NULL,
            Operator NVARCHAR(20) NOT NULL,
            Value NVARCHAR(60) NOT NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_DBV_Filter_IsActive DEFAULT(1),
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_DBV_Annotation','U') IS NULL
          CREATE TABLE dbo.Hrm_DBV_Annotation (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_DBV_Annotation PRIMARY KEY,
            CardId INT NOT NULL,
            Body NVARCHAR(300) NOT NULL,
            AuthorName NVARCHAR(80) NULL,
            Severity NVARCHAR(20) NOT NULL,
            CreatedAt DATETIME2 NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_DBV_Publish','U') IS NULL
          CREATE TABLE dbo.Hrm_DBV_Publish (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_DBV_Publish PRIMARY KEY,
            BoardId INT NOT NULL,
            Version INT NOT NULL,
            Audience NVARCHAR(30) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            PublishedDate NVARCHAR(10) NULL,
            PublishedBy NVARCHAR(80) NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_DBV_RenderLog','U') IS NULL
          CREATE TABLE dbo.Hrm_DBV_RenderLog (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_DBV_RenderLog PRIMARY KEY,
            BoardId INT NOT NULL,
            RenderedAt NVARCHAR(20) NOT NULL,
            Cards INT NOT NULL,
            Series INT NOT NULL,
            Points INT NOT NULL,
            DurationMs INT NOT NULL,
            RenderedBy NVARCHAR(80) NULL,
            Note NVARCHAR(200) NULL);",
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrDashboardVisualSchemaV1), Statements, ct);
    }
}
