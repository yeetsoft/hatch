using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>/api/parts/board</c> and <c>/api/parts/passes</c>: the settings an admin
/// writes, the notebook a person corrects and deletes from, the ask for a look,
/// the record of looks and passes, and the 404 every route gives a caller whose
/// scope is narrower than everything.
/// </summary>
public class PartsControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly EfApiKey Runner = Key("runner-one");

    // ---- GET /api/parts/board ----

    [Fact]
    public async Task ThePart_WithNoRow_ReadsAsTheDefaults_AndOff()
    {
        var h = Harness.New();

        var part = Value(await h.Controller().GetPart(default));

        Assert.Equal(new PartDto("board", null, null, null, 15, 48, null, null, State: PartWatch.Off()), part);
    }

    // ---- PUT /api/parts/board ----

    [Fact]
    public async Task APut_CreatesTheRow_ThenReplacesItWhole()
    {
        var h = Harness.New();

        var made = Value(await h.Controller().PutPart(new PartWriteRequest("runner-one", " haiku ", "sonnet", 30, 10), default));
        Assert.Equal(new PartDto("board", "runner-one", "haiku", "sonnet", 30, 10, null, null, State: new PartStateDto(true, false, null, null, null), RunnerTakes: new("away")), made);
        Assert.Equal(Runner.Id, (await h.Db.Parts.SingleAsync()).ApiKeyId);

        var off = Value(await h.Controller().PutPart(new PartWriteRequest(), default));
        Assert.Equal(new PartDto("board", null, null, null, 15, 48, null, null, State: PartWatch.Off()), off);
        Assert.Single(await h.Db.Parts.ToListAsync());
        Assert.Equal(off, Value(await h.Controller().GetPart(default)));
    }

    [Fact]
    public async Task APut_OfAnUnknownOrRevokedRunner_Is400WithASentence()
    {
        var h = Harness.New();
        h.Auth.Keys.Add(new EfApiKey
        {
            Id = Guid.NewGuid(), Name = "gone", Prefix = "hatch_ak_xxx", Hash = [1], CreatedAt = Now, RevokedAt = Now.AddDays(-1),
        });

        Assert.Contains("no runner called nobody", Bad(await h.Controller().PutPart(new PartWriteRequest("nobody", "a", "b"), default)));
        Assert.Contains("no runner called gone", Bad(await h.Controller().PutPart(new PartWriteRequest("gone", "a", "b"), default)));
        Assert.Empty(await h.Db.Parts.ToListAsync());
    }

    [Theory]
    [InlineData(null, "b")]
    [InlineData("a", null)]
    [InlineData("  ", "b")]
    [InlineData(null, null)]
    public async Task APut_OfARunnerWithoutBothModels_Is400(string? glance, string? look)
    {
        var h = Harness.New();

        Assert.Contains("both", Bad(await h.Controller().PutPart(new PartWriteRequest("runner-one", glance, look), default)));
        Assert.Empty(await h.Db.Parts.ToListAsync());
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1441, null)]
    [InlineData(-5, null)]
    [InlineData(null, 0)]
    [InlineData(null, 1001)]
    public async Task APut_WithANumberOutOfRange_Is400(int? gap, int? passes)
    {
        var h = Harness.New();

        Assert.NotEmpty(Bad(await h.Controller().PutPart(new PartWriteRequest("runner-one", "a", "b", gap, passes), default)));
        Assert.Empty(await h.Db.Parts.ToListAsync());
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1440, 1000)]
    public async Task APut_AtTheEdgesOfTheRange_Is200(int gap, int passes)
    {
        var h = Harness.New();

        var part = Value(await h.Controller().PutPart(new PartWriteRequest("runner-one", "a", "b", gap, passes), default));

        Assert.Equal((gap, passes), (part.GapMinutes, part.PassesPerDay));
    }

    [Fact]
    public async Task APut_OfAModelNameOverAHundredCharacters_Is400()
    {
        var h = Harness.New();

        Assert.Contains("100", Bad(await h.Controller().PutPart(new PartWriteRequest("runner-one", new string('x', 101), "b"), default)));
    }

    [Fact]
    public async Task APut_WithNoRunner_KeepsTheModelsAndNumbers_ButIsOff()
    {
        var h = Harness.New();

        var part = Value(await h.Controller().PutPart(new PartWriteRequest(null, "a", null, 20, null), default));

        Assert.Equal(new PartDto("board", null, "a", null, 20, 48, null, null, State: PartWatch.Off()), part);
    }

    // ---- runnerTakes ----

    [Fact]
    public async Task TheRunnerTakesPasses_WhereOneLiveSessionSaysItCan()
    {
        var h = Harness.New();
        await h.SessionAsync(passes: false, why: "no sandbox here");
        await h.SessionAsync(passes: true);
        await h.SessionAsync(passes: null);

        var made = Value(await h.Controller().PutPart(new PartWriteRequest("runner-one", "a", "b"), default));

        Assert.Equal(new PartRunnerDto("takes"), made.RunnerTakes);
        Assert.Equal(new PartRunnerDto("takes"), Value(await h.Controller().GetPart(default)).RunnerTakes);
    }

    [Fact]
    public async Task TheRunnerCannotTakePasses_WithTheFirstReasonGiven()
    {
        var h = Harness.New();
        await h.SessionAsync(passes: null);
        await h.SessionAsync(passes: false, why: "no sandbox here");
        await h.SessionAsync(passes: false, why: "no agent installed");

        var made = Value(await h.Controller().PutPart(new PartWriteRequest("runner-one", "a", "b"), default));

        Assert.Equal(new PartRunnerDto("cannot", "no sandbox here"), made.RunnerTakes);
    }

    [Fact]
    public async Task TheRunnerIsTooOld_WhereItsLiveSessionsNeverSaid()
    {
        var h = Harness.New();
        await h.SessionAsync(passes: null);

        var made = Value(await h.Controller().PutPart(new PartWriteRequest("runner-one", "a", "b"), default));

        Assert.Equal(new PartRunnerDto("too-old"), made.RunnerTakes);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("quiet")]
    [InlineData("ended")]
    [InlineData("another key's")]
    public async Task TheRunnerIsAway_WhereItHasNoLiveSession(string session)
    {
        var h = Harness.New();
        if (session == "quiet") await h.SessionAsync(passes: true, seen: Now.AddHours(-1));
        if (session == "ended") await h.SessionAsync(passes: true, ended: Now);
        if (session == "another key's") await h.SessionAsync(passes: true, keyId: Guid.NewGuid());

        var made = Value(await h.Controller().PutPart(new PartWriteRequest("runner-one", "a", "b"), default));

        Assert.Equal(new PartRunnerDto("away"), made.RunnerTakes);
    }

    [Fact]
    public async Task ARevokedRunner_IsAway_ThoughItsLastBeatIsFresh()
    {
        var h = Harness.New();
        var key = Key("revoked-later");
        h.Auth.Keys.Add(key);
        await h.SessionAsync(passes: true, keyId: key.Id);
        await h.Controller().PutPart(new PartWriteRequest("revoked-later", "a", "b"), default);

        key.RevokedAt = Now;

        Assert.Equal(new PartRunnerDto("away"), Value(await h.Controller().GetPart(default)).RunnerTakes);
    }

    [Fact]
    public async Task WithNoRunner_NothingIsSaidAboutPasses()
    {
        var h = Harness.New();
        await h.SessionAsync(passes: true);

        var off = Value(await h.Controller().PutPart(new PartWriteRequest(null, "a", "b"), default));

        Assert.Null(off.RunnerTakes);
        Assert.Null(Value(await h.Controller().GetPart(default)).RunnerTakes);
    }

    // ---- GET .../threads ----

    [Fact]
    public async Task TheThreads_AreOpenOnes_SoonestFirst_NeverADeletedOne_AndClosedOnesOnlyOnAsk()
    {
        var h = await Harness.SeededAsync();
        await h.AddAsync(thing: "later", lookAt: Now.AddDays(3));
        await h.AddAsync(issue: 1, lookAt: Now.AddHours(1));
        await h.AddAsync(thing: "gone", lookAt: Now.AddMinutes(5), deleted: true);
        await h.AddAsync(thing: "done", lookAt: Now.AddMinutes(1), closed: true);

        var open = Value(await h.Controller().ListThreads(null, default));
        Assert.Equal(["HA-1", "later"], open.Select(t => t.Ticket ?? t.Thing));

        // Closed ones come after the open ones.
        var all = Value(await h.Controller().ListThreads(true, default));
        Assert.Equal(["HA-1", "later", "done"], all.Select(t => t.Ticket ?? t.Thing));
        Assert.DoesNotContain(all, t => t.Thing == "gone");
        Assert.NotNull(all.Single(t => t.Thing == "done").ClosedAt);
    }

    // ---- PATCH .../threads/{id} ----

    [Fact]
    public async Task APatch_ChangesWhatWasSent_AndSignsIt()
    {
        var h = await Harness.SeededAsync();
        var thread = await h.AddAsync(issue: 1);

        var patched = Value(await h.Controller().PatchThread(thread.Id, new PartThreadPatchRequest(" new words ", null, Now.AddDays(2)), default));

        Assert.Equal("new words", patched.Watching);
        Assert.Equal("e", patched.Expects);
        Assert.Equal(Now.AddDays(2), patched.LookAt);
        Assert.Equal("Sam", patched.CorrectedBy);
        Assert.Equal(Now, patched.CorrectedAt);
        Assert.Equal("Sam", (await h.Db.PartThreads.SingleAsync()).CorrectedBy);
    }

    [Fact]
    public async Task APatch_OfAClosedThread_Is409()
    {
        var h = await Harness.SeededAsync();
        var thread = await h.AddAsync(thing: "x", closed: true);

        Assert.IsType<ConflictObjectResult>((await h.Controller().PatchThread(thread.Id, new PartThreadPatchRequest("w2"), default)).Result);
        Assert.Null((await h.Db.PartThreads.SingleAsync()).CorrectedBy);
    }

    [Fact]
    public async Task APatch_OfADeletedOrMissingThread_Is404()
    {
        var h = await Harness.SeededAsync();
        var gone = await h.AddAsync(thing: "x", deleted: true);

        Assert.IsType<NotFoundResult>((await h.Controller().PatchThread(gone.Id, new PartThreadPatchRequest("w2"), default)).Result);
        Assert.IsType<NotFoundResult>((await h.Controller().PatchThread(999, new PartThreadPatchRequest("w2"), default)).Result);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(15 * 24)]
    public async Task APatch_WithALookAtOutOfBounds_Is400(int hoursFromNow)
    {
        var h = await Harness.SeededAsync();
        var thread = await h.AddAsync(thing: "x");

        Assert.NotEmpty(Bad(await h.Controller().PatchThread(thread.Id, new PartThreadPatchRequest(LookAt: Now.AddHours(hoursFromNow)), default)));
        Assert.Null((await h.Db.PartThreads.SingleAsync()).CorrectedAt);
    }

    [Fact]
    public async Task APatch_WithAnEmptyText_Is400()
    {
        var h = await Harness.SeededAsync();
        var thread = await h.AddAsync(thing: "x");

        Assert.NotEmpty(Bad(await h.Controller().PatchThread(thread.Id, new PartThreadPatchRequest("  "), default)));
        Assert.NotEmpty(Bad(await h.Controller().PatchThread(thread.Id, new PartThreadPatchRequest(Expects: new string('x', 501)), default)));
    }

    // ---- DELETE .../threads/{id} ----

    [Fact]
    public async Task ADelete_IsSoft_AndTakesAnOpenOrAClosedThread()
    {
        var h = await Harness.SeededAsync();
        var open = await h.AddAsync(thing: "a");
        var closed = await h.AddAsync(thing: "b", closed: true);

        Assert.IsType<NoContentResult>(await h.Controller().DeleteThread(open.Id, default));
        Assert.IsType<NoContentResult>(await h.Controller().DeleteThread(closed.Id, default));

        var rows = await h.Db.PartThreads.ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal((Now, "Sam"), (r.DeletedAt, r.DeletedBy)));
        Assert.Empty(Value(await h.Controller().ListThreads(true, default)));
    }

    [Fact]
    public async Task ADelete_OfADeletedOrMissingThread_Is404()
    {
        var h = await Harness.SeededAsync();
        var gone = await h.AddAsync(thing: "x", deleted: true);

        Assert.IsType<NotFoundResult>(await h.Controller().DeleteThread(gone.Id, default));
        Assert.IsType<NotFoundResult>(await h.Controller().DeleteThread(999, default));
    }

    // ---- POST .../look ----

    [Fact]
    public async Task AnAsk_IsKeptWithWhoAsked_AndAnswers202()
    {
        var h = await Harness.SeededAsync();
        await h.RunnerAsync();

        Assert.IsType<AcceptedResult>(await h.Controller().AskForLook(default));

        var part = await h.Db.Parts.SingleAsync();
        Assert.Equal((Now, "Sam"), (part.AskedAt, part.AskedBy));
    }

    [Fact]
    public async Task AnAsk_WhileThePartIsOff_Is409WithASentence()
    {
        var none = Harness.New();
        var off = await Harness.SeededAsync();

        foreach (var h in new[] { none, off })
            Assert.Contains("off", Assert.IsType<string>(Assert.IsType<ConflictObjectResult>(await h.Controller().AskForLook(default)).Value));

        Assert.Null((await off.Db.Parts.SingleAsync()).AskedAt);
    }

    [Fact]
    public async Task AnAsk_OnceTheDaysPassesAreUsed_Is409WithASentence()
    {
        var h = await Harness.SeededAsync();
        await h.RunnerAsync(passesPerDay: 2);
        await h.PassAsync(Now.AddHours(-2), ended: true);
        await h.PassAsync(Now.AddDays(-2), ended: true);
        Assert.IsType<AcceptedResult>(await h.Controller().AskForLook(default));

        await h.PassAsync(Now.AddHours(-1), ended: true);

        var refused = Assert.IsType<ConflictObjectResult>(await h.Controller().AskForLook(default));
        Assert.Contains("all 2", Assert.IsType<string>(refused.Value));
    }

    // ---- passes and looks ----

    [Fact]
    public async Task ThePasses_AreNewestFirst_WithinTheLimit_AndOneReadsWhole()
    {
        var h = await Harness.SeededAsync();
        var older = await h.PassAsync(Now.AddHours(-2), ended: true);
        var newer = await h.PassAsync(Now.AddHours(-1));

        var all = Value(await h.Controller().ListPasses(null, default));
        Assert.Equal([newer.Id, older.Id], all.Select(p => p.Id));
        Assert.Equal(newer.Id, Assert.Single(Value(await h.Controller().ListPasses(0, default))).Id);

        var passes = PartPassesControllerTests.Reader(h.Db);
        var read = Value(await passes.GetPass(older.Id, default));
        Assert.Equal(("head\n", "head\ntext  \n\n", "[]"), (read.Head, read.GlanceText, read.NotebookBefore));
        Assert.Equal(["a b"], read.Seen);
        Assert.IsType<NotFoundResult>((await passes.GetPass(999, default)).Result);
    }

    [Fact]
    public async Task ThePart_ShowsItsLastPass_ItsOpenOne_AndWhenItLastLooked()
    {
        var h = await Harness.SeededAsync();
        var never = Value(await h.Controller().GetPart(default));
        Assert.Equal((null, null, (DateTimeOffset?)null), (never.LastPass, never.OpenPass, never.LastLookAt));

        var older = await h.PassAsync(Now.AddHours(-3), ended: true);
        var ended = await h.PassAsync(Now.AddHours(-2), ended: true);
        var open = await h.PassAsync(Now.AddMinutes(-1));
        await h.LookedAsync(Now.AddHours(-1));

        var part = Value(await h.Controller().GetPart(default));
        Assert.Equal((ended.Id, open.Id), (part.LastPass!.Id, part.OpenPass!.Id));
        Assert.NotEqual(older.Id, part.LastPass.Id);
        // The look that made the open pass is in no row, and is the latest.
        Assert.Equal(Now.AddMinutes(-1), part.LastLookAt);

        await h.LookedAsync(Now);
        Assert.Equal(Now, Value(await h.Controller().GetPart(default)).LastLookAt);
        Assert.Equal([Now, Now.AddHours(-1)], Value(await h.Controller().ListLooks(null, default)).Select(l => l.LastAt));
        Assert.Equal(Now, Assert.Single(Value(await h.Controller().ListLooks(1, default))).LastAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("runner-two")]
    public async Task APut_WithNoRunnerOrAnother_EndsTheOpenPassAsLost(string? runner)
    {
        var h = await Harness.SeededAsync();
        h.Auth.Keys.Add(Key("runner-two"));
        await h.RunnerAsync();
        await h.PassAsync(Now.AddMinutes(-1));

        var part = Value(await h.Controller().PutPart(new PartWriteRequest(runner, "a", "b"), default));

        Assert.Null(part.OpenPass);
        var pass = await h.Db.PartPasses.SingleAsync();
        Assert.Equal((EfHatchPartPass.Lost, PartsController.RunnerChangedWhy, (DateTimeOffset?)Now), (pass.Outcome, pass.Why, pass.EndedAt));
    }

    [Fact]
    public async Task APut_OfTheSameRunner_LeavesTheOpenPass()
    {
        var h = await Harness.SeededAsync();
        await h.RunnerAsync();
        var open = await h.PassAsync(Now.AddMinutes(-1));

        var part = Value(await h.Controller().PutPart(new PartWriteRequest("runner-one", "c", "d"), default));

        Assert.Equal(open.Id, part.OpenPass!.Id);
        Assert.Null((await h.Db.PartPasses.SingleAsync()).EndedAt);
    }

    // ---- the part's state, and when it was switched on ----

    [Fact]
    public async Task ThePart_CarriesItsState_OnTheReadAndOnThePut()
    {
        var h = await Harness.SeededAsync();
        Assert.Equal(PartWatch.Off(), Value(await h.Controller().GetPart(default)).State);

        await h.RunnerAsync();
        await h.LookedAsync(Now.AddMinutes(-1));
        var read = Value(await h.Controller().GetPart(default)).State;
        Assert.Equal(new PartStateDto(true, false, null, Now.AddMinutes(-1), null), read);

        h.Time.Advance(TimeSpan.FromMinutes(10));
        var stopped = Value(await h.Controller().GetPart(default)).State!;
        Assert.True(stopped.Stopped);
        Assert.Equal("the job has not looked for 10 minutes", stopped.Why);

        var put = Value(await h.Controller().PutPart(new PartWriteRequest("runner-one", "a", "b"), default)).State!;
        Assert.True(put.On);
    }

    [Fact]
    public async Task APut_SetsOnSince_KeepsItForTheSameRunner_AndClearsItWithNone()
    {
        var h = await Harness.SeededAsync();
        Assert.Null((await h.Db.Parts.SingleAsync()).OnSince);

        await h.Controller().PutPart(new PartWriteRequest("runner-one", "a", "b"), default);
        Assert.Equal(Now, (await h.Db.Parts.SingleAsync()).OnSince);

        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.Controller().PutPart(new PartWriteRequest("runner-one", "c", "d", 20), default);
        Assert.Equal(Now, (await h.Db.Parts.SingleAsync()).OnSince);

        var other = Key("runner-two");
        h.Auth.Keys.Add(other);
        await h.Controller().PutPart(new PartWriteRequest("runner-two", "c", "d"), default);
        Assert.Equal(Now.AddMinutes(5), (await h.Db.Parts.SingleAsync()).OnSince);

        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.Controller().PutPart(new PartWriteRequest(), default);
        Assert.Null((await h.Db.Parts.SingleAsync()).OnSince);

        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.Controller().PutPart(new PartWriteRequest("runner-one", "a", "b"), default);
        Assert.Equal(Now.AddMinutes(15), (await h.Db.Parts.SingleAsync()).OnSince);
    }

    // ---- a caller whose scope is narrower ----

    [Fact]
    public async Task ABoundedCaller_IsAnsweredNotFound_ByEveryRoute()
    {
        var h = await Harness.SeededAsync();
        var thread = await h.AddAsync(thing: "x");
        var pass = await h.PassAsync(Now);
        await using var bounded = ScopeSeed.Request(h.Options, ScopeSeed.Only(1));
        var controller = h.Controller(bounded);

        Assert.IsType<NotFoundResult>((await controller.GetPart(default)).Result);
        Assert.IsType<NotFoundResult>((await controller.PutPart(new PartWriteRequest(), default)).Result);
        Assert.IsType<NotFoundResult>((await controller.ListThreads(null, default)).Result);
        Assert.IsType<NotFoundResult>((await controller.PatchThread(thread.Id, new PartThreadPatchRequest("w2"), default)).Result);
        Assert.IsType<NotFoundResult>(await controller.DeleteThread(thread.Id, default));
        Assert.IsType<NotFoundResult>(await controller.AskForLook(default));
        Assert.IsType<NotFoundResult>((await controller.ListPasses(null, default)).Result);
        Assert.IsType<NotFoundResult>((await controller.ListLooks(null, default)).Result);
        Assert.IsType<NotFoundResult>((await PartPassesControllerTests.Reader(bounded).GetPass(pass.Id, default)).Result);

        var row = await h.Db.PartThreads.SingleAsync();
        Assert.Null(row.DeletedAt);
        Assert.Null(row.CorrectedBy);
        Assert.Equal(15, (await h.Db.Parts.SingleAsync()).GapMinutes);
    }

    [Fact]
    public async Task AnUnboundedCaller_WithAScopeThatReadsEverything_ReadsTheNotebook()
    {
        var h = await Harness.SeededAsync();
        await h.AddAsync(issue: 1);
        await using var everything = ScopeSeed.Request(h.Options, VisibleProjects.Everything);

        var threads = Value(await h.Controller(everything).ListThreads(null, default));

        Assert.Equal("HA-1", Assert.Single(threads).Ticket);
    }

    private static readonly RunnerSessions Sessions = new(new Runners(
        Microsoft.Extensions.Options.Options.Create(new HatchOptions()),
        Microsoft.Extensions.Options.Options.Create(new AuthOptions()),
        new StubHatchRevision()));

    private static EfApiKey Key(string name) => new() { Id = Guid.NewGuid(), Name = name, Prefix = "hatch_ak_abc", Hash = [1], CreatedAt = Now };

    private static T Value<T>(ActionResult<T> result) => result.Value ?? Assert.IsAssignableFrom<T>(Assert.IsType<OkObjectResult>(result.Result).Value);

    private static string Bad<T>(ActionResult<T> result) => Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);

    private sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required StubAuthService Auth { get; init; }
        public FakeTimeProvider Time { get; } = new(Now);

        private EfHatchPart? part;
        private EfHatchIssue? issue;

        public static Harness New()
        {
            var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
            var auth = new StubAuthService();
            auth.Keys.Add(Runner);
            return new Harness { Options = options, Db = new HatchContext(options), Auth = auth };
        }

        public static async Task<Harness> SeededAsync()
        {
            var h = New();
            var project = new EfHatchProject { Key = "HA", Name = "Hatch", CreatedAt = Now };
            var status = new EfHatchStatus { Name = "todo", SortOrder = 10 };
            h.part = new EfHatchPart { Name = EfHatchPart.Board };
            h.Db.AddRange(project, status, h.part);
            await h.Db.SaveChangesAsync();

            h.issue = new EfHatchIssue
            {
                ProjectId = project.Id, Number = 1, Type = "task", Title = "t", Description = "", StatusId = status.Id,
                Rank = 1024, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            h.Db.Issues.Add(h.issue);
            await h.Db.SaveChangesAsync();
            return h;
        }

        public async Task RunnerAsync(int passesPerDay = EfHatchPart.DefaultPassesPerDay)
        {
            (part!.ApiKeyId, part.PassesPerDay) = (Runner.Id, passesPerDay);
            await Db.SaveChangesAsync();
        }

        public async Task<EfHatchPartPass> PassAsync(DateTimeOffset createdAt, bool ended = false)
        {
            var row = new EfHatchPartPass
            {
                PartId = part!.Id, CreatedAt = createdAt, Head = "head\n", GlanceText = "head\ntext  \n\n",
                NotebookBefore = "[]", Seen = """["a b"]""",
                EndedAt = ended ? createdAt.AddMinutes(1) : null, Outcome = ended ? EfHatchPartPass.Done : null,
            };
            Db.PartPasses.Add(row);
            await Db.SaveChangesAsync();
            return row;
        }

        public async Task LookedAsync(DateTimeOffset at)
        {
            Db.PartLooks.Add(new EfHatchPartLook { PartId = part!.Id, FirstAt = at, LastAt = at, Looks = 1 });
            await Db.SaveChangesAsync();
        }

        public GooseWatch Watch => watch ??= new GooseWatch(Time);

        private GooseWatch? watch;

        public PartsController Controller(HatchContext? db = null) =>
            new(db ?? Db, Auth, new StubCaller("Sam"), Time, Sessions, Watch);

        public async Task SessionAsync(
            bool? passes, string? why = null, DateTimeOffset? seen = null, DateTimeOffset? ended = null, Guid? keyId = null)
        {
            Db.RunnerSessions.Add(new EfHatchRunnerSession
            {
                ApiKeyId = keyId ?? Runner.Id, Kind = "loop", State = "running", StartedAt = Now,
                LastSeenAt = seen ?? Now, EndedAt = ended, Passes = passes, PassesWhy = why,
            });
            await Db.SaveChangesAsync();
        }

        public async Task<EfHatchPartThread> AddAsync(
            int? issue = null, string? thing = null, DateTimeOffset? lookAt = null, bool closed = false, bool deleted = false)
        {
            var row = new EfHatchPartThread
            {
                PartId = part!.Id, IssueId = issue is null ? null : this.issue!.Id, Thing = thing, Watching = "w", Expects = "e",
                LookAt = lookAt ?? Now.AddHours(1), CreatedAt = Now.AddDays(-1), UpdatedAt = Now.AddDays(-1),
                ClosedAt = closed ? Now.AddHours(-1) : null, DeletedAt = deleted ? Now.AddHours(-1) : null,
            };
            Db.PartThreads.Add(row);
            await Db.SaveChangesAsync();
            return row;
        }
    }

    private sealed class StubCaller(string name) : ICallerIdentity
    {
        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);
        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult<Guid?>(null);
        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult<EfPerson?>(null);
        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult<EfApiKey?>(null);
        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult<Actor?>(null);
        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(false);
        public Task<string> ActorNameAsync(CancellationToken ct) => Task.FromResult(name);
    }
}
