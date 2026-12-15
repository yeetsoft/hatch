using System.Globalization;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the control group says about this process's limits (HA-3216). Every
/// figure is null where the system states none: off Linux, under control
/// groups v1, or where a limit is <c>max</c>.
/// </summary>
/// <param name="CpuLimit">Processors' worth of CPU time the group may use, from <c>cpu.max</c>: its quota over its period.</param>
/// <param name="Periods">Scheduling periods the group has run, from <c>cpu.stat</c> <c>nr_periods</c>.</param>
/// <param name="PeriodsThrottled">Of those, the periods it was held back in for reaching its quota, <c>nr_throttled</c>.</param>
/// <param name="ThrottledSeconds">The time it was held back for, <c>throttled_usec</c> in seconds.</param>
/// <param name="MemoryLimitBytes">The memory it may use, from <c>memory.max</c>.</param>
/// <param name="MemoryBytes">The memory it uses now, from <c>memory.current</c>.</param>
public sealed record ControlGroupLimits(
    double? CpuLimit,
    long? Periods,
    long? PeriodsThrottled,
    double? ThrottledSeconds,
    long? MemoryLimitBytes,
    long? MemoryBytes);

/// <summary>
/// Reads the control group v2 files under one folder, <c>/sys/fs/cgroup</c>
/// where it ships. Each figure is read on its own, and a file that is missing,
/// unreadable or not what v2 writes gives null for its figures rather than a
/// throw. There is no check of the system: the folder is simply absent on
/// Windows and macOS, and v1 lays it out differently, so both read as nulls.
/// </summary>
public sealed class ControlGroupReader
{
    /// <summary>Where Linux mounts the process's own control group under v2.</summary>
    public const string DefaultRoot = "/sys/fs/cgroup";

    private readonly string root;

    public ControlGroupReader() : this(DefaultRoot)
    {
    }

    internal ControlGroupReader(string root) => this.root = root;

    public ControlGroupLimits Read()
    {
        var stat = CpuStat();

        return new ControlGroupLimits(
            CpuLimit(),
            stat?.GetValueOrDefault("nr_periods"),
            stat?.GetValueOrDefault("nr_throttled"),
            stat?.GetValueOrDefault("throttled_usec") is { } usec ? usec / 1_000_000d : null,
            Single("memory.max"),
            Single("memory.current"));
    }

    /// <summary><c>cpu.max</c> is <c>&lt;quota&gt; &lt;period&gt;</c>, or <c>max &lt;period&gt;</c> for no limit.</summary>
    private double? CpuLimit()
    {
        var parts = ReadText("cpu.max")?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts is not { Length: 2 }) return null;

        return TryLong(parts[0], out var quota) && TryLong(parts[1], out var period) && period > 0
            ? (double)quota / period
            : null;
    }

    /// <summary><c>cpu.stat</c> is one <c>&lt;name&gt; &lt;value&gt;</c> per line; a figure missing from it is missing from the answer.</summary>
    private Dictionary<string, long?>? CpuStat()
    {
        var text = ReadText("cpu.stat");
        if (text is null) return null;

        var figures = new Dictionary<string, long?>(StringComparer.Ordinal);
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && TryLong(parts[1], out var value)) figures[parts[0]] = value;
        }

        return figures;
    }

    /// <summary>A file holding one number, or <c>max</c> for none.</summary>
    private long? Single(string file) =>
        ReadText(file) is { } text && TryLong(text, out var value) ? value : null;

    private string? ReadText(string file)
    {
        try
        {
            var path = Path.Combine(root, file);
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static bool TryLong(string text, out long value) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
