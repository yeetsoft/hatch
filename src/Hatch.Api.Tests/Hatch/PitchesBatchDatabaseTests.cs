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
/// The half of a batch the database owns: two batches at once that send the
/// same idea under the same source make one pitch, holding the larger count.
/// The in-memory provider has no unique index to refuse the second insert, so
/// only a real one can show it. Skips without a Postgres; run it with
/// <c>make test-api-db</c>.
/// </summary>
public class PitchesBatchDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Races enough ideas that a missing index or retry would not pass by luck.</summary>
    private const int Rounds = 10;

    [SkippableFact]
    public async Task TwoBatchesAtOnceSendingOneIdea_MakeOnePitchHoldingTheLargerAsked()
    {
        var world = await SeedAsync();

        for (var round = 0; round < Rounds; round++)
        {
            var reference = $"ticket-{round}";

            var results = await world.RaceAsync(reference, 3, 8);

            Assert.All(results, r => Assert.Single(r.Results));
            Assert.Equal(1, results.Sum(r => r.Created));
            Assert.Equal(results[0].Results[0].Id, results[1].Results[0].Id);
            await using var read = world.Open();
            var pitch = await read.Pitches.SingleAsync(p => p.MatchKey == reference);
            Assert.Equal(8, pitch.Asked);
            Assert.Equal(round + 1, await read.Pitches.CountAsync());
        }
    }

    private sealed record World(string Connection, int ProjectId, StubActorDirectory Actors)
    {
        public HatchContext Open() => new(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(Connection).Options);

        /// <summary>One batch of one idea per count, each on its own context as two requests would be, started together.</summary>
        public async Task<PitchBatchResultDto[]> RaceAsync(string reference, params int[] asked)
        {
            var gate = new TaskCompletionSource();
            var runs = asked.Select(count => Task.Run(async () =>
            {
                await using var db = Open();
                var caller = new PitchVerdictsControllerTests.StubCallerIdentity
                {
                    Key = new EfApiKey { Name = "a key", Prefix = "hatch_ak_aaaa", Hash = new byte[32], CreatedAt = Now },
                };
                var controller = new PitchesController(db, caller, new ProjectAccess(db, Actors), new FakeTimeProvider(Now), TestClaims.With())
                {
                    ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
                };
                await gate.Task;
                var result = await controller.AddPitchBatch(
                    new PitchBatchRequest(ProjectId, "support-desk", [new PitchBatchItemRequest($"idea {count}", "a body", reference, count)]), default);
                return result.Value
                    ?? throw new InvalidOperationException($"expected a result, got {(result.Result as ObjectResult)?.Value ?? result.Result}");
            })).ToArray();
            gate.SetResult();
            return await Task.WhenAll(runs);
        }
    }

    private static async Task<World> SeedAsync()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the unique index and the retry are Postgres's. Run `make test-api-db`, " +
            "or point the variable at a scratch database.");

        var connection = await HatchDatabase.PrepareAsync();

        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);
        var project = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now };
        db.Add(project);
        await db.SaveChangesAsync();

        return new World(connection, project.Id, new StubActorDirectory());
    }
}
