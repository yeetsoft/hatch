using System.Data.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// HA-3129: <c>GET /lists/{key}/full</c> reads the tickets its todos name in a fixed number of queries, whatever the
/// list holds. Counted on a real Postgres, because the in-memory provider fires no command events. Skipped without
/// <c>HATCH_TEST_DATABASE_URL</c>; <c>make test-api-db</c> sets it.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class ListFullReadQueryCountTests
{
    [SkippableFact]
    public async Task TheQueriesAListFullReadRuns_DoNotGrowWithTheTodos()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - the count is of commands sent to a real Postgres. Run `make test-api-db`.");
        var connectionString = await HatchDatabase.PrepareAsync();
        var w = await TodoWorld.NewAsync(connectionString);
        await w.AddListAsync("BIG", w.Mary);
        var mary = await w.OpenAsync(w.Mary);

        var hidden = await AddHiddenBoardAsync(w);
        var number = 10;
        foreach (var (list, count) in new[] { ("TODO", 2), ("BIG", 12) })
        {
            for (var i = 0; i < count; i++)
            {
                var todo = Assert.IsType<IssueDto>(Assert.IsType<Microsoft.AspNetCore.Mvc.CreatedResult>(
                    (await mary.Lists.AddTodo(list, new TodoCreateRequest($"Todo {list} {i}", null, null, null), default)).Result).Value);
                await mary.Todos.PutTodoPlace(todo.Key, new TodoPlaceRequest(), default);

                var linked = await TicketAsync(w, $"Linked {list} {i}", number++);
                var waited = await TicketAsync(w, $"Waited {list} {i}", number++);
                var secret = await TicketAsync(w, $"Secret {list} {i}", number++, hidden);
                var todoId = (await w.RowAsync(todo.Key)).Id;
                await w.EditRowAsync(todo.Key, row => row.FiledFromId = linked);
                await using var db = new HatchContext(w.Options);
                db.Dependencies.AddRange(
                    new EfHatchIssueDependency { IssueId = todoId, DependsOnId = waited, CreatedBy = "test", CreatedAt = TodoTestClock.Now },
                    new EfHatchIssueDependency { IssueId = todoId, DependsOnId = secret, CreatedBy = "test", CreatedAt = TodoTestClock.Now });
                await db.SaveChangesAsync();
            }
        }

        mary.Scope.Current = new VisibleProjects(false, new HashSet<int> { w.Board.Id });

        var small = await CountAsync(w, connectionString, mary, "TODO");
        var big = await CountAsync(w, connectionString, mary, "BIG");

        Assert.True(small > 0, "the interceptor counted no commands");
        Assert.Equal(small, big);
    }

    private static async Task<int> CountAsync(TodoWorld w, string connectionString, TodoSession session, string listKey)
    {
        var counter = new CommandCounter();
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).AddInterceptors(counter).Options;
        await using var db = new HatchContext(options, session.Scope);
        var list = await db.Projects.AsNoTracking().SingleAsync(p => p.Key == listKey);
        counter.Count = 0;

        var dto = await ListFullRead.ReadAsync(db, session.Actors, new ListAgents(db, new global::Hatch.Api.Tests.Auth.StubAuthService(), session.Time), list, TodoTestClock.Now, default);

        // Every todo named a ticket, a wait and a wait on a board the caller cannot see.
        Assert.All(dto.Open, t => Assert.Equal(3, t.Tickets.Count));
        Assert.All(dto.Open, t => Assert.Single(t.Tickets, x => x.Key == ""));
        return counter.Count;
    }

    private static async Task<int> AddHiddenBoardAsync(TodoWorld w)
    {
        await using var db = new HatchContext(w.Options);
        var board = new EfHatchProject { Key = "SEC", Name = "Secret", CreatedAt = TodoTestClock.Now, NextIssueNumber = 1 };
        db.Projects.Add(board);
        await db.SaveChangesAsync();
        return board.Id;
    }

    private static async Task<long> TicketAsync(TodoWorld w, string title, int number, int? projectId = null)
    {
        await using var db = new HatchContext(w.Options);
        var issue = new EfHatchIssue
        {
            ProjectId = projectId ?? w.Board.Id, Number = number, Type = "task", Title = title, StatusId = w.Doing.Id, Rank = 1000 * number,
            CreatedBy = "test", CreatedAt = TodoTestClock.Now, UpdatedAt = TodoTestClock.Now,
        };
        db.Issues.Add(issue);
        await db.SaveChangesAsync();
        return issue.Id;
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
