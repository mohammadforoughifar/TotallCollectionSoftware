using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Data;

/// <summary>Additive, idempotent reply history. Never clears/rewrites an old answer.</summary>
public static class LetterReplySchemaV1
{
    public static void Configure(ModelBuilder model)
    {
        var e = model.Entity<LetterReply>();
        e.ToTable("LetterReplies");
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedOnAdd();
        e.Property(x => x.Text).IsRequired(); // legacy text must not be truncated
        e.Property(x => x.AuthorName).HasMaxLength(300).IsRequired();
        e.Property(x => x.AddresseeName).HasMaxLength(300).IsRequired();
        e.Property(x => x.RequestKey).HasMaxLength(80).IsRequired();
        e.HasIndex(x => new { x.SourceId, x.CreatedAt, x.Id });
        e.HasIndex(x => new { x.ErjaId, x.Id });
        e.HasIndex(x => new { x.AuthorUserId, x.RequestKey }).IsUnique();
        e.HasOne<LetterSource>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Erja>().WithMany().HasForeignKey(x => x.ErjaId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<LetterReply>().WithMany().HasForeignKey(x => x.ParentReplyId).OnDelete(DeleteBehavior.Restrict);
    }

    public static async Task EnsureAsync(AppDbContext db)
    {
        if (db.Database.IsSqlite()) await db.Database.ExecuteSqlRawAsync(SqliteSql);
        else if (db.Database.ProviderName?.Contains("SqlServer", StringComparison.Ordinal) == true)
            await db.Database.ExecuteSqlRawAsync(SqlServerSql);
        else throw new NotSupportedException("Reply history requires SQLite or SQL Server.");
    }

    public const string SqliteSql = """
CREATE TABLE IF NOT EXISTS LetterReplies (
    Id INTEGER NOT NULL CONSTRAINT PK_LetterReplies PRIMARY KEY AUTOINCREMENT,
    SourceId INTEGER NOT NULL, ErjaId INTEGER NOT NULL, ParentReplyId INTEGER NULL,
    AuthorUserId INTEGER NOT NULL, AddresseeUserId INTEGER NOT NULL,
    AuthorName TEXT NOT NULL, AddresseeName TEXT NOT NULL, Text TEXT NOT NULL,
    ShowForAll INTEGER NOT NULL, TypeTaeed INTEGER NOT NULL, CreatedAt TEXT NULL,
    IsLegacy INTEGER NOT NULL, RequestKey TEXT NOT NULL,
    FOREIGN KEY (SourceId) REFERENCES LetterSources(Id) ON DELETE RESTRICT,
    FOREIGN KEY (ErjaId) REFERENCES Erjas(ErjaId) ON DELETE RESTRICT,
    FOREIGN KEY (ParentReplyId) REFERENCES LetterReplies(Id) ON DELETE RESTRICT
);
CREATE INDEX IF NOT EXISTS IX_LetterReplies_SourceId_CreatedAt_Id ON LetterReplies(SourceId, CreatedAt, Id);
CREATE INDEX IF NOT EXISTS IX_LetterReplies_ErjaId_Id ON LetterReplies(ErjaId, Id);
CREATE UNIQUE INDEX IF NOT EXISTS IX_LetterReplies_AuthorUserId_RequestKey ON LetterReplies(AuthorUserId, RequestKey);
INSERT OR IGNORE INTO LetterReplies
    (SourceId, ErjaId, ParentReplyId, AuthorUserId, AddresseeUserId, AuthorName, AddresseeName,
     Text, ShowForAll, TypeTaeed, CreatedAt, IsLegacy, RequestKey)
SELECT e.SourceId, e.ErjaId, NULL, e.ReciverUserId, e.SenderUserId,
    CASE WHEN trim(coalesce(a.FirstName,'') || ' ' || coalesce(a.LastName,'')) = '' THEN coalesce(a.Username,'')
         ELSE trim(coalesce(a.FirstName,'') || ' ' || coalesce(a.LastName,'')) END,
    CASE WHEN trim(coalesce(b.FirstName,'') || ' ' || coalesce(b.LastName,'')) = '' THEN coalesce(b.Username,'')
         ELSE trim(coalesce(b.FirstName,'') || ' ' || coalesce(b.LastName,'')) END,
    e.Answer, coalesce(e.ShowForAll,0), coalesce(e.TypeTaeed,0), e.DateAnswer, 1, 'legacy:' || e.ErjaId
FROM Erjas e JOIN LetterSources s ON s.Id=e.SourceId
LEFT JOIN Users a ON a.Id=e.ReciverUserId LEFT JOIN Users b ON b.Id=e.SenderUserId
WHERE e.Answer IS NOT NULL AND e.Answer<>''
  AND NOT EXISTS (SELECT 1 FROM LetterReplies r WHERE r.ErjaId=e.ErjaId)
ORDER BY e.DateAnswer, e.ErjaId;
""";

    public const string SqlServerSql = """
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @replySchemaLock int;
EXEC @replySchemaLock = sys.sp_getapplock @Resource=N'Inventory.LetterReplySchemaV1', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=60000;
IF @replySchemaLock < 0 THROW 51000, 'Could not acquire letter reply schema lock.', 1;
IF OBJECT_ID(N'dbo.LetterReplies',N'U') IS NULL
BEGIN
    CREATE TABLE dbo.LetterReplies (
        Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_LetterReplies PRIMARY KEY,
        SourceId int NOT NULL, ErjaId int NOT NULL, ParentReplyId bigint NULL,
        AuthorUserId int NOT NULL, AddresseeUserId int NOT NULL,
        AuthorName nvarchar(300) NOT NULL, AddresseeName nvarchar(300) NOT NULL, Text nvarchar(max) NOT NULL,
        ShowForAll bit NOT NULL, TypeTaeed int NOT NULL, CreatedAt datetime2 NULL,
        IsLegacy bit NOT NULL, RequestKey nvarchar(80) NOT NULL,
        CONSTRAINT FK_LetterReplies_LetterSources FOREIGN KEY(SourceId) REFERENCES dbo.LetterSources(Id),
        CONSTRAINT FK_LetterReplies_Erjas FOREIGN KEY(ErjaId) REFERENCES dbo.Erjas(ErjaId),
        CONSTRAINT FK_LetterReplies_Parent FOREIGN KEY(ParentReplyId) REFERENCES dbo.LetterReplies(Id)
    );
END;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.LetterReplies') AND name=N'IX_LetterReplies_SourceId_CreatedAt_Id')
    CREATE INDEX IX_LetterReplies_SourceId_CreatedAt_Id ON dbo.LetterReplies(SourceId, CreatedAt, Id);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.LetterReplies') AND name=N'IX_LetterReplies_ErjaId_Id')
    CREATE INDEX IX_LetterReplies_ErjaId_Id ON dbo.LetterReplies(ErjaId, Id);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.LetterReplies') AND name=N'IX_LetterReplies_AuthorUserId_RequestKey')
    CREATE UNIQUE INDEX IX_LetterReplies_AuthorUserId_RequestKey ON dbo.LetterReplies(AuthorUserId, RequestKey);
INSERT INTO dbo.LetterReplies
    (SourceId, ErjaId, ParentReplyId, AuthorUserId, AddresseeUserId, AuthorName, AddresseeName,
     Text, ShowForAll, TypeTaeed, CreatedAt, IsLegacy, RequestKey)
SELECT e.SourceId, e.ErjaId, NULL, e.ReciverUserId, e.SenderUserId,
    CASE WHEN LTRIM(RTRIM(ISNULL(a.FirstName,N'')+N' '+ISNULL(a.LastName,N'')))=N'' THEN ISNULL(a.Username,N'')
         ELSE LTRIM(RTRIM(ISNULL(a.FirstName,N'')+N' '+ISNULL(a.LastName,N''))) END,
    CASE WHEN LTRIM(RTRIM(ISNULL(b.FirstName,N'')+N' '+ISNULL(b.LastName,N'')))=N'' THEN ISNULL(b.Username,N'')
         ELSE LTRIM(RTRIM(ISNULL(b.FirstName,N'')+N' '+ISNULL(b.LastName,N''))) END,
    e.Answer, ISNULL(e.ShowForAll,0), ISNULL(e.TypeTaeed,0), e.DateAnswer, 1, N'legacy:'+CONVERT(nvarchar(20),e.ErjaId)
FROM dbo.Erjas e JOIN dbo.LetterSources s ON s.Id=e.SourceId
LEFT JOIN dbo.Users a ON a.Id=e.ReciverUserId LEFT JOIN dbo.Users b ON b.Id=e.SenderUserId
WHERE e.Answer IS NOT NULL AND e.Answer<>N''
  AND NOT EXISTS(SELECT 1 FROM dbo.LetterReplies r WITH(UPDLOCK,HOLDLOCK) WHERE r.ErjaId=e.ErjaId);
COMMIT TRANSACTION;
""";
}
