using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>
/// ساخت ۱۰ جدول فاز ۲ (Hrm_EMP_*) در SQL Server — ایدمپوتنت.
/// در SQLite کاری نمی‌کند؛ EnsureCreated جدول‌ها را از مدل می‌سازد.
/// </summary>
public static class HrPersonnelSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_EMP_Person','U') IS NULL
          CREATE TABLE dbo.Hrm_EMP_Person (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_EMP_Person PRIMARY KEY,
            PersonnelCode NVARCHAR(20) NOT NULL,
            FirstName NVARCHAR(60) NOT NULL,
            LastName NVARCHAR(60) NOT NULL,
            FatherName NVARCHAR(60) NULL,
            NationalId NVARCHAR(10) NOT NULL,
            BirthCertNo NVARCHAR(20) NULL,
            BirthDate NVARCHAR(10) NULL,
            BirthPlace NVARCHAR(60) NULL,
            Gender TINYINT NOT NULL,
            MaritalStatus TINYINT NOT NULL,
            MilitaryStatus NVARCHAR(30) NULL,
            EducationLevel NVARCHAR(40) NULL,
            Email NVARCHAR(120) NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_EMP_Person_IsActive DEFAULT(0),
            CreatedAt DATETIME2 NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_EMP_Employment','U') IS NULL
          CREATE TABLE dbo.Hrm_EMP_Employment (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_EMP_Employment PRIMARY KEY,
            PersonId INT NOT NULL,
            CompanyId INT NOT NULL,
            BranchId INT NULL,
            OrgUnitId INT NULL,
            PositionId INT NULL,
            GradeId INT NULL,
            EmploymentType NVARCHAR(30) NULL,
            ContractType NVARCHAR(30) NULL,
            HireDate NVARCHAR(10) NULL,
            ProbationEnd NVARCHAR(10) NULL,
            EndDate NVARCHAR(10) NULL,
            DirectManagerId INT NULL,
            WorkLocation NVARCHAR(60) NULL,
            ShiftType NVARCHAR(40) NULL,
            Status NVARCHAR(20) NOT NULL,
            BaseSalary DECIMAL(18,4) NULL,
            TenureMonths INT NULL,
            CONSTRAINT FK_Hrm_EMP_Employment_PersonId FOREIGN KEY (PersonId) REFERENCES dbo.Hrm_EMP_Person(Id),
            CONSTRAINT FK_Hrm_EMP_Employment_DirectManagerId FOREIGN KEY (DirectManagerId) REFERENCES dbo.Hrm_EMP_Person(Id));",
        @"IF OBJECT_ID(N'dbo.Hrm_EMP_Contact','U') IS NULL
          CREATE TABLE dbo.Hrm_EMP_Contact (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_EMP_Contact PRIMARY KEY,
            PersonId INT NOT NULL,
            Mobile NVARCHAR(20) NULL,
            Phone NVARCHAR(20) NULL,
            Email NVARCHAR(120) NULL,
            Address NVARCHAR(MAX) NULL,
            PostalCode NVARCHAR(12) NULL,
            City NVARCHAR(60) NULL,
            EmergencyName NVARCHAR(80) NULL,
            EmergencyPhone NVARCHAR(20) NULL,
            EmergencyRelation NVARCHAR(40) NULL,
            CONSTRAINT FK_Hrm_EMP_Contact_PersonId FOREIGN KEY (PersonId) REFERENCES dbo.Hrm_EMP_Person(Id));",
        @"IF OBJECT_ID(N'dbo.Hrm_EMP_Education','U') IS NULL
          CREATE TABLE dbo.Hrm_EMP_Education (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_EMP_Education PRIMARY KEY,
            PersonId INT NOT NULL,
            DegreeLevel NVARCHAR(40) NOT NULL,
            Field NVARCHAR(120) NOT NULL,
            Institution NVARCHAR(160) NULL,
            StartYear INT NULL,
            EndYear INT NULL,
            Gpa DECIMAL(12,2) NULL,
            IsMain BIT NOT NULL CONSTRAINT DF_Hrm_EMP_Education_IsMain DEFAULT(0),
            CertificateNo NVARCHAR(40) NULL,
            CONSTRAINT FK_Hrm_EMP_Education_PersonId FOREIGN KEY (PersonId) REFERENCES dbo.Hrm_EMP_Person(Id));",
        @"IF OBJECT_ID(N'dbo.Hrm_EMP_Experience','U') IS NULL
          CREATE TABLE dbo.Hrm_EMP_Experience (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_EMP_Experience PRIMARY KEY,
            PersonId INT NOT NULL,
            CompanyName NVARCHAR(160) NOT NULL,
            JobTitle NVARCHAR(120) NOT NULL,
            FromDate NVARCHAR(10) NULL,
            ToDate NVARCHAR(10) NULL,
            Months INT NULL,
            LeaveReason NVARCHAR(120) NULL,
            LastSalary DECIMAL(18,4) NULL,
            IsVerified BIT NOT NULL CONSTRAINT DF_Hrm_EMP_Experience_IsVerified DEFAULT(0),
            CONSTRAINT FK_Hrm_EMP_Experience_PersonId FOREIGN KEY (PersonId) REFERENCES dbo.Hrm_EMP_Person(Id));",
        @"IF OBJECT_ID(N'dbo.Hrm_EMP_Bank','U') IS NULL
          CREATE TABLE dbo.Hrm_EMP_Bank (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_EMP_Bank PRIMARY KEY,
            PersonId INT NOT NULL,
            BankName NVARCHAR(80) NOT NULL,
            AccountNo NVARCHAR(30) NULL,
            Sheba NVARCHAR(26) NULL,
            BranchName NVARCHAR(80) NULL,
            AccountType NVARCHAR(30) NULL,
            IsPrimary BIT NOT NULL CONSTRAINT DF_Hrm_EMP_Bank_IsPrimary DEFAULT(0),
            CONSTRAINT FK_Hrm_EMP_Bank_PersonId FOREIGN KEY (PersonId) REFERENCES dbo.Hrm_EMP_Person(Id));",
        @"IF OBJECT_ID(N'dbo.Hrm_EMP_Insurance','U') IS NULL
          CREATE TABLE dbo.Hrm_EMP_Insurance (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_EMP_Insurance PRIMARY KEY,
            PersonId INT NOT NULL,
            InsuranceType NVARCHAR(40) NULL,
            InsuranceNo NVARCHAR(25) NULL,
            StartDate NVARCHAR(10) NULL,
            RecordMonths INT NULL,
            IsExempt BIT NOT NULL CONSTRAINT DF_Hrm_EMP_Insurance_IsExempt DEFAULT(0),
            ExemptReason NVARCHAR(120) NULL,
            CoverageRate DECIMAL(12,2) NULL,
            CONSTRAINT FK_Hrm_EMP_Insurance_PersonId FOREIGN KEY (PersonId) REFERENCES dbo.Hrm_EMP_Person(Id));",
        @"IF OBJECT_ID(N'dbo.Hrm_EMP_Document','U') IS NULL
          CREATE TABLE dbo.Hrm_EMP_Document (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_EMP_Document PRIMARY KEY,
            PersonId INT NOT NULL,
            DocType NVARCHAR(60) NOT NULL,
            Title NVARCHAR(160) NOT NULL,
            DocNo NVARCHAR(40) NULL,
            IssueDate NVARCHAR(10) NULL,
            ExpireDate NVARCHAR(10) NULL,
            FilePath NVARCHAR(300) NULL,
            IsVerified BIT NOT NULL CONSTRAINT DF_Hrm_EMP_Document_IsVerified DEFAULT(0),
            VerifiedBy NVARCHAR(80) NULL,
            CONSTRAINT FK_Hrm_EMP_Document_PersonId FOREIGN KEY (PersonId) REFERENCES dbo.Hrm_EMP_Person(Id));",
        @"IF OBJECT_ID(N'dbo.Hrm_EMP_Family','U') IS NULL
          CREATE TABLE dbo.Hrm_EMP_Family (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_EMP_Family PRIMARY KEY,
            PersonId INT NOT NULL,
            FullName NVARCHAR(120) NOT NULL,
            Relation NVARCHAR(40) NOT NULL,
            BirthDate NVARCHAR(10) NULL,
            NationalId NVARCHAR(10) NULL,
            IsDependent BIT NOT NULL CONSTRAINT DF_Hrm_EMP_Family_IsDependent DEFAULT(0),
            IsInsuranceCovered BIT NOT NULL CONSTRAINT DF_Hrm_EMP_Family_IsInsuranceCovered DEFAULT(0),
            Note NVARCHAR(200) NULL,
            CONSTRAINT FK_Hrm_EMP_Family_PersonId FOREIGN KEY (PersonId) REFERENCES dbo.Hrm_EMP_Person(Id));",
        @"IF OBJECT_ID(N'dbo.Hrm_EMP_StatusLog','U') IS NULL
          CREATE TABLE dbo.Hrm_EMP_StatusLog (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_EMP_StatusLog PRIMARY KEY,
            PersonId INT NOT NULL,
            ActionDate NVARCHAR(10) NOT NULL,
            ActionKind NVARCHAR(40) NOT NULL,
            FromStatus NVARCHAR(20) NULL,
            ToStatus NVARCHAR(20) NULL,
            FromUnitId INT NULL,
            ToUnitId INT NULL,
            FromPositionId INT NULL,
            ToPositionId INT NULL,
            Note NVARCHAR(300) NULL,
            ActorName NVARCHAR(80) NULL,
            CONSTRAINT FK_Hrm_EMP_StatusLog_PersonId FOREIGN KEY (PersonId) REFERENCES dbo.Hrm_EMP_Person(Id));",
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrPersonnelSchemaV1), Statements, ct);
    }
}
