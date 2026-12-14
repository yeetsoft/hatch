using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A project's known failures (HA-3274): recording one, re-confirming it by name, retiring it,
/// who may, the length limits, and that a work item carries the active ones and no others.
/// </summary>
public class ProjectKnownFailuresTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    // ---- Recording ----

    [Fact]
    public async Task ARecord_IsStoredTrimmed_WithWhoAndWhen_AndReadBack()
    {
        var h = await NewAsync();

        var (status, saved) = await h.RecordAsync("  Foo.Bar test  ", " it times out ", " Windows runners ", " HA-1, make test-api ");

        Assert.Equal(StatusCodes.Status201Created, status);
        Assert.Equal("Foo.Bar test", saved.Name);
        Assert.Equal("it times out", saved.Summary);
        Assert.Equal("Windows runners", saved.Where);
        Assert.Equal("HA-1, make test-api", saved.Evidence);
        Assert.Equal("a person", saved.ConfirmedBy);
        Assert.Equal(Now, saved.ConfirmedAt);
        Assert.Null(saved.RetiredAt);
        Assert.Equal(saved, Assert.Single(await h.ReadAsync()));
    }

    [Fact]
    public async Task AWhereLeftBlank_IsStoredAsNull()
    {
        var h = await NewAsync();

        var (_, saved) = await h.RecordAsync("a check", where: "   ");

        Assert.Null(saved.Where);
    }

    [Fact]
    public async Task ARecord_IsServedAsStored_MarkupAndAll()
    {
        var h = await NewAsync();

        await h.RecordAsync("a check", summary: "**not bold** <b>nor this</b>");

        Assert.Equal("**not bold** <b>nor this</b>", Assert.Single(await h.ReadAsync()).Summary);
    }

    [Fact]
    public async Task ReadsAreNewestConfirmedFirst()
    {
        var h = await NewAsync();
        await h.RecordAsync("first");
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.RecordAsync("second");
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.RecordAsync("first", summary: "seen again");

        Assert.Equal(["first", "second"], (await h.ReadAsync()).Select(f => f.Name));
    }

    // ---- Re-confirming ----

    [Fact]
    public async Task ANameAlreadyActive_IsReConfirmed_NotAddedAgain()
    {
        var h = await NewAsync();
        var (_, first) = await h.RecordAsync("Foo.Bar test", "old summary", "Linux", "old evidence");
        h.Time.Advance(TimeSpan.FromHours(1));
        h.Caller.Person = new EfPerson { Name = "someone else", CreatedAt = Now, UpdatedAt = Now };

        var (status, again) = await h.RecordAsync("  foo.BAR TEST ", "new summary", null, "new evidence");

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(first.Id, again.Id);
        Assert.Equal("Foo.Bar test", again.Name);
        Assert.Equal("new summary", again.Summary);
        Assert.Null(again.Where);
        Assert.Equal("new evidence", again.Evidence);
        Assert.Equal("someone else", again.ConfirmedBy);
        Assert.Equal(Now.AddHours(1), again.ConfirmedAt);
        Assert.Single(await h.RowsAsync());
    }

    [Fact]
    public async Task ANameRetired_RecordedAgain_MakesANewRow()
    {
        var h = await NewAsync();
        var (_, first) = await h.RecordAsync("a check");
        await h.RetireAsync(first.Id);

        var (status, second) = await h.RecordAsync("a check");

        Assert.Equal(StatusCodes.Status201Created, status);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(2, (await h.RowsAsync()).Count);
        Assert.Equal(second.Id, Assert.Single(await h.ReadAsync()).Id);
    }

    [Fact]
    public async Task TheSameName_OnAnotherProject_IsItsOwnRecord()
    {
        var h = await NewAsync();
        await h.RecordAsync("a check");

        var other = await h.Failures.PostKnownFailure(h.OtherId, Request("a check"), default);

        Assert.Equal(StatusCodes.Status201Created, Assert.IsType<ObjectResult>(other.Result).StatusCode);
        Assert.Equal(2, (await h.RowsAsync()).Count);
    }

    // ---- Retiring ----

    [Fact]
    public async Task Retiring_StampsWhoWhenAndWhy_AndTheRecordStaysReadable()
    {
        var h = await NewAsync();
        var (_, saved) = await h.RecordAsync("a check");
        h.Time.Advance(TimeSpan.FromDays(1));

        var retired = Value(await h.Failures.RetireKnownFailure(h.ProjectId, saved.Id, new KnownFailureRetireRequest("  fixed in HA-9 "), default));

        Assert.Equal("a person", retired.RetiredBy);
        Assert.Equal(Now.AddDays(1), retired.RetiredAt);
        Assert.Equal("fixed in HA-9", retired.RetiredNote);
        Assert.Empty(await h.ReadAsync());
        Assert.Equal(retired, Assert.Single(await h.ReadAsync("true")));
        Assert.Equal(retired, Assert.Single(await h.ReadAsync("all")));
    }

    [Fact]
    public async Task RetiringWithNoBody_Works_AndLeavesTheNoteNull()
    {
        var h = await NewAsync();
        var (_, saved) = await h.RecordAsync("a check");

        var retired = Value(await h.Failures.RetireKnownFailure(h.ProjectId, saved.Id, null, default));

        Assert.NotNull(retired.RetiredAt);
        Assert.Null(retired.RetiredNote);
    }

    [Fact]
    public async Task RetiringARetiredRecord_Is200_AndChangesNothing()
    {
        var h = await NewAsync();
        var (_, saved) = await h.RecordAsync("a check");
        var first = Value(await h.Failures.RetireKnownFailure(h.ProjectId, saved.Id, new KnownFailureRetireRequest("first"), default));
        h.Time.Advance(TimeSpan.FromDays(1));
        h.Caller.Person = new EfPerson { Name = "someone else", CreatedAt = Now, UpdatedAt = Now };

        var second = Value(await h.Failures.RetireKnownFailure(h.ProjectId, saved.Id, new KnownFailureRetireRequest("second"), default));

        Assert.Equal(first, second);
    }

    [Fact]
    public async Task AnotherProjectsRecord_CannotBeRetiredThroughThisOne()
    {
        var h = await NewAsync();
        var (_, saved) = await h.RecordAsync("a check");

        var refused = await h.Failures.RetireKnownFailure(h.OtherId, saved.Id, null, default);

        Assert.IsType<NotFoundResult>(refused.Result);
        Assert.IsType<NotFoundResult>((await h.Failures.RetireKnownFailure(h.ProjectId, saved.Id + 100, null, default)).Result);
        Assert.Null(Assert.Single(await h.RowsAsync()).RetiredAt);
    }

    // ---- What is refused ----

    [Theory]
    [InlineData(null, "s", "e")]
    [InlineData("  ", "s", "e")]
    [InlineData("n", null, "e")]
    [InlineData("n", " ", "e")]
    [InlineData("n", "s", null)]
    [InlineData("n", "s", "\n")]
    [InlineData("two\nlines", "s", "e")]
    public async Task ABlankNameSummaryOrEvidence_OrASecondLine_Is400(string? name, string? summary, string? evidence)
    {
        var h = await NewAsync();

        var refused = await h.Failures.PostKnownFailure(h.ProjectId, new KnownFailureRequest(name, summary, null, evidence), default);

        Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Empty(await h.RowsAsync());
    }

    [Theory]
    [InlineData("name", KnownFailureRequest.MaxName)]
    [InlineData("summary", KnownFailureRequest.MaxSummary)]
    [InlineData("where", KnownFailureRequest.MaxWhere)]
    [InlineData("evidence", KnownFailureRequest.MaxEvidence)]
    public async Task EachField_AcceptsItsLimit_AndRefusesOneMore(string field, int limit)
    {
        var h = await NewAsync();

        KnownFailureRequest Make(int length)
        {
            var text = new string('x', length);
            return new KnownFailureRequest(
                field == "name" ? text : "n", field == "summary" ? text : "s", field == "where" ? text : null, field == "evidence" ? text : "e");
        }

        Assert.Equal(StatusCodes.Status201Created, Assert.IsType<ObjectResult>((await h.Failures.PostKnownFailure(h.ProjectId, Make(limit), default)).Result).StatusCode);
        Assert.IsType<BadRequestObjectResult>((await h.Failures.PostKnownFailure(h.ProjectId, Make(limit + 1), default)).Result);
        Assert.Single(await h.RowsAsync());
    }

    [Fact]
    public async Task ARetirementNoteOverItsLimit_Is400_AndRetiresNothing()
    {
        var h = await NewAsync();
        var (_, saved) = await h.RecordAsync("a check");

        var refused = await h.Failures.RetireKnownFailure(
            h.ProjectId, saved.Id, new KnownFailureRetireRequest(new string('x', KnownFailureRetireRequest.MaxNote + 1)), default);

        Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Null(Assert.Single(await h.RowsAsync()).RetiredAt);
    }

    [Fact]
    public async Task AnUnknownRetiredFilter_Is400()
    {
        var h = await NewAsync();

        Assert.IsType<BadRequestObjectResult>((await h.Failures.GetKnownFailures(h.ProjectId, "sometimes", default)).Result);
    }

    // ---- Who may ----

    [Fact]
    public async Task AKey_MayRecordReadAndRetire_AndIsNamedOnTheRecord()
    {
        var h = await NewAsync();
        h.Caller.Person = null;
        h.Caller.Key = new EfApiKey { Name = "a runner", Prefix = "hatch_ak_x", Hash = [1], CreatedAt = Now };

        var (_, saved) = await h.RecordAsync("a check");
        var retired = Value(await h.Failures.RetireKnownFailure(h.ProjectId, saved.Id, null, default));

        Assert.Equal("a runner", saved.ConfirmedBy);
        Assert.Equal("a runner", retired.RetiredBy);
        Assert.Single(await h.ReadAsync("all"));
    }

    [Theory]
    [InlineData("GET", nameof(ProjectKnownFailuresController.GetKnownFailures))]
    [InlineData("POST", nameof(ProjectKnownFailuresController.PostKnownFailure))]
    [InlineData("POST", nameof(ProjectKnownFailuresController.RetireKnownFailure))]
    public async Task TheRoleGate_LetsAKeyThroughEveryAction(string method, string action)
    {
        var attribute = typeof(ProjectKnownFailuresController).GetMethod(action)!
            .GetCustomAttributes(typeof(RequireRoleAttribute), false).Cast<RequireRoleAttribute>().Single();
        var key = new EfApiKey
        {
            Id = Guid.NewGuid(), Name = "Claude", Prefix = "hatch_ak_abc", Hash = AuthTokens.Hash("hatch_ak_secret"), CreatedAt = Now,
        };
        var context = new DefaultHttpContext();
        context.SetApiKey(key);
        var options = Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions { Enabled = true });
        var caller = new CallerIdentity(
            new HttpContextAccessor { HttpContext = context }, new StubAuthService(null), options, new StubSiteSettings());
        var gate = new RoleGate(caller, options, NullLogger<RoleGate>.Instance);

        var verdict = await gate.EvaluateAsync(
            method, "/api/projects/1/known-failures", null, attribute.Minimum, attribute.AcceptKey, default);

        Assert.True(verdict.IsAllowed);
    }

    // ---- What is not there ----

    [Fact]
    public async Task AProjectThatIsNotThere_IsNotFound_OnEveryRoute()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Failures.GetKnownFailures(404, null, default)).Result);
        Assert.IsType<NotFoundResult>((await h.Failures.PostKnownFailure(404, Request("a check"), default)).Result);
        Assert.IsType<NotFoundResult>((await h.Failures.RetireKnownFailure(404, 1, null, default)).Result);
        Assert.Empty(await h.RowsAsync());
    }

    [Fact]
    public async Task AProjectOutsideTheReadersScope_IsNotFound_OnEveryRoute_AndKeepsItsRecord()
    {
        var h = await NewAsync();
        var (_, saved) = await h.RecordAsync("not yours");

        await using var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.OtherId));
        var failures = new ProjectKnownFailuresController(scoped, h.Caller, h.Time);

        Assert.IsType<NotFoundResult>((await failures.GetKnownFailures(h.ProjectId, null, default)).Result);
        Assert.IsType<NotFoundResult>((await failures.PostKnownFailure(h.ProjectId, Request("not yours"), default)).Result);
        Assert.IsType<NotFoundResult>((await failures.RetireKnownFailure(h.ProjectId, saved.Id, null, default)).Result);
        Assert.Null(Assert.Single(await h.RowsAsync()).RetiredAt);
    }

    [Fact]
    public async Task TheRecordsForeignKey_CascadesFromItsProject()
    {
        var h = await NewAsync();

        // The in-memory provider does not enforce the cascade the way Postgres does, so say what
        // the model declares; the migration carries the same rule.
        var fk = h.Db.Model.FindEntityType(typeof(EfHatchProjectKnownFailure))!.GetForeignKeys().Single();

        Assert.Equal(DeleteBehavior.Cascade, fk.DeleteBehavior);
    }

    // ---- The work item ----

    [Fact]
    public async Task AWorkItem_CarriesTheProjectsActiveFailures_NewestFirst_AndNotTheRetiredOnes()
    {
        var h = await NewAsync();
        var (_, gone) = await h.RecordAsync("retired one");
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.RecordAsync("older");
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.RecordAsync("newer");
        await h.RetireAsync(gone.Id);
        await h.Failures.PostKnownFailure(h.OtherId, Request("another project's"), default);
        var key = await h.FileTaskAsync();

        var work = Value(await h.Work.GetWork(key, null, default));

        Assert.Equal(["newer", "older"], work.KnownFailures!.Select(f => f.Name));
    }

    [Fact]
    public async Task AWorkItem_ForAProjectWithNone_CarriesNull_NotAnEmptyList()
    {
        var h = await NewAsync();
        var (_, only) = await h.RecordAsync("retired one");
        await h.RetireAsync(only.Id);
        var key = await h.FileTaskAsync();

        Assert.Null(Value(await h.Work.GetWork(key, null, default)).KnownFailures);
    }

    [Fact]
    public async Task AWorkItem_CarriesAtMost25_TheNewestOnes()
    {
        var h = await NewAsync();
        for (var i = 0; i < 27; i++)
        {
            await h.RecordAsync($"check {i:00}");
            h.Time.Advance(TimeSpan.FromMinutes(1));
        }
        var key = await h.FileTaskAsync();

        var carried = Value(await h.Work.GetWork(key, null, default)).KnownFailures!;

        Assert.Equal(25, carried.Count);
        Assert.Equal("check 26", carried[0].Name);
        Assert.Equal("check 02", carried[^1].Name);
    }

    // ---- The harness ----

    private static KnownFailureRequest Request(string name, string summary = "it fails", string? where = null, string evidence = "ran it") =>
        new(name, summary, where, evidence);

    private static T Value<T>(ActionResult<T> result) where T : class =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result}");

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required WorkControllerTests.StubCallerIdentity Caller { get; init; }
        public required ProjectKnownFailuresController Failures { get; init; }
        public required WorkController Work { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public required int OtherId { get; init; }
        public required int Todo { get; init; }

        private int number;

        /// <summary>The status code and the body a record answered with.</summary>
        public async Task<(int Status, KnownFailureDto Dto)> RecordAsync(
            string name, string summary = "it fails", string? where = null, string evidence = "ran it")
        {
            var result = await Failures.PostKnownFailure(ProjectId, Request(name, summary, where, evidence), default);

            return result.Result switch
            {
                ObjectResult { StatusCode: { } code, Value: KnownFailureDto created } => (code, created),
                null => (StatusCodes.Status200OK, result.Value!),
                var other => throw new InvalidOperationException($"expected a record, got {other}"),
            };
        }

        public async Task<IReadOnlyList<KnownFailureDto>> ReadAsync(string? retired = null) =>
            Value(await Failures.GetKnownFailures(ProjectId, retired, default));

        public async Task RetireAsync(int id) =>
            Value(await Failures.RetireKnownFailure(ProjectId, id, null, default));

        public Task<List<EfHatchProjectKnownFailure>> RowsAsync() =>
            Db.ProjectKnownFailures.IgnoreQueryFilters().AsNoTracking().OrderBy(f => f.Id).ToListAsync();

        /// <summary>A task in the feeder column, which a playbook covers, so the work item has a row to resolve.</summary>
        public async Task<string> FileTaskAsync()
        {
            Db.Issues.Add(new EfHatchIssue
            {
                ProjectId = ProjectId,
                Number = ++number,
                Type = "task",
                Title = "a thing",
                Description = "",
                StatusId = Todo,
                Rank = 1024,
                CreatedBy = "operator",
                CreatedAt = Now,
                UpdatedAt = Now,
            });
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();

            return $"AER-{number}";
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var other = new EfHatchProject { Key = "OPS", Name = "Operations", CreatedAt = Now };
        var todo = new EfHatchStatus { Name = "to do", SortOrder = 10 };
        var doing = new EfHatchStatus { Name = "in progress", SortOrder = 20, IsImplementation = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        db.AddRange(project, other, todo, doing, done);
        await db.SaveChangesAsync();

        db.Add(new EfHatchPlaybook
        {
            FromStatusId = todo.Id,
            ToStatusId = doing.Id,
            Types = "",
            Shape = "any",
            Prompt = "do the thing",
            Model = "sonnet",
            Effort = "high",
            CreatedAt = Now,
            UpdatedAt = Now,
        });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new WorkControllerTests.StubCallerIdentity
        {
            Person = new EfPerson { Name = "a person", CreatedAt = Now, UpdatedAt = Now },
        };
        var actors = new StubActorDirectory();
        var ranks = new RankService(db);

        var runners = new Runners(
            Options.Create(new HatchOptions()), Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), new StubHatchRevision());
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var keys = new AuthService(coreDb, Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), time, NullLogger<AuthService>.Instance);

        return new Harness
        {
            Db = db,
            Options = options,
            Caller = caller,
            Failures = new ProjectKnownFailuresController(db, caller, time),
            Work = new WorkController(
                db, actors, TestClaims.With(), time, Options.Create(new HatchOptions()), ranks, caller, runners, keys,
                new RunnerSessions(runners),
                new ChangelogMessages(new ChatOutbox(db, time), new ChatLinks(Options.Create(new HatchOptions())), db)),
            Time = time,
            ProjectId = project.Id,
            OtherId = other.Id,
            Todo = todo.Id,
        };
    }
}
