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
/// they refuse, what they write in the trail, and what a key may do with one.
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
        var picks = Writing(h.Db, ApiKey(), browser: true, h.Time);

        var refusal = await picks.PatchIssuePicks(issue.Key, new IssuePicksRequest("opus", "max", "opus", "max"), default);

        AssertForbidden(refusal.Result, PickWrites.OffSentence("AER"));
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

        AssertForbidden(refusal.Result, PickWrites.OffSentence("AER"));
        await h.AssertUntouchedAsync(issue.Key);
    }

    [Fact]
    public async Task APersonWithNoSecFetchMode_IsRefused_AndChangesNothing()
    {
        var h = await NewAsync();
        await h.LetKeysPickAsync();
        var issue = await h.FileAsync();
        var picks = Writing(h.Db, new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } }, browser: false, h.Time);

        var refusal = await picks.PatchIssuePicks(issue.Key, new IssuePicksRequest("opus", null, null, null), default);

        AssertForbidden(refusal.Result, PlaybookWrites.Sentence);
        await h.AssertUntouchedAsync(issue.Key);
    }

    [Fact]
    public async Task APerson_RaisesAndClears_WithTheSettingOn()
    {
        var h = await NewAsync();
        await h.LetKeysPickAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new IssuePicksRequest("haiku", "low", null, null));

        var raised = await h.SetAsync(issue.Key, new IssuePicksRequest("opus", "max", null, null));
        var cleared = await h.SetAsync(issue.Key, new IssuePicksRequest("", "", null, null));

        Assert.Equal("opus", raised.PlanningModel);
        Assert.Null(cleared.PlanningModel);
        Assert.Null(cleared.PlanningEffort);
    }

    // ---- A key, where the owner turned it on ----

    [Fact]
    public async Task AKey_SetsAPickWhereThereIsNone()
    {
        var h = await NewAsync();
        await h.LetKeysPickAsync();
        var issue = await h.FileAsync();

        var patched = await h.KeySetAsync(issue.Key, new IssuePicksRequest("opus", "max", "sonnet", "low"));

        Assert.Equal("opus", patched.PlanningModel);
        Assert.Equal("max", patched.PlanningEffort);
        Assert.Equal("sonnet", patched.CodingModel);
        Assert.Equal("low", patched.CodingEffort);
        Assert.Equal("Claude", patched.PlanningPickBy);
        Assert.Equal("Claude", patched.CodingPickBy);
        var planning = Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.PlanningPickChanged));
        Assert.Equal("Claude", planning.Actor);
        Assert.Equal((null, "opus"), Pair(planning, "model"));
    }

    [Fact]
    public async Task AKey_LowersAPick()
    {
        var h = await NewAsync();
        await h.LetKeysPickAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new IssuePicksRequest("opus", "max", null, null));

        var patched = await h.KeySetAsync(issue.Key, new IssuePicksRequest("sonnet", "medium", null, null));

        Assert.Equal("sonnet", patched.PlanningModel);
        Assert.Equal("medium", patched.PlanningEffort);
        Assert.Equal("Claude", patched.PlanningPickBy);
    }

    [Fact]
    public async Task AKey_SendingTheHeldValue_WritesNothing()
    {
        var h = await NewAsync();
        await h.LetKeysPickAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new IssuePicksRequest("opus", "high", null, null));
        var before = await h.ReadAsync(issue.Key);

        h.Time.Advance(TimeSpan.FromHours(1));
        var again = await h.KeySetAsync(issue.Key, new IssuePicksRequest("opus", "high", null, null));

        Assert.Equal("Nathan", again.PlanningPickBy);
        Assert.Equal(before.UpdatedAt, again.UpdatedAt);
        Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.PlanningPickChanged));
    }

    /// <summary>One raise or clear per field, each beside a lowering that must not land either.</summary>
    [Theory]
    [InlineData("opus", null, "haiku", null, "planningModel")]
    [InlineData("haiku", "max", null, null, "planningEffort")]
    [InlineData("haiku", null, "opus", null, "codingModel")]
    [InlineData("haiku", null, null, "max", "codingEffort")]
    [InlineData("", null, "haiku", null, "planningModel")]
    [InlineData("haiku", "  ", null, null, "planningEffort")]
    [InlineData("haiku", null, "", null, "codingModel")]
    [InlineData("haiku", null, null, "", "codingEffort")]
    public async Task AKeysRaiseOrClear_Is403_AndWritesNothing(
        string? planningModel, string? planningEffort, string? codingModel, string? codingEffort, string named)
    {
        var h = await NewAsync();
        await h.LetKeysPickAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new IssuePicksRequest("sonnet", "medium", "sonnet", "medium"));
        var before = await h.ReadAsync(issue.Key);

        h.Time.Advance(TimeSpan.FromHours(1));
        var picks = Writing(h.Db, ApiKey(), browser: false, h.Time);
        var result = await picks.PatchIssuePicks(
            issue.Key, new IssuePicksRequest(planningModel, planningEffort, codingModel, codingEffort), default);

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        var sentence = Assert.IsType<string>(refused.Value);
        Assert.StartsWith("a key may only set a pick where there is none or lower one - ", sentence);
        Assert.Contains(named, sentence);

        var after = await h.ReadAsync(issue.Key);
        Assert.Equal(("sonnet", "medium", "sonnet", "medium"), (after.PlanningModel, after.PlanningEffort, after.CodingModel, after.CodingEffort));
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.PlanningPickChanged));
        Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.CodingPickChanged));
    }

    [Theory]
    [InlineData("fable", null)]
    [InlineData("claude-opus-5", null)]
    [InlineData(null, "extreme")]
    public async Task AKeysBadValue_Is400_AndWritesNothing_EvenWithAGoodFieldBesideIt(string? model, string? effort)
    {
        var h = await NewAsync();
        await h.LetKeysPickAsync();
        var issue = await h.FileAsync();
        var picks = Writing(h.Db, ApiKey(), browser: false, h.Time);

        var result = await picks.PatchIssuePicks(issue.Key, new IssuePicksRequest("sonnet", "low", model, effort), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        await h.AssertUntouchedAsync(issue.Key);
    }

    // ---- Filing with picks ----

    [Fact]
    public async Task APersonsFiling_SavesThePicks_WithTheirEvents()
    {
        var h = await NewAsync();

        var filed = Created(await h.Issues.CreateIssue(h.Filing("opus", "high", "sonnet", null), default));
        var read = await h.ReadAsync(filed.Key);

        Assert.Equal(("opus", "high", "sonnet", null), (read.PlanningModel, read.PlanningEffort, read.CodingModel, read.CodingEffort));
        Assert.Equal("Nathan", read.PlanningPickBy);
        var planning = Assert.Single(await h.EventsAsync(filed.Key, EfHatchIssueEvent.PlanningPickChanged));
        Assert.Equal((null, "opus"), Pair(planning, "model"));
        Assert.Equal((null, "high"), Pair(planning, "effort"));
        Assert.Single(await h.EventsAsync(filed.Key, EfHatchIssueEvent.CodingPickChanged));
    }

    [Fact]
    public async Task AKeysFiling_IsRefusedWhereTheSettingIsOff_AndFilesNothing()
    {
        var h = await NewAsync();
        h.BecomeKey();

        var result = await h.Issues.CreateIssue(h.Filing("haiku", null, null, null), default);

        AssertForbidden(result.Result, PickWrites.OffSentence("AER"));
        Assert.Empty(h.Db.Issues);
    }

    [Fact]
    public async Task AKeysFiling_WithTheSettingOn_SavesThePicks()
    {
        var h = await NewAsync();
        await h.LetKeysPickAsync();
        h.BecomeKey();

        var filed = Created(await h.Issues.CreateIssue(h.Filing(null, null, "opus", "low"), default));

        Assert.Equal(("opus", "low"), (filed.CodingModel, filed.CodingEffort));
        Assert.Equal("Claude", filed.CodingPickBy);
        Assert.Null(filed.PlanningPickBy);
        Assert.Single(await h.EventsAsync(filed.Key, EfHatchIssueEvent.CodingPickChanged));
        Assert.Empty(await h.EventsAsync(filed.Key, EfHatchIssueEvent.PlanningPickChanged));
    }

    [Theory]
    [InlineData("", null, 403)]
    [InlineData("fable", null, 400)]
    [InlineData("claude-opus-5", null, 400)]
    [InlineData("sonnet", "extreme", 400)]
    public async Task AKeysBadFiling_IsRefused_AndFilesNothing(string model, string? effort, int status)
    {
        var h = await NewAsync();
        await h.LetKeysPickAsync();
        h.BecomeKey();

        var result = await h.Issues.CreateIssue(h.Filing(model, effort, "haiku", null), default);

        Assert.Equal(status, Assert.IsAssignableFrom<ObjectResult>(result.Result).StatusCode);
        Assert.Empty(h.Db.Issues);
    }

    [Fact]
    public async Task AKeysFiling_WithNoPick_NeedsNoSetting()
    {
        var h = await NewAsync();
        h.BecomeKey();

        var filed = await h.FileAsync();

        Assert.Null(filed.PlanningModel);
    }

    private static StubCallerIdentity ApiKey() =>
        new() { Key = new EfApiKey { Name = "Claude", Prefix = "hatch_ak_abc", Hash = [], CreatedAt = Now } };

    private static void AssertForbidden(IActionResult? result, string sentence)
    {
        var refused = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal(sentence, refused.Value);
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

        public IssueCreateRequest Filing(string? planningModel, string? planningEffort, string? codingModel, string? codingEffort) =>
            new(ProjectId, "task", "a thing", null, null, null, null,
                PlanningModel: planningModel, PlanningEffort: planningEffort,
                CodingModel: codingModel, CodingEffort: codingEffort);

        public async Task LetKeysPickAsync()
        {
            (await Db.Projects.SingleAsync()).KeysPickModels = true;
            await Db.SaveChangesAsync();
        }

        /// <summary>Makes the harness's own caller a key, for the routes built over it.</summary>
        public void BecomeKey()
        {
            Caller.Person = null;
            Caller.Key = ApiKey().Key;
        }

        public async Task<IssueDto> KeySetAsync(string key, IssuePicksRequest request) =>
            Value(await Writing(Db, ApiKey(), browser: false, Time).PatchIssuePicks(key, request, default));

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
            Issues = new IssuesController(db, new RankService(db), new StubActorDirectory(), TestClaims.With(), caller, time, new ProjectAccess(db, new StubActorDirectory()))
            {
                ControllerContext = Context(browser: true),
            },
            Thread = new IssueThreadController(db, caller, time),
            Time = time,
            ProjectId = hatch.Id,
            Caller = caller,
        };
    }

    private static IssuePicksController Writing(HatchContext db, StubCallerIdentity caller, bool browser, TimeProvider time)
        => new(db, new StubActorDirectory(), TestClaims.With(), caller, time)
        {
            ControllerContext = Context(browser),
        };

    private static ControllerContext Context(bool browser)
    {
        var http = new DefaultHttpContext();
        if (browser) http.Request.Headers["Sec-Fetch-Mode"] = "navigate";
        return new ControllerContext { HttpContext = http };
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
