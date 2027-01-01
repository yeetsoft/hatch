using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// HA-4047: the Ballot reads its pictures without a statement per question or
/// per issue - ten questions on ten issues send the same statements as one
/// question on one issue. Each issue hangs under an ambition of its own, so the
/// walk up to it is counted too. One more issue is paused and asks a question of
/// its own, which the Ballot leaves out (HA-4128). Counted on Postgres, the way
/// <see cref="AmbitionProgressReadCostTests"/> counts its read.
///
/// <para>It points at <c>HATCH_TEST_DATABASE_URL</c>, which is emptied on every
/// seed, so it must never name a database anybody uses.</para>
/// </summary>
public class BallotPicturesReadCostTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task TheRead_SendsTheSameStatements_ForOneQuestionAsForTen()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var one = await MeasureAsync(1);
        var ten = await MeasureAsync(10);

        Assert.True(
            one.Count == ten.Count,
            $"1 question sent {one.Count} statements and 10 sent {ten.Count}:{Environment.NewLine}{Listed(one)}{Environment.NewLine}{Listed(ten)}");
    }

    // HA-4152: a day that has not come adds no statement, and the due cards cost the same however many there are.
    [SkippableFact]
    public async Task TheRead_SendsNoStatementMore_ForADayNotYetCome_AndTheSameForOneDueCardAsForTen()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var none = await MeasureAsync(1);
        var notCome = await MeasureAsync(1, days: 5);
        var oneDue = await MeasureAsync(1, due: 1);
        var tenDue = await MeasureAsync(1, due: 10);

        Assert.True(
            none.Count == notCome.Count,
            $"no day sent {none.Count} statements and a day not come {notCome.Count}:{Environment.NewLine}{Listed(none)}{Environment.NewLine}{Listed(notCome)}");
        Assert.True(
            oneDue.Count == tenDue.Count,
            $"1 due card sent {oneDue.Count} statements and 10 sent {tenDue.Count}:{Environment.NewLine}{Listed(oneDue)}{Environment.NewLine}{Listed(tenDue)}");
    }

    private static string Listed(IReadOnlyList<ReadCounter.Statement> sent) =>
        $"{sent.Count}: {string.Join(", ", sent.Select(s => s.Table))}";

    /// <param name="days">Days from now to the day on the parked ticket the seed already has; none where null.</param>
    /// <param name="due">How many further parked tickets have a day that has come, each with its question.</param>
    private static async Task<IReadOnlyList<ReadCounter.Statement>> MeasureAsync(int issues, int? days = null, int due = 0)
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        await SeedAsync(connectionString, issues, days, due);

        var measured = await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            var result = await new BallotController(db, new StubActorDirectory(), new FakeTimeProvider(Now)).GetBallot(null, default);

            var ballot = result.Value ?? throw new InvalidOperationException("the read was refused");
            Assert.Equal(issues + due, ballot.Questions.Count);
            Assert.Equal(due, ballot.Questions.Count(q => q.LookAgain is not null));
            var ordinary = ballot.Questions.Where(q => q.LookAgain is null).ToList();
            Assert.All(ordinary, q => Assert.Equal(["Before", "After"], q.Pictures.Select(p => p.Name)));
            Assert.All(ordinary, q => Assert.NotNull(q.Question.AmbitionKey));
            Assert.All(
                ballot.Roots.Where(r => r.Children.Count > 0),
                r => Assert.Equal(["Before", "After"], Assert.Single(r.Children).Pictures.Select(p => p.Name)));
        });

        return measured.Statements;
    }

    /// <summary>One issue for each question, each with a Specification of two pictures of its own.</summary>
    private static async Task SeedAsync(string connectionString, int issues, int? days, int due)
    {
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        db.AddRange(project, todo);
        await db.SaveChangesAsync();

        var parked = new EfHatchIssue
        {
            ProjectId = project.Id, Number = 2 * issues + 1, Type = "task", Title = "parked", Description = "", Priority = PriorityLevels.Paused,
            StatusId = todo.Id, Rank = 1, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
        };
        db.Issues.Add(parked);
        await db.SaveChangesAsync();
        var later = new EfHatchComment
        {
            IssueId = parked.Id, Author = "runner", Body = "later?", Kind = EfHatchComment.Question, CreatedAt = Now,
        };
        db.Comments.Add(later);
        await db.SaveChangesAsync();
        if (days is { } ahead)
        {
            parked.WaitsForQuestionId = later.Id;
            parked.LookAgainOn = Now.AddDays(ahead);
        }

        for (var n = 1; n <= due; n++)
        {
            var waiting = new EfHatchIssue
            {
                ProjectId = project.Id, Number = 100 + n, Type = "task", Title = $"due {n}", Description = "",
                Priority = PriorityLevels.Paused, StatusId = todo.Id, Rank = n, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            db.Issues.Add(waiting);
            await db.SaveChangesAsync();

            var question = new EfHatchComment
            {
                IssueId = waiting.Id, Author = "runner", Body = "due?", Kind = EfHatchComment.Question, CreatedAt = Now,
            };
            db.Comments.Add(question);
            await db.SaveChangesAsync();
            waiting.WaitsForQuestionId = question.Id;
            waiting.LookAgainOn = Now.AddDays(-1);
        }

        for (var n = 1; n <= issues; n++)
        {
            var ambition = new EfHatchIssue
            {
                ProjectId = project.Id, Number = issues + n, Type = "ambition", Title = $"ambition {n}", Description = "",
                StatusId = todo.Id, Rank = n, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            db.Issues.Add(ambition);
            await db.SaveChangesAsync();

            var issue = new EfHatchIssue
            {
                ProjectId = project.Id, Number = n, Type = "epic", ParentId = ambition.Id, Title = $"epic {n}", Description = "",
                Specification = $"![Before](/api/images/{Guid.NewGuid()})\n![After](/api/images/{Guid.NewGuid()})",
                StatusId = todo.Id, Rank = n, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            db.Issues.Add(issue);
            await db.SaveChangesAsync();

            db.Comments.Add(new EfHatchComment
            {
                IssueId = issue.Id, Author = "runner", Body = "which?", Kind = EfHatchComment.Question, CreatedAt = Now.AddMinutes(n),
            });
        }

        await db.SaveChangesAsync();
    }
}
