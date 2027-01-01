using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What saying how a ticket was parked costs <c>GET /api/work/{key}</c>: the same statements whether its trail
/// holds one pause or many priority changes, on it and above it.
///
/// <para>It points at <c>HATCH_TEST_DATABASE_URL</c>, which is dropped and recreated, so it must never name a
/// database anybody uses.</para>
/// </summary>
public class WorkWhileParkedCostTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);

    private const string SkipReason =
        "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
        "or point the variable at a scratch database that may be dropped.";

    [SkippableFact]
    public async Task TheRead_CostsTheSame_WithOnePauseAndWithManyPriorityChanges()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);

        var one = await MeasureAsync(pauses: 1);
        var many = await MeasureAsync(pauses: 100);

        Assert.True(
            one.Count == many.Count,
            $"one pause cost {one.Count} statements and many cost {many.Count}:{Environment.NewLine}"
            + string.Join(Environment.NewLine + "--" + Environment.NewLine, many.Select(s => s.Sql)));
    }

    /// <summary>
    /// A story under an epic that waits for a question, each paused and lifted <paramref name="pauses"/> times,
    /// read once and counted.
    /// </summary>
    private static async Task<IReadOnlyList<ReadCounter.Statement>> MeasureAsync(int pauses)
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        var key = await SeedAsync(connectionString, pauses);

        var measured = await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            var result = await NewController(db).GetWork(key, null, default);
            var work = Assert.IsType<WorkDto>(result.Value ?? (result.Result as OkObjectResult)?.Value);

            Assert.NotNull(work.WhileParked?.Question);
        });

        return measured.Statements;
    }

    private static async Task<string> SeedAsync(string connectionString, int pauses)
    {
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsImplementation = true };
        var review = new EfHatchStatus { Name = "review", SortOrder = 35 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        var project = new EfHatchProject { Key = "AER", Name = "Alpha", CreatedAt = Now.AddDays(-400) };
        db.AddRange(todo, doing, review, done, project);
        await db.SaveChangesAsync();

        EfHatchIssue Issue(int number, string type, EfHatchIssue? parent = null) => new()
        {
            ProjectId = project.Id, Number = number, Type = type, Title = type, Description = "", StatusId = doing.Id,
            Rank = 1024L * number, ParentId = parent?.Id, CreatedBy = "bo",
            CreatedAt = Now.AddDays(-300), UpdatedAt = Now.AddDays(-1),
        };

        var epic = Issue(1, "epic");
        db.Add(epic);
        await db.SaveChangesAsync();
        var story = Issue(2, "story", epic);
        db.Add(story);
        await db.SaveChangesAsync();

        var question = new EfHatchComment
        {
            IssueId = epic.Id, Author = "hatch-agent", Body = "which processor?",
            Kind = EfHatchComment.Question, CreatedAt = Now.AddDays(-200),
        };
        db.Add(question);
        await db.SaveChangesAsync();
        epic.WaitsForQuestionId = question.Id;

        foreach (var issue in new[] { epic, story })
            for (var i = 0; i < pauses; i++)
            {
                var began = Now.AddDays(-2 * (i + 1) - 1);
                db.IssueEvents.Add(PriorityChange(issue, "inherit", "paused", began));
                db.IssueEvents.Add(PriorityChange(issue, "paused", "inherit", began.AddDays(1.5)));
            }

        await db.SaveChangesAsync();
        return IssueKey.Format(project.Key, story.Number);
    }

    private static EfHatchIssueEvent PriorityChange(EfHatchIssue issue, string from, string to, DateTimeOffset at) =>
        new()
        {
            IssueId = issue.Id, Actor = "bo", Kind = EfHatchIssueEvent.PriorityChanged,
            Payload = $$"""{"from":"{{from}}","to":"{{to}}"}""", At = at,
        };

    private static WorkController NewController(HatchContext db)
    {
        var time = new FakeTimeProvider(Now);
        var authOptions = Options.Create(new AuthOptions());
        var runners = new Runners(Options.Create(new HatchOptions()), authOptions, new StubHatchRevision());

        // The keys are checked against an in-memory database, which the counter does not see.
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var keys = new AuthService(coreDb, authOptions, time, NullLogger<AuthService>.Instance);

        return new WorkController(
            db, new StubActorDirectory(), TestClaims.With(), time, Options.Create(new HatchOptions()),
            new RankService(db), new StubCallerIdentity(), runners, keys, new RunnerSessions(runners));
    }
}
