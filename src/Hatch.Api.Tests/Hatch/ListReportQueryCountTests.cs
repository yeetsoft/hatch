using System.Data.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// HA-3086 and HA-3088: <c>GET /lists/{key}/report</c> sends a fixed number of queries, whatever the list holds. Counted on a
/// real Postgres, because the in-memory provider fires no command events - and run there, so the reads are
/// known to translate and to keep to the caller's lists. Skipped without <c>HATCH_TEST_DATABASE_URL</c>;
/// <c>make test-api-db</c> sets it.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class ListReportQueryCountTests
{
    [SkippableFact]
    public async Task TheQueriesAReportRuns_DoNotGrowWithTheTodosOrTheirTickets()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - the count is of commands sent to a real Postgres. Run `make test-api-db`.");
        var connectionString = await HatchDatabase.PrepareAsync();
        var w = await TodoWorld.NewAsync(connectionString);
        await w.AddListAsync("BIG", w.Mary);
        var mary = await w.OpenAsync(w.Mary);

        foreach (var (list, count) in new[] { ("TODO", 5), ("BIG", 50) })
        {
            for (var i = 0; i < count; i++)
            {
                // A third are pulled in from the board's story, a third wait on it and a third file a ticket of their own.
                var todo = Assert.IsType<IssueDto>(Assert.IsType<CreatedResult>((await mary.Lists.AddTodo(
                    list, new TodoCreateRequest($"Todo {list} {i}", null, null, null, new AskedByRequest($"Asker {i}", null),
                        FiledFromKey: i % 3 == 0 ? w.BoardIssueKey : null), default)).Result).Value);
                if (i % 3 == 1) Assert.NotNull((await mary.Waits.PutWait(todo.Key, w.BoardIssueKey, default)).Value);
                if (i % 3 == 2)
                {
                    var filed = await TodoChangesControllerTests.Send(mary.Changes, new Dictionary<string, object?>
                    {
                        ["id"] = Guid.NewGuid(), ["kind"] = "file", ["todo"] = todo.Key, ["project"] = "AER", ["type"] = "task",
                    });
                    Assert.Equal("written", Assert.Single(filed).Outcome);
                }
                Assert.NotNull((await mary.Thread.AddComment(todo.Key, new CommentCreateRequest("Asked again.", "repeat"), default)).Value);
                if (i % 2 == 0) await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest(TodoStates.Done), default);

                // One stretch that runs into the period from before it, and one that ends before it starts.
                await w.KeepTimeAsync(todo.Key, w.Mary, TodoTestClock.Now.AddDays(-1).AddSeconds(-30), 600, 90);
                await w.KeepTimeAsync(todo.Key, w.Joe, TodoTestClock.Now.AddDays(-3), 600, 600);
            }
        }

        Assert.NotNull((await mary.Issues.MoveIssue(w.BoardIssueKey, new IssueMoveRequest(w.Done.Id, null, null), default)).Value);

        var small = await CountAsync(connectionString, mary, "TODO", 5, forClient: false);
        var big = await CountAsync(connectionString, mary, "BIG", 50, forClient: false);

        Assert.True(small > 0, "the interceptor counted no commands");
        Assert.Equal(small, big);

        // Written for the client it costs the same: the left-out todos are dropped in memory, not by another read.
        Assert.Equal(small, await CountAsync(connectionString, mary, "TODO", 5, forClient: true));
        Assert.Equal(big, await CountAsync(connectionString, mary, "BIG", 50, forClient: true));
    }

    private static async Task<int> CountAsync(string connectionString, TodoSession session, string listKey, int expected, bool forClient)
    {
        var counter = new CommandCounter();
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).AddInterceptors(counter).Options;
        await using var db = new HatchContext(options, session.Scope);
        var list = await db.Projects.AsNoTracking().SingleAsync(p => p.Key == listKey);
        counter.Count = 0;

        var report = await ListReport.ReadAsync(
            db, session.Actors, list, TodoTestClock.Now.AddDays(-1), TodoTestClock.Now.AddDays(1), 0, TodoTestClock.Now, forClient, default);

        Assert.Equal(expected, report.Totals.CameIn);
        Assert.Equal((expected + 1) / 2, report.Totals.Done);
        Assert.Equal(expected * 60, report.Time.CountedSeconds);
        Assert.Equal(expected, report.Time.Todos.Count);
        Assert.Equal(expected / 3 + 1, report.Sent.Count);
        // The story's todos: every one pulled in from it or waiting on it.
        Assert.Equal(Enumerable.Range(0, expected).Count(i => i % 3 != 2), report.Sent.Single(s => s.Key == "AER-1").TodoKeys.Count);
        Assert.Equal("AER-1", Assert.Single(report.Shipped).Key);
        Assert.Equal((expected, expected), (report.AskedAgain, report.RepeatAsks));
        return counter.Count;
    }

    /// <summary>Counts every command a context sends.</summary>
    private sealed class CommandCounter : DbCommandInterceptor
    {
        public int Count { get; set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            Count++;
            return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
        }

        public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
        {
            Count++;
            return base.ReaderExecuted(command, eventData, result);
        }
    }
}
