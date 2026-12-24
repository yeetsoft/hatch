using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="ShapingVerdict.Judge"/>: how many waiting shapings may be filed now. Pure, so no board.
/// </summary>
public class ShapingVerdictTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void NothingWaiting_MayFileNothing()
    {
        var verdict = ShapingVerdict.Judge("HA", 5, [], 0, Now);

        Assert.Equal(0, verdict.MayFile);
        Assert.Null(verdict.NextMayFileAt);
        Assert.Contains("no shaping is waiting", verdict.Sentence);
    }

    [Fact]
    public void EightWaiting_AgainstALimitOfFive_MayFileFive()
    {
        var verdict = ShapingVerdict.Judge("HA", 5, [], 8, Now);

        Assert.Equal(5, verdict.MayFile);
        Assert.Equal(8, verdict.Waiting);
        Assert.Null(verdict.NextMayFileAt);
    }

    [Fact]
    public void FewerWaitingThanTheLimitAllows_MayFileThemAll()
    {
        Assert.Equal(2, ShapingVerdict.Judge("HA", 5, [], 2, Now).MayFile);
    }

    [Fact]
    public void WhatTheDayHasFiled_IsTakenFromTheLimit()
    {
        var verdict = ShapingVerdict.Judge("HA", 5, [Now.AddHours(-1), Now.AddHours(-2), Now.AddHours(-3)], 8, Now);

        Assert.Equal(2, verdict.MayFile);
    }

    [Fact]
    public void AFullDay_MayFileNothing_UntilTheOldestFilingIsADayOld()
    {
        var oldest = Now.AddHours(-20);
        var verdict = ShapingVerdict.Judge("HA", 3, [Now.AddHours(-1), oldest, Now.AddHours(-5)], 4, Now);

        Assert.Equal(0, verdict.MayFile);
        Assert.Equal(oldest + FeedVerdict.Day, verdict.NextMayFileAt);
        Assert.Contains(FeedVerdict.Stamp(oldest + FeedVerdict.Day), verdict.Sentence);
    }

    [Fact]
    public void AFiledShapingMoreThanADayOld_NoLongerCounts()
    {
        var verdict = ShapingVerdict.Judge("HA", 2, [Now.AddHours(-25), Now.AddHours(-24), Now.AddHours(-1)], 5, Now);

        Assert.Equal(1, verdict.MayFile);
    }

    [Fact]
    public void ALimitLoweredUnderWhatIsFiled_WaitsForTheFilingWhoseLeavingBringsTheCountUnder()
    {
        var filed = new[] { Now.AddHours(-10), Now.AddHours(-8), Now.AddHours(-6), Now.AddHours(-4) };

        var verdict = ShapingVerdict.Judge("HA", 2, filed, 1, Now);

        Assert.Equal(0, verdict.MayFile);
        Assert.Equal(Now.AddHours(-6) + FeedVerdict.Day, verdict.NextMayFileAt);
    }
}
