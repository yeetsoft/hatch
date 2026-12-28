using System.Reflection;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Chat;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What stopping a question's clock writes, what it refuses, and the property the design rests on:
/// an API key cannot stop one.
/// </summary>
public class QuestionClockControllerTests
{
    private static readonly QuestionOptionDto[] Recommended =
        [new("Take this one", null, true), new("Take that one")];

    // ---- Stopping ----

    [Fact]
    public async Task AnOpenQuestion_IsStopped_AndReadsStoppedInItsForecast()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var id = await h.AskAsync(key, Recommended);

        var stopped = await h.StopAsync(key, id);

        Assert.Equal(QuestionSettling.WhyCodes.Stopped, stopped.Settle!.Why);
        var read = Value(await h.Questions.GetIssueQuestions(key, true, default)).Single();
        Assert.Equal(QuestionSettling.WhyCodes.Stopped, read.Settle!.Why);
    }

    [Fact]
    public async Task StoppingTwice_WritesOneEvent()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var id = await h.AskAsync(key, Recommended);

        await h.StopAsync(key, id);
        var second = await h.StopAsync(key, id);

        Assert.Equal(QuestionSettling.WhyCodes.Stopped, second.Settle!.Why);
        Assert.Single(await h.EventsAsync());
    }

    [Fact]
    public async Task TheEvent_CarriesThePersonAsActor_AndTheQuestionId()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var id = await h.AskAsync(key, Recommended);

        await h.StopAsync(key, id);

        var e = Assert.Single(await h.EventsAsync());
        Assert.Equal("Nathan", e.Actor);
        using var payload = JsonDocument.Parse(e.Payload!);
        Assert.Equal(id, payload.RootElement.GetProperty("questionId").GetInt64());
    }

    // ---- Refusals ----

    [Fact]
    public async Task Stopped_False_Is400()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var id = await h.AskAsync(key, Recommended);

        var result = await h.Clock.PutQuestionClock(key, id, new QuestionClockRequest(false), default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("a stopped clock is not restarted - answer the question", bad.Value);
        Assert.Empty(await h.EventsAsync());
    }

    [Fact]
    public async Task AnAnsweredQuestion_Is400()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var id = await h.AskAsync(key, Recommended);
        Created(await h.Thread.AddComment(key, new CommentCreateRequest("Take this one", "answer", id), default));

        var result = await h.Clock.PutQuestionClock(key, id, new QuestionClockRequest(true), default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("already answered", (string)bad.Value!);
        Assert.Empty(await h.EventsAsync());
    }

    [Fact]
    public async Task ASettledQuestion_Is400()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var id = await h.AskAsync(key, Recommended);
        var row = await h.Db.Comments.SingleAsync(c => c.Id == id);
        row.Level = QuestionLevels.BuildName;
        row.SettledAt = h.Time.GetUtcNow();
        await h.Db.SaveChangesAsync();

        var result = await h.Clock.PutQuestionClock(key, id, new QuestionClockRequest(true), default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("already settled", (string)bad.Value!);
        Assert.Empty(await h.EventsAsync());
    }

    [Fact]
    public async Task ACommentThatIsNotAQuestionOnThatIssue_Is400()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var other = await h.FileAsync();
        var note = Created(await h.Thread.AddComment(key, new CommentCreateRequest("just a note"), default)).Id;
        var elsewhere = await h.AskAsync(other, Recommended);

        foreach (var id in new[] { note, elsewhere, 9_999L })
        {
            var result = await h.Clock.PutQuestionClock(key, id, new QuestionClockRequest(true), default);

            var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
            Assert.Equal($"comment {id} is not a question on {key}", bad.Value);
        }
        Assert.Empty(await h.EventsAsync());
    }

    [Fact]
    public async Task AnIssueThatIsNotThere_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>(
            (await h.Clock.PutQuestionClock("AER-404", 1, new QuestionClockRequest(true), default)).Result);
    }

    // ---- Keys ----

    [Fact]
    public async Task AProgramCaller_GetsA403AndNothingIsWritten()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var id = await h.AskAsync(key, Recommended);
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        var refusal = await h.Clock.PutQuestionClock(key, id, new QuestionClockRequest(true), default);

        var obj = Assert.IsType<ObjectResult>(refusal.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal("stopping a question's clock is a person's call, not an agent's", obj.Value);
        Assert.Null((await h.Db.Comments.AsNoTracking().SingleAsync(c => c.Id == id)).ClockStoppedAt);
        Assert.Empty(await h.EventsAsync());
    }

    [Fact]
    public void PutQuestionClock_CarriesAPersonOnlyRoleWithNoAcceptKey()
    {
        var method = typeof(QuestionClockController).GetMethod(nameof(QuestionClockController.PutQuestionClock))!;
        var attribute = method.GetCustomAttribute<RequireRoleAttribute>();

        Assert.NotNull(attribute);
        Assert.Equal(PersonRole.User, attribute!.Minimum);
        Assert.False(attribute.AcceptKey);
        Assert.Null(typeof(QuestionClockController).GetCustomAttribute<RequireRoleAttribute>());
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required QuestionClockController Clock { get; init; }
        public required QuestionsController Questions { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }

        public async Task<string> FileAsync() =>
            Created(await Issues.CreateIssue(new IssueCreateRequest(ProjectId, "task", "a thing", null, null, null, null), default)).Key;

        public async Task<long> AskAsync(string key, IReadOnlyList<QuestionOptionDto>? options) =>
            Created(await Thread.AddComment(key, new CommentCreateRequest("Which way?", "question", Options: options), default)).Id;

        public async Task<QuestionDto> StopAsync(string key, long id) =>
            Value(await Clock.PutQuestionClock(key, id, new QuestionClockRequest(true), default));

        /// <summary>Every <c>question_clock_stopped</c> event in the house, oldest first.</summary>
        public async Task<IReadOnlyList<EfHatchIssueEvent>> EventsAsync() =>
            (await Db.IssueEvents.AsNoTracking()
                .Where(e => e.Kind == EfHatchIssueEvent.QuestionClockStopped)
                .ToListAsync())
            .OrderBy(e => e.Id)
            .ToList();
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        db.Add(new EfHatchStatus { Name = "inbox", SortOrder = 10 });
        db.Add(new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            Caller = caller,
            Clock = new QuestionClockController(db, caller, time),
            Questions = new QuestionsController(db),
            Issues = new IssuesController(db, new RankService(db), actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Thread = new IssueThreadController(db, caller, time),
            Time = time,
            ProjectId = project.Id,
        };
    }

    /// <summary>Whoever the test says is holding the phone. Their name is the audit actor.</summary>
    private sealed class StubCallerIdentity : ICallerIdentity
    {
        public EfPerson? Person { get; set; }

        public EfApiKey? Key { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Actor? Local { get; set; }

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);

        public Task<bool> IsProgramAsync(CancellationToken ct) =>
            Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? Local?.Name ?? CallerIdentity.Unattributed);
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedAtActionResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Reason(result.Result)}");

    private static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
