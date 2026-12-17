using System.Diagnostics;
using System.Reflection;
using System.Text;
using Hatch.Api.Tests.Hatch;
using Xunit.Sdk;

[assembly: Hatch.Api.Tests.RunWatchdog]

namespace Hatch.Api.Tests;

/// <summary>
/// The rule for HA-3396, where a test host stalls and nothing names the case:
/// shard 1 of the sharded <c>e2e</c> job printed nothing after "A total of 1
/// test files matched" and hit its step's cap, with no failing case, no trx and
/// no hang dump. Blame's 2 minute timer watches one running case, so a host
/// that stops outside a case (the end of a run, a fixture, a native close) is
/// invisible to it, and passing cases print nothing at the default verbosity.
///
/// <para>This is the rule alone, as a pure function of the clock, so it needs
/// no host and no sleeping. <see cref="RunWatchdogAttribute"/> feeds it and
/// acts on the answer.</para>
///
/// <para>The limits nest, innermost first, so the one closest to the stall
/// speaks first and names it (HA-3485): a case's own <c>Deadline</c> budget
/// (150 s, which names the phase) is under its xUnit timeout (160 s), which is
/// under <see cref="CaseLimit"/> (210 s: the budget, the 45 s hard cap on
/// disposing the harness, and a margin), which is under blame's 4 minute limit.
/// <see cref="Limit"/> is a different rule, for a host with no case running at
/// all, and stays at 150 s.</para>
/// </summary>
internal static class RunWatchdog
{
    /// <summary>How long the host may have no test running at all.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(150);

    /// <summary>
    /// How long one e2e case may run: past its 150 s budget, its 160 s xUnit
    /// timeout and the 45 s it may take to dispose the harness, so a case that
    /// fails by its own deadline is never cut while it leaves its evidence.
    /// </summary>
    public static readonly TimeSpan CaseLimit = TimeSpan.FromSeconds(210);

    /// <summary>The only cases the first rule watches; a full <c>make test-api</c> runs other collections beside them.</summary>
    public const string WatchedNamespace = "Hatch.Api.Tests.E2e";

    /// <summary>Whether a case in this namespace is watched for running too long: the e2e namespace and below it, nothing else.</summary>
    public static bool Watches(string? ns) =>
        ns is not null && (ns == WatchedNamespace || ns.StartsWith(WatchedNamespace + ".", StringComparison.Ordinal));

    /// <summary>
    /// Null while all is well, else what stalled. <paramref name="running"/> maps a
    /// running e2e case's name to when it started; <paramref name="idleSince"/> is
    /// when the host last had no test running of any kind, or null while one is
    /// (or before any has); <paramref name="lastCase"/> is the last test to finish.
    /// </summary>
    public static string? Check(
        DateTimeOffset now,
        IReadOnlyDictionary<string, DateTimeOffset> running,
        DateTimeOffset? idleSince,
        string? lastCase = null)
    {
        foreach (var (name, started) in running.OrderBy(c => c.Value))
        {
            var elapsed = now - started;
            if (elapsed >= CaseLimit)
                return $"{name} has been running for {elapsed.TotalSeconds:0}s: the host is stalled in it";
        }

        if (idleSince is { } since && now - since >= Limit)
            return $"no test has run for {(now - since).TotalSeconds:0}s since {lastCase ?? "the last case"}: the host is stalled outside a case";

        return null;
    }
}

/// <summary>
/// Hands <see cref="RunWatchdog"/> the clock. One background timer, started by
/// the first test, looks every 5 seconds; on a stall it writes
/// <c>TestResults/e2e/hung-host.txt</c> (the folder the Upload evidence step
/// already uploads) and fails the host fast, so the run ends with a trx and
/// vstest prints the message, as HA-3380's crash did.
///
/// <para>Applied to the assembly above. xUnit ignores an attribute it cannot
/// use in silence, so <see cref="RunWatchdogTests"/> reads it back.</para>
/// </summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class RunWatchdogAttribute : BeforeAfterTestAttribute
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, List<DateTimeOffset>> Running = [];
    private static int active;
    private static string? lastCase;
    private static DateTimeOffset? idleSince;
    private static Timer? timer;

    public override void Before(MethodInfo methodUnderTest)
    {
        if (Debugger.IsAttached) return;

        lock (Gate)
        {
            active++;
            idleSince = null;
            if (IsWatched(methodUnderTest))
            {
                if (!Running.TryGetValue(NameOf(methodUnderTest), out var starts)) Running[NameOf(methodUnderTest)] = starts = [];
                starts.Add(DateTimeOffset.UtcNow);
            }

            timer ??= new Timer(_ => Tick(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        }
    }

    public override void After(MethodInfo methodUnderTest)
    {
        if (Debugger.IsAttached) return;

        lock (Gate)
        {
            active--;
            lastCase = NameOf(methodUnderTest);
            if (active <= 0) idleSince = DateTimeOffset.UtcNow;

            if (Running.TryGetValue(lastCase, out var starts))
            {
                if (starts.Count > 0) starts.RemoveAt(0);
                if (starts.Count == 0) Running.Remove(lastCase);
            }
        }
    }

    private static bool IsWatched(MethodInfo method) => RunWatchdog.Watches(method.DeclaringType?.Namespace);

    private static string NameOf(MethodInfo method) => $"{method.DeclaringType?.Name}.{method.Name}";

    private static void Tick()
    {
        try
        {
            string? message;
            lock (Gate)
            {
                // The earliest start of each name: the one that has stood still longest.
                var running = Running.ToDictionary(c => c.Key, c => c.Value.Min());
                message = RunWatchdog.Check(DateTimeOffset.UtcNow, running, idleSince, lastCase);
            }

            if (message is null) return;

            Report(message);
            Environment.FailFast(message);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A watchdog that throws must not become a second thing that hangs or kills a healthy run.
            Console.Error.WriteLine($"RunWatchdog: could not check the run: {ex.Message}");
        }
    }

    /// <summary>Writes what the host knew when it stalled. Never throws: failing the host matters more than the file.</summary>
    private static void Report(string message)
    {
        var text = new StringBuilder()
            .AppendLine(message)
            .AppendLine($"At: {DateTimeOffset.UtcNow:O}")
            .AppendLine($"Host process: {Environment.ProcessId}")
            .AppendLine($"ThreadPool: {ThreadPool.ThreadCount} threads, {ThreadPool.PendingWorkItemCount} pending")
            .AppendLine($"Child processes: {string.Join(", ", ChildProcessNames())}")
            .ToString();

        Console.Error.WriteLine(text);

        try
        {
            var directory = Path.Combine(MinimalDatabases.RepositoryRoot(), "src", "Hatch.Api.Tests", "TestResults", "e2e");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "hung-host.txt"), text);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"RunWatchdog: could not write hung-host.txt: {ex.Message}");
        }
    }

    private static string[] ChildProcessNames()
    {
        try
        {
            return Process.GetProcesses()
                .Select(p =>
                {
                    try { return p.ProcessName; }
                    catch { return ""; }
                    finally { p.Dispose(); }
                })
                .Where(n => n.Contains("chrome", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("webkit", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("node", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("MiniBrowser", StringComparison.OrdinalIgnoreCase))
                .GroupBy(n => n)
                .Select(g => $"{g.Key} x{g.Count()}")
                .ToArray();
        }
        catch (Exception ex)
        {
            return [$"unreadable ({ex.Message})"];
        }
    }
}
