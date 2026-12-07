using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A ticket that lands sends back the todos that wait on it (HA-3064), through the board's own move and edit routes, with the
/// people and the list the todo tests already stand on. The other paths that land a ticket are tested beside their own
/// controllers, with the same <see cref="TodoReturnsFixture"/>.
/// </summary>
public class TodoReturnsTests
{
    /// <summary>A todo made by Mary, waiting on the tickets named, and out of the inbox so a return is told from a todo that never left.</summary>
    private static async Task<string> PlacedTodoAsync(TodoWorld w, TodoSession mary, params string[] tickets)
    {
        var made = Assert.IsType<CreatedResult>((await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mend the gate", null, null, null), default)).Result);
        var key = ((IssueDto)made.Value!).Key;
        foreach (var ticket in tickets)
            Assert.NotNull((await mary.Waits.PutWait(key, ticket, default)).Value);
        await w.EditRowAsync(key, i => { i.InboxAt = null; i.UpdatedAt = TodoReturnsFixture.Earlier; });

        // A request is a fresh context: Mary's, which made the todo, would still hold it as it was when it was made.
        mary.Db.ChangeTracker.Clear();
        return key;
    }

    private static async Task<long> IdAsync(TodoWorld w, string key) => (await w.RowAsync(key)).Id;

    private static async Task MoveAsync(TodoSession s, string key, EfHatchStatus to) =>
        Assert.NotNull((await s.Issues.MoveIssue(key, new IssueMoveRequest(to.Id, null, null), default)).Value);

    private static async Task EditAsync(TodoSession s, string key, EfHatchStatus to) =>
        Assert.NotNull((await s.Issues.PatchIssue(key, new IssuePatchRequest(null, null, null, to.Id, null, null, null, null, null, null), default)).Value);

    private static async Task AssertReturnedAsync(TodoWorld w, string todo, DateTimeOffset at, string reason, string actor)
    {
        await using var db = new HatchContext(w.Options);
        await TodoReturnsFixture.AssertReturnedAsync(db, await IdAsync(w, todo), at, reason, actor);
    }

    private static async Task AssertStayedAsync(TodoWorld w, string todo)
    {
        await using var db = new HatchContext(w.Options);
        await TodoReturnsFixture.AssertStayedAsync(db, await IdAsync(w, todo));
    }

    // ---- The two routes that move one issue ----

    [Fact]
    public async Task MovingTheTicketToDone_SendsTheTodoBackToTheInbox_AndTheAnswerSaysNothingOfIt()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PlacedTodoAsync(w, mary, "AER-1");

        var answer = await mary.Issues.MoveIssue("AER-1", new IssueMoveRequest(w.Done.Id, null, null), default);

        await AssertReturnedAsync(w, todo, TodoTestClock.Now, "landed", "Mary");
        // The wait is kept: the todo still names the ticket.
        await using (var db = new HatchContext(w.Options))
            Assert.Equal(1, (await TodoReturnsFixture.ReadAsync(db, await IdAsync(w, todo))).Waits);
        // The answer says nothing of the return. The single-issue read lists the todos tied to a ticket to a member of
        // the list, whatever moves it; that list is the same before and after, and holds no inbox time or reason.
        var linked = Assert.Single(answer.Value!.Todos);
        Assert.Equal(todo, linked.Key);
        Assert.Equal(TodoStates.Open, linked.State);
        Assert.Equal([TodoLinkNames.Waits], linked.Links);
        var json = JsonSerializer.Serialize(linked);
        Assert.DoesNotContain("shelved", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EditingTheTicketIntoDone_SendsTheTodoBack()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PlacedTodoAsync(w, mary, "AER-1");

        await EditAsync(mary, "AER-1", w.Done);

        await AssertReturnedAsync(w, todo, TodoTestClock.Now, "landed", "Mary");
    }

    [Fact]
    public async Task ShelvingTheTicket_SendsTheTodoBackAsShelved()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PlacedTodoAsync(w, mary, "AER-1");

        await MoveAsync(mary, "AER-1", w.Parked);

        await AssertReturnedAsync(w, todo, TodoTestClock.Now, "shelved", "Mary");
    }

    [Fact]
    public async Task AMoveThatDoesNotLand_SendsNothingBack()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PlacedTodoAsync(w, mary, "AER-1");

        await MoveAsync(mary, "AER-1", w.Doing);

        await AssertStayedAsync(w, todo);
    }

    [Fact]
    public async Task ATicketMovingFromDoneToShelved_HasNotNewlyLanded_SoNothingIsWrittenTwice()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PlacedTodoAsync(w, mary, "AER-1");
        await MoveAsync(mary, "AER-1", w.Done);
        await w.EditRowAsync(todo, i => { i.InboxAt = null; i.UpdatedAt = TodoReturnsFixture.Earlier; });
        mary.Db.ChangeTracker.Clear();

        mary.Time.Advance(TimeSpan.FromHours(1));
        await MoveAsync(mary, "AER-1", w.Parked);

        // Still one event, from the first landing; the second move wrote none and did not take the todo off the shelf of the list.
        await using var db = new HatchContext(w.Options);
        var read = await TodoReturnsFixture.ReadAsync(db, await IdAsync(w, todo));
        Assert.Null(read.Row.InboxAt);
        Assert.Single(read.Events);
    }

    // ---- Which todos, and when ----

    [Fact]
    public async Task ATodoThatWaitsOnTwoTickets_ComesBackWhenTheLastLands_NotBefore()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddBoardIssuesAsync((2, 2000));
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PlacedTodoAsync(w, mary, "AER-1", "AER-2");

        await MoveAsync(mary, "AER-1", w.Done);
        await AssertStayedAsync(w, todo);

        mary.Time.Advance(TimeSpan.FromHours(2));
        await MoveAsync(mary, "AER-2", w.Parked);

        // The last one to land is a shelved ticket, and that is the reason it is told.
        await AssertReturnedAsync(w, todo, TodoTestClock.Now.AddHours(2), "shelved", "Mary");
    }

    [Fact]
    public async Task ATodoWaitingOnTwoTickets_LandedByOneBulkEdit_ComesBackOnce()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddBoardIssuesAsync((2, 2000));
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PlacedTodoAsync(w, mary, "AER-1", "AER-2");

        var result = await mary.Issues.BulkEdit(
            new IssueBulkEditRequest(["AER-1", "AER-2"], StatusId: w.Done.Id), default);

        Assert.Empty(result.Value!.Failures);
        await AssertReturnedAsync(w, todo, TodoTestClock.Now, "landed", "Mary");
    }

    [Fact]
    public async Task ATodoAlreadyInTheInbox_IsLeftAsItIs_NoEventAndTheSameTime()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PlacedTodoAsync(w, mary, "AER-1");
        await w.EditRowAsync(todo, i => i.InboxAt = TodoReturnsFixture.Earlier);

        await MoveAsync(mary, "AER-1", w.Done);

        await using var db = new HatchContext(w.Options);
        var read = await TodoReturnsFixture.ReadAsync(db, await IdAsync(w, todo));
        Assert.Equal(TodoReturnsFixture.Earlier, read.Row.InboxAt);
        Assert.Equal(TodoReturnsFixture.Earlier, read.Row.UpdatedAt);
        Assert.Empty(read.Events);
    }

    [Theory]
    [InlineData("done")]
    [InlineData("dropped")]
    public async Task AClosedTodo_IsLeftAlone(string state)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PlacedTodoAsync(w, mary, "AER-1");
        Assert.NotNull((await mary.Todos.PutTodoState(todo, new TodoStateRequest(state), default)).Value);
        var before = await w.RowAsync(todo);
        var events = (await w.EventsAsync(todo)).Count;

        mary.Time.Advance(TimeSpan.FromHours(1));
        await MoveAsync(mary, "AER-1", w.Done);

        var after = await w.RowAsync(todo);
        Assert.Equal(before.InboxAt, after.InboxAt);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Equal(events, (await w.EventsAsync(todo)).Count);
    }

    [Fact]
    public async Task ATodoThatWaitsOnAnotherTicket_IsLeftAlone_HoweverElseItIsLinked()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddBoardIssuesAsync((2, 2000));
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PlacedTodoAsync(w, mary, "AER-2");
        var ticket = await IdAsync(w, "AER-1");
        // Filed from the ticket that lands: a link, and no wait.
        await w.EditRowAsync(todo, i => i.FiledFromId = ticket);

        await MoveAsync(mary, "AER-1", w.Done);

        await AssertStayedAsync(w, todo);
    }

    [Fact]
    public async Task ATicketThatLeavesDone_WritesNothingOnTheTodo_AndComesBackAgainWhenItLandsAgain()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PlacedTodoAsync(w, mary, "AER-1");
        await MoveAsync(mary, "AER-1", w.Done);
        var first = await w.RowAsync(todo);

        // The ticket is reopened: the todo is untouched, and reads as waiting again (ListFullRead works that out from the column).
        mary.Time.Advance(TimeSpan.FromHours(1));
        await MoveAsync(mary, "AER-1", w.Doing);
        var reopened = await w.RowAsync(todo);
        Assert.Equal(first.InboxAt, reopened.InboxAt);
        Assert.Equal(first.UpdatedAt, reopened.UpdatedAt);
        Assert.Single((await w.EventsAsync(todo)).Where(e => e.Kind == EfHatchIssueEvent.InboxChanged));

        // The person places it again, and the ticket lands again.
        await w.EditRowAsync(todo, i => i.InboxAt = null);
        mary.Db.ChangeTracker.Clear();
        mary.Time.Advance(TimeSpan.FromHours(1));
        await MoveAsync(mary, "AER-1", w.Done);

        var again = await w.RowAsync(todo);
        Assert.Equal(TodoTestClock.Now.AddHours(2), again.InboxAt);
        Assert.Equal(2, (await w.EventsAsync(todo)).Count(e => e.Kind == EfHatchIssueEvent.InboxChanged));
    }

    [Fact]
    public async Task ATodoSentBack_TakesItsTodayLineUpToTheTodoAbove()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var above = await PlacedTodoAsync(w, mary);
        var waiting = await PlacedTodoAsync(w, mary, "AER-1");
        await using (var db = new HatchContext(w.Options))
        {
            db.ListTodayLines.Add(new EfHatchListTodayLine { ProjectId = (await w.ProjectAsync("TODO")).Id, PersonId = w.Mary.Id, AfterTodoId = await IdAsync(w, waiting) });
            await db.SaveChangesAsync();
        }

        await MoveAsync(mary, "AER-1", w.Done);

        Assert.Equal([(w.Mary.Id, await IdAsync(w, above))], await w.TodayLinesAsync());
    }

    // ---- Who moves it, and what else it does ----

    [Fact]
    public async Task ACallerWhoCannotSeeTheList_MovesTheTicket_AndAMemberThenReadsTheTodoInTheInbox()
    {
        foreach (var blind in new[] { false, true })
        {
            var w = await TodoWorld.NewAsync();
            var mary = await w.OpenAsync(w.Mary);
            var todo = await PlacedTodoAsync(w, mary, "AER-1");

            var mover = blind ? w.OpenKeyBlind() : w.Open(w.Joe);
            Assert.Empty(await mover.Db.Issues.Where(i => i.Type == EfHatchIssue.Todo).ToListAsync());

            await MoveAsync(mover, "AER-1", w.Done);

            // What a member of the list reads: through the filters, from Mary's own request.
            var read = await mary.Db.Issues.AsNoTracking().SingleAsync(i => i.Type == EfHatchIssue.Todo);
            Assert.Equal(TodoTestClock.Now, read.InboxAt);
            await AssertReturnedAsync(w, todo, TodoTestClock.Now, "landed", blind ? "a-key" : "Joe");
        }
    }

    [Fact]
    public async Task ASendBack_SaysNothingToARoom_FilesNoTask_AndMovesNoOtherTodo()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddRoomAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PlacedTodoAsync(w, mary, "AER-1");
        var messages = await w.ChatMessagesAsync();
        var board = await w.CountIssuesAsync("AER");
        var list = await w.CountIssuesAsync("TODO");

        await MoveAsync(mary, "AER-1", w.Done);

        await AssertReturnedAsync(w, todo, TodoTestClock.Now, "landed", "Mary");
        Assert.Equal(messages, await w.ChatMessagesAsync());
        Assert.Equal(board, await w.CountIssuesAsync("AER"));
        Assert.Equal(list, await w.CountIssuesAsync("TODO"));
    }
}
