using System.Reflection;
using System.Text.Json;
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
/// <para>Collections are dealt by number of cases, or, with
/// <c>HATCH_TEST_SHARD_TIMES</c> naming a section of <c>test-times.json</c>, by
/// how long their classes took in it (HA-4243). The file is built into this
/// assembly, so it goes where the tests go.</para>
///
/// <para>This is the rule alone, as pure functions, so it needs no host. It
/// must give the same answer in every process that sees the same suite, which
/// is why it weighs in whole numbers and sorts by ordinal name and never by a
/// hash: <c>string.GetHashCode</c> is randomised per process.</para>
/// </summary>
internal static class TestShard
{
    /// <summary>The slice to run, <c>i/n</c> with i from 1. Unset runs everything.</summary>
    public const string Variable = "HATCH_TEST_SHARD";

    /// <summary>A path to write one line to, <c>shard=1/4 ran=3801 of=15211</c>, so CI can add the slices up.</summary>
    public const string ReportVariable = "HATCH_TEST_SHARD_REPORT";

    /// <summary>The section of <c>test-times.json</c> to deal by, such as <c>api</c>. Unset deals by number of cases.</summary>
    public const string TimesVariable = "HATCH_TEST_SHARD_TIMES";

    private const string TimesResource = "test-times.json";

    /// <summary>One section of the times file: each class's time, and the section's sums.</summary>
    public sealed record Times(IReadOnlyDictionary<string, long> Millis, long TotalMillis, long TotalCases);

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
    /// One section of the times file <paramref name="json"/>. A section it
    /// lacks, or one holding no class, throws: dealing by number of cases
    /// instead would still be green, and nobody would see it.
    /// </summary>
    public static Times ReadSection(string json, string section)
    {
        using var document = JsonDocument.Parse(json);
        var sections = document.RootElement.GetProperty("sections");
        if (!sections.TryGetProperty(section, out var classes) || !classes.EnumerateObject().Any())
            throw new ArgumentException(
                $"{TimesVariable} must name a section of {TimesResource} that holds a class; it is '{section}', "
                + $"and the sections are {string.Join(", ", sections.EnumerateObject().Select(s => s.Name))}.");

        var millis = new Dictionary<string, long>(StringComparer.Ordinal);
        long totalMillis = 0, totalCases = 0;
        foreach (var timed in classes.EnumerateObject())
        {
            var time = (long)(timed.Value.GetProperty("seconds").GetDecimal() * 1000);
            millis.Add(timed.Name, time);
            totalMillis += time;
            totalCases += timed.Value.GetProperty("cases").GetInt64();
        }

        return new Times(millis, totalMillis, totalCases);
    }

    /// <summary>Null when <paramref name="section"/> is unset or blank; otherwise that section of the built-in times file.</summary>
    public static Times? Load(string? section)
    {
        if (string.IsNullOrWhiteSpace(section)) return null;

        using var stream = typeof(TestShard).Assembly.GetManifestResourceStream(TimesResource)
            ?? throw new InvalidOperationException($"{TimesResource} is not built into the test assembly.");
        using var reader = new StreamReader(stream);
        return ReadSection(reader.ReadToEnd(), section.Trim());
    }

    /// <summary>
    /// What each collection of <paramref name="cases"/> weighs. With no
    /// <paramref name="times"/>, its number of cases. Otherwise the recorded
    /// milliseconds of its classes, and for a class the times lack, the typical
    /// time per case for each of its cases. Never under a millisecond a case:
    /// the file rounds to a tenth of a second, and the many classes that read
    /// 0.0 would otherwise all land on one shard.
    /// </summary>
    public static List<(string Collection, long Weight)> Weigh<T>(
        IReadOnlyList<T> cases, Func<T, string> collectionOf, Func<T, string> classOf, Times? times)
    {
        long Timed(string name, long count, Times t) =>
            Math.Max(count, t.Millis.TryGetValue(name, out var millis) ? millis : count * t.TotalMillis / t.TotalCases);

        return cases
            .GroupBy(collectionOf, StringComparer.Ordinal)
            .Select(g => (Collection: g.Key, Weight: times is null
                ? g.LongCount()
                : g.GroupBy(classOf, StringComparer.Ordinal).Sum(c => Timed(c.Key, c.LongCount(), times))))
            .ToList();
    }

    /// <summary>
    /// Gives every collection one shard, 1 to <paramref name="shards"/>. Heaviest
    /// first (then by name, ordinal), each to the shard with the least weight so
    /// far and the lowest index on a tie, so the answer depends on the suite
    /// alone and not on the order it was listed in.
    /// </summary>
    public static IReadOnlyDictionary<string, int> Assign(IReadOnlyList<(string Collection, long Weight)> collections, int shards)
    {
        if (shards < 1) throw new ArgumentOutOfRangeException(nameof(shards), shards, "There must be at least one shard.");

        var load = new long[shards];
        var assigned = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var (collection, weight) in collections
            .OrderByDescending(c => c.Weight)
            .ThenBy(c => c.Collection, StringComparer.Ordinal))
        {
            var lightest = 0;
            for (var i = 1; i < shards; i++)
                if (load[i] < load[lightest]) lightest = i;

            load[lightest] += weight;
            assigned.Add(collection, lightest + 1);
        }

        return assigned;
    }

    /// <summary>The cases of <paramref name="cases"/> that fall in shard <paramref name="index"/> of <paramref name="count"/>.</summary>
    public static List<T> Select<T>(
        IReadOnlyList<T> cases, Func<T, string> collectionOf, Func<T, string> classOf, Times? times, int index, int count)
    {
        var assigned = Assign(Weigh(cases, collectionOf, classOf, times), count);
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
    private readonly TestShard.Times? times;

    public ShardedTestFrameworkExecutor(AssemblyName assemblyName, ISourceInformationProvider sourceInformationProvider, IMessageSink diagnosticMessageSink)
        : base(assemblyName, sourceInformationProvider, diagnosticMessageSink)
    {
        // Here, not at the run: a bad value must stop the host before any case starts.
        shard = TestShard.Parse(Environment.GetEnvironmentVariable(TestShard.Variable));
        times = TestShard.Load(Environment.GetEnvironmentVariable(TestShard.TimesVariable));
    }

    protected override void RunTestCases(IEnumerable<IXunitTestCase> testCases, IMessageSink executionMessageSink, ITestFrameworkExecutionOptions executionOptions)
    {
        if (shard is not { } s)
        {
            base.RunTestCases(testCases, executionMessageSink, executionOptions);
            return;
        }

        var all = testCases.ToList();
        var mine = TestShard.Select(
            all,
            c => c.TestMethod.TestClass.TestCollection.DisplayName,
            c => c.TestMethod.TestClass.Class.Name,
            times,
            s.Index,
            s.Count);

        var line = TestShard.ReportLine(s.Index, s.Count, mine.Count, all.Count);
        DiagnosticMessageSink.OnMessage(new DiagnosticMessage(line));
        Console.Error.WriteLine(line);

        var report = Environment.GetEnvironmentVariable(TestShard.ReportVariable);
        if (!string.IsNullOrWhiteSpace(report))
            File.AppendAllText(report, line + Environment.NewLine);

        base.RunTestCases(mine, executionMessageSink, executionOptions);
    }
}
