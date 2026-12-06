using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A member hands a todo to another member, with an optional note, through <c>POST /todos/{key}/handoff</c> and
/// through the same kind in the queue. One save: the assignee, the note as a plain comment, the move to the
/// inbox, and who gave it - unless it is already theirs, in which case only the note is written.
/// </summary>
public class TodoHandoffTests
{
    private static async Task<(TodoWorld World, TodoSession Mary, string Key)> WithATodoAsync()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        await w.AddMemberAsync(w.Admin);
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));
        return (w, mary, todo.Key);
    }

    private static object To(Actor who) => new { kind = ActorKind.Person, id = who.Id };

    // ---- The route itself ----

    [Fact]
    public async Task AHandoffWithANote_GivesTheAssignee_AddsTheNote_MovesToTheInbox_AndRecordsWhoGaveIt()
    {
        var (w, mary, key) = await WithATodoAsync();
        await w.PlaceAllAsync(key);

        var answer = Value(await mary.Todos.PostTodoHandoff(key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, w.Joe.Id), "take this one"), default));

        Assert.Equal(("Joe", ActorKind.Person), (answer.Assignee!.Name, answer.Assignee.Kind));
        Assert.NotNull(answer.InboxAt);

        var comment = Assert.Single(await w.CommentsAsync(key));
        Assert.Equal(("take this one", "Mary", EfHatchComment.Note), (comment.Body, comment.Author, comment.Kind));

        var kinds = (await w.EventsAsync(key)).Select(e => e.Kind).ToList();
        Assert.Contains(EfHatchIssueEvent.AssigneeChanged, kinds);
        Assert.Contains(EfHatchIssueEvent.Commented, kinds);
        Assert.Contains(EfHatchIssueEvent.InboxChanged, kinds);

        var row = await w.RowAsync(key);
        Assert.Equal(w.Mary.Id, row.GivenByPersonId);
        Assert.Null(row.GivenByApiKeyId);
        Assert.Equal(comment.Id, row.GivenCommentId);
        Assert.NotNull(row.GivenAt);

        Assert.NotNull(answer.Given);
        Assert.Equal(("Mary", ActorKind.Person, comment.Id), (answer.Given!.By.Name, answer.Given.By.Kind, answer.Given.CommentId));
    }

    [Fact]
    public async Task AHandoffWithNoNote_WritesNoComment_ButStillMovesAndGives()
    {
        var (w, mary, key) = await WithATodoAsync();
        await w.PlaceAllAsync(key);

        var answer = Value(await mary.Todos.PostTodoHandoff(key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, w.Joe.Id), null), default));

        Assert.Equal(w.Joe.Id, answer.Assignee!.Id);
        Assert.NotNull(answer.InboxAt);
        Assert.Empty(await w.CommentsAsync(key));
        Assert.Null((await w.RowAsync(key)).GivenCommentId);
        Assert.Equal(w.Mary.Id, (await w.RowAsync(key)).GivenByPersonId);
    }

    [Fact]
    public async Task ToSomebodyOutsideTheList_IsRefused()
    {
        var (w, mary, key) = await WithATodoAsync();
        var outsider = Guid.NewGuid();

        var refusal = Refusal(await mary.Todos.PostTodoHandoff(key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, outsider), null), default));

        Assert.Equal("there is no such person", refusal);
        Assert.Null((await w.RowAsync(key)).AssigneePersonId);
    }

    [Fact]
    public async Task ToAMemberNotOnTheList_IsRefused()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        var refusal = Refusal(await mary.Todos.PostTodoHandoff(todo.Key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, w.Joe.Id), null), default));

        Assert.Equal("a todo is given to a member of its list - that person is not on it", refusal);
    }

    [Fact]
    public async Task ToYourself_IsRefused()
    {
        var (w, mary, key) = await WithATodoAsync();

        var refusal = Refusal(await mary.Todos.PostTodoHandoff(key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, w.Mary.Id), null), default));

        Assert.Contains("yourself", refusal);
        Assert.Null((await w.RowAsync(key)).AssigneePersonId);
    }

    [Fact]
    public async Task ToAKey_IsRefused()
    {
        var (w, mary, key) = await WithATodoAsync();

        var refusal = Refusal(await mary.Todos.PostTodoHandoff(key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Key, w.AKey.Id), null), default));

        Assert.Contains("not to a key", refusal);
    }

    [Fact]
    public async Task OfAClosedTodo_IsConflict()
    {
        var (w, mary, key) = await WithATodoAsync();
        await mary.Todos.PutTodoState(key, new TodoStateRequest("dropped"), default);

        var result = await mary.Todos.PostTodoHandoff(key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, w.Joe.Id), null), default);

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Contains("closed", conflict.Value!.ToString());
        Assert.Null((await w.RowAsync(key)).AssigneePersonId);
    }

    [Fact]
    public async Task AlreadyTheirs_WithANote_WritesOnlyTheNote()
    {
        var (w, mary, key) = await WithATodoAsync();
        await mary.Todos.PostTodoHandoff(key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, w.Joe.Id), null), default);
        var before = await w.RowAsync(key);
        var eventsBefore = (await w.EventsAsync(key)).Count;

        var answer = Value(await mary.Todos.PostTodoHandoff(key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, w.Joe.Id), "still yours"), default));

        Assert.Equal(w.Joe.Id, answer.Assignee!.Id);
        var comment = Assert.Single(await w.CommentsAsync(key));
        Assert.Equal("still yours", comment.Body);

        var events = await w.EventsAsync(key);
        Assert.Equal(eventsBefore + 1, events.Count);
        Assert.Equal(EfHatchIssueEvent.Commented, events[^1].Kind);

        // given is left exactly as the first hand-off set it: nobody gave it a second time.
        var after = await w.RowAsync(key);
        Assert.Equal(before.GivenAt, after.GivenAt);
        Assert.Null(after.GivenCommentId);
    }

    [Fact]
    public async Task AlreadyTheirs_WithNoNote_WritesNothing()
    {
        var (w, mary, key) = await WithATodoAsync();
        await mary.Todos.PostTodoHandoff(key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, w.Joe.Id), null), default);
        var before = await w.RowAsync(key);
        var eventsBefore = (await w.EventsAsync(key)).Count;

        await mary.Todos.PostTodoHandoff(key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, w.Joe.Id), null), default);

        Assert.Equal(eventsBefore, (await w.EventsAsync(key)).Count);
        Assert.Equal(before.UpdatedAt, (await w.RowAsync(key)).UpdatedAt);
        Assert.Empty(await w.CommentsAsync(key));
    }

    [Fact]
    public async Task ABoardIssue_IsNeverTouchedByGiven_EvenWhenAssignedToAnotherPerson()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        await mary.Assignee.PutIssueAssignee(w.BoardIssueKey, new AssigneeRequest(ActorKind.Person, w.Joe.Id), default);

        var row = await w.RowAsync(w.BoardIssueKey);
        Assert.Null(row.GivenByPersonId);
        Assert.Null(row.GivenByApiKeyId);
    }

    // ---- given, after each of the four ways a todo is given, and cleared on taking ----

    [Fact]
    public async Task Given_IsSet_ByTheHandoffRoute()
    {
        var (w, mary, key) = await WithATodoAsync();

        await mary.Todos.PostTodoHandoff(key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, w.Joe.Id), null), default);

        Assert.Equal(w.Mary.Id, (await w.RowAsync(key)).GivenByPersonId);
    }

    [Fact]
    public async Task Given_IsSet_ByThePlainAssigneeRoute_AndClearedOnTaking()
    {
        var (w, mary, key) = await WithATodoAsync();

        await mary.Assignee.PutIssueAssignee(key, new AssigneeRequest(ActorKind.Person, w.Joe.Id), default);
        Assert.Equal(w.Mary.Id, (await w.RowAsync(key)).GivenByPersonId);

        // Mary takes it back for herself: nobody gave it to her, so given is cleared.
        await mary.Assignee.PutIssueAssignee(key, new AssigneeRequest(ActorKind.Person, w.Mary.Id), default);
        Assert.Null((await w.RowAsync(key)).GivenByPersonId);
    }

    [Fact]
    public async Task Given_IsSet_ByTheAssignChangeInTheQueue()
    {
        var (w, mary, key) = await WithATodoAsync();

        var change = new Dictionary<string, object?>
        {
            ["id"] = Guid.NewGuid(), ["kind"] = "assign", ["todo"] = key, ["assignee"] = new { kind = ActorKind.Person, id = w.Joe.Id },
        };
        Assert.Equal("written", Assert.Single(await TodoChangesControllerTests.Send(mary.Changes, change)).Outcome);

        Assert.Equal(w.Mary.Id, (await w.RowAsync(key)).GivenByPersonId);
    }

    [Fact]
    public async Task Given_IsSet_ByTheAssigneeOnANewTodo_AndNotWhenItIsTheCallersOwn()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);

        var toJoe = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, new AssigneeRequest(ActorKind.Person, w.Joe.Id)), default));
        Assert.Equal(w.Mary.Id, (await w.RowAsync(toJoe.Key)).GivenByPersonId);

        var toMary = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mend the gate", null, null, new AssigneeRequest(ActorKind.Person, w.Mary.Id)), default));
        Assert.Null((await w.RowAsync(toMary.Key)).GivenByPersonId);
    }

    [Fact]
    public async Task Given_IsCleared_WhenATodoIsSetToNobodys()
    {
        var (w, mary, key) = await WithATodoAsync();
        await mary.Assignee.PutIssueAssignee(key, new AssigneeRequest(ActorKind.Person, w.Joe.Id), default);

        await mary.Assignee.PutIssueAssignee(key, new AssigneeRequest(null, null), default);

        Assert.Null((await w.RowAsync(key)).GivenByPersonId);
    }

    [Fact]
    public async Task Given_ReadsNull_WhenTheGiverNoLongerResolves()
    {
        var (w, mary, key) = await WithATodoAsync();
        await mary.Todos.PostTodoHandoff(key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Person, w.Joe.Id), null), default);
        w.Deleted.Add(w.Mary.Id);

        var read = Value(await (await w.OpenAsync(w.Joe)).Issues.GetIssue(key, default));

        Assert.Null(read.Given);
    }

    // ---- The queue: handoff ----

    private static object Handoff(
        string todo, Actor to, string? note = null, object? was = null, bool includeWas = false, Guid? id = null, DateTimeOffset? happenedAt = null)
    {
        var change = new Dictionary<string, object?>
        {
            ["id"] = id ?? Guid.NewGuid(), ["kind"] = "handoff", ["todo"] = todo, ["to"] = To(to), ["note"] = note,
            ["happenedAt"] = happenedAt?.ToString("O"),
        };
        if (includeWas) change["was"] = was;
        return change;
    }

    [Fact]
    public async Task TheQueuesHandoff_RunsTheSameRoute()
    {
        var (w, mary, key) = await WithATodoAsync();

        var result = Assert.Single(await TodoChangesControllerTests.Send(mary.Changes, Handoff(key, w.Joe, "a note")));

        Assert.Equal("written", result.Outcome);
        Assert.Equal(w.Joe.Id, (await w.RowAsync(key)).AssigneePersonId);
        Assert.Single(await w.CommentsAsync(key));
    }

    [Fact]
    public async Task AChangeSentTwice_IsWrittenOnce()
    {
        var (w, mary, key) = await WithATodoAsync();
        var change = Handoff(key, w.Joe, "a note");

        var first = Assert.Single(await TodoChangesControllerTests.Send(mary.Changes, change));
        var again = Assert.Single(await TodoChangesControllerTests.Send((await w.OpenAsync(w.Mary)).Changes, change));

        Assert.Equal("written", first.Outcome);
        Assert.Equal("already_written", again.Outcome);
        Assert.Single(await w.CommentsAsync(key));
    }

    [Fact]
    public async Task ATimedHandoff_WritesItsEventsThere()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        var made = TodoTestClock.Now.AddDays(-10);
        await TodoChangesControllerTests.Send(mary.Changes,
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" }, happenedAt = made.ToString("O") });
        const string key = "TODO-1";

        var happened = TodoTestClock.Now.AddHours(-3);
        Assert.Equal("written", Assert.Single(await TodoChangesControllerTests.Send(
            mary.Changes, Handoff(key, w.Joe, "a note", happenedAt: happened))).Outcome);

        var given = (await w.EventsAsync(key)).Last(e => e.Kind == EfHatchIssueEvent.AssigneeChanged);
        Assert.Equal(happened, given.At);
        Assert.Equal(TodoTestClock.Now, given.ArrivedAt);
        var comment = Assert.Single(await w.CommentsAsync(key));
        Assert.Equal(happened, comment.CreatedAt);
    }

    [Fact]
    public async Task AHandoffAfterAMake_NamingItByTheMakesId_LandsOnTheNewTodo()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        var made = Guid.NewGuid();

        var results = await TodoChangesControllerTests.Send(mary.Changes,
            new { id = made, kind = "make", list = "TODO", fields = new { title = "Mend the gate" } },
            Handoff(made.ToString(), w.Joe, "take this"));

        Assert.Equal(["written", "written"], results.Select(r => r.Outcome));
        Assert.Equal("TODO-1", results[1].Key);
        Assert.Equal(w.Joe.Id, (await w.RowAsync("TODO-1")).AssigneePersonId);
    }

    [Fact]
    public async Task AClashOnWhoHasIt_WritesNothing_AndAPickWritesItWhole()
    {
        var (w, mary, key) = await WithATodoAsync();

        // Joe has it when the sender last saw it; somebody else gives it to Mary in the meantime.
        await mary.Assignee.PutIssueAssignee(key, new AssigneeRequest(ActorKind.Person, w.Joe.Id), default);
        await (await w.OpenAsync(w.Joe)).Assignee.PutIssueAssignee(key, new AssigneeRequest(ActorKind.Person, w.Mary.Id), default);

        var handoffId = Guid.NewGuid();
        var clash = Assert.Single(await TodoChangesControllerTests.Send(mary.Changes,
            Handoff(key, w.Admin, "take this", was: new { kind = ActorKind.Person, id = w.Joe.Id }, includeWas: true, id: handoffId)));

        Assert.Equal("clash", clash.Outcome);
        var held = Assert.Single(clash.Held!);
        Assert.Equal("assignee", held.Field);
        Assert.Empty(await w.CommentsAsync(key));
        Assert.Equal(w.Mary.Id, (await w.RowAsync(key)).AssigneePersonId);
        Assert.NotNull((await w.RowAsync(key)).UpdatedAt);

        // Mary keeps her own hand-off: the whole thing is written, note included.
        var pick = Assert.Single(await TodoChangesControllerTests.Send(mary.Changes,
            new { id = Guid.NewGuid(), kind = "pick", change = handoffId, field = "assignee", keep = "mine" }));

        Assert.Equal("written", pick.Outcome);
        Assert.Equal(w.Admin.Id, (await w.RowAsync(key)).AssigneePersonId);
        Assert.Single(await w.CommentsAsync(key), c => c.Body == "take this");
    }

    [Fact]
    public async Task AHandoffWithNoWas_IsNeverChecked()
    {
        var (w, mary, key) = await WithATodoAsync();
        await (await w.OpenAsync(w.Joe)).Assignee.PutIssueAssignee(key, new AssigneeRequest(ActorKind.Person, w.Mary.Id), default);

        var result = Assert.Single(await TodoChangesControllerTests.Send(mary.Changes, Handoff(key, w.Joe, "no was here")));

        Assert.Equal("written", result.Outcome);
        Assert.Equal(w.Joe.Id, (await w.RowAsync(key)).AssigneePersonId);
    }

    // ---- Peck off ----

    [Fact]
    public void TheRoute_WearsRequirePeck()
    {
        var method = typeof(TodosController).GetMethod(nameof(TodosController.PostTodoHandoff))!;
        Assert.True(typeof(TodosController).IsDefined(typeof(RequirePeckAttribute), inherit: true), "TodosController wears [RequirePeck], which every action on it inherits");
        Assert.NotNull(method);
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
