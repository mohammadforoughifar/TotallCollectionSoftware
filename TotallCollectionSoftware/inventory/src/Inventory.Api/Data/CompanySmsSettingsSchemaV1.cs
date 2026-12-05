using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>One independent opt-in per company and module; absent means disabled.</summary>
public static class CompanySmsSettingsSchemaV1
{
    public const string SqlServer = @"
IF OBJECT_ID(N'dbo.SystemCompanies', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.CompanySmsSettings', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[CompanySmsSettings] (
        [CompanyId] int NOT NULL,
        [ModuleKey] nvarchar(80) NOT NULL,
        [Enabled] bit NOT NULL CONSTRAINT [DF_CompanySmsSettings_Enabled] DEFAULT 0,
        [SelfWorkOrderSms] bit NOT NULL CONSTRAINT [DF_CompanySmsSettings_SelfWorkOrderSms] DEFAULT 1,
        [Revision] bigint NOT NULL CONSTRAINT [DF_CompanySmsSettings_Revision] DEFAULT 1,
        [UpdatedAtUtc] datetime2 NOT NULL,
        [UpdatedBy] nvarchar(120) NULL,
        CONSTRAINT [PK_CompanySmsSettings] PRIMARY KEY ([CompanyId], [ModuleKey]),
        CONSTRAINT [FK_CompanySmsSettings_SystemCompanies_CompanyId] FOREIGN KEY ([CompanyId])
            REFERENCES [dbo].[SystemCompanies] ([Id]) ON DELETE CASCADE
    );
END;
IF OBJECT_ID(N'dbo.CompanySmsSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.CompanySmsSettings', N'SelfWorkOrderSms') IS NULL
    ALTER TABLE [dbo].[CompanySmsSettings] ADD [SelfWorkOrderSms] bit NOT NULL CONSTRAINT [DF_CompanySmsSettings_SelfWorkOrderSms] DEFAULT 1;";

    public const string Sqlite = @"
CREATE TABLE IF NOT EXISTS [CompanySmsSettings] (
    [CompanyId] INTEGER NOT NULL,
    [ModuleKey] TEXT NOT NULL,
    [Enabled] INTEGER NOT NULL DEFAULT 0,
    [SelfWorkOrderSms] INTEGER NOT NULL DEFAULT 1,
    [Revision] INTEGER NOT NULL DEFAULT 1,
    [UpdatedAtUtc] TEXT NOT NULL,
    [UpdatedBy] TEXT NULL,
    CONSTRAINT [PK_CompanySmsSettings] PRIMARY KEY ([CompanyId], [ModuleKey]),
    CONSTRAINT [FK_CompanySmsSettings_SystemCompanies_CompanyId] FOREIGN KEY ([CompanyId])
        REFERENCES [SystemCompanies] ([Id]) ON DELETE CASCADE
);";

    public const string SqliteSelfSmsAlter = "ALTER TABLE [CompanySmsSettings] ADD COLUMN [SelfWorkOrderSms] INTEGER NOT NULL DEFAULT 1;";

    public static async Task EnsureAsync(AppDbContext db)
    {
        if (!db.Database.IsSqlite())
        {
            await db.Database.ExecuteSqlRawAsync(SqlServer);
            return;
        }
        await db.Database.ExecuteSqlRawAsync(Sqlite);
        var connection = db.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close) await connection.OpenAsync();
        try
        {
            var found = false;
            await using (var check = connection.CreateCommand())
            {
                check.CommandText = "PRAGMA table_info([CompanySmsSettings]);";
                await using var reader = await check.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    if (string.Equals(reader.GetString(1), "SelfWorkOrderSms", StringComparison.OrdinalIgnoreCase)) found = true;
            }
            if (!found)
            {
                await using var alter = connection.CreateCommand();
                alter.CommandText = SqliteSelfSmsAlter;
                await alter.ExecuteNonQueryAsync();
            }
        }
        finally { if (close) await connection.CloseAsync(); }
    }
}
