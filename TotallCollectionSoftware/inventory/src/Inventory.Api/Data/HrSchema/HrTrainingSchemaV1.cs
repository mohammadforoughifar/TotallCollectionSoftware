using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>ساخت ۱۰ جدول فاز ۶ (Hrm_LMS_*) در SQL Server — ایدمپوتنت.</summary>
public static class HrTrainingSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_Category','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_Category (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_Category PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            SortNo INT NOT NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_LMS_Category_IsActive DEFAULT(1));",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_Instructor','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_Instructor (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_Instructor PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            FullName NVARCHAR(80) NOT NULL,
            Kind NVARCHAR(20) NOT NULL,
            Expertise NVARCHAR(120) NULL,
            Phone NVARCHAR(30) NULL,
            Rating INT NOT NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_LMS_Instructor_IsActive DEFAULT(1));",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_Course','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_Course (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_Course PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(120) NOT NULL,
            CategoryId INT NOT NULL,
            InstructorId INT NULL,
            Kind NVARCHAR(20) NOT NULL,
            Level NVARCHAR(20) NOT NULL,
            Hours DECIMAL(18,4) NOT NULL,
            Cost DECIMAL(18,4) NOT NULL,
            Capacity INT NOT NULL,
            PrereqCode NVARCHAR(20) NULL,
            CompetencyCode NVARCHAR(20) NULL,
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_LMS_Course_IsActive DEFAULT(1));",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_Session','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_Session (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_Session PRIMARY KEY,
            CourseId INT NOT NULL,
            No INT NOT NULL,
            SessionDate NVARCHAR(10) NOT NULL,
            StartTime NVARCHAR(5) NOT NULL,
            EndTime NVARCHAR(5) NOT NULL,
            Room NVARCHAR(60) NULL,
            Capacity INT NOT NULL,
            Status NVARCHAR(20) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_Enrollment','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_Enrollment (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_Enrollment PRIMARY KEY,
            CourseId INT NOT NULL,
            PersonId INT NOT NULL,
            EnrolledDate NVARCHAR(10) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Progress INT NOT NULL,
            AttendancePercent DECIMAL(18,4) NOT NULL,
            Cost DECIMAL(18,4) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_Attendance','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_Attendance (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_Attendance PRIMARY KEY,
            EnrollmentId INT NOT NULL,
            SessionId INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            MinutesLate INT NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_Exam','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_Exam (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_Exam PRIMARY KEY,
            CourseId INT NOT NULL,
            Code NVARCHAR(20) NOT NULL,
            Kind NVARCHAR(20) NOT NULL,
            ExamDate NVARCHAR(10) NOT NULL,
            PassScore DECIMAL(18,4) NOT NULL,
            MaxScore DECIMAL(18,4) NOT NULL,
            Weight DECIMAL(18,4) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_ExamResult','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_ExamResult (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_ExamResult PRIMARY KEY,
            ExamId INT NOT NULL,
            PersonId INT NOT NULL,
            Score DECIMAL(18,4) NOT NULL,
            IsPassed BIT NOT NULL CONSTRAINT DF_Hrm_LMS_ExamResult_IsPassed DEFAULT(0),
            Attempt INT NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_Skill','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_Skill (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_Skill PRIMARY KEY,
            PersonId INT NOT NULL,
            SkillCode NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Level INT NOT NULL,
            Source NVARCHAR(20) NOT NULL,
            CertifiedDate NVARCHAR(10) NULL,
            ExpiryDate NVARCHAR(10) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_Plan','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_Plan (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_Plan PRIMARY KEY,
            PersonId INT NOT NULL,
            CompetencyCode NVARCHAR(20) NULL,
            CourseId INT NULL,
            NeedGap INT NOT NULL,
            Title NVARCHAR(160) NOT NULL,
            TargetDate NVARCHAR(10) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Owner NVARCHAR(80) NULL,
            Progress INT NOT NULL);",
    };

    public static async Task EnsureAsync(AppDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrTrainingSchemaV1), Statements, ct);
    }
}
