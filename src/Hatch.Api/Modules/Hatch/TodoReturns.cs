using System.Linq.Expressions;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a todo hears when the ticket it waits on lands: it goes back to its list's inbox, so the person who was asked
/// is told.
/// </summary>
/// <remarks>
/// <para>A ticket has landed when it stands in a terminal or a deferred column. The wait is kept: the todo still names
/// the ticket and reads it as landed, and a ticket that leaves its column writes nothing here - the todo reads as
/// waiting again, and comes back again when the ticket lands again.</para>
///
/// <para>Modelled on <see cref="Deferrals.NoteAsync"/>: it stages, the caller's own save carries it, so a refused move
/// returns nothing and a lost race (the merge's concurrency retry) leaves nothing behind. Every method that lands a board
/// issue calls it beside its <c>Columns.ClosedAt</c> line; <c>TodoReturnsAuditTests</c> fails when one does not.</para>
///
/// <para>It reads past the query filters: whoever moves the ticket need not be in the list the todo is in, and nothing
/// read here goes back to the caller. It says nothing to a room, files no changelog task and wakes no runner.</para>
/// </remarks>
public static class TodoReturns
{
    /// <summary>
    /// Sends back every open todo that waited on one of the issues that just landed in this save, once the last ticket it
    /// waits on has landed.
    /// </summary>
    /// <param name="moves">
    /// Every column change in the save: the issue, where it stood, and where it goes. A move counts only when it goes
    /// into a terminal or deferred column from one that is neither - a ticket that goes from one landed column to another
    /// has not newly landed, and its todos have already come back.
    /// </param>
    public static async Task StageAsync(
        HatchContext db,
        IEnumerable<(long IssueId, EfHatchStatus? From, EfHatchStatus To)> moves,
        string actor,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var landed = moves.Where(m => IsLanded(m.To) && !(m.From is not null && IsLanded(m.From))).ToList();
        if (landed.Count == 0) return;

        var ids = landed.Select(m => m.IssueId).Distinct().ToList();
        await ReturnAsync(db, d => ids.Contains(d.DependsOnId), landed.All(m => m.To.IsDeferred), tickedColumn: null, actor, now, ct);
    }

    /// <summary>
    /// The same for a column that has just been ticked terminal or deferred: every ticket standing in it has landed. Does
    /// nothing when the column already held one of the two flags (<paramref name="wasLanded"/>, read before either flag
    /// changed) or holds neither now. Called after both flags are set.
    /// </summary>
    public static async Task StageForColumnAsync(
        HatchContext db, EfHatchStatus column, bool wasLanded, string actor, DateTimeOffset now, CancellationToken ct)
    {
        if (wasLanded || !IsLanded(column)) return;

        var id = column.Id;
        await ReturnAsync(db, d => d.DependsOn!.StatusId == id, column.IsDeferred, tickedColumn: id, actor, now, ct);
    }

    /// <summary>Whether a ticket standing in <paramref name="column"/> has landed - HA-3030's rule.</summary>
    public static bool IsLanded(EfHatchStatus column) => column.IsTerminal || column.IsDeferred;

    /// <param name="tickedColumn">
    /// The column just ticked terminal or deferred, when that is what landed the tickets. A todo standing in it is closing in the
    /// same save, and a closed todo is left alone, whatever the database still says of its column.
    /// </param>
    private static async Task ReturnAsync(
        HatchContext db,
        Expression<Func<EfHatchIssueDependency, bool>> landedEdge,
        bool shelved,
        int? tickedColumn,
        string actor,
        DateTimeOffset now,
        CancellationToken ct)
    {
        // The open todos of a list that wait on a board ticket landing now. The filter hides a list's rows from a caller
        // outside it, and the moving caller need not be inside, so this steps past it. Only ids leave the read.
        var edges = await db.Dependencies.IgnoreQueryFilters().AsNoTracking()
            .Where(landedEdge)
            .Where(d => d.DependsOn!.Project!.Kind == ProjectKinds.Board
                && d.Issue!.Project!.Kind == ProjectKinds.List
                && d.Issue.Type == EfHatchIssue.Todo
                && d.Issue.StatusId != tickedColumn
                && !d.Issue.Status!.IsTerminal && !d.Issue.Status.IsDeferred)
            .Select(d => new { d.IssueId, d.DependsOnId })
            .ToListAsync(ct);
        if (edges.Count == 0) return;

        var todoIds = edges.Select(e => e.IssueId).Distinct().ToList();
        var landedNow = edges.Select(e => e.DependsOnId).ToHashSet();

        // Every ticket each of them waits on. The database still holds the old column for what moves in this save, so the
        // tickets that land in it are taken as landed whatever the row says - and so is one this save has already moved,
        // which a bulk edit that lands two tickets a todo waits on has done by the time the second is staged.
        var waits = await db.Dependencies.IgnoreQueryFilters().AsNoTracking()
            .Where(d => todoIds.Contains(d.IssueId))
            .Select(d => new { d.IssueId, d.DependsOnId, d.DependsOn!.StatusId })
            .ToListAsync(ct);
        var columns = await db.Statuses.AsNoTracking().ToDictionaryAsync(s => s.Id, ct);
        var ticketIds = waits.Select(w => w.DependsOnId).ToHashSet();
        var staged = db.ChangeTracker.Entries<EfHatchIssue>()
            .Where(e => ticketIds.Contains(e.Entity.Id))
            .ToDictionary(e => e.Entity.Id, e => e.Entity.StatusId);

        bool Landed(long ticket, int storedColumn) =>
            landedNow.Contains(ticket)
            || (columns.TryGetValue(staged.GetValueOrDefault(ticket, storedColumn), out var column) && IsLanded(column));

        var returning = todoIds
            .Where(id => waits.Where(w => w.IssueId == id).All(w => Landed(w.DependsOnId, w.StatusId)))
            .ToHashSet();
        if (returning.Count == 0) return;

        var todos = await db.Issues.IgnoreQueryFilters().Where(i => returning.Contains(i.Id)).ToListAsync(ct);
        var reason = shelved ? TodoInbox.Shelved : TodoInbox.Landed;

        // A todo already in the inbox is left as it is: no event, the same time.
        var leaving = todos.Where(t => t.InboxAt is null).ToList();
        var leavingIds = leaving.Select(t => t.Id).ToHashSet();

        foreach (var todo in leaving)
        {
            await TodayLines.StepUpAsync(db, todo, ct, ignoreFilters: true, alsoLeaving: leavingIds);
            TodoInbox.Set(todo, now, actor, now, reason);
            todo.UpdatedAt = now;
        }
    }
}
