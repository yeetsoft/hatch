using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The stopgap mark an issue carries: set through its own route with the issue
/// that fixes the cause, trimmed and capped, written only on a change, and
/// refused for a cause that is missing, the issue itself, or at another
/// priority. A deleted cause leaves the stopgap with no cause.
/// </summary>
public class IssueStopgapControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    // ---- Setting it ----

    [Fact]
    public async Task AReason_IsTrimmed_ReadBackOnTheDto_AndWritesOneEvent()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var cause = await h.FileAsync();

        var set = await h.SetAsync(issue.Key, "  retry until it passes  ", cause.Key);

        Assert.Equal("retry until it passes", set.Stopgap);
        Assert.Equal(cause.Key, set.StopgapCauseKey);
        var read = await h.ReadAsync(issue.Key);
        Assert.Equal("retry until it passes", read.Stopgap);
        Assert.Equal(cause.Key, read.StopgapCauseKey);

        var written = Assert.Single(await h.EventsAsync(issue.Key));
        Assert.Equal(EfHatchIssueEvent.StopgapChanged, written.Kind);
        Assert.Null(Payload(written).GetProperty("from").GetString());
        Assert.Equal("retry until it passes", Payload(written).GetProperty("to").GetString());
        Assert.Equal(cause.Key, Payload(written).GetProperty("cause").GetString());
    }

    [Fact]
    public async Task AReasonWithNoCause_IsMarkedWithNoCauseKey()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var set = await h.SetAsync(issue.Key, "retry until it passes", null);

        Assert.Equal("retry until it passes", set.Stopgap);
        Assert.Null(set.StopgapCauseKey);
        Assert.Null(Payload(Assert.Single(await h.EventsAsync(issue.Key))).GetProperty("cause").GetString());
    }

    [Fact]
    public async Task TheSameValueTwice_WritesNothing_AndLeavesUpdatedAt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var cause = await h.FileAsync();
        await h.SetAsync(issue.Key, "retry until it passes", cause.Key);
        var before = (await h.ReadAsync(issue.Key)).UpdatedAt;

        h.Time.Advance(TimeSpan.FromHours(1));
        await h.SetAsync(issue.Key, "retry until it passes", cause.Key);

        Assert.Equal(before, (await h.ReadAsync(issue.Key)).UpdatedAt);
        Assert.Single(await h.EventsAsync(issue.Key));
    }

    [Fact]
    public async Task AChange_WritesAnEvent_AndMovesUpdatedAt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var cause = await h.FileAsync();
        await h.SetAsync(issue.Key, "retry until it passes", null);
        var before = (await h.ReadAsync(issue.Key)).UpdatedAt;

        h.Time.Advance(TimeSpan.FromHours(1));
        var linked = await h.SetAsync(issue.Key, "retry until it passes", cause.Key);

        Assert.Equal(cause.Key, linked.StopgapCauseKey);
        Assert.True((await h.ReadAsync(issue.Key)).UpdatedAt > before);
        Assert.Equal(2, (await h.EventsAsync(issue.Key)).Count);
    }

    // ---- Clearing it ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AnEmptyReason_ClearsTheMarkAndTheCause_AndWritesAnEvent(string empty)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var cause = await h.FileAsync();
        await h.SetAsync(issue.Key, "retry until it passes", cause.Key);

        var cleared = await h.SetAsync(issue.Key, empty, null);

        Assert.Null(cleared.Stopgap);
        Assert.Null(cleared.StopgapCauseKey);
        var events = await h.EventsAsync(issue.Key);
        Assert.Equal(2, events.Count);
        Assert.Equal("retry until it passes", Payload(events[1]).GetProperty("from").GetString());
        Assert.Null(Payload(events[1]).GetProperty("to").GetString());
        Assert.Null(Payload(events[1]).GetProperty("cause").GetString());
    }

    [Fact]
    public async Task ClearingAnUnmarkedIssue_WritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, "", null);

        Assert.Empty(await h.EventsAsync(issue.Key));
    }

    // ---- Refused ----

    [Fact]
    public async Task ANullReason_IsRefused()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var refused = await h.Controller.PutIssueStopgap(issue.Key, new StopgapRequest(null), default);

        var bad = Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Equal("reason is required - send \"\" to clear", bad.Value);
    }

    [Fact]
    public async Task AReasonOver500Characters_IsRefused_AndTheCapIsAfterTheTrim()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var refused = await h.Controller.PutIssueStopgap(issue.Key, new StopgapRequest(new string('x', 501)), default);

        var bad = Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Equal("a stopgap reason is at most 500 characters", bad.Value);
        Assert.Equal(500, (await h.SetAsync(issue.Key, "  " + new string('x', 500) + "  ", null)).Stopgap!.Length);
    }

    [Fact]
    public async Task ACauseWithNoReason_IsRefused()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var cause = await h.FileAsync();

        var refused = await h.Controller.PutIssueStopgap(issue.Key, new StopgapRequest("", cause.Key), default);

        Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Null((await h.ReadAsync(issue.Key)).StopgapCauseKey);
    }

    [Fact]
    public async Task ACauseThatDoesNotExist_IsRefused_AndNothingIsWritten()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var refused = await h.Controller.PutIssueStopgap(issue.Key, new StopgapRequest("retry", "AER-404"), default);

        var bad = Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Equal("there is no AER-404", bad.Value);
        Assert.Null((await h.ReadAsync(issue.Key)).Stopgap);
        Assert.Empty(await h.EventsAsync(issue.Key));
    }

    [Fact]
    public async Task ACauseThatIsNotAKey_IsRefused()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var refused = await h.Controller.PutIssueStopgap(issue.Key, new StopgapRequest("retry", "not a key"), default);

        Assert.IsType<BadRequestObjectResult>(refused.Result);
    }

    [Fact]
    public async Task TheIssueItself_IsRefusedAsItsOwnCause()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var refused = await h.Controller.PutIssueStopgap(issue.Key, new StopgapRequest("retry", issue.Key), default);

        var bad = Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Equal("an issue cannot be the cause of its own stopgap", bad.Value);
        Assert.Null((await h.ReadAsync(issue.Key)).Stopgap);
    }

    [Fact]
    public async Task ACauseAtAnotherPriority_IsRefused_NamingBothPriorities()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var cause = await h.FileAsync();
        await h.SetPriorityAsync(cause.Key, PriorityLevels.Expedited);

        var refused = await h.Controller.PutIssueStopgap(issue.Key, new StopgapRequest("retry", cause.Key), default);

        var bad = Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Equal(
            $"the cause must stand at the stopgap's own priority: {issue.Key} is inherit, {cause.Key} is expedited",
            bad.Value);
        Assert.Null((await h.ReadAsync(issue.Key)).Stopgap);
    }

    [Fact]
    public async Task ACauseAtTheSamePriority_IsAcceptedWhateverThatPriorityIs()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var cause = await h.FileAsync();
        await h.SetPriorityAsync(issue.Key, PriorityLevels.Emergency);
        await h.SetPriorityAsync(cause.Key, PriorityLevels.Emergency);

        var set = await h.SetAsync(issue.Key, "retry", cause.Key);

        Assert.Equal(cause.Key, set.StopgapCauseKey);
    }

    [Fact]
    public async Task AnUnknownKey_IsNotFound()
    {
        var h = await NewAsync();

        var refused = await h.Controller.PutIssueStopgap("AER-404", new StopgapRequest("x"), default);

        Assert.IsType<NotFoundResult>(refused.Result);
    }

    // ---- The cause is deleted ----

    [Fact]
    public async Task DeletingTheCause_LeavesTheStopgapWithNoCause()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var cause = await h.FileAsync();
        await h.SetAsync(issue.Key, "retry until it passes", cause.Key);

        Assert.IsType<NoContentResult>(await h.Issues.DeleteIssue(cause.Key, default));

        var read = await h.ReadAsync(issue.Key);
        Assert.Equal("retry until it passes", read.Stopgap);
        Assert.Null(read.StopgapCauseKey);
    }

    // ---- Moving the ticket does not clear it ----

    [Fact]
    public async Task MovingTheIssue_KeepsTheMark()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var cause = await h.FileAsync();
        await h.SetAsync(issue.Key, "retry until it passes", cause.Key);

        Value(await h.Issues.MoveIssue(issue.Key, new IssueMoveRequest(h.Review, null, null), default));

        var read = await h.ReadAsync(issue.Key);
        Assert.Equal("retry until it passes", read.Stopgap);
        Assert.Equal(cause.Key, read.StopgapCauseKey);
    }

    // ---- Harness ----

    private static JsonElement Payload(IssueEventDto e) => e.Payload!.Value;

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required IssueStopgapController Controller { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public required int Review { get; init; }

        public async Task<IssueDto> FileAsync() =>
            Created(await Issues.CreateIssue(new IssueCreateRequest(ProjectId, "task", "a thing", null, null, null, null), default));

        public async Task<IssueDto> SetAsync(string key, string reason, string? cause) =>
            Value(await Controller.PutIssueStopgap(key, new StopgapRequest(reason, cause), default));

        public async Task<IssueDto> ReadAsync(string key)
        {
            Db.ChangeTracker.Clear();
            return Value(await Issues.GetIssue(key, default));
        }

        public async Task SetPriorityAsync(string key, int level)
        {
            Db.ChangeTracker.Clear();
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).SingleAsync();
            row.Priority = level;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(string key)
        {
            Db.ChangeTracker.Clear();
            return Value(await Thread.GetEvents(key, default))
                .Where(e => e.Kind == EfHatchIssueEvent.StopgapChanged)
                .Reverse()
                .ToList();
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 10, IsImplementation = true };
        var review = new EfHatchStatus { Name = "review", SortOrder = 20 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 30, IsTerminal = true };
        db.AddRange(todo, review, done);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "a person", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            Controller = new IssueStopgapController(db, actors, TestClaims.With(), caller, time),
            Issues = new IssuesController(db, new RankService(db), actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Thread = new IssueThreadController(db, caller, time),
            Time = time,
            ProjectId = project.Id,
            Review = review.Id,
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
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result}");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedAtActionResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {result.Result}");
}
