using System.Data.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// HA-3086: <c>GET /lists/{key}/report</c> sends a fixed number of queries, whatever the list holds. Counted on a
/// real Postgres, because the in-memory provider fires no command events - and run there, so the reads are
/// known to translate and to keep to the caller's lists. Skipped without <c>HATCH_TEST_DATABASE_URL</c>;
/// <c>make test-api-db</c> sets it.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class ListReportQueryCountTests
{
    [SkippableFact]
    public async Task TheQueriesAReportRuns_DoNotGrowWithTheTodos()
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
                var todo = Assert.IsType<IssueDto>(Assert.IsType<CreatedResult>((await mary.Lists.AddTodo(
                    list, new TodoCreateRequest($"Todo {list} {i}", null, null, null, new AskedByRequest($"Asker {i}", null)), default)).Result).Value);
                if (i % 2 == 0) await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest(TodoStates.Done), default);

                // One stretch that runs into the period from before it, and one that ends before it starts.
                await w.KeepTimeAsync(todo.Key, w.Mary, TodoTestClock.Now.AddDays(-1).AddSeconds(-30), 600, 90);
                await w.KeepTimeAsync(todo.Key, w.Joe, TodoTestClock.Now.AddDays(-3), 600, 600);
            }
        }

        var small = await CountAsync(connectionString, mary, "TODO", 5);
        var big = await CountAsync(connectionString, mary, "BIG", 50);

        Assert.True(small > 0, "the interceptor counted no commands");
        Assert.Equal(small, big);
    }

    private static async Task<int> CountAsync(string connectionString, TodoSession session, string listKey, int expected)
    {
        var counter = new CommandCounter();
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).AddInterceptors(counter).Options;
        await using var db = new HatchContext(options, session.Scope);
        var list = await db.Projects.AsNoTracking().SingleAsync(p => p.Key == listKey);
        counter.Count = 0;

        var report = await ListReport.ReadAsync(
            db, session.Actors, list, TodoTestClock.Now.AddDays(-1), TodoTestClock.Now.AddDays(1), 0, TodoTestClock.Now, default);

        Assert.Equal(expected, report.Totals.CameIn);
        Assert.Equal((expected + 1) / 2, report.Totals.Done);
        Assert.Equal(expected * 60, report.Time.CountedSeconds);
        Assert.Equal(expected, report.Time.Todos.Count);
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
