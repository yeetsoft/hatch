using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The todos tied to one ticket, for the ticket's own read and for nobody else's: a reader who is in a list
/// is told that a todo of theirs is tied to a ticket, and every other reader of the same ticket is told nothing.
/// </summary>
/// <remarks>
/// Three ways a todo is tied to a ticket, each read from the ticket's end the way <see cref="ListFullRead"/>
/// reads them from the todo's: a todo made from the ticket (its <c>FiledFromId</c> is the ticket), the todo the
/// ticket was filed from (the ticket's own <c>FiledFromId</c>), and a todo that waits on the ticket (a dependency
/// row). Every read goes through the filtered <c>db.Issues</c> and <c>db.Dependencies</c>, so a list the request
/// was not let through to is never read, not read and then dropped.
/// </remarks>
public static class LinkedTodos
{
    private sealed record Found(long Id, string ListKey, string ListName, int Number, string Title, int StatusId);

    /// <summary>
    /// The todos tied to <paramref name="ticket"/>, open first, then by list key and number. Empty for a todo,
    /// and when the request was not let through to a list (<see cref="HatchContext.ServesLists"/>).
    /// </summary>
    public static async Task<IReadOnlyList<LinkedTodoDto>> ForAsync(HatchContext db, EfHatchIssue ticket, CancellationToken ct)
    {
        if (ticket.Type == EfHatchIssue.Todo || !db.ServesLists) return [];

        var found = new Dictionary<long, Found>();
        var links = new Dictionary<long, HashSet<string>>();
        void Add(Found todo, string link)
        {
            found[todo.Id] = todo;
            if (!links.TryGetValue(todo.Id, out var own)) links[todo.Id] = own = [];
            own.Add(link);
        }

        // A todo made from this ticket.
        foreach (var todo in await db.Issues.AsNoTracking()
                     .Where(i => i.Type == EfHatchIssue.Todo && i.FiledFromId == ticket.Id)
                     .Select(i => new Found(i.Id, i.Project!.Key, i.Project!.Name, i.Number, i.Title, i.StatusId))
                     .ToListAsync(ct))
            Add(todo, TodoLinkNames.PulledIn);

        // The todo this ticket was filed from.
        if (ticket.FiledFromId is { } filedFromId)
            foreach (var todo in await db.Issues.AsNoTracking()
                         .Where(i => i.Type == EfHatchIssue.Todo && i.Id == filedFromId)
                         .Select(i => new Found(i.Id, i.Project!.Key, i.Project!.Name, i.Number, i.Title, i.StatusId))
                         .ToListAsync(ct))
                Add(todo, TodoLinkNames.Filed);

        // A todo that waits on this ticket.
        foreach (var todo in await db.Dependencies.AsNoTracking()
                     .Where(d => d.DependsOnId == ticket.Id && d.Issue!.Type == EfHatchIssue.Todo)
                     .Select(d => new Found(d.IssueId, d.Issue!.Project!.Key, d.Issue!.Project!.Name, d.Issue!.Number, d.Issue!.Title, d.Issue!.StatusId))
                     .ToListAsync(ct))
            Add(todo, TodoLinkNames.Waits);

        if (found.Count == 0) return [];

        var statuses = (await db.Statuses.AsNoTracking().ToListAsync(ct)).ToDictionary(s => s.Id);
        string StateOf(Found todo) =>
            statuses.TryGetValue(todo.StatusId, out var column) ? TodoStates.Of(column) : TodoStates.Open;

        return found.Values
            .Select(todo => (Todo: todo, State: StateOf(todo)))
            .OrderBy(t => t.State == TodoStates.Open ? 0 : 1)
            .ThenBy(t => t.Todo.ListKey, StringComparer.Ordinal)
            .ThenBy(t => t.Todo.Number)
            .Select(t => new LinkedTodoDto(
                IssueKey.Format(t.Todo.ListKey, t.Todo.Number), t.Todo.Title, t.State, t.Todo.ListKey, t.Todo.ListName,
                TodoLinkNames.All.Where(links[t.Todo.Id].Contains).ToList()))
            .ToList();
    }
}
