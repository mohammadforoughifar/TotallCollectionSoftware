using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>ساخت ۱۰ جدول فاز ۱۰ (Hrm_SSP_*) در SQL Server — ایدمپوتنت.</summary>
public static class HrSelfServiceSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_SSP_Account','U') IS NULL
          CREATE TABLE dbo.Hrm_SSP_Account (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SSP_Account PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            PersonId INT NOT NULL,
            PersonnelCode NVARCHAR(20) NOT NULL,
            LoginName NVARCHAR(60) NOT NULL,
            AuthMethod NVARCHAR(20) NOT NULL,
            MobileMasked NVARCHAR(20) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            FailedCount INT NOT NULL,
            LastLoginAt NVARCHAR(19) NULL,
            CreatedAt NVARCHAR(19) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SSP_Session','U') IS NULL
          CREATE TABLE dbo.Hrm_SSP_Session (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SSP_Session PRIMARY KEY,
            AccountId INT NOT NULL,
            Token NVARCHAR(20) NOT NULL,
            StartedAt NVARCHAR(19) NOT NULL,
            EndedAt NVARCHAR(19) NULL,
            Minutes INT NOT NULL,
            Device NVARCHAR(30) NOT NULL,
            Ip NVARCHAR(45) NOT NULL,
            Result NVARCHAR(20) NOT NULL,
            Reason NVARCHAR(120) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SSP_RequestType','U') IS NULL
          CREATE TABLE dbo.Hrm_SSP_RequestType (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SSP_RequestType PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Category NVARCHAR(30) NOT NULL,
            SlaDays INT NOT NULL,
            NeedsAttachment BIT NOT NULL,
            ApprovalChain NVARCHAR(60) NOT NULL,
            IsActive BIT NOT NULL,
            Description NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SSP_Request','U') IS NULL
          CREATE TABLE dbo.Hrm_SSP_Request (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SSP_Request PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            PersonId INT NOT NULL,
            TypeCode NVARCHAR(20) NOT NULL,
            Subject NVARCHAR(160) NOT NULL,
            Detail NVARCHAR(400) NULL,
            SubmitDate NVARCHAR(10) NOT NULL,
            DueDate NVARCHAR(10) NULL,
            CloseDate NVARCHAR(10) NULL,
            Status NVARCHAR(20) NOT NULL,
            CurrentStep INT NOT NULL,
            TotalSteps INT NOT NULL,
            DecidedBy NVARCHAR(80) NULL,
            DecisionNote NVARCHAR(200) NULL,
            Amount DECIMAL(18,2) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SSP_RequestStep','U') IS NULL
          CREATE TABLE dbo.Hrm_SSP_RequestStep (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SSP_RequestStep PRIMARY KEY,
            RequestId INT NOT NULL,
            StepNo INT NOT NULL,
            Role NVARCHAR(60) NOT NULL,
            Approver NVARCHAR(80) NULL,
            Status NVARCHAR(20) NOT NULL,
            ActedAt NVARCHAR(19) NULL,
            Comment NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SSP_Notification','U') IS NULL
          CREATE TABLE dbo.Hrm_SSP_Notification (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SSP_Notification PRIMARY KEY,
            PersonId INT NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            Title NVARCHAR(120) NOT NULL,
            Body NVARCHAR(300) NULL,
            IsRead BIT NOT NULL,
            CreatedAt NVARCHAR(19) NOT NULL,
            Link NVARCHAR(120) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SSP_Document','U') IS NULL
          CREATE TABLE dbo.Hrm_SSP_Document (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SSP_Document PRIMARY KEY,
            PersonId INT NOT NULL,
            RequestId INT NULL,
            Kind NVARCHAR(20) NOT NULL,
            FileName NVARCHAR(120) NOT NULL,
            Extension NVARCHAR(10) NOT NULL,
            SizeKb INT NOT NULL,
            UploadedAt NVARCHAR(19) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SSP_PayslipView','U') IS NULL
          CREATE TABLE dbo.Hrm_SSP_PayslipView (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SSP_PayslipView PRIMARY KEY,
            PersonId INT NOT NULL,
            PayslipId INT NOT NULL,
            Year SMALLINT NOT NULL,
            MonthNo TINYINT NOT NULL,
            ViewedAt NVARCHAR(19) NOT NULL,
            Downloaded BIT NOT NULL,
            Ip NVARCHAR(45) NOT NULL,
            Device NVARCHAR(30) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SSP_ProfileChange','U') IS NULL
          CREATE TABLE dbo.Hrm_SSP_ProfileChange (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SSP_ProfileChange PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            PersonId INT NOT NULL,
            Field NVARCHAR(30) NOT NULL,
            FieldTitle NVARCHAR(20) NOT NULL,
            OldValue NVARCHAR(120) NOT NULL,
            NewValue NVARCHAR(120) NOT NULL,
            SubmitDate NVARCHAR(10) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Reviewer NVARCHAR(80) NULL,
            Note NVARCHAR(200) NULL,
            AppliedAt NVARCHAR(19) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_SSP_HelpTopic','U') IS NULL
          CREATE TABLE dbo.Hrm_SSP_HelpTopic (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_SSP_HelpTopic PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Category NVARCHAR(30) NOT NULL,
            Title NVARCHAR(120) NOT NULL,
            Body NVARCHAR(600) NOT NULL,
            Views INT NOT NULL,
            Helpful INT NOT NULL,
            NotHelpful INT NOT NULL,
            SortOrder INT NOT NULL);"
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        // دستورهای DDL زیر مخصوص SQL Server هستند؛ روی SQLite ساخت جدول‌ها از مدل (EnsureCreated) انجام می‌شود.
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrSelfServiceSchemaV1), Statements, ct);
    }
}
