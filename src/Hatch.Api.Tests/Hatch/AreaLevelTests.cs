using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>The rule that reads an area's level from its capabilities, with no database: every row of the story's table, then each edge.</summary>
public class AreaLevelTests
{
    private static int Level(params (int Level, bool Holds)[] capabilities) => AreaLevel.Of(capabilities);

    // ---- The story's table ----

    [Fact]
    public void NoCapability_ReadsZero() => Assert.Equal(0, Level());

    [Fact]
    public void OneHoldingAtSeven_ReadsSeven() => Assert.Equal(7, Level((7, true)));

    [Fact]
    public void HoldsAtFourAndFive_WithAFailingSix_ReadsFive() =>
        Assert.Equal(5, Level((4, true), (5, true), (6, false)));

    [Fact]
    public void ACannotTellAtThree_WithAHoldingFive_ReadsTwo() =>
        Assert.Equal(2, Level((3, false), (5, true)));

    // ---- The edges ----

    [Fact]
    public void AFailingCapabilityAtOne_ReadsZero() => Assert.Equal(0, Level((1, false)));

    [Fact]
    public void AFailingCapabilityAtNine_ReadsEight() => Assert.Equal(8, Level((9, false)));

    [Fact]
    public void AHoldingCapabilityAboveAFailingOne_DoesNotLiftTheArea() =>
        Assert.Equal(2, Level((3, false), (9, true), (8, true)));

    [Fact]
    public void ALevelSkipped_IsPassed_SoLongAsSomethingIsWrittenAbove() =>
        Assert.Equal(6, Level((2, true), (6, true)));

    [Fact]
    public void EveryCapabilityHoldingAtNine_ReadsNine() => Assert.Equal(9, Level((1, true), (9, true)));

    [Fact]
    public void TwoCapabilitiesAtOneLevel_OneFailing_StopTheAreaBelowIt() =>
        Assert.Equal(3, Level((4, true), (4, false), (3, true)));

    [Fact]
    public void ALevelOutsideOneToNine_IsIgnored() =>
        Assert.Equal(4, Level((0, false), (10, false), (-1, false), (4, true)));

    [Fact]
    public void OnlyIgnoredLevels_ReadZero() => Assert.Equal(0, Level((0, true), (12, true)));

    // ---- Where it is stopped ----

    [Fact]
    public void StoppedAt_IsTheLowestLevelNotHolding() =>
        Assert.Equal(3, AreaLevel.StoppedAt([(5, false), (3, false), (2, true)]));

    [Fact]
    public void StoppedAt_IsNullWhereEverythingHolds_OrNothingIsWritten()
    {
        Assert.Null(AreaLevel.StoppedAt([(1, true), (9, true)]));
        Assert.Null(AreaLevel.StoppedAt([]));
    }

    [Fact]
    public void StoppedAt_IgnoresALevelOutsideOneToNine() =>
        Assert.Null(AreaLevel.StoppedAt([(0, false), (10, false)]));
}
