using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>PUT</c> and <c>DELETE /api/trains/{project}/aside/{runner}</c>: a person sets a runner aside from one project's
/// train until a person puts it back. Run on the same stubs as <see cref="DriverPressTests"/>, through the real
/// controller on the in-memory provider with the board version's own interceptors.
/// </summary>
public class TrainsAsideTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private const string Alpha = "runner-alpha";
    private const string Bravo = "runner-bravo";

    // ---- Setting aside ----

    [Fact]
    public async Task Put_SetsTheRunnerAside_AndAnswersTheProjectsEntry()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");

        var before = Assert.Single((await h.Controller().Get(default)).Value!.Trains).Election;
        Assert.Equal(Alpha, Assert.Single(before.Runners).Name);
        Assert.True(before.Runners[0].Drives);
        Assert.True(before.Runners[0].LeavesNone);

        var entry = Value(await h.Controller().SetAside("AAA", Alpha, default));

        Assert.Equal("AAA", entry.Project);
        var aside = Assert.Single(entry.Election.SetAside);
        Assert.Equal(new TrainAsideDto(Alpha, "Ada", Now), aside);
        var runner = Assert.Single(entry.Election.Runners);
        Assert.False(runner.Drives);
        Assert.Null(entry.Driver.Name);
        Assert.Equal(
            "Set aside by Ada at 2026-12-02 12:00 UTC. It cannot drive this project until somebody puts it back.", runner.Result);
        Assert.Equal(TrainChecks.Failed, runner.Checks[DriverWalk.TestIds.ToList().IndexOf(DriverWalk.SetAside)]);
        Assert.Equal(TrainChecks.NotReached, runner.Checks[^1]);
        Assert.True(entry.Election.Press.May);
    }

    [Fact]
    public async Task Put_AgainWritesNothing_NoEventAndNoChangeToAnyTime()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");
        await h.Controller().SetAside("AAA", Alpha, default);
        var updated = await h.IssueUpdatedAtAsync();
        var version = h.Version.Current;

        h.Time.Advance(TimeSpan.FromHours(3));
        h.AsAdmin("Bea");
        var entry = Value(await h.Controller().SetAside("AAA", Alpha, default));

        Assert.Equal(new TrainAsideDto(Alpha, "Ada", Now), Assert.Single(entry.Election.SetAside));
        Assert.Equal(1, await h.EventCountAsync(EfHatchIssueEvent.RunnerSetAside));
        Assert.Equal(updated, await h.IssueUpdatedAtAsync());
        Assert.Equal(version, h.Version.Current);
    }

    [Fact]
    public async Task Delete_PutsItBack_WritesTheEvent_AndTheRunnerDrivesAgain()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");
        await h.Controller().SetAside("AAA", Alpha, default);

        h.Time.Advance(TimeSpan.FromHours(1));
        await h.BeatAsync(Alpha, lastSeen: Now.AddHours(1));
        h.AsAdmin("Bea");
        var entry = Value(await h.Controller().PutBack("AAA", Alpha, default));

        Assert.Empty(entry.Election.SetAside);
        Assert.Equal(Alpha, entry.Driver.Name);
        Assert.True(Assert.Single(entry.Election.Runners).Drives);

        var put = await h.EventsAsync(EfHatchIssueEvent.RunnerPutBack);
        var one = Assert.Single(put);
        Assert.Equal("Bea", one.Actor);
        Assert.Equal(Alpha, JsonDocument.Parse(one.Payload!).RootElement.GetProperty("runner").GetString());
        Assert.Equal(Now.AddHours(1), one.At);
    }

    [Fact]
    public async Task Delete_OfARunnerThatIsNotSetAside_WritesNothing()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");
        var version = h.Version.Current;

        var entry = Value(await h.Controller().PutBack("AAA", Alpha, default));

        Assert.Empty(entry.Election.SetAside);
        Assert.Equal(0, await h.EventCountAsync(EfHatchIssueEvent.RunnerPutBack));
        Assert.Equal(version, h.Version.Current);
    }

    [Fact]
    public async Task EachPress_WritesOneEvent_OnTheHeadTicket_TheActorThePerson_TheRunnerNamed()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");

        await h.Controller().SetAside("AAA", Alpha, default);

        var one = Assert.Single(await h.EventsAsync(EfHatchIssueEvent.RunnerSetAside));
        Assert.Equal(h.HeadId, one.IssueId);
        Assert.Equal("Ada", one.Actor);
        Assert.Equal(Now, one.At);
        Assert.Equal($$"""{"runner":"{{Alpha}}"}""", one.Payload);
        Assert.Equal(Now, await h.IssueUpdatedAtAsync());
    }

    [Fact]
    public async Task WithNoHead_NoEventIsWritten_AndTheReadStillSaysWhoAndWhen()
    {
        var h = await NewAsync(head: false);
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");

        var entry = Value(await h.Controller().SetAside("AAA", Alpha, default));

        Assert.Equal(new TrainAsideDto(Alpha, "Ada", Now), Assert.Single(entry.Election.SetAside));
        Assert.Equal(0, await h.EventCountAsync());
    }

    // ---- Who may ----

    [Fact]
    public async Task AKey_IsRefusedWith403_OnBothRoutes_EvenAnAdminsOwn()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsKey("Claude");

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>((await h.Controller().SetAside("AAA", Alpha, default)).Result).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>((await h.Controller().PutBack("AAA", Alpha, default)).Result).StatusCode);
        Assert.Empty(await h.AsidesAsync());
    }

    [Fact]
    public async Task ANonOwner_IsRefusedWith403_AndTheSentenceNamesTheProject()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsUser("Bea");

        var refused = Assert.IsType<ObjectResult>((await h.Controller().SetAside("AAA", Alpha, default)).Result);

        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal("Only an owner of AAA, or an admin, may change who drives it.", refused.Value);
        Assert.Empty(await h.AsidesAsync());
    }

    [Fact]
    public async Task AnOwnerOfTheProject_May()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        var ada = h.AsUser("Ada");
        await h.OwnAsync(ada);

        var entry = Value(await h.Controller().SetAside("AAA", Alpha, default));

        Assert.Single(entry.Election.SetAside);
    }

    [Fact]
    public async Task WithTheWallOff_ThePersonAtTheBoard_May()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.Auth = Options.Create(new AuthOptions { Enabled = false });
        h.Actors.Me = h.Actors.AddPerson("local");
        h.Caller.Local = h.Actors.Me;

        var entry = Value(await h.Controller().SetAside("AAA", Alpha, default));

        Assert.Equal("local", Assert.Single(entry.Election.SetAside).By);
    }

    // ---- What it refuses ----

    [Theory]
    [InlineData("NOPE")]
    [InlineData("")]
    public async Task AnUnknownProject_Is404_OnBothRoutes(string key)
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");

        Assert.IsType<NotFoundResult>((await h.Controller().SetAside(key, Alpha, default)).Result);
        Assert.IsType<NotFoundResult>((await h.Controller().PutBack(key, Alpha, default)).Result);
    }

    [Fact]
    public async Task AProjectKey_IsReadWhateverItsCase()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");

        Assert.Single(Value(await h.Controller().SetAside("aaa", Alpha, default)).Election.SetAside);
    }

    [Fact]
    public async Task ANameNoRunnerHas_Is400_WithTheReason_AndWritesNothing()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");

        var refused = Assert.IsType<BadRequestObjectResult>((await h.Controller().SetAside("AAA", "nobody", default)).Result);

        Assert.Contains("\"nobody\" is not a runner", (string)refused.Value!);
        Assert.IsType<BadRequestObjectResult>((await h.Controller().PutBack("AAA", "nobody", default)).Result);
        Assert.Empty(await h.AsidesAsync());
        Assert.Equal(0, await h.EventCountAsync());
    }

    [Fact]
    public async Task APutBack_ForARunnerWhoseKeyIsGone_StillWorks()
    {
        var h = await NewAsync();
        h.AsAdmin("Ada");
        await h.AsideDirectAsync("ghost", "Ada");

        var entry = Value(await h.Controller().PutBack("AAA", "ghost", default));

        Assert.Empty(entry.Election.SetAside);
        Assert.Empty(await h.AsidesAsync());
    }

    // ---- What it does ----

    [Fact]
    public async Task ASetAsideRunner_DrivesItsOtherProjects_AndTheNextRunnerDrivesThisOne()
    {
        var h = await NewAsync(second: true);
        await h.BeatAsync(Alpha, firstSeen: Now.AddDays(-9));
        await h.BeatAsync(Bravo, firstSeen: Now.AddDays(-1));
        h.AsAdmin("Ada");

        var read = (await h.Controller().Get(default)).Value!;
        Assert.Equal([Alpha, Alpha], read.Trains.Select(t => t.Driver.Name));

        await h.Controller().SetAside("AAA", Alpha, default);

        read = (await h.Controller().Get(default)).Value!;
        var aaa = read.Trains.Single(t => t.Project == "AAA");
        var bbb = read.Trains.Single(t => t.Project == "BBB");
        Assert.Equal(Bravo, aaa.Driver.Name);
        Assert.Equal(Alpha, bbb.Driver.Name);
        Assert.Empty(bbb.Election.SetAside);

        // Alpha is set aside and so no longer able; bravo is the only one that is, so setting it aside would leave nobody.
        Assert.False(aaa.Election.Runners.Single(r => r.Name == Alpha).LeavesNone);
        Assert.True(aaa.Election.Runners.Single(r => r.Name == Bravo).LeavesNone);
    }

    [Fact]
    public async Task LeavesNone_IsTrueOfTheOnlyRunnerThatCanDrive_AndFalseOnceAnotherCan()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");

        Assert.True(Assert.Single((await h.Controller().Get(default)).Value!.Trains[0].Election.Runners).LeavesNone);

        await h.BeatAsync(Bravo);
        var runners = (await h.Controller().Get(default)).Value!.Trains[0].Election.Runners;

        Assert.Equal([Alpha, Bravo], runners.Select(r => r.Name));
        Assert.All(runners, r => Assert.False(r.LeavesNone));
    }

    [Fact]
    public async Task ItLasts_ANewHead_ARunnerBeat_AndThePassOverLeaveItAlone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        await h.BeatAsync(Bravo);
        h.AsAdmin("Ada");
        await h.Controller().SetAside("AAA", Alpha, default);

        // The head moves on, which is where the board forgets its own pass-over; both runners beat again.
        // Alpha is still set aside.
        await h.NewHeadAsync();
        await h.BeatAsync(Alpha, lastSeen: Now.AddSeconds(30));
        await h.BeatAsync(Bravo, lastSeen: Now.AddSeconds(30));
        h.Time.Advance(TimeSpan.FromSeconds(30));

        var entry = Assert.Single((await h.Controller().Get(default)).Value!.Trains);

        Assert.Equal(new TrainAsideDto(Alpha, "Ada", Now), Assert.Single(entry.Election.SetAside));
        Assert.Equal(Bravo, entry.Driver.Name);
        Assert.False(entry.Election.Runners.Single(r => r.Name == Alpha).Drives);
    }

    [Fact]
    public async Task ASetAsideRunner_NobodyElseCanReplace_LeavesTheProjectWithNoDriver_EvenPassedOver()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");
        await h.PassOverAsync(Alpha);

        var entry = Value(await h.Controller().SetAside("AAA", Alpha, default));

        Assert.Null(entry.Driver.Name);
        Assert.False(Assert.Single(entry.Election.Runners).Drives);
    }

    [Fact]
    public async Task APress_EndsTheSharedAnswerAtOnce()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");
        var before = h.Version.Current;

        await h.Controller().SetAside("AAA", Alpha, default);
        var set = h.Version.Current;
        await h.Controller().PutBack("AAA", Alpha, default);

        Assert.True(set > before);
        Assert.True(h.Version.Current > set);
    }

    [Fact]
    public async Task TheElection_ListsEveryRunnerSetAside_OldestFirst()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        await h.BeatAsync(Bravo);
        h.AsAdmin("Ada");
        await h.Controller().SetAside("AAA", Bravo, default);
        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.Controller().SetAside("AAA", Alpha, default);

        var listed = (await h.Controller().Get(default)).Value!.Trains[0].Election.SetAside;

        Assert.Equal([Bravo, Alpha], listed.Select(a => a.Runner));
        Assert.Equal([Now, Now.AddMinutes(5)], listed.Select(a => a.At));
    }

    // ---- Harness ----

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");

    private static EfPerson Person(Guid id, string name, PersonRole role) =>
        new() { Id = id, Name = name, Role = role, CreatedAt = Now, UpdatedAt = Now };

    private sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required BoardVersion Version { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public long HeadId { get; set; }

        public StubActorDirectory Actors { get; } = new();
        public StubCallerIdentity Caller { get; } = new();
        public IOptions<AuthOptions> Auth { get; set; } = Microsoft.Extensions.Options.Options.Create(new AuthOptions { Enabled = true });

        public IAuthService Keys { get; } = new AuthService(
            new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options),
            Microsoft.Extensions.Options.Options.Create(new AuthOptions()), new FakeTimeProvider(Now), NullLogger<AuthService>.Instance);

        public TrainsController Controller()
        {
            var db = new HatchContext(Options);
            var runners = new Runners(
                Microsoft.Extensions.Options.Options.Create(new HatchOptions()), Auth, new StubHatchRevision());
            return new TrainsController(
                db, Actors, TestClaims.With(), Time, runners, Keys, new RunnerSessions(runners), Caller, Auth,
                new DriverPress(db, Actors, Caller, Auth));
        }

        public Actor AsAdmin(string name)
        {
            var actor = Actors.AddPerson(name);
            Actors.Me = actor;
            Caller.Person = Person(actor.Id, name, PersonRole.Admin);
            return actor;
        }

        public Actor AsUser(string name)
        {
            var actor = Actors.AddPerson(name);
            Actors.Me = actor;
            Caller.Person = Person(actor.Id, name, PersonRole.User);
            return actor;
        }

        public void AsKey(string name)
        {
            Actors.Me = Actors.AddKey(name);
            Caller.Person = null;
            Caller.ApiKey = new EfApiKey
            {
                Name = name, Prefix = "hatch_ak_", Hash = [], CreatedAt = Now,
                Owner = Person(Guid.NewGuid(), "Admin", PersonRole.Admin),
            };
        }

        public async Task OwnAsync(Actor person)
        {
            await using var db = new HatchContext(Options);
            db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = ProjectId, PersonId = person.Id, Role = ProjectMemberRole.Owner, CreatedAt = Now });
            await db.SaveChangesAsync();
        }

        public async Task BeatAsync(string name, DateTimeOffset? firstSeen = null, DateTimeOffset? lastSeen = null, Guid? forPersonId = null)
        {
            await using var db = new HatchContext(Options);
            var beat = await db.LegacyRunners.FirstOrDefaultAsync(r => r.Name == name);
            if (beat is null)
                db.LegacyRunners.Add(new EfHatchRunner
                {
                    Name = name, Kind = EfHatchRunner.LoopKind, FirstSeenAt = firstSeen ?? Now.AddDays(-1), LastSeenAt = lastSeen ?? Now,
                    State = EfHatchRunner.Running, Standing = true, ForPersonId = forPersonId,
                });
            else
                beat.LastSeenAt = lastSeen ?? Now;
            await db.SaveChangesAsync();
        }

        /// <summary>A head the board is watching, as the loop leaves it: a new ticket, and the board's own pass-over forgotten.</summary>
        public async Task NewHeadAsync()
        {
            await using var db = new HatchContext(Options);
            var statusId = (await db.Statuses.FirstAsync()).Id;
            var issue = new EfHatchIssue
            {
                ProjectId = ProjectId, Number = 2, Type = "story", Title = "Another head", Description = "", StatusId = statusId,
                Rank = 2, CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now,
            };
            db.Issues.Add(issue);
            await db.SaveChangesAsync();

            var project = await db.Projects.SingleAsync(p => p.Id == ProjectId);
            project.TrainWatchedIssueId = issue.Id;
            project.TrainWatchedSince = Now;
            project.TrainStalledDriver = null;
            await db.SaveChangesAsync();
            HeadId = issue.Id;
        }

        public async Task PassOverAsync(string? driver)
        {
            await using var db = new HatchContext(Options);
            (await db.Projects.SingleAsync(p => p.Id == ProjectId)).TrainStalledDriver = driver;
            await db.SaveChangesAsync();
        }

        public async Task AsideDirectAsync(string runner, string by)
        {
            await using var db = new HatchContext(Options);
            db.ProjectRunnerAsides.Add(new EfHatchProjectRunnerAside { ProjectId = ProjectId, Runner = runner, SetBy = by, SetAt = Now });
            await db.SaveChangesAsync();
        }

        public async Task<List<EfHatchProjectRunnerAside>> AsidesAsync()
        {
            await using var db = new HatchContext(Options);
            return await db.ProjectRunnerAsides.AsNoTracking().ToListAsync();
        }

        public async Task<List<EfHatchIssueEvent>> EventsAsync(string kind)
        {
            await using var db = new HatchContext(Options);
            return await db.IssueEvents.AsNoTracking().Where(e => e.Kind == kind).ToListAsync();
        }

        public async Task<int> EventCountAsync(string? kind = null)
        {
            await using var db = new HatchContext(Options);
            return await db.IssueEvents.AsNoTracking()
                .CountAsync(e => kind == null ? e.Kind == EfHatchIssueEvent.RunnerSetAside || e.Kind == EfHatchIssueEvent.RunnerPutBack : e.Kind == kind);
        }

        public async Task<DateTimeOffset> IssueUpdatedAtAsync()
        {
            await using var db = new HatchContext(Options);
            return (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == HeadId)).UpdatedAt;
        }
    }

    private static async Task<Harness> NewAsync(bool head = true, bool second = false)
    {
        var version = new BoardVersion();
        var options = new DbContextOptionsBuilder<HatchContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).AddInterceptors(version.Interceptors).Options;

        await using var db = new HatchContext(options);
        var status = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        db.Statuses.Add(status);
        var project = new EfHatchProject { Key = "AAA", Name = "AAA", CreatedAt = Now };
        db.Projects.Add(project);
        if (second) db.Projects.Add(new EfHatchProject { Key = "BBB", Name = "BBB", CreatedAt = Now });
        await db.SaveChangesAsync();

        long headId = 0;
        if (head)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = project.Id, Number = 1, Type = "story", Title = "A head", Description = "", StatusId = status.Id,
                Rank = 1, CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now.AddDays(-1),
            };
            db.Issues.Add(issue);
            await db.SaveChangesAsync();
            project.TrainWatchedIssueId = issue.Id;
            project.TrainWatchedSince = Now;
            await db.SaveChangesAsync();
            headId = issue.Id;
        }

        return new Harness
        {
            Options = options,
            Version = version,
            Time = new FakeTimeProvider(Now),
            ProjectId = project.Id,
            HeadId = headId,
        };
    }
}
