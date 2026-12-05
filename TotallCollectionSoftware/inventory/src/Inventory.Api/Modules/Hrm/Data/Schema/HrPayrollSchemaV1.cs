using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>ساخت ۱۰ جدول فاز ۴ (Hrm_PAY_*) در SQL Server — ایدمپوتنت.</summary>
public static class HrPayrollSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_PAY_Period','U') IS NULL
          CREATE TABLE dbo.Hrm_PAY_Period (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PAY_Period PRIMARY KEY,
            Year SMALLINT NOT NULL,
            MonthNo TINYINT NOT NULL,
            Title NVARCHAR(60) NOT NULL,
            StartDate NVARCHAR(10) NOT NULL,
            EndDate NVARCHAR(10) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            PersonCount INT NOT NULL,
            GrossTotal DECIMAL(18,4) NOT NULL,
            DeductionTotal DECIMAL(18,4) NOT NULL,
            NetTotal DECIMAL(18,4) NOT NULL,
            CalcAt DATETIME2 NULL,
            ApprovedBy NVARCHAR(80) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_PAY_Setting','U') IS NULL
          CREATE TABLE dbo.Hrm_PAY_Setting (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PAY_Setting PRIMARY KEY,
            Year SMALLINT NOT NULL,
            MinWage DECIMAL(18,4) NOT NULL,
            InsuranceEmployeeRate DECIMAL(12,6) NOT NULL,
            InsuranceEmployerRate DECIMAL(12,6) NOT NULL,
            InsuranceCeiling DECIMAL(18,4) NOT NULL,
            TaxExemption DECIMAL(18,4) NOT NULL,
            StandardHoursPerMonth INT NOT NULL,
            OvertimeFactor DECIMAL(12,6) NOT NULL,
            HousingAllowance DECIMAL(18,4) NOT NULL,
            FoodAllowance DECIMAL(18,4) NOT NULL,
            MarriageAllowance DECIMAL(18,4) NOT NULL,
            ChildAllowance DECIMAL(18,4) NOT NULL,
            SeniorityAnnualRate DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_PAY_Setting_Seniority DEFAULT(0),
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_PAY_Setting_IsActive DEFAULT(0));",
        // ارتقای ایدمپوتنت: نرخ سالانهٔ سنوات روی نصب‌های موجود (اجرای دوبارهٔ schema ستون را تکرار نمی‌کند)
        @"IF COL_LENGTH('dbo.Hrm_PAY_Setting', 'SeniorityAnnualRate') IS NULL
            ALTER TABLE dbo.Hrm_PAY_Setting
              ADD SeniorityAnnualRate DECIMAL(18,4) NOT NULL
                  CONSTRAINT DF_Hrm_PAY_Setting_Seniority DEFAULT(0);",
        @"IF OBJECT_ID(N'dbo.Hrm_PAY_TaxBracket','U') IS NULL
          CREATE TABLE dbo.Hrm_PAY_TaxBracket (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PAY_TaxBracket PRIMARY KEY,
            Year SMALLINT NOT NULL,
            OrderNo TINYINT NOT NULL,
            FromAmount DECIMAL(18,4) NOT NULL,
            ToAmount DECIMAL(18,4) NULL,
            Rate DECIMAL(12,6) NOT NULL);",
        // توجه: PERCENT کلیدواژهٔ رزرو SQL Server است؛ نام ستون Percent باید در DDL
        // داخل براکت بیاید ([Percent])، وگرنه خطای «Incorrect syntax near the keyword 'Percent'».
        @"IF OBJECT_ID(N'dbo.Hrm_PAY_Component','U') IS NULL
          CREATE TABLE dbo.Hrm_PAY_Component (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PAY_Component PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(60) NOT NULL,
            Kind NVARCHAR(10) NOT NULL,
            Nature NVARCHAR(20) NOT NULL,
            Basis NVARCHAR(30) NOT NULL,
            Amount DECIMAL(18,4) NULL,
            [Percent] DECIMAL(12,6) NULL,
            SortNo INT NOT NULL,
            IsInsurable BIT NOT NULL CONSTRAINT DF_Hrm_PAY_Component_IsInsurable DEFAULT(0),
            IsTaxable BIT NOT NULL CONSTRAINT DF_Hrm_PAY_Component_IsTaxable DEFAULT(0),
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_PAY_Component_IsActive DEFAULT(0));",
        @"IF OBJECT_ID(N'dbo.Hrm_PAY_EmployeeComponent','U') IS NULL
          CREATE TABLE dbo.Hrm_PAY_EmployeeComponent (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PAY_EmployeeComponent PRIMARY KEY,
            PersonId INT NOT NULL,
            ComponentCode NVARCHAR(20) NOT NULL,
            Amount DECIMAL(18,4) NULL,
            [Percent] DECIMAL(12,6) NULL,
            FromDate NVARCHAR(10) NOT NULL,
            ToDate NVARCHAR(10) NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_PAY_Payslip','U') IS NULL
          CREATE TABLE dbo.Hrm_PAY_Payslip (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PAY_Payslip PRIMARY KEY,
            PersonId INT NOT NULL,
            PeriodId INT NOT NULL,
            Year SMALLINT NOT NULL,
            MonthNo TINYINT NOT NULL,
            WorkDays INT NOT NULL,
            PresentDays INT NOT NULL,
            LeaveDays INT NOT NULL,
            AbsentDays INT NOT NULL,
            OvertimeHours DECIMAL(12,6) NOT NULL,
            BaseSalary DECIMAL(18,4) NOT NULL,
            GrossAmount DECIMAL(18,4) NOT NULL,
            InsuranceEmployee DECIMAL(18,4) NOT NULL,
            InsuranceEmployer DECIMAL(18,4) NOT NULL,
            TaxAmount DECIMAL(18,4) NOT NULL,
            OtherDeduction DECIMAL(18,4) NOT NULL,
            LoanDeduction DECIMAL(18,4) NOT NULL,
            NetAmount DECIMAL(18,4) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            CalcAt DATETIME2 NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_PAY_PayslipLine','U') IS NULL
          CREATE TABLE dbo.Hrm_PAY_PayslipLine (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PAY_PayslipLine PRIMARY KEY,
            PayslipId INT NOT NULL,
            Kind NVARCHAR(10) NOT NULL,
            ComponentCode NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Basis NVARCHAR(120) NULL,
            Amount DECIMAL(18,4) NOT NULL,
            SortNo INT NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_PAY_Loan','U') IS NULL
          CREATE TABLE dbo.Hrm_PAY_Loan (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PAY_Loan PRIMARY KEY,
            PersonId INT NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Principal DECIMAL(18,4) NOT NULL,
            InstallmentCount INT NOT NULL,
            InstallmentAmount DECIMAL(18,4) NOT NULL,
            PaidCount INT NOT NULL,
            Remaining DECIMAL(18,4) NOT NULL,
            StartDate NVARCHAR(10) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            ApprovedBy NVARCHAR(80) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_PAY_LoanInstallment','U') IS NULL
          CREATE TABLE dbo.Hrm_PAY_LoanInstallment (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PAY_LoanInstallment PRIMARY KEY,
            LoanId INT NOT NULL,
            PersonId INT NOT NULL,
            Year SMALLINT NOT NULL,
            MonthNo TINYINT NOT NULL,
            Amount DECIMAL(18,4) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            PaidAt NVARCHAR(10) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_PAY_Adjustment','U') IS NULL
          CREATE TABLE dbo.Hrm_PAY_Adjustment (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_PAY_Adjustment PRIMARY KEY,
            PersonId INT NOT NULL,
            Year SMALLINT NOT NULL,
            MonthNo TINYINT NOT NULL,
            ComponentCode NVARCHAR(20) NOT NULL,
            Kind NVARCHAR(10) NOT NULL,
            Amount DECIMAL(18,4) NOT NULL,
            Reason NVARCHAR(200) NULL,
            Status NVARCHAR(20) NOT NULL,
            CreatedAt DATETIME2 NOT NULL);",
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrPayrollSchemaV1), Statements, ct);
    }
}
