using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary><see cref="ClimbVerdict.Judge"/>: which climbs end, which wait, which take a place, and which level is due.</summary>
public class ClimbVerdictTests
{
    private static LadderDto Ladder(params (int Level, string? Files)[] levels) =>
        new(new Dictionary<string, string>(),
            levels.ToDictionary(l => l.Level.ToString(), l => new LadderLevelDto(Name: $"L{l.Level}", Files: l.Files)));

    /// <summary>A ladder whose levels each give one standard capability, so nothing there waits for shaping.</summary>
    private static LadderDto Standards(params (int Level, string? Files)[] levels) =>
        new(new Dictionary<string, string>(),
            levels.ToDictionary(
                l => l.Level.ToString(),
                l => new LadderLevelDto(Name: $"L{l.Level}", Files: l.Files, Capabilities: [new LadderCapabilityDto(null, $"Standard {l.Level}.", null)])));

    private static ClimbArea Area(
        long id, int? level, int goal, bool placed = false, ClimbCapability[]? capabilities = null, ClimbFiled[]? filed = null) =>
        new(id, level, goal, capabilities ?? [], new ClimbOpen(placed, filed ?? []));

    private static ClimbJudgement Judge(LadderDto ladder, ClimbArea area, bool epicRow = true) =>
        Assert.Single(ClimbVerdict.Judge(ladder, [area], 3, epicRow));

    private static ClimbWait Turn(int level) =>
        new("turn", level, "Waiting for a place: every place for climbs in this project is taken.");

    private static ClimbJudgement Ends(string why) => new(1, why, NewlyPlaced: false, Due: null, Waiting: null);

    private static readonly LadderDto Epics = Standards((2, "epic"), (3, "epic"), (4, "epic"));

    private static readonly ClimbCapability Holds2 = new(2, true);
    private static readonly ClimbCapability Loose2 = new(2, false);
    private static readonly ClimbCapability Loose3 = new(3, false);

    [Fact]
    public void ANewClimb_TakesAPlace_AndIsDueTheLevelAboveItsOwn_InTheSameRun()
    {
        Assert.Equal(new ClimbJudgement(1, End: null, NewlyPlaced: true, Due: 2, Waiting: null), Judge(Epics, Area(1, 1, 4)));
    }

    [Fact]
    public void AnEmptyLadder_EndsIt_EvenForAHeadingThatIsMet()
    {
        Assert.Equal(Ends("no_ladder"), Judge(Ladder(), Area(1, null, 4)));
        Assert.Equal(Ends("no_ladder"), Judge(Ladder(), Area(1, 5, 4, placed: true)));
    }

    [Fact]
    public void AHeading_EndsIt()
    {
        Assert.Equal(Ends("heading"), Judge(Epics, Area(1, null, 4, placed: true)));
    }

    [Theory]
    [InlineData(4, 4, false)]
    [InlineData(5, 4, true)]
    public void AnAreaAtOrAboveItsGoal_IsMet_PlacedOrNot(int level, int goal, bool placed)
    {
        Assert.Equal(Ends("met"), Judge(Epics, Area(1, level, goal, placed)));
    }

    [Fact]
    public void AnOpenIssue_WithACapabilityThatDoesNotHold_LeavesTheClimbAsItIs()
    {
        var judged = Judge(Epics, Area(1, 1, 4, placed: true, capabilities: [Loose2], filed: [new(2, Open: true)]));

        Assert.Equal(new ClimbJudgement(1, End: null, NewlyPlaced: false, Due: null, Waiting: null, Working: 2), judged);
    }

    [Fact]
    public void AClimbThatGoesOn_IsWorkingTheLowestOpenLevelWithACapabilityNotHolding()
    {
        var judged = Judge(Epics, Area(1, 1, 4, placed: true, capabilities: [Holds2, Loose3], filed: [new(4, true), new(2, true), new(3, true)]));

        // Level 2 holds, so its open issue is not what the climb is on.
        Assert.Equal((3, (int?)null), (judged.Working, judged.Due));
    }

    [Fact]
    public void AClimbWithNoPlace_IsWorkingNothing()
    {
        var judged = ClimbVerdict.Judge(
            Epics, [Area(1, 1, 4, capabilities: [Loose2], filed: [new(2, true)]), Area(2, 1, 4, placed: true)], 1, true);

        Assert.Equal(((int?)null, "turn"), (judged[0].Working, judged[0].Waiting?.Why));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnceAFiledLevelHolds_TheNextIsDue_WhetherItsIssueIsOpenOrNot(bool open)
    {
        var judged = Judge(Epics, Area(1, 2, 4, placed: true, capabilities: [Holds2], filed: [new(2, open)]));

        Assert.Equal((3, (ClimbWait?)null), (judged.Due, judged.Waiting));
    }

    [Fact]
    public void AFiledLevelThatHolds_IsPassedOver_WhereTheAreaStillStandsBelowIt()
    {
        Assert.Equal(3, Judge(Epics, Area(1, 1, 4, placed: true, filed: [new(2, false)])).Due);
    }

    [Fact]
    public void TheLowestLevelThatFilesAnything_IsTheOneDue()
    {
        Assert.Equal(4, Judge(Standards((2, null), (3, "none"), (4, "epic")), Area(1, 1, 5)).Due);
    }

    [Fact]
    public void NoLevelUpToTheGoalFilingAnything_EndsIt()
    {
        Assert.Equal(Ends("nothing_left"), Judge(Standards((5, "epic")), Area(1, 1, 4, placed: true)));
    }

    [Theory]
    [InlineData(1, "capability up to it does not hold")]
    [InlineData(2, "capabilities up to it do not hold")]
    public void AFiledLevelNoLongerOpen_Waits_AndSaysHowManyDoNotHold(int loose, string words)
    {
        var capabilities = Enumerable.Repeat(Loose2, loose).Append(Loose3).ToArray();

        var judged = Judge(Epics, Area(1, 1, 4, placed: true, capabilities: capabilities, filed: [new(2, false)]));

        Assert.Null(judged.Due);
        Assert.Equal(
            new ClimbWait("closed", 2, $"The work for Level 2 is no longer open, and {loose} {words}. Save the goal again to file it again."),
            judged.Waiting);
    }

    [Theory]
    [InlineData("epic")]
    [InlineData("ambition")]
    public void ALevelWithNoStandard_AndNothingWrittenThere_WaitsForShaping(string files)
    {
        var judged = Judge(Ladder((2, files), (3, "epic")), Area(1, 1, 3, capabilities: [Loose3]));

        Assert.Null(judged.Due);
        Assert.Equal(new ClimbWait("shaping", 2, "Level 2 needs shaping first: write a capability there."), judged.Waiting);
    }

    [Fact]
    public void ACapabilityWrittenAtTheLevel_IsEnoughToFileIt()
    {
        Assert.Equal(2, Judge(Ladder((2, "epic")), Area(1, 1, 3, capabilities: [Loose2])).Due);
    }

    [Fact]
    public void AStandardWithNoStatement_ShapesNothing()
    {
        var ladder = new LadderDto(
            new Dictionary<string, string>(),
            new Dictionary<string, LadderLevelDto> { ["2"] = new(Files: "epic", Capabilities: [new LadderCapabilityDto("Named", "", null)]) });

        Assert.Equal("shaping", Judge(ladder, Area(1, 1, 2)).Waiting?.Why);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAmbitionLevel_IsDue_WhetherOrNotARowCoversAnEpic(bool epicRow)
    {
        var judged = Judge(Standards((2, "ambition"), (3, "epic")), Area(1, 1, 3), epicRow);

        Assert.Equal(new ClimbJudgement(1, End: null, NewlyPlaced: true, Due: 2, Waiting: null), judged);
    }

    [Fact]
    public void NoRowForAnEpic_Waits()
    {
        var judged = Judge(Epics, Area(1, 1, 4, placed: true), epicRow: false);

        Assert.Null(judged.Due);
        Assert.Equal(new ClimbWait("no_row", 2, "No playbook row covers an epic, so Level 2 cannot be filed."), judged.Waiting);
    }

    [Fact]
    public void TheFourthAreaIsNotPlaced_AndWaitsItsTurn_InTheOrderGiven()
    {
        var judged = ClimbVerdict.Judge(Epics, [Area(4, 1, 4), Area(2, 1, 4), Area(3, 1, 4), Area(1, 1, 4)], 3, true);

        Assert.Equal([4, 2, 3, 1], judged.Select(j => j.AreaId));
        Assert.Equal([true, true, true, false], judged.Select(j => j.NewlyPlaced));
        Assert.Null(judged[3].Due);
        Assert.Equal([null, null, null, Turn(2)], judged.Select(j => j.Waiting));
    }

    [Fact]
    public void ALoweredLimit_StopsNothing_AndStartsNothingUntilThePlacedClimbsAreBelowIt()
    {
        var two = ClimbVerdict.Judge(Epics, [Area(1, 1, 4), Area(2, 1, 4, placed: true), Area(3, 1, 4, placed: true)], 1, true);

        Assert.Equal([null, 2, 2], two.Select(j => j.Due));
        Assert.Equal([Turn(2), null, null], two.Select(j => j.Waiting));

        // One of the two has ended: the other still fills the one place.
        var one = ClimbVerdict.Judge(Epics, [Area(1, 1, 4), Area(2, 4, 4, placed: true), Area(3, 1, 4, placed: true)], 1, true);

        Assert.False(one[0].NewlyPlaced);
        Assert.Equal(Turn(2), one[0].Waiting);
    }

    [Fact]
    public void ARaisedLimit_PlacesTheNextInOrder()
    {
        var judged = ClimbVerdict.Judge(Epics, [Area(1, 1, 4, placed: true), Area(2, 2, 4), Area(3, 1, 4)], 2, true);

        Assert.Equal([false, true, false], judged.Select(j => j.NewlyPlaced));
        Assert.Equal([null, null, Turn(2)], judged.Select(j => j.Waiting));
        Assert.Equal(3, judged[1].Due);
    }

    [Fact]
    public void APlacedClimbKeepsItsPlace_AheadOfAnAreaEarlierInTheOrder()
    {
        var judged = ClimbVerdict.Judge(Epics, [Area(1, 1, 4), Area(2, 1, 4, placed: true)], 1, true);

        Assert.False(judged[0].NewlyPlaced);
        Assert.Null(judged[0].Due);
        Assert.Equal(Turn(2), judged[0].Waiting);
        Assert.Equal(2, judged[1].Due);
    }

    [Fact]
    public void AClimbThatEnds_FreesItsPlaceInTheSameRun()
    {
        var judged = ClimbVerdict.Judge(Epics, [Area(1, 4, 4, placed: true), Area(2, 1, 4)], 1, true);

        Assert.Equal("met", judged[0].End);
        Assert.True(judged[1].NewlyPlaced);
    }

    [Fact]
    public void AClimbThatWaits_TakesNoPlace_PlacedOrNot()
    {
        var ladder = Ladder((2, "epic"));
        var judged = ClimbVerdict.Judge(
            ladder, [Area(1, 1, 2, placed: true), Area(2, 1, 2), Area(3, 1, 2, capabilities: [Loose2])], 1, true);

        Assert.Equal(["shaping", "shaping", null], judged.Select(j => j.Waiting?.Why));
        Assert.Equal([false, false, true], judged.Select(j => j.NewlyPlaced));
        Assert.Equal(2, judged[2].Due);
    }

    [Fact]
    public void AnAreaWithNoClimb_IsNotJudged_AndTakesNoPlace()
    {
        var judged = ClimbVerdict.Judge(Epics, [new ClimbArea(1, 1, 4, [], null), Area(2, 1, 4)], 1, true);

        Assert.Equal(2, Assert.Single(judged).AreaId);
    }
}
