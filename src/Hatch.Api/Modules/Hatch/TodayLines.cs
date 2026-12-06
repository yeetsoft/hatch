using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Where a member's today line stands in a list's rank, and how it holds its place.
/// </summary>
/// <remarks>
/// A line is stored as the todo it sits under (<see cref="EfHatchListTodayLine"/>), never as a rank number, because
/// <see cref="RankService"/> renumbers a column now and then and a stored number would go stale. A todo is today when
/// it stands at or above that todo in rank order - <c>Rank</c>, then <c>Id</c>, the order the list is read in. A
/// member with no row has the line at the top, so nothing is today.
/// </remarks>
public static class TodayLines
{
    /// <summary>
    /// Moves every line that sits under <paramref name="todo"/> up to the open, placed todo of the list just above it in
    /// rank order, or removes the line where there is none. Called before the todo leaves the rank - closed, dropped, sent
    /// to the inbox or re-placed - and before anything about it changes, since closing gives it a new rank in another
    /// column. Stages only: no save, no event and no <c>UpdatedAt</c>, so the caller's one save carries it.
    /// </summary>
    /// <param name="ignoreFilters">
    /// Reads past the query filters, which hide a list's lines and todos from a caller outside it. For a todo sent back by
    /// a ticket landing, whose mover need not be in the list; nothing read leaves.
    /// </param>
    /// <param name="alsoLeaving">
    /// Todos of the same save that leave the rank too. The database still holds them as placed, so one of them must not
    /// be taken as the todo above.
    /// </param>
    public static async Task StepUpAsync(
        HatchContext db, EfHatchIssue todo, CancellationToken ct, bool ignoreFilters = false, IReadOnlySet<long>? alsoLeaving = null)
    {
        var lineRows = ignoreFilters ? db.ListTodayLines.IgnoreQueryFilters() : db.ListTodayLines;
        var lines = await lineRows.Where(l => l.AfterTodoId == todo.Id).ToListAsync(ct);
        if (lines.Count == 0) return;

        var issueRows = ignoreFilters ? db.Issues.IgnoreQueryFilters() : db.Issues;
        var above = await issueRows.AsNoTracking()
            .Where(i => i.ProjectId == todo.ProjectId && i.Type == EfHatchIssue.Todo
                && i.InboxAt == null && !i.Status!.IsTerminal && !i.Status.IsDeferred
                && i.Id != todo.Id && (alsoLeaving == null || !alsoLeaving.Contains(i.Id))
                && (i.Rank < todo.Rank || (i.Rank == todo.Rank && i.Id < todo.Id)))
            .OrderByDescending(i => i.Rank).ThenByDescending(i => i.Id)
            .Select(i => (long?)i.Id)
            .FirstOrDefaultAsync(ct);

        foreach (var line in lines)
        {
            if (above is { } id) line.AfterTodoId = id;
            else db.ListTodayLines.Remove(line);
        }

        // Seen now, while the line's own todo is still the one it was loaded with: a later renumber of the column touches
        // many todos, and a change noticed only after it has been put back to the todo it stepped away from.
        db.ChangeTracker.DetectChanges();
    }

    /// <summary>
    /// Moves every line that sits under <paramref name="first"/> to sit under <paramref name="second"/> instead, so a
    /// split that lands <paramref name="second"/> right below <paramref name="first"/> leaves a today line where it
    /// was rather than carrying it above the new todo. Set through the navigation, so the caller's one save needs no
    /// second trip to learn <paramref name="second"/>'s id. Stages only: no save, no event and no <c>UpdatedAt</c>.
    /// </summary>
    public static async Task CarryAsync(HatchContext db, EfHatchIssue first, EfHatchIssue second, CancellationToken ct)
    {
        var lines = await db.ListTodayLines.Where(l => l.AfterTodoId == first.Id).ToListAsync(ct);
        foreach (var line in lines) line.AfterTodo = second;
    }
}
