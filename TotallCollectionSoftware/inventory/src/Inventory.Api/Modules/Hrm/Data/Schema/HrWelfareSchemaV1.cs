using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>ساخت ۱۰ جدول فاز ۷ (Hrm_WEL_*) در SQL Server — ایدمپوتنت.</summary>
public static class HrWelfareSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_Package','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_Package (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_Package PRIMARY KEY,
            Year SMALLINT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Kind NVARCHAR(20) NOT NULL,
            PerCapita DECIMAL(18,4) NOT NULL,
            Budget DECIMAL(18,4) NOT NULL,
            StartDate NVARCHAR(10) NOT NULL,
            EndDate NVARCHAR(10) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_WEL_Package_IsActive DEFAULT(1));",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_Item','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_Item (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_Item PRIMARY KEY,
            PackageId INT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Category NVARCHAR(30) NOT NULL,
            Kind NVARCHAR(20) NOT NULL,
            Unit NVARCHAR(20) NOT NULL,
            UnitPrice DECIMAL(18,4) NOT NULL,
            Ceiling DECIMAL(18,4) NOT NULL,
            PerPersonLimit INT NOT NULL,
            Vendor NVARCHAR(80) NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_WEL_Item_IsActive DEFAULT(1));",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_Rule','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_Rule (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_Rule PRIMARY KEY,
            PackageId INT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            EmploymentType NVARCHAR(30) NULL,
            MinTenureMonths INT NOT NULL,
            GradeBand NVARCHAR(20) NULL,
            Amount DECIMAL(18,4) NOT NULL,
            Priority INT NOT NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_WEL_Rule_IsActive DEFAULT(1));",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_Entitlement','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_Entitlement (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_Entitlement PRIMARY KEY,
            PersonId INT NOT NULL,
            PackageId INT NOT NULL,
            Year SMALLINT NOT NULL,
            TotalCredit DECIMAL(18,4) NOT NULL,
            UsedCredit DECIMAL(18,4) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            ComputedAt DATETIME2 NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_Request','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_Request (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_Request PRIMARY KEY,
            PersonId INT NOT NULL,
            ItemId INT NOT NULL,
            EntitlementId INT NULL,
            RequestDate NVARCHAR(10) NOT NULL,
            Qty INT NOT NULL,
            Amount DECIMAL(18,4) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Description NVARCHAR(200) NULL,
            DecidedBy NVARCHAR(80) NULL,
            DecidedAt DATETIME2 NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_Approval','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_Approval (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_Approval PRIMARY KEY,
            RequestId INT NOT NULL,
            Step INT NOT NULL,
            RoleName NVARCHAR(60) NOT NULL,
            ApproverName NVARCHAR(80) NULL,
            Action NVARCHAR(20) NOT NULL,
            ActionDate NVARCHAR(10) NULL,
            Comment NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_Payment','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_Payment (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_Payment PRIMARY KEY,
            RequestId INT NOT NULL,
            PayYear SMALLINT NOT NULL,
            PayMonth TINYINT NOT NULL,
            Amount DECIMAL(18,4) NOT NULL,
            Kind NVARCHAR(20) NOT NULL,
            RefNo NVARCHAR(30) NULL,
            Status NVARCHAR(20) NOT NULL,
            PaidAt DATETIME2 NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_Route','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_Route (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_Route PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Driver NVARCHAR(80) NULL,
            Vehicle NVARCHAR(60) NULL,
            Capacity INT NOT NULL,
            Stops NVARCHAR(200) NULL,
            MonthlyFee DECIMAL(18,4) NOT NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_WEL_Route_IsActive DEFAULT(1));",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_Transport','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_Transport (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_Transport PRIMARY KEY,
            PersonId INT NOT NULL,
            RouteId INT NULL,
            Kind NVARCHAR(20) NOT NULL,
            MonthlyFee DECIMAL(18,4) NOT NULL,
            CompanySharePercent DECIMAL(18,4) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            StartDate NVARCHAR(10) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_Facility','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_Facility (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_Facility PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            Capacity INT NOT NULL,
            MonthlyCost DECIMAL(18,4) NOT NULL,
            Vendor NVARCHAR(80) NULL,
            Status NVARCHAR(20) NOT NULL,
            UsagePercent INT NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_Loan','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_Loan (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_Loan PRIMARY KEY,
            Code NVARCHAR(24) NOT NULL,
            PersonId INT NOT NULL,
            LoanType NVARCHAR(36) NOT NULL,
            PrincipalAmount DECIMAL(18,4) NOT NULL,
            AnnualFeePercent DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_WEL_Ln_Fee DEFAULT(0),
            InstallmentsCount INT NOT NULL,
            TotalFeeAmount DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_WEL_Ln_TFee DEFAULT(0),
            TotalRepayable DECIMAL(18,4) NOT NULL,
            MonthlyInstallment DECIMAL(18,4) NOT NULL,
            PaidAmount DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_WEL_Ln_Paid DEFAULT(0),
            StartYear SMALLINT NOT NULL,
            StartMonth TINYINT NOT NULL,
            RequestDate NVARCHAR(10) NOT NULL,
            GuarantorName NVARCHAR(80) NULL,
            WorkflowStep INT NOT NULL CONSTRAINT DF_Hrm_WEL_Ln_Step DEFAULT(1),
            Status NVARCHAR(32) NOT NULL,
            WelfareApprover NVARCHAR(80) NULL,
            FinanceApprover NVARCHAR(80) NULL,
            RejectReason NVARCHAR(200) NULL,
            Note NVARCHAR(240) NULL,
            CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Hrm_WEL_Ln_Cr DEFAULT(SYSUTCDATETIME()));",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_LoanInstallment','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_LoanInstallment (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_LoanInstallment PRIMARY KEY,
            LoanId INT NOT NULL,
            InstallmentNo INT NOT NULL,
            DueYear SMALLINT NOT NULL,
            DueMonth TINYINT NOT NULL,
            PrincipalPart DECIMAL(18,4) NOT NULL,
            FeePart DECIMAL(18,4) NOT NULL,
            Amount DECIMAL(18,4) NOT NULL,
            RemainingBalance DECIMAL(18,4) NOT NULL,
            Status NVARCHAR(24) NOT NULL,
            PayrollRef NVARCHAR(40) NULL,
            PaidAt DATETIME2 NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_Insurance','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_Insurance (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_Insurance PRIMARY KEY,
            Year SMALLINT NOT NULL,
            PersonId INT NOT NULL,
            InsurerName NVARCHAR(60) NOT NULL,
            PlanName NVARCHAR(30) NOT NULL,
            PolicyNo NVARCHAR(40) NOT NULL,
            DependentsCount INT NOT NULL CONSTRAINT DF_Hrm_WEL_Ins_Dep DEFAULT(0),
            DependentsText NVARCHAR(300) NULL,
            MonthlyPerPerson DECIMAL(18,4) NOT NULL,
            TotalMonthlyPremium DECIMAL(18,4) NOT NULL,
            CompanySharePercent DECIMAL(18,4) NOT NULL,
            CompanyMonthlyShare DECIMAL(18,4) NOT NULL,
            EmployeeMonthlyShare DECIMAL(18,4) NOT NULL,
            HospitalCeiling DECIMAL(18,4) NOT NULL,
            DentalCeiling DECIMAL(18,4) NOT NULL,
            OpticalCeiling DECIMAL(18,4) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            StartDate NVARCHAR(10) NOT NULL,
            EndDate NVARCHAR(10) NOT NULL,
            CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Hrm_WEL_Ins_Cr DEFAULT(SYSUTCDATETIME()));",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_InsuranceClaim','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_InsuranceClaim (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_InsuranceClaim PRIMARY KEY,
            Code NVARCHAR(24) NOT NULL,
            InsuranceId INT NOT NULL,
            PersonId INT NOT NULL,
            PatientName NVARCHAR(80) NOT NULL,
            Relation NVARCHAR(24) NOT NULL,
            ClaimCategory NVARCHAR(36) NOT NULL,
            ExpenseDate NVARCHAR(10) NOT NULL,
            ClaimedAmount DECIMAL(18,4) NOT NULL,
            DeductiblePercent DECIMAL(18,4) NOT NULL,
            ApprovedAmount DECIMAL(18,4) NOT NULL,
            Status NVARCHAR(28) NOT NULL,
            Note NVARCHAR(240) NULL,
            CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Hrm_WEL_Clm_Cr DEFAULT(SYSUTCDATETIME()));",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_Voucher','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_Voucher (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_Voucher PRIMARY KEY,
            Year SMALLINT NOT NULL,
            CampaignCode NVARCHAR(24) NOT NULL,
            OccasionTitle NVARCHAR(80) NOT NULL,
            PersonId INT NOT NULL,
            Amount DECIMAL(18,4) NOT NULL,
            DeliveryKind NVARCHAR(24) NOT NULL,
            VoucherCode NVARCHAR(40) NULL,
            Status NVARCHAR(24) NOT NULL,
            IssueDate NVARCHAR(10) NOT NULL,
            Note NVARCHAR(160) NULL,
            CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Hrm_WEL_Vch_Cr DEFAULT(SYSUTCDATETIME()));",
        @"IF OBJECT_ID(N'dbo.Hrm_WEL_FacilityBooking','U') IS NULL
          CREATE TABLE dbo.Hrm_WEL_FacilityBooking (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_WEL_FacilityBooking PRIMARY KEY,
            FacilityId INT NOT NULL,
            PersonId INT NOT NULL,
            FromDate NVARCHAR(10) NOT NULL,
            ToDate NVARCHAR(10) NOT NULL,
            TimeSlot NVARCHAR(30) NOT NULL,
            GuestsCount INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Note NVARCHAR(200) NULL,
            CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Hrm_WEL_Bk_Cr DEFAULT(SYSUTCDATETIME()));",
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrWelfareSchemaV1), Statements, ct);
    }
}
