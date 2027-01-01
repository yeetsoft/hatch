using System.Reflection;
using Xunit;

namespace Hatch.Api.Tests;

/// <summary>HA-3621: the slices of the suite that the sharded <c>api</c> CI jobs run.</summary>
public class TestShardTests
{
    private static List<(string Collection, long Weight)> Suite()
    {
        // Uneven on purpose: one collection far larger than the rest, and ties.
        var suite = new List<(string, long)> { ("Big", 900) };
        for (var i = 0; i < 40; i++) suite.Add(($"Collection {i:00}", 1 + (i * 7) % 23));
        suite.Add(("Tie A", 5));
        suite.Add(("Tie B", 5));
        suite.Add(("Tie C", 5));
        return suite;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void TheShards_AreDisjoint_AndTheirUnionIsEveryCollection(int shards)
    {
        var suite = Suite();
        var assigned = TestShard.Assign(suite, shards);

        Assert.Equal(suite.Count, assigned.Count);
        Assert.All(suite, c => Assert.Contains(c.Collection, assigned.Keys));
        Assert.All(assigned.Values, s => Assert.InRange(s, 1, shards));

        // Selecting each shard from the suite's cases and putting them back together loses and repeats nothing.
        var cases = suite.SelectMany(c => Enumerable.Range(0, (int)c.Weight).Select(n => (c.Collection, n))).ToList();
        var union = Enumerable.Range(1, shards)
            .SelectMany(i => TestShard.Select(cases, c => c.Collection, c => c.Collection, null, i, shards))
            .ToList();
        Assert.Equal(cases.Count, union.Count);
        Assert.Equal(cases.Count, union.Distinct().Count());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(7)]
    public void TheAnswer_DoesNotChange_WhenTheInputIsShuffled(int shards)
    {
        var suite = Suite();
        var expected = TestShard.Assign(suite, shards);

        foreach (var seed in new[] { 1, 2, 3, 4, 5 })
        {
            var random = new Random(seed);
            var shuffled = suite.OrderBy(_ => random.Next()).ToList();
            Assert.Equal(expected.OrderBy(p => p.Key, StringComparer.Ordinal), TestShard.Assign(shuffled, shards).OrderBy(p => p.Key, StringComparer.Ordinal));
        }

        Assert.Equal(expected.OrderBy(p => p.Key, StringComparer.Ordinal), TestShard.Assign(suite.AsEnumerable().Reverse().ToList(), shards).OrderBy(p => p.Key, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(8)]
    public void NoShard_ExceedsTheLightest_ByMoreThanTheLargestCollection(int shards)
    {
        var suite = Suite();
        var assigned = TestShard.Assign(suite, shards);
        var load = Enumerable.Range(1, shards)
            .Select(i => suite.Where(c => assigned[c.Collection] == i).Sum(c => c.Weight))
            .ToList();

        Assert.True(load.Max() - load.Min() <= suite.Max(c => c.Weight), $"loads {string.Join(", ", load)}");
    }

    [Fact]
    public void ATie_GoesToTheLowestShard()
    {
        var assigned = TestShard.Assign([("b", 3), ("a", 3)], 2);

        Assert.Equal(1, assigned["a"]);
        Assert.Equal(2, assigned["b"]);
    }

    [Fact]
    public void OneShard_TakesEverything()
    {
        Assert.All(TestShard.Assign(Suite(), 1).Values, s => Assert.Equal(1, s));
    }

    [Theory]
    [InlineData("0/4")]
    [InlineData("5/4")]
    [InlineData("1/0")]
    [InlineData("a/b")]
    [InlineData("4")]
    [InlineData("1/2/3")]
    [InlineData("-1/4")]
    [InlineData("1/")]
    public void AValue_ThatIsSetAndWrong_Throws(string value)
    {
        Assert.Throws<ArgumentException>(() => TestShard.Parse(value));
    }

    [Theory]
    [InlineData("1/4", 1, 4)]
    [InlineData("4/4", 4, 4)]
    [InlineData(" 2/3 ", 2, 3)]
    [InlineData("1/1", 1, 1)]
    public void AValue_ThatIsRight_IsRead(string value, int index, int count)
    {
        Assert.Equal((index, count), TestShard.Parse(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void AnUnsetVariable_SelectsEverything(string? value)
    {
        Assert.Null(TestShard.Parse(value));
    }

    private static TestShard.Times SixtyCasesAtATenthOfASecond(params (string Class, long Millis)[] more) =>
        new(more.Append(("Known", Millis: 6000L)).ToDictionary(c => c.Item1, c => c.Item2), 6000, 60);

    /// <summary>The weight of each collection, for cases given as (collection, class, how many).</summary>
    private static Dictionary<string, long> Weights(TestShard.Times? times, params (string Collection, string Class, int Cases)[] suite)
    {
        var cases = suite.SelectMany(c => Enumerable.Repeat(c, c.Cases)).ToList();
        return TestShard.Weigh(cases, c => c.Collection, c => c.Class, times).ToDictionary(c => c.Collection, c => c.Weight);
    }

    [Fact]
    public void WithNoTimes_ACollectionWeighsItsCases()
    {
        Assert.Equal(3, Weights(null, ("A", "Known", 3))["A"]);
    }

    [Fact]
    public void AClass_TheTimesLack_WeighsTheTypicalTimePerCase()
    {
        Assert.Equal(300, Weights(SixtyCasesAtATenthOfASecond(), ("A", "New", 3))["A"]);
    }

    [Fact]
    public void ACollection_OfTwoClasses_WeighsBoth()
    {
        var times = SixtyCasesAtATenthOfASecond(("Other", 2500));

        Assert.Equal(8500, Weights(times, ("A", "Known", 60), ("A", "Other", 5))["A"]);
    }

    [Fact]
    public void AClass_RecordedAtNoTime_WeighsAMillisecondACase()
    {
        Assert.Equal(7, Weights(SixtyCasesAtATenthOfASecond(("Quick", 0)), ("A", "Quick", 7))["A"]);
    }

    [Fact]
    public void WithTimes_TheShards_AreDealtByTime_AndEveryCaseIsInOne()
    {
        // By cases, Many is the heavy one; by time, Slow is, and the other two share a shard.
        var times = SixtyCasesAtATenthOfASecond(("Slow", 9000), ("Many", 100), ("Few", 100));
        var cases = new[] { "Slow", "Few", "Few" }.Concat(Enumerable.Repeat("Many", 50)).Select((name, n) => (name, n)).ToList();

        var first = TestShard.Select(cases, c => c.name, c => c.name, times, 1, 2);
        var second = TestShard.Select(cases, c => c.name, c => c.name, times, 2, 2);

        Assert.Equal(["Slow"], first.Select(c => c.name).Distinct());
        Assert.Equal(cases, first.Concat(second).OrderBy(c => c.n));
    }

    [Fact]
    public void ASection_IsRead_AsWholeMilliseconds()
    {
        var times = TestShard.ReadSection("""{"sections":{"api":{"A":{"seconds":0.1,"cases":4},"B":{"seconds":12.3,"cases":6}}}}""", "api");

        Assert.Equal(100, times.Millis["A"]);
        Assert.Equal(12300, times.Millis["B"]);
        Assert.Equal(12400, times.TotalMillis);
        Assert.Equal(10, times.TotalCases);
    }

    [Theory]
    [InlineData("nope")]
    [InlineData("empty")]
    public void ASection_ThatIsMissingOrEmpty_Throws_AndSaysWhich(string section)
    {
        var json = """{"sections":{"api":{"A":{"seconds":0.1,"cases":4}},"empty":{}}}""";

        var thrown = Assert.Throws<ArgumentException>(() => TestShard.ReadSection(json, section));

        Assert.Contains(TestShard.TimesVariable, thrown.Message);
        Assert.Contains($"'{section}'", thrown.Message);
        Assert.Contains("api, empty", thrown.Message);
    }

    [Theory]
    [InlineData("api")]
    [InlineData("phone")]
    [InlineData("wide")]
    public void TheBuiltInFile_HasEachSectionTheWorkflowNames(string section)
    {
        var times = TestShard.Load(section);

        Assert.NotNull(times);
        Assert.NotEmpty(times.Millis);
        Assert.True(times.TotalMillis > 0 && times.TotalCases > 0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void NoSectionNamed_LoadsNoTimes(string? section)
    {
        Assert.Null(TestShard.Load(section));
    }

    [Fact]
    public void ASection_TheBuiltInFileLacks_Throws()
    {
        Assert.Throws<ArgumentException>(() => TestShard.Load("nope"));
    }

    [Fact]
    public void TheReportLine_IsWhatTheWorkflowReads()
    {
        Assert.Equal("shard=1/4 ran=3801 of=15211", TestShard.ReportLine(1, 4, 3801, 15211));
    }

    [Fact]
    public void TheAssembly_NamesTheShardedFramework()
    {
        // xUnit ignores a framework it cannot load in silence; this reads the attribute back.
        var named = typeof(TestShardTests).Assembly.GetCustomAttributesData()
            .Where(d => d.AttributeType == typeof(TestFrameworkAttribute))
            .Select(d => d.ConstructorArguments.Select(a => a.Value?.ToString()).ToArray())
            .Single();

        Assert.Equal(typeof(ShardedTestFramework).FullName, named[0]);
        Assert.Equal(typeof(ShardedTestFramework).Assembly.GetName().Name, named[1]);
        Assert.Same(typeof(ShardedTestFramework), typeof(ShardedTestFramework).Assembly.GetType(named[0]!));
    }
}
