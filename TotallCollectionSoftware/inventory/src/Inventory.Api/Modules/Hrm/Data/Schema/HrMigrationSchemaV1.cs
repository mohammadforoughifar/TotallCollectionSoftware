using Microsoft.EntityFrameworkCore;

using Inventory.Api.Modules.Hrm.Data;

namespace Inventory.Api.Modules.Hrm.Data.Schema;

/// <summary>ساخت ۱۰ جدول فاز ۱۱ (Hrm_MIG_*) در SQL Server — ایدمپوتنت.</summary>
public static class HrMigrationSchemaV1
{
    private static readonly string[] Statements =
    {
        @"IF OBJECT_ID(N'dbo.Hrm_MIG_Source','U') IS NULL
          CREATE TABLE dbo.Hrm_MIG_Source (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_MIG_Source PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(100) NOT NULL,
            Kind NVARCHAR(20) NOT NULL,
            Endpoint NVARCHAR(120) NOT NULL,
            Version NVARCHAR(30) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            LastCheckedAt NVARCHAR(19) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_MIG_Batch','U') IS NULL
          CREATE TABLE dbo.Hrm_MIG_Batch (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_MIG_Batch PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            SourceCode NVARCHAR(20) NOT NULL,
            TargetEntity NVARCHAR(40) NOT NULL,
            Title NVARCHAR(120) NOT NULL,
            TotalRows INT NOT NULL,
            MigratedRows INT NOT NULL,
            FailedRows INT NOT NULL,
            SkippedRows INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            StartedAt NVARCHAR(19) NULL,
            FinishedAt NVARCHAR(19) NULL,
            RunBy NVARCHAR(80) NULL,
            DryRun BIT NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_MIG_Mapping','U') IS NULL
          CREATE TABLE dbo.Hrm_MIG_Mapping (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_MIG_Mapping PRIMARY KEY,
            BatchCode NVARCHAR(20) NOT NULL,
            SourceField NVARCHAR(60) NOT NULL,
            TargetField NVARCHAR(60) NOT NULL,
            Transform NVARCHAR(30) NOT NULL,
            DefaultValue NVARCHAR(80) NULL,
            IsRequired BIT NOT NULL,
            IsActive BIT NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_MIG_Record','U') IS NULL
          CREATE TABLE dbo.Hrm_MIG_Record (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_MIG_Record PRIMARY KEY,
            BatchCode NVARCHAR(20) NOT NULL,
            OldKey NVARCHAR(60) NOT NULL,
            NewKey NVARCHAR(60) NULL,
            Title NVARCHAR(60) NULL,
            Status NVARCHAR(20) NOT NULL,
            Message NVARCHAR(200) NULL,
            MigratedAt NVARCHAR(19) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_MIG_Error','U') IS NULL
          CREATE TABLE dbo.Hrm_MIG_Error (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_MIG_Error PRIMARY KEY,
            BatchCode NVARCHAR(20) NOT NULL,
            RecordId NVARCHAR(20) NULL,
            Kind NVARCHAR(30) NOT NULL,
            Field NVARCHAR(40) NOT NULL,
            Value NVARCHAR(80) NULL,
            Message NVARCHAR(200) NOT NULL,
            Severity NVARCHAR(20) NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            CreatedAt NVARCHAR(19) NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_MIG_Rule','U') IS NULL
          CREATE TABLE dbo.Hrm_MIG_Rule (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_MIG_Rule PRIMARY KEY,
            Code NVARCHAR(20) NOT NULL,
            Title NVARCHAR(80) NOT NULL,
            Kind NVARCHAR(30) NOT NULL,
            Expression NVARCHAR(200) NOT NULL,
            [Order] INT NOT NULL,
            IsActive BIT NOT NULL,
            HitCount INT NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_MIG_Run','U') IS NULL
          CREATE TABLE dbo.Hrm_MIG_Run (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_MIG_Run PRIMARY KEY,
            BatchCode NVARCHAR(20) NOT NULL,
            StartedAt NVARCHAR(19) NOT NULL,
            FinishedAt NVARCHAR(19) NULL,
            DurationSeconds INT NOT NULL,
            Migrated INT NOT NULL,
            Failed INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            DryRun BIT NOT NULL,
            RunBy NVARCHAR(80) NOT NULL,
            Note NVARCHAR(200) NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_MIG_Checkpoint','U') IS NULL
          CREATE TABLE dbo.Hrm_MIG_Checkpoint (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_MIG_Checkpoint PRIMARY KEY,
            BatchCode NVARCHAR(20) NOT NULL,
            LastRowKey NVARCHAR(60) NOT NULL,
            Processed INT NOT NULL,
            SavedAt NVARCHAR(19) NOT NULL,
            IsResumable BIT NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_MIG_Link','U') IS NULL
          CREATE TABLE dbo.Hrm_MIG_Link (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_MIG_Link PRIMARY KEY,
            SourceCode NVARCHAR(20) NOT NULL,
            Entity NVARCHAR(40) NOT NULL,
            OldKey NVARCHAR(60) NOT NULL,
            NewId INT NOT NULL,
            NewCode NVARCHAR(60) NULL,
            LinkedAt NVARCHAR(19) NOT NULL,
            Verified BIT NOT NULL);",
        @"IF OBJECT_ID(N'dbo.Hrm_MIG_SyncLog','U') IS NULL
          CREATE TABLE dbo.Hrm_MIG_SyncLog (
            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Hrm_MIG_SyncLog PRIMARY KEY,
            Direction NVARCHAR(20) NOT NULL,
            Entity NVARCHAR(40) NOT NULL,
            RunAt NVARCHAR(19) NOT NULL,
            Rows INT NOT NULL,
            Conflicts INT NOT NULL,
            Status NVARCHAR(20) NOT NULL,
            Note NVARCHAR(200) NULL);"
    };

    public static async Task EnsureAsync(HrmDbContext db, CancellationToken ct = default)
    {
        // دستورهای DDL زیر مخصوص SQL Server هستند؛ روی SQLite ساخت جدول‌ها از مدل (EnsureCreated) انجام می‌شود.
        if (!db.Database.IsSqlServer()) return;
        await HrSchemaRunner.RunAsync(db, nameof(HrMigrationSchemaV1), Statements, ct);
    }
}
