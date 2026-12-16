using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What the route writes, what it refuses to write twice, that nothing is
/// inherited - and the property the design rests on, which is that an API key
/// cannot set the mark.
/// </summary>
public class IssueDesignControllerTests
{
    private const string Refusal = "marking an issue for design is a person's call, not an agent's";

    // ---- Setting ----

    [Fact]
    public async Task AnIssue_IsNotDesignedUntilSomebodySaysSo()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        Assert.False(issue.Design);
        Assert.Null(issue.DesignedAt);
    }

    [Fact]
    public async Task TurningItOn_StampsWhenAndWritesOneEvent()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var set = await h.SetAsync(issue.Key, true);

        Assert.True(set.Design);
        Assert.Equal(Now, set.DesignedAt);
        var events = await h.EventsAsync(issue.Key);
        var only = Assert.Single(events);
        Assert.Equal("Nathan", only.Actor);
        Assert.Equal((false, true), Sides(only));
    }

    [Fact]
    public async Task TurningItOnTwice_WritesNothingTheSecondTime()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, true);

        var was = (await h.RowAsync(issue.Key)).UpdatedAt;
        h.Time.Advance(TimeSpan.FromHours(1));
        var again = await h.SetAsync(issue.Key, true);

        Assert.True(again.Design);
        Assert.Equal(Now, again.DesignedAt);
        Assert.Single(await h.EventsAsync(issue.Key));
        Assert.Equal(was, (await h.RowAsync(issue.Key)).UpdatedAt);
    }

    [Fact]
    public async Task TurningItOff_ClearsWhenInTheSameWriteAndWritesOneEvent()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, true);

        var cleared = await h.SetAsync(issue.Key, false);

        Assert.False(cleared.Design);
        Assert.Null(cleared.DesignedAt);
        var row = await h.RowAsync(issue.Key);
        Assert.False(row.Design);
        Assert.Null(row.DesignedAt);
        var events = await h.EventsAsync(issue.Key);
        Assert.Equal(2, events.Count);
        Assert.Equal((true, false), Sides(events[1]));
    }

    [Fact]
    public async Task TurningOffSomethingNeverOn_WritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var was = (await h.RowAsync(issue.Key)).UpdatedAt;
        h.Time.Advance(TimeSpan.FromHours(1));

        await h.SetAsync(issue.Key, false);

        Assert.Empty(await h.EventsAsync(issue.Key));
        Assert.Equal(was, (await h.RowAsync(issue.Key)).UpdatedAt);
    }

    [Fact]
    public async Task TurningItBackOn_StampsTheNewTime()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, true);
        await h.SetAsync(issue.Key, false);
        h.Time.Advance(TimeSpan.FromHours(2));

        var again = await h.SetAsync(issue.Key, true);

        Assert.Equal(Now.AddHours(2), again.DesignedAt);
    }

    [Fact]
    public async Task AnIssueThatIsNotThere_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Design.PutIssueDesign("AER-404", new DesignRequest(true), default)).Result);
    }

    // ---- Saying the design is done ----

    [Fact]
    public async Task Designed_StampsWhenAndWritesOneDesignedEvent_ForAPerson()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, true);
        h.Time.Advance(TimeSpan.FromHours(1));

        var done = Value(await h.Design.PostIssueDesigned(issue.Key, default));

        Assert.True(done.Design);
        Assert.Equal(Now, done.DesignedAt);
        Assert.Equal(Now.AddHours(1), done.DesignDoneAt);
        Assert.Equal(Now.AddHours(1), (await h.RowAsync(issue.Key)).DesignDoneAt);
        var only = Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.Designed));
        Assert.Equal("Nathan", only.Actor);
    }

    [Fact]
    public async Task Designed_IsOpenToAKey()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, true);
        h.Caller.Person = null;
        h.Caller.Key = new EfApiKey { Name = "a-runner", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

        var done = Value(await h.Design.PostIssueDesigned(issue.Key, default));

        Assert.Equal(Now, done.DesignDoneAt);
        var only = Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.Designed));
        Assert.Equal("a-runner", only.Actor);

        var guard = typeof(IssueDesignController)
            .GetMethod(nameof(IssueDesignController.PostIssueDesigned))!
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .Single();
        Assert.True(guard.AcceptKey);
    }

    [Fact]
    public async Task Designed_OnAnUnmarkedIssue_Is400AndWritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var refused = await h.Design.PostIssueDesigned(issue.Key, default);

        var bad = Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Equal($"{issue.Key} is not marked for design", bad.Value);
        Assert.Null((await h.RowAsync(issue.Key)).DesignDoneAt);
        Assert.Empty(await h.EventsAsync(issue.Key, EfHatchIssueEvent.Designed));
    }

    [Fact]
    public async Task Designed_OnAnIssueAlreadyDesigned_Is200AndWritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, true);
        await h.Design.PostIssueDesigned(issue.Key, default);
        var was = (await h.RowAsync(issue.Key)).UpdatedAt;
        h.Time.Advance(TimeSpan.FromHours(1));

        var again = Value(await h.Design.PostIssueDesigned(issue.Key, default));

        Assert.Equal(Now, again.DesignDoneAt);
        Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.Designed));
        Assert.Equal(was, (await h.RowAsync(issue.Key)).UpdatedAt);
    }

    [Fact]
    public async Task Designed_OnAnIssueThatIsNotThere_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Design.PostIssueDesigned("AER-404", default)).Result);
    }

    [Fact]
    public async Task TurningTheMarkOff_ClearsTheDesign_SoAMarkedAgainIssueIsDesignedAgain()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, true);
        await h.Design.PostIssueDesigned(issue.Key, default);

        var off = await h.SetAsync(issue.Key, false);
        var on = await h.SetAsync(issue.Key, true);

        Assert.Null(off.DesignDoneAt);
        Assert.Null(on.DesignDoneAt);
        Assert.Null((await h.RowAsync(issue.Key)).DesignDoneAt);
    }

    [Fact]
    public async Task APersonsChangeToTheDescription_ClearsTheDesign_ButAKeysSpecificationWriteDoesNot()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, true);
        await h.Design.PostIssueDesigned(issue.Key, default);

        h.Caller.Person = null;
        h.Caller.Key = new EfApiKey { Name = "a-runner", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };
        Value(await h.Issues.PatchIssue(issue.Key, Patch(specification: "## Design\nthe design"), default));
        Assert.Equal(Now, (await h.RowAsync(issue.Key)).DesignDoneAt);

        h.Caller.Key = null;
        h.Caller.Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now };
        var edited = Value(await h.Issues.PatchIssue(issue.Key, Patch(description: "a new ask"), default));

        Assert.Null(edited.DesignDoneAt);
        var row = await h.RowAsync(issue.Key);
        Assert.Null(row.DesignDoneAt);
        Assert.True(row.Design);
    }

    [Fact]
    public async Task TheBoardCardAndTheListCard_CarryTheDesignDoneAt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, true);
        await h.Design.PostIssueDesigned(issue.Key, default);

        Assert.Equal(Now, Value(await h.Board.GetBoard(default)).Issues.Single(c => c.Key == issue.Key).DesignDoneAt);
        Assert.Equal(Now, Value(await h.Issues.SearchIssues(null, null, null, null, null, null, null, default)).Single(c => c.Key == issue.Key).DesignDoneAt);
    }

    // ---- Not inherited ----

    [Fact]
    public async Task AChild_DoesNotReadItsParentsMark()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        var story = await h.FileAsync("story", "the story", epic.Key);
        await h.SetAsync(epic.Key, true);

        var read = await h.ReadAsync(story.Key);

        Assert.False(read.Design);
        Assert.Null(read.DesignedAt);
    }

    // ---- The edge that is cut ----

    [Fact]
    public void SettingIt_IsClosedToAnApiKey()
    {
        var guard = typeof(IssueDesignController)
            .GetMethod(nameof(IssueDesignController.PutIssueDesign))!
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .SingleOrDefault();

        Assert.NotNull(guard);
        Assert.False(guard.AcceptKey);
        Assert.Empty(typeof(IssueDesignController).GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false));
    }

    [Fact]
    public async Task AProgramCaller_GetsA403AndNothingIsWritten()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        var refusal = await h.Design.PutIssueDesign(issue.Key, new DesignRequest(true), default);

        var obj = Assert.IsType<ObjectResult>(refusal.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal(Refusal, obj.Value);
        var row = await h.RowAsync(issue.Key);
        Assert.False(row.Design);
        Assert.Null(row.DesignedAt);
        Assert.Empty(await h.EventsAsync(issue.Key));
    }

    // ---- Reading ----

    [Fact]
    public async Task TheBoardCard_CarriesTheMark()
    {
        var h = await NewAsync();
        var designed = await h.FileAsync();
        var plain = await h.FileAsync(title: "another");
        await h.SetAsync(designed.Key, true);

        var board = Value(await h.Board.GetBoard(default));

        var card = board.Issues.Single(c => c.Key == designed.Key);
        Assert.True(card.Design);
        Assert.Equal(Now, card.DesignedAt);
        var other = board.Issues.Single(c => c.Key == plain.Key);
        Assert.False(other.Design);
        Assert.Null(other.DesignedAt);
    }

    [Fact]
    public async Task AnIssuesListCard_CarriesTheMark()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, true);

        var cards = Value(await h.Issues.SearchIssues(null, null, null, null, null, null, null, default));

        var card = cards.Single(c => c.Key == issue.Key);
        Assert.True(card.Design);
        Assert.Equal(Now, card.DesignedAt);
    }

    // ---- Filing ----

    [Fact]
    public async Task FilingMarked_BirthsItMarkedWithOneEvent()
    {
        var h = await NewAsync();

        var filed = Created(await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "task", "a thing", null, null, null, null, Design: true), default));

        Assert.True(filed.Design);
        Assert.Equal(Now, filed.DesignedAt);
        var row = await h.RowAsync(filed.Key);
        Assert.True(row.Design);
        Assert.Equal(Now, row.DesignedAt);
        var only = Assert.Single(await h.EventsAsync(filed.Key));
        Assert.Equal((false, true), Sides(only));
    }

    [Fact]
    public async Task FilingUnmarked_WritesNoDesignEvent()
    {
        var h = await NewAsync();

        var filed = Created(await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "task", "a thing", null, null, null, null, Design: false), default));

        Assert.False(filed.Design);
        Assert.Null(filed.DesignedAt);
        Assert.Empty(await h.EventsAsync(filed.Key));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AProgramNamingTheMarkAtFiling_Gets403BeforeTheProjectIsLookedUp(bool design)
    {
        var h = await NewAsync();
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        // A project that does not exist: a 404 here would mean the project was read first.
        var refusal = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId + 999, "task", "a thing", null, null, null, null, Design: design), default);

        var obj = Assert.IsType<ObjectResult>(refusal.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Contains("design mark", (string)obj.Value!);
        Assert.Empty(h.Db.Issues);
        Assert.Empty(h.Db.IssueEvents);
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    private static IssuePatchRequest Patch(string? description = null, string? specification = null) =>
        new(null, description, null, null, null, null, null, null, null, null, Specification: specification);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required IssueDesignController Design { get; init; }
        public required IssuesController Issues { get; init; }
        public required BoardController Board { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }

        public async Task<IssueDto> FileAsync(string type = "task", string title = "a thing", string? parentKey = null) =>
            Created(await Issues.CreateIssue(new IssueCreateRequest(ProjectId, type, title, null, parentKey, null, null), default));

        public async Task<IssueDto> SetAsync(string key, bool on) =>
            Value(await Design.PutIssueDesign(key, new DesignRequest(on), default));

        public async Task<IssueDto> ReadAsync(string key) => Value(await Issues.GetIssue(key, default));

        /// <summary>The row itself, which is what the projection is read against.</summary>
        public async Task<EfHatchIssue> RowAsync(string key)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            return await Db.Issues.AsNoTracking().WithKey(projectKey, number).FirstAsync();
        }

        /// <summary>The mark's own events (or another kind's), oldest first.</summary>
        public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(string key, string kind = EfHatchIssueEvent.DesignChanged) =>
            Value(await Thread.GetEvents(key, default))
                .Where(e => e.Kind == kind)
                .Reverse()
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
            Design = new IssueDesignController(db, actors, TestClaims.With(), caller, time),
            Issues = new IssuesController(db, new RankService(db), actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Board = new BoardController(db, actors, TestClaims.With(), time, TestClaims.DoneHorizon()),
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

    /// <summary>The two sides a <c>design_changed</c> event carries.</summary>
    private static (bool From, bool To) Sides(IssueEventDto e)
    {
        var payload = e.Payload!.Value;
        return (payload.GetProperty("from").GetBoolean(), payload.GetProperty("to").GetBoolean());
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedAtActionResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Reason(result.Result)}");

    /// <summary>The plain-text reason on a refusal - what the UI puts on screen.</summary>
    private static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
