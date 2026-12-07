using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// HA-3088: the tickets in <c>GET /lists/{key}/report</c>. The world starts on 5 December and a test moves the
/// session's clock a day at a time, so each wait, filing and move is on a day of its own and every period here
/// is whole days of December.
/// </summary>
public class ListReportTicketsTests
{
    [Fact]
    public async Task ATicketFiledByTheQueue_IsFiledAndWaitedOn_AndSentOnce()
    {
        var w = await TodoWorld.NewAsync();
        // A new ticket is born in the first column, which this world defers: put that one after the others.
        await w.EditStatusAsync(w.Parked.Id, status => status.SortOrder = 40);
        var mary = await w.OpenAsync(w.Mary);
        var todo = await AddAsync(mary, "The latch sticks");

        var filed = Assert.Single(await Send(mary, Change("file", todo, ("project", "AER"), ("type", "task"))));
        Assert.Equal("written", filed.Outcome);

        var report = await ReadAsync(mary, 5, 6);

        var sent = Assert.Single(report.Sent);
        Assert.Equal((filed.Key, "The latch sticks", "task", false), (sent.Key, sent.Title, sent.Type, sent.Landed));
        Assert.Equal([todo], sent.TodoKeys);
        Assert.Empty(report.Shipped);
        Assert.Equal((0, 0), (report.Shelved, report.CameBack));
    }

    [Fact]
    public async Task AWaitQueuedWithATimeTwoDaysBack_IsSentOnThatDay()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await AddAsync(mary, "Waiting");
        mary.Time.Advance(TimeSpan.FromDays(3));

        var happened = TodoTestClock.Now.AddDays(1).ToString("O");
        var waited = Assert.Single(await Send(mary, Change("wait", todo, ("ticket", "AER-1"), ("happenedAt", happened))));
        Assert.Equal("written", waited.Outcome);

        Assert.Equal("AER-1", Assert.Single((await ReadAsync(mary, 6, 7)).Sent).Key);
        Assert.Empty((await ReadAsync(mary, 8, 9)).Sent);
    }

    [Fact]
    public async Task ALaterWait_DoesNotSendATicketASecondTime()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var first = await AddAsync(mary, "First");
        var second = await AddAsync(mary, "Second");
        await WaitAsync(mary, first, "AER-1");
        NextDay(mary);
        await WaitAsync(mary, second, "AER-1");

        Assert.Equal([first, second], Assert.Single((await ReadAsync(mary, 5, 6)).Sent).TodoKeys);
        Assert.Empty((await ReadAsync(mary, 6, 7)).Sent);
    }

    [Fact]
    public async Task APulledInTicket_IsNeverSent_AndShipsWhenItLands()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PullInAsync(mary, "Tell Sam", "AER-1");

        var before = await ReadAsync(mary, 5, 20);
        Assert.Empty(before.Sent);
        Assert.Empty(before.Shipped);

        NextDay(mary);
        await MoveAsync(mary, "AER-1", w.Done);

        var after = await ReadAsync(mary, 5, 20);
        Assert.Empty(after.Sent);
        var shipped = Assert.Single(after.Shipped);
        Assert.Equal(("AER-1", "a board story", "story"), (shipped.Key, shipped.Title, shipped.Type));
        Assert.Equal([todo], shipped.TodoKeys);
        // It never waited on the ticket, so nothing came back.
        Assert.Equal(0, after.CameBack);
        Assert.Empty((await ReadAsync(mary, 5, 6)).Shipped);
    }

    [Fact]
    public async Task APulledInTicket_ThatATodoThenWaitsOn_IsSentByTheWait()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var pulled = await PullInAsync(mary, "Tell Sam", "AER-1");
        var waiting = await AddAsync(mary, "Blocked");
        NextDay(mary);
        await WaitAsync(mary, waiting, "AER-1");

        var sent = Assert.Single((await ReadAsync(mary, 6, 7)).Sent);

        Assert.Equal([pulled, waiting], sent.TodoKeys);
        Assert.Empty((await ReadAsync(mary, 5, 6)).Sent);
    }

    [Fact]
    public async Task ATicketThatLandedAndWasReopened_IsNotShipped()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await AddAsync(mary, "Waiting");
        await WaitAsync(mary, todo, "AER-1");
        NextDay(mary);
        await MoveAsync(mary, "AER-1", w.Done);

        var landed = await ReadAsync(mary, 5, 20);
        Assert.True(Assert.Single(landed.Sent).Landed);
        Assert.Equal("AER-1", Assert.Single(landed.Shipped).Key);
        // It had not shipped by the end of the day it was sent.
        Assert.False(Assert.Single((await ReadAsync(mary, 5, 6)).Sent).Landed);

        NextDay(mary);
        await MoveAsync(mary, "AER-1", w.Doing);

        var reopened = await ReadAsync(mary, 5, 20);
        Assert.False(Assert.Single(reopened.Sent).Landed);
        Assert.Empty(reopened.Shipped);
    }

    [Fact]
    public async Task ADeferredTicket_IsShelved_OnTheDayItMoved_AndNeitherShippedNorLanded()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PlacedAsync(mary, "Waiting");
        await WaitAsync(mary, todo, "AER-1");
        NextDay(mary);
        await MoveAsync(mary, "AER-1", w.Parked);

        var report = await ReadAsync(mary, 5, 20);

        Assert.Equal((1, 1), (report.Shelved, report.CameBack));
        Assert.False(Assert.Single(report.Sent).Landed);
        Assert.Empty(report.Shipped);
        Assert.Equal(1, (await ReadAsync(mary, 6, 7)).Shelved);
        Assert.Equal(0, (await ReadAsync(mary, 5, 6)).Shelved);
    }

    [Fact]
    public async Task AStoppedWait_NoLongerCounts()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await AddAsync(mary, "Waiting");
        await WaitAsync(mary, todo, "AER-1");
        Assert.NotNull((await mary.Waits.DeleteWait(todo, "AER-1", default)).Value);
        await MoveAsync(mary, "AER-1", w.Done);

        var report = await ReadAsync(mary, 5, 20);

        Assert.Empty(report.Sent);
        Assert.Empty(report.Shipped);
    }

    [Fact]
    public async Task AStoppedWait_OnATicketFiledFromTheTodo_LeavesItSent()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await AddAsync(mary, "Filed");
        var ticket = Assert.Single(await Send(mary, Change("file", todo, ("project", "AER"), ("type", "task")))).Key!;
        NextDay(mary);
        Assert.NotNull((await mary.Waits.DeleteWait(todo, ticket, default)).Value);

        var sent = Assert.Single((await ReadAsync(mary, 5, 6)).Sent);

        Assert.Equal(ticket, sent.Key);
        Assert.Equal([todo], sent.TodoKeys);
    }

    [Fact]
    public async Task ATodoSentBackTwice_CameBackOnce_AndOnlyInThePeriodItDid()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await PlacedAsync(mary, "Waiting");
        await WaitAsync(mary, todo, "AER-1");

        // A person's own move to the inbox says no reason, so it is not a todo that came back.
        var other = await PlacedAsync(mary, "Put back by hand");
        Assert.NotNull((await mary.Todos.PutTodoInbox(other, default)).Value);

        NextDay(mary);
        await MoveAsync(mary, "AER-1", w.Done);
        await MoveAsync(mary, "AER-1", w.Doing);
        Assert.NotNull((await mary.Todos.PutTodoPlace(todo, new TodoPlaceRequest(), default)).Value);
        await MoveAsync(mary, "AER-1", w.Done);

        Assert.Equal(2, (await w.EventsAsync(todo)).Count(e => e.Payload?.Contains("\"reason\"") == true));
        Assert.Equal(1, (await ReadAsync(mary, 6, 7)).CameBack);
        Assert.Equal(0, (await ReadAsync(mary, 5, 6)).CameBack);
    }

    [Fact]
    public async Task ATicketTheReaderMayNotSee_IsCounted_Blank_AndLast()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var filedOnly = await AddAsync(mary, "Filed from");
        var waiting = await PlacedAsync(mary, "Waiting");
        var shelving = await AddAsync(mary, "Shelving");

        // The waited-on one is sent first and the filed-only one later: the blanks go by todo, not by day.
        var waited = await AddHiddenAsync(w, 1, w.Inbox);
        await WaitAsync(mary, waiting, waited);
        NextDay(mary);
        var filed = await AddHiddenAsync(w, 2, w.Inbox, filedFromKey: filedOnly);
        await WaitAsync(mary, waiting, "AER-1");
        var shelved = await AddHiddenAsync(w, 3, w.Inbox);
        await WaitAsync(mary, shelving, shelved);
        NextDay(mary);
        await MoveAsync(mary, waited, w.Done);
        await MoveAsync(mary, filed, w.Done);
        await MoveAsync(mary, shelved, w.Parked);
        mary.Scope.Current = new VisibleProjects(false, new HashSet<int> { w.Board.Id });

        var report = await ReadAsync(mary, 5, 20);

        Assert.Equal(["", "", ""], report.Sent.Select(s => s.Key).Skip(1));
        Assert.Equal("AER-1", report.Sent[0].Key);
        Assert.Equal([filedOnly, waiting, shelving], report.Sent.Skip(1).Select(s => Assert.Single(s.TodoKeys)));
        Assert.Equal([true, true, false], report.Sent.Skip(1).Select(s => s.Landed));
        Assert.All(report.Sent.Skip(1), s => Assert.Equal(("", ""), (s.Title, s.Type)));

        Assert.Equal([filedOnly, waiting], report.Shipped.Select(s => Assert.Single(s.TodoKeys)));
        Assert.All(report.Shipped, s => Assert.Equal(("", "", ""), (s.Key, s.Title, s.Type)));
        Assert.Equal(1, report.Shelved);
    }

    [Fact]
    public async Task ATicketMovedToAnotherProject_KeepsTheDayItWasSent()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await AddAsync(mary, "Waiting");
        mary.Time.Advance(TimeSpan.FromDays(3));

        // Queued with an earlier time, so only the event, never the wait's own row, says the 6th.
        var happened = TodoTestClock.Now.AddDays(1).ToString("O");
        await Send(mary, Change("wait", todo, ("ticket", "AER-1"), ("happenedAt", happened)));

        var other = await AddHiddenAsync(w, 5, w.Inbox);
        IssueKey.TryParse(other, out var otherKey, out _);
        var otherId = (await w.ProjectAsync(otherKey)).Id;
        await w.EditRowAsync("AER-1", row => { row.ProjectId = otherId; row.Number = 77; });

        Assert.Equal("SEC-77", Assert.Single((await ReadAsync(mary, 6, 7)).Sent).Key);
        Assert.Empty((await ReadAsync(mary, 8, 9)).Sent);
    }

    // ---- Written for the client ----

    [Fact]
    public async Task ATicketLinkedOnlyToALeftOutTodo_IsInNoListOfTheClientRead_ButIsInThePersons()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        // One ticket filed from the todo (born in a deferred column, so shelved), one it waits on that then ships.
        var todo = await AddAsync(mary, "Rehang the vestry door");
        var filed = Assert.Single(await Send(mary, Change("file", todo, ("project", "AER"), ("type", "task")))).Key!;
        await WaitAsync(mary, todo, "AER-1");
        NextDay(mary);
        await MoveAsync(mary, "AER-1", w.Done);
        await w.EditRowAsync(todo, row => row.LeftOutOfReport = true);

        var person = await ReadAsync(mary, 5, 20);
        Assert.Equal(new[] { filed, "AER-1" }.Order(), person.Sent.Select(s => s.Key).Order());
        Assert.Equal("AER-1", Assert.Single(person.Shipped).Key);
        Assert.Equal(1, person.Shelved);

        var client = await ReadAsync(mary, 5, 20, "client");
        Assert.Empty(client.Sent);
        Assert.Empty(client.Shipped);
        Assert.Equal(0, client.Shelved);
        // Either read says what was left out: here, the one todo that came in.
        Assert.Equal(person.LeftOut, client.LeftOut);
        Assert.Equal(1, client.LeftOut.Todos);
    }

    [Fact]
    public async Task ATicketLinkedToALeftOutAndAnIncludedTodo_IsInTheClientRead_NamingTheIncludedOneAlone()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var hidden = await PullInAsync(mary, "Tell Sam", "AER-1");
        var shown = await AddAsync(mary, "Blocked");
        NextDay(mary);
        await WaitAsync(mary, shown, "AER-1");
        NextDay(mary);
        await MoveAsync(mary, "AER-1", w.Done);
        await w.EditRowAsync(hidden, row => row.LeftOutOfReport = true);

        var person = await ReadAsync(mary, 5, 20);
        Assert.Equal([hidden, shown], Assert.Single(person.Sent).TodoKeys);
        Assert.Equal([hidden, shown], Assert.Single(person.Shipped).TodoKeys);

        var client = await ReadAsync(mary, 5, 20, "client");
        var sent = Assert.Single(client.Sent);
        Assert.Equal("AER-1", sent.Key);
        Assert.Equal([shown], sent.TodoKeys);
        Assert.Equal([shown], Assert.Single(client.Shipped).TodoKeys);
    }

    [Fact]
    public async Task AListWithNoLinkedTicket_AnswersZerosAndEmptyLists()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddAsync(mary, "On its own");

        var report = await ReadAsync(mary, 5, 20);

        Assert.Empty(report.Sent);
        Assert.Empty(report.Shipped);
        Assert.Equal((0, 0), (report.Shelved, report.CameBack));
    }

    // ---- Helpers ----

    private static void NextDay(TodoSession s) => s.Time.Advance(TimeSpan.FromDays(1));

    private static async Task<ListReportDto> ReadAsync(TodoSession s, int fromDay, int toDay, string? written = null)
    {
        // Nothing after the session's clock is counted, so a test reads once it has moved past what it asserts.
        var result = await s.Lists.GetReport("TODO", $"2026-12-{fromDay:00}", $"2026-12-{toDay:00}", 0, written);
        return Assert.IsType<ListReportDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
    }

    private static Task<IReadOnlyList<TodoChangeResult>> Send(TodoSession s, params object[] changes) =>
        TodoChangesControllerTests.Send(s.Changes, changes);

    private static Dictionary<string, object?> Change(string kind, string todo, params (string Field, object? Value)[] fields)
    {
        var change = new Dictionary<string, object?> { ["id"] = Guid.NewGuid(), ["kind"] = kind, ["todo"] = todo };
        foreach (var (field, value) in fields) change[field] = value;
        return change;
    }

    private static async Task<string> AddAsync(TodoSession s, string title, string? filedFromKey = null) =>
        Assert.IsType<IssueDto>(Assert.IsType<CreatedResult>((await s.Lists.AddTodo(
            "TODO", new TodoCreateRequest(title, null, null, null, FiledFromKey: filedFromKey), default)).Result).Value).Key;

    private static Task<string> PullInAsync(TodoSession s, string title, string ticketKey) => AddAsync(s, title, ticketKey);

    /// <summary>A todo out of the inbox, so that a ticket landing sends it back.</summary>
    private static async Task<string> PlacedAsync(TodoSession s, string title)
    {
        var key = await AddAsync(s, title);
        Assert.NotNull((await s.Todos.PutTodoPlace(key, new TodoPlaceRequest(), default)).Value);
        return key;
    }

    /// <summary>The route's own wait, a minute on from the last, since a wait is matched to its event by time.</summary>
    private static async Task WaitAsync(TodoSession s, string todoKey, string ticketKey)
    {
        s.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.NotNull((await s.Waits.PutWait(todoKey, ticketKey, default)).Value);
    }

    private static async Task MoveAsync(TodoSession s, string key, EfHatchStatus to) =>
        Assert.NotNull((await s.Issues.MoveIssue(key, new IssueMoveRequest(to.Id, null, null), default)).Value);

    /// <summary>A task on a second board, which a scope of the first board alone leaves out.</summary>
    private static async Task<string> AddHiddenAsync(TodoWorld w, int number, EfHatchStatus column, string? filedFromKey = null)
    {
        long? filedFrom = filedFromKey is null ? null : (await w.RowAsync(filedFromKey)).Id;
        await using var db = new HatchContext(w.Options);
        var board = await db.Projects.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Key == "SEC");
        if (board is null)
        {
            board = new EfHatchProject { Key = "SEC", Name = "Secret", CreatedAt = TodoTestClock.Now, NextIssueNumber = 100 };
            db.Projects.Add(board);
            await db.SaveChangesAsync();
        }

        var made = TodoTestClock.Now.AddDays(1);
        db.Issues.Add(new EfHatchIssue
        {
            ProjectId = board.Id, Number = number, Type = "task", Title = $"hidden task {number}", StatusId = column.Id, Rank = 1000 * number,
            FiledFromId = filedFrom, CreatedBy = "test", CreatedAt = made, UpdatedAt = made,
        });
        await db.SaveChangesAsync();
        return IssueKey.Format("SEC", number);
    }
}
