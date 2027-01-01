using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Where an ambition stands: its stage and the sentence under it, four counts
/// and a list of open epics.
///
/// Each case seeds one capability per fact it pins, so a count of one says
/// which rule put it there. <c>Why</c> is pinned as present or absent, not by
/// its words: the sentence is the page's to reword.
/// </summary>
public class AmbitionsControllerTests
{
    [Fact]
    public async Task OneCapabilityInEachCount_IsCountedOnceEach_WithTheOpenEpicsAndTheLimit()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "the ambition", wipLimit: 3);
        var held = await h.CapabilityAsync(ambition, 1);
        var waiting = await h.CapabilityAsync(ambition, 2);
        var flying = await h.CapabilityAsync(ambition, 3);
        await h.CapabilityAsync(ambition, 4);
        await h.VerdictAsync(held, EfHatchCapabilityVerdict.Holds);

        var waits = await h.FileAsync("epic", "waits", parentId: ambition.Id, rank: 1);
        var free = await h.FileAsync("epic", "free", parentId: ambition.Id, rank: 2);
        await h.AskAsync(waits, "which?", level: QuestionLevels.HoldName);
        await h.ServeAsync(waits, waiting);
        await h.ServeAsync(free, flying);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal(h.Key(ambition), row.Key);
        Assert.Equal("AER", row.ProjectKey);
        Assert.Equal(3, row.Limit);
        Assert.Equal((4, 1, 1, 1, 1), (row.Capabilities, row.Holds, row.WaitsOnPerson, row.InFlight, row.NotStarted));

        Assert.Equal([h.Key(waits), h.Key(free)], row.Open.Select(e => e.Key));
        Assert.Equal([2], row.Open[0].Serves);
        Assert.True(row.Open[0].WaitsOnPerson);
        Assert.NotNull(row.Open[0].Why);
        Assert.Equal([3], row.Open[1].Serves);
        Assert.False(row.Open[1].WaitsOnPerson);
        Assert.Null(row.Open[1].Why);
    }

    [Fact]
    public async Task ALimitThatIsUnset_ReadsAsOne()
    {
        var h = await NewAsync();
        await h.FileAsync("ambition", "a");

        Assert.Equal(1, Assert.Single(await h.ReadAsync()).Limit);
    }

    [Fact]
    public async Task ADoesNotHoldVerdictWithAnOpenEpicServingIt_IsInFlight()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var capability = await h.CapabilityAsync(ambition, 1);
        await h.VerdictAsync(capability, EfHatchCapabilityVerdict.DoesNotHold);
        await h.ServeAsync(await h.FileAsync("epic", "e", parentId: ambition.Id), capability);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((0, 1, 0, 0), (row.Holds, row.InFlight, row.WaitsOnPerson, row.NotStarted));
    }

    [Fact]
    public async Task ACannotTellVerdictWithNoEpic_IsNotStarted()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        await h.VerdictAsync(await h.CapabilityAsync(ambition, 1), EfHatchCapabilityVerdict.CannotTell);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((0, 0, 0, 1), (row.Holds, row.InFlight, row.WaitsOnPerson, row.NotStarted));
    }

    [Fact]
    public async Task ANewerVerdict_ReplacesTheOlderOne()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var capability = await h.CapabilityAsync(ambition, 1);
        await h.VerdictAsync(capability, EfHatchCapabilityVerdict.Holds);
        await h.VerdictAsync(capability, EfHatchCapabilityVerdict.DoesNotHold);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((0, 1), (row.Holds, row.NotStarted));
    }

    [Fact]
    public async Task ARunOfHoldsThatBeganExactlySevenDaysAgo_IsNewlyHolding()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        await h.VerdictAsync(await h.CapabilityAsync(ambition, 1), EfHatchCapabilityVerdict.Holds, Now.AddDays(-7));

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((1, 1), (row.Holds, row.NewlyHolding));
    }

    [Fact]
    public async Task ARunOfHoldsThatBeganSevenDaysAndASecondAgo_IsNotNewlyHolding()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        await h.VerdictAsync(await h.CapabilityAsync(ambition, 1), EfHatchCapabilityVerdict.Holds, Now.AddDays(-7).AddSeconds(-1));

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((1, 0), (row.Holds, row.NewlyHolding));
    }

    [Fact]
    public async Task AnOldRunOfHolds_StaysOldWhenANewHoldsJoinsIt()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var capability = await h.CapabilityAsync(ambition, 1);
        await h.VerdictAsync(capability, EfHatchCapabilityVerdict.Holds, Now.AddDays(-30));
        await h.VerdictAsync(capability, EfHatchCapabilityVerdict.Holds, Now.AddDays(-1));

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((1, 0), (row.Holds, row.NewlyHolding));
    }

    [Theory]
    [InlineData(EfHatchCapabilityVerdict.DoesNotHold)]
    [InlineData(EfHatchCapabilityVerdict.CannotTell)]
    public async Task AVerdictThatIsNotHolds_BetweenTwoHolds_StartsTheRunAgain(string between)
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var capability = await h.CapabilityAsync(ambition, 1);
        await h.VerdictAsync(capability, EfHatchCapabilityVerdict.Holds, Now.AddDays(-30));
        await h.VerdictAsync(capability, between, Now.AddDays(-20));
        await h.VerdictAsync(capability, EfHatchCapabilityVerdict.Holds, Now.AddDays(-1));

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((1, 1), (row.Holds, row.NewlyHolding));
    }

    [Fact]
    public async Task ACapabilityWhoseNewestVerdictIsNotHolds_OrThatWasNeverJudged_IsNotNewlyHolding()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var lost = await h.CapabilityAsync(ambition, 1);
        await h.VerdictAsync(lost, EfHatchCapabilityVerdict.Holds, Now.AddDays(-2));
        await h.VerdictAsync(lost, EfHatchCapabilityVerdict.DoesNotHold, Now.AddDays(-1));
        await h.CapabilityAsync(ambition, 2);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((0, 0), (row.Holds, row.NewlyHolding));
    }

    [Fact]
    public async Task EachAmbition_CountsItsOwnNewlyHolding()
    {
        var h = await NewAsync();
        var first = await h.FileAsync("ambition", "first", rank: 1);
        var second = await h.FileAsync("ambition", "second", rank: 2);
        await h.VerdictAsync(await h.CapabilityAsync(first, 1), EfHatchCapabilityVerdict.Holds, Now.AddDays(-1));
        await h.VerdictAsync(await h.CapabilityAsync(first, 2), EfHatchCapabilityVerdict.Holds, Now.AddDays(-2));
        await h.VerdictAsync(await h.CapabilityAsync(second, 1), EfHatchCapabilityVerdict.Holds, Now.AddDays(-1));
        await h.VerdictAsync(await h.CapabilityAsync(second, 2), EfHatchCapabilityVerdict.Holds, Now.AddDays(-40));

        var rows = await h.ReadAsync();

        Assert.Equal([(2, 2), (2, 1)], rows.Select(r => (r.Holds, r.NewlyHolding)));
    }

    [Fact]
    public async Task AHoldQuestionOnTheAmbition_FoldsOnlyItsOwnPass_AndLeavesEveryOpenEpicBeneathItFlying()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var one = await h.CapabilityAsync(ambition, 1);
        var two = await h.CapabilityAsync(ambition, 2);
        await h.ServeAsync(await h.FileAsync("epic", "one", parentId: ambition.Id), one);
        await h.ServeAsync(await h.FileAsync("epic", "two", parentId: ambition.Id), two);
        await h.AskAsync(ambition, "which way?", level: QuestionLevels.HoldName);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((0, 2), (row.WaitsOnPerson, row.InFlight));
        Assert.All(row.Open, e => Assert.False(e.WaitsOnPerson));
    }

    [Fact]
    public async Task AQuestionAtBuild_FoldsNothing()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var capability = await h.CapabilityAsync(ambition, 1);
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id);
        await h.ServeAsync(epic, capability);
        await h.AskAsync(ambition, "meanwhile?", level: QuestionLevels.BuildName);
        await h.AskAsync(epic, "and this?", level: QuestionLevels.BuildName);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((1, 0), (row.InFlight, row.WaitsOnPerson));
        Assert.False(Assert.Single(row.Open).WaitsOnPerson);
    }

    [Fact]
    public async Task AHoldQuestionOnAStoryBeneathTheEpic_DoesNotFoldTheEpic()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var capability = await h.CapabilityAsync(ambition, 1);
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id);
        await h.ServeAsync(epic, capability);
        await h.AskAsync(await h.FileAsync("story", "s", parentId: epic.Id), "which?", level: QuestionLevels.HoldName);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((1, 0), (row.InFlight, row.WaitsOnPerson));
    }

    [Fact]
    public async Task AnEpicWithHeldSet_IsWaitingOnAPerson()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var capability = await h.CapabilityAsync(ambition, 1);
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id, held: true);
        await h.ServeAsync(epic, capability);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((1, 0), (row.WaitsOnPerson, row.InFlight));
        Assert.NotNull(Assert.Single(row.Open).Why);
    }

    [Fact]
    public async Task ADangerousEpicWithAQuestionAtBuild_IsWaitingOnAPerson()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var capability = await h.CapabilityAsync(ambition, 1);
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id, dangerous: "load test");
        await h.ServeAsync(epic, capability);
        await h.AskAsync(epic, "ready?", level: QuestionLevels.BuildName);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((1, 0), (row.WaitsOnPerson, row.InFlight));
    }

    [Fact]
    public async Task ADangerousEpicWithNoQuestion_IsNotWaiting()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var capability = await h.CapabilityAsync(ambition, 1);
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id, dangerous: "load test");
        await h.ServeAsync(epic, capability);

        Assert.Equal(1, Assert.Single(await h.ReadAsync()).InFlight);
    }

    [Fact]
    public async Task ADangerousEpicUnderAnAmbitionWithAQuestionOnTheAmbition_IsWaitingOnAPerson()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var capability = await h.CapabilityAsync(ambition, 1);
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id, dangerous: "load test");
        await h.ServeAsync(epic, capability);
        await h.AskAsync(ambition, "ready?", level: QuestionLevels.HoldName);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((1, 0), (row.WaitsOnPerson, row.InFlight));
    }

    [Fact]
    public async Task AClosedEpicThatServesACapability_CountsForNothing()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var capability = await h.CapabilityAsync(ambition, 1);
        await h.ServeAsync(await h.FileAsync("epic", "finished", parentId: ambition.Id, statusId: h.Done), capability);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((0, 0, 1), (row.InFlight, row.WaitsOnPerson, row.NotStarted));
        Assert.Empty(row.Open);
    }

    [Fact]
    public async Task ADeferredEpic_CountsAsClosed()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var capability = await h.CapabilityAsync(ambition, 1);
        await h.ServeAsync(await h.FileAsync("epic", "shelved", parentId: ambition.Id, statusId: h.Shelved), capability);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((0, 1), (row.InFlight, row.NotStarted));
        Assert.Empty(row.Open);
    }

    [Fact]
    public async Task ACapabilityServedByOneWaitingEpicAndOneFreeEpic_IsInFlight()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var capability = await h.CapabilityAsync(ambition, 1);
        var waits = await h.FileAsync("epic", "waits", parentId: ambition.Id, held: true);
        var free = await h.FileAsync("epic", "free", parentId: ambition.Id);
        await h.ServeAsync(waits, capability);
        await h.ServeAsync(free, capability);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((1, 0), (row.InFlight, row.WaitsOnPerson));
    }

    [Fact]
    public async Task AnEpicServingTwoCapabilities_ListsBothPositionsAscending()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var first = await h.CapabilityAsync(ambition, 1);
        await h.CapabilityAsync(ambition, 2);
        var third = await h.CapabilityAsync(ambition, 3);
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id);
        await h.ServeAsync(epic, third);
        await h.ServeAsync(epic, first);

        Assert.Equal([1, 3], Assert.Single(Assert.Single(await h.ReadAsync()).Open).Serves);
    }

    [Fact]
    public async Task TwoAmbitionsInTwoProjects_ComeBackTogether_AndProjectIdNarrowsToOne()
    {
        var h = await NewAsync();
        var here = await h.FileAsync("ambition", "here");
        var there = await h.FileAsync("ambition", "there", project: h.Other);
        await h.CapabilityAsync(here, 1);
        await h.CapabilityAsync(there, 1);

        var both = await h.ReadAsync();
        Assert.Equal(["AER", "OPS"], both.Select(r => r.ProjectKey).Order());
        Assert.Equal([h.Key(here), h.Key(there)], both.Select(r => r.Key).Order());

        var one = Assert.Single(await h.ReadAsync(h.Other));
        Assert.Equal(("OPS", h.Key(there)), (one.ProjectKey, one.Key));

        Assert.Equal(2, (await h.ReadAsync(h.ProjectId, h.Other)).Length);
    }

    [Fact]
    public async Task AnAmbitionWithNoCapabilities_HasEveryCountAtZero()
    {
        var h = await NewAsync();
        await h.FileAsync("ambition", "bare");

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((0, 0, 0, 0, 0), (row.Capabilities, row.Holds, row.InFlight, row.WaitsOnPerson, row.NotStarted));
    }

    [Fact]
    public async Task AnAmbitionWithNoOpenEpic_HasAnEmptyOpenList()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        await h.CapabilityAsync(ambition, 1);

        Assert.Empty(Assert.Single(await h.ReadAsync()).Open);
    }

    [Fact]
    public async Task NoAmbitions_IsAnEmptyArray()
    {
        var h = await NewAsync();
        await h.FileAsync("epic", "not an ambition");

        Assert.Empty(await h.ReadAsync());
    }

    [Fact]
    public async Task InsideAGroup_AmbitionsKeepBoardOrder_ColumnThenRankThenId()
    {
        var h = await NewAsync();
        var later = await h.FileAsync("ambition", "later column", statusId: h.Review, rank: 1);
        var lowRank = await h.FileAsync("ambition", "low rank", statusId: h.Verify, rank: 10);
        var earlier = await h.FileAsync("ambition", "earlier column", statusId: h.Verify, rank: 5);
        var tieFirst = await h.FileAsync("ambition", "tie first", statusId: h.Review, rank: 30);
        var tieSecond = await h.FileAsync("ambition", "tie second", statusId: h.Review, rank: 30);

        var rows = await h.ReadAsync();

        Assert.All(rows, r => Assert.Equal("stopped", r.Stage));
        Assert.Equal(new[] { earlier, lowRank, later, tieFirst, tieSecond }.Select(h.Key), rows.Select(r => r.Key));
    }

    // ---- The stage ----

    [Fact]
    public async Task AnAmbitionInATerminalColumn_IsDone()
    {
        var h = await NewAsync();
        await h.FileAsync("ambition", "a", statusId: h.Done);

        await h.AssertStageAsync("done", "It stands in \"done\", which closes work.");
    }

    [Fact]
    public async Task AnAmbitionInADeferredColumn_IsShelved_NotDraft()
    {
        var h = await NewAsync();
        await h.FileAsync("ambition", "a", statusId: h.Shelved);

        await h.AssertStageAsync("shelved", "It stands in \"shelved\" and is set aside until a person moves it.");
    }

    [Fact]
    public async Task AnAmbitionInTheShapingRowsFromColumn_IsShaping()
    {
        var h = await NewAsync();
        await h.FileAsync("ambition", "a", statusId: h.Idea);

        await h.AssertStageAsync("shaping", "It is being shaped into a title, a Specification and capabilities.");
    }

    [Fact]
    public async Task AShapingRowOfAnotherProject_DoesNotShapeThisOne()
    {
        var h = await NewAsync(shapingProject: s => s.Other);
        await h.FileAsync("ambition", "a", statusId: h.Idea);

        Assert.Equal("draft", Assert.Single(await h.ReadAsync()).Stage);
    }

    [Fact]
    public async Task ARow_NamesTheShapingAndStartColumns_ByIdAndName()
    {
        var h = await NewAsync();
        await h.FileAsync("ambition", "a");

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal((h.Idea, "idea"), (row.ShapingStatusId, row.ShapingStatusName));
        Assert.Equal((h.Doing, "doing"), (row.StartStatusId, row.StartStatusName));
    }

    [Fact]
    public async Task AProjectWithNoShapingRow_NamesTheStartColumnOnly()
    {
        var h = await NewAsync(shapingProject: s => s.Other);
        await h.FileAsync("ambition", "a");

        var row = Assert.Single(await h.ReadAsync());

        Assert.Null(row.ShapingStatusId);
        Assert.Null(row.ShapingStatusName);
        Assert.Equal((h.Doing, "doing"), (row.StartStatusId, row.StartStatusName));
    }

    [Fact]
    public async Task AnAmbitionLeftOfImplementationWithNoCapability_IsADraft()
    {
        var h = await NewAsync();
        await h.FileAsync("ambition", "a");

        await h.AssertStageAsync("draft", "It has no capabilities yet.");
    }

    [Fact]
    public async Task AnAmbitionLeftOfImplementationWithACapability_IsReady()
    {
        var h = await NewAsync();
        await h.CapabilityAsync(await h.FileAsync("ambition", "a"), 1);

        await h.AssertStageAsync("ready", "Nothing runs until a person starts it - move it into \"doing\".");
    }

    [Fact]
    public async Task AnAmbitionWhoseBudgetIsSpentBeneathIt_IsBudgetSpent_EvenWhereEveryCapabilityHolds()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a", statusId: h.Doing, budget: 10m);
        await h.VerdictAsync(await h.CapabilityAsync(ambition, 1), EfHatchCapabilityVerdict.Holds);
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id, statusId: h.Done);
        var story = await h.FileAsync("story", "s", parentId: epic.Id, project: h.Other, statusId: h.Done);
        await h.LogAsync(ambition, 4m);
        await h.LogAsync(story, 6m);

        await h.AssertStageAsync("budget spent", "Its budget is spent - raise it or clear it before the next pass.");
    }

    [Fact]
    public async Task ABudgetNotYetReached_LeavesTheAmbitionRunning_AndOneAmbitionsSpendIsNotAnothers()
    {
        var h = await NewAsync();
        var under = await h.FileAsync("ambition", "under", statusId: h.Doing, budget: 10m, rank: 1);
        var over = await h.FileAsync("ambition", "over", statusId: h.Doing, budget: 10m, rank: 2);
        await h.LogAsync(under, 9.99m);
        await h.LogAsync(await h.FileAsync("epic", "e", parentId: over.Id, statusId: h.Done), 50m);

        var rows = await h.ReadAsync();

        Assert.Equal("running", rows.Single(r => r.Key == h.Key(under)).Stage);
        Assert.Equal("budget spent", rows.Single(r => r.Key == h.Key(over)).Stage);
    }

    [Fact]
    public async Task AnAmbitionWhoseEveryCapabilityHolds_IsComplete()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a", statusId: h.Doing);
        await h.VerdictAsync(await h.CapabilityAsync(ambition, 1), EfHatchCapabilityVerdict.Holds);
        await h.VerdictAsync(await h.CapabilityAsync(ambition, 2), EfHatchCapabilityVerdict.Holds);

        await h.AssertStageAsync("complete", "Every capability holds, so a pass has nothing left to do.");
    }

    [Fact]
    public async Task ARunningAmbitionWithAFullRoom_SaysWhatTheQueueSays()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a", statusId: h.Doing);
        await h.CapabilityAsync(ambition, 1);
        await h.FileAsync("epic", "open", parentId: ambition.Id);

        await h.AssertStageAsync("running", "1 of its epics is open, and it runs 1 at once - the next pass runs when one closes");
    }

    [Fact]
    public async Task ARunningAmbitionWithRoom_RunsAsSoonAsARunnerTakesIt()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a", statusId: h.Doing, wipLimit: 2);
        await h.FileAsync("epic", "open", parentId: ambition.Id);

        // No capability, so "every capability holds" is not true of it either.
        await h.AssertStageAsync("running", "A pass runs as soon as a runner takes it.");
    }

    [Fact]
    public async Task AnAmbitionPastTheImplementationColumn_IsStopped()
    {
        var h = await NewAsync();
        await h.FileAsync("ambition", "a", statusId: h.Review);

        await h.AssertStageAsync("stopped", "It stands in \"review\", and a pass runs only in \"doing\".");
    }

    [Fact]
    public async Task OnABoardWithNoImplementationColumn_AnOpenAmbitionIsStopped()
    {
        var h = await NewAsync();
        await h.FileAsync("ambition", "a", statusId: h.Todo);

        // One open column and a terminal one: nothing moves into a review column.
        h.Db.Playbooks.RemoveRange(h.Db.Playbooks);
        h.Db.Statuses.RemoveRange(h.Db.Statuses.Where(s => s.Id != h.Todo && s.Id != h.Done));
        await h.Db.SaveChangesAsync();

        await h.AssertStageAsync("stopped", "It stands in \"todo\", and no column on this board is one a pass runs in.");
    }

    [Fact]
    public async Task AmbitionsComeBackGroupedByStage_WithTheFinishedOnesLast()
    {
        var h = await NewAsync();

        // Filed backwards, with ranks that would order them the wrong way.
        var shelved = await h.FileAsync("ambition", "shelved", statusId: h.Shelved, rank: 1);
        var done = await h.FileAsync("ambition", "done", statusId: h.Done, rank: 2);
        var draft = await h.FileAsync("ambition", "draft", rank: 3);
        var shaping = await h.FileAsync("ambition", "shaping", statusId: h.Idea, rank: 4);
        var readySecond = await h.FileAsync("ambition", "ready second", rank: 6);
        var readyFirst = await h.FileAsync("ambition", "ready first", rank: 5);
        var complete = await h.FileAsync("ambition", "complete", statusId: h.Doing, rank: 7);
        var stopped = await h.FileAsync("ambition", "stopped", statusId: h.Review, rank: 8);
        var running = await h.FileAsync("ambition", "running", statusId: h.Doing, rank: 9);
        var spent = await h.FileAsync("ambition", "spent", statusId: h.Doing, rank: 10, budget: 1m);
        await h.CapabilityAsync(readySecond, 1);
        await h.CapabilityAsync(readyFirst, 1);
        await h.VerdictAsync(await h.CapabilityAsync(complete, 1), EfHatchCapabilityVerdict.Holds);
        await h.LogAsync(spent, 1m);

        var rows = await h.ReadAsync();

        Assert.Equal(
            new[] { spent, running, stopped, complete, readyFirst, readySecond, shaping, draft, done, shelved }.Select(h.Key),
            rows.Select(r => r.Key));
        Assert.Equal(
            ["budget spent", "running", "stopped", "complete", "ready", "ready", "shaping", "draft", "done", "shelved"],
            rows.Select(r => r.Stage));
    }

    [Fact]
    public async Task OpenEpics_ComeBackInRankOrder_AndEachCarriesItsColumn()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var second = await h.FileAsync("epic", "second", parentId: ambition.Id, rank: 20, statusId: h.Doing);
        var first = await h.FileAsync("epic", "first", parentId: ambition.Id, rank: 10);

        var open = Assert.Single(await h.ReadAsync()).Open;

        Assert.Equal([h.Key(first), h.Key(second)], open.Select(e => e.Key));
        Assert.Equal(["todo", "doing"], open.Select(e => e.StatusName));
        Assert.Equal([h.Todo, h.Doing], open.Select(e => e.StatusId));
    }

    [Fact]
    public async Task AnEpicOfAnotherAmbition_IsNotListedAndServesNothingHere()
    {
        var h = await NewAsync();
        var mine = await h.FileAsync("ambition", "mine");
        var theirs = await h.FileAsync("ambition", "theirs");
        var capability = await h.CapabilityAsync(mine, 1);
        await h.ServeAsync(await h.FileAsync("epic", "elsewhere", parentId: theirs.Id), capability);

        var rows = await h.ReadAsync();
        var mineRow = rows.Single(r => r.Key == h.Key(mine));

        Assert.Equal((0, 1), (mineRow.InFlight, mineRow.NotStarted));
        Assert.Empty(mineRow.Open);
        Assert.Empty(Assert.Single(rows.Single(r => r.Key == h.Key(theirs)).Open).Serves);
    }

    // ---- The key filter ----

    [Theory]
    [InlineData(null)]
    [InlineData("doing")]
    public async Task AKey_ReadsTheSameRowAsTheFullList(string? statusName)
    {
        var h = await NewAsync();
        var statusId = statusName == "doing" ? h.Doing : (int?)null;
        var ambition = await h.FileAsync("ambition", "a", statusId: statusId, wipLimit: 2);
        var held = await h.CapabilityAsync(ambition, 1);
        await h.VerdictAsync(held, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(ambition, 2);
        await h.FileAsync("other", "noise");

        var full = Assert.Single(await h.ReadAsync());
        var byKey = Assert.Single(await h.ReadByKeyAsync(h.Key(ambition)));

        Assert.Equal((full.Stage, full.StageWhy, full.Limit, full.Capabilities, full.Holds, full.InFlight, full.WaitsOnPerson, full.NotStarted),
            (byKey.Stage, byKey.StageWhy, byKey.Limit, byKey.Capabilities, byKey.Holds, byKey.InFlight, byKey.WaitsOnPerson, byKey.NotStarted));
    }

    [Fact]
    public async Task AnEpicsKey_GivesAnEmptyArray()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id);

        Assert.Empty(await h.ReadByKeyAsync(h.Key(epic)));
    }

    [Fact]
    public async Task AKeyNamingNoIssue_GivesAnEmptyArray()
    {
        var h = await NewAsync();
        await h.FileAsync("ambition", "a");

        Assert.Empty(await h.ReadByKeyAsync("AER-999"));
    }

    [Fact]
    public async Task AMalformedKey_Is400()
    {
        var h = await NewAsync();

        var result = await h.ReadRawAsync("not-a-key");

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    // ---- What a row says: what it is for, what waits on the reader, what it has cost ----

    [Fact]
    public async Task TheSummary_IsTheDescriptionsFirstSentence_AndEmptyWithNoDescription()
    {
        var h = await NewAsync();
        await h.FileAsync("ambition", "told", rank: 1, description: "# Aim\n\nPeople see their load at a glance. The rest is detail.");
        await h.FileAsync("ambition", "silent", rank: 2);

        var rows = await h.ReadAsync();

        Assert.Equal("People see their load at a glance.", rows.Single(r => r.Title == "told").Summary);
        Assert.Equal("", rows.Single(r => r.Title == "silent").Summary);
    }

    [Fact]
    public async Task TheSummary_IsTheSpecificationsFirstSentence_WhereThereIsOne_AndTheDescriptionsWhereThereIsNone()
    {
        var h = await NewAsync();
        await h.FileAsync("ambition", "both", rank: 1,
            description: "The person wrote this. More.", specification: "Hatch wrote this. More.");
        await h.FileAsync("ambition", "blank", rank: 2,
            description: "The person wrote this. More.", specification: "  \n ");
        await h.FileAsync("ambition", "plain", rank: 3, description: "Only a description. More.");

        var rows = await h.ReadAsync();

        Assert.Equal("Hatch wrote this.", rows.Single(r => r.Title == "both").Summary);
        Assert.Equal("The person wrote this.", rows.Single(r => r.Title == "blank").Summary);
        Assert.Equal("Only a description.", rows.Single(r => r.Title == "plain").Summary);
    }

    [Fact]
    public async Task AnAmbitionWithNoBudget_ReadsItsSpendFromBeneathIt_InAnyProject()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id, statusId: h.Done);
        var story = await h.FileAsync("story", "s", parentId: epic.Id, project: h.Other, statusId: h.Done);
        await h.LogAsync(ambition, 1.25m);
        await h.LogAsync(story, 2m);
        await h.LogAsync(story, null);

        var budget = Assert.Single(await h.ReadAsync()).Budget;

        Assert.Equal((null, 3.25m, 1, false), (budget.BudgetUsd, budget.SpentUsd, budget.UnpricedSessions, budget.Spent));
    }

    [Fact]
    public async Task AnAmbitionWhoseBudgetIsReached_ReadsAsSpent_InAnyColumn()
    {
        var h = await NewAsync();
        var draft = await h.FileAsync("ambition", "draft", statusId: h.Idea, budget: 10m, rank: 1);
        var under = await h.FileAsync("ambition", "under", statusId: h.Todo, budget: 10m, rank: 2);
        await h.LogAsync(draft, 10m);
        await h.LogAsync(under, 4.1m);

        var rows = await h.ReadAsync();

        var reached = rows.Single(r => r.Title == "draft").Budget;
        Assert.Equal((10m, 10m, true), (reached.BudgetUsd, reached.SpentUsd, reached.Spent));
        var notYet = rows.Single(r => r.Title == "under").Budget;
        Assert.Equal((10m, 4.1m, false), (notYet.BudgetUsd, notYet.SpentUsd, notYet.Spent));
    }

    [Fact]
    public async Task TheRowsBudget_IsTheOneItsOwnPageTells()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a", statusId: h.Doing, budget: 8m);
        await h.LogAsync(await h.FileAsync("epic", "e", parentId: ambition.Id), 5m);

        var row = Assert.Single(await h.ReadAsync());

        Assert.Equal(await AmbitionBudget.ReadAsync(h.Db, ambition, default), row.Budget);
    }

    [Fact]
    public async Task Decisions_CountOpenHoldQuestionsOnTheAmbitionItsEpicsAndTheirStories()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id);
        var story = await h.FileAsync("story", "s", parentId: epic.Id);
        await h.AskAsync(ambition, "one?", level: QuestionLevels.HoldName);
        await h.AskAsync(epic, "two?", level: QuestionLevels.HoldName);
        await h.AskAsync(story, "three?", level: QuestionLevels.HoldName);
        await h.AskAsync(story, "four?", level: QuestionLevels.HoldName);

        Assert.Equal(4, Assert.Single(await h.ReadAsync()).Decisions);
    }

    [Fact]
    public async Task Decisions_LeaveOutBuildAndMergeQuestions_AnsweredOnes_AndOnesOnClosedIssues()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id);
        var closed = await h.FileAsync("story", "closed", parentId: epic.Id, statusId: h.Done);
        await h.AskAsync(epic, "counted?", level: QuestionLevels.HoldName);
        await h.AskAsync(epic, "build?", level: QuestionLevels.BuildName);
        await h.AskAsync(epic, "merge?", level: QuestionLevels.MergeName);
        await h.AnswerAsync(await h.AskAsync(epic, "answered?", level: QuestionLevels.HoldName));
        await h.AskAsync(closed, "closed?", level: QuestionLevels.HoldName);

        Assert.Equal(1, Assert.Single(await h.ReadAsync()).Decisions);
    }

    [Fact]
    public async Task Decisions_LeaveOutTheQuestionASplitNames()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id);
        var story = await h.FileAsync("story", "s", parentId: epic.Id);
        var named = await h.AskAsync(story, "split where?", level: QuestionLevels.HoldName);
        await h.AskAsync(story, "counted?", level: QuestionLevels.HoldName);
        var row = await h.Db.Issues.FirstAsync(i => i.Id == story.Id);
        row.SplitAskedAt = Now;
        row.SplitAskedQuestionId = named.Id;
        await h.Db.SaveChangesAsync();

        Assert.Equal(1, Assert.Single(await h.ReadAsync()).Decisions);

        // Answered, it is no longer counted, so nothing is taken off the other one.
        await h.AnswerAsync(named);
        Assert.Equal(1, Assert.Single(await h.ReadAsync()).Decisions);
    }

    [Fact]
    public async Task Decisions_LeaveOutAQuestionOnAParkedTicket_AndCountItWhenItComesBack()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id);
        var story = await h.FileAsync("story", "s", parentId: epic.Id);
        await h.AskAsync(story, "counted?", level: QuestionLevels.HoldName);

        await h.SetPriorityAsync(epic, PriorityLevels.Paused);
        Assert.Equal(0, Assert.Single(await h.ReadAsync()).Decisions);

        await h.SetPriorityAsync(epic, null);
        Assert.Equal(1, Assert.Single(await h.ReadAsync()).Decisions);
    }

    [Fact]
    public async Task AnIssueWithBothAHoldAndBuildQuestions_CountsOnlyTheHoldOne()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id);
        await h.AskAsync(epic, "hold?", level: QuestionLevels.HoldName);
        await h.AskAsync(epic, "build?", level: QuestionLevels.BuildName);
        await h.AskAsync(epic, "build too?", level: QuestionLevels.BuildName);

        Assert.Equal(1, Assert.Single(await h.ReadAsync()).Decisions);
    }

    [Fact]
    public async Task AnAmbitionWithNothingWaiting_HasNoDecisions_AndEachAmbitionCountsItsOwn()
    {
        var h = await NewAsync();
        var quiet = await h.FileAsync("ambition", "quiet", rank: 1);
        var busy = await h.FileAsync("ambition", "busy", rank: 2);
        await h.AskAsync(await h.FileAsync("epic", "e", parentId: busy.Id), "which?", level: QuestionLevels.HoldName);
        await h.AskAsync(await h.FileAsync("epic", "unrelated"), "elsewhere?", level: QuestionLevels.HoldName);

        var rows = await h.ReadAsync();

        Assert.Equal(0, rows.Single(r => r.Key == h.Key(quiet)).Decisions);
        Assert.Equal(1, rows.Single(r => r.Key == h.Key(busy)).Decisions);
    }

    [Fact]
    public async Task Decisions_IgnoreTheProjectFilter_AsTheOpenEpicsDo()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var epic = await h.FileAsync("epic", "e", parentId: ambition.Id, project: h.Other);
        await h.AskAsync(epic, "which?", level: QuestionLevels.HoldName);

        Assert.Equal(1, Assert.Single(await h.ReadAsync(h.ProjectId)).Decisions);
    }

    [Fact]
    public async Task AReadersScope_HidesAQuestionOnAnIssueItCannotSee_ButNotOneBelowAnIssueItCannotSee()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "a");
        var hiddenEpic = await h.FileAsync("epic", "hidden", parentId: ambition.Id, project: h.Other);
        var visibleStory = await h.FileAsync("story", "visible", parentId: hiddenEpic.Id);
        await h.AskAsync(hiddenEpic, "on the hidden epic?", level: QuestionLevels.HoldName);
        await h.AskAsync(await h.FileAsync("story", "hidden story", parentId: hiddenEpic.Id, project: h.Other), "also hidden?", level: QuestionLevels.HoldName);
        await h.AskAsync(visibleStory, "below the hidden epic?", level: QuestionLevels.HoldName);

        Assert.Equal(3, Assert.Single(await h.ReadAsync()).Decisions);

        await using var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var rows = Value(await h.ControllerOn(scoped).GetAmbitions(null, null, default));

        Assert.Equal(1, Assert.Single(rows).Decisions);
    }

    // ---- The harness ----

    private static readonly DateTimeOffset Now = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);

    private class Harness
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required AmbitionsController Ambitions { get; init; }
        public required int ProjectId { get; init; }
        public required int Other { get; init; }
        public required int Idea { get; init; }
        public required int Todo { get; init; }
        public required int Doing { get; init; }
        public required int Review { get; init; }
        public required int Verify { get; init; }
        public required int Done { get; init; }
        public required int Shelved { get; init; }

        private int next = 1;
        private int rank = 1024;

        public async Task<EfHatchIssue> FileAsync(
            string type, string title, int? statusId = null, long? parentId = null, int? project = null,
            int? rank = null, bool held = false, string? dangerous = null, int? wipLimit = null, decimal? budget = null,
            string description = "", string specification = "")
        {
            var issue = new EfHatchIssue
            {
                ProjectId = project ?? ProjectId,
                Number = next++,
                Type = type,
                Title = title,
                Description = description,
                Specification = specification,
                StatusId = statusId ?? Todo,
                Rank = rank ?? this.rank,
                ParentId = parentId,
                Held = held,
                Dangerous = dangerous,
                WipLimit = wipLimit,
                BudgetUsd = budget,
                CreatedBy = "operator",
                CreatedAt = Now,
                UpdatedAt = Now,
            };

            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public async Task<EfHatchCapability> CapabilityAsync(EfHatchIssue ambition, int position)
        {
            var capability = new EfHatchCapability
            {
                IssueId = ambition.Id,
                Position = position,
                Statement = $"capability {position}",
                HowToTell = "look",
                CreatedBy = "operator",
                CreatedAt = Now,
                UpdatedAt = Now,
            };

            Db.Capabilities.Add(capability);
            await Db.SaveChangesAsync();
            return capability;
        }

        public async Task VerdictAsync(EfHatchCapability capability, string verdict, DateTimeOffset? at = null)
        {
            Db.CapabilityVerdicts.Add(new EfHatchCapabilityVerdict
            {
                CapabilityId = capability.Id,
                Verdict = verdict,
                LookedAt = "the page",
                Sha = "abc1234",
                Author = "hatch-agent",
                CreatedAt = at ?? Now,
            });

            await Db.SaveChangesAsync();
        }

        public async Task ServeAsync(EfHatchIssue epic, EfHatchCapability capability)
        {
            Db.CapabilityLinks.Add(new EfHatchCapabilityLink
            {
                CapabilityId = capability.Id,
                IssueId = epic.Id,
                Actor = "operator",
                At = Now,
            });

            await Db.SaveChangesAsync();
        }

        public async Task<EfHatchComment> AskAsync(EfHatchIssue issue, string body, string? level = null)
        {
            var question = new EfHatchComment
            {
                IssueId = issue.Id,
                Author = "hatch-agent",
                Body = body,
                Kind = EfHatchComment.Question,
                Level = level,
                CreatedAt = Now,
            };

            Db.Comments.Add(question);
            await Db.SaveChangesAsync();
            return question;
        }

        public async Task AnswerAsync(EfHatchComment question)
        {
            Db.Comments.Add(new EfHatchComment
            {
                IssueId = question.IssueId,
                Author = "operator",
                Body = "this one",
                AnswersId = question.Id,
                CreatedAt = Now,
            });

            await Db.SaveChangesAsync();
        }

        public async Task LogAsync(EfHatchIssue issue, decimal? cost)
        {
            Db.WorkLog.Add(new EfHatchWorkLogEntry
            {
                IssueId = issue.Id, SessionId = $"s-{Guid.NewGuid():N}",
                StartedAt = Now, EndedAt = Now, DurationMs = 0, CreatedAt = Now, CostUsd = cost,
            });

            await Db.SaveChangesAsync();
        }

        /// <summary>The one ambition's stage and sentence.</summary>
        public async Task AssertStageAsync(string stage, string why)
        {
            var row = Assert.Single(await ReadAsync());

            Assert.Equal((stage, why), (row.Stage, row.StageWhy));
        }

        /// <summary>Sets an issue's own priority, straight to the row.</summary>
        public async Task SetPriorityAsync(EfHatchIssue issue, int? priority)
        {
            issue.Priority = priority;
            await Db.SaveChangesAsync();
        }

        /// <summary>The same controller over another context - one a reader's scope has been put on.</summary>
        public AmbitionsController ControllerOn(HatchContext db) =>
            new(db, new StubActorDirectory(), new MeScopeTests.StubCaller(null, null, null), new FakeTimeProvider(Now));

        public async Task<AmbitionRowDto[]> ReadAsync(params int[] projectIds) =>
            Value(await Ambitions.GetAmbitions(projectIds.Length == 0 ? null : projectIds.ToList(), null, default));

        public async Task<AmbitionRowDto[]> ReadByKeyAsync(string key) =>
            Value(await Ambitions.GetAmbitions(null, key, default));

        public async Task<ActionResult<AmbitionRowDto[]>> ReadRawAsync(string? key) =>
            await Ambitions.GetAmbitions(null, key, default);

        /// <summary>The key of an issue filed here, in whichever of the two projects it went to.</summary>
        public string Key(EfHatchIssue issue) =>
            IssueKey.Format(issue.ProjectId == ProjectId ? "AER" : "OPS", issue.Number);
    }

    /// <summary>
    /// Two projects, and a board with a column to shape in, one to wait in, one
    /// ticked as where code is written, two past it, one to finish in and one to
    /// shelve in - with the row that shapes ambitions out of the first, for
    /// every project unless <paramref name="shapingProject"/> names one.
    /// </summary>
    private static async Task<Harness> NewAsync(Func<(int Here, int Other), int>? shapingProject = null)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var other = new EfHatchProject { Key = "OPS", Name = "Operations", CreatedAt = Now };
        var idea = new EfHatchStatus { Name = "idea", SortOrder = 10 };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsImplementation = true };
        var review = new EfHatchStatus { Name = "review", SortOrder = 35 };
        var verify = new EfHatchStatus { Name = "verify", SortOrder = 33 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        var shelved = new EfHatchStatus { Name = "shelved", SortOrder = 50, IsDeferred = true };
        db.AddRange(project, other, idea, todo, doing, review, verify, done, shelved);
        await db.SaveChangesAsync();

        db.Playbooks.Add(new EfHatchPlaybook
        {
            FromStatusId = idea.Id, ToStatusId = todo.Id, Types = "ambition", Shape = "any", ShapesAmbition = true,
            ProjectId = shapingProject?.Invoke((project.Id, other.Id)), Prompt = "shape it", Model = "sonnet", Effort = "high",
            CreatedAt = Now, UpdatedAt = Now,
        });
        await db.SaveChangesAsync();

        return new Harness
        {
            Db = db,
            Options = options,
            Ambitions = new AmbitionsController(db, new StubActorDirectory(), new MeScopeTests.StubCaller(null, null, null), new FakeTimeProvider(Now)),
            ProjectId = project.Id,
            Other = other.Id,
            Idea = idea.Id,
            Todo = todo.Id,
            Doing = doing.Id,
            Review = review.Id,
            Verify = verify.Id,
            Done = done.Id,
            Shelved = shelved.Id,
        };
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");
}
