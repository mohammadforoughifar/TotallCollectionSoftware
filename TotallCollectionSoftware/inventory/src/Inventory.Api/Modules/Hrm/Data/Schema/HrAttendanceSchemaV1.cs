using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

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
        @"IF OBJECT_ID(N'dbo.Hrm_ATT_Geofence','U') IS NULL
          CREATE TABLE dbo.Hrm_ATT_Geofence (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_ATT_Geofence PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Address NVARCHAR(200) NULL,
            Latitude FLOAT NOT NULL,
            Longitude FLOAT NOT NULL,
            RadiusMeters INT NOT NULL CONSTRAINT DF_Hrm_ATT_Geofence_Radius DEFAULT(150),
            RequireSelfie BIT NOT NULL CONSTRAINT DF_Hrm_ATT_Geofence_Selfie DEFAULT(1),
            OutsidePolicy NVARCHAR(20) NOT NULL CONSTRAINT DF_Hrm_ATT_Geofence_Policy DEFAULT(N'AllowWithFlag'),
            AllowedIpPrefixes NVARCHAR(200) NULL,
            OrgUnitId INT NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_ATT_Geofence_Active DEFAULT(1),
            CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Hrm_ATT_Geofence_CreatedAt DEFAULT(SYSUTCDATETIME()));",
        // ستون‌های ایدمپوتنت حضور و غیاب مکانی و سلفی روی Hrm_ATT_Punch
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'Latitude') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD Latitude FLOAT NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'Longitude') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD Longitude FLOAT NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'AccuracyMeters') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD AccuracyMeters FLOAT NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'GeofenceId') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD GeofenceId INT NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'GeofenceTitle') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD GeofenceTitle NVARCHAR(80) NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'DistanceMeters') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD DistanceMeters FLOAT NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'IsOutsideGeofence') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD IsOutsideGeofence BIT NOT NULL CONSTRAINT DF_Hrm_ATT_Punch_Outside DEFAULT(0);",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'ApprovalStatus') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD ApprovalStatus NVARCHAR(24) NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'ApproverName') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD ApproverName NVARCHAR(80) NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'ApprovedAt') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD ApprovedAt DATETIME2 NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'SelfiePath') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD SelfiePath NVARCHAR(260) NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'ClientIp') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD ClientIp NVARCHAR(45) NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'DeviceInfo') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD DeviceInfo NVARCHAR(120) NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'RiskFlag') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD RiskFlag NVARCHAR(160) NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_Punch', N'CreatedByUserId') IS NULL ALTER TABLE dbo.Hrm_ATT_Punch ADD CreatedByUserId INT NULL;",
        // ستون‌های ایدمپوتنت مرخصی ساعتی روی Hrm_ATT_LeaveRequest
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_LeaveRequest', N'IsHourly') IS NULL ALTER TABLE dbo.Hrm_ATT_LeaveRequest ADD IsHourly BIT NOT NULL CONSTRAINT DF_Hrm_ATT_LeaveReq_Hourly DEFAULT(0);",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_LeaveRequest', N'FromTime') IS NULL ALTER TABLE dbo.Hrm_ATT_LeaveRequest ADD FromTime NVARCHAR(5) NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_LeaveRequest', N'ToTime') IS NULL ALTER TABLE dbo.Hrm_ATT_LeaveRequest ADD ToTime NVARCHAR(5) NULL;",
        @"IF COL_LENGTH(N'dbo.Hrm_ATT_LeaveRequest', N'DurationMinutes') IS NULL ALTER TABLE dbo.Hrm_ATT_LeaveRequest ADD DurationMinutes INT NOT NULL CONSTRAINT DF_Hrm_ATT_LeaveReq_DurMin DEFAULT(0);",
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrAttendanceSchemaV1), Statements, ct);
    }
}
