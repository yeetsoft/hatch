namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What <see cref="ReadCounter.Cost.Over"/> lists, with no database: the ceiling the board's read-cost test holds
/// the rows Postgres read under.
/// </summary>
public class ReadCounterCeilingTests
{
    [Fact]
    public void ACeiling_ListsATableOverIt_AndATableItDoesNotName_AndNothingElse()
    {
        static ReadCounter.Cost Read(params (string Table, long Rows)[] rows) =>
            new(1, 0, 0, 0, rows.ToDictionary(r => r.Table, r => r.Rows));

        const string ceiling = "Comments=10;Issues=100";

        Assert.Empty(Read(("Comments", 10), ("Issues", 100)).Over(ceiling));
        Assert.Empty(Read(("Comments", 3)).Over(ceiling));
        Assert.Empty(Read().Over(ceiling));

        var one = Assert.Single(Read(("Comments", 10), ("Issues", 101)).Over(ceiling));
        Assert.Contains("Issues", one);
        Assert.Contains("101", one);

        var fresh = Assert.Single(Read(("Comments", 10), ("Projects", 1)).Over(ceiling));
        Assert.Contains("Projects", fresh);

        Assert.Equal(2, Read(("Comments", 11), ("Issues", 100), ("Statuses", 1)).Over(ceiling).Count);
    }
}
