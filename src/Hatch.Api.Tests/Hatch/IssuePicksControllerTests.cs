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
/// The planning pick and the coding pick on an issue: what they accept, what
/// they refuse, what they write in the trail, and that a key cannot set one.
/// </summary>
public class IssuePicksControllerTests
{
    // ---- Setting, changing, clearing ----

    [Theory]
    [InlineData("haiku")]
    [InlineData("sonnet")]
    [InlineData("opus")]
    public async Task APlanningModel_IsSetAndReadBack(string model)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var patched = await h.SetAsync(issue.Key, new IssuePicksRequest(model, null, null, null));

        Assert.Equal(model, patched.PlanningModel);
        Assert.Null(patched.PlanningEffort);
        Assert.Null(patched.CodingModel);
        Assert.Null(patched.CodingEffort);
    }

    [Fact]
    public async Task EachOfTheFourFields_IsSetAndReadBack()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var patched = await h.SetAsync(issue.Key, new IssuePicksRequest("opus", "max", "sonnet", "low"));
        var read = await h.ReadAsync(issue.Key);

        foreach (var dto in new[] { patched, read })
        {
            Assert.Equal("opus", dto.PlanningModel);
            Assert.Equal("max", dto.PlanningEffort);
            Assert.Equal("sonnet", dto.CodingModel);
            Assert.Equal("low", dto.CodingEffort);
            Assert.Equal("Nathan", dto.PlanningPickBy);
            Assert.Equal("Nathan", dto.CodingPickBy);
        }
    }

    [Fact]
    public async Task AValue_IsTrimmed()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var patched = await h.SetAsync(issue.Key, new IssuePicksRequest(" opus ", " high ", null, null));

        Assert.Equal("opus", patched.PlanningModel);
        Assert.Equal("high", patched.PlanningEffort);
    }

    [Fact]
    public async Task ANullField_LeavesTheOthersAlone()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, new IssuePicksRequest("opus", "max", "sonnet", "low"));
        var patched = await h.SetAsync(issue.Key, new IssuePicksRequest("haiku", null, null, null));

        Assert.Equal("haiku", patched.PlanningModel);
        Assert.Equal("max", patched.PlanningEffort);
        Assert.Equal("sonnet", patched.CodingModel);
        Assert.Equal("low", patched.CodingEffort);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EmptyOrWhitespace_ClearsAField(string blank)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, new IssuePicksRequest("opus", "max", "sonnet", "low"));
        var patched = await h.SetAsync(issue.Key, new IssuePicksRequest(blank, null, null, blank));

        Assert.Null(patched.PlanningModel);
        Assert.Equal("max", patched.PlanningEffort);
        Assert.Equal("sonnet", patched.CodingModel);
        Assert.Null(patched.CodingEffort);
        // Cleared means null in the column, not an empty string.
        var stored = await h.Db.Issues.AsNoTracking().SingleAsync();
        Assert.Null(stored.PlanningModel);
        Assert.Null(stored.CodingEffort);
    }

    [Fact]
    public async Task PlanningAndCoding_AreIndependent()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var patched = await h.SetAsync(issue.Key, new IssuePicksRequest(null, null, "opus", "high"));

        Assert.Null(patched.PlanningModel);
        Assert.Null(patched.PlanningEffort);
        Assert.Null(patched.PlanningPickBy);
        Assert.Equal("opus", patched.CodingModel);
        Assert.Equal("high", patched.CodingEffort);
        Assert.Equal("Nathan", patched.CodingPickBy);
    }

    [Fact]
    public async Task APickBy_MovesOnlyForTheSideChanged()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, new IssuePicksRequest("opus", null, null, null), "Ada");
        var patched = await h.SetAsync(issue.Key, new IssuePicksRequest(null, null, "sonnet", null), "Grace");

        Assert.Equal("Ada", patched.PlanningPickBy);
        Assert.Equal("Grace", patched.CodingPickBy);
    }

    // ---- The trail ----

    [Fact]
    public async Task AChange_WritesOneEventPerSide_WithOldAndNewValues()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, new IssuePicksRequest("sonnet", "low", null, null));
        await h.SetAsync(issue.Key, new IssuePicksRequest("opus", "low", "haiku", "high"));

        var planning = await h.EventsAsync(issue.Key, EfHatchIssueEvent.PlanningPickChanged);
        var coding = await h.EventsAsync(issue.Key, EfHatchIssueEvent.CodingPickChanged);

        Assert.Equal(2, planning.Count);
        Assert.Equal("Nathan", planning[1].Actor);
        Assert.Equal(("sonnet", "opus"), Pair(planning[1], "model"));
        // The effort did not change on the second write, so it is not in that event.
        Assert.False(planning[1].Payload!.Value.TryGetProperty("effort", out _));
        Assert.Equal((null, "low"), Pair(planning[0], "effort"));

        var only = Assert.Single(coding);
        Assert.Equal((null, "haiku"), Pair(only, "model"));
        Assert.Equal((null, "high"), Pair(only, "effort"));
    }

    [Fact]
    public async Task ASideNotChanged_WritesNoEventForIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, new IssuePicksRequest("opus", null, null, null));

        Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.PlanningPickChanged));
        Assert.Empty(await h.EventsAsync(issue.Key, EfHatchIssueEvent.CodingPickChanged));
    }

    [Fact]
    public async Task ClearingAPick_WritesAnEventWithANullTo()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, new IssuePicksRequest(null, null, "opus", null));
        await h.SetAsync(issue.Key, new IssuePicksRequest(null, null, "", null));

        var coding = await h.EventsAsync(issue.Key, EfHatchIssueEvent.CodingPickChanged);
        Assert.Equal(("opus", null), Pair(coding[1], "model"));
    }

    [Fact]
    public async Task TheSameValue_WritesNoEvent_AndLeavesUpdatedAtAlone()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new IssuePicksRequest("opus", "high", "sonnet", "low"));
        var before = await h.ReadAsync(issue.Key);

        h.Time.Advance(TimeSpan.FromHours(1));
        var again = await h.SetAsync(issue.Key, new IssuePicksRequest("opus", "high", "sonnet", "low"), "Grace");
        // A clear of a field already clear changes nothing either.
        var blank = await h.FileAsync();
        await h.SetAsync(blank.Key, new IssuePicksRequest("opus", null, null, null));
        var blankBefore = await h.ReadAsync(blank.Key);
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.SetAsync(blank.Key, new IssuePicksRequest(null, "  ", "", null), "Grace");
        Assert.Equal(blankBefore.UpdatedAt, (await h.ReadAsync(blank.Key)).UpdatedAt);
        Assert.Single(await h.EventsAsync(blank.Key, EfHatchIssueEvent.PlanningPickChanged));
        Assert.Empty(await h.EventsAsync(blank.Key, EfHatchIssueEvent.CodingPickChanged));

        Assert.Equal(before.UpdatedAt, again.UpdatedAt);
        Assert.Equal(before.UpdatedAt, (await h.ReadAsync(issue.Key)).UpdatedAt);
        Assert.Equal("Nathan", again.PlanningPickBy);
        Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.PlanningPickChanged));
        Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.CodingPickChanged));
    }

    [Fact]
    public async Task AChange_MovesUpdatedAt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        h.Time.Advance(TimeSpan.FromHours(1));
        var patched = await h.SetAsync(issue.Key, new IssuePicksRequest("opus", null, null, null));

        Assert.Equal(h.Time.GetUtcNow(), patched.UpdatedAt);
    }

    // ---- Refusals ----

    [Theory]
    [InlineData("gpt-5")]
    [InlineData("fable")]
    [InlineData("claude-opus-5")]
    [InlineData("OPUS ")]
    public async Task ABadModel_Is400_AndWritesNothing_EvenWithAGoodFieldBesideIt(string bad)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        if (bad == "OPUS ") bad = "Opus!";

        var result = await h.Picks.PatchIssuePicks(issue.Key, new IssuePicksRequest("sonnet", "high", bad, "low"), default);

        var refused = Assert.IsType<BadRequestObjectResult>(result.Result);
        var sentence = Assert.IsType<string>(refused.Value);
        Assert.Contains("haiku, sonnet, opus", sentence);
        await h.AssertUntouchedAsync(issue.Key);
    }

    [Fact]
    public async Task ABadModel_SaysAPickIsATier_NotAPinnedId()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var result = await h.Picks.PatchIssuePicks(issue.Key, new IssuePicksRequest("claude-opus-5", null, null, null), default);

        var sentence = Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Contains("tier", sentence);
        Assert.Contains("pinned id", sentence);
    }

    [Theory]
    [InlineData("extreme")]
    [InlineData("HIGH")]
    public async Task ABadEffort_Is400_AndWritesNothing_EvenWithAGoodFieldBesideIt(string bad)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var result = await h.Picks.PatchIssuePicks(issue.Key, new IssuePicksRequest("opus", null, null, bad), default);

        var refused = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("low, medium, high, xhigh, max", Assert.IsType<string>(refused.Value));
        await h.AssertUntouchedAsync(issue.Key);
    }

    [Fact]
    public async Task AnUnknownKey_Is404()
    {
        var h = await NewAsync();

        var result = await h.Picks.PatchIssuePicks("AER-9999", new IssuePicksRequest("opus", null, null, null), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    // ---- Who may write ----

    [Fact]
    public async Task AnApiKey_IsRefused_AndChangesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var caller = new StubCallerIdentity { Key = new EfApiKey { Name = "Claude", Prefix = "hatch_ak_abc", Hash = [], CreatedAt = Now } };
        var picks = Writing(h.Db, caller, browser: true, h.Time);

        var refusal = await picks.PatchIssuePicks(issue.Key, new IssuePicksRequest("opus", "max", "opus", "max"), default);

        AssertRefused(refusal.Result);
        await h.AssertUntouchedAsync(issue.Key);
    }

    [Fact]
    public async Task AKeylessRunner_IsRefused_AndChangesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var caller = new StubCallerIdentity { Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner") };
        var picks = Writing(h.Db, caller, browser: true, h.Time);

        var refusal = await picks.PatchIssuePicks(issue.Key, new IssuePicksRequest("opus", null, null, null), default);

        AssertRefused(refusal.Result);
        await h.AssertUntouchedAsync(issue.Key);
    }

    [Fact]
    public async Task APersonWithNoSecFetchMode_IsRefused_AndChangesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var picks = Writing(h.Db, new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } }, browser: false, h.Time);

        var refusal = await picks.PatchIssuePicks(issue.Key, new IssuePicksRequest("opus", null, null, null), default);

        AssertRefused(refusal.Result);
        await h.AssertUntouchedAsync(issue.Key);
    }

    private static void AssertRefused(IActionResult? result)
    {
        var refused = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal(PlaybookWrites.Sentence, refused.Value);
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required IssuePicksController Picks { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public required StubCallerIdentity Caller { get; init; }

        public async Task<IssueDto> FileAsync() =>
            Created(await Issues.CreateIssue(new IssueCreateRequest(ProjectId, "task", "a thing", null, null, null, null), default));

        public async Task<IssueDto> SetAsync(string key, IssuePicksRequest request, string? as_ = null)
        {
            if (as_ is not null) Caller.Person = new EfPerson { Name = as_, CreatedAt = Now, UpdatedAt = Now };
            return Value(await Picks.PatchIssuePicks(key, request, default));
        }

        public async Task<IssueDto> ReadAsync(string key) => Value(await Issues.GetIssue(key, default));

        /// <summary>One kind of pick event, in the order they were written.</summary>
        public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(string key, string kind) =>
            Value(await Thread.GetEvents(key, default)).Where(e => e.Kind == kind).Reverse().ToList();

        /// <summary>No pick, no pick-by and no pick event: nothing was written.</summary>
        public async Task AssertUntouchedAsync(string key)
        {
            var after = await ReadAsync(key);
            Assert.Null(after.PlanningModel);
            Assert.Null(after.PlanningEffort);
            Assert.Null(after.PlanningPickBy);
            Assert.Null(after.CodingModel);
            Assert.Null(after.CodingEffort);
            Assert.Null(after.CodingPickBy);
            Assert.Empty(await EventsAsync(key, EfHatchIssueEvent.PlanningPickChanged));
            Assert.Empty(await EventsAsync(key, EfHatchIssueEvent.CodingPickChanged));
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var hatch = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(hatch);
        db.Add(new EfHatchStatus { Name = "inbox", SortOrder = 10 });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };

        return new Harness
        {
            Db = db,
            Picks = Writing(db, caller, browser: true, time),
            Issues = new IssuesController(db, new RankService(db), new StubActorDirectory(), TestClaims.With(), caller, time, new ProjectAccess(db, new StubActorDirectory())),
            Thread = new IssueThreadController(db, caller, time),
            Time = time,
            ProjectId = hatch.Id,
            Caller = caller,
        };
    }

    private static IssuePicksController Writing(HatchContext db, StubCallerIdentity caller, bool browser, TimeProvider time)
    {
        var http = new DefaultHttpContext();
        if (browser) http.Request.Headers["Sec-Fetch-Mode"] = "navigate";
        return new IssuePicksController(db, new StubActorDirectory(), TestClaims.With(), caller, time)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };
    }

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

    /// <summary>The <c>from</c> and <c>to</c> of one field of a pick event.</summary>
    private static (string? From, string? To) Pair(IssueEventDto e, string field)
    {
        var side = e.Payload!.Value.GetProperty(field);
        return (side.GetProperty("from").GetString(), side.GetProperty("to").GetString());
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
