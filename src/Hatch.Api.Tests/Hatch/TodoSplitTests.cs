using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Splits a todo into two, through <c>POST /api/lists/{key}/todos</c>'s <c>splitFromKey</c> and through the
/// <c>make</c> kind of the queue. The second peers the first: its asker, source, due date and holder, right
/// below it in the rank, with a <c>split</c> event on each in one save.
/// </summary>
public class TodoSplitTests
{
    private static async Task<(TodoWorld World, TodoSession Mary, IssueDto First)> WithAFullFirstAsync()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);

        var first = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest(
            "Fix the gate", null, "2026-12-24", new AssigneeRequest(ActorKind.Person, w.Joe.Id),
            new AskedByRequest("Sam", w.Joe.Id), new SourceRequest("meeting", "it sticks", "https://example.test/m", "standup")), default));

        return (w, mary, first);
    }

    // ---- What the second takes from the first ----

    [Fact]
    public async Task TheSecondCopiesTheFirstsAsker_Source_DueDate_AndHolder_ButNotDescriptionNeedsTicketOrGiven()
    {
        var (w, mary, first) = await WithAFullFirstAsync();

        var second = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mow the far lawn", null, null, null, SplitFromKey: first.Key), default));

        Assert.Equal(("Sam", w.Joe.Id), (second.AskedBy!.Name, second.AskedBy.PersonId));
        Assert.Equal(("meeting", "it sticks", "https://example.test/m", "standup"), (second.Source!.Kind, second.Source.Quote, second.Source.Link, second.Source.Name));
        Assert.Equal(first.DueAt, second.DueAt);
        Assert.Equal(w.Joe.Id, second.Assignee!.Id);

        Assert.Equal("", second.Description);
        Assert.Equal(false, second.NeedsTicket);
        Assert.Null(second.Given);

        var row = await w.RowAsync(second.Key);
        Assert.Equal(w.Joe.Id, row.AssigneePersonId);
        Assert.Null(row.GivenByPersonId);
    }

    [Fact]
    public async Task ASplitOfATodoLeftOutOfTheReport_IsLeftOutToo_AndTheFirstStaysSo()
    {
        var (w, mary, first) = await WithAFullFirstAsync();
        await w.EditRowAsync(first.Key, row => row.LeftOutOfReport = true);

        // A session of its own, as a request would have: this one has the first todo cached as it was made.
        mary = await w.OpenAsync(w.Mary);
        var second = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mow the far lawn", null, null, null, SplitFromKey: first.Key), default));

        Assert.True((await w.RowAsync(second.Key)).LeftOutOfReport);
        Assert.True((await w.RowAsync(first.Key)).LeftOutOfReport);
    }

    [Fact]
    public async Task ASplitOfATodoInTheReport_IsInItToo()
    {
        var (w, mary, first) = await WithAFullFirstAsync();

        var second = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mow the far lawn", null, null, null, SplitFromKey: first.Key), default));

        Assert.False((await w.RowAsync(second.Key)).LeftOutOfReport);
        Assert.False((await w.RowAsync(first.Key)).LeftOutOfReport);
    }

    [Fact]
    public async Task ASplitOfATodoWithNoHolder_LeavesTheSecondUnassigned()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var first = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Fix the gate", null, null, null), default));

        var second = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mow the far lawn", null, null, null, SplitFromKey: first.Key), default));

        Assert.Null(second.Assignee);
    }

    // ---- Where the second lands ----

    [Fact]
    public async Task TheSecondStandsDirectlyAfterTheFirst_PlacedAndNotInTheInbox_AndCarriesATodayLine()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var first = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Fix the gate", null, null, null), default));
        await mary.Todos.PutTodoPlace(first.Key, new TodoPlaceRequest(), default);
        Value(await mary.Lists.PutToday("TODO", new TodoTodayRequest(first.Key), default));

        var second = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mow the far lawn", null, null, null, SplitFromKey: first.Key), default));

        var list = Value(await mary.Lists.GetTodos("TODO", default));
        Assert.Equal([first.Key, second.Key], list.Ranked.Select(c => c.Key));
        Assert.Empty(list.Inbox);

        var secondRow = await w.RowAsync(second.Key);
        var line = Assert.Single(await w.TodayLinesAsync());
        Assert.Equal(secondRow.Id, line.After);
    }

    [Fact]
    public async Task ASplitOfATodoStillInTheInbox_LeavesTheSecondInTheInboxToo()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var first = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Fix the gate", null, null, null), default));

        var second = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mow the far lawn", null, null, null, SplitFromKey: first.Key), default));

        var list = Value(await mary.Lists.GetTodos("TODO", default));
        Assert.Empty(list.Ranked);
        Assert.Equal([second.Key, first.Key], list.Inbox.Select(c => c.Key));
    }

    // ---- The events, and what is left untouched ----

    [Fact]
    public async Task BothWriteASplitEvent_AndTheFirstsCommentsAndTimeStayUntouched()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var first = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Fix the gate", null, null, null), default));
        Assert.Equal("written", Assert.Single(await TodoChangesControllerTests.Send(mary.Changes,
            new { id = Guid.NewGuid(), kind = "comment", todo = first.Key, body = "started" })).Outcome);
        Assert.Equal("written", Assert.Single(await TodoChangesControllerTests.Send(mary.Changes,
            new { id = Guid.NewGuid(), kind = "time", todo = first.Key, startedAt = TodoTestClock.Now.AddMinutes(-5).ToString("O"), ranSeconds = 60 })).Outcome);
        var commentsBefore = (await w.CommentsAsync(first.Key)).Select(c => c.Id).ToList();
        var timesBefore = (await w.TimesAsync()).Select(t => t.Id).ToList();
        var firstEventsBefore = (await w.EventsAsync(first.Key)).Count;

        var second = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mow the far lawn", null, null, null, SplitFromKey: first.Key), default));

        var firstEvents = await w.EventsAsync(first.Key);
        Assert.Equal(firstEventsBefore + 1, firstEvents.Count);
        var firstSplit = Assert.Single(firstEvents, e => e.Kind == EfHatchIssueEvent.Split);
        Assert.Equal($$"""{"into":"{{second.Key}}"}""", firstSplit.Payload);

        var secondEvents = await w.EventsAsync(second.Key);
        Assert.Contains(EfHatchIssueEvent.Created, secondEvents.Select(e => e.Kind));
        var secondSplit = Assert.Single(secondEvents, e => e.Kind == EfHatchIssueEvent.Split);
        Assert.Equal($$"""{"from":"{{first.Key}}"}""", secondSplit.Payload);

        Assert.Equal(commentsBefore, (await w.CommentsAsync(first.Key)).Select(c => c.Id));
        Assert.Equal(timesBefore, (await w.TimesAsync()).Select(t => t.Id));
    }

    // ---- The queue's make ----

    [Fact]
    public async Task AQueuedSplit_WithNoEdit_WritesNoRetitledOnTheFirst()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Assert.Equal("written", Assert.Single(await TodoChangesControllerTests.Send(mary.Changes,
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Fix the gate" } })).Outcome);

        var results = await TodoChangesControllerTests.Send(mary.Changes,
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Mow the far lawn", splitFromKey = "TODO-1" } });

        Assert.Equal("written", Assert.Single(results).Outcome);
        Assert.DoesNotContain(EfHatchIssueEvent.Retitled, (await w.EventsAsync("TODO-1")).Select(e => e.Kind));
    }

    [Fact]
    public async Task AQueuedSplitSentTwice_WritesOneNewTodo_AndOneSplitEventOnEach()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Assert.Equal("written", Assert.Single(await TodoChangesControllerTests.Send(mary.Changes,
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Fix the gate" } })).Outcome);

        var change = new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Mow the far lawn", splitFromKey = "TODO-1" } };
        var first = Assert.Single(await TodoChangesControllerTests.Send(mary.Changes, change));
        var again = Assert.Single(await TodoChangesControllerTests.Send((await w.OpenAsync(w.Mary)).Changes, change));

        Assert.Equal("written", first.Outcome);
        Assert.Equal("already_written", again.Outcome);
        Assert.Equal(2, await w.CountIssuesAsync("TODO"));
        Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.Split);
        Assert.Single(await w.EventsAsync("TODO-2"), e => e.Kind == EfHatchIssueEvent.Split);
    }

    [Fact]
    public async Task ASplitInTheSameRequest_CanNameTheFirstByItsMakesChangeId()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var made = Guid.NewGuid();

        var results = await TodoChangesControllerTests.Send(mary.Changes,
            new { id = made, kind = "make", list = "TODO", fields = new { title = "Fix the gate" } },
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Mow the far lawn", splitFromKey = made } });

        Assert.Equal(["written", "written"], results.Select(r => r.Outcome));
        Assert.Equal("TODO-2", results[1].Key);
        Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.Split);
    }

    [Fact]
    public async Task AMakeThatSplitsFromAChangeNeverMade_IsRefused()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var result = Assert.Single(await TodoChangesControllerTests.Send(mary.Changes,
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Mow the far lawn", splitFromKey = Guid.NewGuid() } }));

        Assert.Equal("refused", result.Outcome);
        Assert.Equal(0, await w.CountIssuesAsync("TODO"));
    }

    // ---- Refusals ----

    [Fact]
    public async Task ByAKey_IsRefusedWithOneSentence_AndNothingIsWritten()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var first = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Fix the gate", null, null, null), default));
        var key = await w.OpenKeyAsync();

        var result = await key.Lists.AddTodo("TODO", new TodoCreateRequest("Mow the far lawn", null, null, null, SplitFromKey: first.Key), default);

        var forbidden = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
        Assert.Equal("splitting a todo is a person's own, not an agent's", forbidden.Value);
        Assert.Equal(1, await w.CountIssuesAsync("TODO"));
    }

    public static TheoryData<TodoCreateRequest> ExtraFields => new()
    {
        new TodoCreateRequest("Mow the far lawn", "a description", null, null),
        new TodoCreateRequest("Mow the far lawn", null, "2026-12-31", null),
        new TodoCreateRequest("Mow the far lawn", null, null, new AssigneeRequest(ActorKind.Person, Guid.NewGuid())),
        new TodoCreateRequest("Mow the far lawn", null, null, null, new AskedByRequest("Someone")),
        new TodoCreateRequest("Mow the far lawn", null, null, null, Source: new SourceRequest("slack")),
        new TodoCreateRequest("Mow the far lawn", null, null, null, NeedsTicket: true),
        new TodoCreateRequest("Mow the far lawn", null, null, null, FiledFromKey: "AER-1"),
    };

    [Theory]
    [MemberData(nameof(ExtraFields))]
    public async Task WithAnyOtherField_IsRefused_AndNothingIsWritten(TodoCreateRequest extra)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var first = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Fix the gate", null, null, null), default));

        var request = extra with { SplitFromKey = first.Key };
        var refusal = Refusal(await mary.Lists.AddTodo("TODO", request, default));

        Assert.Equal("a split takes its asker, source, due date and holder from the first - send only a title", refusal);
        Assert.Equal(1, await w.CountIssuesAsync("TODO"));
    }

    [Fact]
    public async Task OfAClosedFirst_IsConflict_AndNothingIsWritten()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var first = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Fix the gate", null, null, null), default));
        await mary.Todos.PutTodoState(first.Key, new TodoStateRequest("dropped"), default);

        var result = await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mow the far lawn", null, null, null, SplitFromKey: first.Key), default);

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Contains("closed", conflict.Value!.ToString());
        Assert.Equal(1, await w.CountIssuesAsync("TODO"));
    }

    [Fact]
    public async Task NamingAnotherListsTodo_IsRefused()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddListAsync("OTHER", w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        var otherFirst = Created(await mary.Lists.AddTodo("OTHER", new TodoCreateRequest("Elsewhere", null, null, null), default));

        var refusal = Refusal(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mow the far lawn", null, null, null, SplitFromKey: otherFirst.Key), default));

        Assert.Equal($"{otherFirst.Key} is not a todo in TODO", refusal);
        Assert.Equal(0, await w.CountIssuesAsync("TODO"));
    }

    [Fact]
    public async Task NamingABoardIssue_IsRefused()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var refusal = Refusal(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mow the far lawn", null, null, null, SplitFromKey: w.BoardIssueKey), default));

        Assert.Equal($"{w.BoardIssueKey} is not a todo in TODO", refusal);
    }

    [Fact]
    public async Task NamingNoSuchTodo_IsRefused()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var refusal = Refusal(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mow the far lawn", null, null, null, SplitFromKey: "TODO-99"), default));

        Assert.Equal("TODO-99 is not a todo in TODO", refusal);
    }

    // ---- Helpers ----

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new Xunit.Sdk.XunitException($"expected a value, got {result.Result}");

    private static IssueDto Created(ActionResult<IssueDto> result)
    {
        var created = Assert.IsType<CreatedResult>(result.Result);
        return Assert.IsType<IssueDto>(created.Value);
    }

    private static string Refusal<T>(ActionResult<T> result) =>
        Assert.IsType<BadRequestObjectResult>(result.Result).Value!.ToString()!;
}
