using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Who asked for a dispatch scan. A closed list: the constructor is internal,
/// so a call site cannot invent a name, and <see cref="Dispatch.ScanAsync"/>
/// takes one as its first argument, so leaving it out does not compile. The
/// name is lowercase kebab, because it becomes a metric tag and a word in the
/// log line (docs: troubleshooting, "A busy database").
/// </summary>
public sealed record ScanCaller
{
    internal ScanCaller(string name) => Name = name;

    public string Name { get; }

    /// <summary><c>GET /api/work/next</c>, and the named dispatch it shares a controller with.</summary>
    public static readonly ScanCaller Next = new("next");

    /// <summary><c>GET /api/work/queue</c>, and the takers it asks for.</summary>
    public static readonly ScanCaller Queue = new("queue");

    /// <summary>The attention page: deadlocks, runner-less work, and rows held at a project line.</summary>
    public static readonly ScanCaller Attention = new("attention");

    /// <summary>A heartbeat that asks whether its claim should yield to emergency work.</summary>
    public static readonly ScanCaller ClaimHeartbeat = new("claim-heartbeat");

    /// <summary>The goose's sweep, on its own timer.</summary>
    public static readonly ScanCaller Goose = new("goose");

    /// <summary><c>GET /api/trains</c>: one board-wide scan for the sentences of the tickets in review.</summary>
    public static readonly ScanCaller Trains = new("trains");

    /// <summary>Every caller a scan may name outside tests, for the docs check to read.</summary>
    public static IReadOnlyList<ScanCaller> All { get; } = [Next, Queue, Attention, ClaimHeartbeat, Goose, Trains];

    public override string ToString() => Name;
}

/// <summary>
/// The scans and statements one request, or one goose sweep, made. Begun by
/// <see cref="ScanTallyMiddleware"/> or the sweep; read by the log line, and by
/// a test through <see cref="Current"/>. Thread-safe: a request's reads may
/// overlap.
/// </summary>
public sealed class ScanTally
{
    private static readonly AsyncLocal<ScanTally?> CurrentTally = new();

    private readonly object gate = new();
    private readonly SortedDictionary<string, int> byCaller = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, int> loadsByCaller = new(StringComparer.Ordinal);
    private readonly long began = Stopwatch.GetTimestamp();
    private long statements;
    private long dbTicks;
    private long connectionWaitTicks;
    private long rowsRead;
    private int scans;
    private int loads;
    private int treeBuilds;
    private long scanTicks;

    private ScanTally(string route) => Route = route;

    /// <summary>The tally of the request or sweep this code is running inside, or null.</summary>
    public static ScanTally? Current => CurrentTally.Value;

    /// <summary>The route pattern of the request, or the sweep's own name.</summary>
    public string Route { get; }

    /// <summary>Every command sent in the request, whether a scan sent it or not.</summary>
    public long Statements => Interlocked.Read(ref statements);

    /// <summary>
    /// Ticks (<see cref="Stopwatch.Frequency"/> a second) every command spent in
    /// the database: from sent until its reader was disposed, so rows read after
    /// the first byte count. A sum over every command, so statements that ran at
    /// once can add up to more than the request took.
    /// </summary>
    public long DbTicks => Interlocked.Read(ref dbTicks);

    /// <summary>Ticks every connection open took: a wait for a free pooled connection, or the opening of a new one.</summary>
    public long ConnectionWaitTicks => Interlocked.Read(ref connectionWaitTicks);

    /// <summary>
    /// Rows read from the database through Hatch's own contexts, counted as each
    /// <c>Read</c> returns a row. Live: a row is on the tally the moment it is
    /// read, while its reader is still open, so a request that dies part-way
    /// shows what it read before it stopped.
    /// </summary>
    public long RowsRead => Interlocked.Read(ref rowsRead);

    public int Scans { get { lock (gate) return scans; } }

    /// <summary>Loads read by <see cref="Dispatch.LoadAsync"/> or by a plain scan reading its own, each counted once however many folds it shares with.</summary>
    public int Loads { get { lock (gate) return loads; } }

    public int TreeBuilds { get { lock (gate) return treeBuilds; } }

    /// <summary>Scans started by each caller, nested ones included.</summary>
    public IReadOnlyDictionary<string, int> ByCaller { get { lock (gate) return new Dictionary<string, int>(byCaller); } }

    /// <summary>Loads read by each caller.</summary>
    public IReadOnlyDictionary<string, int> LoadsByCaller { get { lock (gate) return new Dictionary<string, int>(loadsByCaller); } }

    /// <summary>True once a scan ran or a priority tree was built: the only requests worth a log line.</summary>
    public bool Ran { get { lock (gate) return scans > 0 || treeBuilds > 0; } }

    /// <summary>Starts a tally for the code that follows, until the result is disposed.</summary>
    public static Scope Begin(string route)
    {
        var tally = new ScanTally(route);
        var previous = CurrentTally.Value;
        CurrentTally.Value = tally;
        return new Scope(tally, previous);
    }

    internal void CountStatement() => Interlocked.Increment(ref statements);

    internal void AddDb(long ticks) => Interlocked.Add(ref dbTicks, ticks);

    internal void CountRow() => Interlocked.Increment(ref rowsRead);

    internal void AddRows(long rows) => Interlocked.Add(ref rowsRead, rows);

    internal void AddConnectionWait(long ticks) => Interlocked.Add(ref connectionWaitTicks, ticks);

    internal void RecordScan(ScanCaller caller, bool outermost, long elapsedTicks)
    {
        lock (gate)
        {
            scans++;
            byCaller[caller.Name] = byCaller.GetValueOrDefault(caller.Name) + 1;

            // Outermost only: a scan that starts peer scans is already timing
            // them, so adding theirs again would count the same time twice.
            if (outermost) scanTicks += elapsedTicks;
        }
    }

    internal void RecordLoad(ScanCaller caller)
    {
        lock (gate)
        {
            loads++;
            loadsByCaller[caller.Name] = loadsByCaller.GetValueOrDefault(caller.Name) + 1;
        }
    }

    internal void RecordTreeBuild()
    {
        lock (gate) treeBuilds++;
    }

    /// <summary>Writes the one line, when a scan ran or a tree was built. Returns whether it wrote.</summary>
    public bool Log(ILogger logger)
    {
        if (!Ran) return false;

        int scanCount, loadCount, builds;
        long scanMs;
        string callers, loadCallers;
        lock (gate)
        {
            scanCount = scans;
            loadCount = loads;
            builds = treeBuilds;
            scanMs = (long)Stopwatch.GetElapsedTime(0, scanTicks).TotalMilliseconds;
            callers = string.Join(' ', byCaller.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}={p.Value}")));
            loadCallers = string.Join(' ', loadsByCaller.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}={p.Value}")));
        }

        var requestMs = (long)Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        logger.LogInformation(
            "Dispatch reads on {Route}: {Scans} scans, {Loads} loads, {TreeBuilds} tree builds, {Statements} statements, {ScanMs} ms in scans, {RequestMs} ms in all, by caller {Callers}, loads by caller {LoadCallers}",
            Route, scanCount, loadCount, builds, Statements, scanMs, requestMs, callers.Length == 0 ? "none" : callers, loadCallers.Length == 0 ? "none" : loadCallers);
        return true;
    }

    /// <summary>Puts the previous tally back when disposed.</summary>
    public readonly struct Scope(ScanTally tally, ScanTally? previous) : IDisposable
    {
        public ScanTally Tally { get; } = tally;

        public void Dispose() => CurrentTally.Value = previous;
    }
}

/// <summary>
/// One scan in flight, so the statements it sends are counted against it and
/// not its parent. A scan that has to judge a deferral runs a scan per live
/// peer from inside itself; each of those has a frame of its own, and the
/// parent's count leaves them out.
/// </summary>
internal sealed class ScanFrame
{
    private static readonly AsyncLocal<ScanFrame?> CurrentFrame = new();

    private long statements;

    private ScanFrame(ScanCaller caller, ScanFrame? parent)
    {
        Caller = caller;
        Parent = parent;
    }

    public static ScanFrame? Current => CurrentFrame.Value;

    public ScanCaller Caller { get; }

    public ScanFrame? Parent { get; }

    public long Statements => Interlocked.Read(ref statements);

    public static ScanFrame Push(ScanCaller caller)
    {
        var frame = new ScanFrame(caller, CurrentFrame.Value);
        CurrentFrame.Value = frame;
        return frame;
    }

    public void Pop() => CurrentFrame.Value = Parent;

    public void CountStatement() => Interlocked.Increment(ref statements);
}

/// <summary>
/// What an exporter reads: <c>dotnet-counters monitor --counters Hatch.Dispatch</c>,
/// or any OpenTelemetry meter listener. Nothing here exports anything by itself;
/// <see cref="Hatch.Api.Common.MetricsExport"/> sends it to a collector when
/// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set.
/// </summary>
public static class ScanMetrics
{
    public const string MeterName = "Hatch.Dispatch";

    private static readonly Meter Source = new(MeterName);

    private static readonly Counter<long> Scans = Source.CreateCounter<long>(
        "hatch.dispatch.scans", "{scan}", "Dispatch scans started, by the caller that asked for them.");

    private static readonly Counter<long> Loads = Source.CreateCounter<long>(
        "hatch.dispatch.loads", "{load}", "Dispatch loads read, by the caller that asked for them - one per request or sweep, however many scans fold it.");

    private static readonly Histogram<double> Duration = Source.CreateHistogram<double>(
        "hatch.dispatch.scan.duration", "ms", "How long a scan took, peer scans it ran included.");

    private static readonly Histogram<int> Candidates = Source.CreateHistogram<int>(
        "hatch.dispatch.scan.candidates", "{row}", "Rows a scan judged.");

    private static readonly Histogram<long> Statements = Source.CreateHistogram<long>(
        "hatch.dispatch.scan.statements", "{statement}", "Commands a scan sent, not counting the scans it ran.");

    private static readonly Counter<long> TreeBuilds = Source.CreateCounter<long>(
        "hatch.dispatch.tree_builds", "{build}", "Priority trees built, by the scan or the route that built one.");

    internal static void ScanFinished(ScanCaller caller, double milliseconds, int candidates, long statements)
    {
        var tag = new KeyValuePair<string, object?>("caller", caller.Name);
        Scans.Add(1, tag);
        Duration.Record(milliseconds, tag);
        Candidates.Record(candidates, tag);
        Statements.Record(statements, tag);
    }

    internal static void LoadFinished(ScanCaller caller) =>
        Loads.Add(1, new KeyValuePair<string, object?>("caller", caller.Name));

    internal static void TreeBuilt(string caller) =>
        TreeBuilds.Add(1, new KeyValuePair<string, object?>("caller", caller));
}

/// <summary>
/// Counts the commands a context sends while a <see cref="ScanTally"/> is
/// begun. It only counts: the command, its result and the SQL are returned as
/// they came, so no statement is added or changed. With no tally current it
/// does nothing.
/// </summary>
public sealed class StatementCounter : DbCommandInterceptor
{
    public static StatementCounter Instance { get; } = new();

    private static void Count()
    {
        ScanTally.Current?.CountStatement();
        ScanFrame.Current?.CountStatement();
    }

    // EF reports a TimeSpan; the tally keeps Stopwatch ticks, as the request
    // table does, so convert once.
    private static void AddDb(TimeSpan duration) =>
        ScanTally.Current?.AddDb(ToStopwatchTicks(duration));

    internal static long ToStopwatchTicks(TimeSpan duration) =>
        (long)(duration.Ticks * ((double)Stopwatch.Frequency / TimeSpan.TicksPerSecond));

    public override DbDataReader ReaderExecuted(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    {
        AddDb(eventData.Duration);
        return Counting(eventData, result);
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        AddDb(eventData.Duration);
        return ValueTask.FromResult(Counting(eventData, result));
    }

    // The wrapper is handed the tally now, not asked for it on each read: a
    // read on another async flow still lands on the request that sent the command.
    // A save is left alone: the Npgsql provider casts the reader it is given to
    // NpgsqlDataReader to read back generated values, and a wrapper breaks that.
    // Rows read back by a save are not counted.
    private static DbDataReader Counting(CommandExecutedEventData eventData, DbDataReader result) =>
        eventData.CommandSource != CommandSource.SaveChanges && ScanTally.Current is { } tally
            ? new RowCountingReader(result, tally)
            : result;

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        AddDb(eventData.Duration);
        return result;
    }

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        AddDb(eventData.Duration);
        return ValueTask.FromResult(result);
    }

    public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData eventData, object? result)
    {
        AddDb(eventData.Duration);
        return result;
    }

    public override ValueTask<object?> ScalarExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, object? result, CancellationToken cancellationToken = default)
    {
        AddDb(eventData.Duration);
        return ValueTask.FromResult(result);
    }

    public override void CommandFailed(DbCommand command, CommandErrorEventData eventData) =>
        AddDb(eventData.Duration);

    public override Task CommandFailedAsync(
        DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        AddDb(eventData.Duration);
        return Task.CompletedTask;
    }

    public override InterceptionResult DataReaderDisposing(
        DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
    {
        AddDb(eventData.Duration);
        return result;
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Count();
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Count();
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Count();
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Count();
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Count();
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Count();
        return ValueTask.FromResult(result);
    }
}

/// <summary>
/// A reader that adds one to its <see cref="ScanTally"/> for each row
/// <c>Read</c> returns, and forwards everything else to the reader it wraps. The
/// count is made as the rows are read and not when the reader closes, because a
/// request that is cancelled or throws part-way may never close it before the
/// request table is written.
/// </summary>
internal sealed class RowCountingReader(DbDataReader inner, ScanTally tally) : DbDataReader, IDbColumnSchemaGenerator
{
    /// <summary>The driver's own reader, for a test to look through the wrapper.</summary>
    public DbDataReader Inner { get; } = inner;

    public override bool Read()
    {
        var row = Inner.Read();
        if (row) tally.CountRow();
        return row;
    }

    public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        var row = await Inner.ReadAsync(cancellationToken);
        if (row) tally.CountRow();
        return row;
    }

    public override object this[int ordinal] => Inner[ordinal];

    public override object this[string name] => Inner[name];

    public override int Depth => Inner.Depth;

    public override int FieldCount => Inner.FieldCount;

    public override bool HasRows => Inner.HasRows;

    public override bool IsClosed => Inner.IsClosed;

    public override int RecordsAffected => Inner.RecordsAffected;

    public override int VisibleFieldCount => Inner.VisibleFieldCount;

    public override bool GetBoolean(int ordinal) => Inner.GetBoolean(ordinal);

    public override byte GetByte(int ordinal) => Inner.GetByte(ordinal);

    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) =>
        Inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);

    public override char GetChar(int ordinal) => Inner.GetChar(ordinal);

    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) =>
        Inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);

    public override string GetDataTypeName(int ordinal) => Inner.GetDataTypeName(ordinal);

    public override DateTime GetDateTime(int ordinal) => Inner.GetDateTime(ordinal);

    public override decimal GetDecimal(int ordinal) => Inner.GetDecimal(ordinal);

    public override double GetDouble(int ordinal) => Inner.GetDouble(ordinal);

    public override IEnumerator GetEnumerator() => ((IEnumerable)Inner).GetEnumerator();

    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties)]
    public override Type GetFieldType(int ordinal) => Inner.GetFieldType(ordinal);

    public override T GetFieldValue<T>(int ordinal) => Inner.GetFieldValue<T>(ordinal);

    public override Task<T> GetFieldValueAsync<T>(int ordinal, CancellationToken cancellationToken) =>
        Inner.GetFieldValueAsync<T>(ordinal, cancellationToken);

    public override float GetFloat(int ordinal) => Inner.GetFloat(ordinal);

    public override Guid GetGuid(int ordinal) => Inner.GetGuid(ordinal);

    public override short GetInt16(int ordinal) => Inner.GetInt16(ordinal);

    public override int GetInt32(int ordinal) => Inner.GetInt32(ordinal);

    public override long GetInt64(int ordinal) => Inner.GetInt64(ordinal);

    public override string GetName(int ordinal) => Inner.GetName(ordinal);

    public override int GetOrdinal(string name) => Inner.GetOrdinal(name);

    public override Type GetProviderSpecificFieldType(int ordinal) => Inner.GetProviderSpecificFieldType(ordinal);

    public override object GetProviderSpecificValue(int ordinal) => Inner.GetProviderSpecificValue(ordinal);

    public override int GetProviderSpecificValues(object[] values) => Inner.GetProviderSpecificValues(values);

    public override DataTable? GetSchemaTable() => Inner.GetSchemaTable();

    public override Stream GetStream(int ordinal) => Inner.GetStream(ordinal);

    public override string GetString(int ordinal) => Inner.GetString(ordinal);

    public override TextReader GetTextReader(int ordinal) => Inner.GetTextReader(ordinal);

    public override object GetValue(int ordinal) => Inner.GetValue(ordinal);

    public override int GetValues(object[] values) => Inner.GetValues(values);

    public override bool IsDBNull(int ordinal) => Inner.IsDBNull(ordinal);

    public override Task<bool> IsDBNullAsync(int ordinal, CancellationToken cancellationToken) =>
        Inner.IsDBNullAsync(ordinal, cancellationToken);

    public override bool NextResult() => Inner.NextResult();

    public override Task<bool> NextResultAsync(CancellationToken cancellationToken) =>
        Inner.NextResultAsync(cancellationToken);

    public override void Close() => Inner.Close();

    public override Task CloseAsync() => Inner.CloseAsync();

    public override ValueTask DisposeAsync() => Inner.DisposeAsync();

    protected override void Dispose(bool disposing)
    {
        if (disposing) Inner.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>EF's raw SQL path asks for the column schema; hand it on when the driver's reader has one.</summary>
    public ReadOnlyCollection<DbColumn> GetColumnSchema() =>
        Inner is IDbColumnSchemaGenerator generator
            ? generator.GetColumnSchema()
            : throw new NotSupportedException("The reader this one wraps does not describe its columns.");
}

/// <summary>
/// Adds up how long each connection open takes while a <see cref="ScanTally"/>
/// is begun. An open that waits for a free pooled connection spends that wait
/// inside the open, so it is counted here; so is the opening of a new physical
/// connection. It only times: nothing it is handed is changed. With no tally
/// current it does nothing. Each app registers one of its own, so the count of
/// opens in progress is that app's and no other's.
/// </summary>
public sealed class ConnectionTimer : DbConnectionInterceptor
{
    private long waiting;
    private readonly ConcurrentDictionary<string, int> waitingByRoute = new(StringComparer.Ordinal);

    /// <summary>
    /// The opens in progress now, through this app's EF contexts: each is
    /// either holding for a free pooled connection or opening a new one, and
    /// a quick one is counted for the instant it takes. Connections Quartz
    /// opens on its own are not seen here. With the pool full, this is the
    /// number of callers held for a connection.
    /// </summary>
    public long Waiting => Interlocked.Read(ref waiting);

    /// <summary>
    /// The opens in progress now that began inside a tally for
    /// <paramref name="route"/>: a request's own, as against a job's or
    /// another request's. An open outside any tally is counted in
    /// <see cref="Waiting"/> alone.
    /// </summary>
    public int WaitingFor(string route) => waitingByRoute.TryGetValue(route, out var count) ? count : 0;

    private static void Add(TimeSpan duration) =>
        ScanTally.Current?.AddConnectionWait(StatementCounter.ToStopwatchTicks(duration));

    // The tally current when an open ends is the one it began under: EF opens,
    // awaits and reports in one method. Keys stay once seen; routes are a few
    // hundred patterns.
    private void Begin()
    {
        Interlocked.Increment(ref waiting);
        if (ScanTally.Current is { } tally) waitingByRoute.AddOrUpdate(tally.Route, 1, static (_, n) => n + 1);
    }

    private void End()
    {
        Interlocked.Decrement(ref waiting);
        if (ScanTally.Current is { } tally) waitingByRoute.AddOrUpdate(tally.Route, 0, static (_, n) => n - 1);
    }

    // The counts are moved before Add, so a throw out of Add cannot leak one.
    public override InterceptionResult ConnectionOpening(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        Begin();
        return result;
    }

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        Begin();
        return ValueTask.FromResult(result);
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        End();
        Add(eventData.Duration);
    }

    public override Task ConnectionOpenedAsync(
        DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        End();
        Add(eventData.Duration);
        return Task.CompletedTask;
    }

    public override void ConnectionFailed(DbConnection connection, ConnectionErrorEventData eventData)
    {
        End();
        Add(eventData.Duration);
    }

    public override Task ConnectionFailedAsync(
        DbConnection connection, ConnectionErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        End();
        Add(eventData.Duration);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Begins a <see cref="ScanTally"/> for each request, named by its route
/// pattern, and writes the one log line when the request ran a scan or built a
/// tree. Placed ahead of the wall, so the wall's own reads are counted.
/// </summary>
public sealed class ScanTallyMiddleware(RequestDelegate next, ILogger<ScanTallyMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        // The pattern and never the path: a path carries an issue key or a
        // token, and the pattern is one of a few hundred, safe as a tag.
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "unrouted";

        using var scope = ScanTally.Begin(route);
        try
        {
            await next(context);
        }
        finally
        {
            scope.Tally.Log(logger);
        }
    }
}
