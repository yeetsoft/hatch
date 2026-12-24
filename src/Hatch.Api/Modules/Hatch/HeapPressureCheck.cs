using System.Globalization;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The managed heap and the limit the runtime holds it to, in bytes, from one look,
/// and the total time the process has spent paused for collection.
/// </summary>
public readonly record struct HeapReading(long HeapBytes, long CeilingBytes, TimeSpan GcPause = default);

/// <summary>Where <see cref="HeapPressureCheck"/> gets its figures, so a test can feed them.</summary>
public interface IHeapReading
{
    HeapReading Read();
}

/// <summary>
/// The runtime's own figures: the heap, and the memory it is allowed to use.
/// Under a container memory limit the allowance is 75% of that limit unless
/// configured otherwise, which is the limit an out-of-memory crash hits.
/// </summary>
public sealed class GcHeapReading : IHeapReading
{
    public HeapReading Read()
    {
        var info = GC.GetGCMemoryInfo();
        return new HeapReading(info.HeapSizeBytes, info.TotalAvailableMemoryBytes, GC.GetTotalPauseDuration());
    }
}

/// <summary>
/// Writes one Warning line when the heap nears its ceiling, naming every request
/// in flight at that moment, so the request that is about to crash the copy is
/// named though it never finishes (HA-3894). Looked at on each beat of
/// <see cref="RequestWatch"/> and after each full collection.
/// </summary>
/// <remarks>
/// The line is written below the ceiling on purpose: the console logger writes
/// from a background queue, so a line logged in the instant before a crash may
/// never reach the log. It is written once per crossing, and again only after
/// the share has fallen 10 points below the setting. Requests are named by
/// route pattern, never by path, as <see cref="LongRequestCheck"/> does.
/// </remarks>
public sealed class HeapPressureCheck(
    RequestsInFlight inFlight, IHeapReading heap, IOptions<HatchOptions> options, ILogger<HeapPressureCheck> logger)
    : IRequestWatchCheck
{
    /// <summary>The most requests the line names; the rest are counted.</summary>
    public const int MaxNamed = 50;

    /// <summary>How far the share must fall under the setting before the line may be written again.</summary>
    public const int ReArmPoints = 10;

    private readonly object gate = new();
    private bool armed = true;

    /// <summary>
    /// The share of the ceiling, in percent, at which the line is written. Zero
    /// turns it off. A negative or over 100 falls back to the default.
    /// </summary>
    public static int WarnPercent(HatchOptions options) =>
        options.HeapWarnPercent is >= 0 and <= 100 ? options.HeapWarnPercent : new HatchOptions().HeapWarnPercent;

    public void Tick() => Check();

    /// <summary>One look at the heap. Called by the beat and by the collection callback; never writes twice for one crossing.</summary>
    public void Check()
    {
        var setting = WarnPercent(options.Value);
        lock (gate)
        {
            if (setting == 0)
            {
                armed = true;
                return;
            }

            var reading = heap.Read();
            if (reading.CeilingBytes <= 0) return;

            var percent = reading.HeapBytes * 100.0 / reading.CeilingBytes;
            if (armed)
            {
                if (percent < setting) return;
                armed = false;
                Write(reading, percent);
            }
            else if (percent <= setting - ReArmPoints)
            {
                armed = true;
            }
        }
    }

    private void Write(HeapReading reading, double percent)
    {
        var requests = inFlight.Entries
            .Select(r => (Request: r, Elapsed: inFlight.Elapsed(r)))
            .OrderByDescending(r => r.Elapsed)
            .ToList();

        var named = string.Join("; ", requests.Take(MaxNamed).Select(r => string.Create(CultureInfo.InvariantCulture,
            $"{r.Request.Method} {r.Request.Route} {(long)r.Elapsed.TotalMilliseconds} ms {r.Request.Tally?.RowsRead ?? 0} rows {r.Request.Tally?.Statements ?? 0} statements key {r.Request.Key}")));
        if (requests.Count > MaxNamed) named += $"; and {requests.Count - MaxNamed} more";

        logger.LogWarning(
            "Heap at {Percent}% of its ceiling ({HeapBytes} of {CeilingBytes} bytes), {InFlight}: {Requests}",
            (int)Math.Floor(percent), reading.HeapBytes, reading.CeilingBytes,
            requests.Count == 1 ? "1 request in flight" : $"{requests.Count} requests in flight", named);
    }

    /// <summary>
    /// Has the runtime call <see cref="Check"/> after each full collection, which
    /// is what memory pressure brings on, so a spike between two beats is still
    /// seen. Called once, by the module; tests never call it.
    /// </summary>
    internal void ListenForCollections() => _ = new FullCollectionCallback(this);

    /// <summary>
    /// An object nothing refers to, whose finalizer runs after a collection that
    /// reclaims it: the runtime's own <c>Gen2GcCallback</c> trick. It re-registers
    /// itself, so it survives into the oldest generation and is finalized only
    /// after a full collection. It holds the check weakly and swallows every
    /// exception, since one out of a finalizer ends the process.
    /// </summary>
    internal sealed class FullCollectionCallback
    {
        private readonly WeakReference<HeapPressureCheck> target;
        private int seen;

        internal FullCollectionCallback(HeapPressureCheck check, int? seen = null)
        {
            target = new WeakReference<HeapPressureCheck>(check);
            this.seen = seen ?? GC.CollectionCount(GC.MaxGeneration);
        }

        ~FullCollectionCallback()
        {
            try
            {
                Pulse();
            }
            catch
            {
                // Nothing may escape a finalizer.
            }
        }

        /// <summary>
        /// What the finalizer does. False, and nothing done, on shutdown or once the
        /// check is gone. Otherwise it registers again first, so a look that throws
        /// (its line needs memory to format) cannot end the watching, then looks if
        /// a full collection has run since the last time.
        /// </summary>
        internal bool Pulse()
        {
            if (Environment.HasShutdownStarted || !target.TryGetTarget(out var check)) return false;

            GC.ReRegisterForFinalize(this);
            try
            {
                var count = GC.CollectionCount(GC.MaxGeneration);
                if (count != seen)
                {
                    seen = count;
                    check.Check();
                }
            }
            catch
            {
                // A look that fails must not end the next one.
            }

            return true;
        }
    }
}
