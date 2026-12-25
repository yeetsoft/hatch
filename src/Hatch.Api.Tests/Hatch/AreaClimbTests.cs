using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>PUT</c> and <c>DELETE /api/areas/{id}/goal</c> and the climb they open, keep or end: only in a project with a
/// ladder, kept on a raise, ended <c>lowered</c> or <c>cleared</c>, one open row per area, and a key still refused.
/// </summary>
public class AreaClimbTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AGoal_OnAnAreaWithNoClimb_InAProjectWithALadder_OpensOne_AndWritesClimbStarted()
    {
        var h = await NewAsync(ladder: true);
        var area = await h.AreaAsync("Alerts");

        Assert.NotNull((await h.Areas.PutGoal(area, new AreaGoalRequest(5), default)).Value);

        var climb = await h.Db.AreaClimbs.SingleAsync();
        Assert.Equal((area, h.A, h.PersonId, "a person"), (climb.AreaId, climb.ProjectId, climb.RaisedBy, climb.RaisedByName));
        Assert.Equal(Now, climb.StartedAt);
        Assert.Null(climb.PlacedAt);
        Assert.Null(climb.EndedAt);
        Assert.Null(climb.EndedWhy);

        var started = await h.Db.ProjectEvents.SingleAsync(e => e.Kind == EfHatchProjectEvent.ClimbStarted);
        Assert.Equal(area, started.AreaId);
        var payload = JsonDocument.Parse(started.Payload!).RootElement;
        Assert.Equal(climb.Id, payload.GetProperty("climbId").GetGuid());
        Assert.Equal(5, payload.GetProperty("goal").GetInt32());
        Assert.Equal("a person", payload.GetProperty("raisedBy").GetString());
        Assert.Equal(1, await h.Db.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.GoalSet));
    }

    [Fact]
    public async Task AGoal_InAProjectWithNoLadder_OrAnEmptyOne_OpensNothing_AndWritesNoClimbEvent()
    {
        var none = await NewAsync(ladder: false);
        var area = await none.AreaAsync("Alerts");
        await none.Areas.PutGoal(area, new AreaGoalRequest(5), default);

        Assert.Empty(await none.Db.AreaClimbs.ToListAsync());
        Assert.DoesNotContain(await none.Db.ProjectEvents.ToListAsync(), e => e.Kind.StartsWith("climb_"));
        Assert.Equal(5, (await none.Db.Areas.SingleAsync()).GoalLevel);

        var empty = await NewAsync(ladder: true, ladderBody: "{}");
        var other = await empty.AreaAsync("Alerts");
        await empty.Areas.PutGoal(other, new AreaGoalRequest(5), default);

        Assert.Empty(await empty.Db.AreaClimbs.ToListAsync());
    }

    [Fact]
    public async Task AGoalRaised_KeepsTheSameClimb_AndTheSameGoalAgainWritesNothing()
    {
        var h = await NewAsync(ladder: true);
        var area = await h.AreaAsync("Alerts");
        await h.Areas.PutGoal(area, new AreaGoalRequest(4), default);
        var climb = await h.Db.AreaClimbs.SingleAsync();

        await h.Areas.PutGoal(area, new AreaGoalRequest(6), default);
        await h.Areas.PutGoal(area, new AreaGoalRequest(6), default);
        await h.Areas.PutGoal(area, new AreaGoalRequest(6, new DateOnly(2027, 3, 31)), default);

        var kept = await h.Db.AreaClimbs.SingleAsync();
        Assert.Equal(climb.Id, kept.Id);
        Assert.Null(kept.EndedAt);
        Assert.Equal(1, await h.Db.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.ClimbStarted));
        Assert.Equal(0, await h.Db.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.ClimbEnded));
        // Set, raised, and given a day: the same goal sent again wrote nothing.
        Assert.Equal(3, await h.Db.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.GoalSet));
    }

    [Fact]
    public async Task AGoalLowered_EndsTheClimbLowered_OpensNoNewOne_AndFilesNothing()
    {
        var h = await NewAsync(ladder: true);
        var area = await h.AreaAsync("Alerts");
        await h.Areas.PutGoal(area, new AreaGoalRequest(6), default);
        var climb = await h.Db.AreaClimbs.SingleAsync();

        h.Time.Advance(TimeSpan.FromHours(1));
        await h.Areas.PutGoal(area, new AreaGoalRequest(3), default);

        var ended = await h.Db.AreaClimbs.SingleAsync();
        Assert.Equal(climb.Id, ended.Id);
        Assert.Equal(Now.AddHours(1), ended.EndedAt);
        Assert.Equal("lowered", ended.EndedWhy);

        var end = await h.Db.ProjectEvents.SingleAsync(e => e.Kind == EfHatchProjectEvent.ClimbEnded);
        Assert.Equal(area, end.AreaId);
        var payload = JsonDocument.Parse(end.Payload!).RootElement;
        Assert.Equal(climb.Id, payload.GetProperty("climbId").GetGuid());
        Assert.Equal("lowered", payload.GetProperty("why").GetString());
        Assert.Equal(3, (await h.Db.Areas.SingleAsync()).GoalLevel);
        Assert.Empty(await h.Db.AreaClimbIssues.ToListAsync());
        Assert.Empty(await h.Db.Issues.ToListAsync());

        // The same goal sent again, with no climb open, opens one, and sets no goal.
        var goals = await h.Db.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.GoalSet);
        await h.Areas.PutGoal(area, new AreaGoalRequest(3), default);
        Assert.Single(await h.Db.AreaClimbs.Where(c => c.EndedAt == null).ToListAsync());
        Assert.Equal(2, await h.Db.AreaClimbs.CountAsync());
        Assert.Equal(goals, await h.Db.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.GoalSet));
    }

    [Theory]
    [InlineData(ClimbWait.Closed, true)]
    [InlineData(ClimbWait.Shaping, false)]
    [InlineData(ClimbWait.NoRow, false)]
    [InlineData(null, false)]
    public async Task TheSameGoalAgain_StartsAfreshOnlyAClimbWaitingOnClosedWork(string? waiting, bool restarts)
    {
        var h = await NewAsync(ladder: true);
        var area = await h.AreaAsync("Alerts");
        await h.Areas.PutGoal(area, new AreaGoalRequest(5), default);
        var climb = await h.Db.AreaClimbs.SingleAsync();
        climb.WaitingWhy = waiting;
        await h.Db.SaveChangesAsync();

        await h.Areas.PutGoal(area, new AreaGoalRequest(5), default);

        var open = await h.Db.AreaClimbs.SingleAsync(c => c.EndedAt == null);
        Assert.Equal(restarts, open.Id != climb.Id);
        Assert.Equal(restarts ? 2 : 1, await h.Db.AreaClimbs.CountAsync());
        Assert.Equal(restarts ? 2 : 1, await h.Db.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.ClimbStarted));
        Assert.Equal(1, await h.Db.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.GoalSet));
        if (restarts)
        {
            Assert.Null(open.WaitingWhy);
            var ended = await h.Db.ProjectEvents.SingleAsync(e => e.Kind == EfHatchProjectEvent.ClimbEnded);
            Assert.Equal("restarted", JsonDocument.Parse(ended.Payload!).RootElement.GetProperty("why").GetString());
        }
    }

    [Fact]
    public async Task ARaise_MakesWhoeverRaisedLast_TheClimbsRaiser_AndANewDayDoesNot()
    {
        var h = await NewAsync(ladder: true);
        var area = await h.AreaAsync("Alerts");
        await h.Areas.PutGoal(area, new AreaGoalRequest(4), default);

        var second = Guid.NewGuid();
        h.Caller.Person = new EfPerson { Id = second, Name = "another person", CreatedAt = Now, UpdatedAt = Now };
        h.Actors.Me = new Actor(ActorKind.Person, second, "another person");

        await h.Areas.PutGoal(area, new AreaGoalRequest(4, new DateOnly(2027, 3, 31)), default);
        Assert.Equal(h.PersonId, (await h.Db.AreaClimbs.SingleAsync()).RaisedBy);

        await h.Areas.PutGoal(area, new AreaGoalRequest(6), default);
        var raised = await h.Db.AreaClimbs.SingleAsync();
        Assert.Equal(((Guid?)second, "another person"), (raised.RaisedBy, raised.RaisedByName));
    }

    [Fact]
    public async Task APersonRaisingAGoalAKeySetOnAnAllowance_ClearsTheKey()
    {
        var h = await NewAsync(ladder: true);
        var area = await h.AreaAsync("Alerts");
        await h.Areas.PutGoal(area, new AreaGoalRequest(4), default);
        (await h.Db.AreaClimbs.SingleAsync()).AllowanceKey = "a key";
        await h.Db.SaveChangesAsync();

        await h.Areas.PutGoal(area, new AreaGoalRequest(6), default);

        Assert.Null((await h.Db.AreaClimbs.SingleAsync()).AllowanceKey);
        var goal = await h.Db.ProjectEvents.OrderBy(e => e.Id).LastAsync(e => e.Kind == EfHatchProjectEvent.GoalSet);
        Assert.DoesNotContain("onAllowanceOf", goal.Payload);
    }

    [Fact]
    public async Task AGoalCleared_EndsTheClimbCleared_AndOneWithNoClimbWritesNoEnd()
    {
        var h = await NewAsync(ladder: true);
        var area = await h.AreaAsync("Alerts");
        await h.Areas.PutGoal(area, new AreaGoalRequest(5), default);

        Assert.IsType<NoContentResult>(await h.Areas.DeleteGoal(area, default));

        var ended = await h.Db.AreaClimbs.SingleAsync();
        Assert.Equal("cleared", ended.EndedWhy);
        Assert.NotNull(ended.EndedAt);
        Assert.Equal(1, await h.Db.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.ClimbEnded));
        Assert.Null((await h.Db.Areas.SingleAsync()).GoalLevel);

        // Clearing again writes nothing.
        await h.Areas.DeleteGoal(area, default);
        Assert.Equal(1, await h.Db.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.ClimbEnded));
    }

    [Fact]
    public async Task AGoalSetAfterAClimbEnded_OpensAFreshOne_WithItsOwnId()
    {
        var h = await NewAsync(ladder: true);
        var area = await h.AreaAsync("Alerts");
        await h.Areas.PutGoal(area, new AreaGoalRequest(5), default);
        await h.Areas.DeleteGoal(area, default);
        await h.Areas.PutGoal(area, new AreaGoalRequest(4), default);

        var rows = await h.Db.AreaClimbs.OrderBy(c => c.StartedAt).ThenBy(c => c.EndedAt).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.NotEqual(rows[0].Id, rows[1].Id);
        Assert.Single(rows, c => c.EndedAt is null);
    }

    [Fact]
    public async Task AKey_IsStillRefused_AndWritesNoClimb()
    {
        var h = await NewAsync(ladder: true);
        var area = await h.AreaAsync("Alerts");
        h.Caller.Person = null;
        h.Caller.ApiKey = new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

        var put = (await h.Areas.PutGoal(area, new AreaGoalRequest(5), default)).Result;
        var delete = await h.Areas.DeleteGoal(area, default);

        Assert.Equal(403, Assert.IsAssignableFrom<ObjectResult>(put).StatusCode);
        Assert.Equal(403, Assert.IsAssignableFrom<ObjectResult>(delete).StatusCode);
        Assert.Empty(await h.Db.AreaClimbs.ToListAsync());
    }

    [SkippableFact]
    public async Task TheDatabase_HoldsOneOpenClimbPerArea_AndNotMoreThanOnePerLevelOfAClimb()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - a filtered unique index is the database's. Run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        await db.SaveChangesAsync();
        var area = new EfHatchArea { ProjectId = project.Id, Name = "pricing", Position = 1, CreatedBy = "a person", CreatedAt = Now, UpdatedAt = Now };
        db.Add(area);
        await db.SaveChangesAsync();

        EfHatchAreaClimb Climb(DateTimeOffset? ended = null) => new()
        {
            Id = Guid.CreateVersion7(), ProjectId = project.Id, AreaId = area.Id, RaisedByName = "a person",
            StartedAt = Now, EndedAt = ended, EndedWhy = ended is null ? null : "cleared",
        };

        // Any number have ended; one is open.
        db.AreaClimbs.AddRange(Climb(Now), Climb(Now), Climb());
        await db.SaveChangesAsync();

        db.AreaClimbs.Add(Climb());
        var refused = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.IsType<PostgresException>(refused.InnerException);
        Assert.Equal("23505", ((PostgresException)refused.InnerException!).SqlState);
    }

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required AreasController Areas { get; init; }
        public required int A { get; init; }
        public required Guid PersonId { get; init; }
        public required StubActorDirectory Actors { get; init; }

        public async Task<long> AreaAsync(string name)
        {
            var area = new EfHatchArea
            {
                ProjectId = A, Position = await Db.Areas.CountAsync() + 1, Name = name,
                CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Add(area);
            await Db.SaveChangesAsync();
            return area.Id;
        }
    }

    private static async Task<Harness> NewAsync(bool ladder, string? ladderBody = null)
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var a = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(a);
        await db.SaveChangesAsync();

        if (ladder)
        {
            db.ProjectLadders.Add(new EfHatchProjectLadder
            {
                ProjectId = a.Id,
                Stages = "{}",
                Levels = ladderBody ?? JsonSerializer.Serialize(
                    new Dictionary<string, LadderLevelDto> { ["2"] = new(Name: "Proved") }, LadderWrites.Json),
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
            Areas = new AreasController(db, actors, caller, time),
            A = a.Id,
            PersonId = personId,
            Actors = actors,
        };
    }
}
