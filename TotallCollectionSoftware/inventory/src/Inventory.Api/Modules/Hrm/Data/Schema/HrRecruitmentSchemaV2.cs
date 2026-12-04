using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>ساخت ۱۰ جدول فاز ۱۳ (Hrm_REC_*) در SQL Server — ایدمپوتنت.
/// نسخهٔ ۲ نام‌گذاری شده تا با اسکیمای قدیمی ماژول جذب فروغ آریا (HrRecruitmentSchemaV1) اشتباه نشود.</summary>
public static class HrRecruitmentSchemaV2
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_REC_Requisition','U') IS NULL
          CREATE TABLE dbo.Hrm_REC_Requisition (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_REC_Requisition PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(120) NOT NULL,
            OrgUnitId INT NULL,
            PositionTitle NVARCHAR(80) NULL,
            HeadCount INT NOT NULL,
            EmploymentType NVARCHAR(30) NOT NULL,
            Priority NVARCHAR(20) NOT NULL,
            RequestDate NVARCHAR(10) NOT NULL,
            NeededBy NVARCHAR(10) NOT NULL,
            MonthlyBudget DECIMAL(18,4) NOT NULL,
            RequesterName NVARCHAR(80) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            ApprovedBy NVARCHAR(80) NULL,
            ApprovedAt DATETIME2 NULL,
            Reason NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_REC_Approval','U') IS NULL
          CREATE TABLE dbo.Hrm_REC_Approval (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_REC_Approval PRIMARY KEY,
            RequisitionId INT NOT NULL,
            Step INT NOT NULL,
            RoleName NVARCHAR(60) NOT NULL,
            ApproverName NVARCHAR(80) NULL,
            Action NVARCHAR(20) NOT NULL,
            ActionDate NVARCHAR(10) NULL,
            Comment NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_REC_Channel','U') IS NULL
          CREATE TABLE dbo.Hrm_REC_Channel (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_REC_Channel PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(60) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            Cost DECIMAL(18,4) NOT NULL,
            Note NVARCHAR(200) NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_REC_Channel_IsActive DEFAULT(1));",
        @"IF OBJECT_ID(N'dbo.Hrm_REC_Vacancy','U') IS NULL
          CREATE TABLE dbo.Hrm_REC_Vacancy (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_REC_Vacancy PRIMARY KEY,
            RequisitionId INT NOT NULL,
            ChannelId INT NULL,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(120) NOT NULL,
            PublishDate NVARCHAR(10) NOT NULL,
            CloseDate NVARCHAR(10) NOT NULL,
            HeadCount INT NOT NULL,
            MinEducation NVARCHAR(30) NOT NULL,
            MinExperienceYears INT NOT NULL,
            SalaryFrom DECIMAL(18,4) NOT NULL,
            SalaryTo DECIMAL(18,4) NOT NULL,
            HiringManager NVARCHAR(80) NULL,
            Status NVARCHAR(20) NOT NULL,
            Description NVARCHAR(300) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_REC_Candidate','U') IS NULL
          CREATE TABLE dbo.Hrm_REC_Candidate (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_REC_Candidate PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            FirstName NVARCHAR(60) NOT NULL,
            LastName NVARCHAR(60) NOT NULL,
            NationalCode NVARCHAR(10) NULL,
            Mobile NVARCHAR(20) NULL,
            Email NVARCHAR(120) NULL,
            Education NVARCHAR(30) NOT NULL,
            University NVARCHAR(80) NULL,
            Major NVARCHAR(80) NULL,
            YearsExperience INT NOT NULL,
            CurrentEmployer NVARCHAR(80) NULL,
            ExpectedSalary DECIMAL(18,4) NOT NULL,
            ChannelId INT NULL,
            ResumePath NVARCHAR(200) NULL,
            Status NVARCHAR(20) NOT NULL,
            CreatedAt DATETIME2 NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_REC_Application','U') IS NULL
          CREATE TABLE dbo.Hrm_REC_Application (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_REC_Application PRIMARY KEY,
            CandidateId INT NOT NULL,
            VacancyId INT NOT NULL,
            AppliedDate NVARCHAR(10) NOT NULL,
            Stage NVARCHAR(20) NOT NULL,
            Score INT NOT NULL,
            OwnerName NVARCHAR(80) NULL,
            RejectionReason NVARCHAR(200) NULL,
            Note NVARCHAR(200) NULL,
            UpdatedAt DATETIME2 NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_REC_Interview','U') IS NULL
          CREATE TABLE dbo.Hrm_REC_Interview (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_REC_Interview PRIMARY KEY,
            ApplicationId INT NOT NULL,
            Round INT NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            ScheduledDate NVARCHAR(10) NOT NULL,
            ScheduledTime NVARCHAR(5) NULL,
            InterviewerName NVARCHAR(80) NOT NULL,
            Mode NVARCHAR(20) NOT NULL,
            Score DECIMAL(18,4) NOT NULL,
            MaxScore DECIMAL(18,4) NOT NULL,
            Result NVARCHAR(20) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_REC_Assessment','U') IS NULL
          CREATE TABLE dbo.Hrm_REC_Assessment (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_REC_Assessment PRIMARY KEY,
            ApplicationId INT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            TestDate NVARCHAR(10) NOT NULL,
            Score DECIMAL(18,4) NOT NULL,
            MaxScore DECIMAL(18,4) NOT NULL,
            PassScore DECIMAL(18,4) NOT NULL,
            Result NVARCHAR(20) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_REC_Offer','U') IS NULL
          CREATE TABLE dbo.Hrm_REC_Offer (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_REC_Offer PRIMARY KEY,
            ApplicationId INT NOT NULL,
            OfferNo NVARCHAR(20) NOT NULL,
            OfferDate NVARCHAR(10) NOT NULL,
            PositionTitle NVARCHAR(80) NOT NULL,
            GrossSalary DECIMAL(18,4) NOT NULL,
            Benefits DECIMAL(18,4) NOT NULL,
            StartDate NVARCHAR(10) NOT NULL,
            ExpiryDate NVARCHAR(10) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            DecidedDate NVARCHAR(10) NULL,
            RecruiterName NVARCHAR(80) NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_REC_Hire','U') IS NULL
          CREATE TABLE dbo.Hrm_REC_Hire (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_REC_Hire PRIMARY KEY,
            ApplicationId INT NOT NULL,
            OfferId INT NULL,
            PersonId INT NULL,
            HireDate NVARCHAR(10) NOT NULL,
            PersonnelCode NVARCHAR(20) NOT NULL,
            ContractType NVARCHAR(30) NOT NULL,
            OnboardingStatus NVARCHAR(20) NOT NULL,
            BuddyName NVARCHAR(80) NULL,
            Note NVARCHAR(200) NULL);",
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrRecruitmentSchemaV2), Statements, ct);
    }
}
