using System.Reflection;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The report note on a project (HA-2868): who may write it, what a save does (stores it
/// trimmed, stamps who and when, clears on a blank, is capped), and that a project out of
/// the reader's scope has none. That the progress reads carry it is
/// <see cref="AmbitionProgressControllerTests"/>'s.
/// </summary>
public class ProjectReportNoteControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

    // ---- Writing and reading ----

    [Fact]
    public async Task ANote_IsStoredTrimmed_WithWhoAndWhen_AndReadBack()
    {
        var h = await NewAsync();

        var saved = await h.SaveAsync("  Look at the import first.\n");

        var expected = new ProjectReportNoteDto("Look at the import first.", "a person", Now);
        Assert.Equal(expected, saved);
        Assert.Equal(expected, await h.ReadAsync());
        Assert.Equal("Look at the import first.", Assert.Single(await h.RowsAsync()).Note);
    }

    [Fact]
    public async Task AProjectWithNoNote_ReadsAllThreeNull()
    {
        var h = await NewAsync();

        Assert.Equal(new ProjectReportNoteDto(null, null, null), await h.ReadAsync());
    }

    [Fact]
    public async Task ANote_IsServedAsStored_MarkupAndAll()
    {
        var h = await NewAsync();
        const string text = "**not bold** <b>nor this</b> & [no link](x)\n\nsecond line";

        await h.SaveAsync(text);

        Assert.Equal(text, (await h.ReadAsync()).Note);
    }

    [Fact]
    public async Task AProjectHoldsOneNote_AndASecondSaveReplacesIt()
    {
        var h = await NewAsync();
        await h.SaveAsync("first");

        await h.SaveAsync("second");

        Assert.Equal("second", Assert.Single(await h.RowsAsync()).Note);
    }

    [Fact]
    public async Task OneProjectsNote_IsNotAnothers()
    {
        var h = await NewAsync();

        await h.SaveAsync("for the first");

        Assert.Null(Value(await h.Notes.GetReportNote(h.OtherId, default)).Note);
    }

    [Fact]
    public async Task TheSameWordsSavedAgain_StampWhoAndWhenAgain()
    {
        var h = await NewAsync();
        await h.SaveAsync("still true");
        h.Time.Advance(TimeSpan.FromDays(3));
        h.Caller.Person!.Name = "another person";

        var again = await h.SaveAsync("still true");

        var expected = new ProjectReportNoteDto("still true", "another person", Now.AddDays(3));
        Assert.Equal(expected, again);
        Assert.Equal(expected, await h.ReadAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n ")]
    public async Task ABlankNote_ClearsIt(string? blank)
    {
        var h = await NewAsync();
        await h.SaveAsync("a note");

        var cleared = await h.SaveAsync(blank);

        Assert.Equal(new ProjectReportNoteDto(null, null, null), cleared);
        Assert.Equal(cleared, await h.ReadAsync());
        Assert.Empty(await h.RowsAsync());
    }

    [Fact]
    public async Task ABlankNote_OnAProjectWithNone_WritesNothing()
    {
        var h = await NewAsync();

        var cleared = await h.SaveAsync(" ");

        Assert.Equal(new ProjectReportNoteDto(null, null, null), cleared);
        Assert.Empty(await h.RowsAsync());
    }

    // ---- The cap ----

    [Fact]
    public async Task ANoteOfExactlyTheCap_MeasuredAfterTrimming_Passes()
    {
        var h = await NewAsync();

        var saved = await h.SaveAsync("  " + new string('a', ProjectReportNoteRequest.MaxLength) + "  ");

        Assert.Equal(1000, saved.Note!.Length);
    }

    [Fact]
    public async Task ANoteOverTheCap_IsRefusedNamingIt_AndChangesNothing()
    {
        var h = await NewAsync();
        await h.SaveAsync("the one that stands");
        h.Time.Advance(TimeSpan.FromHours(1));

        var refused = await h.Notes.PutReportNote(h.ProjectId, new ProjectReportNoteRequest(new string('a', 1001)), default);

        var bad = Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Contains("1000", bad.Value!.ToString());
        Assert.Equal(new ProjectReportNoteDto("the one that stands", "a person", Now), await h.ReadAsync());
    }

    // ---- Who may ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AProgramCaller_IsRefused403_AndWritesNothing(bool keyless)
    {
        // The role gate is off with the wall off, so the action asks too - of a key, and of
        // a keyless runner that named itself.
        var h = await NewAsync();
        await h.SaveAsync("a person's words");
        h.Caller.Person = null;
        if (keyless) h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a runner");
        else h.Caller.Key = new EfApiKey { Name = "a key", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

        foreach (var note in new[] { "an agent's words", null })
        {
            var refused = await h.Notes.PutReportNote(h.ProjectId, new ProjectReportNoteRequest(note), default);

            Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(refused.Result).StatusCode);
        }

        Assert.Equal("a person's words", Assert.Single(await h.RowsAsync()).Note);
    }

    [Fact]
    public async Task AKey_IsRefusedTheWriteByTheRoleGate_AsKeyNotAccepted()
    {
        var verdict = await GateAKeyAsync("PUT", nameof(ProjectReportNoteController.PutReportNote));

        Assert.False(verdict.IsAllowed);
        Assert.Equal(RoleDecision.KeyNotAccepted, verdict.Reason);
    }

    [Fact]
    public async Task AKey_MayReadTheNote()
    {
        Assert.True((await GateAKeyAsync("GET", nameof(ProjectReportNoteController.GetReportNote))).IsAllowed);
    }

    // ---- What is not there ----

    [Fact]
    public async Task AProjectThatIsNotThere_IsNotFound_OnBothRoutes()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Notes.GetReportNote(404, default)).Result);
        Assert.IsType<NotFoundResult>((await h.Notes.PutReportNote(404, new ProjectReportNoteRequest("x"), default)).Result);
        Assert.Empty(await h.RowsAsync());
    }

    [Fact]
    public async Task AProjectOutsideTheReadersScope_IsNotFound_OnBothRoutes_AndKeepsItsNote()
    {
        var h = await NewAsync();
        await h.SaveAsync("not yours");

        await using var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.OtherId));
        var notes = new ProjectReportNoteController(scoped, h.Caller, h.Time);

        Assert.IsType<NotFoundResult>((await notes.GetReportNote(h.ProjectId, default)).Result);
        Assert.IsType<NotFoundResult>(
            (await notes.PutReportNote(h.ProjectId, new ProjectReportNoteRequest("overwritten"), default)).Result);
        Assert.IsType<NotFoundResult>((await notes.PutReportNote(h.ProjectId, new ProjectReportNoteRequest(null), default)).Result);
        Assert.Equal("not yours", Assert.Single(await h.RowsAsync()).Note);
    }

    // ---- With its project ----

    [Fact]
    public async Task DeletingTheProject_TakesItsNote()
    {
        var h = await NewAsync();
        await h.SaveAsync("goes with it");

        Assert.IsType<NoContentResult>(await h.Projects.DeleteProject(h.ProjectId, default));

        Assert.Empty(await h.RowsAsync());
    }

    // ---- The harness ----

    private static async Task<RoleDecision> GateAKeyAsync(string method, string action)
    {
        var attribute = typeof(ProjectReportNoteController).GetMethod(action)!.GetCustomAttribute<RequireRoleAttribute>()!;

        var key = new EfApiKey
        {
            Id = Guid.NewGuid(), Name = "Claude", Prefix = "hatch_ak_abc", Hash = AuthTokens.Hash("hatch_ak_secret"), CreatedAt = Now,
        };
        var context = new DefaultHttpContext();
        context.SetApiKey(key);
        var options = Options.Create(new AuthOptions { Enabled = true });
        var caller = new CallerIdentity(
            new HttpContextAccessor { HttpContext = context }, new StubAuthService(null), options, new StubSiteSettings());
        var gate = new RoleGate(caller, options, NullLogger<RoleGate>.Instance);

        return await gate.EvaluateAsync(
            method, "/api/projects/1/report-note", null, attribute.Minimum, attribute.AcceptKey, default);
    }

    private static T Value<T>(ActionResult<T> result) where T : class =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result}");

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required ProjectReportNoteController Notes { get; init; }
        public required ProjectsController Projects { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public required int OtherId { get; init; }

        public async Task<ProjectReportNoteDto> SaveAsync(string? note) =>
            Value(await Notes.PutReportNote(ProjectId, new ProjectReportNoteRequest(note), default));

        public async Task<ProjectReportNoteDto> ReadAsync() => Value(await Notes.GetReportNote(ProjectId, default));

        public Task<List<EfHatchProjectReportNote>> RowsAsync() => Db.ProjectReportNotes.AsNoTracking().ToListAsync();
    }

    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var other = new EfHatchProject { Key = "OPS", Name = "Operations", CreatedAt = Now };
        db.AddRange(project, other);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "a person", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            Options = options,
            Caller = caller,
            Notes = new ProjectReportNoteController(db, caller, time),
            Projects = new ProjectsController(
                db, time, caller, actors, new ProjectAccess(db, actors), NullLogger<ProjectsController>.Instance,
                new RankService(db), TestClaims.With()),
            Time = time,
            ProjectId = project.Id,
            OtherId = other.Id,
        };
    }

    /// <summary>Whoever the test says is at the keyboard. Their name is the one stamped.</summary>
    private sealed class StubCallerIdentity : ICallerIdentity
    {
        public EfPerson? Person { get; set; }

        public EfApiKey? Key { get; set; }

        public Actor? Local { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);

        public Task<bool> IsProgramAsync(CancellationToken ct) =>
            Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? Local?.Name ?? CallerIdentity.Unattributed);
    }
}

/// <summary>
/// On Postgres: the cascade is the database's, so deleting a project row takes its note with
/// nothing in the application having loaded it.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class ProjectReportNoteDatabaseTests
{
    [SkippableFact]
    public async Task DeletingTheProjectRow_TakesItsNote()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - a cascade is the database's own. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(await HatchDatabase.PrepareAsync()).Options;
        var at = new DateTimeOffset(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

        await using (var seed = new HatchContext(options))
        {
            var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = at };
            seed.Add(project);
            await seed.SaveChangesAsync();
            seed.ProjectReportNotes.Add(new EfHatchProjectReportNote
            {
                ProjectId = project.Id, Note = "goes with it", WrittenBy = "a person", WrittenAt = at,
            });
            await seed.SaveChangesAsync();
        }

        await using (var delete = new HatchContext(options))
        {
            delete.Projects.Remove(await delete.Projects.SingleAsync());
            await delete.SaveChangesAsync();
        }

        await using var read = new HatchContext(options);
        Assert.Empty(await read.ProjectReportNotes.ToListAsync());
    }
}
