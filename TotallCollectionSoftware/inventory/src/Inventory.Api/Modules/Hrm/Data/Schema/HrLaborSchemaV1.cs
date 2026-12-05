using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>ساخت ۱۰ جدول فاز ۸ (Hrm_IRC_*) در SQL Server — ایدمپوتنت.</summary>
public static class HrLaborSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_IRC_Case','U') IS NULL
          CREATE TABLE dbo.Hrm_IRC_Case (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_IRC_Case PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            PersonId INT NULL,
            Kind NVARCHAR(30) NOT NULL,
            Subject NVARCHAR(160) NOT NULL,
            OpenDate NVARCHAR(10) NOT NULL,
            CloseDate NVARCHAR(10) NULL,
            SlaDays INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Owner NVARCHAR(80) NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_IRC_CaseAction','U') IS NULL
          CREATE TABLE dbo.Hrm_IRC_CaseAction (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_IRC_CaseAction PRIMARY KEY,
            CaseId INT NOT NULL,
            Step INT NOT NULL,
            ActionDate NVARCHAR(10) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            Actor NVARCHAR(80) NULL,
            Summary NVARCHAR(300) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_IRC_Warning','U') IS NULL
          CREATE TABLE dbo.Hrm_IRC_Warning (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_IRC_Warning PRIMARY KEY,
            PersonId INT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            Kind NVARCHAR(20) NOT NULL,
            Title NVARCHAR(60) NOT NULL,
            Reason NVARCHAR(300) NULL,
            IssueDate NVARCHAR(10) NOT NULL,
            EffectiveMonths INT NOT NULL,
            Issuer NVARCHAR(80) NULL,
            Status NVARCHAR(20) NOT NULL,
            RelatedCaseId INT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_IRC_Violation','U') IS NULL
          CREATE TABLE dbo.Hrm_IRC_Violation (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_IRC_Violation PRIMARY KEY,
            PersonId INT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            Category NVARCHAR(30) NOT NULL,
            OccurredDate NVARCHAR(10) NOT NULL,
            Description NVARCHAR(300) NULL,
            Severity NVARCHAR(20) NOT NULL,
            Source NVARCHAR(30) NULL,
            Status NVARCHAR(20) NOT NULL,
            WarningId INT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_IRC_Committee','U') IS NULL
          CREATE TABLE dbo.Hrm_IRC_Committee (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_IRC_Committee PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            Members NVARCHAR(300) NULL,
            Chair NVARCHAR(80) NULL,
            EstablishedDate NVARCHAR(10) NOT NULL,
            Status NVARCHAR(20) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_IRC_Hearing','U') IS NULL
          CREATE TABLE dbo.Hrm_IRC_Hearing (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_IRC_Hearing PRIMARY KEY,
            CommitteeId INT NOT NULL,
            CaseId INT NULL,
            PersonId INT NOT NULL,
            HearingDate NVARCHAR(10) NOT NULL,
            StartTime NVARCHAR(5) NOT NULL,
            Room NVARCHAR(60) NULL,
            Status NVARCHAR(20) NOT NULL,
            Decision NVARCHAR(200) NULL,
            Minutes NVARCHAR(300) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_IRC_Decision','U') IS NULL
          CREATE TABLE dbo.Hrm_IRC_Decision (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_IRC_Decision PRIMARY KEY,
            CaseId INT NULL,
            HearingId INT NULL,
            PersonId INT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            Reason NVARCHAR(300) NULL,
            Amount DECIMAL(18,4) NOT NULL,
            EffectiveDate NVARCHAR(10) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            ApprovedBy NVARCHAR(80) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_IRC_Penalty','U') IS NULL
          CREATE TABLE dbo.Hrm_IRC_Penalty (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_IRC_Penalty PRIMARY KEY,
            DecisionId INT NULL,
            PersonId INT NOT NULL,
            Year SMALLINT NOT NULL,
            MonthNo TINYINT NOT NULL,
            Amount DECIMAL(18,4) NOT NULL,
            Kind NVARCHAR(20) NOT NULL,
            Reason NVARCHAR(200) NULL,
            Status NVARCHAR(20) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_IRC_Grievance','U') IS NULL
          CREATE TABLE dbo.Hrm_IRC_Grievance (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_IRC_Grievance PRIMARY KEY,
            PersonId INT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            Subject NVARCHAR(160) NOT NULL,
            SubmitDate NVARCHAR(10) NOT NULL,
            Confidentiality NVARCHAR(20) NOT NULL,
            Handler NVARCHAR(80) NULL,
            Status NVARCHAR(20) NOT NULL,
            ResponseDays INT NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_IRC_Termination','U') IS NULL
          CREATE TABLE dbo.Hrm_IRC_Termination (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_IRC_Termination PRIMARY KEY,
            PersonId INT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            RequestDate NVARCHAR(10) NOT NULL,
            EffectiveDate NVARCHAR(10) NOT NULL,
            NoticeDays INT NOT NULL,
            LastSalary DECIMAL(18,4) NOT NULL,
            SeverancePay DECIMAL(18,4) NOT NULL,
            LeavePay DECIMAL(18,4) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Reason NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_IRC_Clearance','U') IS NULL
          CREATE TABLE dbo.Hrm_IRC_Clearance (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_IRC_Clearance PRIMARY KEY,
            TerminationId INT NOT NULL,
            SortOrder INT NOT NULL,
            UnitName NVARCHAR(60) NOT NULL,
            CheckItem NVARCHAR(160) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            SignerName NVARCHAR(80) NULL,
            SignedDate NVARCHAR(10) NULL,
            DebtAmount DECIMAL(18,4) NOT NULL DEFAULT 0,
            Note NVARCHAR(200) NULL);",
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrLaborSchemaV1), Statements, ct);
    }
}
