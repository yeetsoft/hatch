using System.Data.Common;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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

    public enum Order { SweepFirst, AnswerFirst, AtOnce }

    [SkippableTheory]
    [InlineData(Order.SweepFirst)]
    [InlineData(Order.AnswerFirst)]
    [InlineData(Order.AtOnce)]
    public async Task APersonsAnswerRacingTheSweep_MarksTheTicketOnce_ByWhicheverCameFirst(Order order)
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var connection = await HatchDatabase.PrepareAsync();

        await using var seed = Context(connection);
        var world = await QuestionSettleWorld.SeedAsync(seed, Now, 60, 1440, QuestionLevels.BuildName);
        var issue = await world.IssueAsync();
        var question = await world.AskHumanWorkAsync(issue, Now.AddHours(-2));
        var time = new FakeTimeProvider(Now);
        var person = new AnsweringActor("Ada", ActorKind.Person, MaySetHumanWork: true);

        async Task SweepAsync()
        {
            await using var db = Context(connection);
            await new QuestionSettleJob(db, time, NullLogger<QuestionSettleJob>.Instance).RunAsync(default);
        }

        async Task AnswerAsync()
        {
            await using var db = Context(connection);
            await new QuestionAnswers(db, time).WriteWithEffectAsync(
                issue.Id, question.Id, HumanWorkAsks.MakeHumanWork, person, via: null, default);
        }

        switch (order)
        {
            case Order.SweepFirst:
                await SweepAsync();
                await AnswerAsync();
                break;
            case Order.AnswerFirst:
                await AnswerAsync();
                await SweepAsync();
                break;
            default:
                // Both are started while a third connection holds the question's row lock. Neither may get past it
                // (so each takes that lock), and once it is let go they come one after the other.
                await using (var holder = new Npgsql.NpgsqlConnection(connection))
                {
                    await holder.OpenAsync();
                    await using var hold = await holder.BeginTransactionAsync();
                    await using (var lockRow = new Npgsql.NpgsqlCommand(
                        "SELECT 1 FROM hatch.\"Comments\" WHERE \"Id\" = @id FOR UPDATE", holder, hold))
                    {
                        lockRow.Parameters.AddWithValue("id", question.Id);
                        await lockRow.ExecuteScalarAsync();
                    }

                    var both = Task.WhenAll(SweepAsync(), AnswerAsync());
                    await Task.Delay(TimeSpan.FromSeconds(2));
                    Assert.False(both.IsCompleted, "the sweep and the answer should wait on the question's row lock");

                    await hold.CommitAsync();
                    await both;
                }
                break;
        }

        await using var read = Context(connection);
        Assert.True((await read.Issues.AsNoTracking().SingleAsync(i => i.Id == issue.Id)).HumanWork);
        var marks = await read.IssueEvents.AsNoTracking()
            .Where(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.HumanWorkChanged).ToListAsync();
        var mark = Assert.Single(marks);
        // Whoever came first did it: the board where the sweep did, the person where their answer did.
        var row = await read.Comments.AsNoTracking().SingleAsync(c => c.Id == question.Id);
        Assert.Contains(mark.Actor, new[] { DecisionsReport.BoardName, "Ada" });
        if (order == Order.SweepFirst) Assert.Equal(DecisionsReport.BoardName, mark.Actor);
        if (order == Order.AnswerFirst) Assert.Equal("Ada", mark.Actor);
        // Answered first, the sweep finds it answered and settles nothing.
        if (order == Order.AnswerFirst) Assert.Null(row.SettledAt);
        // Whichever came first, the person's answer is on the question.
        Assert.Single(await read.Comments.AsNoTracking().Where(c => c.AnswersId == question.Id).ToListAsync());
    }

    [SkippableFact]
    public async Task AParkedQuestion_IsNotSettled_UnderTheLockOnARealDatabase()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var connection = await HatchDatabase.PrepareAsync();

        await using var seed = Context(connection);
        var world = await QuestionSettleWorld.SeedAsync(seed, Now, 60, 1440, QuestionLevels.BuildName);
        var parked = await world.IssueAsync();
        var back = await world.IssueAsync();
        var onParked = await world.AskAsync(parked, QuestionUndo.Easy, Now.AddHours(-2));
        var onBack = await world.AskAsync(back, QuestionUndo.Easy, Now.AddHours(-2));
        await world.SetPriorityAsync(parked, PriorityLevels.Paused, Now.AddMinutes(-90));
        // Parked for 90 of its 120 minutes, so half an hour of its hour is left.
        await world.SetPriorityAsync(back, PriorityLevels.Paused, Now.AddMinutes(-100));
        await world.SetPriorityAsync(back, null, Now.AddMinutes(-10));

        var time = new FakeTimeProvider(Now);
        await using var sweep = Context(connection);
        var job = new QuestionSettleJob(sweep, time, NullLogger<QuestionSettleJob>.Instance);
        await job.RunAsync(default);

        await using var read = Context(connection);
        Assert.Null((await read.Comments.AsNoTracking().SingleAsync(c => c.Id == onParked.Id)).SettledAt);
        Assert.Null((await read.Comments.AsNoTracking().SingleAsync(c => c.Id == onBack.Id)).SettledAt);

        time.Advance(TimeSpan.FromMinutes(30));
        await job.RunAsync(default);

        Assert.Null((await read.Comments.AsNoTracking().SingleAsync(c => c.Id == onParked.Id)).SettledAt);
        Assert.Equal(Now.AddMinutes(30), (await read.Comments.AsNoTracking().SingleAsync(c => c.Id == onBack.Id)).SettledAt);
    }

    [SkippableFact]
    public async Task ASweepWithNoClock_ReadsOneStatement_AndThePauseIsReadOnlyForAQuestionThatWouldSettle()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var connection = await HatchDatabase.PrepareAsync();

        await using var seed = Context(connection);
        var world = await QuestionSettleWorld.SeedAsync(seed, Now, null, null, null);
        var issue = await world.IssueAsync();
        await world.AskAsync(issue, QuestionUndo.Easy, Now.AddHours(-2), options: [new QuestionOptionDto("by hand", Recommended: true, NeedsPerson: true)]);

        var commands = new CommandTexts();
        await using var sweep = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).AddInterceptors(commands).Options);
        var job = new QuestionSettleJob(sweep, new FakeTimeProvider(Now), NullLogger<QuestionSettleJob>.Instance);

        await job.RunAsync(default);
        Assert.Single(commands.Read);

        // A clock now, and still a question that waits for a person: the pause history is not asked.
        var project = await seed.Projects.SingleAsync(p => p.Id == world.ProjectId);
        project.QuestionClockEasyMinutes = 60;
        project.QuestionClockLevel = QuestionLevels.BuildName;
        await seed.SaveChangesAsync();
        commands.Read.Clear();

        await job.RunAsync(default);
        Assert.NotEmpty(commands.Read);
        Assert.DoesNotContain(commands.Read, IsPauseRead);

        await world.AskAsync(issue, QuestionUndo.Easy, Now.AddHours(-2));
        commands.Read.Clear();

        await job.RunAsync(default);
        Assert.Contains(commands.Read, IsPauseRead);

        static bool IsPauseRead(string sql) => sql.Contains($"'{EfHatchIssueEvent.PriorityChanged}'", StringComparison.Ordinal);
    }

    /// <summary>Keeps the text of every query a context sends.</summary>
    private sealed class CommandTexts : DbCommandInterceptor
    {
        public List<string> Read { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Read.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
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
