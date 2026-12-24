using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The half of the settling sweep the database owns: the lock on a question's row. Skips without a Postgres; run
/// it with <c>make test-api-db</c>.
/// </summary>
public class QuestionSettleJobDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static HatchContext Context(string connection) =>
        new(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);

    [SkippableFact]
    public async Task TwoSweepsAtOnce_SettleEachQuestionOnce_WithOneEventAndOneTime()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var connection = await HatchDatabase.PrepareAsync();

        await using var seed = Context(connection);
        var world = await QuestionSettleWorld.SeedAsync(seed, Now, 60, 1440, QuestionLevels.BuildName);
        var asked = new List<long>();
        for (var i = 0; i < 12; i++)
        {
            var issue = await world.IssueAsync();
            asked.Add((await world.AskAsync(issue, QuestionUndo.Easy, Now.AddHours(-2))).Id);
        }

        await using var first = Context(connection);
        await using var second = Context(connection);
        var time = new FakeTimeProvider(Now);

        await Task.WhenAll(
            new QuestionSettleJob(first, time, NullLogger<QuestionSettleJob>.Instance).RunAsync(default),
            new QuestionSettleJob(second, time, NullLogger<QuestionSettleJob>.Instance).RunAsync(default));

        await using var read = Context(connection);
        var settled = await read.Comments.AsNoTracking().Where(c => asked.Contains(c.Id)).ToListAsync();
        Assert.All(settled, c =>
        {
            Assert.Equal(QuestionLevels.BuildName, c.Level);
            Assert.Equal(Now, c.SettledAt);
        });

        var events = await read.IssueEvents.AsNoTracking()
            .Where(e => e.Kind == EfHatchIssueEvent.QuestionLevelChanged).ToListAsync();
        Assert.Equal(asked.Count, events.Count);
        Assert.Equal(asked.Count, events.Select(e => e.IssueId).Distinct().Count());
        Assert.All(events, e => Assert.Equal(DecisionsReport.BoardName, e.Actor));
    }

    [SkippableFact]
    public async Task AnAnsweredQuestion_IsNotSettled_OnARealDatabaseToo()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var connection = await HatchDatabase.PrepareAsync();

        await using var seed = Context(connection);
        var world = await QuestionSettleWorld.SeedAsync(seed, Now, 60, 1440, QuestionLevels.BuildName);
        var issue = await world.IssueAsync();
        var question = await world.AskAsync(issue, QuestionUndo.Easy, Now.AddHours(-2));

        // A person's answer is already in when the sweep reads the row under its lock.
        seed.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id, Author = "person", Body = "global", Kind = EfHatchComment.Answer, AnswersId = question.Id, CreatedAt = Now.AddMinutes(-1),
        });
        await seed.SaveChangesAsync();

        await using var sweep = Context(connection);
        await new QuestionSettleJob(sweep, new FakeTimeProvider(Now), NullLogger<QuestionSettleJob>.Instance).RunAsync(default);

        await using var read = Context(connection);
        var row = await read.Comments.AsNoTracking().SingleAsync(c => c.Id == question.Id);
        Assert.Null(row.SettledAt);
        Assert.Null(row.Level);
        Assert.Empty(await read.IssueEvents.AsNoTracking().Where(e => e.Kind == EfHatchIssueEvent.QuestionLevelChanged).ToListAsync());
    }
}
