using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="PitchesController"/> on the paths EF's in-memory provider can
/// run: filing, listing and reading a pitch, with the caller's scope applied
/// through a real <see cref="RequestScope"/>, and every refusal in a sentence.
/// The same routes are held to the whole scope matrix in
/// <c>ScopeRouteMatrixTests</c>.
/// </summary>
public class PitchesControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

    // ---- Filing ----

    [Fact]
    public async Task AddPitch_APersonFilesOne_ItReadsBackWaitingWithTheirName()
    {
        var h = await NewAsync();

        var pitch = Created(await h.Controller().AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body"), default));

        Assert.Equal(PitchStates.Waiting, pitch.State);
        Assert.Equal(PitchSourceKinds.Person, pitch.SourceKind);
        Assert.Equal("a person", pitch.Source);
        Assert.Equal("a person", pitch.FiledBy);
        Assert.False(pitch.FiledByKey);
        Assert.Equal("AER", pitch.ProjectKey);
        Assert.Null(pitch.IssueKey);
        Assert.Equal(Now, pitch.CreatedAt);
        Assert.Equal(pitch.CreatedAt, pitch.UpdatedAt);

        var read = Value(await h.Controller().GetPitch(pitch.Id, default));
        Assert.Equal(PitchStates.Waiting, read.State);
        Assert.Equal(PitchSourceKinds.Person, read.SourceKind);
        Assert.Equal("a person", read.Source);
    }

    [Fact]
    public async Task AddPitch_AnswersCreatedAtItsOwnRoute()
    {
        var h = await NewAsync();

        var result = await h.Controller().AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body"), default);

        var created = Assert.IsType<CreatedResult>(result.Result);
        Assert.Equal($"/api/pitches/{((PitchDto)created.Value!).Id}", created.Location);
    }

    [Fact]
    public async Task AddPitch_AKeyNamingABrainstorm_ReadsBackWithSourceKindBrainstormAndItsKey()
    {
        var h = await NewAsync();
        await h.SeedIssueAsync(h.ProjectA, 7, "brainstorm");

        var pitch = Created(await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body", "aer-7"), default));

        Assert.Equal(PitchSourceKinds.Brainstorm, pitch.SourceKind);
        Assert.Equal("AER-7", pitch.Source);
        Assert.True(pitch.FiledByKey);
        Assert.Equal("a key", pitch.FiledBy);

        var read = Value(await h.Controller().GetPitch(pitch.Id, default));
        Assert.Equal(PitchSourceKinds.Brainstorm, read.SourceKind);
        Assert.Equal("AER-7", read.Source);
    }

    [Fact]
    public async Task AddPitch_AKeyWithNoBrainstorm_IsSourceKindKeyAndItsName()
    {
        var h = await NewAsync();

        var pitch = Created(await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body"), default));

        Assert.Equal(PitchSourceKinds.Key, pitch.SourceKind);
        Assert.Equal("a key", pitch.Source);
        Assert.True(pitch.FiledByKey);
    }

    [Fact]
    public async Task AddPitch_AKeyOutOfScope_Is404AndNothingIsWritten()
    {
        var h = await NewAsync();
        var scope = new VisibleProjects(false, new HashSet<int> { h.ProjectA });

        var result = await h.Controller(h.Key, scope).AddPitch(new PitchCreateRequest(h.ProjectB, "a title", "a body"), default);

        Assert.IsType<NotFoundObjectResult>(result.Result);
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitch_AProjectThatIsNotThere_Is404()
    {
        var h = await NewAsync();

        var result = await h.Controller().AddPitch(new PitchCreateRequest(999_999, "a title", "a body"), default);

        Assert.IsType<NotFoundObjectResult>(result.Result);
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitch_AListIsNotAHomeForAPitch()
    {
        var h = await NewAsync();

        var result = await h.Controller().AddPitch(new PitchCreateRequest(h.ListId, "a title", "a body"), default);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [Fact]
    public async Task AddPitch_ABrainstormKeyNamingAnEpic_Is400SayingItIsAnEpic()
    {
        var h = await NewAsync();
        await h.SeedIssueAsync(h.ProjectA, 3, "epic");

        var result = await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body", "AER-3"), default);

        Assert.Contains("AER-3 is an epic, not a brainstorm", Refusal(result));
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitch_ABrainstormKeyInAnotherProject_Is400SayingSo()
    {
        var h = await NewAsync();
        await h.SeedIssueAsync(h.ProjectB, 4, "brainstorm");

        var result = await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "a title", "a body", "OPS-4"), default);

        Assert.Contains("OPS-4 is in another project, not AER", Refusal(result));
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitch_ABrainstormKeyThatIsNotAnIssue_Is400()
    {
        var h = await NewAsync();

        Assert.Contains("is not an issue key", Refusal(await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "t", "b", "nonsense"), default)));
        Assert.Contains("there is no issue AER-99", Refusal(await h.Controller(h.Key).AddPitch(new PitchCreateRequest(h.ProjectA, "t", "b", "AER-99"), default)));
    }

    [Fact]
    public async Task AddPitch_ATitleOverItsCap_Is400NamingTheCap()
    {
        var h = await NewAsync();

        var result = await h.Controller().AddPitch(new PitchCreateRequest(h.ProjectA, new string('x', EfHatchIssue.MaxTitleLength + 1), "a body"), default);

        Assert.Equal($"a pitch's title is at most {EfHatchIssue.MaxTitleLength} characters", Refusal(result));
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitch_ABodyOverItsCap_Is400NamingTheCap()
    {
        var h = await NewAsync();

        var result = await h.Controller().AddPitch(new PitchCreateRequest(h.ProjectA, "a title", new string('x', EfHatchIssue.MaxSpecificationLength + 1)), default);

        Assert.Equal($"a pitch's body is at most {EfHatchIssue.MaxSpecificationLength} characters", Refusal(result));
        Assert.Equal(0, await h.Db.Pitches.CountAsync());
    }

    [Fact]
    public async Task AddPitch_ATitleAndBodyOfExactlyTheCap_Pass()
    {
        var h = await NewAsync();

        var pitch = Created(await h.Controller().AddPitch(
            new PitchCreateRequest(h.ProjectA, new string('x', EfHatchIssue.MaxTitleLength), new string('y', EfHatchIssue.MaxSpecificationLength)), default));

        Assert.Equal(EfHatchIssue.MaxTitleLength, pitch.Title.Length);
        Assert.Equal(EfHatchIssue.MaxSpecificationLength, pitch.Body.Length);
    }

    [Fact]
    public async Task AddPitch_TrimsTheTitleAndBody()
    {
        var h = await NewAsync();

        var pitch = Created(await h.Controller().AddPitch(new PitchCreateRequest(h.ProjectA, "  a title \n", "\t a body  "), default));

        Assert.Equal("a title", pitch.Title);
        Assert.Equal("a body", pitch.Body);
    }

    [Theory]
    [InlineData(null, "a body", "a pitch needs a title")]
    [InlineData("   ", "a body", "a pitch needs a title")]
    [InlineData("a title", null, "a pitch needs a body")]
    [InlineData("a title", " ", "a pitch needs a body")]
    public async Task AddPitch_AMissingTitleOrBody_Is400(string? title, string? body, string sentence)
    {
        var h = await NewAsync();

        var result = await h.Controller().AddPitch(new PitchCreateRequest(h.ProjectA, title, body), default);

        Assert.Equal(sentence, Refusal(result));
    }

    [Fact]
    public async Task AddPitch_AMissingProject_Is400()
    {
        var h = await NewAsync();

        var result = await h.Controller().AddPitch(new PitchCreateRequest(null, "a title", "a body"), default);

        Assert.Equal("a pitch needs a project", Refusal(result));
    }

    // ---- Listing ----

    [Fact]
    public async Task GetPitches_FiltersByProject()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "in a");
        await h.SeedPitchAsync(h.ProjectB, "in b");

        var page = Value(await h.Controller().GetPitches([h.ProjectB], null, null, null, 50, 0, default));

        Assert.Equal(["in b"], page.Pitches.Select(p => p.Title));
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public async Task GetPitches_FiltersByState()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "waiting one");
        await h.SeedPitchAsync(h.ProjectA, "turned down one", state: PitchStates.TurnedDown);

        var page = Value(await h.Controller().GetPitches(null, PitchStates.TurnedDown, null, null, 50, 0, default));

        Assert.Equal(["turned down one"], page.Pitches.Select(p => p.Title));
    }

    [Fact]
    public async Task GetPitches_FiltersBySourceKindAndSource()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "from a person", sourceKind: PitchSourceKinds.Person, source: "ann");
        await h.SeedPitchAsync(h.ProjectA, "from a brainstorm", sourceKind: PitchSourceKinds.Brainstorm, source: "AER-7");
        await h.SeedPitchAsync(h.ProjectA, "from another brainstorm", sourceKind: PitchSourceKinds.Brainstorm, source: "AER-8");

        var byKind = Value(await h.Controller().GetPitches(null, null, PitchSourceKinds.Brainstorm, null, 50, 0, default));
        var bySource = Value(await h.Controller().GetPitches(null, null, null, "AER-8", 50, 0, default));
        var byBoth = Value(await h.Controller().GetPitches(null, null, PitchSourceKinds.Person, "AER-8", 50, 0, default));

        Assert.Equal(2, byKind.Total);
        Assert.Equal(["from another brainstorm"], bySource.Pitches.Select(p => p.Title));
        Assert.Empty(byBoth.Pitches);
    }

    [Fact]
    public async Task GetPitches_OrdersWaitingOldestFirst_ThenDecidedMostRecentlyDecidedFirst()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "decided early", state: PitchStates.Filed, at: Now.AddDays(-1), updatedAt: Now.AddDays(-5));
        await h.SeedPitchAsync(h.ProjectA, "waiting new", at: Now.AddDays(-2));
        await h.SeedPitchAsync(h.ProjectA, "decided late", state: PitchStates.TurnedDown, at: Now.AddDays(-9), updatedAt: Now.AddDays(-1));
        await h.SeedPitchAsync(h.ProjectA, "waiting old", at: Now.AddDays(-8));

        var page = Value(await h.Controller().GetPitches(null, null, null, null, 50, 0, default));

        Assert.Equal(["waiting old", "waiting new", "decided late", "decided early"], page.Pitches.Select(p => p.Title));
    }

    [Fact]
    public async Task GetPitches_PagesAndReportsTheTotalAheadOfPaging()
    {
        var h = await NewAsync();
        for (var i = 1; i <= 5; i++) await h.SeedPitchAsync(h.ProjectA, $"pitch {i}", at: Now.AddMinutes(i));

        var page = Value(await h.Controller().GetPitches(null, null, null, null, 2, 2, default));

        Assert.Equal(["pitch 3", "pitch 4"], page.Pitches.Select(p => p.Title));
        Assert.Equal(5, page.Total);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(201)]
    public async Task GetPitches_ALimitOutOfRange_Is400(int limit)
    {
        var h = await NewAsync();

        var result = await h.Controller().GetPitches(null, null, null, null, limit, 0, default);

        Assert.Equal($"a limit is between 1 and {PitchesController.MaxLimit} - not {limit}", Refusal(result));
    }

    [Fact]
    public async Task GetPitches_ANegativeOffset_Is400()
    {
        var h = await NewAsync();

        Assert.Contains("an offset is not negative", Refusal(await h.Controller().GetPitches(null, null, null, null, 50, -1, default)));
    }

    [Fact]
    public async Task GetPitches_AnUnknownStateOrSourceKind_Is400ListingTheAllowedOnes()
    {
        var h = await NewAsync();

        Assert.Contains("waiting, turned_down, filed", Refusal(await h.Controller().GetPitches(null, "maybe", null, null, 50, 0, default)));
        Assert.Contains("brainstorm, person, key", Refusal(await h.Controller().GetPitches(null, null, "dream", null, 50, 0, default)));
    }

    [Fact]
    public async Task GetPitches_ListsNothingInAProjectOutsideTheCallersScope()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "in a");
        await h.SeedPitchAsync(h.ProjectB, "in b");
        var scope = new VisibleProjects(false, new HashSet<int> { h.ProjectA });

        var all = Value(await h.Controller(scope: scope).GetPitches(null, null, null, null, 50, 0, default));
        var named = Value(await h.Controller(scope: scope).GetPitches([h.ProjectB], null, null, null, 50, 0, default));

        Assert.Equal(["in a"], all.Pitches.Select(p => p.Title));
        Assert.Equal(1, all.Total);
        Assert.Empty(named.Pitches);
        Assert.Equal(0, named.Total);
    }

    [Fact]
    public async Task GetPitches_CarriesNoVerdictsAndNoCanFile()
    {
        var h = await NewAsync();
        await h.SeedPitchAsync(h.ProjectA, "a pitch");

        var pitch = Assert.Single(Value(await h.Controller().GetPitches(null, null, null, null, 50, 0, default)).Pitches);

        Assert.Null(pitch.Verdicts);
        Assert.Null(pitch.CanFile);
    }

    // ---- Reading ----

    [Fact]
    public async Task GetPitch_ReadsVerdictsNewestFirst_AndTheIssueKeyOfAFiledPitch()
    {
        var h = await NewAsync();
        var issue = await h.SeedIssueAsync(h.ProjectA, 12, "story");
        var id = await h.SeedPitchAsync(h.ProjectA, "a pitch", state: PitchStates.Filed, issueId: issue.Id);
        h.Db.PitchVerdicts.AddRange(
            new EfHatchPitchVerdict { PitchId = id, Actor = "ann", Call = PitchCalls.No, Reason = "not yet", At = Now.AddHours(-2) },
            new EfHatchPitchVerdict { PitchId = id, Actor = "bob", ByKey = true, Call = PitchCalls.Yes, At = Now.AddHours(-1) });
        await h.Db.SaveChangesAsync();

        var pitch = Value(await h.Controller().GetPitch(id, default));

        Assert.Equal("AER-12", pitch.IssueKey);
        Assert.Equal(["bob", "ann"], pitch.Verdicts!.Select(v => v.Actor));
        Assert.True(pitch.Verdicts![0].ByKey);
        Assert.Equal("not yet", pitch.Verdicts![1].Reason);
    }

    [Fact]
    public async Task GetPitch_ThatIsNotThere_Is404()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Controller().GetPitch(999_999, default)).Result);
    }

    [Fact]
    public async Task GetPitch_InAProjectOutsideTheCallersScope_Is404()
    {
        var h = await NewAsync();
        var id = await h.SeedPitchAsync(h.ProjectB, "in b");
        var scope = new VisibleProjects(false, new HashSet<int> { h.ProjectA });

        Assert.IsType<NotFoundResult>((await h.Controller(scope: scope).GetPitch(id, default)).Result);
        Assert.Equal("in b", Value(await h.Controller().GetPitch(id, default)).Title);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetPitch_CanFileIsWhatTheAccessServiceSays(bool approves)
    {
        var h = await NewAsync();
        var id = await h.SeedPitchAsync(h.ProjectA, "a pitch");

        var pitch = Value(await h.Controller(approves: approves).GetPitch(id, default));

        Assert.Equal(approves, pitch.CanFile);
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectA { get; init; }
        public required int ProjectB { get; init; }
        public required int ListId { get; init; }
        public required int StatusId { get; init; }

        public EfApiKey Key { get; } = new() { Name = "a key", Prefix = "hatch_ak_aaaa", Hash = new byte[32], CreatedAt = Now };

        /// <summary>A controller for a person, or for the key given, reading through the scope given (every project when none).</summary>
        public PitchesController Controller(EfApiKey? key = null, VisibleProjects? scope = null, bool approves = false)
        {
            var request = new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext())) { Current = scope ?? VisibleProjects.Everything };
            var db = new HatchContext(Options, request);
            var caller = new StubCallerIdentity
            {
                Person = key is null ? new EfPerson { Name = "a person", CreatedAt = Now, UpdatedAt = Now } : null,
                Key = key,
            };
            return new PitchesController(db, caller, new StubProjectAccess(approves), Time);
        }

        public async Task<long> SeedPitchAsync(
            int projectId, string title, string state = PitchStates.Waiting, string sourceKind = PitchSourceKinds.Person,
            string source = "ann", DateTimeOffset? at = null, DateTimeOffset? updatedAt = null, long? issueId = null)
        {
            var pitch = new EfHatchPitch
            {
                ProjectId = projectId, Title = title, Body = "a body", SourceKind = sourceKind, Source = source,
                FiledBy = "ann", State = state, IssueId = issueId,
                CreatedAt = at ?? Now, UpdatedAt = updatedAt ?? at ?? Now,
            };
            Db.Pitches.Add(pitch);
            await Db.SaveChangesAsync();
            return pitch.Id;
        }

        public async Task<EfHatchIssue> SeedIssueAsync(int projectId, int number, string type)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = projectId, Number = number, Type = type, Title = "t", Description = "", StatusId = StatusId, Rank = 1024,
                CreatedBy = "ann", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var projectA = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now };
        var projectB = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Now };
        var list = new EfHatchProject { Key = "LST", Name = "List", Kind = ProjectKinds.List, CreatedAt = Now };
        var status = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
        db.AddRange(projectA, projectB, list, status);
        await db.SaveChangesAsync();

        return new Harness
        {
            Options = options,
            Db = db,
            Time = new FakeTimeProvider(Now),
            ProjectA = projectA.Id,
            ProjectB = projectB.Id,
            ListId = list.Id,
            StatusId = status.Id,
        };
    }

    private sealed class StubProjectAccess(bool approves) : IProjectAccess
    {
        public Task<bool> IsOwnerAsync(int projectId, CancellationToken ct) => Task.FromResult(approves);
        public Task<bool> CanApproveAsync(int projectId, CancellationToken ct) => Task.FromResult(approves);
        public Task<bool> CanMoveIntoAsync(int projectId, EfHatchStatus status, CancellationToken ct) => Task.FromResult(approves);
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

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Describe(result.Result)}");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Describe(result.Result)}");

    /// <summary>The sentence of a <c>400</c>; fails the test on anything else.</summary>
    private static string Refusal<T>(ActionResult<T> result) =>
        Assert.IsType<BadRequestObjectResult>(result.Result).Value?.ToString() ?? "";

    private static string Describe(IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
