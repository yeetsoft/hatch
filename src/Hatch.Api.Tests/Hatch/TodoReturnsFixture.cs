using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What a test of a path that lands a ticket needs to see whether the todos waiting on it came back: a list with a todo
/// that waits on given tickets, and a read of what the landing did to it. Shared by every path's test, so each asks the
/// question the same way.
/// </summary>
internal static class TodoReturnsFixture
{
    /// <summary>The instant a todo was sent to the inbox before any landing, so a todo that comes back is told from one that did not.</summary>
    public static readonly DateTimeOffset Earlier = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    /// <summary>
    /// An open todo in a list of its own (made if the harness has none yet), placed in the list's rank and waiting on
    /// every ticket named. <paramref name="inboxAt"/> is when it was sent to the inbox, or null for a placed todo.
    /// </summary>
    public static async Task<long> TodoWaitingAsync(
        HatchContext db, int openColumnId, long[] tickets, DateTimeOffset? inboxAt = null, int? columnId = null, string list = "LNT")
    {
        var project = await db.Projects.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Key == list);
        if (project is null)
        {
            project = new EfHatchProject { Key = list, Name = list, Kind = ProjectKinds.List, CreatedAt = Earlier, NextIssueNumber = 1 };
            db.Projects.Add(project);
            await db.SaveChangesAsync();
        }

        var number = await db.Issues.IgnoreQueryFilters().CountAsync(i => i.ProjectId == project.Id) + 1;
        var todo = new EfHatchIssue
        {
            ProjectId = project.Id, Number = number, Type = EfHatchIssue.Todo, Title = $"a todo {number}", StatusId = columnId ?? openColumnId,
            Rank = number * 1000, InboxAt = inboxAt, CreatedBy = "test", CreatedAt = Earlier, UpdatedAt = Earlier,
        };
        db.Issues.Add(todo);
        await db.SaveChangesAsync();

        foreach (var ticket in tickets)
            db.Dependencies.Add(new EfHatchIssueDependency { IssueId = todo.Id, DependsOnId = ticket, CreatedBy = "test", CreatedAt = Earlier });
        await db.SaveChangesAsync();

        db.ChangeTracker.Clear();
        return todo.Id;
    }

    /// <summary>The todo as it is stored now, with every <c>inbox_changed</c> event it holds, oldest first.</summary>
    public static async Task<TodoRead> ReadAsync(HatchContext db, long todoId)
    {
        db.ChangeTracker.Clear();
        var row = await db.Issues.IgnoreQueryFilters().AsNoTracking().SingleAsync(i => i.Id == todoId);
        var events = (await db.IssueEvents.IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.IssueId == todoId && e.Kind == EfHatchIssueEvent.InboxChanged).OrderBy(e => e.Id).ToListAsync())
            .Select(e => (e.Actor, Payload: JsonDocument.Parse(e.Payload!).RootElement.Clone(), e.At)).ToList();
        var waits = await db.Dependencies.IgnoreQueryFilters().AsNoTracking().CountAsync(d => d.IssueId == todoId);
        return new TodoRead(row, events, waits);
    }

    /// <summary>The todo came back to the inbox at <paramref name="at"/>, once, with the reason and no ticket named.</summary>
    public static async Task AssertReturnedAsync(HatchContext db, long todoId, DateTimeOffset at, string reason = "landed", string? actor = null)
    {
        var read = await ReadAsync(db, todoId);

        Assert.Equal(at, read.Row.InboxAt);
        Assert.Equal(at, read.Row.UpdatedAt);

        var sent = Assert.Single(read.Events);
        Assert.Equal(at, sent.At);
        if (actor is not null) Assert.Equal(actor, sent.Actor);
        Assert.Equal(reason, sent.Payload.GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, sent.Payload.GetProperty("from").ValueKind);
        Assert.Equal(at, sent.Payload.GetProperty("to").GetDateTimeOffset());

        // No title and no ticket key: a member of the list may not see the board the ticket is on.
        Assert.Equal(["from", "to", "reason"], sent.Payload.EnumerateObject().Select(p => p.Name));

        // The wait is kept: the todo still names what it waited on.
        Assert.True(read.Waits > 0);
    }

    /// <summary>The todo was left exactly as it was: still placed, no event, the time it was last touched unmoved.</summary>
    public static async Task AssertStayedAsync(HatchContext db, long todoId)
    {
        var read = await ReadAsync(db, todoId);

        Assert.Null(read.Row.InboxAt);
        Assert.Empty(read.Events);
        Assert.Equal(Earlier, read.Row.UpdatedAt);
    }
}

internal sealed record TodoRead(EfHatchIssue Row, List<(string Actor, JsonElement Payload, DateTimeOffset At)> Events, int Waits);
