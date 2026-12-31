using System.Data.Common;
using System.Text.RegularExpressions;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What one call cost the database: the statements it sent, the rows the
/// database handed back to it, and the rows Postgres read to answer, table by
/// table. Counts, never times - the same on every run.
///
/// <para>Two pieces make it. <see cref="ReadCounter"/> is an Entity Framework
/// command interceptor and sees what the application sees. The third number is
/// Postgres's own, taken from the measuring connection's own counters
/// (<c>pg_stat_xact_user_tables</c>) before and after, and is the only one that
/// notices a scan whose rows never reach the application because a
/// <c>WHERE</c> threw them away.</para>
///
/// <para>No production code changes for any of it. A test measures a call by
/// giving the context <see cref="Options"/>, then <see cref="MeasureAsync"/>.</para>
/// </summary>
internal sealed class ReadCounter : DbCommandInterceptor
{
    /// <summary>
    /// The top-level <c>FROM</c> of a statement that reads <c>Issues</c> as its
    /// source. EF writes a nested select's <c>FROM</c> indented, so anchoring to
    /// the start of a line leaves out an <c>EXISTS</c> over <c>Issues</c>
    /// inside a statement that reads something else.
    /// </summary>
    private static readonly Regex IssuesSource = new(
        $@"^FROM ""?{HatchContext.Schema}""?\.""?Issues""? AS", RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex FirstTable = new(
        @"FROM ""?[^"".\s]+""?\.""?(?<table>[^""\s]+?)""? AS", RegexOptions.Compiled);

    private readonly List<Statement> statements = [];
    private bool counting = true;

    /// <summary>One command: its text, how many rows it returned, and the longest array-valued parameter it sent.</summary>
    public sealed class Statement(string sql)
    {
        public string Sql { get; } = sql;
        public long Rows { get; set; }

        /// <summary>
        /// The length of the longest collection-valued parameter this statement
        /// sent, or zero when none of its parameters are a collection - how a
        /// test tells an id list sent as a filter from one sent as a scope.
        /// </summary>
        public int MaxArrayParameter { get; set; }

        /// <summary>Whether <c>Issues</c> is the table this statement reads from.</summary>
        public bool LoadsIssues => IssuesSource.IsMatch(Sql);

        /// <summary>The first table the statement reads, or <c>-</c> when it names none.</summary>
        public string Table => FirstTable.Match(Sql) is { Success: true } m ? m.Groups["table"].Value : "-";
    }

    /// <summary>What a call cost.</summary>
    public sealed record Cost(
        int Statements, int IssueLoads, long Rows, long RowsOutsideIssueLoads, IReadOnlyDictionary<string, long> RowsRead)
    {
        /// <summary>The rows Postgres read, as one string a literal can hold: <c>Table=n;Table=n</c>, by name, empty tables left out.</summary>
        public string Read => string.Join(';', RowsRead.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => $"{r.Key}={r.Value}"));

        /// <summary>
        /// The tables Postgres read more of than <paramref name="ceiling"/> allows, one line each. The ceiling is
        /// written as <see cref="Read"/> is, <c>Table=n;Table=n</c>: a table read above its figure is listed, and so
        /// is one the ceiling does not name. Nothing is listed when every table is at or under its figure.
        /// </summary>
        public IReadOnlyList<string> Over(string ceiling)
        {
            var allowed = ceiling
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part => part.Split('='))
                .ToDictionary(p => p[0], p => long.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture));

            return RowsRead
                .OrderBy(r => r.Key, StringComparer.Ordinal)
                .Where(r => !allowed.TryGetValue(r.Key, out var most) || r.Value > most)
                .Select(r => allowed.TryGetValue(r.Key, out var most)
                    ? $"{r.Key}: {r.Value} rows read, over {most}"
                    : $"{r.Key}: {r.Value} rows read, and the ceiling names no such table")
                .ToList();
        }
    }

    /// <summary>A measured call: its cost, and the statements behind it.</summary>
    public sealed record Measured(Cost Cost, IReadOnlyList<Statement> Statements);

    public IReadOnlyList<Statement> Statements
    {
        get { lock (statements) return [.. statements]; }
    }

    /// <summary>
    /// The options for a context whose every command this counter sees, and
    /// <paramref name="more"/> beside it: a test that counts through the
    /// application's own interceptor as well passes it here.
    /// </summary>
    public DbContextOptions<HatchContext> Options(string connectionString, params IInterceptor[] more) =>
        new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).AddInterceptors([this, .. more]).Options;

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Note(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
    {
        Note(command);
        return new(result);
    }

    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Note(command);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken ct = default)
    {
        Note(command);
        return new(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Note(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    {
        Note(command);
        return new(result);
    }

    /// <summary>The reader is done: the rows it returned are the calls to <see cref="DataReaderClosingEventData.ReadCount"/> that found one.</summary>
    public override InterceptionResult DataReaderClosing(
        DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
    {
        Closed(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult> DataReaderClosingAsync(
        DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
    {
        Closed(command, eventData);
        return new(result);
    }

    private void Closed(DbCommand command, DataReaderClosingEventData eventData)
    {
        if (Owner(command) is not { } seen) return;

        // ReadCount is the calls to Read, and a reader read to the end ends on
        // the call that returned false. A reader left on a row was closed
        // early, and every call it made returned true.
        // With StatementCounter on the same context the reader is its row-counting
        // wrapper, so look through it to the driver's own.
        var reader = eventData.DataReader is RowCountingReader wrapper ? wrapper.Inner : eventData.DataReader;
        var readToTheEnd = eventData.ReadCount > 0 && reader is NpgsqlDataReader { IsOnRow: false };
        seen.Rows = eventData.ReadCount - (readToTheEnd ? 1 : 0);
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<DbCommand, Statement> owners = new();

    private Statement? Owner(DbCommand command) => owners.TryGetValue(command, out var s) ? s : null;

    private void Note(DbCommand command)
    {
        if (!counting) return;

        var statement = new Statement(command.CommandText) { MaxArrayParameter = MaxArrayParameterOf(command) };
        owners.AddOrUpdate(command, statement);
        lock (statements) statements.Add(statement);
    }

    /// <summary>The longest collection-valued parameter a command carries, or zero when it carries none.</summary>
    private static int MaxArrayParameterOf(DbCommand command)
    {
        var max = 0;

        foreach (DbParameter parameter in command.Parameters)
            if (parameter.Value is System.Collections.ICollection collection)
                max = Math.Max(max, collection.Count);

        return max;
    }

    /// <summary>Forgets what was counted, and starts counting.</summary>
    public void Reset()
    {
        lock (statements) statements.Clear();
        counting = true;
    }

    /// <summary>Stops counting, so nothing sent after the call is counted as part of it.</summary>
    public void Stop() => counting = false;

    // ---- Rows Postgres read ----

    /// <summary>
    /// Runs <paramref name="call"/> on a fresh context, on one connection and
    /// inside one transaction, and says what it cost.
    ///
    /// <para>The rows are the measuring connection's own. Postgres counts the
    /// rows a connection reads in that connection's backend, and adds them to
    /// the database-wide <c>pg_stat_user_tables</c> later: when the backend is
    /// idle outside a transaction, and at most once a second, so a read can be
    /// seconds old by the time it is published. The database-wide view
    /// therefore moves during a call by whatever any other connection read
    /// earlier and had not yet published, and a call measured there was charged
    /// for it (HA-3098: a scan of three projects, in a database holding nothing
    /// else, came out as 5,502 rows of <c>IssueEvents</c> that an earlier test
    /// had read).</para>
    ///
    /// <para><c>pg_stat_xact_user_tables</c> is the same counts before they are
    /// published, and so this backend's alone. Nothing is published while a
    /// transaction is open, so inside one the view moves only by what this
    /// connection reads. It is read at the start of the transaction and again
    /// after the call, and the difference is the call's. The first reading is
    /// needed because the view does not start at zero: a pooled connection
    /// brings whatever it has read and not yet published into its next
    /// transaction.</para>
    ///
    /// <para>Parallel query is switched off for the transaction
    /// (<c>max_parallel_workers_per_gather</c>). A parallel worker is a backend
    /// of its own and counts what it reads there, so with workers the view
    /// would hold only the part of a scan this backend happened to read.</para>
    ///
    /// <para>No sleeps, and nothing is told to publish. The setting and both
    /// readings are raw commands, which the interceptor never sees, and they
    /// read the catalog alone. <c>BEGIN</c> and <c>COMMIT</c> are not commands
    /// and are not counted. The transaction is committed, so a call that writes
    /// keeps what it wrote. A call that begins a transaction of its own cannot
    /// be measured: Entity Framework refuses a second one on the connection.</para>
    /// </summary>
    public static async Task<Measured> MeasureAsync(
        string connectionString, Func<HatchContext, Task> call, params IInterceptor[] more)
    {
        var counter = new ReadCounter();
        await using var db = new HatchContext(counter.Options(connectionString, more));
        await db.Database.OpenConnectionAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();

        await using (var serial = Raw(db, transaction, "SET LOCAL max_parallel_workers_per_gather = 0"))
            await serial.ExecuteNonQueryAsync();

        var before = await ReadOwnAsync(db, transaction);

        counter.Reset();
        await call(db);
        counter.Stop();

        var after = await ReadOwnAsync(db, transaction);
        await transaction.CommitAsync();

        var statements = counter.Statements;
        var read = after
            .Select(a => (Table: a.Key, Rows: a.Value - before.GetValueOrDefault(a.Key)))
            .Where(r => r.Rows != 0)
            .ToDictionary(r => r.Table, r => r.Rows);

        var issues = statements.Where(s => s.LoadsIssues).ToList();
        return new Measured(
            new Cost(
                statements.Count, issues.Count, statements.Sum(s => s.Rows),
                statements.Where(s => !s.LoadsIssues).Sum(s => s.Rows), read),
            statements);
    }

    /// <summary>
    /// Rows the context's connection has read per table and not yet published:
    /// sequential rows plus index-fetched rows, the two ways Postgres reads a
    /// row for a query. The index-fetched number is a sum over the table's
    /// indexes, and is null for a table that has none.
    /// </summary>
    private static async Task<Dictionary<string, long>> ReadOwnAsync(HatchContext db, IDbContextTransaction transaction)
    {
        await using var command = Raw(
            db, transaction,
            "SELECT relname, COALESCE(seq_tup_read, 0) + COALESCE(idx_tup_fetch, 0) FROM pg_stat_xact_user_tables");

        var rows = new Dictionary<string, long>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) rows[reader.GetString(0)] = reader.GetInt64(1);
        return rows;
    }

    /// <summary>A command on the measured connection, inside its transaction, that Entity Framework does not send and the interceptor does not see.</summary>
    private static DbCommand Raw(HatchContext db, IDbContextTransaction transaction, string sql)
    {
        var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = sql;
        return command;
    }
}
