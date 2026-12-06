using System.Text;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The <c>file</c> change: a board ticket filed from a todo, once, when the change arrives. It is held to the single route it
/// files through (<c>POST /api/issues</c>), to the refusals every kind gives, and to the one thing that is new: the ticket
/// is filed from a todo, and a reader outside the todo's list sees none of that.
/// </summary>
public class TodoChangesFileTests
{
    private static Task<IReadOnlyList<TodoChangeResult>> Send(TodoSession s, params object[] changes) => TodoChangesControllerTests.Send(s.Changes, changes);

    private static object File(Guid id, object todo, string? project = "AER", string? type = "story") =>
        new Dictionary<string, object?> { ["id"] = id, ["kind"] = "file", ["todo"] = todo, ["project"] = project, ["type"] = type };

    private static async Task<TodoSession> WithATodoAsync(TodoWorld w)
    {
        var mary = await w.OpenAsync(w.Mary);
        Assert.IsType<CreatedResult>((await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mend the gate", "The latch sticks", null, null), default)).Result);
        return mary;
    }

    [Fact]
    public async Task FilesOneTicket_WithTheTodosTitleAndDescription_FiledFromTheTodo_AndLeavesTheTodoAlone()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        var todo = await w.RowAsync("TODO-1");
        var todoEvents = (await w.EventsAsync("TODO-1")).Select(e => (e.Kind, e.Payload, e.At)).ToList();

        var id = Guid.NewGuid();
        var answer = Assert.Single(await Send(mary, File(id, "TODO-1")));

        Assert.Equal("written", answer.Outcome);
        Assert.Equal("AER-2", answer.Key);
        var ticket = await w.RowAsync("AER-2");
        Assert.Equal("Mend the gate", ticket.Title);
        Assert.Equal("The latch sticks", ticket.Description);
        Assert.Equal("story", ticket.Type);
        Assert.Equal(todo.Id, ticket.FiledFromId);
        Assert.Equal(w.Parked.Id, ticket.StatusId); // the leftmost column, whatever it is called
        Assert.Equal(2, await w.CountIssuesAsync("AER"));

        // The todo is as it was, and has no new event.
        var after = await w.RowAsync("TODO-1");
        Assert.Equal((todo.Title, todo.Description, todo.StatusId, todo.UpdatedAt), (after.Title, after.Description, after.StatusId, after.UpdatedAt));
        Assert.Equal(todoEvents, (await w.EventsAsync("TODO-1")).Select(e => (e.Kind, e.Payload, e.At)).ToList());

        var record = Assert.Single(await w.RecordsAsync(), r => r.ChangeId == id);
        Assert.Equal("file", record.Kind);
        Assert.Equal("AER-2", record.Key);
    }

    [Fact]
    public async Task TheSameFields_ThroughThePostRoute_GiveTheSameTicketAndEvents_FiledFromAside()
    {
        var (a, b) = (await TodoWorld.NewAsync(), await TodoWorld.NewAsync());
        var (viaRoute, viaQueue) = (await a.OpenAsync(a.Mary), await b.OpenAsync(b.Mary));
        await WithATodoAsync(a);
        await WithATodoAsync(b);

        var made = await viaRoute.Issues.CreateIssue(new IssueCreateRequest(a.Board.Id, "bug", "Mend the gate", "The latch sticks", null, null, null), default);
        Assert.IsType<CreatedAtActionResult>(made.Result);
        Assert.Equal("written", Assert.Single(await Send(viaQueue, File(Guid.NewGuid(), "TODO-1", "aer", "bug"))).Outcome);

        var (route, queue) = (await TicketTextAsync(a, "AER-2"), await TicketTextAsync(b, "AER-2"));
        Assert.Equal(route, queue);
        Assert.Contains("event created", queue);
    }

    [Fact]
    public async Task EveryEventOnTheTicket_CarriesTheServersClock()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);

        await Send(mary, File(Guid.NewGuid(), "TODO-1"));

        var events = await w.EventsAsync("AER-2");
        Assert.NotEmpty(events);
        Assert.All(events, e => Assert.Equal(TodoTestClock.Now, e.At));
        Assert.Equal(TodoTestClock.Now, (await w.RowAsync("AER-2")).CreatedAt);
    }

    [Fact]
    public async Task SentAgain_FilesNothing_AndAnswersAlreadyWrittenWithTheSameKey()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        var change = File(Guid.NewGuid(), "TODO-1");

        var first = Assert.Single(await Send(mary, change));
        var again = Assert.Single(await Send(await w.OpenAsync(w.Mary), change));

        Assert.Equal("written", first.Outcome);
        Assert.Equal("already_written", again.Outcome);
        Assert.Equal(first.Key, again.Key);
        Assert.Equal(2, await w.CountIssuesAsync("AER"));
        Assert.Single(await w.RecordsAsync(), r => r.Kind == "file");
    }

    [Fact]
    public async Task TheTodoMayBeTheIdOfAMakeInTheSameQueue_OrInAnEarlierOne()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var results = await Send(mary,
            new { id = first, kind = "make", list = "TODO", fields = new { title = "Mend the gate", description = "Latch" } },
            File(Guid.NewGuid(), first));
        Assert.Equal(["written", "written"], results.Select(r => r.Outcome));
        Assert.Equal("AER-2", results[1].Key);

        await Send(await w.OpenAsync(w.Mary), new { id = second, kind = "make", list = "TODO", fields = new { title = "Paint the door" } });
        var later = Assert.Single(await Send(await w.OpenAsync(w.Mary), File(Guid.NewGuid(), second)));
        Assert.Equal("written", later.Outcome);
        Assert.Equal("Paint the door", (await w.RowAsync(later.Key!)).Title);
        Assert.Equal((await w.RowAsync("TODO-2")).Id, (await w.RowAsync(later.Key!)).FiledFromId);
    }

    [Fact]
    public async Task ATodoWhoseMakeWasRefused_IsRefusedAsNeverMade_AndNothingIsFiled()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var made = Guid.NewGuid();

        var results = await Send(mary,
            new { id = made, kind = "make", list = "TODO", fields = new { title = "" } },
            File(Guid.NewGuid(), made));

        Assert.Equal("refused", results[1].Outcome);
        Assert.Equal("that todo was never made", results[1].Reason);
        Assert.Equal(1, await w.CountIssuesAsync("AER"));
        Assert.Empty(await w.RecordsAsync());
    }

    [Fact]
    public async Task EachRefusal_FilesNothing_AndLeavesNoRecord()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddListAsync("MINE", w.Mary);
        var mary = await WithATodoAsync(w);
        Assert.IsType<CreatedResult>((await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Doomed", null, null, null), default)).Result);
        var records = (await w.RecordsAsync()).Count;

        var cases = new (string Why, TodoSession Who, object Change, string Reason)[]
        {
            ("a list as the project", mary, File(Guid.NewGuid(), "TODO-1", "MINE"), "a list takes todos, not tickets - name a board's project"),
            ("an unknown project", mary, File(Guid.NewGuid(), "TODO-1", "NOPE"), "there is no such project"),
            ("no project", mary, File(Guid.NewGuid(), "TODO-1", null), "a ticket is filed into a project: name a board's key in project"),
            ("an unknown todo", mary, File(Guid.NewGuid(), "TODO-99"), ActionOutcome.NoSuchTodo),
            ("a board issue as the todo", mary, File(Guid.NewGuid(), "AER-1"), ActionOutcome.NoSuchTodo),
            ("no type", mary, File(Guid.NewGuid(), "TODO-1", type: null), "a ticket has a type: name it in type"),
            ("type todo", mary, File(Guid.NewGuid(), "TODO-1", type: "todo"), ""),
            ("type nonsense", mary, File(Guid.NewGuid(), "TODO-1", type: "nonsense"), ""),
            ("a person outside the list", await w.OpenAsync(w.Joe), File(Guid.NewGuid(), "TODO-1"), ActionOutcome.NoSuchTodo),
            ("a key", await w.OpenKeyAsync(), File(Guid.NewGuid(), "TODO-1"), ActionOutcome.NoSuchTodo),
        };

        foreach (var (why, who, change, reason) in cases)
        {
            var answer = Assert.Single(await Send(who, change));
            Assert.True(answer.Outcome == "refused", why);
            Assert.Null(answer.Key);
            if (reason.Length > 0) Assert.Equal(reason, answer.Reason);
            else Assert.False(string.IsNullOrWhiteSpace(answer.Reason), why);
            Assert.True(await w.CountIssuesAsync("AER") == 1, why);
            Assert.True((await w.RecordsAsync()).Count == records, why);
        }

        // A todo that is gone by the time the change arrives: dropped is not gone, so it is deleted first.
        Assert.IsType<NoContentResult>(await mary.Issues.DeleteIssue("TODO-2", default));
        var gone = Guid.NewGuid();
        var result = Assert.Single(await Send(mary, File(gone, "TODO-2")));
        Assert.Equal("refused", result.Outcome);
        Assert.Equal(ActionOutcome.NoSuchTodo, result.Reason);
        Assert.Equal(1, await w.CountIssuesAsync("AER"));
        Assert.DoesNotContain(await w.RecordsAsync(), r => r.ChangeId == gone);
    }

    [Fact]
    public async Task ABoardOutsideThePersonsScope_ReadsAsNoSuchProject_AsOneThatIsNotThere()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        mary.Scope.Current = VisibleProjects.Nothing;

        var hidden = Assert.Single(await Send(mary, File(Guid.NewGuid(), "TODO-1")));
        var absent = Assert.Single(await Send(mary, File(Guid.NewGuid(), "TODO-1", "ZZZ")));

        Assert.Equal("refused", hidden.Outcome);
        Assert.Equal("there is no such project", hidden.Reason);
        Assert.Equal(absent.Reason, hidden.Reason);
        Assert.Equal(1, await w.CountIssuesAsync("AER"));
        Assert.DoesNotContain(await w.RecordsAsync(), r => r.Kind == "file");
    }

    [Fact]
    public async Task AReaderOutsideTheTodosList_SeesTheTicketWithNoFiledFrom_AndNothingOfTheTodoOrItsList()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await WithATodoAsync(w);
        await Send(mary, File(Guid.NewGuid(), "TODO-1"));
        var outsider = await w.OpenAsync(w.Admin);
        var member = await w.OpenAsync(w.Joe);

        // The control: a member of the list is told of the todo in the read's own list of todos, and in no key field.
        var seen = (await member.Issues.GetIssue("AER-2", default)).Value;
        Assert.NotNull(seen);
        Assert.Null(seen.FiledFromKey);
        Assert.Equal("TODO-1", Assert.Single(seen.Todos).Key);

        var read = (await outsider.Issues.GetIssue("AER-2", default)).Value;
        Assert.NotNull(read);
        Assert.Null(read.FiledFromKey);

        var events = (await outsider.Thread.GetEvents("AER-2", default)).Value;
        Assert.NotNull(events);
        Assert.NotEmpty(events);
        var text = JsonSerializer.Serialize(read) + JsonSerializer.Serialize(events);
        Assert.DoesNotContain("TODO", text);
    }

    /// <summary>A ticket as text: its fields, filed-from left out, and its events as kind, actor, payload and time.</summary>
    private static async Task<string> TicketTextAsync(TodoWorld w, string key)
    {
        var t = await w.RowAsync(key);
        var text = new StringBuilder($"{t.Type}|{t.Title}|{t.Description}|{t.Specification}|{t.StatusId}|{t.Rank}|{t.CreatedBy}|{t.CreatedAt:O}|{t.UpdatedAt:O}\n");
        foreach (var e in await w.EventsAsync(key)) text.AppendLine($"event {e.Kind}|{e.Actor}|{e.Payload}|{e.At:O}");
        return text.ToString().Replace(w.Mary.Id.ToString(), "<mary>");
    }
}
