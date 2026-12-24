using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/issues/{key}</c> reads one issue's own family - itself, its
/// ancestors and its direct children - rather than every issue on the board
/// (HA-3797). Measured on Postgres, the way <see cref="BoardHealthReadCostTests"/>
/// measures a health poll: a fixed number of statements and rows, whatever
/// else the board holds.
///
/// <para>It points at <c>HATCH_TEST_DATABASE_URL</c>, which is emptied on
/// every seed, so it must never name a database anybody uses.</para>
/// </summary>
public class IssueReadCostTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    /// <summary>What the read costs at the seed's own issue count, pinned so a read that grows with the board fails here.</summary>
    private const int PinnedStatements = 23;

    private const string PinnedRead = "Issues=5;Projects=12;Statuses=6";

    [SkippableFact]
    public async Task AnIssueRead_CostsTheSame_WhateverElseIsOnTheBoard()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var small = await MeasureAsync(ReadCostSeed.Issues);
        var large = await MeasureAsync(ReadCostSeed.Issues * 2);

        Assert.Equal(PinnedStatements, small.Cost.Statements);
        Assert.Equal(PinnedRead, small.Cost.Read);
        Assert.Equal(small.Cost.Statements, large.Cost.Statements);
        Assert.Equal(small.Cost.Read, large.Cost.Read);
    }

    /// <summary>
    /// Seeds a board of <paramref name="issues"/> issues and measures
    /// <c>GET /api/issues/{key}</c> for one task under an epic - under a story,
    /// which is under an epic, so the read's ancestor walk crosses every tier
    /// the board has.
    /// </summary>
    private static async Task<ReadCounter.Measured> MeasureAsync(int issues)
    {
        var (connectionString, _) = await ReadCostSeed.SeedAsync(ReadCostSeed.Small, Now, issues);

        await using var setup = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
        var task = await setup.Issues.AsNoTracking().Include(i => i.Project)
            .Where(i => i.Type == "task")
            .OrderBy(i => i.Id)
            .FirstAsync();
        var key = IssueKey.Format(task.Project!.Key, task.Number);

        var time = new FakeTimeProvider(Now);

        return await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            var actors = new StubActorDirectory();
            var controller = new IssuesController(
                db, new RankService(db), actors, TestClaims.With(), new StubCallerIdentity(), time, new ProjectAccess(db, actors));

            var result = await controller.GetIssue(key, default);
            Assert.True(result.Value is not null, "the read was refused - a refusal costs nothing and would be written down as a cheap read");
        });
    }
}
