using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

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
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_JobRequirement','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_JobRequirement (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_JobRequirement PRIMARY KEY,
            PositionId INT NULL,
            OrgUnitId INT NULL,
            CourseId INT NOT NULL,
            RequirementKind NVARCHAR(36) NOT NULL CONSTRAINT DF_Hrm_LMS_JobReq_Kind DEFAULT(N'تخصصی شغلی'),
            Priority INT NOT NULL CONSTRAINT DF_Hrm_LMS_JobReq_Prio DEFAULT(2),
            RefresherMonths INT NOT NULL CONSTRAINT DF_Hrm_LMS_JobReq_Ref DEFAULT(0),
            IsMandatory BIT NOT NULL CONSTRAINT DF_Hrm_LMS_JobReq_Mand DEFAULT(1),
            IsActive BIT NOT NULL CONSTRAINT DF_Hrm_LMS_JobReq_Act DEFAULT(1),
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_UnitRequest','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_UnitRequest (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_UnitRequest PRIMARY KEY,
            Code NVARCHAR(24) NOT NULL,
            Year SMALLINT NOT NULL,
            OrgUnitId INT NOT NULL,
            RequestedByName NVARCHAR(80) NOT NULL,
            RequestedByUserId INT NULL,
            CourseId INT NULL,
            ProposedTitle NVARCHAR(140) NOT NULL,
            TargetPersonIds NVARCHAR(500) NOT NULL CONSTRAINT DF_Hrm_LMS_UReq_Pids DEFAULT(N''),
            TargetCount INT NOT NULL CONSTRAINT DF_Hrm_LMS_UReq_Cnt DEFAULT(1),
            Priority NVARCHAR(16) NOT NULL CONSTRAINT DF_Hrm_LMS_UReq_Prio DEFAULT(N'بالا'),
            PreferredQuarter NVARCHAR(20) NOT NULL CONSTRAINT DF_Hrm_LMS_UReq_Q DEFAULT(N'پاییز'),
            EstimatedCost DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_UReq_Cost DEFAULT(0),
            Justification NVARCHAR(300) NULL,
            WorkflowStep INT NOT NULL CONSTRAINT DF_Hrm_LMS_UReq_Step DEFAULT(1),
            Status NVARCHAR(40) NOT NULL CONSTRAINT DF_Hrm_LMS_UReq_St DEFAULT(N'در انتظار مدیر واحد'),
            UnitManagerApprover NVARCHAR(80) NULL,
            TrainingApprover NVARCHAR(80) NULL,
            FinanceApprover NVARCHAR(80) NULL,
            RejectReason NVARCHAR(200) NULL,
            CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Hrm_LMS_UReq_Cr DEFAULT(SYSUTCDATETIME()),
            UpdatedAt DATETIME2 NOT NULL CONSTRAINT DF_Hrm_LMS_UReq_Up DEFAULT(SYSUTCDATETIME()));",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_Need','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_Need (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_Need PRIMARY KEY,
            Year SMALLINT NOT NULL,
            Source NVARCHAR(30) NOT NULL,
            OrgUnitId INT NULL,
            CourseId INT NULL,
            Title NVARCHAR(140) NOT NULL,
            CompetencyCode NVARCHAR(20) NULL,
            TargetCount INT NOT NULL,
            PriorityScore INT NOT NULL CONSTRAINT DF_Hrm_LMS_Need_Sc DEFAULT(60),
            EstimatedHours DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_Need_Hr DEFAULT(0),
            EstimatedCost DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_Need_Cost DEFAULT(0),
            Status NVARCHAR(24) NOT NULL CONSTRAINT DF_Hrm_LMS_Need_St DEFAULT(N'شناسایی‌شده'),
            UnitRequestId INT NULL,
            Note NVARCHAR(220) NULL,
            CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Hrm_LMS_Need_Cr DEFAULT(SYSUTCDATETIME()));",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_Budget','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_Budget (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_Budget PRIMARY KEY,
            Year SMALLINT NOT NULL,
            OrgUnitId INT NOT NULL,
            ApprovedAmount DECIMAL(18,4) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_CostEstimate','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_CostEstimate (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_CostEstimate PRIMARY KEY,
            Year SMALLINT NOT NULL,
            CourseId INT NULL,
            Title NVARCHAR(140) NOT NULL,
            OrgUnitId INT NULL,
            Headcount INT NOT NULL,
            Hours DECIMAL(18,4) NOT NULL,
            InstructorFee DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_CE_Ins DEFAULT(0),
            VenueFee DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_CE_Ven DEFAULT(0),
            CateringFee DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_CE_Cat DEFAULT(0),
            MaterialsFee DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_CE_Mat DEFAULT(0),
            ExamCertFee DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_CE_Exm DEFAULT(0),
            TravelMiscFee DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_CE_Trv DEFAULT(0),
            IndirectCost DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_CE_Ind DEFAULT(0),
            TotalDirect DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_CE_Dir DEFAULT(0),
            TotalEstimated DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_CE_Est DEFAULT(0),
            ActualCost DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_CE_Act DEFAULT(0),
            Status NVARCHAR(24) NOT NULL CONSTRAINT DF_Hrm_LMS_CE_St DEFAULT(N'برآورد اولیه'),
            Note NVARCHAR(220) NULL,
            CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Hrm_LMS_CE_Cr DEFAULT(SYSUTCDATETIME()));",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_Evaluation','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_Evaluation (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_Evaluation PRIMARY KEY,
            CourseId INT NOT NULL,
            PersonId INT NULL,
            EnrollmentId INT NULL,
            [Level] INT NOT NULL CONSTRAINT DF_Hrm_LMS_Ev_Lv DEFAULT(1),
            EvalDate NVARCHAR(10) NOT NULL,
            EvaluatorName NVARCHAR(80) NOT NULL,
            Metric1 INT NOT NULL CONSTRAINT DF_Hrm_LMS_Ev_M1 DEFAULT(0),
            Metric2 INT NOT NULL CONSTRAINT DF_Hrm_LMS_Ev_M2 DEFAULT(0),
            Metric3 INT NOT NULL CONSTRAINT DF_Hrm_LMS_Ev_M3 DEFAULT(0),
            Metric4 INT NOT NULL CONSTRAINT DF_Hrm_LMS_Ev_M4 DEFAULT(0),
            OverallScore DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_Ev_Sc DEFAULT(0),
            PreTestScore DECIMAL(18,4) NULL,
            PostTestScore DECIMAL(18,4) NULL,
            LearningGain DECIMAL(18,4) NULL,
            FollowUpDueDate NVARCHAR(10) NULL,
            KpiTitle NVARCHAR(120) NULL,
            KpiBefore DECIMAL(18,4) NULL,
            KpiAfter DECIMAL(18,4) NULL,
            EstimatedBenefit DECIMAL(18,4) NULL,
            BaseCost DECIMAL(18,4) NULL,
            RoiPercent DECIMAL(18,4) NULL,
            Comment NVARCHAR(400) NULL,
            CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Hrm_LMS_Ev_Cr DEFAULT(SYSUTCDATETIME()));",
        @"IF OBJECT_ID(N'dbo.Hrm_LMS_Certificate','U') IS NULL
          CREATE TABLE dbo.Hrm_LMS_Certificate (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_LMS_Certificate PRIMARY KEY,
            CertificateNo NVARCHAR(40) NOT NULL,
            VerifyCode NVARCHAR(20) NOT NULL,
            EnrollmentId INT NOT NULL,
            CourseId INT NOT NULL,
            PersonId INT NOT NULL,
            IssueDate NVARCHAR(10) NOT NULL,
            ExpiryDate NVARCHAR(10) NULL,
            FinalScore DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_Crt_Sc DEFAULT(0),
            AttendancePercent DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_Crt_Att DEFAULT(0),
            CourseHours DECIMAL(18,4) NOT NULL CONSTRAINT DF_Hrm_LMS_Crt_Hr DEFAULT(0),
            InstructorName NVARCHAR(80) NULL,
            SignerTitle NVARCHAR(80) NOT NULL CONSTRAINT DF_Hrm_LMS_Crt_ST DEFAULT(N'مدیر آموزش و توسعه سرمایه انسانی'),
            SignerName NVARCHAR(80) NOT NULL CONSTRAINT DF_Hrm_LMS_Crt_SN DEFAULT(N'مدیریت منابع انسانی'),
            Status NVARCHAR(20) NOT NULL CONSTRAINT DF_Hrm_LMS_Crt_St DEFAULT(N'صادرشده'),
            RevokeReason NVARCHAR(200) NULL,
            CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Hrm_LMS_Crt_Cr DEFAULT(SYSUTCDATETIME()));",
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrTrainingSchemaV1), Statements, ct);
    }
}
