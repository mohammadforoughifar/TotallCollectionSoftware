using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>
/// اسکیمای «بک‌آپ زمان‌بندی‌شدهٔ ماژولی» — idempotent برای SQL Server و SQLite.
/// مثل BackupSchemaV1، بدون نیاز به migration.
/// </summary>
public static class BackupPlanSchemaV1
{
    public static Task EnsureAsync(AppDbContext db) =>
        db.Database.IsSqlite() ? EnsureSqliteAsync(db) : EnsureSqlServerAsync(db);

    private static Task EnsureSqlServerAsync(AppDbContext db)
    {
        Run(db, @"
IF OBJECT_ID(N'dbo.BackupPlans', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.BackupPlans(
        Id int NOT NULL IDENTITY(1,1) CONSTRAINT PK_BackupPlans PRIMARY KEY,
        Name nvarchar(150) NOT NULL CONSTRAINT DF_BackupPlans_Name DEFAULT(''),
        ModuleKey nvarchar(50) NOT NULL CONSTRAINT DF_BackupPlans_Module DEFAULT('ALL'),
        ModuleName nvarchar(150) NOT NULL CONSTRAINT DF_BackupPlans_ModuleName DEFAULT(''),
        IsEnabled bit NOT NULL CONSTRAINT DF_BackupPlans_Enabled DEFAULT(1),
        Frequency nvarchar(20) NOT NULL CONSTRAINT DF_BackupPlans_Freq DEFAULT('Daily'),
        RunTime nvarchar(5) NOT NULL CONSTRAINT DF_BackupPlans_RunTime DEFAULT('02:00'),
        WeekDay int NOT NULL CONSTRAINT DF_BackupPlans_WeekDay DEFAULT(0),
        MonthDay int NOT NULL CONSTRAINT DF_BackupPlans_MonthDay DEFAULT(1),
        OutputPath nvarchar(500) NOT NULL CONSTRAINT DF_BackupPlans_OutPath DEFAULT(''),
        CompressionMode nvarchar(20) NOT NULL CONSTRAINT DF_BackupPlans_Compression DEFAULT('Server'),
        KeepCount int NOT NULL CONSTRAINT DF_BackupPlans_Keep DEFAULT(14),
        VerifyAfter bit NOT NULL CONSTRAINT DF_BackupPlans_Verify DEFAULT(1),
        LastRunAt datetime2 NULL,
        LastRunDate datetime2 NULL,
        NextRunAt datetime2 NULL,
        LastStatus nvarchar(20) NULL,
        LastError nvarchar(2000) NULL,
        LastFileMb bigint NOT NULL CONSTRAINT DF_BackupPlans_LastMb DEFAULT(0),
        CreatedAt datetime2 NOT NULL CONSTRAINT DF_BackupPlans_Created DEFAULT(GETDATE()),
        UpdatedAt datetime2 NOT NULL CONSTRAINT DF_BackupPlans_Updated DEFAULT(GETDATE())
    );
    CREATE INDEX IX_BackupPlans_Enabled ON dbo.BackupPlans (IsEnabled, NextRunAt);
END");

        Run(db, @"
IF OBJECT_ID(N'dbo.BackupRunLogs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.BackupRunLogs(
        Id bigint NOT NULL IDENTITY(1,1) CONSTRAINT PK_BackupRunLogs PRIMARY KEY,
        PlanId int NULL,
        PlanName nvarchar(150) NOT NULL CONSTRAINT DF_BackupRunLogs_PlanName DEFAULT(''),
        ModuleKey nvarchar(50) NOT NULL CONSTRAINT DF_BackupRunLogs_Module DEFAULT('ALL'),
        ModuleName nvarchar(150) NOT NULL CONSTRAINT DF_BackupRunLogs_ModuleName DEFAULT(''),
        [Trigger] nvarchar(20) NOT NULL CONSTRAINT DF_BackupRunLogs_Trigger DEFAULT('Scheduled'),
        TriggeredByUserId int NULL,
        TriggeredByName nvarchar(150) NULL,
        Status nvarchar(20) NOT NULL CONSTRAINT DF_BackupRunLogs_Status DEFAULT('Queued'),
        DatabaseName nvarchar(128) NULL,
        FileName nvarchar(260) NULL,
        FilePath nvarchar(1000) NULL,
        SizeBytes bigint NOT NULL CONSTRAINT DF_BackupRunLogs_Size DEFAULT(0),
        Compression nvarchar(20) NULL,
        DurationMs bigint NOT NULL CONSTRAINT DF_BackupRunLogs_Duration DEFAULT(0),
        LogicalName nvarchar(128) NULL,
        SqlVersion nvarchar(100) NULL,
        SqlEdition nvarchar(100) NULL,
        VerifyPassed bit NULL,
        ErrorText nvarchar(2000) NULL,
        StartedAt datetime2 NULL,
        CompletedAt datetime2 NULL,
        CreatedAt datetime2 NOT NULL CONSTRAINT DF_BackupRunLogs_Created DEFAULT(GETDATE())
    );
    CREATE INDEX IX_BackupRunLogs_Created ON dbo.BackupRunLogs (CreatedAt DESC);
    CREATE INDEX IX_BackupRunLogs_Plan ON dbo.BackupRunLogs (PlanId, CreatedAt DESC);
    CREATE INDEX IX_BackupRunLogs_Status ON dbo.BackupRunLogs (Status);
END");

        return Task.CompletedTask;
    }

    private static async Task EnsureSqliteAsync(AppDbContext db)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
        async Task Exec(string sql)
        {
            try { using var c = conn.CreateCommand(); c.CommandText = sql; await c.ExecuteNonQueryAsync(); }
            catch (Exception ex) { Console.WriteLine($"[DB] BackupPlanSchemaV1 SQLite: {ex.Message}"); }
        }

        await Exec(@"
CREATE TABLE IF NOT EXISTS BackupPlans(
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL DEFAULT '',
    ModuleKey TEXT NOT NULL DEFAULT 'ALL',
    ModuleName TEXT NOT NULL DEFAULT '',
    IsEnabled INTEGER NOT NULL DEFAULT 1,
    Frequency TEXT NOT NULL DEFAULT 'Daily',
    RunTime TEXT NOT NULL DEFAULT '02:00',
    WeekDay INTEGER NOT NULL DEFAULT 0,
    MonthDay INTEGER NOT NULL DEFAULT 1,
    OutputPath TEXT NOT NULL DEFAULT '',
    CompressionMode TEXT NOT NULL DEFAULT 'Server',
    KeepCount INTEGER NOT NULL DEFAULT 14,
    VerifyAfter INTEGER NOT NULL DEFAULT 1,
    LastRunAt TEXT NULL,
    LastRunDate TEXT NULL,
    NextRunAt TEXT NULL,
    LastStatus TEXT NULL,
    LastError TEXT NULL,
    LastFileMb INTEGER NOT NULL DEFAULT 0,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);");

        await Exec(@"
CREATE TABLE IF NOT EXISTS BackupRunLogs(
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    PlanId INTEGER NULL,
    PlanName TEXT NOT NULL DEFAULT '',
    ModuleKey TEXT NOT NULL DEFAULT 'ALL',
    ModuleName TEXT NOT NULL DEFAULT '',
    ""Trigger"" TEXT NOT NULL DEFAULT 'Scheduled',
    TriggeredByUserId INTEGER NULL,
    TriggeredByName TEXT NULL,
    Status TEXT NOT NULL DEFAULT 'Queued',
    DatabaseName TEXT NULL,
    FileName TEXT NULL,
    FilePath TEXT NULL,
    SizeBytes INTEGER NOT NULL DEFAULT 0,
    Compression TEXT NULL,
    DurationMs INTEGER NOT NULL DEFAULT 0,
    LogicalName TEXT NULL,
    SqlVersion TEXT NULL,
    SqlEdition TEXT NULL,
    VerifyPassed INTEGER NULL,
    ErrorText TEXT NULL,
    StartedAt TEXT NULL,
    CompletedAt TEXT NULL,
    CreatedAt TEXT NOT NULL
);");

        await Exec("CREATE INDEX IF NOT EXISTS IX_BackupRunLogs_Created ON BackupRunLogs (CreatedAt);");
    }

    private static void Run(AppDbContext db, string sql)
    {
        try { db.Database.ExecuteSqlRaw(sql); }
        catch (Exception ex) { Console.WriteLine($"[DB] BackupPlanSchemaV1: {ex.Message}"); }
    }
}
