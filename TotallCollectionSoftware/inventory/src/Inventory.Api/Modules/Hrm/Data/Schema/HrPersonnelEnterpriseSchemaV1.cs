using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>
/// اسکیمای ایدمپوتنت کارگزینی سازمانی (احکام، قراردادها، تضامین/سفته، طب کار، گواهی‌های رسمی + ستون‌های تکمیلی پرونده)
/// </summary>
public static class HrPersonnelEnterpriseSchemaV1
{
    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;

        const string sql = @"
-- ارتقای ایدمپوتنت ستون‌های تکمیلی روی Hrm_EMP_Person
IF COL_LENGTH('dbo.Hrm_EMP_Person', 'PhotoDataUrl') IS NULL
    ALTER TABLE dbo.Hrm_EMP_Person ADD PhotoDataUrl NVARCHAR(MAX) NULL;
IF COL_LENGTH('dbo.Hrm_EMP_Person', 'InsuranceJobCode') IS NULL
    ALTER TABLE dbo.Hrm_EMP_Person ADD InsuranceJobCode NVARCHAR(12) NULL;
IF COL_LENGTH('dbo.Hrm_EMP_Person', 'InsuranceJobTitle') IS NULL
    ALTER TABLE dbo.Hrm_EMP_Person ADD InsuranceJobTitle NVARCHAR(100) NULL;
IF COL_LENGTH('dbo.Hrm_EMP_Person', 'WorkshopCode') IS NULL
    ALTER TABLE dbo.Hrm_EMP_Person ADD WorkshopCode NVARCHAR(20) NULL;
IF COL_LENGTH('dbo.Hrm_EMP_Person', 'TaxExemptionType') IS NULL
    ALTER TABLE dbo.Hrm_EMP_Person ADD TaxExemptionType NVARCHAR(60) NULL;
IF COL_LENGTH('dbo.Hrm_EMP_Person', 'BloodGroup') IS NULL
    ALTER TABLE dbo.Hrm_EMP_Person ADD BloodGroup NVARCHAR(10) NULL;
IF COL_LENGTH('dbo.Hrm_EMP_Person', 'UniformSize') IS NULL
    ALTER TABLE dbo.Hrm_EMP_Person ADD UniformSize NVARCHAR(20) NULL;
IF COL_LENGTH('dbo.Hrm_EMP_Person', 'DrivingLicenseNo') IS NULL
    ALTER TABLE dbo.Hrm_EMP_Person ADD DrivingLicenseNo NVARCHAR(30) NULL;
IF COL_LENGTH('dbo.Hrm_EMP_Person', 'PassportNo') IS NULL
    ALTER TABLE dbo.Hrm_EMP_Person ADD PassportNo NVARCHAR(30) NULL;

-- ارتقای ایدمپوتنت: تضمین قراردادی و طب کار مستقل روی Hrm_EMP_Contract
IF COL_LENGTH('dbo.Hrm_EMP_Contract', 'GuaranteeTerms') IS NULL
    ALTER TABLE dbo.Hrm_EMP_Contract ADD GuaranteeTerms NVARCHAR(600) NULL;
IF COL_LENGTH('dbo.Hrm_EMP_Contract', 'OccupationalHealthTerms') IS NULL
    ALTER TABLE dbo.Hrm_EMP_Contract ADD OccupationalHealthTerms NVARCHAR(600) NULL;

-- ارتقای ایدمپوتنت: آزمایش‌ها و ارجاع طب کار روی Hrm_EMP_MedicalExam
IF COL_LENGTH('dbo.Hrm_EMP_MedicalExam', 'TestsPerformed') IS NULL
    ALTER TABLE dbo.Hrm_EMP_MedicalExam ADD TestsPerformed NVARCHAR(400) NULL;
IF COL_LENGTH('dbo.Hrm_EMP_MedicalExam', 'ReferralTo') IS NULL
    ALTER TABLE dbo.Hrm_EMP_MedicalExam ADD ReferralTo NVARCHAR(250) NULL;

-- ارتقای ایدمپوتنت ستون‌های آپلود اسکن روی Hrm_EMP_Document
IF COL_LENGTH('dbo.Hrm_EMP_Document', 'FileDataUrl') IS NULL
    ALTER TABLE dbo.Hrm_EMP_Document ADD FileDataUrl NVARCHAR(MAX) NULL;
IF COL_LENGTH('dbo.Hrm_EMP_Document', 'MimeType') IS NULL
    ALTER TABLE dbo.Hrm_EMP_Document ADD MimeType NVARCHAR(60) NULL;
IF COL_LENGTH('dbo.Hrm_EMP_Document', 'FileSizeKb') IS NULL
    ALTER TABLE dbo.Hrm_EMP_Document ADD FileSizeKb INT NULL;

IF OBJECT_ID('dbo.Hrm_EMP_Decree', 'U') IS NULL
CREATE TABLE dbo.Hrm_EMP_Decree (
    Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
    PersonId INT NOT NULL,
    DecreeNo NVARCHAR(40) NOT NULL,
    DecreeType NVARCHAR(40) NOT NULL DEFAULT N'افزایش سالانه',
    IssueDate NVARCHAR(10) NOT NULL,
    EffectiveDate NVARCHAR(10) NOT NULL,
    OrgUnitId INT NULL,
    PositionId INT NULL,
    GradeId INT NULL,
    Status NVARCHAR(30) NOT NULL DEFAULT N'اجرایی',
    BaseSalary DECIMAL(18,0) NOT NULL DEFAULT 0,
    HousingAllowance DECIMAL(18,0) NOT NULL DEFAULT 0,
    FoodAllowance DECIMAL(18,0) NOT NULL DEFAULT 0,
    ChildAllowance DECIMAL(18,0) NOT NULL DEFAULT 0,
    MaritalAllowance DECIMAL(18,0) NOT NULL DEFAULT 0,
    SeniorityPay DECIMAL(18,0) NOT NULL DEFAULT 0,
    JobAllowance DECIMAL(18,0) NOT NULL DEFAULT 0,
    ManagementAllowance DECIMAL(18,0) NOT NULL DEFAULT 0,
    OtherAllowance DECIMAL(18,0) NOT NULL DEFAULT 0,
    TotalGross DECIMAL(18,0) NOT NULL DEFAULT 0,
    Description NVARCHAR(500) NULL,
    IssuedBy NVARCHAR(80) NULL,
    ApprovedBy NVARCHAR(80) NULL,
    ApprovedDate NVARCHAR(10) NULL,
    BatchCode NVARCHAR(40) NULL,
    CreatedAt DATETIME2 NOT NULL DEFAULT GETUTCDATE()
);

IF OBJECT_ID('dbo.Hrm_EMP_Contract', 'U') IS NULL
CREATE TABLE dbo.Hrm_EMP_Contract (
    Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
    PersonId INT NOT NULL,
    ContractNo NVARCHAR(40) NOT NULL,
    ContractType NVARCHAR(40) NOT NULL DEFAULT N'موقت',
    StartDate NVARCHAR(10) NOT NULL,
    EndDate NVARCHAR(10) NULL,
    ProbationEndDate NVARCHAR(10) NULL,
    MonthlyGross DECIMAL(18,0) NOT NULL DEFAULT 0,
    WorkHoursPerWeek INT NOT NULL DEFAULT 44,
    WorkLocation NVARCHAR(120) NULL,
    Status NVARCHAR(30) NOT NULL DEFAULT N'فعال',
    ParentContractId INT NULL,
    TermsNote NVARCHAR(600) NULL,
    SignedByEmployee BIT NOT NULL DEFAULT 0,
    SignedDate NVARCHAR(10) NULL,
    CreatedBy NVARCHAR(80) NULL,
    CreatedAt DATETIME2 NOT NULL DEFAULT GETUTCDATE()
);

IF OBJECT_ID('dbo.Hrm_EMP_Guarantee', 'U') IS NULL
CREATE TABLE dbo.Hrm_EMP_Guarantee (
    Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
    PersonId INT NOT NULL,
    Kind NVARCHAR(40) NOT NULL DEFAULT N'سفته',
    SerialNo NVARCHAR(60) NOT NULL,
    AmountRial DECIMAL(18,0) NOT NULL DEFAULT 0,
    ReceiveDate NVARCHAR(10) NOT NULL,
    DueDate NVARCHAR(10) NULL,
    GuarantorName NVARCHAR(100) NULL,
    GuarantorPhone NVARCHAR(25) NULL,
    VaultLocation NVARCHAR(80) NULL,
    Status NVARCHAR(30) NOT NULL DEFAULT N'در خزانه',
    ReturnDate NVARCHAR(10) NULL,
    Note NVARCHAR(300) NULL,
    CreatedAt DATETIME2 NOT NULL DEFAULT GETUTCDATE()
);

IF OBJECT_ID('dbo.Hrm_EMP_MedicalExam', 'U') IS NULL
CREATE TABLE dbo.Hrm_EMP_MedicalExam (
    Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
    PersonId INT NOT NULL,
    ExamType NVARCHAR(40) NOT NULL DEFAULT N'ادواری سالانه',
    ExamDate NVARCHAR(10) NOT NULL,
    NextDueDate NVARCHAR(10) NULL,
    CenterName NVARCHAR(140) NULL,
    DoctorName NVARCHAR(100) NULL,
    Result NVARCHAR(30) NOT NULL DEFAULT N'بلامانع',
    Restrictions NVARCHAR(250) NULL,
    HealthCardNo NVARCHAR(50) NULL,
    Note NVARCHAR(300) NULL,
    CreatedAt DATETIME2 NOT NULL DEFAULT GETUTCDATE()
);

IF OBJECT_ID('dbo.Hrm_EMP_Certificate', 'U') IS NULL
CREATE TABLE dbo.Hrm_EMP_Certificate (
    Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
    PersonId INT NOT NULL,
    LetterNo NVARCHAR(40) NOT NULL,
    CertType NVARCHAR(50) NOT NULL DEFAULT N'گواهی اشتغال به کار',
    RecipientName NVARCHAR(180) NOT NULL,
    IssueDate NVARCHAR(10) NOT NULL,
    ValidUntil NVARCHAR(10) NULL,
    IncludeSalary BIT NOT NULL DEFAULT 0,
    LoanAmountRial DECIMAL(18,0) NULL,
    InstallmentsCount INT NULL,
    MonthlyDeductionRial DECIMAL(18,0) NULL,
    MonthlyGrossSnapshot DECIMAL(18,0) NOT NULL DEFAULT 0,
    BodyNote NVARCHAR(500) NULL,
    IssuedBy NVARCHAR(80) NULL,
    Status NVARCHAR(25) NOT NULL DEFAULT N'صادرشده',
    CreatedAt DATETIME2 NOT NULL DEFAULT GETUTCDATE()
);
";
        await db.Database.ExecuteSqlRawAsync(sql, ct);
    }
}
