using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The gate itself, through the two doors that ask it: a move whose <c>from</c>
/// is outside the section and whose <c>to</c> is inside is refused while the
/// section is at or over its limit, unless the issue is already counted or a
/// person overrides it - see HA-89.
/// </summary>
public class WipMoveTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 28, 12, 0, 0, TimeSpan.Zero);

    // ---- The move ----

    [Fact]
    public async Task AMoveIntoAFullSection_Is409AndWritesNothing()
    {
        var h = await NewAsync();
        await h.StoryAsync(h.InProgress);
        await h.StoryAsync(h.InProgress);
        var moving = await h.StoryAsync(h.ToDo);
        var before = Value(await h.Issues.GetIssue(moving, default));
        var eventsBefore = (await h.EventsAsync(moving)).Count;

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        var refusal = Assert.IsType<ConflictObjectResult>(result.Result);
        var dto = Assert.IsType<WipRefusalDto>(refusal.Value);
        Assert.Equal("the WIP section is full - 2 of 2 stories, bugs, and work tickets are in it", dto.Error);
        Assert.Equal(2, dto.Load);
        Assert.Equal(2, dto.Limit);

        var after = Value(await h.Issues.GetIssue(moving, default));
        Assert.Equal(h.ToDo, after.StatusId);
        Assert.Equal(before.Rank, after.Rank);
        Assert.Equal(eventsBefore, (await h.EventsAsync(moving)).Count);
    }

    // ---- The filing ----

    [Fact]
    public async Task AStoryFiledIntoAFullSection_Is409AndMintsNothing()
    {
        var h = await NewAsync();
        await h.StoryAsync(h.InProgress);
        await h.StoryAsync(h.InProgress);
        var before = await h.Db.Issues.CountAsync();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "story", "one too many", null, null, null, null, StatusId: h.InProgress), default);

        var refusal = Assert.IsType<ConflictObjectResult>(result.Result);
        var dto = Assert.IsType<WipRefusalDto>(refusal.Value);
        Assert.Equal("the WIP section is full - 2 of 2 stories, bugs, and work tickets are in it", dto.Error);
        Assert.Equal(2, dto.Load);
        Assert.Equal(2, dto.Limit);
        Assert.Equal(before, await h.Db.Issues.CountAsync());
    }

    // ---- The patch ----

    [Fact]
    public async Task APatchIntoAFullSection_IsTheSame409AndWritesNothing()
    {
        var h = await NewAsync();
        await h.StoryAsync(h.InProgress);
        await h.StoryAsync(h.InProgress);
        var moving = await h.StoryAsync(h.ToDo);
        var eventsBefore = (await h.EventsAsync(moving)).Count;

        var result = await h.Issues.PatchIssue(moving, Patch(statusId: h.InProgress), default);

        var refusal = Assert.IsType<ConflictObjectResult>(result.Result);
        var dto = Assert.IsType<WipRefusalDto>(refusal.Value);
        Assert.Equal("the WIP section is full - 2 of 2 stories, bugs, and work tickets are in it", dto.Error);
        Assert.Equal(2, dto.Load);
        Assert.Equal(2, dto.Limit);

        var after = Value(await h.Issues.GetIssue(moving, default));
        Assert.Equal(h.ToDo, after.StatusId);
        Assert.Equal(eventsBefore, (await h.EventsAsync(moving)).Count);
    }

    // ---- Bulk ----

    [Fact]
    public async Task ABulkMoveNamingTwoStoriesAndATask_MovesTheTaskAndFailsEachStory()
    {
        var h = await NewAsync();
        await h.StoryAsync(h.InProgress);
        await h.StoryAsync(h.InProgress);
        var storyOne = await h.StoryAsync(h.ToDo);
        var storyTwo = await h.StoryAsync(h.ToDo);
        var task = await h.IssueAsync("task", h.ToDo);

        var result = Value(await h.Issues.BulkEdit(Bulk([storyOne, storyTwo, task], statusId: h.InProgress), default));

        Assert.Equal([task], result.Changed);
        Assert.Equal(2, result.Failures.Count);
        foreach (var failure in result.Failures)
        {
            Assert.Contains(failure.Key, new[] { storyOne, storyTwo });
            Assert.Equal("the WIP section is full - 2 of 2 stories, bugs, and work tickets are in it", failure.Reason);
        }
    }

    [Fact]
    public async Task ABulkMoveWithOneSlotFree_MovesTheFirstStoryAndRefusesTheSecond()
    {
        var h = await NewAsync();
        await h.StoryAsync(h.InProgress);
        var storyOne = await h.StoryAsync(h.ToDo);
        var storyTwo = await h.StoryAsync(h.ToDo);

        var result = Value(await h.Issues.BulkEdit(Bulk([storyOne, storyTwo], statusId: h.InProgress), default));

        Assert.Equal([storyOne], result.Changed);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(storyTwo, failure.Key);
        Assert.Equal("the WIP section is full - 2 of 2 stories, bugs, and work tickets are in it", failure.Reason);
    }

    [Fact]
    public async Task ABulkMoveOfAStoryAndItsBugTogether_BothLandUnderALimitOfOne()
    {
        var h = await NewAsync(storyLimit: 1);
        var story = await h.StoryAsync(h.ToDo);
        var bug = await h.BugAsync(h.ToDo, story);

        var result = Value(await h.Issues.BulkEdit(Bulk([story, bug], statusId: h.InProgress), default));

        Assert.Equal([story, bug], result.Changed);
        Assert.Empty(result.Failures);
    }

    [Fact]
    public async Task ABugAdmittedBecauseItsStoryParentAlreadyStandsInTheSection_LandsDespiteTheFullLimit()
    {
        var h = await NewAsync(storyLimit: 1);
        var story = await h.StoryAsync(h.InProgress);
        var bug = await h.BugAsync(h.ToDo, story);

        var result = await h.Issues.MoveIssue(bug, new IssueMoveRequest(h.InProgress, null, null), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);
    }

    [Fact]
    public async Task AnUnrelatedBugWithNoAncestorInside_IsStillRefusedUnderTheSameLimit()
    {
        var h = await NewAsync(storyLimit: 1);
        await h.StoryAsync(h.InProgress);
        var bug = await h.BugAsync(h.ToDo);

        var result = await h.Issues.MoveIssue(bug, new IssueMoveRequest(h.InProgress, null, null), default);

        Assert.IsType<ConflictObjectResult>(result.Result);
    }

    [Fact]
    public async Task AStoryAndItsBugCarryFromToDoThroughInReviewUnderALimitOfOne()
    {
        var h = await NewAsync(storyLimit: 1);
        var story = await h.StoryAsync(h.ToDo);
        var bug = await h.BugAsync(h.ToDo, story);

        var storyIn = await h.Issues.MoveIssue(story, new IssueMoveRequest(h.InProgress, null, null), default);
        Assert.Equal(h.InProgress, Value(storyIn).StatusId);

        var bugIn = await h.Issues.MoveIssue(bug, new IssueMoveRequest(h.InProgress, null, null), default);
        Assert.Equal(h.InProgress, Value(bugIn).StatusId);

        var bugOn = await h.Issues.MoveIssue(bug, new IssueMoveRequest(h.InReview, null, null), default);
        Assert.Equal(h.InReview, Value(bugOn).StatusId);
    }

    // ---- The override ----

    [Fact]
    public async Task APersonsOverride_LandsTheMoveAndWritesBothEvents()
    {
        var h = await NewAsync();
        await h.StoryAsync(h.InProgress);
        await h.StoryAsync(h.InProgress);
        var moving = await h.StoryAsync(h.ToDo);

        var result = await h.Issues.MoveIssue(
            moving, new IssueMoveRequest(h.InProgress, null, null, WipOverride: true), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);

        var events = await h.EventsAsync(moving);
        var statusChanged = Assert.Single(events, e => e.Kind == EfHatchIssueEvent.StatusChanged);
        var overridden = Assert.Single(events, e => e.Kind == EfHatchIssueEvent.WipOverridden);
        Assert.Equal("Nathan", statusChanged.Actor);
        Assert.Equal("Nathan", overridden.Actor);

        var payload = overridden.Payload!.Value;
        Assert.Equal(2, payload.GetProperty("limit").GetInt32());
        Assert.Equal(3, payload.GetProperty("load").GetInt32());
        Assert.Equal("In Progress", payload.GetProperty("to").GetString());
    }

    [Fact]
    public async Task AKeysOverride_Is403AndWritesNothingWhateverTheLoad()
    {
        var h = await NewAsync();
        await h.StoryAsync(h.InProgress);
        await h.StoryAsync(h.InProgress);
        var full = await h.StoryAsync(h.ToDo);
        h.Caller.Key = AKey();

        var refusedFull = await h.Issues.MoveIssue(
            full, new IssueMoveRequest(h.InProgress, null, null, WipOverride: true), default);
        var objFull = Assert.IsType<ObjectResult>(refusedFull.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, objFull.StatusCode);
        Assert.Equal("overriding the WIP limit is a person's call, not an agent's", objFull.Value);
        Assert.Equal(h.ToDo, Value(await h.Issues.GetIssue(full, default)).StatusId);

        // And the same where the section has room.
        var roomy = await h.StoryAsync(h.ToDo);
        var refusedRoomy = await h.Issues.PatchIssue(roomy, Patch(statusId: h.InReview) with { WipOverride = true }, default);
        var objRoomy = Assert.IsType<ObjectResult>(refusedRoomy.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, objRoomy.StatusCode);
        Assert.Equal(h.ToDo, Value(await h.Issues.GetIssue(roomy, default)).StatusId);
    }

    [Fact]
    public async Task AKeylessRunnerWhereTheWallIsOff_IsTheSame403()
    {
        var h = await NewAsync();
        var moving = await h.StoryAsync(h.ToDo);
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        var refused = await h.Issues.MoveIssue(
            moving, new IssueMoveRequest(h.InProgress, null, null, WipOverride: true), default);

        var obj = Assert.IsType<ObjectResult>(refused.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
    }

    [Fact]
    public async Task APersonsOverrideWithRoom_WritesOnlyStatusChanged()
    {
        var h = await NewAsync();
        var moving = await h.StoryAsync(h.ToDo);

        await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null, WipOverride: true), default);

        var kinds = (await h.EventsAsync(moving)).Select(e => e.Kind).ToList();
        Assert.Contains(EfHatchIssueEvent.StatusChanged, kinds);
        Assert.DoesNotContain(EfHatchIssueEvent.WipOverridden, kinds);
    }

    // ---- Never gated ----

    [Fact]
    public async Task AMoveWithinTheSection_IsNeverGated()
    {
        var h = await NewAsync();
        await h.StoryAsync(h.InProgress);
        var moving = await h.StoryAsync(h.InProgress);

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InReview, null, null), default);

        Assert.Equal(h.InReview, Value(result).StatusId);
    }

    [Fact]
    public async Task AMoveOutOfTheSection_IsNeverGated()
    {
        var h = await NewAsync();
        await h.StoryAsync(h.InProgress);
        var moving = await h.StoryAsync(h.InReview);

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.ToDo, null, null), default);

        Assert.Equal(h.ToDo, Value(result).StatusId);
    }

    [Fact]
    public async Task ATaskOrAnEpicMovingIn_IsNeverGated()
    {
        var h = await NewAsync();
        await h.StoryAsync(h.InProgress);
        await h.StoryAsync(h.InProgress);
        var task = await h.IssueAsync("task", h.ToDo);
        var epic = await h.IssueAsync("epic", h.ToDo);

        Assert.Equal(h.InProgress, Value(await h.Issues.MoveIssue(task, new IssueMoveRequest(h.InProgress, null, null), default)).StatusId);
        Assert.Equal(h.InProgress, Value(await h.Issues.MoveIssue(epic, new IssueMoveRequest(h.InProgress, null, null), default)).StatusId);
    }

    [Fact]
    public async Task AStoryWithALiveClaimMovingIn_IsNeverGated()
    {
        var h = await NewAsync();
        await h.StoryAsync(h.InProgress);
        await h.StoryAsync(h.InProgress);
        var claimed = await h.StoryAsync(h.ToDo);
        await h.ClaimAsync(claimed);

        var result = await h.Issues.MoveIssue(claimed, new IssueMoveRequest(h.InProgress, null, null), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);
    }

    [Fact]
    public async Task AReorderWithinAColumn_IsNeverGated()
    {
        var h = await NewAsync();
        await h.StoryAsync(h.InProgress);
        var moving = await h.StoryAsync(h.InProgress);

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null, h.InProgress), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);
        Assert.DoesNotContain(EfHatchIssueEvent.WipOverridden, (await h.EventsAsync(moving)).Select(e => e.Kind));
    }

    // ---- Room, and its edges ----

    [Fact]
    public async Task ARefusedMove_SucceedsOnceASlotFreesUp()
    {
        var h = await NewAsync();
        await h.StoryAsync(h.InProgress);
        var toFree = await h.StoryAsync(h.InProgress);
        var moving = await h.StoryAsync(h.ToDo);

        var refused = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);
        Assert.IsType<ConflictObjectResult>(refused.Result);

        // Out of the section entirely - In Review counts too, so a move there
        // would not have freed anything.
        await h.Issues.MoveIssue(toFree, new IssueMoveRequest(h.Done, null, null), default);

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);
        Assert.Equal(h.InProgress, Value(result).StatusId);
    }

    [Fact]
    public async Task WithNoLimitSet_EveryMoveBehavesAsBefore_FlagOrNot()
    {
        var h = await NewAsync(withLimit: false);
        var a = await h.StoryAsync(h.ToDo);
        var b = await h.StoryAsync(h.ToDo);

        var moved = await h.Issues.MoveIssue(a, new IssueMoveRequest(h.InProgress, null, null), default);
        Assert.Equal(h.InProgress, Value(moved).StatusId);

        var overridden = await h.Issues.MoveIssue(b, new IssueMoveRequest(h.InProgress, null, null, WipOverride: true), default);
        Assert.Equal(h.InProgress, Value(overridden).StatusId);

        foreach (var key in new[] { a, b })
            Assert.DoesNotContain(EfHatchIssueEvent.WipOverridden, (await h.EventsAsync(key)).Select(e => e.Kind));
    }

    [Fact]
    public async Task MovingAnOverriddenStoryBackOut_IsAnOrdinaryMove()
    {
        var h = await NewAsync();
        await h.StoryAsync(h.InProgress);
        await h.StoryAsync(h.InProgress);
        var overridden = await h.StoryAsync(h.ToDo);
        await h.Issues.MoveIssue(overridden, new IssueMoveRequest(h.InProgress, null, null, WipOverride: true), default);

        var result = await h.Issues.MoveIssue(overridden, new IssueMoveRequest(h.ToDo, null, null), default);

        Assert.Equal(h.ToDo, Value(result).StatusId);
        var kinds = (await h.EventsAsync(overridden)).Select(e => e.Kind).ToList();
        Assert.Equal(1, kinds.Count(k => k == EfHatchIssueEvent.WipOverridden));
        Assert.Equal(2, kinds.Count(k => k == EfHatchIssueEvent.StatusChanged));
    }

    // ---- The epic slice ----

    [Fact]
    public async Task AnEpicMoveIntoAFullEpicSlice_Is409AndWritesNothing()
    {
        var h = await NewAsync(withEpicLimit: 2);
        await h.EpicAsync(h.InProgress);
        await h.EpicAsync(h.InProgress);
        var moving = await h.EpicAsync(h.ToDo);
        var eventsBefore = (await h.EventsAsync(moving)).Count;

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        var refusal = Assert.IsType<ConflictObjectResult>(result.Result);
        var dto = Assert.IsType<WipRefusalDto>(refusal.Value);
        Assert.Equal("the WIP section is full - 2 of 2 epics and work tickets with children are in it", dto.Error);
        Assert.Equal(2, dto.Load);
        Assert.Equal(2, dto.Limit);

        var after = Value(await h.Issues.GetIssue(moving, default));
        Assert.Equal(h.ToDo, after.StatusId);
        Assert.Equal(eventsBefore, (await h.EventsAsync(moving)).Count);
    }

    [Fact]
    public async Task AStoryMoveIsNeverGatedByAFullEpicSlice()
    {
        var h = await NewAsync(withEpicLimit: 2);
        await h.EpicAsync(h.InProgress);
        await h.EpicAsync(h.InProgress);
        var moving = await h.StoryAsync(h.ToDo);

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);
    }

    [Fact]
    public async Task AnEpicMoveIsNeverGatedByAFullStoryAndBugSlice()
    {
        var h = await NewAsync(withEpicLimit: 2);
        await h.StoryAsync(h.InProgress);
        await h.StoryAsync(h.InProgress);
        var moving = await h.EpicAsync(h.ToDo);

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);
    }

    [Fact]
    public async Task APersonsOverrideOfAnEpic_LandsTheMoveAndWritesTheEpicSlicesNumbers()
    {
        var h = await NewAsync(withEpicLimit: 2);
        await h.EpicAsync(h.InProgress);
        await h.EpicAsync(h.InProgress);
        var moving = await h.EpicAsync(h.ToDo);

        var result = await h.Issues.MoveIssue(
            moving, new IssueMoveRequest(h.InProgress, null, null, WipOverride: true), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);

        var overridden = Assert.Single(await h.EventsAsync(moving), e => e.Kind == EfHatchIssueEvent.WipOverridden);
        var payload = overridden.Payload!.Value;
        Assert.Equal(2, payload.GetProperty("limit").GetInt32());
        Assert.Equal(3, payload.GetProperty("load").GetInt32());
        Assert.Equal("In Progress", payload.GetProperty("to").GetString());
    }

    [Fact]
    public async Task AKeysOverrideOfAnEpic_Is403()
    {
        var h = await NewAsync(withEpicLimit: 2);
        await h.EpicAsync(h.InProgress);
        await h.EpicAsync(h.InProgress);
        var full = await h.EpicAsync(h.ToDo);
        h.Caller.Key = AKey();

        var refused = await h.Issues.MoveIssue(
            full, new IssueMoveRequest(h.InProgress, null, null, WipOverride: true), default);

        var obj = Assert.IsType<ObjectResult>(refused.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal(h.ToDo, Value(await h.Issues.GetIssue(full, default)).StatusId);
    }

    [Fact]
    public async Task ABulkMoveOfTwoEpicsWithOneSlotFree_MovesTheFirstAndRefusesTheSecond()
    {
        var h = await NewAsync(withEpicLimit: 2);
        await h.EpicAsync(h.InProgress);
        var epicOne = await h.EpicAsync(h.ToDo);
        var epicTwo = await h.EpicAsync(h.ToDo);

        var result = Value(await h.Issues.BulkEdit(Bulk([epicOne, epicTwo], statusId: h.InProgress), default));

        Assert.Equal([epicOne], result.Changed);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(epicTwo, failure.Key);
        Assert.Equal("the WIP section is full - 2 of 2 epics and work tickets with children are in it", failure.Reason);
    }

    [Fact]
    public async Task ABatchMovingOneStoryAndOneEpic_CountsEachAgainstItsOwnSliceOnly()
    {
        var h = await NewAsync(withEpicLimit: 2);
        await h.StoryAsync(h.InProgress);
        await h.EpicAsync(h.InProgress);
        var story = await h.StoryAsync(h.ToDo);
        var epic = await h.EpicAsync(h.ToDo);

        var result = Value(await h.Issues.BulkEdit(Bulk([story, epic], statusId: h.InProgress), default));

        Assert.Equal([story, epic], result.Changed);
        Assert.Empty(result.Failures);
    }

    // ---- An epic's own limit ----
    //
    // HA-112: a story or a bug moving from outside the section to inside it,
    // whose parent is an epic, is held to that epic's own WipLimit (null
    // reading as no limit) - independent of the section-wide slice above, and
    // held only where a person has typed a number.

    [Fact]
    public async Task AMoveIntoAnEpicWithNoLimit_Lands()
    {
        var h = await NewAsync(withLimit: false);
        var epic = await h.EpicAsync(h.InProgress);
        await h.StoryAsync(h.InProgress, epic);
        var moving = await h.StoryAsync(h.ToDo, epic);

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);
    }

    [Fact]
    public async Task AMoveIntoAnEpicAtItsLimit_Is409NamingTheEpicAndWritesNothing()
    {
        var h = await NewAsync(withLimit: false);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var moving = await h.StoryAsync(h.ToDo, epic);
        var eventsBefore = (await h.EventsAsync(moving)).Count;

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        var refusal = Assert.IsType<ConflictObjectResult>(result.Result);
        var dto = Assert.IsType<WipRefusalDto>(refusal.Value);
        Assert.Equal($"{epic} is at its limit - 1 of 1 of its stories, bugs, and work tickets is in the WIP section", dto.Error);
        Assert.Equal(1, dto.Load);
        Assert.Equal(1, dto.Limit);

        var after = Value(await h.Issues.GetIssue(moving, default));
        Assert.Equal(h.ToDo, after.StatusId);
        Assert.Equal(eventsBefore, (await h.EventsAsync(moving)).Count);
    }

    [Fact]
    public async Task AMoveIntoAWorkTicketsLimit_Is409NamingItAndWritesNothing()
    {
        var h = await NewAsync(withLimit: false);
        var parent = await h.EpicAsync(h.InProgress, wipLimit: 1, type: "work");
        await h.IssueAsync("work", h.InProgress, parent);
        var moving = await h.IssueAsync("work", h.ToDo, parent);
        var eventsBefore = (await h.EventsAsync(moving)).Count;

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        var refusal = Assert.IsType<ConflictObjectResult>(result.Result);
        var dto = Assert.IsType<WipRefusalDto>(refusal.Value);
        Assert.Equal($"{parent} is at its limit - 1 of 1 of its stories, bugs, and work tickets is in the WIP section", dto.Error);

        Assert.Equal(h.ToDo, Value(await h.Issues.GetIssue(moving, default)).StatusId);
        Assert.Equal(eventsBefore, (await h.EventsAsync(moving)).Count);
    }

    [Fact]
    public async Task APersonsOverrideOfAWorkTicketsLimit_LandsAndWritesOneEventNamingIt()
    {
        var h = await NewAsync(withLimit: false);
        var parent = await h.EpicAsync(h.InProgress, wipLimit: 1, type: "work");
        await h.IssueAsync("work", h.InProgress, parent);
        var moving = await h.IssueAsync("work", h.ToDo, parent);

        var result = await h.Issues.MoveIssue(
            moving, new IssueMoveRequest(h.InProgress, null, null, WipOverride: true), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);
        var overridden = Assert.Single(await h.EventsAsync(moving), e => e.Kind == EfHatchIssueEvent.WipOverridden);
        Assert.Equal(parent, overridden.Payload!.Value.GetProperty("epic").GetString());
    }

    [Fact]
    public async Task APersonsOverrideOfAnEpicsOwnLimit_LandsAndWritesOneEventNamingTheEpic()
    {
        var h = await NewAsync(withLimit: false);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var moving = await h.StoryAsync(h.ToDo, epic);

        var result = await h.Issues.MoveIssue(
            moving, new IssueMoveRequest(h.InProgress, null, null, WipOverride: true), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);

        var events = await h.EventsAsync(moving);
        Assert.Single(events, e => e.Kind == EfHatchIssueEvent.StatusChanged);
        var overridden = Assert.Single(events, e => e.Kind == EfHatchIssueEvent.WipOverridden);
        Assert.Equal("Nathan", overridden.Actor);

        var payload = overridden.Payload!.Value;
        Assert.Equal(1, payload.GetProperty("limit").GetInt32());
        Assert.Equal(2, payload.GetProperty("load").GetInt32());
        Assert.Equal("In Progress", payload.GetProperty("to").GetString());
        Assert.Equal(epic, payload.GetProperty("epic").GetString());
    }

    [Fact]
    public async Task AKeysOverrideOfAnEpicsOwnLimit_Is403AndWritesNothing()
    {
        var h = await NewAsync(withLimit: false);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var full = await h.StoryAsync(h.ToDo, epic);
        h.Caller.Key = AKey();

        var refused = await h.Issues.MoveIssue(
            full, new IssueMoveRequest(h.InProgress, null, null, WipOverride: true), default);

        var obj = Assert.IsType<ObjectResult>(refused.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal(h.ToDo, Value(await h.Issues.GetIssue(full, default)).StatusId);
    }

    [Fact]
    public async Task APatchIntoAnEpicAtItsLimit_IsTheSame409AndWritesNothing()
    {
        var h = await NewAsync(withLimit: false);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var moving = await h.StoryAsync(h.ToDo, epic);
        var eventsBefore = (await h.EventsAsync(moving)).Count;

        var result = await h.Issues.PatchIssue(moving, Patch(statusId: h.InProgress), default);

        var refusal = Assert.IsType<ConflictObjectResult>(result.Result);
        var dto = Assert.IsType<WipRefusalDto>(refusal.Value);
        Assert.Equal($"{epic} is at its limit - 1 of 1 of its stories, bugs, and work tickets is in the WIP section", dto.Error);

        var after = Value(await h.Issues.GetIssue(moving, default));
        Assert.Equal(h.ToDo, after.StatusId);
        Assert.Equal(eventsBefore, (await h.EventsAsync(moving)).Count);
    }

    [Fact]
    public async Task ABulkMoveNamingOneStoryUnderAFullEpic_FailsItByKeyWithTheEpicsSentence()
    {
        var h = await NewAsync(withLimit: false);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var moving = await h.StoryAsync(h.ToDo, epic);

        var result = Value(await h.Issues.BulkEdit(Bulk([moving], statusId: h.InProgress), default));

        Assert.Empty(result.Changed);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(moving, failure.Key);
        Assert.Equal($"{epic} is at its limit - 1 of 1 of its stories, bugs, and work tickets is in the WIP section", failure.Reason);
    }

    [Fact]
    public async Task ABulkMoveOfTwoStoriesUnderAnEpicWithRoomForOne_MovesTheFirstAndFailsTheSecondWithTheEpicsSentence()
    {
        var h = await NewAsync(withLimit: false);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 2);
        await h.StoryAsync(h.InProgress, epic);
        var storyOne = await h.StoryAsync(h.ToDo, epic);
        var storyTwo = await h.StoryAsync(h.ToDo, epic);

        var result = Value(await h.Issues.BulkEdit(Bulk([storyOne, storyTwo], statusId: h.InProgress), default));

        Assert.Equal([storyOne], result.Changed);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(storyTwo, failure.Key);
        Assert.Equal($"{epic} is at its limit - 2 of 2 of its stories, bugs, and work tickets are in the WIP section", failure.Reason);
    }

    [Fact]
    public async Task ABulkMoveRefusedByAFullEpic_SpendsNoSectionSlot_AndAnUnrelatedStoryStillLands()
    {
        var h = await NewAsync(storyLimit: 2);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var underEpic = await h.StoryAsync(h.ToDo, epic);
        var unrelated = await h.StoryAsync(h.ToDo);

        var result = Value(await h.Issues.BulkEdit(Bulk([underEpic, unrelated], statusId: h.InProgress), default));

        Assert.Equal([unrelated], result.Changed);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(underEpic, failure.Key);
        Assert.Equal($"{epic} is at its limit - 1 of 1 of its stories, bugs, and work tickets is in the WIP section", failure.Reason);
    }

    [Fact]
    public async Task APatchThatMovesInAndReparentsUnderAFullEpicInTheSameRequest_IsRefusedByTheParentItIsLeftWith()
    {
        var h = await NewAsync(withLimit: false);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var moving = await h.StoryAsync(h.ToDo);
        var eventsBefore = (await h.EventsAsync(moving)).Count;

        var result = await h.Issues.PatchIssue(moving, Patch(statusId: h.InProgress, parentKey: epic), default);

        var refusal = Assert.IsType<ConflictObjectResult>(result.Result);
        var dto = Assert.IsType<WipRefusalDto>(refusal.Value);
        Assert.Equal($"{epic} is at its limit - 1 of 1 of its stories, bugs, and work tickets is in the WIP section", dto.Error);

        var after = Value(await h.Issues.GetIssue(moving, default));
        Assert.Equal(h.ToDo, after.StatusId);
        Assert.Null(after.ParentKey);
        Assert.Equal(eventsBefore, (await h.EventsAsync(moving)).Count);
    }

    [Fact]
    public async Task APatchThatMovesInAndClearsItsParentInTheSameRequest_IsJudgedWithNoParentAndLands()
    {
        var h = await NewAsync(withLimit: false);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var moving = await h.StoryAsync(h.ToDo, epic);

        var result = await h.Issues.PatchIssue(moving, Patch(statusId: h.InProgress, parentKey: ""), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);
        Assert.Null(Value(result).ParentKey);
    }

    [Fact]
    public async Task AMoveRefusedByBothTheSectionAndItsEpic_SaysTheSectionsSentence()
    {
        var h = await NewAsync(storyLimit: 1);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var moving = await h.StoryAsync(h.ToDo, epic);

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        var refusal = Assert.IsType<ConflictObjectResult>(result.Result);
        var dto = Assert.IsType<WipRefusalDto>(refusal.Value);
        Assert.Equal("the WIP section is full - 1 of 1 stories, bugs, and work tickets are in it", dto.Error);
    }

    [Fact]
    public async Task APersonsOverrideOfBothLimits_WritesTheSectionsEventFirstThenTheEpics()
    {
        var h = await NewAsync(storyLimit: 1);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var moving = await h.StoryAsync(h.ToDo, epic);

        var result = await h.Issues.MoveIssue(
            moving, new IssueMoveRequest(h.InProgress, null, null, WipOverride: true), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);

        // Events come back newest first; sort by id ascending to read the
        // order they were written in.
        var overrides = (await h.EventsAsync(moving))
            .Where(e => e.Kind == EfHatchIssueEvent.WipOverridden)
            .OrderBy(e => e.Id)
            .ToList();
        Assert.Equal(2, overrides.Count);

        var section = overrides[0].Payload!.Value;
        Assert.Equal(1, section.GetProperty("limit").GetInt32());
        Assert.Equal(2, section.GetProperty("load").GetInt32());
        Assert.False(section.TryGetProperty("epic", out _));

        var epicPayload = overrides[1].Payload!.Value;
        Assert.Equal(1, epicPayload.GetProperty("limit").GetInt32());
        Assert.Equal(2, epicPayload.GetProperty("load").GetInt32());
        Assert.Equal(epic, epicPayload.GetProperty("epic").GetString());
    }

    // ---- Never held by an epic's own limit ----

    [Fact]
    public async Task ATaskUnderAFullEpic_IsNeverGatedByIt()
    {
        var h = await NewAsync(withLimit: false);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var task = await h.IssueAsync("task", h.ToDo, epic);

        var result = await h.Issues.MoveIssue(task, new IssueMoveRequest(h.InProgress, null, null), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);
    }

    [Fact]
    public async Task ABugWhoseParentIsAStoryUnderAFullEpic_IsNeverGatedByTheEpicsLimit()
    {
        var h = await NewAsync(withLimit: false);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var outsideStory = await h.StoryAsync(h.ToDo, epic);
        var bug = await h.BugAsync(h.ToDo, outsideStory);

        // The bug's own parent is the story, not the epic - the epic's limit
        // never asks about it, whatever its grandparent's load.
        var result = await h.Issues.MoveIssue(bug, new IssueMoveRequest(h.InProgress, null, null), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);
    }

    [Fact]
    public async Task AStoryAlreadyInsideReparentedUnderAFullEpic_IsNeverGated_TheRuleIsOnTheMoveIn()
    {
        var h = await NewAsync(withLimit: false);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var already = await h.StoryAsync(h.InProgress);

        var result = await h.Issues.PatchIssue(already, Patch(parentKey: epic), default);

        Assert.Equal(epic, Value(result).ParentKey);
    }

    [Fact]
    public async Task AStoryWithALiveClaimMovingIntoAFullEpic_IsNeverGated()
    {
        var h = await NewAsync(withLimit: false);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var claimed = await h.StoryAsync(h.ToDo, epic);
        await h.ClaimAsync(claimed);

        var result = await h.Issues.MoveIssue(claimed, new IssueMoveRequest(h.InProgress, null, null), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);
    }

    // ---- A work ticket is held by its shape ----

    [Theory]
    [InlineData(true, "epics and work tickets with children")]
    [InlineData(false, "stories, bugs, and work tickets")]
    public async Task AWorkTicketMovedIntoItsFullSlice_Is409AndWritesNothing(bool hasChildren, string words)
    {
        var h = await NewAsync(storyLimit: 1, withEpicLimit: 1);
        if (hasChildren) await h.EpicAsync(h.InProgress);
        else await h.StoryAsync(h.InProgress);
        var moving = await h.IssueAsync("work", h.ToDo);
        if (hasChildren) await h.IssueAsync("task", h.ToDo, moving);
        var eventsBefore = (await h.EventsAsync(moving)).Count;

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        var dto = Assert.IsType<WipRefusalDto>(Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Equal($"the WIP section is full - 1 of 1 {words} are in it", dto.Error);
        Assert.Equal(h.ToDo, Value(await h.Issues.GetIssue(moving, default)).StatusId);
        Assert.Equal(eventsBefore, (await h.EventsAsync(moving)).Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWorkTicket_IsNotGatedByTheOtherShapesFullSlice(bool hasChildren)
    {
        var h = await NewAsync(storyLimit: 1, withEpicLimit: 1);
        if (hasChildren) await h.StoryAsync(h.InProgress);
        else await h.EpicAsync(h.InProgress);
        var moving = await h.IssueAsync("work", h.ToDo);
        if (hasChildren) await h.IssueAsync("task", h.ToDo, moving);

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);
    }

    [Fact]
    public async Task AWorkTicketFiledIntoAFullStoryAndBugSlice_Is409AndMintsNothing()
    {
        var h = await NewAsync(storyLimit: 1);
        await h.StoryAsync(h.InProgress);
        var before = await h.Db.Issues.CountAsync();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "work", "one too many", null, null, null, null, StatusId: h.InProgress), default);

        var dto = Assert.IsType<WipRefusalDto>(Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Equal("the WIP section is full - 1 of 1 stories, bugs, and work tickets are in it", dto.Error);
        Assert.Equal(before, await h.Db.Issues.CountAsync());
    }

    [Fact]
    public async Task AChildlessWorkTicketUnderAnEpicAtItsLimit_IsHeldAsAStoryIs()
    {
        var h = await NewAsync(storyLimit: 10);
        var epic = await h.EpicAsync(h.ToDo, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        var moving = await h.IssueAsync("work", h.ToDo, epic);

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        var dto = Assert.IsType<WipRefusalDto>(Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Contains(epic, dto.Error);
        Assert.Equal(h.ToDo, Value(await h.Issues.GetIssue(moving, default)).StatusId);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AProjectOwingItsDecisionsLimit_HoldsOnlyAWorkTicketWithNoChildren(bool hasChildren, bool held)
    {
        var h = await NewAsync(storyLimit: 10);
        await h.OweQuestionAsync();
        await h.LimitDecisionsAsync(1);
        var moving = await h.IssueAsync("work", h.ToDo);
        if (hasChildren) await h.IssueAsync("task", h.ToDo, moving);

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        if (held)
        {
            var dto = Assert.IsType<WipRefusalDto>(Assert.IsType<ConflictObjectResult>(result.Result).Value);
            Assert.StartsWith("AER owes 1 of 1 decisions - ", dto.Error);
        }
        else
        {
            Assert.Equal(h.InProgress, Value(result).StatusId);
        }
    }

    // ---- A project's limit on decisions owed (HA-3459) ----

    [Fact]
    public async Task AStoryMovedIntoTheSectionWhileTheProjectOwesItsLimit_Is409NamingTheDecisions()
    {
        var h = await NewAsync(storyLimit: 10);
        var first = await h.OweQuestionAsync();
        var second = await h.OweQuestionAsync();
        await h.LimitDecisionsAsync(2);
        var moving = await h.StoryAsync(h.ToDo);
        var eventsBefore = (await h.EventsAsync(moving)).Count;

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        var refusal = Assert.IsType<ConflictObjectResult>(result.Result);
        var dto = Assert.IsType<WipRefusalDto>(refusal.Value);
        Assert.Equal($"AER owes 2 of 2 decisions - answer the questions on {first} and {second}, first", dto.Error);
        Assert.Equal(2, dto.Load);
        Assert.Equal(2, dto.Limit);
        Assert.Equal([first, second], dto.Keys);
        Assert.Equal(h.ToDo, Value(await h.Issues.GetIssue(moving, default)).StatusId);
        Assert.Equal(eventsBefore, (await h.EventsAsync(moving)).Count);
    }

    [Fact]
    public async Task AQuestionAndAPullRequest_AreNamedInTheirOwnHalves()
    {
        var h = await NewAsync(storyLimit: 10);
        var question = await h.OweQuestionAsync();
        var pullRequest = await h.OwePullRequestAsync();
        await h.LimitDecisionsAsync(2);
        var moving = await h.StoryAsync(h.ToDo);

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        var dto = Assert.IsType<WipRefusalDto>(Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Equal(
            $"AER owes 2 of 2 decisions - answer the questions on {question}, or approve the pull requests on {pullRequest}, first",
            dto.Error);
        Assert.Equal([question, pullRequest], dto.Keys);
    }

    [Fact]
    public async Task ABugIsHeldTheSameWay()
    {
        var h = await NewAsync(storyLimit: 10);
        await h.OweQuestionAsync();
        await h.LimitDecisionsAsync(1);
        var bug = await h.BugAsync(h.ToDo);

        var result = await h.Issues.MoveIssue(bug, new IssueMoveRequest(h.InProgress, null, null), default);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(h.ToDo, Value(await h.Issues.GetIssue(bug, default)).StatusId);
    }

    [Fact]
    public async Task APatchIntoTheSectionWhileTheProjectOwesItsLimit_IsTheSame409()
    {
        var h = await NewAsync(storyLimit: 10);
        await h.OweQuestionAsync();
        await h.LimitDecisionsAsync(1);
        var moving = await h.StoryAsync(h.ToDo);

        var result = await h.Issues.PatchIssue(moving, Patch(statusId: h.InProgress), default);

        var dto = Assert.IsType<WipRefusalDto>(Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.StartsWith("AER owes 1 of 1 decisions - ", dto.Error);
        Assert.Equal(h.ToDo, Value(await h.Issues.GetIssue(moving, default)).StatusId);
    }

    [Fact]
    public async Task AStoryFiledIntoTheSectionWhileTheProjectOwesItsLimit_Is409AndMintsNothing()
    {
        var h = await NewAsync(storyLimit: 10);
        await h.OweQuestionAsync();
        await h.LimitDecisionsAsync(1);
        var before = await h.Db.Issues.CountAsync();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "story", "one too many", null, null, null, null, StatusId: h.InProgress), default);

        var dto = Assert.IsType<WipRefusalDto>(Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.StartsWith("AER owes 1 of 1 decisions - ", dto.Error);
        Assert.Equal(before, await h.Db.Issues.CountAsync());
    }

    [Fact]
    public async Task ABulkMoveHoldsTheProjectsStories_AndTheyTakeNoSlotFromAFreeOne()
    {
        var h = await NewAsync(storyLimit: 1);
        await h.OweQuestionAsync();
        await h.LimitDecisionsAsync(1);
        var heldOne = await h.StoryAsync(h.ToDo);
        var heldTwo = await h.StoryAsync(h.ToDo);
        var free = await h.StoryInOtherProjectAsync(h.ToDo);

        var result = Value(await h.Issues.BulkEdit(Bulk([heldOne, heldTwo, free], statusId: h.InProgress), default));

        // The section's one slot is still free for the story that is not held.
        Assert.Equal([free], result.Changed);
        Assert.Equal(2, result.Failures.Count);
        foreach (var failure in result.Failures)
            Assert.StartsWith("AER owes 1 of 1 decisions - ", failure.Reason);
    }

    [Fact]
    public async Task WhatTheGateDoesNotHold_Lands()
    {
        var h = await NewAsync(storyLimit: 10);
        await h.OweQuestionAsync();
        await h.LimitDecisionsAsync(1);

        // A task and an epic are never held.
        var task = await h.IssueAsync("task", h.ToDo);
        var epic = await h.EpicAsync(h.ToDo);
        Assert.Equal(h.InProgress, Value(await h.Issues.MoveIssue(task, new IssueMoveRequest(h.InProgress, null, null), default)).StatusId);
        Assert.Equal(h.InProgress, Value(await h.Issues.MoveIssue(epic, new IssueMoveRequest(h.InProgress, null, null), default)).StatusId);

        // A story already in the section moves within it and out of it.
        var inside = await h.StoryAsync(h.InProgress);
        Assert.Equal(h.InReview, Value(await h.Issues.MoveIssue(inside, new IssueMoveRequest(h.InReview, null, null), default)).StatusId);
        Assert.Equal(h.ToDo, Value(await h.Issues.MoveIssue(inside, new IssueMoveRequest(h.ToDo, null, null), default)).StatusId);

        // A story of a project with no decisions limit, and a project below it.
        var other = await h.StoryInOtherProjectAsync(h.ToDo);
        Assert.Equal(h.InProgress, Value(await h.Issues.MoveIssue(other, new IssueMoveRequest(h.InProgress, null, null), default)).StatusId);

        await h.LimitDecisionsAsync(2);
        var below = await h.StoryAsync(h.ToDo);
        Assert.Equal(h.InProgress, Value(await h.Issues.MoveIssue(below, new IssueMoveRequest(h.InProgress, null, null), default)).StatusId);
    }

    [Fact]
    public async Task AFullSection_IsSaidFirst_WhereTheProjectOwesItsLimitToo()
    {
        var h = await NewAsync(storyLimit: 1);
        await h.StoryAsync(h.InProgress);
        await h.OweQuestionAsync();
        await h.LimitDecisionsAsync(1);
        var moving = await h.StoryAsync(h.ToDo);

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        var dto = Assert.IsType<WipRefusalDto>(Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Equal("the WIP section is full - 1 of 1 stories, bugs, and work tickets are in it", dto.Error);
        Assert.Null(dto.Keys);
    }

    [Fact]
    public async Task AnEpicAtItsLimit_IsSaidFirst_WhereTheProjectOwesItsLimitToo()
    {
        var h = await NewAsync(withLimit: false);
        var epic = await h.EpicAsync(h.InProgress, wipLimit: 1);
        await h.StoryAsync(h.InProgress, epic);
        await h.OweQuestionAsync();
        await h.LimitDecisionsAsync(1);
        var moving = await h.StoryAsync(h.ToDo, epic);

        var result = await h.Issues.MoveIssue(moving, new IssueMoveRequest(h.InProgress, null, null), default);

        var dto = Assert.IsType<WipRefusalDto>(Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.StartsWith($"{epic} is at its limit", dto.Error);
        Assert.Null(dto.Keys);
    }

    [Fact]
    public async Task APersonsOverrideOfTheDecisionsLimit_LandsAndWritesOneEventNamingTheProject()
    {
        var h = await NewAsync(storyLimit: 10);
        await h.OweQuestionAsync();
        await h.OweQuestionAsync();
        await h.LimitDecisionsAsync(2);
        var moving = await h.StoryAsync(h.ToDo);

        var result = await h.Issues.MoveIssue(
            moving, new IssueMoveRequest(h.InProgress, null, null, WipOverride: true), default);

        Assert.Equal(h.InProgress, Value(result).StatusId);
        var overridden = Assert.Single(await h.EventsAsync(moving), e => e.Kind == EfHatchIssueEvent.WipOverridden);
        Assert.Equal("Nathan", overridden.Actor);
        var payload = overridden.Payload!.Value;
        Assert.Equal(2, payload.GetProperty("limit").GetInt32());
        Assert.Equal(2, payload.GetProperty("owed").GetInt32());
        Assert.Equal("In Progress", payload.GetProperty("to").GetString());
        Assert.Equal("AER", payload.GetProperty("project").GetString());
        Assert.False(payload.TryGetProperty("epic", out _));
        Assert.False(payload.TryGetProperty("load", out _));
    }

    [Fact]
    public async Task AKeysOverrideOfTheDecisionsLimit_Is403()
    {
        var h = await NewAsync(storyLimit: 10);
        await h.OweQuestionAsync();
        await h.LimitDecisionsAsync(1);
        var moving = await h.StoryAsync(h.ToDo);
        h.Caller.Key = AKey();

        var result = await h.Issues.MoveIssue(
            moving, new IssueMoveRequest(h.InProgress, null, null, WipOverride: true), default);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        Assert.Equal(h.ToDo, Value(await h.Issues.GetIssue(moving, default)).StatusId);
    }

    [Fact]
    public void TheSentenceNamesAtMostFiveKeys_ThenAndNMore()
    {
        var owed = new DecisionsOwed.ProjectDecisions(
            "HA", 7, ["HA-1", "HA-2", "HA-3", "HA-4", "HA-5", "HA-6"], ["HA-7"]);

        var (sentence, keys) = Wip.DecisionsSentence(owed);

        Assert.Equal("HA owes 7 of 7 decisions - answer the questions on HA-1, HA-2, HA-3, HA-4, HA-5 and 2 more, first", sentence);
        Assert.Equal(["HA-1", "HA-2", "HA-3", "HA-4", "HA-5"], keys);
    }

    [Fact]
    public void TheSentenceSpendsItsFiveKeysAcrossBothLists()
    {
        var owed = new DecisionsOwed.ProjectDecisions(
            "HA", 6, ["HA-12", "HA-30"], ["HA-40", "HA-41", "HA-42", "HA-43"]);

        var (sentence, keys) = Wip.DecisionsSentence(owed);

        Assert.Equal(
            "HA owes 6 of 6 decisions - answer the questions on HA-12 and HA-30, or approve the pull requests on HA-40, HA-41, HA-42 and 1 more, first",
            sentence);
        Assert.Equal(["HA-12", "HA-30", "HA-40", "HA-41", "HA-42"], keys);
    }

    [Fact]
    public void AKeyThatWaitsTwice_IsNamedOnce()
    {
        var owed = new DecisionsOwed.ProjectDecisions("HA", 3, ["HA-12", "HA-12"], ["HA-40"]);

        var (sentence, keys) = Wip.DecisionsSentence(owed);

        Assert.Equal("HA owes 3 of 3 decisions - answer the questions on HA-12, or approve the pull requests on HA-40, first", sentence);
        Assert.Equal(["HA-12", "HA-40"], keys);
    }

    [Fact]
    public void AListWithNone_IsLeftOut()
    {
        var owed = new DecisionsOwed.ProjectDecisions("HA", 1, [], ["HA-40"]);

        Assert.Equal(
            "HA owes 1 of 1 decisions - approve the pull requests on HA-40, first",
            Wip.DecisionsSentence(owed).Sentence);
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required int ProjectId { get; init; }
        public required int ToDo { get; init; }
        public required int InProgress { get; init; }
        public required int InReview { get; init; }
        public required int Done { get; init; }

        public Task<string> StoryAsync(int statusId, string? parentKey = null) => IssueAsync("story", statusId, parentKey);

        public async Task<string> EpicAsync(int statusId, int? wipLimit = null, string type = "epic")
        {
            var key = await IssueAsync(type, statusId);
            if (wipLimit is not null)
            {
                IssueKey.TryParse(key, out var projectKey, out var number);
                var issue = await Db.Issues.WithKey(projectKey, number).FirstAsync();
                issue.WipLimit = wipLimit;
                await Db.SaveChangesAsync();
            }

            return key;
        }

        public Task<string> BugAsync(int statusId, string? parentKey = null) => IssueAsync("bug", statusId, parentKey);

        public async Task<string> IssueAsync(string type, int statusId, string? parentKey = null)
        {
            long? parentId = null;
            if (parentKey is not null)
            {
                IssueKey.TryParse(parentKey, out var parentProjectKey, out var parentNumber);
                parentId = (await Db.Issues.WithKey(parentProjectKey, parentNumber).FirstAsync()).Id;
            }

            var now = Time.GetUtcNow();
            var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
            var number = project.NextIssueNumber++;
            var issue = new EfHatchIssue
            {
                ProjectId = ProjectId,
                ParentId = parentId,
                Number = number,
                Type = type,
                Title = type,
                StatusId = statusId,
                Rank = 100,
                CreatedBy = "hatch",
                CreatedAt = now,
                UpdatedAt = now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return $"AER-{number}";
        }

        /// <summary>Sets the decisions limit of the project the harness files into.</summary>
        public async Task LimitDecisionsAsync(int limit)
        {
            (await Db.Projects.SingleAsync(p => p.Id == ProjectId)).DecisionsLimit = limit;
            await Db.SaveChangesAsync();
        }

        /// <summary>A task in the section with a question waiting on it - one decision owed, on a type the section does not count.</summary>
        public async Task<string> OweQuestionAsync()
        {
            var key = await IssueAsync("task", InProgress);
            IssueKey.TryParse(key, out var projectKey, out var number);
            var issue = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            Db.Comments.Add(new EfHatchComment
            {
                IssueId = issue.Id, Author = "hatch", AuthorKind = ActorKind.Key, Body = "which way?",
                Kind = EfHatchComment.Question, CreatedAt = Time.GetUtcNow(),
            });
            await Db.SaveChangesAsync();
            return key;
        }

        /// <summary>A task in review with a clean, green pull request - one decision owed.</summary>
        public async Task<string> OwePullRequestAsync()
        {
            var key = await IssueAsync("task", InReview);
            IssueKey.TryParse(key, out var projectKey, out var number);
            var issue = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            issue.PullRequestUrl = "https://example.test/acme/aerie/pull/1";
            const string canonical = "example.test/acme/aerie";
            var at = Time.GetUtcNow();
            Db.MergeChecks.Add(new EfHatchMergeCheck
            {
                IssueId = issue.Id, Remote = canonical, Canonical = canonical, Trunk = "main", TrunkSha = "t1",
                Branch = "ha-1", BranchSha = "b1", Verdict = MergeVerdicts.Clean,
                CheckedAt = at, Runner = "somewhere", CheckedBy = "hatch",
            });
            Db.BuildChecks.Add(new EfHatchBuildCheck
            {
                IssueId = issue.Id, Remote = canonical, Canonical = canonical, Branch = "ha-1", Sha = "b1",
                ShaSince = at, Verdict = BuildVerdicts.Passed, CheckedAt = at, Runner = "somewhere", CheckedBy = "hatch",
            });
            await Db.SaveChangesAsync();
            return key;
        }

        /// <summary>A story of a second project, which has no decisions limit.</summary>
        public async Task<string> StoryInOtherProjectAsync(int statusId)
        {
            var project = await Db.Projects.SingleOrDefaultAsync(p => p.Key == "OTH");
            if (project is null)
            {
                project = new EfHatchProject { Key = "OTH", Name = "Other", CreatedAt = Time.GetUtcNow() };
                Db.Add(project);
                await Db.SaveChangesAsync();
            }

            var number = project.NextIssueNumber++;
            Db.Issues.Add(new EfHatchIssue
            {
                ProjectId = project.Id, Number = number, Type = "story", Title = "story", StatusId = statusId,
                Rank = 100, CreatedBy = "hatch", CreatedAt = Time.GetUtcNow(), UpdatedAt = Time.GetUtcNow(),
            });
            await Db.SaveChangesAsync();
            return $"OTH-{number}";
        }

        public async Task ClaimAsync(string key)
        {
            var now = Time.GetUtcNow();
            IssueKey.TryParse(key, out var projectKey, out var number);
            var issue = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            issue.ClaimToken = Guid.NewGuid();
            issue.ClaimedBy = "hatch";
            issue.ClaimRunner = "somewhere:/checkouts/one";
            issue.ClaimedAt = now;
            issue.ClaimHeartbeatAt = now;
            await Db.SaveChangesAsync();
        }

        public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(string key) =>
            Value(await Thread.GetEvents(key, default));
    }

    private static async Task<Harness> NewAsync(bool withLimit = true, int storyLimit = 2, int? withEpicLimit = null)
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var todo = new EfHatchStatus { Name = "To Do", SortOrder = 10 };
        var inProgress = new EfHatchStatus { Name = "In Progress", SortOrder = 20, IsWip = true };
        var inReview = new EfHatchStatus { Name = "In Review", SortOrder = 30, IsWip = true };
        var done = new EfHatchStatus { Name = "Done", SortOrder = 40, IsTerminal = true };
        db.AddRange(project, todo, inProgress, inReview, done);
        await db.SaveChangesAsync();

        if (withLimit)
        {
            db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.StoriesAndBugs, Limit = storyLimit });
            await db.SaveChangesAsync();
        }

        if (withEpicLimit is { } epicLimit)
        {
            db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.Epics, Limit = epicLimit });
            await db.SaveChangesAsync();
        }

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };
        var ranks = new RankService(db);
        var actors = new StubActorDirectory();
        var claims = TestClaims.With();

        return new Harness
        {
            Db = db,
            Time = time,
            Issues = new IssuesController(db, ranks, actors, claims, caller, time, new ProjectAccess(db, actors)),
            Thread = new IssueThreadController(db, caller, time),
            Caller = caller,
            ProjectId = project.Id,
            ToDo = todo.Id,
            InProgress = inProgress.Id,
            InReview = inReview.Id,
            Done = done.Id,
        };
    }

    /// <summary>Whoever the test says is holding the phone. Their name is the audit actor.</summary>
    private sealed class StubCallerIdentity : ICallerIdentity
    {
        public EfPerson? Person { get; set; }

        public EfApiKey? Key { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Actor? Local { get; set; }

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);

        public Task<bool> IsProgramAsync(CancellationToken ct) =>
            Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? Local?.Name ?? CallerIdentity.Unattributed);
    }

    private static EfApiKey AKey() => new()
    {
        Name = "hatch",
        Prefix = "hatch_ak_x",
        Hash = [1],
        CreatedAt = Now,
    };

    private static IssuePatchRequest Patch(int? statusId = null, string? parentKey = null) =>
        new(null, null, null, statusId, parentKey, null, null, null, null, null);

    private static IssueBulkEditRequest Bulk(IReadOnlyList<string> keys, int? statusId = null) =>
        new(keys, null, statusId, null, null, null);

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    private static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => $"{o.StatusCode}: {o.Value}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
