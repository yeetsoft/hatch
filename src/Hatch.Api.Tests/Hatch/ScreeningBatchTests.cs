using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>The batch rule on its own: no database, no controller.</summary>
public class ScreeningBatchTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static ScreeningBatch.Candidate C(long id, int minutes, int chars = 10) => new(id, Now.AddMinutes(minutes), chars);

    [Fact]
    public void TheLimits_AreTwentyFiveAndSixtyThousand()
    {
        Assert.Equal(25, ScreeningBatch.Max);
        Assert.Equal(60_000, ScreeningBatch.MaxBodyChars);
    }

    [Fact]
    public void ItTakesTheOldestFirst_AndBreaksATieOnTheId()
    {
        var taken = ScreeningBatch.Take([C(3, 2), C(2, 1), C(1, 1), C(4, 0)]);

        Assert.Equal([4L, 1, 2, 3], taken.Select(c => c.Id));
    }

    [Fact]
    public void ItTakesAtMostTwentyFive()
    {
        var taken = ScreeningBatch.Take(Enumerable.Range(1, 40).Select(i => C(i, i)));

        Assert.Equal(25, taken.Count);
        Assert.Equal(25, taken[^1].Id);
    }

    [Fact]
    public void ItStopsBeforeTheBodiesPassTheLimit_AndASmallerLaterOneDoesNotSlipPast()
    {
        var taken = ScreeningBatch.Take([C(1, 1, 59_000), C(2, 2, 2_000), C(3, 3, 1)]);

        Assert.Equal([1L], taken.Select(c => c.Id));
    }

    [Fact]
    public void ItTakesBodiesThatSumToExactlyTheLimit()
    {
        var taken = ScreeningBatch.Take([C(1, 1, 30_000), C(2, 2, 30_000), C(3, 3, 1)]);

        Assert.Equal([1L, 2], taken.Select(c => c.Id));
    }

    [Fact]
    public void ItAlwaysTakesTheFirst_HoweverLong()
    {
        var taken = ScreeningBatch.Take([C(1, 1, 500_000), C(2, 2)]);

        Assert.Equal([1L], taken.Select(c => c.Id));
    }

    [Fact]
    public void NoRowsIsNoBatch()
    {
        Assert.Empty(ScreeningBatch.Take([]));
    }
}
