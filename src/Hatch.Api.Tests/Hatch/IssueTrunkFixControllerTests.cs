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
/// What ticking and clearing write, what it refuses, that nothing is written
/// twice - and the property the edge rests on, which is that an API key cannot
/// name the issue that fixes the trunk.
/// </summary>
public class IssueTrunkFixControllerTests
{
    private const string Refusal = "naming the issue that fixes the trunk is a person's call, not an agent's";

    // ---- Ticking ----

    [Fact]
    public async Task Ticking_NamesTheIssueOnEveryFailingTrunkOfItsProject_AndNoOtherProjects()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var set = await h.SetAsync(issue.Key, true);

        Assert.Equal(issue.Key, h.FixKeyOf("main", h.RepoA));
        Assert.Equal(issue.Key, h.FixKeyOf("release", h.RepoA));
        Assert.Equal(issue.Key, h.FixKeyOf("main", h.RepoB));
        Assert.Null(h.FixKeyOf("main", h.PassingRepo));
        Assert.Null(h.FixKeyOf("main", h.OtherProjectRepo));
        Assert.Equal(3, set.TrunkFix!.Count);

        var events = await h.EventsAsync(issue.Key);
        Assert.Equal(3, events.Count);
        Assert.All(events, e =>
        {
            Assert.Equal("Nathan", e.Actor);
            Assert.Equal("ticked", Why(e));
            Assert.Null(From(e));
            Assert.Equal(issue.Key, To(e));
        });
    }

    [Fact]
    public async Task TickingASecondIssue_TakesTheNameFromTheFirst()
    {
        var h = await NewAsync();
        var first = await h.FileAsync();
        var second = await h.FileAsync(title: "another");
        await h.SetAsync(first.Key, true);

        await h.SetAsync(second.Key, true);

        Assert.Equal(second.Key, h.FixKeyOf("main", h.RepoA));
        Assert.Equal(second.Key, h.FixKeyOf("release", h.RepoA));
        Assert.Equal(second.Key, h.FixKeyOf("main", h.RepoB));

        var firstEvents = await h.EventsAsync(first.Key);
        Assert.Equal(6, firstEvents.Count);
        Assert.Equal(3, firstEvents.Count(e => Why(e) == "replaced" && To(e) is null && From(e) == first.Key));

        var secondEvents = await h.EventsAsync(second.Key);
        Assert.Equal(3, secondEvents.Count);
        Assert.All(secondEvents, e => Assert.Equal("ticked", Why(e)));
    }

    [Fact]
    public async Task TickingTheFirstAgain_TakesTheNameBack()
    {
        var h = await NewAsync();
        var first = await h.FileAsync();
        var second = await h.FileAsync(title: "another");
        await h.SetAsync(first.Key, true);
        await h.SetAsync(second.Key, true);

        await h.SetAsync(first.Key, true);

        Assert.Equal(first.Key, h.FixKeyOf("main", h.RepoA));
        Assert.Equal(first.Key, h.FixKeyOf("release", h.RepoA));
        Assert.Equal(first.Key, h.FixKeyOf("main", h.RepoB));
    }

    [Fact]
    public async Task TickingTwice_WritesNothingTheSecondTime()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, true);
        var was = (await h.RowAsync(issue.Key)).UpdatedAt;
        h.Time.Advance(TimeSpan.FromHours(1));

        await h.SetAsync(issue.Key, true);

        Assert.Equal(3, (await h.EventsAsync(issue.Key)).Count);
        Assert.Equal(was, (await h.RowAsync(issue.Key)).UpdatedAt);
    }

    [Fact]
    public async Task Ticking_MovesUpdatedAt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        h.Time.Advance(TimeSpan.FromHours(1));

        await h.SetAsync(issue.Key, true);

        Assert.Equal(Now.AddHours(1), (await h.RowAsync(issue.Key)).UpdatedAt);
    }

    // ---- Clearing ----

    [Fact]
    public async Task Clearing_LetsGoOfEveryTrunkTheIssueFixes()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, true);

        var cleared = await h.SetAsync(issue.Key, false);

        Assert.Null(cleared.TrunkFix);
        Assert.Null(h.FixKeyOf("main", h.RepoA));
        Assert.Null(h.FixKeyOf("release", h.RepoA));
        Assert.Null(h.FixKeyOf("main", h.RepoB));
        var undone = (await h.EventsAsync(issue.Key)).Where(e => Why(e) == "unticked").ToList();
        Assert.Equal(3, undone.Count);
        Assert.All(undone, e =>
        {
            Assert.Equal(issue.Key, From(e));
            Assert.Null(To(e));
        });
    }

    [Fact]
    public async Task Clearing_WorksOnAFinishedIssue()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, true);
        await h.MoveAsync(issue.Key, "done");

        await h.SetAsync(issue.Key, false);

        Assert.Null(h.FixKeyOf("main", h.RepoA));
        Assert.Equal(3, (await h.EventsAsync(issue.Key)).Count(e => Why(e) == "unticked"));
    }

    [Fact]
    public async Task Clearing_WhatIsNotNamed_WritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var other = await h.FileAsync(title: "another");
        await h.SetAsync(other.Key, true);
        var was = (await h.RowAsync(issue.Key)).UpdatedAt;
        h.Time.Advance(TimeSpan.FromHours(1));

        await h.SetAsync(issue.Key, false);

        Assert.Empty(await h.EventsAsync(issue.Key));
        Assert.Equal(was, (await h.RowAsync(issue.Key)).UpdatedAt);
        Assert.Equal(other.Key, h.FixKeyOf("main", h.RepoA));
    }

    [Fact]
    public async Task Clearing_WorksOnAnEpicAndWhereNoTrunkFails()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        h.Db.TrunkBuilds.RemoveRange(h.Db.TrunkBuilds);
        await h.Db.SaveChangesAsync();

        Assert.IsType<IssueDto>(await h.SetAsync(epic.Key, false));
    }

    // ---- Refusals ----

    [Theory]
    [InlineData("epic")]
    [InlineData("ambition")]
    public async Task Ticking_AnEpicOrAnAmbition_IsRefused(string type)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(type, "the big one");

        var reason = await h.RefusedAsync(issue.Key);

        Assert.Equal($"{issue.Key} is an {type}, and no session writes code on one", reason);
        await h.AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task Ticking_AWorkTicketWithAChild_IsRefused_AndAChildlessOneCanBeTicked()
    {
        var h = await NewAsync();
        var childless = await h.FileAsync("work", "no children");
        var parent = await h.FileAsync("work", "has one");
        var child = await h.FileAsync("task", "the child");
        var parentRow = await h.RowAsync(parent.Key);
        var childId = (await h.RowAsync(child.Key)).Id;
        var childRow = await h.Db.Issues.FirstAsync(i => i.Id == childId);
        childRow.ParentId = parentRow.Id;
        await h.Db.SaveChangesAsync();

        var reason = await h.RefusedAsync(parent.Key);

        Assert.Equal($"{parent.Key} has children, and no session writes code on it", reason);
        await h.AssertNothingWrittenAsync();
        Assert.NotEmpty((await h.SetAsync(childless.Key, true)).TrunkFix!);
    }

    [Theory]
    [InlineData("done")]
    [InlineData("parked")]
    public async Task Ticking_AnIssueInAFinishedOrDeferredColumn_IsRefused(string column)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.MoveAsync(issue.Key, column);

        var reason = await h.RefusedAsync(issue.Key);

        Assert.Equal($"{issue.Key} stands in a finished or deferred column, so it cannot fix the trunk", reason);
        await h.AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task Ticking_WhereNoTrunkOfTheProjectFails_IsRefused()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        foreach (var row in h.Db.TrunkBuilds.Where(t => t.Failing != null)) { row.Verdict = BuildVerdicts.Passed; row.Failing = null; }
        await h.Db.SaveChangesAsync();

        var reason = await h.RefusedAsync(issue.Key);

        Assert.Equal($"no trunk of AER is failing, so there is nothing for {issue.Key} to fix", reason);
        await h.AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task TheRefusals_AreCheckedInOrder_AnEpicInADoneColumnGetsTheEpicSentence()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        await h.MoveAsync(epic.Key, "done");

        var reason = await h.RefusedAsync(epic.Key);

        Assert.Contains("is an epic", reason);
    }

    [Fact]
    public async Task AnIssueThatIsNotThere_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.TrunkFix.PutIssueTrunkFix("AER-404", new TrunkFixRequest(true), default)).Result);
    }

    // ---- The edge that is cut ----

    [Fact]
    public void SettingIt_IsClosedToAnApiKey()
    {
        var guard = typeof(IssueTrunkFixController)
            .GetMethod(nameof(IssueTrunkFixController.PutIssueTrunkFix))!
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .SingleOrDefault();

        Assert.NotNull(guard);
        Assert.False(guard.AcceptKey);
        Assert.Empty(typeof(IssueTrunkFixController).GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AProgramCaller_GetsA403AndNothingIsWritten(bool on)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        var refusal = await h.TrunkFix.PutIssueTrunkFix(issue.Key, new TrunkFixRequest(on), default);

        var obj = Assert.IsType<ObjectResult>(refusal.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        Assert.Equal(Refusal, obj.Value);
        await h.AssertNothingWrittenAsync();
    }

    // ---- Reading ----

    [Fact]
    public async Task GetIssue_CarriesEveryFailingTrunkOfTheProject_WhoeverFixesIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var other = await h.FileAsync(title: "another");
        h.Db.TrunkBuilds.Single(t => t.Trunk == "release").FixIssueId = h.RowAsync(other.Key).Result.Id;
        await h.Db.SaveChangesAsync();

        var read = await h.ReadAsync(issue.Key);

        Assert.Equal(
            [(h.RepoA, "main"), (h.RepoA, "release"), (h.RepoB, "main")],
            read.FailingTrunks!.Select(t => (t.Canonical, t.Trunk)));
        Assert.All(read.FailingTrunks!, t => Assert.Equal(Now.AddHours(-3), t.Since));
        Assert.Null(read.TrunkFix);
    }

    [Fact]
    public async Task GetIssue_CarriesNoFailingTrunks_WhereNoneFails()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        foreach (var row in h.Db.TrunkBuilds) { row.Verdict = BuildVerdicts.Passed; row.Failing = null; }
        await h.Db.SaveChangesAsync();

        Assert.Null((await h.ReadAsync(issue.Key)).FailingTrunks);
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required IssueTrunkFixController TrunkFix { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public required string RepoA { get; init; }
        public required string RepoB { get; init; }
        public required string PassingRepo { get; init; }
        public required string OtherProjectRepo { get; init; }

        public async Task<IssueDto> FileAsync(string type = "task", string title = "a thing") =>
            Created(await Issues.CreateIssue(new IssueCreateRequest(ProjectId, type, title, null, null, null, null), default));

        public async Task<IssueDto> SetAsync(string key, bool on) =>
            Value(await TrunkFix.PutIssueTrunkFix(key, new TrunkFixRequest(on), default));

        /// <summary>The sentence a 409 carried.</summary>
        public async Task<string> RefusedAsync(string key)
        {
            var result = (await TrunkFix.PutIssueTrunkFix(key, new TrunkFixRequest(true), default)).Result;
            var conflict = Assert.IsType<ConflictObjectResult>(result);
            return (string)conflict.Value!;
        }

        public async Task<IssueDto> ReadAsync(string key) => Value(await Issues.GetIssue(key, default));

        public async Task<EfHatchIssue> RowAsync(string key)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            return await Db.Issues.AsNoTracking().WithKey(projectKey, number).FirstAsync();
        }

        public async Task MoveAsync(string key, string column)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.StatusId = (await Db.Statuses.SingleAsync(s => s.Name == column)).Id;
            await Db.SaveChangesAsync();
        }

        /// <summary>The key a trunk names as its fix, read fresh, or null.</summary>
        public string? FixKeyOf(string trunk, string canonical)
        {
            var row = Db.TrunkBuilds.AsNoTracking()
                .Include(t => t.FixIssue).ThenInclude(i => i!.Project)
                .Single(t => t.Canonical == canonical && t.Trunk == trunk);
            return TrunkOutages.FixKey(row);
        }

        /// <summary>The trunk-fix events, oldest first.</summary>
        public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(string key) =>
            Value(await Thread.GetEvents(key, default))
                .Where(e => e.Kind == EfHatchIssueEvent.TrunkFixChanged)
                .Reverse()
                .ToList();

        public Task AssertNothingWrittenAsync()
        {
            Assert.DoesNotContain(Db.IssueEvents, e => e.Kind == EfHatchIssueEvent.TrunkFixChanged);
            Assert.All(Db.TrunkBuilds, t => Assert.Null(t.FixIssueId));
            return Task.CompletedTask;
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var other = new EfHatchProject { Key = "OTH", Name = "Other", CreatedAt = Now };
        db.AddRange(project, other);
        db.Add(new EfHatchStatus { Name = "inbox", SortOrder = 10 });
        db.Add(new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true });
        db.Add(new EfHatchStatus { Name = "parked", SortOrder = 30, IsDeferred = true });
        await db.SaveChangesAsync();

        string Bind(EfHatchProject p, string remote, int order)
        {
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            db.ProjectRepositories.Add(new EfHatchProjectRepository
            {
                ProjectId = p.Id, Remote = remote, Canonical = canonical!, SortOrder = order, CreatedAt = Now,
            });
            return canonical!;
        }

        var repoA = Bind(project, "https://example.com/o/a", 0);
        var repoB = Bind(project, "https://example.com/o/b", 1);
        var passing = Bind(project, "https://example.com/o/c", 2);
        var otherRepo = Bind(other, "https://example.com/o/z", 0);

        void Trunk(string canonical, string trunk, string verdict, bool failing) =>
            db.TrunkBuilds.Add(new EfHatchTrunkBuild
            {
                Remote = "https://" + canonical,
                Canonical = canonical,
                Trunk = trunk,
                Sha = "abc123",
                ShaSince = Now,
                Verdict = verdict,
                Failing = failing ? EfHatchBuildCheck.WriteFailing([new FailingCheckDto("build")]) : null,
                FailingSince = failing ? Now.AddHours(-3) : null,
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            });

        Trunk(repoA, "main", BuildVerdicts.Failed, true);
        Trunk(repoA, "release", BuildVerdicts.Failed, true);
        Trunk(repoB, "main", BuildVerdicts.Failed, true);
        Trunk(passing, "main", BuildVerdicts.Passed, false);
        Trunk(otherRepo, "main", BuildVerdicts.Failed, true);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            Caller = caller,
            TrunkFix = new IssueTrunkFixController(db, actors, TestClaims.With(), caller, time),
            Issues = new IssuesController(db, new RankService(db), actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Thread = new IssueThreadController(db, caller, time),
            Time = time,
            ProjectId = project.Id,
            RepoA = repoA,
            RepoB = repoB,
            PassingRepo = passing,
            OtherProjectRepo = otherRepo,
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

    private static string Why(IssueEventDto e) => e.Payload!.Value.GetProperty("why").GetString()!;

    private static string? From(IssueEventDto e) => e.Payload!.Value.GetProperty("from").GetString();

    private static string? To(IssueEventDto e) => e.Payload!.Value.GetProperty("to").GetString();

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
