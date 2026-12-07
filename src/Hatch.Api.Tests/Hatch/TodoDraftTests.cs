using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A key posts what it wrote as a draft on a todo it has, and the todo goes back to the person the key belongs to, at the top of
/// their inbox. Posting the draft is the hand-back: the key no longer has the todo, a plain note hands nothing back, and a todo
/// closed meanwhile goes back closed.
/// </summary>
public class TodoDraftTests
{
    private static readonly DateTimeOffset Now = TodoTestClock.Now;

    private sealed record World(TodoWorld W, EfApiKey Key, string Todo);

    /// <summary>A list with Mary and Joe, Mary's agent let in, and a todo Mary has given it - taken out of the inbox, so a hand-back shows.</summary>
    private static async Task<World> NewAsync()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var key = NewKey(w, "mary-agent", w.Mary.Id);
        var mary = await w.OpenAsync(w.Mary);
        Assert.NotNull((await mary.Lists.PutAgent("TODO", new ListAgentWriteRequest(key.Id), default)).Value);

        var todo = Assert.IsType<IssueDto>(Assert.IsType<CreatedResult>(
            (await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Reply to the vendor", null, null, null), default)).Result).Value);
        Assert.NotNull((await mary.Todos.PostTodoHandoff(todo.Key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Key, key.Id), "draft a reply"), default)).Value);
        await w.PlaceAllAsync(todo.Key);
        return new World(w, key, todo.Key);
    }

    private static EfApiKey NewKey(TodoWorld w, string name, Guid? owner)
    {
        var key = new EfApiKey { Id = Guid.NewGuid(), Name = name, Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now, OwnerPersonId = owner };
        w.Keys.Keys.Add(key);
        return key;
    }

    private static CommentCreateRequest Draft(string body = "Hi - here is a reply.") => new(body, EfHatchComment.Draft);

    private static string Refusal<T>(ActionResult<T> result) => Assert.IsType<BadRequestObjectResult>(result.Result).Value!.ToString()!;

    [Fact]
    public async Task ADraftByTheKeyThatHasTheTodo_IsPosted_AndTheTodoGoesBackToTheKeysOwner()
    {
        var x = await NewAsync();
        var asKey = await x.W.OpenHeldKeyAsync(x.Key);

        var posted = Assert.IsType<CommentDto>((await asKey.Thread.AddComment(x.Todo, Draft("  the reply  "), default)).Value);

        Assert.Equal(EfHatchComment.Draft, posted.Kind);
        Assert.Equal("the reply", posted.Body);
        Assert.Equal(ActorKind.Key, posted.AuthorKind);

        var row = await x.W.RowAsync(x.Todo);
        Assert.Equal(x.W.Mary.Id, row.AssigneePersonId);
        Assert.Null(row.AssigneeApiKeyId);
        Assert.Equal(Now, row.InboxAt);
        Assert.Equal(x.Key.Id, row.GivenByApiKeyId);
        Assert.Null(row.GivenByPersonId);
        Assert.Equal(Now, row.GivenAt);
        Assert.Equal(posted.Id, row.GivenCommentId);
    }

    [Fact]
    public async Task APostedDraft_WritesDrafted_AssigneeChanged_AndInboxChanged_AtOneTime_AndNothingElse()
    {
        var x = await NewAsync();
        var before = (await x.W.EventsAsync(x.Todo)).Count;
        var asKey = await x.W.OpenHeldKeyAsync(x.Key);

        await asKey.Thread.AddComment(x.Todo, Draft(), default);

        var written = (await x.W.EventsAsync(x.Todo)).Skip(before).ToList();
        Assert.Equal(
            new[] { EfHatchIssueEvent.AssigneeChanged, EfHatchIssueEvent.Drafted, EfHatchIssueEvent.InboxChanged }.Order(),
            written.Select(e => e.Kind).Order());
        Assert.Single(written.Select(e => e.At).Distinct());
        Assert.Equal(Now, written[0].At);
        Assert.All(written, e => Assert.Equal("mary-agent", e.Actor));
    }

    [Fact]
    public async Task ADraft_SendsNothingToChat()
    {
        var x = await NewAsync();
        var before = await x.W.ChatMessagesAsync();
        var asKey = await x.W.OpenHeldKeyAsync(x.Key);

        await asKey.Thread.AddComment(x.Todo, Draft(), default);

        Assert.Equal(before, await x.W.ChatMessagesAsync());
    }

    [Fact]
    public async Task OnceTheDraftIsPosted_TheKeyNoLongerHasTheTodo()
    {
        var x = await NewAsync();
        var asKey = await x.W.OpenHeldKeyAsync(x.Key);
        Assert.NotNull((await asKey.Thread.AddComment(x.Todo, Draft(), default)).Value);

        var later = await x.W.OpenHeldKeyAsync(x.Key);

        Assert.Empty(later.Scope.HeldTodos);
        Assert.IsType<NotFoundResult>((await later.Thread.GetComments(x.Todo, default)).Result);
        Assert.IsType<NotFoundResult>((await later.Thread.AddComment(x.Todo, Draft(), default)).Result);
    }

    [Fact]
    public async Task APersonReadsTheDraft_AsADraft_InTheThreadAndInTheListsFullRead()
    {
        var x = await NewAsync();
        var asKey = await x.W.OpenHeldKeyAsync(x.Key);
        await asKey.Thread.AddComment(x.Todo, Draft("the reply"), default);
        var mary = await x.W.OpenAsync(x.W.Mary);

        var thread = (await mary.Thread.GetComments(x.Todo, default)).Value!;
        Assert.Equal(EfHatchComment.Draft, thread.Single(c => c.Body == "the reply").Kind);

        var full = Assert.IsType<ListFullDto>(Assert.IsType<OkObjectResult>(await mary.Lists.GetListFull("TODO", default)).Value);
        var card = full.Open.Concat(full.Closed).Single(t => t.Key == x.Todo);
        Assert.Equal(EfHatchComment.Draft, card.Comments.Single(c => c.Body == "the reply").Kind);
    }

    [Fact]
    public async Task APlainCommentByTheKey_HandsNothingBack_AndTheKeyMayPostOneDraftAtTheEnd()
    {
        var x = await NewAsync();
        var asKey = await x.W.OpenHeldKeyAsync(x.Key);
        var before = await x.W.RowAsync(x.Todo);

        Assert.NotNull((await asKey.Thread.AddComment(x.Todo, new CommentCreateRequest("looking into it"), default)).Value);
        Assert.NotNull((await asKey.Thread.AddComment(x.Todo, new CommentCreateRequest("still looking"), default)).Value);

        var row = await x.W.RowAsync(x.Todo);
        Assert.Equal(x.Key.Id, row.AssigneeApiKeyId);
        Assert.Null(row.AssigneePersonId);
        Assert.Null(row.InboxAt);
        Assert.Equal(before.GivenAt, row.GivenAt);
        Assert.Equal(before.GivenByPersonId, row.GivenByPersonId);
        Assert.Null(row.GivenByApiKeyId);
        Assert.DoesNotContain(await x.W.EventsAsync(x.Todo), e => e.Kind == EfHatchIssueEvent.Drafted);

        Assert.NotNull((await asKey.Thread.AddComment(x.Todo, Draft(), default)).Value);
        Assert.Equal(x.W.Mary.Id, (await x.W.RowAsync(x.Todo)).AssigneePersonId);
        Assert.Single((await x.W.CommentsAsync(x.Todo)).Where(c => c.Kind == EfHatchComment.Draft));
    }

    [Fact]
    public async Task ADraftByAKeyThatDoesNotHaveTheTodo_IsNotFound_AndWritesNothing()
    {
        var x = await NewAsync();
        var other = NewKey(x.W, "joe-agent", x.W.Joe.Id);
        await (await x.W.OpenAsync(x.W.Joe)).Lists.PutAgent("TODO", new ListAgentWriteRequest(other.Id), default);
        var asOther = await x.W.OpenHeldKeyAsync(other);

        Assert.IsType<NotFoundResult>((await asOther.Thread.AddComment(x.Todo, Draft(), default)).Result);

        var row = await x.W.RowAsync(x.Todo);
        Assert.Equal(x.Key.Id, row.AssigneeApiKeyId);
        Assert.DoesNotContain(await x.W.CommentsAsync(x.Todo), c => c.Kind == EfHatchComment.Draft);
    }

    [Fact]
    public async Task ADraftByAPerson_IsRefused_WithASayingAPersonWritesAComment()
    {
        var x = await NewAsync();
        var mary = await x.W.OpenAsync(x.W.Mary);

        var refusal = Refusal(await mary.Thread.AddComment(x.Todo, Draft(), default));

        Assert.Contains("a draft is an agent's", refusal);
        Assert.Contains("a person writes a comment", refusal);
        var row = await x.W.RowAsync(x.Todo);
        Assert.Equal(x.Key.Id, row.AssigneeApiKeyId);
        Assert.DoesNotContain(await x.W.CommentsAsync(x.Todo), c => c.Kind == EfHatchComment.Draft);
    }

    [Fact]
    public async Task ADraftOnABoardIssue_IsRefused()
    {
        var x = await NewAsync();
        var asKey = await x.W.OpenHeldKeyAsync(x.Key);

        var refusal = Refusal(await asKey.Thread.AddComment(x.W.BoardIssueKey, Draft(), default));

        Assert.Contains("todo", refusal);
        Assert.Empty(await x.W.CommentsAsync(x.W.BoardIssueKey));
    }

    [Fact]
    public async Task ADraftOnATodoClosedMeanwhile_IsKept_AndTheTodoGoesBackToItsPersonStillClosedAndOutOfTheInbox()
    {
        var x = await NewAsync();
        await x.W.CloseAsync(x.Todo);
        var before = (await x.W.EventsAsync(x.Todo)).Count;
        var asKey = await x.W.OpenHeldKeyAsync(x.Key);

        var posted = Assert.IsType<CommentDto>((await asKey.Thread.AddComment(x.Todo, Draft("too late?"), default)).Value);

        var row = await x.W.RowAsync(x.Todo);
        Assert.Equal(x.W.Mary.Id, row.AssigneePersonId);
        Assert.Null(row.AssigneeApiKeyId);
        Assert.Null(row.InboxAt);
        Assert.Equal(x.W.Done.Id, row.StatusId);
        Assert.Equal(x.Key.Id, row.GivenByApiKeyId);
        Assert.Equal(posted.Id, row.GivenCommentId);
        Assert.Contains(await x.W.CommentsAsync(x.Todo), c => c.Kind == EfHatchComment.Draft && c.Body == "too late?");

        var written = (await x.W.EventsAsync(x.Todo)).Skip(before).Select(e => e.Kind).Order().ToList();
        Assert.Equal(new[] { EfHatchIssueEvent.AssigneeChanged, EfHatchIssueEvent.Drafted }.Order(), written);
    }

    [Fact]
    public async Task ADraftNeedsWords_AndIsAsLongAsACommentMayBe()
    {
        var x = await NewAsync();
        var asKey = await x.W.OpenHeldKeyAsync(x.Key);

        Assert.Contains("something in it", Refusal(await asKey.Thread.AddComment(x.Todo, Draft("   "), default)));
        Assert.Contains("at most", Refusal(await asKey.Thread.AddComment(x.Todo, Draft(new string('x', EfHatchComment.MaxBodyLength + 1)), default)));
        Assert.NotNull((await asKey.Thread.AddComment(x.Todo, Draft(new string('x', EfHatchComment.MaxBodyLength)), default)).Value);
    }

    [Fact]
    public async Task ADraftThatNamesWhoAskedOrAQuestion_IsRefused_AsAnyOtherCommentIs()
    {
        var x = await NewAsync();
        var asKey = await x.W.OpenHeldKeyAsync(x.Key);

        Assert.Contains("askedBy", Refusal(await asKey.Thread.AddComment(x.Todo, Draft() with { Meeting = "Staff" }, default)));
        Assert.Contains("answers a question", Refusal(await asKey.Thread.AddComment(x.Todo, Draft() with { AnswersId = 1 }, default)));
        Assert.Equal(x.Key.Id, (await x.W.RowAsync(x.Todo)).AssigneeApiKeyId);
    }

    [Fact]
    public async Task AKeyWithNoOwnerLeft_WritesNothing_AndKeepsTheTodo()
    {
        var x = await NewAsync();
        x.Key.OwnerPersonId = null;
        var asKey = await x.W.OpenHeldKeyAsync(x.Key);

        // A key with no owner reaches nothing, so it has no todo to draft on; either way nothing is written.
        var answer = await asKey.Thread.AddComment(x.Todo, Draft(), default);
        Assert.True(answer.Result is NotFoundResult or BadRequestObjectResult);

        Assert.Equal(x.Key.Id, (await x.W.RowAsync(x.Todo)).AssigneeApiKeyId);
        Assert.DoesNotContain(await x.W.CommentsAsync(x.Todo), c => c.Kind == EfHatchComment.Draft);
    }

    [Fact]
    public async Task TheUnknownKindSentence_NamesDraft()
    {
        var x = await NewAsync();
        var mary = await x.W.OpenAsync(x.W.Mary);

        Assert.Contains("\"draft\"", Refusal(await mary.Thread.AddComment(x.Todo, new CommentCreateRequest("hi", "nonsense"), default)));
    }

    [Fact]
    public async Task ADraftSentThroughTheQueue_IsRefused_ForAKeyAndAPerson()
    {
        var x = await NewAsync();
        var asKey = await x.W.OpenHeldKeyAsync(x.Key);
        var mary = await x.W.OpenAsync(x.W.Mary);

        foreach (var session in new[] { asKey, mary })
        {
            var results = await TodoChangesControllerTests.Send(
                session.Changes,
                new { id = Guid.NewGuid(), kind = "draft", todo = x.Todo, body = "a reply" },
                new { id = Guid.NewGuid(), kind = "comment", todo = x.Todo, body = "a reply", draft = true },
                new { id = Guid.NewGuid(), kind = "comment", todo = x.Todo, body = "a reply", commentKind = "draft" });

            Assert.All(results, r => Assert.Equal("refused", r.Outcome));
        }

        Assert.DoesNotContain(await x.W.CommentsAsync(x.Todo), c => c.Kind == EfHatchComment.Draft || c.Body == "a reply");
        Assert.Equal(x.Key.Id, (await x.W.RowAsync(x.Todo)).AssigneeApiKeyId);
    }
}
