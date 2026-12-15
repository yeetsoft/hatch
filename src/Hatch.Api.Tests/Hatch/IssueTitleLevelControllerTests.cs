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
/// What the title-level route writes, what it refuses to write twice, that the
/// level is each issue's own, and the property the design rests on: an API key
/// cannot set one. Nothing here keeps to the level - that is for later stories.
/// </summary>
public class IssueTitleLevelControllerTests
{
    // ---- Reading ----

    [Fact]
    public async Task ANewIssue_FiledByAPerson_ReadsTidy()
    {
        var h = await NewAsync();

        var issue = await h.FileAsync();

        Assert.Equal(TitleLevels.TidyName, issue.TitleLevel);
        Assert.Equal(TitleLevels.Tidy, (await h.RowAsync(issue.Key)).TitleLevel);
        Assert.Equal(TitleLevels.TidyName, (await h.ReadAsync(issue.Key)).TitleLevel);
    }

    [Fact]
    public async Task ANewIssue_FiledByAKey_ReadsTidy()
    {
        var h = await NewAsync();
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        var issue = await h.FileAsync();

        Assert.Equal(TitleLevels.TidyName, issue.TitleLevel);
    }

    [Fact]
    public async Task ARowWrittenWithoutTheColumn_ReadsTidy()
    {
        // The board files issues of its own on paths that never name a level,
        // and every issue filed before the column existed has the column's
        // default. Both are a row whose TitleLevel was never assigned.
        var h = await NewAsync();
        var row = new EfHatchIssue
        {
            ProjectId = h.ProjectId,
            Number = 900,
            Type = "task",
            Title = "made up by the board",
            StatusId = h.Db.Statuses.First().Id,
            Rank = 1000,
            CreatedBy = "the board",
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        h.Db.Add(row);
        await h.Db.SaveChangesAsync();

        Assert.Equal(TitleLevels.Tidy, row.TitleLevel);
        Assert.Equal(TitleLevels.TidyName, (await h.ReadAsync("AER-900")).TitleLevel);
        Assert.False(row.TitleStandIn);
        Assert.False((await h.ReadAsync("AER-900")).TitleStandIn);
    }

    // ---- The stand-in mark is no level ----

    [Fact]
    public async Task AMarkedIssue_ReadsTidyLikeAnyOther()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.MarkAsync(issue.Key);

        var read = await h.ReadAsync(issue.Key);

        Assert.True(read.TitleStandIn);
        Assert.Equal(TitleLevels.TidyName, read.TitleLevel);
    }

    [Theory]
    [InlineData(TitleLevels.RewriteName)]
    [InlineData(TitleLevels.LockedName)]
    [InlineData(TitleLevels.TidyName)]
    public async Task SettingTheLevelOnAMarkedIssue_LeavesTheMarkAsItWas(string name)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.MarkAsync(issue.Key);

        var set = await h.SetAsync(issue.Key, name);

        Assert.Equal(name, set.TitleLevel);
        Assert.True(set.TitleStandIn);
        Assert.True((await h.ReadAsync(issue.Key)).TitleStandIn);
        Assert.True((await h.RowAsync(issue.Key)).TitleStandIn);
    }

    // ---- Setting ----

    [Theory]
    [InlineData(TitleLevels.RewriteName, TitleLevels.Rewrite)]
    [InlineData(TitleLevels.LockedName, TitleLevels.Locked)]
    [InlineData(TitleLevels.TidyName, TitleLevels.Tidy)]
    public async Task ALevel_IsSetByName(string name, int level)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        if (level == TitleLevels.Tidy) await h.SetAsync(issue.Key, TitleLevels.LockedName);

        var set = await h.SetAsync(issue.Key, name);

        Assert.Equal(name, set.TitleLevel);
        Assert.Equal(name, (await h.ReadAsync(issue.Key)).TitleLevel);
        Assert.Equal(level, (await h.RowAsync(issue.Key)).TitleLevel);
    }

    [Fact]
    public async Task AnUnknownName_IsABadRequestThatListsTheThree_AndWritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var result = await h.TitleLevel.PutIssueTitleLevel(issue.Key, new TitleLevelRequest("frozen"), default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("\"frozen\" is not a title level - rewrite, tidy or locked", bad.Value);
        Assert.Empty(await h.EventsAsync(issue.Key));
        Assert.Equal(TitleLevels.Tidy, (await h.RowAsync(issue.Key)).TitleLevel);
    }

    [Fact]
    public async Task AnIssueThatIsNotThere_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>(
            (await h.TitleLevel.PutIssueTitleLevel("AER-404", new TitleLevelRequest("locked"), default)).Result);
    }

    // ---- The trail ----

    [Fact]
    public async Task AChange_WritesOneEventHoldingBothSidesByName()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, TitleLevels.LockedName);
        await h.SetAsync(issue.Key, TitleLevels.RewriteName);

        var events = await h.EventsAsync(issue.Key);
        Assert.Equal(2, events.Count);
        Assert.All(events, e => Assert.Equal("Nathan", e.Actor));
        Assert.Equal(("tidy", "locked"), Sides(events[0]));
        Assert.Equal(("locked", "rewrite"), Sides(events[1]));
    }

    [Fact]
    public async Task AChange_MovesTheUpdatedTime()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        h.Time.Advance(TimeSpan.FromHours(1));
        await h.SetAsync(issue.Key, TitleLevels.LockedName);

        Assert.Equal(Now.AddHours(1), (await h.RowAsync(issue.Key)).UpdatedAt);
    }

    [Fact]
    public async Task SettingTheLevelItAlreadyHolds_WritesNoEventAndLeavesTheUpdatedTime()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, TitleLevels.LockedName);

        var was = (await h.RowAsync(issue.Key)).UpdatedAt;
        h.Time.Advance(TimeSpan.FromHours(1));
        var again = await h.SetAsync(issue.Key, TitleLevels.LockedName);

        Assert.Equal(TitleLevels.LockedName, again.TitleLevel);
        Assert.Single(await h.EventsAsync(issue.Key));
        Assert.Equal(was, (await h.RowAsync(issue.Key)).UpdatedAt);
    }

    [Fact]
    public async Task SettingTidyOnAnIssueNeverSet_WritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, TitleLevels.TidyName);

        Assert.Empty(await h.EventsAsync(issue.Key));
    }

    // ---- The level is the issue's own ----

    [Fact]
    public async Task AChildUnderALockedParent_ReadsTidy()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        var story = await h.FileAsync("story", "the story", epic.Key);
        await h.SetAsync(epic.Key, TitleLevels.LockedName);

        Assert.Equal(TitleLevels.LockedName, (await h.ReadAsync(epic.Key)).TitleLevel);
        Assert.Equal(TitleLevels.TidyName, (await h.ReadAsync(story.Key)).TitleLevel);
        Assert.Equal(TitleLevels.Tidy, (await h.RowAsync(story.Key)).TitleLevel);
    }

    [Fact]
    public async Task AChildFiledUnderALockedParent_ReadsTidy()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        await h.SetAsync(epic.Key, TitleLevels.LockedName);

        var story = await h.FileAsync("story", "the story", epic.Key);

        Assert.Equal(TitleLevels.TidyName, story.TitleLevel);
    }

    [Fact]
    public void PlanImport_TakesNoLevel()
    {
        // POST /issues may name a level, as a person's call. Plan import is the
        // other way work comes in, and has no field for one.
        foreach (var request in new[] { typeof(ImportRequest), typeof(ParsedEpic), typeof(ParsedStory), typeof(ParsedTask) })
            Assert.DoesNotContain(
                request.GetProperties(),
                p => p.Name.Contains("TitleLevel", StringComparison.OrdinalIgnoreCase));
    }

    // ---- The edge that is cut ----

    [Fact]
    public void SettingIt_IsClosedToAnApiKey()
    {
        var guard = typeof(IssueTitleLevelController)
            .GetMethod(nameof(IssueTitleLevelController.PutIssueTitleLevel))!
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .SingleOrDefault();

        // No key accepted, and no class-level attribute to inherit one from.
        Assert.NotNull(guard);
        Assert.False(guard.AcceptKey);

        Assert.Empty(typeof(IssueTitleLevelController)
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false));
    }

    [Fact]
    public async Task AProgramCaller_GetsA403AndNothingIsWritten()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        var refusal = await h.TitleLevel.PutIssueTitleLevel(issue.Key, new TitleLevelRequest("locked"), default);

        var obj = Assert.IsType<ObjectResult>(refusal.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal("setting an issue's title level is a person's call, not an agent's", obj.Value);
        Assert.Equal(TitleLevels.Tidy, (await h.RowAsync(issue.Key)).TitleLevel);
        Assert.Empty(await h.EventsAsync(issue.Key));
    }

    [Fact]
    public async Task AProgramCaller_IsRefusedBeforeTheIssueIsLookedUp()
    {
        // The same sentence for an issue that is there and one that is not, and
        // for a name that is not a level: the answer tells a key nothing.
        var h = await NewAsync();
        var issue = await h.FileAsync();
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        var there = await h.TitleLevel.PutIssueTitleLevel(issue.Key, new TitleLevelRequest("locked"), default);
        var missing = await h.TitleLevel.PutIssueTitleLevel("AER-404", new TitleLevelRequest("locked"), default);
        var badName = await h.TitleLevel.PutIssueTitleLevel("AER-404", new TitleLevelRequest("frozen"), default);

        foreach (var result in new[] { there, missing, badName })
        {
            var obj = Assert.IsType<ObjectResult>(result.Result);
            Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
            Assert.Equal("setting an issue's title level is a person's call, not an agent's", obj.Value);
        }
    }

    // ---- Filing at a level ----

    private const string CreateRefusal = "choosing an issue's priority, pre-approval, local-model, title level or design mark is a person's call, not an agent's";

    private static IssueCreateRequest Filing(int projectId, string? level) =>
        new(projectId, "task", "a thing", null, null, null, null, TitleLevel: level);

    private static async Task<int> NextNumberAsync(Harness h) =>
        (await h.Db.Projects.AsNoTracking().FirstAsync(p => p.Id == h.ProjectId)).NextIssueNumber;

    /// <summary>The key a test files as, when it wants the caller to be a program rather than a person.</summary>
    private static EfApiKey AProgram() => new()
    {
        Name = "a-runner",
        Hash = [1],
        Prefix = "hatch_ak_x",
        CreatedAt = Now,
    };

    [Theory]
    [InlineData(TitleLevels.RewriteName, TitleLevels.Rewrite)]
    [InlineData(TitleLevels.LockedName, TitleLevels.Locked)]
    [InlineData(TitleLevels.TidyName, TitleLevels.Tidy)]
    public async Task FilingAtALevel_BirthsItThere_WithNoLevelEvent(string name, int level)
    {
        var h = await NewAsync();

        var filed = Created(await h.Issues.CreateIssue(Filing(h.ProjectId, name), default));

        Assert.Equal(name, filed.TitleLevel);
        Assert.False(filed.TitleStandIn);
        Assert.Equal(name, (await h.ReadAsync(filed.Key)).TitleLevel);
        var row = await h.RowAsync(filed.Key);
        Assert.Equal(level, row.TitleLevel);
        Assert.False(row.TitleStandIn);
        Assert.Empty(await h.EventsAsync(filed.Key));
        Assert.Contains(await h.Db.IssueEvents.ToListAsync(), e => e.Kind == EfHatchIssueEvent.Created);
    }

    [Fact]
    public async Task FilingWithNoLevel_BirthsItTidy()
    {
        var h = await NewAsync();

        var filed = Created(await h.Issues.CreateIssue(Filing(h.ProjectId, null), default));

        Assert.Equal(TitleLevels.TidyName, filed.TitleLevel);
        Assert.Equal(TitleLevels.Tidy, (await h.RowAsync(filed.Key)).TitleLevel);
    }

    [Fact]
    public async Task FilingAtABadName_Is400WithTheSentenceThePutGives_AndUsesNoNumber()
    {
        var h = await NewAsync();
        var before = await NextNumberAsync(h);

        var result = await h.Issues.CreateIssue(Filing(h.ProjectId, "frozen"), default);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("\"frozen\" is not a title level - rewrite, tidy or locked", bad.Value);
        Assert.Empty(h.Db.Issues);
        Assert.Equal(before, await NextNumberAsync(h));
    }

    [Theory]
    [InlineData(TitleLevels.TidyName)]
    [InlineData(TitleLevels.LockedName)]
    [InlineData("frozen")]
    public async Task AKeyNamingALevelAtFiling_Gets403_AndNothingIsFiled(string name)
    {
        var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = AProgram();
        var before = await NextNumberAsync(h);

        var result = await h.Issues.CreateIssue(Filing(h.ProjectId, name), default);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal(CreateRefusal, obj.Value);
        Assert.Empty(h.Db.Issues);
        Assert.Equal(before, await NextNumberAsync(h));
    }

    [Fact]
    public async Task AKeylessRunnerNamingALevelAtFiling_Gets403_AndNothingIsFiled()
    {
        var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        var result = await h.Issues.CreateIssue(Filing(h.ProjectId, TitleLevels.RewriteName), default);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal(CreateRefusal, obj.Value);
        Assert.Empty(h.Db.Issues);
    }

    [Fact]
    public async Task AKeyFilingWithNoLevel_IsNotRefused_AndBirthsItTidy()
    {
        var h = await NewAsync();
        h.BecomeAKey();

        var filed = Created(await h.Issues.CreateIssue(Filing(h.ProjectId, null), default));

        Assert.Equal(TitleLevels.TidyName, filed.TitleLevel);
    }

    [Fact]
    public async Task AnIssueFiledLocked_RefusesAKeysRetitleFromItsFirstMoment()
    {
        var h = await NewAsync();
        var filed = Created(await h.Issues.CreateIssue(Filing(h.ProjectId, TitleLevels.LockedName), default));
        h.BecomeAKey();

        var result = await h.Issues.PatchIssue(
            filed.Key, new IssuePatchRequest("a session's title", null, null, null, null, null, null, null, null, null), default);

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal("this issue's title is locked - changing it is a person's call, not an agent's", refused.Value);
        h.Db.ChangeTracker.Clear();
        Assert.Equal("a thing", (await h.ReadAsync(filed.Key)).Title);
    }

    [Fact]
    public async Task APersonWithNoApproverOnTheProject_MayNameAnyOfTheThreeAtFiling()
    {
        var h = await NewAsync();

        foreach (var name in new[] { TitleLevels.RewriteName, TitleLevels.LockedName, TitleLevels.TidyName })
            Assert.Equal(name, Created(await h.Issues.CreateIssue(Filing(h.ProjectId, name), default)).TitleLevel);
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required IssueTitleLevelController TitleLevel { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }

        public async Task<IssueDto> FileAsync(string type = "task", string title = "a thing", string? parentKey = null) =>
            Created(await Issues.CreateIssue(new IssueCreateRequest(ProjectId, type, title, null, parentKey, null, null), default));

        public void BecomeAKey()
        {
            Caller.Person = null;
            Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");
        }

        public async Task<IssueDto> SetAsync(string key, string level) =>
            Value(await TitleLevel.PutIssueTitleLevel(key, new TitleLevelRequest(level), default));

        public async Task<IssueDto> ReadAsync(string key) => Value(await Issues.GetIssue(key, default));

        /// <summary>The row itself, which is what the projection is read against.</summary>
        /// <summary>Marks the issue's title as one the board made up, the way the filing paths do.</summary>
        public async Task MarkAsync(string key)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.TitleStandIn = true;
            await Db.SaveChangesAsync();
        }

        public async Task<EfHatchIssue> RowAsync(string key)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            return await Db.Issues.AsNoTracking().WithKey(projectKey, number).FirstAsync();
        }

        /// <summary>The level's own events, oldest first.</summary>
        public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(string key) =>
            Value(await Thread.GetEvents(key, default))
                .Where(e => e.Kind == EfHatchIssueEvent.TitleLevelChanged)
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
            TitleLevel = new IssueTitleLevelController(db, actors, TestClaims.With(), caller, time),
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

        /// <summary>Local mode's third lane: the person at the machine, or a runner that named itself. Null is every install with a wall.</summary>
        public Actor? Local { get; set; }

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);

        public Task<bool> IsProgramAsync(CancellationToken ct) =>
            Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? Local?.Name ?? CallerIdentity.Unattributed);
    }

    /// <summary>The two sides a <c>title_level_changed</c> event carries, by name.</summary>
    private static (string From, string To) Sides(IssueEventDto e)
    {
        var payload = e.Payload!.Value;
        return (payload.GetProperty("from").GetString()!, payload.GetProperty("to").GetString()!);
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
