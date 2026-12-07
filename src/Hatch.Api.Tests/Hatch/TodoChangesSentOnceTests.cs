using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A change is written with its record in one transaction, and two requests that carry one change run one after the other. Both
/// need a real Postgres: the in-memory provider has no transactions to roll back and no unique index to refuse a second record.
/// Skipped without <c>HATCH_TEST_DATABASE_URL</c>; <c>make test-api-db</c> sets it.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class TodoChangesSentOnceTests
{
    private const string NoDatabase =
        "HATCH_TEST_DATABASE_URL is unset - this goes through a real Postgres. " +
        "Run `make test-api-db`, or point the variable at a scratch database that may be dropped.";

    [SkippableFact]
    public async Task AKindThatWritesAndThenThrows_LeavesNoTodoCommentEventOrRecord()
    {
        Skip.IfNot(HatchDatabase.Available, NoDatabase);
        var w = await TodoWorld.NewAsync(await HatchDatabase.PrepareAsync());
        var mary = await w.OpenAsync(w.Mary);

        var results = await TodoChangesControllerTests.Send(
            mary.Changes,
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" } });
        Assert.Equal("written", Assert.Single(results).Outcome);

        var comments = (await w.CommentsAsync("TODO-1")).Count;
        var events = (await w.EventsAsync("TODO-1")).Count;

        var thrown = Guid.NewGuid();
        results = await TodoChangesControllerTests.Send(mary.ChangesPlus(new WritesThenThrows()), new { id = thrown, kind = "writes-then-throws" });

        Assert.Equal("refused", Assert.Single(results).Outcome);
        Assert.Equal(TodoChangeQueue.CouldNotBeWritten, results[0].Reason);

        // The todo and the comment it wrote through the routes are gone with the record that was never made.
        Assert.Equal(1, await w.CountIssuesAsync("TODO"));
        Assert.Equal(comments, (await w.CommentsAsync("TODO-1")).Count);
        Assert.Equal(events, (await w.EventsAsync("TODO-1")).Count);
        var records = await w.RecordsAsync();
        Assert.Single(records);
        Assert.DoesNotContain(records, r => r.ChangeId == thrown);
    }

    [SkippableFact]
    public async Task TheSameChangeSentFromTwoSessionsAtOnce_IsWrittenOnce_AndTheOtherIsAnsweredAlreadyWritten()
    {
        Skip.IfNot(HatchDatabase.Available, NoDatabase);
        var w = await TodoWorld.NewAsync(await HatchDatabase.PrepareAsync());
        var change = new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" } };

        // Two sessions, so two contexts and two connections, as two requests have.
        var (one, two) = (await w.OpenAsync(w.Mary), await w.OpenAsync(w.Mary));
        var sent = await Task.WhenAll(
            TodoChangesControllerTests.Send(one.Changes, change),
            TodoChangesControllerTests.Send(two.Changes, change));

        var answers = sent.Select(Assert.Single).ToList();
        Assert.Equal(["already_written", "written"], answers.Select(a => a.Outcome).Order(StringComparer.Ordinal));
        Assert.All(answers, a => Assert.Equal("TODO-1", a.Key));
        Assert.Equal(1, await w.CountIssuesAsync("TODO"));
        Assert.Single(await w.RecordsAsync());
    }

    /// <summary>A kind that writes a todo and a comment through the routes, and then fails, as a save refused late does.</summary>
    private sealed class WritesThenThrows : ITodoChangeKind
    {
        public string Kind => "writes-then-throws";

        public string KeyRefusal(TodoChange change) => TodoChangeQueue.KeyMayOnlyComment;

        public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
        {
            await run.Controller<ListsController>().AddTodo("TODO", new TodoCreateRequest("ghost", null, null, null), ct);
            await run.Controller<IssueThreadController>().AddComment("TODO-1", new CommentCreateRequest("ghost"), ct);
            throw new InvalidOperationException("the database said no");
        }
    }
}
