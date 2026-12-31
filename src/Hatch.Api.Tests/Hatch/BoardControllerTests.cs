using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The one fold the server applies to its own board read: a terminal card
/// whose <see cref="EfHatchIssue.ClosedAt"/> is older than
/// <see cref="HatchOptions.DoneHorizonHours"/> is withheld - see HA-863.
/// </summary>
public class BoardControllerTests
{
    [Fact]
    public async Task TerminalCard_JustInsideTheHorizon_IsHandedOver()
    {
        var h = await NewAsync();
        var key = await h.BugAsync(h.Done, closedAt: Now.AddHours(-47));

        var board = Value(await h.Board.GetBoard(default));

        Assert.Contains(board.Issues, i => i.Key == key);
    }

    [Fact]
    public async Task TerminalCard_PastTheHorizon_IsWithheld()
    {
        var h = await NewAsync();
        var key = await h.BugAsync(h.Done, closedAt: Now.AddHours(-49));

        var board = Value(await h.Board.GetBoard(default));

        Assert.DoesNotContain(board.Issues, i => i.Key == key);
    }

    [Fact]
    public async Task NonTerminalCard_WithAnOldClosedAt_IsStillHandedOver()
    {
        // The column was flipped back to non-terminal after the issue closed
        // under it - the fold only ever looks at today's column.
        var h = await NewAsync();
        var key = await h.BugAsync(h.InProgress, closedAt: Now.AddHours(-100));

        var board = Value(await h.Board.GetBoard(default));

        Assert.Contains(board.Issues, i => i.Key == key);
    }

    [Fact]
    public async Task TerminalCard_WithNoClosedAt_IsHandedOver()
    {
        var h = await NewAsync();
        var key = await h.BugAsync(h.Done, closedAt: null);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Contains(board.Issues, i => i.Key == key);
    }

    [Fact]
    public async Task HorizonOfZero_HandsOverEveryCard()
    {
        var h = await NewAsync(horizonHours: 0);
        var key = await h.BugAsync(h.Done, closedAt: Now.AddYears(-1));

        var board = Value(await h.Board.GetBoard(default));

        Assert.Contains(board.Issues, i => i.Key == key);
    }

    // ---- Decisions owed ----

    private static async Task AskAsync(Harness h, EfHatchIssue issue)
    {
        h.Db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id, Author = "hatch", AuthorKind = ActorKind.Key, Body = "which way?",
            Kind = EfHatchComment.Question, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();
    }

    private static async Task SetLimitAsync(Harness h, int limit, int? projectId = null)
    {
        (await h.Db.Projects.SingleAsync(p => p.Id == (projectId ?? h.ProjectId))).DecisionsLimit = limit;
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task WipProjects_IsAbsent_WhereNoProjectHasALimit()
    {
        var h = await NewAsync();
        await AskAsync(h, await h.IssueAsync("story", h.InProgress, null));

        var board = Value(await h.Board.GetBoard(default));

        Assert.Null(board.Wip);
    }

    [Fact]
    public async Task WipProjects_HasARowPerLimitedProject_OwingNothingIncluded()
    {
        var h = await NewAsync();
        var quiet = await h.AddProjectAsync("QTE");
        await SetLimitAsync(h, 2);
        await SetLimitAsync(h, 4, quiet);
        var first = await h.IssueAsync("story", h.InProgress, null);
        await AskAsync(h, first);
        await AskAsync(h, first);

        var board = Value(await h.Board.GetBoard(default));

        var projects = Assert.IsAssignableFrom<IReadOnlyList<WipProjectDto>>(board.Wip!.Projects);
        Assert.Equal(["AER", "QTE"], projects.Select(p => p.ProjectKey));
        var owing = projects[0];
        Assert.Equal(2, owing.Owed);
        Assert.Equal(2, owing.Limit);
        Assert.Equal(["AER-1", "AER-1"], owing.Questions);
        Assert.Empty(owing.PullRequests);
        Assert.Equal(0, projects[1].Owed);
        Assert.Equal(4, projects[1].Limit);
    }

    [Fact]
    public async Task WipProjects_WithNoWipColumn_StillCarriesTheProjects_AndNoLimitOnEitherSlice()
    {
        // The harness flags no column WIP, so there is no section to load.
        var h = await NewAsync();
        await SetLimitAsync(h, 1);
        await AskAsync(h, await h.IssueAsync("story", h.InProgress, null));

        var wip = Value(await h.Board.GetBoard(default)).Wip!;

        Assert.Empty(wip.StatusIds);
        Assert.Equal([EfHatchWipLimit.StoriesAndBugs, EfHatchWipLimit.Epics], wip.Slices.Select(s => string.Join(",", s.Types)));
        Assert.All(wip.Slices, s =>
        {
            Assert.Null(s.Limit);
            Assert.Equal(0, s.Load);
            Assert.Equal(0, s.ClaimedInbound);
        });
        Assert.Equal(1, Assert.Single(wip.Projects!).Owed);
    }

    [Fact]
    public async Task WipProjects_LeavesOutAProjectTheReaderCannotSee()
    {
        var h = await NewAsync();
        var hidden = await h.AddProjectAsync("HID");
        await SetLimitAsync(h, 2);
        await SetLimitAsync(h, 2, hidden);
        await AskAsync(h, await h.IssueAsync("story", h.InProgress, null));
        await AskAsync(h, await h.IssueAsync("story", h.InProgress, null, projectId: hidden));

        await using var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var board = new BoardController(scoped, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now), TestClaims.DoneHorizon(48));
        var wip = Value(await board.GetBoard(default)).Wip!;

        Assert.Equal("AER", Assert.Single(wip.Projects!).ProjectKey);
    }

    [Fact]
    public async Task WipProjects_IsAbsent_WhenTheOnlyLimitedProjectIsHiddenAndNoColumnIsWip()
    {
        var h = await NewAsync();
        var hidden = await h.AddProjectAsync("HID");
        await SetLimitAsync(h, 2, hidden);

        await using var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var board = new BoardController(scoped, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now), TestClaims.DoneHorizon(48));

        Assert.Null(Value(await board.GetBoard(default)).Wip);
    }

    [Fact]
    public async Task DoneHorizonHours_ReadsTheConfiguredValue_AndNullWhenOff()
    {
        var h = await NewAsync();
        var board = Value(await h.Board.GetBoard(default));
        Assert.Equal(48, board.DoneHorizonHours);

        var off = await NewAsync(horizonHours: 0);
        var offBoard = Value(await off.Board.GetBoard(default));
        Assert.Null(offBoard.DoneHorizonHours);
    }

    [Fact]
    public async Task AColumnsRunnerTags_ReadBackEmptyByDefaultAndWrittenOnceSet()
    {
        var h = await NewAsync();

        var board = Value(await h.Board.GetBoard(default));
        Assert.Empty(board.Statuses.Single(s => s.Id == h.InProgress).RunnerTags);

        var status = await h.Db.Statuses.SingleAsync(s => s.Id == h.InProgress);
        status.RunnerTags = RunnerTagColumn.Write(["macos", "xcode"]);
        await h.Db.SaveChangesAsync();

        var reread = Value(await h.Board.GetBoard(default));
        Assert.Equal(["macos", "xcode"], reread.Statuses.Single(s => s.Id == h.InProgress).RunnerTags);
    }

    // ---- Past horizon: a closed story riding along under its still-open epic (HA-1489) ----

    [Fact]
    public async Task PastHorizon_StoryClosedUnderAnOpenEpic_RidesAlongThere()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.InProgress, closedAt: null);
        var story = await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-49), parentId: epic.Id);
        var epicKey = IssueKey.Format(h.ProjectKey, epic.Number);
        var storyKey = IssueKey.Format(h.ProjectKey, story.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.DoesNotContain(board.Issues, i => i.Key == storyKey);
        var card = Assert.Single(board.PastHorizon, i => i.Key == storyKey);
        Assert.Equal("story", card.Type);
        Assert.Equal(epicKey, card.ParentKey);
        Assert.Equal(h.Done, card.StatusId);
        Assert.NotNull(card.ClosedAt);
    }

    [Fact]
    public async Task Cards_CarryTheirIssuesActivityTime_OnTheBoardAndPastTheHorizon()
    {
        var h = await NewAsync();
        var bug = await h.IssueAsync("bug", h.InProgress, null);
        bug.UpdatedAt = Now.AddHours(1);
        var epic = await h.IssueAsync("epic", h.InProgress, closedAt: null);
        var story = await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-49), parentId: epic.Id);
        story.UpdatedAt = Now.AddHours(2);
        await h.Db.SaveChangesAsync();

        var board = Value(await h.Board.GetBoard(default));

        var onBoard = Assert.Single(board.Issues, i => i.Key == IssueKey.Format(h.ProjectKey, bug.Number));
        Assert.Equal(Now.AddHours(1), onBoard.ActivityAt);
        Assert.NotEqual(bug.CreatedAt, onBoard.ActivityAt);
        var past = Assert.Single(board.PastHorizon, i => i.Key == IssueKey.Format(h.ProjectKey, story.Number));
        Assert.Equal(Now.AddHours(2), past.ActivityAt);
    }

    [Fact]
    public async Task PastHorizon_EpicItselfPastTheHorizon_DropsTheStoryFromBoth()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.Done, closedAt: Now.AddHours(-100));
        var story = await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-49), parentId: epic.Id);
        var storyKey = IssueKey.Format(h.ProjectKey, story.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.DoesNotContain(board.Issues, i => i.Key == storyKey);
        Assert.DoesNotContain(board.PastHorizon, i => i.Key == storyKey);
    }

    [Fact]
    public async Task PastHorizon_EpicInADeferredColumn_DropsTheStoryButKeepsTheEpic()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.Deferred, closedAt: null);
        var story = await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-49), parentId: epic.Id);
        var epicKey = IssueKey.Format(h.ProjectKey, epic.Number);
        var storyKey = IssueKey.Format(h.ProjectKey, story.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.DoesNotContain(board.Issues, i => i.Key == storyKey);
        Assert.DoesNotContain(board.PastHorizon, i => i.Key == storyKey);
        Assert.Contains(board.Issues, i => i.Key == epicKey);
    }

    [Fact]
    public async Task PastHorizon_StoryWithNoParent_IsInNeitherList()
    {
        var h = await NewAsync();
        var story = await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-49));
        var storyKey = IssueKey.Format(h.ProjectKey, story.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.DoesNotContain(board.Issues, i => i.Key == storyKey);
        Assert.DoesNotContain(board.PastHorizon, i => i.Key == storyKey);
    }

    [Theory]
    [InlineData("bug")]
    [InlineData("task")]
    public async Task PastHorizon_BugOrTask_NeverRidesAlong(string type)
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.InProgress, closedAt: null);
        var issue = await h.IssueAsync(type, h.Done, closedAt: Now.AddHours(-49), parentId: epic.Id);
        var issueKey = IssueKey.Format(h.ProjectKey, issue.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.DoesNotContain(board.Issues, i => i.Key == issueKey);
        Assert.DoesNotContain(board.PastHorizon, i => i.Key == issueKey);
    }

    [Fact]
    public async Task PastHorizon_StoryInsideTheHorizon_StaysInIssuesOnly()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.InProgress, closedAt: null);
        var story = await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-47), parentId: epic.Id);
        var storyKey = IssueKey.Format(h.ProjectKey, story.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Contains(board.Issues, i => i.Key == storyKey);
        Assert.DoesNotContain(board.PastHorizon, i => i.Key == storyKey);
    }

    [Fact]
    public async Task PastHorizon_HorizonOff_IsEmptyAndIssuesUnchanged()
    {
        var h = await NewAsync(horizonHours: 0);
        var epic = await h.IssueAsync("epic", h.InProgress, closedAt: null);
        var story = await h.IssueAsync("story", h.Done, closedAt: Now.AddYears(-1), parentId: epic.Id);
        var storyKey = IssueKey.Format(h.ProjectKey, story.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Contains(board.Issues, i => i.Key == storyKey);
        Assert.Empty(board.PastHorizon);
    }

    [Fact]
    public async Task PastHorizon_InheritsEffectivePriorityLikeAnyOtherCard()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.InProgress, closedAt: null);
        var epicKey = IssueKey.Format(h.ProjectKey, epic.Number);
        epic.Priority = PriorityLevels.Expedited;
        await h.Db.SaveChangesAsync();
        var inside = await h.IssueAsync("story", h.InProgress, closedAt: null, parentId: epic.Id);
        var past = await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-49), parentId: epic.Id);
        var insideKey = IssueKey.Format(h.ProjectKey, inside.Number);
        var pastKey = IssueKey.Format(h.ProjectKey, past.Number);

        var board = Value(await h.Board.GetBoard(default));

        var insideCard = Assert.Single(board.Issues, i => i.Key == insideKey);
        var pastCard = Assert.Single(board.PastHorizon, i => i.Key == pastKey);
        Assert.True(pastCard.Expedited);
        Assert.Equal(insideCard.Priority, pastCard.Priority);
        Assert.Equal(insideCard.PriorityFrom, pastCard.PriorityFrom);
        Assert.Equal("expedited", pastCard.Priority);
        Assert.Equal(epicKey, pastCard.PriorityFrom);
    }

    /// <summary>HA-2984 AC2: a child set to a real Normal under an Expedited epic reads normal, not its parent's level.</summary>
    [Fact]
    public async Task ANormalChild_UnderAnExpeditedEpic_ReadsNormalWithNoFrom()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.InProgress, closedAt: null);
        epic.Priority = PriorityLevels.Expedited;
        var child = await h.IssueAsync("story", h.InProgress, closedAt: null, parentId: epic.Id);
        child.Priority = PriorityLevels.Normal;
        await h.Db.SaveChangesAsync();
        var childKey = IssueKey.Format(h.ProjectKey, child.Number);

        var board = Value(await h.Board.GetBoard(default));

        var card = Assert.Single(board.Issues, i => i.Key == childKey);
        Assert.False(card.Expedited);
        Assert.Equal("normal", card.Priority);
        Assert.Equal("normal", card.PriorityOwn);
        Assert.Null(card.PriorityFrom);
    }

    [Fact]
    public async Task PastHorizon_StoryReopenedToANonTerminalColumn_StaysOutOfPastHorizon()
    {
        // The same shape as NonTerminalCard_WithAnOldClosedAt_IsStillHandedOver above:
        // a terminal-card's ClosedAt surviving a move back to a non-terminal column.
        // Without this case, nothing exercises pastRows' terminalStatusIds.Contains(i.StatusId)
        // clause - every other case above leaves the story in h.Done.
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.InProgress, closedAt: null);
        var story = await h.IssueAsync("story", h.InProgress, closedAt: Now.AddHours(-100), parentId: epic.Id);
        var storyKey = IssueKey.Format(h.ProjectKey, story.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Contains(board.Issues, i => i.Key == storyKey);
        Assert.DoesNotContain(board.PastHorizon, i => i.Key == storyKey);
    }

    // ---- NoCode carried on the card (HA-2063) ----

    [Fact]
    public async Task NoCode_DeclaredAndUndeclaredCards_CarryTheReasonOrNull()
    {
        var h = await NewAsync();
        var declared = await h.IssueAsync("bug", h.Done, closedAt: Now.AddHours(-1));
        declared.NoCode = "the setting was already right";
        declared.NoCodeAt = Now;
        await h.Db.SaveChangesAsync();
        var undeclared = await h.IssueAsync("bug", h.InProgress, closedAt: null);
        var declaredKey = IssueKey.Format(h.ProjectKey, declared.Number);
        var undeclaredKey = IssueKey.Format(h.ProjectKey, undeclared.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Equal("the setting was already right", Assert.Single(board.Issues, i => i.Key == declaredKey).NoCode);
        Assert.Null(Assert.Single(board.Issues, i => i.Key == undeclaredKey).NoCode);
    }

    [Fact]
    public async Task NoCode_DeclaredStoryWithATaskInProgress_CarriesNull()
    {
        var h = await NewAsync();
        var story = await h.IssueAsync("story", h.InProgress, closedAt: null);
        story.NoCode = "delivered by the child tasks' PRs";
        story.NoCodeAt = Now;
        await h.Db.SaveChangesAsync();
        await h.IssueAsync("task", h.InProgress, closedAt: null, parentId: story.Id);
        var storyKey = IssueKey.Format(h.ProjectKey, story.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Null(Assert.Single(board.Issues, i => i.Key == storyKey).NoCode);
    }

    [Fact]
    public async Task NoCode_DeclaredStoryWhoseOnlyTaskIsDone_CarriesNull()
    {
        var h = await NewAsync();
        var story = await h.IssueAsync("story", h.InProgress, closedAt: null);
        story.NoCode = "delivered by the child tasks' PRs";
        story.NoCodeAt = Now;
        await h.Db.SaveChangesAsync();
        await h.IssueAsync("task", h.Done, closedAt: Now.AddHours(-1), parentId: story.Id);
        var storyKey = IssueKey.Format(h.ProjectKey, story.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Null(Assert.Single(board.Issues, i => i.Key == storyKey).NoCode);
    }

    [Fact]
    public async Task NoCode_DeclaredTaskUnderAStory_KeepsItsReason()
    {
        var h = await NewAsync();
        var story = await h.IssueAsync("story", h.InProgress, closedAt: null);
        var task = await h.IssueAsync("task", h.Done, closedAt: Now.AddHours(-1), parentId: story.Id);
        task.NoCode = "the setting was already right";
        task.NoCodeAt = Now;
        await h.Db.SaveChangesAsync();
        var taskKey = IssueKey.Format(h.ProjectKey, task.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Equal("the setting was already right", Assert.Single(board.Issues, i => i.Key == taskKey).NoCode);
    }

    [Fact]
    public async Task NoCode_DeclaredCardInADeferredColumn_StillCarriesTheReason()
    {
        var h = await NewAsync();
        var deferred = await h.IssueAsync("bug", h.Deferred, closedAt: null);
        deferred.NoCode = "the setting was already right";
        deferred.NoCodeAt = Now;
        await h.Db.SaveChangesAsync();
        var deferredKey = IssueKey.Format(h.ProjectKey, deferred.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Equal("the setting was already right", Assert.Single(board.Issues, i => i.Key == deferredKey).NoCode);
    }

    // ---- Filed by (HA-2310) ----

    [Fact]
    public async Task CreatedBy_BoardCardsCarryTheIssuesOwnName()
    {
        var h = await NewAsync();
        var person = await h.IssueAsync("bug", h.InProgress, closedAt: null, createdBy: "Pam Beesly");
        var key = await h.IssueAsync("bug", h.InProgress, closedAt: null, createdBy: "rall-runner");
        var personKey = IssueKey.Format(h.ProjectKey, person.Number);
        var keyKey = IssueKey.Format(h.ProjectKey, key.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Equal("Pam Beesly", Assert.Single(board.Issues, i => i.Key == personKey).CreatedBy);
        Assert.Equal("rall-runner", Assert.Single(board.Issues, i => i.Key == keyKey).CreatedBy);
    }

    [Fact]
    public async Task CreatedBy_PastHorizonCardsCarryItToo()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.InProgress, closedAt: null);
        var story = await h.IssueAsync(
            "story", h.Done, closedAt: Now.AddHours(-49), parentId: epic.Id, createdBy: "rall-runner");
        var storyKey = IssueKey.Format(h.ProjectKey, story.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.Equal("rall-runner", Assert.Single(board.PastHorizon, i => i.Key == storyKey).CreatedBy);
    }

    [Fact]
    public async Task ACard_FloatsByItsProjectsLevel_BeatingIssuePriorityOnlyAcrossTheExpeditedOrPausedBoundary()
    {
        var h = await NewAsync();
        var expeditedProject = await h.AddProjectAsync("EXP");
        var pausedProject = await h.AddProjectAsync("PSD");
        await h.SetProjectLevelAsync(ProjectPriorities.Expedited, expeditedProject);
        await h.SetProjectLevelAsync(ProjectPriorities.Paused, pausedProject);

        var inExpeditedProject = await h.IssueAsync("bug", h.InProgress, closedAt: null, projectId: expeditedProject);
        var inDefaultProject = await h.IssueAsync("bug", h.InProgress, closedAt: null);
        var inPausedProject = await h.IssueAsync("bug", h.InProgress, closedAt: null, projectId: pausedProject);
        var higherPriorityInDefaultProject = await h.IssueAsync("bug", h.InProgress, closedAt: null);
        higherPriorityInDefaultProject.Priority = PriorityLevels.Expedited;
        await h.Db.SaveChangesAsync();

        var board = Value(await h.Board.GetBoard(default));
        var inColumn = board.Issues.Where(i => i.StatusId == h.InProgress).ToList();

        Assert.Equal(
            new[]
            {
                IssueKey.Format("EXP", inExpeditedProject.Number),
                IssueKey.Format(h.ProjectKey, higherPriorityInDefaultProject.Number),
                IssueKey.Format(h.ProjectKey, inDefaultProject.Number),
                IssueKey.Format("PSD", inPausedProject.Number),
            },
            inColumn.Select(i => i.Key));

        Assert.Equal(ProjectPriorities.Expedited, Assert.Single(inColumn, i => i.Key == IssueKey.Format("EXP", inExpeditedProject.Number)).ProjectPriority);
        Assert.Equal(ProjectPriorities.Normal, Assert.Single(inColumn, i => i.Key == IssueKey.Format(h.ProjectKey, inDefaultProject.Number)).ProjectPriority);
        Assert.Equal(ProjectPriorities.Normal, Assert.Single(inColumn, i => i.Key == IssueKey.Format(h.ProjectKey, higherPriorityInDefaultProject.Number)).ProjectPriority);
        Assert.Equal(ProjectPriorities.Paused, Assert.Single(inColumn, i => i.Key == IssueKey.Format("PSD", inPausedProject.Number)).ProjectPriority);
    }

    [Fact]
    public async Task ACard_InALowProject_SitsAfterANormalProjectsCardAndBeforeAPausedOne()
    {
        var h = await NewAsync();
        var expeditedProject = await h.AddProjectAsync("EXP");
        var lowProject = await h.AddProjectAsync("LOW");
        var pausedProject = await h.AddProjectAsync("PSD");
        await h.SetProjectLevelAsync(ProjectPriorities.Expedited, expeditedProject);
        await h.SetProjectLevelAsync(ProjectPriorities.Low, lowProject);
        await h.SetProjectLevelAsync(ProjectPriorities.Paused, pausedProject);

        var inPausedProject = await h.IssueAsync("bug", h.InProgress, closedAt: null, projectId: pausedProject);
        var inLowProject = await h.IssueAsync("bug", h.InProgress, closedAt: null, projectId: lowProject);
        var inDefaultProject = await h.IssueAsync("bug", h.InProgress, closedAt: null);
        var inExpeditedProject = await h.IssueAsync("bug", h.InProgress, closedAt: null, projectId: expeditedProject);

        var board = Value(await h.Board.GetBoard(default));
        var inColumn = board.Issues.Where(i => i.StatusId == h.InProgress).ToList();

        Assert.Equal(
            new[]
            {
                IssueKey.Format("EXP", inExpeditedProject.Number),
                IssueKey.Format(h.ProjectKey, inDefaultProject.Number),
                IssueKey.Format("LOW", inLowProject.Number),
                IssueKey.Format("PSD", inPausedProject.Number),
            },
            inColumn.Select(i => i.Key));
        Assert.Equal(ProjectPriorities.Low, Assert.Single(inColumn, i => i.Key == IssueKey.Format("LOW", inLowProject.Number)).ProjectPriority);
    }

    /// <summary>HA-3324: the issue a failing trunk names goes first among its own priority, behind a higher one, and not once the trunk passes.</summary>
    [Fact]
    public async Task TheIssueFixingTheTrunk_GoesFirstAmongItsPriority_AndRankDecidesAgainOnceItPasses()
    {
        var h = await NewAsync();
        var first = await h.IssueAsync("bug", h.InProgress, closedAt: null);
        var second = await h.IssueAsync("bug", h.InProgress, closedAt: null);
        var fix = await h.IssueAsync("bug", h.InProgress, closedAt: null);
        var expedited = await h.IssueAsync("bug", h.InProgress, closedAt: null);
        first.Rank = 1000;
        second.Rank = 2000;
        fix.Rank = 3000;
        expedited.Rank = 4000;
        expedited.Priority = PriorityLevels.Expedited;
        var trunk = new EfHatchTrunkBuild
        {
            Remote = "git@forge.example:owner/repo.git", Canonical = "forge.example/owner/repo", Trunk = "main",
            Sha = new string('2', 40), ShaSince = Now, Verdict = BuildVerdicts.Failed, CheckedAt = Now,
            Runner = "box:/work/repo", CheckedBy = "runner", FixIssueId = fix.Id,
        };
        h.Db.TrunkBuilds.Add(trunk);
        await h.Db.SaveChangesAsync();

        string Key(EfHatchIssue i) => IssueKey.Format(h.ProjectKey, i.Number);

        var during = Value(await h.Board.GetBoard(default)).Issues.Where(i => i.StatusId == h.InProgress).ToList();

        // The expedited card still goes first; the fix card leads the normal ones.
        Assert.Equal(new[] { Key(expedited), Key(fix), Key(first), Key(second) }, during.Select(i => i.Key));
        // Its priority is not changed or shown differently.
        Assert.Equal(PriorityLevels.Name(PriorityLevels.Normal), Assert.Single(during, i => i.Key == Key(fix)).Priority);
        Assert.False(Assert.Single(during, i => i.Key == Key(fix)).Expedited);
        Assert.NotEmpty(Assert.Single(during, i => i.Key == Key(fix)).TrunkFix!);

        trunk.FixIssueId = null;
        await h.Db.SaveChangesAsync();

        var after = Value(await h.Board.GetBoard(default)).Issues.Where(i => i.StatusId == h.InProgress).ToList();

        Assert.Equal(new[] { Key(expedited), Key(first), Key(second), Key(fix) }, after.Select(i => i.Key));
    }

    // ---- A limited read: terminalCards (HA-3803) ----

    [Fact]
    public async Task Limited_KeepsTheNewestInTheDoneColumn_AndCountsTheWhole()
    {
        var h = await NewAsync();
        var keys = new List<string>();
        for (var n = 1; n <= 5; n++) keys.Add(await h.BugAsync(h.Done, closedAt: Now.AddHours(-n)));
        var open = await h.BugAsync(h.InProgress, closedAt: null);

        var board = Value(await h.Board.GetBoard(default, 2));

        Assert.Equal([keys[0], keys[1]], board.Issues.Where(i => i.StatusId == h.Done).Select(i => i.Key).Order());
        Assert.Contains(board.Issues, i => i.Key == open);
        var count = Assert.Single(board.TerminalCounts!);
        Assert.Equal(new TerminalCountDto(h.Done, h.ProjectKey, 5), count);
        Assert.Empty(board.TrimmedStories!);
    }

    [Fact]
    public async Task NoLimit_CarriesNeitherCountsNorTally_AndWritesNeitherName()
    {
        var h = await NewAsync();
        await h.BugAsync(h.Done, closedAt: Now.AddHours(-1));

        var board = Value(await h.Board.GetBoard(default));

        Assert.Null(board.TerminalCounts);
        Assert.Null(board.TrimmedStories);
        var json = System.Text.Json.JsonSerializer.Serialize(board, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.DoesNotContain("terminalCounts", json);
        Assert.DoesNotContain("trimmedStories", json);
    }

    [Fact]
    public async Task Limited_AboveEveryColumn_HoldsWhatNoParameterHolds()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.InProgress, closedAt: null);
        await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-1), parentId: epic.Id);
        await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-60), parentId: epic.Id);
        await h.BugAsync(h.Done, closedAt: Now.AddHours(-2));
        await h.BugAsync(h.Done, closedAt: null);
        await h.BugAsync(h.Done, closedAt: Now.AddHours(-100));
        await h.BugAsync(h.InProgress, closedAt: null);

        var whole = Value(await h.Board.GetBoard(default));
        var limited = Value(await h.Board.GetBoard(default, 1000));

        Assert.Equal(whole.Issues.Select(i => i.Key), limited.Issues.Select(i => i.Key));
        Assert.Equal(whole.Issues.Select(i => i.StatusId), limited.Issues.Select(i => i.StatusId));
        Assert.Equal(whole.PastHorizon!.Select(i => i.Key), limited.PastHorizon!.Select(i => i.Key));
        Assert.NotEmpty(limited.PastHorizon!);
        Assert.Empty(limited.TrimmedStories!);
    }

    [Fact]
    public async Task Limited_TheTallyCountsStoriesLeftOutOfBothLists()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.InProgress, closedAt: null);
        var epicKey = IssueKey.Format(h.ProjectKey, epic.Number);
        var inside = await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-1), parentId: epic.Id);
        await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-2), parentId: epic.Id);
        var newestPast = await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-49), parentId: epic.Id);
        await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-50), parentId: epic.Id);
        await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-60), parentId: epic.Id);

        var board = Value(await h.Board.GetBoard(default, 1));

        Assert.Equal(IssueKey.Format(h.ProjectKey, inside.Number), Assert.Single(board.Issues, i => i.Type == "story").Key);
        Assert.Equal(IssueKey.Format(h.ProjectKey, newestPast.Number), Assert.Single(board.PastHorizon!).Key);
        // Five stories; one is in issues and one in pastHorizon.
        Assert.Equal(3, board.TrimmedStories![epicKey]);
        Assert.Single(board.TrimmedStories);
        // The count is of the column inside the horizon, which is what "Show all" draws: four of the five are
        // past it, so the epic's own column holds the two inside it.
        Assert.Equal(2, Assert.Single(board.TerminalCounts!).Count);
    }

    [Fact]
    public async Task Limited_TwoCardsClosedTogether_KeepTheHigherId_AndAnUndatedCardIsOldest()
    {
        var h = await NewAsync();
        await h.BugAsync(h.Done, closedAt: null);
        var older = await h.BugAsync(h.Done, closedAt: Now.AddHours(-3));
        var first = await h.BugAsync(h.Done, closedAt: Now.AddHours(-1));
        var second = await h.BugAsync(h.Done, closedAt: Now.AddHours(-1));

        var two = Value(await h.Board.GetBoard(default, 2));
        Assert.Equal([first, second], two.Issues.Select(i => i.Key).Order());

        var one = Value(await h.Board.GetBoard(default, 1));
        Assert.Equal(second, Assert.Single(one.Issues).Key);

        var three = Value(await h.Board.GetBoard(default, 3));
        Assert.Contains(three.Issues, i => i.Key == older);
        Assert.Equal(3, three.Issues.Count);
        Assert.Equal(4, Assert.Single(three.TerminalCounts!).Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Limited_BelowOne_IsABadRequest(int limit)
    {
        var h = await NewAsync();

        var result = await h.Board.GetBoard(default, limit);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("terminalCards is 1 or more", (string)bad.Value!);
    }

    [Fact]
    public async Task Limited_EachTerminalColumnHasItsOwnLimit_AndItsOwnCount()
    {
        var h = await NewAsync();
        var shipped = new EfHatchStatus { Name = "shipped", SortOrder = 25, IsTerminal = true };
        h.Db.Add(shipped);
        await h.Db.SaveChangesAsync();
        for (var n = 1; n <= 3; n++) await h.BugAsync(h.Done, closedAt: Now.AddHours(-n));
        for (var n = 1; n <= 4; n++) await h.BugAsync(shipped.Id, closedAt: Now.AddHours(-n));

        var board = Value(await h.Board.GetBoard(default, 2));

        Assert.Equal(2, board.Issues.Count(i => i.StatusId == h.Done));
        Assert.Equal(2, board.Issues.Count(i => i.StatusId == shipped.Id));
        Assert.Equal(3, board.TerminalCounts!.Single(c => c.StatusId == h.Done).Count);
        Assert.Equal(4, board.TerminalCounts!.Single(c => c.StatusId == shipped.Id).Count);
    }

    [Fact]
    public async Task Limited_WithTheHorizonOff_StillLimits_AndCountsTheWholeColumn()
    {
        var h = await NewAsync(horizonHours: 0);
        for (var n = 1; n <= 4; n++) await h.BugAsync(h.Done, closedAt: Now.AddHours(-100 * n));

        var board = Value(await h.Board.GetBoard(default, 2));

        Assert.Equal(2, board.Issues.Count);
        Assert.Empty(board.PastHorizon!);
        Assert.Equal(4, Assert.Single(board.TerminalCounts!).Count);
    }

    [Fact]
    public async Task Limited_ForAReaderScopedToOneProject_CountsThatProjectOnly()
    {
        var h = await NewAsync();
        var hidden = await h.AddProjectAsync("HID");
        await h.BugAsync(h.Done, closedAt: Now.AddHours(-1));
        await h.IssueAsync("bug", h.Done, Now.AddHours(-1), projectId: hidden);
        await h.IssueAsync("bug", h.Done, Now.AddHours(-2), projectId: hidden);

        await using var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var board = new BoardController(scoped, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now), TestClaims.DoneHorizon(48));
        var read = Value(await board.GetBoard(default, 5));

        var count = Assert.Single(read.TerminalCounts!);
        Assert.Equal(new TerminalCountDto(h.Done, "AER", 1), count);
    }

    // ---- A limited read: columnCards and fullColumns (HA-3814) ----

    private static string Json(BoardDto board) =>
        System.Text.Json.JsonSerializer.Serialize(board, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

    [Fact]
    public async Task ColumnCards_KeepsTheFirstInTierThenRankOrder_AndCountsTheWhole()
    {
        var h = await NewAsync();
        var a = await h.IssueAsync("bug", h.InProgress, closedAt: null);
        var b = await h.IssueAsync("bug", h.InProgress, closedAt: null);
        var c = await h.IssueAsync("bug", h.InProgress, closedAt: null);
        var urgent = await h.IssueAsync("bug", h.InProgress, closedAt: null);
        a.Rank = 1000;
        b.Rank = 2000;
        c.Rank = 3000;
        urgent.Rank = 9000;
        urgent.Priority = PriorityLevels.Expedited;
        await h.Db.SaveChangesAsync();

        var board = Value(await h.Board.GetBoard(default, columnCards: 2));

        Assert.Equal(
            new[] { urgent, a }.Select(i => IssueKey.Format(h.ProjectKey, i.Number)),
            board.Issues.Where(i => i.StatusId == h.InProgress).Select(i => i.Key));
        Assert.Equal(new TerminalCountDto(h.InProgress, h.ProjectKey, 4), Assert.Single(board.ColumnCounts!));
        Assert.Null(board.TerminalCounts);
    }

    [Fact]
    public async Task ColumnCards_LeavesAWipColumnAndATerminalColumnWhole()
    {
        var h = await NewAsync();
        var wip = new EfHatchStatus { Name = "doing", SortOrder = 15, IsWip = true };
        h.Db.Add(wip);
        await h.Db.SaveChangesAsync();
        for (var n = 1; n <= 3; n++) await h.BugAsync(wip.Id, closedAt: null);
        for (var n = 1; n <= 3; n++) await h.BugAsync(h.Done, closedAt: Now.AddHours(-n));
        for (var n = 1; n <= 3; n++) await h.BugAsync(h.InProgress, closedAt: null);

        var board = Value(await h.Board.GetBoard(default, columnCards: 1));

        Assert.Equal(3, board.Issues.Count(i => i.StatusId == wip.Id));
        Assert.Equal(3, board.Issues.Count(i => i.StatusId == h.Done));
        Assert.Equal(1, board.Issues.Count(i => i.StatusId == h.InProgress));
        Assert.Equal(h.InProgress, Assert.Single(board.ColumnCounts!).StatusId);
    }

    [Fact]
    public async Task ColumnCards_SendsNoDeferredCard_AndNoParameterSendsIt()
    {
        var h = await NewAsync();
        var later = await h.BugAsync(h.Deferred, closedAt: null);
        await h.BugAsync(h.InProgress, closedAt: null);

        Assert.Contains(Value(await h.Board.GetBoard(default)).Issues, i => i.Key == later);
        Assert.Contains(Value(await h.Board.GetBoard(default, terminalCards: 5)).Issues, i => i.Key == later);
        Assert.DoesNotContain(Value(await h.Board.GetBoard(default, columnCards: 5)).Issues, i => i.Key == later);
        Assert.DoesNotContain(Value(await h.Board.GetBoard(default, 5, 5)).Issues, i => i.Key == later);
    }

    [Fact]
    public async Task ColumnCards_NeverLeavesOutAStoryOnAnEpic_AndItDoesNotUseUpTheLimit()
    {
        var h = await NewAsync();
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.StoriesOnEpics = true;
        await h.Db.SaveChangesAsync();
        var epic = await h.IssueAsync("epic", h.InProgress, closedAt: null);
        var stories = new List<string>();
        for (var n = 0; n < 3; n++)
            stories.Add(IssueKey.Format(h.ProjectKey, (await h.IssueAsync("story", h.InProgress, null, parentId: epic.Id)).Number));
        var deferredStory = IssueKey.Format(h.ProjectKey, (await h.IssueAsync("story", h.Deferred, null, parentId: epic.Id)).Number);
        var bugs = new List<string>();
        for (var n = 0; n < 3; n++) bugs.Add(await h.BugAsync(h.InProgress, closedAt: null));

        var board = Value(await h.Board.GetBoard(default, columnCards: 1));
        var keys = board.Issues.Select(i => i.Key).ToList();

        Assert.All(stories, k => Assert.Contains(k, keys));
        Assert.Contains(deferredStory, keys);
        // One card that is not a dot: the epic comes first, in rank order, and uses the one place.
        Assert.Equal(1, board.Issues.Count(i => i.StatusId == h.InProgress && i.Type != "story"));
        Assert.Equal(7, Assert.Single(board.ColumnCounts!).Count);
    }

    [Fact]
    public async Task ColumnCards_AStoryWithStoriesOnEpicsOff_IsCutLikeAnyCard()
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync("epic", h.InProgress, closedAt: null);
        for (var n = 0; n < 3; n++) await h.IssueAsync("story", h.InProgress, null, parentId: epic.Id);

        var board = Value(await h.Board.GetBoard(default, columnCards: 2));

        Assert.Equal(2, board.Issues.Count(i => i.StatusId == h.InProgress));
        Assert.Equal(4, Assert.Single(board.ColumnCounts!).Count);
    }

    // ---- A work ticket is a card or a dot by its children (HA-4201) ----

    private static async Task StoriesOnEpicsAsync(Harness h)
    {
        (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).StoriesOnEpics = true;
        await h.Db.SaveChangesAsync();
    }

    /// <summary>
    /// Epic E; work W under E; work A, story S, bug B, work N under W; task T under S; work M under N; work C under E.
    /// A, S, M and C are carried; E, W, B, N and T keep their cards. All open in one column, all ranks tying.
    /// </summary>
    private static async Task<Dictionary<string, string>> FileTheTreeAsync(Harness h)
    {
        var e = await h.IssueAsync("epic", h.InProgress, null);
        var w = await h.IssueAsync("work", h.InProgress, null, parentId: e.Id);
        var a = await h.IssueAsync("work", h.InProgress, null, parentId: w.Id);
        var s = await h.IssueAsync("story", h.InProgress, null, parentId: w.Id);
        var b = await h.IssueAsync("bug", h.InProgress, null, parentId: w.Id);
        var n = await h.IssueAsync("work", h.InProgress, null, parentId: w.Id);
        var t = await h.IssueAsync("task", h.InProgress, null, parentId: s.Id);
        var m = await h.IssueAsync("work", h.InProgress, null, parentId: n.Id);
        var c = await h.IssueAsync("work", h.InProgress, null, parentId: e.Id);
        return new Dictionary<string, string>
        {
            ["E"] = IssueKey.Format(h.ProjectKey, e.Number), ["W"] = IssueKey.Format(h.ProjectKey, w.Number),
            ["A"] = IssueKey.Format(h.ProjectKey, a.Number), ["S"] = IssueKey.Format(h.ProjectKey, s.Number),
            ["B"] = IssueKey.Format(h.ProjectKey, b.Number), ["N"] = IssueKey.Format(h.ProjectKey, n.Number),
            ["T"] = IssueKey.Format(h.ProjectKey, t.Number), ["M"] = IssueKey.Format(h.ProjectKey, m.Number),
            ["C"] = IssueKey.Format(h.ProjectKey, c.Number),
        };
    }

    [Fact]
    public async Task ColumnCards_NeverLeavesOutAStoryOrAChildlessWorkTicketUnderAnEpicOrAWorkTicket()
    {
        var h = await NewAsync();
        await StoriesOnEpicsAsync(h);
        var k = await FileTheTreeAsync(h);

        var board = Value(await h.Board.GetBoard(default, columnCards: 1));

        Assert.Equal(
            new[] { k["E"], k["A"], k["S"], k["M"], k["C"] }.Order(),
            board.Issues.Select(i => i.Key).Order());
        Assert.Equal(9, Assert.Single(board.ColumnCounts!).Count);
    }

    [Fact]
    public async Task ColumnCards_WithStoriesOnEpicsOff_CutsAChildlessWorkTicketLikeAnyCard()
    {
        var h = await NewAsync();
        await FileTheTreeAsync(h);

        var board = Value(await h.Board.GetBoard(default, columnCards: 2));

        Assert.Equal(2, board.Issues.Count);
        Assert.Equal(9, Assert.Single(board.ColumnCounts!).Count);
    }

    [Fact]
    public async Task ColumnCards_AWorkTicketWhoseOnlyChildIsHidden_KeepsItsCardForAScopedReader()
    {
        var h = await NewAsync();
        await StoriesOnEpicsAsync(h);
        var hidden = await h.AddProjectAsync("HID");
        var e = await h.IssueAsync("epic", h.InProgress, null);
        var w = await h.IssueAsync("work", h.InProgress, null, parentId: e.Id);
        await h.IssueAsync("work", h.InProgress, null, parentId: w.Id, projectId: hidden);

        await using var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var board = new BoardController(scoped, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now), TestClaims.DoneHorizon(48));
        var read = Value(await board.GetBoard(default, columnCards: 1));

        // W has a child the reader cannot see, so it is a card and the one place is E's: W is cut, not carried.
        Assert.Equal(IssueKey.Format(h.ProjectKey, e.Number), Assert.Single(read.Issues).Key);
        Assert.Equal(2, Assert.Single(read.ColumnCounts!).Count);
    }

    [Fact]
    public async Task Limited_TheTallyCountsAWorkParentsLeftOutChildren()
    {
        var h = await NewAsync();
        await StoriesOnEpicsAsync(h);
        var parent = await h.IssueAsync("work", h.InProgress, closedAt: null);
        for (var n = 1; n <= 3; n++) await h.IssueAsync("work", h.Done, closedAt: Now.AddHours(-n), parentId: parent.Id);

        var board = Value(await h.Board.GetBoard(default, terminalCards: 1));

        Assert.Equal(2, board.TrimmedStories![IssueKey.Format(h.ProjectKey, parent.Number)]);
    }

    [Fact]
    public async Task PastHorizon_AChildlessWorkTicketUnderAWorkTicket_RidesAlongThere()
    {
        var h = await NewAsync();
        var parent = await h.IssueAsync("work", h.InProgress, closedAt: null);
        var child = await h.IssueAsync("work", h.Done, closedAt: Now.AddHours(-49), parentId: parent.Id);

        var board = Value(await h.Board.GetBoard(default));

        Assert.DoesNotContain(board.Issues, i => i.Key == IssueKey.Format(h.ProjectKey, child.Number));
        var card = Assert.Single(board.PastHorizon, i => i.Key == IssueKey.Format(h.ProjectKey, child.Number));
        Assert.Equal(IssueKey.Format(h.ProjectKey, parent.Number), card.ParentKey);
    }

    [Fact]
    public async Task PastHorizon_AWorkParentItselfPastTheHorizon_DropsTheChildFromBoth()
    {
        var h = await NewAsync();
        var parent = await h.IssueAsync("work", h.Done, closedAt: Now.AddHours(-100));
        var child = await h.IssueAsync("work", h.Done, closedAt: Now.AddHours(-49), parentId: parent.Id);
        var key = IssueKey.Format(h.ProjectKey, child.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.DoesNotContain(board.Issues, i => i.Key == key);
        Assert.DoesNotContain(board.PastHorizon, i => i.Key == key);
    }

    [Fact]
    public async Task PastHorizon_AWorkParentInADeferredColumn_DropsTheChildButKeepsTheParent()
    {
        var h = await NewAsync();
        var parent = await h.IssueAsync("work", h.Deferred, closedAt: null);
        var child = await h.IssueAsync("work", h.Done, closedAt: Now.AddHours(-49), parentId: parent.Id);
        var key = IssueKey.Format(h.ProjectKey, child.Number);

        var board = Value(await h.Board.GetBoard(default));

        Assert.DoesNotContain(board.Issues, i => i.Key == key);
        Assert.DoesNotContain(board.PastHorizon, i => i.Key == key);
        Assert.Contains(board.Issues, i => i.Key == IssueKey.Format(h.ProjectKey, parent.Number));
    }

    [Fact]
    public async Task FullColumns_ExemptsALimitedAndATerminalColumn_AndLetsADeferredOneThrough()
    {
        var h = await NewAsync();
        for (var n = 1; n <= 3; n++) await h.BugAsync(h.InProgress, closedAt: null);
        for (var n = 1; n <= 3; n++) await h.BugAsync(h.Done, closedAt: Now.AddHours(-n));
        for (var n = 1; n <= 2; n++) await h.BugAsync(h.Deferred, closedAt: null);
        var epic = await h.IssueAsync("epic", h.InProgress, closedAt: null);
        await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-100), parentId: epic.Id);
        await h.IssueAsync("story", h.Done, closedAt: Now.AddHours(-101), parentId: epic.Id);

        var ids = $" {h.InProgress}, {h.Done},{h.Deferred},,9999 ";
        var board = Value(await h.Board.GetBoard(default, terminalCards: 1, columnCards: 1, fullColumns: ids));

        Assert.Equal(4, board.Issues.Count(i => i.StatusId == h.InProgress));
        Assert.Equal(3, board.Issues.Count(i => i.StatusId == h.Done));
        Assert.Equal(2, board.Issues.Count(i => i.StatusId == h.Deferred));
        Assert.Equal(2, board.PastHorizon!.Count);
        Assert.Empty(board.ColumnCounts!);

        var cut = Value(await h.Board.GetBoard(default, terminalCards: 1, columnCards: 1));
        Assert.Equal(1, cut.Issues.Count(i => i.StatusId == h.InProgress));
        Assert.Equal(1, cut.Issues.Count(i => i.StatusId == h.Done));
        Assert.Equal(0, cut.Issues.Count(i => i.StatusId == h.Deferred));
    }

    [Fact]
    public async Task NoColumnParameter_CarriesNoColumnCounts_AndWritesNoName()
    {
        var h = await NewAsync();
        await h.BugAsync(h.InProgress, closedAt: null);

        var board = Value(await h.Board.GetBoard(default, terminalCards: 5));

        Assert.Null(board.ColumnCounts);
        Assert.DoesNotContain("columnCounts", Json(board));
        Assert.Null(Value(await h.Board.GetBoard(default)).ColumnCounts);
    }

    [Fact]
    public async Task ColumnCards_BelowOne_AndAFullColumnsThatIsNotANumber_AreBadRequests()
    {
        var h = await NewAsync();

        var below = Assert.IsType<BadRequestObjectResult>((await h.Board.GetBoard(default, columnCards: 0)).Result);
        Assert.Equal("columnCards is 1 or more - not 0", below.Value);

        var text = Assert.IsType<BadRequestObjectResult>((await h.Board.GetBoard(default, fullColumns: "1,a")).Result);
        Assert.Equal("fullColumns is a comma list of status ids - not 'a'", text.Value);
    }

    // ---- GetCards ----

    [Fact]
    public async Task TwoRealKeysAndAnUnparseableOne_AnswerTwoCards()
    {
        var h = await NewAsync();
        var first = await h.BugAsync(h.InProgress, closedAt: null);
        var second = await h.BugAsync(h.Done, closedAt: Now.AddHours(-1));

        var result = await h.Board.GetCards($"{first},nonsense,{second}", default);

        Assert.Equal([first, second], Value(result).Select(c => c.Key).OrderBy(k => k));
    }

    [Fact]
    public async Task AKeyForAnIssueThatDoesNotExist_IsLeftOut()
    {
        var h = await NewAsync();
        var real = await h.BugAsync(h.InProgress, closedAt: null);
        var missing = IssueKey.Format(h.ProjectKey, 99999);

        var result = await h.Board.GetCards($"{real},{missing}", default);

        Assert.Equal([real], Value(result).Select(c => c.Key));
    }

    [Fact]
    public async Task KeysSpanningTwoProjects_BothAnswer()
    {
        var h = await NewAsync();
        var otherId = await h.AddProjectAsync("OTH");
        var here = await h.BugAsync(h.InProgress, closedAt: null);
        var there = IssueKey.Format("OTH", (await h.IssueAsync("bug", h.InProgress, closedAt: null, projectId: otherId)).Number);

        var result = await h.Board.GetCards($"{here},{there}", default);

        Assert.Equal([here, there], Value(result).Select(c => c.Key).OrderBy(k => k));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task NoKeys_AnswerAnEmptyList(string? keys)
    {
        var h = await NewAsync();

        Assert.Empty(Value(await h.Board.GetCards(keys, default)));
    }

    [Fact]
    public async Task OneHundredAndOneKeys_AreRefused()
    {
        var h = await NewAsync();
        var keys = string.Join(',', Enumerable.Range(1, 101).Select(n => IssueKey.Format(h.ProjectKey, n)));

        var result = await h.Board.GetCards(keys, default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("100", bad.Value!.ToString());
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 10, 18, 12, 0, 0, TimeSpan.Zero);

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException("expected a value");

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required BoardController Board { get; init; }
        public required int ProjectId { get; init; }
        public required string ProjectKey { get; init; }
        public required int InProgress { get; init; }
        public required int Done { get; init; }
        public required int Deferred { get; init; }

        public async Task<EfHatchIssue> IssueAsync(
            string type, int statusId, DateTimeOffset? closedAt, long? parentId = null, string createdBy = "hatch",
            int? projectId = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == (projectId ?? ProjectId));
            var issue = new EfHatchIssue
            {
                ProjectId = project.Id,
                Number = project.NextIssueNumber++,
                Type = type,
                Title = $"a {type}",
                StatusId = statusId,
                Rank = 100,
                ParentId = parentId,
                ClosedAt = closedAt,
                CreatedBy = createdBy,
                CreatedAt = Now,
                UpdatedAt = Now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public async Task<string> BugAsync(int statusId, DateTimeOffset? closedAt) =>
            IssueKey.Format(ProjectKey, (await IssueAsync("bug", statusId, closedAt)).Number);

        /// <summary>A second project on the same board, for a test about a card in a project with its own level.</summary>
        public async Task<int> AddProjectAsync(string key)
        {
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
            Db.Add(project);
            await Db.SaveChangesAsync();
            return project.Id;
        }

        /// <summary>The project's level, written straight onto the row - see <see cref="ProjectPriorities"/>.</summary>
        public async Task SetProjectLevelAsync(string level, int? projectId = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == (projectId ?? ProjectId));
            project.Priority = level;
            await Db.SaveChangesAsync();
        }
    }

    private static async Task<Harness> NewAsync(int horizonHours = 48)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var inProgress = new EfHatchStatus { Name = "in progress", SortOrder = 10 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true };
        var later = new EfHatchStatus { Name = "later", SortOrder = 30, IsDeferred = true };
        db.AddRange(project, inProgress, done, later);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            Options = options,
            Board = new BoardController(db, actors, TestClaims.With(), time, TestClaims.DoneHorizon(horizonHours)),
            ProjectId = project.Id,
            ProjectKey = project.Key,
            InProgress = inProgress.Id,
            Done = done.Id,
            Deferred = later.Id,
        };
    }
}
