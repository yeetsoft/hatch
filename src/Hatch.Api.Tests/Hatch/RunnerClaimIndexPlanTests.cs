using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The read of the claims in force that every runner read makes (<see cref="Runners.HeldAsync"/>), shown to be
/// answered from an index (HA-3888). A table of a few thousand rows is read end to end by the planner whatever
/// indexes it has, so the plan is the proof: the statement EF really sent is run under <c>EXPLAIN</c> on a
/// session that has sequential scans turned off, and the plan must name the index. It points at
/// <c>HATCH_TEST_DATABASE_URL</c>, which is emptied by each test, so it must never name a database anybody uses.
/// </summary>
public class RunnerClaimIndexPlanTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private static Runners NewRunners() => new(
        Options.Create(new HatchOptions()), Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions { Enabled = false }), new StubHatchRevision());

    /// <summary>Thousands of unclaimed issues and a few claims, then <c>VACUUM (ANALYZE)</c>.</summary>
    private static async Task<string> SeedAsync()
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "PLN", Name = "Plan", CreatedAt = Now.AddDays(-120) };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsWip = true, IsImplementation = true };
        db.AddRange(project, doing);
        await db.SaveChangesAsync();

        db.Issues.AddRange(Enumerable.Range(1, 6000).Select(n =>
        {
            var claimed = n % 750 == 0;
            return new EfHatchIssue
            {
                ProjectId = project.Id, Number = n, Type = "task", Title = $"issue {n}", StatusId = doing.Id,
                Rank = 1024L * n, CreatedBy = "bo", CreatedAt = Now.AddDays(-110), UpdatedAt = Now,
                ClaimToken = claimed ? Guid.NewGuid() : null,
                ClaimedBy = claimed ? $"runner-{n / 750}" : null,
                ClaimRunner = claimed ? $"runner-{n / 750}:/tree" : null,
                ClaimedAt = claimed ? Now.AddMinutes(-5) : null,
                ClaimHeartbeatAt = claimed ? Now.AddSeconds(-5) : null,
            };
        }));
        await db.SaveChangesAsync();

        await db.Database.OpenConnectionAsync();
        await using var vacuum = db.Database.GetDbConnection().CreateCommand();
        vacuum.CommandText = "VACUUM (ANALYZE)";
        await vacuum.ExecuteNonQueryAsync();

        return connectionString;
    }

    [SkippableFact]
    public async Task HeldClaims_AreReadFromTheNewIndex_NotByReadingTheTable()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - the plan comes from a real Postgres.");
        var connectionString = await SeedAsync();
        var runners = NewRunners();

        var found = await PlanProbe.CaptureAsync(
            connectionString, db => runners.HeldAsync(db, TestClaims.With(), Now, default),
            sql => sql.Contains("\"ClaimToken\" IS NOT NULL"));

        var plan = await PlanProbe.ExplainAsync(connectionString, found);
        Assert.Contains("IX_Issues_ClaimRunner", plan);
        Assert.DoesNotContain("Issues", PlanProbe.SeqScans(plan));
    }

    [SkippableFact]
    public async Task HeldClaims_StillNameEachClaimInForce()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - the read has to translate for a real Postgres.");
        var connectionString = await SeedAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var held = await NewRunners().HeldAsync(db, TestClaims.With(), Now, default);

        Assert.Equal(8, held.Count);
    }
}
