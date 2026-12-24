using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipelines;
using Hatch.Api.Common;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>One line of <see cref="RequestTable.Snapshot"/>: a method and route pattern, and what the process has spent on it.</summary>
public sealed record RequestRow(
    string Method,
    string Route,
    long Count,
    double TotalMs,
    double MaxMs,
    double P50Ms,
    double P95Ms,
    long Statements,
    long Bytes,
    long Errors5xx,
    long Scans,
    long Loads,
    double DbMs,
    double ConnectionWaitMs,
    long Rows,
    long Errors4xx);

/// <summary>One line of <see cref="RequestTable.KeySnapshot"/>: an API key's name, and what the requests it sent have cost.</summary>
public sealed record KeyRow(
    string Key,
    long Count,
    double TotalMs,
    long Statements,
    long Rows,
    long Errors4xx,
    long Errors5xx);

/// <summary>
/// Where the time goes, by route (HA-3215): for each method and route pattern,
/// since this process started, how many requests, how long they took, and what
/// they sent. Held in memory and written to by <see cref="RequestTableMiddleware"/>
/// with a few additions per request; it reads and writes no database, and it
/// is gone when the process restarts. With more than one process, each has its
/// own, and an answer is for the one that gave it.
/// </summary>
/// <remarks>
/// The label is the route pattern and never the path, so the set of keys is
/// the set of routes: a few hundred. The cap is a second guard, so a bug that
/// let a path through would fill <see cref="OtherRoute"/> and not the heap.
/// </remarks>
public sealed class RequestTable
{
    /// <summary>The most distinct method-and-route keys the table holds; past it, requests count under <see cref="OtherRoute"/>.</summary>
    public const int DefaultMaxRows = 512;

    /// <summary>The label for a request that matched no route and was not a file.</summary>
    public const string Unrouted = "unrouted";

    /// <summary>The label for a file the static-file middleware answered.</summary>
    public const string StaticFile = "static file";

    /// <summary>The label a request counts under once the table is full.</summary>
    public const string OtherRoute = "other";

    /// <summary>The most distinct key names the by-key table holds; past it, requests count under <see cref="OtherKey"/>.</summary>
    public const int MaxKeys = 256;

    /// <summary>The label for a request nothing read a key for, and for every browser request.</summary>
    public const string NoKey = "no key";

    /// <summary>The label a request counts under once the by-key table is full.</summary>
    public const string OtherKey = "other";

    /// <summary>The method a request counts under when it is not a standard verb.</summary>
    public const string OtherMethod = "OTHER";

    /// <summary>Upper edges, in milliseconds, of every bucket but the last, which holds what is over the final edge.</summary>
    private static readonly double[] Edges = [1, 2, 5, 10, 25, 50, 100, 250, 500, 1000, 2500, 5000, 10000];

    private readonly ConcurrentDictionary<(string Method, string Route), Row> rows = new();
    private readonly ConcurrentDictionary<string, KeyTally> keys = new();
    private readonly int maxRows;
    private readonly int maxKeys;

    public RequestTable(TimeProvider time) : this(time, DefaultMaxRows)
    {
    }

    internal RequestTable(TimeProvider time, int maxRows, int maxKeys = MaxKeys)
    {
        StartedAt = time.GetUtcNow();
        this.maxRows = maxRows;
        this.maxKeys = maxKeys;
    }

    /// <summary>When this process began counting.</summary>
    public DateTimeOffset StartedAt { get; }

    /// <summary>The name of the machine the process runs on, read when asked: a container's name can change under a restart.</summary>
    public static string Machine => Environment.MachineName;

    /// <summary>How many keys the table holds now.</summary>
    public int RowCount => rows.Count;

    /// <summary>How many key names the by-key table holds now.</summary>
    public int KeyCount => keys.Count;

    /// <summary>
    /// The threshold for the slow-request line. Zero turns the line off, as
    /// <see cref="GooseSettings.TrainReadyBound"/>'s zero does for its check;
    /// only a negative falls back to the default.
    /// </summary>
    public static int SlowBound(HatchOptions options) =>
        options.SlowRequestMs >= 0 ? options.SlowRequestMs : new HatchOptions().SlowRequestMs;

    /// <summary>
    /// Adds one finished request. <paramref name="dbTicks"/> and
    /// <paramref name="connectionWaitTicks"/> are the request's
    /// <see cref="ScanTally.DbTicks"/> and <see cref="ScanTally.ConnectionWaitTicks"/>,
    /// and <paramref name="rows"/> its <see cref="ScanTally.RowsRead"/>: each 0
    /// for a request that touched no database.
    /// </summary>
    public void Record(
        string method, string route, long elapsedTicks, int status, long statements, long bytes, long scans, long loads,
        long dbTicks = 0, long connectionWaitTicks = 0, long rows = 0, string? key = null)
    {
        var row = RowFor(Method(method), route);
        row.Add(elapsedTicks, status, statements, bytes, scans, loads, dbTicks, connectionWaitTicks, rows);

        KeyFor(KeyLabel(key)).Add(elapsedTicks, status, statements, rows);
    }

    /// <summary>
    /// The name a request counts under: the key's own, or <see cref="NoKey"/> for a
    /// request with none. Only ever a key's name, never its secret, prefix or owner.
    /// </summary>
    public static string KeyLabel(string? key) => string.IsNullOrEmpty(key) ? NoKey : key;

    /// <summary>Every key name, the largest total time first, at most <paramref name="top"/> of them.</summary>
    public IReadOnlyList<KeyRow> KeySnapshot(int? top = null)
    {
        var all = keys
            .Select(p => p.Value.Read(p.Key))
            .OrderByDescending(r => r.TotalMs)
            .ThenBy(r => r.Key, StringComparer.Ordinal);

        return top is { } n ? [.. all.Take(n)] : [.. all];
    }

    /// <summary>The requests made per key name so far, for a line that reports the difference between two looks.</summary>
    internal Dictionary<string, long> KeyCounts() => keys.ToDictionary(p => p.Key, p => p.Value.Count);

    /// <summary>Every row, the largest total time first, at most <paramref name="top"/> of them.</summary>
    public IReadOnlyList<RequestRow> Snapshot(int? top = null)
    {
        var all = rows
            .Select(p => p.Value.Read(p.Key.Method, p.Key.Route))
            .OrderByDescending(r => r.TotalMs)
            .ThenBy(r => r.Route, StringComparer.Ordinal)
            .ThenBy(r => r.Method, StringComparer.Ordinal);

        return top is { } n ? [.. all.Take(n)] : [.. all];
    }

    /// <summary>One of the standard verbs as written, anything else <see cref="OtherMethod"/>: a client chooses its method, and the table is not to grow with it.</summary>
    internal static string Method(string? method) => method switch
    {
        "GET" or "POST" or "PUT" or "PATCH" or "DELETE" or "HEAD" or "OPTIONS" or "TRACE" or "CONNECT" => method,
        _ => OtherMethod,
    };

    private Row RowFor(string method, string route)
    {
        if (rows.TryGetValue((method, route), out var found)) return found;

        // A request past the cap counts under one row, and that row is let in
        // however full the table is: the cap is on the keys a client can make,
        // and this is the one it cannot.
        if (rows.Count >= maxRows) return rows.GetOrAdd((OtherMethod, OtherRoute), _ => new Row());

        return rows.GetOrAdd((method, route), _ => new Row());
    }

    private KeyTally KeyFor(string key)
    {
        if (keys.TryGetValue(key, out var found)) return found;

        // As with the routes: the cap is on the names a client can make, and the
        // two labels the table makes itself are let in however full it is.
        if (key != NoKey && keys.Count >= maxKeys) return keys.GetOrAdd(OtherKey, _ => new KeyTally());

        return keys.GetOrAdd(key, _ => new KeyTally());
    }

    private sealed class KeyTally
    {
        private long count;
        private long ticks;
        private long statements;
        private long rowsRead;
        private long errors4xx;
        private long errors5xx;

        public long Count => Interlocked.Read(ref count);

        public void Add(long elapsedTicks, int status, long statementCount, long rowCount)
        {
            Interlocked.Increment(ref count);
            Interlocked.Add(ref ticks, elapsedTicks);
            Interlocked.Add(ref statements, statementCount);
            Interlocked.Add(ref rowsRead, rowCount);
            if (status >= 500) Interlocked.Increment(ref errors5xx);
            else if (status is >= 400 and < 500) Interlocked.Increment(ref errors4xx);
        }

        public KeyRow Read(string key) => new(
            key,
            Interlocked.Read(ref count),
            Round(Ms(Interlocked.Read(ref ticks))),
            Interlocked.Read(ref statements),
            Interlocked.Read(ref rowsRead),
            Interlocked.Read(ref errors4xx),
            Interlocked.Read(ref errors5xx));
    }

    private sealed class Row
    {
        private readonly long[] buckets = new long[Edges.Length + 1];
        private long count;
        private long ticks;
        private long maxTicks;
        private long statements;
        private long bytes;
        private long errors;
        private long scans;
        private long loads;
        private long dbTicks;
        private long connectionWaitTicks;
        private long rowsRead;
        private long errors4xx;

        public void Add(
            long elapsedTicks, int status, long statementCount, long byteCount, long scanCount, long loadCount,
            long dbTickCount, long connectionWaitTickCount, long rowCount)
        {
            Interlocked.Increment(ref count);
            Interlocked.Add(ref dbTicks, dbTickCount);
            Interlocked.Add(ref connectionWaitTicks, connectionWaitTickCount);
            Interlocked.Add(ref ticks, elapsedTicks);
            Interlocked.Add(ref statements, statementCount);
            Interlocked.Add(ref bytes, byteCount);
            Interlocked.Add(ref scans, scanCount);
            Interlocked.Add(ref loads, loadCount);
            Interlocked.Add(ref rowsRead, rowCount);
            if (status >= 500) Interlocked.Increment(ref errors);
            else if (status is >= 400 and < 500) Interlocked.Increment(ref errors4xx);

            Interlocked.Increment(ref buckets[BucketOf(Stopwatch.GetElapsedTime(0, elapsedTicks).TotalMilliseconds)]);

            long seen;
            while ((seen = Interlocked.Read(ref maxTicks)) < elapsedTicks
                && Interlocked.CompareExchange(ref maxTicks, elapsedTicks, seen) != seen)
            {
            }
        }

        public RequestRow Read(string method, string route)
        {
            // Not one instant: a request may land between two of these reads.
            // The counts are for reading by eye, not for reconciling.
            var n = Interlocked.Read(ref count);
            var max = Ms(Interlocked.Read(ref maxTicks));
            var copy = new long[buckets.Length];
            for (var i = 0; i < copy.Length; i++) copy[i] = Interlocked.Read(ref buckets[i]);

            return new RequestRow(
                method, route, n,
                Round(Ms(Interlocked.Read(ref ticks))),
                Round(max),
                Round(Percentile(copy, 0.50, max)),
                Round(Percentile(copy, 0.95, max)),
                Interlocked.Read(ref statements),
                Interlocked.Read(ref bytes),
                Interlocked.Read(ref errors),
                Interlocked.Read(ref scans),
                Interlocked.Read(ref loads),
                Round(Ms(Interlocked.Read(ref dbTicks))),
                Round(Ms(Interlocked.Read(ref connectionWaitTicks))),
                Interlocked.Read(ref rowsRead),
                Interlocked.Read(ref errors4xx));
        }
    }

    internal static int BucketOf(double milliseconds)
    {
        for (var i = 0; i < Edges.Length; i++)
            if (milliseconds <= Edges[i]) return i;

        return Edges.Length;
    }

    /// <summary>
    /// The upper edge of the bucket holding the request at that rank, never
    /// above the slowest request seen: so a route whose every request took two
    /// milliseconds does not read as five.
    /// </summary>
    internal static double Percentile(long[] buckets, double fraction, double maxMs)
    {
        var total = buckets.Sum();
        if (total == 0) return 0;

        var rank = (long)Math.Ceiling(fraction * total);
        var seen = 0L;
        for (var i = 0; i < buckets.Length; i++)
        {
            seen += buckets[i];
            if (seen >= rank) return i < Edges.Length ? Math.Min(Edges[i], maxMs) : maxMs;
        }

        return maxMs;
    }

    private static double Ms(long ticks) => Stopwatch.GetElapsedTime(0, ticks).TotalMilliseconds;

    private static double Round(double ms) => Math.Round(ms, 2);
}

/// <summary>
/// Adds each request to the <see cref="RequestTable"/> under its method and
/// route pattern, and writes one Information line for a request slower than
/// <see cref="HatchOptions.SlowRequestMs"/>. It also lists the request in
/// <see cref="RequestsInFlight"/> while it runs. Placed straight after
/// <see cref="ScanTallyMiddleware"/>, so the tally it reads is still current.
/// A 503 the pool-exhausted middleware answers runs ahead of both and is not
/// counted.
/// </summary>
public sealed class RequestTableMiddleware(
    RequestDelegate next,
    RequestTable table,
    RequestsInFlight inFlight,
    IOptions<HatchOptions> options,
    ILogger<RequestTableMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var started = Stopwatch.GetTimestamp();
        var original = context.Features.Get<IHttpResponseBodyFeature>();
        var counter = original is null ? null : new CountingBodyFeature(original);
        if (counter is not null) context.Features.Set<IHttpResponseBodyFeature>(counter);

        // Listed before the delegate and taken off first thing after it, so the
        // watch sees a request that never ends. The route is the tally's, read
        // at the start, and never the path.
        // The wall has not run yet, so the key is not known: the holder is shared
        // with the entry and read later, by this middleware and by the watch.
        // Nothing here reads a key or the database; a request nothing reads a
        // key for counts under no key.
        var key = context.KeyNameHolder();
        var running = inFlight.Add(
            RequestTable.Method(context.Request.Method),
            ScanTally.Current?.Route ?? RequestTable.Unrouted,
            ScanTally.Current,
            context.GetEndpoint()?.Metadata.GetMetadata<HeldOpenAttribute>()?.Allowance ?? TimeSpan.Zero,
            key);

        var failed = false;
        try
        {
            await next(context);
        }
        catch (Exception e) when (Fail(e, context, out failed))
        {
            throw;
        }
        finally
        {
            inFlight.Remove(running);

            if (counter is not null) context.Features.Set(original);

            var elapsed = Stopwatch.GetTimestamp() - started;
            var route = Label(context);
            var tally = ScanTally.Current;
            var statements = tally?.Statements ?? 0;
            var bytes = counter?.Bytes ?? 0;

            var dbTicks = tally?.DbTicks ?? 0;
            var connectionWaitTicks = tally?.ConnectionWaitTicks ?? 0;

            var rows = tally?.RowsRead ?? 0;

            // A request that threw is a 500 whatever the response said so far;
            // a client that went away keeps the status it had.
            var status = failed ? 500 : context.Response.StatusCode;
            var keyName = RequestTable.KeyLabel(key.Name);

            table.Record(
                context.Request.Method, route, elapsed, status,
                statements, bytes, tally?.Scans ?? 0, tally?.Loads ?? 0, dbTicks, connectionWaitTicks, rows,
                keyName);

            var bound = RequestTable.SlowBound(options.Value);
            var ms = Stopwatch.GetElapsedTime(0, elapsed).TotalMilliseconds;
            if (bound > 0 && ms > bound)
                logger.LogInformation(
                    "Slow request {Route}: {Status}, {Ms} ms, {Statements} statements, {Rows} rows, {Bytes} bytes, {DbMs} ms in the database, {ConnectionWaitMs} ms waiting for a connection, key {Key}",
                    route, status, (long)ms, statements, rows, bytes,
                    (long)Stopwatch.GetElapsedTime(0, dbTicks).TotalMilliseconds,
                    (long)Stopwatch.GetElapsedTime(0, connectionWaitTicks).TotalMilliseconds,
                    keyName);
        }
    }

    /// <summary>An exception counts as a 500 unless the client simply went away.</summary>
    private static bool Fail(Exception e, HttpContext context, out bool failed)
    {
        failed = !(e is OperationCanceledException && context.RequestAborted.IsCancellationRequested);
        return false;
    }

    /// <summary>
    /// The route pattern, read once the request has run. With no route it was
    /// either a file the static-file middleware answered or a path nothing
    /// took; the status tells them apart. Never the path.
    /// </summary>
    private static string Label(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        if (endpoint is RouteEndpoint { RoutePattern.RawText: { Length: > 0 } pattern }) return pattern;
        if (endpoint is not null) return RequestTable.Unrouted;

        return context.Response.StatusCode < 400 ? RequestTable.StaticFile : RequestTable.Unrouted;
    }

    /// <summary>
    /// Counts what is written to the response. It delegates every call to the
    /// feature it replaced and only adds, so a later middleware that wraps the
    /// body - compression, say - sits below this one, and what this counts is
    /// what that one handed on.
    /// </summary>
    private sealed class CountingBodyFeature(IHttpResponseBodyFeature inner) : IHttpResponseBodyFeature
    {
        private long bytes;
        private Stream? stream;
        private PipeWriter? writer;

        public long Bytes => Interlocked.Read(ref bytes);

        public Stream Stream => stream ??= new CountingStream(inner.Stream, this);

        public PipeWriter Writer => writer ??= new CountingWriter(inner.Writer, this);

        public void DisableBuffering() => inner.DisableBuffering();

        public Task StartAsync(CancellationToken cancellationToken = default) => inner.StartAsync(cancellationToken);

        public async Task SendFileAsync(string path, long offset, long? count, CancellationToken cancellationToken = default)
        {
            await inner.SendFileAsync(path, offset, count, cancellationToken);
            Add(count ?? Math.Max(0, new FileInfo(path).Length - offset));
        }

        public Task CompleteAsync() => inner.CompleteAsync();

        private void Add(long n) => Interlocked.Add(ref bytes, n);

        private sealed class CountingStream(Stream inner, CountingBodyFeature owner) : Stream
        {
            public override bool CanRead => false;

            public override bool CanSeek => false;

            public override bool CanWrite => inner.CanWrite;

            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Flush() => inner.Flush();

            public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count)
            {
                inner.Write(buffer, offset, count);
                owner.Add(count);
            }

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                inner.Write(buffer);
                owner.Add(buffer.Length);
            }

            public override void WriteByte(byte value)
            {
                inner.WriteByte(value);
                owner.Add(1);
            }

            public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                await inner.WriteAsync(buffer.AsMemory(offset, count), cancellationToken);
                owner.Add(count);
            }

            public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            {
                await inner.WriteAsync(buffer, cancellationToken);
                owner.Add(buffer.Length);
            }
        }

        /// <summary>Counts at <see cref="Advance"/>, the one call every write through a pipe ends in, so <c>WriteAsync</c> is counted once and not twice.</summary>
        private sealed class CountingWriter(PipeWriter inner, CountingBodyFeature owner) : PipeWriter
        {
            public override void Advance(int bytes)
            {
                inner.Advance(bytes);
                owner.Add(bytes);
            }

            public override Memory<byte> GetMemory(int sizeHint = 0) => inner.GetMemory(sizeHint);

            public override Span<byte> GetSpan(int sizeHint = 0) => inner.GetSpan(sizeHint);

            public override void CancelPendingFlush() => inner.CancelPendingFlush();

            public override void Complete(Exception? exception = null) => inner.Complete(exception);

            public override ValueTask CompleteAsync(Exception? exception = null) => inner.CompleteAsync(exception);

            // System.Text.Json serializes to a pipe only through a writer that reports its unflushed bytes, so hiding them answers every JSON body with a 500.
            public override bool CanGetUnflushedBytes => inner.CanGetUnflushedBytes;

            public override long UnflushedBytes => inner.UnflushedBytes;

            public override ValueTask<FlushResult> FlushAsync(CancellationToken cancellationToken = default) => inner.FlushAsync(cancellationToken);
        }
    }
}
