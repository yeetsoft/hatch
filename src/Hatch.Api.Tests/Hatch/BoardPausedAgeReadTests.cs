using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The board reads the priority trail once for the column normals, and again only for a
/// card past its column's normal. Each read is two statements, the issues' level changes and
/// the projects' (a project's pause stops its issues' clocks too, HA-3747); both name the event kind. Counted on a real Postgres. Skipped without <c>HATCH_TEST_DATABASE_URL</c>; <c>make test-api-db</c> sets it.
/// </summary>
public class BoardPausedAgeReadTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task ThePriorityTrail_IsReadOnceOverTwoStatements_AndOnlyForACardPastNormal()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - the statements come from a real Postgres. Run `make test-api-db`.");

        // The normals' read: one for the issues' changes, one for the projects'.
        Assert.Equal(2, await TrailReadsAsync(pastNormal: false));
        // And the same two again for the card past normal.
        Assert.Equal(4, await TrailReadsAsync(pastNormal: true));
    }

    private static async Task<int> TrailReadsAsync(bool pastNormal)
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        await SeedAsync(connectionString, pastNormal);

        var measured = await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            var board = await new BoardController(
                    db, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now), TestClaims.DoneHorizon(48),
                    new ColumnNormals())
                .GetBoard(default);

            var seen = board.Value ?? throw new InvalidOperationException("the read was refused");
            Assert.Equal(pastNormal ? 1 : 0, seen.Issues.Count(i => i.Aged));
        });

        return measured.Statements.Count(s => s.Sql.Contains($"'{EfHatchIssueEvent.PriorityChanged}'", StringComparison.Ordinal));
    }

    /// <summary>Ten finished stays of an hour, and one card standing for half an hour or for three hours.</summary>
    private static async Task SeedAsync(string connectionString, bool pastNormal)
    {
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var toDo = new EfHatchStatus { Name = "to do", SortOrder = 10 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 20 };
        var review = new EfHatchStatus { Name = "review", SortOrder = 30 };
        db.AddRange(project, toDo, doing, review);
        await db.SaveChangesAsync();

        var number = 0;

        async Task StayAsync(int statusId, DateTimeOffset entered, DateTimeOffset? left)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = project.Id, Number = ++number, Type = "task", Title = $"task {number}",
                StatusId = statusId, Rank = number, CreatedBy = "operator",
                CreatedAt = Now.AddDays(-20), UpdatedAt = Now,
            };
            db.Issues.Add(issue);
            await db.SaveChangesAsync();

            Move(issue.Id, entered, toDo, doing);
            if (left is { } at) Move(issue.Id, at, doing, review);
            await db.SaveChangesAsync();
        }

        void Move(long issueId, DateTimeOffset at, EfHatchStatus from, EfHatchStatus to) =>
            db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issueId, Actor = "operator", Kind = EfHatchIssueEvent.StatusChanged, At = at,
                Payload = $"{{\"from\":\"{from.Name}\",\"to\":\"{to.Name}\",\"fromId\":{from.Id},\"toId\":{to.Id}}}",
            });

        var finished = Now.AddDays(-1);
        for (var i = 0; i < ColumnNormals.MinimumStays; i++)
            await StayAsync(review.Id, finished.AddHours(-1), finished);

        await StayAsync(doing.Id, pastNormal ? Now.AddHours(-3) : Now.AddMinutes(-30), null);
    }
}
