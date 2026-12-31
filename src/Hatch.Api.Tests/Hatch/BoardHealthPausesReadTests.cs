using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The board health reads the priority trail for its bars only when an issue with no children is in flight or
/// something may have waited in the window, and in one read bounded by the earliest instant asked about. The
/// kept wait history reads it once more when something may have waited in its thirty days, and the column
/// normals once more when an issue in flight has a stay that ended. None of them grows with the questions. Counted on a real Postgres. Skipped without
/// <c>HATCH_TEST_DATABASE_URL</c>; <c>make test-api-db</c> sets it.
/// </summary>
public class BoardHealthPausesReadTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task ThePriorityTrail_IsRead_OnlyWhenALeafIsInFlight()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - the statements come from a real Postgres. Run `make test-api-db`.");

        Assert.Equal(0, await TrailReadsAsync(inFlight: false));
        // The issue in flight has left a column to get there, so the normals read the trail too. Each read
        // is two statements, the issues' level changes and the projects' (HA-3747): four in all.
        Assert.Equal(4, await TrailReadsAsync(inFlight: true));
    }

    [SkippableFact]
    public async Task ThePriorityTrail_IsReadAsOften_ForTenQuestionsAsForOne()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - the statements come from a real Postgres. Run `make test-api-db`.");

        // The bars' read, the kept wait history's and (HA-4128) the one that takes paused time off what waits on a
        // person, two statements each, however many questions wait.
        Assert.Equal(6, await TrailReadsAsync(inFlight: false, questions: 1));
        Assert.Equal(6, await TrailReadsAsync(inFlight: false, questions: 10));
        // And the normals', for the issue in flight.
        Assert.Equal(8, await TrailReadsAsync(inFlight: true, questions: 1));
    }

    private static async Task<int> TrailReadsAsync(bool inFlight, int questions = 0)
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        var statuses = await SeedAsync(connectionString, inFlight, questions);

        var measured = await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            var result = await ReportReadCostTests.Harness.On(db, statuses).Health.GetBoardHealth("8h", null, default);
            var answer = result.Value ?? throw new InvalidOperationException("the read was refused");
            Assert.Equal(inFlight ? 1 : 0, answer.InFlightIssues.Count);
        });

        return measured.Statements.Count(s => s.Sql.Contains($"'{EfHatchIssueEvent.PriorityChanged}'", StringComparison.Ordinal));
    }

    /// <summary>One issue standing in the work column, or one still in the first, with this many open questions.</summary>
    private static async Task<List<EfHatchStatus>> SeedAsync(string connectionString, bool inFlight, int questions)
    {
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now.AddDays(-30) };
        var inbox = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        db.AddRange(project, inbox, todo, doing, done);
        await db.SaveChangesAsync();

        var issue = new EfHatchIssue
        {
            ProjectId = project.Id, Number = 1, Type = "task", Title = "a task", StatusId = inFlight ? doing.Id : inbox.Id,
            Rank = 1, CreatedBy = "operator", CreatedAt = Now.AddHours(-6), UpdatedAt = Now,
        };
        db.Issues.Add(issue);
        await db.SaveChangesAsync();

        if (inFlight)
        {
            db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id, Actor = "operator", Kind = EfHatchIssueEvent.StatusChanged, At = Now.AddHours(-3),
                Payload = $"{{\"from\":\"todo\",\"to\":\"doing\",\"fromId\":{todo.Id},\"toId\":{doing.Id}}}",
            });
            await db.SaveChangesAsync();
        }

        for (var i = 0; i < questions; i++)
        {
            db.Comments.Add(new EfHatchComment
            {
                IssueId = issue.Id, Author = "hatch-agent", Body = "which way?", Kind = EfHatchComment.Question,
                CreatedAt = Now.AddHours(-2).AddMinutes(i),
            });
        }

        await db.SaveChangesAsync();

        return await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync();
    }
}
