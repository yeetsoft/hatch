using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The <c>question</c> field of HQL against the Postgres that ships: the union under
/// <see cref="Questions.WaitingAsync"/> is not one the in-memory provider translates, and that call is the
/// one rule for waiting the field and the board's Needs a person both read.
///
/// <para>Skipped without <c>HATCH_TEST_DATABASE_URL</c>; <c>make test-api-db</c> sets it.</para>
/// </summary>
public class SearchHqlQuestionDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task TheQuestionField_AsksWhetherTheIssueIsWaitingOnAnAnswer_AsTheBoardCountsIt()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(await HatchDatabase.PrepareAsync()).Options;
        await using var seed = new HatchContext(options);

        var board = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now };
        var open = new EfHatchStatus { Name = "open", SortOrder = 10 };
        var shelved = new EfHatchStatus { Name = "shelved", SortOrder = 20, IsDeferred = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 30, IsTerminal = true };
        seed.AddRange(board, open, shelved, done);
        await seed.SaveChangesAsync();

        EfHatchIssue Row(int number, EfHatchStatus status) => new()
        {
            ProjectId = board.Id, Number = number, Type = "task", Title = $"issue {number}", StatusId = status.Id, Rank = number * 1000,
            CreatedBy = "Ada", CreatedAt = Now.AddMinutes(number), UpdatedAt = Now, ClosedAt = status.IsTerminal ? Now : null,
        };

        var unanswered = Row(1, open);
        var answered = Row(2, open);
        var shelvedOne = Row(3, shelved);
        var programAnswered = Row(4, open);
        var personClosed = Row(5, done);
        var quiet = Row(6, open);
        seed.Issues.AddRange(unanswered, answered, shelvedOne, programAnswered, personClosed, quiet);
        await seed.SaveChangesAsync();

        EfHatchComment Ask(EfHatchIssue issue, string? level = null) => new()
        {
            IssueId = issue.Id, Author = "agent", Body = "A question", Kind = EfHatchComment.Question,
            Level = level, CreatedAt = Now.AddHours(-2),
        };

        var q1 = Ask(unanswered);
        var q2 = Ask(answered);
        var q3 = Ask(shelvedOne);
        var q4 = Ask(programAnswered, QuestionLevels.BuildName);
        var q5 = Ask(personClosed, QuestionLevels.MergeName);
        seed.Comments.AddRange(q1, q2, q3, q4, q5);
        await seed.SaveChangesAsync();

        // A person's answer (no author kind counts as a person's), and a program's.
        seed.Comments.AddRange(
            new EfHatchComment { IssueId = answered.Id, Author = "person", Body = "Yes", Kind = EfHatchComment.Answer, AnswersId = q2.Id, CreatedAt = Now.AddHours(-1) },
            new EfHatchComment
            {
                IssueId = programAnswered.Id, Author = "hatch-loop", Body = "Yes", Kind = EfHatchComment.Answer, AnswersId = q4.Id,
                AuthorKind = ActorKind.Key, CreatedAt = Now.AddHours(-1),
            });

        // A person moved the issue to the terminal column: a move whose payload is only the two names and the two ids.
        seed.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = personClosed.Id, Actor = "someone", Kind = EfHatchIssueEvent.StatusChanged, At = Now.AddMinutes(1),
            Payload = JsonSerializer.Serialize(new { from = open.Name, to = done.Name, fromId = open.Id, toId = done.Id }),
        });
        await seed.SaveChangesAsync();

        await using var db = ScopeSeed.Request(options, VisibleProjects.Everything, []);
        var search = new SearchController(db, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now));

        async Task<string[]> Keys(string q) =>
            (await search.GetSearch(q, null, null, null, null, null, null, null, 50, 0, default, "hql")).Value!
                .Hits.Select(x => x.Card.Key).Order().ToArray();

        // Waiting: the unanswered one, and the one only a program answered. Not the person-answered, the shelved or the person-closed.
        Assert.Equal(["AER-1", "AER-4"], await Keys("question is not empty"));
        Assert.Equal(["AER-2", "AER-3", "AER-5", "AER-6"], await Keys("question is empty"));
        Assert.Equal(await Keys("question is not empty"), await Keys("not (question is empty)"));
        Assert.Equal(await Keys("question is empty"), await Keys("not (question is not empty)"));
        Assert.Equal(["AER-1", "AER-4"], await Keys("question is not empty and closed is empty"));

        // The board's count reads the same call, so the two cannot drift.
        var counted = (await Questions.WaitingCountsAsync(db, default)).Keys.ToHashSet();
        var keys = await db.Issues.Where(i => counted.Contains(i.Id)).Select(i => i.Number).ToListAsync();
        Assert.Equal(["AER-1", "AER-4"], keys.Select(n => $"AER-{n}").Order());
    }
}
