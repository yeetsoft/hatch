using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Npgsql;

namespace Hatch.Api.Modules.Hatch;

/// <summary>The process itself: when it started, the CPU time it has used, and the processors it sees.</summary>
public sealed record ProcessFigures(DateTimeOffset StartedAt, double CpuSeconds, int Processors);

/// <summary>The garbage collector since the process started.</summary>
/// <param name="PausedShare">Paused time over the time since start, 0 to 1.</param>
/// <param name="FullCollections">Collections of the oldest generation.</param>
public sealed record GcFigures(long HeapBytes, double PausedSeconds, double PausedShare, int FullCollections, bool Server);

/// <summary>The thread pool now: its threads, and the work items waiting for one.</summary>
public sealed record ThreadPoolFigures(int Threads, long Queued);

/// <summary>
/// One connection pool: its configured size, and the connections in use and
/// idle as the driver's own meter reports them - null until the driver has
/// opened that pool in this process.
/// </summary>
/// <param name="Waiting">
/// This app's callers held for a connection now, from <see cref="ConnectionTimer.Waiting"/>.
/// Only the Hatch pool is counted: Quartz opens its own connections and reads 0.
/// </param>
public sealed record PoolFigures(int Size, long? InUse, long? Idle, long Waiting = 0);

/// <summary>Where <see cref="PressureLogCheck"/> gets the process's figures, so a test can feed them.</summary>
public interface IProcessPressure
{
    PressureReading Read();
}

/// <summary>Everything <see cref="ProcessPressure.Read"/> answers, read at one moment.</summary>
public sealed record PressureReading(
    ProcessFigures Process,
    ControlGroupLimits Limits,
    GcFigures Gc,
    ThreadPoolFigures ThreadPool,
    PoolFigures? Hatch,
    PoolFigures? Quartz,
    long Answered503);

/// <summary>
/// Whether this process is short of CPU, memory, threads or database
/// connections (HA-3216). It reads the runtime, the control group and the
/// driver's meter, and never the database: no statement runs, and nothing
/// from a connection string leaves it but the pool's size.
/// </summary>
public sealed class ProcessPressure(
    ControlGroupReader controlGroup,
    DatabaseConnections connections,
    PoolExhaustedCount exhausted,
    ConnectionTimer connectionTimer,
    TimeProvider time) : IProcessPressure
{
    /// <summary>The meter Npgsql reports its pools on.</summary>
    internal const string NpgsqlMeter = "Npgsql";

    private const string CountInstrument = "db.client.connection.count";
    private const string PoolNameTag = "db.client.connection.pool.name";
    private const string StateTag = "db.client.connection.state";

    public PressureReading Read()
    {
        using var process = Process.GetCurrentProcess();
        var started = process.StartTime.ToUniversalTime();
        var startedAt = new DateTimeOffset(started, TimeSpan.Zero);
        var running = (time.GetUtcNow() - startedAt).TotalSeconds;

        var paused = GC.GetTotalPauseDuration().TotalSeconds;
        var pools = ReadPools();

        return new PressureReading(
            new ProcessFigures(startedAt, Environment.CpuUsage.TotalTime.TotalSeconds, Environment.ProcessorCount),
            controlGroup.Read(),
            new GcFigures(
                GC.GetGCMemoryInfo().HeapSizeBytes,
                paused,
                running > 0 ? Math.Min(1, paused / running) : 0,
                GC.CollectionCount(GC.MaxGeneration),
                GCSettings.IsServerGC),
            new ThreadPoolFigures(ThreadPool.ThreadCount, ThreadPool.PendingWorkItemCount),
            Pool(connections.Hatch, pools, connectionTimer.Waiting),
            Pool(connections.Quartz, pools, 0),
            exhausted.Value);
    }

    /// <summary>
    /// The size from the string, and the counts the meter holds under that
    /// string's pool name. The name is the string without its password, and is
    /// normalized through the driver's own builder on both sides so a spelling
    /// of a keyword cannot keep the two apart.
    /// </summary>
    private static PoolFigures? Pool(string? connectionString, IReadOnlyDictionary<string, (long Used, long Idle)> pools, long waiting)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return null;

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var size = builder.MaxPoolSize;

        return pools.TryGetValue(PoolName(connectionString), out var counts)
            ? new PoolFigures(size, counts.Used, counts.Idle, waiting)
            : new PoolFigures(size, null, null, waiting);
    }

    private static string PoolName(string connectionString)
    {
        try
        {
            return new NpgsqlConnectionStringBuilder(connectionString) { Password = null }.ConnectionString;
        }
        catch (ArgumentException)
        {
            return connectionString;
        }
    }

    /// <summary>
    /// One pass of the driver's observable counters, through a listener that
    /// lives only for this read. A pool name can carry more than one data
    /// source - EF and a bare connection each build one - so the counts under
    /// one name are summed. The names are keys here and go no further.
    /// </summary>
    private static Dictionary<string, (long Used, long Idle)> ReadPools()
    {
        var pools = new Dictionary<string, (long Used, long Idle)>(StringComparer.Ordinal);
        var gate = new object();

        void Record(long value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            string? name = null, state = null;
            foreach (var tag in tags)
            {
                if (tag.Key == PoolNameTag) name = tag.Value as string;
                else if (tag.Key == StateTag) state = tag.Value as string;
            }
            if (name is null || state is null) return;

            var key = PoolName(name);
            lock (gate)
            {
                var (used, idle) = pools.GetValueOrDefault(key);
                pools[key] = state switch
                {
                    "used" => (used + value, idle),
                    "idle" => (used, idle + value),
                    _ => (used, idle),
                };
            }
        }

        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == NpgsqlMeter && instrument.Name == CountInstrument)
                l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<int>((_, value, tags, _) => Record(value, tags));
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) => Record(value, tags));
        listener.Start();
        listener.RecordObservableInstruments();

        return pools;
    }
}
