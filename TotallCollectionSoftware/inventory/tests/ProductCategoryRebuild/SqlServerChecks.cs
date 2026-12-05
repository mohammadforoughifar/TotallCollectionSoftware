using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Inventory.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using IsolationLevel = System.Data.IsolationLevel;

namespace CategoryRebuildTests;

public static class SqlServerChecks
{
    public static async Task Run(Action<bool, string> check, string artifacts)
    {
        await using var wire = new SimulatedSqlConnection();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(wire).Options);
        wire.Result = 7;
        check(await ProductCategoryRebuilder.RebuildAsync(db) == 7, "SQL Server provider path returns the batch's inserted count (simulated transport)");
        var command = wire.Commands.Single();
        check(command.Text.Contains("sp_getapplock") && command.TransactionAttached, "SQL Server batch is executed inside the helper-owned EF transaction");
        check(wire.Transactions.Single() is { Committed: true, RolledBack: false, Disposed: true }, "Successful SQL Server path commits and disposes its transaction");
        check(wire.State == ConnectionState.Closed, "Helper restores a connection it opened itself");
        check(command.Parameters.Count == 1 && command.Parameters.Single().Value is DateTime && command.Text.Contains("@p0"), "SQL Server creation date is a bound parameter, not formatted into command text");
        check(command.Text.Contains("@LockOwner = 'Transaction'") && command.Text.Contains("@LockMode = 'Exclusive'") && command.Text.Contains("@lockResult < 0"),
            "Concurrent startup instances share an exclusive transaction-owned application lock and lock failures are rejected");
        check(command.Text.Contains("sys.columns") && command.Text.Contains("c.collation_name") && command.Text.Contains("c.name = N'Name'") && command.Text.Contains("sys.fn_helpcollations()"),
            "SQL Server comparison uses actual destination-column metadata validated against the engine collation catalog");
        check(command.Text.Contains("@nameCollation IS NULL") && command.Text.Contains("THROW 51002") && !command.Text.Contains("DATABASE_DEFAULT"),
            "Missing collation metadata fails closed instead of guessing the database default");
        var parser = new TSql160Parser(initialQuotedIdentifiers: true);
        var outer = parser.Parse(new StringReader(command.Text), out var errors);
        check(errors.Count == 0, "SQL Server batch passes the SQL Server 2022 T-SQL parser: " + string.Join("; ", errors.Select(e => e.Message)));
        var declaration = new DynamicSqlDeclaration(); outer.Accept(declaration);
        foreach (var collation in new[] { "Latin1_General_100_CI_AS", "Latin1_General_100_CS_AS", "Latin1_General_100_CI_AI", "Persian_100_CI_AI" })
        {
            var dynamic = Evaluate(declaration.Value!, collation);
            parser.Parse(new StringReader(dynamic), out var innerErrors);
            await File.WriteAllTextAsync(Path.Combine(artifacts, "sqlserver-expanded-" + collation + ".sql"), "-- Parser verification only; not live SQL execution.\n" + dynamic);
            check(innerErrors.Count == 0, $"Expanded dynamic SQL parses with destination {collation}: " + string.Join("; ", innerErrors.Select(e => $"{e.Line}:{e.Column} {e.Message}")));
            check(dynamic.Contains("PARTITION BY p.CompanyId, p.Category COLLATE " + collation)
                && dynamic.Contains("c.Name = p.Category COLLATE " + collation),
                $"{collation}: candidate de-duplication and existence use the same target collation and owner");
        }
        var sample = Evaluate(declaration.Value!, "Latin1_General_100_CI_AS");
        check(sample.Contains("UPDLOCK, HOLDLOCK") && sample.Contains("c.CompanyId = p.CompanyId"), "Target absence check holds owner/name key ranges through commit, including non-cooperating category inserts");
        check(sample.Contains("ROW_NUMBER()") && sample.Contains("ORDER BY p.Id") && sample.Contains("p.rn = 1"), "Incoming destination-equivalent names choose the earliest product's original spelling deterministically");
        check(sample.Contains("p.CompanyId > 0") && sample.Contains("LEN(p.Category) > 0") && sample.Contains("SELECT p.CompanyId, p.Category, NULL, NULL, 1, @createdAt"),
            "SQL Server insert copies explicit owner/name and omits unowned or empty names without normalization");
        check(!System.Text.RegularExpressions.Regex.IsMatch(sample, @"\b(UPDATE|DELETE|DROP|ALTER|MERGE)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            "Rebuild SQL contains inserts only: no existing row/index/schema/link changes");
        check(sample.Contains("SET @inserted = @@ROWCOUNT;") && command.Text.Contains("@inserted = @inserted OUTPUT") && command.Text.Contains("SELECT @inserted AS [Value]"),
            "Inserted count is captured immediately inside the dynamic batch and returned explicitly");
        wire.Result = 0;
        check(await ProductCategoryRebuilder.RebuildAsync(db) == 0 && wire.Transactions.Count == 2 && wire.Transactions.All(t => t.Committed), "No-op SQL Server result still completes and releases its transaction");
        wire.Failure = new InvalidOperationException("Simulated lock/SQL failure");
        await Expect.Throws<InvalidOperationException>(() => ProductCategoryRebuilder.RebuildAsync(db));
        check(wire.Transactions.Last() is { Committed: false, RolledBack: true, Disposed: true } && db.Database.CurrentTransaction == null,
            "SQL Server error propagates while the helper rolls back/disposes; no duplicate-error swallowing");
        wire.Failure = new OperationCanceledException("Simulated command cancellation");
        await Expect.Throws<OperationCanceledException>(() => ProductCategoryRebuilder.RebuildAsync(db));
        check(wire.Transactions.Last() is { Committed: false, RolledBack: true } && wire.State == ConnectionState.Closed, "SQL Server cancellation unwinds the helper transaction and connection");
        await using var openWire = new SimulatedSqlConnection { Result = 2 };
        await openWire.OpenAsync();
        await using var openDb = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(openWire).Options);
        check(await ProductCategoryRebuilder.RebuildAsync(openDb) == 2 && openWire.State == ConnectionState.Open,
            "SQL Server success preserves a caller-open connection while releasing its transaction");
        openWire.Failure = new InvalidOperationException("Simulated SQL error on caller-open connection");
        await Expect.Throws<InvalidOperationException>(() => ProductCategoryRebuilder.RebuildAsync(openDb));
        check(openWire.State == ConnectionState.Open && openWire.Transactions.Last() is { RolledBack: true, Disposed: true }
            && openDb.Database.CurrentTransaction == null, "SQL Server failure rolls back/releases transaction without closing a caller-open connection");
        await File.WriteAllTextAsync(Path.Combine(artifacts, "sqlserver-provider-command.sql"), "-- Real EF SQL Server provider command; transport simulated, never executed on SQL Server.\n" + command.Text);
    }
    private sealed class DynamicSqlDeclaration : TSqlFragmentVisitor
    {
        public ScalarExpression? Value;
        public override void ExplicitVisit(DeclareVariableElement node)
        { if (node.VariableName.Value == "@sql") Value = node.Value; base.ExplicitVisit(node); }
    }
    // Evaluate the actual parsed string expression, not a separately copied query.
    private static string Evaluate(ScalarExpression value, string collation) => value switch
    {
        StringLiteral s => s.Value,
        BinaryExpression b when b.BinaryExpressionType == BinaryExpressionType.Add => Evaluate(b.FirstExpression, collation) + Evaluate(b.SecondExpression, collation),
        ParenthesisExpression p => Evaluate(p.Expression, collation),
        VariableReference { Name: "@nameCollation" } => collation,
        _ => throw new InvalidOperationException("Unrecognized dynamic SQL expression: " + value?.GetType().Name)
    };
}

internal sealed record ParameterCapture(string Name, DbType Type, object? Value);
internal sealed record CommandCapture(string Text, bool TransactionAttached, List<ParameterCapture> Parameters);

// ADO transport double for the actual EF SQL Server provider. It never opens a
// socket, interprets T-SQL, or proves server locking/collation/runtime semantics.
internal sealed class SimulatedSqlConnection : DbConnection
{
    private ConnectionState state;
    [AllowNull] public override string ConnectionString { get; set; } = "Server=simulated.invalid;Database=Fixture;Integrated Security=true";
    public override string Database => "Fixture";
    public override string DataSource => "simulated.invalid";
    public override string ServerVersion => "16.0.1000.0";
    public override ConnectionState State => state;
    public List<CommandCapture> Commands { get; } = new();
    public List<SimulatedTransaction> Transactions { get; } = new();
    public int Result { get; set; }
    public Exception? Failure { get; set; }
    public override void ChangeDatabase(string name) => throw new NotSupportedException();
    public override void Open() => state = ConnectionState.Open;
    public override void Close() => state = ConnectionState.Closed;
    public override Task OpenAsync(CancellationToken ct) { ct.ThrowIfCancellationRequested(); Open(); return Task.CompletedTask; }
    protected override DbTransaction BeginDbTransaction(IsolationLevel level)
    { var t = new SimulatedTransaction(this, level); Transactions.Add(t); return t; }
    protected override DbCommand CreateDbCommand() => new SimulatedCommand(this);
    internal DbDataReader Execute(SimulatedCommand c)
    {
        Commands.Add(new(c.CommandText, c.Transaction != null, c.Parameters.Cast<DbParameter>().Select(p => new ParameterCapture(p.ParameterName, p.DbType, p.Value)).ToList()));
        if (Failure != null) throw Failure;
        var table = new DataTable(); table.Columns.Add("Value", typeof(int)); table.Rows.Add(Result); return table.CreateDataReader();
    }
}
internal sealed class SimulatedTransaction(SimulatedSqlConnection connection, IsolationLevel isolation) : DbTransaction
{
    public bool Committed, RolledBack, Disposed;
    public override IsolationLevel IsolationLevel => isolation;
    protected override DbConnection DbConnection => connection;
    public override void Commit() => Committed = true;
    public override void Rollback() => RolledBack = true;
    protected override void Dispose(bool disposing)
    { Disposed = true; if (!Committed && !RolledBack) Rollback(); base.Dispose(disposing); }
}
internal sealed class SimulatedCommand(SimulatedSqlConnection connection) : DbCommand
{
    private readonly SqlCommand parameters = new();
    [AllowNull] public override string CommandText { get; set; } = "";
    public override int CommandTimeout { get; set; } = 30;
    public override CommandType CommandType { get; set; } = CommandType.Text;
    public override bool DesignTimeVisible { get; set; }
    public override UpdateRowSource UpdatedRowSource { get; set; }
    protected override DbConnection? DbConnection { get; set; } = connection;
    protected override DbTransaction? DbTransaction { get; set; }
    protected override DbParameterCollection DbParameterCollection => parameters.Parameters;
    public override void Cancel() { }
    public override void Prepare() { }
    public override int ExecuteNonQuery() => throw new InvalidOperationException("Unexpected nonquery");
    public override object? ExecuteScalar() => throw new InvalidOperationException("Unexpected scalar command");
    protected override DbParameter CreateDbParameter() => new SqlParameter();
    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => connection.Execute(this);
    protected override Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken ct)
    { ct.ThrowIfCancellationRequested(); return Task.FromResult(connection.Execute(this)); }
    protected override void Dispose(bool disposing) { parameters.Dispose(); base.Dispose(disposing); }
}
