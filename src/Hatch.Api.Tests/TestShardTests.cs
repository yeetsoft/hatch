using System.Reflection;
using Xunit;

namespace Hatch.Api.Tests;

/// <summary>HA-3621: the slices of the suite that the sharded <c>api</c> CI jobs run.</summary>
public class TestShardTests
{
    private static List<(string Collection, int Cases)> Suite()
    {
        // Uneven on purpose: one collection far larger than the rest, and ties.
        var suite = new List<(string, int)> { ("Big", 900) };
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
        var cases = suite.SelectMany(c => Enumerable.Range(0, c.Cases).Select(n => (c.Collection, n))).ToList();
        var union = Enumerable.Range(1, shards)
            .SelectMany(i => TestShard.Select(cases, c => c.Collection, i, shards))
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
            .Select(i => suite.Where(c => assigned[c.Collection] == i).Sum(c => c.Cases))
            .ToList();

        Assert.True(load.Max() - load.Min() <= suite.Max(c => c.Cases), $"loads {string.Join(", ", load)}");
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
