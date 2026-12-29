using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What second tries lean on Postgres for: one row per case and run, and one bug when two runners report at once
/// (HA-4110). These run against a real Postgres and skip without one - the in-memory provider has neither a unique
/// index nor an advisory lock. Run <c>make test-api-db</c>.
/// </summary>
public class SecondTriesDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
    private const string Remote = "https://forge.example/owner/repo";

    [SkippableFact]
    public async Task ARunsCase_IsStoredOnce()
    {
        await using var h = await NewAsync();
        await using var db = h.NewContext();

        db.SecondTries.Add(Row(h.ProjectId));
        await db.SaveChangesAsync();
        db.SecondTries.Add(Row(h.ProjectId));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [SkippableFact]
    public async Task ManyRunsOfACaseReportedAtOnce_FileOneBug()
    {
        await using var h = await NewAsync();

        var outcomes = await h.ReportTogetherAsync(Enumerable.Range(1, 6).Select(n => n.ToString()).ToList());

        Assert.Single(outcomes, o => o.Outcome == SecondTryOutcomes.Filed);
        Assert.Single(outcomes, o => o.Outcome == SecondTryOutcomes.Recorded);
        Assert.Equal(4, outcomes.Count(o => o.Outcome == SecondTryOutcomes.Added));

        await using var db = h.NewContext();
        var bug = Assert.Single(await db.Issues.AsNoTracking().ToListAsync());
        Assert.All(await db.SecondTries.AsNoTracking().ToListAsync(), r => Assert.Equal(bug.Id, r.IssueId));
        Assert.Equal(4, await db.Comments.CountAsync());
    }

    [SkippableFact]
    public async Task OneRunReportedTwiceAtOnce_IsStoredOnce()
    {
        await using var h = await NewAsync();

        var outcomes = await h.ReportTogetherAsync(["1", "1"]);

        Assert.Single(outcomes, o => o.Outcome == SecondTryOutcomes.Recorded);
        Assert.Single(outcomes, o => o.Outcome == SecondTryOutcomes.Known);
    }

    private static EfHatchSecondTry Row(int projectId) => new()
    {
        ProjectId = projectId, Canonical = "forge.example/owner/repo", Case = "Tests.Case", RunId = "1",
        RunUrl = "https://ci.example/runs/1", RanAt = Now, RecordedAt = Now,
    };

    private static async Task<Harness> NewAsync()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the guards are Postgres's unique index and advisory lock. " +
            "Run `make test-api-db`, or point the variable at a scratch database.");

        var connectionString = await HatchDatabase.PrepareAsync();

        await using var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.AddRange(project, new EfHatchStatus { Name = "inbox", SortOrder = 10 });
        await db.SaveChangesAsync();
        db.ProjectRepositories.Add(new EfHatchProjectRepository
        {
            ProjectId = project.Id, Remote = Remote, Canonical = "forge.example/owner/repo", CreatedAt = Now,
        });
        await db.SaveChangesAsync();

        return new Harness(connectionString, project.Id);
    }

    private sealed class Harness(string connectionString, int projectId) : IAsyncDisposable
    {
        private readonly List<HatchContext> contexts = [];

        public int ProjectId { get; } = projectId;

        public HatchContext NewContext() => new(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        /// <summary>One report per run id, each through a controller and context of its own, all let go together.</summary>
        public async Task<SecondTryOutcomeDto[]> ReportTogetherAsync(IReadOnlyList<string> runIds)
        {
            var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var reports = runIds.Select(runId =>
            {
                var controller = NewController();
                return Task.Run(async () =>
                {
                    await go.Task;
                    var answer = await controller.PostSecondTries(
                        new SecondTriesRequest(
                            Remote, runId, $"https://ci.example/runs/{runId}", null, Now, [new("Tests.Case")]),
                        default);
                    return Assert.Single(answer.Value!);
                });
            }).ToArray();

            go.SetResult();
            return await Task.WhenAll(reports);
        }

        private SecondTriesController NewController()
        {
            var db = NewContext();
            contexts.Add(db);

            var caller = new MergeCheckControllerTests.StubCallerIdentity
            {
                Key = new EfApiKey { Name = "a-runner", Prefix = "hatch_ak_test", Hash = [1], CreatedAt = Now },
            };
            var actors = new StubActorDirectory();

            return new SecondTriesController(
                db, new RankService(db), actors, TestClaims.With(), caller, new ProjectAccess(db, actors),
                new FakeTimeProvider(Now))
            {
                ControllerContext = new ControllerContext(new ActionContext(
                    new DefaultHttpContext(), new RouteData(), new ControllerActionDescriptor(), new ModelStateDictionary())),
            };
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var db in contexts) await db.DisposeAsync();
        }
    }
}
