using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>
/// ساخت ۱۰ جدول فاز ۱ (پیشوند Hrm_) در SQL Server — مسیر تولید، جایی که مهاجرت‌های EF
/// اعمال می‌شوند و EnsureCreated استفاده نمی‌شود. اجرای دوباره بی‌خطر است.
/// در حالت توسعهٔ SQLite کاری نمی‌کند؛ چون EnsureCreated خودش جدول‌ها را از مدل می‌سازد.
/// </summary>
public static class HrBaseSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_BAS_Company','U') IS NULL
          CREATE TABLE dbo.Hrm_BAS_Company (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_BAS_Company PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL, Name NVARCHAR(120) NOT NULL, LegalName NVARCHAR(160) NULL,
            NationalId NVARCHAR(20) NULL, RegistrationNo NVARCHAR(20) NULL, EconomicCode NVARCHAR(20) NULL,
            Phone NVARCHAR(30) NULL, Address NVARCHAR(300) NULL, IsActive BIT NOT NULL CONSTRAINT DF_Hrm_BAS_Company_Active DEFAULT(1));",

        // پهن‌کردن ستون‌های شناسه در دیتابیس‌های موجود — شناسهٔ ملی شرکت ۱۱ رقمی است و
        // نسخهٔ نخست NVARCHAR(10) بود (خطای «String or binary data would be truncated»).
        // ALTER COLUMN روی ستون پهن‌تر اجرای دوباره بی‌خطری دارد و داده‌ای را از دست نمی‌دهد.
        @"IF COL_LENGTH('dbo.Hrm_BAS_Company','NationalId') IS NOT NULL
          ALTER TABLE dbo.Hrm_BAS_Company ALTER COLUMN NationalId NVARCHAR(20) NULL;",

        @"IF OBJECT_ID(N'dbo.Hrm_BAS_Branch','U') IS NULL
          CREATE TABLE dbo.Hrm_BAS_Branch (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_BAS_Branch PRIMARY KEY,
            CompanyId INT NOT NULL, Code NVARCHAR(20) NOT NULL, Name NVARCHAR(120) NOT NULL,
            City NVARCHAR(60) NULL, Address NVARCHAR(300) NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_BAS_Branch_Active DEFAULT(1),
            CONSTRAINT FK_Hrm_BAS_Branch_Company FOREIGN KEY (CompanyId) REFERENCES dbo.Hrm_BAS_Company(Id));",

        @"IF OBJECT_ID(N'dbo.Hrm_BAS_OrgUnit','U') IS NULL
          CREATE TABLE dbo.Hrm_BAS_OrgUnit (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_BAS_OrgUnit PRIMARY KEY,
            CompanyId INT NOT NULL, ParentId INT NULL, Code NVARCHAR(20) NOT NULL, Name NVARCHAR(120) NOT NULL,
            LevelNo TINYINT NOT NULL, ManagerName NVARCHAR(80) NULL, CostCenter NVARCHAR(30) NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_BAS_OrgUnit_Active DEFAULT(1),
            CONSTRAINT FK_Hrm_BAS_OrgUnit_Company FOREIGN KEY (CompanyId) REFERENCES dbo.Hrm_BAS_Company(Id),
            CONSTRAINT FK_Hrm_BAS_OrgUnit_Parent FOREIGN KEY (ParentId) REFERENCES dbo.Hrm_BAS_OrgUnit(Id));",

        @"IF OBJECT_ID(N'dbo.Hrm_BAS_Grade','U') IS NULL
          CREATE TABLE dbo.Hrm_BAS_Grade (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_BAS_Grade PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL, Title NVARCHAR(120) NOT NULL, Band NVARCHAR(2) NOT NULL,
            Factor DECIMAL(5,2) NOT NULL, LevelFrom TINYINT NOT NULL, LevelTo TINYINT NOT NULL);",

        @"IF OBJECT_ID(N'dbo.Hrm_BAS_Position','U') IS NULL
          CREATE TABLE dbo.Hrm_BAS_Position (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_BAS_Position PRIMARY KEY,
            OrgUnitId INT NULL, GradeId INT NULL, Code NVARCHAR(20) NOT NULL, Title NVARCHAR(120) NOT NULL,
            LevelNo TINYINT NOT NULL, MinSalary BIGINT NULL, MaxSalary BIGINT NULL,
            IsManagerial BIT NOT NULL CONSTRAINT DF_Hrm_BAS_Position_Mgr DEFAULT(0),
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_BAS_Position_Active DEFAULT(1),
            CONSTRAINT FK_Hrm_BAS_Position_OrgUnit FOREIGN KEY (OrgUnitId) REFERENCES dbo.Hrm_BAS_OrgUnit(Id),
            CONSTRAINT FK_Hrm_BAS_Position_Grade FOREIGN KEY (GradeId) REFERENCES dbo.Hrm_BAS_Grade(Id));",

        @"IF OBJECT_ID(N'dbo.Hrm_BAS_Locale','U') IS NULL
          CREATE TABLE dbo.Hrm_BAS_Locale (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_BAS_Locale PRIMARY KEY,
            Kind NVARCHAR(20) NOT NULL, Code NVARCHAR(20) NOT NULL, Name NVARCHAR(120) NOT NULL,
            ParentId INT NULL CONSTRAINT FK_Hrm_BAS_Locale_Parent REFERENCES dbo.Hrm_BAS_Locale(Id));",

        @"IF OBJECT_ID(N'dbo.Hrm_BAS_CalendarSetting','U') IS NULL
          CREATE TABLE dbo.Hrm_BAS_CalendarSetting (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_BAS_CalendarSetting PRIMARY KEY,
            CompanyId INT NOT NULL, Year SMALLINT NOT NULL, WeekStart TINYINT NOT NULL,
            WorkDays NVARCHAR(20) NOT NULL, DayStart NVARCHAR(5) NOT NULL, DayEnd NVARCHAR(5) NOT NULL,
            FridayIsHoliday BIT NOT NULL CONSTRAINT DF_Hrm_BAS_CalSet_Fri DEFAULT(1),
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_BAS_CalSet_Active DEFAULT(1),
            CONSTRAINT FK_Hrm_BAS_CalSet_Company FOREIGN KEY (CompanyId) REFERENCES dbo.Hrm_BAS_Company(Id));",

        @"IF OBJECT_ID(N'dbo.Hrm_BAS_CalendarDay','U') IS NULL
          CREATE TABLE dbo.Hrm_BAS_CalendarDay (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_BAS_CalendarDay PRIMARY KEY,
            Year SMALLINT NOT NULL, MonthNo TINYINT NOT NULL, DayNo TINYINT NOT NULL,
            WeekDay TINYINT NOT NULL, IsHoliday BIT NOT NULL, IsWorkday BIT NOT NULL, Note NVARCHAR(120) NULL);",

        // ستون‌های افزوده (نسخهٔ ۲ تقویم): نوع روز، ثبت دستی.
        // ALTER ADD فقط اگر ستون نبود — روی دیتابیس موجود بی‌خطر است.
        @"IF COL_LENGTH('dbo.Hrm_BAS_CalendarDay','DayKind') IS NULL
          ALTER TABLE dbo.Hrm_BAS_CalendarDay ADD DayKind NVARCHAR(20) NULL;",
        @"IF COL_LENGTH('dbo.Hrm_BAS_CalendarDay','IsManual') IS NULL
          ALTER TABLE dbo.Hrm_BAS_CalendarDay ADD IsManual BIT NOT NULL CONSTRAINT DF_Hrm_BAS_CalDay_Manual DEFAULT(0);",

        @"IF OBJECT_ID(N'dbo.Hrm_BAS_Holiday','U') IS NULL
          CREATE TABLE dbo.Hrm_BAS_Holiday (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_BAS_Holiday PRIMARY KEY,
            Year SMALLINT NOT NULL, MonthNo TINYINT NOT NULL, DayNo TINYINT NOT NULL,
            Title NVARCHAR(120) NOT NULL, Kind NVARCHAR(20) NOT NULL,
            IsRecurring BIT NOT NULL CONSTRAINT DF_Hrm_BAS_Holiday_Rec DEFAULT(0));",

        @"IF OBJECT_ID(N'dbo.Hrm_BAS_Lookup','U') IS NULL
          CREATE TABLE dbo.Hrm_BAS_Lookup (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_BAS_Lookup PRIMARY KEY,
            Category NVARCHAR(40) NOT NULL, Code NVARCHAR(20) NOT NULL, Title NVARCHAR(120) NOT NULL,
            SortNo SMALLINT NOT NULL, IsActive BIT NOT NULL CONSTRAINT DF_Hrm_BAS_Lookup_Active DEFAULT(1));",

        // ایندکس‌های یکتا — پیشوند Hrm_ تا با نام‌های هسته تداخل نکند
        @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_Hrm_BAS_Company_Code')
          CREATE UNIQUE INDEX UQ_Hrm_BAS_Company_Code ON dbo.Hrm_BAS_Company(Code);",
        @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_Hrm_BAS_Branch')
          CREATE UNIQUE INDEX UQ_Hrm_BAS_Branch ON dbo.Hrm_BAS_Branch(CompanyId, Code);",
        @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_Hrm_BAS_OrgUnit')
          CREATE UNIQUE INDEX UQ_Hrm_BAS_OrgUnit ON dbo.Hrm_BAS_OrgUnit(CompanyId, Code);",
        @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_Hrm_BAS_Grade_Code')
          CREATE UNIQUE INDEX UQ_Hrm_BAS_Grade_Code ON dbo.Hrm_BAS_Grade(Code);",
        @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_Hrm_BAS_Position_Code')
          CREATE UNIQUE INDEX UQ_Hrm_BAS_Position_Code ON dbo.Hrm_BAS_Position(Code);",
        @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_Hrm_BAS_Locale')
          CREATE UNIQUE INDEX UQ_Hrm_BAS_Locale ON dbo.Hrm_BAS_Locale(Kind, Code);",
        @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_Hrm_BAS_CalSet')
          CREATE UNIQUE INDEX UQ_Hrm_BAS_CalSet ON dbo.Hrm_BAS_CalendarSetting(CompanyId, Year);",
        @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_Hrm_BAS_CalDay')
          CREATE UNIQUE INDEX UQ_Hrm_BAS_CalDay ON dbo.Hrm_BAS_CalendarDay(Year, MonthNo, DayNo);",
        @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_Hrm_BAS_Holiday')
          CREATE UNIQUE INDEX UQ_Hrm_BAS_Holiday ON dbo.Hrm_BAS_Holiday(Year, MonthNo, DayNo, Title);",
        @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_Hrm_BAS_Lookup')
          CREATE UNIQUE INDEX UQ_Hrm_BAS_Lookup ON dbo.Hrm_BAS_Lookup(Category, Code);",
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;   // SQLite: EnsureCreated از مدل می‌سازد
        await HrSchemaRunner.RunAsync(db, nameof(HrBaseSchemaV1), Statements, ct);
    }
}
