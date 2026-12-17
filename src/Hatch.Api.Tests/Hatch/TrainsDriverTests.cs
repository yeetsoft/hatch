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
/// <c>PUT</c> and <c>DELETE /api/trains/{project}/driver</c>: a person chooses which runner drives one project's
/// train, ahead of the one running longest, and clears the choice. Run on the same stubs as
/// <see cref="TrainsAsideTests"/>, through the real controller on the in-memory provider.
/// </summary>
public class TrainsDriverTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    // Alpha has run longest; Bravo is the one a person chooses.
    private const string Alpha = "runner-alpha";
    private const string Bravo = "runner-bravo";

    private static readonly DateTimeOffset AlphaSince = Now.AddDays(-9);
    private static readonly DateTimeOffset BravoSince = Now.AddDays(-1);

    private static TrainDriverRequest Pick(string? runner) => new(runner);

    // ---- Choosing ----

    [Fact]
    public async Task Put_ChoosesTheRunner_ThoughtheOlderOneWouldDrive_AndAnswersTheProjectsEntry()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha, firstSeen: AlphaSince);
        await h.BeatAsync(Bravo, firstSeen: BravoSince);
        h.AsAdmin("Ada");

        var before = Assert.Single((await h.Controller().Get(default)).Value!.Trains);
        Assert.Equal(Alpha, before.Driver.Name);
        Assert.Null(before.Election.Chosen);

        var entry = Value(await h.Controller().PutDriver("AAA", Pick(Bravo), default));

        Assert.Equal("AAA", entry.Project);
        Assert.Equal(Bravo, entry.Driver.Name);
        var chosen = Assert.IsType<TrainChosenDto>(entry.Election.Chosen);
        Assert.Equal(new TrainChosenDto(Bravo, "Ada", Now, true, null, "Drives. Ada chose it at 2026-12-02 12:00 UTC.", null), chosen);

        var bravo = entry.Election.Runners.Single(r => r.Name == Bravo);
        var alpha = entry.Election.Runners.Single(r => r.Name == Alpha);
        Assert.True(bravo.Chosen);
        Assert.True(bravo.Drives);
        Assert.False(alpha.Chosen);
        Assert.False(alpha.Drives);
        Assert.Equal("Can drive. runner-bravo is the chosen driver.", alpha.Result);
        Assert.Equal(Bravo, entry.Election.Runners[0].Name);
        Assert.Equal((Bravo, "Ada", (DateTimeOffset?)Now), await h.ChosenAsync());
    }

    [Fact]
    public async Task Delete_ClearsTheChoice_AndTheAbleRunnerRunningLongestDrivesAgain()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha, firstSeen: AlphaSince);
        await h.BeatAsync(Bravo, firstSeen: BravoSince);
        h.AsAdmin("Ada");
        await h.Controller().PutDriver("AAA", Pick(Bravo), default);

        var entry = Value(await h.Controller().ClearDriver("AAA", default));

        Assert.Equal(Alpha, entry.Driver.Name);
        Assert.Null(entry.Election.Chosen);
        Assert.DoesNotContain(entry.Election.Runners, r => r.Chosen);
        Assert.Equal((null, null, (DateTimeOffset?)null), await h.ChosenAsync());
    }

    [Fact]
    public async Task ChoosingAnother_ReplacesTheChoice_WithWhoAndWhen()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha, firstSeen: AlphaSince);
        await h.BeatAsync(Bravo, firstSeen: BravoSince);
        h.AsAdmin("Ada");
        await h.Controller().PutDriver("AAA", Pick(Bravo), default);
        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.BeatAsync(Alpha, lastSeen: Now.AddMinutes(5));
        h.AsAdmin("Bea");

        var entry = Value(await h.Controller().PutDriver("AAA", Pick(Alpha), default));

        Assert.Equal(new TrainChosenDto(Alpha, "Bea", Now.AddMinutes(5), true, null, "Drives. Bea chose it at 2026-12-02 12:05 UTC.", null), entry.Election.Chosen);
        Assert.Equal(2, await h.EventCountAsync(EfHatchIssueEvent.DriverChosen));
    }

    // ---- Writing nothing ----

    [Fact]
    public async Task SendingTheChoiceTheBoardAlreadyHolds_WritesNothing_NoEventAndNoChangeToAnyTime()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");
        await h.Controller().PutDriver("AAA", Pick(Alpha), default);
        var updated = await h.IssueUpdatedAtAsync();
        h.Time.Advance(TimeSpan.FromMinutes(7));
        h.AsAdmin("Bea");

        var entry = Value(await h.Controller().PutDriver("AAA", Pick(Alpha), default));

        Assert.Equal(("Ada", Now), (entry.Election.Chosen!.By, entry.Election.Chosen.At));
        Assert.Equal(1, await h.EventCountAsync(EfHatchIssueEvent.DriverChosen));
        Assert.Equal(updated, await h.IssueUpdatedAtAsync());
        Assert.Equal((Alpha, "Ada", (DateTimeOffset?)Now), await h.ChosenAsync());
    }

    [Fact]
    public async Task Delete_WithNobodyChosen_WritesNothing()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");

        var entry = Value(await h.Controller().ClearDriver("AAA", default));

        Assert.Null(entry.Election.Chosen);
        Assert.Equal(0, await h.EventCountAsync(EfHatchIssueEvent.DriverCleared));
        Assert.Equal((DateTimeOffset)Now.AddDays(-1), await h.IssueUpdatedAtAsync());
    }

    // ---- The trail ----

    [Fact]
    public async Task EachPress_WritesOneEvent_OnTheHeadTicket_TheActorThePerson_TheRunnerNamed()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");

        await h.Controller().PutDriver("AAA", Pick(Alpha), default);
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.Controller().ClearDriver("AAA", default);

        var chosen = Assert.Single(await h.EventsAsync(EfHatchIssueEvent.DriverChosen));
        var cleared = Assert.Single(await h.EventsAsync(EfHatchIssueEvent.DriverCleared));
        Assert.Equal("driver_chosen", chosen.Kind);
        Assert.Equal("driver_cleared", cleared.Kind);
        Assert.Equal(h.HeadId, chosen.IssueId);
        Assert.Equal(h.HeadId, cleared.IssueId);
        Assert.Equal("Ada", chosen.Actor);
        Assert.Equal("Ada", cleared.Actor);
        Assert.Equal(Alpha, JsonDocument.Parse(chosen.Payload!).RootElement.GetProperty("runner").GetString());
        Assert.Equal(Alpha, JsonDocument.Parse(cleared.Payload!).RootElement.GetProperty("runner").GetString());
        Assert.Equal(Now, chosen.At);
        Assert.Equal(Now.AddMinutes(1), cleared.At);
        Assert.Equal(Now.AddMinutes(1), await h.IssueUpdatedAtAsync());
    }

    [Fact]
    public async Task WithNoHead_NoEventIsWritten_AndTheReadStillSaysWhoAndWhen()
    {
        var h = await NewAsync(head: false);
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");

        var entry = Value(await h.Controller().PutDriver("AAA", Pick(Alpha), default));
        Assert.Equal(("Ada", Now), (entry.Election.Chosen!.By, entry.Election.Chosen.At));
        Value(await h.Controller().ClearDriver("AAA", default));

        Assert.Equal(0, await h.EventCountAsync(EfHatchIssueEvent.DriverChosen));
        Assert.Equal(0, await h.EventCountAsync(EfHatchIssueEvent.DriverCleared));
    }

    [Fact]
    public async Task APress_EndsTheSharedAnswerAtOnce()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");
        var before = h.Version.Current;

        await h.Controller().PutDriver("AAA", Pick(Alpha), default);
        var set = h.Version.Current;
        await h.Controller().ClearDriver("AAA", default);

        Assert.True(set > before);
        Assert.True(h.Version.Current > set);
    }

    // ---- Who may ----

    [Fact]
    public async Task AKey_IsRefusedWith403_OnBothRoutes_EvenAnAdminsOwn()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsKey("Claude");

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>((await h.Controller().PutDriver("AAA", Pick(Alpha), default)).Result).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>((await h.Controller().ClearDriver("AAA", default)).Result).StatusCode);
        Assert.Equal((null, null, (DateTimeOffset?)null), await h.ChosenAsync());
    }

    [Fact]
    public async Task ANonOwner_IsRefusedWith403_AndTheSentenceNamesTheProject()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsUser("Bea");

        var refused = Assert.IsType<ObjectResult>((await h.Controller().PutDriver("AAA", Pick(Alpha), default)).Result);

        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal("Only an owner of AAA, or an admin, may change who drives it.", refused.Value);
        Assert.Equal((null, null, (DateTimeOffset?)null), await h.ChosenAsync());
    }

    [Fact]
    public async Task AnOwnerOfTheProject_May()
    {
        var h = await NewAsync();
        var ada = h.AsUser("Ada");
        await h.OwnAsync(ada);
        await h.BeatAsync(Alpha, forPersonId: ada.Id);

        var entry = Value(await h.Controller().PutDriver("AAA", Pick(Alpha), default));

        Assert.Equal(Alpha, entry.Election.Chosen!.Runner);
    }

    [Fact]
    public async Task WithTheWallOff_ThePersonAtTheBoard_May()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.Auth = Options.Create(new AuthOptions { Enabled = false });
        h.Actors.Me = h.Actors.AddPerson("local");
        h.Caller.Local = h.Actors.Me;

        var entry = Value(await h.Controller().PutDriver("AAA", Pick(Alpha), default));

        Assert.Equal("local", entry.Election.Chosen!.By);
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

        Assert.IsType<NotFoundResult>((await h.Controller().PutDriver(key, Pick(Alpha), default)).Result);
        Assert.IsType<NotFoundResult>((await h.Controller().ClearDriver(key, default)).Result);
    }

    [Fact]
    public async Task AProjectKey_IsReadWhateverItsCase()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");

        Assert.Equal(Alpha, Value(await h.Controller().PutDriver("aaa", Pick(Alpha), default)).Election.Chosen!.Runner);
    }

    [Theory]
    [InlineData("nobody")]
    [InlineData("")]
    [InlineData(null)]
    public async Task ANameNoRunnerHas_Is400_WithTheReason_AndWritesNothing(string? name)
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");

        var refused = Assert.IsType<BadRequestObjectResult>((await h.Controller().PutDriver("AAA", Pick(name), default)).Result);

        Assert.Contains("is not a runner the board knows", (string)refused.Value!);
        Assert.Equal((null, null, (DateTimeOffset?)null), await h.ChosenAsync());
        Assert.Equal(0, await h.EventCountAsync(EfHatchIssueEvent.DriverChosen));
    }

    [Fact]
    public async Task ARunnerNotHeardFrom_Is409_NamingTheTest_AndNothingIsWritten()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        await h.BeatAsync(Bravo, lastSeen: Now.AddHours(-3));
        h.AsAdmin("Ada");

        var refused = Assert.IsType<ConflictObjectResult>((await h.Controller().PutDriver("AAA", Pick(Bravo), default)).Result);

        Assert.StartsWith($"{Bravo} cannot drive AAA. Not heard from in ", (string)refused.Value!);
        Assert.Equal((null, null, (DateTimeOffset?)null), await h.ChosenAsync());
        Assert.Equal(0, await h.EventCountAsync(EfHatchIssueEvent.DriverChosen));
    }

    [Fact]
    public async Task ARunnerSetAside_Is409_NamingWhoSetItAside()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        await h.BeatAsync(Bravo);
        h.AsAdmin("Ada");
        await h.AsideDirectAsync(Bravo, "Bea");

        var refused = Assert.IsType<ConflictObjectResult>((await h.Controller().PutDriver("AAA", Pick(Bravo), default)).Result);

        Assert.Equal(
            $"{Bravo} cannot drive AAA. Set aside by Bea at 2026-12-02 12:00 UTC. It cannot drive this project until somebody puts it back.",
            refused.Value);
        Assert.Equal((null, null, (DateTimeOffset?)null), await h.ChosenAsync());
    }

    [Fact]
    public async Task ARunnerThePassOverSkipped_Is409_AndTheOtherOneIsStillChoosable()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha, firstSeen: AlphaSince);
        await h.BeatAsync(Bravo, firstSeen: BravoSince);
        h.AsAdmin("Ada");
        await h.PassOverAsync(Alpha);

        var refused = Assert.IsType<ConflictObjectResult>((await h.Controller().PutDriver("AAA", Pick(Alpha), default)).Result);

        Assert.StartsWith($"{Alpha} cannot drive AAA. Passed over at 12:00 UTC. {Bravo} drives instead.", (string)refused.Value!);
        Assert.Equal(Bravo, Value(await h.Controller().PutDriver("AAA", Pick(Bravo), default)).Election.Chosen!.Runner);
    }

    // ---- What it does ----

    [Fact]
    public async Task AChosenRunnerThatFailsATest_LeavesTheUsualRuleToFillIn_TheChoiceStays_AndItDrivesAgainWithNoPress()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha, firstSeen: AlphaSince);
        await h.BeatAsync(Bravo, firstSeen: BravoSince);
        h.AsAdmin("Ada");
        await h.Controller().PutDriver("AAA", Pick(Bravo), default);

        // Bravo goes quiet: its last beat is older than the board waits.
        await h.BeatAsync(Bravo, lastSeen: Now.AddHours(-3));
        var failing = Assert.Single((await h.Controller().Get(default)).Value!.Trains);

        Assert.Equal(Alpha, failing.Driver.Name);
        var chosen = Assert.IsType<TrainChosenDto>(failing.Election.Chosen);
        Assert.Equal((Bravo, "Ada", Now, false), (chosen.Runner, chosen.By, chosen.At, chosen.Drives));
        Assert.Equal(DriverWalk.Heard, chosen.FailedTest);
        Assert.StartsWith("Cannot drive. Not heard from in ", chosen.Result);
        Assert.Equal(Alpha, chosen.Instead);
        Assert.Equal(Bravo, failing.Election.Runners.Single(r => r.Chosen).Name);
        Assert.Equal((Bravo, "Ada", (DateTimeOffset?)Now), await h.ChosenAsync());

        // Bravo is heard from again, and nobody presses anything.
        await h.BeatAsync(Bravo);
        var back = Assert.Single((await h.Controller().Get(default)).Value!.Trains);

        Assert.Equal(Bravo, back.Driver.Name);
        Assert.True(back.Election.Chosen!.Drives);
        Assert.Null(back.Election.Chosen.FailedTest);
        Assert.Null(back.Election.Chosen.Instead);
    }

    [Fact]
    public async Task SettingTheChosenRunnerAside_Wins_TheChoiceStays_AndTheEntrySaysWhy()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha, firstSeen: AlphaSince);
        await h.BeatAsync(Bravo, firstSeen: BravoSince);
        h.AsAdmin("Ada");
        await h.Controller().PutDriver("AAA", Pick(Bravo), default);

        var entry = Value(await h.Controller().SetAside("AAA", Bravo, default));

        Assert.Equal(Alpha, entry.Driver.Name);
        var chosen = entry.Election.Chosen!;
        Assert.False(chosen.Drives);
        Assert.Equal(DriverWalk.SetAside, chosen.FailedTest);
        Assert.StartsWith("Set aside by Ada at ", chosen.Result);
        Assert.Equal(Alpha, chosen.Instead);
        Assert.Equal(Bravo, (await h.ChosenAsync()).Runner);

        // Put back, it drives again.
        var back = Value(await h.Controller().PutBack("AAA", Bravo, default));
        Assert.Equal(Bravo, back.Driver.Name);
        Assert.True(back.Election.Chosen!.Drives);
    }

    [Fact]
    public async Task AChosenDriverThePassOverSkips_LeavesTheTrainToTheNextRunner_OrTakesItBackWhenNobodyElseCan()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha, firstSeen: AlphaSince);
        await h.BeatAsync(Bravo, firstSeen: BravoSince);
        h.AsAdmin("Ada");
        await h.Controller().PutDriver("AAA", Pick(Bravo), default);

        await h.PassOverAsync(Bravo);
        var passed = Assert.Single((await h.Controller().Get(default)).Value!.Trains);

        Assert.Equal(Alpha, passed.Driver.Name);
        Assert.Equal(DriverWalk.PassedOver, passed.Election.Chosen!.FailedTest);
        Assert.Equal(Alpha, passed.Election.Chosen.Instead);
        Assert.Equal(Bravo, (await h.ChosenAsync()).Runner);

        // With Alpha quiet, nobody else can drive, so the chosen runner gets the train straight back.
        await h.BeatAsync(Alpha, lastSeen: Now.AddHours(-3));
        var alone = Assert.Single((await h.Controller().Get(default)).Value!.Trains);

        Assert.Equal(Bravo, alone.Driver.Name);
        Assert.True(alone.Election.Chosen!.Drives);
    }

    [Fact]
    public async Task AChosenRunnerWhoseKeyIsGone_ReadsAsNeverHeardFrom_AndTheUsualRuleDrives()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha);
        h.AsAdmin("Ada");
        await h.ChooseDirectAsync("ghost");

        var entry = Assert.Single((await h.Controller().Get(default)).Value!.Trains);

        Assert.Equal(Alpha, entry.Driver.Name);
        var chosen = entry.Election.Chosen!;
        Assert.Equal(("ghost", false, DriverWalk.Heard, Alpha), (chosen.Runner, chosen.Drives, chosen.FailedTest, chosen.Instead));
        Assert.Equal("Cannot drive. It has never been heard from.", chosen.Result);
    }

    [Fact]
    public async Task AChoiceOnOneProject_LeavesTheRunnersOtherProjectsAlone()
    {
        var h = await NewAsync(second: true);
        await h.BeatAsync(Alpha, firstSeen: AlphaSince);
        await h.BeatAsync(Bravo, firstSeen: BravoSince);
        h.AsAdmin("Ada");

        var trains = (await Value2(h.Controller().PutDriver("AAA", Pick(Bravo), default), h)).Trains;

        Assert.Equal(Bravo, trains.Single(t => t.Project == "AAA").Driver.Name);
        Assert.Equal(Alpha, trains.Single(t => t.Project == "BBB").Driver.Name);
        Assert.Null(trains.Single(t => t.Project == "BBB").Election.Chosen);
    }

    [Fact]
    public async Task TheQueuesSentence_TheHeartbeatsAnswer_AndTheRead_NameOneDriver()
    {
        var h = await NewAsync();
        await h.BeatAsync(Alpha, firstSeen: AlphaSince);
        await h.BeatAsync(Bravo, firstSeen: BravoSince);
        h.AsAdmin("Ada");
        await h.Controller().PutDriver("AAA", Pick(Bravo), default);

        await AssertOneDriverAsync(h, Bravo, Alpha);

        // And again while the chosen runner cannot drive: the usual rule fills in on all three.
        await h.Controller().SetAside("AAA", Bravo, default);
        await AssertOneDriverAsync(h, Alpha, Bravo);
    }

    private static async Task AssertOneDriverAsync(Harness h, string drives, string doesNot)
    {
        await using var db = new HatchContext(h.Options);
        var runners = new Runners(Microsoft.Extensions.Options.Options.Create(new HatchOptions()), h.Auth, new StubHatchRevision());

        var byRunner = await runners.DriversAsync(db, h.Keys, Now, default);
        Assert.Contains("AAA", byRunner[drives]);
        Assert.DoesNotContain("AAA", byRunner.GetValueOrDefault(doesNot) ?? []);

        var projectDrivers = await runners.ProjectDriversAsync(db, h.Keys, Now, default);
        Assert.Equal(drives, projectDrivers[h.ProjectId].Name);

        var roster = await runners.ProjectRosterAsync(db, h.Keys, Now, default);
        Assert.Equal(drives, roster[h.ProjectId][0].Name);

        var election = await runners.ElectionAsync(db, h.Keys, Now, default);
        Assert.Equal(drives, Assert.Single(election[h.ProjectId], r => r.Drives).Name);

        var read = Assert.Single((await h.Controller().Get(default)).Value!.Trains);
        Assert.Equal(drives, read.Driver.Name);
    }

    private static async Task<TrainsDto> Value2(Task<ActionResult<TrainDto>> press, Harness h)
    {
        Value(await press);
        return (await h.Controller().Get(default)).Value!;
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
            if (driver is not null && HeadId != 0)
                db.IssueEvents.Add(new EfHatchIssueEvent
                {
                    IssueId = HeadId, Actor = "board", Kind = EfHatchIssueEvent.DriverStalled, At = Now,
                    Payload = JsonSerializer.Serialize(new { passedOver = driver }),
                });
            await db.SaveChangesAsync();
        }

        public async Task AsideDirectAsync(string runner, string by)
        {
            await using var db = new HatchContext(Options);
            db.ProjectRunnerAsides.Add(new EfHatchProjectRunnerAside { ProjectId = ProjectId, Runner = runner, SetBy = by, SetAt = Now });
            await db.SaveChangesAsync();
        }

        public async Task<(string? Runner, string? By, DateTimeOffset? At)> ChosenAsync()
        {
            await using var db = new HatchContext(Options);
            var p = await db.Projects.AsNoTracking().SingleAsync(x => x.Id == ProjectId);
            return (p.TrainChosenDriver, p.TrainChosenBy, p.TrainChosenAt);
        }

        public async Task ChooseDirectAsync(string runner)
        {
            await using var db = new HatchContext(Options);
            var p = await db.Projects.SingleAsync(x => x.Id == ProjectId);
            p.TrainChosenDriver = runner;
            p.TrainChosenBy = "Ada";
            p.TrainChosenAt = Now;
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
