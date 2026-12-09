using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>
/// ساخت ۲ جدول فاز ۱۷ (سابقهٔ بیمهٔ ماه‌به‌ماه) در SQL Server — ایدمپوتنت.
/// در SQLite کاری نمی‌کند؛ EnsureCreated/Migrate جدول‌ها را از مدل می‌سازد.
/// </summary>
public static class HrInsuranceSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_INS_Record','U') IS NULL
          CREATE TABLE dbo.Hrm_INS_Record (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_INS_Record PRIMARY KEY,
            PersonId INT NOT NULL,
            CompanyId INT NOT NULL,
            Year SMALLINT NOT NULL,
            MonthNo TINYINT NOT NULL,
            InsuranceType NVARCHAR(30) NOT NULL CONSTRAINT DF_Hrm_INS_Record_Type DEFAULT(N'تأمین اجتماعی'),
            InsuranceNo NVARCHAR(25) NULL,
            WorkshopCode NVARCHAR(20) NULL,
            Days INT NOT NULL CONSTRAINT DF_Hrm_INS_Record_Days DEFAULT(30),
            WageBase DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_INS_Record_Wage DEFAULT(0),
            EmployeeShare DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_INS_Record_Emp DEFAULT(0),
            EmployerShare DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_INS_Record_Empr DEFAULT(0),
            GovShare DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_INS_Record_Gov DEFAULT(0),
            EmployeeRate DECIMAL(9,4) NOT NULL CONSTRAINT DF_Hrm_INS_Record_EmpRate DEFAULT(7),
            EmployerRate DECIMAL(9,4) NOT NULL CONSTRAINT DF_Hrm_INS_Record_EmprRate DEFAULT(23),
            PayrollGross DECIMAL(18,4) NULL,
            ListNo NVARCHAR(30) NULL,
            Status NVARCHAR(20) NULL,
            Source NVARCHAR(20) NULL,
            Note NVARCHAR(300) NULL,
            CreatedAt DATETIME2 NOT NULL,
            UpdatedAt DATETIME2 NULL,
            CONSTRAINT FK_Hrm_INS_Record_PersonId FOREIGN KEY (PersonId) REFERENCES dbo.Hrm_EMP_Person(Id));",

        @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Hrm_INS_Record_Person_Month'
                          AND object_id = OBJECT_ID(N'dbo.Hrm_INS_Record'))
          CREATE UNIQUE INDEX UX_Hrm_INS_Record_Person_Month
            ON dbo.Hrm_INS_Record (PersonId, Year, MonthNo);",

        @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Hrm_INS_Record_Company_Month'
                          AND object_id = OBJECT_ID(N'dbo.Hrm_INS_Record'))
          CREATE INDEX IX_Hrm_INS_Record_Company_Month
            ON dbo.Hrm_INS_Record (CompanyId, Year, MonthNo);",

        @"IF OBJECT_ID(N'dbo.Hrm_INS_Setting','U') IS NULL
          CREATE TABLE dbo.Hrm_INS_Setting (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_INS_Setting PRIMARY KEY,
            CompanyId INT NOT NULL,
            Year SMALLINT NOT NULL,
            EmployeeRate DECIMAL(9,4) NOT NULL CONSTRAINT DF_Hrm_INS_Setting_Emp DEFAULT(7),
            EmployerRate DECIMAL(9,4) NOT NULL CONSTRAINT DF_Hrm_INS_Setting_Empr DEFAULT(23),
            GovRate DECIMAL(9,4) NOT NULL CONSTRAINT DF_Hrm_INS_Setting_Gov DEFAULT(3),
            MinWageBase DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_INS_Setting_Min DEFAULT(0),
            CeilingWageBase DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_INS_Setting_Max DEFAULT(0),
            DaysPerMonth INT NOT NULL CONSTRAINT DF_Hrm_INS_Setting_Days DEFAULT(30),
            Note NVARCHAR(200) NULL,
            UpdatedAt DATETIME2 NOT NULL);",
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrInsuranceSchemaV1), Statements, ct);
    }
}
