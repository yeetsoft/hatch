using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A todo that waits on a board ticket: the two routes, and the <c>wait</c> and <c>unwait</c> changes that run the same code. The rows
/// the board reads and what an outsider reads are held to their old answers in <see cref="TodoWaitsHostTests"/>, which needs a database.
/// </summary>
public class TodoWaitsTests
{
    private static async Task<TodoSession> WithATodoAsync(TodoWorld w, string title = "Mend the gate")
    {
        var mary = await w.OpenAsync(w.Mary);
        Assert.IsType<CreatedResult>((await mary.Lists.AddTodo("TODO", new TodoCreateRequest(title, null, null, null), default)).Result);
        return mary;
    }

    private static IssueDto Ok(ActionResult<IssueDto> result) =>
        result.Value ?? throw new Xunit.Sdk.XunitException($"expected the todo, got {result.Result}");

    private static string Said(ActionResult<IssueDto> result, int status)
    {
        var answer = Assert.IsAssignableFrom<ObjectResult>(result.Result);
        Assert.Equal(status, answer.StatusCode);
        return answer.Value!.ToString()!;
    }

    private static async Task<List<EfHatchIssueDependency>> EdgesAsync(TodoWorld w)
    {
        await using var db = new HatchContext(w.Options);
        return await db.Dependencies.IgnoreQueryFilters().AsNoTracking().OrderBy(d => d.Id).ToListAsync();
    }

    private static async Task<List<string>> WaitEventsAsync(TodoWorld w, string key) =>
        (await w.EventsAsync(key)).Where(e => e.Kind is EfHatchIssueEvent.DependencyAdded or EfHatchIssueEvent.DependencyRemoved)
            .Select(e => $"{e.Kind} {e.Payload}").ToList();

    private static Task<IReadOnlyList<TodoChangeResult>> Send(TodoSession s, params object[] changes) => TodoChangesControllerTests.Send(s.Changes, changes);

    private static object Wait(string kind, object todo, object? ticket, Guid? id = null) => new Dictionary<string, object?>
    {
        ["id"] = id ?? Guid.NewGuid(), ["kind"] = kind, ["todo"] = todo, ["ticket"] = ticket,
    };

    // ---- The routes ----

    [Fact]
    public async Task AMember_MakesATodoWaitOnATicket_AndStopsIt_AndEachAnswersTheTodo()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        var board = await w.RowAsync("AER-1");

        var waiting = Ok(await mary.Waits.PutWait("TODO-1", "AER-1", default));

        Assert.Equal("TODO-1", waiting.Key);
        Assert.Equal(["AER-1"], waiting.DependsOnKeys);

        // The row is the one a board's dependency is: the todo waits, the ticket is waited on. Nothing new.
        var edge = Assert.Single(await EdgesAsync(w));
        Assert.Equal(((await w.RowAsync("TODO-1")).Id, board.Id), (edge.IssueId, edge.DependsOnId));
        Assert.Equal("Mary", edge.CreatedBy);

        var stopped = Ok(await mary.Waits.DeleteWait("TODO-1", "AER-1", default));

        Assert.Equal("TODO-1", stopped.Key);
        Assert.Empty(stopped.DependsOnKeys);
        Assert.Empty(await EdgesAsync(w));
    }

    [Fact]
    public async Task EachCall_WritesOneEventOnTheTodo_InTheShapeABoardsDependencyHas_AndNothingOnTheTicket()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        var ticketEvents = (await w.EventsAsync("AER-1")).Count;
        var ticketTouched = (await w.RowAsync("AER-1")).UpdatedAt;

        await mary.Waits.PutWait("TODO-1", "AER-1", default);
        await mary.Waits.DeleteWait("TODO-1", "AER-1", default);

        var events = (await w.EventsAsync("TODO-1")).Where(e => e.Kind is EfHatchIssueEvent.DependencyAdded or EfHatchIssueEvent.DependencyRemoved).ToList();
        Assert.Equal([EfHatchIssueEvent.DependencyAdded, EfHatchIssueEvent.DependencyRemoved], events.Select(e => e.Kind));
        Assert.All(events, e => Assert.Equal("Mary", e.Actor));

        using var added = JsonDocument.Parse(events[0].Payload!);
        Assert.Equal(JsonValueKind.Null, added.RootElement.GetProperty("from").ValueKind);
        Assert.Equal("AER-1", added.RootElement.GetProperty("to").GetString());
        using var removed = JsonDocument.Parse(events[1].Payload!);
        Assert.Equal("AER-1", removed.RootElement.GetProperty("from").GetString());
        Assert.Equal(JsonValueKind.Null, removed.RootElement.GetProperty("to").ValueKind);

        Assert.Equal(TodoTestClock.Now, (await w.RowAsync("TODO-1")).UpdatedAt);
        Assert.Equal(ticketEvents, (await w.EventsAsync("AER-1")).Count);
        Assert.Equal(ticketTouched, (await w.RowAsync("AER-1")).UpdatedAt);
    }

    [Fact]
    public async Task AskingForAWaitThatIsThere_OrStoppingOneThatIsNot_WritesNothing()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        await w.AddBoardIssuesAsync((2, 2000));

        Ok(await mary.Waits.DeleteWait("TODO-1", "AER-1", default));
        Assert.Empty(await WaitEventsAsync(w, "TODO-1"));

        Ok(await mary.Waits.PutWait("TODO-1", "AER-1", default));
        var touched = (await w.RowAsync("TODO-1")).UpdatedAt;
        mary.Time.Advance(TimeSpan.FromHours(1));
        Ok(await mary.Waits.PutWait("TODO-1", "AER-1", default));

        Assert.Single(await EdgesAsync(w));
        Assert.Single(await WaitEventsAsync(w, "TODO-1"));
        Assert.Equal(touched, (await w.RowAsync("TODO-1")).UpdatedAt);

        // A ticket it never waited on, and a key that names nothing at all.
        Ok(await mary.Waits.DeleteWait("TODO-1", "AER-2", default));
        Ok(await mary.Waits.DeleteWait("TODO-1", "not a key", default));
        Ok(await mary.Waits.DeleteWait("TODO-1", "ZZZ-9", default));
        Assert.Single(await EdgesAsync(w));
        Assert.Single(await WaitEventsAsync(w, "TODO-1"));
    }

    [Fact]
    public async Task ATodoMayWaitOnMoreThanOneTicket()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        await w.AddBoardIssuesAsync((2, 2000));

        await mary.Waits.PutWait("TODO-1", "AER-1", default);
        var both = Ok(await mary.Waits.PutWait("TODO-1", "aer-2", default));

        Assert.Equal(["AER-1", "AER-2"], both.DependsOnKeys);

        var one = Ok(await mary.Waits.DeleteWait("TODO-1", "AER-1", default));
        Assert.Equal(["AER-2"], one.DependsOnKeys);
    }

    [Fact]
    public async Task OnlyAMemberOfTheList_MayCall_AndToEveryoneElseTheTodoIsOneNothingHas()
    {
        var w = await TodoWorld.NewAsync();
        await WithATodoAsync(w);

        foreach (var stranger in new[] { w.Open(w.Mary), await w.OpenAsync(w.Joe), w.Open(w.Admin), await w.OpenAsync(w.Admin), await w.OpenKeyAsync() })
        {
            Assert.IsType<NotFoundResult>((await stranger.Waits.PutWait("TODO-1", "AER-1", default)).Result);
            Assert.IsType<NotFoundResult>((await stranger.Waits.DeleteWait("TODO-1", "AER-1", default)).Result);
        }

        // A board ticket is no todo: its key is nothing here either.
        var mary = await w.OpenAsync(w.Mary);
        Assert.IsType<NotFoundResult>((await mary.Waits.PutWait("AER-1", "AER-1", default)).Result);
        Assert.IsType<NotFoundResult>((await mary.Waits.PutWait("nonsense", "AER-1", default)).Result);

        Assert.Empty(await EdgesAsync(w));
        Assert.Empty(await WaitEventsAsync(w, "TODO-1"));
    }

    [Fact]
    public async Task AWaitIsRefusedInASentence_AndNothingIsWritten()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        await w.AddListAsync("TWO", w.Mary);
        await (await w.OpenAsync(w.Mary)).Lists.AddTodo("TWO", new TodoCreateRequest("elsewhere", null, null, null), default);
        await w.AddBoardIssuesAsync((2, 2000), (3, 3000));
        await w.EditRowAsync("AER-2", i => i.StatusId = w.Done.Id);
        await w.EditRowAsync("AER-3", i => i.StatusId = w.Parked.Id);
        mary = await w.OpenAsync(w.Mary);

        // A key that names no board issue: nothing there, not a key, a todo of this list, a todo of another.
        Assert.Equal("there is no AER-99", Said(await mary.Waits.PutWait("TODO-1", "AER-99", default), 400));
        Assert.Equal("there is no nonsense", Said(await mary.Waits.PutWait("TODO-1", "nonsense", default), 400));
        Assert.Equal("there is no TODO-1", Said(await mary.Waits.PutWait("TODO-1", "TODO-1", default), 400));
        Assert.Equal("there is no TWO-1", Said(await mary.Waits.PutWait("TODO-1", "TWO-1", default), 400));

        // A ticket that has landed, in a terminal column or a deferred one.
        Assert.Contains("already landed", Said(await mary.Waits.PutWait("TODO-1", "AER-2", default), 409));
        Assert.Contains("already landed", Said(await mary.Waits.PutWait("TODO-1", "AER-3", default), 409));

        // A todo that is done or dropped.
        foreach (var state in new[] { TodoStates.Done, TodoStates.Dropped })
        {
            Ok(await mary.Todos.PutTodoState("TODO-1", new TodoStateRequest(state, null, null), default));
            Assert.Contains("closed", Said(await mary.Waits.PutWait("TODO-1", "AER-1", default), 409));
            Assert.Contains("closed", Said(await mary.Waits.DeleteWait("TODO-1", "AER-1", default), 409));
            Ok(await mary.Todos.PutTodoState("TODO-1", new TodoStateRequest(TodoStates.Open, null, null), default));
        }

        Assert.Empty(await EdgesAsync(w));
        Assert.Empty(await WaitEventsAsync(w, "TODO-1"));
    }

    [Fact]
    public async Task ATicketThatHasLanded_CanStillBeWaitedOnNoMore_ButTheWaitCanBeStopped()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        await mary.Waits.PutWait("TODO-1", "AER-1", default);

        await w.EditRowAsync("AER-1", i => i.StatusId = w.Done.Id);

        var stopped = Ok(await mary.Waits.DeleteWait("TODO-1", "AER-1", default));
        Assert.Empty(stopped.DependsOnKeys);
    }

    [Fact]
    public async Task ATicketTheReaderCannotSee_ReadsAsNoIssue()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);

        mary.Scope.Current = VisibleProjects.Nothing;

        Assert.Equal("there is no AER-1", Said(await mary.Waits.PutWait("TODO-1", "AER-1", default), 400));
        Assert.Empty(await EdgesAsync(w));
    }

    // ---- The board never waits on a todo ----

    [Fact]
    public async Task ABoardIssue_NeverWaitsOnATodo_WhoeverAsks_AndAMembersRoutesNeverNameOne()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        await w.AddBoardIssuesAsync((2, 2000));

        // A board route takes no lists, so a member asks it as anybody does; the todo is a key nothing has.
        foreach (var asker in new[] { w.Open(w.Mary), w.Open(w.Admin), await w.OpenKeyAsync() })
        {
            var refused = await asker.Dependencies.AddDependency("AER-1", new IssueDependencyRequest("TODO-1"), default);
            Assert.Equal("there is no TODO-1", Assert.IsType<BadRequestObjectResult>(refused.Result).Value);
        }

        // And already, a todo's own key is not an issue it can be the waiting end of.
        Assert.IsType<NotFoundResult>((await w.Open(w.Mary).Dependencies.AddDependency("TODO-1", new IssueDependencyRequest("AER-1"), default)).Result);
        Assert.Empty(await EdgesAsync(w));

        // A ticket a todo waits on does not name it as a dependent, to the member who reads both, or to anyone.
        await mary.Waits.PutWait("TODO-1", "AER-1", default);
        Assert.Empty(Ok(await mary.Issues.GetIssue("AER-1", default)).DependentKeys);
        Assert.Empty(Ok(await w.Open(w.Mary).Issues.GetIssue("AER-1", default)).DependentKeys);
        Assert.Empty(Ok(await w.Open(w.Admin).Issues.GetIssue("AER-1", default)).DependentKeys);
        Assert.Empty(Ok(await mary.Issues.GetIssue("AER-1", default)).DependsOnKeys);
    }

    [Fact]
    public async Task AWait_LeavesTheBoardsDependenciesAlone_AndShelvingTheTicketLeavesTheTodoNoNote()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        await w.AddBoardIssuesAsync((2, 2000));
        await mary.Waits.PutWait("TODO-1", "AER-1", default);

        // A board story that waits on the same ticket is noted when it is shelved; the todo that waits on it is not.
        Ok(await w.Open(w.Mary).Dependencies.AddDependency("AER-2", new IssueDependencyRequest("AER-1"), default));
        var shelved = await w.RowAsync("AER-1");
        await using (var db = new HatchContext(w.Options))
        {
            await Deferrals.NoteAsync(db, [shelved.Id], w.Parked, "Mary", TodoTestClock.Now, default);
            await db.SaveChangesAsync();
        }

        Assert.Single(await w.CommentsAsync("AER-2"));
        Assert.Empty(await w.CommentsAsync("TODO-1"));
    }

    // ---- The queue ----

    [Fact]
    public async Task TheWaitAndUnwaitChanges_DoWhatTheRoutesDo_AndAnswerTheTodo()
    {
        var (a, b) = (await TodoWorld.NewAsync(), await TodoWorld.NewAsync());
        var (viaRoute, viaQueue) = (await WithATodoAsync(a), await WithATodoAsync(b));

        await viaRoute.Waits.PutWait("TODO-1", "AER-1", default);
        var waited = Assert.Single(await Send(viaQueue, Wait("wait", "TODO-1", "AER-1")));

        Assert.Equal("written", waited.Outcome);
        Assert.Equal("TODO-1", waited.Key);
        Assert.Equal(await WaitEventsAsync(a, "TODO-1"), await WaitEventsAsync(b, "TODO-1"));
        Assert.Single(await EdgesAsync(b));

        await viaRoute.Waits.DeleteWait("TODO-1", "AER-1", default);
        var stopped = Assert.Single(await Send(viaQueue, Wait("unwait", "todo-1", "aer-1")));

        Assert.Equal("written", stopped.Outcome);
        Assert.Equal("TODO-1", stopped.Key);
        Assert.Equal(await WaitEventsAsync(a, "TODO-1"), await WaitEventsAsync(b, "TODO-1"));
        Assert.Empty(await EdgesAsync(b));
    }

    [Fact]
    public async Task AChange_MayNameTheTodoByTheIdOfTheChangeThatMadeIt_AndNeverClashes()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var made = Guid.NewGuid();

        var results = await Send(
            mary,
            new { id = made, kind = "make", list = "TODO", fields = new { title = "Sweep" } },
            Wait("wait", made.ToString(), "AER-1"),
            Wait("wait", made.ToString(), "AER-1"));

        Assert.Equal(["written", "written", "written"], results.Select(r => r.Outcome));
        Assert.Single(await EdgesAsync(w));
        Assert.Single(await WaitEventsAsync(w, "TODO-1"));
    }

    [Fact]
    public async Task TheSameChangeSentTwice_IsWrittenOnce()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        var change = Wait("wait", "TODO-1", "AER-1");

        var first = Assert.Single(await Send(mary, change));
        var again = Assert.Single(await Send(await w.OpenAsync(w.Mary), change));

        Assert.Equal(("written", "already_written"), (first.Outcome, again.Outcome));
        Assert.Single(await WaitEventsAsync(w, "TODO-1"));
    }

    [Fact]
    public async Task EachRefusalOfARoute_IsTheChangesRefusal_InTheRoutesWords()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        await w.AddBoardIssuesAsync((2, 2000));
        await w.EditRowAsync("AER-2", i => i.StatusId = w.Done.Id);
        mary = await w.OpenAsync(w.Mary);

        async Task<string?> Refused(object change)
        {
            var result = Assert.Single(await Send(mary, change));
            Assert.Equal("refused", result.Outcome);
            return result.Reason;
        }

        Assert.Equal("there is no AER-99", await Refused(Wait("wait", "TODO-1", "AER-99")));
        Assert.Contains("already landed", await Refused(Wait("wait", "TODO-1", "AER-2")));
        Assert.Equal(ActionOutcome.NoSuchTodo, await Refused(Wait("wait", "TODO-9", "AER-1")));
        Assert.Equal(ActionOutcome.NoSuchTodo, await Refused(Wait("unwait", "TODO-9", "AER-1")));
        Assert.Contains("ticket", await Refused(Wait("wait", "TODO-1", null)));
        Assert.Contains("ticket", await Refused(Wait("unwait", "TODO-1", "")));
        Assert.Contains("ticket is text", await Refused(Wait("wait", "TODO-1", 5)));

        Ok(await mary.Todos.PutTodoState("TODO-1", new TodoStateRequest(TodoStates.Done, null, null), default));
        Assert.Contains("closed", await Refused(Wait("wait", "TODO-1", "AER-1")));

        Assert.Empty(await EdgesAsync(w));
        Assert.Empty(await WaitEventsAsync(w, "TODO-1"));
    }

    [Fact]
    public async Task ATimedWait_StampsItsEventWithTheTimeItHappened_AndATimedOneOnABoardIssueIsRefused()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        mary.Time.Advance(TimeSpan.FromHours(2));
        var happened = TodoTestClock.Now.AddMinutes(30);

        var results = await Send(
            mary,
            new Dictionary<string, object?> { ["id"] = Guid.NewGuid(), ["kind"] = "wait", ["todo"] = "TODO-1", ["ticket"] = "AER-1", ["happenedAt"] = happened.ToString("O") },
            new Dictionary<string, object?> { ["id"] = Guid.NewGuid(), ["kind"] = "unwait", ["todo"] = "AER-1", ["ticket"] = "AER-1", ["happenedAt"] = happened.ToString("O") });

        Assert.Equal(["written", "refused"], results.Select(r => r.Outcome));
        Assert.Equal(ActionOutcome.NoSuchTodo, results[1].Reason);
        Assert.Equal(happened, (await w.EventsAsync("TODO-1")).Single(e => e.Kind == EfHatchIssueEvent.DependencyAdded).At);
    }

    [Fact]
    public async Task AMakeThatIsNotAMember_IsRefusedTheChangesAsTheRouteRefusesThem()
    {
        var w = await TodoWorld.NewAsync();
        await WithATodoAsync(w);

        var joe = await w.OpenAsync(w.Joe);
        var result = Assert.Single(await Send(joe, Wait("wait", "TODO-1", "AER-1")));

        Assert.Equal(("refused", ActionOutcome.NoSuchTodo), (result.Outcome, result.Reason));
        Assert.Empty(await EdgesAsync(w));
    }

    // ---- What a todo reads ----

    [Fact]
    public async Task ATodosListRead_NamesTheTicketItWaitsOn_BlankToAReaderWhoCannotSeeIt()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        await mary.Waits.PutWait("TODO-1", "AER-1", default);

        static TodoTicketDto Ticket(IActionResult result)
        {
            var full = Assert.IsType<ListFullDto>(Assert.IsType<OkObjectResult>(result).Value);
            return Assert.Single(Assert.Single(full.Open).Tickets);
        }

        var seen = Ticket(await mary.Lists.GetListFull("TODO", default));
        Assert.Equal(("AER-1", "a board story", "Inbox", false, true), (seen.Key, seen.Title, seen.Column, seen.Landed, seen.Waits));

        mary.Scope.Current = VisibleProjects.Nothing;
        var blind = Ticket(await mary.Lists.GetListFull("TODO", default));
        Assert.Equal(("", "", "", false, true), (blind.Key, blind.Title, blind.Column, blind.Landed, blind.Waits));

        await w.EditRowAsync("AER-1", i => i.StatusId = w.Done.Id);
        Assert.True(Ticket(await mary.Lists.GetListFull("TODO", default)).Landed);
    }
}
