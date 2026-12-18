using System.Reflection;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestFramework("Hatch.Api.Tests.ShardedTestFramework", "Hatch.Api.Tests")]

namespace Hatch.Api.Tests;

/// <summary>
/// The rule for HA-3621, where the whole Api suite on one CI job took six
/// minutes past a three minute build: with <c>HATCH_TEST_SHARD=i/n</c> set, a
/// run takes the i-th of n slices of the suite and nothing else. The CI
/// workflow runs four such jobs side by side.
///
/// <para>The unit of work is the test collection, not the case: xUnit runs one
/// collection serially, and cases in one collection (every class is its own,
/// unless it names another) may share state. A collection is never split.</para>
///
/// <para>This is the rule alone, as pure functions, so it needs no host. It
/// must give the same answer in every process that sees the same suite, which
/// is why it sorts by ordinal name and never by a hash: <c>string.GetHashCode</c>
/// is randomised per process.</para>
/// </summary>
internal static class TestShard
{
    /// <summary>The slice to run, <c>i/n</c> with i from 1. Unset runs everything.</summary>
    public const string Variable = "HATCH_TEST_SHARD";

    /// <summary>A path to write one line to, <c>shard=1/4 ran=3801 of=15211</c>, so CI can add the slices up.</summary>
    public const string ReportVariable = "HATCH_TEST_SHARD_REPORT";

    /// <summary>
    /// Null when <paramref name="value"/> is unset or blank: run everything.
    /// A value that is set and wrong throws, never falls back, since a shard
    /// that quietly ran the whole suite would still be green.
    /// </summary>
    public static (int Index, int Count)? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var parts = value.Trim().Split('/');
        if (parts.Length != 2
            || !int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var index)
            || !int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count))
            throw new ArgumentException($"{Variable} must be i/n, such as 1/4; it is '{value}'.");

        if (count < 1 || index < 1 || index > count)
            throw new ArgumentException($"{Variable} must be i/n with 1 <= i <= n; it is '{value}'.");

        return (index, count);
    }

    /// <summary>
    /// Gives every collection one shard, 1 to <paramref name="shards"/>. Largest
    /// first (then by name, ordinal), each to the shard with the fewest cases so
    /// far and the lowest index on a tie, so the answer depends on the suite
    /// alone and not on the order it was listed in.
    /// </summary>
    public static IReadOnlyDictionary<string, int> Assign(IReadOnlyList<(string Collection, int Cases)> collections, int shards)
    {
        if (shards < 1) throw new ArgumentOutOfRangeException(nameof(shards), shards, "There must be at least one shard.");

        var load = new long[shards];
        var assigned = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var (collection, cases) in collections
            .OrderByDescending(c => c.Cases)
            .ThenBy(c => c.Collection, StringComparer.Ordinal))
        {
            var lightest = 0;
            for (var i = 1; i < shards; i++)
                if (load[i] < load[lightest]) lightest = i;

            load[lightest] += cases;
            assigned.Add(collection, lightest + 1);
        }

        return assigned;
    }

    /// <summary>The cases of <paramref name="cases"/> that fall in shard <paramref name="index"/> of <paramref name="count"/>.</summary>
    public static List<T> Select<T>(IReadOnlyList<T> cases, Func<T, string> collectionOf, int index, int count)
    {
        var sizes = cases
            .GroupBy(collectionOf, StringComparer.Ordinal)
            .Select(g => (Collection: g.Key, Cases: g.Count()))
            .ToList();
        var assigned = Assign(sizes, count);
        return cases.Where(c => assigned[collectionOf(c)] == index).ToList();
    }

    /// <summary>The line the report holds.</summary>
    public static string ReportLine(int index, int count, int ran, int of) => $"shard={index}/{count} ran={ran} of={of}";
}

/// <summary>
/// Applied to the assembly above. xUnit ignores a framework it cannot load in
/// silence, so <see cref="TestShardTests"/> reads the attribute back.
/// </summary>
public sealed class ShardedTestFramework : XunitTestFramework
{
    public ShardedTestFramework(IMessageSink messageSink) : base(messageSink) { }

    protected override ITestFrameworkExecutor CreateExecutor(AssemblyName assemblyName) =>
        new ShardedTestFrameworkExecutor(assemblyName, SourceInformationProvider, DiagnosticMessageSink);
}

public sealed class ShardedTestFrameworkExecutor : XunitTestFrameworkExecutor
{
    private readonly (int Index, int Count)? shard;

    public ShardedTestFrameworkExecutor(AssemblyName assemblyName, ISourceInformationProvider sourceInformationProvider, IMessageSink diagnosticMessageSink)
        : base(assemblyName, sourceInformationProvider, diagnosticMessageSink)
    {
        // Here, not at the run: a bad value must stop the host before any case starts.
        shard = TestShard.Parse(Environment.GetEnvironmentVariable(TestShard.Variable));
    }

    protected override void RunTestCases(IEnumerable<IXunitTestCase> testCases, IMessageSink executionMessageSink, ITestFrameworkExecutionOptions executionOptions)
    {
        if (shard is not { } s)
        {
            base.RunTestCases(testCases, executionMessageSink, executionOptions);
            return;
        }

        var all = testCases.ToList();
        var mine = TestShard.Select(all, c => c.TestMethod.TestClass.TestCollection.DisplayName, s.Index, s.Count);

        var line = TestShard.ReportLine(s.Index, s.Count, mine.Count, all.Count);
        DiagnosticMessageSink.OnMessage(new DiagnosticMessage(line));
        Console.Error.WriteLine(line);

        var report = Environment.GetEnvironmentVariable(TestShard.ReportVariable);
        if (!string.IsNullOrWhiteSpace(report))
            File.AppendAllText(report, line + Environment.NewLine);

        base.RunTestCases(mine, executionMessageSink, executionOptions);
    }
}
