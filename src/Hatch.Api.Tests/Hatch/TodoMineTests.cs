using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A key that was let into a list reads and comments on the todos it has been given, and on nothing else in the list:
/// <c>GET /api/todos/mine</c>, the issue reads for a todo it has, the comment, and the queue that carries it. A todo is
/// the key's while it is assigned to the key and the key still reaches the list, and the moment either stops it is gone.
/// </summary>
/// <remarks>
/// A session here is built by <see cref="TodoWorld.OpenHeldKeyAsync"/>, which fills the held set the way
/// <see cref="ScopeResolutionFilter"/> does on a route that carries <see cref="TakesHeldTodosAttribute"/>. A route
/// without the marker is not asked of such a session: it reads no held set, and the real-host matrix proves it.
/// </remarks>
public class TodoMineTests
{
    private static readonly DateTimeOffset Now = TodoTestClock.Now;

    /// <summary>The TODO list (Mary, Joe), a second list LLL (Mary), and a key of Mary's let into both.</summary>
    private static async Task<(TodoWorld World, EfApiKey Key)> WorldAsync(bool letIn = true)
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        await w.AddListAsync("LLL", w.Mary);

        var key = new EfApiKey { Id = Guid.NewGuid(), Name = "mary-agent", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now, OwnerPersonId = w.Mary.Id };
        w.Keys.Keys.Add(key);

        if (letIn)
        {
            var mary = await w.OpenAsync(w.Mary);
            await mary.Lists.PutAgent("TODO", new ListAgentWriteRequest(key.Id), default);
            await mary.Lists.PutAgent("LLL", new ListAgentWriteRequest(key.Id), default);
        }

        return (w, key);
    }

    /// <summary>A todo written straight into a list. <paramref name="given"/> is when it was handed over: an event, as every assign path writes one.</summary>
    private static async Task<EfHatchIssue> TodoAsync(
        TodoWorld w, string list, int number, Guid? key = null, Guid? person = null, EfHatchStatus? status = null,
        DateTimeOffset? given = null, string? description = null, DateTimeOffset? createdAt = null)
    {
        var project = await w.ProjectAsync(list);
        await using var db = new HatchContext(w.Options);
        var issue = new EfHatchIssue
        {
            ProjectId = project.Id, Number = number, Type = EfHatchIssue.Todo, Title = $"{list} todo {number}", Description = description ?? "",
            StatusId = (status ?? w.Inbox).Id, Rank = 1000 * number, AssigneeApiKeyId = key, AssigneePersonId = person,
            AskedByName = "Joe", AskedByPersonId = w.Joe.Id, SourceKind = "meeting", SourceName = "the staff meeting",
            GivenAt = key is null && person is null ? null : given ?? Now, GivenByPersonId = key is null && person is null ? null : w.Mary.Id,
            DueAt = Now.AddDays(3), ClosedAt = status?.IsTerminal == true ? Now : null,
            CreatedBy = "test", CreatedAt = createdAt ?? Now.AddDays(-1), UpdatedAt = Now,
        };
        db.Issues.Add(issue);
        await db.SaveChangesAsync();

        if (given is { } at && (key is not null || person is not null))
        {
            db.IssueEvents.Add(new EfHatchIssueEvent { IssueId = issue.Id, Actor = "Mary", Kind = EfHatchIssueEvent.AssigneeChanged, At = at });
            await db.SaveChangesAsync();
        }

        return issue;
    }

    private static IReadOnlyList<MineTodoDto> Mine(ActionResult<MineTodosDto> result) =>
        (result.Value ?? throw new Xunit.Sdk.XunitException($"expected the todos, got {result.Result}")).Todos;

    // ---- GET /api/todos/mine ----

    [Fact]
    public async Task AKey_HasItsOpenTodosInEveryListItReaches_TheLongestHeldFirst_AndNothingElseInThem()
    {
        var (w, key) = await WorldAsync();
        await TodoAsync(w, "TODO", 1, key: key.Id, given: Now.AddHours(-3), description: "do the thing\nand more");
        await TodoAsync(w, "TODO", 2, person: w.Joe.Id, given: Now.AddHours(-9));
        await TodoAsync(w, "TODO", 3);
        await TodoAsync(w, "TODO", 4, key: key.Id, status: w.Done, given: Now.AddHours(-8));
        await TodoAsync(w, "TODO", 5, key: key.Id, status: w.Parked, given: Now.AddHours(-7));
        await TodoAsync(w, "LLL", 1, key: key.Id, given: Now.AddHours(-5));
        var asKey = await w.OpenHeldKeyAsync(key);

        var answer = (await asKey.Todos.GetMine(default)).Value!;
        var mine = answer.Todos;

        Assert.True(answer.ReachesAnyList);
        Assert.Equal(["LLL-1", "TODO-1"], mine.Select(t => t.Key));
        var first = mine[1];
        Assert.Equal(("TODO todo 1", "TODO", "TODO"), (first.Title, first.ListKey, first.ListName));
        Assert.Equal("Joe", first.AskedBy?.Name);
        Assert.Equal(w.Joe.Id, first.AskedBy?.PersonId);
        Assert.Equal(("meeting", "the staff meeting"), (first.Source?.Kind, first.Source?.Name));
        Assert.NotNull(first.DueAt);
        Assert.Equal(w.Mary.Name, first.Given?.By.Name);
        Assert.Equal("do the thing\nand more", first.Description);
        Assert.Equal("", mine[0].Description);
    }

    [Fact]
    public async Task AKeyLetIntoNoList_HasNoTodos_EvenOneAssignedToIt_AndSaysItReachesNone()
    {
        var (w, key) = await WorldAsync(letIn: false);
        await TodoAsync(w, "TODO", 1, key: key.Id, given: Now.AddHours(-3));
        var asKey = await w.OpenHeldKeyAsync(key);

        var answer = (await asKey.Todos.GetMine(default)).Value!;

        Assert.Empty(answer.Todos);
        Assert.False(answer.ReachesAnyList);
        Assert.Empty(asKey.Scope.HeldTodos);
    }

    [Fact]
    public async Task AKeyLetIntoAList_WithNothingOpenInIt_ReachesAListAllTheSame()
    {
        var (w, key) = await WorldAsync();

        var answer = (await (await w.OpenHeldKeyAsync(key)).Todos.GetMine(default)).Value!;

        Assert.Empty(answer.Todos);
        Assert.True(answer.ReachesAnyList);
    }

    [Fact]
    public async Task APerson_HasTheTodosAssignedToThem_InEveryListTheyAreIn_AndNoOthers()
    {
        var (w, key) = await WorldAsync();
        await TodoAsync(w, "TODO", 1, person: w.Mary.Id, given: Now.AddHours(-2));
        await TodoAsync(w, "LLL", 1, person: w.Mary.Id, given: Now.AddHours(-4));
        await TodoAsync(w, "TODO", 2, person: w.Joe.Id, given: Now.AddHours(-9));
        await TodoAsync(w, "TODO", 3, key: key.Id, given: Now.AddHours(-9));
        await TodoAsync(w, "LLL", 2, person: w.Joe.Id, given: Now.AddHours(-9));
        var mary = await w.OpenAsync(w.Mary);
        var joe = await w.OpenAsync(w.Joe);

        Assert.Equal(["LLL-1", "TODO-1"], Mine(await mary.Todos.GetMine(default)).Select(t => t.Key));
        // Joe is on TODO and not on LLL, where a todo is assigned to him all the same.
        Assert.Equal(["TODO-2"], Mine(await joe.Todos.GetMine(default)).Select(t => t.Key));
        Assert.Empty(mary.Scope.HeldTodos);
    }

    [Fact]
    public async Task TheOrder_IsWhenTheTodoWasGiven_ElseWhenItWasMade_ThenItsId()
    {
        var (w, key) = await WorldAsync();
        await TodoAsync(w, "TODO", 1, key: key.Id, given: Now.AddHours(-1));
        await TodoAsync(w, "TODO", 2, key: key.Id, given: Now.AddHours(-3));
        // Never given through a route, so no event: it reads as held since it was made.
        var made = await TodoAsync(w, "TODO", 3, key: key.Id, createdAt: Now.AddHours(-2));
        await TodoAsync(w, "TODO", 4, key: key.Id, createdAt: Now.AddHours(-2));
        var asKey = await w.OpenHeldKeyAsync(key);

        Assert.NotNull(made);
        Assert.Equal(["TODO-2", "TODO-3", "TODO-4", "TODO-1"], Mine(await asKey.Todos.GetMine(default)).Select(t => t.Key));
    }

    [Fact]
    public void MineIsPecks_SoItRefusesWhilePeckIsOff()
    {
        // The class wears the attribute, so the action refuses with RequirePeckAttribute.Off; PeckRouteTests turns Peck off over the
        // real host and asks every route under api/todos, this one among them.
        Assert.NotNull(Attribute.GetCustomAttribute(typeof(TodosController), typeof(RequirePeckAttribute)));
        Assert.NotNull(typeof(TodosController).GetMethod(nameof(TodosController.GetMine)));
    }

    // ---- The reads and the comment, for a todo the key has ----

    [Fact]
    public async Task AKey_ReadsATodoItHas_AsAMemberDoes_InAnyState()
    {
        var (w, key) = await WorldAsync();
        await TodoAsync(w, "TODO", 1, key: key.Id, given: Now.AddHours(-3));
        await TodoAsync(w, "TODO", 2, key: key.Id, status: w.Done, given: Now.AddHours(-3));
        var asKey = await w.OpenHeldKeyAsync(key);

        foreach (var todo in new[] { "TODO-1", "TODO-2" })
        {
            var issue = Assert.IsType<IssueDto>((await asKey.Issues.GetIssue(todo, default)).Value);
            Assert.Equal(todo, issue.Key);
            Assert.Equal("key", issue.Assignee?.Kind);
            Assert.NotNull((await asKey.Thread.GetComments(todo, default)).Value);
            Assert.NotNull((await asKey.Thread.GetEvents(todo, default)).Value);
        }
    }

    [Fact]
    public async Task AKeysComment_IsWrittenAsAnyKeysIs_AndTheOtherKindsAreRefused()
    {
        var (w, key) = await WorldAsync();
        await TodoAsync(w, "TODO", 1, key: key.Id, given: Now.AddHours(-3));
        var asKey = await w.OpenHeldKeyAsync(key);

        var written = Assert.IsType<CommentDto>((await asKey.Thread.AddComment("TODO-1", new CommentCreateRequest("  drafted it "), default)).Value);

        Assert.Equal("drafted it", written.Body);
        Assert.Equal(key.Name, written.Author);
        Assert.Equal(ActorKind.Key, written.AuthorKind);
        Assert.Single(await w.CommentsAsync("TODO-1"));

        foreach (var kind in new[] { EfHatchComment.Question, EfHatchComment.Answer, EfHatchComment.Message })
        {
            var refused = await asKey.Thread.AddComment("TODO-1", new CommentCreateRequest("a body", kind), default);
            Assert.IsType<BadRequestObjectResult>(refused.Result);
        }

        Assert.Single(await w.CommentsAsync("TODO-1"));
    }

    [Fact]
    public async Task AKey_ReadsTheFilesATodoItHasLinks_AndNoOtherOfTheList()
    {
        var (w, key) = await WorldAsync();
        var linked = await w.AttachAsync("TODO");
        var other = await w.AttachAsync("TODO");
        await TodoAsync(w, "TODO", 1, key: key.Id, given: Now.AddHours(-3), description: $"see ![x](/api/images/{linked})");
        var asKey = await w.OpenHeldKeyAsync(key);
        asKey.Images.ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() };
        asKey.Attachments.ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() };

        Assert.IsType<FileContentResult>(await asKey.Images.GetImage(linked, default));
        Assert.IsType<FileContentResult>(await asKey.Attachments.GetAttachment(linked, default));
        Assert.IsType<NotFoundResult>(await asKey.Images.GetImage(other, default));
        Assert.IsType<NotFoundResult>(await asKey.Attachments.GetAttachment(other, default));
    }

    [Fact]
    public async Task EveryOtherTodoInTheList_IsA404ToTheKey_OnEveryRead()
    {
        var (w, key) = await WorldAsync();
        await TodoAsync(w, "TODO", 1, key: key.Id, given: Now.AddHours(-3));
        await TodoAsync(w, "TODO", 2, person: w.Joe.Id, given: Now.AddHours(-3));
        await TodoAsync(w, "TODO", 3);
        var asKey = await w.OpenHeldKeyAsync(key);

        foreach (var other in new[] { "TODO-2", "TODO-3" })
        {
            Assert.IsType<NotFoundResult>((await asKey.Issues.GetIssue(other, default)).Result);
            Assert.IsType<NotFoundResult>((await asKey.Thread.GetComments(other, default)).Result);
            Assert.IsType<NotFoundResult>((await asKey.Thread.AddComment(other, new CommentCreateRequest("hello"), default)).Result);
            Assert.IsType<NotFoundResult>((await asKey.Thread.GetEvents(other, default)).Result);
        }

        Assert.Empty(await w.CommentsAsync("TODO-2"));
        Assert.Empty(await w.CommentsAsync("TODO-3"));
    }

    [Fact]
    public async Task AKeyThatWasLetIn_ReadsNoListAndNoOtherWrite_WhichStayA404()
    {
        var (w, key) = await WorldAsync();
        await TodoAsync(w, "TODO", 1, key: key.Id, given: Now.AddHours(-3));

        // No held set: a route without the marker is never given one, so the list and every other write answer as before.
        var asKey = await w.OpenKeyAsync();

        Assert.Empty(asKey.Scope.HeldTodos);
        Assert.IsType<NotFoundResult>((await asKey.Lists.GetList("TODO", default)).Result);
        Assert.IsType<NotFoundResult>(await asKey.Lists.GetListFull("TODO", default));
        Assert.IsType<NotFoundResult>((await asKey.Todos.PutTodoState("TODO-1", new TodoStateRequest("done"), default)).Result);
        Assert.IsType<NotFoundResult>((await asKey.Todos.PutTodoInbox("TODO-1", default)).Result);
        Assert.IsType<NotFoundResult>((await asKey.Todos.PutTodoPlace("TODO-1", new TodoPlaceRequest(null, null), default)).Result);
    }

    // ---- The moment it stops being the key's ----

    public enum Ending { TakenBack, Revoked, OwnerChanged, MemberRemoved, AgentRemoved }

    [Theory]
    [InlineData(Ending.TakenBack)]
    [InlineData(Ending.Revoked)]
    [InlineData(Ending.OwnerChanged)]
    [InlineData(Ending.MemberRemoved)]
    [InlineData(Ending.AgentRemoved)]
    public async Task ATodoIsTheKeys_OnlyWhileTheyBothHold_AndThenItIs404(Ending ending)
    {
        var (w, key) = await WorldAsync();
        await TodoAsync(w, "TODO", 1, key: key.Id, given: Now.AddHours(-3));
        var before = await w.OpenHeldKeyAsync(key);
        Assert.IsType<IssueDto>((await before.Issues.GetIssue("TODO-1", default)).Value);
        Assert.Equal(["TODO-1"], Mine(await before.Todos.GetMine(default)).Select(t => t.Key));

        switch (ending)
        {
            case Ending.TakenBack:
                await w.EditRowAsync("TODO-1", i => { i.AssigneeApiKeyId = null; i.AssigneePersonId = w.Mary.Id; });
                break;
            case Ending.Revoked:
                key.RevokedAt = Now.AddMinutes(-1);
                break;
            case Ending.OwnerChanged:
                key.OwnerPersonId = w.Joe.Id;
                break;
            case Ending.MemberRemoved:
                {
                    var project = await w.ProjectAsync("TODO");
                    await using var db = new HatchContext(w.Options);
                    db.ProjectMembers.Remove(await db.ProjectMembers.IgnoreQueryFilters().SingleAsync(m => m.ProjectId == project.Id && m.PersonId == w.Mary.Id));
                    await db.SaveChangesAsync();
                    break;
                }
            case Ending.AgentRemoved:
                {
                    var project = await w.ProjectAsync("TODO");
                    await using var db = new HatchContext(w.Options);
                    db.ListAgents.Remove(await db.ListAgents.IgnoreQueryFilters().SingleAsync(a => a.ProjectId == project.Id && a.ApiKeyId == key.Id));
                    await db.SaveChangesAsync();
                    break;
                }
        }

        // The next request asks again, so nothing was written to make it stop.
        var after = await w.OpenHeldKeyAsync(key);

        Assert.Empty(after.Scope.HeldTodos);
        Assert.IsType<NotFoundResult>((await after.Issues.GetIssue("TODO-1", default)).Result);
        Assert.IsType<NotFoundResult>((await after.Thread.GetComments("TODO-1", default)).Result);
        Assert.IsType<NotFoundResult>((await after.Thread.AddComment("TODO-1", new CommentCreateRequest("late"), default)).Result);
        Assert.IsType<NotFoundResult>((await after.Thread.GetEvents("TODO-1", default)).Result);
        Assert.Empty(Mine(await after.Todos.GetMine(default)));
    }

    // ---- The queue of changes ----

    [Fact]
    public async Task InTheQueue_AKeyMaySendACommentOnATodoItHas_AndNothingElse()
    {
        var (w, key) = await WorldAsync();
        await TodoAsync(w, "TODO", 1, key: key.Id, given: Now.AddHours(-3));
        await TodoAsync(w, "TODO", 2, person: w.Joe.Id, given: Now.AddHours(-3));
        var asKey = await w.OpenHeldKeyAsync(key);
        var change = () => Guid.NewGuid();

        var results = await TodoChangesControllerTests.Send(
            asKey.Changes,
            new { id = change(), kind = "comment", todo = "TODO-1", body = "on it" },
            new { id = change(), kind = "comment", todo = "TODO-2", body = "not mine" },
            new { id = change(), kind = "state", todo = "TODO-1", state = "done" },
            new { id = change(), kind = "edit", todo = "TODO-1", title = "renamed" },
            new { id = change(), kind = "make", list = "TODO", title = "a new one" },
            new { id = change(), kind = "nonsense", todo = "TODO-1" });

        Assert.Equal("written", results[0].Outcome);
        Assert.Equal("TODO-1", results[0].Key);
        Assert.Equal("refused", results[1].Outcome);
        string[] sentences = [TodoKeyRefusals.For(TodoKeyRefusals.State), TodoKeyRefusals.For(TodoKeyRefusals.Edit), TodoChangeQueue.KeyMayOnlyComment];
        foreach (var (refused, sentence) in results.Skip(2).Take(3).Zip(sentences))
        {
            Assert.Equal("refused", refused.Outcome);
            Assert.Equal(sentence, refused.Reason);
        }

        // A kind that does not exist is answered as it is for anybody.
        Assert.Equal("refused", results[5].Outcome);
        Assert.StartsWith("there is no kind of change called", results[5].Reason);
        Assert.Equal("on it", Assert.Single(await w.CommentsAsync("TODO-1")).Body);
        Assert.Empty(await w.CommentsAsync("TODO-2"));
        Assert.Equal("TODO todo 1", (await w.RowAsync("TODO-1")).Title);
        Assert.Equal(w.Inbox.Id, (await w.RowAsync("TODO-1")).StatusId);
        Assert.Equal(2, await w.CountIssuesAsync("TODO"));
    }
}
