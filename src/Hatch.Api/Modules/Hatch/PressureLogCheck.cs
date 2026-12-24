using System.Globalization;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Writes one Information line every <see cref="HatchOptions.PressureLogSeconds"/>
/// saying how the copy stands: the heap, the share of the interval spent paused
/// for collection, the connection pools, the threads, the requests in flight, and
/// the requests made since the line before, by route (HA-3895). After a crash the
/// last lines are how it stood, though the copy's memory died with it.
/// </summary>
/// <remarks>
/// Looked at on each beat of <see cref="RequestWatch"/> like
/// <see cref="HeapPressureCheck"/>, and it adds nothing per request: the route
/// counts are the difference between two reads of <see cref="RequestTable"/>.
/// Routes are named by pattern, never by path, as the other lines do, and the
/// keys by name alone (HA-3896): the ten with the most requests since the last line, the rest summed.
/// </remarks>
public sealed class PressureLogCheck(
    RequestTable table,
    RequestsInFlight inFlight,
    IHeapReading heap,
    IProcessPressure pressure,
    IOptions<HatchOptions> options,
    TimeProvider time,
    ILogger<PressureLogCheck> logger) : IRequestWatchCheck
{
    /// <summary>The most routes the line names; the rest are summed.</summary>
    public const int MaxRoutes = 10;

    /// <summary>The most API keys the line names; the rest are summed.</summary>
    public const int MaxKeys = 10;

    private readonly object gate = new();
    private long lastStamp = time.GetTimestamp();
    private TimeSpan lastPause = heap.Read().GcPause;
    private Dictionary<(string Method, string Route), long> lastCounts = Counts(table);
    private Dictionary<string, long> lastKeyCounts = table.KeyCounts();

    /// <summary>
    /// Seconds between lines. Zero turns the line off. A negative falls back to
    /// the default.
    /// </summary>
    public static int Interval(HatchOptions options) =>
        options.PressureLogSeconds >= 0 ? options.PressureLogSeconds : new HatchOptions().PressureLogSeconds;

    public void Tick()
    {
        var seconds = Interval(options.Value);
        if (seconds == 0) return;

        lock (gate)
        {
            var elapsed = time.GetElapsedTime(lastStamp);
            if (elapsed < TimeSpan.FromSeconds(seconds)) return;

            Write(elapsed);
        }
    }

    private void Write(TimeSpan elapsed)
    {
        var reading = heap.Read();
        var process = pressure.Read();
        var counts = Counts(table);

        var routes = counts
            .Select(c => (c.Key.Method, c.Key.Route, Count: c.Value - lastCounts.GetValueOrDefault(c.Key)))
            .Where(c => c.Count > 0)
            .OrderByDescending(c => c.Count)
            .ThenBy(c => c.Route, StringComparer.Ordinal)
            .ThenBy(c => c.Method, StringComparer.Ordinal)
            .ToList();
        var total = routes.Sum(c => c.Count);
        var named = string.Join("; ", routes.Take(MaxRoutes).Select(c => string.Create(CultureInfo.InvariantCulture,
            $"{c.Method} {c.Route}={c.Count}")));
        if (routes.Count > MaxRoutes)
            named += string.Create(CultureInfo.InvariantCulture,
                $"; and {routes.Count - MaxRoutes} more={routes.Skip(MaxRoutes).Sum(c => c.Count)}");
        if (routes.Count == 0) named = "none";

        var keyCounts = table.KeyCounts();
        var keys = keyCounts
            .Select(c => (Key: c.Key, Count: c.Value - lastKeyCounts.GetValueOrDefault(c.Key)))
            .Where(c => c.Count > 0)
            .OrderByDescending(c => c.Count)
            .ThenBy(c => c.Key, StringComparer.Ordinal)
            .ToList();
        var namedKeys = string.Join("; ", keys.Take(MaxKeys).Select(c => string.Create(CultureInfo.InvariantCulture,
            $"{c.Key}={c.Count}")));
        if (keys.Count > MaxKeys)
            namedKeys += string.Create(CultureInfo.InvariantCulture,
                $"; and {keys.Count - MaxKeys} more={keys.Skip(MaxKeys).Sum(c => c.Count)}");
        if (keys.Count == 0) namedKeys = "none";

        var seconds = elapsed.TotalSeconds;
        var pauseShare = seconds > 0
            ? Math.Clamp((reading.GcPause - lastPause).TotalSeconds / seconds * 100, 0, 100)
            : 0;
        var heapShare = reading.CeilingBytes > 0 ? reading.HeapBytes * 100.0 / reading.CeilingBytes : 0;

        var pool = process.Hatch;
        var quartz = process.Quartz;

        logger.LogInformation(
            "Pressure: heap {HeapBytes} bytes ({HeapPercent}%), GC paused {GcPausePercent}%, pool {PoolInUse} of {PoolSize} in use, {PoolIdle} idle, {PoolWaiting} waiting, quartz {QuartzInUse} in use, {QuartzIdle} idle, {Threads} threads, {Queued} queued, {InFlight} in flight, {Requests} requests in {Seconds}s: {Routes}, by key: {Keys}",
            reading.HeapBytes, Math.Round(heapShare, 1), Math.Round(pauseShare, 1),
            pool?.InUse ?? 0, pool?.Size ?? 0, pool?.Idle ?? 0, pool?.Waiting ?? 0,
            quartz?.InUse ?? 0, quartz?.Idle ?? 0,
            process.ThreadPool.Threads, process.ThreadPool.Queued,
            inFlight.Entries.Count(), total, (long)Math.Round(seconds), named, namedKeys);

        lastStamp = time.GetTimestamp();
        lastPause = reading.GcPause;
        lastCounts = counts;
        lastKeyCounts = keyCounts;
    }

    private static Dictionary<(string Method, string Route), long> Counts(RequestTable table) =>
        table.Snapshot().ToDictionary(r => (r.Method, r.Route), r => r.Count);
}
