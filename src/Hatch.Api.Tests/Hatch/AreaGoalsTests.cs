using System.Text.Json;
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
/// <c>PUT /api/areas/goals</c>: the goals of many areas in one call. Each area follows the rules of one goal and
/// answers in the same words; the ones that refuse are named and the rest are written, in one save.
/// </summary>
public class AreaGoalsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ALevel_OnThreeAreas_ChangesAllThree_WithTheDay_AndOneGoalSetEventEach()
    {
        var h = await NewAsync();
        var ids = new[] { await h.AreaAsync("Alerts"), await h.AreaAsync("Billing"), await h.AreaAsync("Search") };

        var day = new DateOnly(2027, 3, 31);
        var result = Result(await h.Areas.PutGoals(new AreaGoalsRequest(ids, 5, day), default));

        Assert.Equal(ids, result.Changed);
        Assert.Empty(result.Unchanged);
        Assert.Empty(result.Failures);
        foreach (var id in ids)
        {
            var area = await AreaWrites.ReadOneAsync(h.Db, id, default);
            Assert.Equal((5, (DateOnly?)day), (area.GoalLevel, area.GoalBy));
        }

        Assert.Equal(3, await h.Db.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.GoalSet));
        Assert.Equal(ids.Order(), await h.Db.ProjectEvents.Where(e => e.Kind == EfHatchProjectEvent.GoalSet).Select(e => e.AreaId!.Value).OrderBy(i => i).ToListAsync());
    }

    [Fact]
    public async Task ANullLevel_Clears_TheOnesWithAGoal_AndLeavesAnAreaWithNoneUnchanged()
    {
        var h = await NewAsync();
        var set = await h.AreaAsync("Alerts");
        var bare = await h.AreaAsync("Billing");
        await h.Areas.PutGoal(set, new AreaGoalRequest(5), default);
        var before = await h.Db.ProjectEvents.CountAsync();

        var result = Result(await h.Areas.PutGoals(new AreaGoalsRequest([set, bare], null), default));

        Assert.Equal([set], result.Changed);
        Assert.Equal([bare], result.Unchanged);
        Assert.Empty(result.Failures);
        Assert.All(await h.Db.Areas.ToListAsync(), a => Assert.Null(a.GoalLevel));
        Assert.Equal(before + 1, await h.Db.ProjectEvents.CountAsync());
        Assert.Equal(set, (await h.Db.ProjectEvents.SingleAsync(e => e.Kind == EfHatchProjectEvent.GoalCleared)).AreaId);
    }

    [Fact]
    public async Task AMixedCall_NamesEachRefusal_InTheSingleCallsWords_AndWritesTheRest()
    {
        var h = await NewAsync();
        var fine = await h.AreaAsync("Fine");
        var alerts = await h.AreaAsync("Alerts");
        var heading = await h.AreaAsync("Platform");
        var top = await h.AreaAsync("Top");
        await h.CapabilityAsync(alerts, 4);
        await h.CapabilityAsync(top, 9);
        await h.ChildOfAsync(heading, "Under the heading");
        var missing = 99_999L;

        var result = Result(await h.Areas.PutGoals(new AreaGoalsRequest([fine, alerts, heading, top, missing], 4), default));

        Assert.Equal([fine], result.Changed);
        Assert.Empty(result.Unchanged);
        Assert.Equal([alerts, heading, top, missing], result.Failures.Select(f => f.AreaId));
        Assert.Equal("Alerts stands at TRL 4, so a goal is a level above 4", result.Failures[0].Reason);
        Assert.Equal("Platform is a heading - it has no level, so it takes no goal", result.Failures[1].Reason);
        Assert.Equal("Top stands at TRL 9, so there is nothing left to aim at", result.Failures[2].Reason);
        Assert.Equal($"there is no area {missing}", result.Failures[3].Reason);

        // The same sentences one goal would answer.
        Assert.Equal(result.Failures[0].Reason, Words((await h.Areas.PutGoal(alerts, new AreaGoalRequest(4), default)).Result));
        Assert.Equal(result.Failures[1].Reason, Words((await h.Areas.PutGoal(heading, new AreaGoalRequest(4), default)).Result));
        Assert.Equal(result.Failures[2].Reason, Words((await h.Areas.PutGoal(top, new AreaGoalRequest(4), default)).Result));

        Assert.Equal(4, (await h.Db.Areas.SingleAsync(a => a.Id == fine)).GoalLevel);
        Assert.Null((await h.Db.Areas.SingleAsync(a => a.Id == alerts)).GoalLevel);
        Assert.Equal(1, await h.Db.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.GoalSet));
    }

    [Fact]
    public async Task TheSameGoalAgain_ListsTheAreaAsUnchanged_AndWritesNoEvent()
    {
        var h = await NewAsync();
        var id = await h.AreaAsync("Alerts");
        var day = new DateOnly(2027, 1, 1);
        await h.Areas.PutGoals(new AreaGoalsRequest([id], 5, day), default);

        var again = Result(await h.Areas.PutGoals(new AreaGoalsRequest([id, id], 5, day), default));

        Assert.Empty(again.Changed);
        Assert.Equal([id], again.Unchanged);
        Assert.Empty(again.Failures);
        Assert.Equal(1, await h.Db.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.GoalSet));

        // A new day alone is a change.
        var moved = Result(await h.Areas.PutGoals(new AreaGoalsRequest([id], 5), default));
        Assert.Equal([id], moved.Changed);
    }

    [Fact]
    public async Task InAProjectWithALadder_EachGoalStartsKeepsOrEndsTheClimb_AsASingleCallWould()
    {
        var h = await NewAsync(ladder: true);
        var fresh = await h.AreaAsync("Fresh");
        var climbing = await h.AreaAsync("Climbing");
        var lowered = await h.AreaAsync("Lowered");
        var cleared = await h.AreaAsync("Cleared");
        await h.Areas.PutGoal(climbing, new AreaGoalRequest(4), default);
        await h.Areas.PutGoal(lowered, new AreaGoalRequest(7), default);
        await h.Areas.PutGoal(cleared, new AreaGoalRequest(6), default);
        var keptClimb = await h.Db.AreaClimbs.SingleAsync(c => c.AreaId == climbing);

        // Raises one and starts one.
        var up = Result(await h.Areas.PutGoals(new AreaGoalsRequest([fresh, climbing], 5), default));
        Assert.Equal([fresh, climbing], up.Changed);
        Assert.Equal(keptClimb.Id, (await h.Db.AreaClimbs.SingleAsync(c => c.AreaId == climbing && c.EndedAt == null)).Id);
        Assert.Equal(1, await h.Db.AreaClimbs.CountAsync(c => c.AreaId == climbing));
        var started = await h.Db.AreaClimbs.SingleAsync(c => c.AreaId == fresh);
        Assert.Equal((h.A, h.PersonId, "a person", Now), (started.ProjectId, started.RaisedBy, started.RaisedByName, started.StartedAt));
        Assert.Equal(1, await h.Db.ProjectEvents.CountAsync(e => e.AreaId == fresh && e.Kind == EfHatchProjectEvent.ClimbStarted));
        Assert.Equal(1, await h.Db.ProjectEvents.CountAsync(e => e.AreaId == climbing && e.Kind == EfHatchProjectEvent.ClimbStarted));

        // Lowers one.
        Result(await h.Areas.PutGoals(new AreaGoalsRequest([lowered], 3), default));
        var ended = await h.Db.AreaClimbs.SingleAsync(c => c.AreaId == lowered);
        Assert.Equal(("lowered", (DateTimeOffset?)Now), (ended.EndedWhy, ended.EndedAt));
        Assert.Equal(1, await h.Db.ProjectEvents.CountAsync(e => e.AreaId == lowered && e.Kind == EfHatchProjectEvent.ClimbEnded));

        // Clears one.
        Result(await h.Areas.PutGoals(new AreaGoalsRequest([cleared], null), default));
        Assert.Equal("cleared", (await h.Db.AreaClimbs.SingleAsync(c => c.AreaId == cleared)).EndedWhy);
        Assert.Equal(1, await h.Db.ProjectEvents.CountAsync(e => e.AreaId == cleared && e.Kind == EfHatchProjectEvent.ClimbEnded));

        // Lowered then raised again opens a fresh climb.
        Result(await h.Areas.PutGoals(new AreaGoalsRequest([lowered], 8), default));
        Assert.Equal(2, await h.Db.AreaClimbs.CountAsync(c => c.AreaId == lowered));
        Assert.Equal(1, await h.Db.AreaClimbs.CountAsync(c => c.AreaId == lowered && c.EndedAt == null));
    }

    [Fact]
    public async Task InAProjectWithNoLadder_NoClimbIsOpened()
    {
        var h = await NewAsync();
        var id = await h.AreaAsync("Alerts");

        Result(await h.Areas.PutGoals(new AreaGoalsRequest([id], 5), default));

        Assert.Empty(await h.Db.AreaClimbs.ToListAsync());
        Assert.DoesNotContain(await h.Db.ProjectEvents.ToListAsync(), e => e.Kind.StartsWith("climb_"));
    }

    [Fact]
    public async Task AKey_IsRefusedWith403_AndNothingIsWritten()
    {
        var h = await NewAsync();
        var id = await h.AreaAsync("Alerts");
        h.Caller.Person = null;
        h.Caller.ApiKey = new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

        var set = await h.Areas.PutGoals(new AreaGoalsRequest([id], 5), default);
        var clear = await h.Areas.PutGoals(new AreaGoalsRequest([id], null), default);

        Assert.Equal(403, Assert.IsType<ObjectResult>(set.Result).StatusCode);
        Assert.Equal(403, Assert.IsType<ObjectResult>(clear.Result).StatusCode);
        Assert.Null((await h.Db.Areas.SingleAsync()).GoalLevel);
        Assert.Empty(await h.Db.ProjectEvents.ToListAsync());
    }

    [Fact]
    public async Task AnIdTheCallerCannotSee_IsAFailureBesideAVisibleOne_AndAloneIsA404()
    {
        var h = await NewAsync();
        var visible = await h.AreaAsync("Alerts");
        var hidden = await h.AreaAsync("Hidden", h.Other);

        var scoped = h.ScopedTo(h.A);
        var result = Result(await scoped.PutGoals(new AreaGoalsRequest([visible, hidden], 5), default));

        Assert.Equal([visible], result.Changed);
        Assert.Equal([new AreaGoalFailureDto(hidden, $"there is no area {hidden}")], result.Failures);
        Assert.Null((await h.Db.Areas.SingleAsync(a => a.Id == hidden)).GoalLevel);

        Assert.IsType<NotFoundResult>((await scoped.PutGoals(new AreaGoalsRequest([hidden], 5), default)).Result);
    }

    [Fact]
    public async Task ABadCall_IsA400ForTheWholeCall_AndWritesNothing()
    {
        var h = await NewAsync();
        var id = await h.AreaAsync("Alerts");

        Assert.IsType<BadRequestObjectResult>((await h.Areas.PutGoals(new AreaGoalsRequest(null, 5), default)).Result);
        Assert.Equal("name at least one area", Words((await h.Areas.PutGoals(new AreaGoalsRequest([], 5), default)).Result));

        var many = Enumerable.Range(1, 501).Select(n => (long)n).ToList();
        Assert.Equal(
            "a bulk goal covers at most 500 areas at once - this one named 501",
            Words((await h.Areas.PutGoals(new AreaGoalsRequest(many, 5), default)).Result));
        // Repeats count once.
        Assert.IsType<AreaGoalsResultDto>((await h.Areas.PutGoals(new AreaGoalsRequest(Enumerable.Repeat(id, 600).ToList(), 5), default)).Value);

        foreach (var level in new[] { 0, 10, -1 })
            Assert.Equal(
                "a goal is a level from 1 to 9",
                Words((await h.Areas.PutGoals(new AreaGoalsRequest([id], level), default)).Result));
        Assert.Equal("a day needs a level", Words((await h.Areas.PutGoals(new AreaGoalsRequest([id], null, new DateOnly(2027, 1, 1)), default)).Result));
    }

    [SkippableFact]
    public async Task TheStatementsRead_AreTheSameForFiftyAreasAsForFive()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - this reads a real Postgres. Run `make test-api-db`.");

        var five = await ReadStatementsAsync(5);
        var fifty = await ReadStatementsAsync(50);

        Assert.Equal(five, fifty);
    }

    /// <summary>The statements that read, in one call setting a goal on <paramref name="count"/> areas of a project with a ladder.</summary>
    private static async Task<int> ReadStatementsAsync(int count)
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        await using var seed = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        seed.Add(project);
        await seed.SaveChangesAsync();
        seed.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = project.Id, Stages = "{}", Version = 1, UpdatedAt = Now, UpdatedBy = "a person",
            Levels = JsonSerializer.Serialize(new Dictionary<string, LadderLevelDto> { ["2"] = new(Name: "Proved") }, LadderWrites.Json),
        });
        var areas = Enumerable.Range(1, count).Select(n => new EfHatchArea
        {
            ProjectId = project.Id, Position = n, Name = $"Area {n}", CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
        }).ToList();
        seed.AddRange(areas);
        await seed.SaveChangesAsync();
        var capabilities = areas.Select(a => new EfHatchCapability
        {
            Position = null, Statement = "s", HowToTell = "h", CreatedBy = "x", CreatedAt = Now, UpdatedAt = Now, AreaId = a.Id, Level = 1, ProjectId = project.Id,
        }).ToList();
        seed.AddRange(capabilities);
        await seed.SaveChangesAsync();
        seed.AddRange(capabilities.Select(c => HoldsFor(c.Id)));
        await seed.SaveChangesAsync();

        var counter = new ReadCounter();
        await using var db = new HatchContext(counter.Options(connectionString));
        var personId = Guid.NewGuid();
        var caller = new StubCallerIdentity { Person = new EfPerson { Id = personId, Name = "a person", CreatedAt = Now, UpdatedAt = Now } };
        var controller = new AreasController(db, new StubActorDirectory { Me = new Actor(ActorKind.Person, personId, "a person") }, caller, new FakeTimeProvider(Now));

        counter.Reset();
        var result = Result(await controller.PutGoals(new AreaGoalsRequest(areas.Select(a => a.Id).ToList(), 5), default));
        counter.Stop();

        Assert.Equal(count, result.Changed.Count);
        Assert.Equal(count, await db.AreaClimbs.CountAsync());

        // Writes batch by the provider's own limit, so only what reads is counted.
        return counter.Statements.Count(s => s.Sql.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase));
    }

    private static EfHatchCapabilityVerdict HoldsFor(long capabilityId) => new()
    {
        CapabilityId = capabilityId, Verdict = EfHatchCapabilityVerdict.Holds, LookedAt = "the code", Sha = "abc1234", Author = "x", CreatedAt = Now,
    };

    private static AreaGoalsResultDto Result(ActionResult<AreaGoalsResultDto> answer) =>
        answer.Value ?? throw new Xunit.Sdk.XunitException($"expected an answer, got {answer.Result?.GetType().Name}");

    private static string? Words(IActionResult? answer) => (answer as ObjectResult)?.Value as string;

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required AreasController Areas { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required int A { get; init; }
        public required int Other { get; init; }
        public required Guid PersonId { get; init; }

        public async Task<long> AreaAsync(string name, int? project = null)
        {
            var area = new EfHatchArea
            {
                ProjectId = project ?? A, Position = await Db.Areas.CountAsync() + 1, Name = name,
                CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Add(area);
            await Db.SaveChangesAsync();
            return area.Id;
        }

        /// <summary>A capability at <paramref name="level"/> that holds, so the area stands there.</summary>
        public async Task CapabilityAsync(long areaId, int level)
        {
            var capability = new EfHatchCapability
            {
                Position = null, Statement = "s", HowToTell = "h", CreatedBy = "x", CreatedAt = Now, UpdatedAt = Now, AreaId = areaId, Level = level, ProjectId = A,
            };
            Db.Add(capability);
            await Db.SaveChangesAsync();
            Db.Add(HoldsFor(capability.Id));
            await Db.SaveChangesAsync();
        }

        public async Task ChildOfAsync(long parentId, string name)
        {
            Db.Add(new EfHatchArea
            {
                ProjectId = A, Position = 1, Name = name, ParentId = parentId, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>The controller for a caller who sees only <paramref name="project"/>.</summary>
        public AreasController ScopedTo(int project) => new(
            new HatchContext(Options, new RequestScope { Current = new VisibleProjects(false, new HashSet<int> { project }) }),
            Actors, Caller, Time);
    }

    private static async Task<Harness> NewAsync(bool ladder = false)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var a = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var other = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Now };
        db.AddRange(a, other);
        await db.SaveChangesAsync();

        if (ladder)
        {
            db.ProjectLadders.Add(new EfHatchProjectLadder
            {
                ProjectId = a.Id,
                Stages = "{}",
                Levels = JsonSerializer.Serialize(new Dictionary<string, LadderLevelDto> { ["2"] = new(Name: "Proved") }, LadderWrites.Json),
                Version = 1,
                UpdatedAt = Now,
                UpdatedBy = "a person",
            });
            await db.SaveChangesAsync();
        }

        var time = new FakeTimeProvider(Now);
        var personId = Guid.NewGuid();
        var caller = new StubCallerIdentity { Person = new EfPerson { Id = personId, Name = "a person", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory { Me = new Actor(ActorKind.Person, personId, "a person") };

        return new Harness
        {
            Db = db,
            Caller = caller,
            Time = time,
            Actors = actors,
            Options = options,
            Areas = new AreasController(db, actors, caller, time),
            A = a.Id,
            Other = other.Id,
            PersonId = personId,
        };
    }
}
