using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A member gives a todo to their own agent in a list - by the hand-off or by the assignee route, and so by the
/// queue's <c>handoff</c> and <c>assign</c> too - and the todo reads as nobody's once the key stops reaching the list.
/// Any other key is refused.
/// </summary>
public class TodoGivenToAgentTests
{
    private static readonly DateTimeOffset Now = TodoTestClock.Now;

    private sealed record World(TodoWorld W, TodoSession Mary, EfApiKey MarysKey, EfApiKey JoesKey, string Todo);

    private static EfApiKey NewKey(TodoWorld w, string name, Guid owner)
    {
        var key = new EfApiKey { Id = Guid.NewGuid(), Name = name, Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now, OwnerPersonId = owner };
        w.Keys.Keys.Add(key);
        return key;
    }

    /// <summary>A list with Mary and Joe, each with an agent let in, and one todo of Mary's that is in the inbox.</summary>
    private static async Task<World> NewAsync()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var marys = NewKey(w, "mary-agent", w.Mary.Id);
        var joes = NewKey(w, "joe-agent", w.Joe.Id);
        var mary = await w.OpenAsync(w.Mary);
        Assert.NotNull((await mary.Lists.PutAgent("TODO", new ListAgentWriteRequest(marys.Id), default)).Value);
        Assert.NotNull((await (await w.OpenAsync(w.Joe)).Lists.PutAgent("TODO", new ListAgentWriteRequest(joes.Id), default)).Value);

        var todo = Assert.IsType<IssueDto>(Assert.IsType<CreatedResult>(
            (await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default)).Result).Value);
        return new World(w, mary, marys, joes, todo.Key);
    }

    private static TodoHandoffRequest Hand(EfApiKey to, string? note = null) => new(new AssigneeRequest(ActorKind.Key, to.Id), note);

    private static IssueDto Value(ActionResult<IssueDto> result) =>
        result.Value ?? throw new Xunit.Sdk.XunitException($"expected an issue, got {result.Result}");

    private static string Refusal(ActionResult<IssueDto> result) =>
        Assert.IsType<BadRequestObjectResult>(result.Result).Value!.ToString()!;

    // ---- The hand-off ----

    [Fact]
    public async Task AHandoffToYourOwnAgent_GivesIt_WithTheNote_AndLeavesTheTodoInTheInbox()
    {
        var x = await NewAsync();
        Assert.NotNull((await x.W.RowAsync(x.Todo)).InboxAt);
        var inboxAt = (await x.W.RowAsync(x.Todo)).InboxAt;

        var answer = Value(await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(x.MarysKey, "look at this"), default));

        Assert.Equal((ActorKind.Key, x.MarysKey.Id, "mary-agent"), (answer.Assignee!.Kind, answer.Assignee.Id, answer.Assignee.Name));
        Assert.Equal(inboxAt, answer.InboxAt);
        Assert.Equal(("Mary", ActorKind.Person), (answer.Given!.By.Name, answer.Given.By.Kind));

        var row = await x.W.RowAsync(x.Todo);
        Assert.Equal((x.MarysKey.Id, (Guid?)null), (row.AssigneeApiKeyId, row.AssigneePersonId));
        Assert.Equal(x.W.Mary.Id, row.GivenByPersonId);

        var comment = Assert.Single(await x.W.CommentsAsync(x.Todo));
        Assert.Equal(("look at this", EfHatchComment.Note, "Mary"), (comment.Body, comment.Kind, comment.Author));
        Assert.Equal(comment.Id, row.GivenCommentId);

        var kinds = (await x.W.EventsAsync(x.Todo)).Select(e => e.Kind).ToList();
        Assert.Contains(EfHatchIssueEvent.AssigneeChanged, kinds);
        Assert.Contains(EfHatchIssueEvent.Commented, kinds);
        Assert.DoesNotContain(EfHatchIssueEvent.InboxChanged, kinds);
    }

    [Fact]
    public async Task AHandoffToYourOwnAgent_LeavesATodoInTheRankWhereItIs()
    {
        var x = await NewAsync();
        await x.W.PlaceAllAsync(x.Todo);
        var before = await x.W.RowAsync(x.Todo);

        // A fresh session, so the todo is read as the database now holds it and not as the first one tracked it.
        var mary = await x.W.OpenAsync(x.W.Mary);
        var answer = Value(await mary.Todos.PostTodoHandoff(x.Todo, Hand(x.MarysKey), default));

        Assert.Null(answer.InboxAt);
        var row = await x.W.RowAsync(x.Todo);
        Assert.Null(row.InboxAt);
        Assert.Equal((before.Rank, before.StatusId), (row.Rank, row.StatusId));
        Assert.Equal(x.MarysKey.Id, row.AssigneeApiKeyId);
        Assert.Empty(await x.W.CommentsAsync(x.Todo));
        Assert.DoesNotContain(await x.W.EventsAsync(x.Todo), e => e.Kind == EfHatchIssueEvent.InboxChanged);
        Assert.Empty(await x.W.TodayLinesAsync());
    }

    [Fact]
    public async Task TheEventNamesTheAgent_AndWhoHeldItBefore()
    {
        var x = await NewAsync();
        await x.Mary.Assignee.PutIssueAssignee(x.Todo, new AssigneeRequest(ActorKind.Person, x.W.Joe.Id), default);

        // Joe is not the caller, so it is Mary who hands the todo from Joe to her own agent.
        await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(x.MarysKey), default);

        var change = (await x.W.EventsAsync(x.Todo)).Last(e => e.Kind == EfHatchIssueEvent.AssigneeChanged);
        using var payload = System.Text.Json.JsonDocument.Parse(change.Payload!);
        Assert.Equal("Joe", payload.RootElement.GetProperty("from").GetProperty("name").GetString());
        Assert.Equal(("key", "mary-agent"), (payload.RootElement.GetProperty("to").GetProperty("kind").GetString(), payload.RootElement.GetProperty("to").GetProperty("name").GetString()));
    }

    [Fact]
    public async Task AHandoffToAnAgentAlreadyHoldingIt_WritesOnlyTheNote()
    {
        var x = await NewAsync();
        await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(x.MarysKey), default);
        var before = await x.W.RowAsync(x.Todo);
        var eventsBefore = (await x.W.EventsAsync(x.Todo)).Count;

        var answer = Value(await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(x.MarysKey, "and one more thing"), default));

        Assert.Equal(x.MarysKey.Id, answer.Assignee!.Id);
        Assert.Equal("and one more thing", Assert.Single(await x.W.CommentsAsync(x.Todo)).Body);
        var events = await x.W.EventsAsync(x.Todo);
        Assert.Equal(eventsBefore + 1, events.Count);
        Assert.Equal(EfHatchIssueEvent.Commented, events[^1].Kind);

        var after = await x.W.RowAsync(x.Todo);
        Assert.Equal((before.GivenAt, before.GivenByPersonId), (after.GivenAt, after.GivenByPersonId));
        Assert.Null(after.GivenCommentId);
    }

    [Fact]
    public async Task AHandoffToAnAgentAlreadyHoldingIt_WithNoNote_WritesNothing()
    {
        var x = await NewAsync();
        await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(x.MarysKey), default);
        var before = await x.W.RowAsync(x.Todo);
        var eventsBefore = (await x.W.EventsAsync(x.Todo)).Count;

        await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(x.MarysKey), default);

        Assert.Equal(eventsBefore, (await x.W.EventsAsync(x.Todo)).Count);
        Assert.Equal(before.UpdatedAt, (await x.W.RowAsync(x.Todo)).UpdatedAt);
    }

    [Fact]
    public async Task AHandoffToAnotherMembersAgent_IsRefused_WithASentence()
    {
        var x = await NewAsync();

        var refusal = Refusal(await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(x.JoesKey, "x"), default));

        Assert.Contains("another member's agent", refusal);
        Assert.Contains("only its member", refusal);
        var row = await x.W.RowAsync(x.Todo);
        Assert.Equal((null, null), (row.AssigneeApiKeyId, row.AssigneePersonId));
        Assert.Empty(await x.W.CommentsAsync(x.Todo));
    }

    [Fact]
    public async Task AHandoffToAKeyThatIsNobodysAgent_IsRefused_WhetherItIsLiveOrNot()
    {
        var x = await NewAsync();
        var loose = NewKey(x.W, "loose", x.W.Mary.Id);
        var revoked = NewKey(x.W, "old", x.W.Mary.Id);
        revoked.RevokedAt = Now.AddDays(-1);

        var unknown = new EfApiKey { Id = Guid.NewGuid(), Name = "unknown", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };
        foreach (var key in new[] { loose, revoked, unknown })
            Assert.Equal("a todo is given to a person on its list - not to a key",
                Refusal(await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(key), default)));

        Assert.Null((await x.W.RowAsync(x.Todo)).AssigneeApiKeyId);
    }

    [Fact]
    public async Task AnAgentOfAnotherList_IsNotYourAgentHere()
    {
        var x = await NewAsync();
        await x.W.AddListAsync("TWO", x.W.Mary);
        var other = NewKey(x.W, "mary-two", x.W.Mary.Id);
        await x.Mary.Lists.PutAgent("TWO", new ListAgentWriteRequest(other.Id), default);

        var refusal = Refusal(await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(other), default));

        Assert.Contains("not to a key", refusal);
    }

    [Fact]
    public async Task AKeyHandedToSomebodyElse_IsRefused_ThoughItsRowRemains()
    {
        var x = await NewAsync();
        x.MarysKey.OwnerPersonId = x.W.Joe.Id;

        var refusal = Refusal(await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(x.MarysKey), default));

        Assert.Contains("not to a key", refusal);
    }

    [Fact]
    public async Task AnAgentIsHandedNothingElse_ThePersonRulesStandForAPerson()
    {
        var x = await NewAsync();

        Assert.Contains("yourself", Refusal(await x.Mary.Todos.PostTodoHandoff(
            x.Todo, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, x.W.Mary.Id), null), default)));
        Assert.Contains("not on it", Refusal(await x.Mary.Todos.PostTodoHandoff(
            x.Todo, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, x.W.Admin.Id), null), default)));
    }

    [Fact]
    public async Task AHandoffToTheAgent_OfAClosedTodo_IsConflict()
    {
        var x = await NewAsync();
        await x.Mary.Todos.PutTodoState(x.Todo, new TodoStateRequest("done"), default);

        Assert.IsType<ConflictObjectResult>((await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(x.MarysKey), default)).Result);
        Assert.Null((await x.W.RowAsync(x.Todo)).AssigneeApiKeyId);
    }

    [Fact]
    public async Task TheAgentHandsItBackToAPerson_WhereverTheMemberSendsIt()
    {
        var x = await NewAsync();
        await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(x.MarysKey), default);

        var answer = Value(await x.Mary.Todos.PostTodoHandoff(
            x.Todo, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, x.W.Joe.Id), null), default));

        Assert.Equal(x.W.Joe.Id, answer.Assignee!.Id);
        var row = await x.W.RowAsync(x.Todo);
        Assert.Equal((x.W.Joe.Id, (Guid?)null), (row.AssigneePersonId, row.AssigneeApiKeyId));
        Assert.NotNull(row.InboxAt);
    }

    // ---- The assignee route ----

    [Fact]
    public async Task TheAssigneeRoute_GivesATodoToYourOwnAgent_AndKeepsItsPlace()
    {
        var x = await NewAsync();
        var inboxAt = (await x.W.RowAsync(x.Todo)).InboxAt;

        var answer = Value(await x.Mary.Assignee.PutIssueAssignee(x.Todo, new AssigneeRequest(ActorKind.Key, x.MarysKey.Id), default));

        Assert.Equal((ActorKind.Key, "mary-agent"), (answer.Assignee!.Kind, answer.Assignee.Name));
        Assert.Equal(inboxAt, answer.InboxAt);
        Assert.Equal("Mary", answer.Given!.By.Name);
        var row = await x.W.RowAsync(x.Todo);
        Assert.Equal((x.W.Mary.Id, x.MarysKey.Id), (row.GivenByPersonId, row.AssigneeApiKeyId));
        Assert.DoesNotContain(await x.W.EventsAsync(x.Todo), e => e.Kind == EfHatchIssueEvent.InboxChanged);
    }

    [Fact]
    public async Task TheAssigneeRoute_RefusesAnotherMembersAgent_AndAKeyThatIsNobodys()
    {
        var x = await NewAsync();
        var loose = NewKey(x.W, "loose", x.W.Mary.Id);

        var theirs = Assert.IsType<BadRequestObjectResult>((await x.Mary.Assignee.PutIssueAssignee(x.Todo, new AssigneeRequest(ActorKind.Key, x.JoesKey.Id), default)).Result);
        var nobodys = Assert.IsType<BadRequestObjectResult>((await x.Mary.Assignee.PutIssueAssignee(x.Todo, new AssigneeRequest(ActorKind.Key, loose.Id), default)).Result);
        var unknown = Assert.IsType<BadRequestObjectResult>((await x.Mary.Assignee.PutIssueAssignee(x.Todo, new AssigneeRequest(ActorKind.Key, Guid.NewGuid()), default)).Result);

        Assert.Contains("another member's agent", theirs.Value!.ToString());
        Assert.Equal("a todo is given to a person on its list - not to a key", nobodys.Value);
        Assert.Equal("a todo is given to a person on its list - not to a key", unknown.Value);
        Assert.Null((await x.W.RowAsync(x.Todo)).AssigneeApiKeyId);
    }

    [Fact]
    public async Task TheAssigneeRoute_StillGivesABoardIssueToAnyLiveKey()
    {
        var x = await NewAsync();

        var answer = Value(await x.Mary.Assignee.PutIssueAssignee(x.W.BoardIssueKey, new AssigneeRequest(ActorKind.Key, x.W.AKey.Id), default));

        Assert.Equal(x.W.AKey.Id, answer.Assignee!.Id);
    }

    // ---- The queue ----

    [Fact]
    public async Task TheQueuesHandoff_GivesATodoToYourAgent()
    {
        var x = await NewAsync();
        var change = new Dictionary<string, object?>
        {
            ["id"] = Guid.NewGuid(), ["kind"] = "handoff", ["todo"] = x.Todo, ["to"] = new { kind = ActorKind.Key, id = x.MarysKey.Id }, ["note"] = "for you",
        };

        Assert.Equal("written", Assert.Single(await TodoChangesControllerTests.Send(x.Mary.Changes, change)).Outcome);

        Assert.Equal(x.MarysKey.Id, (await x.W.RowAsync(x.Todo)).AssigneeApiKeyId);
        Assert.Equal("for you", Assert.Single(await x.W.CommentsAsync(x.Todo)).Body);
    }

    [Fact]
    public async Task TheQueuesHandoff_ToAnotherMembersAgent_IsRefused()
    {
        var x = await NewAsync();
        var change = new Dictionary<string, object?>
        {
            ["id"] = Guid.NewGuid(), ["kind"] = "handoff", ["todo"] = x.Todo, ["to"] = new { kind = ActorKind.Key, id = x.JoesKey.Id },
        };

        var result = Assert.Single(await TodoChangesControllerTests.Send(x.Mary.Changes, change));

        Assert.NotEqual("written", result.Outcome);
        Assert.Null((await x.W.RowAsync(x.Todo)).AssigneeApiKeyId);
    }

    [Fact]
    public async Task TheQueuesAssign_GivesATodoToYourAgent()
    {
        var x = await NewAsync();
        var change = new Dictionary<string, object?>
        {
            ["id"] = Guid.NewGuid(), ["kind"] = "assign", ["todo"] = x.Todo, ["assignee"] = new { kind = ActorKind.Key, id = x.MarysKey.Id },
        };

        Assert.Equal("written", Assert.Single(await TodoChangesControllerTests.Send(x.Mary.Changes, change)).Outcome);

        var row = await x.W.RowAsync(x.Todo);
        Assert.Equal((x.MarysKey.Id, x.W.Mary.Id), (row.AssigneeApiKeyId, row.GivenByPersonId));
    }

    // ---- Reading as nobody's ----

    private static readonly (string Way, Func<World, Task> Stop)[] Ways =
    [
        ("the key is revoked", x => { x.MarysKey.RevokedAt = Now.AddMinutes(-1); return Task.CompletedTask; }),
        ("the key is given to another person", x => { x.MarysKey.OwnerPersonId = x.W.Joe.Id; return Task.CompletedTask; }),
        ("the member is off the list", async x =>
        {
            // The member row goes without the route that takes the agent row with it.
            var list = await x.W.ProjectAsync("TODO");
            await using var raw = new HatchContext(x.W.Options);
            raw.ProjectMembers.Remove(await raw.ProjectMembers.IgnoreQueryFilters().SingleAsync(m => m.ProjectId == list.Id && m.PersonId == x.W.Mary.Id));
            await raw.SaveChangesAsync();
        }),
        ("the row is deleted", async x =>
        {
            await using var raw = new HatchContext(x.W.Options);
            raw.ListAgents.RemoveRange(await raw.ListAgents.IgnoreQueryFilters().Where(a => a.ApiKeyId == x.MarysKey.Id).ToListAsync());
            await raw.SaveChangesAsync();
        }),
    ];

    public static TheoryData<string> WaysToStop() => new(Ways.Select(w => w.Way));

    private static async Task<(TodoFullDto? Full, IssueDto Issue, IssueCardDto? Card)> ReadAsync(World x, string asMember, string key)
    {
        var reader = await x.W.OpenAsync(asMember == "Joe" ? x.W.Joe : x.W.Mary);
        var full = Assert.IsType<ListFullDto>(Assert.IsType<OkObjectResult>(await reader.Lists.GetListFull("TODO", default)).Value);
        var issue = Value(await reader.Issues.GetIssue(key, default));
        var todos = (await reader.Lists.GetTodos("TODO", default)).Value!;
        return (full.Open.Concat(full.Closed).SingleOrDefault(t => t.Key == key), issue, todos.Inbox.Concat(todos.Ranked).SingleOrDefault(c => c.Key == key));
    }

    [Theory]
    [MemberData(nameof(WaysToStop))]
    public async Task ATodoWhoseAgentNoLongerReaches_ReadsAsNobodys_OnEveryRead(string way)
    {
        var x = await NewAsync();
        await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(x.MarysKey, "yours"), default);

        var held = await ReadAsync(x, "Mary", x.Todo);
        Assert.Equal("mary-agent", held.Full!.Assignee!.Name);
        Assert.Equal("Mary", held.Full.Given!.By.Name);
        Assert.Equal("mary-agent", held.Issue.Assignee!.Name);
        Assert.Equal("mary-agent", held.Card!.Assignee!.Name);
        Assert.NotNull(held.Card.Given);

        await Ways.Single(w => w.Way == way).Stop(x);

        // Mary may be off the list in one way, so the reader is Joe, who is on it in every one.
        var read = await ReadAsync(x, "Joe", x.Todo);
        Assert.Null(read.Full!.Assignee);
        Assert.Null(read.Full.Given);
        Assert.Null(read.Issue.Assignee);
        Assert.Null(read.Issue.Given);
        Assert.Null(read.Card!.Assignee);
        Assert.Null(read.Card.Given);
        Assert.Equal(x.MarysKey.Id, (await x.W.RowAsync(x.Todo)).AssigneeApiKeyId);
    }

    [Theory]
    [MemberData(nameof(WaysToStop))]
    public async Task ADoneTodoWhoseAgentNoLongerReaches_ReadsTheSame(string way)
    {
        var x = await NewAsync();
        await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(x.MarysKey), default);
        await x.Mary.Todos.PutTodoState(x.Todo, new TodoStateRequest("done"), default);

        var held = await ReadAsync(x, "Mary", x.Todo);
        Assert.Equal("mary-agent", held.Full!.Assignee!.Name);
        Assert.Equal(TodoStates.Done, held.Full.State);

        await Ways.Single(w => w.Way == way).Stop(x);

        var read = await ReadAsync(x, "Joe", x.Todo);
        Assert.Null(read.Full!.Assignee);
        Assert.Null(read.Full.Given);
        Assert.Null(read.Issue.Assignee);
        Assert.Null(read.Issue.Given);
    }

    [Fact]
    public async Task ATodoHeldByAPerson_AndABoardIssueHeldByAKey_ReadAsTheyDid()
    {
        var x = await NewAsync();
        await x.Mary.Assignee.PutIssueAssignee(x.Todo, new AssigneeRequest(ActorKind.Person, x.W.Joe.Id), default);
        await x.Mary.Assignee.PutIssueAssignee(x.W.BoardIssueKey, new AssigneeRequest(ActorKind.Key, x.W.AKey.Id), default);
        x.MarysKey.RevokedAt = Now.AddMinutes(-1);

        var todo = await ReadAsync(x, "Mary", x.Todo);
        Assert.Equal("Joe", todo.Issue.Assignee!.Name);
        Assert.Equal("Mary", todo.Issue.Given!.By.Name);

        var board = Value(await x.Mary.Issues.GetIssue(x.W.BoardIssueKey, default));
        Assert.Equal("a-key", board.Assignee!.Name);
    }

    [Fact]
    public async Task AnAgentThatReachesAgain_HoldsTheTodoAgain()
    {
        var x = await NewAsync();
        await x.Mary.Todos.PostTodoHandoff(x.Todo, Hand(x.MarysKey), default);
        x.MarysKey.OwnerPersonId = x.W.Joe.Id;
        Assert.Null((await ReadAsync(x, "Joe", x.Todo)).Issue.Assignee);

        // Nothing was written to put it back: the row says what it said, and the rule is asked again.
        x.MarysKey.OwnerPersonId = x.W.Mary.Id;

        Assert.Equal("mary-agent", (await ReadAsync(x, "Joe", x.Todo)).Issue.Assignee!.Name);
    }
}
