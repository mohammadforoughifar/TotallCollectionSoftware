using System.Data;
using System.Data.Common;
using System.Reflection;
using Inventory.Api.Data;
using Inventory.Api.Services;
using Inventory.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LetterReplyTests;

public static class SqlServerChecks
{
    public static async Task Run(Action<bool, string> check, string artifacts)
    {
        var guard = new NoNetwork(); var capture = new Capture();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=translation-only.invalid;Database=NoConnection;Integrated Security=true;Connect Timeout=1")
            .AddInterceptors(guard, capture).Options);
        var service = new LetterReplyService(db, new Notifications());
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var visible = (IQueryable<LetterReply>)typeof(LetterReplyService).GetMethod("Visible", flags)!.Invoke(service, new object[] { 101, 1 })!;
        var seekDate = new DateTime(2025, 2, 3); long seekId = 300;
        var seek = visible.Where(x => x.CreatedAt == null || x.CreatedAt < seekDate || (x.CreatedAt == seekDate && x.Id < seekId))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(31);
        var projected = (IQueryable<LetterReplyDto>)typeof(LetterReplyService).GetMethod("Project", flags)!.Invoke(service, new object[] { seek, 101, 1 })!;
        var sql = projected.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).ToQueryString();
        await File.WriteAllTextAsync(Path.Combine(artifacts, "sqlserver-history-translation.sql"), "-- EF SQL Server 8.0.1 translation only; never executed.\n" + sql);
        check(sql.Contains("TOP(") && sql.Contains("LEFT JOIN") && sql.Contains("ORDER BY") && sql.Contains("[CreatedAt] IS NULL"), "SQL Server translates bounded chronological seek plus optional parent quote");
        check(System.Text.RegularExpressions.Regex.Matches(sql, "\\[ShowForAll\\]").Count >= 3 && sql.Contains("[AuthorUserId]") && sql.Contains("[AddresseeUserId]"), "SQL Server applies message privacy in both history and parent subqueries");
        check(!sql.Contains("[Users]") && !sql.Contains("[Signature") && !sql.Contains("[RequestKey]"), "SQL Server DTO projection avoids user joins, signatures and request keys");
        check(guard.Opens == 0 && db.Database.GetDbConnection().State == ConnectionState.Closed, "History SQL translation opens no database connection");
        capture.CaptureAccess = true;
        try { await service.GetAccessAsync("outgoing", 201, 10); throw new Exception("Probe must stop before SQL executes"); }
        catch (Captured) { }
        await File.WriteAllTextAsync(Path.Combine(artifacts, "sqlserver-access-translation.sql"), "-- Captured before execution against restricted model only.\n" + capture.AccessSql);
        check(capture.AccessSql.Contains("[SenderUserId]") && capture.AccessSql.Contains("[ReciverUserId]") && capture.AccessSql.Contains("[OutgoingLetterSigners]"), "SQL Server source gate includes actual referrers, recipients and outgoing signers");
        check(!capture.AccessSql.Contains("[Text]") && !capture.AccessSql.Contains("[Description]") && !capture.AccessSql.Contains("[PasswordHash]"), "SQL Server source authorization selects no letter body or sensitive user fields");
        capture.CaptureAccess = false;
        await LetterReplySchemaV1.EnsureAsync(db);
        await File.WriteAllTextAsync(Path.Combine(artifacts, "sqlserver-schema-command.sql"), "-- Captured and suppressed; not a live SQL Server migration test.\n" + capture.SchemaSql);
        check(capture.SchemaSql == LetterReplySchemaV1.SqlServerSql && capture.NonQueries == 1 && capture.Closed, "Provider dispatcher chooses SQL Server upgrade and intercepted execution keeps connection closed");
        check(capture.SchemaSql.Contains("sp_getapplock") && capture.SchemaSql.Contains("BEGIN TRANSACTION") && capture.SchemaSql.Contains("UPDLOCK,HOLDLOCK"), "SQL Server upgrade serializes schema/backfill and uses transaction-safe deduplication");
        check(!capture.SchemaSql.Contains("UPDATE ") && !capture.SchemaSql.Contains("DELETE ") && capture.SchemaSql.Contains("e.DateAnswer") && !capture.SchemaSql.Contains("GETDATE("), "SQL Server backfill is additive and copies only real saved timestamps");
        check(capture.SchemaSql.Contains("nvarchar(max)") && capture.SchemaSql.Contains("ParentReplyId bigint NULL") && capture.SchemaSql.Contains("CreatedAt datetime2 NULL"), "SQL Server DDL retains unbounded legacy text, long IDs and nullable legacy dates");
    }
    private sealed class Captured : Exception { }
    private sealed class NoNetwork : DbConnectionInterceptor
    {
        public int Opens;
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection c, ConnectionEventData e, InterceptionResult result, CancellationToken ct = default)
        { Opens++; return ValueTask.FromResult(InterceptionResult.Suppress()); }
    }
    private sealed class Capture : DbCommandInterceptor
    {
        public bool CaptureAccess, Closed = true;
        public string AccessSql = "", SchemaSql = "";
        public int NonQueries;
        public override DbCommand CommandInitialized(CommandEndEventData e, DbCommand c)
        {
            Closed &= c.Connection?.State == ConnectionState.Closed;
            if (CaptureAccess) { AccessSql = c.CommandText; c.Dispose(); throw new Captured(); }
            return c;
        }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand c, CommandEventData e, InterceptionResult<int> result, CancellationToken ct = default)
        { NonQueries++; SchemaSql = c.CommandText; return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(0)); }
    }
}
