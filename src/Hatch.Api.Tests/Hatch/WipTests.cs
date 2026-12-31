using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The load: how full the WIP section reads on the board, and what
/// <see cref="Wip.Counted"/> says about a single issue - the one helper every
/// later story (HA-89's gate, HA-90's fold, HA-91's zone) calls rather than
/// counting for itself.
/// </summary>
public class WipTests
{
    // ---- The board's wip block ----

    [Fact]
    public async Task StoriesAndBugsInTheSectionCount_TasksDoNot()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);
        await h.IssueAsync("story", h.InReview);
        await h.IssueAsync("task", h.InProgress);

        var wip = (await h.BoardAsync()).Wip;

        Assert.NotNull(wip);
        var slice = wip!.Slices.Single(s => s.Types.SequenceEqual(new[] { "story", "bug" }));
        Assert.Equal(3, slice.Limit);
        Assert.Equal([h.InProgress, h.InReview], wip.StatusIds);
        Assert.Equal(2, slice.Load);
        Assert.Equal(0, slice.ClaimedInbound);
    }

    [Fact]
    public async Task AnEpicInTheSection_CountsTowardTheEpicSliceAndNotTheOther()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.WriteLimitAsync(2, EfHatchWipLimit.Epics);
        await h.IssueAsync("story", h.InProgress);
        await h.IssueAsync("epic", h.InReview);

        var wip = (await h.BoardAsync()).Wip;

        Assert.NotNull(wip);
        var storyBug = wip!.Slices.Single(s => s.Types.SequenceEqual(new[] { "story", "bug" }));
        var epics = wip.Slices.Single(s => s.Types.SequenceEqual(new[] { "epic" }));
        Assert.Equal(1, storyBug.Load);
        Assert.Equal(1, epics.Load);
    }

    [Theory]
    [InlineData(true, 0, 1)]
    [InlineData(false, 1, 0)]
    public async Task AWorkTicketInTheSection_CountsByItsShape(bool hasChildren, int stories, int epics)
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.WriteLimitAsync(2, EfHatchWipLimit.Epics);
        var work = await h.IssueAsync("work", h.InProgress);
        if (hasChildren) await h.IssueAsync("task", h.ToDo, work);

        var wip = (await h.BoardAsync()).Wip;

        Assert.Equal(stories, wip!.Slices.Single(s => s.Types.SequenceEqual(new[] { "story", "bug" })).Load);
        Assert.Equal(epics, wip.Slices.Single(s => s.Types.SequenceEqual(new[] { "epic" })).Load);
    }

    [Fact]
    public async Task TheBoardsCard_SaysWhetherATicketHasChildren()
    {
        var h = await NewAsync();
        var parent = await h.IssueAsync("work", h.InProgress);
        await h.IssueAsync("work", h.ToDo, parent);

        var cards = (await h.BoardAsync()).Issues;

        Assert.True(cards.Single(c => c.StatusId == h.InProgress).HasChildren);
        Assert.False(cards.Single(c => c.StatusId == h.ToDo).HasChildren);
    }

    [Fact]
    public async Task APausedStoryInTheSection_FreesItsSlot()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);
        await h.IssueAsync("story", h.InReview, priority: PriorityLevels.Paused);

        var wip = (await h.BoardAsync()).Wip;

        Assert.Equal(1, wip!.Slices[0].Load);
    }

    [Fact]
    public async Task AStoryInAPausedProject_FreesItsSlot()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);
        await h.IssueAsync("story", h.InReview);
        (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).Priority = ProjectPriorities.Paused;
        await h.Db.SaveChangesAsync();

        var wip = (await h.BoardAsync()).Wip;

        Assert.Equal(0, wip!.Slices[0].Load);
    }

    [Fact]
    public async Task AStoryInALowProject_StillCountsTowardTheLoad()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);
        await h.IssueAsync("story", h.InReview);
        (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).Priority = ProjectPriorities.Low;
        await h.Db.SaveChangesAsync();

        var wip = (await h.BoardAsync()).Wip;

        Assert.Equal(2, wip!.Slices[0].Load);
    }

    [Fact]
    public async Task ABugInTheSection_CountsAsAStoryDoes()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);
        await h.IssueAsync("bug", h.InReview);

        var wip = (await h.BoardAsync()).Wip;

        Assert.Equal(2, wip!.Slices[0].Load);
    }

    [Fact]
    public async Task ALiveClaimInTheFeederColumn_CountsInboundUntilItExpires()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);
        await h.IssueAsync("story", h.InReview);
        var claimed = await h.IssueAsync("story", h.ToDo);
        await h.ClaimAsync(claimed);

        var live = (await h.BoardAsync()).Wip;
        Assert.Equal(3, live!.Slices[0].Load);
        Assert.Equal(1, live.Slices[0].ClaimedInbound);

        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl + 1));

        var expired = (await h.BoardAsync()).Wip;
        Assert.Equal(2, expired!.Slices[0].Load);
        Assert.Equal(0, expired.Slices[0].ClaimedInbound);
    }

    [Fact]
    public async Task ALiveClaimOutsideTheFeederColumn_CountsNothing()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);

        var inBacklog = await h.IssueAsync("story", h.Backlog);
        await h.ClaimAsync(inBacklog);
        var inBreakdown = await h.IssueAsync("story", h.Breakdown);
        await h.ClaimAsync(inBreakdown);
        var taskInToDo = await h.IssueAsync("task", h.ToDo);
        await h.ClaimAsync(taskInToDo);

        var wip = (await h.BoardAsync()).Wip;

        Assert.Equal(0, wip!.Slices[0].Load);
        Assert.Equal(0, wip.Slices[0].ClaimedInbound);
    }

    [Fact]
    public async Task ALiveClaimOnAnEpicInTheFeederColumn_CountsInboundOnTheEpicSlice()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.WriteLimitAsync(2, EfHatchWipLimit.Epics);
        var claimed = await h.IssueAsync("epic", h.ToDo);
        await h.ClaimAsync(claimed);

        var wip = (await h.BoardAsync()).Wip;

        var epics = wip!.Slices.Single(s => s.Types.SequenceEqual(new[] { "epic" }));
        Assert.Equal(1, epics.Load);
        Assert.Equal(1, epics.ClaimedInbound);
    }

    [Fact]
    public async Task CountedMatchesExactlyTheSetTheLoadIsSummedFrom()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var inSection = await h.IssueAsync("story", h.InProgress);
        var claimedInToDo = await h.IssueAsync("story", h.ToDo);
        await h.ClaimAsync(claimedInToDo);
        var unclaimedInToDo = await h.IssueAsync("story", h.ToDo);
        var taskInSection = await h.IssueAsync("task", h.InReview);

        var section = await h.LoadAsync();
        var slice = section!.SliceFor(0, "story")!;

        Assert.True(slice.Counted(await h.EntityAsync(inSection)));
        Assert.True(slice.Counted(await h.EntityAsync(claimedInToDo)));
        Assert.False(slice.Counted(await h.EntityAsync(unclaimedInToDo)));
        Assert.False(slice.Counted(await h.EntityAsync(taskInSection)));
        Assert.Equal(2, slice.Load);
    }

    [Fact]
    public async Task AStoryAndItsBugBothInTheSection_CountAsOneLine()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var story = await h.IssueAsync("story", h.InProgress);
        await h.BugAsync(h.InReview, story);

        var section = await h.LoadAsync();

        Assert.Equal(1, section!.SliceFor(0, "story")!.Load);
    }

    [Fact]
    public async Task AStoryAndItsChildlessWorkTicketBothInTheSection_CountAsOneLine()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var story = await h.IssueAsync("story", h.InProgress);
        await h.IssueAsync("work", h.InReview, story);

        var section = await h.LoadAsync();

        Assert.Equal(1, section!.SliceFor(0, "story")!.Load);
    }

    [Fact]
    public async Task AWorkTicketAndItsWorkChildBothWithChildren_CostTheEpicSliceOneSlot()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var parent = await h.IssueAsync("work", h.InProgress);
        var child = await h.IssueAsync("work", h.InReview, parent);
        await h.IssueAsync("task", h.ToDo, child);

        var section = await h.LoadAsync();

        Assert.Equal(1, section!.SliceFor(0, "epic")!.Load);
        Assert.Equal(0, section.SliceFor(0, "story")!.Load);
    }

    [Fact]
    public async Task AChainCrossingAnUncountedTask_StillCountsAsOneLine()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var grandparent = await h.IssueAsync("story", h.InProgress);
        var task = await h.IssueAsync("task", h.ToDo, grandparent);
        await h.BugAsync(h.InReview, task);

        var section = await h.LoadAsync();

        Assert.Equal(1, section!.SliceFor(0, "story")!.Load);
    }

    [Fact]
    public async Task TwoUnrelatedStoriesInTheSection_CountAsTwo()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);
        await h.IssueAsync("story", h.InReview);

        var section = await h.LoadAsync();

        Assert.Equal(2, section!.SliceFor(0, "story")!.Load);
    }

    [Fact]
    public async Task CountedIsTrueForABugOutsideTheSectionWhoseStoryParentStandsInIt()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var story = await h.IssueAsync("story", h.InProgress);
        var bug = await h.BugAsync(h.ToDo, story);

        var section = await h.LoadAsync();
        var slice = section!.SliceFor(0, "bug")!;

        Assert.True(slice.Counted(await h.EntityAsync(bug)));
    }

    [Fact]
    public async Task ClaimedInboundCountsTheFamilyOnceNotEachMember()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var story = await h.IssueAsync("story", h.InProgress);
        var bug = await h.BugAsync(h.ToDo, story);
        await h.ClaimAsync(bug);

        var section = await h.LoadAsync();

        Assert.Equal(0, section!.SliceFor(0, "story")!.ClaimedInbound);
    }

    [Fact]
    public async Task ClaimedInboundCountsAFamilyHeadingInEvenWhenNeitherIsInTheSectionYet()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var story = await h.IssueAsync("story", h.ToDo);
        var bug = await h.BugAsync(h.ToDo, story);
        await h.ClaimAsync(story);
        await h.ClaimAsync(bug);

        var section = await h.LoadAsync();

        Assert.Equal(1, section!.SliceFor(0, "story")!.ClaimedInbound);
    }

    [Fact]
    public async Task SliceForATask_IsNull()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);

        var section = await h.LoadAsync();

        Assert.Null(section!.SliceFor(0, "task"));
    }

    [Fact]
    public async Task SliceForAWorkTicket_IsChosenByItsShape()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var parent = await h.IssueAsync("work", h.ToDo);
        var child = await h.IssueAsync("work", h.ToDo, parent);

        var section = await h.LoadAsync();

        Assert.Equal(["epic"], section!.SliceFor(parent, "work")!.Types);
        Assert.Equal(["story", "bug"], section.SliceFor(child, "work")!.Types);
        // A ticket being filed is in no tree yet, so it has no children.
        Assert.Equal(["story", "bug"], section.SliceFor(0, "work")!.Types);
    }

    [Fact]
    public async Task AColumnMadeTerminalOrDeferred_DropsOutOfTheSection()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);

        var inReview = await h.Db.Statuses.SingleAsync(s => s.Id == h.InReview);
        inReview.IsTerminal = true;
        await h.Db.SaveChangesAsync();

        var wip = (await h.BoardAsync()).Wip;
        Assert.NotNull(wip);
        Assert.DoesNotContain(h.InReview, wip!.StatusIds);
        Assert.Equal(1, wip.Slices[0].Load);

        var inProgress = await h.Db.Statuses.SingleAsync(s => s.Id == h.InProgress);
        inProgress.IsDeferred = true;
        await h.Db.SaveChangesAsync();

        Assert.Null((await h.BoardAsync()).Wip);
    }

    [Fact]
    public async Task NoLimitRow_MeansNoWip()
    {
        var h = await NewAsync();

        var board = await h.BoardAsync();

        Assert.Null(board.Wip);
    }

    [Fact]
    public async Task ALimitWithNoFlaggedColumn_MeansNoWipButTheRestOfTheBoardIsUnchanged()
    {
        var h = await NewAsync();
        await h.IssueAsync("story", h.ToDo);
        await h.WriteLimitAsync(3);

        var board = await h.BoardAsync();

        Assert.Null(board.Wip);
        Assert.Equal(6, board.Statuses.Count);
        Assert.Single(board.Issues);
        Assert.Equal(h.ToDo, board.Issues[0].StatusId);
    }

    [Fact]
    public async Task FlaggedColumnsWithNoRow_GiveANonNullSectionWithBothLimitsNullAndRealLoads()
    {
        var h = await NewAsync();
        await h.FlagAsync(h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);
        await h.IssueAsync("epic", h.InReview);

        var wip = (await h.BoardAsync()).Wip;

        Assert.NotNull(wip);
        Assert.Equal(2, wip!.Slices.Count);
        Assert.All(wip.Slices, s => Assert.Null(s.Limit));
        var storyBug = wip.Slices.Single(s => s.Types.SequenceEqual(new[] { "story", "bug" }));
        var epics = wip.Slices.Single(s => s.Types.SequenceEqual(new[] { "epic" }));
        Assert.Equal(1, storyBug.Load);
        Assert.Equal(1, epics.Load);
    }

    [Fact]
    public async Task AStrayRowWithOtherTypes_IsIgnored()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        h.Db.WipLimits.Add(new EfHatchWipLimit { Types = "task", Limit = 5 });
        await h.Db.SaveChangesAsync();

        var wip = (await h.BoardAsync()).Wip;

        Assert.Equal(2, wip!.Slices.Count);
    }

    // ---- The sentence ----

    [Fact]
    public void TwoTypes_ReadAsBothJoinedWithAnd()
    {
        Assert.Equal(
            "the WIP section is full - 2 of 2 stories, bugs, and work tickets are in it",
            Wip.Sentence(2, 2, ["story", "bug"]));
    }

    [Fact]
    public void OneType_ReadsAsJustThatOnePluralised()
    {
        Assert.Equal("the WIP section is full - 5 of 5 stories and work tickets are in it", Wip.Sentence(5, 5, ["story"]));
    }

    [Fact]
    public void ThreeTypes_ReadWithAnOxfordComma()
    {
        Assert.Equal(
            "the WIP section is full - 1 of 1 stories, bugs, tasks, and work tickets are in it",
            Wip.Sentence(1, 1, ["story", "bug", "task"]));
    }

    // ---- The load under an epic ----

    [Fact]
    public async Task LoadUnder_CountsAnEpicsDirectStoriesAndBugsInsideTheSection()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var epic = await h.IssueAsync("epic", h.Backlog);
        await h.IssueAsync("story", h.InProgress, epic);
        await h.IssueAsync("bug", h.InReview, epic);

        var section = await h.LoadAsync();

        Assert.Equal(2, section!.LoadUnder(epic));
    }

    [Fact]
    public async Task LoadUnder_CountsAWorkTicketsDirectChildrenInsideTheSection()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var parent = await h.IssueAsync("work", h.Backlog);
        await h.IssueAsync("work", h.InProgress, parent);
        await h.IssueAsync("bug", h.InReview, parent);
        await h.IssueAsync("work", h.Backlog, parent);

        var section = await h.LoadAsync();

        Assert.Equal(2, section!.LoadUnder(parent));
    }

    [Fact]
    public async Task LoadUnder_CountsAStoryClaimedInboundFromAFeederColumn()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var epic = await h.IssueAsync("epic", h.Backlog);
        var claimed = await h.IssueAsync("story", h.ToDo, epic);
        await h.ClaimAsync(claimed);

        var section = await h.LoadAsync();

        Assert.Equal(1, section!.LoadUnder(epic));
    }

    [Fact]
    public async Task LoadUnder_DoesNotCountATaskUnderTheEpic()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var epic = await h.IssueAsync("epic", h.Backlog);
        await h.IssueAsync("task", h.InProgress, epic);

        var section = await h.LoadAsync();

        Assert.Equal(0, section!.LoadUnder(epic));
    }

    [Fact]
    public async Task LoadUnder_DoesNotCountABugUnderOneOfItsStories()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var epic = await h.IssueAsync("epic", h.Backlog);
        var story = await h.IssueAsync("story", h.InProgress, epic);
        await h.BugAsync(h.InReview, story);

        var section = await h.LoadAsync();

        // The bug is the story's line, already counted once under the story -
        // the story, and not the bug, is the epic's direct child.
        Assert.Equal(1, section!.LoadUnder(epic));
    }

    [Fact]
    public async Task LoadUnder_DoesNotCountAStoryInheritingAPauseFromTheEpic()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var epic = await h.IssueAsync("epic", h.Backlog, priority: PriorityLevels.Paused);
        await h.IssueAsync("story", h.InProgress, epic);

        var section = await h.LoadAsync();

        Assert.Equal(0, section!.LoadUnder(epic));
    }

    [Fact]
    public async Task LoadUnder_DoesNotCountAnEpicUnderIt()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var epic = await h.IssueAsync("epic", h.Backlog);
        await h.IssueAsync("epic", h.InProgress, epic);

        var section = await h.LoadAsync();

        Assert.Equal(0, section!.LoadUnder(epic));
    }

    [Fact]
    public async Task LoadUnder_DoesNotCountAnUnclaimedStoryInTheFeederColumn()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var epic = await h.IssueAsync("epic", h.Backlog);
        await h.IssueAsync("story", h.ToDo, epic);

        var section = await h.LoadAsync();

        Assert.Equal(0, section!.LoadUnder(epic));
    }

    [Fact]
    public async Task LoadUnder_DoesNotCountAStoryInADeferredColumn()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var epic = await h.IssueAsync("epic", h.Backlog);

        var todo = await h.Db.Statuses.SingleAsync(s => s.Id == h.ToDo);
        todo.IsDeferred = true;
        await h.Db.SaveChangesAsync();

        var claimed = await h.IssueAsync("story", h.ToDo, epic);
        await h.ClaimAsync(claimed);

        var section = await h.LoadAsync();

        Assert.Equal(0, section!.LoadUnder(epic));
    }

    [Fact]
    public async Task LoadUnder_IsZeroForAnEpicWithNothingCounted()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var epic = await h.IssueAsync("epic", h.Backlog);

        var section = await h.LoadAsync();

        Assert.Equal(0, section!.LoadUnder(epic));
    }

    // ---- EpicsAsync ----

    [Fact]
    public async Task EpicsAsync_ANullLimitIsAbsent()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.Backlog);

        var epics = await Wip.EpicsAsync(h.Db, [epic], default);

        Assert.False(epics.ContainsKey(epic));
    }

    [Fact]
    public async Task EpicsAsync_ASetLimitReadsItself()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.Backlog);
        await h.SetWipLimitAsync(epic, 3);

        var epics = await Wip.EpicsAsync(h.Db, [epic], default);

        Assert.Equal(3, epics[epic].Limit);
    }

    [Fact]
    public async Task EpicsAsync_AReflectionsSetLimitReadsItselfTheSameAsAnEpics()
    {
        var h = await NewAsync();
        var reflection = await h.IssueAsync("reflection", h.Backlog);
        await h.SetWipLimitAsync(reflection, 3);

        var epics = await Wip.EpicsAsync(h.Db, [reflection], default);

        Assert.Equal(3, epics[reflection].Limit);
    }

    [Fact]
    public async Task EpicsAsync_AWorkTicketsSetLimitReadsItselfTheSameAsAnEpics()
    {
        var h = await NewAsync();
        var parent = await h.IssueAsync("work", h.Backlog);
        await h.IssueAsync("work", h.Backlog, parent);
        await h.SetWipLimitAsync(parent, 3);

        var epics = await Wip.EpicsAsync(h.Db, [parent], default);

        Assert.Equal(3, epics[parent].Limit);
    }

    [Fact]
    public async Task EpicsAsync_AParentThatIsAStoryIsAbsent()
    {
        var h = await NewAsync();
        var story = await h.IssueAsync("story", h.Backlog);

        var epics = await Wip.EpicsAsync(h.Db, [story], default);

        Assert.False(epics.ContainsKey(story));
    }

    // ---- The epic's own sentence ----

    [Fact]
    public void EpicSentence_ALoadOfOneReadsIs()
    {
        Assert.Equal(
            "AER-1 is at its limit - 1 of 1 of its stories, bugs, and work tickets is in the WIP section",
            Wip.EpicSentence("AER-1", 1, 1, ["story", "bug"]));
    }

    [Fact]
    public void EpicSentence_ALoadOfTwoReadsAre()
    {
        Assert.Equal(
            "AER-1 is at its limit - 2 of 2 of its stories, bugs, and work tickets are in the WIP section",
            Wip.EpicSentence("AER-1", 2, 2, ["story", "bug"]));
    }

    // ---- Parked work (HA-3445) ----
    //
    // A parked issue waits on a person or on a runner nobody has, and leaves
    // the load the way a paused one does. One case per reason says it parks and
    // frees its slot; one per near miss says the issue keeps its slot.

    private static RunnerDeclaration LiveRunner(string name, string[]? tags = null, string[]? has = null) =>
        new(RepositoryDeclaration.Undeclared, null, false,
            tags is null ? TagDeclaration.Unjudged : TagDeclaration.Of(tags),
            has is null ? HasDeclaration.Unjudged : HasDeclaration.Of(has),
            ModelDeclaration.Unjudged, [], null, name, []);

    private static WipSlice StoriesOf(WipSection? section) => section!.Slices.Single(s => s.Types.SequenceEqual(new[] { "story", "bug" }));

    private static WipSlice EpicsOf(WipSection? section) => section!.Slices.Single(s => s.Types.SequenceEqual(new[] { "epic" }));

    private static async Task<(Harness H, long Moving, long Other)> TwoStoriesAsync(IssueClaims? claims = null)
    {
        var h = await NewAsync(claims);
        await h.WipAsync(3, h.InProgress, h.InReview);
        var moving = await h.IssueAsync("story", h.InProgress);
        var other = await h.IssueAsync("story", h.InProgress);
        return (h, moving, other);
    }

    private static void AssertParked(WipSection? section, long id, string why, int load = 1)
    {
        var slice = StoriesOf(section);
        Assert.Equal(load, slice.Load);
        Assert.Equal(1, slice.Parked);
        Assert.Equal([(id, why)], slice.ParkedIssues);
    }

    private static void AssertNotParked(WipSection? section, int load = 2)
    {
        var slice = StoriesOf(section);
        Assert.Equal(load, slice.Load);
        Assert.Equal(0, slice.Parked);
        Assert.Empty(slice.ParkedIssues);
    }

    [Fact]
    public async Task AHumanWorkStory_IsParkedAndFreesItsSlot()
    {
        var (h, _, parked) = await TwoStoriesAsync();
        await h.MutateAsync(parked, i => i.HumanWork = true);

        AssertParked(await h.LoadAsync(), parked, Wip.WhyHumanWork);
    }

    [Fact]
    public async Task ALocalStory_IsParkedAndFreesItsSlotLikeAHumanOne()
    {
        var (h, _, parked) = await TwoStoriesAsync();
        await h.MutateAsync(parked, i => { i.HumanWork = true; i.HumanWorkLocal = true; });

        AssertParked(await h.LoadAsync(), parked, Wip.WhyHumanWork);
    }

    [Fact]
    public async Task AStoryUnderALocalEpic_InheritsItAndIsParked()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var epic = await h.IssueAsync("epic", h.Backlog);
        await h.MutateAsync(epic, i => { i.HumanWork = true; i.HumanWorkLocal = true; });
        var story = await h.IssueAsync("story", h.InProgress, epic);

        AssertParked(await h.LoadAsync(), story, Wip.WhyHumanWork, load: 0);
    }

    [Fact]
    public async Task AStoryUnderAHumanWorkEpic_InheritsItAndIsParked()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var epic = await h.IssueAsync("epic", h.Backlog);
        await h.MutateAsync(epic, i => i.HumanWork = true);
        var story = await h.IssueAsync("story", h.InProgress, epic);

        AssertParked(await h.LoadAsync(), story, Wip.WhyHumanWork, load: 0);
    }

    [Fact]
    public async Task AnIssueHeldForAPerson_IsParkedAndFreesItsSlot()
    {
        var (h, _, parked) = await TwoStoriesAsync();
        await h.MutateAsync(parked, i => i.Held = true);

        AssertParked(await h.LoadAsync(), parked, Wip.WhyHeld);
    }

    [Fact]
    public async Task AStallOnABoardThatNeverResumes_IsParked()
    {
        var (h, _, parked) = await TwoStoriesAsync(TestClaims.With(stallResumeMinutes: 0));
        await h.MutateAsync(parked, i => i.StalledAt = Now.AddMinutes(-1));

        AssertParked(await h.LoadAsync(), parked, Wip.WhyHeld);
    }

    [Fact]
    public async Task AStallAsOftenAsTheResumeLimit_IsParked()
    {
        var (h, _, parked) = await TwoStoriesAsync();
        await h.MutateAsync(parked, i => i.StalledAt = Now.AddMinutes(-20));
        for (var n = 0; n < TestClaims.StallResumeLimit; n++) await h.DropAsync(parked, Now.AddMinutes(-60 + n));

        AssertParked(await h.LoadAsync(), parked, Wip.WhyHeld);
    }

    [Fact]
    public async Task AStallInsideItsResumeTime_IsNotParked()
    {
        var (h, _, stalled) = await TwoStoriesAsync();
        await h.MutateAsync(stalled, i => i.StalledAt = Now.AddMinutes(-5));
        for (var n = 0; n < TestClaims.StallResumeLimit; n++) await h.DropAsync(stalled, Now.AddMinutes(-60 + n));

        AssertNotParked(await h.LoadAsync());
    }

    [Fact]
    public async Task AStallPastItsWindowButUnderTheLimit_IsNotParked()
    {
        var (h, _, stalled) = await TwoStoriesAsync();
        await h.MutateAsync(stalled, i => i.StalledAt = Now.AddMinutes(-20));
        await h.DropAsync(stalled, Now.AddMinutes(-30));

        AssertNotParked(await h.LoadAsync());
    }

    [Fact]
    public async Task AnUnansweredHoldQuestion_ParksTheIssue()
    {
        var (h, _, parked) = await TwoStoriesAsync();
        await h.AskAsync(parked, QuestionLevels.HoldName);

        AssertParked(await h.LoadAsync(), parked, Wip.WhyQuestion);
    }

    [Fact]
    public async Task AnAnsweredHoldQuestion_ParksNothing()
    {
        var (h, _, answered) = await TwoStoriesAsync();
        await h.AskAsync(answered, QuestionLevels.HoldName, answered: true);

        AssertNotParked(await h.LoadAsync());
    }

    [Theory]
    [InlineData(QuestionLevels.BuildName)]
    [InlineData(QuestionLevels.MergeName)]
    public async Task AQuestionBelowHold_LetsTheWorkMoveSoItIsNotParked(string level)
    {
        var (h, _, asked) = await TwoStoriesAsync();
        await h.AskAsync(asked, level);

        AssertNotParked(await h.LoadAsync());
    }

    [Fact]
    public async Task ADangerousIssueWithAnyOpenQuestion_IsParked()
    {
        var (h, _, parked) = await TwoStoriesAsync();
        await h.MutateAsync(parked, i => i.Dangerous = "load testing");
        await h.AskAsync(parked, QuestionLevels.BuildName);

        AssertParked(await h.LoadAsync(), parked, Wip.WhyQuestion);
    }

    [Fact]
    public async Task ADangerousIssueWithNoQuestion_IsNotParked()
    {
        var (h, _, dangerous) = await TwoStoriesAsync();
        await h.MutateAsync(dangerous, i => i.Dangerous = "load testing");

        AssertNotParked(await h.LoadAsync());
    }

    [Fact]
    public async Task AnIssueEveryLiveRunnerIsOmittedFrom_IsParked()
    {
        var (h, _, parked) = await TwoStoriesAsync();
        await h.OmitAsync(parked, "runner-a", "runner-b");

        AssertParked(await h.LoadAsync([LiveRunner("runner-a"), LiveRunner("runner-b")]), parked, Wip.WhyNoRunner);
    }

    [Fact]
    public async Task AnIssueOneLiveRunnerIsNotOmittedFrom_IsNotParked()
    {
        var (h, _, omitted) = await TwoStoriesAsync();
        await h.OmitAsync(omitted, "runner-a");

        AssertNotParked(await h.LoadAsync([LiveRunner("runner-a"), LiveRunner("runner-b")]));
    }

    [Fact]
    public async Task AnIssueOmittedFromAnAncestor_InheritsTheOmission()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var epic = await h.IssueAsync("epic", h.Backlog);
        await h.OmitAsync(epic, "runner-a");
        var story = await h.IssueAsync("story", h.InProgress, epic);

        AssertParked(await h.LoadAsync([LiveRunner("runner-a")]), story, Wip.WhyNoRunner, load: 0);
    }

    [Fact]
    public async Task AnIssueNeedingATagEveryLiveRunnerLacks_IsParked()
    {
        var (h, _, parked) = await TwoStoriesAsync();
        await h.MutateAsync(parked, i => i.RunnerTags = RunnerTagColumn.Write(["gpu"]));

        AssertParked(await h.LoadAsync([LiveRunner("runner-a", tags: ["macos"]), LiveRunner("runner-b", tags: [])]), parked, Wip.WhyNoRunner);
    }

    [Fact]
    public async Task AnIssueNeedingATagOneLiveRunnerHas_IsNotParked()
    {
        var (h, _, tagged) = await TwoStoriesAsync();
        await h.MutateAsync(tagged, i => i.RunnerTags = RunnerTagColumn.Write(["gpu"]));

        AssertNotParked(await h.LoadAsync([LiveRunner("runner-a", tags: ["macos"]), LiveRunner("runner-b", tags: ["gpu"])]));
    }

    [Fact]
    public async Task ATagTheColumnItselfAsks_ParksAnIssueStandingInIt()
    {
        var (h, moving, other) = await TwoStoriesAsync();
        await h.TagColumnAsync(h.InProgress, "xcode");

        var slice = StoriesOf(await h.LoadAsync([LiveRunner("runner-a", tags: ["macos"])]));

        Assert.Equal(0, slice.Load);
        Assert.Equal([moving, other], slice.ParkedIssues.Select(p => p.Id).Order());
        Assert.All(slice.ParkedIssues, p => Assert.Equal(Wip.WhyNoRunner, p.Why));
    }

    [Fact]
    public async Task ARunnerThatDeclaredNoTags_IsNeverCountedAsLackingOne()
    {
        var (h, _, tagged) = await TwoStoriesAsync();
        await h.MutateAsync(tagged, i => i.RunnerTags = RunnerTagColumn.Write(["gpu"]));

        AssertNotParked(await h.LoadAsync([LiveRunner("runner-a")]));
    }

    [Fact]
    public async Task AnIssueNeedingADependencyEveryLiveRunnerLacks_IsParked()
    {
        var (h, moving, other) = await TwoStoriesAsync();
        await h.RequireAsync("dotnet", "10");

        var slice = StoriesOf(await h.LoadAsync([LiveRunner("runner-a", has: ["node@22"]), LiveRunner("runner-b", has: ["dotnet@9"])]));

        // Both stories sit in the one project, so its requirement parks both.
        Assert.Equal(0, slice.Load);
        Assert.Equal([moving, other], slice.ParkedIssues.Select(p => p.Id).Order());
        Assert.All(slice.ParkedIssues, p => Assert.Equal(Wip.WhyNoRunner, p.Why));
    }

    [Fact]
    public async Task AnIssueNeedingADependencyOneLiveRunnerHas_IsNotParked()
    {
        var (h, _, _) = await TwoStoriesAsync();
        await h.RequireAsync("dotnet", "10");

        AssertNotParked(await h.LoadAsync([LiveRunner("runner-a", has: ["node@22"]), LiveRunner("runner-b", has: ["dotnet@11"])]));
    }

    [Fact]
    public async Task AnInvalidDependencyFile_ParksForARunnerThatJudgesHasAndNotOtherwise()
    {
        var (h, _, _) = await TwoStoriesAsync();
        await h.RequireAsync(invalid: true);

        Assert.Equal(2, StoriesOf(await h.LoadAsync([LiveRunner("runner-a", has: ["dotnet@10"])])).Parked);
        AssertNotParked(await h.LoadAsync([LiveRunner("runner-a")]));
    }

    [Fact]
    public async Task WithNoLiveRunner_NothingIsParkedForWantOfOne()
    {
        var (h, _, omitted) = await TwoStoriesAsync();
        await h.OmitAsync(omitted, "runner-a");

        AssertNotParked(await h.LoadAsync([]));
    }

    [Fact]
    public async Task ARunnerWhoseDeclarationIsRefused_IsNotPartOfTheFleetTheTestJudges()
    {
        var (h, _, omitted) = await TwoStoriesAsync();
        await h.OmitAsync(omitted, "runner-a");
        var mineWithNoOwner = LiveRunner("runner-b") with { Mine = true };

        // runner-b would take it, but its own scan is refused, so it is not a runner that could.
        AssertParked(await h.LoadAsync([LiveRunner("runner-a"), mineWithNoOwner]), omitted, Wip.WhyNoRunner);
    }

    [Fact]
    public async Task TheBoardsFleet_IsTheLiveRunnersTheDispatcherReads()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);
        var omitted = await h.IssueAsync("story", h.InProgress);
        await h.OmitAsync(omitted, "runner-a");
        await h.BeatAsync("runner-a", Now);
        await h.BeatAsync("runner-gone", Now.AddHours(-3));

        var slice = (await h.BoardAsync()).Wip!.Slices[0];

        // runner-gone could take it, but it is not live: the one live runner is omitted.
        Assert.Equal(1, slice.Load);
        Assert.Equal(1, slice.Parked);
        var card = Assert.Single(slice.ParkedIssues!);
        Assert.Equal(Wip.WhyNoRunner, card.Why);
    }

    [Fact]
    public async Task TheScanLoad_ReadsTheFleetWithItAndParksAgainstIt()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);
        var omitted = await h.IssueAsync("story", h.InProgress);
        await h.OmitAsync(omitted, "runner-a");
        await h.BeatAsync("runner-a", Now);

        var load = await h.Dispatch.LoadAsync(ScanCaller.Queue, default);

        Assert.Equal(["runner-a"], load.Fleet.Select(d => d.Name));
        Assert.Equal(["runner-a"], (await h.Dispatch.LiveFleetAsync(default)).Select(d => d.Name));
        Assert.NotNull(load.Joined);
        Assert.Equal(1, StoriesOf(load.Wip).Parked);
        Assert.Equal(1, StoriesOf(load.Wip).Load);
    }

    // ---- Parked, by family ----

    [Fact]
    public async Task AStoryWhoseOpenTasksAreAllParked_IsParked()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var story = await h.IssueAsync("story", h.InProgress);
        var one = await h.IssueAsync("task", h.InProgress, story);
        var two = await h.IssueAsync("task", h.InProgress, story);
        await h.MutateAsync(one, i => i.Held = true);
        await h.MutateAsync(two, i => i.HumanWork = true);

        AssertParked(await h.LoadAsync(), story, Wip.WhyChildren, load: 0);
    }

    [Fact]
    public async Task AStoryWithOneTaskThatCanMove_IsNotParked()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var story = await h.IssueAsync("story", h.InProgress);
        var held = await h.IssueAsync("task", h.InProgress, story);
        await h.IssueAsync("task", h.InProgress, story);
        await h.MutateAsync(held, i => i.Held = true);

        AssertNotParked(await h.LoadAsync(), load: 1);
    }

    [Fact]
    public async Task AStoryWithAFinishedTaskAndAParkedOne_IsParked()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var story = await h.IssueAsync("story", h.InProgress);
        await h.IssueAsync("task", h.Done, story);
        var held = await h.IssueAsync("task", h.InProgress, story);
        await h.MutateAsync(held, i => i.Held = true);

        AssertParked(await h.LoadAsync(), story, Wip.WhyChildren, load: 0);
    }

    [Fact]
    public async Task AShelvedTaskIsAnOpenChildThatIsNotParked_SoItKeepsItsStory()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var shelved = new EfHatchStatus { Name = "shelved", SortOrder = 70, IsDeferred = true };
        h.Db.Statuses.Add(shelved);
        await h.Db.SaveChangesAsync();
        var story = await h.IssueAsync("story", h.InProgress);
        await h.IssueAsync("task", shelved.Id, story);
        var held = await h.IssueAsync("task", h.InProgress, story);
        await h.MutateAsync(held, i => i.Held = true);

        AssertNotParked(await h.LoadAsync(), load: 1);
    }

    [Fact]
    public async Task AnEpicWhoseOpenChildrenAreAllParked_IsParked()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.WriteLimitAsync(2, EfHatchWipLimit.Epics);
        var epic = await h.IssueAsync("epic", h.InProgress);
        var one = await h.IssueAsync("story", h.Backlog, epic);
        var two = await h.IssueAsync("story", h.Backlog, epic);
        await h.MutateAsync(one, i => i.HumanWork = true);
        await h.MutateAsync(two, i => i.Held = true);

        var slice = EpicsOf(await h.LoadAsync());

        Assert.Equal(0, slice.Load);
        Assert.Equal([(epic, Wip.WhyChildren)], slice.ParkedIssues);
    }

    [Fact]
    public async Task AnEpicOverAWorkTicketWhoseChildrenAreHumanWorkAndDeferred_IsParked()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.WriteLimitAsync(2, EfHatchWipLimit.Epics);
        var shelved = new EfHatchStatus { Name = "shelved", SortOrder = 70, IsDeferred = true };
        h.Db.Statuses.Add(shelved);
        await h.Db.SaveChangesAsync();
        var epic = await h.IssueAsync("epic", h.InProgress);
        var work = await h.IssueAsync("work", h.Backlog, epic);
        var human = await h.IssueAsync("story", h.Backlog, work);
        await h.IssueAsync("story", shelved.Id, work);
        await h.MutateAsync(human, i => i.HumanWork = true);

        var slice = EpicsOf(await h.LoadAsync());

        Assert.Equal(0, slice.Load);
        Assert.Equal([(epic, Wip.WhyChildren)], slice.ParkedIssues);
    }

    [Fact]
    public async Task AnEpicWithOneChildThatCanMove_IsNotParked()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.WriteLimitAsync(2, EfHatchWipLimit.Epics);
        var epic = await h.IssueAsync("epic", h.InProgress);
        var held = await h.IssueAsync("story", h.Backlog, epic);
        await h.IssueAsync("story", h.Backlog, epic);
        await h.MutateAsync(held, i => i.Held = true);

        var slice = EpicsOf(await h.LoadAsync());

        Assert.Equal(1, slice.Load);
        Assert.Equal(0, slice.Parked);
    }

    [Fact]
    public async Task AParkedStoryLeavesItsEpicsOwnCount()
    {
        var h = await NewAsync();
        await h.WipAsync(5, h.InProgress, h.InReview);
        var epic = await h.IssueAsync("epic", h.Backlog);
        await h.IssueAsync("story", h.InProgress, epic);
        var parked = await h.IssueAsync("story", h.InProgress, epic);
        var before = await h.LoadAsync();
        await h.MutateAsync(parked, i => i.Held = true);

        var after = await h.LoadAsync();

        Assert.Equal(2, before!.LoadUnder(epic));
        Assert.Equal(1, after!.LoadUnder(epic));
        Assert.DoesNotContain(parked, after.CountedUnder(epic, 0));
    }

    [Fact]
    public async Task AParkedParentsCountedChild_BecomesItsLinesRoot()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var story = await h.IssueAsync("story", h.InProgress);
        await h.IssueAsync("bug", h.InProgress, story);
        await h.MutateAsync(story, i => i.Held = true);

        // The line still costs a slot, charged to the bug now; the story's own is given back.
        AssertParked(await h.LoadAsync(), story, Wip.WhyHeld, load: 1);
    }

    [Fact]
    public async Task AParkedIssueUnderACountedAncestor_HeldNoSlotOfItsOwnAndIsNotListed()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var story = await h.IssueAsync("story", h.InProgress);
        var held = await h.IssueAsync("bug", h.InProgress, story);
        await h.IssueAsync("bug", h.InProgress, story);
        await h.MutateAsync(held, i => i.Held = true);

        AssertNotParked(await h.LoadAsync(), load: 1);
    }

    [Fact]
    public async Task LoadPlusParked_IsTheOldLoad()
    {
        var h = await NewAsync();
        await h.WipAsync(9, h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);
        var human = await h.IssueAsync("story", h.InReview);
        var held = await h.IssueAsync("bug", h.InProgress);
        await h.MutateAsync(human, i => i.HumanWork = true);
        await h.MutateAsync(held, i => i.Held = true);

        var slice = StoriesOf(await h.LoadAsync());

        Assert.Equal(1, slice.Load);
        Assert.Equal(2, slice.Parked);
    }

    // ---- A runner is on it ----

    [Fact]
    public async Task ALiveClaimOnAParkedIssue_KeepsItInTheLoad()
    {
        var (h, _, claimed) = await TwoStoriesAsync();
        await h.MutateAsync(claimed, i => i.HumanWork = true);
        await h.ClaimAsync(claimed);

        AssertNotParked(await h.LoadAsync());
    }

    [Fact]
    public async Task ALiveClaimOnATaskUnderAParkedStory_KeepsTheStoryInTheLoad()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        var story = await h.IssueAsync("story", h.InProgress);
        var task = await h.IssueAsync("task", h.InProgress, story);
        await h.MutateAsync(story, i => i.Held = true);
        await h.MutateAsync(task, i => i.HumanWork = true);
        await h.ClaimAsync(task);

        AssertNotParked(await h.LoadAsync(), load: 1);
    }

    [Fact]
    public async Task ALiveClaimDeepUnderAnEpic_KeepsTheEpicAndItsStoryInTheLoad()
    {
        var h = await NewAsync();
        await h.WipAsync(3, h.InProgress, h.InReview);
        await h.WriteLimitAsync(2, EfHatchWipLimit.Epics);
        var epic = await h.IssueAsync("epic", h.InProgress);
        var story = await h.IssueAsync("story", h.InProgress, epic);
        var task = await h.IssueAsync("task", h.InProgress, story);
        await h.MutateAsync(epic, i => i.Held = true);
        await h.MutateAsync(story, i => i.Held = true);
        await h.ClaimAsync(task);

        var section = await h.LoadAsync();

        Assert.Equal(1, StoriesOf(section).Load);
        Assert.Equal(1, EpicsOf(section).Load);
        Assert.Equal(0, StoriesOf(section).Parked);
        Assert.Equal(0, EpicsOf(section).Parked);
    }

    [Fact]
    public async Task AnExpiredClaim_NoLongerKeepsAParkedIssueInTheLoad()
    {
        var (h, _, claimed) = await TwoStoriesAsync();
        await h.MutateAsync(claimed, i => i.HumanWork = true);
        await h.ClaimAsync(claimed);
        h.Time.Advance(TimeSpan.FromHours(1));

        AssertParked(await h.LoadAsync(), claimed, Wip.WhyHumanWork);
    }

    // ---- The first reason that applies ----

    [Fact]
    public async Task TheWhy_IsTheFirstReasonThatAppliesInTheOrderTheyAreListed()
    {
        var (h, _, parked) = await TwoStoriesAsync();
        await h.MutateAsync(parked, i => { i.HumanWork = true; i.Held = true; });
        await h.AskAsync(parked, QuestionLevels.HoldName);
        await h.OmitAsync(parked, "runner-a");
        var fleet = new[] { LiveRunner("runner-a") };

        Assert.Equal(Wip.WhyHumanWork, Assert.Single(StoriesOf(await h.LoadAsync(fleet)).ParkedIssues).Why);

        await h.MutateAsync(parked, i => i.HumanWork = false);
        Assert.Equal(Wip.WhyHeld, Assert.Single(StoriesOf(await h.LoadAsync(fleet)).ParkedIssues).Why);

        await h.MutateAsync(parked, i => i.Held = false);
        Assert.Equal(Wip.WhyQuestion, Assert.Single(StoriesOf(await h.LoadAsync(fleet)).ParkedIssues).Why);
    }

    [Fact]
    public async Task TheParkedList_IsOrderedAsTheQueueIs_TierThenRankThenId()
    {
        var h = await NewAsync();
        await h.WipAsync(9, h.InProgress, h.InReview);
        var normalLate = await h.IssueAsync("story", h.InProgress);
        var normalEarly = await h.IssueAsync("story", h.InProgress);
        var expedited = await h.IssueAsync("story", h.InProgress, priority: PriorityLevels.Expedited);
        foreach (var id in new[] { normalLate, normalEarly, expedited }) await h.MutateAsync(id, i => i.Held = true);
        await h.MutateAsync(normalEarly, i => i.Rank = 50);

        var ids = StoriesOf(await h.LoadAsync()).ParkedIssues.Select(p => p.Id);

        Assert.Equal([expedited, normalEarly, normalLate], ids);
    }

    // ---- What the board, the gate and the fold each say ----

    [Fact]
    public async Task TheBoardTheGateAndTheFold_AgreeOnTheLoadLessParkedWork()
    {
        var h = await NewAsync();
        await h.WipAsync(2, h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);
        var parked = await h.IssueAsync("story", h.InProgress);
        await h.MutateAsync(parked, i => i.HumanWork = true);
        var waiting = await h.IssueAsync("story", h.ToDo);
        var statuses = await h.Db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync();
        var from = statuses.Single(s => s.Id == h.ToDo);
        var to = statuses.Single(s => s.Id == h.InProgress);
        var entity = await h.EntityAsync(waiting);
        var noEpics = new Dictionary<long, EpicLimit>();

        // One story moves and one is parked: one slot of two is free, said alike by all three.
        var board = (await h.BoardAsync()).Wip!.Slices[0];
        var verdict = await h.Gate().AdmitAsync(entity, to.Id, "story", null, false, default);
        var fold = Dispatch.WipFold(await h.LoadAsync(), entity, from, to, noEpics);

        Assert.Equal(1, board.Load);
        Assert.Equal(1, board.Parked);
        Assert.Equal(WipVerdictKind.Room, verdict.Kind);
        Assert.Null(fold);

        // Another story that can move fills the section: all three read the same load, and two refuse.
        await h.IssueAsync("story", h.InProgress);
        board = (await h.BoardAsync()).Wip!.Slices[0];
        verdict = await h.Gate().AdmitAsync(entity, to.Id, "story", null, false, default);
        fold = Dispatch.WipFold(await h.LoadAsync(), entity, from, to, noEpics);

        Assert.Equal(2, board.Load);
        Assert.Equal(WipVerdictKind.Refused, verdict.Kind);
        Assert.Equal(board.Load, verdict.Refusal!.Load);
        Assert.NotNull(fold);
        Assert.Equal(Wip.Sentence(2, 2, ["story", "bug"]), verdict.Refusal.Error);
        Assert.StartsWith(Wip.Sentence(2, 2, ["story", "bug"]), fold!.Value.Sentence);
    }

    [Fact]
    public async Task AParkedIssueMovingIn_IsJudgedAgainstTheLoadLessParkedWork()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.InReview);
        var parked = await h.IssueAsync("story", h.InProgress);
        await h.MutateAsync(parked, i => i.HumanWork = true);
        var waiting = await h.IssueAsync("story", h.ToDo);
        await h.MutateAsync(waiting, i => i.HumanWork = true);

        var verdict = await h.Gate().AdmitAsync(await h.EntityAsync(waiting), h.InProgress, "story", null, false, default);

        Assert.Equal(WipVerdictKind.Room, verdict.Kind);
    }

    [Fact]
    public async Task AnIssueThatStopsBeingParked_CanLeaveTheSliceOverItsLimit_AndNothingIsMovedBack()
    {
        var h = await NewAsync();
        await h.WipAsync(1, h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);
        var parked = await h.IssueAsync("story", h.InProgress);
        await h.MutateAsync(parked, i => i.Held = true);
        Assert.Equal(1, StoriesOf(await h.LoadAsync()).Load);

        await h.MutateAsync(parked, i => i.Held = false);

        var slice = StoriesOf(await h.LoadAsync());
        Assert.Equal(2, slice.Load);
        Assert.Equal(1, slice.Limit);
        Assert.Equal(h.InProgress, (await h.EntityAsync(parked)).StatusId);
    }

    // ---- What a reader may be told ----

    [Fact]
    public async Task AReaderWhoCannotSeeAProject_GetsTheFullParkedCountAndNoKeyOrTitleFromIt()
    {
        var h = await NewAsync();
        await h.WipAsync(5, h.InProgress, h.InReview);
        var seen = await h.IssueAsync("story", h.InProgress);
        await h.MutateAsync(seen, i => { i.Held = true; i.Title = "a story the reader sees"; });

        var other = new EfHatchProject { Key = "HID", Name = "Hidden", CreatedAt = Now };
        h.Db.Projects.Add(other);
        await h.Db.SaveChangesAsync();
        h.Db.Issues.Add(new EfHatchIssue
        {
            ProjectId = other.Id, Number = 1, Type = "story", Title = "a secret story", StatusId = h.InProgress, Rank = 200,
            CreatedBy = "hatch", CreatedAt = Now, UpdatedAt = Now, Held = true,
        });
        await h.Db.SaveChangesAsync();

        var everyone = (await h.BoardAsync()).Wip!.Slices[0];
        var scoped = h.ScopedBoard(ScopeSeed.Only(h.ProjectId));
        var narrowed = ((await scoped.GetBoard(default)).Value ?? throw new InvalidOperationException("expected a board")).Wip!.Slices[0];

        Assert.Equal(2, everyone.Parked);
        Assert.Equal(2, everyone.ParkedIssues!.Count);
        Assert.Equal(2, narrowed.Parked);
        var card = Assert.Single(narrowed.ParkedIssues!);
        Assert.Equal("AER-1", card.Key);
        Assert.Equal("a story the reader sees", card.Title);
        Assert.Equal(Wip.WhyHeld, card.Why);
        Assert.DoesNotContain(narrowed.ParkedIssues!, p => p.Key.StartsWith("HID") || p.Title.Contains("secret"));
    }

    // ---- The helpers each fold shares ----

    [Theory]
    [InlineData(new string[0], new string[0], false)]
    [InlineData(new[] { "gpu" }, new string[0], true)]
    [InlineData(new[] { "gpu" }, new[] { "gpu" }, false)]
    [InlineData(new[] { "gpu" }, new[] { "macos" }, true)]
    [InlineData(new[] { "gpu", "macos" }, new[] { "macos" }, true)]
    [InlineData(new[] { "gpu", "macos" }, new[] { "macos", "gpu", "more" }, false)]
    public async Task LacksTags_AgreesWithTheTagFold(string[] issueTags, string[] declared, bool lacks)
    {
        var h = await NewAsync();
        var id = await h.IssueAsync("story", h.InProgress);
        await h.MutateAsync(id, i => i.RunnerTags = RunnerTagColumn.Write(issueTags));
        var statuses = await h.Db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync();
        var column = statuses.Single(s => s.Id == h.InProgress);
        var issue = await h.Db.Issues.Include(i => i.Project).SingleAsync(i => i.Id == id);
        var gate = await DependencyGate.ForAsync(h.Db, new StubActorDirectory(), statuses, default);
        var tags = TagDeclaration.Of(declared);

        var required = Dispatch.RequiredTags(gate.EffectiveRunnerTags(id).All, column);

        Assert.Equal(lacks, Dispatch.LacksTags(required, tags));
        Assert.Equal(lacks, Dispatch.TagFold(issue, column, tags, gate) is not null);
        Assert.False(Dispatch.LacksTags(required, TagDeclaration.Unjudged));
        Assert.Null(Dispatch.TagFold(issue, column, TagDeclaration.Unjudged, gate));
    }

    [Fact]
    public async Task RequiredTags_AddsTheColumnsOwnTagsAfterTheIssuesOwn_WithoutRepeats()
    {
        var h = await NewAsync();
        await h.TagColumnAsync(h.InProgress, "xcode", "gpu");
        var tagged = await h.Db.Statuses.AsNoTracking().SingleAsync(s => s.Id == h.InProgress);
        var plain = await h.Db.Statuses.AsNoTracking().SingleAsync(s => s.Id == h.Backlog);

        Assert.Equal(["gpu", "xcode"], Dispatch.RequiredTags(["gpu"], tagged));
        Assert.Equal(["gpu"], Dispatch.RequiredTags(["gpu"], plain));
    }

    [Theory]
    [InlineData(null, new string[0], false, false)]
    [InlineData(null, new[] { "dotnet@9" }, false, false)]
    [InlineData(null, new string[0], true, true)]
    [InlineData(null, new[] { "node@22" }, true, true)]
    [InlineData(null, new[] { "dotnet@9" }, true, true)]
    [InlineData(null, new[] { "dotnet@10" }, true, false)]
    [InlineData(null, new[] { "dotnet@11" }, true, false)]
    [InlineData("a file is invalid", new[] { "dotnet@10" }, true, true)]
    [InlineData("a file is invalid", new string[0], false, false)]
    public void LacksNeeds_AgreesWithTheDependencyFold(string? invalid, string[] has, bool judged, bool lacks)
    {
        var requirement = new DependencyRequirement(invalid, invalid is null ? [new DependencyNeed("dotnet", "10", "example.com/o/r")] : []);
        var declared = judged ? HasDeclaration.Of(has) : HasDeclaration.Unjudged;
        var issue = new EfHatchIssue
        {
            Project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now },
            ProjectId = 1, StatusId = 1, Rank = 1,
            Number = 1, Type = "story", Title = "t", CreatedBy = "hatch", CreatedAt = Now, UpdatedAt = Now,
        };

        Assert.Equal(lacks, Dispatch.LacksNeeds(declared, requirement));
        Assert.Equal(lacks, Dispatch.DependencyFold(issue, declared, requirement) is not null);
    }

    [Theory]
    [InlineData(QuestionLevels.HoldName, false, true)]
    [InlineData(QuestionLevels.BuildName, false, false)]
    [InlineData(QuestionLevels.MergeName, false, false)]
    [InlineData(QuestionLevels.HoldName, true, true)]
    [InlineData(QuestionLevels.BuildName, true, true)]
    [InlineData(QuestionLevels.MergeName, true, true)]
    public async Task QuestionParks_AgreesWithTheQuestionFold_OnAMoveNoColumnRuleHolds(string level, bool dangerous, bool parks)
    {
        var h = await NewAsync();
        var id = await h.IssueAsync("story", h.Backlog);
        await h.AskAsync(id, level);
        if (dangerous) await h.MutateAsync(id, i => i.Dangerous = "load testing");
        var statuses = await h.Db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync();
        var issue = await h.Db.Issues.Include(i => i.Project).SingleAsync(i => i.Id == id);
        var gate = await DependencyGate.ForAsync(h.Db, new StubActorDirectory(), statuses, default);

        Assert.Equal(parks, Dispatch.QuestionParks(gate.EffectiveQuestion(id), gate.EffectiveDangerous(id).Reason is not null));

        // A move backlog -> to do on a pull-request project: no level below hold holds it, so the fold
        // holds it exactly where the issue is parked.
        var from = statuses.Single(s => s.Id == h.Backlog);
        var to = statuses.Single(s => s.Id == h.ToDo);
        Assert.Equal(parks, Dispatch.QuestionFold(issue, from, to, gate, statuses, null) is not null);
        Assert.False(Dispatch.QuestionParks(null, true));
    }

    [Fact]
    public void DependencyRequirementFrom_ReadsTheRepositoriesInOrder_AndStopsAtTheFirstInvalidFile()
    {
        EfHatchDependencyFile File(string canonical, string state, string? entries = null, string? problem = null) => new()
        {
            Remote = canonical, Canonical = canonical, Trunk = "main", Sha = new string('a', 40), State = state, Entries = entries,
            Problem = problem, CheckedAt = Now, Runner = "r", CheckedBy = "r",
        };

        var parsed = File("example.com/o/a", EfHatchDependencyFile.ParsedState, EfHatchDependencyFile.WriteEntries([new DeclaredDependency("dotnet", "10")]));
        var invalid = File("example.com/o/b", EfHatchDependencyFile.InvalidState, problem: "not json");
        var absent = File("example.com/o/c", EfHatchDependencyFile.AbsentState);

        var needs = DependencyRequirement.From([("example.com/o/a", null), ("example.com/o/c", null)], [parsed, absent]);
        Assert.Null(needs.Invalid);
        Assert.Equal([new DependencyNeed("dotnet", "10", "example.com/o/a")], needs.Needs);

        var broken = DependencyRequirement.From([("example.com/o/a", null), ("example.com/o/b", null)], [parsed, invalid]);
        Assert.Contains("example.com/o/b", broken.Invalid);
        Assert.Empty(broken.Needs);

        // A base branch the file was not read at is unread, and the repository is skipped.
        Assert.Empty(DependencyRequirement.From([("example.com/o/a", "release")], [parsed]).Needs);
    }

    // ---- A limit held as a multiple of runners (HA-3486) ----

    private static IReadOnlyList<RunnerDeclaration> Runners(int count) =>
        Enumerable.Range(1, count).Select(n => LiveRunner($"runner-{n}")).ToList();

    private static async Task<WipSliceDto> ReadStoriesAsync(Harness h) =>
        (await Wip.SectionAsync(h.Db, default, new StubActorDirectory(), h.Claims, h.Dispatch, h.Time.GetUtcNow())).Slices[0];

    private static async Task<Harness> PerRunnerAsync(int multiple, int stories = 1)
    {
        var h = await NewAsync();
        await h.FlagAsync(h.InProgress, h.InReview);
        await h.WritePerRunnerAsync(multiple);
        for (var i = 0; i < stories; i++) await h.IssueAsync("story", h.InProgress);
        return h;
    }

    [Fact]
    public async Task AMultiple_ResolvesToTheMultipleTimesTheRunnersItCounts()
    {
        var h = await PerRunnerAsync(2);

        var slice = StoriesOf(await h.LoadAsync(Runners(3)));

        Assert.Equal(6, slice.Limit);
        Assert.Equal(2, slice.PerRunner);
        Assert.Equal(3, slice.Runners);
        Assert.Equal(1, slice.Load);
    }

    [Fact]
    public async Task AMultiple_IsTheLimitOnTheReadAndTheBoardToo()
    {
        var h = await PerRunnerAsync(2);
        await h.BeatAsync("runner-a", Now);
        await h.BeatAsync("runner-b", Now);

        var read = await ReadStoriesAsync(h);
        var board = (await h.BoardAsync()).Wip!.Slices[0];

        Assert.Equal((4, 2, 2), (read.Limit, read.PerRunner, read.Runners));
        Assert.Equal((4, 2, 2), (board.Limit, board.PerRunner, board.Runners));
    }

    [Fact]
    public async Task AFixedLimit_ReadsBackWithNoMultipleAndNoRunners()
    {
        var h = await NewAsync();
        await h.WipAsync(5, h.InProgress, h.InReview);
        await h.IssueAsync("story", h.InProgress);
        await h.BeatAsync("runner-a", Now);

        var read = await ReadStoriesAsync(h);
        var slice = StoriesOf(await h.LoadAsync(Runners(2)));

        Assert.Equal((5, null, null), (read.Limit, read.PerRunner, read.Runners));
        Assert.Equal((5, null, null), (slice.Limit, slice.PerRunner, slice.Runners));
    }

    [Fact]
    public async Task WithNoLiveRunner_TheLimitIsTheMultipleItself()
    {
        var h = await PerRunnerAsync(4);

        var slice = StoriesOf(await h.LoadAsync());
        var read = await ReadStoriesAsync(h);

        Assert.Equal((4, 4, 0), (slice.Limit, slice.PerRunner, slice.Runners));
        Assert.Equal((4, 4, 0), (read.Limit, read.PerRunner, read.Runners));
    }

    [Fact]
    public async Task WithNoSectionAtAll_TheReadStillGivesTheMultiple()
    {
        var h = await NewAsync();
        await h.WritePerRunnerAsync(3);
        await h.BeatAsync("runner-a", Now);

        var read = await ReadStoriesAsync(h);

        Assert.Equal((3, 3, 0), (read.Limit, read.PerRunner, read.Runners));
    }

    [Fact]
    public async Task ARunnerBoundToAProjectWithNoSuchWork_IsNotCounted()
    {
        var h = await PerRunnerAsync(2);

        var slice = StoriesOf(await h.LoadAsync([LiveRunner("runner-a"), LiveRunner("runner-b") with { Projects = ["ELSEWHERE"] }]));

        Assert.Equal(1, slice.Runners);
        Assert.Equal(2, slice.Limit);
    }

    [Fact]
    public async Task ARunnerBoundToTheIssuesProject_IsCounted()
    {
        var h = await PerRunnerAsync(2);

        var slice = StoriesOf(await h.LoadAsync([LiveRunner("runner-a") with { Projects = ["AER"] }, LiveRunner("runner-b")]));

        Assert.Equal(2, slice.Runners);
    }

    [Fact]
    public async Task ARunnerOmittedFromEveryIssueOfTheSlice_IsNotCounted()
    {
        var h = await PerRunnerAsync(2, stories: 2);
        foreach (var issue in await h.Db.Issues.Select(i => i.Id).ToListAsync()) await h.OmitAsync(issue, "runner-b");

        var slice = StoriesOf(await h.LoadAsync([LiveRunner("runner-a"), LiveRunner("runner-b")]));

        Assert.Equal(1, slice.Runners);
        Assert.Equal(2, slice.Limit);
    }

    [Fact]
    public async Task ARunnerOmittedFromOnlySomeOfTheIssues_IsCounted()
    {
        var h = await PerRunnerAsync(2, stories: 2);
        await h.OmitAsync(await h.Db.Issues.Select(i => i.Id).FirstAsync(), "runner-b");

        var slice = StoriesOf(await h.LoadAsync([LiveRunner("runner-a"), LiveRunner("runner-b")]));

        Assert.Equal(2, slice.Runners);
    }

    [Fact]
    public async Task ARunnerWithoutTheTagsTheWorkNeeds_IsNotCounted()
    {
        var h = await PerRunnerAsync(2);
        await h.TagColumnAsync(h.InProgress, "macos");

        var slice = StoriesOf(await h.LoadAsync([LiveRunner("runner-a", tags: ["macos"]), LiveRunner("runner-b", tags: [])]));

        Assert.Equal(1, slice.Runners);
    }

    [Fact]
    public async Task ABeatAndASessionOfOneName_CountOnce()
    {
        var h = await PerRunnerAsync(2);

        var slice = StoriesOf(await h.LoadAsync([LiveRunner("runner-a"), LiveRunner("runner-a"), LiveRunner("runner-b")]));

        Assert.Equal(2, slice.Runners);
        Assert.Equal(4, slice.Limit);
    }

    [Fact]
    public async Task ARunnerThatIsBusy_IsStillCounted()
    {
        var h = await PerRunnerAsync(2, stories: 2);
        await h.ClaimAsync(await h.Db.Issues.Select(i => i.Id).FirstAsync());

        var slice = StoriesOf(await h.LoadAsync(Runners(2)));

        Assert.Equal(2, slice.Runners);
    }

    [Fact]
    public async Task ARunnerRefusingItsOwnWork_IsNotCounted()
    {
        var h = await PerRunnerAsync(2);

        var slice = StoriesOf(await h.LoadAsync([LiveRunner("runner-a"), LiveRunner("runner-b") with { Mine = true }]));

        Assert.Equal(1, slice.Runners);
    }

    [Fact]
    public async Task AParkedStory_CountsNoRunnerAndMakesNoRoom()
    {
        var h = await PerRunnerAsync(2);
        await h.MutateAsync(await h.Db.Issues.Select(i => i.Id).SingleAsync(), i => i.HumanWork = true);

        var slice = StoriesOf(await h.LoadAsync(Runners(5)));

        // Nothing counted for a runner to take: the limit is the multiple of one.
        Assert.Equal(0, slice.Load);
        Assert.Equal(2, slice.Limit);
    }

    [Fact]
    public async Task TheEpicSlice_TakesAMultipleToo()
    {
        var h = await NewAsync();
        await h.FlagAsync(h.InProgress, h.InReview);
        await h.WritePerRunnerAsync(2, EfHatchWipLimit.Epics);
        await h.IssueAsync("epic", h.InProgress);

        var slice = EpicsOf(await h.LoadAsync(Runners(3)));

        Assert.Equal((6, 2, 3), (slice.Limit, slice.PerRunner, slice.Runners));
    }

    [Fact]
    public void TheSentence_NamesTheMultipleAndTheRunnersItWasResolvedFrom()
    {
        Assert.Equal(
            "the WIP section is full - 30 of 30 stories, bugs, and work tickets are in it (3 × 10 runners)",
            Wip.Sentence(30, 30, ["story", "bug"], 3, 10));
        Assert.Equal(
            "the WIP section is full - 3 of 3 stories, bugs, and work tickets are in it (3 × 1 runner)",
            Wip.Sentence(3, 3, ["story", "bug"], 3, 1));
        Assert.Equal(
            "the WIP section is full - 2 of 2 stories, bugs, and work tickets are in it",
            Wip.Sentence(2, 2, ["story", "bug"]));
    }

    [Fact]
    public async Task TheGateAndTheFold_RefuseAtTheResolvedLimitAndNameTheMultiple()
    {
        var h = await PerRunnerAsync(3, stories: 30);
        for (var n = 1; n <= 10; n++) await h.BeatAsync($"runner-{n}", Now);
        var waiting = await h.IssueAsync("story", h.ToDo);
        var statuses = await h.Db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync();
        var from = statuses.Single(s => s.Id == h.ToDo);
        var to = statuses.Single(s => s.Id == h.InProgress);
        var entity = await h.EntityAsync(waiting);
        const string sentence = "the WIP section is full - 30 of 30 stories, bugs, and work tickets are in it (3 × 10 runners)";

        var verdict = await h.Gate().AdmitAsync(entity, to.Id, "story", null, false, default);
        var fold = Dispatch.WipFold(await h.LoadAsync(Runners(10)), entity, from, to, new Dictionary<long, EpicLimit>());

        Assert.Equal(WipVerdictKind.Refused, verdict.Kind);
        Assert.Equal(sentence, verdict.Refusal!.Error);
        Assert.Equal(30, verdict.Refusal.Limit);
        Assert.Equal($"{sentence} - nothing more is pulled in until something leaves", fold!.Value.Sentence);
    }

    [Fact]
    public async Task TheGate_AdmitsWhileTheResolvedLimitHasRoom()
    {
        var h = await PerRunnerAsync(3, stories: 29);
        for (var n = 1; n <= 10; n++) await h.BeatAsync($"runner-{n}", Now);
        var waiting = await h.IssueAsync("story", h.ToDo);

        var verdict = await h.Gate().AdmitAsync(await h.EntityAsync(waiting), h.InProgress, "story", null, false, default);

        Assert.Equal(WipVerdictKind.Room, verdict.Kind);
    }

    [Fact]
    public async Task WhenRunnersLeave_TheSliceStaysOverItsLimit_AndNothingIsMoved()
    {
        var h = await PerRunnerAsync(3, stories: 10);
        var before = await h.Db.Issues.OrderBy(i => i.Id).Select(i => i.StatusId).ToListAsync();

        Assert.Equal(12, StoriesOf(await h.LoadAsync(Runners(4))).Limit);

        var shrunk = StoriesOf(await h.LoadAsync(Runners(2)));

        Assert.Equal(6, shrunk.Limit);
        Assert.Equal(10, shrunk.Load);
        Assert.Equal(before, await h.Db.Issues.OrderBy(i => i.Id).Select(i => i.StatusId).ToListAsync());
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 9, 28, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required BoardController Board { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required Dispatch Dispatch { get; init; }
        public required IssueClaims Claims { get; init; }
        public required int ProjectId { get; init; }
        public required int Breakdown { get; init; }
        public required int Backlog { get; init; }
        public required int ToDo { get; init; }
        public required int InProgress { get; init; }
        public required int InReview { get; init; }
        public required int Done { get; init; }

        public async Task<BoardDto> BoardAsync() =>
            (await Board.GetBoard(default)).Value ?? throw new InvalidOperationException("expected a board");

        /// <summary>The load, judged against <paramref name="fleet"/> - the live runners, none unless given.</summary>
        public async Task<WipSection?> LoadAsync(IReadOnlyList<RunnerDeclaration>? fleet = null)
        {
            var statuses = await Db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync();
            return await Wip.LoadAsync(Db, new StubActorDirectory(), Claims, statuses, Time.GetUtcNow(), default, fleet ?? []);
        }

        /// <summary>A move gate for one request, reading the fleet through the harness's own dispatcher.</summary>
        public WipGate Gate() => new(Db, new StubActorDirectory(), Claims, Time.GetUtcNow(), Dispatch);

        /// <summary>The board as a reader who sees only <paramref name="visible"/> reads it.</summary>
        public BoardController ScopedBoard(VisibleProjects visible) =>
            new(ScopeSeed.Request(Options, visible), new StubActorDirectory(), Claims, Time, TestClaims.DoneHorizon());

        public async Task MutateAsync(long id, Action<EfHatchIssue> change)
        {
            var issue = await Db.Issues.SingleAsync(i => i.Id == id);
            change(issue);
            await Db.SaveChangesAsync();
        }

        /// <summary>One release of the issue's claim that let it go, at <paramref name="at"/>.</summary>
        public async Task DropAsync(long issueId, DateTimeOffset at)
        {
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issueId,
                Actor = "runner",
                Kind = EfHatchIssueEvent.ClaimReleased,
                Payload = System.Text.Json.JsonSerializer.Serialize(new { outcome = ClaimOutcomes.Dropped }),
                At = at,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>An open question on the issue at <paramref name="level"/>, or one a person has since answered.</summary>
        public async Task AskAsync(long issueId, string level, bool answered = false)
        {
            var question = new EfHatchComment
            {
                IssueId = issueId, Author = "runner", Body = "which one?", Kind = EfHatchComment.Question, Level = level, CreatedAt = Now,
            };
            Db.Comments.Add(question);
            await Db.SaveChangesAsync();

            if (!answered) return;

            Db.Comments.Add(new EfHatchComment
            {
                IssueId = issueId, Author = "person", Body = "that one", Kind = EfHatchComment.Answer, AnswersId = question.Id, CreatedAt = Now.AddMinutes(1),
            });
            await Db.SaveChangesAsync();
        }

        public async Task OmitAsync(long issueId, params string[] runners)
        {
            foreach (var runner in runners)
                Db.RunnerOmissions.Add(new EfHatchIssueRunnerOmission { IssueId = issueId, RunnerName = runner, By = "person", At = Now });
            await Db.SaveChangesAsync();
        }

        public async Task TagColumnAsync(int statusId, params string[] tags)
        {
            (await Db.Statuses.SingleAsync(s => s.Id == statusId)).RunnerTags = RunnerTagColumn.Write(tags);
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// Binds a repository to the project and has its trunk declare <paramref name="id"/> at <paramref name="version"/>,
        /// or - with <paramref name="invalid"/> - an invalid file, as a runner's check would have reported it.
        /// </summary>
        public async Task RequireAsync(string? id = null, string? version = null, bool invalid = false)
        {
            const string canonical = "example.com/o/r";
            Db.ProjectRepositories.Add(new EfHatchProjectRepository
            {
                ProjectId = ProjectId, Remote = "https://" + canonical, Canonical = canonical, BaseBranch = "main", CreatedAt = Now,
            });
            Db.DependencyFiles.Add(new EfHatchDependencyFile
            {
                Remote = "https://" + canonical, Canonical = canonical, Trunk = "main", Sha = new string('a', 40),
                State = invalid ? EfHatchDependencyFile.InvalidState : EfHatchDependencyFile.ParsedState,
                Entries = invalid ? null : EfHatchDependencyFile.WriteEntries([new DeclaredDependency(id!, version)]),
                Problem = invalid ? "not json" : null,
                CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>A loop runner's heartbeat, last seen at <paramref name="lastSeenAt"/>.</summary>
        public async Task BeatAsync(string name, DateTimeOffset lastSeenAt)
        {
            Db.LegacyRunners.Add(new EfHatchRunner
            {
                Name = name, Kind = EfHatchRunner.LoopKind, FirstSeenAt = lastSeenAt, LastSeenAt = lastSeenAt, State = EfHatchRunner.Running,
            });
            await Db.SaveChangesAsync();
        }

        public async Task<long> IssueAsync(string type, int statusId, long? parentId = null, int? priority = null)
        {
            var now = Time.GetUtcNow();
            var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
            var issue = new EfHatchIssue
            {
                ProjectId = ProjectId,
                ParentId = parentId,
                Number = project.NextIssueNumber,
                Type = type,
                Title = type,
                StatusId = statusId,
                Priority = priority,
                Rank = 100,
                CreatedBy = "hatch",
                CreatedAt = now,
                UpdatedAt = now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue.Id;
        }

        public Task<long> BugAsync(int statusId, long? parentId = null) => IssueAsync("bug", statusId, parentId);

        public async Task<EfHatchIssue> EntityAsync(long id) =>
            await Db.Issues.AsNoTracking().SingleAsync(i => i.Id == id);

        public async Task ClaimAsync(long issueId)
        {
            var now = Time.GetUtcNow();
            var issue = await Db.Issues.SingleAsync(i => i.Id == issueId);
            issue.ClaimToken = Guid.NewGuid();
            issue.ClaimedBy = "hatch";
            issue.ClaimRunner = "somewhere:/checkouts/one";
            issue.ClaimedAt = now;
            issue.ClaimHeartbeatAt = now;
            await Db.SaveChangesAsync();
        }

        public async Task WipAsync(int limit, params int[] statusIds)
        {
            await FlagAsync(statusIds);
            await WriteLimitAsync(limit);
        }

        public async Task FlagAsync(params int[] statusIds)
        {
            foreach (var id in statusIds)
            {
                var status = await Db.Statuses.SingleAsync(s => s.Id == id);
                status.IsWip = true;
            }

            await Db.SaveChangesAsync();
        }

        public async Task WriteLimitAsync(int limit, string types = EfHatchWipLimit.StoriesAndBugs)
        {
            Db.WipLimits.Add(new EfHatchWipLimit { Types = types, Limit = limit });
            await Db.SaveChangesAsync();
        }

        /// <summary>A limit held as <paramref name="multiple"/> per live runner, stored the way the controller stores it.</summary>
        public async Task WritePerRunnerAsync(int multiple, string types = EfHatchWipLimit.StoriesAndBugs)
        {
            Db.WipLimits.Add(new EfHatchWipLimit { Types = types, Limit = multiple, PerRunner = multiple });
            await Db.SaveChangesAsync();
        }

        public async Task SetWipLimitAsync(long issueId, int? limit)
        {
            var issue = await Db.Issues.SingleAsync(i => i.Id == issueId);
            issue.WipLimit = limit;
            await Db.SaveChangesAsync();
        }
    }

    private static async Task<Harness> NewAsync(IssueClaims? withClaims = null)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var breakdown = new EfHatchStatus { Name = "breakdown", SortOrder = 10 };
        var backlog = new EfHatchStatus { Name = "backlog", SortOrder = 20 };
        var todo = new EfHatchStatus { Name = "to do", SortOrder = 30 };
        var inProgress = new EfHatchStatus { Name = "in progress", SortOrder = 40 };
        var inReview = new EfHatchStatus { Name = "in review", SortOrder = 50 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 60, IsTerminal = true };
        db.AddRange(project, breakdown, backlog, todo, inProgress, inReview, done);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var actors = new StubActorDirectory();
        var claims = withClaims ?? TestClaims.With();
        var runners = new Runners(
            Microsoft.Extensions.Options.Options.Create(new HatchOptions()),
            Microsoft.Extensions.Options.Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()),
            new StubHatchRevision());
        var dispatch = new Dispatch(db, actors, claims, time, runners: runners);

        return new Harness
        {
            Db = db,
            Time = time,
            Board = new BoardController(db, actors, claims, time, TestClaims.DoneHorizon(), null, dispatch),
            Options = options,
            Dispatch = dispatch,
            Claims = claims,
            ProjectId = project.Id,
            Breakdown = breakdown.Id,
            Backlog = backlog.Id,
            ToDo = todo.Id,
            InProgress = inProgress.Id,
            InReview = inReview.Id,
            Done = done.Id,
        };
    }
}
