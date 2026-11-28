using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>ساخت ۱۰ جدول فاز ۳ (Hrm_ATT_*) در SQL Server — ایدمپوتنت.</summary>
public static class HrAttendanceSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_ATT_Shift','U') IS NULL
          CREATE TABLE dbo.Hrm_ATT_Shift (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ATT_Shift PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(60) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            StartTime NVARCHAR(5) NOT NULL,
            EndTime NVARCHAR(5) NOT NULL,
            BreakMinutes INT NOT NULL,
            GraceInMinutes INT NOT NULL,
            GraceOutMinutes INT NOT NULL,
            OvertimeFactor DECIMAL(12,4) NOT NULL,
            NightFactor DECIMAL(12,4) NOT NULL,
            ColorHex NVARCHAR(8) NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_ATT_Shift_IsActive DEFAULT(0));",
        @"IF OBJECT_ID(N'dbo.Hrm_ATT_ShiftDay','U') IS NULL
          CREATE TABLE dbo.Hrm_ATT_ShiftDay (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ATT_ShiftDay PRIMARY KEY,
            ShiftId INT NOT NULL,
            WeekDay TINYINT NOT NULL,
            IsWorkday BIT NOT NULL CONSTRAINT DF_Hrm_ATT_ShiftDay_IsWorkday DEFAULT(0),
            StartTime NVARCHAR(5) NULL,
            EndTime NVARCHAR(5) NULL,
            BreakMinutes INT NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ATT_Assignment','U') IS NULL
          CREATE TABLE dbo.Hrm_ATT_Assignment (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ATT_Assignment PRIMARY KEY,
            PersonId INT NOT NULL,
            ShiftId INT NOT NULL,
            FromDate NVARCHAR(10) NOT NULL,
            ToDate NVARCHAR(10) NULL,
            IsPrimary BIT NOT NULL CONSTRAINT DF_Hrm_ATT_Assignment_IsPrimary DEFAULT(0),
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ATT_Punch','U') IS NULL
          CREATE TABLE dbo.Hrm_ATT_Punch (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ATT_Punch PRIMARY KEY,
            PersonId INT NOT NULL,
            WorkDate NVARCHAR(10) NOT NULL,
            PunchTime NVARCHAR(5) NOT NULL,
            Kind NVARCHAR(10) NOT NULL,
            Source NVARCHAR(20) NOT NULL,
            DeviceName NVARCHAR(60) NULL,
            IsManual BIT NOT NULL CONSTRAINT DF_Hrm_ATT_Punch_IsManual DEFAULT(0),
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ATT_Daily','U') IS NULL
          CREATE TABLE dbo.Hrm_ATT_Daily (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ATT_Daily PRIMARY KEY,
            PersonId INT NOT NULL,
            WorkDate NVARCHAR(10) NOT NULL,
            ShiftId INT NULL,
            Status NVARCHAR(20) NOT NULL,
            FirstIn NVARCHAR(5) NULL,
            LastOut NVARCHAR(5) NULL,
            WorkedMinutes INT NOT NULL,
            LateMinutes INT NOT NULL,
            EarlyLeaveMinutes INT NOT NULL,
            OvertimeMinutes INT NOT NULL,
            BreakMinutes INT NOT NULL,
            LeaveTypeCode NVARCHAR(20) NULL,
            IsHoliday BIT NOT NULL CONSTRAINT DF_Hrm_ATT_Daily_IsHoliday DEFAULT(0),
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ATT_Monthly','U') IS NULL
          CREATE TABLE dbo.Hrm_ATT_Monthly (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ATT_Monthly PRIMARY KEY,
            PersonId INT NOT NULL,
            Year SMALLINT NOT NULL,
            MonthNo TINYINT NOT NULL,
            WorkDays INT NOT NULL,
            PresentDays INT NOT NULL,
            AbsentDays INT NOT NULL,
            LeaveDays INT NOT NULL,
            MissionDays INT NOT NULL,
            LateMinutes INT NOT NULL,
            EarlyLeaveMinutes INT NOT NULL,
            OvertimeMinutes INT NOT NULL,
            PayableMinutes INT NOT NULL,
            CalcAt DATETIME2 NOT NULL,
            Status NVARCHAR(20) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ATT_LeaveType','U') IS NULL
          CREATE TABLE dbo.Hrm_ATT_LeaveType (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ATT_LeaveType PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(60) NOT NULL,
            IsPaid BIT NOT NULL CONSTRAINT DF_Hrm_ATT_LeaveType_IsPaid DEFAULT(0),
            AnnualQuotaDays DECIMAL(12,4) NOT NULL,
            MaxPerRequestDays INT NOT NULL,
            NeedsDoc BIT NOT NULL CONSTRAINT DF_Hrm_ATT_LeaveType_NeedsDoc DEFAULT(0),
            AffectsPayroll BIT NOT NULL CONSTRAINT DF_Hrm_ATT_LeaveType_AffectsPayroll DEFAULT(0),
            ColorHex NVARCHAR(8) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ATT_LeaveBalance','U') IS NULL
          CREATE TABLE dbo.Hrm_ATT_LeaveBalance (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ATT_LeaveBalance PRIMARY KEY,
            PersonId INT NOT NULL,
            Year SMALLINT NOT NULL,
            LeaveTypeCode NVARCHAR(20) NOT NULL,
            EntitledDays DECIMAL(12,4) NOT NULL,
            UsedDays DECIMAL(12,4) NOT NULL,
            RemainingDays DECIMAL(12,4) NOT NULL,
            CarriedDays DECIMAL(12,4) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ATT_LeaveRequest','U') IS NULL
          CREATE TABLE dbo.Hrm_ATT_LeaveRequest (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ATT_LeaveRequest PRIMARY KEY,
            PersonId INT NOT NULL,
            LeaveTypeCode NVARCHAR(20) NOT NULL,
            FromDate NVARCHAR(10) NOT NULL,
            ToDate NVARCHAR(10) NOT NULL,
            Days DECIMAL(12,4) NOT NULL,
            Reason NVARCHAR(200) NULL,
            Status NVARCHAR(20) NOT NULL,
            ApproverName NVARCHAR(80) NULL,
            CreatedAt DATETIME2 NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_ATT_Exception','U') IS NULL
          CREATE TABLE dbo.Hrm_ATT_Exception (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ATT_Exception PRIMARY KEY,
            PersonId INT NOT NULL,
            WorkDate NVARCHAR(10) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            RequestedIn NVARCHAR(5) NULL,
            RequestedOut NVARCHAR(5) NULL,
            Reason NVARCHAR(200) NULL,
            Status NVARCHAR(20) NOT NULL,
            ApproverName NVARCHAR(80) NULL,
            ActionDate NVARCHAR(10) NULL);",
    };

    public static async Task EnsureAsync(AppDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrAttendanceSchemaV1), Statements, ct);
    }
}
