using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary><see cref="ClimbVerdict.Judge"/>: which climbs end met, which take a place, and which level is due.</summary>
public class ClimbVerdictTests
{
    private static LadderDto Ladder(params (int Level, string? Files)[] levels) =>
        new(new Dictionary<string, string>(),
            levels.ToDictionary(l => l.Level.ToString(), l => new LadderLevelDto(Name: $"L{l.Level}", Files: l.Files)));

    private static ClimbArea Area(long id, int? level, int goal, bool placed = false, bool filed = false) =>
        new(id, level, goal, new ClimbOpen(placed, filed));

    private static ClimbJudgement Judge(LadderDto ladder, ClimbArea area) => Assert.Single(ClimbVerdict.Judge(ladder, [area], 3));

    private static readonly LadderDto Epics = Ladder((2, "epic"), (3, "epic"), (4, "epic"));

    [Fact]
    public void ANewClimb_TakesAPlace_AndIsDueTheLevelAboveItsOwn_InTheSameRun()
    {
        Assert.Equal(new ClimbJudgement(1, Met: false, NewlyPlaced: true, Due: 2), Judge(Epics, Area(1, 1, 4)));
    }

    [Theory]
    [InlineData(4, 4, false)]
    [InlineData(5, 4, true)]
    public void AnAreaAtOrAboveItsGoal_IsMet_PlacedOrNot(int level, int goal, bool placed)
    {
        Assert.Equal(new ClimbJudgement(1, Met: true, NewlyPlaced: false, Due: null), Judge(Epics, Area(1, level, goal, placed)));
    }

    [Fact]
    public void TheFourthAreaWaits_InTheOrderGiven()
    {
        var judged = ClimbVerdict.Judge(Epics, [Area(4, 1, 4), Area(2, 1, 4), Area(3, 1, 4), Area(1, 1, 4)], 3);

        Assert.Equal([4, 2, 3, 1], judged.Select(j => j.AreaId));
        Assert.Equal([true, true, true, false], judged.Select(j => j.NewlyPlaced));
        Assert.Null(judged[3].Due);
    }

    [Fact]
    public void APlacedClimbKeepsItsPlace_AheadOfAnAreaEarlierInTheOrder()
    {
        var judged = ClimbVerdict.Judge(Epics, [Area(1, 1, 4), Area(2, 1, 4, placed: true)], 1);

        Assert.False(judged[0].NewlyPlaced);
        Assert.Null(judged[0].Due);
        Assert.Equal(2, judged[1].Due);
    }

    [Fact]
    public void AMetClimb_FreesItsPlaceInTheSameRun()
    {
        var judged = ClimbVerdict.Judge(Epics, [Area(1, 4, 4, placed: true), Area(2, 1, 4)], 1);

        Assert.True(judged[0].Met);
        Assert.True(judged[1].NewlyPlaced);
    }

    [Fact]
    public void AHeadingTakesNoPlace()
    {
        var judged = ClimbVerdict.Judge(Epics, [Area(1, null, 4), Area(2, 1, 4)], 1);

        Assert.False(judged[0].NewlyPlaced);
        Assert.True(judged[1].NewlyPlaced);
    }

    [Fact]
    public void AClimbThatHasFiled_FilesNoMore()
    {
        Assert.Null(Judge(Epics, Area(1, 1, 4, placed: true, filed: true)).Due);
    }

    [Fact]
    public void TheLowestLevelThatFilesAnything_IsTheOneDue()
    {
        Assert.Equal(4, Judge(Ladder((2, null), (3, "none"), (4, "epic")), Area(1, 1, 5)).Due);
    }

    [Fact]
    public void AnAmbitionLevel_Waits_EvenWithAnEpicLevelAboveIt()
    {
        Assert.Null(Judge(Ladder((2, "ambition"), (3, "epic")), Area(1, 1, 3)).Due);
    }

    [Fact]
    public void NoLevelUpToTheGoalFilingAnything_Waits()
    {
        Assert.Null(Judge(Ladder((5, "epic")), Area(1, 1, 4)).Due);
    }

    [Fact]
    public void AnAreaWithNoClimb_IsNotJudged_AndTakesNoPlace()
    {
        var judged = ClimbVerdict.Judge(Epics, [new ClimbArea(1, 1, 4, null), Area(2, 1, 4)], 1);

        Assert.Equal(2, Assert.Single(judged).AreaId);
    }
}
