using Hatch.Api.Services.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The <c>assign</c> change: a todo given to a person, or to nobody, through the same route a page uses
/// (<c>PUT /issues/{key}/assignee</c>). It is held to that route's events and refusals, and to the queue's own rules:
/// a time, a make's id as the todo, and the same id sent twice.
/// </summary>
public class TodoChangesAssignTests
{
    private static Task<IReadOnlyList<TodoChangeResult>> Send(TodoSession s, params object[] changes) => TodoChangesControllerTests.Send(s.Changes, changes);

    private static object Assign(object todo, object? assignee, Guid? id = null, DateTimeOffset? happenedAt = null) => new Dictionary<string, object?>
    {
        ["id"] = id ?? Guid.NewGuid(), ["kind"] = "assign", ["todo"] = todo, ["assignee"] = assignee, ["happenedAt"] = happenedAt?.ToString("O"),
    };

    private static object Person(Actor who) => new { kind = ActorKind.Person, id = who.Id };

    private static async Task<TodoSession> WithATodoAsync(TodoWorld w)
    {
        var mary = await w.OpenAsync(w.Mary);
        Assert.IsType<CreatedResult>((await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mend the gate", null, null, null), default)).Result);
        return mary;
    }

    private static async Task<string> TextAsync(TodoWorld w, string key)
    {
        var row = await w.RowAsync(key);
        var events = await w.EventsAsync(key);
        return $"{row.AssigneePersonId}|{row.UpdatedAt:O}\n" + string.Join('\n', events.Select(e => $"{e.Kind}|{e.Actor}|{e.Payload}|{e.At:O}"));
    }

    [Fact]
    public async Task TheSameAssignment_ThroughThePutRoute_GivesTheSameRowAndEvents()
    {
        var (a, b) = (await TodoWorld.NewAsync(), await TodoWorld.NewAsync());
        await a.AddMemberAsync(a.Joe);
        await b.AddMemberAsync(b.Joe);
        var (viaRoute, viaQueue) = (await WithATodoAsync(a), await WithATodoAsync(b));

        var put = await viaRoute.Assignee.PutIssueAssignee("TODO-1", new AssigneeRequest(ActorKind.Person, a.Joe.Id), default);
        Assert.NotNull(put.Value);
        var answer = Assert.Single(await Send(viaQueue, Assign("TODO-1", Person(b.Joe))));

        Assert.Equal("written", answer.Outcome);
        Assert.Equal("TODO-1", answer.Key);
        Assert.Equal((await TextAsync(a, "TODO-1")).Replace(a.Joe.Id.ToString(), "<joe>"), (await TextAsync(b, "TODO-1")).Replace(b.Joe.Id.ToString(), "<joe>"));
    }

    [Fact]
    public async Task GivingItToAMember_WritesAnEventNamingThem_NullClearsIt_AndTheValueItHoldsWritesNothing()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await WithATodoAsync(w);
        var before = (await w.EventsAsync("TODO-1")).Count(e => e.Kind == EfHatchIssueEvent.AssigneeChanged);

        Assert.Equal("written", Assert.Single(await Send(mary, Assign("TODO-1", Person(w.Joe)))).Outcome);
        Assert.Equal(w.Joe.Id, (await w.RowAsync("TODO-1")).AssigneePersonId);
        var given = (await w.EventsAsync("TODO-1")).Where(e => e.Kind == EfHatchIssueEvent.AssigneeChanged).ToList();
        Assert.Equal(before + 1, given.Count);
        Assert.Contains("Joe", given[^1].Payload);

        // The value it already holds: written, and nothing new.
        Assert.Equal("written", Assert.Single(await Send(mary, Assign("TODO-1", Person(w.Joe)))).Outcome);
        Assert.Equal(before + 1, (await w.EventsAsync("TODO-1")).Count(e => e.Kind == EfHatchIssueEvent.AssigneeChanged));

        Assert.Equal("written", Assert.Single(await Send(mary, Assign("TODO-1", null))).Outcome);
        Assert.Null((await w.RowAsync("TODO-1")).AssigneePersonId);
        Assert.Equal(before + 2, (await w.EventsAsync("TODO-1")).Count(e => e.Kind == EfHatchIssueEvent.AssigneeChanged));

        // An empty object reads as nobody, as an empty body does at the route.
        await Send(mary, Assign("TODO-1", Person(w.Joe)));
        Assert.Equal("written", Assert.Single(await Send(mary, Assign("TODO-1", new { }))).Outcome);
        Assert.Null((await w.RowAsync("TODO-1")).AssigneePersonId);
    }

    [Fact]
    public async Task EachRefusal_IsInTheRoutesWords_AndWritesNothing()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await WithATodoAsync(w);
        var events = (await w.EventsAsync("TODO-1")).Count;
        var records = (await w.RecordsAsync()).Count;

        var cases = new (string Why, TodoSession Who, object Change, string Reason)[]
        {
            ("not on the list", mary, Assign("TODO-1", Person(w.Joe)), "a todo is given to a member of its list - that person is not on it"),
            ("no such person", mary, Assign("TODO-1", new { kind = ActorKind.Person, id = Guid.NewGuid() }), "there is no such person"),
            ("a kind with no id", mary, Assign("TODO-1", new { kind = ActorKind.Person }), "an assignee needs a kind and an id, or neither"),
            ("a key", mary, Assign("TODO-1", new { kind = ActorKind.Key, id = Guid.NewGuid() }), "a todo is given to a person on its list - not to a key"),
            ("a string", mary, Assign("TODO-1", "joe"), ""),
            ("no such todo", mary, Assign("TODO-99", null), ActionOutcome.NoSuchTodo),
            ("a key sender", await w.OpenKeyAsync(), Assign("TODO-1", null), TodoKeyRefusals.For(TodoKeyRefusals.Assignee)),
            ("no assignee at all", mary, new { id = Guid.NewGuid(), kind = "assign", todo = "TODO-1" },
                "an assign change carries \"assignee\": { \"kind\", \"id\" }, or null for nobody"),
        };

        foreach (var (why, who, change, reason) in cases)
        {
            var answer = Assert.Single(await Send(who, change));
            Assert.True(answer.Outcome == "refused", why);
            if (reason.Length > 0) Assert.Equal(reason, answer.Reason);
            else Assert.False(string.IsNullOrWhiteSpace(answer.Reason), why);
            Assert.True((await w.EventsAsync("TODO-1")).Count == events, why);
            Assert.Null((await w.RowAsync("TODO-1")).AssigneePersonId);
            Assert.True((await w.RecordsAsync()).Count == records, why);
        }
    }

    [Fact]
    public async Task AnAssignAfterAMake_NamingItByTheMakesId_LandsOnTheNewTodo()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        var made = Guid.NewGuid();

        var results = await Send(mary,
            new { id = made, kind = "make", list = "TODO", fields = new { title = "Mend the gate" } },
            Assign(made, Person(w.Joe)));

        Assert.Equal(["written", "written"], results.Select(r => r.Outcome));
        Assert.Equal("TODO-1", results[1].Key);
        Assert.Equal(w.Joe.Id, (await w.RowAsync("TODO-1")).AssigneePersonId);
    }

    [Fact]
    public async Task ATimedAssign_WritesItsEventThere_AndOneBeforeTheTodoExistedIsClampedToWhenItWasMade()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        var made = TodoTestClock.Now.AddDays(-10);
        await Send(mary, new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" }, happenedAt = made.ToString("O") });

        var happened = TodoTestClock.Now.AddHours(-5);
        Assert.Equal("written", Assert.Single(await Send(mary, Assign("TODO-1", Person(w.Joe), happenedAt: happened))).Outcome);
        var given = (await w.EventsAsync("TODO-1")).Last(e => e.Kind == EfHatchIssueEvent.AssigneeChanged);
        Assert.Equal(happened, given.At);
        Assert.Equal(TodoTestClock.Now, given.ArrivedAt);

        Assert.Equal("written", Assert.Single(await Send(mary, Assign("TODO-1", null, happenedAt: TodoTestClock.Now.AddDays(-30)))).Outcome);
        var cleared = (await w.EventsAsync("TODO-1")).Last(e => e.Kind == EfHatchIssueEvent.AssigneeChanged);
        Assert.Equal(made, cleared.At);
    }

    [Fact]
    public async Task ATimedAssign_NamingABoardIssue_IsRefused_AndAnUntimedOneReachesIt()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var timed = Assert.Single(await Send(mary, Assign("AER-1", Person(w.Mary), happenedAt: TodoTestClock.Now.AddHours(-1))));
        Assert.Equal("refused", timed.Outcome);
        Assert.Equal(ActionOutcome.NoSuchTodo, timed.Reason);
        Assert.Null((await w.RowAsync("AER-1")).AssigneePersonId);

        var untimed = Assert.Single(await Send(mary, Assign("AER-1", Person(w.Mary))));
        Assert.Equal("written", untimed.Outcome);
        Assert.Equal(w.Mary.Id, (await w.RowAsync("AER-1")).AssigneePersonId);
    }

    [Fact]
    public async Task SentTwiceUnderOneId_WritesOnce_AndAnswersAlreadyWritten()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await WithATodoAsync(w);
        var change = Assign("TODO-1", Person(w.Joe));

        var first = Assert.Single(await Send(mary, change));
        var again = Assert.Single(await Send(await w.OpenAsync(w.Mary), change));

        Assert.Equal("written", first.Outcome);
        Assert.Equal("already_written", again.Outcome);
        Assert.Single((await w.EventsAsync("TODO-1")), e => e.Kind == EfHatchIssueEvent.AssigneeChanged);
        Assert.Single(await w.RecordsAsync(), r => r.Kind == "assign");
    }
}
