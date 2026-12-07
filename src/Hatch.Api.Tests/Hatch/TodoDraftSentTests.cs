using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A person says a draft on a todo was sent: the route and the <c>sent</c> change that runs the same code. It records who and when,
/// writes once however many say it, leaves the todo as it was, and sends nothing.
/// </summary>
public class TodoDraftSentTests
{
    private static readonly DateTimeOffset Now = TodoTestClock.Now;

    private sealed record World(TodoWorld W, EfApiKey Key, string Todo, long Draft);

    /// <summary>A list with Mary and Joe, Mary's agent let in, and a todo it has drafted a reply on, handed back to Mary.</summary>
    private static async Task<World> NewAsync()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var key = new EfApiKey { Id = Guid.NewGuid(), Name = "mary-agent", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now, OwnerPersonId = w.Mary.Id };
        w.Keys.Keys.Add(key);
        var mary = await w.OpenAsync(w.Mary);
        Assert.NotNull((await mary.Lists.PutAgent("TODO", new ListAgentWriteRequest(key.Id), default)).Value);

        var todo = Assert.IsType<IssueDto>(Assert.IsType<CreatedResult>(
            (await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Reply to the vendor", null, null, null), default)).Result).Value);
        Assert.NotNull((await mary.Todos.PostTodoHandoff(todo.Key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Key, key.Id), "draft a reply"), default)).Value);
        await w.PlaceAllAsync(todo.Key);

        var asKey = await w.OpenHeldKeyAsync(key);
        var draft = Assert.IsType<CommentDto>((await asKey.Thread.AddComment(todo.Key, new CommentCreateRequest("Hi - here is a reply.", EfHatchComment.Draft), default)).Value);
        return new World(w, key, todo.Key, draft.Id);
    }

    private static CommentDto Ok(ActionResult<CommentDto> result) =>
        result.Value ?? throw new Xunit.Sdk.XunitException($"expected the comment, got {result.Result}");

    private static string Said(ActionResult<CommentDto> result)
    {
        var answer = Assert.IsType<BadRequestObjectResult>(result.Result);
        return answer.Value!.ToString()!;
    }

    private static async Task<List<EfHatchIssueEvent>> SentEventsAsync(TodoWorld w, string key) =>
        (await w.EventsAsync(key)).Where(e => e.Kind == EfHatchIssueEvent.DraftSent).ToList();

    private static async Task<EfHatchComment> CommentAsync(TodoWorld w, long id)
    {
        await using var db = new HatchContext(w.Options);
        return await db.Comments.IgnoreQueryFilters().AsNoTracking().SingleAsync(c => c.Id == id);
    }

    private static Task<IReadOnlyList<TodoChangeResult>> Send(TodoSession s, params object[] changes) => TodoChangesControllerTests.Send(s.Changes, changes);

    private static object Sent(string todo, long comment, object? happenedAt = null) => new Dictionary<string, object?>
    {
        ["id"] = Guid.NewGuid(), ["kind"] = "sent", ["todo"] = todo, ["comment"] = comment, ["happenedAt"] = happenedAt,
    };

    // ---- The route ----

    [Fact]
    public async Task APersonOnTheList_MarksTheDraftSent_AndTheDraftSaysWhenAndBy()
    {
        var x = await NewAsync();
        var mary = await x.W.OpenAsync(x.W.Mary);
        mary.Time.Advance(TimeSpan.FromHours(3));

        var marked = Ok(await mary.Thread.PutCommentSent(x.Todo, x.Draft, default));

        Assert.Equal(x.Draft, marked.Id);
        Assert.Equal(EfHatchComment.Draft, marked.Kind);
        Assert.Equal(Now.AddHours(3), marked.SentAt);
        Assert.Equal("Mary", marked.SentBy);

        var row = await CommentAsync(x.W, x.Draft);
        Assert.Equal(Now.AddHours(3), row.SentAt);
        Assert.Equal("Mary", row.SentBy);
    }

    [Fact]
    public async Task MarkingADraft_WritesOneEventNamingIt_AndLeavesTheTodoAsItWas()
    {
        var x = await NewAsync();
        var before = await x.W.RowAsync(x.Todo);
        var eventsBefore = (await x.W.EventsAsync(x.Todo)).Count;
        var mary = await x.W.OpenAsync(x.W.Mary);

        Ok(await mary.Thread.PutCommentSent(x.Todo, x.Draft, default));

        var written = (await x.W.EventsAsync(x.Todo)).Count - eventsBefore;
        Assert.Equal(1, written);
        var sent = Assert.Single(await SentEventsAsync(x.W, x.Todo));
        Assert.Equal("Mary", sent.Actor);
        Assert.Equal(Now, sent.At);
        using var payload = JsonDocument.Parse(sent.Payload!);
        Assert.Equal(x.Draft, payload.RootElement.GetProperty("commentId").GetInt64());

        // Still open, still Mary's, in the same column and the same place in her inbox.
        var after = await x.W.RowAsync(x.Todo);
        Assert.Equal(before.StatusId, after.StatusId);
        Assert.Equal(before.AssigneePersonId, after.AssigneePersonId);
        Assert.Equal(before.InboxAt, after.InboxAt);
        Assert.Equal(before.ClosedAt, after.ClosedAt);
    }

    [Fact]
    public async Task SaidTwice_OrByTwoPeople_ItIsWrittenOnce_AndTheFirstStands()
    {
        var x = await NewAsync();
        var mary = await x.W.OpenAsync(x.W.Mary);
        var joe = await x.W.OpenAsync(x.W.Joe);

        var first = Ok(await mary.Thread.PutCommentSent(x.Todo, x.Draft, default));
        mary.Time.Advance(TimeSpan.FromHours(1));
        var again = Ok(await mary.Thread.PutCommentSent(x.Todo, x.Draft, default));
        joe.Time.Advance(TimeSpan.FromHours(2));
        var other = Ok(await joe.Thread.PutCommentSent(x.Todo, x.Draft, default));

        Assert.All(new[] { again, other }, c =>
        {
            Assert.Equal(first.SentAt, c.SentAt);
            Assert.Equal("Mary", c.SentBy);
        });
        Assert.Single(await SentEventsAsync(x.W, x.Todo));
    }

    [Fact]
    public async Task AMarkedDraft_OfAClosedTodo_IsStillMarked_AndTheTodoStaysClosed()
    {
        var x = await NewAsync();
        var mary = await x.W.OpenAsync(x.W.Mary);
        Assert.NotNull((await mary.Todos.PutTodoState(x.Todo, new TodoStateRequest("done"), default)).Value);

        Ok(await mary.Thread.PutCommentSent(x.Todo, x.Draft, default));

        var row = await x.W.RowAsync(x.Todo);
        Assert.NotNull(row.ClosedAt);
    }

    // ---- What is refused ----

    [Fact]
    public async Task OnlyADraftCanBeMarked_NotAPlainComment_ARepeatAsk_OrAnythingOnAnotherTodo()
    {
        var x = await NewAsync();
        var mary = await x.W.OpenAsync(x.W.Mary);
        var note = Ok(await mary.Thread.AddComment(x.Todo, new CommentCreateRequest("a plain note"), default));
        var repeat = Ok(await mary.Thread.AddComment(x.Todo, new CommentCreateRequest("again", EfHatchComment.Repeat), default));

        var other = Assert.IsType<IssueDto>(Assert.IsType<CreatedResult>(
            (await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Another", null, null, null), default)).Result).Value);

        foreach (var (todo, comment) in new[] { (x.Todo, note.Id), (x.Todo, repeat.Id), (other.Key, x.Draft), (x.Todo, 9999L) })
        {
            Assert.Equal("only a draft can be marked sent", Said(await mary.Thread.PutCommentSent(todo, comment, default)));
        }

        Assert.Empty(await SentEventsAsync(x.W, x.Todo));
        Assert.Empty(await SentEventsAsync(x.W, other.Key));
        Assert.Null((await CommentAsync(x.W, x.Draft)).SentAt);
        Assert.Null((await CommentAsync(x.W, note.Id)).SentAt);
    }

    [Fact]
    public async Task AKey_CannotMarkADraftSent_AndASentChangeFromOneIsRefused()
    {
        var x = await NewAsync();
        var asKey = await x.W.OpenKeyAsync();

        // A key that does not hold the todo cannot see it, so the route finds nothing - the filter that refuses a key that does hold
        // one is audited in TodoKeyRefusalTests.
        Assert.IsType<NotFoundResult>((await asKey.Thread.PutCommentSent(x.Todo, x.Draft, default)).Result);
        Assert.Empty(await SentEventsAsync(x.W, x.Todo));
        Assert.Null((await CommentAsync(x.W, x.Draft)).SentAt);
    }

    [Fact]
    public async Task APersonNotOnTheList_CannotMarkIt()
    {
        var x = await NewAsync();
        var outsider = x.W.Open(x.W.Admin);

        // The list is hidden from someone outside it, so the todo is not found: they learn nothing, and nothing is written.
        Assert.IsType<NotFoundResult>((await outsider.Thread.PutCommentSent(x.Todo, x.Draft, default)).Result);
        Assert.Empty(await SentEventsAsync(x.W, x.Todo));
    }

    [Fact]
    public async Task ATodoThatIsNotThere_AndABoardIssue_AreNotFound()
    {
        var x = await NewAsync();
        var mary = await x.W.OpenAsync(x.W.Mary);

        Assert.IsType<NotFoundResult>((await mary.Thread.PutCommentSent("TODO-99", x.Draft, default)).Result);
        Assert.IsType<NotFoundResult>((await mary.Thread.PutCommentSent("AER-1", x.Draft, default)).Result);
        Assert.IsType<NotFoundResult>((await mary.Thread.PutCommentSent("not a key", x.Draft, default)).Result);
    }

    // ---- What every read says ----

    [Fact]
    public async Task EveryRead_CarriesWhenAndBy_OrNothing()
    {
        var x = await NewAsync();
        var mary = await x.W.OpenAsync(x.W.Mary);

        var unmarked = (await mary.Thread.GetComments(x.Todo, default)).Value!.Single(c => c.Id == x.Draft);
        Assert.Null(unmarked.SentAt);
        Assert.Null(unmarked.SentBy);

        mary.Time.Advance(TimeSpan.FromHours(1));
        Ok(await mary.Thread.PutCommentSent(x.Todo, x.Draft, default));

        var thread = (await mary.Thread.GetComments(x.Todo, default)).Value!.Single(c => c.Id == x.Draft);
        Assert.Equal((Now.AddHours(1), "Mary"), (thread.SentAt, thread.SentBy));

        var full = Assert.IsType<ListFullDto>(Assert.IsType<OkObjectResult>(await mary.Lists.GetListFull("TODO", default)).Value);
        var card = full.Open.Concat(full.Closed).Single(t => t.Key == x.Todo);
        var inFull = card.Comments.Single(c => c.Id == x.Draft);
        Assert.Equal((Now.AddHours(1), "Mary"), (inFull.SentAt, inFull.SentBy));

        var plain = card.Comments.Where(c => c.Id != x.Draft);
        Assert.All(plain, c => Assert.Null(c.SentAt));
    }

    // ---- The queue ----

    [Fact]
    public async Task ASentChange_WritesWhatTheRouteDoes_AndAnswersWritten()
    {
        var a = await NewAsync();
        var b = await NewAsync();
        var viaRoute = await a.W.OpenAsync(a.W.Mary);
        var viaQueue = await b.W.OpenAsync(b.W.Mary);

        Ok(await viaRoute.Thread.PutCommentSent(a.Todo, a.Draft, default));
        var result = Assert.Single(await Send(viaQueue, Sent("todo-1", b.Draft)));

        Assert.Equal("written", result.Outcome);
        Assert.Equal("TODO-1", result.Key);
        var viaRouteRow = await CommentAsync(a.W, a.Draft);
        var viaQueueRow = await CommentAsync(b.W, b.Draft);
        Assert.Equal((viaRouteRow.SentAt, viaRouteRow.SentBy), (viaQueueRow.SentAt, viaQueueRow.SentBy));
        Assert.Single(await SentEventsAsync(b.W, b.Todo));
    }

    [Fact]
    public async Task ASentChange_TakesHappenedAt_ForTheDraftAndTheEvent()
    {
        var x = await NewAsync();
        var mary = await x.W.OpenAsync(x.W.Mary);
        mary.Time.Advance(TimeSpan.FromHours(5));
        var happened = Now.AddHours(2);

        var result = Assert.Single(await Send(mary, Sent(x.Todo, x.Draft, happened.ToString("o"))));

        Assert.Equal("written", result.Outcome);
        Assert.Equal(happened, (await CommentAsync(x.W, x.Draft)).SentAt);
        var sent = Assert.Single(await SentEventsAsync(x.W, x.Todo));
        Assert.Equal(happened, sent.At);
        Assert.Equal(Now.AddHours(5), sent.ArrivedAt);
    }

    [Fact]
    public async Task ASentChange_SaidByTwoPeople_IsWrittenOnce_AndNeitherClashes()
    {
        var x = await NewAsync();
        var mary = await x.W.OpenAsync(x.W.Mary);
        var joe = await x.W.OpenAsync(x.W.Joe);

        var one = Assert.Single(await Send(mary, Sent(x.Todo, x.Draft)));
        var two = Assert.Single(await Send(joe, Sent(x.Todo, x.Draft)));

        Assert.Equal(["written", "written"], new[] { one.Outcome, two.Outcome });
        Assert.Null(one.Held);
        Assert.Null(two.Held);
        Assert.Single(await SentEventsAsync(x.W, x.Todo));
        Assert.Equal("Mary", (await CommentAsync(x.W, x.Draft)).SentBy);
    }

    [Fact]
    public async Task ASentChange_ForAnythingButADraft_OrWithNoComment_IsRefusedInWords()
    {
        var x = await NewAsync();
        var mary = await x.W.OpenAsync(x.W.Mary);
        var note = Ok(await mary.Thread.AddComment(x.Todo, new CommentCreateRequest("a plain note"), default));

        var results = await Send(
            mary,
            Sent(x.Todo, note.Id),
            new { id = Guid.NewGuid(), kind = "sent", todo = x.Todo },
            new { id = Guid.NewGuid(), kind = "sent", todo = x.Todo, comment = "seven" },
            Sent("TODO-99", x.Draft));

        Assert.All(results, r => Assert.Equal("refused", r.Outcome));
        Assert.Equal("only a draft can be marked sent", results[0].Reason);
        Assert.Equal("a sent change carries \"comment\": the id of the draft that was sent", results[1].Reason);
        Assert.Equal("comment is the whole number id of the draft", results[2].Reason);
        Assert.Equal("there is no such todo", results[3].Reason);
        Assert.Empty(await SentEventsAsync(x.W, x.Todo));
    }

    [Fact]
    public async Task ASentChange_FromAKey_IsRefusedInTheKeyRefusalSentence()
    {
        var x = await NewAsync();
        var asKey = await x.W.OpenHeldKeyAsync(x.Key);

        var result = Assert.Single(await Send(asKey, Sent(x.Todo, x.Draft)));

        Assert.Equal("refused", result.Outcome);
        Assert.Equal(TodoKeyRefusals.For(TodoKeyRefusals.Sent), result.Reason);
        Assert.Null((await CommentAsync(x.W, x.Draft)).SentAt);
    }
}
