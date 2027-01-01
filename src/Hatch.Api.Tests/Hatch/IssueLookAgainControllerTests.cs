using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The day to look again at a parked ticket: what the route writes, what it refuses, the one event each change
/// leaves, what lifting or repeating the pause does to it, and that an API key cannot set it.
/// </summary>
public class IssueLookAgainControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    // ---- Setting and clearing ----

    [Fact]
    public async Task ADay_IsSet_AndEveryReadOfTheTicketCarriesIt()
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();

        var set = Value(await h.PutAsync(issue.Key, "2027-03-01"));

        Assert.Equal("2027-03-01", set.Parked!.LookAgainOn);
        Assert.Equal(new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero), (await h.RowAsync(issue.Key)).LookAgainOn);
        Assert.Equal("2027-03-01", (await h.ReadAsync(issue.Key)).Parked!.LookAgainOn);
        var card = Value(await h.Issues.SearchIssues(null, null, null, null, null, null, null, default)).Single(c => c.Key == issue.Key);
        Assert.Equal("2027-03-01", card.Parked!.LookAgainOn);
    }

    [Fact]
    public async Task AnEmptyDay_ClearsIt()
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();
        await h.PutAsync(issue.Key, "2027-03-01");

        var cleared = Value(await h.PutAsync(issue.Key, ""));

        Assert.Null(cleared.Parked!.LookAgainOn);
        Assert.Null((await h.RowAsync(issue.Key)).LookAgainOn);
    }

    [Fact]
    public async Task ANullDay_ClearsItToo()
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();
        await h.PutAsync(issue.Key, "2027-03-01");

        Value(await h.PutAsync(issue.Key, null));

        Assert.Null((await h.RowAsync(issue.Key)).LookAgainOn);
    }

    [Fact]
    public async Task EachChange_WritesOneEvent_WithBothSides()
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();

        await h.PutAsync(issue.Key, "2027-03-01");
        await h.PutAsync(issue.Key, "2027-04-01");
        await h.PutAsync(issue.Key, "");

        var events = await h.EventsAsync(issue.Key);
        Assert.Equal(
            [(null, "2027-03-01"), ("2027-03-01", "2027-04-01"), ("2027-04-01", null)],
            events.Select(Sides).ToArray());
        Assert.All(events, e => Assert.Equal("Nathan", e.Actor));
    }

    [Fact]
    public async Task TheSameDayTwice_LeavesOneEvent_AndDoesNotMoveUpdatedAt()
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();
        await h.PutAsync(issue.Key, "2027-03-01");
        var was = (await h.RowAsync(issue.Key)).UpdatedAt;

        h.Time.Advance(TimeSpan.FromHours(1));
        await h.PutAsync(issue.Key, "2027-03-01");

        Assert.Single(await h.EventsAsync(issue.Key));
        Assert.Equal(was, (await h.RowAsync(issue.Key)).UpdatedAt);
    }

    [Fact]
    public async Task ClearingNothing_WritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();

        Value(await h.PutAsync(issue.Key, ""));

        Assert.Empty(await h.EventsAsync(issue.Key));
    }

    [Fact]
    public async Task Today_IsAllowed()
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();

        Assert.Equal("2026-09-02", Value(await h.PutAsync(issue.Key, "2026-09-02")).Parked!.LookAgainOn);
    }

    // ---- Refusals ----

    [Fact]
    public async Task ADayBeforeToday_IsRefused_AndNothingIsWritten()
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();

        var result = await h.PutAsync(issue.Key, "2026-09-01");

        Assert.Equal(400, Status(result.Result));
        Assert.Contains("before today", Reason(result.Result));
        Assert.Null((await h.RowAsync(issue.Key)).LookAgainOn);
        Assert.Empty(await h.EventsAsync(issue.Key));
    }

    [Theory]
    [InlineData("2027-03-01T10:00:00Z")]
    [InlineData("2027-03-01T10:00")]
    public async Task AnInstant_IsRefused(string on)
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();

        var result = await h.PutAsync(issue.Key, on);

        Assert.Equal(400, Status(result.Result));
        Assert.Contains("time of day", Reason(result.Result));
        Assert.Null((await h.RowAsync(issue.Key)).LookAgainOn);
    }

    [Theory]
    [InlineData("soon")]
    [InlineData("03/01/2027")]
    [InlineData("2027-13-45")]
    public async Task AnUnreadableDay_IsRefused(string on)
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();

        var result = await h.PutAsync(issue.Key, on);

        Assert.Equal(400, Status(result.Result));
        Assert.Contains("not a day", Reason(result.Result));
    }

    [Fact]
    public async Task ATicketThatIsNotParked_IsRefused()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var result = await h.PutAsync(issue.Key, "2027-03-01");

        Assert.Equal(409, Status(result.Result));
        Assert.Contains("not parked", Reason(result.Result));
        Assert.Null((await h.RowAsync(issue.Key)).LookAgainOn);
    }

    [Fact]
    public async Task APauseThatWaitsForNoQuestion_IsRefused()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.Priority.PutIssuePriority(issue.Key, new PriorityRequest(PriorityLevels.PausedName), default);

        var result = await h.PutAsync(issue.Key, "2027-03-01");

        Assert.Equal(409, Status(result.Result));
        Assert.Contains("waits for the question", Reason(result.Result));
    }

    [Fact]
    public async Task ATicketUnderAParkedEpic_IsRefused_WithWhereToSetIt()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "an epic");
        var story = await h.FileAsync("story", "a story", epic.Key);
        await h.Priority.PutIssuePriority(epic.Key, new PriorityRequest(PriorityLevels.PausedName), default);
        await h.WaitForAQuestionAsync(epic.Key);
        await h.WaitForAQuestionAsync(story.Key);

        var result = await h.PutAsync(story.Key, "2027-03-01");

        Assert.Equal(409, Status(result.Result));
        Assert.Contains("ticket that waits for the question", Reason(result.Result));

        // The epic takes it, and the story under it reads the epic's day.
        await h.PutAsync(epic.Key, "2027-03-01");
        var parked = (await h.ReadAsync(story.Key)).Parked!;
        Assert.Equal(ParkedPauses.Ancestor, parked.Pause);
        Assert.Equal("2027-03-01", parked.LookAgainOn);
    }

    [Fact]
    public async Task ADayLeftWhereTheQuestionWasDeleted_CanStillBeCleared()
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();
        await h.PutAsync(issue.Key, "2027-03-01");
        var tracked = await h.Db.Issues.SingleAsync(i => i.Number == 1);
        tracked.WaitsForQuestionId = null;
        await h.Db.SaveChangesAsync();

        Assert.Equal(409, Status((await h.PutAsync(issue.Key, "2027-04-01")).Result));
        Value(await h.PutAsync(issue.Key, ""));

        Assert.Null((await h.RowAsync(issue.Key)).LookAgainOn);
        Assert.Equal(2, (await h.EventsAsync(issue.Key)).Count);
    }

    [Fact]
    public async Task AnUnknownTicket_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.PutAsync("AER-99", "2027-03-01")).Result);
        Assert.IsType<NotFoundResult>((await h.PutAsync("nonsense", "2027-03-01")).Result);
    }

    [Fact]
    public void SettingIt_IsClosedToAnApiKey()
    {
        var guard = typeof(IssueLookAgainController)
            .GetMethod(nameof(IssueLookAgainController.PutIssueLookAgain))!
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .SingleOrDefault();

        Assert.NotNull(guard);
        Assert.False(guard.AcceptKey);
        Assert.Empty(typeof(IssueLookAgainController).GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false));
    }

    // ---- The pause it belongs to ----

    [Fact]
    public async Task LiftingThePause_ClearsTheDay_WithTheSameEvent_AsWhoLiftedIt()
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();
        await h.PutAsync(issue.Key, "2027-03-01");
        h.Caller.Person = new EfPerson { Name = "Bea", CreatedAt = Now, UpdatedAt = Now };

        await h.Priority.PutIssuePriority(issue.Key, new PriorityRequest(PriorityLevels.NormalName), default);

        Assert.Null((await h.RowAsync(issue.Key)).LookAgainOn);
        var last = (await h.EventsAsync(issue.Key)).Last();
        Assert.Equal(("2027-03-01", (string?)null), Sides(last));
        Assert.Equal("Bea", last.Actor);
    }

    [Fact]
    public async Task LiftingThePause_WithNoDay_WritesNoDayEvent()
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();

        await h.Priority.PutIssuePriority(issue.Key, new PriorityRequest(PriorityLevels.NormalName), default);

        Assert.Empty(await h.EventsAsync(issue.Key));
    }

    [Fact]
    public async Task LiftingThePause_ByABulkEdit_ClearsTheDayToo()
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();
        await h.PutAsync(issue.Key, "2027-03-01");

        await h.Issues.BulkEdit(new IssueBulkEditRequest([issue.Key], Priority: PriorityLevels.NormalName), default);

        Assert.Null((await h.RowAsync(issue.Key)).LookAgainOn);
        Assert.Equal(("2027-03-01", (string?)null), Sides((await h.EventsAsync(issue.Key)).Last()));
    }

    [Fact]
    public async Task PausingAgain_StartsWithNoDay_AndNoQuestion()
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();
        await h.PutAsync(issue.Key, "2027-03-01");
        await h.Priority.PutIssuePriority(issue.Key, new PriorityRequest(PriorityLevels.NormalName), default);

        await h.Priority.PutIssuePriority(issue.Key, new PriorityRequest(PriorityLevels.PausedName), default);

        var row = await h.RowAsync(issue.Key);
        Assert.Null(row.LookAgainOn);
        Assert.Null(row.WaitsForQuestionId);
        // The set and the lift, and nothing for the new pause.
        Assert.Equal(2, (await h.EventsAsync(issue.Key)).Count);
    }

    [Fact]
    public async Task AnAnsweredQuestion_KeepsTheDay()
    {
        var h = await NewAsync();
        var issue = await h.ParkedAsync();
        await h.PutAsync(issue.Key, "2027-03-01");
        var row = await h.RowAsync(issue.Key);

        h.Db.Comments.Add(new EfHatchComment
        {
            IssueId = row.Id, Author = "Nathan", Body = "This way.", Kind = EfHatchComment.Answer, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        Assert.Equal("2027-03-01", (await h.ReadAsync(issue.Key)).Parked!.LookAgainOn);
        Assert.NotNull((await h.RowAsync(issue.Key)).WaitsForQuestionId);
    }

    // ---- The harness ----

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required IssueLookAgainController LookAgain { get; init; }
        public required IssueExpediteController Priority { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }

        public async Task<IssueDto> FileAsync(string type = "task", string title = "a thing", string? parentKey = null)
        {
            var result = await Issues.CreateIssue(new IssueCreateRequest(ProjectId, type, title, null, parentKey, null, null), default);
            return result.Result is CreatedAtActionResult created
                ? (IssueDto)created.Value!
                : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Reason(result.Result)}");
        }

        /// <summary>A ticket paused and waiting for a question: the one a day can be set on.</summary>
        public async Task<IssueDto> ParkedAsync()
        {
            var issue = await FileAsync();
            await Priority.PutIssuePriority(issue.Key, new PriorityRequest(PriorityLevels.PausedName), default);
            await WaitForAQuestionAsync(issue.Key);
            return issue;
        }

        public Task<ActionResult<IssueDto>> PutAsync(string key, string? on) =>
            LookAgain.PutIssueLookAgain(key, new LookAgainRequest(on), default);

        public async Task<IssueDto> ReadAsync(string key) => Value(await Issues.GetIssue(key, default));

        public async Task<EfHatchIssue> RowAsync(string key)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            return await Db.Issues.AsNoTracking().WithKey(projectKey, number).FirstAsync();
        }

        /// <summary>Asks a question on the issue and makes the issue wait for it, as the row, not a route, would.</summary>
        public async Task WaitForAQuestionAsync(string key)
        {
            var row = await RowAsync(key);
            var question = new EfHatchComment
            {
                IssueId = row.Id, Author = "hatch-agent", Body = "Which way?", Kind = EfHatchComment.Question, CreatedAt = Now,
            };
            Db.Comments.Add(question);
            await Db.SaveChangesAsync();

            var tracked = await Db.Issues.FirstAsync(i => i.Id == row.Id);
            tracked.WaitsForQuestionId = question.Id;
            await Db.SaveChangesAsync();
        }

        /// <summary>The day's own events, oldest first.</summary>
        public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(string key) =>
            Value(await Thread.GetEvents(key, default))
                .Where(e => e.Kind == EfHatchIssueEvent.LookAgainChanged)
                .Reverse()
                .ToList();
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var hatch = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(hatch);
        db.Add(new EfHatchStatus { Name = "inbox", SortOrder = 10 });
        db.Add(new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            LookAgain = new IssueLookAgainController(db, actors, TestClaims.With(), caller, time),
            Priority = new IssueExpediteController(db, actors, TestClaims.With(), caller, time),
            Issues = new IssuesController(db, new RankService(db), actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Thread = new IssueThreadController(db, caller, time),
            Caller = caller,
            Time = time,
            ProjectId = hatch.Id,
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

    /// <summary>The two sides a <c>look_again_changed</c> event carries, each a bare date or null.</summary>
    private static (string? From, string? To) Sides(IssueEventDto e)
    {
        var payload = e.Payload!.Value;
        static string? Side(JsonElement p, string name) =>
            p.GetProperty(name).ValueKind == JsonValueKind.Null ? null : p.GetProperty(name).GetString();
        return (Side(payload, "from"), Side(payload, "to"));
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    private static int? Status(IActionResult? result) => (result as ObjectResult)?.StatusCode;

    /// <summary>The plain-text reason on a refusal - what the UI puts on screen.</summary>
    private static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
