using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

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
    };

    public static async Task EnsureAsync(AppDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrWelfareSchemaV1), Statements, ct);
    }
}
