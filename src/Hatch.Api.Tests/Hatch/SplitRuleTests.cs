using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>What a split at a blocker moves, over hand-built trees. Ticket 1 is the one being split.</summary>
public class SplitRuleTests
{
    private const long Epic = 1;

    [Fact]
    public void AChainOfThree_MovesWithTheBlockedOne_EachNamingWhatItWaitsOn()
    {
        var plan = Work([Open(2), Open(3), Open(4), Open(5)], [Waits(3, 2), Waits(4, 3)], blocked: [2]);

        AssertMoved(plan, (2, null), (3, 2), (4, 3));
        Assert.Empty(plan.Cut);
        Assert.Null(plan.Conflict);
    }

    [Fact]
    public void AStoryWithOtherWork_IsCutInTwo()
    {
        var plan = Work([Open(2), Open(3, 2), Open(4, 2)], [], blocked: [3]);

        AssertMoved(plan, (3, null));
        Assert.Equal([2], plan.Cut);
    }

    [Fact]
    public void AStoryWithADoneTask_IsCutInTwo_EvenWhereEveryOpenOneMoves()
    {
        var plan = Work([Open(2), Open(3, 2), Done(4, 2)], [], blocked: [3]);

        AssertMoved(plan, (3, null));
        Assert.Equal([2], plan.Cut);
    }

    [Fact]
    public void AStoryWhoseOpenTicketsAllMove_MovesWhole()
    {
        var plan = Work([Open(2), Open(3, 2), Open(4, 2)], [Waits(4, 3)], blocked: [3]);

        AssertMoved(plan, (2, null), (3, null), (4, 3));
        Assert.Empty(plan.Cut);
    }

    [Fact]
    public void AStoryThatMovesWhole_TakesTheOneAboveItWithIt()
    {
        var plan = Work([Open(2), Open(3, 2), Open(4, 3)], [], blocked: [4]);

        AssertMoved(plan, (2, null), (3, null), (4, null));
        Assert.Empty(plan.Cut);
    }

    [Fact]
    public void EverythingUnderABlockedTicket_MovesWithIt_DoneOnesToo()
    {
        var plan = Work([Open(2), Done(3, 2), Open(4, 2)], [], blocked: [2]);

        AssertMoved(plan, (2, null), (3, null), (4, null));
    }

    [Fact]
    public void ATicketWaitingOnAStoryCutInTwo_Moves()
    {
        var plan = Work([Open(2), Open(3, 2), Open(4, 2), Open(5)], [Waits(5, 2)], blocked: [3]);

        AssertMoved(plan, (3, null), (5, 2));
        Assert.Equal([2], plan.Cut);
    }

    [Fact]
    public void AWaitHeldByAStory_MovesTheStoryWhole()
    {
        var plan = Work([Open(2), Open(3), Done(4, 3), Open(5, 3)], [Waits(3, 2)], blocked: [2]);

        AssertMoved(plan, (2, null), (3, 2), (4, null), (5, null));
        Assert.Empty(plan.Cut);
    }

    [Fact]
    public void AWaitOnSomethingAbove_MovesNothing()
    {
        // 3 waits on the story it sits under, which is cut because of 4.
        var plan = Work([Open(2), Open(3, 2), Open(4, 2)], [Waits(3, 2)], blocked: [4]);

        AssertMoved(plan, (4, null));
    }

    [Fact]
    public void ADeferredTicket_NeverMovesOnItsOwn()
    {
        var plan = Work([Open(2), Deferred(3)], [Waits(3, 2)], blocked: [2]);

        AssertMoved(plan, (2, null));
    }

    [Fact]
    public void ADeferredTicketUnderAStoryThatMovesWhole_GoesWithIt()
    {
        var plan = Work([Open(2), Open(3, 2), Deferred(4, 2)], [], blocked: [3]);

        AssertMoved(plan, (2, null), (3, null), (4, null));
    }

    [Fact]
    public void AKeptTicketThatWaitsOnAMovingOne_IsAConflict()
    {
        var plan = Work([Open(2), Open(3)], [Waits(3, 2)], blocked: [2], stays: [3]);

        AssertMoved(plan, (2, null));
        Assert.Equal(new SplitRule.Conflict(3, 2, PartOf: false), plan.Conflict);
    }

    [Fact]
    public void AKeptTicketUnderAMovedOne_IsAConflict()
    {
        var plan = Work([Open(2), Open(3, 2)], [], blocked: [2], stays: [3]);

        Assert.Equal(new SplitRule.Conflict(3, 2, PartOf: true), plan.Conflict);
    }

    [Fact]
    public void AKeptTicketWhoseStoryHoldsTheWait_IsPartOfWhatMoves()
    {
        var plan = Work([Open(2), Open(3), Open(4, 3)], [Waits(3, 2)], blocked: [2], stays: [4]);

        Assert.Equal(new SplitRule.Conflict(4, 3, PartOf: true), plan.Conflict);
    }

    [Fact]
    public void AKeptTicketThatInheritsTheWaitFromAKeptStory_IsAConflict()
    {
        // The story itself is kept, so the task is the first one named: it waits through its story.
        var plan = Work([Open(4, 3), Open(2), Open(3)], [Waits(3, 2)], blocked: [2], stays: [3, 4]);

        Assert.Equal(new SplitRule.Conflict(4, 2, PartOf: false), plan.Conflict);
    }

    [Fact]
    public void AKeptStory_IsCutRatherThanMovedWhole()
    {
        var plan = Work([Open(2), Open(3, 2)], [], blocked: [3], stays: [2]);

        AssertMoved(plan, (3, null));
        Assert.Equal([2], plan.Cut);
        Assert.Null(plan.Conflict);
    }

    [Fact]
    public void EightDone_OneBlocked_AndOneWaiting_MovesTheTwo()
    {
        var rows = Enumerable.Range(2, 8).Select(id => Done(id)).Append(Open(10)).Append(Open(11)).ToArray();

        var plan = Work(rows, [Waits(11, 10)], blocked: [10]);

        AssertMoved(plan, (10, null), (11, 10));
        Assert.Empty(plan.Cut);
        Assert.Null(plan.Conflict);
    }

    [Fact]
    public void ATicketCutThrough_CutsWhatIsAboveIt_AndNeverMoves()
    {
        var plan = SplitRule.Work(
            Epic, [Open(2), Open(3, 2), Open(4, 3), Open(5), Open(6, 2), Open(7)],
            [Waits(5, 4), Waits(6, 3), Waits(7, 2)], [], [], through: 4);

        AssertMoved(plan, (5, 4), (6, 3), (7, 2));
        Assert.Equal([2, 3], plan.Cut.Order());
        Assert.Null(plan.Conflict);
    }

    [Fact]
    public void ATicketCutThrough_IsNotMovedWhole_EvenAsTheOnlyOpenOne()
    {
        var plan = SplitRule.Work(Epic, [Open(2), Open(3, 2)], [], [], [], through: 3);

        Assert.Empty(plan.Moved);
        Assert.Equal([2], plan.Cut);
    }

    [Fact]
    public void ATicketCutThrough_ThatMovesAsPartOfAnother_IsAConflict()
    {
        var plan = SplitRule.Work(Epic, [Open(2), Open(3), Open(4, 3)], [Waits(3, 2)], [2], [], through: 4);

        Assert.Equal(new SplitRule.Conflict(4, 3, PartOf: true), plan.Conflict);
    }

    [Fact]
    public void ATicketNotUnderTheSplitOne_CutsNothing()
    {
        var plan = SplitRule.Work(Epic, [Open(2)], [], [], [], through: Epic);

        Assert.Empty(plan.Moved);
        Assert.Empty(plan.Cut);
    }

    // ---- Helpers ----

    private static SplitRule.Row Open(long id, long parent = Epic) => new(id, parent, Done: false, Deferred: false);

    private static SplitRule.Row Done(long id, long parent = Epic) => new(id, parent, Done: true, Deferred: false);

    private static SplitRule.Row Deferred(long id, long parent = Epic) => new(id, parent, Done: false, Deferred: true);

    private static SplitRule.Edge Waits(long issue, long on) => new(issue, on);

    private static SplitRule.Plan Work(SplitRule.Row[] rows, SplitRule.Edge[] unmet, long[] blocked, long[]? stays = null) =>
        SplitRule.Work(Epic, rows, unmet, blocked, stays ?? []);

    private static void AssertMoved(SplitRule.Plan plan, params (long Id, long? WaitsOn)[] expected) =>
        Assert.Equal(expected, plan.Moved.OrderBy(m => m.Key).Select(m => (m.Key, m.Value)).ToArray());
}
