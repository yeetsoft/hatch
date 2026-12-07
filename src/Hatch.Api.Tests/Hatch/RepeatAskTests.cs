using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A todo takes a comment of kind <c>repeat</c>: who asked again and the meeting's name, written with a
/// <c>repeat_asked</c> event of its own. A board issue does not take one, and neither field is taken beside any other kind.
/// </summary>
public class RepeatAskTests
{
    [Fact]
    public async Task APersonsRepeatAsk_IsKept_WithOneRepeatAskedEvent_AndNoCommentedOne()
    {
        var (w, mary) = await WorldWithATodoAsync();

        var comment = Created(await mary.Thread.AddComment("TODO-1", new CommentCreateRequest(
            "asked again", "repeat", AskedBy: new AskedByRequest("Dana", null), Meeting: "  Fernhill weekly "), default));

        Assert.Equal("repeat", comment.Kind);
        Assert.Equal("person", comment.AuthorKind);

        var events = await w.EventsAsync("TODO-1");
        var asked = Assert.Single(events, e => e.Kind == EfHatchIssueEvent.RepeatAsked);
        Assert.DoesNotContain(events, e => e.Kind == EfHatchIssueEvent.Commented);
        Assert.Equal(TodoTestClock.Now, asked.At);

        using var payload = JsonDocument.Parse(asked.Payload!);
        Assert.Equal("Dana", payload.RootElement.GetProperty("askedBy").GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, payload.RootElement.GetProperty("askedBy").GetProperty("personId").ValueKind);
        Assert.Equal("Fernhill weekly", payload.RootElement.GetProperty("meeting").GetString());
    }

    [Fact]
    public async Task APersonIdOnTheAsk_NamesThemAndCarriesTheirId()
    {
        var (w, mary) = await WorldWithATodoAsync();

        Created(await mary.Thread.AddComment("TODO-1", new CommentCreateRequest(
            "asked again", "repeat", AskedBy: new AskedByRequest(null, w.Joe.Id)), default));

        var asked = Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.RepeatAsked);
        using var payload = JsonDocument.Parse(asked.Payload!);
        Assert.Equal("Joe", payload.RootElement.GetProperty("askedBy").GetProperty("name").GetString());
        Assert.Equal(w.Joe.Id, payload.RootElement.GetProperty("askedBy").GetProperty("personId").GetGuid());
    }

    [Fact]
    public async Task AKeyMayWriteOne_AndItReadsKey()
    {
        var (w, mary) = await WorldWithATodoAsync();
        // A key reaches a todo only as a list's agent, which reads no list of its own; so the key writes through the
        // member's database and is told apart by who is asking.
        var asKey = new StubCallerIdentity { ApiKey = new EfApiKey { Name = "a-key", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = TodoTestClock.Now } };
        var thread = new IssueThreadController(mary.Db, asKey, mary.Time, actors: mary.Actors);

        var comment = Created(await thread.AddComment("TODO-1", new CommentCreateRequest("asked again", "repeat"), default));

        Assert.Equal("repeat", comment.Kind);
        Assert.Equal("key", comment.AuthorKind);
        Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.RepeatAsked);
    }

    [Fact]
    public async Task WithNeitherField_IsValid_AndBothSidesOfThePayloadAreNull()
    {
        var (w, mary) = await WorldWithATodoAsync();

        Created(await mary.Thread.AddComment("TODO-1", new CommentCreateRequest("asked again", "repeat", Meeting: "   "), default));

        var asked = Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.RepeatAsked);
        using var payload = JsonDocument.Parse(asked.Payload!);
        Assert.Equal(JsonValueKind.Null, payload.RootElement.GetProperty("askedBy").ValueKind);
        Assert.Equal(JsonValueKind.Null, payload.RootElement.GetProperty("meeting").ValueKind);
    }

    [Fact]
    public async Task OnABoardIssue_IsRefused_AndWritesNothing()
    {
        var (w, mary) = await WorldWithATodoAsync();
        var before = await w.EventsAsync(w.BoardIssueKey);

        var result = await mary.Thread.AddComment(w.BoardIssueKey, new CommentCreateRequest("asked again", "repeat"), default);

        Assert.Equal("only a todo can be asked for again", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Empty(await w.CommentsAsync(w.BoardIssueKey));
        Assert.Equal(before, await w.EventsAsync(w.BoardIssueKey));
    }

    [Fact]
    public async Task AskedByOrMeetingBesideANote_IsRefused_AndWritesNothing()
    {
        var (w, mary) = await WorldWithATodoAsync();

        var withWho = await mary.Thread.AddComment("TODO-1", new CommentCreateRequest("a note", AskedBy: new AskedByRequest("Dana", null)), default);
        var withMeeting = await mary.Thread.AddComment("TODO-1", new CommentCreateRequest("a note", Meeting: "Fernhill weekly"), default);

        Assert.IsType<BadRequestObjectResult>(withWho.Result);
        Assert.IsType<BadRequestObjectResult>(withMeeting.Result);
        Assert.Empty(await w.CommentsAsync("TODO-1"));
        Assert.DoesNotContain(await w.EventsAsync("TODO-1"), e => e.Kind is EfHatchIssueEvent.Commented or EfHatchIssueEvent.RepeatAsked);
    }

    [Fact]
    public async Task AnUnknownPerson_AndAMeetingNameOverTheLimit_AreRefused_AndWriteNothing()
    {
        var (w, mary) = await WorldWithATodoAsync();

        var nobody = await mary.Thread.AddComment("TODO-1", new CommentCreateRequest("asked again", "repeat", AskedBy: new AskedByRequest(null, Guid.NewGuid())), default);
        var long201 = await mary.Thread.AddComment("TODO-1", new CommentCreateRequest("asked again", "repeat", Meeting: new string('m', 201)), default);
        var long200 = await mary.Thread.AddComment("TODO-1", new CommentCreateRequest("asked again", "repeat", Meeting: new string('m', 200)), default);

        Assert.Contains("nobody", Assert.IsType<BadRequestObjectResult>(nobody.Result).Value!.ToString());
        Assert.Contains("200", Assert.IsType<BadRequestObjectResult>(long201.Result).Value!.ToString());
        Created(long200);
        Assert.Single(await w.CommentsAsync("TODO-1"));
        Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.RepeatAsked);
    }

    [Fact]
    public async Task APlainNoteOnATodo_IsAsBefore_AndAQuestionOnOneIsStillRefused()
    {
        var (w, mary) = await WorldWithATodoAsync();

        var note = Created(await mary.Thread.AddComment("TODO-1", new CommentCreateRequest("just a note"), default));
        var question = await mary.Thread.AddComment("TODO-1", new CommentCreateRequest("Which way?", "question"), default);

        Assert.Equal(EfHatchComment.Note, note.Kind);
        Assert.Contains("plain note or a repeat ask", Assert.IsType<BadRequestObjectResult>(question.Result).Value!.ToString());
        var events = await w.EventsAsync("TODO-1");
        Assert.Single(events, e => e.Kind == EfHatchIssueEvent.Commented);
        Assert.DoesNotContain(events, e => e.Kind == EfHatchIssueEvent.RepeatAsked);
        Assert.Single(await w.CommentsAsync("TODO-1"));
    }

    // ---- The queue ----

    [Fact]
    public async Task ATimedRepeatAskInTheQueue_IsStampedThere_AndArrivesAtTheServersClock()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" }, happenedAt = TodoTestClock.Now.AddDays(-2).ToString("O"),
        }), "TODO-1");

        var happened = TodoTestClock.Now.AddHours(-6);
        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "asked again",
            repeat = new { askedBy = new { name = "Dana" }, meeting = "Fernhill weekly" }, happenedAt = happened.ToString("O"),
        }), "TODO-1");

        var comment = Assert.Single(await w.CommentsAsync("TODO-1"));
        Assert.Equal("repeat", comment.Kind);
        Assert.Equal(happened, comment.CreatedAt);

        var asked = Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.RepeatAsked);
        Assert.Equal(happened, asked.At);
        Assert.Equal(TodoTestClock.Now, asked.ArrivedAt);
        Assert.Contains("Fernhill weekly", asked.Payload);
        Assert.Contains("Dana", asked.Payload);
    }

    [Fact]
    public async Task AnEmptyRepeatObjectInTheQueue_IsAValidRepeatAskOfNobodyInNoMeeting()
    {
        var (w, mary) = await WorldWithATodoAsync();

        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "asked again", repeat = new { } }), "TODO-1");

        Assert.Equal("repeat", Assert.Single(await w.CommentsAsync("TODO-1")).Kind);
        Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.RepeatAsked);
    }

    [Fact]
    public async Task ARepeatThatIsNotAnObject_IsRefused_AndWritesNothing()
    {
        var (w, mary) = await WorldWithATodoAsync();

        var results = await Send(mary,
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "asked again", repeat = "Dana" },
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "asked again", repeat = true });

        Assert.All(results, r => Assert.Equal("refused", r.Outcome));
        Assert.All(results, r => Assert.Contains("repeat is an object", r.Reason));
        Assert.Empty(await w.CommentsAsync("TODO-1"));
    }

    [Fact]
    public async Task ARepeatWithABadMeeting_OrAPlainCommentInTheQueue_IsRefusedOrAsBefore()
    {
        var (w, mary) = await WorldWithATodoAsync();

        var results = await Send(mary,
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "asked again", repeat = new { meeting = 5 } },
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "a note" });

        Assert.Equal("refused", results[0].Outcome);
        Assert.Equal("written", results[1].Outcome);
        var comment = Assert.Single(await w.CommentsAsync("TODO-1"));
        Assert.Equal(EfHatchComment.Note, comment.Kind);
        Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.Commented);
    }

    // ---- Helpers ----

    private static async Task<(TodoWorld World, TodoSession Mary)> WorldWithATodoAsync()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Added(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));
        return (w, mary);
    }

    private static Task<IReadOnlyList<TodoChangeResult>> Send(TodoSession s, params object[] changes) =>
        TodoChangesControllerTests.Send(s.Changes, changes);

    private static void Written(IReadOnlyList<TodoChangeResult> results, string key)
    {
        var only = Assert.Single(results);
        Assert.True(only.Outcome == "written", only.Reason);
        Assert.Equal(key, only.Key);
    }

    private static CommentDto Created(ActionResult<CommentDto> result) =>
        result.Value ?? throw new Xunit.Sdk.XunitException($"expected a comment, got {(result.Result as ObjectResult)?.Value ?? result.Result}");

    private static void Added(ActionResult<IssueDto> result) =>
        Assert.IsType<CreatedResult>(result.Result);
}
