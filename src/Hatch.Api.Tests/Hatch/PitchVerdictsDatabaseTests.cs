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
/// The half of a verdict the database owns: two yeses at once on one pitch file
/// one epic, and two on two pitches that collide on the issue number both file.
/// The in-memory provider takes no lock and opens no transaction, so only a
/// real one can show it. Skips without a Postgres; run it with
/// <c>make test-api-db</c>.
/// </summary>
public class PitchVerdictsDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Races enough pitches that a missing lock would not pass by luck.</summary>
    private const int Rounds = 10;

    [SkippableFact]
    public async Task TwoYesesAtOnceOnOnePitch_FileOneEpic()
    {
        var world = await SeedAsync();

        for (var round = 0; round < Rounds; round++)
        {
            var id = await world.SeedPitchAsync();

            var pitches = await world.RaceAsync(id, id);

            Assert.All(pitches, p => Assert.Equal(PitchStates.Filed, p.State));
            Assert.Equal(pitches[0].IssueKey, pitches[1].IssueKey);
            await using var read = world.Open();
            Assert.Equal(round + 1, await read.Issues.CountAsync());
            Assert.Equal(2, await read.PitchVerdicts.CountAsync(v => v.PitchId == id));
        }
    }

    [SkippableFact]
    public async Task TwoYesesAtOnceOnTwoPitches_FileBoth_WhenTheyReadTheSameIssueNumber()
    {
        var world = await SeedAsync();

        for (var round = 0; round < Rounds; round++)
        {
            var pitches = await world.RaceAsync(await world.SeedPitchAsync(), await world.SeedPitchAsync());

            Assert.All(pitches, p => Assert.Equal(PitchStates.Filed, p.State));
            Assert.NotEqual(pitches[0].IssueKey, pitches[1].IssueKey);
        }

        await using var read = world.Open();
        Assert.Equal(2 * Rounds, await read.Issues.CountAsync());
    }

    private sealed record World(string Connection, int ProjectId, StubActorDirectory Actors)
    {
        public HatchContext Open() => new(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(Connection).Options);

        public async Task<long> SeedPitchAsync()
        {
            await using var db = Open();
            var pitch = new EfHatchPitch
            {
                ProjectId = ProjectId, Title = "a title", Body = "a body", SourceKind = PitchSourceKinds.Person,
                Source = "ann", FiledBy = "ann", State = PitchStates.Waiting, CreatedAt = Now, UpdatedAt = Now,
            };
            db.Pitches.Add(pitch);
            await db.SaveChangesAsync();
            return pitch.Id;
        }

        /// <summary>A yes on each pitch, each on its own context as two requests would be, started together.</summary>
        public async Task<PitchDto[]> RaceAsync(params long[] ids)
        {
            var gate = new TaskCompletionSource();
            var runs = ids.Select(id => Task.Run(async () =>
            {
                await using var db = Open();
                var caller = new PitchVerdictsControllerTests.StubCallerIdentity
                {
                    Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now },
                };
                var controller = new PitchVerdictsController(
                    db, new FakeTimeProvider(Now), caller, new ProjectAccess(db, Actors), Actors, new RankService(db), TestClaims.With())
                {
                    ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
                };
                await gate.Task;
                var result = await controller.PostVerdict(id, new PitchVerdictRequest(PitchCalls.Yes), default);
                return result.Value
                    ?? throw new InvalidOperationException($"expected a pitch, got {(result.Result as ObjectResult)?.Value ?? result.Result}");
            })).ToArray();
            gate.SetResult();
            return await Task.WhenAll(runs);
        }
    }

    private static async Task<World> SeedAsync()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the lock and the transaction are Postgres's. Run `make test-api-db`, " +
            "or point the variable at a scratch database.");

        var connection = await HatchDatabase.PrepareAsync();

        var actors = new StubActorDirectory();
        var nathan = actors.AddPerson("Nathan");
        actors.Principal = nathan;
        actors.Me = nathan;

        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);
        var project = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now };
        var breakdown = new EfHatchStatus { Name = "breakdown", SortOrder = 20 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 30 };
        db.AddRange(project, breakdown, done);
        await db.SaveChangesAsync();

        db.Add(new EfHatchProjectMember { ProjectId = project.Id, PersonId = nathan.Id, Role = ProjectMemberRole.Approver, CreatedAt = Now });
        db.Add(new EfHatchPlaybook
        {
            FromStatusId = breakdown.Id, ToStatusId = done.Id, Types = "epic", Shape = EfHatchPlaybook.AnyShape,
            Prompt = "break it down", Model = "sonnet", Effort = "high", CreatedAt = Now, UpdatedAt = Now,
        });
        await db.SaveChangesAsync();

        return new World(connection, project.Id, actors);
    }
}
