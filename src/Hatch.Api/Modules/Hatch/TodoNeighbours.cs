using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What a named neighbour came to: its id when it qualifies, nothing when none was named, a sentence when it does not.</summary>
internal readonly record struct Neighbour(long? Id, string? Why);

/// <summary>
/// The neighbours a client names when it places a todo or reopens one. Shared by the routes that take them
/// (<see cref="TodosController"/>) and by the queue of changes (<see cref="TodoChangeQueue"/>), so that both
/// judge a neighbour by one rule.
/// </summary>
internal static class TodoNeighbours
{
    /// <summary>
    /// A neighbour named by the client. It qualifies when it is a todo of the same list, open and placed - not in the
    /// inbox. One that does not reads as <c>Why</c>, a sentence for a refusal; a caller that is forgiving ignores it
    /// and takes the id, which is then null, as it is when no key was named.
    /// </summary>
    public static async Task<Neighbour> NeighbourAsync(HatchContext db, string? key, EfHatchIssue todo, CancellationToken ct)
    {
        if (key is null) return new(null, null);

        var list = todo.Project!.Key;
        var absent = new Neighbour(null, $"{key} is not a todo in {list}");
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return absent;

        var found = await db.Issues.AsNoTracking().WithKey(projectKey, number)
            .Select(i => new
            {
                i.Id, i.ProjectId, i.Type, i.InboxAt,
                Open = !i.Status!.IsTerminal && !i.Status.IsDeferred,
            })
            .FirstOrDefaultAsync(ct);
        if (found is null || found.Type != EfHatchIssue.Todo || found.ProjectId != todo.ProjectId) return absent;
        if (found.Id == todo.Id) return new(null, $"{key} is the todo being placed - name its neighbours");
        if (!found.Open) return new(null, $"{key} is closed - a todo is placed between open ones");
        if (found.InboxAt is not null) return new(null, $"{key} is still in the inbox - place it first, or name another neighbour");

        return new(found.Id, null);
    }

    /// <summary>
    /// The key of the todo at the top of the list's rank: the first open, placed todo in the order the list reads, leaving out
    /// <paramref name="todo"/> itself. Null where the list has no other.
    /// </summary>
    public static async Task<string?> TopKeyAsync(HatchContext db, EfHatchIssue todo, CancellationToken ct)
    {
        var top = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == todo.ProjectId && i.Type == EfHatchIssue.Todo && i.Id != todo.Id && i.InboxAt == null
                && !i.Status!.IsTerminal && !i.Status.IsDeferred)
            .OrderBy(i => i.Rank).ThenBy(i => i.Id)
            .Select(i => (int?)i.Number)
            .FirstOrDefaultAsync(ct);

        return top is { } number ? IssueKey.Format(todo.Project!.Key, number) : null;
    }
}
